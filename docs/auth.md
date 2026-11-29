# 正版登录

## 现状

- 只保留 **Microsoft Entra（v2 消费者端点）+ 设备码** 一条路径，不打开内嵌浏览器。
- 启动器不自带 client ID。未配置时，点「登录 / 切换账号」或选择正版后点「启动」都会弹出
  「暂不可用」提示，离线登录不受影响。
- 配置入口只有一个环境变量：

  ```
  NCL_MS_CLIENT_ID=<应用 ID>
  ```

  为空或不设置即关闭入口；显式设成空串同样视为未配置。

## 为什么必须有 client ID

OAuth 的每一步都要求客户端身份：

```http
POST https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode
client_id=<Client ID>&scope=XboxLive.signin offline_access

POST https://login.microsoftonline.com/consumers/oauth2/v2.0/token
grant_type=urn:ietf:params:oauth:grant-type:device_code
client_id=<Client ID>&device_code=<设备码>
```

此外，Minecraft Services 还有独立的应用审核：未通过审核的 client ID 在
`POST /authentication/login_with_xbox` 会得到 **403 `Invalid app registration`**。
审核入口是 <https://aka.ms/mce-reviewappid>，需要提交应用 ID 与启动器用途。

因此本启动器**不接受**借用其他项目的 ID，也不内置旧的公共客户端 `00000000402b5328`——
那些都不是我们自己的应用，随时可能失效。

## 换票链

1. 设备码 → 微软 access token（v2，含 `offline_access`，1 小时）
2. `user.auth.xboxlive.com`：`RpsTicket = "d=" + access token`
3. `xsts.auth.xboxlive.com`：`RelyingParty = rp://api.minecraftservices.com/`
4. `api.minecraftservices.com/authentication/login_with_xbox`
5. `/minecraft/profile` 检查是否拥有 Java 版，并取得名称与 UUID

XSTS 的常见 `XErr`（无 Xbox 档案、地区不支持、未成年需家长同意）已翻译成中文提示。

## 代码结构

| 文件 | 作用 |
| --- | --- |
| `Core/Auth/MicrosoftAuthSettings.cs` | 读取 `NCL_MS_CLIENT_ID`；未配置即关闭入口 |
| `Core/Auth/IMicrosoftAuthProvider.cs` | 授权环节的接口（设备码、轮询、刷新） |
| `Core/Auth/DeviceCodeMicrosoftAuthProvider.cs` | v2 设备码实现，scope 为 `XboxLive.signin offline_access` |
| `Core/Auth/MicrosoftAuthProviders.cs` | 按配置创建实现；未配置时返回 `null` |
| `Core/Auth/MicrosoftAuth.cs` | 设备码请求工具 + Xbox / XSTS / Minecraft 换票链 |
| `Core/Auth/AccountStore.cs` | `NCL/account.json` 的读写 |
| `ViewModels/MainViewModel.Accounts.cs` | 登录命令、验证码对话框、刷新、登出 |

旧的隐式授权（WebView2 窗口）与公共客户端实现已在提交 `18a2c16` 中移除，
需要时可以从 git 历史恢复。

## 令牌保存与刷新

- `account.json` 保存：账号名、UUID、Xuid、刷新令牌、Minecraft 访问令牌及过期时间；
- 启动游戏前检查访问令牌，剩余不足 5 分钟或已过期时用刷新令牌重新走完整条换票链；
- 刷新需要同一个 client ID，所以关闭入口后旧会话只能维持到令牌过期。

## 本地测试

1. 申请或拿到一个**已通过 Mojang 审核**的应用 ID；
2. 启动前设置 `NCL_MS_CLIENT_ID`，或在 `MicrosoftAuthSettings.cs` 里临时取消注释测试 ID
   （仓库里保留了一行注释，验证完务必还原）；
3. 运行程序，点「登录」拿到验证码，在 `https://www.microsoft.com/link` 输入；
4. 若最后一步返回 403，说明该应用未获审核放行，流程本身没有问题。
