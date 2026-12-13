using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NextCraftLauncher.Core.Java;
using NextCraftLauncher.Core.Logging;
using NextCraftLauncher.Core.Minecraft;
using NextCraftLauncher.Core.Settings;
using NextCraftLauncher.Download;
using NextCraftLauncher.Download.Loaders;
using NextCraftLauncher.Download.Minecraft;
using NextCraftLauncher.Download.Modpacks;
using NextCraftLauncher.Download.Mods;

namespace NextCraftLauncher.ViewModels;

public partial class MainViewModel
{
    // 整合包安装的进度节流：阶段切换一定刷新，其它按时间合并。
    private ModpackInstallStage _modpackStage = ModpackInstallStage.ReadingIndex;
    private long _modpackLastTicks;
    private long _modpackLastBytes;

    /// <summary>
    /// 安装整合包：下载并解析 .mrpack，按包内声明的版本 / 加载器造一个隔离的新版本，
    /// 再把包内文件和 overrides 铺进去。
    /// </summary>
    private async Task InstallModpackAsync(ModVersionItemViewModel item)
    {
        if (IsBusy || IsLaunching) return;

        var version = item.Version;
        var projectName = SelectedModProject?.Project.Name ?? item.Title;
        var desiredName = UniqueVersionName(ModpackBaseName(item));

        var task = TryCreateTask(desiredName, DownloadTaskKind.Version, $"modpack:{version.Platform}:{version.Id}");
        if (task is null) return;

        AddModpackSteps(task);
        _modpackStage = ModpackInstallStage.ReadingIndex;
        _modpackLastBytes = 0;
        ApplyModpackStage(task, ModpackInstallStage.ReadingIndex);
        task.StatusText = "正在下载整合包…";

        CurrentPage = AppPage.Download;
        EnterTaskSection(leaveVersionDetail: true);
        Status = $"正在安装整合包：{projectName}";
        LauncherLog.Info($"开始安装整合包 {projectName} {version.VersionNumber} → {desiredName}");

        var versionDirectory = Path.Combine(MinecraftDirectory, "versions", desiredName);
        var directoryExisted = Directory.Exists(versionDirectory);

        try
        {
            var packPath = ModpackCachePath(version);
            var packProgress = new Progress<DownloadProgress>(report =>
            {
                if (report.Percent is double percent)
                    task.StatusText = $"正在下载整合包 {percent:0}%";

                if (report.BytesReceived > 0)
                    task.FeedSpeed(report.BytesReceived);

                NotifyDownloadStats();
            });

            await Task.Run(
                () => DownloadClient.Shared.DownloadFileAsync(
                    version.DownloadUrls,
                    packPath,
                    version.Sha1,
                    version.Size > 0 ? version.Size : null,
                    packProgress,
                    task.Token,
                    DownloadTuningPresets.Content),
                task.Token);

            var index = await Task.Run(() => ModpackIndexReader.Read(packPath), task.Token);

            // 整合包本体下完，重新计量后面的阶段。
            task.ResetSpeed();
            _modpackLastBytes = 0;

            if (index.Loader is { } loader && loader is not ("fabric" or "forge" or "neoforge"))
                throw new InvalidOperationException($"该整合包需要 {loader}，暂不支持安装。");

            var entry = await ResolveVanillaEntryAsync(index.MinecraftVersion, task.Token);
            if (entry is null)
                throw new InvalidOperationException($"版本清单里没有 Minecraft {index.MinecraftVersion}。");

            var progress = new Progress<ModpackInstallProgress>(report => ApplyModpackProgress(task, report));
            var log = new Progress<string>(line => task.StatusText = line);

            await Task.Run(
                () => ModpackInstaller.DownloadVanillaAsync(
                    MinecraftDirectory,
                    entry,
                    desiredName,
                    ResolveGameMirror(),
                    progress,
                    task.Token),
                task.Token);

            string? javaPath = null;
            var javaMajor = 0;

            if (index.Loader is "forge" or "neoforge")
            {
                // 原版 json 现在就在目标版本目录里，用它的 javaVersion 选安装器用的 Java。
                var requiredJava = ReadRequiredJavaMajor(desiredName, index.Loader);
                var runtimes = JavaRuntimes.Count > 0
                    ? (IEnumerable<JavaRuntime>)JavaRuntimes
                    : await JavaLocator.DiscoverAsync(
                        MinecraftDirectory, _settings.JavaPath, task.Token);

                var java = SelectedJava is not null && SelectedJava.MajorVersion >= requiredJava
                    ? SelectedJava
                    : JavaLocator.SelectBest(runtimes, requiredJava);

                if (java is null)
                {
                    throw new InvalidOperationException(
                        $"未找到可运行 {index.Loader} 安装器的 Java（需要 Java {requiredJava}+）。");
                }

                javaPath = java.Path;
                javaMajor = java.MajorVersion;
            }

            var result = await Task.Run(
                () => ModpackInstaller.InstallAsync(
                    MinecraftDirectory,
                    index,
                    packPath,
                    new ModpackInstallOptions
                    {
                        VersionName = desiredName,
                        LoaderMirror = index.Loader is { } loaderKey
                            ? ResolveLoaderMirror(loaderKey)
                            : DownloadMirror.Automatic,
                        JavaPath = javaPath,
                        JavaMajor = javaMajor,
                        Progress = progress,
                        Log = log,
                    },
                    task.Token),
                task.Token);

            await RefreshCoreAsync(refreshJava: false);

            var local = Versions.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, result.VersionId, StringComparison.OrdinalIgnoreCase));
            if (local is not null) SelectedVersion = local;

