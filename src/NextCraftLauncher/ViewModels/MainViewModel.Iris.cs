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

/// <summary>Iris 可选的基础加载器（Fabric / NeoForge）。</summary>
public sealed record IrisLoaderOption(string Key, string Name);

/// <summary>Iris 安装用的加载器版本条目。</summary>
public sealed record IrisLoaderVersionItem(string Version, string? Tag)
{
    public bool HasTag => !string.IsNullOrEmpty(Tag);

    public string Display => HasTag ? $"{Version}（{Tag}）" : Version;
}

public partial class MainViewModel
{
    private CancellationTokenSource? _irisCts;
    private string? _irisOptionsVersion;
    private string? _irisVersionsKey;
    private string? _irisLoadedKey;
    private IrisInstallPlan? _irisPlan;
    private bool _updatingIrisSelection;

    public ObservableCollection<IrisLoaderOption> IrisLoaderOptions { get; } = new();

    public ObservableCollection<IrisLoaderVersionItem> IrisLoaderVersions { get; } = new();

    [ObservableProperty] private IrisLoaderOption? _selectedIrisLoader;
    [ObservableProperty] private IrisLoaderVersionItem? _selectedIrisLoaderVersion;
    [ObservableProperty] private bool _isIrisLoading;
    [ObservableProperty] private string _irisStatus = "正在获取 Iris 信息…";

    public bool CanInstallIris =>
        !IsIrisLoading &&
        SelectedIrisLoader is not null &&
        SelectedIrisLoaderVersion is not null &&
        _irisPlan is not null;

    partial void OnSelectedIrisLoaderChanged(IrisLoaderOption? value)
    {
        OnPropertyChanged(nameof(CanInstallIris));
        if (_updatingIrisSelection) return;

        _ = LoadIrisInfoAsync(force: true);
    }

    partial void OnSelectedIrisLoaderVersionChanged(IrisLoaderVersionItem? value)
        => OnPropertyChanged(nameof(CanInstallIris));

    partial void OnIsIrisLoadingChanged(bool value)
        => OnPropertyChanged(nameof(CanInstallIris));

    private void ResetIrisState()
    {
        CancelIrisLoading();
        _irisOptionsVersion = null;
        _irisVersionsKey = null;
        _irisLoadedKey = null;
        _irisPlan = null;
        IsIrisLoading = false;
        IrisStatus = "正在获取 Iris 信息…";

        _updatingIrisSelection = true;
        try
        {
            IrisLoaderOptions.Clear();
            IrisLoaderVersions.Clear();
            SelectedIrisLoader = null;
            SelectedIrisLoaderVersion = null;
        }
        finally
        {
            _updatingIrisSelection = false;
        }
    }

