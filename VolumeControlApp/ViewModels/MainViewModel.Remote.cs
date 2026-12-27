using System.Text.Json;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VolumeControlApp.Models;
using VolumeControlApp.Services.Remote;

namespace VolumeControlApp.ViewModels;

public sealed record RemotePhoneItem(string Name, ICommand RemoveCommand);

// The laptop's side of the phone remote control.
public partial class MainViewModel
{
    private const string PhonesKey = "remotePhones";

    [ObservableProperty] private bool _remoteEnabled;
    [ObservableProperty] private bool _remoteReady;
    [ObservableProperty] private string _remoteStatus = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRemoteCode))]
    private string? _remoteCode;
    [ObservableProperty] private IReadOnlyList<RemotePhoneItem> _remotePhones = [];

    private VolumeTarget? _remoteTarget;
    private bool _remoteActive;

    public bool HasRemoteCode => RemoteCode is not null;
    public bool SupportsRemoteHost => DeviceInfo.Platform == DevicePlatform.WinUI;

    /// <summary>Set by the page; readings from Windows must not overwrite a knob that is being turned.</summary>
    public Func<bool>? IsAdjustingMixer { get; set; }

#if WINDOWS
    private RemoteHost? _remoteHost;
    private Platforms.Windows.WindowsRemoteServer? _remoteServer;
    private IDispatcherTimer? _remoteTimer;
    private RemoteState? _remoteSent;
    private string? _savedPhones;
    private bool _remoteLoading;

    private async void InitializeRemoteHost()
    {
        _remoteLoading = true;
        var phones = new Dictionary<string, TrustedPhone>();
        try
        {
            // Encrypted for this Windows account.
            _savedPhones = await SecureStorage.Default.GetAsync(PhonesKey);
            if (_savedPhones is not null) phones = JsonSerializer.Deserialize(_savedPhones, RemoteJson.Default.DictionaryStringTrustedPhone) ?? phones;
        }
        catch { /* Unreadable: phones have to be added again. */ }
        void Changed() => MainThread.BeginInvokeOnMainThread(RefreshRemoteHost);
        _remoteHost = new(Environment.MachineName, phones, message => MainThread.BeginInvokeOnMainThread(() => ApplyRemoteCommand(message)), Changed);
        _remoteServer = new(_remoteHost, Changed);
        RemoteEnabled = Preferences.Default.Get("remoteEnabled", false);
        _remoteLoading = false;
        if (RemoteEnabled) _ = _remoteServer.StartAsync();
        RefreshRemoteHost();
    }

    public void StopRemoteHost()
    {
        _remoteTimer?.Stop();
        _remoteServer?.Dispose();
    }

    partial void OnRemoteEnabledChanged(bool value)
    {
        if (_remoteLoading || _remoteServer is null) return;
        Preferences.Default.Set("remoteEnabled", value);
        if (!value) _remoteHost?.HideCode();
        _ = value ? _remoteServer.StartAsync() : _remoteServer.StopAsync();
    }

    [RelayCommand] private void ShowRemoteCode() => _remoteHost?.ShowCode();
    [RelayCommand] private static Task OpenBluetoothSettings() => Launcher.Default.OpenAsync("ms-settings:bluetooth");

    private void RefreshRemoteHost()
    {
        if (_remoteHost is null || _remoteServer is null) return;
        var connected = _remoteHost.ConnectedNames;
        RemoteCode = _remoteHost.Code;
        RemoteReady = _remoteServer.Status == Platforms.Windows.RemoteServerStatus.Ready;
        RemoteStatus = _remoteServer.Status switch
        {
            Platforms.Windows.RemoteServerStatus.Ready when connected.Count > 0 => "Đang kết nối: " + string.Join(", ", connected),
            Platforms.Windows.RemoteServerStatus.Ready => "Đang chờ điện thoại kết nối.",
            Platforms.Windows.RemoteServerStatus.BluetoothOff => "Bluetooth trên laptop đang tắt. Bật lên là dùng được ngay.",
            Platforms.Windows.RemoteServerStatus.NoAdapter => "Laptop này không có Bluetooth phù hợp.",
            Platforms.Windows.RemoteServerStatus.Failed => "Không mở được Bluetooth. Hãy tắt rồi bật lại tùy chọn này.",
            _ => "Đang khởi động…"
        };
        var phones = _remoteHost.Phones;
        var json = JsonSerializer.Serialize(new Dictionary<string, TrustedPhone>(phones), RemoteJson.Default.DictionaryStringTrustedPhone);
        if (json != (_savedPhones ?? "{}"))
        {
            _savedPhones = json;
            _ = SavePhonesAsync(json);
        }
        if (!phones.Select(item => item.Value.Name).SequenceEqual(RemotePhones.Select(item => item.Name)) || phones.Count != RemotePhones.Count || json != _shownPhones)
        {
            _shownPhones = json;
            RemotePhones = [.. phones.Select(item => new RemotePhoneItem(item.Value.Name, new RelayCommand(() => _remoteHost.Remove(item.Key))))];
        }

        var active = _remoteHost.HasConnections;
        if (_remoteTimer is null)
        {
            _remoteTimer = Application.Current?.Dispatcher.CreateTimer();
            if (_remoteTimer is not null) _remoteTimer.Tick += OnRemoteTick;
        }
        if (_remoteTimer is not null)
        {
            _remoteTimer.Interval = TimeSpan.FromMilliseconds(active ? 100 : 1000);
            // Runs only while somebody is connected or a code has to expire.
            if (active || HasRemoteCode) { if (!_remoteTimer.IsRunning) _remoteTimer.Start(); }
            else _remoteTimer.Stop();
        }
        if (_remoteActive == active) return;
        _remoteActive = active;
        _remoteReadAt = _remoteListAt = 0;
        _remoteSent = null;
        if (!active) _remoteTarget = null;
        WatchCurrentTab();
        if (active) _ = RefreshOpenTargetsAsync();
    }

    private string? _shownPhones;

    private static async Task SavePhonesAsync(string json)
    {
        try { await SecureStorage.Default.SetAsync(PhonesKey, json); }
        catch { /* The phone stays connected but will need a new code after a restart. */ }
    }

    private void OnRemoteTick(object? sender, EventArgs e)
    {
        if (HasRemoteCode && _remoteHost?.Code is null) RefreshRemoteHost();
        if (!_remoteActive) return;
        var now = Environment.TickCount64;
        // The page stops polling while it is in the tray, so the readings are taken here.
        if (now - _remoteReadAt >= 1000 && now - _remoteCommandAt > 700)
        {
            _remoteReadAt = now;
            if (IsAdjustingMixer?.Invoke() == true) _miniChannels = ApplicationChannels;
            else { RefreshMixerChannelsInternal(); _miniChannels = _lastChannels; }
        }
        if (now - _remoteListAt >= 3000) { _remoteListAt = now; _ = RefreshOpenTargetsAsync(); RefreshOutputRouting(); }
        var state = DescribeForRemote();
        if (_remoteSent is { } sent && sent with { Targets = state.Targets } == state && sent.Targets!.SequenceEqual(state.Targets!))
        {
            // Nothing is being turned: look less often until something moves again.
            if (now - _remoteChangeAt > 3000) SetRemotePace(300);
            return;
        }
        _remoteChangeAt = now;
        SetRemotePace(100);
        _remoteSent = state;
        _remoteHost?.Publish(state);
    }

    private long _remoteCommandAt, _remoteReadAt, _remoteListAt, _remoteChangeAt;

    private void SetRemotePace(int milliseconds)
    {
        var pace = TimeSpan.FromMilliseconds(milliseconds);
        if (_remoteTimer is not null && _remoteTimer.Interval != pace) _remoteTimer.Interval = pace;
    }

    private RemoteState DescribeForRemote() => new(Math.Round(Volume, 3), IsMuted, IsDimmed, Math.Round(TestSoundVolume, 3),
        IsMicrophoneAvailable ? Math.Round(MicrophoneVolume, 3) : null, IsMusicAvailable ? Math.Round(MusicVolume, 3) : null,
        IsBrowserAvailable ? Math.Round(BrowserVolume, 3) : null, VolumeTargetText,
        // Tabs that only the tab strip reveals cannot be adjusted and may belong to a private window, so their titles stay here.
        [.. _miniTargets.Where(target => target.Process is not null && (!target.IsTab || target.TabId is not null)).Take(120).Select(target => new RemoteTarget(target.Key,
            target.Name.Length > 70 ? target.Name[..69] + "…" : target.Name, target.Browser, RemoteVolume(target), target.IsTab))],
        new(EqBypassed, SupportsSystemEqualizer ? IsSystemEqualizerEnabled : null, SystemEqualizerStatus ?? EqScopeText,
            [.. EqBands.Select(band => new RemoteBand(band.Id, band.Frequency, band.GainDb, band.Q, band.FilterType, band.IsEnabled))]),
        new(ForRemote(OutputDevices, SelectedOutputDevice), ForRemote(InputDevices, SelectedInputDevice), SelectedOutputDevice?.Id, SelectedInputDevice?.Id));

    // Unplugged and disabled devices are left out, except for the one that is chosen.
    private static IReadOnlyList<RemoteAudioDevice> ForRemote(IEnumerable<Services.AudioOutputDevice> devices, Services.AudioOutputDevice? selected) =>
        [.. devices.Where(device => device.IsAvailable || device.Id == selected?.Id).Take(40)
            .Select(device => new RemoteAudioDevice(device.Id, device.DisplayName.Length > 90 ? device.DisplayName[..89] + "…" : device.DisplayName))];

    // Values were already checked against the limits of the equalizer when the message arrived.
    private void ApplyRemoteBand(RemoteBand values)
    {
        if (EqBands.FirstOrDefault(band => band.Id == values.Id) is not { } band) return;
        band.Frequency = Math.Round(values.Frequency);
        band.GainDb = Math.Round(values.Gain, 1);
        band.Q = Math.Round(values.Q, 2);
        band.FilterType = values.Type;
        band.IsEnabled = values.On;
        // The laptop follows the point in use, so that both screens show the same one.
        SelectedEqBand = band;
        OnPropertyChanged(nameof(CanAdjustBandGain));
        NotifyEqBandAdjusted();
    }

    private double? RemoteVolume(VolumeTarget target)
    {
        var volume = target is { TabId: { } id, Process: { } browser } ? _webTabs.GetTab(browser, id)?.Volume
            : target.IsTab ? null
            : _miniChannels.FirstOrDefault(channel => channel.IsAvailable && channel.Key.Equals("process:" + target.Process, StringComparison.OrdinalIgnoreCase))?.Volume;
        return volume is { } value ? Math.Round(value, 3) : null;
    }

    private void ApplyRemoteCommand(RemoteMessage message)
    {
        if (!RemoteEnabled) return;
        _remoteCommandAt = _remoteChangeAt = Environment.TickCount64;
        SetRemotePace(100);
        switch (message.Type)
        {
            case "mute" when message.On is { } on: IsMuted = on; break;
            case "dim" when message.On is { } on: if (IsDimmed != on) ToggleDimCommand.Execute(null); break;
            case "eqband" when message.Band is { } band: ApplyRemoteBand(band); break;
            case "eqbypass" when message.On is { } on: EqBypassed = on; break;
            case "eqsystem" when message.On is { } on: if (SupportsSystemEqualizer && IsSystemEqualizerEnabled != on) ToggleSystemEqualizerCommand.Execute(null); break;
            case "eqadd": AddEqBandCommand.Execute(null); break;
            case "eqreset": ResetEqCommand.Execute(null); break;
            case "eqremove":
                if (EqBands.FirstOrDefault(band => band.Id == message.Key) is not { } removed) break;
                SelectedEqBand = removed;
                RemoveSelectedEqBandCommand.Execute(null);
                break;
            // Only a device that is in the list can be chosen; no key means the default of Windows.
            case "output" when OutputDevices.FirstOrDefault(device => device.Id == message.Key) is { } output: SelectedOutputDevice = output; break;
            case "input" when InputDevices.FirstOrDefault(device => device.Id == message.Key) is { } input: SelectedInputDevice = input; break;
            case "select":
                _remoteTarget = _miniTargets.FirstOrDefault(target => target.Key == message.Key && target.Process is not null && (!target.IsTab || target.TabId is not null));
                WatchCurrentTab();
                break;
            case "volume" when message.Volume is { } volume:
                switch (message.Key)
                {
                    case "master": Volume = volume; break;
                    case "player": TestSoundVolume = volume; break;
                    case "mic": if (IsMicrophoneAvailable) MicrophoneVolume = volume; break;
                    case "music": if (IsMusicAvailable) MusicVolume = volume; break;
                    case "browser": if (IsBrowserAvailable) BrowserVolume = volume; break;
                    // Only something that is in the list right now can be addressed.
                    default:
                        if (_miniTargets.FirstOrDefault(target => target.Key == message.Key) is { Process: { } process } found && RemoteVolume(found) is not null)
                        {
                            if (found.TabId is { } tab) _webTabs.SetVolume(process, tab, volume);
                            else if (_miniChannels.FirstOrDefault(channel => channel.Key.Equals("process:" + process, StringComparison.OrdinalIgnoreCase)) is { } channel)
                            {
                                SetApplicationVolume(channel.Key, volume);
                                _miniChannels = [.. _miniChannels.Select(item => item.Key == channel.Key ? item with { Volume = volume } : item)];
                            }
                            RefreshMiniVolume();
                        }
                        break;
                }
                break;
        }
    }
#else
    private static void InitializeRemoteHost() { }
    public void StopRemoteHost() { }
    [RelayCommand] private static void ShowRemoteCode() { }
    [RelayCommand] private static void OpenBluetoothSettings() { }
#endif
}
