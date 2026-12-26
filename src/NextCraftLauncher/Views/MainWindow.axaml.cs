using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NextCraftLauncher.Core.Auth;
using NextCraftLauncher.Core.Logging;
using NextCraftLauncher.Core.Settings;
using NextCraftLauncher.Icons;
using NextCraftLauncher.Theme;
using NextCraftLauncher.ViewModels;

namespace NextCraftLauncher.Views;

public partial class MainWindow : Window
{
    /// <summary>弹窗打开时背景的高斯模糊半径；别太强，淡一点更清爽。</summary>
    private const double BackdropBlurRadius = 6;

    /// <summary>错误卡片打开时，背景模糊从无到有地出现。</summary>
    private static readonly Animation BackdropBlurAnimation = new()
    {
        Duration = TimeSpan.FromMilliseconds(450),
        Easing = new CubicEaseOut(),
        FillMode = FillMode.Forward,
        Children =
        {
            new KeyFrame
            {
                Cue = new Cue(0d),
                Setters = { new Setter(BlurEffect.RadiusProperty, 0d) },
            },
            new KeyFrame
            {
                Cue = new Cue(1d),
                Setters = { new Setter(BlurEffect.RadiusProperty, BackdropBlurRadius) },
            },
        },
    };

    private MainViewModel? _viewModel;

    /// <summary>指示器的横向位移，与 <see cref="NavIndicator"/> 的宽度一起构成完整的滑动动画。</summary>
    private readonly TranslateTransform _navIndicatorOffset = new();

    /// <summary>指示器的缩放，按下时先收一下再弹回。</summary>
    private readonly ScaleTransform _navIndicatorScale = new();

    /// <summary>三个按钮文字的缩放，按住时与高亮一起收放。</summary>
    private readonly ScaleTransform _navLaunchScale = new();
    private readonly ScaleTransform _navDownloadScale = new();
    private readonly ScaleTransform _navSettingsScale = new();

    /// <summary>横向移动超过这个距离才算是拖动（否则只是点击）。</summary>
    private const double NavDragThreshold = 4;

    /// <summary>按下时：高亮与文字先缩小再放大回原尺寸。</summary>
    private static readonly Transitions NavSquashIn = new()
    {
        new DoubleTransition
        {
            Property = ScaleTransform.ScaleXProperty,
            Duration = TimeSpan.FromMilliseconds(90),
            Easing = new CubicEaseOut(),
        },
        new DoubleTransition
        {
            Property = ScaleTransform.ScaleYProperty,
            Duration = TimeSpan.FromMilliseconds(90),
            Easing = new CubicEaseOut(),
        },
    };

    private static readonly Transitions NavSquashOut = new()
    {
        new DoubleTransition
        {
            Property = ScaleTransform.ScaleXProperty,
            Duration = TimeSpan.FromMilliseconds(170),
            Easing = new CubicEaseOut(),
        },
        new DoubleTransition
        {
            Property = ScaleTransform.ScaleYProperty,
            Duration = TimeSpan.FromMilliseconds(170),
            Easing = new CubicEaseOut(),
        },
    };

    /// <summary>缩小到原尺寸的这个比例。</summary>
    private const double NavSquashScale = 0.9;

    /// <summary>指示器从当前页滑到目标页时的过渡。</summary>
    private static readonly Transitions NavIndicatorSizeTransition = new()
    {
        new DoubleTransition
        {
            Property = Layoutable.WidthProperty,
            Duration = TimeSpan.FromMilliseconds(220),
            Easing = new CubicEaseOut(),
        },
    };

    private static readonly Transitions NavIndicatorSlideTransition = new()
    {
        new DoubleTransition
        {
            Property = TranslateTransform.XProperty,
            Duration = TimeSpan.FromMilliseconds(220),
            Easing = new CubicEaseOut(),
        },
    };

    /// <summary>改名弹窗的遮罩 / 卡片淡入。</summary>
    private static readonly Transitions VersionInputFade = new()
    {
        new DoubleTransition
        {
            Property = Visual.OpacityProperty,
            Duration = TimeSpan.FromMilliseconds(320),
            Easing = new CubicEaseOut(),
        },
    };

