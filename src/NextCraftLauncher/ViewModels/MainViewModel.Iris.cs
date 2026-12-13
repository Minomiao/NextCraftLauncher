using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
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

/// <summary>光影加载器：Iris 是模组，OptiFine 是独立版本。</summary>
public enum ShaderLoaderKind
{
    Iris,
    OptiFine,
}

/// <summary>Iris 可选的基础加载器（Fabric / NeoForge）。</summary>
public sealed record IrisLoaderOption(string Key, string Name);

/// <summary>Iris 版本下拉项。</summary>
public sealed record IrisVersionItem(IrisVersionEntry Entry)
{
    public string DisplayVersion => Entry.DisplayVersion;

    public string? Tag => Entry.IsRelease ? null : "预览版";

    public bool HasTag => Tag is not null;
}

public partial class MainViewModel
{
    private CancellationTokenSource? _irisCts;
    private string? _irisOptionsVersion;
    private string? _irisVersionsKey;
    private IrisInstallPlan? _irisPlan;
    private bool _updatingIrisSelection;

    // ------------------------------------------------------------ 光影加载器选择

    [ObservableProperty] private ShaderLoaderKind _selectedShaderLoaderKind = ShaderLoaderKind.Iris;

    public bool IsIrisShaderLoaderSelected => SelectedShaderLoaderKind == ShaderLoaderKind.Iris;

    public bool IsOptiFineShaderLoaderSelected => !IsIrisShaderLoaderSelected;

    [RelayCommand]
    private void SelectIrisShaderLoader() => SelectedShaderLoaderKind = ShaderLoaderKind.Iris;

    [RelayCommand]
    private void SelectOptiFineShaderLoader() => SelectedShaderLoaderKind = ShaderLoaderKind.OptiFine;

    partial void OnSelectedShaderLoaderKindChanged(ShaderLoaderKind value)
    {
        OnPropertyChanged(nameof(IsIrisShaderLoaderSelected));
        OnPropertyChanged(nameof(IsOptiFineShaderLoaderSelected));
        OnPropertyChanged(nameof(ShaderPrimaryActionText));
        OnPropertyChanged(nameof(CanInstallShader));

        RefreshDefaultVersionName();
        ReapplyForgeFilter();

        if (value == ShaderLoaderKind.Iris)
            _ = LoadIrisInfoAsync();
        else
            _ = LoadOptiFineVersionsAsync();

        NotifyPrimaryDownloadChanged();
    }

    // ------------------------------------------------------------ 底部统一下载按钮

    public string ShaderPrimaryActionText => SelectedShaderLoaderKind == ShaderLoaderKind.Iris
        ? "安装 Iris"
        : IsOptiFineForgePair
            ? "安装 Forge + OptiFine"
            : "安装 OptiFine";

    public bool CanInstallShader => SelectedShaderLoaderKind == ShaderLoaderKind.Iris
        ? CanInstallIris
        : CanInstallOptiFine;

    public bool HasDuplicateShaderVersionName
    {
        get
        {
            var name = VersionNaming.Normalize(VersionName);
            return name.Length > 0 &&
                   Versions.Any(version =>
                       string.Equals(version.Id, name, StringComparison.OrdinalIgnoreCase));
        }
    }

    public ICommand PrimaryDownloadCommand =>
        IsVersionDetailShaderTabSelected ? InstallShaderCommand : DownloadSelectedCommand;

    public string PrimaryDownloadText =>
        IsVersionDetailShaderTabSelected ? ShaderPrimaryActionText : "下载选中版本";

    public bool CanPrimaryDownload =>
        IsVersionDetailShaderTabSelected ? CanInstallShader : CanDownloadSelected;

    public bool HasDuplicatePrimaryVersionName =>
        IsVersionDetailShaderTabSelected ? HasDuplicateShaderVersionName : HasDuplicateVersionName;

