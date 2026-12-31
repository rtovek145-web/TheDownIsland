using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using TheDownIsland.Infrastructure;
using TheDownIsland.Services;
using TheDownIsland.Views;

namespace TheDownIsland.Windows;

public partial class CenterWindow : Window
{
    private readonly MainController _controller;
    private readonly Dictionary<string, RadioButton> _navRadios;
    private readonly Dictionary<string, UserControl> _pages = new();
    private readonly TranslateTransform _pageTransform = new(0, 0);
    private bool _navigating;
    private bool _allowClose;
    private bool _hooked;
    private bool _updatingMini;
    private bool _seeking;
    private bool _updatingVolume;

    public string CurrentPage { get; private set; } = "overview";
    public MainController Controller => _controller;

    public CenterWindow(MainController controller)
    {
        _controller = controller;
        InitializeComponent();
        PageHost.RenderTransform = _pageTransform;
        _navRadios = new Dictionary<string, RadioButton>
        {
            ["overview"] = NavOverview, ["appearance"] = NavAppearance, ["island"] = NavIsland,
            ["media"] = NavMedia, ["notes"] = NavNotes, ["clipboard"] = NavClipboard,
            ["focus"] = NavFocus, ["calendar"] = NavCalendar, ["notifications"] = NavNotifications,
            ["hotkeys"] = NavHotkeys, ["system"] = NavSystem
        };
        Loaded += OnLoaded;
        Closing += OnClosing;
        StateChanged += OnStateChanged;
        SourceInitialized += (_, _) => UpdateChrome();
        NavigateTo("overview");
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_hooked) { RefreshCurrent(); return; }
        _hooked = true;
        _controller.Media.Changed += OnMediaChanged;
        _controller.Audio.Changed += OnAudioChanged;
        _controller.Settings.Changed += OnSettingsChanged;
        RefreshPlayer();
        RefreshVolume();
        UpdateChrome();
        RefreshCurrent();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        Hide();
    }

    public void CloseForShutdown()
    {
        _allowClose = true;
        try { Close(); } catch { }
    }

    public void BringToFront()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                Topmost = true;
                Topmost = false;
                Native.SetForegroundWindow(hwnd);
            }
        }
        catch { }
        RefreshCurrent();
    }

    private void RefreshCurrent()
    {
        if (PageHost.Content is IRefreshablePage p) p.RefreshPage();
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (Dispatcher.CheckAccess()) UpdateChrome();
        else Dispatcher.BeginInvoke(UpdateChrome);
    }

    private void UpdateChrome()
    {
        try
        {
            bool dark = ThemeManager.EffectiveDark(_controller.Settings.Current.ThemeMode);
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) Native.ApplyWindowChrome(hwnd, dark, true);
            RootBorder.BorderThickness = WindowState == WindowState.Maximized ? new Thickness(0) : new Thickness(1);
            BtnMaximize.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            BtnMaximize.ToolTip = WindowState == WindowState.Maximized ? "Восстановить" : "Развернуть";
        }
        catch { }
    }

    private void OnStateChanged(object? sender, EventArgs e) => UpdateChrome();

    public void NavigateTo(string key)
    {
        if (!_navRadios.ContainsKey(key)) key = "overview";
        _navigating = true;
        _navRadios[key].IsChecked = true;
        _navigating = false;
        if (!_pages.TryGetValue(key, out var page))
        {
            page = CreatePage(key);
            _pages[key] = page;
        }
        CurrentPage = key;
        PageHost.Content = page;
        PageScroll.ScrollToTop();
        if (page is IRefreshablePage r) r.RefreshPage();

        bool instant = _controller.Settings.Current.ReduceMotion;
        PageHost.BeginAnimation(OpacityProperty, null);
        _pageTransform.BeginAnimation(TranslateTransform.YProperty, null);
        if (instant) { PageHost.Opacity = 1; _pageTransform.Y = 0; return; }
        PageHost.Opacity = 0;
        _pageTransform.Y = 10;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        _pageTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
    }

    private UserControl CreatePage(string key) => key switch
    {
        "overview" => new OverviewPage(_controller),
        "appearance" => new AppearancePage(_controller),
        "island" => new IslandPage(_controller),
        "media" => new MediaPage(_controller),
        "notes" => new NotesPage(_controller),
        "clipboard" => new ClipboardPage(_controller),
        "focus" => new FocusPage(_controller),
        "calendar" => new CalendarPage(_controller),
        "notifications" => new NotificationsPage(_controller),
        "hotkeys" => new HotkeysPage(_controller),
        "system" => new SystemPage(_controller),
        _ => new OverviewPage(_controller)
    };

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_navigating) return;
        if (sender is RadioButton rb && rb.Tag is string key) NavigateTo(key);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Hide();

    // ---------- Мини-плеер ----------
    private void OnMediaChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) RefreshPlayer();
        else Dispatcher.BeginInvoke(RefreshPlayer);
    }

    private void OnAudioChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) RefreshVolume();
        else Dispatcher.BeginInvoke(RefreshVolume);
    }

    public void RefreshPlayer()
    {
        var m = _controller.Media;
        _updatingMini = true;
        try
        {
            bool has = m.HasSession && !string.IsNullOrWhiteSpace(m.Title);
            MiniTitle.Text = has ? m.Title : "Ничего не играет";
            MiniArtist.Text = has ? (string.IsNullOrWhiteSpace(m.Artist) ? "Неизвестный исполнитель" : m.Artist) : "Включите музыку в любом плеере";
            MiniSource.Text = has ? (m.DemoMode ? "Демо-режим · " + m.Album : (string.IsNullOrWhiteSpace(m.SourceApp) ? "" : m.SourceApp + (string.IsNullOrWhiteSpace(m.Album) ? "" : " · " + m.Album))) : "";
            MiniPlay.Content = m.IsPlaying ? "\uE769" : "\uE768";
            MiniPlay.IsEnabled = has;
            MiniPrev.IsEnabled = has;
            MiniNext.IsEnabled = has;
            MiniSeek.IsEnabled = has && m.Duration.TotalSeconds > 0;
            if (m.Cover is not null && has)
            {
                MiniCoverImage.Background = new ImageBrush(m.Cover) { Stretch = Stretch.UniformToFill };
                MiniCoverImage.Visibility = Visibility.Visible;
                MiniCoverGlyph.Visibility = Visibility.Collapsed;
            }
            else
            {
                MiniCoverImage.Visibility = Visibility.Collapsed;
                MiniCoverGlyph.Visibility = Visibility.Visible;
                MiniCoverGlyph.Text = has ? "\uE8D6" : "\uE8D6";
            }
            MiniPos.Text = FormatTime(m.Position);
            MiniDur.Text = has ? FormatTime(m.Duration) : "0:00";
            if (!_seeking)
                MiniSeek.Value = m.Duration.TotalSeconds > 0 ? Math.Clamp(m.Position.TotalSeconds / m.Duration.TotalSeconds * 1000.0, 0, 1000) : 0;
        }
        finally { _updatingMini = false; }
    }

    private static string FormatTime(TimeSpan t)
    {
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
        return $"{Math.Max(0, (int)t.TotalMinutes)}:{Math.Max(0, t.Seconds):00}";
    }

    public void RefreshVolume()
    {
        _updatingVolume = true;
        try
        {
            MiniVolume.IsEnabled = _controller.Audio.Available;
            MiniMute.IsEnabled = _controller.Audio.Available;
            MiniVolume.Value = Math.Round(_controller.Audio.Volume * 100);
            MiniMute.Content = (_controller.Audio.Muted || _controller.Audio.Volume <= 0.001) ? "\uE74F" : "\uE767";
        }
        finally { _updatingVolume = false; }
    }

    private async void MiniPlay_Click(object sender, RoutedEventArgs e) => await _controller.Media.TogglePlayPauseAsync();
    private async void MiniPrev_Click(object sender, RoutedEventArgs e) => await _controller.Media.PreviousAsync();
    private async void MiniNext_Click(object sender, RoutedEventArgs e) => await _controller.Media.NextAsync();
    private void MiniMute_Click(object sender, RoutedEventArgs e) => _controller.Audio.ToggleMute();

    private void MiniVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolume) return;
        _controller.Audio.SetVolume(e.NewValue / 100.0);
    }

    private void MiniSeek_Down(object sender, MouseButtonEventArgs e) { _seeking = true; }
    private void MiniSeek_Up(object sender, MouseButtonEventArgs e)
    {
        _seeking = false;
        SeekFromSlider();
    }

    private void MiniSeek_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingMini || !_seeking) return;
        SeekFromSlider();
    }

    private async void SeekFromSlider()
    {
        var m = _controller.Media;
        if (m.Duration.TotalSeconds <= 0) return;
        var target = TimeSpan.FromSeconds(m.Duration.TotalSeconds * MiniSeek.Value / 1000.0);
        await m.SeekAsync(target);
    }
}
