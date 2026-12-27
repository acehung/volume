using System.Diagnostics;
using System.Numerics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using Microsoft.Maui.Storage;
using VolumeControlApp.Services;

namespace VolumeControlApp.Platforms.Windows;

public sealed class WindowsSystemVolumeService : ISystemVolumeService
{
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private AudioEndpointVolume? _endpointVolume;
    private Speakers _speakerMask;
    private readonly AudioEndpointVolumeNotificationDelegate _volumeNotificationHandler;
    private string? _selectedDeviceId;
    private string? _selectedInputDeviceId;
    private bool _disposed;

    public WindowsSystemVolumeService()
    {
        _volumeNotificationHandler = _ => VolumeChanged?.Invoke(this, EventArgs.Empty);
        var savedDeviceId = Preferences.Default.Get("outputDeviceId", string.Empty);
        _selectedDeviceId = string.IsNullOrWhiteSpace(savedDeviceId) ? null : savedDeviceId;
        var savedInputId = Preferences.Default.Get("inputDeviceId", string.Empty);
        _selectedInputDeviceId = string.IsNullOrWhiteSpace(savedInputId) ? null : savedInputId;
        RefreshSelectedDevice();
    }

    public event EventHandler? VolumeChanged;

    public bool IsAvailable => !_disposed && _device is not null;

    public double Volume => IsAvailable ? _endpointVolume!.MasterVolumeLevelScalar : 0.5d;

    public bool IsMuted => IsAvailable && _endpointVolume!.Mute;

    public string? SelectedDeviceId => _selectedDeviceId;

    public string? SelectedInputDeviceId => _selectedInputDeviceId;

    public string? ActiveOutputDeviceId => _device?.ID;

    public void RefreshOutputDevice() => RefreshSelectedDevice();

    public int OutputChannelCount
    {
        get
        {
            if (!IsAvailable) return 0;
            try { return _endpointVolume!.Channels.Count; }
            catch { return 2; }
        }
    }

    public double? GetSpeakerVolume(string speaker)
    {
        try { return FindSpeakerChannel(speaker)?.VolumeLevelScalar; }
        catch { return null; }
    }

    public void SetSpeakerVolume(string speaker, double volume)
    {
        try
        {
            if (FindSpeakerChannel(speaker) is { } channel)
                channel.VolumeLevelScalar = (float)Math.Clamp(volume, 0, 1);
        }
        catch { }
    }

    private AudioEndpointVolumeChannel? FindSpeakerChannel(string speaker)
    {
        if (_device is null || _endpointVolume is null)
            return null;

        var channels = _endpointVolume.Channels;
        var mask = _speakerMask;
        if (mask == Speakers.None && channels.Count <= 2)
            mask = channels.Count == 1 ? Speakers.FrontLeft : Speakers.Stereo;

        var flag = speaker switch
        {
            "L" => Speakers.FrontLeft,
            "R" => Speakers.FrontRight,
            "C" => Speakers.FrontCenter,
            "LFE" => Speakers.LowFrequency,
            "LS" => mask.HasFlag(Speakers.SideLeft) ? Speakers.SideLeft : Speakers.BackLeft,
            "RS" => mask.HasFlag(Speakers.SideRight) ? Speakers.SideRight : Speakers.BackRight,
            _ => Speakers.None
        };
        if (flag == Speakers.None || (mask & flag) == 0)
            return null;

        var index = BitOperations.PopCount((uint)mask & ((uint)flag - 1));
        return index < channels.Count ? channels[index] : null;
    }

    public IReadOnlyList<AudioOutputDevice> GetInputDevices() => GetDevices(DataFlow.Capture);

    private IReadOnlyList<AudioOutputDevice> GetDevices(DataFlow flow)
    {
        if (_disposed)
            return [];

        try { _enumerator ??= new MMDeviceEnumerator(); }
        catch { return []; }
        string? defaultId = null;
        try
        {
            using var endpoint = _enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
            defaultId = endpoint.ID;
        }
        catch { }

        var devices = new List<AudioOutputDevice>();
        try
        {
            foreach (var endpoint in _enumerator.EnumerateAudioEndPoints(flow, DeviceState.All))
            {
                using (endpoint)
                {
                    try
                    {
                        var availability = endpoint.State switch
                        {
                            DeviceState.Active => AudioDeviceAvailability.Active,
                            DeviceState.Disabled => AudioDeviceAvailability.Disabled,
                            DeviceState.Unplugged => AudioDeviceAvailability.Unplugged,
                            _ => AudioDeviceAvailability.NotPresent
                        };
                        devices.Add(new AudioOutputDevice(endpoint.ID, endpoint.FriendlyName,
                            endpoint.ID == defaultId, availability));
                    }
                    catch { }
                }
            }
        }
        catch { }

        return devices.OrderByDescending(device => device.IsAvailable).ThenByDescending(device => device.IsDefault)
            .ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public void SelectInputDevice(string? deviceId)
    {
        _selectedInputDeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
        Preferences.Default.Set("inputDeviceId", _selectedInputDeviceId ?? string.Empty);
    }

    public bool IsMicrophoneAvailable
    {
        get
        {
            if (_disposed || _enumerator is null)
                return false;
            try
            {
                using var mic = string.IsNullOrWhiteSpace(_selectedInputDeviceId)
                    ? _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia)
                    : _enumerator.GetDevice(_selectedInputDeviceId);
                return mic.State == DeviceState.Active;
            }
            catch
            {
                return false;
            }
        }
    }

