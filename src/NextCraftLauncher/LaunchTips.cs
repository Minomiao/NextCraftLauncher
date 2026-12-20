using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Avalonia.Platform;
using NextCraftLauncher.Core.Logging;

namespace NextCraftLauncher;

/// <summary>启动页的一句随机句子与权重：权重越大，被抽中的概率越高。</summary>
public sealed record LaunchTipLine(string Text, double Weight);

/// <summary>
/// 启动页随机句子库：来自 Assets/Text/launch-lines.txt。
/// 每行格式为 <c>句子|权重</c>；以 <c>#</c> 开头的是注释。
/// </summary>
public static class LaunchTipLines
{
    private const string AssetUri = "avares://NextCraftLauncher/Assets/Text/launch-lines.txt";

    private static readonly LaunchTipLine[] Lines = Load();

    public static IReadOnlyList<LaunchTipLine> All => Lines;

    private static LaunchTipLine[] Load()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(AssetUri));
            using var reader = new StreamReader(stream);
            var content = reader.ReadToEnd();

            var lines = new List<LaunchTipLine>();
            foreach (var raw in content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;

                var text = line;
                var weight = 1d;
                var separator = line.LastIndexOf('|');
                if (separator > 0 &&
                    double.TryParse(
                        line[(separator + 1)..].Trim(),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var parsed))
                {
                    text = line[..separator].Trim();
                    weight = Math.Max(0, parsed);
                }

                if (text.Length > 0) lines.Add(new LaunchTipLine(text, weight));
            }

            return lines.ToArray();
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"读取启动页句子失败：{exception.Message}");
            return Array.Empty<LaunchTipLine>();
        }
    }
}
