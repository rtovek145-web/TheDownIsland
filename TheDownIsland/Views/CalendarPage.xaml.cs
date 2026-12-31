using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TheDownIsland.Models;
using TheDownIsland.Services;
using TheDownIsland.Windows;

namespace TheDownIsland.Views;

public partial class CalendarPage : UserControl, IRefreshablePage
{
    private readonly MainController _c;
    private readonly CultureInfo _ru = CultureInfo.GetCultureInfo("ru-RU");
    private bool _hooked;

    public CalendarPage(MainController controller)
    {
        _c = controller;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (!_hooked) { _hooked = true; _c.Reminders.Changed += OnRemindersChanged; }
            RefreshPage();
        };
    }

    public void RefreshPage()
    {
        if (string.IsNullOrWhiteSpace(DateBox.Text) && string.IsNullOrWhiteSpace(TimeBox.Text))
        {
            var t = DateTime.Now.AddHours(1);
            DateBox.Text = t.ToString("dd.MM.yyyy");
            TimeBox.Text = t.ToString("HH:mm");
        }
        RebuildList();
    }

    private void OnRemindersChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(RebuildList)); return; }
        RebuildList();
    }

    private void RebuildList()
    {
        if (ListPanel is null) return;
        ListPanel.Children.Clear();
        var items = _c.Reminders.Items.ToList();
        EmptyPanel.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int active = items.Count(r => !r.Done);
        CountText.Text = items.Count == 0 ? "" : $"Активных: {active} · всего: {items.Count}";
        string? lastDate = null;
        var now = DateTime.Now;
        foreach (var r in items)
        {
            string dateLabel = r.Due.Date == now.Date ? "Сегодня" : r.Due.Date == now.Date.AddDays(1) ? "Завтра" : r.Due.ToString("dddd, d MMMM", _ru);
            if (dateLabel != lastDate)
            {
                lastDate = dateLabel;
                var header = new TextBlock
                {
                    Text = dateLabel.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("SubtleFg"), Margin = new Thickness(2, ListPanel.Children.Count == 0 ? 0 : 12, 0, 6)
                };
                ListPanel.Children.Add(header);
            }

            var card = new Border
            {
                Background = (Brush)FindResource("PanelBg2"), CornerRadius = new CornerRadius(13),
                Padding = new Thickness(12, 9, 10, 9), Margin = new Thickness(0, 0, 0, 6),
                Opacity = r.Done ? 0.62 : 1.0
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var done = new Button
            {
                Style = (Style)FindResource("IconButton"), Width = 32, Height = 32, FontSize = 13,
                Content = r.Done ? "\uE73E" : "\uE739",
                ToolTip = r.Done ? "Вернуть в активные" : "Отметить выполненным",
                Foreground = (Brush)FindResource(r.Done ? "Success" : "MutedFg"), VerticalAlignment = VerticalAlignment.Center
            };
            var id = r.Id;
            done.Click += (_, _) => _c.Reminders.ToggleDone(id);
            grid.Children.Add(done);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
            var title = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(r.Title) ? "Без названия" : r.Title, FontSize = 13.5, FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("WindowFg"), TextTrimming = TextTrimming.CharacterEllipsis
            };
            if (r.Done) title.TextDecorations = TextDecorations.Strikethrough;
            sp.Children.Add(title);
            string state = r.Done ? "выполнено" : r.Notified ? "ожидает решения" : r.Due <= now ? "просрочено" : $"через {(r.Due - now).TotalMinutes:0} мин";
            sp.Children.Add(new TextBlock
            {
                Text = $"{r.Due:HH:mm} · {state}", FontSize = 11, Foreground = (Brush)FindResource("MutedFg"), Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(sp, 1);
            grid.Children.Add(sp);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!r.Done)
            {
                var snooze = new Button { Style = (Style)FindResource("SecondaryButton"), Content = "+10 мин", Padding = new Thickness(9, 5, 9, 5), FontSize = 11, ToolTip = "Отложить напоминание на 10 минут" };
                snooze.Click += (_, _) => { _c.Reminders.Snooze(id, 10); _c.Toast("Напоминание отложено на 10 минут", "\uE823"); };
                actions.Children.Add(snooze);
            }
            var del = new Button
            {
                Style = (Style)FindResource("IconButton"), Width = 30, Height = 30, FontSize = 12, Content = "\uE74D",
                Foreground = (Brush)FindResource("Danger"), ToolTip = "Удалить напоминание", Margin = new Thickness(4, 0, 0, 0)
            };
            del.Click += (_, _) => _c.Reminders.Delete(id);
            actions.Children.Add(del);
            Grid.SetColumn(actions, 2);
            grid.Children.Add(actions);

            card.Child = grid;
            ListPanel.Children.Add(card);
        }
    }

    private void Quick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string tag) return;
        var now = DateTime.Now;
        DateTime t = tag switch
        {
            "evening" => now.Date.AddHours(18) > now ? now.Date.AddHours(18) : now.Date.AddDays(1).AddHours(18),
            "tomorrow" => now.Date.AddDays(1).AddHours(9),
            "week" => now.AddDays(7),
            _ => now.AddHours(1)
        };
        DateBox.Text = t.ToString("dd.MM.yyyy");
        TimeBox.Text = t.ToString("HH:mm");
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var title = (TitleBox.Text ?? "").Trim();
        if (title.Length == 0) { ShowError("Введите текст напоминания."); TitleBox.Focus(); return; }
        if (!DateTime.TryParseExact((DateBox.Text ?? "").Trim(), new[] { "dd.MM.yyyy", "d.M.yyyy", "dd.MM.yy", "yyyy-MM-dd", "d.M.yyyy" }, _ru, DateTimeStyles.None, out var date) &&
            !DateTime.TryParseExact((DateBox.Text ?? "").Trim(), new[] { "yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            ShowError("Не удалось разобрать дату. Используйте формат ДД.ММ.ГГГГ, например 31.12.2026.");
            DateBox.Focus();
            return;
        }
        if (!DateTime.TryParseExact((TimeBox.Text ?? "").Trim(), new[] { "HH:mm", "H:mm", "HH:mm:ss" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            ShowError("Не удалось разобрать время. Используйте формат ЧЧ:ММ, например 18:30.");
            TimeBox.Focus();
            return;
        }
        var due = date.Date + time.TimeOfDay;
        if (due <= DateTime.Now.AddSeconds(-1))
        {
            ShowError("Это время уже прошло. Выберите момент в будущем.");
            return;
        }
        _c.Reminders.Add(title, due);
        TitleBox.Text = "";
        ErrorText.Visibility = Visibility.Collapsed;
        _c.Toast($"Напоминание добавлено: {due:dd.MM в HH:mm}", "\uE823");
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
