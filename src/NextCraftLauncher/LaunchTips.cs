using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Platform;
using NextCraftLauncher.Core.Logging;

namespace NextCraftLauncher;

/// <summary>启动页随机句子：来自 Assets/launch-lines.txt，一行一句。</summary>
public static class LaunchTipLines
{
    private const string AssetUri = "avares://NextCraftLauncher/Assets/launch-lines.txt";

    private static readonly string[] Lines = Load();

    public static IReadOnlyList<string> All => Lines;

    private static string[] Load()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(AssetUri));
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd()
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .ToArray();
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"读取启动页句子失败：{exception.Message}");
            return Array.Empty<string>();
        }
    }
}
