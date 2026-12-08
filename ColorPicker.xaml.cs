using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GlossUI;

/// <summary>Built-in colour picker: SV square + hue bar + HEX + R/G/B sliders and boxes + quick swatches.</summary>
public partial class ColorPicker : UserControl
{
    private const double SvW = 220, SvH = 150, HueH = 150;

    // pastel / glass presets (light first, then deeper tones)
    private static readonly string[] SwatchHex =
    {
        "#CFE0FF", "#E3D8FF", "#FFD8E8", "#FFE8C8", "#D5F5E3", "#D0F0FF", "#FFFFFF", "#C9CFDE",
        "#8B9BFF", "#B58CFF", "#FF8FB8", "#6CC8FF", "#4B5470", "#1E2130", "#12131C", "#000000"
    };

    private double _h, _s = 0.2, _v = 1.0;
    private bool _updating;

    public event Action<Color>? ColorChanged;

    public ColorPicker()
    {
        InitializeComponent();

        foreach (var hex in SwatchHex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new Button
            {
                Style = (Style)Resources["PickSwatch"],
                Background = new SolidColorBrush(c),
                ToolTip = hex,
                Tag = c
            };
            b.Click += (s, _) => SetColor((Color)((Button)s).Tag, raise: true);
            swatchPanel.Children.Add(b);
        }

        SetColor(Color.FromRgb(0xCF, 0xE0, 0xFF), raise: false);
    }

    public Color Color => HsvToRgb(_h, _s, _v);

    /// <summary>Sets the colour; updates every part of the control.</summary>
    public void SetColor(Color c, bool raise)
    {
        RgbToHsv(c, out double h, out double s, out double v);
        if (s > 0.0005 && v > 0.0005) _h = h;   // keep the old hue for greys / black
        _s = s; _v = v;
        Refresh();
        if (raise) ColorChanged?.Invoke(Color);
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    // ------------------------------------------------------------------ UI sync
    private void Refresh()
    {
        _updating = true;
        var c = Color;

        svHue.Fill = new SolidColorBrush(HsvToRgb(_h, 1, 1));
        Canvas.SetLeft(svThumb, _s * SvW - 7);
        Canvas.SetTop(svThumb, (1 - _v) * SvH - 7);
        Canvas.SetTop(hueThumb, _h / 360.0 * HueH - 3.5);
        preview.Background = new SolidColorBrush(c);

        if (!txtHex.IsKeyboardFocused) txtHex.Text = ToHex(c);
        sldR.Value = c.R; sldG.Value = c.G; sldB.Value = c.B;
        if (!txtR.IsKeyboardFocused) txtR.Text = c.R.ToString();
        if (!txtG.IsKeyboardFocused) txtG.Text = c.G.ToString();
        if (!txtB.IsKeyboardFocused) txtB.Text = c.B.ToString();

        _updating = false;
    }

    // ------------------------------------------------------------------ square + hue bar
    private void OnSvDown(object s, MouseButtonEventArgs e) { svArea.CaptureMouse(); PickSv(e.GetPosition(svArea)); }
    private void OnSvMove(object s, MouseEventArgs e) { if (svArea.IsMouseCaptured) PickSv(e.GetPosition(svArea)); }
    private void OnSvUp(object s, MouseButtonEventArgs e) => svArea.ReleaseMouseCapture();

    private void PickSv(Point p)
    {
        _s = Math.Clamp(p.X / SvW, 0, 1);
        _v = 1 - Math.Clamp(p.Y / SvH, 0, 1);
        Refresh();
        ColorChanged?.Invoke(Color);
    }

    private void OnHueDown(object s, MouseButtonEventArgs e) { hueArea.CaptureMouse(); PickHue(e.GetPosition(hueArea)); }
    private void OnHueMove(object s, MouseEventArgs e) { if (hueArea.IsMouseCaptured) PickHue(e.GetPosition(hueArea)); }
    private void OnHueUp(object s, MouseButtonEventArgs e) => hueArea.ReleaseMouseCapture();

    private void PickHue(Point p)
    {
        _h = Math.Clamp(p.Y / HueH, 0, 1) * 359.999;
        Refresh();
        ColorChanged?.Invoke(Color);
    }

    // ------------------------------------------------------------------ hex / rgb inputs
    private void OnHexChanged(object s, RoutedEventArgs e)
    {
        if (_updating) return;
        var t = txtHex.Text.Trim();
        if (!t.StartsWith('#')) t = "#" + t;
        if (t.Length != 7) return;
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(t);
            SetColor(Color.FromRgb(c.R, c.G, c.B), raise: true);
        }
        catch { }
    }

    private void OnRgbSlider(object s, RoutedEventArgs e)
    {
        if (_updating) return;
        SetColor(Color.FromRgb((byte)sldR.Value, (byte)sldG.Value, (byte)sldB.Value), raise: true);
    }

    private void OnRgbText(object s, RoutedEventArgs e)
    {
        if (_updating) return;
        if (!int.TryParse(txtR.Text, out int r) || !int.TryParse(txtG.Text, out int g) || !int.TryParse(txtB.Text, out int b)) return;
        SetColor(Color.FromRgb((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255)), raise: true);
    }

    // ------------------------------------------------------------------ colour maths
    private static Color HsvToRgb(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        double c = v * s, x = c * (1 - Math.Abs((h / 60.0) % 2 - 1)), m = v - c;
        double r, g, b;
        if (h < 60) (r, g, b) = (c, x, 0);
        else if (h < 120) (r, g, b) = (x, c, 0);
        else if (h < 180) (r, g, b) = (0, c, x);
        else if (h < 240) (r, g, b) = (0, x, c);
        else if (h < 300) (r, g, b) = (x, 0, c);
        else (r, g, b) = (c, 0, x);
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    private static void RgbToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        v = max;
        s = max <= 0 ? 0 : d / max;
        if (d <= 0) h = 0;
        else if (max == r) h = 60 * (((g - b) / d) % 6);
        else if (max == g) h = 60 * (((b - r) / d) + 2);
        else h = 60 * (((r - g) / d) + 4);
        if (h < 0) h += 360;
    }
}
