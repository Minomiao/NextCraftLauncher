using System;

namespace NextCraftLauncher.Core.Auth;

/// <summary>
/// 正版登录使用的客户端配置。
/// <para/>
/// 正式发布时应填入审核通过的应用 ID（<c>aka.ms/mce-reviewappid</c>）；
/// 留空则正版登录入口保持关闭。
/// </summary>
public static class MicrosoftAuthSettings
{
    /// <summary>
    /// 微软旧公共客户端：只能用 Live Connect 端点（隐式授权 / 设备码），
    /// 不支持 v2，也不属于我们的应用。
    /// </summary>
    public const string LegacyPublicClientId = "00000000402b5328";

    /// <summary>
    /// 测试期临时借用 Axolotl Launcher 的应用 ID，用来验证 v2 设备码链路。
    /// 正式发布前请删除这个默认值，改成我们自己的应用，或通过环境变量覆盖。
    /// </summary>
    private const string BorrowedTestClientId = "c7104738-eff0-4fc9-a4ad-59e2c72ec691";

    /// <summary>
    /// 用环境变量 <c>NCL_MS_CLIENT_ID</c> 覆盖默认值；显式设为空串表示关闭正版登录。
    /// </summary>
    public static string? ClientId { get; } = Normalize(
        Environment.GetEnvironmentVariable("NCL_MS_CLIENT_ID") ?? BorrowedTestClientId);

    public static bool IsConfigured => ClientId is not null;

    public static bool IsLegacyClient =>
        string.Equals(ClientId, LegacyPublicClientId, StringComparison.OrdinalIgnoreCase);

    private static string? Normalize(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
