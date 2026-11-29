# Next Craft Launcher

一个 Windows 上的 Minecraft 启动器，仍在开发中。

## 功能

- 扫描本地游戏目录，可切换或添加 `.minecraft`，也能导入 PCL2 的启动设置
- 下载 Minecraft（正式版 / 快照 / 远古版本）与 Fabric / Forge / NeoForge
- 自动识别已安装的 Java，缺失时下载对应的 Java 运行时
- 从 Modrinth / CurseForge 搜索并下载 Mod 与材质包，支持中文名检索
- 版本设置：图标、改名、文件夹、补全文件、导出启动脚本
- 版本隔离，兼容 PCL2 的隔离配置
- 主题色可选，明暗跟随系统

## 正版登录

当前构建没有内置可用的 Microsoft 应用 ID，点「登录」会提示「暂不可用」，离线账号不受影响。
配置方式与审核要求见 [docs/auth.md](docs/auth.md)。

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
| [正版登录](docs/auth.md) | 设备码流程与 client ID 审核 |
| [界面规范](docs/ui.md) | 字号、颜色、按钮样式、动画、弹窗层级 |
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
- `Sprites/`：Fabric、NeoForge 的标志（由项目作者提供）与 Minecraft 26.3 的蜜脾物品贴图，
  同样做了轻微调色；渲染时按不透明像素挤出厚度

图标会在首次启动时按固定角度预渲染到 `NCL\cache\icons\`，参数不匹配时自动重建。

## 许可

[MIT](LICENSE)。Minecraft 及其素材的版权归 Mojang Studios 所有。
