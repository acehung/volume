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
    private bool _rackOnLeft = Preferences.Default.Get("rackOnLeft", false);

    private void InitializePresentation()
    {
        ApplyStudioPalette();
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is "StudioTheme" or "IsDarkTheme") ApplyStudioPalette();
            if (e.PropertyName == "WindowMaterial") ApplyStudioPalette();
            if (e.PropertyName == "CoverAccent") ApplyStudioAccent();
            if (e.PropertyName is "IsCompactMode" or "MiniOpacity" or "MiniAutoCollapse")
            {
                _miniLastInteraction = DateTime.UtcNow;
                SetMiniCollapsed(false);
                _viewModel.SetMiniCollapsed(false);
            }
            if (e.PropertyName is "Volume" or "MusicVolume" or "BrowserVolume" or "IsMusicAvailable" or "IsBrowserAvailable") _viewModel.RefreshMiniVolume();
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
            if (_viewModel.IsCompactMode && _viewModel.MiniAutoCollapse && !_miniHovered && !MiniHasFocus() && DateTime.UtcNow - _miniLastInteraction > TimeSpan.FromSeconds(4)) SetMiniCollapsed(true);
            if (_viewModel.IsCompactMode) _viewModel.RefreshMiniTargets();
            if (++_metadataTicks >= 3) { _metadataTicks = 0; await RefreshMiniMetadata(); }
        };
    }
    private void TouchMini() { _miniLastInteraction = DateTime.UtcNow; SetMiniCollapsed(false); }
    private void SetMiniCollapsed(bool collapsed)
    {
        if (_miniCollapsed == collapsed) return;
        _miniCollapsed = collapsed; MiniDetails.IsVisible = !collapsed; _viewModel.SetMiniCollapsed(collapsed);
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
        if (Width < 1000) return;
        Grid.SetColumn(MainStage, _rackOnLeft ? 2 : 1); Grid.SetColumn(MixerPanel, _rackOnLeft ? 1 : 2);
        StudioGrid.ColumnDefinitions[1].Width = new GridLength(_rackOnLeft ? .88 : 1, GridUnitType.Star);
        StudioGrid.ColumnDefinitions[2].Width = new GridLength(_rackOnLeft ? 1 : .88, GridUnitType.Star);
    }
    private static Element? GestureOwner(object? sender) => sender is GestureRecognizer gesture ? gesture.Parent : sender as Element;
    private void OnPanelDragStarting(object? sender, DragStartingEventArgs e)
    {
        e.Data.Properties["studioPanel"] = GestureOwner(sender) is Label label && label.Text.Contains("Master") ? "main" : "mixer";
    }
    private void OnPanelDrop(object? sender, DropEventArgs e)
    {
        var target=GestureOwner(sender);
        if (e.Data.Properties.TryGetValue("studioPanel", out var source) &&
            ((ReferenceEquals(target, MainStage) && source?.ToString()=="mixer") ||
             (ReferenceEquals(target, MixerPanel) && source?.ToString()=="main"))) SwapPanels();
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
        if (_viewModel.ApplyWindowMaterial()) Resources["StudioBackground"] = Colors.Transparent;
        ApplyStudioAccent();
    }
    private void ApplyStudioAccent()
    {
        var hex = _viewModel.CoverAccent ? _coverThemeAccent : null;
        var color = Color.FromArgb(hex ?? (_viewModel.IsDarkTheme ? "#C2B3FF" : "#5B3CC4"));
        if (hex is not null && !_viewModel.IsDarkTheme)
            color=Color.FromRgb((byte)(color.Red*127),(byte)(color.Green*127),(byte)(color.Blue*127));
        Resources["StudioAccent"] = color;
        var luminance=.2126*color.Red+.7152*color.Green+.0722*color.Blue;
        Resources["StudioAccentText"] = luminance>.55 ? Color.FromArgb("#101420") : Colors.White;
    }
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
            _viewModel.MiniCover = info?.Cover is { Length: >0 } bytes ? ImageSource.FromStream(() => new MemoryStream(bytes)) : null;
            _coverThemeAccent = info?.Cover is { Length: >0 } ? info.Accent : null;
            ApplyStudioAccent();
#else
            _viewModel.MiniTrackTitle = _viewModel.SelectedTrackTitle ?? "Virtual Volume";
#endif
        }
        catch { /* Media permission or an exited player must not disrupt volume controls. */ }
        finally { _metadataBusy = false; }
    }
}
