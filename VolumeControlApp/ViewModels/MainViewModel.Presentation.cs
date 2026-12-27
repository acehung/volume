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
    [ObservableProperty] private string _miniTrackTitle = "Virtual Volume";
    [ObservableProperty] private string _miniTrackArtist = "Âm lượng hệ thống";
    [ObservableProperty] private ImageSource? _miniCover;
    public IReadOnlyList<string> StudioThemes { get; } = new[] { "Midnight", "Graphite", "Titanium", "OLED Black" };
    public IReadOnlyList<string> WindowMaterials { get; } = new[] { "Solid", "Mica", "Acrylic" };
    partial void OnStudioThemeChanged(string value) => Preferences.Default.Set("studioTheme", value);
    partial void OnWindowMaterialChanged(string value) => Preferences.Default.Set("windowMaterial", value);
    partial void OnCoverAccentChanged(bool value) => Preferences.Default.Set("coverAccent", value);
    partial void OnMiniAutoCollapseChanged(bool value) => Preferences.Default.Set("miniAutoCollapse", value);
    partial void OnMiniOpacityChanged(double value) => SaveSoon("miniOpacity", Math.Clamp(value, .45, 1));
    public bool IsWindowOnScreen =>
#if WINDOWS
        (_windowModeService as Platforms.Windows.WindowsWindowModeService)?.IsWindowOnScreen ?? true;
#else
        true;
#endif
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
