using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using TheDownIsland.Infrastructure;
using TheDownIsland.Services;
using TheDownIsland.Windows;

namespace TheDownIsland.Views;

public partial class AppearancePage : UserControl, IRefreshablePage
{
    private readonly MainController _c;
    private bool _loading = true;
    private readonly Dictionary<string, RadioButton> _accents = new();
    private readonly Dictionary<string, RadioButton> _materials = new();

    public AppearancePage(MainController controller)
    {
        _c = controller;
        InitializeComponent();
        BuildAccentChoices();
        BuildMaterialChoices();
        Loaded += (_, _) => { _loading = false; RefreshPage(); };
    }

    private void BuildAccentChoices()
    {
        AccentPanel.Children.Clear();
        _accents.Clear();
        foreach (var a in ThemeManager.Accents)
        {
            var c1 = ThemeManager.Hex(a.Color1);
            var c2 = ThemeManager.Hex(a.Color2);
            var dot = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 7, 0),
                Background = new LinearGradientBrush(c1, c2, 45)
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(dot);
            sp.Children.Add(new TextBlock { Text = a.Name, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
            var rb = new RadioButton
            {
                Style = (Style)FindResource("ChoiceChip"), GroupName = "Accent", Tag = a.Key, Content = sp,
                Margin = new Thickness(0, 0, 7, 7), Padding = new Thickness(11, 8, 11, 8)
            };
            rb.Checked += Accent_Checked;
            _accents[a.Key] = rb;
            AccentPanel.Children.Add(rb);
        }
    }

    private void BuildMaterialChoices()
    {
        MaterialPanel.Children.Clear();
        _materials.Clear();
        foreach (var m in new[] { ("Graphite", "Графит"), ("Glass", "Стекло"), ("Frost", "Мороз"), ("Ceramic", "Керамика") })
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("ChoiceChip"), GroupName = "Material", Tag = m.Item1, Content = m.Item2,
                Margin = new Thickness(0, 0, 7, 7), Padding = new Thickness(15, 9, 15, 9)
            };
            rb.Checked += Material_Checked;
            _materials[m.Item1] = rb;
            MaterialPanel.Children.Add(rb);
        }
    }

    public void RefreshPage()
    {
        var s = _c.Settings.Current;
        _loading = true;
        try
        {
            ThemeDark.IsChecked = s.ThemeMode == "Dark";
            ThemeLight.IsChecked = s.ThemeMode == "Light";
            ThemeSystem.IsChecked = s.ThemeMode == "System";
            foreach (var (k, rb) in _accents) rb.IsChecked = k == s.Accent;
            foreach (var (k, rb) in _materials) rb.IsChecked = k == s.Material;
            BgNone.IsChecked = s.BackgroundEffect == "None";
            BgAurora.IsChecked = s.BackgroundEffect == "Aurora";
            BgRain.IsChecked = s.BackgroundEffect == "Rain";
            BgWaves.IsChecked = s.BackgroundEffect == "Waves";
            OutlineSwitch.IsChecked = s.Outline;
            MotionSwitch.IsChecked = s.ReduceMotion;
            StartupSwitch.IsChecked = s.StartupAnimation;

            IntensitySlider.Value = s.BackgroundIntensity;
            IntensityValue.Text = $"{s.BackgroundIntensity:0}%";
            OpacitySlider.Value = s.Opacity;
            OpacityValue.Text = $"{s.Opacity:0}%";
            ScaleSlider.Value = s.Scale;
            ScaleValue.Text = $"{s.Scale:0}%";
            RadiusSlider.Value = s.CornerRadius;
            RadiusValue.Text = $"{s.CornerRadius:0} px";

            ThemeHint.Text = s.ThemeMode switch
            {
                "Light" => "Светлая тема: светлые панели, тёмный текст и мягкие тени.",
                "System" => "Тема следует параметру Windows «Режим по умолчанию» для приложений.",
                _ => "Тёмная тема использует глубокий графитовый фон и мягкие контрасты."
            };
            UpdatePreview();
        }
        finally { _loading = false; }
    }

    private void UpdatePreview()
    {
        var s = _c.Settings.Current;
        var pal = ThemeManager.BuildIslandPalette(s);
        var dark = pal.IsDark;
        var top = System.Windows.Media.Color.FromArgb(255,
            (byte)Math.Clamp(pal.Background.R + (dark ? 10 : 2), 0, 255),
            (byte)Math.Clamp(pal.Background.G + (dark ? 14 : 4), 0, 255),
            (byte)Math.Clamp(pal.Background.B + (dark ? 20 : 8), 0, 255));
        var bot = System.Windows.Media.Color.FromArgb(255,
            (byte)Math.Clamp(pal.Panel.R - (dark ? 4 : 0), 0, 255),
            (byte)Math.Clamp(pal.Panel.G - (dark ? 4 : 0), 0, 255),
            (byte)Math.Clamp(pal.Panel.B - (dark ? 2 : 0), 0, 255));
        PreviewSurface.Background = new LinearGradientBrush(top, bot, new Point(0, 0), new Point(1, 1));
        PreviewSurface.BorderBrush = new SolidColorBrush(pal.Border);
        PreviewSurface.CornerRadius = new CornerRadius(Math.Min(30, s.CornerRadius + 4));
        PreviewSurface.LayoutTransform = new ScaleTransform(Math.Clamp(s.Scale / 100.0, 0.86, 1.1), Math.Clamp(s.Scale / 100.0, 0.86, 1.1));

        var fg = new SolidColorBrush(pal.Foreground);
        var muted = new SolidColorBrush(pal.Muted);
        PreviewBrand.Foreground = fg;
        PreviewSubBrand.Foreground = muted;
        PreviewHeadline.Foreground = fg;
        PreviewFooter.Foreground = muted;
        PreviewPillText.Foreground = fg;
        PreviewPill.Background = new SolidColorBrush(ThemeManager.WithAlpha(pal.Accent, dark ? 0.14 : 0.12));
        PreviewPill.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(pal.Accent, 0.42));
        PreviewPillGlyph.Foreground = new SolidColorBrush(pal.Accent);
        PreviewDot.Background = new LinearGradientBrush(pal.Accent, pal.Accent2, 45);
        PreviewDotGlyph.Foreground = new SolidColorBrush(dark ? ThemeManager.Hex("#041817") : ThemeManager.Hex("#06201D"));

        double intensity = Math.Clamp(s.BackgroundIntensity / 100.0, 0, 1);
        PreviewGlow1.Fill = new SolidColorBrush(pal.Accent2);
        PreviewGlow2.Fill = new SolidColorBrush(pal.Accent);
        PreviewGlow1.Visibility = s.BackgroundEffect == "None" ? Visibility.Collapsed : Visibility.Visible;
        PreviewGlow2.Visibility = s.BackgroundEffect == "None" ? Visibility.Collapsed : Visibility.Visible;
        PreviewGlow1.Opacity = s.BackgroundEffect switch { "Rain" => 0.14 * intensity, "Waves" => 0.30 * intensity, _ => 0.42 * intensity };
        PreviewGlow2.Opacity = s.BackgroundEffect switch { "Rain" => 0.12 * intensity, "Waves" => 0.26 * intensity, _ => 0.34 * intensity };

        var acc = ThemeManager.GetAccent(s.Accent);
        PreviewModeText.Text = $"{MaterialName(s.Material)} · {acc.Name} · {s.Scale:0}%";
        PreviewFooter.Text = DateTime.Now.ToString("HH:mm · dddd", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
    }

    private static string MaterialName(string id) => id switch
    {
        "Glass" => "Стекло", "Frost" => "Мороз", "Ceramic" => "Керамика", _ => "Графит"
    };

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string tag) return;
        _c.Settings.Set(s => s.ThemeMode = tag, nameof(Models.AppSettings.ThemeMode));
        UpdatePreview();
    }

    private void Accent_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string tag) return;
        _c.Settings.Set(s => s.Accent = tag, nameof(Models.AppSettings.Accent));
        UpdatePreview();
    }

    private void Material_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string tag) return;
        _c.Settings.Set(s => s.Material = tag, nameof(Models.AppSettings.Material));
        UpdatePreview();
    }

    private void Bg_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string tag) return;
        _c.Settings.Set(s => s.BackgroundEffect = tag, nameof(Models.AppSettings.BackgroundEffect));
        UpdatePreview();
    }

    private void Intensity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var v = Math.Round(e.NewValue);
        IntensityValue.Text = $"{v:0}%";
        _c.Settings.Set(s => s.BackgroundIntensity = v, nameof(Models.AppSettings.BackgroundIntensity));
        UpdatePreview();
    }

    private void Opacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var v = Math.Round(e.NewValue);
        OpacityValue.Text = $"{v:0}%";
        _c.Settings.Set(s => s.Opacity = v, nameof(Models.AppSettings.Opacity));
        UpdatePreview();
    }

    private void Scale_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var v = Math.Round(e.NewValue);
        ScaleValue.Text = $"{v:0}%";
        _c.Settings.Set(s => s.Scale = v, nameof(Models.AppSettings.Scale));
        UpdatePreview();
    }

    private void Radius_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var v = Math.Round(e.NewValue);
        RadiusValue.Text = $"{v:0} px";
        _c.Settings.Set(s => s.CornerRadius = v, nameof(Models.AppSettings.CornerRadius));
        UpdatePreview();
    }

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not ToggleButton tb || tb.Tag is not string tag) return;
        var value = tb.IsChecked == true;
        _c.Settings.Set(s =>
        {
            switch (tag)
            {
                case "Outline": s.Outline = value; break;
                case "ReduceMotion": s.ReduceMotion = value; break;
                case "StartupAnimation": s.StartupAnimation = value; break;
            }
        }, tag);
        UpdatePreview();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _c.Settings.ResetAppearance();
        _c.Toast("Оформление сброшено к значениям по умолчанию");
        RefreshPage();
    }
}
