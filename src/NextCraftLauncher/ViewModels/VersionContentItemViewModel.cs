using System;
using System.IO;

namespace NextCraftLauncher.ViewModels;

/// <summary>版本设置页里的一项本地内容：Mod 或材质包。</summary>
public sealed class VersionContentItemViewModel
{
    private VersionContentItemViewModel(string name, string detail, bool isDisabled)
    {
        Name = name;
        Detail = detail;
        IsDisabled = isDisabled;
    }

    public string Name { get; }

    /// <summary>第二行说明：大小，禁用时额外标注。</summary>
    public string Detail { get; }

    public bool IsDisabled { get; }

    public static VersionContentItemViewModel ForMod(string path)
    {
        var file = new FileInfo(path);
        var (name, disabled) = SplitDisabled(file.Name);
        return new VersionContentItemViewModel(name, DetailFor(file.Length, disabled), disabled);
    }

    public static VersionContentItemViewModel ForResourcePack(FileSystemInfo entry)
    {
        if (entry is DirectoryInfo) return new VersionContentItemViewModel(entry.Name, "文件夹", false);

        var file = (FileInfo)entry;
        var (name, disabled) = SplitDisabled(file.Name);
        return new VersionContentItemViewModel(name, DetailFor(file.Length, disabled), disabled);
    }

    /// <summary>把 <c>.disabled</c> 后缀去掉，显示真正的文件名。</summary>
    private static (string Name, bool Disabled) SplitDisabled(string fileName)
    {
        const string suffix = ".disabled";
        return fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? (fileName[..^suffix.Length], true)
            : (fileName, false);
    }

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
