using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;
using TheDownIsland.Infrastructure;

namespace TheDownIsland.Services;

public static class SystemIntegration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "TheDownIsland";

    public static string ExecutablePath
    {
        get
        {
            try { return Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? ""; }
            catch { return ""; }
        }
    }

    public static bool SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null) return false;
            if (enabled)
            {
                var exe = ExecutablePath;
                if (string.IsNullOrEmpty(exe)) return false;
                key.SetValue(RunValue, $"\"{exe}\" --autostart");
            }
            else
            {
                key.DeleteValue(RunValue, throwOnMissingValue: false);
            }
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Автозапуск: " + ex.Message);
            return false;
        }
    }

    public static bool IsAutoStartRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch { return false; }
    }

    public static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "The Down Island.lnk");

    public static bool SetDesktopShortcut(bool enabled)
    {
        try
        {
            var path = ShortcutPath;
            if (!enabled)
            {
                if (File.Exists(path)) File.Delete(path);
                return true;
            }
            var exe = ExecutablePath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return false;
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return false;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = exe;
            link.WorkingDirectory = Path.GetDirectoryName(exe) ?? "";
            link.Description = "The Down Island — динамический островок";
            link.IconLocation = exe + ",0";
            link.Arguments = "";
            link.Save();
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Ярлык: " + ex.Message);
            return false;
        }
    }

    public static bool ShortcutExists() => File.Exists(ShortcutPath);

    public static void OpenFolder(string path)
    {
        try
        {
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { AppPaths.Log("Не удалось открыть папку: " + ex.Message); }
    }

    public static void RevealFile(string path)
    {
        try
        {
            if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else OpenFolder(Path.GetDirectoryName(path) ?? AppPaths.DataDir);
        }
        catch { }
    }

    public static void OpenFile(string path)
    {
        try
        {
            if (File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { AppPaths.Log("Не удалось открыть файл: " + ex.Message); }
    }
}
