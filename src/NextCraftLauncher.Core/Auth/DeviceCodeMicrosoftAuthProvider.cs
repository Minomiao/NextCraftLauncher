using System;
using System.Threading;
using System.Threading.Tasks;

namespace NextCraftLauncher.Core.Auth;

/// <summary>
/// 自建 Entra 应用的路由：v2 消费者端点的设备码流程。
/// <para/>
/// 应用 ID 必须先在 Mojang 侧通过审核（<c>aka.ms/mce-reviewappid</c>），
/// 否则最后一步 <c>/login_with_xbox</c> 会返回 403 Invalid app registration。
/// </summary>
public sealed class DeviceCodeMicrosoftAuthProvider : IMicrosoftAuthProvider
{
    private const string Scope = "XboxLive.signin offline_access";
    private const string DeviceCodeUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode";
    private const string TokenUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";

    public DeviceCodeMicrosoftAuthProvider(string clientId)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new ArgumentException("Microsoft OAuth client id is required.", nameof(clientId));

        ClientId = clientId.Trim();
    }

    public string ClientId { get; }

    public bool SupportsBrowserSignIn => false;

    public string RedirectUri => string.Empty;

    public string CreateAuthorizeUrl() =>
        throw new NotSupportedException("该客户端只支持设备码登录。");

    public LiveTokens? ParseRedirect(Uri url) => null;

    public Task<DeviceCodeInfo> RequestDeviceCodeAsync(CancellationToken cancellationToken) =>
        MicrosoftAuth.RequestDeviceCodeAsync(
            DeviceCodeUrl, ClientId, Scope, legacyResponseType: false, cancellationToken);

    public Task<LiveTokens?> PollDeviceCodeAsync(string deviceCode, CancellationToken cancellationToken) =>
        MicrosoftAuth.PollDeviceCodeAsync(TokenUrl, ClientId, deviceCode, cancellationToken);

    public Task<LiveTokens> RefreshAsync(string refreshToken, CancellationToken cancellationToken) =>
        MicrosoftAuth.RefreshTokensAsync(TokenUrl, ClientId, refreshToken, Scope, cancellationToken);
}
