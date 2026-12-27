# 构建与发布

## 环境

- Windows 10 / 11 x64
- [.NET 10 SDK](https://dotnet.microsoft.com/)（仓库的 `global.json` 固定了 SDK 主版本）

## 开发构建

```powershell
dotnet build src/NextCraftLauncher/NextCraftLauncher.csproj -c Debug
```

输出在 `src/NextCraftLauncher/bin/Debug/net10.0/NextCraftLauncher.exe`。
Debug 构建不将运行时标识写入输出路径，可直接运行该 exe。

调试时的 `NCL` 数据目录位于 exe 同级目录（`bin/Debug/net10.0/NCL`），删除后会在下次启动时重新初始化。

> 程序运行时构建会因文件占用失败，需先关闭启动器。

## 发布

```powershell
dotnet publish src/NextCraftLauncher/NextCraftLauncher.csproj -c Release
```

- 目标为 `win-x64`、自包含、单文件并开启裁剪，产物约 22 MB；
- 输出位于 `src/NextCraftLauncher/bin/Release/net10.0/win-x64/publish/`；
- 裁剪相关设置见 `NextCraftLauncher.csproj` 与 `Properties/PublishProfiles/win-x64.pubxml`：
  三个项目程序集通过 `TrimmerRootAssembly` 整体保留，并启用 `JsonSerializerIsReflectionEnabledByDefault`，
  否则 `ViewLocator` 反射与 JSON 读写将在裁剪后失效。

## 已知警告

构建当前会产生 2 条相同警告：

```
IconCache.cs(270,13): warning CS0618: Bitmap.Save(string, int?) 已过时
IconCache.cs(287,9):  warning CS0618: Bitmap.Save(string, int?) 已过时
```

原因是 SkiaSharp 将旧重载标记为过时，不影响运行；改用 `BitmapEncoderOptions` 重载可消除。

## 环境变量

| 变量 | 用途 |
| --- | --- |
| `NCL_MS_CLIENT_ID` | 正版登录使用的 client ID；不设置则关闭正版登录 |
| `NCL_CURSEFORGE_API_KEY` | CurseForge API Key；供保留的 CurseForge 分支使用，当前内容页界面只开放 Modrinth |

两个变量均在启动时读取，修改后需重启启动器。

## 依赖说明

界面使用 Avalonia 12.1.4 + Fluent 主题，MVVM 使用 CommunityToolkit.Mvvm。
项目不再依赖 WebView2，旧的浏览器登录实现已移除。
