using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using TheDownIsland.Models;
using TheDownIsland.Services;
using TheDownIsland.Windows;

namespace TheDownIsland.Views;

public partial class NotificationsPage : UserControl, IRefreshablePage
{
    private readonly MainController _c;
    private bool _loading = true;
    private bool _hooked;

    public NotificationsPage(MainController controller)
    {
        _c = controller;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (!_hooked)
            {
                _hooked = true;
                _c.SystemNotifications.StatusChanged += OnSystemStatusChanged;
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
            SecondsSlider.Value = s.NotificationSeconds;
            SecondsValue.Text = $"{s.NotificationSeconds:0} с";
            SwSound.IsChecked = s.NotificationSound;
            SwScreenshot.IsChecked = s.NotifyScreenshot;
            SwClipboard.IsChecked = s.NotifyClipboard;
            SwTrackChange.IsChecked = s.NotifyTrackChange;
            SwFocus.IsChecked = s.NotifyFocus;
            SwReminders.IsChecked = s.NotifyReminders;
            SwHideText.IsChecked = s.HideNotificationText;
            SwSystem.IsChecked = s.SystemNotificationsEnabled;
        }
        finally { _loading = false; }
        UpdateSystemStatus();
    }

    private void UpdateSystemStatus()
    {
        var sn = _c.SystemNotifications;
        SysStatus.Text = sn.StatusText;
        bool on = sn.Listening;
        SysDot.Fill = (Brush)FindResource(on ? "Success" : sn.AccessGranted ? "Warning" : "SubtleFg");
        BtnRequest.IsEnabled = !on;
    }

    private void OnSystemStatusChanged(object? sender, string e)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(UpdateSystemStatus)); return; }
        UpdateSystemStatus();
    }

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not ToggleButton tb || tb.Tag is not string tag) return;
        bool v = tb.IsChecked == true;
        _c.Settings.Set(s =>
        {
            switch (tag)
            {
                case "NotificationSound": s.NotificationSound = v; break;
                case "NotifyScreenshot": s.NotifyScreenshot = v; break;
                case "NotifyClipboard": s.NotifyClipboard = v; break;
                case "NotifyTrackChange": s.NotifyTrackChange = v; break;
                case "NotifyFocus": s.NotifyFocus = v; break;
                case "NotifyReminders": s.NotifyReminders = v; break;
                case "HideNotificationText": s.HideNotificationText = v; break;
            }
        }, tag);
    }

    private void Seconds_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var v = Math.Round(e.NewValue);
        SecondsValue.Text = $"{v:0} с";
        _c.Settings.Set(s => s.NotificationSeconds = v, nameof(AppSettings.NotificationSeconds));
    }

    private void Test_Click(object sender, RoutedEventArgs e) => _c.SendTestNotification();

    private async void System_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool want = SwSystem.IsChecked == true;
        if (want) await TurnOnAsync();
        else
        {
            _c.Settings.Set(s => s.SystemNotificationsEnabled = false, nameof(AppSettings.SystemNotificationsEnabled));
            RefreshPage();
        }
    }

    private async void Request_Click(object sender, RoutedEventArgs e) => await TurnOnAsync();

    private async Task TurnOnAsync()
    {
        _loading = true;
        BtnRequest.IsEnabled = false;
        try
        {
            await _c.EnableSystemNotificationsAsync();
            bool ok = _c.SystemNotifications.AccessGranted;
            _c.Settings.Set(s => s.SystemNotificationsEnabled = ok, nameof(AppSettings.SystemNotificationsEnabled));
            if (ok) _c.Toast("Системные уведомления подключены", "\uE7E7");
            else _c.Toast("Windows не разрешила доступ к журналу уведомлений", "\uE7BA");
        }
        catch (Exception ex)
        {
            _c.ShowTransientError("Не удалось запросить доступ: " + ex.Message);
        }
        finally
        {
            _loading = false;
            RefreshPage();
        }
    }

    private void OpenWindowsSettings_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true }); }
        catch (Exception ex) { _c.ShowTransientError("Не удалось открыть параметры Windows: " + ex.Message); }
    }
}
