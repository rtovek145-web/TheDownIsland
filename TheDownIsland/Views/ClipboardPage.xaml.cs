using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TheDownIsland.Models;
using TheDownIsland.Services;
using TheDownIsland.Windows;

namespace TheDownIsland.Views;

public partial class ClipboardPage : UserControl, IRefreshablePage
{
    private readonly MainController _c;
    private bool _loading = true;
    private bool _hooked;

    public ClipboardPage(MainController controller)
    {
        _c = controller;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (!_hooked) { _hooked = true; _c.Clipboard.Changed += OnClipboardChanged; }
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
            SwEnabled.IsChecked = s.ClipboardHistoryEnabled;
            LimitSlider.Value = s.ClipboardHistoryLimit;
            LimitValue.Text = s.ClipboardHistoryLimit.ToString();
            LimitSlider.IsEnabled = s.ClipboardHistoryEnabled;
        }
        finally { _loading = false; }
        Rebuild();
    }

    private void OnClipboardChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(Rebuild)); return; }
        Rebuild();
    }

    private void Rebuild()
    {
        if (ClipList is null) return;
        ClipList.Children.Clear();
        var entries = _c.Clipboard.Entries;
        EmptyText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = entries.Count == 0 ? "Нет записей" : $"Записей: {entries.Count} из {_c.Settings.Current.ClipboardHistoryLimit}";
        foreach (var e in entries)
        {
            var entry = e;
            var card = new Border
            {
                Background = (Brush)FindResource("PanelBg2"),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var content = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 7) };
            head.Children.Add(new TextBlock
            {
                Text = entry.Kind == "Image" ? "\uEB9F" : "\uE8C8",
                FontFamily = (FontFamily)FindResource("GlyphFont"),
                FontSize = 13,
                Foreground = (Brush)FindResource("Accent"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
            head.Children.Add(new TextBlock
            {
                Text = (entry.Kind == "Image" ? "Изображение" : "Текст") + $" · {entry.CreatedAt:dd.MM.yyyy HH:mm:ss}",
                FontSize = 11.5,
                Foreground = (Brush)FindResource("MutedFg"),
                VerticalAlignment = VerticalAlignment.Center
            });
            content.Children.Add(head);

            if (entry.Kind == "Image" && !string.IsNullOrEmpty(entry.ImageFile) && File.Exists(entry.ImageFile))
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(entry.ImageFile);
                    bmp.DecodePixelHeight = 180;
                    bmp.EndInit();
                    bmp.Freeze();
                    content.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(10), Height = 120, HorizontalAlignment = HorizontalAlignment.Left,
                        Background = (Brush)FindResource("ControlBg"), ClipToBounds = true,
                        Child = new Image { Source = bmp, Stretch = Stretch.Uniform, MaxWidth = 300 }
                    });
                }
                catch { content.Children.Add(Text("Не удалось загрузить изображение", 12, "MutedFg")); }
            }
            else
            {
                var text = entry.Text;
                if (text.Length > 420) text = text[..420] + "…";
                content.Children.Add(new TextBlock
                {
                    Text = text, FontSize = 13, Foreground = (Brush)FindResource("WindowFg"),
                    TextWrapping = TextWrapping.Wrap, MaxHeight = 86, TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            grid.Children.Add(content);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
            var copy = new Button { Style = (Style)FindResource("SecondaryButton"), Content = "Копировать", Padding = new Thickness(11, 6, 11, 6), FontSize = 11.5 };
            copy.Click += (_, _) =>
            {
                bool ok = _c.Clipboard.CopyEntry(entry);
                _c.Toast(ok ? "Запись возвращена в буфер обмена" : "Не удалось скопировать запись", ok ? "\uE8C8" : "\uE7BA");
            };
            var del = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE74D", Width = 32, Height = 32, FontSize = 12, Foreground = (Brush)FindResource("Danger"), ToolTip = "Удалить запись", Margin = new Thickness(4, 0, 0, 0) };
            del.Click += (_, _) => _c.Clipboard.Remove(entry.Id);
            actions.Children.Add(copy);
            actions.Children.Add(del);
            Grid.SetColumn(actions, 1);
            grid.Children.Add(actions);

            card.Child = grid;
            ClipList.Children.Add(card);
        }
    }

    private static TextBlock Text(string text, double size, string brushKey) => new()
    {
        Text = text, FontSize = size, Foreground = (Brush)Application.Current.Resources[brushKey], TextWrapping = TextWrapping.Wrap
    };

    private void Enabled_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool on = SwEnabled.IsChecked == true;
        _c.Settings.Set(s => s.ClipboardHistoryEnabled = on, nameof(AppSettings.ClipboardHistoryEnabled));
        LimitSlider.IsEnabled = on;
    }

    private void Limit_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var v = (int)Math.Round(e.NewValue);
        LimitValue.Text = v.ToString();
        _c.Settings.Set(s => s.ClipboardHistoryLimit = v, nameof(AppSettings.ClipboardHistoryLimit));
    }

    private void Capture_Click(object sender, RoutedEventArgs e) => _c.CaptureClipboardNow();

    private void Clear_Click(object sender, RoutedEventArgs e) => _c.Clipboard.Clear();
}
