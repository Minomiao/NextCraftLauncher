using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using NextCraftLauncher.Core.Minecraft;
using NextCraftLauncher.Icons;

namespace NextCraftLauncher.ViewModels;

public sealed partial class VersionItemViewModel : ObservableObject
{
    private static readonly Dictionary<string, Bitmap?> CustomIconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object CustomIconGate = new();

    private readonly string? _customIconPath;
    private string? _userIcon;

    public VersionItemViewModel(VersionSummary summary)
    {
        Summary = summary;
        _iconName = VersionIcon.NameFor(summary);
        _customIconPath = FindCustomIcon(DirectoryPath);
    }

    public VersionSummary Summary { get; }

    public string Id => Summary.Id;

    public string DirectoryPath => Path.GetDirectoryName(Summary.JsonPath) ?? string.Empty;

    public string Subtitle => $"{(Summary.Loader ?? Summary.TypeLabel)} · Java {Summary.RequiredJava}";

    [ObservableProperty] private string _iconName;

    /// <summary>整合包自带的图标（PNG/JPG/WebP），不受手动指定图标影响。</summary>
    public Bitmap? PackIcon => _customIconPath is not null ? LoadCustomIcon(_customIconPath) : null;

    /// <summary>版本目录 NCL/icon.* 里有整合包图标。</summary>
    public bool HasPackIcon => PackIcon is not null;

    /// <summary>整合包自带的图标（PNG/JPG/WebP），用户手动指定图标时不使用。</summary>
    public Bitmap? CustomIcon => _userIcon is null ? PackIcon : null;

    /// <summary>版本目录 NCL/icon.* 里有可用的整合包图标，且用户没有手动指定图标。</summary>
    public bool HasCustomIcon => CustomIcon is not null;

    /// <summary>正面视角的旋转角；铁砧用长的侧面作为正面。</summary>
    public double FrontYaw => string.Equals(IconName, "anvil", StringComparison.OrdinalIgnoreCase) ? -90 : 0;

    /// <summary>预渲染的 2D 正面位图；整合包图标优先。</summary>
    public IImage? FrontImage => CustomIcon ?? BlockFace.Get(IconName, FrontYaw);

    /// <summary>低分辨率副本，放大后作为柔化背景。</summary>
    public IImage? FrontHaloImage => CustomIcon ?? BlockFace.Get(IconName, FrontYaw, halo: true);

    partial void OnIconNameChanged(string value)
    {
        OnPropertyChanged(nameof(FrontYaw));
        OnPropertyChanged(nameof(FrontImage));
        OnPropertyChanged(nameof(FrontHaloImage));
    }

    /// <summary>套用用户为这个版本选择的图标；为空时回到自动（整合包图标 → 加载器 / 类型）。</summary>
    public void ApplyIcon(string? icon)
    {
        _userIcon = string.IsNullOrWhiteSpace(icon) ? null : icon;
        IconName = _userIcon ?? VersionIcon.NameFor(Summary);

        OnPropertyChanged(nameof(HasCustomIcon));
        OnPropertyChanged(nameof(CustomIcon));
        OnPropertyChanged(nameof(FrontImage));
        OnPropertyChanged(nameof(FrontHaloImage));
    }

    private static string? FindCustomIcon(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return null;

        var ncl = Path.Combine(directory, "NCL");
        foreach (var name in new[] { "icon.png", "icon.jpg", "icon.jpeg", "icon.webp" })
        {
            var path = Path.Combine(ncl, name);
            if (File.Exists(path)) return path;
        }

        return null;
    }

    private static Bitmap? LoadCustomIcon(string path)
    {
        lock (CustomIconGate)
        {
            if (CustomIconCache.TryGetValue(path, out var cached)) return cached;
        }

        Bitmap? bitmap;
        try
        {
            bitmap = new Bitmap(path);
        }
        catch (Exception)
        {
            bitmap = null;
        }

        lock (CustomIconGate) CustomIconCache[path] = bitmap;
        return bitmap;
    }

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
