namespace VolumeControlApp.Services;

public enum AudioDeviceAvailability { Active, Disabled, Unplugged, NotPresent }

public sealed record AudioOutputDevice(string? Id, string Name, bool IsDefault = false,
    AudioDeviceAvailability Availability = AudioDeviceAvailability.Active)
{
    public bool IsAvailable => Availability == AudioDeviceAvailability.Active;
    public string DisplayName => Availability switch
    {
        AudioDeviceAvailability.Disabled => $"{Name} · Đã vô hiệu hóa",
        AudioDeviceAvailability.Unplugged => $"{Name} · Chưa cắm",
        AudioDeviceAvailability.NotPresent => $"{Name} · Đã ngắt kết nối",
        _ => IsDefault && Id is not null ? $"{Name} · Mặc định" : Name
    };
}

public sealed record AudioMixerChannel(string Key, string Label, double Volume, bool IsAvailable, bool IsMuted);

public interface ISystemVolumeService : IDisposable
{
    event EventHandler? VolumeChanged;

    bool IsAvailable { get; }

    double Volume { get; }

    /// <summary>The smallest change the device can make, 0 when it is finer than one percent.</summary>
    double MinimumStep => 0;

    bool IsMuted { get; }

    string? SelectedDeviceId { get; }

    string? SelectedInputDeviceId => null;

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

    IReadOnlySet<string> GetActiveAudioProcesses() => new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
