namespace VolumeControlApp;

public partial class MainPage
{
    private IDispatcherTimer? _presentationTimer;
    private DateTime _miniLastInteraction = DateTime.UtcNow;
    private bool _miniCollapsed;
    private bool _miniHovered;
    private bool _metadataBusy;
    private string? _coverThemeAccent;
    private int _metadataTicks;
    private int _targetTicks;
    private bool _rackOnLeft = Preferences.Default.Get("rackOnLeft", false);

    private bool _windowVisible = true;
    // Minimised or in the tray: stop drawing, capturing audio and polling for things nobody can see.
    private void SetWindowVisible(bool visible)
    {
        if (_windowVisible == visible) return;
        _windowVisible = visible;
        UpdateActivity();
        if (_mixerTimer is not null) _mixerTimer.Interval = TimeSpan.FromMilliseconds(visible ? 200 : 1000);
        if (visible)
        {
            _miniLastInteraction = DateTime.UtcNow;
            _metadataTicks = 3;
            _presentationTimer?.Start();
            _viewModel.RefreshMixerChannelsInternal();
#if WINDOWS
            _ = _viewModel.Update.CheckDailyAsync();
#endif
        }
        else
        {
            _presentationTimer?.Stop();
            _viewModel.FlushPreferences();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        }
    }
    private void UpdateActivity()
    {
        var compact = _viewModel.IsCompactMode;
        var stage = _windowVisible && !_remoteOpen && !compact && _viewModel.IsDashboardSection && !(StackedLayout && _showMixer);
        var mini = _windowVisible && compact && !_miniCollapsed;
        MainKnob.IsActive = stage && _viewModel.UseKnob;
        MiniKnob.IsActive = mini;
        _viewModel.SetMiniActive(mini);
        // The speakers of the "Không gian" tab also move with the sound.
        var room = _windowVisible && !_remoteOpen && !compact && _viewModel.IsRoomSubTab && (!StackedLayout || _showMixer);
        RoomView.IsActive = room;
        _viewModel.SetVisualsActive(stage || mini || room);
#if ANDROID
        ShowPhoneDevices(_onScreen && !_remoteOpen && _viewModel.IsDevicesSection && !(StackedLayout && _showMixer));
#endif
    }
#if ANDROID
    private bool _onScreen = true;
    private ViewModels.PhoneDevicesViewModel? _phoneDevices;

    // The laptop is asked for its devices only while they are being looked at.
    private void ShowPhoneDevices(bool visible)
    {
        if (visible && _phoneDevices is null)
            PhoneDevices.BindingContext = _phoneDevices = IPlatformApplication.Current?.Services.GetService<ViewModels.PhoneDevicesViewModel>();
        _phoneDevices?.SetActive(visible);
    }

    internal void SetOnScreen(bool onScreen)
    {
        _onScreen = onScreen;
        MainActivity.VolumeStep = onScreen ? StepVolumeByKey : null;
        if (_mixerTimer is null || _remoteOpen) { UpdateActivity(); return; }
        // Behind another app nothing is polled or drawn.
        if (onScreen)
        {
            _mixerTimer.Start();
            _viewModel.StartStudioMonitoring();
            _viewModel.RefreshOutputRouting();
        }
        else
        {
            _mixerTimer.Stop();
            _viewModel.StopStudioMonitoring();
        }
        SetWindowVisible(onScreen);
        UpdateActivity();
    }

