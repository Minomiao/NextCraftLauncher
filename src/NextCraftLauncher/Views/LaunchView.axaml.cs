using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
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
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NextCraftLauncher.Theme;
using NextCraftLauncher.ViewModels;

namespace NextCraftLauncher.Views;

public partial class LaunchView : UserControl
{
    /// <summary>高亮从一侧滑到另一侧的过渡。</summary>
    private static readonly Transitions PillSlide = new()
    {
        new DoubleTransition
        {
            Property = TranslateTransform.XProperty,
            Duration = TimeSpan.FromMilliseconds(220),
            Easing = new CubicEaseOut(),
        },
    };

    private static readonly Transitions PillResize = new()
    {
        new DoubleTransition
        {
            Property = Layoutable.WidthProperty,
            Duration = TimeSpan.FromMilliseconds(220),
            Easing = new CubicEaseOut(),
        },
    };

    /// <summary>图标列表展开时的淡入。</summary>
    private static readonly Transitions PanelFadeIn = new()
    {
        new DoubleTransition
        {
            Property = Visual.OpacityProperty,
            Duration = TimeSpan.FromMilliseconds(300),
            Easing = new CubicEaseOut(),
        },
    };

    private static readonly Transitions PlusRotation = new()
    {
        new DoubleTransition
        {
            Property = RotateTransform.AngleProperty,
            Duration = TimeSpan.FromMilliseconds(120),
            Easing = new CubicEaseOut(),
        },
    };

    private readonly TranslateTransform _pillOffset = new();
    private readonly RotateTransform _plusRotation = new();
    private readonly ScaleTransform _launchProgressScale = new(0, 1);
    private readonly TranslateTransform _launchProgressDotOffset = new();
    private int _launchProgressRevision;
    private bool _gameProgressRevealed;
    private MainViewModel? _viewModel;
    private Rect? _pillTarget;
    private bool _pillAnimated;
    private bool _versionsAnimationQueued;
    private int _versionContentRevision;

    /// <summary>右下角装饰唱片：圆形版贴图，放大时保持像素硬边。</summary>
    private static Bitmap? LoadCornerDisc()
    {
        try
        {
            using var stream = AssetLoader.Open(
                new Uri("avares://NextCraftLauncher/Assets/Icons/Discs/Circle/music_disc_13.png"));
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            memory.Position = 0;
            return new Bitmap(memory);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>唱片绕自身圆心匀速旋转，一圈约 24 秒。</summary>
    private void StartCornerDiscSpin()
    {
        var spin = new RotateTransform();
        CornerDisc.RenderTransformOrigin = RelativePoint.Center;
        CornerDisc.RenderTransform = spin;

        var animation = new Animation
        {
            Duration = TimeSpan.FromSeconds(24),
            IterationCount = IterationCount.Infinite,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0d),
                    Setters = { new Setter(RotateTransform.AngleProperty, 0d) },
                },
                new KeyFrame
                {
                    Cue = new Cue(1d),
                    Setters = { new Setter(RotateTransform.AngleProperty, 360d) },
                },
            },
        };

