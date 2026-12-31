using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TheDownIsland.Models;
using TheDownIsland.Services;
using TheDownIsland.Windows;

namespace TheDownIsland.Views;

public partial class HotkeysPage : UserControl, IRefreshablePage
{
    private readonly MainController _c;

    public HotkeysPage(MainController controller)
    {
        _c = controller;
        InitializeComponent();
        Loaded += (_, _) => RefreshPage();
    }

    private IEnumerable<(HotkeyAction Action, TextBox Box, TextBlock Status, Func<AppSettings, string> Get, Action<AppSettings, string> Set)> Rows()
    {
        yield return (HotkeyAction.ToggleIsland, BoxToggle, StToggle, s => s.HotkeyToggle, (s, v) => s.HotkeyToggle = v);
        yield return (HotkeyAction.PlayPause, BoxPlayPause, StPlayPause, s => s.HotkeyPlayPause, (s, v) => s.HotkeyPlayPause = v);
        yield return (HotkeyAction.CommandPalette, BoxCommands, StCommands, s => s.HotkeyCommands, (s, v) => s.HotkeyCommands = v);
        yield return (HotkeyAction.QuickNote, BoxNote, StNote, s => s.HotkeyNote, (s, v) => s.HotkeyNote = v);
        yield return (HotkeyAction.Screenshot, BoxScreenshot, StScreenshot, s => s.HotkeyScreenshot, (s, v) => s.HotkeyScreenshot = v);
    }

    public void RefreshPage()
    {
        var s = _c.Settings.Current;
        var success = (Brush)FindResource("Success");
        var danger = (Brush)FindResource("Danger");
        var muted = (Brush)FindResource("SubtleFg");
        foreach (var row in Rows())
        {
            row.Box.Text = row.Get(s);
            if (_c.Hotkeys.Statuses.TryGetValue(row.Action, out var st))
            {
                if (st.Registered) { row.Status.Text = "Активно"; row.Status.Foreground = success; }
                else if (string.IsNullOrWhiteSpace(st.Combination)) { row.Status.Text = "Отключено"; row.Status.Foreground = muted; }
                else { row.Status.Text = st.Error; row.Status.Foreground = danger; }
            }
            else
            {
                row.Status.Text = "Не зарегистрировано";
                row.Status.Foreground = muted;
            }
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        var rows = Rows().ToList();
        var valid = new List<(HotkeyAction Action, string Combo)>();
        var invalid = new List<(TextBox Box, TextBlock Status, string Raw, string Message)>();
        foreach (var row in rows)
        {
            var raw = (row.Box.Text ?? "").Trim();
            if (raw.Length == 0) { valid.Add((row.Action, "")); continue; }
            var parsed = _c.Hotkeys.Parse(raw);
            if (!parsed.Ok) { invalid.Add((row.Box, row.Status, raw, "Некорректная комбинация")); continue; }
            valid.Add((row.Action, parsed.Combination));
        }
        // Проверяем дубликаты среди введённых сочетаний.
        var dup = valid.Where(v => v.Combo.Length > 0).GroupBy(v => v.Combo, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var v = valid.FirstOrDefault(x => x.Action == row.Action);
            if (!string.IsNullOrEmpty(v.Combo) && dup.Contains(v.Combo) && !invalid.Any(i => i.Box == row.Box))
                invalid.Add((row.Box, row.Status, row.Box.Text ?? "", "Сочетание повторяется"));
        }

        _c.Settings.Set(s =>
        {
            foreach (var row in rows)
            {
                if (invalid.Any(i => i.Box == row.Box)) continue;
                var v = valid.FirstOrDefault(x => x.Action == row.Action);
                if (v.Combo is not null) row.Set(s, v.Combo);
            }
        }, "hotkeys");

        RefreshPage();
        var danger = (Brush)FindResource("Danger");
        foreach (var bad in invalid)
        {
            bad.Box.Text = bad.Raw;
            bad.Status.Text = bad.Message;
            bad.Status.Foreground = danger;
        }
        if (invalid.Count == 0)
        {
            bool allOk = rows.All(r => { _c.Hotkeys.Statuses.TryGetValue(r.Action, out var st); return string.IsNullOrWhiteSpace(r.Box.Text) || (st?.Registered ?? false); });
            if (allOk) _c.Toast("Горячие клавиши применены", "\uE765");
            else _c.Toast("Часть сочетаний не удалось зарегистрировать — проверьте статусы", "\uE7BA");
        }
        else _c.Toast("Проверьте выделенные сочетания", "\uE7BA");
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _c.Settings.ResetHotkeys();
        _c.Toast("Горячие клавиши сброшены по умолчанию", "\uE765");
        RefreshPage();
    }
}
