using System.IO;
using System.Windows;
using System.Windows.Threading;
using TheDownIsland.Infrastructure;
using TheDownIsland.Models;
using TheDownIsland.Windows;

namespace TheDownIsland.Services;

/// <summary>Связывает сервисы, окна, трей и глобальные горячие клавиши.&lt;/summary>
public sealed class MainController : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private System.Windows.Forms.NotifyIcon? _tray;
    private bool _shuttingDown;
    private bool _quiet;
    private bool _lastAutoStart;
    private bool _lastShortcut;
    private bool _lastSysNotify;

    public SettingsService Settings { get; }
    public MediaService Media { get; }
    public AudioService Audio { get; }
    public NotificationService Notifications { get; }
    public SystemNotificationListener SystemNotifications { get; }
    public SystemInfoService SystemInfo { get; }
    public NotesService Notes { get; }
    public ClipboardService Clipboard { get; }
    public FocusService Focus { get; }
    public ReminderService Reminders { get; }
    public HotkeyService Hotkeys { get; }

    public CenterWindow? Center { get; private set; }
    public IslandWindow? Island { get; private set; }
    public bool QuietMode => _quiet;

    public MainController(SettingsService settings)
    {
        _dispatcher = System.Windows.Application.Current.Dispatcher;
        Settings = settings;
        _lastAutoStart = settings.Current.AutoStart;
        _lastShortcut = settings.Current.DesktopShortcut;
        _lastSysNotify = settings.Current.SystemNotificationsEnabled;

        Media = new MediaService(settings);
        Audio = new AudioService();
        Notifications = new NotificationService();
        SystemNotifications = new SystemNotificationListener();
        SystemInfo = new SystemInfoService();
        Notes = new NotesService();
        Clipboard = new ClipboardService(settings);
        Focus = new FocusService();
        Reminders = new ReminderService();
        Hotkeys = new HotkeyService();

        Notifications.Requested += (_, n) => Island?.EnqueueNotification(n);
        SystemNotifications.NotificationArrived += OnSystemNotification;
        Reminders.Due += OnReminderDue;
        Media.TrackChanged += OnTrackChanged;
        Clipboard.EntryAdded += OnClipboardCaptured;
        Focus.Completed += OnFocusCompleted;
        Focus.StateChanged += (_, _) => { if (Focus.Running && Focus.AutoQuiet) SetQuiet(true, silent: true); };
        Hotkeys.Pressed += OnHotkeyPressed;
        Settings.Changed += OnSettingsChanged;
    }

    public async Task InitializeAsync(string[] args, bool firstRun = false)
    {
        AppPaths.Log($"Запуск: firstRun={firstRun}, args={string.Join(" ", args)}");
        ThemeManager.ApplyAppTheme(Settings.Current);

        Island = new IslandWindow(this);
        Island.Show();
        AppPaths.Log("Островок показан");

        await Media.InitializeAsync();
        AppPaths.Log("Медиа-сервис готов");
        if (Settings.Current.SystemNotificationsEnabled)
            _ = SystemNotifications.StartAsync();
        if (!SystemNotifications.AccessGranted)
            AppPaths.Log("Системные уведомления: доступ пока не предоставлен.");

        Center = new CenterWindow(this);
        Center.Hide();
        Center.RefreshPlayer();
        Center.RefreshVolume();

        // Горячие клавиши регистрируем после создания десктопного окна островка.
        var hwnd = Island.EnsureHandle();
        Hotkeys.Initialize(hwnd);
        ApplyHotkeys();

        SetupTray();

        bool open = args.Any(a => a.Equals("--open", StringComparison.OrdinalIgnoreCase)) || firstRun;
        AppPaths.Log($"Инициализация завершена: open={open}");
        if (open) Center.BringToFront();

        if (Settings.Current.StartupAnimation && Island is not null)
            Island.PlayStartupAnimation();

        if (Environment.GetEnvironmentVariable("TDI_DIAG") == "1") StartDiagnostics();

        var selfTestDir = Environment.GetEnvironmentVariable("TDI_SELFTEST");
        if (!string.IsNullOrWhiteSpace(selfTestDir))
            _ = new SelfTestService(this, selfTestDir).RunAsync();
    }

    private void StartDiagnostics()
    {
        void L(string m) => AppPaths.Log("DIAG " + m);
        try
        {
            Island!.Loaded += (_, _) => L("Island.Loaded");
            Island.ContentRendered += (_, _) => L("Island.ContentRendered");
            Island.SizeChanged += (_, e) => L($"Island.SizeChanged {e.NewSize}");
            Center!.Loaded += (_, _) => L("Center.Loaded");
            Center.ContentRendered += (_, _) => L("Center.ContentRendered");
            Center.SizeChanged += (_, e) => L($"Center.SizeChanged {e.NewSize}");
            int n = 0;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            t.Tick += (_, _) =>
            {
                n++;
                try
                {
                    L($"tick{n} Island[vis={Island.IsVisible} loaded={Island.IsLoaded} op={Island.Opacity} act={Island.ActualWidth}x{Island.ActualHeight} left={Island.Left} top={Island.Top} ws={Island.WindowState} rootVis={(Island.FindName("Outer") as FrameworkElement)?.IsVisible}]" +
                      $" Center[vis={Center.IsVisible} loaded={Center.IsLoaded} op={Center.Opacity} act={Center.ActualWidth}x{Center.ActualHeight} left={Center.Left} top={Center.Top} ws={Center.WindowState} pageOp={Center.PageHost.Opacity} pageAct={Center.PageHost.ActualWidth}x{Center.PageHost.ActualHeight} content={Center.PageHost.Content?.GetType().Name}]");
                }
                catch (Exception ex) { L("tick error " + ex.Message); }
                if (n >= 6) t.Stop();
            };
            t.Start();
            L("diagnostics started");
        }
        catch (Exception ex) { L("start error " + ex.Message); }
    }

    private void SetupTray()
    {
        try
        {
            System.Drawing.Icon icon;
            try
            {
                var exe = SystemIntegration.ExecutablePath;
                icon = (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                    ? System.Drawing.Icon.ExtractAssociatedIcon(exe) ?? System.Drawing.SystemIcons.Application
                    : System.Drawing.SystemIcons.Application;
            }
            catch { icon = System.Drawing.SystemIcons.Application; }

            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Открыть центр", null, (_, _) => _dispatcher.BeginInvoke(new Action(() => ShowCenter())));
            menu.Items.Add("Показать / скрыть островок", null, (_, _) => _dispatcher.BeginInvoke(new Action(() => Island?.TogglePinned())));
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("Снимок экрана", null, (_, _) => _dispatcher.BeginInvoke(new Action(async () => await TakeScreenshotAsync())));
            menu.Items.Add("Новая заметка", null, (_, _) => _dispatcher.BeginInvoke(new Action(QuickNote)));
            menu.Items.Add("Тихий режим", null, (_, _) => _dispatcher.BeginInvoke(new Action(ToggleQuietMode)));
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("Настройки", null, (_, _) => _dispatcher.BeginInvoke(new Action(() => ShowCenter("appearance"))));
            menu.Items.Add("Выход", null, (_, _) => _dispatcher.BeginInvoke(new Action(Shutdown)));

            _tray = new System.Windows.Forms.NotifyIcon
            {
                Icon = icon,
                Text = "The Down Island — динамический островок",
                ContextMenuStrip = menu,
                Visible = true
            };
            _tray.DoubleClick += (_, _) => _dispatcher.BeginInvoke(new Action(() => ShowCenter()));
            _tray.BalloonTipTitle = "The Down Island";
            _tray.BalloonTipText = "Островок запущен. Двойной клик по значку откроет центр управления.";
            _tray.BalloonTipIcon = System.Windows.Forms.ToolTipIcon.None;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Трей: " + ex.Message);
        }
    }

    public void ShowCenter(string page = "overview")
    {
        if (_shuttingDown || Center is null) return;
        if (!string.IsNullOrEmpty(page) && page != "overview") Center.NavigateTo(page);
        Center.BringToFront();
    }

    public void ShowIslandTab(string tab)
    {
        if (Island is null) return;
        Island.ShowTab(tab);
    }

    public void PreviewIsland() => Island?.PulseShow();

    public void ToggleQuietMode() => SetQuiet(!_quiet);

    public void SetQuiet(bool quiet, bool silent = false)
    {
        if (_quiet == quiet) return;
        _quiet = quiet;
        if (!silent) Toast(quiet ? "Тихий режим включён" : "Тихий режим выключен", quiet ? "\uE708" : "\uE7ED");
    }

    public async Task<string?> TakeScreenshotAsync()
    {
        string? path = null;
        try { path = await new ScreenshotService().CaptureInteractiveAsync(); }
        catch (Exception ex) { AppPaths.Log("Снимок экрана: " + ex.Message); }
        if (path is null) return null;
        if (Settings.Current.NotifyScreenshot)
        {
            Notifications.Raise(new IslandNotification
            {
                Source = "Снимок экрана",
                Title = "Снимок сохранён",
                Body = Path.GetFileName(path),
                Glyph = "\uE722",
                ActionLabel = "Открыть папку",
                Action = IslandNotificationAction.OpenFolder,
                ActionArg = Path.GetDirectoryName(path) ?? AppPaths.ScreenshotsDir,
                BypassQuiet = true
            });
        }
        return path;
    }

    public bool CaptureClipboardNow()
    {
        bool added = Clipboard.CaptureCurrent();
        Toast(added ? "Текущее содержимое добавлено в историю" : "В буфере нет текста или изображения", "\uE8C8");
        return added;
    }

    public void StartFocus()
    {
        var s = Settings.Current;
        if (s.FocusQuietMode) SetQuiet(true, silent: true);
        Focus.Start(s.FocusMinutes, s.FocusQuietMode);
        Toast($"Фокус запущен на {s.FocusMinutes} мин", "\uE916");
    }

    public void StopFocus()
    {
        if (!Focus.Running) return;
        bool autoQuiet = Focus.AutoQuiet;
        Focus.Stop();
        if (autoQuiet) SetQuiet(false, silent: true);
        Toast("Сессия фокуса остановлена", "\uE916");
    }

    public void Toast(string message, string glyph = "\uE946")
    {
        Island?.EnqueueNotification(new IslandNotification
        {
            Source = "The Down Island",
            Title = message,
            Glyph = glyph,
            BypassQuiet = true
        });
    }

    public void SendTestNotification()
    {
        Notifications.Raise(new IslandNotification
        {
            Source = "The Down Island · Проверка",
            Title = "Уведомления работают",
            Body = "Так выглядит карточка события. Нажмите на кнопку, чтобы открыть центр.",
            Glyph = "\uE7E7",
            ActionLabel = "Открыть центр",
            Action = IslandNotificationAction.OpenCenter,
            BypassQuiet = true
        });
    }

    public void ShowTransientError(string message) => Toast(message, "\uE7BA");

    public void QuickNote()
    {
        Notes.Create("Новая заметка", "");
        Island?.ShowTab("notes");
        Island?.FocusNoteEditor();
    }

    public void OpenReminderNotification(ReminderItem r)
    {
        Notifications.Raise(new IslandNotification
        {
            Source = "Напоминание",
            Title = string.IsNullOrWhiteSpace(r.Title) ? "Напоминание" : r.Title,
            Body = r.Due.ToString("dd MMMM, HH:mm"),
            Glyph = "\uE823",
            ActionLabel = "Отложить 10 мин",
            Action = IslandNotificationAction.SnoozeReminder,
            ActionArg = r.Id,
            ActionLabel2 = "Готово",
            Action2 = IslandNotificationAction.CompleteReminder,
            ActionArg2 = r.Id,
            Critical = true,
            BypassQuiet = true
        });
    }

    public void ExecuteNotificationAction(IslandNotification n, IslandNotificationAction action, string arg)
    {
        switch (action)
        {
            case IslandNotificationAction.OpenCenter:
                ShowCenter();
                break;
            case IslandNotificationAction.OpenFolder:
                SystemIntegration.OpenFolder(arg);
                break;
            case IslandNotificationAction.OpenFile:
                SystemIntegration.RevealFile(arg);
                break;
            case IslandNotificationAction.SnoozeReminder:
                Reminders.Snooze(arg, 10);
                Toast("Напоминание отложено на 10 минут", "\uE823");
                break;
            case IslandNotificationAction.CompleteReminder:
                Reminders.Complete(arg);
                Toast("Напоминание выполнено", "\uE73E");
                break;
            case IslandNotificationAction.OpenNotes:
                ShowCenter("notes");
                break;
            case IslandNotificationAction.OpenCalendar:
                ShowCenter("calendar");
                break;
        }
    }

    private void OnSystemNotification(object? sender, (string App, string Title, string Body) e)
    {
        if (!Settings.Current.SystemNotificationsEnabled) return;
        Notifications.Raise(new IslandNotification
        {
            Source = e.App,
            Title = string.IsNullOrWhiteSpace(e.Title) ? e.App : e.Title,
            Body = Settings.Current.HideNotificationText && string.IsNullOrWhiteSpace(e.Title) ? "Содержимое скрыто в настройках" : e.Body,
            Glyph = "\uE7E7",
            ActionLabel = "Открыть центр",
            Action = IslandNotificationAction.OpenCenter
        });
    }

    private void OnReminderDue(object? sender, ReminderItem r)
    {
        if (!Settings.Current.NotifyReminders) return;
        OpenReminderNotification(r);
    }

    private void OnTrackChanged(object? sender, EventArgs e)
    {
        var m = Media;
        if (!m.HasSession || string.IsNullOrWhiteSpace(m.Title)) return;
        if (Settings.Current.ExpandOnTrackChange && !_quiet) Island?.PulseShow();
        if (!Settings.Current.NotifyTrackChange) return;
        Notifications.Raise(new IslandNotification
        {
            Source = "Сейчас играет",
            Title = m.Title,
            Body = string.IsNullOrWhiteSpace(m.Artist) ? m.Album : m.Artist,
            Glyph = "\uE8D6",
            ActionLabel = "Открыть центр",
            Action = IslandNotificationAction.OpenCenter
        });
    }

    private void OnClipboardCaptured(object? sender, ClipboardEntry e)
    {
        if (!Settings.Current.NotifyClipboard) return;
        Notifications.Raise(new IslandNotification
        {
            Source = "Буфер обмена",
            Title = "Скопировано в историю",
            Body = e.Kind == "Image" ? "Изображение" : Shorten(e.Text.Replace('\n', ' '), 90),
            Glyph = "\uE8C8",
            ActionLabel = "Открыть историю",
            Action = IslandNotificationAction.OpenCenter
        });
    }

    private void OnFocusCompleted(object? sender, bool autoQuiet)
    {
        if (autoQuiet) SetQuiet(false, silent: true);
        if (Settings.Current.NotifyFocus)
        {
            Notifications.Raise(new IslandNotification
            {
                Source = "Фокус",
                Title = "Сессия фокуса завершена",
                Body = "Пора сделать короткий перерыв.",
                Glyph = "\uE916",
                Critical = true,
                BypassQuiet = true
            });
        }
    }

    private async void OnHotkeyPressed(object? sender, HotkeyAction action)
    {
        try
        {
            switch (action)
            {
                case HotkeyAction.ToggleIsland:
                    Island?.TogglePinned();
                    break;
                case HotkeyAction.PlayPause:
                    await Media.TogglePlayPauseAsync();
                    break;
                case HotkeyAction.CommandPalette:
                    Island?.OpenCommands();
                    break;
                case HotkeyAction.QuickNote:
                    QuickNote();
                    break;
                case HotkeyAction.Screenshot:
                    await TakeScreenshotAsync();
                    break;
            }
        }
        catch (Exception ex) { AppPaths.Log("Горячая клавиша: " + ex.Message); }
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        void Apply()
        {
            var s = Settings.Current;
            ThemeManager.ApplyAppTheme(s);

            string? p = e.PropertyName;
            if (p is null || p.StartsWith("Hotkey", StringComparison.Ordinal))
                ApplyHotkeys();

            if (s.AutoStart != _lastAutoStart)
            {
                _lastAutoStart = s.AutoStart;
                bool ok = SystemIntegration.SetAutoStart(s.AutoStart);
                if (!ok) Toast("Не удалось изменить автозапуск", "\uE7BA");
            }
            if (s.DesktopShortcut != _lastShortcut)
            {
                _lastShortcut = s.DesktopShortcut;
                bool ok = SystemIntegration.SetDesktopShortcut(s.DesktopShortcut);
                if (!ok) Toast("Не удалось создать ярлык на рабочем столе", "\uE7BA");
            }
            if (p == nameof(AppSettings.SystemNotificationsEnabled) || p is null)
            {
                if (s.SystemNotificationsEnabled && !SystemNotifications.Listening)
                    _ = EnableSystemNotificationsAsync();
                else if (!s.SystemNotificationsEnabled && (SystemNotifications.Listening || SystemNotifications.AccessGranted))
                    SystemNotifications.Stop();
                _lastSysNotify = s.SystemNotificationsEnabled;
            }
        }

        if (_dispatcher.CheckAccess()) Apply();
        else _dispatcher.BeginInvoke(Apply);
    }

    public async Task EnableSystemNotificationsAsync()
    {
        await SystemNotifications.StartAsync();
        if (!SystemNotifications.AccessGranted && Settings.Current.SystemNotificationsEnabled)
            Settings.Set(s => s.SystemNotificationsEnabled = false, nameof(AppSettings.SystemNotificationsEnabled));
    }

    private void ApplyHotkeys()
    {
        try { Hotkeys.ApplyAll(Settings.Current); }
        catch (Exception ex) { AppPaths.Log("Регистрация горячих клавиш: " + ex.Message); }
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    public void Shutdown()
    {
        if (_shuttingDown) return;
        _shuttingDown = true;
        try { Hotkeys.Dispose(); } catch { }
        try { Focus.Stop(); } catch { }
        try { _tray?.Dispose(); } catch { }
        try { Island?.CloseForShutdown(); } catch { }
        try { Center?.CloseForShutdown(); } catch { }
        try { Media.Dispose(); } catch { }
        try { Audio.Dispose(); } catch { }
        try { SystemNotifications.Dispose(); } catch { }
        System.Windows.Application.Current.Shutdown();
    }

    public void Dispose()
    {
        try { _tray?.Dispose(); } catch { }
        try { Hotkeys.Dispose(); } catch { }
        try { Media.Dispose(); } catch { }
        try { Audio.Dispose(); } catch { }
        try { SystemNotifications.Dispose(); } catch { }
    }
}