        _ = animation.RunAsync(CornerDisc);
    }

    private bool _cornerDiscSpinStarted;

    /// <summary>装饰显示后才开始转，隐藏时不占用渲染。</summary>
    private void EnsureCornerDiscSpin()
    {
        if (_cornerDiscSpinStarted || Motion.Reduced || !CornerDiscDecoration.IsVisible) return;

        _cornerDiscSpinStarted = true;
        StartCornerDiscSpin();
    }

    public LaunchView()
    {
        InitializeComponent();

        CornerDisc.Source = LoadCornerDisc();
        CornerDiscDecoration.Loaded += (_, _) => EnsureCornerDiscSpin();
        CornerDiscDecoration.PropertyChanged += (_, _) => EnsureCornerDiscSpin();

        AccountPill.RenderTransform = _pillOffset;

        GameLaunchProgressBar.RenderTransformOrigin = RelativePoint.Center;
        GameLaunchProgressBar.RenderTransform = _launchProgressScale;
        GameLaunchDot.RenderTransform = _launchProgressDotOffset;

        AddFolderPlusIcon.RenderTransformOrigin = RelativePoint.Center;
        AddFolderPlusIcon.RenderTransform = _plusRotation;
        _plusRotation.Transitions = Motion.Reduced ? null : PlusRotation;

        // 高亮只跟随选中项，不响应拖动；位置在布局完成与账号类型变化时同步。
        AccountSwitch.LayoutUpdated += (_, _) => SnapAccountPill(animate: false);

        // 离线账号输入框禁止任何文字选择（键盘 / 鼠标）。
        OfflineAccountCombo.AddHandler(KeyDownEvent, OnOfflineAccountPreviewKeyDown, RoutingStrategies.Tunnel);
        OfflineAccountCombo.AddHandler(PointerPressedEvent, OnOfflineAccountPreviewPointerPressed, RoutingStrategies.Tunnel);
        OfflineAccountCombo.AddHandler(PointerMovedEvent, OnOfflineAccountPreviewPointerMoved, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.Versions.CollectionChanged -= OnVersionsChanged;
            _viewModel.VersionMods.CollectionChanged -= OnVersionModsChanged;
            _viewModel.VersionResourcePacks.CollectionChanged -= OnVersionResourcePacksChanged;
            _viewModel.VersionShaders.CollectionChanged -= OnVersionShadersChanged;
            _viewModel.LaunchScriptSavePicker = null;
        }

        _viewModel = DataContext as MainViewModel;
        _pillTarget = null;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.Versions.CollectionChanged += OnVersionsChanged;
            _viewModel.VersionMods.CollectionChanged += OnVersionModsChanged;
            _viewModel.VersionResourcePacks.CollectionChanged += OnVersionResourcePacksChanged;
            _viewModel.VersionShaders.CollectionChanged += OnVersionShadersChanged;
            _viewModel.LaunchScriptSavePicker = PickLaunchScriptPathAsync;
            SnapAccountPill(animate: false);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsMicrosoftAccount) or nameof(MainViewModel.IsOfflineAccount))
        {
            SnapAccountPill(animate: true);
            return;
        }

        if (e.PropertyName == nameof(MainViewModel.IsGameStarting))
        {
            if (_viewModel?.IsGameStarting == true)
                _ = PlayGameLaunchProgressIntroAsync();
            else
                HideGameLaunchProgress();
            return;
        }

        if (e.PropertyName == nameof(MainViewModel.GameLaunchProgress))
        {
            // 展开动画开始前进度保持 0；展开后无论真实进度在哪，都从 0 过渡过去。
            if (_gameProgressRevealed && _viewModel is not null)
                GameLaunchProgressBar.Value = _viewModel.GameLaunchProgress;
            return;
        }

        // 进入版本设置：同步设起始值，避免先亮出一帧再归零造成的闪烁。
        if (e.PropertyName == nameof(MainViewModel.IsVersionDetailOpen))
        {
            if (_viewModel?.IsVersionDetailOpen == true)
            {
                CloseImportMenu();
                CloseIconPicker();
                EnterAnimation.Play(VersionSettingsSideBar.Children, -18, 60, 180, 240);
                QueueVersionContentAnimation();
            }
            return;
        }

        // 切换分栏：右侧当前栏目逐条进场（Mod / 材质包由列表自己播）。
        if (e.PropertyName == nameof(MainViewModel.CurrentVersionSettingsSection))
        {
            QueueVersionContentAnimation();
            return;
        }

        // 进入版本选择列表：左边文件夹从左侧、右边版本列表从右侧进场。
        if (e.PropertyName == nameof(MainViewModel.IsVersionsSectionSelected))
        {
            if (_viewModel is { IsVersionsSectionSelected: true, IsVersionDetailOpen: false })
                PlayVersionsEnter();
            else
                CloseImportMenu();
            return;
        }

        // 选中其它文件夹时收起导入菜单。
        if (e.PropertyName == nameof(MainViewModel.SelectedGameFolder))
            CloseImportMenu();
    }

    /// <summary>同一轮里的多次切换只播最后那一次，避免进场时与分栏切换重复开动画。</summary>
    private void QueueVersionContentAnimation()
    {
        var revision = ++_versionContentRevision;

        Dispatcher.UIThread.Post(
            () =>
            {
                if (revision != _versionContentRevision) return;
                AnimateVersionContent();
            },
            DispatcherPriority.Background);
    }

    private void AnimateVersionContent()
    {
        if (_viewModel is not { IsVersionDetailOpen: true }) return;

        StackPanel? panel = _viewModel.CurrentVersionSettingsSection switch
        {
            VersionSettingsSection.Settings => VersionSettingsContent,
            VersionSettingsSection.Export => VersionExportContent,
            _ => null,
        };

        if (panel is null) return;

        EnterAnimation.Play(panel.Children, 20, 45, 190, 240);
    }

    private void OnToggleImportMenuClick(object? sender, RoutedEventArgs e)
    {
        var open = !ImportMenuPanel.IsVisible;
        ImportMenuPanel.IsVisible = open;
        _plusRotation.Transitions = Motion.Reduced ? null : PlusRotation;
        _plusRotation.Angle = open ? 45 : 0;

        if (!open) return;

        EnterAnimation.Play(ImportMenuPanel.Children, 0, 25, 120, 160);
        Dispatcher.UIThread.Post(() => ImportMenuPanel.BringIntoView(), DispatcherPriority.Background);
    }

    private void CloseImportMenu()
    {
        if (!ImportMenuPanel.IsVisible) return;

        ImportMenuPanel.IsVisible = false;
        _plusRotation.Angle = 0;
    }

    /// <summary>展开 / 收起内联图标列表。</summary>
    private void OnToggleIconPickerClick(object? sender, RoutedEventArgs e)
    {
        if (IconOptionsPanel.IsVisible)
        {
            CloseIconPicker();
            return;
        }

        if (Motion.Reduced)
        {
            IconOptionsPanel.Transitions = null;
            IconOptionsPanel.RenderTransform = null;
            IconOptionsPanel.Opacity = 1;
            IconOptionsPanel.IsVisible = true;
            IconPickerChevron.Classes.Set("expanded", true);
            Dispatcher.UIThread.Post(() => IconOptionsPanel.BringIntoView(), DispatcherPriority.Background);
            return;
        }

        // 淡入并轻微下移，避免列表直接弹出来。
        var slide = new TranslateTransform(0, -8);

        // 先落定起始状态（面板此时还隐藏），再挂过渡，否则开头会闪一下。
        IconOptionsPanel.Transitions = null;
        IconOptionsPanel.RenderTransform = slide;
        IconOptionsPanel.Opacity = 0;
        IconOptionsPanel.IsVisible = true;
        IconPickerChevron.Classes.Set("expanded", true);

        IconOptionsPanel.Transitions = PanelFadeIn;
        slide.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = TranslateTransform.YProperty,
                Duration = TimeSpan.FromMilliseconds(300),
                Easing = new CubicEaseOut(),
            },
        };

        // 等这一帧记下起始值，再设终点，过渡才会真正播放。
        Dispatcher.UIThread.Post(
            () =>
            {
                IconOptionsPanel.Opacity = 1;
                slide.Y = 0;
            },
            DispatcherPriority.Background);

        Dispatcher.UIThread.Post(() => IconOptionsPanel.BringIntoView(), DispatcherPriority.Background);
    }

    /// <summary>键盘改变选中项时也把列表收起来。</summary>
    private void OnIconOptionSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IconOptionsPanel.IsVisible) CloseIconPicker();
    }

    /// <summary>点中某一项就收起；拖动滚动条释放时不收起。</summary>
    private void OnIconOptionPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!IconOptionsPanel.IsVisible) return;
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        if (e.Source is not Visual source) return;
        if (source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is null) return;

        CloseIconPicker();
    }

    private void CloseIconPicker()
    {
        if (!IconOptionsPanel.IsVisible) return;

        IconOptionsPanel.IsVisible = false;
        IconPickerChevron.Classes.Set("expanded", false);
    }

    /// <summary>Mod 列表换数据后，已实现的行按顺序进场。</summary>
    private void OnVersionModsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // 启用 / 禁用只是把一项换位，不重插进场动画。
        if (e.Action == NotifyCollectionChangedAction.Move) return;

        if (_viewModel is
            {
                IsLaunchPageSelected: true,
                IsVersionsSectionSelected: true,
                IsVersionDetailOpen: true,
                IsVersionModsSelected: true,
            })
        {
            PlayContentEnter(VersionModsList);
        }
    }

    /// <summary>材质包列表换数据后，已实现的行按顺序进场。</summary>
    private void OnVersionResourcePacksChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_viewModel is
            {
                IsLaunchPageSelected: true,
                IsVersionsSectionSelected: true,
                IsVersionDetailOpen: true,
                IsVersionResourcePacksSelected: true,
            })
        {
            PlayContentEnter(VersionResourcePacksList);
        }
    }

    /// <summary>光影列表换数据后，已实现的行按顺序进场。</summary>
    private void OnVersionShadersChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_viewModel is
            {
                IsLaunchPageSelected: true,
                IsVersionsSectionSelected: true,
                IsVersionDetailOpen: true,
                IsVersionShadersSelected: true,
            })
        {
            PlayContentEnter(VersionShadersList);
        }
    }

    /// <summary>先藏住列表，等容器生成后让可见的行逐行滑入，长列表也只动视口内的这些。</summary>
    private void PlayContentEnter(ListBox list)
    {
        list.Opacity = 0;

        Dispatcher.UIThread.Post(
            () =>
            {
                var rows = new List<Control>(EnterAnimation.RealizedRows(list));
                if (rows.Count == 0) rows.Add(list);
                EnterAnimation.Play(rows, 16, 30, 180, 220);

                list.Opacity = 1;
            },
            DispatcherPriority.Background);
    }

    /// <summary>切换游戏文件夹后，右侧版本列表重新进场。</summary>
    private void OnVersionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_viewModel is not
            {
                IsLaunchPageSelected: true,
                IsVersionsSectionSelected: true,
                IsVersionDetailOpen: false,
            } viewModel)
        {
            return;
        }

        if (viewModel.Versions.Count == 0 || _versionsAnimationQueued) return;

        // 先藏住列表，避免扫描结果到达前先亮出旧内容或空列表。
        _versionsAnimationQueued = true;
        LocalVersionsList.Opacity = 0;

        Dispatcher.UIThread.Post(
            () =>
            {
                _versionsAnimationQueued = false;

                if (_viewModel is not { IsVersionsSectionSelected: true, IsVersionDetailOpen: false })
                {
                    LocalVersionsList.Opacity = 1;
                    return;
                }

                var rows = new List<Control>(EnterAnimation.RealizedRows(LocalVersionsList));
                if (rows.Count == 0) rows.Add(LocalVersionsList);
                EnterAnimation.Play(rows, 20, 45, 190, 240);

                LocalVersionsList.Opacity = 1;
            },
            DispatcherPriority.Background);
    }

    /// <summary>版本选择页进场：先藏住整页，等列表行生成后两边分别滑入。</summary>
    private void PlayVersionsEnter()
    {
        VersionsListPage.Opacity = 0;

        Dispatcher.UIThread.Post(
            () =>
            {
                var folders = new List<Control>(EnterAnimation.RealizedRows(GameFoldersList));
                if (folders.Count == 0) folders.Add(GameFoldersList);
                EnterAnimation.Play(folders, -18, 60, 180, 240);

                var versions = new List<Control>(EnterAnimation.RealizedRows(LocalVersionsList));
                if (versions.Count == 0) versions.Add(LocalVersionsList);
                EnterAnimation.Play(versions, 20, 45, 190, 240);

                VersionsListPage.Opacity = 1;
            },
            DispatcherPriority.Background);
    }

    /// <summary>开关高亮的过渡；状态未变时不重复赋值。</summary>
    private void SetAnimated(bool animate)
    {
        animate &= !Motion.Reduced;

        if (_pillAnimated == animate) return;

        _pillAnimated = animate;
        AccountPill.Transitions = animate ? PillResize : null;
        _pillOffset.Transitions = animate ? PillSlide : null;
    }

    /// <summary>禁止在离线账号输入框里选择文字：全选与 Shift + 方向键扩展选区。</summary>
    private void OnOfflineAccountPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.A &&
            (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            e.Handled = true;
            return;
        }

        if ((e.KeyModifiers & KeyModifiers.Shift) != 0 &&
            e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End
                or Key.PageUp or Key.PageDown)
        {
            e.Handled = true;
            return;
        }

        // 离线账号输入框里按 Enter：提交当前游戏名（已有则选中，新名字则记入列表）。
        if (e.Key != Key.Enter) return;
        if (DataContext is not MainViewModel viewModel) return;

        viewModel.CommitOfflineAccountInputCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>禁止双击选词、Shift + 点击扩展选区。</summary>
    private void OnOfflineAccountPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(OfflineAccountCombo).Properties.IsLeftButtonPressed) return;

        if (e.ClickCount > 1 || (e.KeyModifiers & KeyModifiers.Shift) != 0)
            e.Handled = true;
    }

    /// <summary>禁止按住左键拖动形成文字选择。</summary>
    private void OnOfflineAccountPreviewPointerMoved(object? sender, PointerEventArgs e)
    {
        if (e.GetCurrentPoint(OfflineAccountCombo).Properties.IsLeftButtonPressed)
            e.Handled = true;
    }

    /// <summary>名字框失焦仍为空时，自动填回最近使用的离线账号。</summary>
    private void OnOfflineAccountLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel && string.IsNullOrWhiteSpace(viewModel.OfflineAccountInput))
            viewModel.CommitOfflineAccountInputCommand.Execute(null);
    }

    /// <summary>从下拉列表点选已有离线账号。</summary>
    private void OnOfflineAccountSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: string name } && DataContext is MainViewModel viewModel)
            viewModel.SelectOfflineAccount(name);
    }

    /// <summary>启动进度条出现：小圆点弹跳两下落定，再从中间向两侧展开成进度条。</summary>
    private async Task PlayGameLaunchProgressIntroAsync()
    {
        var revision = ++_launchProgressRevision;
        StopLaunchProgressTransitions();
        ResetLaunchProgressVisuals();

        if (Motion.Reduced)
        {
            GameLaunchProgressBar.Opacity = 1;
            _launchProgressScale.ScaleX = 1;
            RevealGameLaunchProgress();
            return;
        }

        GameLaunchDot.Opacity = 1;
        var dotOffset = _launchProgressDotOffset;

        // 向上弹起
        dotOffset.Transitions = LaunchDotMove(180, new CubicEaseOut());
        dotOffset.Y = -12;
        await Task.Delay(190);
        if (revision != _launchProgressRevision) return;

        // 落到轨道位置
        dotOffset.Transitions = LaunchDotMove(240, new CubicEaseIn());
        dotOffset.Y = 0;
        await Task.Delay(245);
        if (revision != _launchProgressRevision) return;

        // 小反弹一次再落定
        dotOffset.Transitions = LaunchDotMove(130, new CubicEaseOut());
        dotOffset.Y = -5;
        await Task.Delay(135);
        if (revision != _launchProgressRevision) return;

        dotOffset.Transitions = LaunchDotMove(150, new CubicEaseIn());
        dotOffset.Y = 0;
        await Task.Delay(155);
        if (revision != _launchProgressRevision) return;

        // 圆点淡出，进度条从中心向两侧展开
        dotOffset.Transitions = null;
        dotOffset.Y = 0;
        GameLaunchDot.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = TimeSpan.FromMilliseconds(120),
                Easing = new CubicEaseOut(),
            },
        };
        _launchProgressScale.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = ScaleTransform.ScaleXProperty,
                Duration = TimeSpan.FromMilliseconds(320),
                Easing = new CubicEaseOut(),
            },
        };

        GameLaunchDot.Opacity = 0;
        GameLaunchProgressBar.Opacity = 1;
        _launchProgressScale.ScaleX = 1;

        // 等横向展开完成后再让填充从 0 开始走。
        await Task.Delay(330);
        if (revision != _launchProgressRevision) return;
        RevealGameLaunchProgress();
    }

    /// <summary>进度条展开的同时，让填充从 0 过渡到当前真实进度。</summary>
    private void RevealGameLaunchProgress()
    {
        _gameProgressRevealed = true;
        if (_viewModel is not null) GameLaunchProgressBar.Value = _viewModel.GameLaunchProgress;
    }

    private static Transitions LaunchDotMove(int milliseconds, Easing easing) => new()
    {
        new DoubleTransition
        {
            Property = TranslateTransform.YProperty,
            Duration = TimeSpan.FromMilliseconds(milliseconds),
            Easing = easing,
        },
    };

    private void HideGameLaunchProgress()
    {
        ++_launchProgressRevision;
        StopLaunchProgressTransitions();
        ResetLaunchProgressVisuals();
    }

    private void StopLaunchProgressTransitions()
    {
        _launchProgressScale.Transitions = null;
        _launchProgressDotOffset.Transitions = null;
        GameLaunchDot.Transitions = null;
    }

    private void ResetLaunchProgressVisuals()
    {
        _gameProgressRevealed = false;
        GameLaunchProgressBar.Opacity = 0;
        GameLaunchProgressBar.Value = 0;
        _launchProgressScale.ScaleX = 0;
        GameLaunchDot.Opacity = 0;
        _launchProgressDotOffset.Y = 0;
    }

    /// <summary>点离线账号输入框右侧的下拉图标按钮。</summary>
    private void OnOfflineAccountDropDownClick(object? sender, RoutedEventArgs e)
        => OfflineAccountCombo.IsDropDownOpen = !OfflineAccountCombo.IsDropDownOpen;

    /// <summary>点下拉列表行内的「删除」按钮。</summary>
    private void OnRemoveOfflineAccountClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: string name } && DataContext is MainViewModel viewModel)
            viewModel.RemoveOfflineAccountCommand.Execute(name);
    }

    /// <summary>把高亮贴到当前账号类型对应的按钮上。</summary>
    private void SnapAccountPill(bool animate)
    {
        if (_viewModel is null) return;
        if (!TryGetAccountRects(out var rects)) return;

        var rect = rects[_viewModel.IsMicrosoftAccount ? 0 : 1];
        if (_pillTarget == rect) return;

        SetPill(rect, animate);
    }

    private void SetPill(Rect rect, bool animate)
    {
        _pillTarget = rect;

        SetAnimated(animate);
        ApplyPill(rect);
    }

    /// <summary>纯赋值，不碰过渡设置。</summary>
    private void ApplyPill(Rect rect)
    {
        _pillOffset.X = rect.X;

        // 初始宽度是 NaN（自动），不能用差值比较判断：NaN 与任何数相减都不大于阈值。
        if (!AccountPill.Width.Equals(rect.Width)) AccountPill.Width = rect.Width;
        if (!AccountPill.Height.Equals(rect.Height)) AccountPill.Height = rect.Height;
    }

    private bool TryGetAccountRects(out Rect[] rects)
    {
        rects = new Rect[2];

        foreach (var (button, index) in new[] { (MicrosoftTab, 0), (OfflineTab, 1) })
        {
            if (button.Bounds.Width <= 0) return false;

            var origin = button.TranslatePoint(default, AccountSwitch);
            if (origin is null) return false;

            rects[index] = new Rect(origin.Value, button.Bounds.Size);
        }

        return true;
    }

    /// <summary>在版本列表里点选一个版本后直接回到启动页，轮播会从上一个版本滚过去。</summary>
    private void OnVersionSelectedByPointer(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        if (e.Source is not Visual source) return;

        // 行内的「设置 / 删除」自己处理点击，不跳回启动页。
        if (source.FindAncestorOfType<Button>(includeSelf: true) is not null) return;

        // 点在列表空白处也不跳。
        if (source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is null) return;

        if (DataContext is MainViewModel viewModel)
            viewModel.ShowStartSectionCommand.Execute(null);
    }

    private async Task<string?> PickLaunchScriptPathAsync(string fileName, string defaultDirectory)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return null;

        IStorageFolder? startLocation = null;
        try
        {
            Directory.CreateDirectory(defaultDirectory);
            startLocation = await topLevel.StorageProvider.TryGetFolderFromPathAsync(defaultDirectory);
        }
        catch (Exception)
        {
            // 目录不可用时忽略，让对话框自己决定起始位置。
        }

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出启动脚本",
            SuggestedFileName = fileName,
            DefaultExtension = "bat",
            SuggestedStartLocation = startLocation,
            FileTypeChoices = new[]
            {
                new FilePickerFileType("批处理文件")
                {
                    Patterns = new[] { "*.bat" },
                },
            },
        });

        return file?.Path.LocalPath;
    }

    private async void OnAddGameFolderClick(object? sender, RoutedEventArgs e)
    {
        CloseImportMenu();

        if (DataContext is not MainViewModel viewModel) return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择游戏文件夹（.minecraft）",
            AllowMultiple = false,
        });

        if (folders.Count == 0) return;

        var path = folders[0].Path.LocalPath;
        if (!string.IsNullOrEmpty(path))
            viewModel.AddGameFolder(path);
    }

    private async void OnChoosePclExecutableClick(object? sender, RoutedEventArgs e)
    {
        CloseImportMenu();

        if (DataContext is not MainViewModel viewModel) return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择 PCL2 启动器",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("PCL2 启动器")
                {
                    Patterns = new[] { "*.exe" },
                },
            },
        });

        if (files.Count == 0) return;

        var path = files[0].Path.LocalPath;
        if (!string.IsNullOrEmpty(path))
            await viewModel.ImportPcl2FromLocationAsync(path);
    }

    private async void OnChoosePclFolderClick(object? sender, RoutedEventArgs e)
    {
        CloseImportMenu();

        if (DataContext is not MainViewModel viewModel) return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择 PCL 文件夹、启动器所在目录或游戏目录",
            AllowMultiple = false,
        });

        if (folders.Count == 0) return;

        var path = folders[0].Path.LocalPath;
        if (!string.IsNullOrEmpty(path))
            await viewModel.ImportPcl2FromLocationAsync(path);
    }
}
