using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NextCraftLauncher.Core.Logging;
using NextCraftLauncher.Download;
using NextCraftLauncher.Download.Mods;

namespace NextCraftLauncher.ViewModels;

public partial class MainViewModel
{
    // ---- 光影下载（版本详情 → 光影页） ----

    private CancellationTokenSource? _shaderSearchCts;
    private CancellationTokenSource? _shaderDetailCts;

    public RangeObservableCollection<ModProjectItemViewModel> ShaderProjects { get; } = new();

    public RangeObservableCollection<ModVersionItemViewModel> ShaderVersions { get; } = new();

    [ObservableProperty] private string _shaderSearchText = string.Empty;
    [ObservableProperty] private bool _isShaderLoading;
    [ObservableProperty] private string _shaderStatus = "输入关键字搜索光影";
    [ObservableProperty] private bool _isShaderDetailOpen;
    [ObservableProperty] private ModProjectItemViewModel? _selectedShaderProject;
    [ObservableProperty] private string _shaderDetailTitle = string.Empty;
    [ObservableProperty] private string _shaderDetailDescription = string.Empty;
    [ObservableProperty] private string _shaderDetailStatus = string.Empty;
    [ObservableProperty] private ModVersionItemViewModel? _selectedShaderFile;

    public bool HasSelectedShaderFile => SelectedShaderFile is not null;

    public string SelectedShaderFileTitle => SelectedShaderFile?.Title ?? string.Empty;

    /// <summary>光影包统一下载到游戏目录的 shaderpacks 下。</summary>
    public string ShaderSaveFolder => Path.Combine(MinecraftDirectory, "shaderpacks");

