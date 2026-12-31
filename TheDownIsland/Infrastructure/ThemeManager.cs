using System.Windows;
using System.Windows.Media;
using TheDownIsland.Models;

namespace TheDownIsland.Infrastructure;

public sealed record AccentInfo(string Key, string Name, string Color1, string Color2);

public sealed record IslandPalette(
    bool IsDark,
    Color Background,
    Color Foreground,
    Color Muted,
    Color Panel,
    Color Panel2,
    Color Border,
    Color Accent,
    Color Accent2,
    Color Danger,
    Color Shadow,
    double DecorOpacity,
    double ShadowOpacity);

public static class ThemeManager
{
    public static readonly AccentInfo[] Accents =
    [
        new("Cyan", "Ледяной циан", "#34E7D2", "#46A7FF"),
        new("Violet", "Ультрафиолет", "#9A86FF", "#E07BFF"),
        new("Amber", "Тёплый янтарь", "#FFB454", "#FF785A"),
        new("Emerald", "Изумруд", "#45E08C", "#2AC7BE"),
        new("Rose", "Розовый кварц", "#FF6F9F", "#FF9B75"),
        new("Sky", "Небесный", "#55B9FF", "#7D8CFF"),
    ];

    public static AccentInfo GetAccent(string key) =>
        Accents.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase)) ?? Accents[0];

    public static bool EffectiveDark(string themeMode)
    {
        if (string.Equals(themeMode, "Light", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(themeMode, "Dark", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var v = key?.GetValue("AppsUseLightTheme");
            return v is not int i || i == 0;
        }
        catch { return true; }
    }

    public static Color Hex(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return Colors.White; }
    }

    public static Color WithAlpha(Color c, double alpha) =>
        Color.FromArgb((byte)Math.Clamp(Math.Round(alpha * 255), 0, 255), c.R, c.G, c.B);

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        255,
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));

    private static SolidColorBrush B(string hex) => new(Hex(hex));
    private static SolidColorBrush B(Color c) => new(c);

    /// <summary>Применяет палитру к ресурсам приложения. Все элементы интерфейса используют DynamicResource.</summary>
    public static void ApplyAppTheme(AppSettings s)
    {
        var app = System.Windows.Application.Current;
        if (app is null) return;
        bool dark = EffectiveDark(s.ThemeMode);
        var acc = GetAccent(s.Accent);
        var r = app.Resources;

        void Set(string key, Color c, bool freeze = true)
        {
            var brush = new SolidColorBrush(c);
            if (freeze) brush.Freeze();
            r[key] = brush;
        }

        if (dark)
        {
            Set("WindowBg", Hex("#191D26"));
            Set("WindowFg", Hex("#E8EDF2"));
            Set("MutedFg", Hex("#8897A8"));
            Set("SubtleFg", Hex("#637181"));
            Set("PanelBg", Hex("#1F2530"));
            Set("PanelBg2", Hex("#262D3A"));
            Set("PanelBorder", Hex("#2F3848"));
            Set("InputBg", Hex("#1A1F28"));
            Set("HoverBg", Hex("#2A3443"));
            Set("SelectedBg", Hex("#152B2D"));
            Set("NavBg", Hex("#161B24"));
            Set("TitleBg", Hex("#191D26"));
            Set("PlayerBg", Hex("#1A1F2A"));
            Set("BadgeBg", Hex("#252F3D"));
            Set("ControlBg", Hex("#232D3B"));
            Set("ControlHover", Hex("#2D3A4D"));
            Set("Divider", Hex("#283445"));
            Set("OverlayBg", Hex("#E6080C11"));
            Set("ShadowColor", Hex("#000000"));
            Set("Danger", Hex("#FF6374"));
            Set("Success", Hex("#42D392"));
            Set("Warning", Hex("#FFB454"));
            Set("TrackBg", Hex("#2F3C4D"));
            r["IsDarkTheme"] = true;
        }
        else
        {
            Set("WindowBg", Hex("#EDF2F7"));
            Set("WindowFg", Hex("#111A23"));
            Set("MutedFg", Hex("#5C6B7B"));
            Set("SubtleFg", Hex("#8B99A8"));
            Set("PanelBg", Hex("#FFFFFF"));
            Set("PanelBg2", Hex("#F4F8FB"));
            Set("PanelBorder", Hex("#DCE5EE"));
            Set("InputBg", Hex("#F6F9FC"));
            Set("HoverBg", Hex("#E8F0F6"));
            Set("SelectedBg", Hex("#E2F6F3"));
            Set("NavBg", Hex("#E6EDF4"));
            Set("TitleBg", Hex("#EDF2F7"));
            Set("PlayerBg", Hex("#FFFFFF"));
            Set("BadgeBg", Hex("#E4EDF5"));
            Set("ControlBg", Hex("#E9F0F6"));
            Set("ControlHover", Hex("#DCE8F1"));
            Set("Divider", Hex("#E1E9F0"));
            Set("OverlayBg", Hex("#F2F4F8FC"));
            Set("ShadowColor", Hex("#3A4B5E"));
            Set("Danger", Hex("#E14459"));
            Set("Success", Hex("#18A86B"));
            Set("Warning", Hex("#D98A16"));
            Set("TrackBg", Hex("#D5E0EA"));
            r["IsDarkTheme"] = false;
        }

        var c1 = Hex(acc.Color1);
        var c2 = Hex(acc.Color2);
        Set("Accent", c1);
        Set("Accent2", c2);
        Set("AccentFg", dark ? Hex("#041817") : Hex("#06201D"));
        Set("AccentSoft", WithAlpha(c1, dark ? 0.16 : 0.15));
        Set("AccentBorder", WithAlpha(c1, dark ? 0.45 : 0.55));
        var grad = new LinearGradientBrush(c1, c2, new Point(0, 0), new Point(1, 1));
        grad.Freeze();
        r["AccentGradient"] = grad;
        var gradH = new LinearGradientBrush(c1, c2, new Point(0, 0), new Point(1, 0));
        gradH.Freeze();
        r["AccentGradientHorizontal"] = gradH;
    }

    public static IslandPalette BuildIslandPalette(AppSettings s)
    {
        bool dark = EffectiveDark(s.ThemeMode);
        var acc = GetAccent(s.Accent);
        Color accent = Hex(acc.Color1), accent2 = Hex(acc.Color2);
        double alpha = Math.Clamp(s.Opacity / 100.0, 0.55, 1.0);
        Color bg, fg, muted, panel, panel2, border;

        switch (s.Material)
        {
            case "Glass":
                bg = dark ? Hex("#1A2636") : Hex("#F8FBFF");
                panel = dark ? Hex("#263649") : Hex("#E8F0F7");
                break;
            case "Frost":
                bg = dark ? Hex("#253544") : Hex("#E7F0F6");
                panel = dark ? Hex("#31465A") : Hex("#D8E6F0");
                break;
            case "Ceramic":
                bg = dark ? Hex("#252C3A") : Hex("#F7F7F1");
                panel = dark ? Hex("#333D4E") : Hex("#EAEAE1");
                break;
            default: // Graphite
                bg = dark ? Hex("#161C26") : Hex("#FFFFFF");
                panel = dark ? Hex("#222A38") : Hex("#ECF2F7");
                break;
        }
        fg = dark ? Hex("#F3F7FA") : Hex("#111A23");
        muted = dark ? Hex("#93A2B2") : Hex("#627181");
        panel2 = dark ? Mix(panel, Colors.White, 0.07) : Mix(panel, Colors.Black, 0.06);
        border = dark ? WithAlpha(Mix(bg, Colors.White, 0.28), 0.30) : WithAlpha(Hex("#7E94A8"), 0.35);
        if (s.Outline) border = WithAlpha(accent, 0.70);

        Color bgFinal = WithAlpha(bg, alpha);
        Color panelFinal = WithAlpha(panel, Math.Clamp(alpha + 0.05, 0, 1));
        // Для почти прозрачного стекла фон панелей всё равно остаётся читаемым.
        double decor = Math.Clamp(s.BackgroundIntensity / 100.0, 0, 1);
        return new IslandPalette(
            dark, bgFinal, fg, muted, panelFinal, WithAlpha(panel2, Math.Clamp(alpha + 0.02, 0, 1)),
            border, accent, accent2, Hex("#FF6374"), dark ? Hex("#000000") : Hex("#26384A"),
            decor, dark ? 0.55 : 0.28);
    }
}
