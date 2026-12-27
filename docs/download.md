# 下载

下载页左侧分栏：游戏 / Mod / 材质包 / 光影 / 整合包 / Java，底部是任务区（合计进度条与「任务」入口）。
`DownloadSection.Running` 是独立的任务视图，列出所有下载 / 安装任务卡片，可同时存在多个任务。

## 游戏与加载器

- `游戏` 分栏列出远程版本清单（正式版 / 快照 / 远古版本），按来源筛选；点进详情后顶部是
  「加载器 / 光影」两个横向分页，底部共用同一个「下载选中版本」按钮与版本名输入框。
- 加载器页：可展开分组列出 Forge / Fabric / NeoForge；选中 Fabric 后出现 Fabric API 可选分组。
- 光影加载器页：Iris（分组按 Fabric / NeoForge）与 OptiFine（仅 Forge 可与 Forge 组合，新版/旧版安装器不同）。
  两个分页共用一套兼容性，Forge 与 OptiFine 版本互相过滤。
- 选择光影时会自动补上它需要的加载器（推荐 → 最新 → 列表第一项；Fabric 同时带上 Fabric API）；
  只选 Iris 时由分组决定加载器，OptiFine 单独安装仍是原版。再点一次已选中的项可取消；
  取消联动选上的加载器时，会一并取消用户未手动改过的加载器选择。
- 底部按钮只看是否选了光影：选了光影按光影流程安装，否则走加载器 / 原版下载。
  安装加载器或光影都会创建一个新版本，连同原版文件、加载器与所需 Mod 一起落到同一版本目录。

## 内容页：Mod / 材质包 / 光影 / 整合包

四个内容页共用一套实现（`Views/DownloadView.axaml`、`ViewModels/MainViewModel.DownloadMods.cs`）：

- 搜索与翻页、缓存优先展示（无缓存或预取失败时进页面重试一次）；每类在设置 → 下载设置里有
  「进入时默认显示推荐 / 下载后打开文件夹 / 下载后进入任务页」三个选项。
- 内容源目前只开放 Modrinth：CurseForge 的搜索、版本与图标分支仍在代码里，但界面固定为 Modrinth，
  不会请求 CurseForge API（`ModCatalog` / `MainViewModel.DownloadMods.cs`）。
- 详情页版本条「全部 + 各游戏版本线」，默认可按设置停在「推荐」。推荐按已安装版本分组：
  Mod 要求实例带加载器，材质包只要求游戏版本对得上，光影还要求实例里有 Iris 或 OptiFine
  （也识别手动放进 mods 的 Iris / OptiFine）。
- 文件行按「加载器 + 游戏版本线 + 正式 / 预览」分组，可折叠；选中一行高亮，再点一次取消。
- 下载落点：推荐页落到该行目标版本的 `mods` / `resourcepacks` / `shaderpacks`（按隔离规则解析）；
  其他页面落到本机资源库 `NCL/user/<mods|resourcepacks|shaderpacks>/<项目名>/`；
  版本不兼容时弹出保存位置选择器，默认目录是 `.minecraft` 下对应文件夹。
- 光影内容页（光影包）与「游戏详情 → 光影」分页（Iris / OptiFine 加载器）是两回事：
  前者下载 `.zip` 光影包，后者安装光影加载器。Mod / 材质包 / 光影项目的图标来自 Modrinth，
  缓存在 `NCL/cache/mods/icons/`；Iris 加载器的版本列表另存 `NCL/cache/shaders/`，结构与加载器缓存一致。

## 整合包

- 在线安装：下载 `.mrpack`，解析 `modrinth.index.json` 后按「原版文件 → 加载器 → 整合包文件 → overrides」
  的阶段安装成一个隔离的新版本，版本名为「项目名 + 包版本号」。
- 本地导入：`导入整合包` 选择 `.mrpack`，或自带内容的 CurseForge `.zip`（`manifest.json` 的 `files`
  必须为空）。需要从 CurseForge 外部下载文件、或加载器不是 Fabric / Forge / NeoForge 时，
  在开始前用弹窗提示不支持。
- 包内图标（`icon.png` 等）或在线项目图标会写到版本的 `NCL/icon.*`，版本列表与图标选择器自动使用。
- 原文件缓存在 `NCL/cache/modpacks/<项目>/<版本>.mrpack`。

## 缓存与后台预取

- 内容缓存都在 `NCL/cache`：Mod 搜索 / 文件列表 / 图标与别名表、加载器版本列表、光影版本列表
  （`cache/shaders/<分组>/<mc 版本>.json`，72 小时）、OptiFine 列表、整合包原文件。见 [数据目录](data-directories.md)。
- `Download/BackgroundPrefetchGate` 是前台下载与后台预取的全局闸门：存在下载 / 安装任务时，
  启动预取、翻页预取与加载器版本预取全部暂停（`WaitForIdleAsync`），把带宽让给前台任务；
  用户主动打开某个页面触发的预取不受限制。
- 加载器预取会遍历正式版与快照（新版本优先），同时预热 OptiFine 与最近几个版本的 Iris 列表；
  Mod 预取按页拉取搜索结果与文件列表，缓存达到 500 MB 时停止写入。

## 下载引擎

- `Download/Http/DownloadClient.cs`：共享实例复用连接池与 DNS；候选镜像轮转、停滞超时、
  限流退避（3 / 6 / 9 秒）与源健康度记忆；自动模式下官方立即请求、BMCLAPI 延后 800ms 对冲。
- 大文件分片并发：默认 1 MB 起分片、每片不少于 256 KB、最多 16 片；
  内容下载使用 `DownloadTuningPresets.Content`（256 KB 起分片、每片 128 KB、最多 4096 片），
  所有分片共用 160 条连接的 `DownloadConnectionBudget`，单片失败会换源重试。
- 游戏版本下载按文件大小从大到小排队，并发从保守值起步、速度掉到水位以下且仍有排队时逐步上调；
  进度按「字节 + 每次请求固定成本」计权，避免最后几千个资源小文件让进度条长时间停在末尾。
- 整合包文件同时下载最多 16 个，同样受全局连接预算节流。
- 镜像策略由 `DownloadMirror` 描述（自动 / 官方 / Mojang CDN / BMCLAPI），清单来源、游戏版本、
  Forge / Fabric / NeoForge 可在设置 → 下载设置里分别选择。

## 相关代码

| 文件 | 内容 |
| --- | --- |
| `Views/DownloadView.axaml` / `.axaml.cs` | 下载页与任务页布局、进场动画、文件选择器 |
| `ViewModels/MainViewModel.DownloadVersions.cs` | 远程版本列表、加载器分组与安装 |
| `ViewModels/MainViewModel.Iris.cs` / `MainViewModel.OptiFine.cs` | 光影加载器页与双向过滤 |
| `ViewModels/MainViewModel.DownloadMods.cs` | Mod / 材质包 / 光影内容页与推荐 |
| `ViewModels/MainViewModel.Modpacks.cs` | 整合包在线安装与本地导入 |
| `ViewModels/DownloadTaskViewModel.cs` | 任务卡片、步骤、速度与取消 |
| `Download/Http/DownloadClient.cs` | 下载、重试、分片、镜像与连接预算 |
| `Download/BackgroundPrefetchGate.cs` | 后台预取闸门 |
| `Download/Modpacks/*` | `.mrpack` / CurseForge 索引与安装器 |
| `Download/Loaders/*` | 加载器、Iris / OptiFine 与版本列表缓存 |