    // Only while the knob or slider shows the result; elsewhere Android shows its own volume bar and the knob follows.
    private bool StepVolumeByKey(bool louder)
    {
        if (_remoteOpen || _viewModel.IsCompactMode || !_viewModel.IsDashboardSection || StackedLayout && _showMixer || !_viewModel.IsSystemVolumeAvailable) return false;
        (louder ? _viewModel.StepUpCommand : _viewModel.StepDownCommand).Execute(null);
        return true;
    }
#endif
    private void InitializePresentation()
    {
        _viewModel.LoadBackgroundPhotos();
        ApplyPhotoFit();
        ApplyStudioPalette();
        SetUpNavigationButtons();
        InitializeMotion();
#if WINDOWS
        _viewModel.IsChoosingMiniTarget = () => MiniTargetPicker.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ComboBox { IsDropDownOpen: true };
#endif
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is "StudioTheme" or "IsDarkTheme") ApplyStudioPalette();
            if (e.PropertyName == "WindowMaterial") ApplyStudioPalette();
            if (e.PropertyName is "HasBackgroundPhoto" or "PanelOpacity") { ApplySurfaces(); UpdateSelectionVisuals(); }
            if (e.PropertyName == "PhotoFit") ApplyPhotoFit();
            if (e.PropertyName == "CoverAccent") { ApplyStudioAccent(); _metadataTicks = 3; }
            if (e.PropertyName == "EnableTransitions") Controls.ViewTransitions.Enabled = _viewModel.EnableTransitions;
            if (e.PropertyName == "ActiveNavSection") ShowSection(animate: true);
            if (e.PropertyName == "ActiveSettingsTab") ShowSettingsTab(animate: true);
            if (e.PropertyName == "ActiveStudioSubTab") ShowRackTab(animate: true);
            if (e.PropertyName == "IsCompactMode") Controls.ViewTransitions.Reveal(_viewModel.IsCompactMode ? MiniPanel : StudioGrid);
            if (e.PropertyName is "ActiveNavSection" or "UseKnob" or "ActiveStudioSubTab") UpdateActivity();
            if (e.PropertyName is "ActiveNavSection" or "ActiveSettingsTab" or "ActiveStudioSubTab" or "IsMuted" or "IsDimmed" or "EqBypassed") UpdateSelectionVisuals();
            if (e.PropertyName is "IsCompactMode" or "MiniOpacity" or "MiniAutoCollapse")
            {
                _miniLastInteraction = DateTime.UtcNow;
                SetMiniCollapsed(false);
                _viewModel.SetMiniCollapsed(false);
                _metadataTicks = 3;
                if (_viewModel.IsCompactMode) _ = _viewModel.RefreshOpenTargetsAsync();
                UpdateActivity();
            }
            if (e.PropertyName is "Volume") _viewModel.RefreshMiniVolume();
        };
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => { _miniHovered = true; TouchMini(); };
        pointer.PointerExited += (_, _) => { _miniHovered = false; _miniLastInteraction = DateTime.UtcNow; };
        MiniPanel.GestureRecognizers.Add(pointer);
        MiniPanel.HandlerChanged += (_, _) => AttachMiniNativeInput();
        SizeChanged += (_, _) => ApplyPanelOrder();
        Loaded += (_, _) => { ApplyStudioPalette(); ApplyPanelOrder(); _presentationTimer?.Start(); };
        Unloaded += (_, _) => _presentationTimer?.Stop();
        _presentationTimer = Dispatcher.CreateTimer();
        _presentationTimer.Interval = TimeSpan.FromSeconds(1);
        _presentationTimer.Tick += async (_, _) =>
        {
            if (_viewModel.IsCompactMode && _viewModel.MiniAutoCollapse && !_miniHovered && !MiniHasFocus() && _viewModel.IsChoosingMiniTarget?.Invoke() != true && DateTime.UtcNow - _miniLastInteraction > TimeSpan.FromSeconds(4)) SetMiniCollapsed(true);
            if (_viewModel.IsCompactMode && !_miniCollapsed)
            {
                _viewModel.RefreshMiniTargets();
                if (++_targetTicks >= 3) { _targetTicks = 0; _ = _viewModel.RefreshOpenTargetsAsync(); }
            }
            if (++_metadataTicks >= 3 && (_viewModel.IsCompactMode || _viewModel.CoverAccent)) { _metadataTicks = 0; await RefreshMiniMetadata(); }
        };
    }
    private void SetUpNavigationButtons()
    {
#if WINDOWS
        // Asked once the start is over; after that whenever the window is opened again, at most once a day.
        Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(10), () => _ = _viewModel.Update.CheckDailyAsync());
        foreach (var button in new[] { NavDashboard, NavDevices, NavProfiles, NavSettings })
            button.HandlerChanged += (_, _) =>
            {
                // MAUI has no cross-platform content alignment for buttons.
                if (button.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.Button native)
                    native.HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left;
            };
