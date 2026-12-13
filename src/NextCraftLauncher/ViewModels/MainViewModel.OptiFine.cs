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
    private List<OptiFineVersionItemViewModel> _allOptiFineVersions = new();
    private bool _updatingOptiFineSelection;
    private bool _refreshingCrossLoaderFilter;

    public ObservableCollection<OptiFineVersionItemViewModel> OptiFineVersions { get; } = new();

    [ObservableProperty] private OptiFineVersionItemViewModel? _selectedOptiFineVersion;
    [ObservableProperty] private bool _isOptiFineLoading;
    [ObservableProperty] private string _optiFineStatus = "正在获取 OptiFine 版本…";

    /// <summary>选中的 OptiFine 与加载器页的 Forge 版本是否构成可安装组合。</summary>
    public bool IsOptiFineForgePair =>
        SelectedOptiFineVersion is { } selected &&
        string.Equals(_selectedLoaderKey, "forge", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(_selectedLoaderVersion) &&
        OptiFineCatalog.IsCompatibleWithForge(selected.Version, _selectedLoaderVersion);

    public bool CanInstallOptiFine =>
        SelectedOptiFineVersion is not null &&
        !IsOptiFineLoading &&
        VersionNaming.Normalize(VersionName).Length > 0;

    public string OptiFineSelectionSummary => SelectedOptiFineVersion?.DisplayName ?? string.Empty;

    partial void OnSelectedOptiFineVersionChanged(OptiFineVersionItemViewModel? value)
    {
        OnPropertyChanged(nameof(CanInstallOptiFine));
        OnPropertyChanged(nameof(OptiFineSelectionSummary));
        OnPropertyChanged(nameof(IsOptiFineForgePair));
        OnPropertyChanged(nameof(ShaderPrimaryActionText));
        OnPropertyChanged(nameof(CanInstallShader));
        OnPropertyChanged(nameof(DownloadIconName));

        if (_updatingOptiFineSelection || _selectingShaderRow) return;

        UpdateOptiFineGroupSelection();
        RefreshCrossLoaderFilter();
        RefreshDefaultVersionName();
        NotifyPrimaryDownloadChanged();
    }

    /// <summary>把 OptiFine 选中状态同步到分组标题与行高亮。</summary>
    private void UpdateOptiFineGroupSelection()
    {
        var group = ShaderGroups.FirstOrDefault(candidate =>
            string.Equals(candidate.Key, "optifine", StringComparison.Ordinal));
        if (group is null) return;

        group.SelectedVersionText = SelectedOptiFineVersion?.DisplayName;

        foreach (var version in group.Versions)
        {
            version.IsSelected = SelectedOptiFineVersion is { } selected &&
                                 string.Equals(version.Key, selected.Version.InstanceName, StringComparison.Ordinal);
        }

        RebuildShaderVersionRows();
    }

    partial void OnIsOptiFineLoadingChanged(bool value)
    {
        var group = ShaderGroups.FirstOrDefault(candidate =>
            string.Equals(candidate.Key, "optifine", StringComparison.Ordinal));
        if (group is not null)
        {
            group.IsLoading = value;
            RebuildShaderVersionRows();
        }

        OnPropertyChanged(nameof(CanInstallOptiFine));
        OnPropertyChanged(nameof(CanInstallShader));
        NotifyPrimaryDownloadChanged();
    }

    private void SetSelectedOptiFineVersion(OptiFineVersionItemViewModel? value)
    {
        // OptiFine 不需要预先选定加载器，之前登记的自动选择作废。
        if (value is not null)
        {
            _pendingLoaderKey = null;
            _pendingFabricApi = false;
        }

        _updatingOptiFineSelection = true;
        try
        {
            SelectedOptiFineVersion = value;
        }
        finally
        {
            _updatingOptiFineSelection = false;
        }
    }

    private void ClearOptiFineState()
    {
        _optiFineLoadedVersion = null;
        _allOptiFineVersions = new List<OptiFineVersionItemViewModel>();
        OptiFineVersions.Clear();
        SetSelectedOptiFineVersion(null);
        OptiFineStatus = "正在获取 OptiFine 版本…";
    }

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
            // 1) 先用本地缓存（全版本一张表）填上，界面不用等网络。
            if (OptiFineCatalog.TryReadCache(out var cached))
            {
                ApplyOptiFineCatalog(cached, minecraftVersion);
                OptiFineStatus = "正在刷新 OptiFine 版本…";
            }

            // 2) 再联网刷新，结果写回缓存；列表没变化就不重建。
            var all = await OptiFineCatalog.RefreshAsync(_lifetime.Token);
            if (!string.Equals(SelectedRemoteVersion?.Id, minecraftVersion, StringComparison.OrdinalIgnoreCase))
                return;

            ApplyOptiFineCatalog(all, minecraftVersion);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"获取 OptiFine 版本失败：{exception.Message}");

            // 已经有缓存内容时继续用，只丢丢刷新结果。
            if (_allOptiFineVersions.Count > 0) return;

            _optiFineLoadedVersion = null;
            OptiFineStatus = "获取 OptiFine 版本失败：" + exception.Message;
            UpdateOptiFineGroupRows(Array.Empty<OptiFineVersionItemViewModel>(), OptiFineStatus);
        }
        finally
        {
            IsOptiFineLoading = false;
        }
    }

    /// <summary>把一份 OptiFine 版本表按当前游戏版本筛出来套到界面上；内容没变时跳过重建。</summary>
    private void ApplyOptiFineCatalog(IReadOnlyList<OptiFineVersion> all, string minecraftVersion)
    {
        var items = all
            .Where(version => string.Equals(
                version.McVersion, minecraftVersion, StringComparison.OrdinalIgnoreCase))
            .OrderBy(version => version.IsPreview)
            .ThenByDescending(version => version.Type + version.Patch, NaturalStringComparer.Instance)
            .Select(version => new OptiFineVersionItemViewModel(version))
            .ToList();

        if (SameOptiFineVersions(items, _allOptiFineVersions)) return;

        _allOptiFineVersions = items;
        RefreshCrossLoaderFilter();
    }

    private static bool SameOptiFineVersions(
        IReadOnlyList<OptiFineVersionItemViewModel> incoming,
        IReadOnlyList<OptiFineVersionItemViewModel> current)
    {
        if (incoming.Count != current.Count) return false;

        for (var index = 0; index < incoming.Count; index++)
        {
            if (!string.Equals(
                    incoming[index].Version.InstanceName,
                    current[index].Version.InstanceName,
                    StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>根据加载器页的选择重建 OptiFine 列表：Forge 只保留兼容版本，Fabric / NeoForge 直接不可用。</summary>
    private void RebuildOptiFineList()
    {
        if (_allOptiFineVersions.Count == 0)
        {
            OptiFineVersions.Clear();
            SetSelectedOptiFineVersion(null);
            OptiFineStatus = IsOptiFineLoading || _optiFineLoadedVersion is null
                ? "正在获取 OptiFine 版本…"
                : SelectedRemoteVersion is { } remote
                    ? $"OptiFine 没有 {remote.Id} 的可用版本"
                    : "OptiFine 没有可用版本";

            UpdateOptiFineGroupRows(Array.Empty<OptiFineVersionItemViewModel>(), OptiFineStatus);
            return;
        }

        List<OptiFineVersionItemViewModel> filtered;
        string status;

        if (string.Equals(_selectedLoaderKey, "neoforge", StringComparison.OrdinalIgnoreCase))
        {
            filtered = new List<OptiFineVersionItemViewModel>();
            status = "与 NeoForge 不兼容";
        }
        else if (string.Equals(_selectedLoaderKey, "fabric", StringComparison.OrdinalIgnoreCase))
        {
            filtered = new List<OptiFineVersionItemViewModel>();
            status = "与 Fabric 不兼容（需要 OptiFabric）";
        }
        else if (string.Equals(_selectedLoaderKey, "forge", StringComparison.OrdinalIgnoreCase) &&
                 !string.IsNullOrWhiteSpace(_selectedLoaderVersion))
        {
            filtered = _allOptiFineVersions
                .Where(item => OptiFineCatalog.IsCompatibleWithForge(item.Version, _selectedLoaderVersion))
                .ToList();

            status = filtered.Count == 0
                ? $"没有与 Forge {_selectedLoaderVersion} 兼容的版本"
                : $"{filtered.Count} 个兼容 Forge {_selectedLoaderVersion} 的版本";
        }
        else
        {
            filtered = _allOptiFineVersions;
            status = $"共 {_allOptiFineVersions.Count} 个版本";
        }

        var previous = SelectedOptiFineVersion;
        OptiFineVersions.Clear();
        foreach (var item in filtered) OptiFineVersions.Add(item);

        var target = previous is not null &&
                     filtered.Any(item => item.Version == previous.Version)
            ? filtered.First(item => item.Version == previous.Version)
            : null;

        SetSelectedOptiFineVersion(target);
        OptiFineStatus = status;
        UpdateOptiFineGroupRows(filtered, status);
    }

    /// <summary>把过滤后的 OptiFine 版本同步到光影页的 OptiFine 分组。</summary>
    private void UpdateOptiFineGroupRows(
        IReadOnlyList<OptiFineVersionItemViewModel> filtered,
        string status)
    {
        var group = ShaderGroups.FirstOrDefault(candidate =>
            string.Equals(candidate.Key, "optifine", StringComparison.Ordinal));
        if (group is null) return;

        group.Versions.Clear();
        foreach (var item in filtered)
        {
            group.Versions.Add(new LoaderVersionItemViewModel(
                item.DisplayName,
                item.IsPreview ? "预览版" : null,
                "optifine",
                SelectShaderVersion,
                SelectedOptiFineVersion is { } selected && selected.Version == item.Version,
                item.Version.InstanceName));
        }

        group.IsLoading = IsOptiFineLoading;
        group.IsAvailable = group.Versions.Count > 0;
        group.StatusText = status;
        group.SelectedVersionText = SelectedOptiFineVersion?.DisplayName;
        if (!group.IsAvailable) group.IsExpanded = false;

        RebuildShaderVersionRows();
    }

    /// <summary>两个页面共用同一套兼容性：Forge 版本与 OptiFine 版本互相过滤。</summary>
    private void RefreshCrossLoaderFilter()
    {
        if (_refreshingCrossLoaderFilter) return;

        if (SelectedRemoteVersion is { } remote)
            EnsureShaderGroups(remote.Id);

        _refreshingCrossLoaderFilter = true;
        try
        {
            ApplyIrisGroupFilters();
            RebuildOptiFineList();
            ReapplyForgeFilter();
        }
        finally
        {
            _refreshingCrossLoaderFilter = false;
        }

        OnPropertyChanged(nameof(IsOptiFineForgePair));
        OnPropertyChanged(nameof(ShaderPrimaryActionText));
        OnPropertyChanged(nameof(CanInstallShader));
        OnPropertyChanged(nameof(CanInstallIris));

        RefreshDefaultVersionName();
        NotifyPrimaryDownloadChanged();
    }

    [RelayCommand]
    private async Task InstallForgeWithOptiFineAsync()
    {
        if (SelectedOptiFineVersion is not { } selected || !IsOptiFineForgePair) return;

        var extraMods = new[]
        {
            new LoaderExtraMod(
                $"OptiFine {selected.DisplayName}",
                selected.Version.FileName,
                new[] { OptiFineCatalog.BuildDownloadUrl(selected.Version) }),
        };

        await InstallSelectedLoaderCoreAsync(extraMods, $"Forge + OptiFine {selected.DisplayName}");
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
        var instanceName = VersionNaming.Normalize(VersionName);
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
            NotifyPrimaryDownloadChanged();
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
