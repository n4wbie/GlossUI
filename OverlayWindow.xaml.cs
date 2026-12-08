using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlossUI;

public partial class OverlayWindow : Window
{
    private const string ClosedShackle = "M34,44 L34,34 A16,16 0 0 1 66,34 L66,44";
    private const string OpenShackle   = "M34,44 L34,22 A16,16 0 0 1 66,22 L66,32";

    private const double BackdropMargin = 40;   // DIPs of extra screen captured around the card so the blur has no dark edges

    // DWM attributes (all used to make sure DWM draws nothing outside the card)
    private const int DWMWA_NCRENDERING_POLICY = 2, DWMNCRP_DISABLED = 1;
    private const int DWMWCP_DONOTROUND = 1;
    private const int WS_EX_WINDOWEDGE = 0x00000100, WS_EX_CLIENTEDGE = 0x00000200, WS_EX_STATICEDGE = 0x00020000;

    private readonly IntPtr _hwnd;
    private readonly bool _affinityOk;
    private AppConfig _cfg = new();
    private bool _opaque;

    // geometry of the card in physical pixels
    private int _pxW, _pxH;

    // animation state
    private double _p;              // 0 = hidden, 1 = fully shown
    private double _from, _to;
    private double _durMs;
    private readonly Stopwatch _sw = new();
    private bool _rendering;
    private bool _pinned;
    private readonly DispatcherTimer _hold = new();

