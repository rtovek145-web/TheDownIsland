using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TheDownIsland.Infrastructure;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace TheDownIsland.Services;

/// <summary>Текущая системная медиасессия Windows (SMTC) + встроенный демо-режим для проверки интерфейса.</summary>
public sealed class MediaService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _poll;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private bool _initialized;
    private bool _refreshing;
    private string _lastTrackKey = "";
    private string _lastApp = "";

    // Демо-режим
    private static readonly (string Title, string Artist, string Album, int Seconds)[] DemoTracks =
    [
        ("Midnight Current", "The Down Island", "Signals from Below", 214),
        ("Low Orbit", "The Down Island", "Signals from Below", 187),
        ("Afterglow", "The Down Island", "Horizon Lines", 241),
    ];
    private int _demoIndex;
    private double _demoPosition = 42;
    private bool _demoPlaying = true;
    private BitmapSource? _demoCover;

    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string Album { get; private set; } = "";
    public string SourceApp { get; private set; } = "";
    public bool HasSession { get; private set; }
    public bool IsPlaying { get; private set; }
    public TimeSpan Position { get; private set; }
    public TimeSpan Duration { get; private set; }
    public BitmapSource? Cover { get; private set; }
    public bool DemoMode => _settings.Current.MediaDemoMode;

    public event EventHandler? Changed;
    public event EventHandler? TrackChanged;

    public MediaService(SettingsService settings)
    {
        _settings = settings;
        _dispatcher = System.Windows.Application.Current.Dispatcher;
        _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _poll.Tick += async (_, _) => await PollAsync();
        _poll.Start();
        _settings.Changed += (_, e) =>
        {
            if (e.PropertyName == nameof(_settings.Current.MediaDemoMode) || e.PropertyName is null)
                _dispatcher.BeginInvoke(async () => await ApplyDemoModeAsync());
        };
    }

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += (_, _) => _dispatcher.BeginInvoke(async () => await RefreshAsync(true));
            AppPaths.Log("Медиа: SMTC-менеджер подключён.");
        }
        catch (Exception ex)
        {
            AppPaths.Log("Медиа: SMTC недоступен — " + ex.Message);
            _manager = null;
        }
        await RefreshAsync(true);
    }

    private async Task ApplyDemoModeAsync()
    {
        if (DemoMode)
        {
            try
            {
                _demoCover ??= BitmapFrame.Create(new Uri("pack://application:,,,/Assets/logo.png", UriKind.Absolute));
            }
            catch { }
            _demoIndex = 0; _demoPosition = 42; _demoPlaying = true;
            ApplyDemo();
            RaiseChanged();
            OnTrackMaybeChanged();
        }
        else
        {
            await RefreshAsync(true);
        }
    }

    private void ApplyDemo()
    {
        var t = DemoTracks[_demoIndex];
        Title = t.Title; Artist = t.Artist; Album = t.Album;
        SourceApp = "The Down Island · Демо";
        HasSession = true; IsPlaying = _demoPlaying;
        Duration = TimeSpan.FromSeconds(t.Seconds);
        Position = TimeSpan.FromSeconds(Math.Min(_demoPosition, t.Seconds));
        Cover = _demoCover;
    }

    private async Task PollAsync()
    {
        if (DemoMode)
        {
            if (_demoPlaying)
            {
                _demoPosition += 1;
                if (_demoPosition >= DemoTracks[_demoIndex].Seconds)
                {
                    _demoIndex = (_demoIndex + 1) % DemoTracks.Length;
                    _demoPosition = 0;
                    ApplyDemo();
                    OnTrackMaybeChanged();
                }
                else
                {
                    Position = TimeSpan.FromSeconds(_demoPosition);
                }
                RaiseChanged();
            }
            return;
        }
        if (!_initialized || _manager is null) return;
        await RefreshAsync(false);
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (ReferenceEquals(_session, session)) return;
        if (_session is not null)
        {
            try
            {
                _session.MediaPropertiesChanged -= OnMediaPropsChanged;
                _session.PlaybackInfoChanged -= OnPlaybackChanged;
                _session.TimelinePropertiesChanged -= OnTimelineChanged;
            }
            catch { }
        }
        _session = session;
        if (_session is not null)
        {
            _session.MediaPropertiesChanged += OnMediaPropsChanged;
            _session.PlaybackInfoChanged += OnPlaybackChanged;
            _session.TimelinePropertiesChanged += OnTimelineChanged;
        }
    }

    private void OnMediaPropsChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
        => _dispatcher.BeginInvoke(async () => await RefreshAsync(true));
    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
        => _dispatcher.BeginInvoke(async () => await RefreshAsync(false));
    private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
        => _dispatcher.BeginInvoke(async () => await RefreshAsync(false));

    public async Task RefreshAsync(bool metadata)
    {
        if (DemoMode) { ApplyDemo(); RaiseChanged(); return; }
        if (_manager is null) return;
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var session = _manager.GetCurrentSession();
            AttachSession(session);
            if (session is null)
            {
                if (HasSession)
                {
                    HasSession = false; IsPlaying = false; Title = ""; Artist = ""; Album = ""; SourceApp = ""; Cover = null;
                    Position = TimeSpan.Zero; Duration = TimeSpan.Zero; _lastTrackKey = ""; _lastApp = "";
                    RaiseChanged();
                }
                return;
            }

            var info = session.GetPlaybackInfo();
            IsPlaying = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            HasSession = true;
            var app = session.SourceAppUserModelId ?? "";
            SourceApp = FriendlyAppName(app);
            if (!string.Equals(app, _lastApp, StringComparison.Ordinal))
            {
                _lastApp = app;
                metadata = true;
            }

            if (metadata)
            {
                try
                {
                    var props = await session.TryGetMediaPropertiesAsync();
                    if (props is not null)
                    {
                        Title = props.Title ?? "";
                        Artist = props.Artist ?? "";
                        Album = props.AlbumTitle ?? "";
                        if (props.Thumbnail is not null) Cover = await LoadThumbnailAsync(props.Thumbnail);
                        else Cover = null;
                    }
                }
                catch (Exception ex) { AppPaths.Log("Медиа: не удалось прочитать метаданные — " + ex.Message); }
            }

            try
            {
                var tl = session.GetTimelineProperties();
                Duration = tl.EndTime > tl.StartTime ? tl.EndTime - tl.StartTime : TimeSpan.Zero;
                var pos = tl.Position - tl.StartTime;
                Position = pos < TimeSpan.Zero ? TimeSpan.Zero : (Duration > TimeSpan.Zero && pos > Duration ? Duration : pos);
            }
            catch { }

            RaiseChanged();
            OnTrackMaybeChanged();
        }
        catch (Exception ex)
        {
            AppPaths.Log("Медиа: ошибка обновления — " + ex.Message);
        }
        finally { _refreshing = false; }
    }

    private static async Task<BitmapSource?> LoadThumbnailAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var stream = await reference.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 12 * 1024 * 1024) return null;
            var reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)stream.Size);
            var bytes = new byte[stream.Size];
            reader.ReadBytes(bytes);
            reader.Dispose();
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private static string FriendlyAppName(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return "Медиаплеер";
        try
        {
            var name = Path.GetFileNameWithoutExtension(appId);
            if (name.Contains('!')) name = name.Split('!').Last();
            name = name.Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
            if (name.Length == 0) return "Медиаплеер";
            return char.ToUpperInvariant(name[0]) + name[1..];
        }
        catch { return "Медиаплеер"; }
    }

    private void OnTrackMaybeChanged()
    {
        if (DemoMode) _lastTrackKey = $"{Title}|{Artist}";
        var key = $"{Title}|{Artist}|{SourceApp}";
        if (key == _lastTrackKey) return;
        var hadPrevious = !string.IsNullOrEmpty(_lastTrackKey);
        _lastTrackKey = key;
        if (HasSession && !string.IsNullOrWhiteSpace(Title)) TrackChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public async Task TogglePlayPauseAsync()
    {
        if (DemoMode)
        {
            _demoPlaying = !_demoPlaying; ApplyDemo(); RaiseChanged(); return;
        }
        if (_session is null) return;
        try
        {
            if (IsPlaying) await _session.TryPauseAsync();
            else await _session.TryPlayAsync();
            await Task.Delay(120);
            await RefreshAsync(false);
        }
        catch (Exception ex) { AppPaths.Log("Медиа: play/pause — " + ex.Message); }
    }

    public async Task NextAsync()
    {
        if (DemoMode)
        {
            _demoIndex = (_demoIndex + 1) % DemoTracks.Length; _demoPosition = 0; _demoPlaying = true;
            ApplyDemo(); RaiseChanged(); OnTrackMaybeChanged(); return;
        }
        try { if (_session is not null) await _session.TrySkipNextAsync(); await Task.Delay(150); await RefreshAsync(true); }
        catch (Exception ex) { AppPaths.Log("Медиа: next — " + ex.Message); }
    }

    public async Task PreviousAsync()
    {
        if (DemoMode)
        {
            _demoIndex = (_demoIndex - 1 + DemoTracks.Length) % DemoTracks.Length; _demoPosition = 0; _demoPlaying = true;
            ApplyDemo(); RaiseChanged(); OnTrackMaybeChanged(); return;
        }
        try { if (_session is not null) await _session.TrySkipPreviousAsync(); await Task.Delay(150); await RefreshAsync(true); }
        catch (Exception ex) { AppPaths.Log("Медиа: previous — " + ex.Message); }
    }

    public async Task SeekAsync(TimeSpan position)
    {
        if (DemoMode)
        {
            _demoPosition = Math.Clamp(position.TotalSeconds, 0, Duration.TotalSeconds);
            ApplyDemo(); RaiseChanged(); return;
        }
        try
        {
            if (_session is not null && Duration > TimeSpan.Zero)
            {
                var clamped = TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0, Duration.Ticks));
                await _session.TryChangePlaybackPositionAsync(clamped.Ticks);
                await Task.Delay(100);
                await RefreshAsync(false);
            }
        }
        catch (Exception ex) { AppPaths.Log("Медиа: seek — " + ex.Message); }
    }

    public void Dispose()
    {
        _poll.Stop();
        try
        {
            if (_session is not null)
            {
                _session.MediaPropertiesChanged -= OnMediaPropsChanged;
                _session.PlaybackInfoChanged -= OnPlaybackChanged;
                _session.TimelinePropertiesChanged -= OnTimelineChanged;
            }
            if (_manager is not null) _manager.CurrentSessionChanged -= (_, _) => { };
        }
        catch { }
    }
}
