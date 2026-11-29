# 架构

## 解决方案

```
NextCraftLauncher.sln
├─ src/NextCraftLauncher           Avalonia 12 界面与 ViewModel
├─ src/NextCraftLauncher.Core      与 UI 无关的核心逻辑
└─ src/NextCraftLauncher.Download  下载源、加载器、Mod / 材质包
```

依赖方向是单向的：`NextCraftLauncher` → `Core`、`Download`；`Download` → `Core`。`Core` 不引用任何 UI
类型，`Download` 也不引用 Avalonia，方便单独测试或复用。

## 启动流程

1. `Program.Main` 创建 `AppBuilder`。
2. `App.OnFrameworkInitializationCompleted` 先初始化日志、注册颜色与字号资源，再显示 `SplashWindow`。
3. 启动画面绘制首帧后创建 `MainViewModel`：`InitializeAsync` 只扫描本地版本（Java 发现放后台），
   并填入缓存的远程版本清单。
4. 切换到 `MainWindow` 后才调用 `StartBackgroundWork` 预取远程版本、加载器与 Mod 列表。
5. 主窗口直接宿主 `LaunchView`、`DownloadView`、`SettingsView`，按可见性切换；
   `ViewLocator` 仍保留，用于按 `XxxViewModel` → `XxxView` 的约定创建视图。

## 版本

| 关注点 | 位置 |
| --- | --- |
| 扫描 `.minecraft/versions` | `Core/Minecraft/VersionScanner.cs` |
| 读取版本 JSON、合并 `inheritsFrom` | `Core/Minecraft/VersionResolver.cs` |
| 版本隔离判定 | `Core/Minecraft/VersionIsolation.cs` |
| 版本列表项与图标 | `ViewModels/VersionItemViewModel.cs`、`Icons/VersionIcon.cs` |

- `VersionResolver.Resolve` 返回合并后的主类、库、natives、资源目录与隔离结果；
  `MissingFiles` 用于「补全文件」。
- 隔离由 `VersionIsolationDetector` 判定，顺序为：`NCL/Setup.ini` → `PCL/Setup.ini` →
  HMCL 配置 → 目录里已有 `mods` / `saves` → 按下载设置里的全局策略。结果会同时写回两份 ini，
  保证与 PCL2 行为一致。
- 隔离开启时，`mods`、`saves`、`resourcepacks`、`screenshots` 等都在版本目录下；
  未隔离时在 `.minecraft` 下。见 [数据目录](data-directories.md)。

## 启动游戏

1. `MainViewModel.LaunchAsync` 校验账号、版本与 Java；
2. `Core/Launch/LaunchPlanBuilder.cs` 填充 `auth_*`、`classpath`、`natives_directory` 等占位符，
   离线账号使用 `user_type=legacy` 与固定的 UUID 生成规则；
3. `Core/Launch/GameLauncher.cs` 启动进程、转发输出到游戏日志，并向界面回报开始 / 结束。

正版账号在启动前会调用 `EnsureMicrosoftSessionAsync`，必要时刷新令牌，详见 [auth.md](auth.md)。

## 下载

| 模块 | 位置 |
| --- | --- |
| 版本清单与文件 | `Download/Minecraft/*` |
| 加载器（Fabric / Forge / NeoForge / Fabric API） | `Download/Loaders/*` |
| Java 运行时 | `Download/Java/*` |
| Mod 与材质包（Modrinth / CurseForge） | `Download/Mods/*` |
| 下载任务队列与速度统计 | `ViewModels/DownloadTaskViewModel.cs`、`MainViewModel.Download*.cs` |

- 下载源由 `DownloadMirror` 描述：`Automatic`（官方与 BMCLAPI 竞速）、`Official`、`MojangCdn`、
  `BmclApi`。游戏文件、加载器、Java 可分别选择。
- 所有下载都进入任务队列，界面只负责展示；任务状态、进度与速度在 `DownloadTaskViewModel`。
- Mod 搜索优先用本性别名表 `Download/Mods/Data/ModAliases.txt`，未命中时查询 MC百科并缓存；
  CurseForge 需要 API Key，未提供时只搜索 Modrinth。

## 设置与账号

- 设置是 `NCL/settings.json`，模型见 `Core/Settings/AppSettings.cs`；启动、下载、外观三组
  对应的界面分栏在 `ViewModels/SettingsSection.cs`。
- 账号单独存 `NCL/account.json`（`Core/Auth/AccountStore.cs`），保存刷新令牌、Minecraft
  访问令牌与过期时间；**刷新令牌是明文**，不要分享该文件。
- 日志 `NCL/log/launcher-*.log` 按天分文件，保留 7 天。

## 界面

- 页面只有三个：`LaunchView`、`DownloadView`、`SettingsView`，通过顶部导航切换；
  页内再分栏（如版本的「启动 / 版本」，下载的「版本 / Mod / 材质包 / Java / 任务」）。
- `MainViewModel` 按职责拆成多个 partial 文件（`Launch`、`DownloadMods`、`VersionSettings`、
  `Accounts` 等），新增功能时优先沿用同一职责文件。
- 颜色与字号是运行时资源，见 [界面规范](ui.md)；不要把颜色、字号写死在视图里。
