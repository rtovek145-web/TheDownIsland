using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TheDownIsland.Infrastructure;

namespace TheDownIsland.Services;

/// <summary>Снимок выбранной области экрана. Оверлей работает в DIP, захват — в физических пикселях.</summary>
public sealed class ScreenshotService
{
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    public async Task<string?> CaptureInteractiveAsync()
    {
        var overlay = new ScreenshotOverlay();
        overlay.Show();
        overlay.Activate();
        try { SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(overlay).Handle); } catch { }
        var selection = await overlay.Selection;
        if (overlay.IsLoaded) overlay.Close();
        if (selection is null) return null;
        await Task.Delay(120); // даём композитору убрать оверлей с экрана

        var region = selection.Value;
        string path;
        try
        {
            Directory.CreateDirectory(AppPaths.ScreenshotsDir);
            path = Path.Combine(AppPaths.ScreenshotsDir, $"DownIsland_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png");
            using var full = new Bitmap(region.PhysicalWidth, region.PhysicalHeight, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(full))
            {
                g.CopyFromScreen(region.PhysicalX, region.PhysicalY, 0, 0,
                    new System.Drawing.Size(region.PhysicalWidth, region.PhysicalHeight), CopyPixelOperation.SourceCopy);
            }
            using var cropped = full.Clone(
                new System.Drawing.Rectangle(region.CropX, region.CropY, region.CropWidth, region.CropHeight),
                full.PixelFormat);
            cropped.Save(path, ImageFormat.Png);
            AppPaths.Log("Снимок сохранён: " + path);
            return path;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Не удалось сохранить снимок: " + ex.Message);
            return null;
        }
    }
}

public readonly record struct PhysicalRegion(
    int PhysicalX, int PhysicalY, int PhysicalWidth, int PhysicalHeight,
    int CropX, int CropY, int CropWidth, int CropHeight);

internal sealed class ScreenshotOverlay : Window
{
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);

    private readonly TaskCompletionSource<PhysicalRegion?> _tcs = new();
    private readonly Canvas _canvas = new();
    private readonly Border _selection;
    private readonly Border _sizeBorder;
    private readonly Border _hint;
    private readonly TextBlock _sizeLabel;
    private System.Windows.Point _start;
    private bool _dragging;
    private double _scaleX = 1, _scaleY = 1;
    private int _physX, _physY, _physW, _physH;
    private double _dipW, _dipH;

    public Task<PhysicalRegion?> Selection => _tcs.Task;

    public ScreenshotOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x66, 0, 0, 0));
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Cursor = Cursors.Cross;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SnapsToDevicePixels = true;

        _physX = GetSystemMetrics(76); _physY = GetSystemMetrics(77);
        _physW = Math.Max(1, GetSystemMetrics(78)); _physH = Math.Max(1, GetSystemMetrics(79));
        Left = SystemParameters.VirtualScreenLeft; Top = SystemParameters.VirtualScreenTop;
        _dipW = Math.Max(1, SystemParameters.VirtualScreenWidth); _dipH = Math.Max(1, SystemParameters.VirtualScreenHeight);
        Width = _dipW; Height = _dipH;
        _scaleX = _physW / _dipW; _scaleY = _physH / _dipH;

        _selection = new Border
        {
            BorderBrush = new SolidColorBrush(ThemeManager.Hex("#3CE8D4")),
            BorderThickness = new Thickness(2),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x28, 0x70, 0xF0, 0xE0)),
            Visibility = Visibility.Collapsed
        };
        _sizeLabel = new TextBlock
        {
            Foreground = System.Windows.Media.Brushes.White,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Margin = new Thickness(10, 5, 10, 5)
        };
        var sizeBorder = new Border
        {
            Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xDD, 0x0B, 0x12, 0x1A)),
            CornerRadius = new CornerRadius(8),
            Child = _sizeLabel,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        _sizeBorder = sizeBorder;
        _canvas.Children.Add(_selection);
        _canvas.Children.Add(sizeBorder);
        _hint = new Border
        {
            Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xE6, 0x0B, 0x12, 0x1A)),
            CornerRadius = new CornerRadius(22),
            Padding = new Thickness(22, 10, 22, 10),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 26, 0, 0),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = "Выделите область снимка   ·   Esc или правая кнопка — отмена",
                Foreground = System.Windows.Media.Brushes.White,
                FontSize = 14,
                FontWeight = FontWeights.Medium
            }
        };
        var root = new Grid();
        root.Children.Add(_canvas);
        root.Children.Add(_hint);
        Content = root;

        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        MouseRightButtonDown += (_, _) => Finish(null);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Finish(null); };
        Closed += (_, _) => { if (!_tcs.Task.IsCompleted) _tcs.TrySetResult(null); };
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(_canvas);
        _dragging = true;
        _selection.Visibility = Visibility.Visible;
        UpdateSelection(_start);
        CaptureMouse();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        UpdateSelection(e.GetPosition(_canvas));
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        var p = e.GetPosition(_canvas);
        var rect = MakeRect(_start, p);
        if (rect.Width < 10 || rect.Height < 10) { Finish(null); return; }

        double sx = _physX + rect.X * _scaleX, sy = _physY + rect.Y * _scaleY;
        double sw = rect.Width * _scaleX, sh = rect.Height * _scaleY;
        int px = (int)Math.Round(sx), py = (int)Math.Round(sy);
        int pw = Math.Max(1, (int)Math.Round(sw)), ph = Math.Max(1, (int)Math.Round(sh));
        px = Math.Clamp(px, _physX, _physX + _physW - 1);
        py = Math.Clamp(py, _physY, _physY + _physH - 1);
        pw = Math.Min(pw, _physX + _physW - px);
        ph = Math.Min(ph, _physY + _physH - py);
        Finish(new PhysicalRegion(_physX, _physY, _physW, _physH, px - _physX, py - _physY, pw, ph));
    }

    private void UpdateSelection(System.Windows.Point current)
    {
        var r = MakeRect(_start, current);
        Canvas.SetLeft(_selection, r.X); Canvas.SetTop(_selection, r.Y);
        _selection.Width = r.Width; _selection.Height = r.Height;
        _sizeBorder.Visibility = Visibility.Visible;
        _sizeLabel.Text = $"{(int)Math.Round(r.Width * _scaleX)} × {(int)Math.Round(r.Height * _scaleY)} px";
        double lx = Math.Min(r.X, _dipW - 150);
        double ly = r.Y > 48 ? r.Y - 38 : r.Y + 10;
        Canvas.SetLeft(_sizeBorder, Math.Max(8, lx)); Canvas.SetTop(_sizeBorder, Math.Max(4, ly));
    }

    private static Rect MakeRect(System.Windows.Point a, System.Windows.Point b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private void Finish(PhysicalRegion? result)
    {
        if (_tcs.Task.IsCompleted) return;
        _tcs.TrySetResult(result);
        Close();
    }
}
