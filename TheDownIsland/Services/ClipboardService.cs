using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TheDownIsland.Infrastructure;
using TheDownIsland.Models;

namespace TheDownIsland.Services;

/// <summary>История буфера обмена: текст и изображения, с восстановлением при копировании.</summary>
public sealed class ClipboardService
{
    private readonly SettingsService _settings;
    private readonly DispatcherTimer _timer;
    private uint _lastSeq;
    private bool _busy;

    public ObservableCollection<ClipboardEntry> Entries { get; } = new();
    public event EventHandler<ClipboardEntry>? EntryAdded;
    public event EventHandler? Changed;

    public ClipboardService(SettingsService settings)
    {
        _settings = settings;
        _lastSeq = Native.GetClipboardSequenceNumber();
        var loaded = JsonFile.Load(AppPaths.ClipboardFile, () => new List<ClipboardEntry>());
        foreach (var e in loaded.Where(e => e is not null).Take(Math.Max(5, settings.Current.ClipboardHistoryLimit))) Entries.Add(e);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(650) };
        _timer.Tick += (_, _) => PollClipboard();
        _timer.Start();
    }

    private void PollClipboard()
    {
        if (!_settings.Current.ClipboardHistoryEnabled)
        {
            _lastSeq = Native.GetClipboardSequenceNumber();
            return;
        }
        var seq = Native.GetClipboardSequenceNumber();
        if (seq == _lastSeq) return;
        _lastSeq = seq;
        if (_busy) return;
        _busy = true;
        try { CaptureClipboard(silentIfDuplicate: true); }
        catch (Exception ex) { AppPaths.Log("Буфер обмена: " + ex.Message); }
        finally { _busy = false; }
    }

    /// <summary>Добавляет текущее содержимое буфера в историю (в том числе повторно).</summary>
    public bool CaptureCurrent()
    {
        try
        {
            var added = CaptureClipboard(silentIfDuplicate: false);
            _lastSeq = Native.GetClipboardSequenceNumber();
            return added;
        }
        catch (Exception ex) { AppPaths.Log("Буфер обмена: " + ex.Message); return false; }
    }

    private bool CaptureClipboard(bool silentIfDuplicate)
    {
        string? text = null;
        try
        {
            if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
                text = Clipboard.GetText(TextDataFormat.UnicodeText);
        }
        catch { /* буфер занят другим приложением — попробуем в следующий раз */ return false; }

        if (!string.IsNullOrWhiteSpace(text))
        {
            text = text.Replace("\r\n", "\n").Trim();
            if (text.Length > 20000) text = text[..20000] + "\n…";
            if (silentIfDuplicate && Entries.Count > 0 && Entries[0].Kind == "Text" && Entries[0].Text == text) return false;
            var existing = Entries.FirstOrDefault(e => e.Kind == "Text" && e.Text == text);
            if (existing is not null) Entries.Remove(existing);
            var entry = new ClipboardEntry { Kind = "Text", Text = text };
            Entries.Insert(0, entry);
            Trim();
            PersistAndNotify(entry);
            return true;
        }

        try
        {
            if (Clipboard.ContainsImage())
            {
                var img = Clipboard.GetImage();
                if (img is null) return false;
                var file = Path.Combine(AppPaths.ClipboardImagesDir, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png");
                Directory.CreateDirectory(AppPaths.ClipboardImagesDir);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(img));
                using (var fs = File.Create(file)) encoder.Save(fs);
                if (silentIfDuplicate && Entries.Count > 0 && Entries[0].Kind == "Image" && Entries[0].ImageFile == file)
                {
                    try { File.Delete(file); } catch { }
                    return false;
                }
                var entry = new ClipboardEntry { Kind = "Image", Text = "Изображение", ImageFile = file };
                Entries.Insert(0, entry);
                Trim();
                PersistAndNotify(entry);
                return true;
            }
        }
        catch (Exception ex) { AppPaths.Log("Буфер обмена (изображение): " + ex.Message); }
        return false;
    }

    private void Trim()
    {
        var limit = Math.Max(5, _settings.Current.ClipboardHistoryLimit);
        while (Entries.Count > limit)
        {
            var removed = Entries[^1];
            Entries.RemoveAt(Entries.Count - 1);
            DeleteImageFile(removed);
        }
    }

    private void PersistAndNotify(ClipboardEntry entry)
    {
        JsonFile.Save(AppPaths.ClipboardFile, Entries.ToList());
        Changed?.Invoke(this, EventArgs.Empty);
        EntryAdded?.Invoke(this, entry);
    }

    public bool CopyEntry(ClipboardEntry entry)
    {
        try
        {
            if (entry.Kind == "Image" && !string.IsNullOrEmpty(entry.ImageFile) && File.Exists(entry.ImageFile))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(entry.ImageFile);
                bmp.EndInit();
                bmp.Freeze();
                Clipboard.SetImage(bmp);
            }
            else if (!string.IsNullOrEmpty(entry.Text))
            {
                Clipboard.SetText(entry.Text);
            }
            else return false;
            _lastSeq = Native.GetClipboardSequenceNumber();
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Буфер обмена: не удалось скопировать — " + ex.Message);
            return false;
        }
    }

    public void Remove(string id)
    {
        var e = Entries.FirstOrDefault(x => x.Id == id);
        if (e is null) return;
        Entries.Remove(e);
        DeleteImageFile(e);
        JsonFile.Save(AppPaths.ClipboardFile, Entries.ToList());
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        foreach (var e in Entries) DeleteImageFile(e);
        Entries.Clear();
        JsonFile.Save(AppPaths.ClipboardFile, Entries.ToList());
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static void DeleteImageFile(ClipboardEntry e)
    {
        if (e.Kind != "Image" || string.IsNullOrEmpty(e.ImageFile)) return;
        try { if (File.Exists(e.ImageFile)) File.Delete(e.ImageFile); } catch { }
    }
}
