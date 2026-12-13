using System.IO.Compression;
using NextCraftLauncher.Core.Logging;
using NextCraftLauncher.Core.Minecraft;
using NextCraftLauncher.Core.Settings;
using NextCraftLauncher.Download.Loaders;
using NextCraftLauncher.Download.Minecraft;
using NextCraftLauncher.Download.Mods;

namespace NextCraftLauncher.Download.Modpacks;

/// <summary>整合包安装的阶段，界面据此推进任务卡上的步骤。</summary>
public enum ModpackInstallStage
{
    ReadingIndex,
    Game,
    Loader,
    Files,
    Overrides,
    Finalizing,
}

/// <summary>整合包安装进度。</summary>
public sealed record ModpackInstallProgress(
    ModpackInstallStage Stage,
    string? Text = null,
    int CompletedFiles = 0,
    int TotalFiles = 0,
    double? Percent = null,
    long? BytesDownloaded = null);

public sealed class ModpackInstallOptions
{
    /// <summary>新版本的目录名（已规范化）。</summary>
    public string VersionName { get; init; } = string.Empty;

    public DownloadMirror LoaderMirror { get; init; } = DownloadMirror.Automatic;

    public string? JavaPath { get; init; }

    public int JavaMajor { get; init; }

    public IProgress<ModpackInstallProgress>? Progress { get; init; }

    public IProgress<string>? Log { get; init; }
}

/// <summary>
/// 把 Modrinth 整合包装成一个隔离的新版本：
/// 原版文件 → 加载器 → 整合包文件 → overrides。
/// </summary>
public static class ModpackInstaller
{
    /// <summary>同时下载的整合包文件数；再多由全局连接预算统一节流。</summary>
    private const int MaxConcurrentFiles = 16;

    private static readonly string[] OverridePrefixes = { "overrides/", "client-overrides/" };

    /// <summary>下载原版文件到 <c>versions/{versionName}</c>，与加载器安装共用同一个目录。</summary>
    public static async Task DownloadVanillaAsync(
        string minecraftDirectory,
        MinecraftVersionEntry entry,
        string versionName,
        DownloadMirror mirror,
        IProgress<ModpackInstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        var adapter = new ActionProgress<MinecraftVersionDownloadProgress>(report =>
            progress?.Report(new ModpackInstallProgress(
                ModpackInstallStage.Game,
                report.CurrentFile,
                report.CompletedFiles,
                report.TotalFiles,
                report.Percent,
                report.BytesDownloaded)));

        await MinecraftVersionDownloader.DownloadAsync(
            minecraftDirectory,
            entry,
            adapter,
            new MinecraftVersionDownloadOptions
            {
                Mirror = mirror,
                TargetVersionId = versionName,
            },
            cancellationToken);
    }

    /// <summary>
    /// 在原版文件已经就位的前提下：装加载器、强制隔离、下载整合包文件、解压覆盖文件。
    /// </summary>
    public static async Task<LoaderInstallResult> InstallAsync(
        string minecraftDirectory,
        ModpackIndex index,
        string packFilePath,
        ModpackInstallOptions options,
        CancellationToken cancellationToken)
    {
        var versionName = VersionNaming.Normalize(options.VersionName);
        if (versionName.Length == 0)
            throw new InvalidOperationException("版本名不能为空。");

        if (index.Loader is { } loader)
        {
            if (loader is not ("fabric" or "forge" or "neoforge"))
                throw new InvalidOperationException($"该整合包需要 {loader}，暂不支持安装。");

            if (string.IsNullOrWhiteSpace(index.LoaderVersion))
                throw new InvalidOperationException("整合包没有声明加载器版本。");

            var loaderProgress = new ActionProgress<LoaderInstallProgress>(report =>
                options.Progress?.Report(new ModpackInstallProgress(
                    ModpackInstallStage.Loader,
                    report.Text,
                    Percent: report.Percent,
                    BytesDownloaded: report.BytesDownloaded)));

            var log = options.Log is null
                ? null
                : new ActionProgress<string>(line => options.Log.Report(line));

            await LoaderInstaller.InstallAsync(
                minecraftDirectory,
                index.MinecraftVersion,
                loader,
                index.LoaderVersion!,
                new LoaderInstallOptions
                {
                    VersionName = versionName,
                    IsolateVersion = true,
                    Mirror = options.LoaderMirror,
                    JavaPath = options.JavaPath,
                    JavaMajor = options.JavaMajor,
                    Progress = loaderProgress,
                    Log = log,
                },
                cancellationToken);
        }

        var versionDirectory = Path.Combine(minecraftDirectory, "versions", versionName);
        Directory.CreateDirectory(versionDirectory);

        // 整合包必须隔离：覆盖文件与 Mod 都写进版本目录，不能污染游戏根目录。
        VersionIsolationDetector.SetIsolation(minecraftDirectory, versionName, true);

        await DownloadFilesAsync(versionDirectory, index.Files, options, cancellationToken);
        ExtractOverrides(packFilePath, versionDirectory, options.Progress, cancellationToken);

        options.Progress?.Report(new ModpackInstallProgress(
            ModpackInstallStage.Finalizing, "写入整合包配置", Percent: 100));

        return new LoaderInstallResult(versionName, versionDirectory);
    }

