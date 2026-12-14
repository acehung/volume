namespace VolumeControlApp.Services;

public sealed record AudioOutputDevice(string? Id, string Name, bool IsDefault = false);

public sealed record AudioMixerChannel(string Key, string Label, double Volume, bool IsAvailable, bool IsMuted);

public interface ISystemVolumeService : IDisposable
{
    event EventHandler? VolumeChanged;

    bool IsAvailable { get; }

    double Volume { get; }

    bool IsMuted { get; }

    string? SelectedDeviceId { get; }

    string? ActiveOutputDeviceId => null;

    IReadOnlyList<AudioOutputDevice> GetOutputDevices();

    IReadOnlyList<AudioOutputDevice> GetInputDevices();

    void SelectDevice(string? deviceId);

    void SelectInputDevice(string? deviceId);

    void SetVolume(double volume);

    void SetMuted(bool isMuted);

    void RefreshOutputDevice() { }

    void DimOutput(double decibels) { }

    int OutputChannelCount { get; }

    double? GetSpeakerVolume(string speaker) => null;

    void SetSpeakerVolume(string speaker, double volume) { }

    bool IsMicrophoneAvailable { get; }

    double MicrophoneVolume { get; }

    double? MicrophonePeak => null;

    void SetMicrophoneVolume(double volume);

    IReadOnlyList<AudioMixerChannel> GetAppChannels();

    void SetAppChannelVolume(string key, double volume);
}

public sealed class UnsupportedSystemVolumeService : ISystemVolumeService
{
    public event EventHandler? VolumeChanged { add { } remove { } }
    public bool IsAvailable => false;
    public double Volume => 0.5d;
    public bool IsMuted => false;
    public string? SelectedDeviceId => null;
    public IReadOnlyList<AudioOutputDevice> GetOutputDevices() => Array.Empty<AudioOutputDevice>();
    public IReadOnlyList<AudioOutputDevice> GetInputDevices() => Array.Empty<AudioOutputDevice>();
    public void SelectDevice(string? deviceId) { }
    public void SelectInputDevice(string? deviceId) { }
    public void SetVolume(double volume) { }
    public void SetMuted(bool isMuted) { }
    public int OutputChannelCount => 0;
    public bool IsMicrophoneAvailable => false;
    public double MicrophoneVolume => 0.5d;
    public void SetMicrophoneVolume(double volume) { }
    public IReadOnlyList<AudioMixerChannel> GetAppChannels() => Array.Empty<AudioMixerChannel>();
    public void SetAppChannelVolume(string key, double volume) { }
    public void Dispose() { }
}
