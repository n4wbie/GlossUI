using System.Windows;
using System.Windows.Media;

namespace GlossUI;

/// <summary>Swaps the Settings-window palette (Dark / Light / System) by replacing the brush resources.</summary>
internal static class UiTheme
{
    private static readonly Dictionary<string, string> Light = new()
    {
        ["Bg"] = "#F2F3F8", ["Card"] = "#FFFFFF", ["CardBorder"] = "#E4E6F0", ["Text"] = "#2B2E40", ["Muted"] = "#6B6F85",
        ["Field"] = "#FFFFFF", ["FieldBorder"] = "#C9CCDC", ["Hover"] = "#EEF0FA", ["TrackOff"] = "#C6C9D8", ["Accent"] = "#5B6CFF"
    };

    private static readonly Dictionary<string, string> Dark = new()
    {
        ["Bg"] = "#14151C", ["Card"] = "#1E2029", ["CardBorder"] = "#2E3140", ["Text"] = "#E8EAF4", ["Muted"] = "#9A9FB5",
        ["Field"] = "#262936", ["FieldBorder"] = "#3A3E52", ["Hover"] = "#2E3245", ["TrackOff"] = "#3C4054", ["Accent"] = "#7B8AFF"
    };

    public static bool IsDark(string mode) => mode == "Dark" || (mode != "Light" && AppConfig.SystemUsesDark());

    public static void Apply(string mode)
    {
        var palette = IsDark(mode) ? Dark : Light;
        var res = Application.Current.Resources;
        foreach (var kv in palette)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(kv.Value));
            b.Freeze();
            res[kv.Key] = b;
        }
    }
}
