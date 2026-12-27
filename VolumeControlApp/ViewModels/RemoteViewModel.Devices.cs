using CommunityToolkit.Mvvm.ComponentModel;
using VolumeControlApp.Services.Remote;

namespace VolumeControlApp.ViewModels;

/// <summary>The laptop's speakers and microphones on the phone.</summary>
public sealed partial class RemoteViewModel
{
    [ObservableProperty][NotifyPropertyChangedFor(nameof(DevicesMissing))] private bool _hasDevices;
    [ObservableProperty] private IReadOnlyList<RemoteAudioDevice> _outputs = [];
    [ObservableProperty] private IReadOnlyList<RemoteAudioDevice> _inputs = [];
    [ObservableProperty] private RemoteAudioDevice? _selectedOutput;
    [ObservableProperty] private RemoteAudioDevice? _selectedInput;

    /// <summary>A laptop with a version before 1.4.0 does not send its devices.</summary>
    public bool DevicesMissing => !HasDevices;

    private void ApplyDevices(RemoteDevices? devices)
    {
        HasDevices = devices is not null;
        if (devices is null) return;
        if (!Outputs.SequenceEqual(devices.Outputs)) { SelectedOutput = null; Outputs = devices.Outputs; }
        if (!Inputs.SequenceEqual(devices.Inputs)) { SelectedInput = null; Inputs = devices.Inputs; }
        if (!IsHeld("output")) SelectedOutput = Outputs.FirstOrDefault(device => device.Id == devices.Output);
        if (!IsHeld("input")) SelectedInput = Inputs.FirstOrDefault(device => device.Id == devices.Input);
    }

    private bool IsHeld(string key) => !double.IsNaN(Current(key, double.NaN));

    partial void OnSelectedOutputChanged(RemoteAudioDevice? value) => SendDevice("output", value);
    partial void OnSelectedInputChanged(RemoteAudioDevice? value) => SendDevice("input", value);

    private void SendDevice(string type, RemoteAudioDevice? device)
    {
        if (_applying || device is null || _client is null) return;
        Hold(type, 1);
        _client.Send(new(type) { Key = device.Id });
    }
}
