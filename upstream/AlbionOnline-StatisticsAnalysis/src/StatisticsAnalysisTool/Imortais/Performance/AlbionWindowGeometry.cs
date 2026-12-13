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

internal static class AlbionWindowGeometry
{
    internal const int Width = 1920;
    internal const int Height = 800;

    internal static PixelRect? CenterProfile(PixelRect work, PixelRect window, PixelRect client)
    {
        if (!window.Contains(client) || client.Width <= 0 || client.Height <= 0)
            return null;

        var left = client.Left - window.Left;
        var top = client.Top - window.Top;
        var right = window.Right - client.Right;
        var bottom = window.Bottom - client.Bottom;
        var outerWidth = Width + left + right;
        var outerHeight = Height + top + bottom;

        // On a 1920-wide monitor the game's client area can fit exactly, even
        // when the ordinary window's resize borders extend a few pixels past it.
        if (Width > work.Width || outerHeight > work.Height)
            return null;

        var x = work.Left + (work.Width - Width) / 2 - left;
        var y = work.Top + (work.Height - outerHeight) / 2;
        return new PixelRect(x, y, x + outerWidth, y + outerHeight);
    }
}
