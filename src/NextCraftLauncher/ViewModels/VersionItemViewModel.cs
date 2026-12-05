using System;
using System.IO;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using NextCraftLauncher.Core.Minecraft;
using NextCraftLauncher.Icons;

namespace NextCraftLauncher.ViewModels;

public sealed partial class VersionItemViewModel : ObservableObject
{
    public VersionItemViewModel(VersionSummary summary)
    {
        Summary = summary;
        _iconName = VersionIcon.NameFor(summary);
    }

    public VersionSummary Summary { get; }

    public string Id => Summary.Id;

    public string DirectoryPath => Path.GetDirectoryName(Summary.JsonPath) ?? string.Empty;

    public string Subtitle => $"{(Summary.Loader ?? Summary.TypeLabel)} · Java {Summary.RequiredJava}";

    [ObservableProperty] private string _iconName;

    /// <summary>正面视角的旋转角；铁砧用长的侧面作为正面。</summary>
    public double FrontYaw => string.Equals(IconName, "anvil", StringComparison.OrdinalIgnoreCase) ? -90 : 0;

    /// <summary>预渲染的 2D 正面位图。</summary>
    public IImage? FrontImage => BlockFace.Get(IconName, FrontYaw);

    /// <summary>低分辨率副本，放大后作为柔化背景。</summary>
    public IImage? FrontHaloImage => BlockFace.Get(IconName, FrontYaw, halo: true);

    partial void OnIconNameChanged(string value)
    {
        OnPropertyChanged(nameof(FrontYaw));
        OnPropertyChanged(nameof(FrontImage));
        OnPropertyChanged(nameof(FrontHaloImage));
    }

    /// <summary>套用用户为这个版本选择的图标；为空时回到按加载器 / 类型自动判定。</summary>
    public void ApplyIcon(string? icon)
        => IconName = string.IsNullOrWhiteSpace(icon) ? VersionIcon.NameFor(Summary) : icon;

    /// <summary>
    /// 启动页轮播里的版本名：长名字缩小字号，保证整名显示而不是被截断。
    /// </summary>
    public double TitleFontSize => Id.Length switch
    {
        <= 20 => 32,
        <= 24 => 29,
        <= 28 => 25,
        <= 33 => 22,
        _ => 19,
    };
}
