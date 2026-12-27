# Next Craft Launcher

一个 Windows 上的 Minecraft 启动器，仍在开发中。

## 功能

- 扫描本地游戏目录，可切换或添加 `.minecraft`，也能导入 PCL2 的启动设置
- 下载 Minecraft（正式版 / 快照 / 远古版本）与 Fabric / Forge / NeoForge，以及 Iris / OptiFine 光影加载器
- 从 Modrinth 搜索并下载 Mod、材质包与光影，支持中文名检索与按已安装版本推荐
- 下载或导入本地整合包（`.mrpack`、自带内容的 CurseForge `.zip`）并安装为新版本
- 自动识别已安装的 Java，缺失时下载对应的 Java 运行时
- 版本设置：图标、改名、文件夹、补全文件、导出启动脚本，以及 Mod / 材质 / 光影的启用与禁用
- 版本隔离，兼容 PCL2 的隔离配置
- 正版登录与多个离线账号，支持多开游戏；启动失败与游戏崩溃时给出诊断卡片
- 主题色可选，明暗跟随系统，可减弱动画；实验性功能里可开启启动页装饰

## 使用

默认扫描 `%APPDATA%\.minecraft`，可以在界面里修改路径。
设置、账号、日志与缓存保存在启动器同级的 `NCL` 文件夹，详见 [docs/data-directories.md](docs/data-directories.md)。

发布版自带 .NET 运行时，直接运行即可；从源码构建需要 .NET 10 SDK，见 [docs/build.md](docs/build.md)。

## 文档

| 文档 | 内容 |
| --- | --- |
| [架构](docs/architecture.md) | 解决方案结构、版本扫描与启动、下载等子系统 |
| [构建与发布](docs/build.md) | 开发构建、单文件发布、环境变量 |
| [数据目录](docs/data-directories.md) | `NCL` 与游戏目录里各个文件 |
| [界面规范](docs/ui.md) | 字号、颜色、按钮样式、动画、弹窗层级 |
| [启动页](docs/launch.md) | 账号、随机句子、启动进度、多开与崩溃卡片 |
| [下载](docs/download.md) | 各分栏、内容搜索与安装、整合包、缓存与加速 |
| [版本设置页](docs/version-settings.md) | 各分栏的内容与数据来源 |

## 参考

开发过程中参考了 [PCL2](https://github.com/Meloong-Git/PCL)（Plain Craft Launcher 2）的交互与实现思路，
包括资源下载页的分区方式、下载源切换与超时策略，以及 Mod 搜索与图标的加载流程。
本项目为独立实现，不包含 PCL 的代码或数据文件。

中文名检索优先使用自己的别名表 `src/NextCraftLauncher.Download/Mods/Data/ModAliases.txt`，
未收录时查询 [MC百科](https://www.mcmod.cn/) 的搜索结果取得英文名，结果缓存在 `NCL\cache\mods\aliases.json`。
MC百科内容以 BY-NC-SA 3.0 协议提供。

## 图标素材

`src/NextCraftLauncher/Assets/Icons/` 下的图片只用于界面装饰，不参与游戏启动：

- `Blocks/`：方块贴图取自 Minecraft 26.3 的客户端资源，每张人为改动了几个像素
- `Sprites/`：Fabric、NeoForge 的标志（由项目作者提供）、Iris 图标与 Minecraft 26.3 的蜜脾物品贴图，
  同样做了轻微调色；渲染时按不透明像素挤出厚度
- `Discs/`：取自 Minecraft 26.4-rc-1 的 4 张唱片贴图；`Discs/Circle/` 是按像素变形得到的圆形版本，
  原图与圆形图都保留，供界面按需使用

图标会在首次启动时按固定角度预渲染到 `NCL\cache\icons\`，参数不匹配时自动重建。

## 许可

[MIT](LICENSE)。Minecraft 及其素材的版权归 Mojang Studios 所有。
