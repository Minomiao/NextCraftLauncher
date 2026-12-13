using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NextCraftLauncher.Core.Java;
using NextCraftLauncher.Core.Logging;
using NextCraftLauncher.Core.Minecraft;
using NextCraftLauncher.Core.Util;
using NextCraftLauncher.Download.Loaders;
using NextCraftLauncher.Download.Minecraft;

namespace NextCraftLauncher.ViewModels;

public sealed class OptiFineVersionItemViewModel
{
    public OptiFineVersionItemViewModel(OptiFineVersion version) => Version = version;

    public OptiFineVersion Version { get; }

    public string DisplayName => Version.DisplayName;

    public string InstanceName => Version.InstanceName;

    public bool IsPreview => Version.IsPreview;
}

public partial class MainViewModel
{
    private string? _optiFineLoadedVersion;

    public ObservableCollection<OptiFineVersionItemViewModel> OptiFineVersions { get; } = new();

    [ObservableProperty] private OptiFineVersionItemViewModel? _selectedOptiFineVersion;
    [ObservableProperty] private bool _isOptiFineLoading;
    [ObservableProperty] private string _optiFineStatus = "正在获取 OptiFine 版本…";

    public bool CanInstallOptiFine =>
        SelectedOptiFineVersion is not null &&
        !IsOptiFineLoading &&
        VersionNaming.Normalize(ShaderVersionName).Length > 0;

    public string OptiFineSelectionSummary => SelectedOptiFineVersion?.DisplayName ?? string.Empty;

    partial void OnSelectedOptiFineVersionChanged(OptiFineVersionItemViewModel? value)
    {
        OnPropertyChanged(nameof(CanInstallOptiFine));
        OnPropertyChanged(nameof(OptiFineSelectionSummary));
        RefreshShaderVersionName();
    }

    partial void OnIsOptiFineLoadingChanged(bool value)
        => OnPropertyChanged(nameof(CanInstallOptiFine));

    /// <summary>切到「光影」分页时按当前游戏版本加载 OptiFine 版本列表。</summary>
    private async Task LoadOptiFineVersionsAsync()
    {
        var minecraftVersion = SelectedRemoteVersion?.Id;
        if (string.IsNullOrWhiteSpace(minecraftVersion)) return;
        if (_optiFineLoadedVersion == minecraftVersion) return;
        _optiFineLoadedVersion = minecraftVersion;

        IsOptiFineLoading = true;
        OptiFineStatus = "正在获取 OptiFine 版本…";

        try
        {
            var all = await OptiFineCatalog.LoadAsync(_lifetime.Token);
            if (!string.Equals(SelectedRemoteVersion?.Id, minecraftVersion, StringComparison.OrdinalIgnoreCase))
                return;

            var items = all
                .Where(version => string.Equals(
                    version.McVersion, minecraftVersion, StringComparison.OrdinalIgnoreCase))
                .OrderBy(version => version.IsPreview)
                .ThenByDescending(version => version.Type + version.Patch, NaturalStringComparer.Instance)
                .Select(version => new OptiFineVersionItemViewModel(version))
                .ToList();

            OptiFineVersions.Clear();
            foreach (var item in items) OptiFineVersions.Add(item);

            SelectedOptiFineVersion = OptiFineVersions.FirstOrDefault();
            OptiFineStatus = OptiFineVersions.Count == 0
                ? $"OptiFine 没有 {minecraftVersion} 的可用版本"
                : $"共 {OptiFineVersions.Count} 个版本";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            _optiFineLoadedVersion = null;
            OptiFineStatus = "获取 OptiFine 版本失败：" + exception.Message;
            LauncherLog.Warn($"获取 OptiFine 版本失败：{exception.Message}");
        }
        finally
        {
            IsOptiFineLoading = false;
        }
    }

