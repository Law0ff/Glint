using System;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TopDock.Interop;

namespace TopDock.Services;

/// <summary>Explorer'ın kullandığı yüksek çözünürlüklü ikonları (exe, lnk, klasör, her dosya) alır.</summary>
public static class IconService
{
    /// <param name="thumbnail">true: resim/video dosyalarında içeriğin önizlemesi; false: sadece ikon.</param>
    public static BitmapSource? GetIcon(string path, int size = 96, bool thumbnail = false)
    {
        try
        {
            Native.SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(Native.IShellItemImageFactory).GUID, out var factory);
            try
            {
                int flags = Native.SIIGBF_BIGGERSIZEOK | (thumbnail ? 0 : Native.SIIGBF_ICONONLY);
                int hr = factory.GetImage(new Native.SIZE { cx = size, cy = size }, flags, out var hbitmap);
                if (hr != 0 || hbitmap == IntPtr.Zero) return null;
                try { return FromHBitmap(hbitmap); }
                finally { Native.DeleteObject(hbitmap); }
            }
            finally
            {
                Marshal.ReleaseComObject(factory);
            }
        }
        catch
        {
            return null;
        }
    }

    // Imaging.CreateBitmapSourceFromHBitmap alfa kanalını kaybediyor; pikselleri elle kopyalıyoruz.
    static BitmapSource? FromHBitmap(IntPtr hbitmap)
    {
        if (Native.GetObject(hbitmap, Marshal.SizeOf<Native.BITMAP>(), out var bitmap) == 0) return null;

        int width = bitmap.bmWidth, height = Math.Abs(bitmap.bmHeight);
        var info = new Native.BITMAPINFO();
        info.bmiHeader.biSize = (uint)Marshal.SizeOf<Native.BITMAPINFOHEADER>();
        info.bmiHeader.biWidth = width;
        info.bmiHeader.biHeight = -height; // üstten alta
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;

        var pixels = new byte[width * height * 4];
        IntPtr hdc = Native.GetDC(IntPtr.Zero);
        try
        {
            if (Native.GetDIBits(hdc, hbitmap, 0, (uint)height, pixels, ref info, 0) == 0) return null;
        }
        finally
        {
            Native.ReleaseDC(IntPtr.Zero, hdc);
        }

        // Bazı eski ikonlarda alfa tamamen 0 gelir; bunları opak say.
        bool hasAlpha = false;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0) { hasAlpha = true; break; }
        }
        if (!hasAlpha)
        {
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        }

        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        source.Freeze();
        return source;
    }
}
