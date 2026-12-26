namespace VolumeControlApp.Models;

public enum EqFilterType
{
    Peak,
    LowShelf,
    HighShelf,
    LowPass,
    HighPass
}

public sealed class EqBand
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..6];
    public double Frequency { get; set; } = 1000d; // 20 - 20000 Hz
    public double GainDb { get; set; } = 0d;       // -12 to +12 dB
    public double Q { get; set; } = 1.0d;          // 0.3 - 8.0
    public EqFilterType FilterType { get; set; } = EqFilterType.Peak;
    public bool IsEnabled { get; set; } = true;

    public EqBand Clone() => new()
    {
        Id = Id,
        Frequency = Frequency,
        GainDb = GainDb,
        Q = Q,
        FilterType = FilterType,
        IsEnabled = IsEnabled
    };
}

public sealed class StudioProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "New Profile";
    public bool IsDefault { get; set; }
    public double MasterVolume { get; set; } = 0.5d;
    public int StepPercent { get; set; } = 1;
    public string LedColorHex { get; set; } = "#8065F5";
    public double MicrophoneVolume { get; set; } = 0.7;
    public Dictionary<string, double> AppVolumes { get; set; } = new();
    public bool EqBypassed { get; set; }
    public List<EqBand> EqBands { get; set; } = new();
}

public sealed record SpeakerNode(string Code, double XNorm, double YNorm);
