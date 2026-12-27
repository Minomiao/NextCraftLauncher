# 启动页

左侧为 `启动` / `版本` 两个分栏（`LaunchSection`）。`启动` 分栏充满窗口，左右下没有统一内边距，
轮播与唱片才能贴到窗口边缘渐隐；`版本` 分栏是版本管理页，见 [版本设置页](version-settings.md)。

## 启动区布局

- 中间依次为当前版本、版本名轮播、账号区、随机句子、启动进度条与「启动」按钮，
  下方「版本选择 / 版本设置」两个按钮切到版本分栏或版本设置页。
- 左下是同步版本轮播（弧形排列，显示各版本方块的正面），右下是唱片装饰。
  两者默认隐藏：设置 → 实验性功能打开「启动页装饰」后，再到设置 → 外观的「启动页面样式」选「丰富」才显示；
  「简洁」为默认值。装饰靠近窗口边缘的部分用渐变遮罩渐隐，不占布局位置。
- 右下唱片使用 `Assets/Icons/Discs/Circle/music_disc_13.png`，按最近邻采样放大保持像素边缘，
  绕自身圆心匀速旋转（一圈 24 秒）；减弱动画开启时不旋转。
- 启动期间轮播锁定不可滚动，两侧预备版本渐隐，进度条收起后恢复。

## 账号

- 正版 / 离线切换条默认隐藏，由设置 → 实验性功能的「显示正版 / 离线切换」控制。
- 离线账号是一个列表而不是单个名字：输入框按 Enter 时，已有名字直接选中，新名字校验通过后写入
  `settings.json` 的 `OfflineAccounts` 并选中；输入框不可选中文字，也不能全选。
- 校验规则：3–16 位，只允许字母、数字、下划线。下拉列表最右侧的删除按钮只在行高亮时显示；
  至少保留一个账号。
- 还没有任何离线账号时，按 `Core/Assets/Text/player-names.txt` 的单词表生成
  「单词_4 位数字」作为默认名（`DefaultPlayerNames`），之后不再自动改名。
- 正版账号存 `NCL/account.json`，登录需要 `NCL_MS_CLIENT_ID`，未配置时关闭正版登录入口。

## 随机句子

句子在启动按钮上方以「」包裹显示，数据来自 `Assets/Text/launch-lines.txt`。
每行格式为 `句子|权重`：权重越大越容易被抽中，`0` 表示永不出现；`#` 开头为注释。
每次回到启动页都会按权重重新抽一句，并尽量避开上一次的句子。界面没有调节入口，
出现概率只改 txt。见 `ViewModels/MainViewModel.LaunchTips.cs`。

## 启动进度

点击启动到游戏窗口出现期间显示进度条，步骤约 8 → 30 → 45 → 70：

- 窗口出现由 `GameLauncher` 的 `started` 回调或游戏日志中的常见启动行（`LWJGL Version:` 等）判定；
- 判定出现后平滑补到 100%，等待 500ms 再收起（`FinishGameStartingAsync`）；
- 进度条出场动画是圆点落到位置后向两侧展开成进度条，完全展开后才开始填充，
  且无论真实进度在哪都从 0 开始（`Views/LaunchView.axaml.cs`）。

同一时间只允许一次「启动中」的防连点（`_launchRequestPending` / `IsGameStarting`），
进度条收起前再次点击会被忽略。

## 多开与运行中版本

- 支持同时运行多个游戏实例，同一版本也可以多开；`_activeGameCount` 统计实例数，
  `_runningVersions` 以版本目录为键记录每个版本的实例数，最后一个实例退出才移除。
- 只有最新一次启动控制启动进度条；全部实例退出后才触发 `GameExited` 恢复启动器窗口。
- 运行中的版本不能重命名、删除、启用 / 禁用 Mod 等本地内容、补全文件；删除与设置入口会给出提示。
  其他下载（游戏版本、Java、Mod、材质、光影、整合包）不受游戏运行影响。

## 启动失败与游戏崩溃

- 启动过程抛异常：弹出 `MessageCard`，标题带操作名，可打开最近日志并复制错误报告（`ShowDownloadError`）。
- 游戏异常退出（退出码非 0）：`Core/Launch/GameCrashAnalyzer` 从本次启动后生成的
  `crash-reports` 与最近游戏输出提取崩溃描述、异常行与建议，弹出崩溃卡片；
  详情按钮优先打开崩溃报告，没有报告时打开 `log` 文件。卡片实现见 `ViewModels/MainViewModel.Crash.cs`。

## 相关代码

| 文件 | 内容 |
| --- | --- |
| `Views/LaunchView.axaml` / `.axaml.cs` | 启动区、账号区、装饰、轮播锁定、进度条动画 |
| `ViewModels/MainViewModel.Launch.cs` | 启动、多开计数、运行中版本、启动进度 |
| `ViewModels/MainViewModel.LaunchTips.cs` | 随机句子抽取 |
| `ViewModels/MainViewModel.Accounts.cs` | 离线账号列表与正版登录 |
| `ViewModels/MainViewModel.Crash.cs` | 崩溃卡片 |
| `Assets/Text/launch-lines.txt` | 启动页句子与权重 |
| `Core/Assets/Text/player-names.txt` | 默认离线名的单词表 |
