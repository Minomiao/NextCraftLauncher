using System;

namespace NextCraftLauncher.Core.Auth;

/// <summary>
/// 按配置选择正版登录的实现；没有配置客户端 ID 时返回 <c>null</c>，
/// 界面据此关闭正版登录入口。
/// </summary>
public static class MicrosoftAuthProviders
{
    public static IMicrosoftAuthProvider? Current { get; } = Create();

    public static bool IsConfigured => Current is not null;

    private static IMicrosoftAuthProvider? Create()
    {
        if (!MicrosoftAuthSettings.IsConfigured) return null;

        return MicrosoftAuthSettings.IsLegacyClient
            ? new LegacyMicrosoftAuthProvider()
            : new DeviceCodeMicrosoftAuthProvider(MicrosoftAuthSettings.ClientId!);
    }
}