    [RelayCommand]
    private async Task InstallOptiFineAsync()
    {
        if (SelectedRemoteVersion is not { } item ||
            SelectedOptiFineVersion is not { } selected ||
            IsBusy || IsLaunching)
        {
            return;
        }

        var version = selected.Version;
        var instanceName = VersionNaming.Normalize(ShaderVersionName);
        if (instanceName.Length == 0)
        {
            ShowNotice("无法安装", "请先填写版本名。");
            return;
        }

        if (HasDuplicateShaderVersionName ||
            Directory.Exists(Path.Combine(MinecraftDirectory, "versions", instanceName)))
        {
            ShowNotice("无法安装", $"版本 “{instanceName}” 已存在。");
            return;
        }

        var task = TryCreateTask(instanceName, DownloadTaskKind.Version, item.Id);
        if (task is null) return;

        AddVersionSteps(task);
        task.StatusText = "正在准备安装...";

        CurrentPage = AppPage.Download;
        EnterTaskSection(leaveVersionDetail: true);
        Status = $"正在安装 OptiFine {selected.DisplayName}...";
        LauncherLog.Info($"开始安装 OptiFine {selected.DisplayName} → {instanceName}");

        const double vanillaPhase = 55.0;
        var installerRunning = false;
        var stage = MinecraftDownloadStage.Preparing;

        var creepTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        creepTimer.Tick += (_, _) =>
        {
            if (!installerRunning || task.Percent >= 97) return;
            task.Percent = Math.Min(97, task.Percent + Math.Max(0.4, (97 - task.Percent) * 0.06));
            NotifyDownloadStats();
        };
        creepTimer.Start();

        try
        {
            var lastVanillaTicks = 0L;
            var vanillaProgress = new Progress<MinecraftVersionDownloadProgress>(report =>
            {
                if (report.Stage == MinecraftDownloadStage.Preparing && report.CompletedFiles == 0)
                {
                    task.StatusText = $"正在获取{report.CurrentFile}…";
                    return;
                }

                var now = Environment.TickCount64;
                if (stage != report.Stage)
                {
                    stage = report.Stage;
                    ApplyVersionStage(task, stage);
                }

                if (report.Percent is double percent)
                {
                    var mapped = percent * vanillaPhase / 100.0;
                    if (mapped > task.Percent) task.Percent = Math.Min(mapped, 99);
                }

                if (report.BytesDownloaded > 0)
                    task.SpeedMeter.Feed(report.BytesDownloaded);

                if (now - lastVanillaTicks >= 100)
                {
                    lastVanillaTicks = now;
                    task.StatusText = report.TotalFiles > 0
                        ? $"正在下载原版文件 {report.CompletedFiles}/{report.TotalFiles}..."
                        : "正在下载原版文件...";
                    Status = task.StatusText;
                    NotifyDownloadStats();
                }
            });

            await Task.Run(
                () => MinecraftVersionDownloader.DownloadAsync(
                    MinecraftDirectory,
                    item.Entry,
                    vanillaProgress,
                    new MinecraftVersionDownloadOptions { Mirror = ResolveGameMirror() },
                    task.Token),
                task.Token);

            task.SpeedMeter.Reset();
            NotifyDownloadStats();

            var installerPath = await OptiFineInstaller.EnsureInstallerAsync(
                version,
                new Progress<LoaderInstallProgress>(report =>
                {
                    if (report.Percent is double percent)
                    {
                        var mapped = vanillaPhase + percent * 15 / 100.0;
                        if (mapped > task.Percent) task.Percent = Math.Min(mapped, 99);
                    }

                    if (report.BytesDownloaded is long bytes)
                        task.SpeedMeter.Feed(bytes);

                    task.StatusText = report.Text;
                    Status = report.Text;
                    NotifyDownloadStats();
                }),
                task.Token);

            string? javaPath = null;
            var javaMajor = 0;

            if (OptiFineInstaller.NeedsInstaller(item.Id))
            {
                var requiredJava = OptiFineInstaller.ReadRequiredJavaMajor(installerPath);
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
                        $"未找到可运行 OptiFine 安装器的 Java（需要 Java {requiredJava}+）。");
                }

                javaPath = java.Path;
                javaMajor = java.MajorVersion;
                installerRunning = true;
            }

            var lastInstallTicks = 0L;
            var installProgress = new Progress<LoaderInstallProgress>(report =>
            {
                var now = Environment.TickCount64;
                if (report.Percent is null && now - lastInstallTicks < 100) return;
                lastInstallTicks = now;

                if (stage != report.Stage)
                {
                    stage = report.Stage;
                    ApplyVersionStage(task, stage);
                }

                if (report.Percent is double percent)
                {
                    installerRunning = false;
                    var mapped = 70 + percent * 28 / 100.0;
                    if (mapped > task.Percent) task.Percent = Math.Min(mapped, 99);
                }
                else
                {
                    installerRunning = true;
                    task.SpeedMeter.Reset();
                }

                if (report.BytesDownloaded is long bytes)
                    task.SpeedMeter.Feed(bytes);

                task.IsIndeterminate = false;
                task.StatusText = report.Text;
                Status = report.Text;
                NotifyDownloadStats();
            });

            var lastLogTicks = 0L;
            var installLog = new Progress<string>(line =>
            {
                var now = Environment.TickCount64;
                if (now - lastLogTicks < 200) return;
                lastLogTicks = now;

                task.StatusText = line;
                Status = line;
            });

            var result = await Task.Run(
                () => OptiFineInstaller.InstallAsync(
                    MinecraftDirectory,
                    item.Id,
                    version,
                    installerPath,
                    new OptiFineInstallOptions
                    {
                        VersionName = instanceName,
                        JavaPath = javaPath ?? string.Empty,
                        JavaMajor = javaMajor,
                        Progress = installProgress,
                        Log = installLog,
                    },
                    task.Token),
                task.Token);

            installerRunning = false;

            task.Percent = 99;
            NotifyDownloadStats();

            await RefreshCoreAsync(refreshJava: false);

            var local = Versions.FirstOrDefault(installed =>
                string.Equals(installed.Id, result.VersionId, StringComparison.OrdinalIgnoreCase));
            if (local is not null) SelectedVersion = local;

            UpdateRemoteInstalledStatus();
            OnPropertyChanged(nameof(HasDuplicateShaderVersionName));
            task.Percent = 100;
            FinishTask(task, DownloadTaskState.Completed, $"OptiFine {selected.DisplayName} 安装完成");
            Status = $"OptiFine {selected.DisplayName} 安装完成";
            LauncherLog.Info($"OptiFine {selected.DisplayName} 安装完成 → {result.VersionId}");
        }
        catch (OperationCanceledException)
        {
            Status = "OptiFine 安装已取消";
            LauncherLog.Warn($"OptiFine {selected.DisplayName} 安装已取消");
            FinishTask(task, DownloadTaskState.Canceled, "安装已取消");
        }
        catch (Exception exception)
        {
            Status = "OptiFine 安装失败";
            LauncherLog.Error($"OptiFine {selected.DisplayName} 安装失败", exception);
            ShowDownloadError($"安装 OptiFine {selected.DisplayName}", exception);
            FinishTask(task, DownloadTaskState.Failed, "安装失败");
        }
        finally
        {
            creepTimer.Stop();
        }
    }
}
