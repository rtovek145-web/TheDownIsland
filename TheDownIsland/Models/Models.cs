namespace TheDownIsland.Models;

/// <summary>Постоянные настройки приложения. Хранятся в %APPDATA%\TheDownIsland\settings.json.</summary>
public sealed class AppSettings
{
    // Общее и поведение
    public bool AutoStart { get; set; } = false;
    public bool StartMinimized { get; set; } = true;
    public bool DesktopShortcut { get; set; } = false;
    public bool AutoUpdateShortcut { get; set; } = true;

    // Оформление
    public string ThemeMode { get; set; } = "Dark";       // Dark | Light | System
    public string Accent { get; set; } = "Cyan";          // Cyan | Violet | Amber | Emerald | Rose | Sky
    public string Material { get; set; } = "Graphite";    // Graphite | Glass | Frost | Ceramic
    public string BackgroundEffect { get; set; } = "Aurora"; // None | Aurora | Rain | Waves
    public double Opacity { get; set; } = 94;             // 60..100
    public double CornerRadius { get; set; } = 24;        // 16..32
    public double Scale { get; set; } = 100;              // 80..140
    public double BackgroundIntensity { get; set; } = 60; // 0..100
    public bool Outline { get; set; } = false;
    public bool ReduceMotion { get; set; } = false;
    public bool StartupAnimation { get; set; } = true;

    // Островок
    public bool AlwaysOnTop { get; set; } = true;
    public bool HideWhenIdle { get; set; } = false;
    public bool HideInFullscreen { get; set; } = false;
    public bool ExpandOnHover { get; set; } = true;
    public string ClickAction { get; set; } = "Pin";      // Pin | OpenCenter
    public int HoverDelayMs { get; set; } = 30;           // 0..600
    public int AutoCollapseMs { get; set; } = 160;        // 100..2000
    public double OffsetX { get; set; } = 0;              // смещение от центра экрана
    public double OffsetY { get; set; } = 6;              // отступ от верхнего края
    public string Dock { get; set; } = "Center";          // Center | Left | Right

    // Видимые модули островка
    public bool ModuleMedia { get; set; } = true;
    public bool ModuleDashboard { get; set; } = true;
    public bool ModuleNotes { get; set; } = true;
    public bool ModuleQuick { get; set; } = true;
    public bool ModuleClipboard { get; set; } = true;
    public bool ModuleCommands { get; set; } = true;

    // Медиа
    public bool MusicWaveform { get; set; } = true;
    public int WaveSensitivity { get; set; } = 1;         // 0..2
    public bool ExpandOnTrackChange { get; set; } = false;
    public bool MediaDemoMode { get; set; } = false;

    // Уведомления
    public double NotificationSeconds { get; set; } = 5;  // 3..15
    public bool NotificationSound { get; set; } = true;
    public bool HideNotificationText { get; set; } = false;
    public bool NotifyTrackChange { get; set; } = false;
    public bool NotifyScreenshot { get; set; } = true;
    public bool NotifyClipboard { get; set; } = false;
    public bool NotifyFocus { get; set; } = true;
    public bool NotifyReminders { get; set; } = true;
    public bool SystemNotificationsEnabled { get; set; } = true;
    public bool SystemNotificationsAllowed { get; set; } = false;

    // Буфер обмена
    public bool ClipboardHistoryEnabled { get; set; } = true;
    public int ClipboardHistoryLimit { get; set; } = 40;  // 10..100

    // Фокус
    public int FocusMinutes { get; set; } = 25;           // 5..120
    public bool FocusQuietMode { get; set; } = true;

    // Горячие клавиши
    public string HotkeyToggle { get; set; } = "Ctrl+Alt+I";
    public string HotkeyPlayPause { get; set; } = "Ctrl+Alt+Space";
    public string HotkeyCommands { get; set; } = "Ctrl+Alt+K";
    public string HotkeyNote { get; set; } = "Ctrl+Alt+N";
    public string HotkeyScreenshot { get; set; } = "Ctrl+Alt+S";

    public AppSettings Clone()
    {
        return (AppSettings)MemberwiseClone();
    }
}

public sealed class NoteItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

public sealed class ClipboardEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "Text"; // Text | Image
    public string Text { get; set; } = "";
    public string? ImageFile { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public sealed class ReminderItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public DateTime Due { get; set; } = DateTime.Now.AddHours(1);
    public bool Done { get; set; }
    public bool Notified { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public sealed class FocusSnapshot
{
    public bool Running { get; set; }
    public bool Paused { get; set; }
    public DateTime EndUtc { get; set; }
    public double TotalSeconds { get; set; }
    public double RemainingSeconds { get; set; }
    public bool AutoQuiet { get; set; }
}
