using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using NextCraftLauncher.Core.Settings;

namespace NextCraftLauncher.ViewModels;

public partial class MainViewModel
{
    /// <summary>外观页的启动页句子频率选项；索引与 <see cref="LaunchTipFrequency"/> 一致。</summary>
    public IReadOnlyList<string> LaunchTipFrequencyOptions { get; } = new[] { "关闭", "偶尔", "经常", "每次" };

    [ObservableProperty] private int _selectedLaunchTipFrequencyIndex;

    /// <summary>启动按钮上方随机显示的句子（带「」）；不显示时为空。</summary>
    [ObservableProperty] private string _launchTipText = string.Empty;

    public bool HasLaunchTip => LaunchTipText.Length > 0;

    partial void OnSelectedLaunchTipFrequencyIndexChanged(int value)
    {
        if (value is < 0 or > 3) return;

        var frequency = (LaunchTipFrequency)value;
        if (_settings.LaunchTipFrequency == frequency) return;

        _settings.LaunchTipFrequency = frequency;
        _settings.Save();
        RefreshLaunchTip();
    }

    partial void OnLaunchTipTextChanged(string value) => OnPropertyChanged(nameof(HasLaunchTip));

    /// <summary>按当前频率掷一次骰子，决定这一局启动页是否显示句子，并随机挑一句。</summary>
    private void RefreshLaunchTip()
    {
        var chance = _settings.LaunchTipFrequency switch
        {
            LaunchTipFrequency.Off => 0,
            LaunchTipFrequency.Rare => 30,
            LaunchTipFrequency.Often => 70,
            _ => 100,
        };

        var lines = LaunchTipLines.All;
        if (lines.Count == 0 || chance <= 0 || Random.Shared.Next(100) >= chance)
        {
            LaunchTipText = string.Empty;
            return;
        }

        LaunchTipText = $"「{lines[Random.Shared.Next(lines.Count)]}」";
    }
}
