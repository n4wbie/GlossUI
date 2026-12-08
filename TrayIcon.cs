using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlossUI;

/// <summary>Minimal Shell_NotifyIcon tray icon (no WinForms dependency).</summary>
internal sealed class TrayIcon : IDisposable
{
    private const int WM_TRAY = 0x8001;
    private const int WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203, WM_RBUTTONUP = 0x0205;
    private const int CmdSettings = 1, CmdExit = 2;

    private readonly Action _onSettings, _onExit;
    private readonly HwndSource _msgWindow;
    private readonly uint _taskbarCreated;
    private IntPtr _hIcon;
    private bool _added;

    public TrayIcon(Action onSettings, Action onExit)
    {
        _onSettings = onSettings;
        _onExit = onExit;
        _taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");

        _msgWindow = new HwndSource(new HwndSourceParameters("GlossUITray")
        {
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE
            Width = 0,
            Height = 0
        });
        _msgWindow.AddHook(WndProc);

        _hIcon = IconFactory.CreateTrayIcon();
        AddIcon();
    }

    private void AddIcon()
    {
        var nid = NewData();
        nid.uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP;
        nid.uCallbackMessage = WM_TRAY;
        nid.hIcon = _hIcon;
        nid.szTip = "Gloss UI";
        _added = Native.Shell_NotifyIcon(Native.NIM_ADD, ref nid);
    }

    private Native.NOTIFYICONDATA NewData()
    {
        var nid = new Native.NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<Native.NOTIFYICONDATA>(),
            hWnd = _msgWindow.Handle,
            uID = 1,
            szTip = "",
            szInfo = "",
            szInfoTitle = ""
        };
        return nid;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_TRAY)
        {
            int ev = (int)(lParam.ToInt64() & 0xFFFF);
            if (ev == WM_RBUTTONUP) ShowMenu();
            else if (ev == WM_LBUTTONUP || ev == WM_LBUTTONDBLCLK) _onSettings();
            handled = true;
        }
        else if (_taskbarCreated != 0 && (uint)msg == _taskbarCreated)
        {
            AddIcon(); // Explorer restarted
        }
        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        var menu = Native.CreatePopupMenu();
        Native.AppendMenu(menu, Native.MF_STRING, new UIntPtr((uint)CmdSettings), "Settings...");
        Native.AppendMenu(menu, Native.MF_SEPARATOR, UIntPtr.Zero, null);
        Native.AppendMenu(menu, Native.MF_STRING, new UIntPtr((uint)CmdExit), "Exit");

        Native.GetCursorPos(out var pt);
        Native.SetForegroundWindow(_msgWindow.Handle); // required so the menu closes when clicking elsewhere
        int cmd = Native.TrackPopupMenu(menu, Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON, pt.X, pt.Y, 0, _msgWindow.Handle, IntPtr.Zero);
        Native.PostMessage(_msgWindow.Handle, 0, IntPtr.Zero, IntPtr.Zero); // WM_NULL
        Native.DestroyMenu(menu);

        if (cmd == CmdSettings) _onSettings();
        else if (cmd == CmdExit) _onExit();
    }

    public void Dispose()
    {
        if (_added)
        {
            var nid = NewData();
            Native.Shell_NotifyIcon(Native.NIM_DELETE, ref nid);
            _added = false;
        }
        if (_hIcon != IntPtr.Zero) { Native.DestroyIcon(_hIcon); _hIcon = IntPtr.Zero; }
        _msgWindow.Dispose();
    }

}

internal static class IconFactory
{
    /// <summary>Loads the best frame of the embedded multi-resolution gloss.ico for the tray size and makes an HICON.</summary>
    public static IntPtr CreateTrayIcon()
    {
        int size = Math.Max(16, Native.GetSystemMetrics(Native.SM_CXSMICON));

        var dec = BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/gloss.ico"),
                                       BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        BitmapFrame best = dec.Frames.Where(f => f.PixelWidth >= size).OrderBy(f => f.PixelWidth).FirstOrDefault()
                           ?? dec.Frames.OrderByDescending(f => f.PixelWidth).First();

        // draw the chosen frame at exactly size x size (high-quality scaling)
        var dv = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.Fant);
        using (var dc = dv.RenderOpen()) dc.DrawImage(best, new Rect(0, 0, size, size));
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);

        var px = new byte[size * size * 4];
        rtb.CopyPixels(px, size * 4, 0);
        for (int i = 0; i < px.Length; i += 4) // premultiplied -> straight alpha
        {
            byte a = px[i + 3];
            if (a > 0 && a < 255)
            {
                px[i] = (byte)Math.Min(255, px[i] * 255 / a);
                px[i + 1] = (byte)Math.Min(255, px[i + 1] * 255 / a);
                px[i + 2] = (byte)Math.Min(255, px[i + 2] * 255 / a);
            }
        }

        var color = Native.CreateBitmap(size, size, 1, 32, px);
        var mask = Native.CreateBitmap(size, size, 1, 1, new byte[((size + 15) / 16) * 2 * size]);
        var info = new Native.ICONINFO { fIcon = true, hbmColor = color, hbmMask = mask };
        var hIcon = Native.CreateIconIndirect(ref info);
        Native.DeleteObject(color);
        Native.DeleteObject(mask);
        return hIcon;
    }
}
