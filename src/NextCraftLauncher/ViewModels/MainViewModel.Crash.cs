using System;
using System.Text;
using NextCraftLauncher.Core.Launch;

namespace NextCraftLauncher.ViewModels;

public partial class MainViewModel
{
    /// <summary>游戏异常退出后展示崩溃卡片：摘要 + 崩溃报告路径 + 排查建议。</summary>
    private void ShowGameCrash(string versionId, int exitCode, GameCrashSummary summary)
    {
        _downloadErrorContext = string.IsNullOrWhiteSpace(versionId)
            ? $"启动游戏后异常退出（代码 {exitCode}）"
            : $"启动 {versionId} 后游戏异常退出（代码 {exitCode}）";
        _downloadErrorException = null;
        _errorReportExtra = BuildCrashExtra(summary);
        _errorDialogDetailPath = summary.ReportPath;
        ErrorDialogDetailText = summary.ReportPath is not null ? "打开崩溃报告" : "打开 log 文件";

        DownloadErrorTitle = $"游戏异常退出（代码 {exitCode}）";

        var message = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(summary.Description))
            message.AppendLine($"崩溃描述：{summary.Description}");
        if (!string.IsNullOrWhiteSpace(summary.ExceptionLine))
            message.AppendLine($"异常：{summary.ExceptionLine}");
        if (!string.IsNullOrWhiteSpace(summary.ReportPath))
            message.AppendLine($"崩溃报告：{summary.ReportPath}");
        if (!string.IsNullOrWhiteSpace(summary.Advice))
            message.AppendLine($"建议：{summary.Advice}");

        DownloadErrorHint = message.Length > 0
            ? message.ToString().TrimEnd()
            : "游戏没有生成崩溃报告，请查看日志了解详情。";
        IsDownloadErrorDialogOpen = true;
    }

    private static string BuildCrashExtra(GameCrashSummary summary)
    {
        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(summary.ReportPath))
            builder.AppendLine($"崩溃报告：{summary.ReportPath}");
        if (!string.IsNullOrWhiteSpace(summary.Description))
            builder.AppendLine($"描述：{summary.Description}");
        if (!string.IsNullOrWhiteSpace(summary.ExceptionLine))
            builder.AppendLine($"异常：{summary.ExceptionLine}");
        if (!string.IsNullOrWhiteSpace(summary.Advice))
            builder.AppendLine($"建议：{summary.Advice}");
        return builder.ToString().TrimEnd();
    }
}
