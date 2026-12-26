using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Maui.Storage;

namespace VolumeControlApp.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty] private string _studioTheme = Preferences.Default.Get("studioTheme", "Midnight");
    [ObservableProperty] private string _windowMaterial = Preferences.Default.Get("windowMaterial", "Solid");
    [ObservableProperty] private bool _coverAccent = Preferences.Default.Get("coverAccent", false);
    [ObservableProperty] private bool _miniAutoCollapse = Preferences.Default.Get("miniAutoCollapse", true);
    [ObservableProperty] private double _miniOpacity = Math.Clamp(Preferences.Default.Get("miniOpacity", 1d), .45, 1);
    [ObservableProperty] private string _miniTarget = "Master";
    [ObservableProperty] private string _miniTrackTitle = "Virtual Volume";
    [ObservableProperty] private string _miniTrackArtist = "Âm lượng hệ thống";
    [ObservableProperty] private ImageSource? _miniCover;
    public IReadOnlyList<string> StudioThemes { get; } = new[] { "Midnight", "Graphite", "Titanium", "OLED Black" };
    public IReadOnlyList<string> WindowMaterials { get; } = new[] { "Solid", "Mica", "Acrylic" };
    public IReadOnlyList<string> MiniTargets => new[] { "Master", "Music", "Browser" }.Concat(_miniChannels.Where(c => c.Key.StartsWith("process:", StringComparison.OrdinalIgnoreCase)).Select(c => c.Key[8..])).Concat(string.IsNullOrEmpty(MiniTarget) ? Array.Empty<string>() : new[] { MiniTarget }).Distinct().ToArray();
    private IReadOnlyList<Services.AudioMixerChannel> _miniChannels = Array.Empty<Services.AudioMixerChannel>();
    public void RefreshMiniTargets()
    {
        var channels=ApplicationChannels;
        var oldKeys=string.Join("|",_miniChannels.Select(c=>c.Key));
        var newKeys=string.Join("|",channels.Select(c=>c.Key));
        _miniChannels=channels;
        if (oldKeys != newKeys) OnPropertyChanged(nameof(MiniTargets));
        RefreshMiniVolume();
    }
    public double MiniVolume
    {
        get => MiniTarget switch { "Music" => MusicVolume, "Browser" => BrowserVolume, "Master" => Volume, _ => _miniChannels.FirstOrDefault(c=>c.Key=="process:"+MiniTarget)?.Volume ?? 0 };
        set
        {
            value = Math.Clamp(value, 0, 1);
            switch (MiniTarget) { case "Music": if (IsMusicAvailable) MusicVolume = value; break; case "Browser": if (IsBrowserAvailable) BrowserVolume = value; break; case "Master": Volume = value; break; default: SetApplicationVolume("process:"+MiniTarget,value); _miniChannels=_miniChannels.Select(c=>c.Key=="process:"+MiniTarget?c with { Volume=value }:c).ToArray(); break; }
            OnPropertyChanged(); OnPropertyChanged(nameof(MiniVolumeText)); OnPropertyChanged(nameof(MiniHeaderText));
        }
    }
    public string MiniVolumeText => $"{MiniVolume:P0}";
    public string MiniHeaderText => $"{MiniTarget} · {MiniVolume:P0}";
    public bool MiniTargetAvailable => MiniTarget switch { "Music" => IsMusicAvailable, "Browser" => IsBrowserAvailable, "Master" => true, _ => _miniChannels.Any(c=>c.Key=="process:"+MiniTarget && c.IsAvailable) };
    partial void OnMiniTargetChanged(string value) => RefreshMiniVolume();
    public void RefreshMiniVolume() { OnPropertyChanged(nameof(MiniVolume)); OnPropertyChanged(nameof(MiniVolumeText)); OnPropertyChanged(nameof(MiniHeaderText)); OnPropertyChanged(nameof(MiniTargetAvailable)); }
    partial void OnStudioThemeChanged(string value) => Preferences.Default.Set("studioTheme", value);
    partial void OnWindowMaterialChanged(string value) => Preferences.Default.Set("windowMaterial", value);
    partial void OnCoverAccentChanged(bool value) => Preferences.Default.Set("coverAccent", value);
    partial void OnMiniAutoCollapseChanged(bool value) => Preferences.Default.Set("miniAutoCollapse", value);
    partial void OnMiniOpacityChanged(double value) => Preferences.Default.Set("miniOpacity", Math.Clamp(value, .45, 1));
    public void SetMiniCollapsed(bool collapsed)
    {
#if WINDOWS
        if (_windowModeService is Platforms.Windows.WindowsWindowModeService windows)
            windows.SetMiniPresentation(collapsed, MiniOpacity);
#endif
    }
    public bool ApplyWindowMaterial()
    {
#if WINDOWS
        if (_windowModeService is Platforms.Windows.WindowsWindowModeService windows)
            return windows.SetMaterial(StudioTheme == "OLED Black" && IsDarkTheme ? "Solid" : WindowMaterial);
#endif
        return false;
    }
    public void FinishMiniDrag()
    {
#if WINDOWS
        if (_windowModeService is Platforms.Windows.WindowsWindowModeService windows) windows.SnapMiniWindow();
#endif
    }
}