    // live backdrop: a fast screen-region grab while (and only while) the overlay is on screen
    private const int LiveFrameMs = 33;   // ~30 fps; lower = smoother, higher = cheaper
    private readonly BackdropCapture _cap = new();
    private readonly DispatcherTimer _live = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(LiveFrameMs) };

    public OverlayWindow()
    {
        InitializeComponent();
        _hwnd = new WindowInteropHelper(this).EnsureHandle();

        ApplyWindowStyles();

        // Keep our own overlay out of the screen snapshot used for the blur.
        _affinityOk = Native.SetWindowDisplayAffinity(_hwnd, Native.WDA_EXCLUDEFROMCAPTURE);

        _hold.Tick += (_, _) => { _hold.Stop(); if (!_pinned) AnimateTo(0); };
        _live.Tick += (_, _) =>
        {
            if (IsVisible && !_opaque && _affinityOk) _cap.Grab();
        };
    }

    // ------------------------------------------------------------------ window styles
    private void ApplyWindowStyles()
    {
        // WPF already made this a layered (per-pixel alpha) window because AllowsTransparency=True,
        // which is what makes WS_EX_TRANSPARENT click-through reliable across processes.
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
        ex |= Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
        ex &= ~(Native.WS_EX_APPWINDOW | WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE | WS_EX_STATICEDGE);
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex);

        // Belt and braces: no DWM non-client rendering, no DWM rounding/border/shadow of its own.
        Native.Dwm(_hwnd, DWMWA_NCRENDERING_POLICY, DWMNCRP_DISABLED);
        Native.Dwm(_hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_DONOTROUND);
        Native.Dwm(_hwnd, Native.DWMWA_BORDER_COLOR, Native.DWMWA_COLOR_NONE);
    }

    // ------------------------------------------------------------------ configuration
    public void ApplyConfig(AppConfig cfg)
    {
        _cfg = cfg;
        _opaque = cfg.Preset == "Solid";

        BuildBrushes();
        LayoutCard(capture: IsVisible && _affinityOk);   // when hidden, the capture starts at show time
        Render(_p);
    }

    private static Color ParseColor(string s, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(s); } catch { return fallback; }
    }

    private static Brush Frozen(Brush b) { b.Freeze(); return b; }
    private static Color White(double a01) => Color.FromArgb((byte)Math.Clamp(a01 * 255, 0, 255), 255, 255, 255);
    private static Color Black(double a01) => Color.FromArgb((byte)Math.Clamp(a01 * 255, 0, 255), 0, 0, 0);
    private static Color Rgba(byte r, byte g, byte b, double a01) => Color.FromArgb((byte)Math.Clamp(a01 * 255, 0, 255), r, g, b);

    private void BuildBrushes()
    {
        bool dark = _cfg.IsDark();
        var tint = ParseColor(_cfg.TintColor, dark ? Color.FromRgb(0x14, 0x16, 0x1F) : Color.FromRgb(0xCF, 0xE0, 0xFF));
        double bg = _cfg.BackgroundOpacity / 100.0;
        double frost = _cfg.FrostIntensity / 100.0;
        double glow = _cfg.EdgeGlow / 100.0;

        double sheenMul = _cfg.Preset switch { "Liquid Glass" => 1.0, "Dark Frost" => 0.55, "Clear Acrylic" => 0.7, _ => 0.35 };
        double frostMul = _cfg.Preset switch { "Liquid Glass" => 1.0, "Dark Frost" => 0.6, "Clear Acrylic" => 0.8, _ => 0.0 };

        // --- real blur radius (WPF BlurEffect over the captured screen snapshot)
        BlurFx.Radius = _opaque ? 0 : Math.Round(frost * 60);
        Backdrop.Visibility = _opaque ? Visibility.Collapsed : Visibility.Visible;

        // --- 1) tint: diagonal gradient of the chosen colour
        double a = _opaque ? 1.0 : bg;
        var tintBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        tintBrush.GradientStops.Add(new GradientStop(Rgba(tint.R, tint.G, tint.B, Math.Min(1, a * 1.15)), 0));
        tintBrush.GradientStops.Add(new GradientStop(Rgba(tint.R, tint.G, tint.B, a * 0.75), 0.55));
        tintBrush.GradientStops.Add(new GradientStop(Rgba(tint.R, tint.G, tint.B, Math.Min(1, a)), 1));
        Tint.Background = Frozen(tintBrush);

        // --- 2) frost veil: milky white (light) or smoky (dark)
        double f = _opaque ? 0 : frost * frostMul;
        var frostBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        if (dark)
        {
            frostBrush.GradientStops.Add(new GradientStop(White(f * 0.12), 0));
            frostBrush.GradientStops.Add(new GradientStop(Black(f * 0.18), 0.5));
            frostBrush.GradientStops.Add(new GradientStop(Black(f * 0.34), 1));
        }
        else
        {
            frostBrush.GradientStops.Add(new GradientStop(White(f * 0.60), 0));
            frostBrush.GradientStops.Add(new GradientStop(White(f * 0.24), 0.5));
            frostBrush.GradientStops.Add(new GradientStop(White(f * 0.42), 1));
        }
        Frost.Background = Frozen(frostBrush);

        // --- 3) specular sheen from the top-left
        double sheenPeak = (dark ? 0.24 : 0.55) * glow * sheenMul + 0.03;
        var sheen = new RadialGradientBrush
        {
            Center = new Point(0.18, 0.08),
            GradientOrigin = new Point(0.18, 0.08),
            RadiusX = 0.85,
            RadiusY = 0.7
        };
        sheen.GradientStops.Add(new GradientStop(White(sheenPeak), 0));
        sheen.GradientStops.Add(new GradientStop(White(sheenPeak * 0.25), 0.55));
        sheen.GradientStops.Add(new GradientStop(White(0), 1));
        Sheen.Background = Frozen(sheen);

        // --- 4) rim: bright specular edge top-left; light mode adds a faint slate hairline so the card edge stays visible
        var rim = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        if (dark)
        {
            rim.GradientStops.Add(new GradientStop(Rgba(235, 240, 255, 0.95 * glow), 0));
            rim.GradientStops.Add(new GradientStop(Rgba(225, 232, 250, 0.16 * glow), 0.32));
            rim.GradientStops.Add(new GradientStop(Rgba(225, 232, 250, 0.08 * glow), 0.62));
            rim.GradientStops.Add(new GradientStop(Rgba(225, 232, 250, 0.45 * glow), 1));
        }
        else
        {
            rim.GradientStops.Add(new GradientStop(White(1.0 * glow), 0));
            rim.GradientStops.Add(new GradientStop(White(0.35 * glow), 0.32));
            rim.GradientStops.Add(new GradientStop(Rgba(110, 125, 165, 0.16 * glow), 0.62));
            rim.GradientStops.Add(new GradientStop(Rgba(110, 125, 165, 0.38 * glow), 1));
        }
        Rim.BorderBrush = Frozen(rim);

        var rim2 = new LinearGradientBrush { StartPoint = new Point(1, 1), EndPoint = new Point(0, 0) };
        rim2.GradientStops.Add(new GradientStop(White((dark ? 0.22 : 0.55) * glow), 0));
        rim2.GradientStops.Add(new GradientStop(White(0.0), 0.5));
        rim2.GradientStops.Add(new GradientStop(White((dark ? 0.16 : 0.40) * glow), 1));
        RimInner.BorderBrush = Frozen(rim2);

        // --- 5) padlock colours: slate on light glass, white on dark glass - always high contrast, with a soft shadow
        Brush lockBrush = Frozen(new SolidColorBrush(dark ? Colors.White : Color.FromRgb(0x26, 0x30, 0x48)));
        Brush glyphBrush = Frozen(new SolidColorBrush(dark ? Color.FromRgb(0x1B, 0x1C, 0x2E) : Colors.White));
        Shackle.Stroke = lockBrush;
        Body.Fill = lockBrush;
        Glyph.Foreground = glyphBrush;
        IconBox.Effect = new DropShadowEffect
        {
            Color = dark ? Colors.Black : Color.FromRgb(0x1E, 0x28, 0x50),
            Opacity = dark ? 0.55 : 0.30,
            BlurRadius = 10,
            ShadowDepth = 2,
            Direction = 270
        };
    }

    // ------------------------------------------------------------------ geometry / placement / backdrop
    private void LayoutCard(bool capture)
    {
        var (work, scale) = NativeMonitor.FromCursor();

        double sizeDip = _cfg.CardSize;
        _pxW = _pxH = Math.Max(16, (int)Math.Round(sizeDip * scale));

        // rounded card = anti-aliased geometry clip (no DWM rounding involved)
        double rDip = Math.Min(sizeDip / 2, sizeDip * _cfg.CornerRadiusPct / 100.0);
        Glass.Clip = new RectangleGeometry(new Rect(0, 0, sizeDip, sizeDip), rDip, rDip);

        var cr = new CornerRadius(rDip);
        Tint.CornerRadius = Frost.CornerRadius = Sheen.CornerRadius = Rim.CornerRadius = cr;
        Rim.BorderThickness = new Thickness(Math.Max(1.25, sizeDip / 110.0));
        RimInner.CornerRadius = new CornerRadius(Math.Max(0, rDip - Rim.BorderThickness.Left));
        RimInner.Margin = new Thickness(Rim.BorderThickness.Left);
        RimInner.BorderThickness = new Thickness(1);

        double icon = Math.Min(_cfg.IconSize, sizeDip * 0.95);
        IconBox.Width = IconBox.Height = icon;

        // placement (physical px)
        int margin = (int)Math.Round(48 * scale);
        int offX = (int)Math.Round(_cfg.OffsetX * scale);
        int offY = (int)Math.Round(_cfg.OffsetY * scale);
        int wL = work.Left, wT = work.Top, wR = work.Right, wB = work.Bottom;
        int cx = wL + (wR - wL - _pxW) / 2;
        int cy = wT + (wB - wT - _pxH) / 2;

        int x, y;
        switch (_cfg.Position)
        {
            case "Bottom-Center": x = cx; y = wB - _pxH - margin; break;
            case "Top-Center":    x = cx; y = wT + margin; break;
            case "Top-Left":      x = wL + margin; y = wT + margin; break;
            case "Top-Right":     x = wR - _pxW - margin; y = wT + margin; break;
            case "Bottom-Left":   x = wL + margin; y = wB - _pxH - margin; break;
            case "Bottom-Right":  x = wR - _pxW - margin; y = wB - _pxH - margin; break;
            case "Custom":        x = wL + offX; y = wT + offY; offX = offY = 0; break;
            default:              x = cx; y = cy; break;
        }
        x += offX; y += offY;
        _x = x; _y = y;

        Width = Height = sizeDip;
        PositionWindow();
        if (!_opaque && (capture || IsVisible)) CaptureBackdrop(x, y, scale, grabNow: capture);   // never allocate while hidden
    }

    private int _x, _y;

    private void PositionWindow() =>
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, _x, _y, _pxW, _pxH, Native.SWP_NOACTIVATE);

    /// <summary>
    /// Points the capture at the screen area behind the card (plus a margin so the blur has no dark edges).
    /// With capture-exclusion available the area is refreshed ~30x/s while visible; otherwise one snapshot per show.
    /// </summary>
    private void CaptureBackdrop(int x, int y, double scale, bool grabNow)
    {
        try
        {
            int m = (int)Math.Round(BackdropMargin * scale);
            int vx = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN), vy = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
            int vw = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN), vh = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);

            int sx = Math.Max(x - m, vx), sy = Math.Max(y - m, vy);
            int ex = Math.Min(x + _pxW + m, vx + vw), ey = Math.Min(y + _pxH + m, vy + vh);
            int w = ex - sx, h = ey - sy;
            if (w <= 0 || h <= 0) { _cap.Release(); Backdrop.Source = null; return; }

            _cap.SetRegion(sx, sy, w, h);
            if (_cap.Bitmap == null) { Backdrop.Source = null; return; }

            if (!ReferenceEquals(Backdrop.Source, _cap.Bitmap)) Backdrop.Source = _cap.Bitmap;
            Backdrop.Width = w / scale;
            Backdrop.Height = h / scale;
            Canvas.SetLeft(Backdrop, (sx - x) / scale);
            Canvas.SetTop(Backdrop, (sy - y) / scale);

            if (grabNow) _cap.Grab();
        }
        catch { Backdrop.Source = null; }
    }

    private void StartLive()
    {
        if (!_opaque && _affinityOk && !_live.IsEnabled) _live.Start();
    }

    private void StopLive()
    {
        _live.Stop();
        _cap.Release();            // free the DIB + bitmap: nothing is held while hidden
        Backdrop.Source = null;
    }

    // ------------------------------------------------------------------ show / hide + animation
    public bool Pinned
    {
        get => _pinned;
        set
        {
            if (_pinned == value) return;
            _pinned = value;
            if (value) { _hold.Stop(); AnimateTo(1); }
            else if (_p > 0) { _hold.Stop(); _hold.Interval = TimeSpan.FromMilliseconds(250); _hold.Start(); }
        }
    }

    public void HideNow()
    {
        _hold.Stop();
        _pinned = false;
        StopRendering();
        _p = 0;
        StopLive();
        if (IsVisible) Hide();
    }

    /// <summary>Show the padlock for a key. glyph = "A", "1" or "S".</summary>
    public void Present(string glyph, bool on)
    {
        SetContent(glyph, on);
        _hold.Stop();
        AnimateTo(1);
        if (!_pinned)
        {
            _hold.Interval = TimeSpan.FromMilliseconds(_cfg.DisplayDurationMs + (_cfg.EnableAnimations ? _cfg.AnimationMs : 0));
            _hold.Start();
        }
    }

    public void SetContent(string glyph, bool on)
    {
        Glyph.Text = glyph;
        Shackle.Data = Geometry.Parse(on ? ClosedShackle : OpenShackle);
    }

    private void AnimateTo(double target)
    {
        if (target > 0)
        {
            if (_cfg.Theme == "Auto") BuildBrushes();   // pick up a Windows theme change
            bool wasVisible = IsVisible;
            LayoutCard(capture: !wasVisible || _affinityOk);
            Render(_p);
            if (!wasVisible)
            {
                Show(); // ShowActivated=False + WS_EX_NOACTIVATE: never takes focus
                PositionWindow(); // WPF may reposition on first Show()
            }
            StartLive();
        }

        _from = _p;
        _to = target;
        _durMs = _cfg.EnableAnimations ? _cfg.AnimationMs * Math.Abs(_to - _from) : 0;
        _sw.Restart();

        if (_durMs <= 0) { Finish(); return; }
        if (!_rendering) { CompositionTarget.Rendering += OnRendering; _rendering = true; }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        double t = Math.Min(1.0, _sw.Elapsed.TotalMilliseconds / _durMs);
        double eased = 1 - Math.Pow(1 - t, 3);
        _p = _from + (_to - _from) * eased;
        Render(_p);
        if (t >= 1.0) Finish();
    }

    private void Finish()
    {
        StopRendering();
        _p = _to;
        Render(_p);
        if (_p <= 0)
        {
            StopLive();
            if (IsVisible) Hide();
        }
    }

    private void StopRendering()
    {
        if (_rendering) { CompositionTarget.Rendering -= OnRendering; _rendering = false; }
    }

    private void Render(double p)
    {
        double s;
        if (!_cfg.EnableAnimations) s = 1.0;
        else if (_cfg.ScalePop) s = 0.78 + 0.22 * p;
        else s = 0.97 + 0.03 * p;

        // The window is per-pixel-alpha, so Window.Opacity fades the whole card, blur included.
        Opacity = _cfg.EnableAnimations ? p : (p > 0 ? 1 : 0);
        CardScale.ScaleX = CardScale.ScaleY = s;
    }

    protected override void OnClosed(EventArgs e)
    {
        StopRendering();
        StopLive();
        base.OnClosed(e);
    }
}
