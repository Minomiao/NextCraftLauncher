using System.Text.Json;

namespace NextCraftLauncher.Download.Modpacks;

/// <summary>整合包索引里的一个待下载文件。</summary>
public sealed record ModpackFile(
    string Path,
    IReadOnlyList<string> DownloadUrls,
    string? Sha1,
    long Size);

/// <summary>
/// Modrinth <c>modrinth.index.json</c> 的解析结果。
/// </summary>
public sealed record ModpackIndex(
    string Name,
    string VersionId,
    string MinecraftVersion,
    string? Loader,
    string? LoaderVersion,
    IReadOnlyList<ModpackFile> Files);

/// <summary>
/// 读取 <c>.mrpack</c> 里的 <c>modrinth.index.json</c>。
/// 依赖里的 <c>fabric-loader</c> / <c>quilt-loader</c> 会归一成加载器名，
/// 文件按 <c>env.client</c> 过滤掉仅服务端的条目。
/// </summary>
public static class ModpackIndexReader
{
    public const string IndexEntryName = "modrinth.index.json";

    public static ModpackIndex Read(string archivePath)
    {
        using var archive = System.IO.Compression.ZipFile.OpenRead(archivePath);
        var entry = archive.GetEntry(IndexEntryName)
                    ?? throw new InvalidDataException($"不是 Modrinth 整合包：缺少 {IndexEntryName}");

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

                files.Add(new ModpackFile(path, urls, sha1, Long(file, "fileSize")));
            }
        }

        return new ModpackIndex(
            String(root, "name") ?? string.Empty,
            String(root, "versionId") ?? string.Empty,
            minecraftVersion!,
            loader,
            loaderVersion,
            files);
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
