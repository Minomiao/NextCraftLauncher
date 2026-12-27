# 数据目录

## 启动器目录 `NCL`

固定位于启动器 exe 同级的 `NCL` 目录（`AppSettings.DataDirectory`），不写入注册表或用户配置目录。

| 路径 | 内容 |
| --- | --- |
| `NCL/settings.json` | 游戏目录与文件夹、各文件夹上次选中的版本、离线账号列表、内存、Java、下载源、内容页选项、主题与实验性功能等设置 |
| `NCL/account.json` | 正版账号的刷新令牌、访问令牌、UUID、Xuid（明文，请勿分享） |
| `NCL/log/launcher-yyyy-MM-dd.log` | 按天分文件的运行日志，自动保留 7 天 |
| `NCL/user/mods/<项目名>/` | 通过启动器下载的 Mod（本机资源库） |
| `NCL/user/resourcepacks/<项目名>/` | 通过启动器下载的材质包 |
| `NCL/user/shaderpacks/<项目名>/` | 通过启动器下载的光影包 |
| `NCL/cache/` | 全部可重建的缓存，删除后会自动重新获取 |

`NCL/cache` 中需要了解的文件：

| 路径 | 内容 |
| --- | --- |
| `version_manifest_v2.json` | 最近一次成功获取的 Minecraft 版本清单 |
| `java_runtime_index.json` | 最近一次成功获取的 Java 运行时清单 |
| `loaders/<loader>/<mc 版本>.json` | 加载器版本列表（72 小时有效） |
| `loaders/optifine.json` | OptiFine 版本列表（24 小时有效） |
| `shaders/<iris 分组>/<mc 版本>.json` | Iris 版本列表（72 小时有效） |
| `indexes/*.json` | Prism 加载器索引（Forge / NeoForge 的版本来源之一） |
| `installers/` | 下载过的 Forge / NeoForge / OptiFine 安装器 |
| `modpacks/<项目>/<版本>.mrpack` | 下载过的整合包原文件 |
| `icons/` | 方块图标预渲染结果与 `manifest.json` |
| `mods/icons/`、`mods/search/`、`mods/versions/`、`mods/aliases.json` | Mod 图标、搜索结果、文件列表与中文名缓存 |
| `palette.json` | 由系统强调色计算出的配色缓存 |

Mod 相关缓存（图标 / 搜索 / 文件列表）总量不超过 500 MB，超出后按最后写入时间从旧到新清理到 450 MB 以下。

## 游戏目录

默认是 `%APPDATA%\.minecraft`（`AppSettings.GetDefaultMinecraftDirectory`），可在界面中添加或切换多个游戏目录；
每个目录上次选中的版本、隐藏的版本以及各版本的图标覆盖均记录在 `settings.json`。

## 版本隔离下的路径

是否隔离由 `VersionIsolationDetector` 判定，结果会写进 `versions/<版本>/NCL/Setup.ini` 与 `PCL/Setup.ini`。
两种模式下这几个目录的位置不同：

| 内容 | 隔离开启 | 隔离关闭 |
| --- | --- | --- |
| Mod | `versions/<版本>/mods` | `.minecraft/mods` |
| 存档 | `versions/<版本>/saves` | `.minecraft/saves` |
| 材质包 | `versions/<版本>/resourcepacks` | `.minecraft/resourcepacks` |
| 光影 | `versions/<版本>/shaderpacks` | `.minecraft/shaderpacks` |
| 截图 | `versions/<版本>/screenshots` | `.minecraft/screenshots` |

版本设置页的「Mod / 材质 / 光影」分栏与「文件夹」按钮均按此规则解析路径，
`Core/Minecraft/VersionResolver.Resolve` 会返回隔离信息。

## 版本目录与游戏目录里的 `NCL`

| 路径 | 内容 |
| --- | --- |
| `versions/<版本>/NCL/Setup.ini` | 版本隔离配置（与 `PCL/Setup.ini` 同步） |
| `versions/<版本>/NCL/icon.png` 等 | 整合包图标，版本列表与图标选择器自动使用 |
| `<游戏目录>/NCL/disabled/{mods,resourcepacks,shaderpacks}` | 版本设置页禁用的本地内容（隔离版本位于 `versions/<版本>/NCL/disabled`） |

禁用内容从原目录第一层移到 `NCL/disabled` 对应子目录即等于禁用，移回原目录即恢复；
游戏只扫描各目录第一层，因此不需要改文件名。见 [版本设置页](version-settings.md)。