    private static readonly Transitions VersionInputTilt = new()
    {
        new DoubleTransition
        {
            Property = RotateTransform.AngleProperty,
            Duration = TimeSpan.FromMilliseconds(560),
            Easing = new CubicEaseOut(),
        },
    };

    private static readonly Transitions VersionInputOffset = new()
    {
        new DoubleTransition
        {
            Property = TranslateTransform.YProperty,
            Duration = TimeSpan.FromMilliseconds(560),
            Easing = new BackEaseOut(),
        },
    };

    public MainWindow()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ReportMetrics();

        // 标题栏品牌/返回按钮的位移由代码驱动，初始化时先把两者的最终位置建好。
        BrandText.RenderTransform = _brandTransform;
        BrandBackButton.RenderTransform = _backTransform;
        VersionTitle.RenderTransform = _versionTitleTransform;

        // 改名对话框进场：与提示卡片一致的“斜着落下再放平”。
        _versionInputTilt = new RotateTransform(-4.5)
        {
            Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = RotateTransform.AngleProperty,
                    Duration = TimeSpan.FromMilliseconds(560),
                    Easing = new CubicEaseOut(),
                },
            },
        };
        _versionInputOffset = new TranslateTransform(0, -28)
        {
            Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = TranslateTransform.YProperty,
                    Duration = TimeSpan.FromMilliseconds(560),
                    Easing = new BackEaseOut(),
                },
            },
        };
        VersionInputCard.RenderTransform = new TransformGroup
        {
            Children = { _versionInputTilt, _versionInputOffset },
        };
        VersionInputCard.RenderTransformOrigin = RelativePoint.Center;
        ApplyTitleBarState(_viewModel?.IsSubPageOpen == true);

        // 导航按钮所在区域支持左右拖拽切页（按下后再横向拖）。
        var transform = new TransformGroup();
        transform.Children.Add(_navIndicatorOffset);
        transform.Children.Add(_navIndicatorScale);
        NavIndicator.RenderTransform = transform;

        // 按钮文字与高亮一起缩放，所以各自带一个以中心为原点的缩放。
        foreach (var (button, scale) in new[]
        {
            (NavLaunchButton, _navLaunchScale),
            (NavDownloadButton, _navDownloadScale),
            (NavSettingsButton, _navSettingsScale),
        })
        {
            button.RenderTransform = scale;
            button.RenderTransformOrigin = RelativePoint.Center;
        }

        NavBar.AddHandler(PointerPressedEvent, OnNavPointerPressed, RoutingStrategies.Tunnel);
        NavBar.AddHandler(PointerMovedEvent, OnNavPointerMoved, RoutingStrategies.Tunnel);
        NavBar.AddHandler(PointerReleasedEvent, OnNavPointerReleased, RoutingStrategies.Tunnel);
        NavBar.LayoutUpdated += OnNavBarLayoutUpdated;

        // 子页面（标题栏出现返回按钮）按 Esc 返回，与点返回按钮一致。
        KeyDown += OnWindowKeyDown;
    }

    /// <summary>子页面按 Esc 返回；有弹窗盖在页面上时不响应。</summary>
    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || e.Handled) return;
        if (_viewModel is not { IsSubPageOpen: true } viewModel) return;

        if (viewModel.IsVersionInputDialogOpen)
        {
            if (viewModel.CancelVersionInputCommand.CanExecute(null))
            {
                viewModel.CancelVersionInputCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (viewModel.IsMessageCardOpen ||
            viewModel.IsVersionDeleteDialogOpen ||
            viewModel.IsLoginDialogOpen)
        {
            return;
        }

        if (!viewModel.GoBackCommand.CanExecute(null)) return;

        viewModel.GoBackCommand.Execute(null);
        e.Handled = true;
    }

    private bool _navPressed;
    private bool _navDragging;
    private bool _navPageChanged;
    private double _navPressX;
    private IDisposable? _navSquashTimer;

    private readonly TranslateTransform _brandTransform = new();
    private readonly TranslateTransform _backTransform = new();
    private readonly TranslateTransform _versionTitleTransform = new();
    private readonly RotateTransform _versionInputTilt;
    private readonly TranslateTransform _versionInputOffset;
    private bool? _titleBarState;
    private DispatcherTimer? _titleBarTimer;
    private DispatcherTimer? _versionTitleHideTimer;
    private int _versionTitleRevision;

    /// <summary>一整段（品牌收起 + 按钮进入）的时长。</summary>
    private const double TitleBarFullDuration = 600;

    /// <summary>品牌与按钮的滑动距离。</summary>
    private const double TitleBarSlide = 32;

    /// <summary>品牌退场结束时的进度；到这时已经基本看不见了。</summary>
    private const double TitleBarOutEnd = 0.38;

    /// <summary>按钮进场开始的进度；与品牌退场叠一小段，避免中间出现空档。</summary>
    private const double TitleBarInStart = 0.24;

    /// <summary>标题栏左侧的切换进度：0 = 品牌完全显示，1 = 返回按钮完全显示。</summary>
    private double _titleBarProgress;
    private double _titleBarFrom;
    private double _titleBarTo;
    private long _titleBarStart;
    private double _titleBarDuration = TitleBarFullDuration;

    /// <summary>标题栏左侧切换：先把当前元素收起，再让另一个进入。</summary>
    private void StartTitleBarTransition(bool subPage)
    {
        if (Motion.Reduced)
        {
            ApplyTitleBarState(subPage);
            return;
        }

        _titleBarState = subPage;

        var target = subPage ? 1d : 0d;
        _titleBarFrom = _titleBarProgress;
        _titleBarTo = target;

        // 从当前进度接着走：中途反向不会让元素跳回起点。
        _titleBarDuration = TitleBarFullDuration * Math.Abs(target - _titleBarFrom);
        if (_titleBarDuration < 1)
        {
            ApplyTitleBarState(subPage);
            return;
        }

        _titleBarStart = Environment.TickCount64;

        _titleBarTimer ??= new DispatcherTimer(
            TimeSpan.FromMilliseconds(15),
            DispatcherPriority.Render,
            (_, _) => TickTitleBar());

        _titleBarTimer.Start();
        TickTitleBar();
    }

    private void TickTitleBar()
    {
        var elapsed = Environment.TickCount64 - _titleBarStart;
        var t = _titleBarDuration <= 0 ? 1 : Math.Min(1, elapsed / _titleBarDuration);

        _titleBarProgress = _titleBarFrom + (_titleBarTo - _titleBarFrom) * t;
        ApplyTitleBarProgress(_titleBarProgress);

        if (t < 1) return;

        _titleBarProgress = _titleBarTo;
        ApplyTitleBarState(_titleBarState == true);
    }

    /// <summary>按进度摆放两个元素：品牌先带走，后半段按钮进来，中间留一小段重叠。</summary>
    private void ApplyTitleBarProgress(double progress)
    {
        var outProgress = Ease(Math.Clamp(progress / TitleBarOutEnd, 0, 1));
        var inProgress = Ease(Math.Clamp((progress - TitleBarInStart) / (1 - TitleBarInStart), 0, 1));

        BrandText.Opacity = 1 - outProgress;
        _brandTransform.X = -TitleBarSlide * outProgress;
        BrandBackButton.Opacity = inProgress;
        _backTransform.X = TitleBarSlide * (1 - inProgress);
        BrandBackButton.IsHitTestVisible = inProgress > 0.5;

        // 进入次级页面时顶部导航一并收起，和返回按钮的进场共用同一进度。
        NavBar.Opacity = 1 - outProgress;
        NavBar.IsHitTestVisible = outProgress <= 0.5;
    }

    private static double Ease(double t) => 1 - Math.Pow(1 - t, 3);

    /// <summary>直接落位：用于初始化，或动画结束。</summary>
    private void ApplyTitleBarState(bool subPage)
    {
        _titleBarState = subPage;
        _titleBarTimer?.Stop();

        _titleBarProgress = subPage ? 1 : 0;
        _titleBarFrom = _titleBarProgress;
        _titleBarTo = _titleBarProgress;
        _titleBarDuration = 0;

        ApplyTitleBarProgress(_titleBarProgress);
    }

    /// <summary>标题栏版本名进场：稍晚淡入并向右归位。</summary>
    private void ShowVersionTitle()
    {
        _versionTitleHideTimer?.Stop();

        if (Motion.Reduced)
        {
            ++_versionTitleRevision;
            VersionTitle.Transitions = null;
            _versionTitleTransform.Transitions = null;
            VersionTitle.IsVisible = true;
            VersionTitle.Opacity = 1;
            _versionTitleTransform.X = 0;
            return;
        }

        // 先把起点落定，再挂过渡；否则标题会先淡出一次再淡入，看起来就是闪一下。
        VersionTitle.Transitions = null;
        _versionTitleTransform.Transitions = null;
        VersionTitle.IsVisible = true;
        VersionTitle.Opacity = 0;
        _versionTitleTransform.X = 16;

        var delay = TimeSpan.FromMilliseconds(120);

        VersionTitle.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = TimeSpan.FromMilliseconds(260),
                Delay = delay,
                Easing = new CubicEaseOut(),
            },
        };

        _versionTitleTransform.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = TranslateTransform.XProperty,
                Duration = TimeSpan.FromMilliseconds(260),
                Delay = delay,
                Easing = new CubicEaseOut(),
            },
        };

        // 等这一轮渲染记下起始值，再设终点。
        var revision = ++_versionTitleRevision;
        Dispatcher.UIThread.Post(
            () =>
            {
                if (revision != _versionTitleRevision) return;

                VersionTitle.Opacity = 1;
                _versionTitleTransform.X = 0;
            },
            DispatcherPriority.Background);
    }

    /// <summary>标题栏版本名退场：先淡出，再隐藏。</summary>
    private void HideVersionTitle()
    {
        if (!VersionTitle.IsVisible) return;

        if (Motion.Reduced)
        {
            ++_versionTitleRevision;
            VersionTitle.Transitions = null;
            _versionTitleTransform.Transitions = null;
            VersionTitle.Opacity = 0;
            _versionTitleTransform.X = 8;
            VersionTitle.IsVisible = false;
            return;
        }

        ++_versionTitleRevision;

        VersionTitle.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = TimeSpan.FromMilliseconds(180),
                Easing = new CubicEaseOut(),
            },
        };

        _versionTitleTransform.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = TranslateTransform.XProperty,
                Duration = TimeSpan.FromMilliseconds(180),
                Easing = new CubicEaseOut(),
            },
        };

        VersionTitle.Opacity = 0;
        _versionTitleTransform.X = 8;

        _versionTitleHideTimer ??= new DispatcherTimer(
            TimeSpan.FromMilliseconds(220),
            DispatcherPriority.Normal,
            (_, _) =>
            {
                _versionTitleHideTimer!.Stop();
                VersionTitle.IsVisible = false;
            });

        _versionTitleHideTimer.Stop();
        _versionTitleHideTimer.Start();
    }

    /// <summary>当前正跟着高亮一起缩小的按钮文字；没按住时为 null。</summary>
    private ScaleTransform? _navSquashTextScale;

    /// <summary>导航按钮顺序，与从左到右的页面顺序一致。</summary>
    private static readonly AppPage[] NavPages = { AppPage.Launch, AppPage.Download, AppPage.Settings };

    /// <summary>按下时缓存下来的按钮位置；拖动过程中不变，避免每次移动都重新换算。</summary>
    private Rect[]? _navDragRects;

    /// <summary>待处理的最新指针横坐标，每帧只应用一次。</summary>
    private double? _navPendingX;
    private bool _navUpdateQueued;

    /// <summary>指示器上一次被设置到的位置；布局变化时用来判断是否需要重新贴齐。</summary>
    private Rect? _navIndicatorTarget;

    private void OnNavPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (!TryGetNavRects(out var rects)) return;

        _navDragRects = rects;
        _navPressX = e.GetPosition(NavBar).X;
        _navPressed = true;
        _navDragging = false;
        _navPageChanged = false;

        SquashNav();
    }

    private void OnNavPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_navPressed) return;

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            EndNavPress();
            return;
        }

        var x = e.GetPosition(NavBar).X;
        if (!_navDragging)
        {
            if (Math.Abs(x - _navPressX) < NavDragThreshold) return;

            // 真的开始拖了：高亮之后由代码直接落位。
            _navDragging = true;
            UseNavIndicatorTransitions(false);
        }

        FollowNavPointer(x);
    }

    private void OnNavPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var wasPageChanged = _navPageChanged;
        EndNavPress();

        if (!wasPageChanged) return;

        // 拖拽已经切过页了，吞掉这次释放，避免按钮再触发一次点击把页切回去。
        e.Handled = true;
    }

    /// <summary>松开或失去指针：按住期间保持缩小，松开后恢复；拖动结束后让高亮滑到当前页。</summary>
    private void EndNavPress()
    {
        if (!_navPressed) return;

        _navPressed = false;
        _navDragRects = null;
        _navPendingX = null;

        _navSquashTimer?.Dispose();
        _navSquashTimer = null;
        ReleaseNavSquash();

        if (!_navDragging) return;

        _navDragging = false;
        _navPageChanged = false;

        SnapNavIndicator(animate: true);
    }

    /// <summary>拖动中：切换页面，并把高亮位置交给本帧稍后统一应用。</summary>
    private void FollowNavPointer(double x)
    {
        if (_viewModel is null || _navDragRects is not { } rects) return;

        var index = NavPageIndex(x, rects);
        if (NavPages[index] != _viewModel.CurrentPage) SwitchPage(NavPages[index]);

        _navPendingX = x;
        if (_navUpdateQueued) return;

        // 指针事件可能远高于刷新率，每帧只处理最后一次。
        _navUpdateQueued = true;
        Dispatcher.UIThread.Post(FlushNavIndicator, DispatcherPriority.Render);
    }

    private void FlushNavIndicator()
    {
        _navUpdateQueued = false;

        var x = _navPendingX;
        _navPendingX = null;

        if (x is not { } value || !_navDragging) return;
        if (_navDragRects is not { } rects) return;

        ApplyNavIndicator(NavIndicatorRect(value, rects));
    }

    /// <summary>按下时的“缩小再放大”：高亮与它盖住的按钮文字一起收放。</summary>
    private void SquashNav()
    {
        if (Motion.Reduced) return;

        _navSquashTimer?.Dispose();
        _navSquashTimer = null;

        // 上一次动画可能还没回到原尺寸，先归位再重来。
        foreach (var scale in new[] { _navIndicatorScale, _navLaunchScale, _navDownloadScale, _navSettingsScale })
        {
            scale.Transitions = null;
            scale.ScaleX = 1;
            scale.ScaleY = 1;
        }

        _navSquashTextScale = _viewModel is null ? null : NavButtonScale(_viewModel.CurrentPage);

        SetNavSquash(NavSquashScale, NavSquashIn, _navSquashTextScale);

        _navSquashTimer = DispatcherTimer.RunOnce(() =>
        {
            _navSquashTimer = null;

            // 还按着就停在缩小后的尺寸，等松开再恢复。
            if (_navPressed) return;

            ReleaseNavSquash();
        }, TimeSpan.FromMilliseconds(95));
    }

    private void ReleaseNavSquash()
    {
        SetNavSquash(1, NavSquashOut, _navSquashTextScale);
        _navSquashTextScale = null;
    }

    /// <summary>拖动中让被高亮盖住的按钮文字一起保持缩小。</summary>
    private void FollowSquashText(Rect rect)
    {
        if (!_navPressed || _navDragRects is not { } rects) return;

        var scale = NavButtonScale(NavPages[NavPageIndex(rect.Center.X, rects)]);
        if (ReferenceEquals(scale, _navSquashTextScale)) return;

        if (_navSquashTextScale is { } previous)
            SetNavSquashText(previous, 1, NavSquashOut);

        _navSquashTextScale = scale;
        SetNavSquashText(scale, NavSquashScale, NavSquashIn);
    }

    private void SetNavSquash(double value, Transitions transitions, ScaleTransform? textScale)
    {
        _navIndicatorScale.Transitions = transitions;
        _navIndicatorScale.ScaleX = value;
        _navIndicatorScale.ScaleY = value;

        if (textScale is null) return;

        SetNavSquashText(textScale, value, transitions);
    }

    private static void SetNavSquashText(ScaleTransform scale, double value, Transitions transitions)
    {
        scale.Transitions = transitions;
        scale.ScaleX = value;
        scale.ScaleY = value;
    }

    private ScaleTransform NavButtonScale(AppPage page) => page switch
    {
        AppPage.Download => _navDownloadScale,
        AppPage.Settings => _navSettingsScale,
        _ => _navLaunchScale,
    };

    /// <summary>指针落在哪个按钮的区间内；按按钮之间空隙的中点划分，越界时取两端。</summary>
    private static int NavPageIndex(double x, Rect[] rects)
    {
        for (var i = 0; i < rects.Length - 1; i++)
        {
            if (x < (rects[i].Right + rects[i + 1].X) / 2) return i;
        }

        return rects.Length - 1;
    }

    /// <summary>
    /// 高亮以指针为中心，宽度在相邻按钮之间平滑过渡；指针移出按钮区域后停在边界上不再跟随。
    /// </summary>
    private static Rect NavIndicatorRect(double x, Rect[] rects)
    {
        var left = rects[0].X;
        var right = rects[^1].Right;
        var pointer = Math.Clamp(x, left, right);

        var index = 0;
        while (index < rects.Length - 2 && pointer > rects[index + 1].Center.X) index++;

        var width = rects[index].Width;
        if (index < rects.Length - 1 && pointer > rects[index].Center.X)
        {
            var span = rects[index + 1].Center.X - rects[index].Center.X;
            var t = Math.Clamp((pointer - rects[index].Center.X) / span, 0d, 1d);
            width += (rects[index + 1].Width - rects[index].Width) * t;
        }

        var start = Math.Clamp(pointer - width / 2, left, right - width);
        return new Rect(start, rects[0].Y, width, rects[0].Height);
    }

    private void SetNavIndicator(Rect rect, bool animate)
    {
        UseNavIndicatorTransitions(animate);
        ApplyNavIndicator(rect);

        // 直接落位后把过渡恢复，之后的页面切换仍然带动画。
        if (!animate) UseNavIndicatorTransitions(true);
    }

    /// <summary>直接落位，不做任何过渡或动画设置。</summary>
    private void ApplyNavIndicator(Rect rect)
    {
        _navIndicatorTarget = rect;
        _navIndicatorOffset.X = rect.X;

        // 宽度很少变（三个标签等宽），只有真变了才触发一次布局。
        if (Math.Abs(NavIndicator.Width - rect.Width) > 0.01)
            NavIndicator.Width = rect.Width;

        FollowSquashText(rect);
    }

    private void UseNavIndicatorTransitions(bool enabled)
    {
        enabled &= !Motion.Reduced;
        NavIndicator.Transitions = enabled ? NavIndicatorSizeTransition : null;
        _navIndicatorOffset.Transitions = enabled ? NavIndicatorSlideTransition : null;
    }

    private void SnapNavIndicator(bool animate)
    {
        if (_viewModel is null) return;
        if (!TryGetNavRect(_viewModel.CurrentPage, out var rect)) return;

        SetNavIndicator(rect, animate);
    }

    /// <summary>取某个页面按钮相对导航区域的位置；布局还没完成时返回 false。</summary>
    private bool TryGetNavRect(AppPage page, out Rect rect)
    {
        var button = page switch
        {
            AppPage.Download => NavDownloadButton,
            AppPage.Settings => NavSettingsButton,
            _ => NavLaunchButton,
        };

        rect = default;
        if (button.Bounds.Width <= 0) return false;

        var origin = button.TranslatePoint(default, NavBar);
        if (origin is null) return false;

        rect = new Rect(origin.Value, button.Bounds.Size);
        return true;
    }

    private bool TryGetNavRects(out Rect[] rects)
    {
        rects = new Rect[3];
        var pages = new[] { AppPage.Launch, AppPage.Download, AppPage.Settings };

        for (var i = 0; i < pages.Length; i++)
        {
            if (!TryGetNavRect(pages[i], out rects[i])) return false;
        }

        return true;
    }

    /// <summary>窗口首次布局完成、或按钮位置发生变化时，把指示器直接贴到当前页。</summary>
    private void OnNavBarLayoutUpdated(object? sender, EventArgs e)
    {
        if (_viewModel is null || _navDragging) return;
        if (!TryGetNavRect(_viewModel.CurrentPage, out var rect)) return;
        if (_navIndicatorTarget == rect) return;

        SetNavIndicator(rect, animate: false);
    }

    private void SwitchPage(AppPage page)
    {
        if (_viewModel is null) return;

        switch (page)
        {
            case AppPage.Launch:
                _viewModel.ShowLaunchPageCommand.Execute(null);
                break;

            case AppPage.Download:
                _viewModel.ShowDownloadPageCommand.Execute(null);
                break;

            case AppPage.Settings:
                _viewModel.ShowSettingsPageCommand.Execute(null);
                break;
        }

        _navPageChanged = true;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.GameStarted -= OnGameStarted;
            _viewModel.GameExited -= OnGameExited;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as MainViewModel;
        _navIndicatorTarget = null;

        if (_viewModel is not null)
        {
            _viewModel.GameStarted += OnGameStarted;
            _viewModel.GameExited += OnGameExited;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            ApplyTitleBarState(_viewModel.IsSubPageOpen);
            ReportMetrics();
        }
    }

    /// <summary>任意提示卡片打开时让背景模糊逐渐出现，关闭时直接移除。</summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsSubPageOpen))
        {
            var subPage = _viewModel?.IsSubPageOpen == true;
            if (_titleBarState == subPage) return;

            StartTitleBarTransition(subPage);
            return;
        }

        if (e.PropertyName == nameof(MainViewModel.CurrentPage))
        {
            // 拖拽中的指示器由指针驱动，不要在此处抢回。
            if (_navDragging) return;

            // 启动预热时窗口还是透明的，此时切页直接落位，
            // 否则窗口刚显示出来时还能看到高亮在滑动。
            SnapNavIndicator(animate: IsVisible && Opacity >= 1);
            return;
        }

        // 版本区块标题：进入时稍晚淡入，退出时淡出后再隐藏。
        if (e.PropertyName == nameof(MainViewModel.IsVersionTitleVisible))
        {
            if (_viewModel?.IsVersionTitleVisible == true)
                ShowVersionTitle();
            else
                HideVersionTitle();

            return;
        }

        if (e.PropertyName != nameof(MainViewModel.IsMessageCardOpen) &&
            e.PropertyName != nameof(MainViewModel.IsVersionInputDialogOpen) &&
            e.PropertyName != nameof(MainViewModel.IsLoginDialogOpen))
        {
            return;
        }

        if (e.PropertyName == nameof(MainViewModel.IsVersionInputDialogOpen))
        {
            var open = _viewModel?.IsVersionInputDialogOpen == true;
            ApplyVersionInputDialog(open);

            if (open)
            {
                Dispatcher.UIThread.Post(
                    () =>
                    {
                        VersionInputBox.Focus();
                        VersionInputBox.CaretIndex = VersionInputBox.Text?.Length ?? 0;
                    },
                    DispatcherPriority.Background);
            }
        }

        var overlayOpen = _viewModel?.IsMessageCardOpen == true ||
                          _viewModel?.IsVersionInputDialogOpen == true ||
                          _viewModel?.IsLoginDialogOpen == true;

        if (overlayOpen)
        {
            if (ContentRoot.Effect is null)
            {
                var effect = new BlurEffect { Radius = Motion.Reduced ? BackdropBlurRadius : 0 };
                ContentRoot.Effect = effect;
                if (!Motion.Reduced) _ = BackdropBlurAnimation.RunAsync(effect);
            }
        }
        else
        {
            ContentRoot.Effect = null;
        }
    }

    /// <summary>把设备码复制到剪贴板。</summary>
    private async void OnCopyLoginCodeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel) return;

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null || string.IsNullOrEmpty(viewModel.LoginUserCode)) return;

        await clipboard.SetTextAsync(viewModel.LoginUserCode);
    }

    /// <summary>用系统浏览器打开设备码登录页。</summary>
    private async void OnOpenLoginLinkClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel) return;

        var launcher = TopLevel.GetTopLevel(this)?.Launcher;
        if (launcher is null) return;
        if (!Uri.TryCreate(viewModel.LoginVerificationUri, UriKind.Absolute, out var uri)) return;

        await launcher.LaunchUriAsync(uri);
    }

    /// <summary>与提示卡片一致：打开时从倾斜 / 上移过渡到终态，关闭时直接复位隐藏。</summary>
    private void ApplyVersionInputDialog(bool open)
    {
        VersionInputOverlay.IsVisible = open;

        var reduced = Motion.Reduced;
        VersionInputOverlay.Transitions = reduced ? null : VersionInputFade;
        VersionInputCard.Transitions = reduced ? null : VersionInputFade;
        _versionInputTilt.Transitions = reduced ? null : VersionInputTilt;
        _versionInputOffset.Transitions = reduced ? null : VersionInputOffset;

        VersionInputOverlay.Opacity = open ? 1 : 0;
        VersionInputCard.Opacity = open ? 1 : 0;
        _versionInputOffset.Y = open ? 0 : -28;
        _versionInputTilt.Angle = open ? 0 : -4.5;
    }

    /// <summary>改名对话框里按 Enter 直接确认。</summary>
    private void OnVersionInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (_viewModel?.ConfirmVersionInputCommand.CanExecute(null) != true) return;

        _viewModel.ConfirmVersionInputCommand.Execute(null);
        e.Handled = true;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        // 首次启动时把固定角度的图标预渲染成图片，之后直接读文件。
        IconCache.EnsureRendered();
        ReportMetrics();
    }

    /// <summary>把窗口尺寸与主屏工作区同步给启动设置（游戏窗口尺寸用物理像素）。</summary>
    private void ReportMetrics()
    {
        if (_viewModel is null) return;

        var scaling = RenderScaling <= 0 ? 1 : RenderScaling;
        var screen = Screens.Primary?.WorkingArea ?? default;

        _viewModel.UpdateLauncherWindowMetrics(
            Bounds.Width * scaling,
            Bounds.Height * scaling,
            screen.Width,
            screen.Height);
    }

    private void OnGameStarted(object? sender, LauncherVisibilityAfterLaunch visibility)
    {
        switch (visibility)
        {
            case LauncherVisibilityAfterLaunch.Minimize:
                WindowState = WindowState.Minimized;
                break;

            case LauncherVisibilityAfterLaunch.Hide:
                Hide();
                break;
        }
    }

    private void OnGameExited(object? sender, EventArgs e)
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    /// <summary>打开当天的日志文件；文件不存在时打开日志目录。</summary>
    private void OpenLogFile()
    {
        try
        {
            var path = LauncherLog.CurrentFilePath;
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            else if (Directory.Exists(LauncherLog.DirectoryPath))
                Process.Start(new ProcessStartInfo(LauncherLog.DirectoryPath) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            LauncherLog.Error("打开日志文件失败", exception);
        }
    }

    /// <summary>导出包含异常全文与最近日志的错误报告，方便发给他人排查。</summary>
    private async Task ExportErrorReportAsync()
    {
        if (DataContext is not MainViewModel viewModel) return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        try
        {
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出错误报告",
                SuggestedFileName = $"NCL-error-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
                DefaultExtension = "txt",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("文本文件") { Patterns = new[] { "*.txt" } },
                },
            });

            if (file is null) return;

            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(viewModel.BuildErrorReport());

            LauncherLog.Info($"错误报告已导出：{file.Path.LocalPath}");
        }
        catch (Exception exception)
        {
            LauncherLog.Error("导出错误报告失败", exception);
        }
    }

    private void OnErrorDialogClose(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
            viewModel.CloseDownloadErrorDialogCommand.Execute(null);
    }

    private void OnLaunchNoticeClose(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
            viewModel.CloseLaunchNoticeCommand.Execute(null);
    }

    private void OnErrorDialogOpenLog(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel viewModel &&
            viewModel.ErrorDialogDetailPath is { Length: > 0 } path &&
            File.Exists(path))
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                return;
            }
            catch (Exception exception)
            {
                LauncherLog.Error("打开崩溃报告失败", exception);
            }
        }

        OpenLogFile();
    }

    private void OnErrorDialogExport(object? sender, EventArgs e) => _ = ExportErrorReportAsync();

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        // 导航按钮等交互控件自行处理点击，不触发窗口拖动。
        if (e.Source is Visual visual && visual.FindAncestorOfType<Button>(includeSelf: true) is not null)
            return;

        BeginMoveDrag(e);
    }
}
