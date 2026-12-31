using System.Windows.Forms;
using System.Windows.Interop;
using TheDownIsland.Infrastructure;
using TheDownIsland.Models;

namespace TheDownIsland.Services;

public enum HotkeyAction
{
    ToggleIsland = 100,
    PlayPause = 101,
    CommandPalette = 102,
    QuickNote = 103,
    Screenshot = 104
}

public sealed record HotkeyStatus(bool Registered, string Combination, string Error);

public sealed class HotkeyService : IDisposable
{
    private IntPtr _hwnd;
    private HwndSource? _source;
    private readonly Dictionary<HotkeyAction, HotkeyStatus> _statuses = new();

    public event EventHandler<HotkeyAction>? Pressed;
    public event EventHandler? StatusesChanged;

    public IReadOnlyDictionary<HotkeyAction, HotkeyStatus> Statuses => _statuses;

    public void Initialize(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY)
        {
            var id = wParam.ToInt32();
            if (Enum.IsDefined(typeof(HotkeyAction), id))
            {
                handled = true;
                Pressed?.Invoke(this, (HotkeyAction)id);
            }
        }
        return IntPtr.Zero;
    }

    public static string GetCombination(AppSettings s, HotkeyAction action) => action switch
    {
        HotkeyAction.ToggleIsland => s.HotkeyToggle,
        HotkeyAction.PlayPause => s.HotkeyPlayPause,
        HotkeyAction.CommandPalette => s.HotkeyCommands,
        HotkeyAction.QuickNote => s.HotkeyNote,
        HotkeyAction.Screenshot => s.HotkeyScreenshot,
        _ => ""
    };

    public (bool Ok, string Combination, uint Modifiers, uint VirtualKey) Parse(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return (false, "", 0, 0);
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return (false, "", 0, 0);
        uint mods = 0;
        var keyText = parts[^1];
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= Native.MOD_CONTROL; break;
                case "alt": mods |= Native.MOD_ALT; break;
                case "shift": mods |= Native.MOD_SHIFT; break;
                case "win": case "windows": mods |= Native.MOD_WIN; break;
                default: return (false, "", 0, 0);
            }
        }
        if (mods == 0) return (false, "", 0, 0); // глобальные сочетания без модификатора опасны
        var kc = new KeysConverter();
        Keys key;
        try
        {
            var obj = kc.ConvertFromInvariantString(keyText);
            if (obj is not Keys k) return (false, "", 0, 0);
            key = k;
        }
        catch { return (false, "", 0, 0); }
        if (key is Keys.None or Keys.ControlKey or Keys.Menu or Keys.ShiftKey or Keys.LWin or Keys.RWin or Keys.LControlKey or Keys.RControlKey or Keys.LMenu or Keys.RMenu or Keys.LShiftKey or Keys.RShiftKey)
            return (false, "", 0, 0);
        uint vk = (uint)key;
        if (vk == 0 || vk > 0xFE) return (false, "", 0, 0);

        var normalized = "";
        if ((mods & Native.MOD_CONTROL) != 0) normalized += "Ctrl+";
        if ((mods & Native.MOD_ALT) != 0) normalized += "Alt+";
        if ((mods & Native.MOD_SHIFT) != 0) normalized += "Shift+";
        if ((mods & Native.MOD_WIN) != 0) normalized += "Win+";
        normalized += keyText.Length == 1 ? keyText.ToUpperInvariant() : key switch
        {
            Keys.Space => "Space",
            Keys.Enter => "Enter",
            Keys.Tab => "Tab",
            Keys.Escape => "Esc",
            Keys.Back => "Backspace",
            Keys.Delete => "Delete",
            Keys.Insert => "Insert",
            Keys.Home => "Home",
            Keys.End => "End",
            Keys.PageUp => "PageUp",
            Keys.PageDown => "PageDown",
            Keys.Left => "Left",
            Keys.Right => "Right",
            Keys.Up => "Up",
            Keys.Down => "Down",
            _ => key.ToString()
        };
        return (true, normalized, mods | Native.MOD_NOREPEAT, vk);
    }

    public void ApplyAll(AppSettings settings)
    {
        _statuses.Clear();
        foreach (HotkeyAction action in Enum.GetValues<HotkeyAction>())
        {
            if (_hwnd != IntPtr.Zero) Native.UnregisterHotKey(_hwnd, (int)action);
            var raw = GetCombination(settings, action);
            if (string.IsNullOrWhiteSpace(raw))
            {
                _statuses[action] = new HotkeyStatus(false, "", "Отключено");
                continue;
            }
            var parsed = Parse(raw);
            if (!parsed.Ok)
            {
                _statuses[action] = new HotkeyStatus(false, raw, "Некорректная комбинация");
                continue;
            }
            bool ok = _hwnd != IntPtr.Zero && Native.RegisterHotKey(_hwnd, (int)action, parsed.Modifiers, parsed.VirtualKey);
            _statuses[action] = ok
                ? new HotkeyStatus(true, parsed.Combination, "")
                : new HotkeyStatus(false, parsed.Combination, "Занято другой программой");
        }
        StatusesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
            foreach (HotkeyAction a in Enum.GetValues<HotkeyAction>()) Native.UnregisterHotKey(_hwnd, (int)a);
        _source?.RemoveHook(WndProc);
    }
}
