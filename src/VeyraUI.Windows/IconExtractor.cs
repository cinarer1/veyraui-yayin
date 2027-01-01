using System.Runtime.InteropServices;
using VeyraUI.Core.Imaging;

namespace VeyraUI.Windows;

/// <summary>
/// Pulls the real icon out of an .exe/.dll (any size Windows can supply, up to 256×256 with alpha) and converts it to an RGBA image.
/// This is how "use the app's own icon" works without shipping any third-party artwork.
/// </summary>
public sealed class WindowsIconExtractor : IIconExtractor
{
    public RgbaImage? Extract(string path, int index = 0, int size = 256) => IconExtractor.Extract(path, index, size);
}

public static class IconExtractor
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, uint[] ids, uint count, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr h, int cb, out BITMAP bm);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[]? bits, ref BITMAPINFO bmi, uint usage);

    [StructLayout(LayoutKind.Sequential)] private struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant; public uint colors;
    }

    /// <summary>Returns the icon of a file, or null if it has none or extraction fails. .ico/.png files are read directly.</summary>
    public static RgbaImage? Extract(string path, int index = 0, int size = 256)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".ico" or ".png") return ImageLoader.Load(File.ReadAllBytes(path));

            var icons = new IntPtr[1]; var ids = new uint[1];
            var n = PrivateExtractIcons(path, index, size, size, icons, ids, 1, 0);
            if (n == 0 || n == 0xFFFFFFFF || icons[0] == IntPtr.Zero) return null;
            try { return ToImage(icons[0]); }
            finally { DestroyIcon(icons[0]); }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    private static RgbaImage? ToImage(IntPtr hIcon)
    {
        if (!GetIconInfo(hIcon, out var info)) return null;
        var dc = GetDC(IntPtr.Zero);
        try
        {
            if (info.hbmColor == IntPtr.Zero) return null;   // monochrome icon: not worth supporting
            if (GetObject(info.hbmColor, Marshal.SizeOf<BITMAP>(), out var bm) == 0 || bm.bmWidth <= 0 || bm.bmHeight <= 0) return null;
            int w = bm.bmWidth, h = bm.bmHeight;

            byte[]? Dib(IntPtr bmp)
            {
                var bi = new BITMAPINFO { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };   // top-down 32-bit BGRA
                var buf = new byte[w * h * 4];
                return GetDIBits(dc, bmp, 0, (uint)h, buf, ref bi, 0) == 0 ? null : buf;
            }

            var color = Dib(info.hbmColor);
            if (color == null) return null;
            var img = new RgbaImage(w, h);
            var hasAlpha = false;
            for (var i = 0; i < w * h; i++) if (color[i * 4 + 3] != 0) { hasAlpha = true; break; }
            var mask = hasAlpha || info.hbmMask == IntPtr.Zero ? null : Dib(info.hbmMask);   // old icons: transparency lives in the mask (white = transparent)
            for (var i = 0; i < w * h; i++)
            {
                img.Pixels[i * 4] = color[i * 4 + 2]; img.Pixels[i * 4 + 1] = color[i * 4 + 1]; img.Pixels[i * 4 + 2] = color[i * 4];
                img.Pixels[i * 4 + 3] = hasAlpha ? color[i * 4 + 3] : mask != null ? (byte)(mask[i * 4] > 127 ? 0 : 255) : (byte)255;
            }
            return img;
        }
        finally
        {
            if (info.hbmColor != IntPtr.Zero) DeleteObject(info.hbmColor);
            if (info.hbmMask != IntPtr.Zero) DeleteObject(info.hbmMask);
            ReleaseDC(IntPtr.Zero, dc);
        }
    }
}
