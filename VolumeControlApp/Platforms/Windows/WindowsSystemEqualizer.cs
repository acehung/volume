using System.Text;
using Microsoft.Win32;
using VolumeControlApp.Models;
using VolumeControlApp.Services;

namespace VolumeControlApp.Platforms.Windows;

public sealed class WindowsSystemEqualizer : ISystemEqualizer
{
    private const string IncludeLine = "Include: VolumeControlApp.eq.txt";
    private const string FilterFileName = "VolumeControlApp.eq.txt";
    private const string Header = "# VolumeControlApp system EQ\r\n";
    private readonly Func<string?> _getConfigDirectory;

    public WindowsSystemEqualizer() : this(FindConfigDirectory) { }

    internal WindowsSystemEqualizer(Func<string?> getConfigDirectory) => _getConfigDirectory = getConfigDirectory;

    public bool IsInstalled => _getConfigDirectory() is not null;

    public void Connect()
    {
        var directory = RequireConfigDirectory();
        var mainConfig = Path.Combine(directory, "config.txt");
        using var file = File.Open(mainConfig, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        using var reader = new StreamReader(file, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        if (HasInclude(reader.ReadToEnd()))
            return;

        // Publish a neutral filter before connecting it to the existing configuration.
        WriteFilterFile(directory, Header);
        file.Seek(0, SeekOrigin.End);
        file.Write(reader.CurrentEncoding.GetBytes($"\r\n# VolumeControlApp\r\nDevice: all\r\n{IncludeLine}\r\n"));
        file.Flush(flushToDisk: true);
    }

    public void Apply(string? outputDeviceId, IEnumerable<EqBand> bands, bool bypassed)
    {
        var directory = RequireConfigDirectory();
        if (!HasInclude(File.ReadAllText(Path.Combine(directory, "config.txt"))))
            throw new InvalidOperationException("Equalizer APO chưa đọc cấu hình của VolumeControlApp. Hãy kết nối lại EQ hệ thống.");

        WriteFilterFile(directory, BuildConfiguration(outputDeviceId, bands, bypassed));
    }

    public void Disable()
    {
        if (_getConfigDirectory() is { } directory && File.Exists(Path.Combine(directory, FilterFileName)))
            WriteFilterFile(directory, Header);
    }

    internal static string BuildConfiguration(string? outputDeviceId, IEnumerable<EqBand> bands, bool bypassed)
    {
        var guidStart = outputDeviceId?.LastIndexOf('{') ?? -1;
        if (bypassed || guidStart < 0 || !Guid.TryParseExact(outputDeviceId![guidStart..], "B", out var endpoint))
            return Header;

        var active = bands.Where(band => band.IsEnabled && double.IsFinite(band.Frequency) && double.IsFinite(band.Q)
            && double.IsFinite(band.GainDb) && Enum.IsDefined(band.FilterType)).ToArray();
        if (active.Length == 0)
            return Header;

        var config = new StringBuilder(Header);
        config.Append(CultureInvariant($"Device: {endpoint:B}\r\nStage: post-mix\r\nChannel: all\r\n"));

        var headroom = EqFilterCoefficients.CalculateHeadroom(active.Select(EqFilterCoefficients.Create).ToArray());
        if (headroom > 0)
            config.Append(CultureInvariant($"Preamp: {-headroom:0.00} dB\r\n"));

        foreach (var band in active)
        {
            var type = band.FilterType switch
            {
                EqFilterType.LowShelf => "LSC",
                EqFilterType.HighShelf => "HSC",
                EqFilterType.LowPass => "LPQ",
                EqFilterType.HighPass => "HPQ",
                _ => "PK"
            };
            var frequency = Math.Clamp(band.Frequency, 20, 20000);
            var q = Math.Clamp(band.Q, 0.3, 8);
            var gain = Math.Clamp(band.GainDb, -12, 12);
            config.Append(CultureInvariant($"Filter: ON {type} Fc {frequency:0.##} Hz"));
            if (band.FilterType is not (EqFilterType.LowPass or EqFilterType.HighPass))
                config.Append(CultureInvariant($" Gain {gain:0.##} dB"));
            config.Append(CultureInvariant($" Q {q:0.###}\r\n"));
        }

        return config.ToString();
    }

    private string RequireConfigDirectory() => _getConfigDirectory()
        ?? throw new InvalidOperationException("Hãy cài Equalizer APO và bật nó cho thiết bị đầu ra trong Device Selector.");

    private static string? FindConfigDirectory()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.OpenSubKey(@"SOFTWARE\EqualizerAPO");
        var directory = key?.GetValue("ConfigPath") as string;
        if (string.IsNullOrWhiteSpace(directory) && key?.GetValue("InstallPath") is string installPath)
            directory = Path.Combine(installPath, "config");
        return directory is not null && Path.IsPathFullyQualified(directory) && File.Exists(Path.Combine(directory, "config.txt"))
            ? directory : null;
    }

    private static bool HasInclude(string config)
    {
        using var lines = new StringReader(config);
        while (lines.ReadLine() is { } line)
        {
            var colon = line.IndexOf(':');
            if (colon >= 0 && line[..colon].Trim().Equals("Include", StringComparison.OrdinalIgnoreCase)
                && line[(colon + 1)..].Trim().Equals(FilterFileName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static void WriteFilterFile(string directory, string text)
    {
        var path = Path.Combine(directory, FilterFileName);
        if (File.Exists(path) && File.ReadAllText(path) == text)
            return;

        var temporary = Path.Combine(directory, $"VolumeControlApp-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, text, Encoding.UTF8);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static string CultureInvariant(FormattableString text) => FormattableString.Invariant(text);
}
