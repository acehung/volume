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

    void SetEqualizer(IEnumerable<EqBand> bands, bool bypassed) { }

    void SetOutputDevice(string? deviceId) { }
}
