using System.Collections.ObjectModel;
using TheDownIsland.Infrastructure;
using TheDownIsland.Models;

namespace TheDownIsland.Services;

public sealed class NotesService
{
    public ObservableCollection<NoteItem> Notes { get; } = new();
    public event EventHandler? Changed;

    public NotesService()
    {
        var loaded = JsonFile.Load(AppPaths.NotesFile, () => new List<NoteItem>());
        foreach (var n in loaded.Where(n => n is not null).OrderByDescending(n => n.UpdatedAt)) Notes.Add(n);
        if (Notes.Count == 0)
        {
            Notes.Add(new NoteItem
            {
                Title = "Добро пожаловать",
                Text = "Это ваша первая заметка в The Down Island.\n\n" +
                       "• Нажмите «+ Новая», чтобы создать заметку.\n" +
                       "• Текст сохраняется автоматически при вводе.\n" +
                       "• Эти же заметки доступны в островке — наведите на него и выберите вкладку с карандашом.\n\n" +
                       "Приятной работы!"
            });
            Persist();
        }
    }

    public NoteItem Create(string title = "", string text = "")
    {
        var n = new NoteItem { Title = title, Text = text, UpdatedAt = DateTime.Now };
        Notes.Insert(0, n);
        Persist();
        return n;
    }

    public void Delete(string id)
    {
        var n = Notes.FirstOrDefault(x => x.Id == id);
        if (n is null) return;
        Notes.Remove(n);
        Persist();
    }

    /// <summary>Сохраняет изменённую заметку и уведомляет подписчиков.</summary>
    public void Touch(NoteItem note, bool notify = true)
    {
        note.UpdatedAt = DateTime.Now;
        Persist();
        if (notify) Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Persist()
    {
        JsonFile.Save(AppPaths.NotesFile, Notes.ToList());
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
