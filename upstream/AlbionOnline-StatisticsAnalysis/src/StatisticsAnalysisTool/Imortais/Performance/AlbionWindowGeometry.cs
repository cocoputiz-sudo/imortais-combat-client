using System;
using System.Runtime.InteropServices;

namespace StatisticsAnalysisTool.Imortais.Performance;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;

    public bool Contains(PixelRect other) =>
        Left <= other.Left && Top <= other.Top && Right >= other.Right && Bottom >= other.Bottom;
}

internal readonly record struct PixelSize(int Width, int Height);

// Albion keeps the vertical field of view and widens the horizontal one with the
// aspect ratio, so a 2.40:1 client area shows more of the battlefield to the sides.
// The profile keeps 2.40:1 and uses the full monitor width when it fits:
// 1920 × 800 on Full HD, 2560 × 1066 on QHD, 3840 × 1600 on 4K.
internal static class AlbionWindowGeometry
{
    internal const int AspectWidth = 12;
    internal const int AspectHeight = 5;
    internal const int MinimumWidth = 1280;

    // Fixed alternative for players who prefer frame rate over sharpness on
    // monitors larger than Full HD; the field of view is the same.
    internal static readonly PixelSize Classic = new(1920, 800);

    internal static PixelRect? FitProfile(PixelRect work, PixelRect window, PixelRect client,
        PixelSize? fixedSize = null)
    {
        if (!window.Contains(client) || client.Width <= 0 || client.Height <= 0 ||
            work.Width <= 0 || work.Height <= 0)
            return null;

        var left = client.Left - window.Left;
        var top = client.Top - window.Top;
        var right = window.Right - client.Right;
        var bottom = window.Bottom - client.Bottom;

        var size = Choose(work.Width, work.Height - top - bottom, fixedSize);
        if (size is null)
            return null;

        var (width, height) = size.Value;
        var outerWidth = width + left + right;
        var outerHeight = height + top + bottom;

        // When the client spans the whole monitor width the ordinary window's
        // resize borders may extend a few pixels past it; the client stays inside.
        var x = work.Left + (work.Width - width) / 2 - left;
        var y = work.Top + (work.Height - outerHeight) / 2;
        return new PixelRect(x, y, x + outerWidth, y + outerHeight);
    }

    internal static PixelSize? Choose(int maxWidth, int maxHeight, PixelSize? fixedSize) =>
        fixedSize is { } size
            ? size.Width <= maxWidth && size.Height <= maxHeight ? size : null
            : TargetSize(maxWidth, maxHeight);

    // Display timings use widths in multiples of 8; keep 2.40:1 after aligning.
    internal static PixelSize? DisplayModeSize(int monitorWidth, int monitorHeight, PixelSize? fixedSize)
    {
        if (fixedSize is not null)
            return Choose(monitorWidth, monitorHeight, fixedSize);
        var size = TargetSize(monitorWidth, monitorHeight);
        if (size is not { } target)
            return null;
        var width = target.Width - target.Width % 8;
        var height = Even(width * AspectHeight / AspectWidth);
        return width >= MinimumWidth ? new PixelSize(width, height) : null;
    }

    internal static string Label(PixelSize size) => $"{size.Width} × {size.Height}";

    internal static PixelSize? TargetSize(int maxWidth, int maxHeight)
    {
        if (maxWidth <= 0 || maxHeight <= 0)
            return null;

        var width = maxWidth;
        var height = Even(width * AspectHeight / AspectWidth);
        if (height > maxHeight)
        {
            height = maxHeight - maxHeight % 2;
            width = height * AspectWidth / AspectHeight;
        }

        return width >= MinimumWidth ? new PixelSize(width, height) : null;
    }

    internal static bool Matches(PixelRect client, PixelSize target) =>
        client.Width == target.Width && client.Height == target.Height;

    private static int Even(int value) => value - value % 2;
}
