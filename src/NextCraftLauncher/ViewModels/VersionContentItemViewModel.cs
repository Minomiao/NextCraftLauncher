using System;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NextCraftLauncher.ViewModels;

/// <summary>版本设置页里的一项本地内容：Mod 或材质包。</summary>
public sealed partial class VersionContentItemViewModel : ObservableObject
{
    [ObservableProperty] private string _name;
    [ObservableProperty] private string _detail;
    [ObservableProperty] private bool _isDisabled;
    [ObservableProperty] private bool _isIncompatible;
    [ObservableProperty] private string _filePath;

    private VersionContentItemViewModel(string name, string detail, bool isDisabled, string filePath)
    {
        _name = name;
        _detail = detail;
        _isDisabled = isDisabled;
        _filePath = filePath;
    }

    /// <summary>行内动作的文字：已禁用的项显示「启用」。</summary>
    public string ToggleLabel => IsDisabled ? "启用" : "禁用";

    partial void OnIsDisabledChanged(bool value) => OnPropertyChanged(nameof(ToggleLabel));

    /// <summary>启用 / 禁用移动文件后就地更新这一项，不重建列表。</summary>
    public void ApplyMove(string filePath, bool disabled)
    {
        var file = new FileInfo(filePath);

        FilePath = filePath;
        IsDisabled = disabled;
        Name = StripDisabledSuffix(file.Name);
        Detail = DetailFor(file.Length, disabled);
    }

    public static VersionContentItemViewModel ForMod(string path, bool disabled)
    {
        var file = new FileInfo(path);
        return new VersionContentItemViewModel(
            StripDisabledSuffix(file.Name),
            DetailFor(file.Length, disabled),
            disabled,
            path);
    }

    public static VersionContentItemViewModel ForResourcePack(FileSystemInfo entry)
    {
        if (entry is DirectoryInfo)
            return new VersionContentItemViewModel(entry.Name, "文件夹", false, entry.FullName);

        var file = (FileInfo)entry;
        var (name, disabled) = SplitDisabled(file.Name);
        return new VersionContentItemViewModel(name, DetailFor(file.Length, disabled), disabled, file.FullName);
    }

    /// <summary>把 <c>.disabled</c> 后缀去掉，显示真正的文件名。</summary>
    private static (string Name, bool Disabled) SplitDisabled(string fileName)
    {
        const string suffix = ".disabled";
        return fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? (fileName[..^suffix.Length], true)
            : (fileName, false);
    }

    private static string StripDisabledSuffix(string fileName) => SplitDisabled(fileName).Name;

    private static string DetailFor(long bytes, bool disabled)
        => disabled ? $"已禁用 · {FormatSize(bytes)}" : FormatSize(bytes);

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / (1024d * 1024 * 1024):0.0} GB",
        >= 1024L * 1024 => $"{bytes / (1024d * 1024):0.0} MB",
        >= 1024 => $"{bytes / 1024d:0} KB",
        _ => $"{bytes} B",
    };
}
