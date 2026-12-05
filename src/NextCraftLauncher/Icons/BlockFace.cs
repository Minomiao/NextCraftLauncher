using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media.Imaging;
using NextCraftLauncher.Controls;

namespace NextCraftLauncher.Icons;

/// <summary>把方块的正视图预渲染成 2D 位图，供轮播直接绘制，避免运行时三维渲染。</summary>
public static class BlockFace
{
    private const int Size = 256;
    private const int HaloSize = 48;

    private static readonly Dictionary<string, Bitmap?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    public static Bitmap? Get(string block, double yaw, bool halo = false)
    {
        if (string.IsNullOrWhiteSpace(block)) return null;

        var size = halo ? HaloSize : Size;
        var key = $"{block}@{yaw}@{size}";
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
        }

        Bitmap? result = null;

        try
        {
            var icon = new BlockIcon
            {
                Block = block,
                Yaw = yaw,
                Pitch = 0,
                Width = size,
                Height = size,
            };

            icon.Measure(new Size(size, size));
            icon.Arrange(new Rect(0, 0, size, size));

            var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
            bitmap.Render(icon);
            result = bitmap;
        }
        catch (Exception)
        {
            result = null;
        }

        lock (Gate)
        {
            Cache[key] = result;
        }

        return result;
    }
}
