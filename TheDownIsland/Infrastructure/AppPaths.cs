using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TheDownIsland.Infrastructure;

public static class AppPaths
{
    /// <summary>Каталог данных. Переменная TDI_DATA_DIR позволяет хранить данные в другом месте (портативный режим, тесты).</summary>
    public static string DataDir { get; } = ResolveDataDir();

    private static string ResolveDataDir()
    {
        var custom = Environment.GetEnvironmentVariable("TDI_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            try { return Path.GetFullPath(custom.Trim().Trim('"')); } catch { }
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TheDownIsland");
    }

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string NotesFile => Path.Combine(DataDir, "notes.json");
    public static string ClipboardFile => Path.Combine(DataDir, "clipboard.json");
    public static string RemindersFile => Path.Combine(DataDir, "reminders.json");
    public static string FocusFile => Path.Combine(DataDir, "focus.json");
    public static string ClipboardImagesDir => Path.Combine(DataDir, "clipboard-images");
    public static string LogFile => Path.Combine(DataDir, "app.log");

    /// <summary>Папка снимков экрана. Переменная TDI_SCREENSHOTS_DIR переопределяет расположение.</summary>
    public static string ScreenshotsDir { get; } = ResolveScreenshotsDir();

    private static string ResolveScreenshotsDir()
    {
        var custom = Environment.GetEnvironmentVariable("TDI_SCREENSHOTS_DIR");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            try { return Path.GetFullPath(custom.Trim().Trim('"')); } catch { }
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "The Down Island", "Screenshots");
    }

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(ClipboardImagesDir);
        Directory.CreateDirectory(ScreenshotsDir);
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
        }
        catch { /* журнал не должен ломать приложение */ }
    }
}

public static class JsonFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static T Load<T>(string path, Func<T> factory) where T : class
    {
        try
        {
            if (!File.Exists(path)) return factory();
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json)) return factory();
            return JsonSerializer.Deserialize<T>(json, Options) ?? factory();
        }
        catch (Exception ex)
        {
            AppPaths.Log($"Не удалось прочитать {Path.GetFileName(path)}: {ex.Message}");
            try { File.Move(path, path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); } catch { }
            return factory();
        }
    }

    public static void Save<T>(string path, T value)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
            File.Move(tmp, path, true);
        }
        catch (Exception ex)
        {
            AppPaths.Log($"Не удалось сохранить {Path.GetFileName(path)}: {ex.Message}");
        }
    }
}
