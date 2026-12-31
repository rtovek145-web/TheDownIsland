using System.Collections.ObjectModel;
using System.Windows.Threading;
using TheDownIsland.Infrastructure;
using TheDownIsland.Models;

namespace TheDownIsland.Services;

public sealed class ReminderService
{
    private readonly DispatcherTimer _timer;
    public ObservableCollection<ReminderItem> Items { get; } = new();
    public event EventHandler? Changed;
    public event EventHandler<ReminderItem>? Due;

    public ReminderService()
    {
        var loaded = JsonFile.Load(AppPaths.RemindersFile, () => new List<ReminderItem>());
        foreach (var r in loaded.Where(r => r is not null).OrderBy(r => r.Due)) Items.Add(r);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += (_, _) => CheckDue();
        _timer.Start();
        // Первую проверку отложим, чтобы подписчики успели подключиться.
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(CheckDue));
    }

    public ReminderItem Add(string title, DateTime due)
    {
        var r = new ReminderItem { Title = title.Trim(), Due = due };
        Items.Add(r);
        SortAndPersist();
        return r;
    }

    public void Delete(string id)
    {
        var r = Items.FirstOrDefault(x => x.Id == id);
        if (r is null) return;
        Items.Remove(r);
        Persist();
    }

    public void ToggleDone(string id)
    {
        var r = Items.FirstOrDefault(x => x.Id == id);
        if (r is null) return;
        r.Done = !r.Done;
        Persist();
    }

    public void Snooze(string id, int minutes)
    {
        var r = Items.FirstOrDefault(x => x.Id == id);
        if (r is null) return;
        r.Due = DateTime.Now.AddMinutes(minutes);
        r.Done = false;
        r.Notified = false;
        SortAndPersist();
    }

    public void Complete(string id) => ToggleDone(id);

    public ReminderItem? NextUpcoming()
    {
        var now = DateTime.Now;
        return Items.Where(r => !r.Done && r.Due >= now).OrderBy(r => r.Due).FirstOrDefault();
    }

    public IEnumerable<ReminderItem> ForDate(DateTime date) =>
        Items.Where(r => r.Due.Date == date.Date).OrderBy(r => r.Due);

    private void CheckDue()
    {
        var now = DateTime.Now;
        var due = Items.Where(r => !r.Done && !r.Notified && r.Due <= now).OrderBy(r => r.Due).ToList();
        if (due.Count == 0) return;
        foreach (var r in due) r.Notified = true;
        Persist();
        foreach (var r in due) Due?.Invoke(this, r);
    }

    private void SortAndPersist()
    {
        var sorted = Items.OrderBy(r => r.Done).ThenBy(r => r.Due).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            int old = Items.IndexOf(sorted[i]);
            if (old >= 0 && old != i) Items.Move(old, i);
        }
        Persist();
    }

    private void Persist()
    {
        JsonFile.Save(AppPaths.RemindersFile, Items.ToList());
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
