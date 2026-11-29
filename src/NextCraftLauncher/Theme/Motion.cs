using System;

namespace NextCraftLauncher.Theme;

/// <summary>
/// 全局动画开关。打开后各处动画直接落到终态，不做位移、缩放、旋转与轮播过渡。
/// 颜色、透明度等短过渡不受影响。
/// </summary>
public static class Motion
{
    public static bool Reduced { get; private set; }

    public static void Apply(bool reduced) => Reduced = reduced;
}
