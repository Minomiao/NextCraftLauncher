# 界面规范

## 窗口

- 默认 900×620，最小 820×540；
- 标题栏高 52：左侧品牌 / 返回按钮与版本名，中间导航，右侧最小化与关闭；
- 页面只有 `LaunchView`、`DownloadView`、`SettingsView`。主窗口不给内容区统一内边距，由各页面自己控制：
  启动页充满窗口（装饰才能贴边），下载页与版本管理页 `0,10,0,16`，设置页 `0,10,16,16`。
  列表项通过自身右边距内缩，容器保持全宽，给进场动画的横向位移留出空间，不被裁切。

## 侧边栏

- 统一使用 `Controls/SideBar`（样式在 `App.axaml`）：总宽 194 = 左侧内缩 18 + 内容 176，
  模板不裁切，子项可从左侧滑入而不被截断；版本管理页的游戏文件夹列表用 `wide`（234）。
- 页内分栏导航继续使用 `Button.side`，`selected` 表示选中；各页面不得自行写死侧栏宽度。

## 文字

字号、字重与透明度均来自 `Theme/Typography.cs`，视图仅使用语义类：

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

`TextWrapping`、`Trimming`、`MaxLines`、`LineHeight` 属于布局属性，可按需直接设置。

## 颜色

- 全部颜色由 `Theme/Palette.cs` 在运行时按系统强调色计算并注册成 `DynamicResource`；
- 错误 / 警告色固定（`ErrorFill*`、`ErrorTextBrush`、`Warning*`），不随主题变化，不可修改；
- 常用：`SoftButtonBrush`（灰色胶囊）、`PanelFill*`（浮层 / 悬浮）、`DividerBrush`（1px 分隔线）、
  `AccentFill*` / `AccentTextBrush` / `AccentBorderBrush`、`OnFillTextBrush`（填充上的文字）。
- 深浅色在设置 → 外观的「颜色深浅」中选择：跟随系统 / 浅色 / 深色，对应 `settings.json` 的 `ThemeMode`。

视图中不得硬编码 `#RRGGBB`。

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
| `rowAction` | 列表行内的「设置 / 删除」，默认透明、整行悬浮或选中才出现 |
| `folderAction` | 游戏文件夹列表里的整行操作（含添加 / 导入） |
| `importOption` | 添加游戏文件夹时展开的导入方式 |
| `versionRow` | 下载版本 / 加载器 / 光影列表行，`selected` 表示选中；`loaderHeader` 为分组标题 |
| `chip` | 详情页版本条的胶囊筛选格，`selected` 表示选中 |
| `pager` | 结果翻页的上一页 / 下一页 |
| `related` | 次级页面侧栏里的同批结果入口 |
| `styleCard` | 设置 → 外观的启动页面样式卡片，`selected` 描强调色 |
| `swatch` | 主题色圆形色块，`selected` 描当前色 |

## 弹窗层级

- 页面内容放在 `MainWindow` 的 `ContentRoot` 里；
- 所有弹窗都写在 `ContentRoot` 之外的根 `Panel` 中（改名、删除版本、正版登录、`MessageCard`）；
- 背景模糊通过对 `ContentRoot` 施加 `BlurEffect` 实现，因此弹窗本身不受影响。新增弹窗须遵守：
  1. 位于根 `Panel` 中、`ContentRoot` 之后；
  2. 将对应的 `IsXxxOpen` 加入 `MainWindow.OnViewModelPropertyChanged` 的属性过滤与 `overlayOpen` 判断。

验证码对话框最初位于 `LaunchView` 内，会随页面一起被模糊，因而移至窗口层级。

## 动画

- 列表与栏目的进场统一使用 `Views/EnterAnimation.cs`：
  `Play(items, startX, staggerMs, fadeMs, slideMs)`，仅对已实现的行播放，长列表不等待。
- 先落定起始值，再挂过渡：`Transitions` 先清空 → 设置 `Opacity` / transform 起点 → 再挂 `Transitions`
  → 在 `DispatcherPriority.Background` 中设终点。若顺序相反，“复位”本身会被播放为动画，表现为开头闪烁。
- 同一轮内可能重复触发时，使用自增 `revision` 仅播放最后一次（见 `LaunchView.QueueVersionContentAnimation`）。
- 下拉与折叠箭头使用全局 `IconView.chevron`，展开时旋转 90°，过渡 150ms。
- 弹窗背景模糊为 450ms 的 `BlurEffect.Radius` 动画（半径 6，较轻）；`MessageCard` 另有上移与倾斜的出场动画。
- 启动进度条的圆点下落、展开与进度填充在 `LaunchView.axaml.cs` 中代码驱动，同样遵守 `Motion.Reduced`。

### 减弱动画

设置 → 外观的「减弱动画效果」写入 `Theme/Motion.cs` 的 `Motion.Reduced`，
由 `MainViewModel` 在启动与切换开关时更新。新增动画须遵守：

1. 位移、缩放、旋转、轮播、弹窗出场这类动画，须通过 `EnterAnimation.Play` 播放，
   或在播放前判断 `Motion.Reduced`，为真时直接设置终态并跳过过渡；
2. 不得在 XAML 中为元素设置本地 `<Transitions>`：本地值无法被统一样式覆盖，开关将失效。
   需要过渡时在代码中创建，并在播放入口根据 `Motion.Reduced` 赋 `null` 或实例
   （`MessageCard` 与改名弹窗采用此写法）；
3. 仅做颜色或透明度反馈、且不超过 150ms 的过渡可豁免，但须登记如下。

当前豁免：

- `Button.rowAction` 悬停透明度 120ms；
- `ProgressBar` 数值缓动 350ms；
- `IconView.chevron` 旋转 150ms。

验证方式：将 `settings.json` 的 `ReduceMotion` 设为 `true` 后启动一次，确认无报错、
无位移或缩放。开关仅影响此后播放的动画，正在播放的动画会自然结束。

## 启动页装饰与实验性选项

- 左下的版本轮播与右下的唱片默认隐藏。设置 → 实验性功能的「启动页装饰」打开后，
  设置 → 外观出现「启动页面样式」：简洁（默认）不显示，丰富显示两者。
  对应 `settings.json` 的 `ShowLaunchDecorations` 与 `LaunchPageStyle`。
- 设置 → 实验性功能的「显示正版 / 离线切换」默认关闭，打开后启动页顶部才出现切换条
  （`ShowAccountSwitch`）。
- 启动页的其余行为见 [启动页](launch.md)。

## 书写规范

- 只写理解实现所必需的内容；不妨碍理解或无需理解的细节不写；
- 描述保持简短，同一事实只说明一次，其余位置用链接引用。
