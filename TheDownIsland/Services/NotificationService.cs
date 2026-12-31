using System.Windows.Threading;
using TheDownIsland.Infrastructure;
using TheDownIsland.Models;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace TheDownIsland.Services;

public enum IslandNotificationAction
{
    None,
    OpenCenter,
    OpenFolder,
    OpenFile,
    SnoozeReminder,
    CompleteReminder,
    OpenNotes,
    OpenCalendar
}

public sealed class IslandNotification
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Source { get; set; } = "The Down Island";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Glyph { get; set; } = "\uE7E7";
    public string AccentHex { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public string ActionLabel { get; set; } = "";
    public IslandNotificationAction Action { get; set; } = IslandNotificationAction.None;
    public string ActionArg { get; set; } = "";
    public string ActionLabel2 { get; set; } = "";
    public IslandNotificationAction Action2 { get; set; } = IslandNotificationAction.None;
    public string ActionArg2 { get; set; } = "";
    public bool Critical { get; set; } = false;
    /// <summary>Показывать, даже если включён тихий режим (прямой ответ на действие пользователя).&lt;/summary>
    public bool BypassQuiet { get; set; } = false;
}

/// <summary>Внутренние уведомления приложения (события, напоминания, тест).</summary>
public sealed class NotificationService
{
    public event EventHandler<IslandNotification>? Requested;
    public void Raise(IslandNotification n) => Requested?.Invoke(this, n);
}

/// <summary>Мост к системному журналу уведомлений Windows (UserNotificationListener).</summary>
public sealed class SystemNotificationListener : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _poll;
    private readonly HashSet<uint> _seen = new();
    private bool _primed;
    private bool _busy;

    public bool Listening { get; private set; }
    public bool AccessGranted { get; private set; }
    public string StatusText { get; private set; } = "Не подключено";
    public event EventHandler<string>? StatusChanged;
    public event EventHandler<(string App, string Title, string Body)>? NotificationArrived;

    public SystemNotificationListener()
    {
        _dispatcher = System.Windows.Application.Current.Dispatcher;
        _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _poll.Tick += async (_, _) => await PollAsync();
    }

    /// <summary>Вызывается из настроек: запрашивает доступ и запускает наблюдение.</summary>
    public async Task<bool> RequestAccessAndStartAsync()
    {
        try
        {
            var access = await UserNotificationListener.Current.RequestAccessAsync();
            AccessGranted = access == UserNotificationListenerAccessStatus.Allowed;
            if (!AccessGranted)
            {
                Listening = false;
                _poll.Stop();
                SetStatus(access == UserNotificationListenerAccessStatus.Denied
                    ? "Доступ запрещён в параметрах Windows"
                    : "Разрешение не выдано");
                return false;
            }
            await StartAsync();
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Системные уведомления: " + ex.Message);
            AccessGranted = false;
            Listening = false;
            SetStatus("Системный журнал недоступен");
            return false;
        }
    }

    public async Task StartAsync()
    {
        try
        {
            var access = await UserNotificationListener.Current.RequestAccessAsync();
            AccessGranted = access == UserNotificationListenerAccessStatus.Allowed;
            if (!AccessGranted)
            {
                Listening = false;
                SetStatus(access == UserNotificationListenerAccessStatus.Denied ? "Доступ запрещён" : "Нет разрешения");
                return;
            }
            _seen.Clear();
            _primed = false;
            await PrimeAsync();
            Listening = true;
            _poll.Start();
            SetStatus("Подключено · слушаем уведомления Windows");
        }
        catch (Exception ex)
        {
            AppPaths.Log("Системные уведомления: " + ex.Message);
            Listening = false;
            AccessGranted = false;
            SetStatus("Системный журнал недоступен");
        }
    }

    public void Stop()
    {
        _poll.Stop();
        Listening = false;
        SetStatus("Не подключено");
    }

    private static string TryGetNotificationText(object? notification, int index)
    {
        try
        {
            if (notification is null) return "";
            var visual = notification.GetType().GetProperty("Visual")?.GetValue(notification);
            if (visual is null) return "";
            object? binding = visual.GetType().GetProperty("Binding")?.GetValue(visual);
            if (binding is null && visual.GetType().GetProperty("Bindings")?.GetValue(visual) is System.Collections.IEnumerable list)
            {
                foreach (var b in list) { binding = b; break; }
            }
            if (binding is null) return "";
            var elem = binding.GetType().GetMethod("GetTextElement", new[] { typeof(int) })?.Invoke(binding, new object[] { index });
            return elem?.GetType().GetProperty("Text")?.GetValue(elem) as string ?? "";
        }
        catch { return ""; }
    }

    private async Task PrimeAsync()
    {
        var items = await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast);
        foreach (var n in items) _seen.Add(n.Id);
        _primed = true;
    }

    private async Task PollAsync()
    {
        if (_busy || !Listening) return;
        _busy = true;
        try
        {
            var items = await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast);
            if (!_primed) { foreach (var n in items) _seen.Add(n.Id); _primed = true; return; }
            foreach (var n in items.OrderBy(n => n.CreationTime))
            {
                if (_seen.Contains(n.Id)) continue;
                _seen.Add(n.Id);
                var app = "Уведомление";
                var title = ""; var body = "";
                try { app = n.AppInfo?.DisplayInfo?.DisplayName ?? app; } catch { }
                title = TryGetNotificationText(n.Notification, 0);
                body = TryGetNotificationText(n.Notification, 1);
                if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(body)) continue;
                _ = _dispatcher.BeginInvoke(() => NotificationArrived?.Invoke(this, (app, title, body)));
            }
            // Не позволяем множеству расти бесконечно.
            if (_seen.Count > 500)
            {
                _seen.Clear();
                foreach (var n in items) _seen.Add(n.Id);
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Системные уведомления: ошибка опроса — " + ex.Message);
            Listening = false;
            _poll.Stop();
            SetStatus("Связь с журналом потеряна");
        }
        finally { _busy = false; }
    }

    private void SetStatus(string text)
    {
        StatusText = text;
        StatusChanged?.Invoke(this, text);
    }

    public void Dispose() => _poll.Stop();
}
