using System.Runtime.InteropServices;

namespace StatisticsAnalysisTool.Imortais.Performance;

internal static class WindowsDisplayModes
{
    internal static bool IsListed(string monitor, PixelSize size)
    {
        for (var index = 0; TryRead(monitor, index, out var mode); index++)
        {
            if (IsProfile(mode.Width, mode.Height, size))
                return true;
        }
        return false;
    }

    internal static bool TryReadCurrent(string monitor, out DisplayMode mode) =>
        TryRead(monitor, -1, out mode); // ENUM_CURRENT_SETTINGS

    // The desktop mode saved by Windows. A fullscreen game changes the current
    // mode temporarily but not this one, so the profile size stays stable.
    internal static bool TryReadDesktop(string monitor, out DisplayMode mode) =>
        TryRead(monitor, -2, out mode); // ENUM_REGISTRY_SETTINGS

    internal static bool IsProfile(int width, int height, PixelSize size) =>
        width == size.Width && height == size.Height;

    private static bool TryRead(string monitor, int index, out DisplayMode mode)
    {
        mode = new DisplayMode { Size = (ushort)Marshal.SizeOf<DisplayMode>() };
        return EnumDisplaySettings(monitor, index, ref mode);
    }

    // DEVMODEW has fixed Unicode name buffers and a union. Only the fields
    // required to enumerate supported display modes are represented here.
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    internal struct DisplayMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(172)] public int Width;
        [FieldOffset(176)] public int Height;
        [FieldOffset(180)] public uint Flags;
        [FieldOffset(184)] public int Hertz;

        internal bool IsProgressive => (Flags & 2) == 0; // DM_INTERLACED
    }

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string monitor, int index, ref DisplayMode mode);
}
