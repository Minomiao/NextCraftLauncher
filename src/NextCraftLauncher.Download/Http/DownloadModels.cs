namespace NextCraftLauncher.Download;

public sealed record DownloadProgress(string FileName, long BytesReceived, long? TotalBytes)
{
    public double? Percent => TotalBytes is > 0
        ? (double)BytesReceived / TotalBytes.Value * 100
        : null;
}

public sealed record DownloadResult(string FilePath, long BytesWritten, bool Skipped, bool HashVerified);

/// <summary>
/// 下载连接预算：同一个任务里的所有文件 / 分片共用，避免调高分片数后连接数失控。
/// </summary>
public sealed class DownloadConnectionBudget : IDisposable
{
    private readonly SemaphoreSlim _gate;

    public DownloadConnectionBudget(int maxConnections)
    {
        var limit = Math.Max(1, maxConnections);
        _gate = new SemaphoreSlim(limit, limit);
    }

    public Task AcquireAsync(CancellationToken cancellationToken) => _gate.WaitAsync(cancellationToken);

    public void Release() => _gate.Release();

    public void Dispose() => _gate.Dispose();
}

/// <summary>
/// 单个文件的下载策略。默认 1 MB 起分片、最多 16 片；
/// 内容下载可调低分片门槛、提高分片数，绕开单连接限速。
/// </summary>
public sealed record DownloadTuning
{
    public int MaxSegments { get; init; } = 16;

    public long SegmentedMinimumSize { get; init; } = 1024 * 1024;

    /// <summary>单片最小字节数；越小则小文件也能拆成多片，但握手开销占比变高。</summary>
    public long MinSegmentSize { get; init; } = 256 * 1024;

    public DownloadConnectionBudget? Budget { get; init; }
}

public static class DownloadTuningPresets
{
    /// <summary>
    /// Mod / 材质包 / 光影 / 整合包文件：普遍只有几十 KB 到几 MB，单连接很容易卡十几秒，
    /// 因此 256 KB 起分片、每片 128 KB（上限只是防御极端大文件），
    /// 再用 160 条连接的总预算把剩下的分片铺满，避免最后一个大分片慢慢爬。
    /// </summary>
    public static DownloadTuning Content { get; } = new()
    {
        MaxSegments = 4096,
        SegmentedMinimumSize = 256 * 1024,
        MinSegmentSize = 128 * 1024,
        Budget = new DownloadConnectionBudget(160),
    };
}
