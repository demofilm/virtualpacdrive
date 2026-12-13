using System.Runtime.InteropServices;
using VirtualPacDrive.Core.Model;

namespace VirtualPacDrive.UI.Services;

/// <summary>Reads the colour of a pixel anywhere on the screen (the "pick from the layout" eyedropper).</summary>
public static class ScreenColor
{
    public static Rgb? UnderCursor()
    {
        if (!GetCursorPos(out var point))
        {
            return null;
        }

        return At(point.X, point.Y);
    }

    public static Rgb? At(int x, int y)
    {
        IntPtr dc = GetDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            uint pixel = GetPixel(dc, x, y);
            if (pixel == 0xFFFFFFFF)
            {
                return null;    // CLR_INVALID: off the screen
            }

            return new Rgb((byte)(pixel & 0xFF), (byte)((pixel >> 8) & 0xFF), (byte)((pixel >> 16) & 0xFF));
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr dc, int x, int y);
}