    private void NotifyPrimaryDownloadChanged()
    {
        OnPropertyChanged(nameof(PrimaryDownloadCommand));
        OnPropertyChanged(nameof(PrimaryDownloadText));
        OnPropertyChanged(nameof(CanPrimaryDownload));
        OnPropertyChanged(nameof(HasDuplicatePrimaryVersionName));
    }

    /// <summary>底部按钮在光影页时按当前光影类型分派。</summary>
    [RelayCommand]
    private async Task InstallShaderAsync()
    {
        if (SelectedShaderLoaderKind == ShaderLoaderKind.Iris)
        {
            await InstallIrisAsync();
            return;
        }

        if (IsOptiFineForgePair)
        {
            await InstallForgeWithOptiFineAsync();
            return;
        }

        await InstallOptiFineAsync();
    }

    /// <summary>光影页的默认版本名。</summary>
    private string BuildShaderDefaultName()
    {
        var minecraftVersion = SelectedRemoteVersion?.Id ?? string.Empty;

        if (SelectedShaderLoaderKind == ShaderLoaderKind.Iris)
        {
            var loaderName = SelectedIrisLoader?.Name;
            return _irisPlan is { } plan
                ? $"{minecraftVersion}-Iris {plan.DisplayVersion}" +
                  (string.IsNullOrWhiteSpace(loaderName) ? string.Empty : " " + loaderName)
                : $"{minecraftVersion}-Iris";
        }

        if (SelectedOptiFineVersion is not { } optiFine) return minecraftVersion;

        if (IsOptiFineForgePair && !string.IsNullOrWhiteSpace(_selectedLoaderVersion))
        {
            var forgePart = VersionNaming.BuildDefault(
                minecraftVersion, "forge", _selectedLoaderVersion);

            var edition = optiFine.Version.InstanceName;
            if (edition.StartsWith(minecraftVersion + "-", StringComparison.OrdinalIgnoreCase))
                edition = edition[(minecraftVersion.Length + 1)..];

            return $"{forgePart}-{edition}";
        }

        return optiFine.Version.InstanceName;
    }

    // ------------------------------------------------------------ Iris 状态

    public ObservableCollection<IrisLoaderOption> IrisLoaderOptions { get; } = new();

    public ObservableCollection<IrisVersionItem> IrisVersions { get; } = new();

    [ObservableProperty] private IrisLoaderOption? _selectedIrisLoader;
    [ObservableProperty] private IrisVersionItem? _selectedIrisVersion;
    [ObservableProperty] private bool _isIrisLoading;
    [ObservableProperty] private string _irisStatus = "正在获取 Iris 版本…";

    public bool IsIrisFabricSelected =>
        string.Equals(SelectedIrisLoader?.Key, "fabric", StringComparison.OrdinalIgnoreCase);

    public bool IsIrisNeoForgeSelected =>
        string.Equals(SelectedIrisLoader?.Key, "neoforge", StringComparison.OrdinalIgnoreCase);

    public bool IsIrisNeoForgeAvailable =>
        IrisLoaderOptions.Any(option =>
            string.Equals(option.Key, "neoforge", StringComparison.OrdinalIgnoreCase));

    /// <summary>加载器页已选 Fabric / NeoForge 时，光影页的基础加载器跟随它。</summary>
    public bool IsIrisBaseLoaderLocked => _selectedLoaderKey is "fabric" or "neoforge";

    public bool IsIrisBaseLoaderEditable => !IsIrisBaseLoaderLocked;

    public string? IrisCompatibilityWarning =>
        string.Equals(_selectedLoaderKey, "forge", StringComparison.OrdinalIgnoreCase)
            ? "与 Forge 不兼容；请改用 Fabric 或 NeoForge"
            : null;

    public bool HasIrisCompatibilityWarning => IrisCompatibilityWarning is not null;

    public string IrisSelectionSummary => _irisPlan is { } plan
        ? $"Iris {plan.DisplayVersion}" +
          (SelectedIrisLoader is { } loader ? " · " + loader.Name : string.Empty)
        : string.Empty;

