using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace NextCraftLauncher.Core.Mods;

/// <summary>Mod 声明的加载器。</summary>
public enum ModLoaderKind
{
    Unknown = 0,
    Fabric = 1,
    Quilt = 2,
    Forge = 3,
    NeoForge = 4,
}

/// <summary>
/// 一个 jar 里针对某个加载器的元数据。多加载器 jar 会同时包含 Fabric 与 NeoForge
/// 两套声明，因此一个 jar 可能对应多个变体。
/// </summary>
public sealed record ModLoaderVariant(ModLoaderKind Loader, IReadOnlyList<string> MinecraftRanges);

/// <summary>
/// 从 jar 里读到的全部 Mod 元数据变体。只做兼容性判断用，不读取名称、作者等信息。
/// </summary>
public sealed record ModMetadata(IReadOnlyList<ModLoaderVariant> Variants);

/// <summary>
/// 按需读取 Mod jar 里的元数据文件。同一个 jar 的读取结果按「路径 + 大小 + 修改时间」
/// 缓存在内存里，切换版本设置页时不会反复解压。
/// </summary>
public static class ModMetadataReader
{
    private sealed record Cached(long Length, DateTime LastWriteUtc, ModMetadata? Metadata);

    private static readonly Dictionary<string, Cached> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object CacheLock = new();

    /// <summary>读取元数据；文件不存在、损坏或没有可识别的元数据时返回 <c>null</c>。</summary>
    public static ModMetadata? Read(string jarPath)
    {
        try
        {
            var file = new FileInfo(jarPath);
            if (!file.Exists) return null;

            lock (CacheLock)
            {
                if (Cache.TryGetValue(jarPath, out var cached) &&
                    cached.Length == file.Length &&
                    cached.LastWriteUtc == file.LastWriteTimeUtc)
                {
                    return cached.Metadata;
                }
            }

            var metadata = ReadCore(jarPath);

            lock (CacheLock)
            {
                Cache[jarPath] = new Cached(file.Length, file.LastWriteTimeUtc, metadata);
            }

            return metadata;
        }
        catch (Exception exception) when (exception is
            IOException or
            InvalidDataException or
            UnauthorizedAccessException or
            NotSupportedException or
            ArgumentException)
        {
            return null;
        }
    }

    private static ModMetadata? ReadCore(string jarPath)
    {
        using var archive = ZipFile.OpenRead(jarPath);
        var variants = new List<ModLoaderVariant>();

        // 多加载器 jar 里这些文件可能同时存在，全部收进来。
        TryAdd(archive, "quilt.mod.json", ReadQuilt, variants);
        TryAdd(archive, "fabric.mod.json", ReadFabric, variants);
        TryAdd(archive, "META-INF/neoforge.mods.toml", reader => ReadToml(reader, ModLoaderKind.NeoForge), variants);
        TryAdd(archive, "META-INF/mods.toml", reader => ReadToml(reader, null), variants);
        TryAdd(archive, "mcmod.info", ReadMcModInfo, variants);

        return variants.Count == 0 ? null : new ModMetadata(variants);
    }

    private static void TryAdd(
        ZipArchive archive,
        string entryName,
        Func<TextReader, ModLoaderVariant?> read,
        List<ModLoaderVariant> variants)
    {
        // 单个元数据文件损坏不能影响其它变体，例如某些 jar 里的 fabric.mod.json
        // 还留着 Gradle 占位符。
        try
        {
            var entry = archive.GetEntry(entryName);
            if (entry is null) return;

            using var stream = entry.Open();
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            if (read(reader) is { } variant) variants.Add(variant);
        }
        catch (Exception exception) when (exception is
            JsonException or
            IOException or
            InvalidDataException or
            UnauthorizedAccessException or
            NotSupportedException or
            ArgumentException)
        {
        }
    }

    private static ModLoaderVariant? ReadFabric(TextReader reader)
    {
        using var document = JsonDocument.Parse(reader.ReadToEnd());
        var ranges = new List<string>();

        if (document.RootElement.TryGetProperty("depends", out var depends) &&
            depends.ValueKind == JsonValueKind.Object &&
            depends.TryGetProperty("minecraft", out var minecraft))
        {
            CollectJsonValues(minecraft, ranges);
        }

        return new ModLoaderVariant(ModLoaderKind.Fabric, ranges);
    }

