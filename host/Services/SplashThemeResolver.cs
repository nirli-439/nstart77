using Microsoft.Win32;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace RaycastPersonal.Services;

/// <summary>Colours + options for the native (WPF) startup splash.</summary>
public sealed record SplashAppearance(
    bool Enabled,
    bool Minimal,
    bool IsLight,
    Color Background,
    Color Foreground,
    Color Accent);

/// <summary>
/// Resolves the splash look from persisted settings without touching WebView2, so the native
/// splash matches the user's theme (dark/light, accent) from the very first frame.
/// Bundled theme colours mirror frontend/src/lib/themes.ts + extraThemes.ts.
/// </summary>
public static class SplashThemeResolver
{
    private static readonly Dictionary<string, (bool Light, string Bg, string Fg, string Accent)> Bundled = new(StringComparer.OrdinalIgnoreCase)
    {
        ["raycast-dark"] = (false, "#222124", "#FFFFFF", "#FF6363"),
        ["raycast-light"] = (true, "#F8F8FA", "#111113", "#138AF2"),
        ["obsidian-blue"] = (false, "#141821", "#EEF2FF", "#4FA3F8"),
        ["midnight-rose"] = (false, "#1E161D", "#FDF2F8", "#F472B6"),
        ["nord-frost"] = (false, "#242933", "#ECEFF4", "#88C0D0"),
        ["catppuccin-mocha"] = (false, "#1E1E2E", "#CDD6F4", "#CBA6F7"),
        ["dracula"] = (false, "#282A36", "#F8F8F2", "#BD93F9"),
        ["nord-snow"] = (true, "#ECEFF4", "#2E3440", "#5E81AC"),
        ["solarized-dark"] = (false, "#002B36", "#EEE8D5", "#B58900"),
        ["solarized-light"] = (true, "#FDF6E3", "#073642", "#268BD2"),
        ["catppuccin-latte"] = (true, "#EFF1F5", "#4C4F69", "#8839EF"),
        ["tokyo-night"] = (false, "#1A1B26", "#C0CAF5", "#7AA2F7"),
        ["gruvbox-dark"] = (false, "#282828", "#EBDBB2", "#FE8019"),
        ["rose-pine"] = (false, "#191724", "#E0DEF4", "#EBBCBA"),
        ["github-light"] = (true, "#FFFFFF", "#1F2328", "#0969DA"),
        ["high-contrast-dark"] = (false, "#000000", "#FFFFFF", "#FFD400"),
        ["high-contrast-light"] = (true, "#FFFFFF", "#000000", "#0037DA"),
    };

    public static SplashAppearance Default { get; } =
        new(true, false, false, Parse("#1C1C1F"), Colors.White, Parse("#FF6363"));

    public static SplashAppearance Resolve(DatabaseService? db)
    {
        if (db == null) return Default;
        try
        {
            bool enabled = (db.GetSetting("splashEnabled") ?? "true") != "false";
            bool minimal = (db.GetSetting("splashStyle") ?? "animated") == "minimal";

            string themeId;
            if ((db.GetSetting("followSystemAppearance") ?? "false") == "true")
                themeId = IsWindowsLight()
                    ? (NonEmpty(db.GetSetting("lightThemeId")) ?? "raycast-light")
                    : (NonEmpty(db.GetSetting("darkThemeId")) ?? "raycast-dark");
            else
                themeId = NonEmpty(db.GetSetting("themeId")) ?? "raycast-dark";

            bool light; string bg, fg, accent;
            if (Bundled.TryGetValue(themeId, out var b))
            {
                (light, bg, fg, accent) = b;
            }
            else
            {
                var custom = db.GetCustomThemes().FirstOrDefault(t => string.Equals(t.Id, themeId, StringComparison.OrdinalIgnoreCase));
                if (custom != null)
                {
                    light = custom.Appearance == "light";
                    bg = custom.Background; fg = custom.Foreground; accent = custom.Accent;
                }
                else
                {
                    (light, bg, fg, accent) = Bundled["raycast-dark"];
                }
            }

            var accentOverride = db.GetSetting("accentOverride");
            if (!string.IsNullOrWhiteSpace(accentOverride)) accent = accentOverride;

            return new SplashAppearance(enabled, minimal, light, Parse(bg, Default.Background), Parse(fg, light ? Colors.Black : Colors.White), Parse(accent, Default.Accent));
        }
        catch
        {
            return Default;
        }
    }

    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static bool IsWindowsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int i && i == 1;
        }
        catch { return false; }
    }

    private static Color Parse(string hex) => Parse(hex, Colors.Black);

    private static Color Parse(string? hex, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) && ColorConverter.ConvertFromString(hex.Trim()) is Color c)
                return Color.FromRgb(c.R, c.G, c.B);
        }
        catch { }
        return fallback;
    }
}
