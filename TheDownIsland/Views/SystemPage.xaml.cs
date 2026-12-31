using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using TheDownIsland.Infrastructure;
using TheDownIsland.Services;
using TheDownIsland.Windows;

namespace TheDownIsland.Views;

public partial class SystemPage : UserControl, IRefreshablePage
{
    private readonly MainController _c;
    private bool _loading = true;

    public SystemPage(MainController controller)
    {
        _c = controller;
        InitializeComponent();
        Loaded += (_, _) => { _loading = false; RefreshPage(); };
    }

    public void RefreshPage()
    {
        var s = _c.Settings.Current;
        _loading = true;
        try
        {
            SwAutoStart.IsChecked = s.AutoStart;
            SwStartMin.IsChecked = s.StartMinimized;
            SwShortcut.IsChecked = s.DesktopShortcut;
            DataPathBox.Text = AppPaths.DataDir;
            ShotsPathBox.Text = AppPaths.ScreenshotsDir;
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            VersionText.Text = v is null ? "Версия 1.0.0" : $"Версия {v.Major}.{v.Minor}.{v.Build}";
        }
        finally { _loading = false; }
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        bool reg = SystemIntegration.IsAutoStartRegistered();
        AutoStartState.Text = reg ? "Автозапуск зарегистрирован в Windows." : "Автозапуск не зарегистрирован.";
        ShortcutState.Text = SystemIntegration.ShortcutExists() ? "Ярлык найден на рабочем столе." : "Ярлыка на рабочем столе нет.";
    }

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not ToggleButton tb || tb.Tag is not string tag) return;
        bool v = tb.IsChecked == true;
        _c.Settings.Set(s =>
        {
            switch (tag)
            {
                case "AutoStart": s.AutoStart = v; break;
                case "StartMinimized": s.StartMinimized = v; break;
                case "DesktopShortcut": s.DesktopShortcut = v; break;
            }
        }, tag);
        RefreshStatus();
    }

    private void ResetLook_Click(object sender, RoutedEventArgs e)
    {
        _c.Settings.ResetAppearance();
        _c.Settings.ResetIslandBehavior();
        _c.Toast("Оформление и поведение сброшены", "\uE777");
        RefreshPage();
    }

    private void ResetHotkeys_Click(object sender, RoutedEventArgs e)
    {
        _c.Settings.ResetHotkeys();
        _c.Toast("Горячие клавиши сброшены", "\uE765");
    }

    private void ResetAll_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            "Сбросить все настройки к значениям по умолчанию?\n\nБудут сброшены оформление, поведение островка, уведомления, горячие клавиши, автозапуск и ярлык. Заметки, история буфера и напоминания сохранятся.",
            "The Down Island — сброс настроек", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        _c.Settings.ResetAll();
        _c.SetQuiet(false, silent: true);
        _c.Toast("Все настройки сброшены", "\uE777");
        RefreshPage();
    }

    private void OpenData_Click(object sender, RoutedEventArgs e) => SystemIntegration.OpenFolder(AppPaths.DataDir);
    private void OpenShots_Click(object sender, RoutedEventArgs e) => SystemIntegration.OpenFolder(AppPaths.ScreenshotsDir);

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (File.Exists(AppPaths.LogFile)) SystemIntegration.OpenFile(AppPaths.LogFile);
        else _c.Toast("Журнал пока пуст — ошибок не зафиксировано", "\uE946");
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show("Завершить работу The Down Island?\n\nОстровок, трей и фоновые функции будут остановлены.", "The Down Island",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes) _c.Shutdown();
    }
}
