using System;

namespace NextCraftLauncher.Core.Auth;

/// <summary>
/// 正版登录使用的客户端配置。
/// <para/>
/// 只接受我们自己的、且已在 Mojang 侧通过审核的应用 ID（<c>aka.ms/mce-reviewappid</c>）；
/// 通过环境变量 <c>NCL_MS_CLIENT_ID</c> 提供。
/// 未配置或留空时正版登录入口保持关闭，不会退回任何公共或借用 ID。
/// </summary>
public static class MicrosoftAuthSettings
{
    // 本地测试时可临时启用下面这一行（验证完记得还原，不要提交启用状态）：
    // private const string TestClientId = "c7104738-eff0-4fc9-a4ad-59e2c72ec691";

    public static string? ClientId { get; } = Normalize(
        Environment.GetEnvironmentVariable("NCL_MS_CLIENT_ID"));

    public static bool IsConfigured => ClientId is not null;

    private static string? Normalize(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
