# 构建与发布

## 环境

- Windows 10 / 11 x64
- [.NET 10 SDK](https://dotnet.microsoft.com/)（仓库的 `global.json` 固定了 SDK 主版本）

## 开发构建

```powershell
dotnet build src/NextCraftLauncher/NextCraftLauncher.csproj -c Debug
```

输出在 `src/NextCraftLauncher/bin/Debug/net10.0/NextCraftLauncher.exe`。
Debug 构建不把运行时标识写进输出路径，所以直接运行这个 exe 即可。

调试时的 `NCL` 数据目录就在 exe 旁边（`bin/Debug/net10.0/NCL`），可以随时删掉重新初始化。

> Windows 上如果程序正在运行，构建会因文件占用失败，先关闭启动器再构建。

## 发布

```powershell
dotnet publish src/NextCraftLauncher/NextCraftLauncher.csproj -c Release
```

- 目标为 `win-x64`、自包含、单文件、开启裁剪，产物约 22 MB；
- 输出在 `src/NextCraftLauncher/bin/Release/net10.0/win-x64/publish/`；
- 裁剪相关设置见 `NextCraftLauncher.csproj` 与 `Properties/PublishProfiles/win-x64.pubxml`：
  三个项目程序集用 `TrimmerRootAssembly` 整体保留，并开启 `JsonSerializerIsReflectionEnabledByDefault`，
  否则 `ViewLocator` 反射与 JSON 读写会在裁剪后失效。

## 已知警告

目前构建会剩下 2 条同样的警告：

```
IconCache.cs(270,13): warning CS0618: Bitmap.Save(string, int?) 已过时
IconCache.cs(287,9):  warning CS0618: Bitmap.Save(string, int?) 已过时
```

原因是 SkiaSharp 的旧重载被标记为过时，不影响运行；换成 `BitmapEncoderOptions` 重载即可消除。

## 环境变量

| 变量 | 用途 |
| --- | --- |
| `NCL_MS_CLIENT_ID` | 正版登录使用的 client ID；不设置则关闭正版登录，见 [auth.md](auth.md) |
| `NCL_CURSEFORGE_API_KEY` | CurseForge API Key；为空时只搜索 Modrinth |

两个变量都在启动时读取，修改后需要重启启动器。

## 依赖说明

界面使用 Avalonia 12.1.4 + Fluent 主题，MVVM 使用 CommunityToolkit.Mvvm。
项目不再依赖 WebView2（旧的浏览器登录实现已移除）。