    /// <summary>
    /// 取消正在进行的 Iris 信息加载。加载任务的 finally 可能已经释放了 CTS，
    /// 因此先把引用摘掉再取消，避免对已释放的对象调用 <see cref="CancellationTokenSource.Cancel"/>。
    /// </summary>
    private void CancelIrisLoading()
    {
        var cts = _irisCts;
        _irisCts = null;
        if (cts is null) return;

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已由加载任务释放。
        }
    }

    /// <summary>切到「光影」分页或更换基础加载器时，准备 Iris、加载器版本与前置信息。</summary>
    private async Task LoadIrisInfoAsync(bool force = false)
    {
        var item = SelectedRemoteVersion;
        if (item is null) return;

        var minecraftVersion = item.Id;
        var loader = SelectedIrisLoader?.Key ?? "fabric";
        var key = minecraftVersion + "|" + loader;

        if (!force &&
            string.Equals(_irisLoadedKey, key, StringComparison.OrdinalIgnoreCase) &&
            _irisPlan is not null)
        {
            return;
        }

        CancellationTokenSource? cts = null;
        try
        {
            CancelIrisLoading();
            cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _irisCts = cts;

            IsIrisLoading = true;
            _irisPlan = null;
            IrisStatus = "正在获取 Iris 信息…";
            OnPropertyChanged(nameof(CanInstallIris));
            BuildIrisLoaderOptions(minecraftVersion);

            loader = SelectedIrisLoader?.Key ?? "fabric";

            if (!string.Equals(_irisVersionsKey, minecraftVersion + "|" + loader, StringComparison.OrdinalIgnoreCase))
            {
                var versions = await LoaderVersionCatalog.LoadAsync(
                    loader, minecraftVersion, ResolveLoaderMirror(loader), cts.Token);
                cts.Token.ThrowIfCancellationRequested();

                if (!string.Equals(SelectedRemoteVersion?.Id, minecraftVersion, StringComparison.OrdinalIgnoreCase))
                    return;

                _irisVersionsKey = minecraftVersion + "|" + loader;

                var previous = SelectedIrisLoaderVersion?.Version;
                IrisLoaderVersions.Clear();
                foreach (var version in versions.Versions.Take(60))
                    IrisLoaderVersions.Add(new IrisLoaderVersionItem(version.Version, version.Tag));

                _updatingIrisSelection = true;
                try
                {
                    SelectedIrisLoaderVersion =
                        IrisLoaderVersions.FirstOrDefault(candidate =>
                            string.Equals(candidate.Version, previous, StringComparison.Ordinal)) ??
                        IrisLoaderVersions.FirstOrDefault();
                }
                finally
                {
                    _updatingIrisSelection = false;
                }
            }

            var plan = await IrisCatalog.ResolveAsync(minecraftVersion, loader, cts.Token);
            cts.Token.ThrowIfCancellationRequested();

            if (!string.Equals(SelectedRemoteVersion?.Id, minecraftVersion, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(SelectedIrisLoader?.Key, loader, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (plan is null)
            {
                _irisLoadedKey = null;
                IrisStatus = $"Modrinth 上没有 {minecraftVersion} 的 Iris 版本";
                return;
            }

            _irisPlan = plan;
            _irisLoadedKey = key;

            var prerequisites = plan.Dependencies.Count == 0
                ? "无额外前置"
                : "前置：" + string.Join("、", plan.Dependencies.Select(dependency => dependency.DisplayName));

            IrisStatus = $"Iris {plan.DisplayVersion}（{prerequisites}）";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (!string.Equals(SelectedRemoteVersion?.Id, minecraftVersion, StringComparison.OrdinalIgnoreCase))
                return;

            _irisLoadedKey = null;
            IrisStatus = "获取 Iris 信息失败：" + exception.Message;
            LauncherLog.Warn($"获取 Iris 信息失败：{exception.Message}");
        }
        finally
        {
            if (cts is not null)
            {
                if (ReferenceEquals(_irisCts, cts))
                {
                    _irisCts = null;
                    IsIrisLoading = false;
                }

                cts.Dispose();
            }
        }
    }

    private void BuildIrisLoaderOptions(string minecraftVersion)
    {
        if (string.Equals(_irisOptionsVersion, minecraftVersion, StringComparison.OrdinalIgnoreCase)) return;

        _irisOptionsVersion = minecraftVersion;

        var previous = SelectedIrisLoader?.Key;
        var options = new List<IrisLoaderOption> { new("fabric", "Fabric") };

        // Iris 的原生 NeoForge 构建从 1.21 开始提供；更早版本只保留 Fabric。
        if (MinecraftVersionOrder.Compare(minecraftVersion, "1.21") >= 0)
            options.Add(new IrisLoaderOption("neoforge", "NeoForge"));

        _updatingIrisSelection = true;
        try
        {
            IrisLoaderOptions.Clear();
            foreach (var option in options) IrisLoaderOptions.Add(option);

            SelectedIrisLoader =
                IrisLoaderOptions.FirstOrDefault(candidate =>
                    string.Equals(candidate.Key, previous, StringComparison.OrdinalIgnoreCase)) ??
                IrisLoaderOptions[0];
        }
        finally
        {
            _updatingIrisSelection = false;
        }
    }

    [RelayCommand]
    private async Task InstallIrisAsync()
    {
        if (SelectedRemoteVersion is not { } item ||
            SelectedIrisLoader is not { } loaderOption ||
            SelectedIrisLoaderVersion is not { } loaderVersionItem ||
            _irisPlan is not { } plan ||
            IsBusy || IsLaunching)
        {
            return;
        }

        var loader = loaderOption.Key;
        var loaderVersion = loaderVersionItem.Version;
        var displayName = loaderOption.Name;
        var instanceName = VersionNaming.Normalize(
            $"{item.Id}-Iris {plan.DisplayVersion} {loaderOption.Name}");
        if (instanceName.Length == 0) return;

        if (Directory.Exists(Path.Combine(MinecraftDirectory, "versions", instanceName)))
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
        Status = $"正在安装 Iris {plan.DisplayVersion}...";
        LauncherLog.Info($"开始安装 Iris {plan.DisplayVersion}（{displayName} {loaderVersion}）→ {instanceName}");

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
                    new MinecraftVersionDownloadOptions
                    {
                        Mirror = ResolveGameMirror(),
                        TargetVersionId = instanceName,
                    },
                    task.Token),
                task.Token);

            task.SpeedMeter.Reset();
            NotifyDownloadStats();

            string? javaPath = null;
            var javaMajor = 0;

            if (loader == "neoforge")
            {
                var requiredJava = ReadRequiredJavaMajor(instanceName, loader);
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
                        $"未找到可运行 NeoForge 安装器的 Java（需要 Java {requiredJava}+）。");
                }

                javaPath = java.Path;
                javaMajor = java.MajorVersion;
                installerRunning = true;
            }

            var lastInstallTicks = 0L;
            var lastInstallBytes = 0L;
            var installProgress = new Progress<LoaderInstallProgress>(report =>
            {
                var now = Environment.TickCount64;
                var isPhaseChange = report.Percent is null or >= 100;
                if (!isPhaseChange && now - lastInstallTicks < 100) return;
                lastInstallTicks = now;

                if (stage != report.Stage)
                {
                    stage = report.Stage;
                    ApplyVersionStage(task, stage);
                }

                if (report.BytesDownloaded is long bytes)
                {
                    if (bytes < lastInstallBytes) task.SpeedMeter.Reset();
                    lastInstallBytes = bytes;
                    task.SpeedMeter.Feed(bytes);
                }

                if (report.Percent is double percent)
                {
                    installerRunning = false;
                    var mapped = vanillaPhase + percent * (100 - vanillaPhase) / 100.0;
                    if (mapped > task.Percent) task.Percent = Math.Min(mapped, 99);
                }
                else
                {
                    installerRunning = true;
                    task.SpeedMeter.Reset();
                }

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

            var isolate = VersionIsolationDetector.Detect(
                MinecraftDirectory,
                instanceName,
                item.Entry.Type,
                modable: true,
                _settings.DefaultIsolation).IsIsolated;

            var extraMods = plan.AllMods
                .Select(mod => new LoaderExtraMod(
                    mod.DisplayName, mod.FileName, mod.DownloadUrls, mod.Sha1, mod.Size))
                .ToList();

            var result = await Task.Run(
                () => LoaderInstaller.InstallAsync(
                    MinecraftDirectory,
                    item.Id,
                    loader,
                    loaderVersion,
                    new LoaderInstallOptions
                    {
                        IsolateVersion = isolate,
                        Mirror = ResolveLoaderMirror(loader),
                        JavaPath = javaPath,
                        JavaMajor = javaMajor,
                        VersionName = instanceName,
                        Progress = installProgress,
                        Log = installLog,
                        ExtraMods = extraMods,
                    },
                    task.Token),
                task.Token);

            installerRunning = false;

            // 光影包目录与 mods 的隔离设置保持一致，装好 Iris 后即可直接放入光影。
            var shaderpacksDirectory = Path.Combine(
                isolate ? result.VersionDirectory : MinecraftDirectory, "shaderpacks");
            Directory.CreateDirectory(shaderpacksDirectory);

            task.Percent = 99;
            NotifyDownloadStats();

            await RefreshCoreAsync(refreshJava: false);

            var local = Versions.FirstOrDefault(installed =>
                string.Equals(installed.Id, result.VersionId, StringComparison.OrdinalIgnoreCase));
            if (local is not null) SelectedVersion = local;

            UpdateRemoteInstalledStatus();
            task.Percent = 100;
            FinishTask(task, DownloadTaskState.Completed, $"Iris {plan.DisplayVersion} 安装完成");
            Status = $"Iris {plan.DisplayVersion} 安装完成";
            LauncherLog.Info($"Iris {plan.DisplayVersion} 安装完成 → {result.VersionId}");
        }
        catch (OperationCanceledException)
        {
            Status = "Iris 安装已取消";
            LauncherLog.Warn($"Iris {plan.DisplayVersion} 安装已取消");
            FinishTask(task, DownloadTaskState.Canceled, "安装已取消");
        }
        catch (Exception exception)
        {
            Status = "Iris 安装失败";
            LauncherLog.Error($"Iris {plan.DisplayVersion} 安装失败", exception);
            ShowDownloadError($"安装 Iris {plan.DisplayVersion}", exception);
            FinishTask(task, DownloadTaskState.Failed, "安装失败");
        }
        finally
        {
            creepTimer.Stop();
        }
    }
}
