using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NextCraftLauncher.Core.Logging;
using NextCraftLauncher.Core.Settings;

namespace NextCraftLauncher.Download.Loaders;

/// <summary>BMCLAPI OptiFine 版本列表中的一条。</summary>
public sealed record OptiFineVersion(
    string McVersion,
    string Type,
    string Patch,
    string FileName,
    string? ForgeVersion)
{
    /// <summary>预览版（preview / pre / beta）。</summary>
    public bool IsPreview =>
        FileName.StartsWith("preview_", StringComparison.OrdinalIgnoreCase) ||
        Patch.StartsWith("pre", StringComparison.OrdinalIgnoreCase) ||
        Patch.StartsWith("beta", StringComparison.OrdinalIgnoreCase);

    /// <summary>安装后的版本目录名，如 <c>1.21.11-OptiFine_HD_U_J9</c>。</summary>
    public string InstanceName => $"{McVersion}-OptiFine_{Type}_{Patch}";

    /// <summary>界面显示名，如 <c>HD U J9</c>。</summary>
    public string DisplayName
    {
        get
        {
            if (!IsPreview) return $"HD U {Patch}";

            var type = Type.Replace("HD_U", "HD U", StringComparison.OrdinalIgnoreCase)
                           .Replace('_', ' ');
            return $"{type} {Patch}";
        }
    }
}

/// <summary>OptiFine 版本列表（BMCLAPI）与下载地址。</summary>
public static class OptiFineCatalog
{
    private const string VersionListUrl = "https://bmclapi2.bangbang93.com/optifine/versionList";

    private static readonly TimeSpan Freshness = TimeSpan.FromHours(24);

    public static string CachePath =>
        Path.Combine(AppSettings.DataDirectory, "cache", "loaders", "optifine.json");

    public static async Task<IReadOnlyList<OptiFineVersion>> LoadAsync(CancellationToken cancellationToken)
    {
        if (TryReadCache(out var cached)) return cached;

        try
        {
            return await RefreshAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            // 网络失败时退回过期缓存，至少还能让用户装已知版本。
            if (TryReadCache(out cached, ignoreFreshness: true)) return cached;
            throw new InvalidOperationException($"获取 OptiFine 版本列表失败：{exception.Message}", exception);
        }
    }

    /// <summary>无视缓存直接联网刷新，成功时写回缓存。</summary>
    public static async Task<IReadOnlyList<OptiFineVersion>> RefreshAsync(CancellationToken cancellationToken)
    {
        var bytes = await DownloadClient.Shared.DownloadBytesAutoAsync(
            new[] { VersionListUrl },
            DownloadMirror.Official,
            cancellationToken: cancellationToken);

        var versions = Parse(bytes);
        TryWriteCache(bytes);
        return versions;
    }

    /// <summary>本地缓存是否仍然新鲜（24 小时内）。</summary>
    public static bool HasFreshCache => TryReadCache(out _);

    private static List<OptiFineVersion> Parse(byte[] bytes)
    {
        var versions = new List<OptiFineVersion>();

        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return versions;

        foreach (var entry in document.RootElement.EnumerateArray())
        {
            var mc = String(entry, "mcversion");
            var type = String(entry, "type");
            var patch = String(entry, "patch");
            if (string.IsNullOrWhiteSpace(mc) ||
                string.IsNullOrWhiteSpace(type) ||
                string.IsNullOrWhiteSpace(patch))
            {
                continue;
            }

            var fileName = String(entry, "filename") ??
                           $"OptiFine_{mc}_{type}_{patch}.jar";

            versions.Add(new OptiFineVersion(mc, type, patch, fileName, String(entry, "forge")));
        }

        return versions;
    }

    private static string? String(JsonElement entry, string property)
        => entry.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public static bool TryReadCache(out IReadOnlyList<OptiFineVersion> versions, bool ignoreFreshness = false)
    {
        versions = Array.Empty<OptiFineVersion>();

        try
        {
            var info = new FileInfo(CachePath);
            if (!info.Exists) return false;
            if (!ignoreFreshness && DateTime.UtcNow - info.LastWriteTimeUtc > Freshness) return false;

            versions = Parse(File.ReadAllBytes(CachePath));
            return versions.Count > 0;
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"读取 OptiFine 版本缓存失败：{exception.Message}");
            return false;
        }
    }

    private static void TryWriteCache(byte[] bytes)
    {
        try
        {
            var directory = Path.GetDirectoryName(CachePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllBytes(CachePath, bytes);
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"写入 OptiFine 版本缓存失败：{exception.Message}");
        }
    }

    /// <summary>BMCLAPI 下载地址；1.8 / 1.9 需要补成 1.8.0 / 1.9.0。</summary>
    public static string BuildDownloadUrl(OptiFineVersion version)
    {
        var mc = version.McVersion switch
        {
            "1.8" => "1.8.0",
            "1.9" => "1.9.0",
            _ => version.McVersion,
        };

        return $"https://bmclapi2.bangbang93.com/optifine/{Uri.EscapeDataString(mc)}/" +
               $"{Uri.EscapeDataString(version.Type)}/{Uri.EscapeDataString(version.Patch)}";
    }

    /// <summary>
    /// 判断某个 OptiFine 版本能否与指定 Forge 版本一起使用。
    /// 规则与 PCL 一致：<c>Forge N/A</c> 不兼容；没有 forge 字段视为不限；
    /// 带点号的版本号要求完整相等，纯数字则只比较 Forge 版本的最后一段。
    /// </summary>
    public static bool IsCompatibleWithForge(OptiFineVersion version, string? forgeVersion)
    {
        var raw = version.ForgeVersion?.Trim();
        if (string.IsNullOrWhiteSpace(raw)) return true;

        if (raw.Contains("N/A", StringComparison.OrdinalIgnoreCase) ||
            raw.Contains("NeoForge", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var required = raw
            .Replace("Forge", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim()
            .TrimStart('#');

        if (required.Length == 0) return true;
        if (string.IsNullOrWhiteSpace(forgeVersion)) return false;

        var actual = forgeVersion.Trim();
        if (required.Contains('.'))
            return string.Equals(actual, required, StringComparison.OrdinalIgnoreCase);

        var segments = actual.Split('.');
        return segments.Length > 0 &&
               string.Equals(segments[segments.Length - 1], required, StringComparison.OrdinalIgnoreCase);
    }
}
