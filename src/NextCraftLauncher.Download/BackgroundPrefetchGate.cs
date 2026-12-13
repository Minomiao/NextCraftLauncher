namespace NextCraftLauncher.Download;

/// <summary>
/// 前台下载任务与后台预取之间的全局闸门。
/// <para/>
/// 规则：有下载任务运行时，后台预取（启动预取、翻页预取、加载器列表预取）全部暂停，
/// 把带宽让给前台任务；用户主动打开某个页面时触发的预取不受限制。
/// </summary>
public static class BackgroundPrefetchGate
{
    private static readonly object Sync = new();
    private static readonly List<TaskCompletionSource> Waiters = new();
    private static bool _downloading;

    /// <summary>当前是否有下载 / 安装任务在运行。</summary>
    public static bool IsDownloadActive => Volatile.Read(ref _downloading);

    /// <summary>由界面层在任务开始 / 结束时调用。</summary>
    public static void SetDownloadActive(bool active)
    {
        lock (Sync)
        {
            if (_downloading == active) return;
            Volatile.Write(ref _downloading, active);

            if (active) return;

            foreach (var waiter in Waiters)
                waiter.TrySetResult();

            Waiters.Clear();
        }
    }

    /// <summary>下载期间挂起，直到全部任务结束；调用方取消时抛 <see cref="OperationCanceledException"/>。</summary>
    public static Task WaitForIdleAsync(CancellationToken cancellationToken)
    {
        lock (Sync)
        {
            if (!_downloading) return Task.CompletedTask;

            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled(cancellationToken);

            var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Waiters.Add(waiter);

            if (cancellationToken.CanBeCanceled)
            {
                cancellationToken.Register(() =>
                {
                    lock (Sync) Waiters.Remove(waiter);
                    waiter.TrySetCanceled(cancellationToken);
                });
            }

            return waiter.Task;
        }
    }
}
