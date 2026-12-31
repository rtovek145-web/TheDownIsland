using NAudio.CoreAudioApi;

namespace TheDownIsland.Services;

/// <summary>Системная громкость и mute через Core Audio (NAudio).</summary>
public sealed class AudioService : IDisposable
{
    private readonly object _gate = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    public bool Available { get; private set; }
    public event EventHandler? Changed;

    public AudioService()
    {
        TryInit();
    }

    private void TryInit()
    {
        try
        {
            _enumerator = new MMDeviceEnumerator();
            _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            Available = true;
        }
        catch
        {
            Available = false;
            _device = null;
        }
    }

    private bool EnsureDevice()
    {
        lock (_gate)
        {
            if (_device is not null) return true;
            TryInit();
            return _device is not null;
        }
    }

    public double Volume
    {
        get
        {
            try
            {
                if (!EnsureDevice()) return 0;
                lock (_gate) return Math.Clamp(_device!.AudioEndpointVolume.MasterVolumeLevelScalar, 0, 1);
            }
            catch { return 0; }
        }
    }

    public bool Muted
    {
        get
        {
            try
            {
                if (!EnsureDevice()) return false;
                lock (_gate) return _device!.AudioEndpointVolume.Mute;
            }
            catch { return false; }
        }
    }

    public void SetVolume(double value)
    {
        try
        {
            if (!EnsureDevice()) return;
            lock (_gate)
            {
                _device!.AudioEndpointVolume.MasterVolumeLevelScalar = (float)Math.Clamp(value, 0, 1);
                if (_device.AudioEndpointVolume.Mute && value > 0) _device.AudioEndpointVolume.Mute = false;
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch { }
    }

    public void ToggleMute()
    {
        try
        {
            if (!EnsureDevice()) return;
            lock (_gate) _device!.AudioEndpointVolume.Mute = !_device.AudioEndpointVolume.Mute;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch { }
    }

    public void SetMuted(bool muted)
    {
        try
        {
            if (!EnsureDevice()) return;
            lock (_gate) _device!.AudioEndpointVolume.Mute = muted;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch { }
    }

    public void Dispose()
    {
        try { _device?.Dispose(); } catch { }
        try { _enumerator?.Dispose(); } catch { }
        _device = null;
        _enumerator = null;
    }
}
