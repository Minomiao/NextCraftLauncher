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
    public string DisplayVersion => CompactVersion(VersionNumber);

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? FileName : Name;

    internal static string CompactVersion(string value)
    {
        var plus = value.IndexOf('+');
        return plus > 0 ? value[..plus] : value;
    }
}

/// <summary>Iris 版本元数据里声明的一条必需前置。</summary>
public sealed record IrisDependencyRef(string? ProjectId, string? VersionId);

/// <summary>Modrinth 上某个 MC 版本 + 加载器可用的 Iris 版本。</summary>
public sealed record IrisVersionEntry(
    string ProjectId,
    string Id,
    string Name,
    string VersionNumber,
    string ReleaseType,
    string FileName,
    IReadOnlyList<string> DownloadUrls,
    string? Sha1,
    long Size,
    IReadOnlyList<IrisDependencyRef> Dependencies)
{
    public string DisplayVersion => IrisModFile.CompactVersion(VersionNumber);

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? FileName : Name;

    public bool IsRelease => string.Equals(ReleaseType, "release", StringComparison.OrdinalIgnoreCase);

    public IrisModFile ToModFile()
        => new(ProjectId, Id, Name, VersionNumber, FileName, DownloadUrls, Sha1, Size);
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

    private static readonly ConcurrentDictionary<string, (DateTimeOffset At, IReadOnlyList<IrisVersionEntry> Versions)> VersionsCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, (DateTimeOffset At, IrisInstallPlan Plan)> PlanCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>获取该 MC 版本 + 加载器下可选的 Iris 版本；正式版优先，没有正式版时返回预览。</summary>
    public static async Task<IReadOnlyList<IrisVersionEntry>> GetVersionsAsync(
        string minecraftVersion,
        string loader,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeLoader(loader);
        var key = minecraftVersion + "|" + normalized;

        if (VersionsCache.TryGetValue(key, out var cached) &&
            DateTimeOffset.UtcNow - cached.At < CacheDuration)
        {
            return cached.Versions;
        }

        var url = $"{ApiBase}/project/{ProjectId}/version" +
                  $"?game_versions={Uri.EscapeDataString($"[{Quote(minecraftVersion)}]")}" +
                  $"&loaders={Uri.EscapeDataString($"[{Quote(normalized)}]")}";

        using var document = await ModCatalog.GetJsonAsync(url, cancellationToken);

        var all = new List<IrisVersionEntry>();
        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in document.RootElement.EnumerateArray())
            {
                var version = ReadVersion(entry);
                if (version is not null) all.Add(version);
            }
        }

        var releases = all.Where(version => version.IsRelease).ToList();
        IReadOnlyList<IrisVersionEntry> result = releases.Count > 0 ? releases : all;

        VersionsCache[key] = (DateTimeOffset.UtcNow, result);
        return result;
    }

    /// <summary>解析指定 Iris 版本的安装计划（本体 + 前置）。</summary>
    public static async Task<IrisInstallPlan?> ResolveAsync(
        IrisVersionEntry version,
        string minecraftVersion,
        string loader,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeLoader(loader);

        if (PlanCache.TryGetValue(version.Id, out var cached) &&
            DateTimeOffset.UtcNow - cached.At < CacheDuration)
        {
            return cached.Plan;
        }

        try
        {
            var dependencies = new List<IrisModFile>();
            foreach (var dependency in version.Dependencies)
            {
                var file = await ResolveDependencyAsync(
                    dependency, minecraftVersion, normalized, cancellationToken);
                if (file is not null) dependencies.Add(file);
            }

            var plan = new IrisInstallPlan(
                minecraftVersion, normalized, version.ToModFile(), dependencies);

            PlanCache[version.Id] = (DateTimeOffset.UtcNow, plan);
            return plan;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"获取 Iris 前置失败：{exception.Message}");
            throw;
        }
    }

    /// <summary>兼容旧调用：直接取最新的正式版并解析前置。</summary>
    public static async Task<IrisInstallPlan?> ResolveAsync(
        string minecraftVersion,
        string loader,
        CancellationToken cancellationToken = default)
    {
        var versions = await GetVersionsAsync(minecraftVersion, loader, cancellationToken);
        var latest = versions.FirstOrDefault();
        return latest is null
            ? null
            : await ResolveAsync(latest, minecraftVersion, loader, cancellationToken);
    }

    private static async Task<IrisModFile?> ResolveDependencyAsync(
        IrisDependencyRef dependency,
        string minecraftVersion,
        string loader,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(dependency.VersionId))
        {
            using var document = await ModCatalog.GetJsonAsync(
                $"{ApiBase}/version/{Uri.EscapeDataString(dependency.VersionId)}",
                cancellationToken);

            return document.RootElement.ValueKind == JsonValueKind.Object
                ? ReadVersion(document.RootElement)?.ToModFile()
                : null;
        }

        if (string.IsNullOrWhiteSpace(dependency.ProjectId) ||
            string.Equals(dependency.ProjectId, ProjectId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var url = $"{ApiBase}/project/{Uri.EscapeDataString(dependency.ProjectId)}/version" +
                  $"?game_versions={Uri.EscapeDataString($"[{Quote(minecraftVersion)}]")}" +
                  $"&loaders={Uri.EscapeDataString($"[{Quote(loader)}]")}";

        using var versions = await ModCatalog.GetJsonAsync(url, cancellationToken);
        var selected = SelectVersion(versions.RootElement);
        return selected?.ToModFile();
    }

    /// <summary>Modrinth 按发布时间倒序返回；优先正式版，没有再退回第一个有文件的版本。</summary>
    private static IrisVersionEntry? SelectVersion(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array) return null;

        IrisVersionEntry? fallback = null;
        foreach (var entry in root.EnumerateArray())
        {
            var version = ReadVersion(entry);
            if (version is null) continue;

            if (version.IsRelease) return version;
            fallback ??= version;
        }

        return fallback;
    }

    private static IrisVersionEntry? ReadVersion(JsonElement entry)
    {
        var file = FindFile(entry);
        if (file is null) return null;

        var id = String(entry, "id");
        if (string.IsNullOrWhiteSpace(id)) return null;

        var dependencies = new List<IrisDependencyRef>();
        foreach (var dependency in EnumerateRequiredDependencies(entry))
        {
            dependencies.Add(new IrisDependencyRef(
                String(dependency, "project_id"),
                String(dependency, "version_id")));
        }

        return new IrisVersionEntry(
            String(entry, "project_id") ?? string.Empty,
            id,
            String(entry, "name") ?? string.Empty,
            String(entry, "version_number") ?? string.Empty,
            String(entry, "version_type") ?? "release",
            String(file.Value, "filename") ?? "mod.jar",
            new[] { String(file.Value, "url")! },
            file.Value.TryGetProperty("hashes", out var hashes) ? String(hashes, "sha1") : null,
            Long(file.Value, "size"),
            dependencies);
    }

    private static JsonElement? FindFile(JsonElement version)
    {
        if (!version.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var file in files.EnumerateArray())
        {
            if (string.IsNullOrWhiteSpace(String(file, "url"))) continue;
            if (!file.TryGetProperty("primary", out var primary) || primary.ValueKind != JsonValueKind.True)
                continue;

            return file;
        }

        foreach (var file in files.EnumerateArray())
        {
            if (!string.IsNullOrWhiteSpace(String(file, "url")))
                return file;
        }

        return null;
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
