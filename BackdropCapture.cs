using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlossUI;

/// <summary>
/// Allocation-free screen-region grabber: BitBlt into a DIB section, then WritePixels into a reusable WriteableBitmap.
/// Only alive while the overlay is visible; Release() frees every GDI/bitmap resource so the idle cost is zero.
/// </summary>
internal sealed class BackdropCapture
{
    private IntPtr _memDc, _dib, _old, _bits;
    private int _w, _h;

    public int X { get; private set; }
    public int Y { get; private set; }
    public int Width => _w;
    public int Height => _h;
    public WriteableBitmap? Bitmap { get; private set; }

    /// <summary>Sets the screen rectangle (physical px) to capture; reallocates only when the size changes.</summary>
    public void SetRegion(int x, int y, int w, int h)
    {
        X = x; Y = y;
        if (w == _w && h == _h && Bitmap != null) return;

        Release();
        if (w <= 0 || h <= 0) return;

        IntPtr screen = Native.GetDC(IntPtr.Zero);
        try
        {
            var bmi = new Native.BITMAPINFOHEADER
            {
                biSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h,          // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0       // BI_RGB
            };
            _dib = Native.CreateDIBSection(screen, ref bmi, 0, out _bits, IntPtr.Zero, 0);
            if (_dib == IntPtr.Zero || _bits == IntPtr.Zero) { Release(); return; }
            _memDc = Native.CreateCompatibleDC(screen);
            _old = Native.SelectObject(_memDc, _dib);
        }
        finally { Native.ReleaseDC(IntPtr.Zero, screen); }

        _w = w; _h = h;
        Bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
    }

    /// <summary>Copies the current screen content of the region into <see cref="Bitmap"/>.</summary>
    public void Grab()
    {
        if (Bitmap == null || _memDc == IntPtr.Zero) return;
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        try
        {
            if (!Native.BitBlt(_memDc, 0, 0, _w, _h, screen, X, Y, Native.SRCCOPY | Native.CAPTUREBLT)) return;
        }
        finally { Native.ReleaseDC(IntPtr.Zero, screen); }

        Bitmap.WritePixels(new Int32Rect(0, 0, _w, _h), _bits, _w * _h * 4, _w * 4);
    }

    public void Release()
    {
        if (_memDc != IntPtr.Zero)
        {
            if (_old != IntPtr.Zero) Native.SelectObject(_memDc, _old);
            Native.DeleteDC(_memDc);
        }
        if (_dib != IntPtr.Zero) Native.DeleteObject(_dib);
        _memDc = _dib = _old = _bits = IntPtr.Zero;
        _w = _h = 0;
        Bitmap = null;
    }
}
