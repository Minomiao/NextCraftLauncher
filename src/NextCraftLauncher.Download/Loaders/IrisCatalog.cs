using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NextCraftLauncher.Core.Logging;
using NextCraftLauncher.Download.Mods;

namespace NextCraftLauncher.Download.Loaders;

/// <summary>Iris 安装时需要写入 mods 的一个文件。</summary>
public sealed record IrisModFile(
    string ProjectId,
    string VersionId,
    string Name,
    string VersionNumber,
    string FileName,
    IReadOnlyList<string> DownloadUrls,
    string? Sha1,
    long Size)
{
    /// <summary>去掉 <c>+mc26.3-fabric</c> 之类的后缀，用于版本名与界面。</summary>
    public string DisplayVersion
    {
        get
        {
            var plus = VersionNumber.IndexOf('+');
            return plus > 0 ? VersionNumber[..plus] : VersionNumber;
        }
    }

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? FileName : Name;
}

/// <summary>Iris 本体与它声明的必需前置。</summary>
public sealed record IrisInstallPlan(
    string MinecraftVersion,
    string Loader,
    IrisModFile Iris,
    IReadOnlyList<IrisModFile> Dependencies)
{
    public IReadOnlyList<IrisModFile> AllMods => new[] { Iris }.Concat(Dependencies).ToList();

    public string DisplayVersion => Iris.DisplayVersion;
}

/// <summary>
/// 从 Modrinth 解析指定 Minecraft 版本 + 加载器下的 Iris 版本。
/// 前置依赖优先使用版本元数据里 pinned 的 <c>version_id</c>（例如 Sodium），
/// 没有 pinned 版本时才回退到该工程匹配游戏版本的最新文件。
/// </summary>
public static class IrisCatalog
{
    public const string ProjectId = "YL57xq9U";

    private const string ApiBase = "https://api.modrinth.com/v2";

    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(15);

