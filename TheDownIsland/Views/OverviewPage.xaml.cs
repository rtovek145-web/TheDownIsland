using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TheDownIsland.Infrastructure;
using TheDownIsland.Services;
using TheDownIsland.Windows;

namespace TheDownIsland.Views;

public partial class OverviewPage : UserControl, IRefreshablePage
{
    private readonly MainController _c;
    private readonly DispatcherTimer _timer;
    private int _tick;

    public OverviewPage(MainController controller)
    {
        _c = controller;
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => UpdateLive();
        Loaded += (_, _) => { _timer.Start(); RefreshPage(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    public void RefreshPage()
    {
        UpdatePreview();
        UpdateGreeting();
        UpdateMedia();
        UpdateSystem();
        QuietSub.Text = _c.QuietMode ? "Не беспокоить" : "Уведомления включены";
        var s = _c.Settings.Current;
        Subtitle.Text = $"Всё нужное — рядом, без лишних окон · активно модулей: {EnabledModuleCount(s)} из 6";
    }

    private static int EnabledModuleCount(Models.AppSettings s)
    {
        int n = 0;
        if (s.ModuleMedia) n++; if (s.ModuleDashboard) n++; if (s.ModuleNotes) n++; if (s.ModuleQuick) n++; if (s.ModuleClipboard) n++; if (s.ModuleCommands) n++;
        return n;
    }

    private void UpdateLive()
    {
        _tick++;
        UpdatePreviewClock();
        if (_tick % 2 == 0) UpdateSystem();
        if (_tick % 5 == 0) UpdateGreeting();
    }

    private void UpdatePreview()
    {
        var s = _c.Settings.Current;
        var pal = ThemeManager.BuildIslandPalette(s);
        var bg = new SolidColorBrush(ThemeManager.Mix(pal.Background, ThemeManager.Hex(ThemeManager.EffectiveDark(s.ThemeMode) ? "#0B1017" : "#DCE7F0"), 0.15));
        PreviewCard.Background = new SolidColorBrush(Color.FromArgb(255, bg.Color.R, bg.Color.G, bg.Color.B));
        PreviewCard.BorderBrush = new SolidColorBrush(pal.Border);
        PreviewBrand.Foreground = new SolidColorBrush(pal.Foreground);
        PreviewTime.Foreground = new SolidColorBrush(pal.Foreground);
        PreviewDate.Foreground = new SolidColorBrush(pal.Muted);
        PreviewMode.Foreground = new SolidColorBrush(pal.Muted);
        PreviewMode.Text = $"{MaterialName(s.Material)} · {EffectName(s.BackgroundEffect)}";
        PreviewCard.CornerRadius = new CornerRadius(Math.Min(28, s.CornerRadius));
        UpdatePreviewClock();
    }

    private static string MaterialName(string id) => id switch
    {
        "Glass" => "Стекло", "Frost" => "Мороз", "Ceramic" => "Керамика", _ => "Графит"
    };
    private static string EffectName(string id) => id switch
    {
        "None" => "без фона", "Rain" => "дождь", "Waves" => "волны", _ => "сияние"
    };

    private void UpdatePreviewClock()
    {
        var now = DateTime.Now;
        PreviewTime.Text = now.ToString("HH:mm");
        var culture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
        PreviewDate.Text = now.ToString("dddd, d MMMM", culture);
    }

    private void UpdateGreeting()
    {
        var h = DateTime.Now.Hour;
        GreetingText.Text = h switch { >= 5 and < 12 => "Доброе утро", >= 12 and < 18 => "Добрый день", >= 18 and < 23 => "Добрый вечер", _ => "Доброй ночи" };
        if (_c.Focus.Running)
            GreetingSub.Text = $"Идёт сессия фокуса · осталось {Services.FocusService.Format(_c.Focus.RemainingSeconds)}" + (_c.Focus.Paused ? " (пауза)" : "");
        else if (_c.QuietMode)
            GreetingSub.Text = "Тихий режим включён: всплывающие уведомления не будут вас отвлекать.";
        else
            GreetingSub.Text = "The Down Island работает в фоне и ждёт ваших действий.";
    }

    private void UpdateMedia()
    {
        var m = _c.Media;
        bool has = m.HasSession && !string.IsNullOrWhiteSpace(m.Title);
        if (!has)
        {
            NowTitle.Text = "Ничего не играет";
            NowArtist.Text = "Включите музыку в любимом плеере — островок подхватит трек";
            NowState.Text = "Ожидание медиасессии";
            NowPlayText.Text = "Слушать";
            NowPlayGlyph.Text = "\uE768";
            BtnNowPlay.IsEnabled = false;
            return;
        }
        BtnNowPlay.IsEnabled = true;
        NowTitle.Text = m.Title;
        NowArtist.Text = string.IsNullOrWhiteSpace(m.Artist) ? "Неизвестный исполнитель" : m.Artist;
        NowState.Text = (m.IsPlaying ? "Играет" : "Пауза") + (m.DemoMode ? " · демо-режим" : string.IsNullOrWhiteSpace(m.SourceApp) ? "" : " · " + m.SourceApp);
        NowPlayText.Text = m.IsPlaying ? "Пауза" : "Продолжить";
        NowPlayGlyph.Text = m.IsPlaying ? "\uE769" : "\uE768";
    }

    private void UpdateSystem()
    {
        try
        {
            var snap = _c.SystemInfo.Sample();
            if (snap.BatteryPresent && snap.BatteryPercent is int bp)
            {
                StatBattery.Text = bp + "%";
                StatBatterySub.Text = snap.BatteryCharging ? "заряжается" : "от батареи";
            }
            else
            {
                StatBattery.Text = "—";
                StatBatterySub.Text = "батарея не обнаружена";
            }
            StatNet.Text = snap.NetworkConnected ? "Онлайн" : "Офлайн";
            StatNetSub.Text = snap.NetworkName;
            var vol = _c.Audio.Volume;
            StatVolume.Text = _c.Audio.Available ? $"{vol * 100:0}%" : "—";
            StatVolumeSub.Text = !_c.Audio.Available ? "аудиоустройство не найдено" : _c.Audio.Muted ? "звук выключен" : vol <= 0.001 ? "приглушено" : "системная громкость";
            StatCpu.Text = $"{snap.CpuPercent:0}%";
            StatCpuSub.Text = "нагрузка процессора";
            StatRam.Text = $"{snap.RamPercent:0}%";
            StatRamSub.Text = $"{snap.RamUsedGb:0.0} из {snap.RamTotalGb:0.0} ГБ";
        }
        catch { }
    }

    private CenterWindow? Center => Window.GetWindow(this) as CenterWindow;
    private void Appearance_Click(object sender, RoutedEventArgs e) => Center?.NavigateTo("appearance");
    private void Media_Click(object sender, RoutedEventArgs e) => Center?.NavigateTo("media");
    private void Focus_Click(object sender, RoutedEventArgs e) => Center?.NavigateTo("focus");
    private void ShowIsland_Click(object sender, RoutedEventArgs e) => _c.PreviewIsland();
    private async void NowPlay_Click(object sender, RoutedEventArgs e) { await _c.Media.TogglePlayPauseAsync(); UpdateMedia(); }
    private async void Shot_Click(object sender, RoutedEventArgs e) { await _c.TakeScreenshotAsync(); }
    private void Quiet_Click(object sender, RoutedEventArgs e) { _c.ToggleQuietMode(); RefreshPage(); }
    private void Test_Click(object sender, RoutedEventArgs e) => _c.SendTestNotification();
}
