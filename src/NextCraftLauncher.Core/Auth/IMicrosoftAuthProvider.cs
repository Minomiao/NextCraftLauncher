using System;
using System.Threading;
using System.Threading.Tasks;

namespace NextCraftLauncher.Core.Auth;

/// <summary>
/// 拿到 Microsoft Live 令牌的一条路径。
/// <para/>
/// 目前只有自建应用的 v2 设备码实现；换授权方式时替换实现即可，
/// 登录与启动逻辑不用动。
/// </summary>
public interface IMicrosoftAuthProvider
{
    string ClientId { get; }

    Task<DeviceCodeInfo> RequestDeviceCodeAsync(CancellationToken cancellationToken);

    /// <summary>轮询一次；仍在等待用户授权时返回 <c>null</c>。</summary>
    Task<LiveTokens?> PollDeviceCodeAsync(string deviceCode, CancellationToken cancellationToken);

    Task<LiveTokens> RefreshAsync(string refreshToken, CancellationToken cancellationToken);
}
