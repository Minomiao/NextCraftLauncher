using System;
using Avalonia.Controls;

namespace NextCraftLauncher.Views;

public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
    }

    /// <summary>更新启动画面的进度（0-100）与状态文字。</summary>
    public void SetProgress(double value, string? status = null)
    {
        SplashProgress.Value = Math.Clamp(value, 0, 100);
        if (status is not null) SplashStatus.Text = status;
    }
}
