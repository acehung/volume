using Android.Content;
using Android.Media;
using Android.Provider;
using VolumeControlApp.ViewModels;
using Application = Android.App.Application;

namespace VolumeControlApp.Platforms.Android;

/// <summary>Android lets an app see the phone's audio devices, but only the system may switch between them.</summary>
public sealed class AndroidAudioDevices : AudioDeviceCallback
{
    private static AudioManager? Manager => Application.Context.GetSystemService(Context.AudioService) as AudioManager;
    private Action? _changed;

    public void Start(Action changed)
    {
        _changed = changed;
        // Android reports the current devices right away, and then every change.
        if (OperatingSystem.IsAndroidVersionAtLeast(23)) Manager?.RegisterAudioDeviceCallback(this, null);
        changed();
    }

    public void Stop()
    {
        if (_changed is null) return;
        _changed = null;
        if (OperatingSystem.IsAndroidVersionAtLeast(23)) Manager?.UnregisterAudioDeviceCallback(this);
    }

    public override void OnAudioDevicesAdded(AudioDeviceInfo[]? addedDevices) => _changed?.Invoke();
    public override void OnAudioDevicesRemoved(AudioDeviceInfo[]? removedDevices) => _changed?.Invoke();

    public static IReadOnlyList<PhoneAudioDevice> GetOutputs()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(23)) return [new("Loa ngoài", false)];
        var devices = Manager?.GetDevices(GetDevicesTargets.Outputs) ?? [];
        var active = ActiveOutput(devices);
        // A Bluetooth headset is listed once for music and once for calls, a phone may report several speakers.
        return [.. devices.Select(device => (Name: OutputName(device), Active: active is not null && device.Id == active.Id)).Where(item => item.Name is not null)
            .GroupBy(item => item.Name!).Select(group => new PhoneAudioDevice(group.Key, group.Any(item => item.Active))).OrderByDescending(item => item.IsActive)];
    }

    public static IReadOnlyList<PhoneAudioDevice> GetInputs()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(23)) return [new("Mic của điện thoại", false)];
        return [.. (Manager?.GetDevices(GetDevicesTargets.Inputs) ?? []).Select(InputName).OfType<string>().Distinct().Select(name => new PhoneAudioDevice(name, false))];
    }

    /// <summary>Opens the phone's own panel, where the output can be switched.</summary>
    public static void OpenSwitcher()
    {
        var actions = OperatingSystem.IsAndroidVersionAtLeast(29) ? new[] { Settings.Panel.ActionVolume, Settings.ActionSoundSettings } : [Settings.ActionSoundSettings];
        foreach (var action in actions)
        {
            try
            {
                Application.Context.StartActivity(new Intent(action).AddFlags(ActivityFlags.NewTask));
                return;
            }
            catch (ActivityNotFoundException) { }
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android23.0")]
    private static AudioDeviceInfo? ActiveOutput(AudioDeviceInfo[] devices)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            using var music = new AudioAttributes.Builder().SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Music)!.Build()!;
            if (Manager?.GetAudioDevicesForAttributes(music) is { Count: > 0 } current) return devices.FirstOrDefault(device => device.Id == current[0].Id);
        }
        // Older versions name no device; music goes to Bluetooth when it is the chosen route, then to a cable, then to the speaker.
        var route = (Application.Context.GetSystemService(Context.MediaRouterService) as MediaRouter)?.GetSelectedRoute(MediaRouteType.LiveAudio);
        var bluetooth = OperatingSystem.IsAndroidVersionAtLeast(24) ? (int?)route?.DeviceType == 3 /* DEVICE_TYPE_BLUETOOTH */ : Manager?.BluetoothA2dpOn == true;
        return (bluetooth ? devices.FirstOrDefault(device => IsBluetooth(device.Type)) : null)
            ?? devices.FirstOrDefault(device => device.Type is AudioDeviceType.WiredHeadset or AudioDeviceType.WiredHeadphones or AudioDeviceType.UsbHeadset or AudioDeviceType.UsbDevice)
            ?? devices.FirstOrDefault(device => device.Type == AudioDeviceType.BuiltinSpeaker);
    }

    private static bool IsBluetooth(AudioDeviceType type) => type is AudioDeviceType.BluetoothA2dp or AudioDeviceType.BleHeadset or AudioDeviceType.BleSpeaker or AudioDeviceType.HearingAid;

    [System.Runtime.Versioning.SupportedOSPlatform("android23.0")]
    private static string? OutputName(AudioDeviceInfo device) => device.Type switch
    {
        AudioDeviceType.BuiltinSpeaker => "Loa ngoài",
        AudioDeviceType.BuiltinEarpiece => "Loa thoại",
        AudioDeviceType.WiredHeadset or AudioDeviceType.WiredHeadphones => "Tai nghe có dây",
        AudioDeviceType.UsbHeadset or AudioDeviceType.UsbDevice or AudioDeviceType.UsbAccessory => Named("USB", device),
        AudioDeviceType.Hdmi or AudioDeviceType.HdmiArc => Named("HDMI", device),
        AudioDeviceType.Dock => "Đế cắm",
        AudioDeviceType.LineAnalog or AudioDeviceType.AuxLine => "Cổng AUX",
        _ => IsBluetooth(device.Type) || device.Type == AudioDeviceType.BluetoothSco ? Named("Bluetooth", device) : null // internal to Android
    };

    [System.Runtime.Versioning.SupportedOSPlatform("android23.0")]
    private static string? InputName(AudioDeviceInfo device) => device.Type switch
    {
        AudioDeviceType.BuiltinMic => "Mic của điện thoại",
        AudioDeviceType.WiredHeadset => "Mic tai nghe có dây",
        AudioDeviceType.UsbHeadset or AudioDeviceType.UsbDevice or AudioDeviceType.UsbAccessory => Named("Mic USB", device),
        AudioDeviceType.BluetoothSco or AudioDeviceType.BleHeadset => Named("Mic Bluetooth", device),
        _ => null
    };

    [System.Runtime.Versioning.SupportedOSPlatform("android23.0")]
    private static string Named(string kind, AudioDeviceInfo device) =>
        device.ProductNameFormatted?.ToString() is { Length: > 0 } name && name != global::Android.OS.Build.Model ? $"{kind}: {name}" : kind;
}
