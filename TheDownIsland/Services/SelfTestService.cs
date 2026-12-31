using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TheDownIsland.Infrastructure;
using TheDownIsland.Windows;

namespace TheDownIsland.Services;

/// <summary>
/// Диагностический самотест: включается переменной среды TDI_SELFTEST=&lt;папка&gt;.
/// Рендерит экраны интерфейса в PNG без зависимости от композиции рабочего стола и проверяет сохранение настроек.
/// В обычном режиме не используется.
/// </summary>
public sealed class SelfTestService
{
    private readonly MainController _c;
    private readonly string _outDir;

    public SelfTestService(MainController controller, string outDir)
    {
        _c = controller;
        _outDir = outDir;
    }

    private static void Render(FrameworkElement element, string path, Color? background = null)
    {
        element.UpdateLayout();
        int w = (int)Math.Ceiling(element.ActualWidth);
        int h = (int)Math.Ceiling(element.ActualHeight);
        if (w <= 0 || h <= 0) return;

        var visual = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            if (background is Color bg)
                dc.DrawRectangle(new SolidColorBrush(bg), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
        }
        visual.Render(dv);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(visual));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }

    private static async Task Delay(int ms) => await Task.Delay(ms);

    public async Task RunAsync()
    {
        try
        {
            Directory.CreateDirectory(_outDir);
            var island = _c.Island;
            var center = _c.Center;
            if (island?.Content is not FrameworkElement || center?.Content is not FrameworkElement)
            {
                AppPaths.Log("SELFTEST: окна не созданы");
                return;
            }

            await Delay(900);
            var desktop = Color.FromRgb(58, 70, 86);

            // Компактный островок
            Render((FrameworkElement)island.Content, Path.Combine(_outDir, "island_compact.png"), desktop);

            // Страницы центра
            string[] pages = ["overview", "appearance", "island", "media", "notes", "clipboard", "focus", "calendar", "notifications", "hotkeys", "system"];
            foreach (var page in pages)
            {
                center.NavigateTo(page);
                await Delay(480);
                Render((FrameworkElement)center.Content, Path.Combine(_outDir, $"center_{page}.png"));
            }

            // Вкладки островка
            string[] tabs = ["media", "dashboard", "notes", "quick", "clipboard", "commands"];
            foreach (var tab in tabs)
            {
                island.ShowTab(tab);
                await Delay(700);
                Render((FrameworkElement)island.Content, Path.Combine(_outDir, $"island_{tab}.png"), desktop);
            }

            // Уведомление
            _c.SendTestNotification();
            await Delay(700);
            Render((FrameworkElement)island.Content, Path.Combine(_outDir, "island_notification.png"), desktop);
            await Delay(3000);

            // Светлая тема + другой акцент
            _c.Settings.Set(s => { s.ThemeMode = "Light"; s.Accent = "Violet"; s.HoverDelayMs = 222; }, "selftest");
            await Delay(600);
            center.NavigateTo("overview");
            await Delay(500);
            Render((FrameworkElement)center.Content, Path.Combine(_outDir, "center_light_overview.png"));
            center.NavigateTo("appearance");
            await Delay(500);
            Render((FrameworkElement)center.Content, Path.Combine(_outDir, "center_light_appearance.png"));
            island.ShowTab("media");
            await Delay(700);
            Render((FrameworkElement)island.Content, Path.Combine(_outDir, "island_light_media.png"), desktop);

            AppPaths.Log("SELFTEST: готово, " + _outDir);
        }
        catch (Exception ex)
        {
            AppPaths.Log("SELFTEST ошибка: " + ex);
        }
    }
}
