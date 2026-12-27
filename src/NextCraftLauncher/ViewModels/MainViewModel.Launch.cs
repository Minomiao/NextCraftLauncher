using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;
using Avalonia.Threading;
using NextCraftLauncher.Core.Auth;
using NextCraftLauncher.Core.Java;
using NextCraftLauncher.Core.Launch;
using NextCraftLauncher.Core.Logging;
using NextCraftLauncher.Core.Minecraft;
using NextCraftLauncher.Core.Settings;
using NextCraftLauncher.Download;
using NextCraftLauncher.Download.Java;
using NextCraftLauncher.Download.Loaders;
using NextCraftLauncher.Download.Minecraft;
using NextCraftLauncher.Download.Mods;
using NextCraftLauncher.Icons;
using NextCraftLauncher.Theme;

namespace NextCraftLauncher.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    /// <summary>游戏启动后启动器窗口需要做何处理（由主窗口订阅执行）。</summary>
    public event EventHandler<LauncherVisibilityAfterLaunch>? GameStarted;

    /// <summary>游戏退出后通知主窗口恢复显示。</summary>
    public event EventHandler? GameExited;

    private int _launcherWindowWidth;
    private int _launcherWindowHeight;
    private int _primaryScreenWidth;
    private int _primaryScreenHeight;
    private int _launchRunId;
    private int _activeGameCount;
    private bool _anyGameStartedInBatch;
    private bool _launchRequestPending;
    private bool _finishingGameStart;

    /// <summary>正在运行的版本目录 → 实例数；多开同一版本时最后一个退出才移除。</summary>
    private readonly Dictionary<string, int> _runningVersions = new(StringComparer.OrdinalIgnoreCase);

    private bool IsVersionRunning(VersionItemViewModel? version)
        => version is not null && IsVersionRunning(version.DirectoryPath);

    private bool IsVersionRunning(string directory)
        => AppSettings.NormalizePath(directory) is { } key && _runningVersions.ContainsKey(key);

    private void AddRunningVersion(string directory)
    {
        var key = AppSettings.NormalizePath(directory);
        if (key is null) return;

        _runningVersions.TryGetValue(key, out var count);
        _runningVersions[key] = count + 1;
        NotifyVersionRunningChanged();
    }

    private void RemoveRunningVersion(string directory)
    {
        var key = AppSettings.NormalizePath(directory);
        if (key is null || !_runningVersions.TryGetValue(key, out var count)) return;

        if (count <= 1) _runningVersions.Remove(key);
        else _runningVersions[key] = count - 1;
        NotifyVersionRunningChanged();
    }

    private void NotifyVersionRunningChanged()
    {
        OnPropertyChanged(nameof(CanManageSelectedVersion));
    }

    /// <summary>从点击启动到游戏窗口出现期间显示进度条。</summary>
    [ObservableProperty] private bool _isGameStarting;

    [ObservableProperty] private double _gameLaunchProgress;

    /// <summary>主窗口把自身尺寸与主屏幕工作区同步给启动设置使用。</summary>
    public void UpdateLauncherWindowMetrics(
        double windowWidth,
        double windowHeight,
        double screenWidth,
        double screenHeight)
    {
        _launcherWindowWidth = (int)Math.Round(windowWidth);
        _launcherWindowHeight = (int)Math.Round(windowHeight);
        _primaryScreenWidth = (int)Math.Round(screenWidth);
        _primaryScreenHeight = (int)Math.Round(screenHeight);
    }

    /// <summary>按「窗口大小」设置计算游戏窗口尺寸，并返回是否全屏。</summary>
    private (int Width, int Height, bool Fullscreen) ResolveGameWindow()
    {
        switch (_settings.GameWindowSize)
        {
            case GameWindowSizeMode.Fullscreen:
                return (854, 480, true);

            case GameWindowSizeMode.SameAsLauncher:
                return (
                    _launcherWindowWidth > 0 ? _launcherWindowWidth : 854,
                    _launcherWindowHeight > 0 ? _launcherWindowHeight : 480,
                    false);

            case GameWindowSizeMode.Custom:
                return (_settings.GameWindowWidth, _settings.GameWindowHeight, false);

            case GameWindowSizeMode.Maximized:
                return (
                    _primaryScreenWidth > 0 ? _primaryScreenWidth : 1280,
                    _primaryScreenHeight > 0 ? _primaryScreenHeight : 720,
                    false);

            default:
                return (854, 480, false);
        }
    }
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LaunchAsync()
    {
        // 正在扫描版本或已有一次启动正在进行时，点按钮不应该弹出“无法启动”。
        // 游戏启动完成后允许再启动另一个实例。
        if (IsBusy || _launchRequestPending || IsGameStarting) return;
        _launchRequestPending = true;

        if (IsMicrosoftAccount && !CanUseMicrosoftLogin)
        {
            _launchRequestPending = false;
            ShowLaunchNotice("正版登录暂不可用，请切换到离线账号后再启动。", "暂不可用");
            return;
        }

        if (IsMicrosoftAccount && !HasMicrosoftAccount)
        {
            _launchRequestPending = false;
            ShowLaunchNotice("已选择正版账号，但尚未登录：请点击上方的「登录」，或切换到离线账号。");
            return;
        }

        // 刚切换版本时解析可能还没结束，等它完成再用 _resolved，避免启动到上一个版本。
        await _detailsTask;

        if (!CanLaunch || _resolved is null || SelectedJava is null)
        {
            _launchRequestPending = false;
            var reason = LaunchWarning;
            if (string.IsNullOrWhiteSpace(reason))
            {
                reason = SelectedVersion is null
                    ? "还没有选择版本：请先在「版本」里选择要启动的版本。"
                    : "当前版本暂时无法启动。";
            }

            ShowLaunchNotice(reason);
            return;
        }

        _launchRequestPending = false;

        var launchVersionId = _resolved.Id;
        var launchVersionDirectory = _resolved.VersionDirectory;
        var launchGameDirectory = IsVersionIsolated ? _resolved.VersionDirectory : MinecraftDirectory;

        _activeGameCount++;
        IsLaunching = true;
        var runId = ++_launchRunId;
        _finishingGameStart = false;
        IsGameStarting = true;
        GameLaunchProgress = 8;
        Status = "正在启动...";

        GameCrashSummary? crashSummary = null;
        var crashExitCode = 0;

        try
        {
            AddRunningVersion(launchVersionDirectory);

            var (width, height, fullscreen) = ResolveGameWindow();

            if (!IsMicrosoftAccount && string.IsNullOrWhiteSpace(OfflineAccountInput) &&
                SelectedOfflineAccount is { Length: > 0 } lastOfflineName)
            {
                OfflineAccountInput = lastOfflineName;
            }

            var playerName = SelectedOfflineAccount ?? string.Empty;
            string? accessToken = null;
            string? uuid = null;
            string? xuid = null;

            if (IsMicrosoftAccount)
            {
                var session = await EnsureMicrosoftSessionAsync(_lifetime.Token);
                playerName = session.Name;
                accessToken = session.AccessToken;
                uuid = session.Uuid;
                xuid = session.Xuid;
            }

            GameLaunchProgress = 30;

            var options = new LaunchOptions(
                playerName, MemoryMb, IsVersionIsolated, width, height, fullscreen, accessToken, uuid, xuid);
            var plan = LaunchPlanBuilder.Build(_resolved, SelectedJava, options);

            GameLaunchProgress = 45;
            LauncherLog.Info($"启动游戏：{_resolved.Id}（Java {SelectedJava.MajorVersion}）");

            // 游戏输出直接在当前线程写入日志，不占用 UI 线程；
            // 同时用常见启动日志兜底判断游戏窗口已出现，并保留最后一段用于崩溃诊断。
            var recentGameLines = new List<string>();
            var recentGameLinesGate = new object();
            var gameLog = new InlineProgress<string>(line =>
            {
                LauncherLog.Game(line);
                lock (recentGameLinesGate)
                {
                    recentGameLines.Add(line);
                    if (recentGameLines.Count > 160) recentGameLines.RemoveAt(0);
                }

                if (IsGameWindowLogLine(line))
                    Dispatcher.UIThread.Post(() => _ = FinishGameStartingAsync(runId));
            });
            var visibility = _settings.LauncherVisibility;
            var launchStartedAt = DateTime.Now;

            var exitCode = await GameLauncher.RunAsync(
                plan,
                gameLog,
                _settings.GameProcessPriority,
                () =>
                {
                    _anyGameStartedInBatch = true;
                    GameLaunchProgress = 70;
                    GameStarted?.Invoke(this, visibility);
                },
                () => Dispatcher.UIThread.Post(() => _ = FinishGameStartingAsync(runId)),
                _lifetime.Token);

            if (runId == _launchRunId)
                Status = exitCode == 0 ? "游戏已退出" : $"游戏异常退出（代码 {exitCode}）";

            if (exitCode != 0)
            {
                crashExitCode = exitCode;

                List<string> snapshot;
                lock (recentGameLinesGate) snapshot = new List<string>(recentGameLines);
                crashSummary = await Task.Run(() => GameCrashAnalyzer.Inspect(
                    launchGameDirectory, launchVersionDirectory, exitCode, snapshot, launchStartedAt));
            }

            LauncherLog.Info($"游戏退出，代码 {exitCode}");
        }
        catch (OperationCanceledException)
        {
            if (runId == _launchRunId) Status = "启动已取消";
            LauncherLog.Warn("启动已取消");
        }
        catch (Exception exception)
        {
            if (runId == _launchRunId) Status = "启动失败";
            LauncherLog.Error("启动失败", exception);
            ShowDownloadError($"启动 {launchVersionId}", exception);
        }
        finally
        {
            RemoveRunningVersion(launchVersionDirectory);
            if (_activeGameCount > 0) _activeGameCount--;
            IsLaunching = _activeGameCount > 0;

            // 只清理属于最新一次启动的进度条状态；旧实例退出不能打断新实例的启动进度。
            if (runId == _launchRunId)
            {
                _finishingGameStart = false;
                IsGameStarting = false;
                GameLaunchProgress = 0;
            }

            if (_anyGameStartedInBatch && _activeGameCount == 0)
            {
                _anyGameStartedInBatch = false;
                GameExited?.Invoke(this, EventArgs.Empty);
            }

            if (crashSummary is not null)
                ShowGameCrash(launchVersionId, crashExitCode, crashSummary);
        }
    }

    private static bool IsGameWindowLogLine(string line) =>
        line.Contains("Backend library:", StringComparison.Ordinal) ||
        line.Contains("LWJGL Version:", StringComparison.Ordinal) ||
        line.Contains("Created:", StringComparison.Ordinal) ||
        line.Contains("Sound engine started", StringComparison.Ordinal);

    /// <summary>游戏窗口出现后平滑把进度补到 100%，停留片刻再收起进度条。</summary>
    private async Task FinishGameStartingAsync(int runId)
    {
        if (runId != _launchRunId || !IsGameStarting || _finishingGameStart) return;
        _finishingGameStart = true;

        const int steps = 8;
        var start = Math.Min(GameLaunchProgress, 95);

        for (var step = 1; step <= steps; step++)
        {
            if (runId != _launchRunId || !IsGameStarting) return;

            GameLaunchProgress = start + (100 - start) * step / steps;
            try
            {
                await Task.Delay(190, _lifetime.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        if (runId != _launchRunId || !IsGameStarting) return;
        GameLaunchProgress = 100;

        try
        {
            await Task.Delay(500, _lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (runId == _launchRunId && IsGameStarting) IsGameStarting = false;
    }

    public async Task SetPreferredJavaAsync(string javaPath)
    {
        _settings.JavaPath = javaPath;
        _settings.Save();

        await RefreshJavaAsync();

        var selected = JavaRuntimes.FirstOrDefault(runtime =>
            string.Equals(runtime.Path, javaPath, StringComparison.OrdinalIgnoreCase));

        if (selected is not null) SelectedJava = selected;
    }

    private async Task RefreshJavaAsync()
    {
        var runtimes = await JavaLocator.DiscoverAsync(MinecraftDirectory, _settings.JavaPath, _lifetime.Token);

        JavaRuntimes.Clear();
        foreach (var runtime in runtimes)
            JavaRuntimes.Add(runtime);

        LauncherLog.Info($"Java 发现完成：{JavaRuntimes.Count} 个运行时");

        SelectedJava = JavaLocator.SelectBest(JavaRuntimes, _resolved?.RequiredJavaMajor ?? 8);
        UpdateLaunchWarning();
    }

    private async Task LoadDetailsAsync(VersionItemViewModel? item)
    {
        var revision = ++_detailsRevision;

        if (item is null)
        {
            _resolved = null;
            VersionDetails = "请选择左侧版本。";
            OnPropertyChanged(nameof(IsolationDescription));
            UpdateLaunchWarning();
            return;
        }

        VersionDetails = "正在解析版本...";

        // 切换版本时不清空上一份解析结果：否则启动按钮会先变灰、警告文字会先消失，
        // 解析完再变回来，看起来就像在闪。启动命令会等这次解析完成后再校验。

        try
        {
            var resolved = await Task.Run(
                () => VersionResolver.Resolve(MinecraftDirectory, item.Id, _settings.DefaultIsolation),
                _lifetime.Token);
            if (revision != _detailsRevision) return;

            _resolved = resolved;
            IsVersionIsolated = resolved.Isolation.IsIsolated;
            OnPropertyChanged(nameof(EffectiveGameDirectory));
            OnPropertyChanged(nameof(IsolationDescription));
            VersionDetails = BuildDetailsText(resolved);

            var bestJava = JavaLocator.SelectBest(JavaRuntimes, resolved.RequiredJavaMajor);
            if (bestJava is not null) SelectedJava = bestJava;

            UpdateLaunchWarning();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (revision != _detailsRevision) return;

            _resolved = null;
            VersionDetails = "解析失败: " + exception.Message;
            OnPropertyChanged(nameof(IsolationDescription));
            UpdateLaunchWarning();
        }
    }

    private static string BuildDetailsText(ResolvedVersion version)
    {
        var lines = new List<string>
        {
            $"版本: {version.Id}",
            $"类型: {version.Merged.Type ?? "未知"}",
            $"需要 Java: {version.RequiredJavaMajor}",
            $"依赖库: {version.Libraries.Count} 个",
            $"版本隔离: {version.Isolation.Description}",
            $"缺失文件: {version.MissingFiles.Count} 个",
        };

        if (version.MissingFiles.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("缺失示例:");
            foreach (var file in version.MissingFiles.Take(5))
                lines.Add("  " + file);
        }

        return string.Join(Environment.NewLine, lines);
    }

    private void UpdateLaunchWarning()
    {
        if (_resolved is null)
        {
            LaunchWarning = null;
            OnPropertyChanged(nameof(CanLaunch));
            OnPropertyChanged(nameof(CanDownloadJava));
            OnPropertyChanged(nameof(RequiredJavaDescription));
            return;
        }

        if (!_resolved.IsComplete)
        {
            LaunchWarning = $"缺少 {_resolved.MissingFiles.Count} 个必要文件（客户端 jar / 依赖库 / 资源索引），当前无法启动。";
        }
        else if (SelectedJava is null)
        {
            LaunchWarning = $"未找到可用 Java，需要 Java {_resolved.RequiredJavaMajor}+。";
        }
        else if (SelectedJava.MajorVersion < _resolved.RequiredJavaMajor)
        {
            LaunchWarning = $"当前 Java {SelectedJava.MajorVersion} 低于所需的 Java {_resolved.RequiredJavaMajor}。";
        }
        else if (IsMicrosoftAccount && !HasMicrosoftAccount)
        {
            LaunchWarning = "已选择正版账号，但尚未登录：请点击上方的「登录」，或切换到离线账号。";
        }
        else
        {
            LaunchWarning = null;
        }

        OnPropertyChanged(nameof(CanLaunch));
        OnPropertyChanged(nameof(CanDownloadJava));
        OnPropertyChanged(nameof(RequiredJavaDescription));
    }
}