    partial void OnSelectedShaderFileChanged(ModVersionItemViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelectedShaderFile));
        OnPropertyChanged(nameof(SelectedShaderFileTitle));
    }

    /// <summary>切换版本详情时清空光影页；推荐页暂不实现，空关键字不自动搜索。</summary>
    private void ResetShaderState()
    {
        _shaderSearchCts?.Cancel();
        _shaderDetailCts?.Cancel();

        ShaderSearchText = string.Empty;
        ShaderProjects.Clear();
        ShaderVersions.Clear();
        IsShaderDetailOpen = false;
        SelectedShaderProject = null;
        SelectedShaderFile = null;
        IsShaderLoading = false;
        ShaderStatus = "输入关键字搜索光影";
        ShaderDetailStatus = string.Empty;
    }

    [RelayCommand]
    private async Task SearchShadersAsync()
    {
        var query = ShaderSearchText.Trim();
        if (query.Length == 0)
        {
            ShaderProjects.Clear();
            ShaderStatus = "输入关键字搜索光影";
            return;
        }

        _shaderSearchCts?.Cancel();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _shaderSearchCts = cts;

        IsShaderLoading = true;
        ShaderStatus = "正在搜索…";
        IsShaderDetailOpen = false;
        SelectedShaderProject = null;
        SelectedShaderFile = null;

        var gameVersion = SelectedRemoteVersion?.Id;

        try
        {
            var result = await Task.Run(
                () => ModCatalog.SearchAsync(
                    ModProjectType.Shader,
                    ModPlatform.Modrinth,
                    query,
                    gameVersion,
                    loader: null,
                    page: 1,
                    ignoreCache: true,
                    cts.Token),
                cts.Token);

            if (cts.IsCancellationRequested) return;

            ShaderProjects.ReplaceAll(
                result.Projects.Select(project => new ModProjectItemViewModel(project, SelectShaderProject)));

            ShaderStatus = ShaderProjects.Count == 0 ? "没有找到光影" : string.Empty;
            LauncherLog.Info(
                $"光影搜索：\"{query}\"（{gameVersion ?? "全部"}），本页 {ShaderProjects.Count} 个");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            ShaderStatus = "搜索失败：" + exception.Message;
            LauncherLog.Warn($"光影搜索失败：{exception.Message}");
        }
        finally
        {
            if (ReferenceEquals(_shaderSearchCts, cts)) IsShaderLoading = false;
        }
    }

    private void SelectShaderProject(ModProjectItemViewModel item)
    {
        SelectedShaderProject = item;
        IsShaderDetailOpen = true;
        ShaderDetailTitle = item.Name;
        ShaderDetailDescription = item.Description;
        ShaderVersions.Clear();
        SelectedShaderFile = null;
        _ = LoadShaderVersionsAsync(item);
    }

    [RelayCommand]
    private void CloseShaderDetail()
    {
        _shaderDetailCts?.Cancel();
        IsShaderDetailOpen = false;
        SelectedShaderProject = null;
        SelectedShaderFile = null;
        ShaderVersions.Clear();
        ShaderDetailStatus = string.Empty;
    }

    private async Task LoadShaderVersionsAsync(ModProjectItemViewModel item)
    {
        _shaderDetailCts?.Cancel();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _shaderDetailCts = cts;

        ShaderDetailStatus = "正在获取文件列表…";

        var gameVersion = SelectedRemoteVersion?.Id;

        try
        {
            var versions = await Task.Run(
                () => ModCatalog.GetVersionsAsync(item.Project, null, null, cts.Token),
                cts.Token);

            if (cts.IsCancellationRequested) return;

            var files = versions
                .Where(version => string.IsNullOrWhiteSpace(gameVersion) ||
                                  version.GameVersions.Count == 0 ||
                                  version.GameVersions.Any(value =>
                                      string.Equals(value, gameVersion, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(version => version.Published ?? DateTimeOffset.MinValue)
                .Select(version => new ModVersionItemViewModel(version))
                .ToList();

            ShaderVersions.ReplaceAll(files);

            ShaderDetailStatus = versions.Count == 0
                ? "该光影没有可用文件"
                : files.Count == 0
                    ? $"没有适配 {gameVersion} 的文件"
                    : $"共 {files.Count} 个文件";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            ShaderDetailStatus = "获取文件失败：" + exception.Message;
            LauncherLog.Warn($"获取光影文件失败：{exception.Message}");
        }
    }

    [RelayCommand]
    private async Task DownloadSelectedShaderAsync()
    {
        if (SelectedShaderFile is not { } item) return;

        var version = item.Version;
        var directory = ShaderSaveFolder;
        var target = Path.Combine(directory, SanitizeModFileName(version.FileName));

        var task = TryCreateTask(
            $"光影 · {item.Title}",
            DownloadTaskKind.Generic,
            $"shader:{version.Platform}:{version.Id}");
        if (task is null) return;

        if (JumpToTasksAfterResourcePackDownload)
            EnterTaskSection();

        var directoryExisted = Directory.Exists(directory);

        task.StatusText = "正在下载…";
        Status = $"正在下载光影：{item.Title}";
        LauncherLog.Info($"下载光影 {item.Title} → {target}");

        try
        {
            var progress = new Progress<DownloadProgress>(report =>
            {
                if (report.Percent is double percent && percent > task.Percent)
                    task.Percent = Math.Min(percent, 99);

                if (report.BytesReceived > 0)
                    task.SpeedMeter.Feed(report.BytesReceived);

                task.StatusText = $"{report.BytesReceived / 1048576.0:0.0} MB";
                NotifyDownloadStats();
            });

            await Task.Run(
                () => DownloadClient.Shared.DownloadFileAsync(
                    version.DownloadUrls,
                    target,
                    version.Sha1,
                    version.Size > 0 ? version.Size : null,
                    progress,
                    task.Token),
                task.Token);

            task.Percent = 100;
            var fileName = Path.GetFileName(target);
            FinishTask(task, DownloadTaskState.Completed, $"已下载到 {directory}");
            ShaderDetailStatus = $"已下载：{fileName}";
            Status = $"光影已下载：{fileName}";

            if (OpenFolderAfterResourcePackDownload)
                RevealFile(target);
        }
        catch (OperationCanceledException)
        {
            FinishTask(task, DownloadTaskState.Canceled, "下载已取消");
            TryRemoveCreatedEmptyDirectory(target, directoryExisted);
        }
        catch (Exception exception)
        {
            LauncherLog.Error($"下载光影失败：{version.FileName}", exception);
            ShowDownloadError("下载光影", exception);
            FinishTask(task, DownloadTaskState.Failed, "下载失败");
            TryRemoveCreatedEmptyDirectory(target, directoryExisted);
        }
    }
}
