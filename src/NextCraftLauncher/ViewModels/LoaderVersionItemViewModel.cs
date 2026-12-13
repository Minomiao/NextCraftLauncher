using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace NextCraftLauncher.ViewModels;

/// <summary>加载器版本行，可选择后安装。</summary>
public sealed partial class LoaderVersionItemViewModel : ObservableObject
{
    public LoaderVersionItemViewModel(
        string version,
        string? tag,
        string loaderKey,
        Action<LoaderVersionItemViewModel> select,
        bool isSelected = false,
        string? key = null)
    {
        Version = version;
        Tag = tag;
        LoaderKey = loaderKey;
        Key = key ?? version;
        _isSelected = isSelected;
        SelectCommand = new RelayCommand(() => select(this));
    }

    public string Version { get; }

    /// <summary>唯一标识；行上显示的是 <see cref="Version"/>，查找时用这个。</summary>
    public string Key { get; }

    public string? Tag { get; }

    public bool HasTag => !string.IsNullOrEmpty(Tag);

    /// <summary>所属加载器（forge / fabric / neoforge）。</summary>
    public string LoaderKey { get; }

    public IRelayCommand SelectCommand { get; }

    [ObservableProperty] private bool _isSelected;
}
