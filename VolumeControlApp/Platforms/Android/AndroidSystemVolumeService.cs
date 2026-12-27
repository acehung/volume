using Android.Content;
using Android.Media;
using VolumeControlApp.Services;
using Application = Android.App.Application;
using Stream = Android.Media.Stream;

namespace VolumeControlApp.Platforms.Android;

/// <summary>The phone's media volume: what the knob turns and what the volume keys change.</summary>
public sealed class AndroidSystemVolumeService : ISystemVolumeService
{
    // Sent by every Android version, although only the ringer action has a public constant.
    private const string VolumeAction = "android.media.VOLUME_CHANGED_ACTION", MuteAction = "android.media.STREAM_MUTE_CHANGED_ACTION";
    private const string StreamExtra = "android.media.EXTRA_VOLUME_STREAM_TYPE";
    private readonly AudioManager? _audio = Application.Context.GetSystemService(Context.AudioService) as AudioManager;
    private readonly int _max;
    private readonly Receiver _receiver;
    private double _requested = -1; // Android has few steps; the exact value asked for is kept so the knob does not jump back
    private int _index;

    public AndroidSystemVolumeService()
    {
        _max = _audio?.GetStreamMaxVolume(Stream.Music) ?? 0;
        IsAvailable = _max > 0 && _audio?.IsVolumeFixed == false;
        _index = ReadIndex();
        _receiver = new(this);
        if (!IsAvailable) return;
        using var filter = new IntentFilter(VolumeAction);
        filter.AddAction(MuteAction);
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) Application.Context.RegisterReceiver(_receiver, filter, ReceiverFlags.NotExported);
        else Application.Context.RegisterReceiver(_receiver, filter);
    }

    public event EventHandler? VolumeChanged;
    public bool IsAvailable { get; }
    public double MinimumStep => IsAvailable ? 1d / _max : 0;
    public double Volume => _requested >= 0 ? _requested : IsAvailable ? (double)_index / _max : 0.5;
    public bool IsMuted => IsAvailable && OperatingSystem.IsAndroidVersionAtLeast(23) && _audio!.IsStreamMute(Stream.Music);

    public void SetVolume(double volume)
    {
        if (!IsAvailable) return;
        volume = Math.Clamp(volume, 0, 1);
        var index = (int)Math.Round(volume * _max, MidpointRounding.AwayFromZero);
        // A volume that is not zero must be heard.
        if (index == 0 && volume > 0) index = 1;
        _requested = volume;
        if (index == _index && !IsMuted) return;
        _index = index;
        try { _audio!.SetStreamVolume(Stream.Music, index, 0); }
        catch (Java.Lang.SecurityException) { _requested = -1; } // "Do not disturb" may forbid it
    }

    public void SetMuted(bool isMuted)
    {
        if (!IsAvailable || !OperatingSystem.IsAndroidVersionAtLeast(23) || isMuted == IsMuted) return;
        try { _audio!.AdjustStreamVolume(Stream.Music, isMuted ? Adjust.Mute : Adjust.Unmute, 0); }
        catch (Java.Lang.SecurityException) { }
    }

    // Also catches changes made while the app was not running or not allowed to listen.
    public void RefreshOutputDevice()
    {
        if (!IsAvailable || IsMuted) return; // a muted stream reports zero
        var index = ReadIndex();
        if (index == _index) return;
        _index = index;
        _requested = -1;
        VolumeChanged?.Invoke(this, EventArgs.Empty);
    }

    private int ReadIndex()
    {
        try { return _audio?.GetStreamVolume(Stream.Music) ?? 0; }
        catch (Java.Lang.RuntimeException) { return 0; }
    }

    private void OnChanged(Intent? intent)
    {
        if (intent?.GetIntExtra(StreamExtra, -1) != (int)Stream.Music) return;
        if (intent.Action == MuteAction) VolumeChanged?.Invoke(this, EventArgs.Empty);
        RefreshOutputDevice();
    }

    public void Dispose()
    {
        if (!IsAvailable) return;
        try { Application.Context.UnregisterReceiver(_receiver); } catch (Java.Lang.IllegalArgumentException) { }
    }

    private sealed class Receiver(AndroidSystemVolumeService owner) : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent) => owner.OnChanged(intent);
    }

    // Android gives an app no control over other apps, the microphone or the output device.
    public string? SelectedDeviceId => null;
    public IReadOnlyList<AudioOutputDevice> GetOutputDevices() => [];
    public IReadOnlyList<AudioOutputDevice> GetInputDevices() => [];
    public void SelectDevice(string? deviceId) { }
    public void SelectInputDevice(string? deviceId) { }
    public int OutputChannelCount => 0;
    public bool IsMicrophoneAvailable => false;
    public double MicrophoneVolume => 0.5;
    public void SetMicrophoneVolume(double volume) { }
    public IReadOnlyList<AudioMixerChannel> GetAppChannels() => [];
    public void SetAppChannelVolume(string key, double volume) { }
}
