using System.Windows;
using System.Windows.Threading;

namespace GlossUI;

public partial class App : Application
{
    private Mutex? _mutex;
    private KeyboardHook? _hook;
    private TrayIcon? _tray;
    private OverlayWindow? _overlay;
    private SettingsWindow? _settings;
    private AppConfig _cfg = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, @"Local\GlossUI.SingleInstance", out bool created);
        if (!created) { Shutdown(); return; }

        _cfg = AppConfig.Load();
        _cfg.RunAtStartup = StartupManager.IsEnabled();

        _overlay = new OverlayWindow();
        _overlay.ApplyConfig(_cfg);

        _hook = new KeyboardHook();
        if (!_hook.Installed)
            MessageBox.Show("Could not install the keyboard hook.", "GlossUI", MessageBoxButton.OK, MessageBoxImage.Warning);
        _hook.LockKeyPressed += OnLockKey;

        _tray = new TrayIcon(OpenSettings, ExitApp);

        // Manual launch (double-click) opens Settings; the Windows startup entry passes --startup / --minimized
        // so it still starts silently in the tray.
        bool silent = e.Args.Any(a => a.Equals("--startup", StringComparison.OrdinalIgnoreCase) ||
                                      a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (!silent) OpenSettings();
    }

    private void OnLockKey(int vk)
    {
        bool enabled = vk switch
        {
            Native.VK_CAPITAL => _cfg.CapsLock,
            Native.VK_NUMLOCK => _cfg.NumLock,
            Native.VK_SCROLL  => _cfg.ScrollLock,
            _ => false
        };
        if (!enabled) return;

        // The toggle state changes *after* the low-level hook returns, so read it a moment later.
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            bool on = (Native.GetKeyState(vk) & 1) != 0;
            string glyph = vk == Native.VK_CAPITAL ? "A" : vk == Native.VK_NUMLOCK ? "1" : "S";
            _overlay?.Present(glyph, on);
        };
        t.Start();
    }

    private void OpenSettings()
    {
        if (_overlay == null) return;
        if (_settings != null) { _settings.Activate(); return; }
        _settings = new SettingsWindow(_cfg, _overlay);
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
        _settings.Activate();
    }

    private void ExitApp()
    {
        _tray?.Dispose();
        _hook?.Dispose();
        _settings?.Close();
        _overlay?.HideNow();
        _overlay?.Close();
        try { _mutex?.ReleaseMutex(); } catch { }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _hook?.Dispose();
        base.OnExit(e);
    }
}
