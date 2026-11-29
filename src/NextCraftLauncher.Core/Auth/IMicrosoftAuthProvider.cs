using System;
using System.Threading;
using System.Threading.Tasks;

namespace NextCraftLauncher.Core.Auth;

/// <summary>
/// 拿到 Microsoft Live 令牌的一条路径。
/// <para/>
/// 目前有两种实现：旧公共客户端的隐式授权 + 设备码，以及自建应用的 v2 设备码。
/// 换客户端或换授权方式时只替换实现，登录与启动逻辑不用动。
/// </summary>
public interface IMicrosoftAuthProvider
{
    string ClientId { get; }

    /// <summary>是否支持在应用内打开登录页（隐式授权）拿令牌。</summary>
    bool SupportsBrowserSignIn { get; }

    /// <summary>隐式授权完成后跳回的地址；不支持浏览器登录时为空。</summary>
    string RedirectUri { get; }

    string CreateAuthorizeUrl();

    /// <summary>解析登录页跳转地址；拿到令牌时返回，用户拒绝时抛出说明，尚未完成时返回 null。</summary>
    LiveTokens? ParseRedirect(Uri url);

    Task<DeviceCodeInfo> RequestDeviceCodeAsync(CancellationToken cancellationToken);

    /// <summary>轮询一次；仍在等待用户授权时返回 <c>null</c>。</summary>
    Task<LiveTokens?> PollDeviceCodeAsync(string deviceCode, CancellationToken cancellationToken);

    Task<LiveTokens> RefreshAsync(string refreshToken, CancellationToken cancellationToken);
}
