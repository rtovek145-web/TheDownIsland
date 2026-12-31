using TheDownIsland.Infrastructure;
using TheDownIsland.Models;

namespace TheDownIsland.Services;

public sealed class SettingsChangedEventArgs : EventArgs
{
    public string? PropertyName { get; }
    public SettingsChangedEventArgs(string? propertyName) => PropertyName = propertyName;
}

public sealed class SettingsService
{
    private readonly object _gate = new();
    public AppSettings Current { get; private set; }
    public event EventHandler<SettingsChangedEventArgs>? Changed;

    public SettingsService()
    {
        Current = JsonFile.Load(AppPaths.SettingsFile, () => new AppSettings());
        Sanitize(Current);
    }

    public static void Sanitize(AppSettings s)
    {
        s.Scale = Math.Clamp(s.Scale, 80, 140);
        s.Opacity = Math.Clamp(s.Opacity, 60, 100);
        s.CornerRadius = Math.Clamp(s.CornerRadius, 16, 32);
        s.BackgroundIntensity = Math.Clamp(s.BackgroundIntensity, 0, 100);
        s.HoverDelayMs = Math.Clamp(s.HoverDelayMs, 0, 800);
        s.AutoCollapseMs = Math.Clamp(s.AutoCollapseMs, 100, 2500);
        s.NotificationSeconds = Math.Clamp(s.NotificationSeconds, 3, 20);
        s.ClipboardHistoryLimit = Math.Clamp(s.ClipboardHistoryLimit, 5, 100);
        s.FocusMinutes = Math.Clamp(s.FocusMinutes, 5, 120);
        s.WaveSensitivity = Math.Clamp(s.WaveSensitivity, 0, 2);
        if (s.ThemeMode is not ("Dark" or "Light" or "System")) s.ThemeMode = "Dark";
        if (s.Material is not ("Graphite" or "Glass" or "Frost" or "Ceramic")) s.Material = "Graphite";
        if (s.BackgroundEffect is not ("None" or "Aurora" or "Rain" or "Waves")) s.BackgroundEffect = "Aurora";
        if (s.ClickAction is not ("Pin" or "OpenCenter")) s.ClickAction = "Pin";
        if (s.Dock is not ("Center" or "Left" or "Right")) s.Dock = "Center";
        s.OffsetY = Math.Clamp(s.OffsetY, 2, 500);
    }

    public void Set(Action<AppSettings> change, string? propertyName = null)
    {
        lock (_gate)
        {
            change(Current);
            Sanitize(Current);
            JsonFile.Save(AppPaths.SettingsFile, Current);
        }
        Changed?.Invoke(this, new SettingsChangedEventArgs(propertyName));
    }

    public void ResetAll()
    {
        lock (_gate)
        {
            Current = new AppSettings();
            JsonFile.Save(AppPaths.SettingsFile, Current);
        }
        Changed?.Invoke(this, new SettingsChangedEventArgs(null));
    }

    public void ResetAppearance()
    {
        Set(s =>
        {
            var d = new AppSettings();
            s.ThemeMode = d.ThemeMode; s.Accent = d.Accent; s.Material = d.Material;
            s.BackgroundEffect = d.BackgroundEffect; s.Opacity = d.Opacity; s.CornerRadius = d.CornerRadius;
            s.Scale = d.Scale; s.BackgroundIntensity = d.BackgroundIntensity; s.Outline = d.Outline;
            s.ReduceMotion = d.ReduceMotion; s.StartupAnimation = d.StartupAnimation;
        }, "appearance");
    }

    public void ResetIslandBehavior()
    {
        Set(s =>
        {
            var d = new AppSettings();
            s.AlwaysOnTop = d.AlwaysOnTop; s.HideWhenIdle = d.HideWhenIdle; s.HideInFullscreen = d.HideInFullscreen;
            s.ExpandOnHover = d.ExpandOnHover; s.ClickAction = d.ClickAction; s.HoverDelayMs = d.HoverDelayMs;
            s.AutoCollapseMs = d.AutoCollapseMs; s.OffsetX = d.OffsetX; s.OffsetY = d.OffsetY; s.Dock = d.Dock;
            s.ModuleMedia = d.ModuleMedia; s.ModuleDashboard = d.ModuleDashboard; s.ModuleNotes = d.ModuleNotes;
            s.ModuleQuick = d.ModuleQuick; s.ModuleClipboard = d.ModuleClipboard; s.ModuleCommands = d.ModuleCommands;
        }, "island");
    }

    public void ResetHotkeys()
    {
        Set(s =>
        {
            var d = new AppSettings();
            s.HotkeyToggle = d.HotkeyToggle; s.HotkeyPlayPause = d.HotkeyPlayPause; s.HotkeyCommands = d.HotkeyCommands;
            s.HotkeyNote = d.HotkeyNote; s.HotkeyScreenshot = d.HotkeyScreenshot;
        }, "hotkeys");
    }
}
