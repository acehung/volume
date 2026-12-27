using VolumeControlApp.Controls;

namespace VolumeControlApp;

public partial class MainPage
{
    private ViewSwitcher _sections = null!;
    private ViewSwitcher _settingsTabs = null!;
    private ViewSwitcher _rackTabs = null!;
    private ViewSwitcher _stackedPanels = null!;

    private void InitializeMotion()
    {
        _sections = new(DashboardSection, DevicesSection, ProfilesSection, SettingsSection);
        _settingsTabs = new(AudioTabView, ControlsTabView, AppearanceTabView, SoundTabView, StartupTabView);
        _rackTabs = new(EqTabView, RoomTabView, MonitoringTabView);
        _stackedPanels = new(MainStage, MixerPanel);
        ViewTransitions.Enabled = _viewModel.EnableTransitions;
        foreach (var container in new View[] { StudioGrid, MainStage, DashboardSection })
            ViewTransitions.RegisterWebContent(container, MainKnob);
        ViewTransitions.RegisterWebContent(MiniPanel, MiniKnob);
        ShowSection(animate: false);
        ShowSettingsTab(animate: false);
        ShowRackTab(animate: false);
    }

    private void ShowSection(bool animate)
    {
        var (view, button) = _viewModel.ActiveNavSection switch
        {
            "Devices" => ((View)DevicesSection, NavDevices),
            "Profiles" => (ProfilesSection, NavProfiles),
            "Settings" => (SettingsSection, NavSettings),
            _ => (DashboardSection, NavDashboard)
        };
        _sections.Show(view, animate);
        NavPill.Select(button, animate && ViewTransitions.Enabled);
    }

    private void ShowSettingsTab(bool animate)
    {
        var (view, button) = _viewModel.ActiveSettingsTab switch
        {
            "Controls" => ((View)ControlsTabView, TabControls),
            "Appearance" => (AppearanceTabView, TabAppearance),
            "Sound" => (SoundTabView, TabSound),
            "Startup" => (StartupTabView, TabStartup),
            _ => (AudioTabView, TabAudio)
        };
        _settingsTabs.Show(view, animate);
        SettingsPill.Select(button, animate && ViewTransitions.Enabled);
    }

    private void ShowRackTab(bool animate)
    {
        var (view, button) = _viewModel.ActiveStudioSubTab switch
        {
            "Room" => ((View)RoomTabView, RackRoom),
            "Monitoring" => (MonitoringTabView, RackMonitoring),
            _ => (EqTabView, RackEq)
        };
        _rackTabs.Show(view, animate);
        RackPill.Select(button, animate && ViewTransitions.Enabled);
    }
}
