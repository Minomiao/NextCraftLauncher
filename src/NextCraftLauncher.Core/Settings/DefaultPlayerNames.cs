using System;
using System.IO;
using System.Linq;

namespace NextCraftLauncher.Core.Settings;

/// <summary>
/// 默认离线玩家名：随机单词 + 下划线 + 4 位随机数字，如 <c>falcon_4821</c>。
/// 单词表来自 Core 项目的 <c>Assets/Text/player-names.txt</c>，以内嵌资源形式打进程序集。
/// </summary>
public static class DefaultPlayerNames
{
    private const string ResourceName = "NextCraftLauncher.Core.Assets.player-names.txt";

    private static readonly string[] Words = LoadWords();

    public static string Create()
        => $"{Words[Random.Shared.Next(Words.Length)]}_{Random.Shared.Next(1000, 10000)}";

    private static string[] LoadWords()
    {
        using var stream = typeof(DefaultPlayerNames).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null) return Array.Empty<string>();

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd()
            .Split(new[] { '\r', '\n', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Trim())
            .Where(word => word.Length > 0)
            .ToArray();
    }
}
