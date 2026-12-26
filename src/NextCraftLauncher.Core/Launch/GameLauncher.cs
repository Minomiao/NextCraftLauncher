using System.Diagnostics;
using System.Text;
using NextCraftLauncher.Core.Settings;

namespace NextCraftLauncher.Core.Launch;

public static class GameLauncher
{
    /// <summary>
    /// 启动 Java 进程，并把标准输出/错误逐行转发给日志回调。
    /// </summary>
    public static async Task<int> RunAsync(
        LaunchPlan plan,
        IProgress<string>? log = null,
        GameProcessPriority priority = GameProcessPriority.Normal,
        Action? started = null,
        Action? windowShown = null,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo(plan.JavaPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = plan.WorkingDirectory,
        };

        // 中文系统的 Java 8 输出 GBK、新版本输出 UTF-8，弄错就会满屏乱码。
        var outputEncoding = ProcessOutputEncoding.For(plan.JavaMajor);
        startInfo.StandardOutputEncoding = outputEncoding;
        startInfo.StandardErrorEncoding = outputEncoding;

        foreach (var argument in plan.Arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is not null) log?.Report(eventArgs.Data);
        };
        process.ErrorDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is not null) log?.Report(eventArgs.Data);
        };

        if (!process.Start())
            throw new InvalidOperationException("无法启动 Java 进程。");

        ApplyPriority(process, priority);
        started?.Invoke();

        if (windowShown is not null)
            _ = WatchForWindowShownAsync(process, windowShown, cancellationToken);

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (Exception) { }
            throw;
        }

        // 确保异步输出事件全部送达。
        process.WaitForExit();
        return process.ExitCode;
    }

    /// <summary>轮询游戏进程的主窗口句柄，窗口出现后回调一次。</summary>
    private static async Task WatchForWindowShownAsync(
        Process process,
        Action windowShown,
        CancellationToken cancellationToken)
    {
        const int timeoutMilliseconds = 120_000;
        const int stepMilliseconds = 120;
        var waited = 0;

        try
        {
            while (!cancellationToken.IsCancellationRequested && waited < timeoutMilliseconds)
            {
                await Task.Delay(stepMilliseconds, cancellationToken).ConfigureAwait(false);
                waited += stepMilliseconds;

                if (process.HasExited) return;

                process.Refresh();
                if (process.MainWindowHandle != IntPtr.Zero)
                {
                    windowShown();
                    return;
                }
            }

            // 个别环境拿不到主窗口句柄，超时后也按已完成处理，避免进度条一直挂着。
            if (!cancellationToken.IsCancellationRequested) windowShown();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // 进程提前退出或对象已释放时忽略。
        }
    }

    /// <summary>调整游戏进程优先级；权限不足时保持系统默认，不影响启动。</summary>
    private static void ApplyPriority(Process process, GameProcessPriority priority)
    {
        try
        {
            process.PriorityClass = priority switch
            {
                GameProcessPriority.Low => ProcessPriorityClass.Idle,
                GameProcessPriority.BelowNormal => ProcessPriorityClass.BelowNormal,
                GameProcessPriority.AboveNormal => ProcessPriorityClass.AboveNormal,
                GameProcessPriority.High => ProcessPriorityClass.High,
                _ => ProcessPriorityClass.Normal,
            };
        }
        catch (Exception)
        {
            // 高优先级需要额外权限，失败时保持默认。
        }
    }

    public static string Describe(LaunchPlan plan)
    {
        var builder = new StringBuilder();
        builder.Append(plan.JavaPath);

        foreach (var argument in plan.Arguments)
            builder.Append(' ').Append(argument);

        return builder.ToString();
    }
}