    public double MicrophoneVolume
    {
        get
        {
            if (_disposed || _enumerator is null)
                return 0.5d;
            try
            {
                using var mic = string.IsNullOrWhiteSpace(_selectedInputDeviceId)
                    ? _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia)
                    : _enumerator.GetDevice(_selectedInputDeviceId);
                return mic.AudioEndpointVolume.MasterVolumeLevelScalar;
            }
            catch
            {
                return 0.5d;
            }
        }
    }

    public double? MicrophonePeak
    {
        get
        {
            if (_disposed || _enumerator is null)
                return null;

            try
            {
                using var mic = string.IsNullOrWhiteSpace(_selectedInputDeviceId)
                    ? _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia)
                    : _enumerator.GetDevice(_selectedInputDeviceId);
                return mic.AudioMeterInformation.MasterPeakValue;
            }
            catch { return null; }
        }
    }

    public void SetMicrophoneVolume(double volume)
    {
        if (_disposed || _enumerator is null)
            return;
        try
        {
            using var mic = string.IsNullOrWhiteSpace(_selectedInputDeviceId)
                ? _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia)
                : _enumerator.GetDevice(_selectedInputDeviceId);
            mic.AudioEndpointVolume.MasterVolumeLevelScalar = (float)Math.Clamp(volume, 0d, 1d);
        }
        catch { }
    }

    private static readonly string[] MusicProcesses = ["spotify", "vlc", "foobar2000", "aimp", "itunes", "applemusic", "music", "music.ui", "microsoft.media.player", "wmplayer"];
    private static readonly string[] BrowserProcesses = ["chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc"];

    internal static bool IsBrowser(string process) => BrowserProcesses.Contains(process, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<AudioMixerChannel> GetAppChannels()
    {
        var result = new List<AudioMixerChannel>();
        if (_disposed || _device is null)
            return result;

        try
        {
            var manager = _device.AudioSessionManager;
            manager.RefreshSessions();
            var sessions = manager.Sessions;
            double? musicVol = null;
            bool musicMuted = false;
            bool musicActive = false;
            double? browserVol = null;
            bool browserMuted = false;
            bool browserActive = false;
            var playing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < sessions.Count; i++)
            {
                try
                {
                    var session = sessions[i];
                    var state = session.State;
                    if (state == AudioSessionState.AudioSessionStateExpired || session.GetProcessID == 0)
                        continue;

                    using var process = Process.GetProcessById((int)session.GetProcessID);
                    var name = process.ProcessName;
                    var active = state == AudioSessionState.AudioSessionStateActive;
                    var key = "process:" + name;
                    // An app can keep old silent sessions next to the one that plays; show the one that is heard.
                    var known = result.FindIndex(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                    if (known < 0 || (active && !playing.Contains(name)))
                    {
                        var channel = new AudioMixerChannel(key, name, session.SimpleAudioVolume.Volume, true, session.SimpleAudioVolume.Mute);
                        if (known < 0) result.Add(channel); else result[known] = channel;
                        if (active) playing.Add(name);
                    }
                    if ((musicVol is null || (active && !musicActive)) && MusicProcesses.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        musicVol = session.SimpleAudioVolume.Volume;
                        musicMuted = session.SimpleAudioVolume.Mute;
                        musicActive = active;
                    }
                    else if ((browserVol is null || (active && !browserActive)) && BrowserProcesses.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        browserVol = session.SimpleAudioVolume.Volume;
                        browserMuted = session.SimpleAudioVolume.Mute;
                        browserActive = active;
                    }
                }
                catch { }
            }

            result.Add(new AudioMixerChannel("music", "MUSIC", musicVol ?? 0d, musicVol.HasValue, musicMuted));
            result.Add(new AudioMixerChannel("browser", "BROWSER", browserVol ?? 0d, browserVol.HasValue, browserMuted));
        }
        catch { }

        return result;
    }

    public void SetAppChannelVolume(string key, double volume)
    {
        if (_disposed || _device is null)
            return;

        if (key.StartsWith("process:", StringComparison.OrdinalIgnoreCase)) key = key[8..];
        var targets = key == "music" ? MusicProcesses : key == "browser" ? BrowserProcesses : new[] { key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? key[..^4] : key };
        if (targets.Length == 0)
            return;

        try
        {
            var sessions = _device.AudioSessionManager.Sessions;
            var clamped = (float)Math.Clamp(volume, 0d, 1d);
            for (int i = 0; i < sessions.Count; i++)
            {
                try
                {
                    var session = sessions[i];
                    var pid = (int)session.GetProcessID;
                    if (pid <= 0 || session.State == AudioSessionState.AudioSessionStateExpired)
                        continue;

                    using var process = Process.GetProcessById(pid);
                    if (targets.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase))
                        session.SimpleAudioVolume.Volume = clamped;
                }
                catch { }
            }
        }
        catch { }
    }

    public IReadOnlySet<string> GetActiveAudioProcesses()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var sessions = _device?.AudioSessionManager.Sessions;
            if (sessions is null) return result;
            for (int i = 0; i < sessions.Count; i++)
            {
                try
                {
                    var session = sessions[i];
                    if (session.State != AudioSessionState.AudioSessionStateActive || session.GetProcessID == 0) continue;
                    using var process = Process.GetProcessById((int)session.GetProcessID);
                    result.Add(process.ProcessName);
                }
                catch { }
            }
        }
        catch { }
        return result;
    }
    public IReadOnlyList<AudioOutputDevice> GetOutputDevices() => GetDevices(DataFlow.Render);

    public void SelectDevice(string? deviceId)
    {
        if (_disposed || string.Equals(_selectedDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            return;

        _selectedDeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
        Preferences.Default.Set("outputDeviceId", _selectedDeviceId ?? string.Empty);
        RefreshSelectedDevice();
        VolumeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetVolume(double volume)
    {
        if (_disposed)
            return;

        if (_device is null)
            RefreshSelectedDevice();

        if (_endpointVolume is not null)
        {
            var clamped = (float)Math.Clamp(volume, 0d, 1d);
            if (Math.Abs(_endpointVolume.MasterVolumeLevelScalar - clamped) > 0.002f)
                _endpointVolume.MasterVolumeLevelScalar = clamped;
        }
    }

    public void SetMuted(bool isMuted)
    {
        if (_disposed)
            return;

        if (_device is null)
            RefreshSelectedDevice();

        if (_endpointVolume is not null && _endpointVolume.Mute != isMuted)
            _endpointVolume.Mute = isMuted;
    }

    public void DimOutput(double decibels)
    {
        if (_endpointVolume is { MasterVolumeLevelScalar: > 0 } endpoint)
            endpoint.MasterVolumeLevel = Math.Max(endpoint.VolumeRange.MinDecibels, endpoint.MasterVolumeLevel - (float)decibels);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_endpointVolume is not null)
        {
            _endpointVolume.OnVolumeNotification -= _volumeNotificationHandler;
            _endpointVolume.Dispose();
        }
        _device?.Dispose();
        _enumerator?.Dispose();
        _endpointVolume = null;
        _device = null;
        _enumerator = null;
        VolumeChanged = null;
    }

    private void RefreshSelectedDevice()
    {
        if (_disposed)
            return;

        try
        {
            _enumerator ??= new MMDeviceEnumerator();
            MMDevice? defaultDevice = null;
            if (_selectedDeviceId is not null)
            {
                try
                {
                    var selectedDevice = _enumerator.GetDevice(_selectedDeviceId);
                    if (selectedDevice.State == DeviceState.Active)
                        defaultDevice = selectedDevice;
                    else
                        selectedDevice.Dispose();
                }
                catch
                {
                    // Keep the preferred endpoint ID so reconnecting restores the selection.
                }
            }

            defaultDevice ??= _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (string.Equals(defaultDevice.ID, _device?.ID, StringComparison.OrdinalIgnoreCase))
            {
                defaultDevice.Dispose();
                return;
            }

            if (_endpointVolume is not null)
            {
                _endpointVolume.OnVolumeNotification -= _volumeNotificationHandler;
                _endpointVolume.Dispose();
                _endpointVolume = null;
            }
            _device?.Dispose();
            _device = defaultDevice;
            _endpointVolume = _device.AudioEndpointVolume;
            _endpointVolume.OnVolumeNotification += _volumeNotificationHandler;
            _speakerMask = ReadSpeakerMask(_device);
        }
        catch
        {
            if (_endpointVolume is not null)
            {
                _endpointVolume.OnVolumeNotification -= _volumeNotificationHandler;
                _endpointVolume.Dispose();
                _endpointVolume = null;
            }
            _device?.Dispose();
            _device = null;
            _speakerMask = Speakers.None;
        }
    }

    private static Speakers ReadSpeakerMask(MMDevice device)
    {
        try
        {
            using var client = device.CreateAudioClient();
            return client.MixFormat is WaveFormatExtensible format ? (Speakers)format.ChannelMask : Speakers.None;
        }
        catch { return Speakers.None; }
    }
}