    public bool CanInstallIris =>
        !IsIrisLoading &&
        SelectedIrisLoader is not null &&
        SelectedIrisVersion is not null &&
        _irisPlan is not null &&
        !string.Equals(_selectedLoaderKey, "forge", StringComparison.OrdinalIgnoreCase) &&
        (!IsIrisBaseLoaderLocked ||
         string.Equals(SelectedIrisLoader.Key, _selectedLoaderKey, StringComparison.OrdinalIgnoreCase)) &&
        VersionNaming.Normalize(VersionName).Length > 0;

    partial void OnSelectedIrisLoaderChanged(IrisLoaderOption? value)
    {
        OnPropertyChanged(nameof(IsIrisFabricSelected));
        OnPropertyChanged(nameof(IsIrisNeoForgeSelected));
        OnPropertyChanged(nameof(IsIrisBaseLoaderLocked));
        OnPropertyChanged(nameof(IsIrisBaseLoaderEditable));
        NotifyIrisStateChanged();

        if (_updatingIrisSelection) return;

        _ = LoadIrisInfoAsync(force: true);
    }

    partial void OnSelectedIrisVersionChanged(IrisVersionItem? value)
    {
        NotifyIrisStateChanged();

        if (_updatingIrisSelection) return;

        _ = ResolveIrisPlanAsync(value);
    }

    partial void OnIsIrisLoadingChanged(bool value) => NotifyIrisStateChanged();

    [RelayCommand]
    private void SelectIrisLoader(string? key)
    {
        if (IsIrisBaseLoaderLocked) return;

        var option = IrisLoaderOptions.FirstOrDefault(candidate =>
            string.Equals(candidate.Key, key, StringComparison.OrdinalIgnoreCase));

        if (option is not null) SelectedIrisLoader = option;
    }

    private void NotifyIrisStateChanged()
    {
        OnPropertyChanged(nameof(CanInstallIris));
        OnPropertyChanged(nameof(CanInstallShader));
        OnPropertyChanged(nameof(IrisSelectionSummary));
        OnPropertyChanged(nameof(ShaderPrimaryActionText));
        NotifyPrimaryDownloadChanged();
    }

