namespace NextCraftLauncher.Core.Launch;

/// <summary>一次游戏异常退出的诊断摘要。</summary>
public sealed record GameCrashSummary(
    string? ReportPath,
    string? Description,
    string? ExceptionLine,
    string Advice);

/// <summary>
/// 游戏异常退出后的诊断：优先找本次启动生成的 crash-reports，解析标题与根因，
/// 再结合最近的游戏输出给出排查建议。
/// </summary>
public static class GameCrashAnalyzer
{
    public static GameCrashSummary Inspect(
        string? gameDirectory,
        string? versionDirectory,
        int exitCode,
        IReadOnlyList<string> recentLines,
        DateTime startedAt)
    {
        var reportPath = FindLatestCrashReport(gameDirectory, versionDirectory, startedAt, recentLines);

        var reportText = string.Empty;
        if (reportPath is not null)
        {
            try
            {
                reportText = File.ReadAllText(reportPath);
            }
            catch (Exception)
            {
                reportPath = null;
            }
        }

        var logText = string.Join('\n', recentLines);
        var description = ExtractDescription(reportText);
        var exception = ExtractException(reportText)
                        ?? ExtractException(logText)
                        ?? ExtractFabricResolutionLine(logText);

        var advice = BuildAdvice(reportText + "\n" + logText, exitCode);
        return new GameCrashSummary(reportPath, description, exception, advice);
    }

    private static string? FindLatestCrashReport(
        string? gameDirectory,
        string? versionDirectory,
        DateTime startedAt,
        IReadOnlyList<string> recentLines)
    {
        // 游戏自己的日志里会直接给出本次崩溃报告路径，最可靠。
        foreach (var line in recentLines)
        {
            const string marker = "Crash report saved to:";
            var index = line.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0) continue;

            var path = line[(index + marker.Length)..].Trim();
            var hash = path.IndexOf("#@!@#", StringComparison.Ordinal);
            if (hash >= 0) path = path[(hash + "#@!@#".Length)..].Trim();

            if (path.Length > 0 && File.Exists(path)) return path;
        }

        var directories = new List<string>();
        if (!string.IsNullOrWhiteSpace(gameDirectory))
            directories.Add(Path.Combine(gameDirectory, "crash-reports"));
        if (!string.IsNullOrWhiteSpace(versionDirectory))
        {
            var reports = Path.Combine(versionDirectory, "crash-reports");
            if (!directories.Any(directory => string.Equals(directory, reports, StringComparison.OrdinalIgnoreCase)))
                directories.Add(reports);
        }

        var notBefore = startedAt.ToUniversalTime().AddSeconds(-3);
        string? newest = null;
        var newestTime = DateTime.MinValue;

        foreach (var directory in directories)
        {
            try
            {
                if (!Directory.Exists(directory)) continue;

                foreach (var path in Directory.EnumerateFiles(directory, "crash-*.txt"))
                {
                    var time = File.GetLastWriteTimeUtc(path);
                    if (time < notBefore || time <= newestTime) continue;

                    newest = path;
                    newestTime = time;
                }
            }
            catch (Exception)
            {
                // 目录被占用或权限不足时忽略，继续看其它位置。
            }
        }

        return newest;
    }

    private static string? ExtractDescription(string reportText)
    {
        foreach (var raw in reportText.Split('\n'))
        {
            var line = raw.Trim();
            const string prefix = "Description:";
            if (!line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

            var value = line[prefix.Length..].Trim();
            return value.Length > 0 ? Shorten(value) : null;
        }

        return null;
    }

    private static string? ExtractException(string text)
    {
        string? causedBy = null;
        string? first = null;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith("Caused by:", StringComparison.OrdinalIgnoreCase))
            {
                // 最后一个 Caused by 通常最接近根因。
                causedBy = Shorten(line);
                continue;
            }

            if (first is null &&
                (line.Contains("Exception", StringComparison.Ordinal) ||
                 line.Contains("Error:", StringComparison.Ordinal)) &&
                !line.StartsWith("at ", StringComparison.Ordinal) &&
                !line.Contains("Failed to fetch", StringComparison.Ordinal))
            {
                first = Shorten(line);
            }
        }

        return causedBy ?? first;
    }

    private static string? ExtractFabricResolutionLine(string logText)
    {
        string? localized = null;
        string? required = null;
        string? immediate = null;

        foreach (var raw in logText.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;

            if (localized is null && line.Contains("模组", StringComparison.Ordinal) &&
                line.Contains("需要", StringComparison.Ordinal))
            {
                localized = Shorten(line);
            }
            else if (required is null && line.Contains("requires", StringComparison.OrdinalIgnoreCase) &&
                     line.Contains("mod", StringComparison.OrdinalIgnoreCase))
            {
                required = Shorten(line);
            }
            else if (immediate is null && line.Contains("Immediate reason:", StringComparison.OrdinalIgnoreCase))
            {
                immediate = Shorten(line);
            }
        }

        return localized ?? required ?? immediate;
    }

    private static string BuildAdvice(string text, int exitCode)
    {
        var lower = text.ToLowerInvariant();

        if (lower.Contains("incompatible mods found") ||
            lower.Contains("mod resolution failed") ||
            lower.Contains("modresolutionexception"))
        {
            return "Mod 依赖冲突或缺少前置：请根据上方 Mod 名称补装前置，或在该版本设置的 Mod 页禁用冲突项。";
        }

        if (lower.Contains("org/lwjgl") ||
            (lower.Contains("lwjgl") &&
             (lower.Contains("noclassdeffounderror") || lower.Contains("classnotfoundexception"))))
        {
            return "LWJGL 依赖缺失或加载了错误版本：可在版本设置里补全版本文件，或重新安装该版本。";
        }

        if (lower.Contains("outofmemoryerror") || lower.Contains("java heap space"))
            return "游戏内存不足：可在启动设置里调大内存。";

        if (lower.Contains("unsupportedclassversionerror") ||
            lower.Contains("class file version") ||
            lower.Contains("compiled by a more recent version"))
        {
            return "Java 版本与游戏不匹配：请在启动设置里更换合适的 Java。";
        }

        if (lower.Contains("noclassdeffounderror") || lower.Contains("classnotfoundexception"))
            return "启动依赖不完整：可在版本设置里补全版本文件，或检查 Mod 是否与当前加载器、游戏版本匹配。";

        if (lower.Contains("opengl") || lower.Contains("glfw") ||
            lower.Contains("access violation") || lower.Contains("gpu"))
        {
            return "显卡驱动或图形环境异常：建议更新显卡驱动后重试。";
        }

        if (lower.Contains("failed to verify authentication") ||
            lower.Contains("sslhandshakeexception") ||
            lower.Contains("pkix path building"))
        {
            return "认证或网络连接失败；如果使用离线账号，这类认证警告通常不影响单人游戏，可查看日志中的其它异常。";
        }

        return exitCode == 0
            ? "游戏已正常退出。"
            : "请查看崩溃报告或日志了解详情；如果是 Mod 导致，可在版本设置里逐个禁用排查。";
    }

    private static string Shorten(string value, int maxLength = 180)
        => value.Length <= maxLength ? value : value[..maxLength] + "…";
}
