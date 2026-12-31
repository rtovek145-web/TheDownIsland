using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using TheDownIsland.Infrastructure;
using TheDownIsland.Services;

namespace TheDownIsland;

public partial class App : Application
{
    private Mutex? _mutex;
    private const string MutexName = @"Local\TheDownIsland.SingleInstance";
    private const string PipeName = "TheDownIsland.Pipe.v1";
    private MainController? _controller;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => AppPaths.Log("Необработанная ошибка: " + args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) => { AppPaths.Log("Фоновая ошибка: " + args.Exception.GetBaseException().Message); args.SetObserved(); };

        AppPaths.EnsureCreated();

        bool createdNew;
        try { _mutex = new Mutex(true, MutexName, out createdNew); }
        catch { createdNew = true; }

        if (!createdNew)
        {
            await SendShowSignalAsync();
            Shutdown(0);
            return;
        }

        StartPipeServer();

        bool firstRun = !File.Exists(AppPaths.SettingsFile);
        var settings = new SettingsService();
        ThemeManager.ApplyAppTheme(settings.Current);
        _controller = new MainController(settings);
        try
        {
            await _controller.InitializeAsync(e.Args, firstRun);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Ошибка запуска: " + ex);
            MessageBox.Show("Не удалось запустить The Down Island:\n" + ex.Message, "The Down Island",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppPaths.Log("Ошибка интерфейса: " + e.Exception);
        e.Handled = true; // приложение продолжает работу; ошибка записана в журнал
        try { _controller?.ShowTransientError("Произошла ошибка, но приложение продолжает работу. Подробности — в журнале."); } catch { }
    }

    private static async Task SendShowSignalAsync()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            await client.ConnectAsync(900);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            await writer.WriteLineAsync("SHOW");
        }
        catch { /* первичный экземпляр мог ещё не создать канал */ }
    }

    private void StartPipeServer()
    {
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync();
                    using var reader = new StreamReader(server);
                    var line = await reader.ReadLineAsync();
                    if (line == "SHOW")
                        _ = Dispatcher.BeginInvoke(new Action(() => _controller?.ShowCenter()));
                }
                catch (Exception ex)
                {
                    AppPaths.Log("Канал единственного экземпляра: " + ex.Message);
                    await Task.Delay(1000);
                }
            }
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _controller?.Shutdown(); } catch { }
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
