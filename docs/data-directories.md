# 数据目录

## 启动器目录 `NCL`

固定放在**启动器 exe 同级**的 `NCL` 文件夹（`AppSettings.DataDirectory`），不写入注册表或用户配置目录。

| 路径 | 内容 |
| --- | --- |
| `NCL/settings.json` | 游戏目录、内存、Java、下载源、账号类型、外观等设置 |
| `NCL/account.json` | 正版账号的刷新令牌、访问令牌、UUID、Xuid（**明文，请勿分享**） |
| `NCL/log/launcher-yyyy-MM-dd.log` | 按天分文件的运行日志，自动保留 7 天 |
| `NCL/user/mods/<项目名>/` | 通过启动器下载的 Mod（本机资源库） |
| `NCL/user/resourcepacks/<项目名>/` | 通过启动器下载的材质包 |
| `NCL/cache/` | 全部可重建的缓存，删除后会自动重新获取 |

`NCL/cache` 中值得知道的文件：

| 路径 | 内容 |
| --- | --- |
| `version_manifest_v2.json` | 最近一次成功获取的 Minecraft 版本清单 |
| `java_runtime_index.json` | 最近一次成功获取的 Java 运行时清单 |
| `loaders/<loader>/<mc 版本>.json` | 加载器版本列表 |
| `indexes/*.json` | Prism 加载器索引（Forge / NeoForge 的版本来源之一） |
| `installers/` | 下载过的 Forge / NeoForge 安装器 |
| `icons/` | 方块图标预渲染结果与 `manifest.json` |
| `mods/icons/`、`mods/search/`、`mods/versions/`、`mods/aliases.json` | Mod 图标、搜索结果、文件列表与中文名缓存 |
| `palette.json` | 由系统强调色计算出的配色缓存 |

Mod 相关缓存（图标 / 搜索 / 文件列表）总量不超过 500 MB，超出后按最后写入时间清理最旧的文件。

## 游戏目录

默认是 `%APPDATA%\.minecraft`（`AppSettings.GetDefaultMinecraftDirectory`），可以在界面里添加或切换多个游戏目录；
每个目录上次选中的版本、隐藏的版本、每个版本的图标覆盖都记录在 `settings.json` 里。

## 版本隔离下的路径

是否隔离由 `VersionIsolationDetector` 判定，结果会写进 `versions/<版本>/NCL/Setup.ini` 与 `PCL/Setup.ini`。
两种模式下这几个目录的位置不同：

| 内容 | 隔离开启 | 隔离关闭 |
| --- | --- | --- |
| Mod | `versions/<版本>/mods` | `.minecraft/mods` |
| 存档 | `versions/<版本>/saves` | `.minecraft/saves` |
| 材质包 | `versions/<版本>/resourcepacks` | `.minecraft/resourcepacks` |
| 截图 | `versions/<版本>/screenshots` | `.minecraft/screenshots` |

版本设置页的「Mod / 材质」分栏与「文件夹」按钮都按这个规则取路径，
`Core/Minecraft/VersionResolver.Resolve` 会返回隔离信息。