    private void ResetIrisState()
    {
        CancelIrisLoading();
        _irisOptionsVersion = null;
        _irisVersionsKey = null;
        _irisPlan = null;
        IsIrisLoading = false;
        IrisStatus = "正在获取 Iris 版本…";

        _updatingIrisSelection = true;
        try
        {
            IrisLoaderOptions.Clear();
            IrisVersions.Clear();
            SelectedIrisLoader = null;
            SelectedIrisVersion = null;
        }
        finally
        {
            _updatingIrisSelection = false;
        }

        OnPropertyChanged(nameof(IsIrisFabricSelected));
        OnPropertyChanged(nameof(IsIrisNeoForgeSelected));
        OnPropertyChanged(nameof(IsIrisNeoForgeAvailable));
        OnPropertyChanged(nameof(IsIrisBaseLoaderLocked));
        OnPropertyChanged(nameof(IsIrisBaseLoaderEditable));
        NotifyIrisStateChanged();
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

    /// <summary>加载器页选中 Fabric / NeoForge 时，把光影页的基础加载器同步过去。</summary>
    private void SyncIrisLoaderWithMainSelection()
    {
        if (!IsIrisBaseLoaderLocked) return;

        var option = IrisLoaderOptions.FirstOrDefault(candidate =>
            string.Equals(candidate.Key, _selectedLoaderKey, StringComparison.OrdinalIgnoreCase));

        if (option is null) return;

        if (!string.Equals(SelectedIrisLoader?.Key, option.Key, StringComparison.OrdinalIgnoreCase))
            SelectedIrisLoader = option;
    }

    /// <summary>切到 Iris 或更换基础加载器时，拉取可选的 Iris 版本与默认版本的安装计划。</summary>
    private async Task LoadIrisInfoAsync(bool force = false)
    {
        var item = SelectedRemoteVersion;
        if (item is null) return;

        var minecraftVersion = item.Id;
        BuildIrisLoaderOptions(minecraftVersion);
        var loader = SelectedIrisLoader?.Key ?? "fabric";
        var key = minecraftVersion + "|" + loader;

        if (!force &&
            string.Equals(_irisVersionsKey, key, StringComparison.OrdinalIgnoreCase) &&
            SelectedIrisVersion is not null)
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
            IrisStatus = "正在获取 Iris 版本…";
            NotifyIrisStateChanged();

            var versions = await IrisCatalog.GetVersionsAsync(minecraftVersion, loader, cts.Token);
            cts.Token.ThrowIfCancellationRequested();

            if (!IsCurrentIrisContext(minecraftVersion, loader)) return;

            _irisVersionsKey = key;

            var previous = SelectedIrisVersion?.Entry.Id;
            IrisVersions.Clear();
            foreach (var version in versions)
                IrisVersions.Add(new IrisVersionItem(version));

            _updatingIrisSelection = true;
            try
            {
                SelectedIrisVersion =
                    IrisVersions.FirstOrDefault(candidate =>
                        string.Equals(candidate.Entry.Id, previous, StringComparison.Ordinal)) ??
                    IrisVersions.FirstOrDefault();
            }
            finally
            {
                _updatingIrisSelection = false;
            }

            if (SelectedIrisVersion is null)
            {
                _irisVersionsKey = null;
                IrisStatus = $"Modrinth 上没有 {minecraftVersion} 的 Iris 版本";
                return;
            }

            await ResolveIrisPlanCoreAsync(SelectedIrisVersion, minecraftVersion, loader, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (!IsCurrentIrisContext(minecraftVersion, loader)) return;

            _irisVersionsKey = null;
            IrisStatus = "获取 Iris 版本失败：" + exception.Message;
            LauncherLog.Warn($"获取 Iris 版本失败：{exception.Message}");
        }
        finally
        {
            CompleteIrisLoad(cts);
        }
    }

    /// <summary>用户切换 Iris 版本时只重新解析该版本的前置。</summary>
    private async Task ResolveIrisPlanAsync(IrisVersionItem? version)
    {
        if (version is null) return;

        var item = SelectedRemoteVersion;
        var loader = SelectedIrisLoader;
        if (item is null || loader is null) return;

        CancellationTokenSource? cts = null;
        try
        {
            CancelIrisLoading();
            cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _irisCts = cts;

            IsIrisLoading = true;
            _irisPlan = null;
            IrisStatus = $"正在解析 Iris {version.DisplayVersion} 的前置…";
            NotifyIrisStateChanged();

            await ResolveIrisPlanCoreAsync(version, item.Id, loader.Key, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (!IsCurrentIrisContext(item.Id, loader.Key)) return;

            IrisStatus = "获取 Iris 前置失败：" + exception.Message;
            LauncherLog.Warn($"获取 Iris 前置失败：{exception.Message}");
        }
        finally
        {
            CompleteIrisLoad(cts);
        }
    }

    private async Task ResolveIrisPlanCoreAsync(
        IrisVersionItem version,
        string minecraftVersion,
        string loader,
        CancellationToken cancellationToken)
    {
        var plan = await IrisCatalog.ResolveAsync(version.Entry, minecraftVersion, loader, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (!IsCurrentIrisContext(minecraftVersion, loader) ||
            !ReferenceEquals(SelectedIrisVersion, version))
        {
            return;
        }

        if (plan is null)
        {
            _irisPlan = null;
            IrisStatus = "无法解析 Iris 的前置";
            return;
        }

        _irisPlan = plan;

        IrisStatus = plan.Dependencies.Count == 0
            ? "无需额外前置"
            : "需要 " + string.Join("、", plan.Dependencies.Select(dependency => dependency.DisplayName));

        NotifyIrisStateChanged();
        RefreshDefaultVersionName();
        NotifyPrimaryDownloadChanged();
    }

    private void CompleteIrisLoad(CancellationTokenSource? cts)
    {
        if (cts is null) return;

        if (ReferenceEquals(_irisCts, cts))
        {
            _irisCts = null;
            IsIrisLoading = false;
        }

        cts.Dispose();
    }

    private bool IsCurrentIrisContext(string minecraftVersion, string loader)
        => string.Equals(SelectedRemoteVersion?.Id, minecraftVersion, StringComparison.OrdinalIgnoreCase) &&
           string.Equals(SelectedIrisLoader?.Key, loader, StringComparison.OrdinalIgnoreCase);

    private void BuildIrisLoaderOptions(string minecraftVersion)
    {
        if (string.Equals(_irisOptionsVersion, minecraftVersion, StringComparison.OrdinalIgnoreCase)) return;

        _irisOptionsVersion = minecraftVersion;

        var preferred = SelectedIrisLoader?.Key;
        if (string.IsNullOrWhiteSpace(preferred) &&
            _selectedLoaderKey is "fabric" or "neoforge")
        {
            preferred = _selectedLoaderKey;
        }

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
                    string.Equals(candidate.Key, preferred, StringComparison.OrdinalIgnoreCase)) ??
                IrisLoaderOptions[0];
        }
        finally
        {
            _updatingIrisSelection = false;
        }

        OnPropertyChanged(nameof(IsIrisFabricSelected));
        OnPropertyChanged(nameof(IsIrisNeoForgeSelected));
        OnPropertyChanged(nameof(IsIrisNeoForgeAvailable));
        OnPropertyChanged(nameof(IsIrisBaseLoaderLocked));
        OnPropertyChanged(nameof(IsIrisBaseLoaderEditable));
    }

    // ------------------------------------------------------------ 安装 Iris

    [RelayCommand]
    private async Task InstallIrisAsync()
    {
        if (SelectedRemoteVersion is not { } item ||
            SelectedIrisLoader is not { } loaderOption ||
            SelectedIrisVersion is not { } irisVersion ||
            _irisPlan is not { } plan ||
            IsBusy || IsLaunching)
        {
            return;
        }

        var loader = loaderOption.Key;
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
        Status = $"正在安装 Iris {plan.DisplayVersion}...";
        LauncherLog.Info(
            $"开始安装 Iris {plan.DisplayVersion}（{loaderOption.Name}）→ {instanceName}");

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

            task.StatusText = $"正在获取 {loaderOption.Name} 版本...";
            Status = task.StatusText;
            NotifyDownloadStats();

            var loaderVersion = await ResolveIrisLoaderVersionAsync(item.Id, loader, task.Token);
            if (string.IsNullOrWhiteSpace(loaderVersion))
            {
                throw new InvalidOperationException(
                    $"没有找到 {loaderOption.Name} 在 {item.Id} 上的可用版本。");
            }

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
            OnPropertyChanged(nameof(HasDuplicateShaderVersionName));
            NotifyPrimaryDownloadChanged();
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

    /// <summary>光影页不选加载器版本：优先复用「加载器」页的选择，否则取最新稳定版。</summary>
    private async Task<string?> ResolveIrisLoaderVersionAsync(
        string minecraftVersion,
        string loader,
        CancellationToken cancellationToken)
    {
        if (string.Equals(_selectedLoaderKey, loader, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(_selectedLoaderVersion))
        {
            return _selectedLoaderVersion;
        }

        var result = await LoaderVersionCatalog.LoadAsync(
            loader, minecraftVersion, ResolveLoaderMirror(loader), cancellationToken);

        return result.Versions
                   .FirstOrDefault(version => string.Equals(version.Tag, "稳定", StringComparison.Ordinal))
                   ?.Version ??
               result.Versions.FirstOrDefault()?.Version;
    }
}
