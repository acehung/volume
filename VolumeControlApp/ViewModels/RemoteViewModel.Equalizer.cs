using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VolumeControlApp.Models;
using VolumeControlApp.Services.Remote;

namespace VolumeControlApp.ViewModels;

/// <summary>The laptop's equalizer on the phone.</summary>
public sealed partial class RemoteViewModel
{
    private const int MaxBands = 8;
    private bool _selectAdded;

    public ObservableCollection<EqBand> EqBands { get; } = [];
    public IReadOnlyList<string> BandTypes { get; } = ["Peak", "Low shelf", "High shelf", "Low pass", "High pass"]; // in the order of EqFilterType

    /// <summary>The curve has to be drawn again.</summary>
    public event EventHandler? EqChanged;

    [ObservableProperty][NotifyPropertyChangedFor(nameof(EqMissing))] private bool _hasEq;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(EqBypassText))] private bool _eqBypassed;
    [ObservableProperty] private bool _hasSystemEq;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(SystemEqText))] private bool _systemEqOn;
    [ObservableProperty] private string _eqNote = "";
    [ObservableProperty] private EqBand? _selectedEqBand;

    public bool EqMissing => !HasEq;
    public string EqBypassText => EqBypassed ? "EQ đang tắt" : "EQ đang bật";
    public string SystemEqText => SystemEqOn ? "Tắt EQ toàn hệ thống" : "Bật EQ toàn hệ thống";
    public string BandTitle => SelectedEqBand is { } band ? $"Điểm {EqBands.IndexOf(band) + 1}/{EqBands.Count}" : "";
    public string BandEnabledText => BandEnabled ? "Điểm này: bật" : "Điểm này: tắt";
    public bool CanAddBand => EqBands.Count < MaxBands;
    public bool CanRemoveBand => EqBands.Count > 1;
    public bool CanAdjustGain => SelectedEqBand?.FilterType is EqFilterType.Peak or EqFilterType.LowShelf or EqFilterType.HighShelf;
    public string BandFrequencyText => SelectedEqBand is not { } band ? "" : band.Frequency >= 1000 ? $"{band.Frequency / 1000:0.##} kHz" : $"{band.Frequency:0} Hz";
    public string BandGainText => CanAdjustGain ? $"{BandGain:+0.0;-0.0;0} dB" : "—";
    public string BandQText => $"{BandQ:0.00}";

    /// <summary>0–1 on the 20 Hz–20 kHz log scale, like on the laptop.</summary>
    public double BandPosition
    {
        get => Math.Log10(Math.Clamp(SelectedEqBand?.Frequency ?? 1000, 20, 20000) / 20) / 3;
        set => Change(band => band.Frequency = Math.Round(20 * Math.Pow(1000, Math.Clamp(value, 0, 1))));
    }
    public double BandGain
    {
        get => SelectedEqBand?.GainDb ?? 0;
        set { if (CanAdjustGain) Change(band => band.GainDb = Math.Round(Math.Clamp(value, -12, 12), 1)); }
    }
    public double BandQ
    {
        get => SelectedEqBand?.Q ?? 1;
        set => Change(band => band.Q = Math.Round(Math.Clamp(value, 0.3, 8), 2));
    }
    public int BandType
    {
        get => (int)(SelectedEqBand?.FilterType ?? EqFilterType.Peak);
        set { if (Enum.IsDefined((EqFilterType)value)) Change(band => band.FilterType = (EqFilterType)value); }
    }
    public bool BandEnabled => SelectedEqBand?.IsEnabled == true;

    private static RemoteBand Describe(EqBand band) => new(band.Id, band.Frequency, band.GainDb, band.Q, band.FilterType, band.IsEnabled);

    private void Change(Action<EqBand> change)
    {
        if (_applying || SelectedEqBand is not { } band) return;
        var before = Describe(band);
        change(band);
        if (Describe(band) != before) SendSelectedBand();
    }

    /// <summary>Also called while a point is dragged on the curve.</summary>
    public void SendSelectedBand()
    {
        if (SelectedEqBand is not { } band || _client is null) return;
        Hold("eqband:" + band.Id, 0);
        _client.Send(new("eqband") { Key = band.Id, Band = Describe(band) });
        NotifyValues();
    }

    private void ApplyEq(RemoteEq? eq)
    {
        HasEq = eq is { Bands.Count: > 0 };
        if (eq is null) return;
        EqBypassed = Current("eqbypass", eq.Bypassed ? 1 : 0) > 0;
        HasSystemEq = eq.System is not null;
        SystemEqOn = Current("eqsystem", eq.System == true ? 1 : 0) > 0;
        EqNote = eq.Note;

        var changed = false;
        if (!eq.Bands.Select(band => band.Id).SequenceEqual(EqBands.Select(band => band.Id)))
        {
            var selected = SelectedEqBand?.Id;
            var added = _selectAdded && eq.Bands.Count > EqBands.Count;
            EqBands.Clear();
            foreach (var band in eq.Bands) EqBands.Add(new EqBand { Id = band.Id });
            SelectedEqBand = added ? EqBands[^1] : EqBands.FirstOrDefault(band => band.Id == selected) ?? EqBands.FirstOrDefault();
            _selectAdded = false;
            changed = true;
        }
        for (var i = 0; i < eq.Bands.Count; i++)
        {
            var (band, reported) = (EqBands[i], eq.Bands[i]);
            var key = "eqband:" + band.Id;
            if (_held.TryGetValue(key, out var held))
            {
                if (Environment.TickCount64 < held.Until) continue;
                _held.Remove(key);
            }
            if (Describe(band) == reported) continue;
            (band.Frequency, band.GainDb, band.Q, band.FilterType, band.IsEnabled) = (reported.Frequency, reported.Gain, reported.Q, reported.Type, reported.On);
            changed = true;
        }
        if (changed) NotifyBand();
    }

    private void NotifyBand()
    {
        OnPropertyChanged(nameof(BandTitle));
        OnPropertyChanged(nameof(CanAddBand));
        OnPropertyChanged(nameof(CanRemoveBand));
        NotifyValues();
    }

    private RemoteBand? _shownBand;

    // Runs for every step of a turned knob, so only what really changed is announced.
    private void NotifyValues()
    {
        var old = _shownBand;
        var now = _shownBand = SelectedEqBand is { } band ? Describe(band) : null;
        if (old?.Type != now?.Type || old is null)
        {
            OnPropertyChanged(nameof(BandType));
            OnPropertyChanged(nameof(CanAdjustGain));
        }
        if (old?.Frequency != now?.Frequency || old is null) { OnPropertyChanged(nameof(BandPosition)); OnPropertyChanged(nameof(BandFrequencyText)); }
        if (old?.Gain != now?.Gain || old?.Type != now?.Type || old is null) { OnPropertyChanged(nameof(BandGain)); OnPropertyChanged(nameof(BandGainText)); }
        if (old?.Q != now?.Q || old is null) { OnPropertyChanged(nameof(BandQ)); OnPropertyChanged(nameof(BandQText)); }
        if (old?.On != now?.On || old is null) { OnPropertyChanged(nameof(BandEnabled)); OnPropertyChanged(nameof(BandEnabledText)); }
        EqChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedEqBandChanged(EqBand? value) => NotifyBand();

    [RelayCommand] private void ToggleEqBypass() => Switch("eqbypass", EqBypassed = !EqBypassed);
    [RelayCommand] private void ToggleSystemEq() => Switch("eqsystem", SystemEqOn = !SystemEqOn);
    [RelayCommand] private void ToggleBand() => Change(band => band.IsEnabled = !band.IsEnabled);
    [RelayCommand] private void NextBand() => StepBand(1);
    [RelayCommand] private void PreviousBand() => StepBand(-1);
    [RelayCommand] private void RemoveBand() { if (CanRemoveBand && SelectedEqBand is { } band) _client?.Send(new("eqremove") { Key = band.Id }); }
    [RelayCommand] private void ResetEq() => _client?.Send(new("eqreset"));

    [RelayCommand]
    private void AddBand()
    {
        if (!CanAddBand) return;
        _selectAdded = true;
        _client?.Send(new("eqadd"));
    }

    private void StepBand(int step)
    {
        if (EqBands.Count == 0 || SelectedEqBand is not { } band) return;
        SelectedEqBand = EqBands[(EqBands.IndexOf(band) + step + EqBands.Count) % EqBands.Count];
    }
}
