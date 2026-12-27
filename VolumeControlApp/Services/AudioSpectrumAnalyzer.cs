using System.Numerics;
namespace VolumeControlApp.Services;

public sealed record AudioAnalysisFrame(float[] Spectrum, float[] Waveform, double Left, double Right, double Bass)
{
    public static AudioAnalysisFrame Silent { get; } = new(new float[48], new float[128], 0, 0, 0);
}

/// <summary>Hann-windowed radix-2 FFT. Captured samples never leave this process.</summary>
/// <param name="size">Samples per frame, a power of two.</param>
public sealed class AudioSpectrumAnalyzer(int size = 2048)
{
    private readonly int Size = size;
    private readonly float[] _samples = new float[size];
    // Reused for every frame so analysis does not feed the garbage collector.
    private readonly Complex[] _bins = new Complex[size];
    private readonly double[] Window = Enumerable.Range(0, size).Select(i => .5 - .5 * Math.Cos(2 * Math.PI * i / (size - 1))).ToArray();
    private readonly Complex[] Rotations = Enumerable.Range(0, size / 2).Select(i => Complex.FromPolarCoordinates(1, -2 * Math.PI * i / size)).ToArray();
    private int _position;
    private double _left, _right;
    public AudioAnalysisFrame? Push(float left, float right, int sampleRate)
    {
        _samples[_position++] = (left + right) * .5f;
        _left += left * left; _right += right * right;
        if (_position < Size) return null;
        if (_left + _right < 1e-9)
        {
            _position = 0; _left = _right = 0;
            return AudioAnalysisFrame.Silent;
        }
        var bins = _bins;
        var wave = new float[128];
        for (int i = 0; i < Size; i++) bins[i] = new Complex(_samples[i] * Window[i], 0);
        for (int i = 0; i < wave.Length; i++) wave[i] = _samples[i * Size / wave.Length];
        for (int i = 1, j = 0; i < Size; i++)
        {
            int bit = Size >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (bins[i], bins[j]) = (bins[j], bins[i]);
        }
        for (int length = 2; length <= Size; length <<= 1)
        {
            int stride = Size / length;
            for (int start = 0; start < Size; start += length)
            {
                for (int j = 0; j < length / 2; j++)
                {
                    var a = bins[start + j]; var b = bins[start + j + length / 2] * Rotations[j * stride];
                    bins[start + j] = a + b; bins[start + j + length / 2] = a - b;
                }
            }
        }
        var spectrum = new float[48]; double bass = 0;
        for (int band = 0; band < spectrum.Length; band++)
        {
            int lo = Math.Max(1, (int)(20 * Math.Pow(1000, band / 48d) * Size / sampleRate));
            int hi = Math.Min(Size / 2, Math.Max(lo + 1, (int)(20 * Math.Pow(1000, (band + 1) / 48d) * Size / sampleRate)));
            double magnitude = 0;
            for (int bin = lo; bin < hi; bin++) magnitude = Math.Max(magnitude, bins[bin].Magnitude * 4 / Size);
            spectrum[band] = magnitude < .00001 ? 0 : (float)Math.Clamp((20 * Math.Log10(magnitude) + 65) / 65, 0, 1);
            if (band < 14) bass = Math.Max(bass, magnitude);
        }
        var result = new AudioAnalysisFrame(spectrum, wave, Math.Clamp(Math.Sqrt(_left / Size), 0, 1), Math.Clamp(Math.Sqrt(_right / Size), 0, 1), Math.Clamp(bass * 3, 0, 1));
        _position = 0; _left = _right = 0;
        return result;
    }
}
