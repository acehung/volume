using NAudio.CoreAudioApi;
using NAudio.Wave;
using VolumeControlApp.Services;
namespace VolumeControlApp.Platforms.Windows;

/// <summary>Read-only WASAPI loopback; follows the selected output endpoint.</summary>
public sealed class WindowsLoopbackAnalyzer : IDisposable
{
    private WasapiLoopbackCapture? _capture;
    private MMDevice? _device;
    private string? _deviceId;
    private long _lastFrame;
    private volatile bool _failed;
    private AudioSpectrumAnalyzer _analyzer = new();
    public AudioAnalysisFrame Frame { get; private set; } = AudioAnalysisFrame.Silent;
    public bool IsRunning => _capture is not null;
    public string Status { get; private set; } = "Visualizer đang tắt";
    public void Start(string? deviceId)
    {
        if (_capture is not null && !_failed && deviceId == _deviceId) return;
        Dispose();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            _device = deviceId is null ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) : enumerator.GetDevice(deviceId);
            _capture = new WasapiLoopbackCapture(_device);
            _analyzer = new AudioSpectrumAnalyzer(); _deviceId = deviceId; _failed = false;
            _capture.DataAvailable += OnData;
            _capture.RecordingStopped += (_, e) => { if (e.Exception is not null) { _failed = true; Status = "Mất kết nối âm thanh; đang thử lại"; Frame = AudioAnalysisFrame.Silent; } };
            _capture.StartRecording(); Status = "WASAPI loopback · FFT 2048";
        }
        catch (Exception e) { Dispose(); Status = $"Không thể đọc đầu ra: {e.Message}"; }
    }
    // A paused player often keeps an empty stream open. Treating that as silence stops the redrawing.
    public AudioAnalysisFrame ReadFrame() => Environment.TickCount64 - _lastFrame > 250 || Frame is { Left: < 1e-6, Right: < 1e-6 } ? AudioAnalysisFrame.Silent : Frame;
    private void OnData(object? sender, WaveInEventArgs e)
    {
        var format = _capture?.WaveFormat;
        if (format is null) return;
        int bytes = format.BitsPerSample / 8;
        bool floating = format.Encoding == WaveFormatEncoding.IeeeFloat || (format is WaveFormatExtensible ext && ext.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));
        float Sample(int offset) => floating && bytes == 4 ? BitConverter.ToSingle(e.Buffer, offset) : bytes switch
        {
            2 => BitConverter.ToInt16(e.Buffer, offset) / 32768f,
            3 => ((e.Buffer[offset] | e.Buffer[offset + 1] << 8 | e.Buffer[offset + 2] << 16) << 8 >> 8) / 8388608f,
            4 => BitConverter.ToInt32(e.Buffer, offset) / 2147483648f,
            _ => 0
        };
        for (int offset = 0; offset + format.BlockAlign <= e.BytesRecorded; offset += format.BlockAlign)
        {
            var frame = _analyzer.Push(Sample(offset), Sample(offset + (format.Channels > 1 ? bytes : 0)), format.SampleRate);
            if (frame is not null) { Frame = frame; _lastFrame = Environment.TickCount64; }
        }
    }
    public void Dispose()
    {
        var capture = _capture; _capture = null;
        if (capture is not null) { capture.DataAvailable -= OnData; try { capture.StopRecording(); } catch { } capture.Dispose(); }
        _device?.Dispose(); _device = null; Frame = AudioAnalysisFrame.Silent;
    }
}
