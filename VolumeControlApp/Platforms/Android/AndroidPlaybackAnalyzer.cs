using Android.Content;
using Android.Media;
using Android.Media.Audiofx;
using VolumeControlApp.Services;
using Application = Android.App.Application;

namespace VolumeControlApp.Platforms.Android;

/// <summary>Reads what the phone is playing for the visualizer. Nothing is recorded, and nothing runs while the phone is silent.</summary>
public sealed class AndroidPlaybackAnalyzer : IDisposable
{
    private const int RetryDelay = 10_000;
    private readonly AudioManager? _audio = Application.Context.GetSystemService(Context.AudioService) as AudioManager;
    private Visualizer? _visualizer;
    private AudioSpectrumAnalyzer? _analyzer;
    private byte[] _wave = [];
    private int _rate;
    private long _retryAt;

    public string Status { get; private set; } = "Visualizer đang tắt";
    /// <summary>True while there is something to draw; otherwise asking a few times a second is enough.</summary>
    public bool IsRunning => _visualizer is not null;

    public AudioAnalysisFrame ReadFrame()
    {
        if (_audio?.IsMusicActive != true)
        {
            Dispose();
            Status = "Điện thoại chưa phát âm thanh";
            return AudioAnalysisFrame.Silent;
        }
        if (_visualizer is null && !Start()) return AudioAnalysisFrame.Silent;
        try
        {
            if (_visualizer!.GetWaveForm(_wave) != VisualizerStatus.Success) return AudioAnalysisFrame.Silent;
            AudioAnalysisFrame? frame = null;
            foreach (var value in _wave)
            {
                var sample = (value - 128) / 128f; // unsigned 8 bit, one channel
                frame = _analyzer!.Push(sample, sample, _rate) ?? frame;
            }
            return frame ?? AudioAnalysisFrame.Silent;
        }
        catch (Java.Lang.IllegalStateException) { Dispose(); return AudioAnalysisFrame.Silent; }
    }

    private bool Start()
    {
        if (System.Environment.TickCount64 < _retryAt) return false;
        try
        {
            _visualizer = new Visualizer(0); // session 0 is everything the phone plays
            var size = Math.Min(1024, Visualizer.GetCaptureSizeRange()![1]);
            _visualizer.SetCaptureSize(size);
            _visualizer.SetScalingMode(VisualizerScalingMode.Normalized);
            _visualizer.SetEnabled(true);
            _wave = new byte[size];
            _rate = Math.Max(8000, _visualizer.SamplingRate / 1000);
            _analyzer = new(size);
            Status = "Đang đọc âm thanh của điện thoại";
            return true;
        }
        catch (Exception error) when (error is Java.Lang.RuntimeException or Java.Lang.UnsupportedOperationException)
        {
            Dispose();
            _retryAt = System.Environment.TickCount64 + RetryDelay;
            Status = "Điện thoại này không cho đọc âm thanh đang phát";
            return false;
        }
    }

    public void Dispose()
    {
        if (_visualizer is not { } visualizer) return;
        _visualizer = null;
        try { visualizer.SetEnabled(false); } catch (Java.Lang.IllegalStateException) { }
        visualizer.Release();
        visualizer.Dispose();
    }
}
