using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VolumeControlApp.ViewModels;

/// <summary>A speaker, headset or microphone of this phone.</summary>
public sealed record PhoneAudioDevice(string Name, bool IsActive);

/// <summary>The devices screen on a phone: its own audio devices, and those of the laptop it controls.</summary>
public sealed partial class PhoneDevicesViewModel(RemoteViewModel laptop) : ObservableObject
{
    /// <summary>A connection of its own, open only while this screen is shown.</summary>
    public RemoteViewModel Laptop { get; } = laptop;

    [ObservableProperty] private IReadOnlyList<PhoneAudioDevice> _outputs = [];
    [ObservableProperty] private IReadOnlyList<PhoneAudioDevice> _inputs = [];
    private bool _isActive;

#if ANDROID
    private readonly Platforms.Android.AndroidAudioDevices _devices = new();

    public void SetActive(bool active)
    {
        if (_isActive == active) return;
        _isActive = active;
        if (active)
        {
            _devices.Start(() => MainThread.BeginInvokeOnMainThread(Refresh));
            _ = Laptop.WatchAsync();
        }
        else
        {
            _devices.Stop();
            Laptop.Pause();
        }
    }

    [RelayCommand]
    private void Refresh()
    {
        var outputs = Platforms.Android.AndroidAudioDevices.GetOutputs();
        if (!outputs.SequenceEqual(Outputs)) Outputs = outputs;
        var inputs = Platforms.Android.AndroidAudioDevices.GetInputs();
        if (!inputs.SequenceEqual(Inputs)) Inputs = inputs;
        if (_isActive) _ = Laptop.WatchAsync();
    }

    [RelayCommand] private static void OpenSwitcher() => Platforms.Android.AndroidAudioDevices.OpenSwitcher();
#else
    public void SetActive(bool active) => _isActive = active;
    [RelayCommand] private void Refresh() { }
    [RelayCommand] private static void OpenSwitcher() { }
#endif
}
