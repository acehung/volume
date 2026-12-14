using VolumeControlApp.Models;

namespace VolumeControlApp.Services;

public interface ISystemEqualizer
{
    bool IsInstalled { get; }

    void Connect();

    void Apply(string? outputDeviceId, IEnumerable<EqBand> bands, bool bypassed);

    void Disable();
}
