using System.IO.Compression;
using System.Text.Json;

namespace NextCraftLauncher.Download.Modpacks;

/// <summary>整合包索引里的一个待下载文件。</summary>
public sealed record ModpackFile(
    string Path,
    IReadOnlyList<string> DownloadUrls,
    string? Sha1,
    long Size);

/// <summary>
/// 整合包索引的解析结果，兼容 Modrinth <c>modrinth.index.json</c>
/// 与 CurseForge <c>manifest.json</c>（仅自包含、无外部下载项的包）。
/// </summary>
public sealed record ModpackIndex(
    string Name,
    string VersionId,
    string MinecraftVersion,
    string? Loader,
    string? LoaderVersion,
    IReadOnlyList<ModpackFile> Files,
    string OverridesFolder = "overrides");

/// <summary>
/// 读取整合包索引。优先识别 Modrinth 的 <c>modrinth.index.json</c>，
/// 其次识别 CurseForge 的 <c>manifest.json</c>。
/// </summary>
public static class ModpackIndexReader
{
    public const string IndexEntryName = "modrinth.index.json";

    public const string ManifestEntryName = "manifest.json";

    public static ModpackIndex Read(string archivePath)
    {
        using var archive = ZipFile.OpenRead(archivePath);

        if (archive.GetEntry(IndexEntryName) is { } indexEntry)
            return ReadModrinth(indexEntry);

        if (archive.GetEntry(ManifestEntryName) is { } manifestEntry)
            return ReadCurseForge(manifestEntry);

        throw new InvalidDataException("不是有效的整合包：缺少 modrinth.index.json 或 manifest.json。");
    }

    private static ModpackIndex ReadModrinth(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("整合包索引格式不正确。");

        if (!root.TryGetProperty("dependencies", out var dependencies) ||
            dependencies.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("整合包没有声明依赖。");
        }

        var minecraftVersion = String(dependencies, "minecraft");
        if (string.IsNullOrWhiteSpace(minecraftVersion))
            throw new InvalidDataException("整合包没有声明 Minecraft 版本。");

        string? loader = null;
        string? loaderVersion = null;

        foreach (var dependency in dependencies.EnumerateObject())
        {
            if (string.Equals(dependency.Name, "minecraft", StringComparison.OrdinalIgnoreCase)) continue;

            var mapped = dependency.Name.Trim().ToLowerInvariant() switch
            {
                "fabric-loader" => "fabric",
                "quilt-loader" => "quilt",
                "forge" => "forge",
                "neoforge" => "neoforge",
                "liteloader" => "liteloader",
                _ => null,
            };

            if (mapped is null) continue;

            loader = mapped;
            loaderVersion = dependency.Value.ValueKind == JsonValueKind.String
                ? dependency.Value.GetString()
                : null;
        }

        var files = new List<ModpackFile>();
        if (root.TryGetProperty("files", out var rawFiles) && rawFiles.ValueKind == JsonValueKind.Array)
        {
            foreach (var file in rawFiles.EnumerateArray())
            {
                var path = String(file, "path");
                if (string.IsNullOrWhiteSpace(path)) continue;

                // 仅服务端使用的文件不必装到客户端。
                if (file.TryGetProperty("env", out var env) &&
                    env.ValueKind == JsonValueKind.Object &&
                    string.Equals(String(env, "client"), "unsupported", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var urls = StringArray(file, "downloads");
                if (urls.Count == 0) continue;

                var sha1 = file.TryGetProperty("hashes", out var hashes) && hashes.ValueKind == JsonValueKind.Object
                    ? String(hashes, "sha1")
                    : null;

                files.Add(new ModpackFile(
                    path, urls, sha1, Long(file, "fileSize")));
            }
        }

        return new ModpackIndex(
            String(root, "name") ?? string.Empty,
            String(root, "versionId") ?? string.Empty,
            minecraftVersion!,
            loader,
            loaderVersion,
            files,
            "overrides");
    }

    /// <summary>
    /// CurseForge 的 manifest。只接受 <c>files</c> 为空的自包含包：
    /// 有外部下载项时只有 fileID、没有 URL，需要 API Key 才能解析。
    /// </summary>
    private static ModpackIndex ReadCurseForge(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("整合包 manifest.json 格式不正确。");

        var manifestType = String(root, "manifestType");
        if (!string.IsNullOrWhiteSpace(manifestType) &&
            !string.Equals(manifestType, "minecraftModpack", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"不支持的整合包类型：{manifestType}。");
        }

        if (!root.TryGetProperty("minecraft", out var minecraft) || minecraft.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("整合包没有声明 Minecraft 版本。");

        var minecraftVersion = String(minecraft, "version");
        if (string.IsNullOrWhiteSpace(minecraftVersion))
            throw new InvalidDataException("整合包没有声明 Minecraft 版本。");

        string? loader = null;
        string? loaderVersion = null;

        if (minecraft.TryGetProperty("modLoaders", out var loaders) && loaders.ValueKind == JsonValueKind.Array)
        {
            JsonElement? chosen = null;

            foreach (var loaderEntry in loaders.EnumerateArray())
            {
                if (loaderEntry.ValueKind != JsonValueKind.Object) continue;
                if (chosen is null) chosen = loaderEntry;

                if (loaderEntry.TryGetProperty("primary", out var primary) &&
                    primary.ValueKind == JsonValueKind.True)
                {
                    chosen = loaderEntry;
                    break;
                }
            }

            if (chosen is { } value && String(value, "id") is { Length: > 0 } id)
            {
                var dash = id.IndexOf('-');
                if (dash > 0)
                {
                    loader = id[..dash].Trim().ToLowerInvariant();
                    loaderVersion = id[(dash + 1)..].Trim();
                }
                else
                {
                    loader = id.Trim().ToLowerInvariant();
                }
            }
        }

        var externalFiles = 0;
        if (root.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
            externalFiles = files.GetArrayLength();

        if (externalFiles > 0)
        {
            throw new NotSupportedException(
                $"该整合包需要从 CurseForge 下载 {externalFiles} 个文件，暂不支持自动获取（需要 CurseForge API Key）。");
        }

        var overrides = String(root, "overrides");
        if (string.IsNullOrWhiteSpace(overrides)) overrides = "overrides";

        return new ModpackIndex(
            String(root, "name") ?? string.Empty,
            String(root, "version") ?? string.Empty,
            minecraftVersion!,
            loader,
            loaderVersion,
            Array.Empty<ModpackFile>(),
            overrides);
    }

    private static string? String(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object &&
           element.TryGetProperty(name, out var value) &&
           value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long Long(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object &&
           element.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.Number when value.TryGetInt64(out var number) => number,
                JsonValueKind.String when long.TryParse(value.GetString(), out var parsed) => parsed,
                _ => 0,
            }
            : 0;

    private static IReadOnlyList<string> StringArray(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();

        return array.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString())
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item!)
            .ToList();
    }
}
