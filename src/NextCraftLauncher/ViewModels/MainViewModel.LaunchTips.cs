using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NextCraftLauncher.ViewModels;

public partial class MainViewModel
{
    private string? _lastLaunchTip;

    /// <summary>启动按钮上方随机显示的句子（带「」）；不显示时为空。</summary>
    [ObservableProperty] private string _launchTipText = string.Empty;

    public bool HasLaunchTip => LaunchTipText.Length > 0;

    partial void OnLaunchTipTextChanged(string value) => OnPropertyChanged(nameof(HasLaunchTip));

    /// <summary>每次回到启动页都按 txt 里的权重重新抽一句，并尽量避开上一次的句子。</summary>
    private void RefreshLaunchTip()
    {
        var candidates = LaunchTipLines.All.Where(line => line.Weight > 0).ToList();
        if (candidates.Count == 0)
        {
            LaunchTipText = string.Empty;
            return;
        }

        if (candidates.Count > 1 && _lastLaunchTip is not null)
        {
            var changed = candidates
                .Where(line => !string.Equals(line.Text, _lastLaunchTip, StringComparison.Ordinal))
                .ToList();
            if (changed.Count > 0) candidates = changed;
        }

        var total = candidates.Sum(line => line.Weight);
        if (total <= 0)
        {
            LaunchTipText = string.Empty;
            return;
        }

        var roll = Random.Shared.NextDouble() * total;
        var chosen = candidates[^1];
        foreach (var line in candidates)
        {
            roll -= line.Weight;
            if (roll < 0)
            {
                chosen = line;
                break;
            }
        }

        _lastLaunchTip = chosen.Text;
        LaunchTipText = $"「{chosen.Text}」";
    }
}
