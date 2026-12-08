using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace GlossUI;

public sealed class AppConfig
{
    // Size & placement
    public int CardSize { get; set; } = 150;            // px (DIPs)
    public int CornerRadiusPct { get; set; } = 15;      // 0..50  (% of card size; 50 = circle)
    public int IconSize { get; set; } = 100;            // px (DIPs)
    public string Position { get; set; } = "Top-Center";    // Center, Bottom-Center, Top-Center, Top-Left, Top-Right, Bottom-Left, Bottom-Right, Custom
    public int OffsetX { get; set; } = 0;
    public int OffsetY { get; set; } = 0;

    // Glass & appearance
    public string Theme { get; set; } = "Auto";        // Overlay glass theme: Light, Dark, Auto (follow Windows)
    public string UiTheme { get; set; } = "System";     // Settings window theme: Dark, Light, System
    public string Preset { get; set; } = "Clear Acrylic"; // Liquid Glass, Dark Frost, Clear Acrylic, Solid
    public int BackgroundOpacity { get; set; } = 20;    // 0..100  (tint layer)
    public int FrostIntensity { get; set; } = 25;       // 0..100  (blur radius + frost veil)
    public string TintColor { get; set; } = "#000000";
    public int EdgeGlow { get; set; } = 55;             // 0..100  (specular rim / border opacity)

    // Timing & animation
    public int DisplayDurationMs { get; set; } = 400;
    public int AnimationMs { get; set; } = 180;
    public bool EnableAnimations { get; set; } = true;
    public bool ScalePop { get; set; } = true;

    // Keys & startup
    public bool CapsLock { get; set; } = true;
    public bool NumLock { get; set; } = true;
    public bool ScrollLock { get; set; } = true;
    public bool RunAtStartup { get; set; } = false;


    /// <summary>True when the effective theme is dark (Auto follows the Windows app theme).</summary>
    public bool IsDark()
    {
        if (Theme == "Dark") return true;
        if (Theme != "Auto") return false;
        return SystemUsesDark();
    }

    public static bool SystemUsesDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    public static (string tint, int opacity, int frost, int glow) PresetDefaults(string preset, bool dark) => (preset, dark) switch
    {
        ("Dark Frost", false)    => ("#9AA6C8", 50, 35, 55),
        ("Dark Frost", true)     => ("#0B0C12", 70, 30, 55),
        ("Clear Acrylic", false) => ("#000000", 20, 25, 55),
        ("Clear Acrylic", true)  => ("#000000", 20, 25, 55),
        ("Solid", false)         => ("#EEF2FF", 100, 0, 50),
        ("Solid", true)          => ("#1E2130", 100, 0, 50),
        (_, true)                => ("#14161F", 55, 40, 70),   // Liquid Glass, dark
        _                        => ("#CFE0FF", 35, 45, 85),   // Liquid Glass, light
    };

    public AppConfig Clone() => (AppConfig)MemberwiseClone();

    // ---------------------------------------------------------------- persistence
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private static string PrimaryPath
    {
        get
        {
            var dir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
            return Path.Combine(dir, "config.json");
        }
    }

    private static string FallbackPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlossUI", "config.json");

    public static AppConfig Load()
    {
        foreach (var p in new[] { PrimaryPath, FallbackPath })
        {
            try
            {
                if (File.Exists(p))
                    return (JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(p), Json) ?? new AppConfig()).Sanitized();
            }
            catch { /* corrupt file -> try next / defaults */ }
        }
        return new AppConfig();
    }

    public void Save()
    {
        var text = JsonSerializer.Serialize(this, Json);
        try { File.WriteAllText(PrimaryPath, text); return; }
        catch { /* folder not writable (e.g. Program Files) */ }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FallbackPath)!);
            File.WriteAllText(FallbackPath, text);
        }
        catch { }
    }

    public AppConfig Sanitized()
    {
        if (Theme != "Light" && Theme != "Dark" && Theme != "Auto") Theme = "Auto";
        if (UiTheme != "Light" && UiTheme != "Dark" && UiTheme != "System") UiTheme = "System";
        CornerRadiusPct = Math.Clamp(CornerRadiusPct, 0, 50);
        CardSize = Math.Clamp(CardSize, 80, 480);
        IconSize = Math.Clamp(IconSize, 30, 400);
        BackgroundOpacity = Math.Clamp(BackgroundOpacity, 0, 100);
        FrostIntensity = Math.Clamp(FrostIntensity, 0, 100);
        EdgeGlow = Math.Clamp(EdgeGlow, 0, 100);
        DisplayDurationMs = Math.Clamp(DisplayDurationMs, 200, 10000);
        AnimationMs = Math.Clamp(AnimationMs, 0, 1000);
        OffsetX = Math.Clamp(OffsetX, -10000, 10000);
        OffsetY = Math.Clamp(OffsetY, -10000, 10000);
        return this;
    }
}
