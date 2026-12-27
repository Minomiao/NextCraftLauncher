# 架构

## 解决方案

```
NextCraftLauncher.sln
├─ src/NextCraftLauncher           Avalonia 12 界面与 ViewModel
├─ src/NextCraftLauncher.Core      与 UI 无关的核心逻辑
└─ src/NextCraftLauncher.Download  下载源、加载器、内容（Mod / 材质包 / 光影 / 整合包）
```

依赖方向是单向的：`NextCraftLauncher` → `Core`、`Download`；`Download` → `Core`。`Core` 不引用任何 UI
类型，`Download` 也不引用 Avalonia，可独立测试与复用。

## 启动流程

1. `Program.Main` 创建 `AppBuilder`。
2. `App.OnFrameworkInitializationCompleted` 先初始化日志、注册颜色与字号资源，再显示 `SplashWindow`
   （进度条与状态文字由 `SplashWindow.SetProgress` 更新）。
3. 启动画面完成首帧渲染后创建 `MainViewModel`：`InitializeAsync` 仅扫描本地版本（Java 发现于后台执行），
   并填入缓存的远程版本清单。
4. 切换到 `MainWindow` 后才调用 `StartBackgroundWork` 预取远程版本、加载器与 Mod 列表。
5. 主窗口直接承载 `LaunchView`、`DownloadView`、`SettingsView`，按可见性切换；
   `ViewLocator` 仍保留，用于按 `XxxViewModel` → `XxxView` 的约定创建视图。
6. 启动页在点击启动到游戏窗口出现期间显示进度条，多开与崩溃处理见 [启动页](launch.md)。

## 版本

| 关注点 | 位置 |
| --- | --- |
| 扫描 `.minecraft/versions` | `Core/Minecraft/VersionScanner.cs` |
| 读取版本 JSON、合并 `inheritsFrom` | `Core/Minecraft/VersionResolver.cs` |
| 版本隔离判定 | `Core/Minecraft/VersionIsolation.cs` |
| 版本列表项与图标 | `ViewModels/VersionItemViewModel.cs`、`Icons/VersionIcon.cs` |
| 版本目录 `NCL/icon.*` 整合包图标 | `ViewModels/VersionItemViewModel.cs`、`Download/Modpacks/ModpackInstaller.cs` |

- `VersionResolver.Resolve` 返回合并后的主类、库、natives、资源目录与隔离结果；
  `MissingFiles` 用于「补全文件」。
- 隔离由 `VersionIsolationDetector` 判定，顺序为：`NCL/Setup.ini` → `PCL/Setup.ini` →
  HMCL 配置 → 目录里已有 `mods` / `saves` → 按下载设置里的全局策略。结果会同时写回两份 ini，
  保证与 PCL2 行为一致。
- 隔离开启时，`mods`、`saves`、`resourcepacks`、`shaderpacks`、`screenshots` 等都在版本目录下；
  未隔离时在 `.minecraft` 下。见 [数据目录](data-directories.md)。

## 启动游戏

1. `MainViewModel.LaunchAsync` 校验账号、版本与 Java；
2. `Core/Launch/LaunchPlanBuilder.cs` 填充 `auth_*`、`classpath`、`natives_directory` 等占位符，
   离线账号使用 `user_type=legacy` 与固定的 UUID 生成规则；
3. `Core/Launch/GameLauncher.cs` 启动进程、转发输出到游戏日志，并向界面回报开始 / 结束。

正版账号在启动前会调用 `EnsureMicrosoftSessionAsync`，必要时刷新令牌。

- 支持多开：`LaunchAsync` 允许并发执行，`_activeGameCount` 与 `_runningVersions` 跟踪运行中的实例；
  同一版本多开时最后一个实例退出才视为结束。
- 运行中的版本禁止重命名、删除、修改 Mod / 材质 / 光影与补全文件；不影响其他下载任务。
- 游戏异常退出（退出码非 0）由 `Core/Launch/GameCrashAnalyzer` 解析崩溃报告并弹出崩溃卡片；
  启动过程异常弹出错误卡片。卡片与交互见 [启动页](launch.md)。

## 下载

| 模块 | 位置 |
| --- | --- |
| 版本清单与文件 | `Download/Minecraft/*` |
| 加载器（Fabric / Forge / NeoForge / Fabric API） | `Download/Loaders/*` |
| Java 运行时 | `Download/Java/*` |
| 光影加载器（Iris / OptiFine） | `Download/Loaders/IrisCatalog.cs`、`OptiFineCatalog.cs`、`OptiFineInstaller.cs` |
| Mod / 材质包 / 光影 / 整合包（Modrinth） | `Download/Mods/*`、`Download/Modpacks/*` |
| 下载任务队列与速度统计 | `ViewModels/DownloadTaskViewModel.cs`、`MainViewModel.Download*.cs` |

- 下载源由 `DownloadMirror` 描述：`Automatic`（官方与 BMCLAPI 竞速）、`Official`、`MojangCdn`、
  `BmclApi`。游戏文件、加载器、Java 可分别选择。
- 所有下载都进入任务队列，界面只负责展示；任务状态、进度与速度在 `DownloadTaskViewModel`。
- 内容页目前只开放 Modrinth；CurseForge 的搜索与版本分支保留但界面不进入。
  本地整合包导入支持自带内容的 CurseForge `.zip`（`manifest.json` 的 `files` 为空）。
- 后台预取（启动预取、翻页预取、加载器列表预取）经 `Download/BackgroundPrefetchGate` 受控：
  有下载 / 安装任务运行时暂停，用户主动打开页面触发的请求不受限制。
- 分栏、推荐规则、安装落点与下载加速详见 [下载](download.md)。
- Mod 搜索优先使用本机 Mod 别名表 `Download/Mods/Data/ModAliases.txt`，未命中时查询 MC 百科并缓存。

## 设置与账号

- 设置是 `NCL/settings.json`，模型见 `Core/Settings/AppSettings.cs`；启动、下载、外观、实验性功能四组
  对应的界面分栏在 `ViewModels/SettingsSection.cs`。离线账号列表也在这里。
- 离线账号支持多个名字；首次启动时按 `Core/Assets/Text/player-names.txt` 的单词表生成
  「单词_4 位数字」默认名，之后不再自动改名。
- 启动页随机句子来自 `Assets/Text/launch-lines.txt`，每行 `句子|权重`。
- 正版账号单独存 `NCL/account.json`（`Core/Auth/AccountStore.cs`），保存刷新令牌、Minecraft
  访问令牌与过期时间；刷新令牌以明文保存，不应分享该文件。
- 日志 `NCL/log/launcher-*.log` 按天分文件，保留 7 天。

## 界面

- 页面只有三个：`LaunchView`、`DownloadView`、`SettingsView`，通过顶部导航切换；
  页内再分栏：版本为「启动 / 版本」，下载为「游戏 / Mod / 材质包 / 光影 / 整合包 / Java」与任务页，
  版本设置为「设置 / Mod / 材质 / 光影 / 导出」。
- 各页面自行控制内边距，不放在主窗口上统一设置；侧边栏统一使用 `Controls/SideBar`。
- `MainViewModel` 按职责拆成多个 partial 文件（`Launch`、`DownloadMods`、`VersionSettings`、
  `Accounts`、`Iris`、`OptiFine`、`Modpacks`、`Crash` 等），新增功能时优先沿用同一职责文件。
- 颜色与字号是运行时资源，见 [界面规范](ui.md)；颜色与字号不得在视图中硬编码。
