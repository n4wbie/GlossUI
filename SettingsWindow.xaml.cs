using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlossUI;

public partial class SettingsWindow : Window
{
    private readonly AppConfig _cfg;
    private readonly OverlayWindow _overlay;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private bool _loading = true;
    private bool _lastDark;

    public SettingsWindow(AppConfig cfg, OverlayWindow overlay)
    {
        _cfg = cfg;
        _overlay = overlay;

        UiTheme.Apply(_cfg.UiTheme);   // before the window is built, so it never flashes the wrong palette
        InitializeComponent();

        // keep the settings window out of the overlay's way
        var wa = SystemParameters.WorkArea;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = wa.Left + 30;
        Top = wa.Top + 30;
        Height = Math.Min(Height, wa.Height - 60);

        WireNumericBoxes();
        picker.ColorChanged += _ => ApplyAndSave();   // live: tint follows the wheel while you drag

        LoadFromConfig();
        ApplyTitleBar();
        _lastDark = _cfg.IsDark();
        _loading = false;

        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); _cfg.Save(); };

        // live preview: keep the overlay on screen while tuning
        chkPin.IsChecked = true;
        OnPreviewChanged(this, new RoutedEventArgs());
        _overlay.Pinned = true;

        Closed += (_, _) =>
        {
            _saveTimer.Stop();
            _cfg.Save();
            _overlay.Pinned = false;
        };
    }

    // ------------------------------------------------------------------ helpers
    private static string Selected(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Content as string ?? "";
    private static string SelectedTag(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag as string ?? Selected(c);

    private static void Select(ComboBox c, string value)
    {
        foreach (var o in c.Items)
            if (o is ComboBoxItem i && ((string?)i.Content == value || (string?)i.Tag == value)) { c.SelectedItem = i; return; }
        c.SelectedIndex = 0;
    }

    private static Color ParseColor(string hex, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return fallback; }
    }

    private void UpdateOffsetRanges(bool custom)
    {
        if (custom)
        {
            sldX.Minimum = 0; sldX.Maximum = Math.Round(SystemParameters.PrimaryScreenWidth);
            sldY.Minimum = 0; sldY.Maximum = Math.Round(SystemParameters.PrimaryScreenHeight);
            lblX.Text = "X position"; lblY.Text = "Y position";
        }
        else
        {
            sldX.Minimum = -1000; sldX.Maximum = 1000;
            sldY.Minimum = -1000; sldY.Maximum = 1000;
            lblX.Text = "X offset"; lblY.Text = "Y offset";
        }
    }

    private void UpdateEnabledState()
    {
        bool solid = Selected(cmbPreset) == "Solid";
        sldOpacity.IsEnabled = !solid;
        sldFrost.IsEnabled = !solid;
    }

    // ------------------------------------------------------------------ config <-> UI
    private void LoadFromConfig()
    {
        sldCard.Value = _cfg.CardSize;
        sldIcon.Value = _cfg.IconSize;
        sldCorner.Value = _cfg.CornerRadiusPct;
        Select(cmbPos, _cfg.Position);
        UpdateOffsetRanges(_cfg.Position == "Custom");
        sldX.Value = _cfg.OffsetX;
        sldY.Value = _cfg.OffsetY;

        Select(cmbTheme, _cfg.Theme);
        Select(cmbPreset, _cfg.Preset);
        sldOpacity.Value = _cfg.BackgroundOpacity;
        sldFrost.Value = _cfg.FrostIntensity;
        sldGlow.Value = _cfg.EdgeGlow;
        picker.SetColor(ParseColor(_cfg.TintColor, Color.FromRgb(0xCF, 0xE0, 0xFF)), raise: false);

        sldDuration.Value = _cfg.DisplayDurationMs;
        sldAnim.Value = _cfg.AnimationMs;
        chkAnim.IsChecked = _cfg.EnableAnimations;
        chkPop.IsChecked = _cfg.ScalePop;

        chkCaps.IsChecked = _cfg.CapsLock;
        chkNum.IsChecked = _cfg.NumLock;
        chkScroll.IsChecked = _cfg.ScrollLock;
        tglStartup.IsChecked = _cfg.RunAtStartup;

        (_cfg.UiTheme switch { "Dark" => rbUiDark, "Light" => rbUiLight, _ => rbUiSystem }).IsChecked = true;
        UpdateEnabledState();
        SyncAllBoxes();
    }

    private void ApplyAndSave()
    {
        if (_loading) return;

        _cfg.CardSize = (int)Math.Round(sldCard.Value);
        _cfg.IconSize = (int)Math.Round(sldIcon.Value);
        _cfg.CornerRadiusPct = (int)Math.Round(sldCorner.Value);
        _cfg.Position = Selected(cmbPos);
        _cfg.OffsetX = (int)Math.Round(sldX.Value);
        _cfg.OffsetY = (int)Math.Round(sldY.Value);

        _cfg.Theme = SelectedTag(cmbTheme);
        _cfg.Preset = Selected(cmbPreset);
        _cfg.BackgroundOpacity = (int)Math.Round(sldOpacity.Value);
        _cfg.FrostIntensity = (int)Math.Round(sldFrost.Value);
        _cfg.EdgeGlow = (int)Math.Round(sldGlow.Value);
        _cfg.TintColor = ColorPicker.ToHex(picker.Color);

        _cfg.DisplayDurationMs = (int)Math.Round(sldDuration.Value);
        _cfg.AnimationMs = (int)Math.Round(sldAnim.Value);
        _cfg.EnableAnimations = chkAnim.IsChecked == true;
        _cfg.ScalePop = chkPop.IsChecked == true;

        _cfg.CapsLock = chkCaps.IsChecked == true;
        _cfg.NumLock = chkNum.IsChecked == true;
        _cfg.ScrollLock = chkScroll.IsChecked == true;

        bool startup = tglStartup.IsChecked == true;
        if (startup != _cfg.RunAtStartup) { _cfg.RunAtStartup = startup; StartupManager.Set(startup); }

        _overlay.ApplyConfig(_cfg);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void LoadPresetValues(string preset, bool dark)
    {
        var p = AppConfig.PresetDefaults(preset, dark);
        _loading = true;
        picker.SetColor(ParseColor(p.tint, Colors.White), raise: false);
        sldOpacity.Value = p.opacity;
        sldFrost.Value = p.frost;
        sldGlow.Value = p.glow;
        _loading = false;
        SyncAllBoxes();
    }

    // ------------------------------------------------------------------ slider <-> numeric box
    private (Slider sld, TextBox box)[] NumericPairs => new[]
    {
        (sldCard, numCard), (sldIcon, numIcon), (sldCorner, numCorner), (sldX, numX), (sldY, numY),
        (sldOpacity, numOpacity), (sldFrost, numFrost), (sldGlow, numGlow), (sldDuration, numDuration), (sldAnim, numAnim)
    };

    private void WireNumericBoxes()
    {
        foreach (var (sld, box) in NumericPairs)
        {
            Slider s = sld; TextBox b = box;
            s.ValueChanged += (_, _) => SyncBox(s, b);                       // slider -> box (live while dragging)
            b.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(c => char.IsDigit(c) || c == '-');
            b.LostFocus += (_, _) => CommitBox(s, b);                         // box -> slider on focus loss
            b.GotKeyboardFocus += (_, _) => b.SelectAll();
            b.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter || e.Key == Key.Return) { CommitBox(s, b); Keyboard.ClearFocus(); e.Handled = true; }
                else if (e.Key == Key.Escape) { b.Text = ((int)Math.Round(s.Value)).ToString(); Keyboard.ClearFocus(); e.Handled = true; }
            };
        }
    }

    private static void SyncBox(Slider s, TextBox b)
    {
        if (!b.IsKeyboardFocused) b.Text = ((int)Math.Round(s.Value)).ToString();
    }

    private void SyncAllBoxes()
    {
        foreach (var (sld, box) in NumericPairs) SyncBox(sld, box);
    }

    /// <summary>Parses the typed number, clamps it to the slider's range and pushes it to the slider (which applies + saves).</summary>
    private static void CommitBox(Slider s, TextBox b)
    {
        if (int.TryParse(b.Text.Trim(), out int v))
            s.Value = Math.Clamp((double)v, s.Minimum, s.Maximum);   // slider ValueChanged -> ApplyAndSave
        b.Text = ((int)Math.Round(s.Value)).ToString();               // always show the clamped / valid value
    }

    // ------------------------------------------------------------------ Settings UI theme + Ko-fi
    private void ApplyTitleBar()
    {
        try
        {
            var h = new WindowInteropHelper(this).EnsureHandle();
            Native.Dwm(h, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, UiTheme.IsDark(_cfg.UiTheme) ? 1 : 0);
        }
        catch { }
    }

    private void OnUiTheme(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb) return;
        _cfg.UiTheme = (string)rb.Tag;
        UiTheme.Apply(_cfg.UiTheme);
        ApplyTitleBar();
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void OnPin(object sender, RoutedEventArgs e) => Topmost = tglPin.IsChecked == true;

    /// <summary>Restores every setting to its default, refreshes all controls and the live overlay.</summary>
    private void OnResetDefaults(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Restore all settings to their defaults?", "Gloss UI",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        var defaults = new AppConfig();
        foreach (var p in typeof(AppConfig).GetProperties())
            if (p.CanRead && p.CanWrite) p.SetValue(_cfg, p.GetValue(defaults));

        _loading = true;
        LoadFromConfig();
        _loading = false;

        UiTheme.Apply(_cfg.UiTheme);
        ApplyTitleBar();
        _lastDark = _cfg.IsDark();
        StartupManager.Set(_cfg.RunAtStartup);

        _overlay.ApplyConfig(_cfg);
        _saveTimer.Stop();
        _cfg.Save();
    }

    private void OnKofi(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://ko-fi.com/n4wbie") { UseShellExecute = true }); }
        catch { }
    }

    // ------------------------------------------------------------------ events
    // One handler for slider / checkbox / toggle changes (all event args derive from RoutedEventArgs).
    private void OnSetting(object sender, RoutedEventArgs e) => ApplyAndSave();

    private void OnPositionChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool custom = Selected(cmbPos) == "Custom";
        bool wasCustom = lblX.Text == "X position";
        _loading = true;
        UpdateOffsetRanges(custom);
        if (custom && !wasCustom)
        {
            sldX.Value = Math.Max(0, (SystemParameters.PrimaryScreenWidth - sldCard.Value) / 2);
            sldY.Value = Math.Max(0, (SystemParameters.PrimaryScreenHeight - sldCard.Value) / 2);
        }
        else if (!custom && wasCustom)
        {
            sldX.Value = 0; sldY.Value = 0;
        }
        _loading = false;
        SyncAllBoxes();
        ApplyAndSave();
    }

    private void OnPresetChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _cfg.Theme = SelectedTag(cmbTheme);
        LoadPresetValues(Selected(cmbPreset), _cfg.IsDark());
        UpdateEnabledState();
        ApplyAndSave();
    }

    /// <summary>Switching Light/Dark swaps in that theme's preset look - unless you've customised the colours.</summary>
    private void OnThemeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        string preset = Selected(cmbPreset);
        var old = AppConfig.PresetDefaults(preset, _lastDark);

        bool untouched =
            string.Equals(ColorPicker.ToHex(picker.Color), old.tint, StringComparison.OrdinalIgnoreCase) &&
            (int)Math.Round(sldOpacity.Value) == old.opacity && (int)Math.Round(sldFrost.Value) == old.frost && (int)Math.Round(sldGlow.Value) == old.glow;

        _cfg.Theme = SelectedTag(cmbTheme);
        bool dark = _cfg.IsDark();
        if (untouched) LoadPresetValues(preset, dark);
        _lastDark = dark;
        ApplyAndSave();
    }

    private string PreviewGlyph() => cmbPreviewKey.SelectedIndex switch { 1 => "1", 2 => "S", _ => "A" };

    private void OnPreviewChanged(object sender, RoutedEventArgs e)
    {
        if (cmbPreviewKey == null || tglPreviewOn == null) return;
        bool on = tglPreviewOn.IsChecked == true;
        txtPreviewState.Text = on ? "ON" : "OFF";
        _overlay.SetContent(PreviewGlyph(), on);
    }

    private void OnPinChanged(object sender, RoutedEventArgs e)
    {
        _overlay.SetContent(PreviewGlyph(), tglPreviewOn.IsChecked == true);
        _overlay.Pinned = chkPin.IsChecked == true;
    }

    /// <summary>Plays the overlay exactly as it will appear when you press a lock key (pin is switched off).</summary>
    private void OnTest(object sender, RoutedEventArgs e)
    {
        chkPin.IsChecked = false;
        _overlay.HideNow();
        _overlay.Present(PreviewGlyph(), tglPreviewOn.IsChecked == true);
    }
}