    private static ModLoaderVariant? ReadQuilt(TextReader reader)
    {
        using var document = JsonDocument.Parse(reader.ReadToEnd());
        var ranges = new List<string>();

        if (document.RootElement.TryGetProperty("quilt_loader", out var loader) &&
            loader.ValueKind == JsonValueKind.Object &&
            loader.TryGetProperty("depends", out var depends) &&
            depends.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in depends.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                if (!entry.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String) continue;
                if (!string.Equals(id.GetString(), "minecraft", StringComparison.OrdinalIgnoreCase)) continue;

                if (entry.TryGetProperty("versions", out var versions))
                    CollectJsonValues(versions, ranges);
            }
        }

        return new ModLoaderVariant(ModLoaderKind.Quilt, ranges);
    }

    private static ModLoaderVariant? ReadMcModInfo(TextReader reader)
    {
        // 1.12 时代的 mcmod.info 经常留着构建占位符或过期的 mcversion
        // （例如实际是 1.12.2 的 jar 里写着 1.9.4），不能拿来判兼容。
        // 这个文件只用于确认它是旧版 Forge Mod。
        return new ModLoaderVariant(ModLoaderKind.Forge, Array.Empty<string>());
    }

    /// <summary>
    /// 只做行级解析：<c>[[dependencies.*]]</c> 块里的 <c>modId</c> 与 <c>versionRange</c>。
    /// 不试图实现完整的 TOML。
    /// </summary>
    private static ModLoaderVariant? ReadToml(TextReader reader, ModLoaderKind? forcedLoader)
    {
        var ranges = new List<string>();
        var sawNeoForge = false;
        var sawForge = false;

        var inDependencies = false;
        string? currentModId = null;
        string? currentRange = null;

        void Flush()
        {
            if (currentModId is not null && inDependencies)
            {
                if (string.Equals(currentModId, "neoforge", StringComparison.OrdinalIgnoreCase))
                    sawNeoForge = true;
                else if (string.Equals(currentModId, "forge", StringComparison.OrdinalIgnoreCase))
                    sawForge = true;
                else if (string.Equals(currentModId, "minecraft", StringComparison.OrdinalIgnoreCase) &&
                         !string.IsNullOrWhiteSpace(currentRange))
                    ranges.Add(currentRange);
            }

            currentModId = null;
            currentRange = null;
        }

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var text = StripComment(line).Trim();
            if (text.Length == 0) continue;

            if (text.StartsWith("[[", StringComparison.Ordinal))
            {
                Flush();
                inDependencies = text.StartsWith("[[dependencies", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (text.StartsWith('['))
            {
                Flush();
                inDependencies = false;
                continue;
            }

            if (!inDependencies) continue;

            var equals = text.IndexOf('=');
            if (equals < 0) continue;

            var key = text[..equals].Trim();
            var value = Unquote(text[(equals + 1)..].Trim());

            if (string.Equals(key, "modId", StringComparison.OrdinalIgnoreCase))
                currentModId = value;
            else if (string.Equals(key, "versionRange", StringComparison.OrdinalIgnoreCase))
                currentRange = value;
        }

        Flush();

        var loader = forcedLoader ??
                     (sawNeoForge ? ModLoaderKind.NeoForge :
                         sawForge ? ModLoaderKind.Forge : ModLoaderKind.Forge);

        return new ModLoaderVariant(loader, ranges);
    }

    private static void CollectJsonValues(JsonElement element, List<string> ranges)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                CollectCommaValues(element.GetString(), ranges);
                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                        CollectCommaValues(item.GetString(), ranges);
                }

                break;
        }
    }

    /// <summary>旧版 <c>mcversion</c> 可能写成 <c>1.12.2,1.12.1</c>，拆成独立范围。</summary>
    private static void CollectCommaValues(string? value, List<string> ranges)
    {
        if (string.IsNullOrWhiteSpace(value)) return;

        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            ranges.Add(part);
    }

    /// <summary>去掉 <c>#</c> 注释，但引号内的 <c>#</c> 保留。</summary>
    private static string StripComment(string line)
    {
        var inSingle = false;
        var inDouble = false;

        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];

            if (character == '\'' && !inDouble) inSingle = !inSingle;
            else if (character == '"' && !inSingle) inDouble = !inDouble;
            else if (character == '#' && !inSingle && !inDouble) return line[..index];
        }

        return line;
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 &&
            ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
        {
            return value[1..^1];
        }

        return value;
    }
}
