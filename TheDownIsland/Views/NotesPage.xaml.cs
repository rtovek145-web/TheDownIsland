using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TheDownIsland.Models;
using TheDownIsland.Services;
using TheDownIsland.Windows;

namespace TheDownIsland.Views;

public partial class NotesPage : UserControl, IRefreshablePage
{
    private readonly MainController _c;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _loading = true;
    private bool _hooked;
    private bool _dirty;
    private string? _selectedId;

    public NotesPage(MainController controller)
    {
        _c = controller;
        InitializeComponent();
        _saveTimer.Tick += (_, _) => Flush();
        Loaded += (_, _) =>
        {
            if (!_hooked) { _hooked = true; _c.Notes.Changed += OnNotesChanged; }
            _loading = false;
            RefreshPage();
        };
    }

    public void RefreshPage()
    {
        if (_selectedId is null || _c.Notes.Notes.All(n => n.Id != _selectedId))
            _selectedId = _c.Notes.Notes.FirstOrDefault()?.Id;
        RefreshList();
        LoadEditor();
    }

    private NoteItem? Selected => _selectedId is null ? null : _c.Notes.Notes.FirstOrDefault(n => n.Id == _selectedId);

    private void OnNotesChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => OnNotesChanged(sender, e))); return; }
        if (_selectedId is not null && _c.Notes.Notes.All(n => n.Id != _selectedId) && !_dirty)
        {
            _selectedId = _c.Notes.Notes.FirstOrDefault()?.Id;
            LoadEditor();
        }
        RefreshList();
    }

    private void RefreshList()
    {
        if (ListPanel is null || SearchBox is null || EmptyText is null) return;
        ListPanel.Children.Clear();
        var q = (SearchBox.Text ?? "").Trim();
        var items = _c.Notes.Notes.Where(n =>
            q.Length == 0 || (n.Title?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) || (n.Text?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = _c.Notes.Notes.Count == 0 ? "Заметок пока нет. Создайте первую!" : "По запросу ничего не найдено";
        foreach (var n in items)
        {
            bool selected = n.Id == _selectedId;
            var title = string.IsNullOrWhiteSpace(n.Title) ? "Без названия" : n.Title.Trim();
            var preview = string.IsNullOrWhiteSpace(n.Text) ? "Пустая заметка" : n.Text.Replace("\r", "").Replace("\n", " ").Trim();
            var date = n.UpdatedAt.ToString("dd.MM · HH:mm");

            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)FindResource("WindowFg") });
            var pv = new TextBlock { Text = preview, FontSize = 11.5, Foreground = (Brush)FindResource("MutedFg"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
            sp.Children.Add(pv);
            sp.Children.Add(new TextBlock { Text = date, FontSize = 10.5, Foreground = (Brush)FindResource("SubtleFg"), Margin = new Thickness(0, 5, 0, 0) });

            var btn = new Button
            {
                Style = (Style)FindResource("BtnBase"),
                Content = sp,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 5),
                BorderThickness = new Thickness(selected ? 1 : 0),
                BorderBrush = (Brush)FindResource(selected ? "AccentBorder" : "PanelBorder"),
                Background = selected ? (Brush)FindResource("SelectedBg") : Brushes.Transparent,
                Tag = n.Id
            };
            btn.Click += (_, _) => SelectNote((string)btn.Tag);
            ListPanel.Children.Add(btn);
        }
    }

    private void SelectNote(string id)
    {
        if (id == _selectedId) return;
        Flush();
        _selectedId = id;
        RefreshList();
        LoadEditor();
    }

    private void LoadEditor()
    {
        var n = Selected;
        _loading = true;
        try
        {
            TitleBox.Text = n?.Title ?? "";
            EditorBox.Text = n?.Text ?? "";
            bool has = n is not null;
            TitleBox.IsEnabled = has;
            EditorBox.IsEnabled = has;
            BtnDelete.IsEnabled = has;
            MetaText.Text = has ? $"Обновлено {n!.UpdatedAt:dd.MM.yyyy в HH:mm}" : "Выберите или создайте заметку";
            SaveState.Text = has ? "Сохранено" : "";
            _dirty = false;
        }
        finally { _loading = false; }
    }

    private void Field_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        _dirty = true;
        SaveState.Text = "Изменения…";
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void Flush()
    {
        _saveTimer.Stop();
        if (!_dirty) return;
        var n = Selected;
        if (n is null) return;
        n.Title = TitleBox.Text;
        n.Text = EditorBox.Text;
        _dirty = false;
        _c.Notes.Touch(n, notify: false);
        SaveState.Text = $"Сохранено · {DateTime.Now:HH:mm:ss}";
        MetaText.Text = $"Обновлено {n.UpdatedAt:dd.MM.yyyy в HH:mm}";
        RefreshList();
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        Flush();
        var n = _c.Notes.Create("Новая заметка", "");
        _selectedId = n.Id;
        RefreshList();
        LoadEditor();
        TitleBox.Focus();
        TitleBox.SelectAll();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var n = Selected;
        if (n is null) return;
        _saveTimer.Stop();
        _dirty = false;
        _c.Notes.Delete(n.Id);
        _selectedId = _c.Notes.Notes.FirstOrDefault()?.Id;
        RefreshList();
        LoadEditor();
        _c.Toast("Заметка удалена", "\uE74D");
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) => RefreshList();
}