#endif
    }

    // Selected/unselected colours are assigned here because triggers holding DynamicResource
    // values keep the previous palette after they are released.
    private void UpdateSelectionVisuals()
    {
        var accent = (Color)Resources["StudioAccent"];
        var selected = (Color)Resources["StudioSelected"];
        var muted = (Color)Resources["StudioMuted"];
        void Paint(Button button, bool isSelected, Color background, Color text)
        {
            button.BackgroundColor = isSelected ? selected : background;
            button.TextColor = isSelected ? accent : text;
        }
        // The background of the selected tab is the SelectionPill behind the buttons.
        void Tab(Button button, bool isSelected) => button.TextColor = isSelected ? accent : muted;
        void Nav(Button button, Microsoft.Maui.Controls.Shapes.Path icon, bool isSelected)
        {
            Tab(button, isSelected);
            icon.Fill = new SolidColorBrush(isSelected ? accent : muted);
        }
        void Toggle(Button button, bool isOn) => Paint(button, isOn, (Color)Resources["StudioRaised"], (Color)Resources["StudioText"]);

        BrandMark.TextColor = accent;
        NavPill.PillColor = SettingsPill.PillColor = RackPill.PillColor = selected;
        Nav(NavDashboard, IconDashboard, _viewModel.IsDashboardSection);
        Nav(NavDevices, IconDevices, _viewModel.IsDevicesSection);
        Nav(NavProfiles, IconProfiles, _viewModel.IsProfilesSection);
        Nav(NavSettings, IconSettings, _viewModel.IsSettingsSection);
        Tab(TabAudio, _viewModel.IsAudioTab);
        Tab(TabControls, _viewModel.IsControlsTab);
        Tab(TabAppearance, _viewModel.IsAppearanceTab);
        Tab(TabSound, _viewModel.IsSoundTab);
        Tab(TabStartup, _viewModel.IsStartupTab);
        Tab(RackEq, _viewModel.IsEqSubTab);
        Tab(RackRoom, _viewModel.IsRoomSubTab);
        Tab(RackMonitoring, _viewModel.IsMonitoringSubTab);
        Toggle(MainMute, _viewModel.IsMuted);
        Toggle(RackMute, _viewModel.IsMuted);
        Toggle(MiniMute, _viewModel.IsMuted);
        Toggle(MainDim, _viewModel.IsDimmed);
        Toggle(RackDim, _viewModel.IsDimmed);
        Toggle(EqBypass, !_viewModel.EqBypassed);
    }
    private void TouchMini() { _miniLastInteraction = DateTime.UtcNow; SetMiniCollapsed(false); }
    private void SetMiniCollapsed(bool collapsed)
    {
        if (_miniCollapsed == collapsed) return;
        _miniCollapsed = collapsed; MiniDetails.IsVisible = !collapsed; _viewModel.SetMiniCollapsed(collapsed);
        if (!collapsed && _viewModel.IsCompactMode) _ = _viewModel.RefreshOpenTargetsAsync();
        UpdateActivity();
    }
    private void AttachMiniNativeInput()
    {
#if WINDOWS
        if (MiniPanel.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement native)
        {
            native.PointerWheelChanged += (_, e) =>
            {
                if (!_viewModel.IsCompactMode) return;
                TouchMini();
                var delta = e.GetCurrentPoint(native).Properties.MouseWheelDelta;
                _viewModel.MiniVolume += Math.Sign(delta) * _viewModel.StepPercent / 100d;
                _viewModel.RegisterGesture(); e.Handled = true;
            };
            native.GotFocus += (_, _) => TouchMini();
        }
#endif
    }
    private bool MiniHasFocus()
    {
#if WINDOWS
        if (MiniPanel.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement native && native.XamlRoot is not null)
        {
            var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(native.XamlRoot) as Microsoft.UI.Xaml.DependencyObject;
            while (focused is not null) { if (ReferenceEquals(focused, native)) return true; focused = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(focused); }
        }
#endif
        return false;
    }
    private void OnSwapPanelsClicked(object? sender, EventArgs e) => SwapPanels();
    private void SwapPanels() { _rackOnLeft = !_rackOnLeft; Preferences.Default.Set("rackOnLeft", _rackOnLeft); ApplyPanelOrder(); }
    private void ApplyPanelOrder()
    {
        if (Width < WideLayoutWidth) return;
        Grid.SetColumn(MainStage, _rackOnLeft ? 2 : 1); Grid.SetColumn(MixerPanel, _rackOnLeft ? 1 : 2);
        StudioGrid.ColumnDefinitions[1].Width = new GridLength(_rackOnLeft ? .88 : 1, GridUnitType.Star);
        StudioGrid.ColumnDefinitions[2].Width = new GridLength(_rackOnLeft ? 1 : .88, GridUnitType.Star);
    }
    private static Element? GestureOwner(object? sender) => sender is GestureRecognizer gesture ? gesture.Parent : sender as Element;
    private void OnPanelDragStarting(object? sender, DragStartingEventArgs e)
    {
        e.Data.Properties["studioPanel"] = ReferenceEquals(GestureOwner(sender), MainPanelHandle) ? "main" : "mixer";
    }
    private void OnPanelDrop(object? sender, DropEventArgs e)
    {
        var target=GestureOwner(sender);
        if (e.Data.Properties.TryGetValue("studioPanel", out var source) &&
            ((ReferenceEquals(target, MainStage) && source?.ToString()=="mixer") ||
             (ReferenceEquals(target, MixerPanel) && source?.ToString()=="main"))) SwapPanels();
    }
    private Color _surface = Colors.Black;
    private Color _raised = Colors.Black;
    // Panels become translucent only while a photo is shown behind them.
    private void ApplySurfaces()
    {
        var opacity = _viewModel.HasBackgroundPhoto ? (float)_viewModel.PanelOpacity : 1f;
        Resources["StudioKnobSurface"] = _surface; // the 3D knob needs an opaque panel
        Resources["StudioSurface"] = _surface.WithAlpha(opacity);
        Resources["StudioRaised"] = _raised.WithAlpha(opacity);
    }
    private void ApplyPhotoFit() => PhotoImage.Aspect = _viewModel.PhotoFit switch
    {
        "Vừa khung" => Aspect.AspectFit,
        "Kéo giãn" => Aspect.Fill,
        _ => Aspect.AspectFill
    };
    private void OnPhotoClicked(object? sender, EventArgs e)
    {
        if (sender is ImageButton { CommandParameter: ViewModels.BackgroundPhoto photo }) _viewModel.SelectedPhoto = photo;
    }
    private void ApplyStudioPalette()
    {
        var theme = _viewModel.IsDarkTheme ? _viewModel.StudioTheme : "Light";
        var palette = theme switch
        {
            "Graphite" => new[] { "#17191C", "#22252A", "#30343B", "#404650", "#F2F4F7", "#B6BDC8", "#363049" },
            "Titanium" => new[] { "#25282D", "#30353C", "#414852", "#545F6E", "#FFFFFF", "#CCD4DF", "#48405E" },
            "OLED Black" => new[] { "#000000", "#090A0C", "#15171C", "#30353E", "#F4F6FA", "#ADB8C9", "#241D36" },
            "Light" => new[] { "#EEF1F8", "#FFFFFF", "#EDF0F8", "#D5DCEE", "#172039", "#505C77", "#E9E1FF" },
            _ => new[] { "#101420", "#191F31", "#252D43", "#36415C", "#F2F5FF", "#AAB6D1", "#332953" }
        };
        var keys = new[] { "StudioBackground", "StudioSurface", "StudioRaised", "StudioStroke", "StudioText", "StudioMuted", "StudioSelected" };
        for (var i=0; i<keys.Length; i++) Resources[keys[i]] = Color.FromArgb(palette[i]);
        Resources["StudioScrim"] = Color.FromArgb(palette[0]);
        _surface = Color.FromArgb(palette[1]);
        _raised = Color.FromArgb(palette[2]);
        ApplySurfaces();
        if (_viewModel.ApplyWindowMaterial()) Resources["StudioBackground"] = Colors.Transparent;
        ApplyWindowChrome();
        ApplyStudioAccent();
    }
    // The native caption strip sits outside the page, so it has to be coloured separately.
    private void ApplyWindowChrome()
    {
#if WINDOWS
        if (Window?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window { Content: Microsoft.UI.Xaml.Controls.Panel root }) return;
        root.RequestedTheme = _viewModel.IsDarkTheme ? Microsoft.UI.Xaml.ElementTheme.Dark : Microsoft.UI.Xaml.ElementTheme.Light;
        ((Color)Resources["StudioBackground"]).ToRgba(out var red, out var green, out var blue, out var alpha);
        root.Background = alpha == 0 ? null : new Microsoft.UI.Xaml.Media.SolidColorBrush(global::Windows.UI.Color.FromArgb(alpha, red, green, blue));
        HideCaptionTitle(root);
#endif
    }
