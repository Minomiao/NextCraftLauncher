using Avalonia.Controls;

namespace NextCraftLauncher.Controls;

/// <summary>
/// 统一侧边栏容器：固定总宽 194（内容 176 + 左内缩 18），内容由宿主通过
/// <see cref="ContentControl.Content"/> 提供。模板不裁切子元素，进入动画可以从
/// 左侧 18 像素外滑入而不被截断。
/// </summary>
/// <remarks>
/// 宽度与内缩见 App.axaml 中 <c>controls|SideBar</c> 的样式。导航按钮本身沿用
/// <c>Button.side</c>，这里只负责栏位尺寸与内缩，避免各页面各写一套。
/// </remarks>
public class SideBar : ContentControl
{
}
