using System.Windows.Threading;
using TheDownIsland.Infrastructure;
using TheDownIsland.Models;

namespace TheDownIsland.Services;

/// <summary>Таймер фокусировки с сохранением состояния между перезапусками.</summary>
public sealed class FocusService
{
    private readonly DispatcherTimer _timer;
    private FocusSnapshot _state;

    public bool Running => _state.Running;
    public bool Paused => _state.Paused;
    public double TotalSeconds => _state.TotalSeconds;
    public double RemainingSeconds => _state.RemainingSeconds;
    public bool AutoQuiet => _state.AutoQuiet;
    public double Progress => TotalSeconds > 0 ? Math.Clamp(1 - RemainingSeconds / TotalSeconds, 0, 1) : 0;

    public event EventHandler? Tick;
    public event EventHandler? StateChanged;
    public event EventHandler<bool>? Completed; // аргумент — нужно ли вернуть тихий режим

    public FocusService()
    {
        _state = JsonFile.Load(AppPaths.FocusFile, () => new FocusSnapshot());
        if (_state.Running && !_state.Paused)
        {
            var left = (_state.EndUtc - DateTime.UtcNow).TotalSeconds;
            if (left <= 0) { _state = new FocusSnapshot(); JsonFile.Save(AppPaths.FocusFile, _state); }
            else _state.RemainingSeconds = left;
        }
        _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
    }

    private void OnTick()
    {
        if (!_state.Running || _state.Paused) return;
        var left = (_state.EndUtc - DateTime.UtcNow).TotalSeconds;
        _state.RemainingSeconds = Math.Max(0, left);
        Tick?.Invoke(this, EventArgs.Empty);
        if (left <= 0) Complete();
    }

    private void Complete()
    {
        var autoQuiet = _state.AutoQuiet;
        _state = new FocusSnapshot();
        JsonFile.Save(AppPaths.FocusFile, _state);
        StateChanged?.Invoke(this, EventArgs.Empty);
        Tick?.Invoke(this, EventArgs.Empty);
        Completed?.Invoke(this, autoQuiet);
    }

    public void Start(int minutes, bool autoQuiet)
    {
        minutes = Math.Clamp(minutes, 1, 240);
        _state = new FocusSnapshot
        {
            Running = true,
            Paused = false,
            EndUtc = DateTime.UtcNow.AddMinutes(minutes),
            TotalSeconds = minutes * 60,
            RemainingSeconds = minutes * 60,
            AutoQuiet = autoQuiet
        };
        SaveAndNotify();
    }

    public void Pause()
    {
        if (!_state.Running || _state.Paused) return;
        _state.RemainingSeconds = Math.Max(1, (_state.EndUtc - DateTime.UtcNow).TotalSeconds);
        _state.Paused = true;
        SaveAndNotify();
    }

    public void Resume()
    {
        if (!_state.Running || !_state.Paused) return;
        _state.EndUtc = DateTime.UtcNow.AddSeconds(Math.Max(1, _state.RemainingSeconds));
        _state.Paused = false;
        SaveAndNotify();
    }

    public void TogglePause()
    {
        if (!_state.Running) return;
        if (_state.Paused) Resume(); else Pause();
    }

    public void Stop()
    {
        if (!_state.Running) return;
        _state = new FocusSnapshot();
        SaveAndNotify();
        Tick?.Invoke(this, EventArgs.Empty);
    }

    private void SaveAndNotify()
    {
        JsonFile.Save(AppPaths.FocusFile, _state);
        StateChanged?.Invoke(this, EventArgs.Empty);
        Tick?.Invoke(this, EventArgs.Empty);
    }

    public static string Format(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(seconds)));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
    }
}
