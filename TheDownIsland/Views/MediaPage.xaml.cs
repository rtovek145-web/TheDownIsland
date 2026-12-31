using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using TheDownIsland.Services;
using TheDownIsland.Windows;

namespace TheDownIsland.Views;

public partial class MediaPage : UserControl, IRefreshablePage
{
    private readonly MainController _c;
    private bool _loading = true;
    private bool _hooked;
    private bool _updatingVolume;

    public MediaPage(MainController controller)
    {
        _c = controller;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (!_hooked)
            {
                _hooked = true;
                _c.Media.Changed += OnMediaChanged;
                _c.Audio.Changed += OnAudioChanged;
            }
            _loading = false;
            RefreshPage();
        };
    }

    public void RefreshPage()
    {
        var s = _c.Settings.Current;
        _loading = true;
        try
        {
            SwDemo.IsChecked = s.MediaDemoMode;
            SwWave.IsChecked = s.MusicWaveform;
            SensLow.IsChecked = s.WaveSensitivity == 0;
            SensMid.IsChecked = s.WaveSensitivity == 1;
            SensHigh.IsChecked = s.WaveSensitivity == 2;
            SwExpandTrack.IsChecked = s.ExpandOnTrackChange;
            SwNotifyTrack.IsChecked = s.NotifyTrackChange;
            DemoHint.Text = s.MediaDemoMode ? "Включён · играют примеры треков" : "Выключен";
            SmtcHint.Text = _c.Media.HasSession
                ? $"Активная медиасессия: {(_c.Media.DemoMode ? "демо-режим" : _c.Media.SourceApp)}"
                : "Сейчас активных медиасессий нет. Запустите музыку или включите демо-режим.";
        }
        finally { _loading = false; }
        UpdateMedia();
        UpdateVolume();
    }

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not ToggleButton tb || tb.Tag is not string tag) return;
        bool value = tb.IsChecked == true;
        _c.Settings.Set(s =>
        {
            switch (tag)
            {
                case "MediaDemoMode": s.MediaDemoMode = value; break;
                case "MusicWaveform": s.MusicWaveform = value; break;
                case "ExpandOnTrackChange": s.ExpandOnTrackChange = value; break;
                case "NotifyTrackChange": s.NotifyTrackChange = value; break;
            }
        }, tag);
        DemoHint.Text = _c.Settings.Current.MediaDemoMode ? "Включён · играют примеры треков" : "Выключен";
    }

    private void Sens_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (!int.TryParse(tag, out int v)) return;
        _c.Settings.Set(s => s.WaveSensitivity = v, nameof(Models.AppSettings.WaveSensitivity));
    }

    private void OnMediaChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) { UpdateMedia(); UpdateDemoHint(); }
        else Dispatcher.BeginInvoke(new Action(() => { UpdateMedia(); UpdateDemoHint(); }));
    }

    private void UpdateDemoHint()
    {
        SmtcHint.Text = _c.Media.HasSession
            ? $"Активная медиасессия: {(_c.Media.DemoMode ? "демо-режим" : _c.Media.SourceApp)}"
            : "Сейчас активных медиасессий нет. Запустите музыку или включите демо-режим.";
        DemoHint.Text = _c.Media.DemoMode ? "Включён · играют примеры треков" : "Выключен";
        bool demo = _c.Media.DemoMode;
        if (SwDemo.IsChecked != demo) { _loading = true; SwDemo.IsChecked = demo; _loading = false; }
    }

    private void UpdateMedia()
    {
        var m = _c.Media;
        bool has = m.HasSession && !string.IsNullOrWhiteSpace(m.Title);
        NowTitle.Text = has ? m.Title : "Ничего не играет";
        NowArtist.Text = has ? (string.IsNullOrWhiteSpace(m.Artist) ? "Неизвестный исполнитель" : m.Artist) : "Включите музыку в любом современном плеере";
        NowAlbum.Text = has && !string.IsNullOrWhiteSpace(m.Album) ? m.Album : "";
        NowState.Text = has ? (m.IsPlaying ? "Играет" : "Пауза") + (m.Duration.TotalSeconds > 0 ? $" · {FormatTime(m.Position)} / {FormatTime(m.Duration)}" : "") : "Ожидание медиасессии";
        NowSource.Text = has ? (m.DemoMode ? "Демо-режим The Down Island" : "Источник: " + m.SourceApp) : "";
        NowDot.Fill = has && m.IsPlaying ? (Brush)FindResource("Success") : (Brush)FindResource("SubtleFg");
        if (has && m.Cover is not null)
        {
            NowCoverImage.Background = new ImageBrush(m.Cover) { Stretch = Stretch.UniformToFill };
            NowCoverImage.Visibility = Visibility.Visible;
            NowCoverGlyph.Visibility = Visibility.Collapsed;
        }
        else
        {
            NowCoverImage.Visibility = Visibility.Collapsed;
            NowCoverGlyph.Visibility = Visibility.Visible;
        }
    }

    private static string FormatTime(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{Math.Max(0, (int)t.TotalMinutes)}:{Math.Max(0, t.Seconds):00}";

    private void OnAudioChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) UpdateVolume();
        else Dispatcher.BeginInvoke(new Action(UpdateVolume));
    }

    private void UpdateVolume()
    {
        _updatingVolume = true;
        try
        {
            var a = _c.Audio;
            VolSlider.IsEnabled = a.Available;
            VolMute.IsEnabled = a.Available;
            VolSlider.Value = Math.Round(a.Volume * 100);
            VolValue.Text = a.Available ? $"{Math.Round(a.Volume * 100):0}%" : "—";
            VolMute.Content = (a.Muted || a.Volume <= 0.001) ? "\uE74F" : "\uE767";
            VolStatus.Text = a.Available
                ? (a.Muted ? "Звук выключен (Mute)" : a.Volume <= 0.001 ? "Громкость на нуле" : "Устройство вывода по умолчанию")
                : "Аудиоустройство не найдено — проверьте подключение динамиков или наушников";
        }
        finally { _updatingVolume = false; }
    }

    private void Vol_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolume) return;
        _c.Audio.SetVolume(e.NewValue / 100.0);
    }

    private void VolMute_Click(object sender, RoutedEventArgs e) => _c.Audio.ToggleMute();
}