    private static readonly ConcurrentDictionary<string, (DateTimeOffset At, IrisInstallPlan Plan)> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    public static async Task<IrisInstallPlan?> ResolveAsync(
        string minecraftVersion,
        string loader,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeLoader(loader);
        var key = minecraftVersion + "|" + normalized;

        if (Cache.TryGetValue(key, out var cached) &&
            DateTimeOffset.UtcNow - cached.At < CacheDuration)
        {
            return cached.Plan;
        }

        try
        {
            var plan = await ResolveCoreAsync(minecraftVersion, normalized, cancellationToken);
            if (plan is not null) Cache[key] = (DateTimeOffset.UtcNow, plan);
            return plan;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"获取 Iris 版本失败：{exception.Message}");
            throw;
        }
    }

    private static async Task<IrisInstallPlan?> ResolveCoreAsync(
        string minecraftVersion,
        string loader,
        CancellationToken cancellationToken)
    {
        var url = $"{ApiBase}/project/{ProjectId}/version" +
                  $"?game_versions={Uri.EscapeDataString($"[{Quote(minecraftVersion)}]")}" +
                  $"&loaders={Uri.EscapeDataString($"[{Quote(loader)}]")}";

        using var versions = await ModCatalog.GetJsonAsync(url, cancellationToken);
        var selected = SelectVersion(versions.RootElement);
        if (selected is null) return null;

        var iris = ReadFile(selected.Value);
        if (iris is null) return null;

        var dependencies = new List<IrisModFile>();
        foreach (var dependency in EnumerateRequiredDependencies(selected.Value))
        {
            var file = await ResolveDependencyAsync(
                dependency, minecraftVersion, loader, cancellationToken);
            if (file is not null) dependencies.Add(file);
        }

        return new IrisInstallPlan(minecraftVersion, loader, iris, dependencies);
    }

    private static async Task<IrisModFile?> ResolveDependencyAsync(
        JsonElement dependency,
        string minecraftVersion,
        string loader,
        CancellationToken cancellationToken)
    {
        var versionId = String(dependency, "version_id");
        if (!string.IsNullOrWhiteSpace(versionId))
        {
            using var document = await ModCatalog.GetJsonAsync(
                $"{ApiBase}/version/{Uri.EscapeDataString(versionId)}", cancellationToken);

            return document.RootElement.ValueKind == JsonValueKind.Object
                ? ReadFile(document.RootElement)
                : null;
        }

        var projectId = String(dependency, "project_id");
        if (string.IsNullOrWhiteSpace(projectId) ||
            string.Equals(projectId, ProjectId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var url = $"{ApiBase}/project/{Uri.EscapeDataString(projectId)}/version" +
                  $"?game_versions={Uri.EscapeDataString($"[{Quote(minecraftVersion)}]")}" +
                  $"&loaders={Uri.EscapeDataString($"[{Quote(loader)}]")}";

        using var versions = await ModCatalog.GetJsonAsync(url, cancellationToken);
        var selected = SelectVersion(versions.RootElement);
        return selected is null ? null : ReadFile(selected.Value);
    }

    /// <summary>Modrinth 按发布时间倒序返回；优先正式版，没有再退回第一个有文件的版本。</summary>
    private static JsonElement? SelectVersion(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array) return null;

        JsonElement? fallback = null;
        foreach (var entry in root.EnumerateArray())
        {
            if (!HasFile(entry)) continue;

            if (string.Equals(String(entry, "version_type"), "release", StringComparison.OrdinalIgnoreCase))
                return entry;

            fallback ??= entry;
        }

        return fallback;
    }

    private static bool HasFile(JsonElement version)
        => version.TryGetProperty("files", out var files) &&
           files.ValueKind == JsonValueKind.Array &&
           files.GetArrayLength() > 0;

    private static IrisModFile? ReadFile(JsonElement version)
    {
        if (!version.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var file in files.EnumerateArray())
        {
            if (string.IsNullOrWhiteSpace(String(file, "url"))) continue;
            if (!file.TryGetProperty("primary", out var primary) || primary.ValueKind != JsonValueKind.True)
                continue;

            return BuildFile(version, file);
        }

        foreach (var file in files.EnumerateArray())
        {
            if (!string.IsNullOrWhiteSpace(String(file, "url")))
                return BuildFile(version, file);
        }

        return null;
    }

    private static IrisModFile BuildFile(JsonElement version, JsonElement file)
    {
        var sha1 = file.TryGetProperty("hashes", out var hashes) ? String(hashes, "sha1") : null;

        return new IrisModFile(
            String(version, "project_id") ?? string.Empty,
            String(version, "id") ?? string.Empty,
            String(version, "name") ?? string.Empty,
            String(version, "version_number") ?? string.Empty,
            String(file, "filename") ?? "mod.jar",
            new[] { String(file, "url")! },
            sha1,
            Long(file, "size"));
    }

    private static IEnumerable<JsonElement> EnumerateRequiredDependencies(JsonElement version)
    {
        if (!version.TryGetProperty("dependencies", out var dependencies) ||
            dependencies.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var dependency in dependencies.EnumerateArray())
        {
            if (string.Equals(
                    String(dependency, "dependency_type"),
                    "required",
                    StringComparison.OrdinalIgnoreCase))
            {
                yield return dependency;
            }
        }
    }

    private static string NormalizeLoader(string loader)
        => loader.Trim().ToLowerInvariant() switch
        {
            "neoforge" => "neoforge",
            "quilt" => "quilt",
            _ => "fabric",
        };

    private static string Quote(string value) => $"\"{value.Replace("\"", "\\\"")}\"";

    private static string? String(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object &&
           element.TryGetProperty(name, out var value) &&
           value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long Long(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object &&
           element.TryGetProperty(name, out var value) &&
           value.ValueKind == JsonValueKind.Number &&
           value.TryGetInt64(out var number)
            ? number
            : 0;
}
