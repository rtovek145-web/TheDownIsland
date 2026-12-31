using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using TheDownIsland.Services;
using TheDownIsland.Windows;

namespace TheDownIsland.Views;

public partial class FocusPage : UserControl, IRefreshablePage
{
    private readonly MainController _c;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private bool _loading = true;

    public FocusPage(MainController controller)
    {
        _c = controller;
        InitializeComponent();
        _timer.Tick += (_, _) => { if (IsVisible) UpdateFocus(); };
        Loaded += (_, _) => { _loading = false; _timer.Start(); RefreshPage(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    public void RefreshPage()
    {
        var s = _c.Settings.Current;
        _loading = true;
        try
        {
            SwQuiet.IsChecked = s.FocusQuietMode;
            MinutesSlider.Value = s.FocusMinutes;
            MinutesValue.Text = $"{s.FocusMinutes} мин";
        }
        finally { _loading = false; }
        UpdateFocus();
    }

    private void UpdateFocus()
    {
        var f = _c.Focus;
        var s = _c.Settings.Current;
        if (f.Running)
        {
            TimeText.Text = FocusService.Format(f.RemainingSeconds);
            Progress.Value = Math.Clamp(f.Progress * 100.0, 0, 100);
            StateText.Text = f.Paused ? "Пауза" : "Фокус идёт";
            StateDot.Fill = (Brush)FindResource(f.Paused ? "Warning" : "Success");
            SubText.Text = f.Paused ? "Таймер приостановлен — нажмите «Продолжить»" : $"Осталось {FocusService.Format(f.RemainingSeconds)} из {FocusService.Format(f.TotalSeconds)}";
            BtnStart.Content = "Заново";
            BtnPause.Content = f.Paused ? "Продолжить" : "Пауза";
            BtnPause.IsEnabled = true;
            BtnStop.IsEnabled = true;
            MinutesSlider.IsEnabled = f.Paused;
        }
        else
        {
            TimeText.Text = FocusService.Format(s.FocusMinutes * 60);
            Progress.Value = 0;
            StateText.Text = "Готово к работе";
            StateDot.Fill = (Brush)FindResource("SubtleFg");
            SubText.Text = $"Нажмите «Начать фокус», чтобы запустить таймер на {s.FocusMinutes} мин";
            BtnStart.Content = "Начать фокус";
            BtnPause.Content = "Пауза";
            BtnPause.IsEnabled = false;
            BtnStop.IsEnabled = false;
            MinutesSlider.IsEnabled = true;
        }
        QuietState.Text = _c.QuietMode
            ? "Сейчас тихий режим включён. Уведомления не показываются; отключить можно в разделе «Обзор» или на вкладке быстрых действий островка."
            : "Сейчас уведомления показываются как обычно.";
    }

    private void Start_Click(object sender, RoutedEventArgs e) { _c.StartFocus(); UpdateFocus(); }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (_c.Focus.Running)
        {
            _c.Focus.TogglePause();
            UpdateFocus();
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e) { _c.StopFocus(); UpdateFocus(); }

    private void Minutes_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        var v = (int)Math.Round(e.NewValue);
        MinutesValue.Text = $"{v} мин";
        if (_loading) return;
        _c.Settings.Set(s => s.FocusMinutes = v, nameof(Models.AppSettings.FocusMinutes));
        UpdateFocus();
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string tag || !int.TryParse(tag, out int minutes)) return;
        _c.Settings.Set(s => s.FocusMinutes = minutes, nameof(Models.AppSettings.FocusMinutes));
        _loading = true;
        MinutesSlider.Value = minutes;
        _loading = false;
        if (!_c.Focus.Running) _c.StartFocus(); else _c.Toast($"Длительность следующих сессий: {minutes} мин", "\uE916");
        UpdateFocus();
    }

    private void Quiet_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool v = SwQuiet.IsChecked == true;
        _c.Settings.Set(s => s.FocusQuietMode = v, nameof(Models.AppSettings.FocusQuietMode));
    }
}