            task.Percent = 100;
            FinishTask(task, DownloadTaskState.Completed, "整合包安装完成");
            Status = $"{projectName} 安装完成";
            LauncherLog.Info($"整合包安装完成 → {result.VersionId}");
        }
        catch (OperationCanceledException)
        {
            FinishTask(task, DownloadTaskState.Canceled, "安装已取消");
            if (!directoryExisted) TryDeleteDirectory(versionDirectory);
        }
        catch (Exception exception)
        {
            LauncherLog.Error($"安装整合包失败：{projectName}", exception);
            ShowDownloadError("安装整合包", exception);
            FinishTask(task, DownloadTaskState.Failed, "安装失败");
            if (!directoryExisted) TryDeleteDirectory(versionDirectory);
        }
    }

    /// <summary>整合包版本名：项目名 + 包版本号；不会与已有目录重名。</summary>
    private string ModpackBaseName(ModVersionItemViewModel item)
    {
        var project = SelectedModProject?.Project.Name ?? ModDetailTitle;
        var label = item.Version.VersionNumber ?? item.Version.Name;
        return string.IsNullOrWhiteSpace(label) ? project : $"{project} {label}";
    }

    private string UniqueVersionName(string baseName)
    {
        var name = VersionNaming.Normalize(baseName);
        if (name.Length == 0) name = "整合包";

        var candidate = name;
        var suffix = 2;
        while (Directory.Exists(Path.Combine(MinecraftDirectory, "versions", candidate)))
            candidate = $"{name} ({suffix++})";

        return candidate;
    }

    /// <summary>整合包原文件缓存：NCL/cache/modpacks/{项目}/{版本}.mrpack。</summary>
    private static string ModpackCachePath(ModVersion version)
        => Path.Combine(
            AppSettings.DataDirectory,
            "cache",
            "modpacks",
            SanitizeModFileName(version.ProjectId),
            SanitizeModFileName(version.Id) + ".mrpack");

    /// <summary>按包内声明的 MC 版本找清单条目；网络清单拿不到时退回磁盘缓存。</summary>
    private async Task<MinecraftVersionEntry?> ResolveVanillaEntryAsync(
        string versionId,
        CancellationToken cancellationToken)
    {
        await EnsureRemoteVersionsLoadedAsync();

        var entry = _allRemoteVersions
            .FirstOrDefault(candidate => string.Equals(candidate.Id, versionId, StringComparison.OrdinalIgnoreCase))
            ?.Entry;
        if (entry is not null) return entry;

        if (cancellationToken.IsCancellationRequested) return null;

        return MinecraftVersionCatalog.TryLoadCached()?.Versions
            .FirstOrDefault(candidate => string.Equals(candidate.Id, versionId, StringComparison.OrdinalIgnoreCase));
    }

    private static void AddModpackSteps(DownloadTaskViewModel task)
    {
        task.AddStep("读取整合包");
        task.AddStep("游戏与加载器");
        task.AddStep("下载内容");
        task.AddStep("写入配置");
    }

    private static void ApplyModpackStage(DownloadTaskViewModel task, ModpackInstallStage stage)
    {
        if (task.Steps.Count < 4) return;

        var (read, game, files, config) = (task.Steps[0], task.Steps[1], task.Steps[2], task.Steps[3]);

        switch (stage)
        {
            case ModpackInstallStage.ReadingIndex:
                read.SetState(DownloadStepState.Active, "…");
                game.SetState(DownloadStepState.Pending);
                files.SetState(DownloadStepState.Pending);
                config.SetState(DownloadStepState.Pending);
                break;

            case ModpackInstallStage.Game:
            case ModpackInstallStage.Loader:
                read.SetState(DownloadStepState.Done);
                if (game.State != DownloadStepState.Active)
                    game.SetState(DownloadStepState.Active, "…");
                files.SetState(DownloadStepState.Pending);
                config.SetState(DownloadStepState.Pending);
                break;

            case ModpackInstallStage.Files:
                read.SetState(DownloadStepState.Done);
                game.SetState(DownloadStepState.Done);
                if (files.State != DownloadStepState.Active)
                    files.SetState(DownloadStepState.Active, "…");
                config.SetState(DownloadStepState.Pending);
                break;

            case ModpackInstallStage.Overrides:
            case ModpackInstallStage.Finalizing:
                read.SetState(DownloadStepState.Done);
                game.SetState(DownloadStepState.Done);
                files.SetState(DownloadStepState.Done);
                if (config.State != DownloadStepState.Active)
                    config.SetState(DownloadStepState.Active, "…");
                break;
        }
    }

    private void ApplyModpackProgress(DownloadTaskViewModel task, ModpackInstallProgress report)
    {
        var now = Environment.TickCount64;
        var stageChanged = _modpackStage != report.Stage;

        if (!stageChanged && now - _modpackLastTicks < 100) return;
        _modpackLastTicks = now;

        if (stageChanged)
        {
            _modpackStage = report.Stage;
            _modpackLastBytes = 0;
            ApplyModpackStage(task, report.Stage);
        }

        if (report.Stage == ModpackInstallStage.Files)
        {
            // 文件阶段用所有文件的累计字节，进度和速度都按真实下载量走。
            if (report.CompletedBytes > 0)
                task.FeedSpeed(report.CompletedBytes);
        }
        else if (report.BytesDownloaded is long bytes && bytes > 0)
        {
            // 加载器阶段的字节按阶段重置，倒退时重新计量。
            if (bytes < _modpackLastBytes) task.ResetSpeed();
            task.FeedSpeed(bytes);
            _modpackLastBytes = bytes;
        }

        task.IsIndeterminate = report.Stage == ModpackInstallStage.Loader && report.Percent is null;

        task.StatusText = report.Stage switch
        {
            ModpackInstallStage.Game => report.TotalFiles > 0
                ? $"正在下载游戏文件 {report.CompletedFiles}/{report.TotalFiles}…"
                : "正在下载游戏文件…",
            ModpackInstallStage.Loader => string.IsNullOrWhiteSpace(report.Text)
                ? "正在安装加载器…"
                : report.Text,
            ModpackInstallStage.Files => FilesStatusText(report, task),
            ModpackInstallStage.Overrides => "正在解压覆盖文件…",
            _ => "正在写入配置…",
        };

        if (report.Percent is double percent)
        {
            var (floor, span) = report.Stage switch
            {
                ModpackInstallStage.Game => (0.0, 55.0),
                ModpackInstallStage.Loader => (55.0, 15.0),
                ModpackInstallStage.Files => (70.0, 25.0),
                ModpackInstallStage.Overrides => (95.0, 4.0),
                _ => (99.0, 1.0),
            };

            var mapped = floor + percent * span / 100.0;
            if (mapped > task.Percent) task.Percent = Math.Min(mapped, 99);
        }

        NotifyDownloadStats();
    }

    private static string FilesStatusText(ModpackInstallProgress report, DownloadTaskViewModel task)
    {
        var parts = new List<string>();

        parts.Add(report.TotalFiles > 0
            ? $"正在下载内容 {report.CompletedFiles}/{report.TotalFiles}"
            : "正在下载内容");

        if (report.TotalBytes > 0)
            parts.Add($"{report.CompletedBytes / 1048576.0:0.0} / {report.TotalBytes / 1048576.0:0.0} MB");

        if (task.HasSpeed)
            parts.Add(task.SpeedText);

        return string.Join(" · ", parts);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"清理未完成的整合包版本失败：{exception.Message}");
        }
    }
}
