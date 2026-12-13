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

public partial class MainViewModel
{
    private CancellationTokenSource? _shaderCts;
    private CancellationTokenSource? _irisPlanCts;
    private int _shaderGeneration;
    private string? _shaderGroupsVersion;
    private readonly Dictionary<string, IReadOnlyList<IrisVersionEntry>> _irisEntries =
        new(StringComparer.OrdinalIgnoreCase);
    private IrisVersionEntry? _selectedIrisEntry;
    private string? _selectedIrisGroupKey;
    private IrisInstallPlan? _irisPlan;
    private bool _selectingShaderRow;

    [ObservableProperty] private bool _isShaderLoading;

    partial void OnIsShaderLoadingChanged(bool value) => NotifyShaderStateChanged();

    /// <summary>光影页与加载器页同构：Iris（Fabric / NeoForge）与 OptiFine 都是可展开分组。</summary>
    public ObservableCollection<LoaderVersionGroupViewModel> ShaderGroups { get; } = new();

    public RangeObservableCollection<LoaderVersionListRowViewModel> ShaderVersionRows { get; } = new();

    /// <summary>
    /// 实际会装进版本的加载器：加载器页显式选过就以它为准，
    /// 只选了 Iris 时由分组决定（Fabric / NeoForge）。OptiFine 单独安装仍是原版。
    /// </summary>
    private string? EffectiveLoaderKey =>
        _selectedLoaderKey ?? (_selectedIrisGroupKey switch
        {
            "iris-fabric" => "fabric",
            "iris-neoforge" => "neoforge",
            _ => null,
        });

    // ------------------------------------------------------------ 底部统一下载按钮

    public string ShaderPrimaryActionText
    {
        get
        {
            if (_selectedIrisEntry is not null) return "安装 Iris";
            if (SelectedOptiFineVersion is not null)
                return IsOptiFineForgePair ? "安装 Forge + OptiFine" : "安装 OptiFine";
            return "安装";
        }
    }

    public bool CanInstallIris =>
        _selectedIrisEntry is not null &&
        _selectedIrisGroupKey is not null &&
        !string.Equals(_selectedLoaderKey, "forge", StringComparison.OrdinalIgnoreCase) &&
        (string.Equals(_selectedIrisGroupKey, "iris-fabric", StringComparison.Ordinal)
            ? _selectedLoaderKey is null or "fabric"
            : _selectedLoaderKey is null or "neoforge") &&
        VersionNaming.Normalize(VersionName).Length > 0;

    public bool CanInstallShader => CanInstallIris || CanInstallOptiFine;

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

    /// <summary>已经选了光影：即使人停在加载器页，主按钮也应按光影处理。</summary>
    public bool HasShaderSelection =>
        _selectedIrisEntry is not null || SelectedOptiFineVersion is not null;

    /// <summary>
    /// 主按钮与默认版本名是否走光影流程：只看是否选了光影，不看当前在哪一页。
    /// 没选光影时退回加载器 / 原版下载，两个分页共用同一个按钮不会互相冲突。
    /// </summary>
    private bool DrivesShaderAction => HasShaderSelection;

    public ICommand PrimaryDownloadCommand =>
        DrivesShaderAction ? InstallShaderCommand : DownloadSelectedCommand;

    public string PrimaryDownloadText => "下载选中版本";

    /// <summary>按钮悬停提示：光影页说明这次会装什么（会带上它需要的加载器）。</summary>
    public string PrimaryDownloadTip =>
        DrivesShaderAction ? ShaderPrimaryActionText : string.Empty;

    public bool CanPrimaryDownload =>
        DrivesShaderAction ? CanInstallShader : CanDownloadSelected;

    public bool HasDuplicatePrimaryVersionName =>
        DrivesShaderAction ? HasDuplicateShaderVersionName : HasDuplicateVersionName;

    private void NotifyPrimaryDownloadChanged()
    {
        OnPropertyChanged(nameof(PrimaryDownloadCommand));
        OnPropertyChanged(nameof(PrimaryDownloadText));
        OnPropertyChanged(nameof(PrimaryDownloadTip));
        OnPropertyChanged(nameof(CanPrimaryDownload));
        OnPropertyChanged(nameof(HasDuplicatePrimaryVersionName));
    }

    private void NotifyShaderStateChanged()
    {
        OnPropertyChanged(nameof(HasShaderSelection));
        OnPropertyChanged(nameof(CanInstallIris));
        OnPropertyChanged(nameof(CanInstallShader));
        OnPropertyChanged(nameof(ShaderPrimaryActionText));
        OnPropertyChanged(nameof(DownloadIconName));
        NotifyPrimaryDownloadChanged();
    }

