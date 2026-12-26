using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using VolumeControlApp.Models;
using VolumeControlApp.Services;

namespace VolumeControlApp.Platforms.Windows;

public sealed class WindowsAudioPlaybackService : IAudioPlaybackService
{
    public const string PinkNoise = "Pink noise";

    private WasapiPlayer? _output;
    private MMDevice? _device;
    private AudioSignal? _signal;
    private MediaFoundationReader? _musicReader;
    private MediaFoundationResampler? _musicResampler;
    private string? _deviceId;
    private string? _source;
    private bool _sourceIsMusic;
    private EqFilterCoefficients[] _filters = [];
    private double _volume = 0.5;
    private bool _muted;
    private bool _disposed;
    private bool _resumeAfterDeviceChange;
    private bool _sourceEnded;

    public event EventHandler? PlaybackStateChanged;
    public bool IsPlaying => _output?.PlaybackState == PlaybackState.Playing;
    public bool SupportsEqualizer => true;
    public IReadOnlyList<string> TestSources { get; } = ["sample.wav", PinkNoise];
    public IReadOnlyList<string> MusicExtensions { get; } = [".mp3", ".wav", ".m4a", ".flac", ".aac", ".wma"];
    public string? PlaybackError { get; private set; }

    public async Task PlayAsync(string source, bool isMusic = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        PlaybackError = null;

        if (_signal is null || _source != source || _sourceIsMusic != isMusic
            || _sourceEnded)
        {
            var testSamples = isMusic ? null : source == PinkNoise ? CreatePinkNoise() : await LoadSampleAsync(source);
            ObjectDisposedException.ThrowIf(_disposed, this);
            ReleaseOutput();

            try
            {
                _sourceIsMusic = isMusic;
                var input = testSamples is null ? OpenMusic(source) : new LoopedTestSamples(testSamples);
                _signal = new AudioSignal(input, _filters) { Volume = EffectiveVolume };
                _source = source;
            }
            catch
            {
                ReleaseOutput();
                throw;
            }
        }

        if (_output?.PlaybackState == PlaybackState.Stopped)
            ReleaseDevice();
        try
        {
            if (_output is null)
                CreateOutput();
            _resumeAfterDeviceChange = false;
            _output!.Play();
        }
        catch
        {
            ReleaseDevice();
            throw;
        }
        PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Pause()
    {
        _resumeAfterDeviceChange = false;
        _output?.Pause();
        PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetOutputDevice(string? id)
    {
        if (string.Equals(_deviceId, id, StringComparison.OrdinalIgnoreCase))
            return;

        _deviceId = id;
        if (_signal is null)
            return;

        var resume = IsPlaying || _resumeAfterDeviceChange;
        ReleaseDevice();
        _resumeAfterDeviceChange = resume;
        try
        {
            CreateOutput();
            if (resume)
                _output!.Play();
            PlaybackError = null;
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            ReleaseDevice();
            PlaybackError = "Thiết bị đầu ra chưa sẵn sàng. Bài và vị trí phát đã được giữ để tiếp tục.";
        }
        PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CreateOutput()
    {
        using var enumerator = new MMDeviceEnumerator();
        _device = _deviceId is null
            ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            : enumerator.GetDevice(_deviceId);
        _output = new WasapiPlayerBuilder().WithDevice(_device).WithSharedMode().WithEventSync().WithLatency(80).Build();
        _output.Init(_signal!.ToWaveProvider());
        _output.PlaybackStopped += OnPlaybackStopped;
    }

    public void SetEqualizer(IEnumerable<EqBand> bands, bool bypassed)
    {
        _filters = bypassed ? [] : bands.Where(band => band.IsEnabled).Select(EqFilterCoefficients.Create).ToArray();
        if (_signal is not null)
            _signal.Filters = _filters;
    }

    public void SetVolume(double volume)
    {
        _volume = Math.Clamp(volume, 0, 1);
        if (_signal is not null)
            _signal.Volume = EffectiveVolume;
    }

    public void SetMuted(bool muted)
    {
        _muted = muted;
        if (_signal is not null)
            _signal.Volume = EffectiveVolume;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ReleaseOutput();
    }

    private float EffectiveVolume => _muted ? 0 : (float)(_volume * (_sourceIsMusic ? 1 : 0.55));

    private void ReleaseDevice()
    {
        if (_output is not null)
        {
            _output.PlaybackStopped -= OnPlaybackStopped;
            _output.Dispose();
            _output = null;
        }
        _device?.Dispose();
        _device = null;
    }

    private void ReleaseOutput()
    {
        ReleaseDevice();
        _signal = null;
        _resumeAfterDeviceChange = false;
        _sourceEnded = false;
        _musicResampler?.Dispose();
        _musicResampler = null;
        _musicReader?.Dispose();
        _musicReader = null;
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (!ReferenceEquals(sender, _output))
            return;

        if (e.Exception is not null)
        {
            _resumeAfterDeviceChange = true;
            PlaybackError = "Phát âm thanh bị gián đoạn. Hãy thử phát lại hoặc chọn thiết bị đầu ra khác.";
        }
        else
        {
            _sourceEnded = true;
        }
        PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private ISampleProvider OpenMusic(string source)
    {
        _musicReader = new MediaFoundationReader(source);
        if (_musicReader.WaveFormat.Channels > 2)
        {
            var stereo = WaveFormat.CreateIeeeFloatWaveFormat(EqFilterCoefficients.SampleRate, 2);
            _musicResampler = new MediaFoundationResampler(_musicReader, stereo);
            return _musicResampler.ToSampleProvider();
        }

        var input = _musicReader.ToSampleProvider();
        if (input.WaveFormat.Channels == 1)
            input = new MonoToStereoSampleProvider(input);
        return input.WaveFormat.SampleRate == EqFilterCoefficients.SampleRate
            ? input : new WdlResamplingSampleProvider(input, EqFilterCoefficients.SampleRate);
    }

    private static async Task<float[]> LoadSampleAsync(string source)
    {
        await using var stream = await FileSystem.OpenAppPackageFileAsync(source);
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        copy.Position = 0;
        using var reader = new WaveFileReader(copy);
        var resampler = new WdlResamplingSampleProvider(reader.ToSampleProvider(), EqFilterCoefficients.SampleRate);
        var samples = new List<float>();
        var buffer = new float[4096];
        int count;
        while ((count = resampler.Read(buffer.AsSpan())) > 0)
            samples.AddRange(buffer.AsSpan(0, count));

        if (samples.Count == 0 || reader.WaveFormat.Channels != 1)
            throw new InvalidDataException("Expected a non-empty mono test sound.");

        return samples.ToArray();
    }

    private static float[] CreatePinkNoise()
    {
        var samples = new float[EqFilterCoefficients.SampleRate * 4];
        var random = new Random(761);
        // Update each noise band at half the rate of the previous band.
        var bands = new double[12];
        var sum = 0d;
        for (var i = 1; i < samples.Length; i++)
        {
            var band = System.Numerics.BitOperations.TrailingZeroCount((uint)i);
            if (band < bands.Length)
            {
                var value = random.NextDouble() * 2 - 1;
                sum += value - bands[band];
                bands[band] = value;
            }
            var fade = Math.Min(1d, Math.Min(i, samples.Length - 1 - i) / 240d);
            samples[i] = (float)((sum + random.NextDouble() * 2 - 1) * fade / 16);
        }

        return samples;
    }

    private sealed class LoopedTestSamples(float[] samples) : ISampleProvider
    {
        private int _position;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(EqFilterCoefficients.SampleRate, 2);

        public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public int Read(Span<float> buffer)
        {
            foreach (ref var sample in buffer)
            {
                sample = samples[_position / 2];
                _position = (_position + 1) % (samples.Length * 2);
            }

            return buffer.Length;
        }
    }

    private sealed class AudioSignal(ISampleProvider source, EqFilterCoefficients[] initialFilters) : ISampleProvider
    {
        private const int TransitionSamples = EqFilterCoefficients.SampleRate / 100;
        private int _channel;
        private EqFilterCoefficients[] _appliedFilters = initialFilters;
        private FilterCascade _current = new(initialFilters);
        private FilterCascade? _previous;
        private int _transition;
        private float _gain;

        public volatile EqFilterCoefficients[] Filters = initialFilters;
        public volatile float Volume;
        public WaveFormat WaveFormat => source.WaveFormat;

        public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public int Read(Span<float> buffer)
        {
            var count = source.Read(buffer);
            var filters = Filters;
            if (_previous is null && !ReferenceEquals(filters, _appliedFilters))
            {
                _previous = _current;
                _current = new FilterCascade(filters);
                _appliedFilters = filters;
                _transition = 0;
            }

            var targetGain = Volume;
            for (var i = 0; i < count; i++)
            {
                var input = buffer[i];
                var value = _current.Process(input, _channel);
                if (_previous is { } previous)
                {
                    var blend = (double)(_transition + 1) / TransitionSamples;
                    value = previous.Process(input, _channel) * (1 - blend) + value * blend;
                    if (_channel == 1 && ++_transition == TransitionSamples)
                        _previous = null;
                }

                if (_channel == 0)
                    _gain += (targetGain - _gain) * 0.01f;
                buffer[i] = (float)Math.Clamp(value * _gain, -1, 1);
                _channel ^= 1;
            }

            return count;
        }
    }

    private sealed class FilterCascade(EqFilterCoefficients[] filters)
    {
        private readonly double _gain = Math.Pow(10, -EqFilterCoefficients.CalculateHeadroom(filters) / 20);
        private readonly double[] _z1 = new double[filters.Length * 2];
        private readonly double[] _z2 = new double[filters.Length * 2];

        public double Process(double value, int channel)
        {
            for (var i = 0; i < filters.Length; i++)
            {
                var filter = filters[i];
                var state = i * 2 + channel;
                var output = filter.B0 * value + _z1[state];
                _z1[state] = filter.B1 * value + _z2[state] - filter.A1 * output;
                _z2[state] = filter.B2 * value - filter.A2 * output;
                value = output;
            }

            return value * _gain;
        }
    }
}
