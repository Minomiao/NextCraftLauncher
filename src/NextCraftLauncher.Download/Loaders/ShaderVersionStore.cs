using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using NextCraftLauncher.Core.Settings;

namespace NextCraftLauncher.Download.Loaders;

/// <summary>
/// 光影（Iris）版本列表的本地缓存，按「光影分组 / 游戏版本」分文件保存：
/// <c>NCL/cache/shaders/iris-fabric/1.21.1.json</c>。
/// 和 <see cref="LoaderVersionStore"/> 一样是「先读缓存、再联网刷新」，
/// 这样打开光影页不必每次都请求 Modrinth。
/// </summary>
public static class ShaderVersionStore
{
    /// <summary>缓存有效期与留存时间：72 小时，与加载器版本列表一致。</summary>
    public static readonly TimeSpan Freshness = TimeSpan.FromHours(72);

    private const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string RootDirectory => Path.Combine(AppSettings.DataDirectory, "cache", "shaders");

    public static string GetPath(string groupKey, string minecraftVersion)
        => Path.Combine(RootDirectory, SafeName(groupKey), SafeName(minecraftVersion) + ".json");

    public static bool IsFresh(DateTimeOffset updatedAt)
        => DateTimeOffset.UtcNow - updatedAt < Freshness;

    /// <summary>读取缓存；文件不存在、损坏或格式不符时返回 false。</summary>
    public static bool TryLoad(
        string groupKey,
        string minecraftVersion,
        out IReadOnlyList<IrisVersionEntry> entries,
        out DateTimeOffset updatedAt)
    {
        entries = Array.Empty<IrisVersionEntry>();
        updatedAt = default;

        try
        {
            var path = GetPath(groupKey, minecraftVersion);
            if (!File.Exists(path)) return false;

            var data = JsonSerializer.Deserialize<ShaderVersionFile>(File.ReadAllBytes(path), JsonOptions);
            if (data is null || data.SchemaVersion != SchemaVersion) return false;

            entries = (data.Versions ?? new List<ShaderVersionEntry>())
                .Where(item => !string.IsNullOrWhiteSpace(item.Id))
                .Select(item => item.ToEntry())
                .ToList();

            updatedAt = data.UpdatedAt;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>写入缓存；失败时返回 false，不影响内存中的结果。</summary>
    public static bool Save(string groupKey, string minecraftVersion, IReadOnlyList<IrisVersionEntry> entries)
    {
        try
        {
            var path = GetPath(groupKey, minecraftVersion);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var data = new ShaderVersionFile
            {
                SchemaVersion = SchemaVersion,
                Group = groupKey,
                Minecraft = minecraftVersion,
                UpdatedAt = DateTimeOffset.UtcNow,
                Versions = entries.Select(ShaderVersionEntry.FromEntry).ToList(),
            };

            var tempPath = path + ".tmp";
            File.WriteAllBytes(tempPath, JsonSerializer.SerializeToUtf8Bytes(data, JsonOptions));
            File.Move(tempPath, path, overwrite: true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>删除超过留存时间的缓存文件，避免目录无限增长。</summary>
    public static void PruneExpired()
    {
        try
        {
            if (!Directory.Exists(RootDirectory)) return;

            var cutoff = DateTime.UtcNow - Freshness;
            foreach (var file in Directory.EnumerateFiles(RootDirectory, "*.json", SearchOption.AllDirectories))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
                }
                catch (Exception)
                {
                    // 被占用的文件留到下一轮。
                }
            }

            foreach (var directory in Directory.EnumerateDirectories(RootDirectory))
            {
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(directory).Any())
                        Directory.Delete(directory);
                }
                catch (Exception)
                {
                    // 同上。
                }
            }
        }
        catch (Exception)
        {
            // 清理失败不影响正常使用。
        }
    }

    private static string SafeName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
            builder.Append(Array.IndexOf(invalid, character) >= 0 ? '_' : character);
        return builder.ToString();
    }

    private sealed class ShaderVersionFile
    {
        public int SchemaVersion { get; set; }
        public string? Group { get; set; }
        public string? Minecraft { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public List<ShaderVersionEntry>? Versions { get; set; }
    }

    private sealed class ShaderVersionEntry
    {
        public string? ProjectId { get; set; }
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? VersionNumber { get; set; }
        public string? ReleaseType { get; set; }
        public string? FileName { get; set; }
        public List<string>? DownloadUrls { get; set; }
        public string? Sha1 { get; set; }
        public long Size { get; set; }
        public List<ShaderDependencyEntry>? Dependencies { get; set; }

        public IrisVersionEntry ToEntry() => new(
            ProjectId ?? string.Empty,
            Id!,
            Name ?? string.Empty,
            VersionNumber ?? string.Empty,
            ReleaseType ?? "release",
            FileName ?? string.Empty,
            DownloadUrls ?? new List<string>(),
            Sha1,
            Size,
            Dependencies?.Select(dependency => dependency.ToRef()).ToList()
            ?? new List<IrisDependencyRef>());

        public static ShaderVersionEntry FromEntry(IrisVersionEntry entry) => new()
        {
            ProjectId = entry.ProjectId,
            Id = entry.Id,
            Name = entry.Name,
            VersionNumber = entry.VersionNumber,
            ReleaseType = entry.ReleaseType,
            FileName = entry.FileName,
            DownloadUrls = entry.DownloadUrls.ToList(),
            Sha1 = entry.Sha1,
            Size = entry.Size,
            Dependencies = entry.Dependencies
                .Select(ShaderDependencyEntry.FromRef)
                .ToList(),
        };
    }

    private sealed class ShaderDependencyEntry
    {
        public string? ProjectId { get; set; }
        public string? VersionId { get; set; }

        public IrisDependencyRef ToRef() => new(ProjectId, VersionId);

        public static ShaderDependencyEntry FromRef(IrisDependencyRef reference) => new()
        {
            ProjectId = reference.ProjectId,
            VersionId = reference.VersionId,
        };
    }
}