#if WINDOWS
    // The caption text keeps the system theme's colour and is unreadable on the opposite palette;
    // the name is already shown in the sidebar and the taskbar still uses Window.Title.
    private static bool HideCaptionTitle(Microsoft.UI.Xaml.DependencyObject parent)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is Microsoft.UI.Xaml.Controls.TextBlock { Name: "AppTitle" } title)
            {
                title.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
                return true;
            }
            if (HideCaptionTitle(child)) return true;
        }
        return false;
    }
#endif
    private void ApplyStudioAccent()
    {
        var hex = _viewModel.CoverAccent ? _coverThemeAccent : null;
        var color = Color.FromArgb(hex ?? (_viewModel.IsDarkTheme ? "#C2B3FF" : "#5B3CC4"));
        if (hex is not null && !_viewModel.IsDarkTheme)
            color=Color.FromRgb((byte)(color.Red*127),(byte)(color.Green*127),(byte)(color.Blue*127));
        Resources["StudioAccent"] = color;
        var luminance=.2126*color.Red+.7152*color.Green+.0722*color.Blue;
        Resources["StudioAccentText"] = luminance>.55 ? Color.FromArgb("#101420") : Colors.White;
        UpdateSelectionVisuals();
    }
#if WINDOWS
    private Platforms.Windows.MiniMediaInfo? _shownMedia;
