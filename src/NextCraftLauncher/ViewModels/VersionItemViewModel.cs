using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using NextCraftLauncher.Core.Minecraft;
using NextCraftLauncher.Icons;

namespace NextCraftLauncher.ViewModels;

public sealed partial class VersionItemViewModel : ObservableObject
{
    public VersionItemViewModel(VersionSummary summary)
    {
        Summary = summary;
        _subtitle = DefaultSubtitle;
        _iconName = VersionIcon.NameFor(summary);
    }

    public VersionSummary Summary { get; }

    public string Id => Summary.Id;

    public string DirectoryPath => Path.GetDirectoryName(Summary.JsonPath) ?? string.Empty;

    /// <summary>没有自定义描述时默认显示的类型 / Java 信息。</summary>
    public string DefaultSubtitle => $"{(Summary.Loader ?? Summary.TypeLabel)} · Java {Summary.RequiredJava}";

    [ObservableProperty] private string _subtitle;

    [ObservableProperty] private string _iconName;

    [ObservableProperty] private bool _isFavorite;

    /// <summary>套用用户为这个版本设置的图标 / 描述 / 收藏状态。</summary>
    public void ApplyMetadata(string? icon, string? description, bool favorite)
    {
        IconName = string.IsNullOrWhiteSpace(icon) ? VersionIcon.NameFor(Summary) : icon;
        Subtitle = string.IsNullOrWhiteSpace(description) ? DefaultSubtitle : description;
        IsFavorite = favorite;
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