    [RelayCommand]
    private async Task InstallShaderAsync()
    {
        if (_selectedIrisEntry is not null)
        {
            await InstallIrisAsync();
            return;
        }

        if (SelectedOptiFineVersion is null) return;

        if (IsOptiFineForgePair)
            await InstallForgeWithOptiFineAsync();
        else
            await InstallOptiFineAsync();
    }

    /// <summary>光影页的默认版本名。</summary>
    private string BuildShaderDefaultName()
    {
        var minecraftVersion = SelectedRemoteVersion?.Id ?? string.Empty;

        if (_selectedIrisEntry is { } iris && _selectedIrisGroupKey is { } groupKey)
        {
            var loaderName = string.Equals(groupKey, "iris-neoforge", StringComparison.Ordinal)
                ? "NeoForge"
                : "Fabric";
            return $"{minecraftVersion}-Iris {iris.DisplayVersion} {loaderName}";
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

    // ------------------------------------------------------------ 打开光影页 / 加载列表

    private void ResetShaderState()
    {
        CancelShaderLoading();
        CancelIrisPlan();
        _shaderGeneration++;
        _shaderGroupsVersion = null;
        _irisEntries.Clear();
        _selectedIrisEntry = null;
        _selectedIrisGroupKey = null;
        _irisPlan = null;
        _pendingLoaderKey = null;
        _pendingFabricApi = false;
        IsShaderLoading = false;

        ClearOptiFineState();

        ShaderGroups.Clear();
        ShaderVersionRows.Clear();
        NotifyShaderStateChanged();
    }

    private void EnsureShaderGroups(string minecraftVersion)
    {
        if (string.Equals(_shaderGroupsVersion, minecraftVersion, StringComparison.OrdinalIgnoreCase))
            return;

        _shaderGroupsVersion = minecraftVersion;
        ShaderGroups.Clear();

        ShaderGroups.Add(new LoaderVersionGroupViewModel("iris-fabric", "Iris · Fabric"));

        // Iris 的原生 NeoForge 构建从 1.21 开始提供。
        if (MinecraftVersionOrder.Compare(minecraftVersion, "1.21") >= 0)
            ShaderGroups.Add(new LoaderVersionGroupViewModel("iris-neoforge", "Iris · NeoForge"));

        ShaderGroups.Add(new LoaderVersionGroupViewModel("optifine", "OptiFine"));

        foreach (var group in ShaderGroups)
        {
            group.IsLoading = true;
            group.StatusText = "加载中…";
        }

        RebuildShaderVersionRows();
    }

    private async Task LoadShaderVersionsAsync()
    {
        var item = SelectedRemoteVersion;
        if (item is null) return;

        EnsureShaderGroups(item.Id);

        var generation = ++_shaderGeneration;
        CancelShaderLoading();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _shaderCts = cts;

        IsShaderLoading = true;
        NotifyShaderStateChanged();

        var irisGroups = ShaderGroups
            .Where(group => group.Key.StartsWith("iris-", StringComparison.Ordinal))
            .ToList();

        foreach (var group in irisGroups)
        {
            group.IsLoading = true;
            group.StatusText = "正在获取版本…";
        }

        RebuildShaderVersionRows();

        var tasks = irisGroups
            .Select(group => LoadIrisGroupAsync(group, item.Id, generation, cts.Token))
            .Append(LoadOptiFineVersionsAsync())
            .ToList();

        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_shaderCts, cts))
            {
                _shaderCts = null;
                IsShaderLoading = false;
            }

            cts.Dispose();
            NotifyShaderStateChanged();
        }
    }

    /// <summary>读取光影版本缓存；文件读取与反序列化都在线程池完成。</summary>
    private static Task<(IReadOnlyList<IrisVersionEntry>? Entries, DateTimeOffset UpdatedAt)> LoadCachedShaderVersionsAsync(
        string groupKey,
        string minecraftVersion,
        CancellationToken cancellationToken)
        => Task.Run<(IReadOnlyList<IrisVersionEntry>?, DateTimeOffset)>(() =>
            ShaderVersionStore.TryLoad(groupKey, minecraftVersion, out var entries, out var updatedAt)
                ? (entries, updatedAt)
                : (null, default),
            cancellationToken);

    private async Task LoadIrisGroupAsync(
        LoaderVersionGroupViewModel group,
        string minecraftVersion,
        int generation,
        CancellationToken cancellationToken)
    {
        var loader = string.Equals(group.Key, "iris-neoforge", StringComparison.Ordinal)
            ? "neoforge"
            : "fabric";

        try
        {
            // 1) 先用本地缓存秒开：光影页不必每次等 Modrinth 返回。
            var cached = await LoadCachedShaderVersionsAsync(group.Key, minecraftVersion, cancellationToken);
            if (cached.Entries is { } cachedEntries && ShaderVersionStore.IsFresh(cached.UpdatedAt))
            {
                if (generation != _shaderGeneration) return;

                _irisEntries[group.Key] = cachedEntries;
                ApplyIrisGroupEntries(group, cachedEntries);
            }

            // 2) 无论有没有缓存都继续联网刷新（15 分钟内的重复请求由 IrisCatalog 内存缓存拦下）。
            var entries = await IrisCatalog.GetVersionsAsync(
                minecraftVersion, loader, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (generation != _shaderGeneration) return;

            _irisEntries[group.Key] = entries;
            ApplyIrisGroupEntries(group, entries);

            await Task.Run(
                () => ShaderVersionStore.Save(group.Key, minecraftVersion, entries),
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (generation != _shaderGeneration) return;

            group.IsLoading = false;
            group.ErrorText = exception.Message;

            if (group.Versions.Count > 0)
            {
                // 缓存已经填过列表时保留内容，只提示本次刷新失败。
                group.IsAvailable = true;
                group.StatusText = $"{group.Versions.Count} 个版本";
            }
            else
            {
                group.IsAvailable = false;
                group.StatusText = "获取失败";
            }

            RebuildShaderVersionRows();
            NotifyShaderStateChanged();
            LauncherLog.Warn($"获取 {group.DisplayName} 版本失败：{exception.Message}");
        }
    }

    private void ApplyIrisGroupEntries(
        LoaderVersionGroupViewModel group,
        IReadOnlyList<IrisVersionEntry> entries)
    {
        var (visible, status) = FilterIrisEntries(group.Key, entries);

        group.Versions.Clear();
        foreach (var entry in visible)
        {
            group.Versions.Add(new LoaderVersionItemViewModel(
                entry.DisplayVersion,
                entry.IsRelease ? null : "预览版",
                group.Key,
                SelectShaderVersion,
                IsIrisVersionSelected(group.Key, entry),
                entry.Id));
        }

        group.IsLoading = false;
        group.ErrorText = null;
        group.IsAvailable = group.Versions.Count > 0;
        group.StatusText = status;
        if (!group.IsAvailable) group.IsExpanded = false;

        // 分组被过滤后，之前选中的 Iris 可能已不在列表中。
        if (string.Equals(_selectedIrisGroupKey, group.Key, StringComparison.Ordinal) &&
            _selectedIrisEntry is { } selected &&
            !group.Versions.Any(version => string.Equals(version.Key, selected.Id, StringComparison.Ordinal)))
        {
            _selectedIrisEntry = null;
            _selectedIrisGroupKey = null;
            _irisPlan = null;
            group.SelectedVersionText = null;
        }
        else if (string.Equals(_selectedIrisGroupKey, group.Key, StringComparison.Ordinal) &&
                 _selectedIrisEntry is { } current)
        {
            group.SelectedVersionText = group.Versions
                .FirstOrDefault(version => string.Equals(version.Key, current.Id, StringComparison.Ordinal))
                ?.Version;
        }

        RebuildShaderVersionRows();
        NotifyShaderStateChanged();
    }

    private (IReadOnlyList<IrisVersionEntry> Visible, string Status) FilterIrisEntries(
        string groupKey,
        IReadOnlyList<IrisVersionEntry> entries)
    {
        if (string.Equals(_selectedLoaderKey, "forge", StringComparison.OrdinalIgnoreCase))
            return (Array.Empty<IrisVersionEntry>(), "与 Forge 不兼容");

        if (string.Equals(groupKey, "iris-fabric", StringComparison.Ordinal) &&
            string.Equals(_selectedLoaderKey, "neoforge", StringComparison.OrdinalIgnoreCase))
        {
            return (Array.Empty<IrisVersionEntry>(), "已选择 NeoForge");
        }

        if (string.Equals(groupKey, "iris-neoforge", StringComparison.Ordinal) &&
            string.Equals(_selectedLoaderKey, "fabric", StringComparison.OrdinalIgnoreCase))
        {
            return (Array.Empty<IrisVersionEntry>(), "已选择 Fabric");
        }

        return (entries, $"{entries.Count} 个版本");
    }

    /// <summary>加载器页选择变化后，按新的兼容性重新填充 Iris 分组。</summary>
    private void ApplyIrisGroupFilters()
    {
        foreach (var group in ShaderGroups)
        {
            if (!group.Key.StartsWith("iris-", StringComparison.Ordinal)) continue;
            if (!_irisEntries.TryGetValue(group.Key, out var entries)) continue;

            ApplyIrisGroupEntries(group, entries);
        }
    }

    private bool IsIrisVersionSelected(string groupKey, IrisVersionEntry entry)
        => string.Equals(_selectedIrisGroupKey, groupKey, StringComparison.Ordinal) &&
           string.Equals(_selectedIrisEntry?.Id, entry.Id, StringComparison.Ordinal);

    private void RebuildShaderVersionRows()
    {
        var rows = new List<LoaderVersionListRowViewModel>();
        foreach (var group in ShaderGroups)
            AppendGroupRows(rows, group);

        ShaderVersionRows.ReplaceAll(rows);
    }

    // ------------------------------------------------------------ 选择光影版本

    /// <summary>选中一行：Iris 版本或 OptiFine 版本，二者互斥。</summary>
    private void SelectShaderVersion(LoaderVersionItemViewModel item)
    {
        // 再点一次已选中的光影行即取消。
        if (item.IsSelected)
        {
            ClearShaderSelection();
            return;
        }

        _selectingShaderRow = true;
        try
        {
            foreach (var group in ShaderGroups)
            {
                group.SelectedVersionText = null;
                foreach (var version in group.Versions)
                {
                    version.IsSelected = ReferenceEquals(version, item);
                    if (version.IsSelected)
                    {
                        group.SelectedVersionText = version.Version;
                        group.IsExpanded = false;
                    }
                }
            }

            if (item.LoaderKey.StartsWith("iris-", StringComparison.Ordinal))
            {
                _selectedIrisGroupKey = item.LoaderKey;
                _selectedIrisEntry = _irisEntries.TryGetValue(item.LoaderKey, out var entries)
                    ? entries.FirstOrDefault(entry =>
                        string.Equals(entry.Id, item.Key, StringComparison.Ordinal))
                    : null;
                _irisPlan = null;
                CancelIrisPlan();
                SetSelectedOptiFineVersion(null);
            }
            else if (string.Equals(item.LoaderKey, "optifine", StringComparison.OrdinalIgnoreCase))
            {
                _selectedIrisGroupKey = null;
                _selectedIrisEntry = null;
                _irisPlan = null;
                CancelIrisPlan();

                SetSelectedOptiFineVersion(_allOptiFineVersions.FirstOrDefault(version =>
                    string.Equals(version.Version.InstanceName, item.Key, StringComparison.Ordinal)));
            }
        }
        finally
        {
            _selectingShaderRow = false;
        }

        // 先选光影时加载器由光影决定；列表还没就绪就先登记，等到了再选。
        SyncLoaderWithShader();

        RefreshCrossLoaderFilter();

        if (_selectedIrisEntry is { } iris)
            _ = ResolveIrisPlanAsync(iris);

        RefreshDefaultVersionName();
        NotifyShaderStateChanged();
    }

    /// <summary>
    /// 取消光影选择；如果是光影联动选上的加载器（用户没改过），一并取消。
    /// </summary>
    private void ClearShaderSelection()
    {
        var impliedLoaderKey = _selectedIrisGroupKey switch
        {
            "iris-fabric" => "fabric",
            "iris-neoforge" => "neoforge",
            _ => null,
        };

        var dropLoader = impliedLoaderKey is not null &&
                         (string.Equals(_autoSelectedLoaderKey, impliedLoaderKey, StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(_pendingLoaderKey, impliedLoaderKey, StringComparison.OrdinalIgnoreCase));

        _selectingShaderRow = true;
        try
        {
            foreach (var group in ShaderGroups)
            {
                group.SelectedVersionText = null;

                foreach (var version in group.Versions)
                    version.IsSelected = false;
            }

            _selectedIrisEntry = null;
            _selectedIrisGroupKey = null;
            _irisPlan = null;
            _pendingLoaderKey = null;
            _pendingFabricApi = false;
            CancelIrisPlan();
            SetSelectedOptiFineVersion(null);
        }
        finally
        {
            _selectingShaderRow = false;
        }

        if (dropLoader) ClearLoaderSelection();

        RefreshCrossLoaderFilter();
        NotifyShaderStateChanged();
    }

    private async Task ResolveIrisPlanAsync(IrisVersionEntry entry)
    {
        var item = SelectedRemoteVersion;
        var groupKey = _selectedIrisGroupKey;
        if (item is null || groupKey is null) return;

        var loader = string.Equals(groupKey, "iris-neoforge", StringComparison.Ordinal)
            ? "neoforge"
            : "fabric";

        CancelIrisPlan();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _irisPlanCts = cts;

        IsShaderLoading = true;
        NotifyShaderStateChanged();

        try
        {
            var plan = await IrisCatalog.ResolveAsync(entry, item.Id, loader, cts.Token);
            cts.Token.ThrowIfCancellationRequested();

            if (!ReferenceEquals(_selectedIrisEntry, entry) ||
                !string.Equals(_selectedIrisGroupKey, groupKey, StringComparison.Ordinal) ||
                !string.Equals(SelectedRemoteVersion?.Id, item.Id, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _irisPlan = plan;

            var group = ShaderGroups.FirstOrDefault(candidate =>
                string.Equals(candidate.Key, groupKey, StringComparison.Ordinal));

            if (group is not null)
            {
                group.StatusText = plan is null
                    ? "无法解析前置"
                    : plan.Dependencies.Count == 0
                        ? "无需额外前置"
                        : "需要 " + string.Join("、", plan.Dependencies.Select(dependency => dependency.DisplayName));
            }

            RebuildShaderVersionRows();
            RefreshDefaultVersionName();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(_selectedIrisEntry, entry))
            {
                var group = ShaderGroups.FirstOrDefault(candidate =>
                    string.Equals(candidate.Key, groupKey, StringComparison.Ordinal));
                if (group is not null) group.StatusText = "获取前置失败";
                LauncherLog.Warn($"获取 Iris 前置失败：{exception.Message}");
            }
        }
        finally
        {
            if (ReferenceEquals(_irisPlanCts, cts))
            {
                _irisPlanCts = null;
                IsShaderLoading = false;
            }

            cts.Dispose();
            NotifyShaderStateChanged();
        }
    }

    private void CancelShaderLoading()
    {
        var cts = _shaderCts;
        _shaderCts = null;
        if (cts is null) return;

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void CancelIrisPlan()
    {
        var cts = _irisPlanCts;
        _irisPlanCts = null;
        if (cts is null) return;

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    // ------------------------------------------------------------ 安装 Iris

    [RelayCommand]
    private async Task InstallIrisAsync()
    {
        if (SelectedRemoteVersion is not { } item ||
            _selectedIrisEntry is not { } iris ||
            _selectedIrisGroupKey is not { } groupKey ||
            IsBusy || IsLaunching)
        {
            return;
        }

        var loader = string.Equals(groupKey, "iris-neoforge", StringComparison.Ordinal)
            ? "neoforge"
            : "fabric";
        var loaderName = string.Equals(loader, "neoforge", StringComparison.Ordinal)
            ? "NeoForge"
            : "Fabric";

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

        // 前置计划可能还没解析完（或者当时网络忙解析失败），安装前补一次。
        var plan = _irisPlan;
        if (plan is null)
        {
            plan = await ResolveIrisPlanForInstallAsync(iris, item.Id, loader);
            if (plan is null) return;
        }

        var task = TryCreateTask(instanceName, DownloadTaskKind.Version, item.Id);
        if (task is null) return;

        AddVersionSteps(task);
        task.StatusText = "正在准备安装...";

        CurrentPage = AppPage.Download;
        EnterTaskSection(leaveVersionDetail: true);
        Status = $"正在安装 Iris {plan.DisplayVersion}...";
        LauncherLog.Info($"开始安装 Iris {plan.DisplayVersion}（{loaderName}）→ {instanceName}");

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

            task.StatusText = $"正在获取 {loaderName} 版本...";
            Status = task.StatusText;
            NotifyDownloadStats();

            var loaderVersion = await ResolveIrisLoaderVersionAsync(item.Id, loader, task.Token);
            if (string.IsNullOrWhiteSpace(loaderVersion))
            {
                throw new InvalidOperationException(
                    $"没有找到 {loaderName} 在 {item.Id} 上的可用版本。");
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

    /// <summary>安装前补齐 Iris 前置计划：页面打开时那次解析可能失败或被取消。</summary>
    private async Task<IrisInstallPlan?> ResolveIrisPlanForInstallAsync(
        IrisVersionEntry entry,
        string minecraftVersion,
        string loader)
    {
        Status = "正在解析 Iris 前置…";

        try
        {
            var plan = await IrisCatalog.ResolveAsync(entry, minecraftVersion, loader, _lifetime.Token);

            if (plan is null)
            {
                ShowNotice("无法安装", "无法解析 Iris 的前置 Mod，请稍后重试。");
                return null;
            }

            _irisPlan = plan;
            NotifyShaderStateChanged();
            return plan;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception exception)
        {
            ShowNotice("无法安装", "获取 Iris 前置失败：" + exception.Message);
            return null;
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
