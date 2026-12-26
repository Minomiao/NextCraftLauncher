using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using NextCraftLauncher.Core.Logging;
using NextCraftLauncher.Core.Settings;
using NextCraftLauncher.Theme;
using NextCraftLauncher.ViewModels;
using NextCraftLauncher.Views;

namespace NextCraftLauncher;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        LauncherLog.Initialize();
        AppSettings.EnsureUserDirectory();

        // 颜色资源必须在创建窗口之前注册，窗口与样式里的 DynamicResource 才能解析到。
        try
        {
            Palette.Register(this);
            Typography.Register(this);
        }
        catch (Exception exception)
        {
            LauncherLog.Error("注册颜色资源失败", exception);
            throw;
        }

        // 深浅色模式在建窗口前应用，避免启动画面与主窗口先按系统主题绘制再切换。
        RequestedThemeVariant = AppSettings.Load().ThemeMode switch
        {
            ThemeMode.Light => ThemeVariant.Light,
            ThemeMode.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            LauncherLog.Error("未处理异常", args.ExceptionObject as Exception);

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LauncherLog.Error("未观察的任务异常", args.Exception);
            args.SetObserved();
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var splash = new SplashWindow();
            desktop.MainWindow = splash;
            splash.Show();

            // 让启动画面先画出首帧。紧接着的初始化与主窗口解析会长时间占用 UI 线程，
            // 若在同一个调用栈里直接开始，启动画面可能一次都没绘制就被替换掉。
            Dispatcher.UIThread.Post(
                () => _ = StartMainWindowAsync(desktop, splash),
                DispatcherPriority.Background);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task StartMainWindowAsync(
        IClassicDesktopStyleApplicationLifetime desktop,
        SplashWindow splash)
    {
        splash.SetProgress(10, "正在读取配置…");
        var viewModel = new MainViewModel();
        desktop.Exit += (_, _) => viewModel.Dispose();

        LauncherLog.Info("启动界面：开始初始化");

        var startedAt = DateTimeOffset.UtcNow;

        try
        {
            await viewModel.InitializeAsync((value, status) => splash.SetProgress(value, status));
        }
        catch (Exception exception)
        {
            // 初始化失败也让主界面打开，界面里会显示具体错误。
            LauncherLog.Error("启动初始化失败", exception);
        }

        // 主窗口的 XAML 解析与首次布局需要几百毫秒；放在启动画面的最短停留期内完成，
        // 这样等待时间被利用起来，而不是先等满再解析。
        splash.SetProgress(72, "正在准备界面…");
        var buildWatch = System.Diagnostics.Stopwatch.StartNew();
        var window = new MainWindow
        {
            DataContext = viewModel,
        };
        var buildMilliseconds = buildWatch.ElapsedMilliseconds;

        // 保持启动画面至少一小段时间，避免一闪而过。
        var minimum = TimeSpan.FromMilliseconds(600);
        var remaining = minimum - (DateTimeOffset.UtcNow - startedAt);
        if (remaining > TimeSpan.Zero)
            await Task.Delay(remaining);

        if (!splash.IsVisible)
        {
            viewModel.Dispose();
            return;
        }

        splash.SetProgress(80, "正在预热界面…");

        // 下载页、设置页的首次布局与模板解析需要几百毫秒。趁启动画面还在、窗口还完全透明时先跑一遍，
        // 用户第一次点开这两个页面时就只剩几毫秒。启动画面是静态的，这一小段不会被察觉。
        var warmWatch = System.Diagnostics.Stopwatch.StartNew();
        window.Opacity = 0;
        window.Show();
        window.Activate();
        desktop.MainWindow = window;
        var shownMilliseconds = warmWatch.ElapsedMilliseconds;

        try
        {
            await WarmUpPagesAsync(viewModel);
        }
        catch (Exception exception)
        {
            // 预热失败不影响启动，只是第一次打开这些页面会稍慢。
            LauncherLog.Warn($"预热页面失败：{exception.Message}");
        }
        finally
        {
            window.Opacity = 1;
        }

        splash.SetProgress(94, "即将完成…");

        // 只把 Opacity 改回 1 并不代表已经画好了：合成器还没渲染新的一帧，
        // 马上关掉启动画面就会先露出一块空白或只画了一半的窗口。
        var paintWatch = System.Diagnostics.Stopwatch.StartNew();
        await WaitForPaintAsync(window, 2);
        var paintMilliseconds = paintWatch.ElapsedMilliseconds;

        splash.SetProgress(100, "欢迎回来");
        splash.Close();

        // 界面已经画好且启动画面已收起，再开始联网预取。
        viewModel.StartBackgroundWork();

        LauncherLog.Info(
            $"进入主界面（窗口构建 {buildMilliseconds} ms，显示 {buildWatch.ElapsedMilliseconds} ms，" +
            $"窗口 {shownMilliseconds} ms，预热 {warmWatch.ElapsedMilliseconds - shownMilliseconds} ms，" +
            $"绘制 {paintMilliseconds} ms）");
    }

    /// <summary>
    /// 预热各页面：切过去让它完成一次完整布局，再切回启动页。
    /// 全程通过 Dispatcher 让出，不在调用线程上同步等待。
    /// </summary>
    private static async Task WarmUpPagesAsync(MainViewModel viewModel)
    {
        viewModel.ShowDownloadPageCommand.Execute(null);
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);

        viewModel.ShowSettingsPageCommand.Execute(null);
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);

        viewModel.ShowLaunchPageCommand.Execute(null);
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
    }

    /// <summary>等待窗口真正渲染出若干帧，而不是只等属性变更完成。</summary>
    private static async Task WaitForPaintAsync(TopLevel topLevel, int frames)
    {
        for (var index = 0; index < frames; index++)
        {
            var painted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            topLevel.RequestAnimationFrame(_ => Dispatcher.UIThread.Post(() => painted.TrySetResult()));

            // 万一没有新帧（例如窗口被最小化），也不要卡住启动流程。
            await Task.WhenAny(painted.Task, Task.Delay(TimeSpan.FromMilliseconds(1000)));
        }
    }
}
