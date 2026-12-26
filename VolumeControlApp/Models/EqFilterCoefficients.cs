using System.Numerics;

namespace VolumeControlApp.Models;

internal readonly record struct EqFilterCoefficients(double B0, double B1, double B2, double A1, double A2)
{
    public const int SampleRate = 48000;

    public static EqFilterCoefficients Create(EqBand band)
    {
        var frequency = Math.Clamp(band.Frequency, 20, 20000);
        var q = Math.Clamp(band.Q, 0.3, 8);
        var angle = 2 * Math.PI * frequency / SampleRate;
        var cos = Math.Cos(angle);
        var sin = Math.Sin(angle);
        var alpha = sin / (2 * q);
        var gain = Math.Pow(10, Math.Clamp(band.GainDb, -12, 12) / 40);
        var shelf = 2 * Math.Sqrt(gain) * alpha;
        var plus = gain + 1;
        var minus = gain - 1;

        return band.FilterType switch
        {
            EqFilterType.LowPass => Normalize((1 - cos) / 2, 1 - cos, (1 - cos) / 2, 1 + alpha, -2 * cos, 1 - alpha),
            EqFilterType.HighPass => Normalize((1 + cos) / 2, -(1 + cos), (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha),
            EqFilterType.LowShelf => Normalize(gain * (plus - minus * cos + shelf), 2 * gain * (minus - plus * cos),
                gain * (plus - minus * cos - shelf), plus + minus * cos + shelf, -2 * (minus + plus * cos), plus + minus * cos - shelf),
            EqFilterType.HighShelf => Normalize(gain * (plus + minus * cos + shelf), -2 * gain * (minus + plus * cos),
                gain * (plus + minus * cos - shelf), plus - minus * cos + shelf, 2 * (minus - plus * cos), plus - minus * cos - shelf),
            _ => Normalize(1 + alpha * gain, -2 * cos, 1 - alpha * gain, 1 + alpha / gain, -2 * cos, 1 - alpha / gain)
        };
    }

    public double GainAt(Complex z, Complex zSquared) =>
        20 * Math.Log10(Math.Max(1e-12, ((B0 + B1 * z + B2 * zSquared) / (1 + A1 * z + A2 * zSquared)).Magnitude));

    public static double CalculateHeadroom(EqFilterCoefficients[] filters)
    {
        if (filters.Length == 0)
            return 0;

        var maxGain = 0d;
        for (var i = 0; i <= 512; i++)
        {
            var frequency = 10 * Math.Pow(2400, i / 512d);
            var z = Complex.FromPolarCoordinates(1, -2 * Math.PI * frequency / SampleRate);
            var squared = z * z;
            maxGain = Math.Max(maxGain, filters.Sum(filter => filter.GainAt(z, squared)));
        }

        return maxGain < 0.01 ? 0 : Math.Ceiling((maxGain + 0.25) * 10) / 10;
    }

    private static EqFilterCoefficients Normalize(double b0, double b1, double b2, double a0, double a1, double a2) =>
        new(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
}
