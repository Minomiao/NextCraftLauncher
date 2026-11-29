using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace NextCraftLauncher.Core.Auth;

/// <summary>
/// 旧的路由：微软公共客户端 <c>00000000402b5328</c>。
/// 令牌从内嵌登录页跳转地址的 fragment 里取，窗口不可用时退回设备码。
/// 这套端点属于 Live Connect，不能换成 v2。
/// </summary>
public sealed class LegacyMicrosoftAuthProvider : IMicrosoftAuthProvider
{
    private const string Scope = "service::user.auth.xboxlive.com::MBI_SSL";
    private const string DeviceCodeUrl = "https://login.live.com/oauth20_connect.srf";
    private const string TokenUrl = "https://login.live.com/oauth20_token.srf";
    private const string AuthorizeUrl = "https://login.live.com/oauth20_authorize.srf";

    public string ClientId => MicrosoftAuthSettings.LegacyPublicClientId;

    public bool SupportsBrowserSignIn => true;

    public string RedirectUri => "https://login.live.com/oauth20_desktop.srf";

    public string CreateAuthorizeUrl() =>
        AuthorizeUrl +
        "?client_id=" + Uri.EscapeDataString(ClientId) +
        "&response_type=token" +
        "&redirect_uri=" + Uri.EscapeDataString(RedirectUri) +
        "&scope=" + Uri.EscapeDataString(Scope);

    public LiveTokens? ParseRedirect(Uri url)
    {
        if (!url.AbsoluteUri.StartsWith(RedirectUri, StringComparison.OrdinalIgnoreCase)) return null;

        var fragment = url.Fragment.Length > 1 ? url.Fragment[1..] : string.Empty;
        if (fragment.Length == 0) return null;

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in fragment.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            if (separator <= 0) continue;

            var key = Uri.UnescapeDataString(pair[..separator]);
            values[key] = Uri.UnescapeDataString(pair[(separator + 1)..].Replace('+', ' '));
        }

        if (values.TryGetValue("error", out var error))
        {
            var description = values.GetValueOrDefault("error_description");
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(description)
                ? $"登录失败（{error}）。"
                : description);
        }

        if (!values.TryGetValue("access_token", out var access) || string.IsNullOrEmpty(access)) return null;

        values.TryGetValue("refresh_token", out var refresh);
        var seconds = values.TryGetValue("expires_in", out var raw) &&
                      int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 3600;

        return new LiveTokens(access, refresh ?? string.Empty, DateTimeOffset.UtcNow.AddSeconds(seconds));
    }

    public Task<DeviceCodeInfo> RequestDeviceCodeAsync(CancellationToken cancellationToken) =>
        MicrosoftAuth.RequestDeviceCodeAsync(
            DeviceCodeUrl, ClientId, Scope, legacyResponseType: true, cancellationToken);

    public Task<LiveTokens?> PollDeviceCodeAsync(string deviceCode, CancellationToken cancellationToken) =>
        MicrosoftAuth.PollDeviceCodeAsync(TokenUrl, ClientId, deviceCode, cancellationToken);

    public Task<LiveTokens> RefreshAsync(string refreshToken, CancellationToken cancellationToken) =>
        MicrosoftAuth.RefreshTokensAsync(TokenUrl, ClientId, refreshToken, Scope, cancellationToken);
}
