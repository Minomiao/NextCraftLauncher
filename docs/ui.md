# 界面规范

## 窗口

- 默认 900×620，最小 820×540；
- 标题栏高 52：左侧品牌 / 返回按钮与版本名，中间导航，右侧最小化与关闭；
- 页面只有 `LaunchView`、`DownloadView`、`SettingsView`，内容区左右与底部留 16px、顶部 10px。

## 文字

字号、字重、透明度都来自 `Theme/Typography.cs`，视图里只用语义类：

| 类 | 字号 | 说明 |
| --- | --- | --- |
| `caption` | 11 | 次要说明、计数 |
| `meta` | 12 | 次级正文，默认自动换行 |
| `fieldLabel` | 12 | 属性行的左侧标签，透明度 72% |
| `body` | 13 | 正文 |
| `bodyStrong` | 13 | 加粗正文（列表标题） |
| `bodyMuted` | 13 | 正文，透明度 72% |
| `subsection` | 13 | 加粗小标题 |
| `section` | 15 | 分组标题 |
| `title` | 18 | 页面 / 弹窗标题 |
| `display` | 22 | 大标题 |
| `deviceCode` | 30 | 微软登录验证码 |
| `placeholder` | 12 | 空态占位，透明度 40% |

`TextWrapping`、`Trimming`、`MaxLines`、`LineHeight` 属于布局属性，可以按需直接写。

## 颜色

- 全部颜色由 `Theme/Palette.cs` 在运行时按系统强调色计算并注册成 `DynamicResource`；
- 错误 / 警告色固定（`ErrorFill*`、`ErrorTextBrush`、`Warning*`），不随主题变化，不要改；
- 常用：`SoftButtonBrush`（灰色胶囊）、`PanelFill*`（浮层 / 悬浮）、`DividerBrush`（1px 分隔线）、
  `AccentFill*` / `AccentTextBrush` / `AccentBorderBrush`、`OnFillTextBrush`（填充上的文字）。
- 深浅色在设置 → 外观的「颜色深浅」里选：跟随系统 / 浅色 / 深色，对应 `settings.json` 的 `ThemeMode`。

视图里不要写死 `#RRGGBB`。

## 按钮

| 类 | 用途 |
| --- | --- |
| `primary` | 主操作（启动、确定） |
| `outline` | 强调色描边、透明底 |
| `danger` | 实心红，破坏性确认 |
| `soft` | 主题灰底胶囊 |
| `toolbar` | 32 高、左右 14 内边距的标准工具按钮 |
| `action` | 属性行里的小动作：透明底 + 1px 描边，32 高 |
| `action danger` | 红字 + 红描边，悬浮才填实 |
| `icon` | 纯图标按钮，悬浮出浅色块 |
| `iconPicker` | 图标选择器的收起态触发器 |
| `side` | 页内左侧分栏导航（`selected` 表示选中） |
| `accountTab` | 启动页的「正版 / 离线」切换 |
| `rowAction` | 列表行内的「设置 / 删除」，默认透明、整行悬浮才出现 |
| `folderAction` | 游戏文件夹列表里的整行操作 |

## 弹窗层级

- 页面内容放在 `MainWindow` 的 `ContentRoot` 里；
- 所有弹窗都写在 `ContentRoot` 之外的根 `Panel` 中（改名、删除版本、正版登录、`MessageCard`）；
- 背景模糊是对 `ContentRoot` 施加 `BlurEffect`，所以弹窗本身不会被糊。新增弹窗时：
  1. 放在根 `Panel`、`ContentRoot` 之后；
  2. 把对应的 `IsXxxOpen` 加进 `MainWindow.OnViewModelPropertyChanged` 的属性过滤与 `overlayOpen` 判断。

验证码对话框最初放在 `LaunchView` 里，结果和页面一起被模糊，后来才搬到窗口层级。

## 动画

- 列表 / 栏目的进场统一用 `Views/EnterAnimation.cs`：
  `Play(items, startX, staggerMs, fadeMs, slideMs)`，只对已实现的行播放，长列表不会等待。
- 先落定起始值，再挂过渡：`Transitions` 先清空 → 设置 `Opacity` / transform 起点 → 再挂 `Transitions`
  → 在 `DispatcherPriority.Background` 里设终点。顺序反过来会让“复位”本身播成一段动画，开头闪一下。
- 同一轮里可能重复触发时，用自增 `revision` 只播最后一次（见 `LaunchView.QueueVersionContentAnimation`）。
- 下拉 / 折叠箭头使用全局 `IconView.chevron`，展开时旋转 90°，带 150ms 过渡。
- 弹窗背景模糊是 450ms 的 `BlurEffect.Radius` 动画；`MessageCard` 另有上移 + 倾斜的出场。

### 减弱动画

设置 → 外观的「减弱动画效果」写入 `Theme/Motion.cs` 的 `Motion.Reduced`，
由 `MainViewModel` 在启动时和切换开关时更新。新增动画必须遵守：

1. 位移、缩放、旋转、轮播、弹窗出场这类动画，要么走 `EnterAnimation.Play`，
   要么在播放前判断 `Motion.Reduced`，为真时直接设终态并跳过过渡；
2. 不要在 XAML 里给元素写本地 `<Transitions>`：本地值无法被统一样式覆盖，开关会失效。
   需要过渡时在代码里创建，在播放入口根据 `Motion.Reduced` 赋 `null` 或实例
   （`MessageCard` 与改名弹窗就是这种写法）；
3. 只做颜色 / 透明度反馈、且不超过 150ms 的过渡可以豁免，但要登记在下面。

当前豁免：

- `Button.rowAction` 悬停透明度 120ms；
- `ProgressBar` 数值缓动 350ms；
- `IconView.chevron` 旋转 150ms。

验证方式：把 `settings.json` 的 `ReduceMotion` 改成 `true` 启动一次，确认没有报错、
没有位移或缩放。开关只影响之后播放的动画，正在播放的会自然结束。
