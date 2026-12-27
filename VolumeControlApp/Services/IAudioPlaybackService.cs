using VolumeControlApp.Models;

namespace VolumeControlApp.Services;

public interface IAudioPlaybackService : IDisposable
{
    event EventHandler? PlaybackStateChanged;

    bool IsPlaying { get; }

    string? PlaybackError => null;

    bool SupportsEqualizer => false;

    IReadOnlyList<string> TestSources => ["sample.wav"];

    IReadOnlyList<string> MusicExtensions => [".mp3", ".wav", ".m4a"];

    Task PlayAsync(string source, bool isMusic = false);

    void Pause();

    void SetVolume(double volume);

    void SetMuted(bool isMuted);

    /// <summary>True when only this player can be moved between left and right, not everything the device plays.</summary>
    bool SupportsBalance => false;

    /// <summary>-1 is left only, 1 is right only.</summary>
    void SetBalance(double balance) { }

    void SetEqualizer(IEnumerable<EqBand> bands, bool bypassed) { }

    void SetOutputDevice(string? deviceId) { }
}