#endif
    private async Task RefreshMiniMetadata()
    {
        if (_metadataBusy) return;
        _metadataBusy = true;
        try
        {
#if WINDOWS
            var info = await Platforms.Windows.WindowsMediaMetadata.ReadAsync(_viewModel.IsPlaying && _viewModel.SelectedTrack?.IsMusic == true ? _viewModel.SelectedTrack.Source : null);
            _viewModel.MiniTrackTitle = info?.Title ?? _viewModel.SelectedTrackTitle ?? "Virtual Volume";
            _viewModel.MiniTrackArtist = info?.Artist ?? "Không có metadata đang phát";
            if (ReferenceEquals(info, _shownMedia)) return;
            _shownMedia = info;
            _viewModel.MiniCover = info?.Cover is { Length: >0 } bytes ? ImageSource.FromStream(() => new MemoryStream(bytes)) : null;
            var accent = info?.Cover is { Length: >0 } ? info.Accent : null;
            if (_coverThemeAccent == accent) return;
            _coverThemeAccent = accent;
            if (_viewModel.CoverAccent) ApplyStudioAccent();
#else
            _viewModel.MiniTrackTitle = _viewModel.SelectedTrackTitle ?? "Virtual Volume";
#endif
        }
        catch { /* Media permission or an exited player must not disrupt volume controls. */ }
        finally { _metadataBusy = false; }
    }
}