    private static async Task DownloadFilesAsync(
        string versionDirectory,
        IReadOnlyList<ModpackFile> files,
        ModpackInstallOptions options,
        CancellationToken cancellationToken)
    {
        if (files.Count == 0) return;

        Directory.CreateDirectory(versionDirectory);

        var completed = 0;
        using var gate = new SemaphoreSlim(Math.Min(MaxConcurrentFiles, Math.Max(1, files.Count)));

        var tasks = files
            // 大文件先下：它们最耗连接，先占住预算，避免最后才开导致拖尾。
            .OrderByDescending(file => file.Size)
            .Select(async file =>
            {
                await gate.WaitAsync(cancellationToken);
                try
                {
                    var target = ResolvePath(versionDirectory, file.Path)
                                 ?? throw new InvalidDataException($"整合包文件路径不合法：{file.Path}");

                var urls = file.DownloadUrls
                    .SelectMany(ModDownloadUrlResolver.Build)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var lastReportTicks = 0L;
                var progress = new ActionProgress<DownloadProgress>(report =>
                {
                    var now = Environment.TickCount64;
                    if (now - lastReportTicks < 100) return;
                    lastReportTicks = now;

                    options.Progress?.Report(new ModpackInstallProgress(
                        ModpackInstallStage.Files,
                        Path.GetFileName(file.Path),
                        Volatile.Read(ref completed),
                        files.Count,
                        BytesDownloaded: report.BytesReceived));
                });

                await DownloadClient.Shared.DownloadFileAsync(
                    urls,
                    target,
                    file.Sha1,
                    file.Size > 0 ? file.Size : null,
                    progress,
                    cancellationToken,
                    DownloadTuningPresets.Content);

                var done = Interlocked.Increment(ref completed);
                options.Progress?.Report(new ModpackInstallProgress(
                    ModpackInstallStage.Files,
                    file.Path,
                    done,
                    files.Count,
                    done * 100.0 / files.Count));
            }
            finally
            {
                gate.Release();
            }
        }).ToList();

        await Task.WhenAll(tasks);
    }

    private static void ExtractOverrides(
        string packFilePath,
        string versionDirectory,
        IProgress<ModpackInstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var archive = ZipFile.OpenRead(packFilePath);

        progress?.Report(new ModpackInstallProgress(
            ModpackInstallStage.Overrides, "正在解压覆盖文件"));

        // overrides 先铺，client-overrides 覆盖在它上面。
        foreach (var prefix in OverridePrefixes)
        {
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var name = entry.FullName.Replace('\\', '/');
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

                var relative = name[prefix.Length..];
                if (relative.Length == 0) continue;

                var target = ResolvePath(versionDirectory, relative);
                if (target is null) continue;

                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                var parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                entry.ExtractToFile(target, overwrite: true);
            }
        }
    }

    /// <summary>把相对路径拼到版本目录下；越界的路径（zip slip）返回 null。</summary>
    private static string? ResolvePath(string root, string relativePath)
    {
        var rootFull = Path.GetFullPath(root);
        var combined = Path.GetFullPath(Path.Combine(
            rootFull, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        return combined.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? combined
            : null;
    }

    /// <summary>把回调直接当 <see cref="IProgress{T}"/> 用；调用方的 Progress 自己负责切回 UI 线程。</summary>
    private sealed class ActionProgress<T> : IProgress<T>
    {
        private readonly Action<T> _report;

        public ActionProgress(Action<T> report) => _report = report;

        public void Report(T value) => _report(value);
    }
}
