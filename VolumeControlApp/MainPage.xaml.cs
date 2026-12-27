namespace VolumeControlApp;

public partial class MainPage : ContentPage
{
	private readonly ViewModels.MainViewModel _viewModel;
	private const double WideLayoutWidth = 920;
	private const double PhoneLayoutWidth = 640;
	private enum StudioLayout { Wide, TopBar, Phone }
	private StudioLayout _layout = StudioLayout.Wide;
	private bool StackedLayout => _layout != StudioLayout.Wide;
	private bool _showMixer;
	private bool _remoteOffered;
	// While the remote control covers this page its 3D knob is not loaded at all.
	private bool _remoteOpen = DeviceInfo.Platform == DevicePlatform.Android && ViewModels.RemoteViewModel.HasUsedRemote;
	private IDispatcherTimer? _mixerTimer;
	private int _mixerTicks;
	private bool _adjustingMixer;
	private double _lastPanX;
	private double _lastPanY;

	public MainPage(ViewModels.MainViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
		InitializePresentation();
		SizeChanged += OnPageSizeChanged;
		_viewModel.IsAdjustingMixer = () => _adjustingMixer;
		EqEditor.BandAdjusted += (_, _) => _viewModel.NotifyEqBandAdjusted();
		_viewModel.EqCurveInvalidated += (_, _) => EqEditor.Invalidate();
	}

	private void OnPageSizeChanged(object? sender, EventArgs e)
	{
		if (Width <= 0)
			return;

		// On short windows the volume knob matters more than the visualizer.
		VisualizerBlock.IsVisible = Height >= 640;

		var layout = Width >= WideLayoutWidth ? StudioLayout.Wide : Width >= PhoneLayoutWidth ? StudioLayout.TopBar : StudioLayout.Phone;
		if (_layout == layout)
			return;

		_layout = layout;
		var wide = layout == StudioLayout.Wide;
		var phone = layout == StudioLayout.Phone;
		var spacing = wide ? 14 : 8;
		StudioGrid.ColumnSpacing = phone ? 0 : spacing;
		StudioGrid.RowSpacing = wide ? 12 : 8;
		// The unused third row still contributes one RowSpacing at the bottom.
		StudioGrid.Padding = new Thickness(spacing, spacing, spacing, phone ? spacing : spacing - StudioGrid.RowSpacing);
		StudioGrid.ColumnDefinitions[0].Width = wide ? new GridLength(176) : phone ? GridLength.Star : GridLength.Auto;
		StudioGrid.ColumnDefinitions[1].Width = phone ? new GridLength(0) : GridLength.Star;
		StudioGrid.ColumnDefinitions[2].Width = wide ? new GridLength(0.88, GridUnitType.Star) : new GridLength(0);
		StudioGrid.RowDefinitions[1].Height = phone ? GridLength.Auto : GridLength.Star;
		StudioGrid.RowDefinitions[2].Height = phone ? GridLength.Star : new GridLength(0);

		Grid.SetRowSpan(NavigationPanel, wide ? 2 : 1);
		SidebarBrand.IsVisible = wide;
		NavigationMenu.Direction = wide ? Microsoft.Maui.Layouts.FlexDirection.Column : Microsoft.Maui.Layouts.FlexDirection.Row;
		NavigationMenu.Wrap = phone ? Microsoft.Maui.Layouts.FlexWrap.Wrap : Microsoft.Maui.Layouts.FlexWrap.NoWrap;
		NavigationPanel.Padding = wide ? new Thickness(10) : new Thickness(4);

		Grid.SetRow(StudioHeader, phone ? 1 : 0);
		Grid.SetColumn(StudioHeader, phone ? 0 : 1);
		Grid.SetColumnSpan(StudioHeader, phone ? 1 : 2);
		foreach (var panel in new View[] { MainStage, MixerPanel })
		{
			Grid.SetRow(panel, phone ? 2 : 1);
			Grid.SetColumn(panel, 0);
			Grid.SetColumnSpan(panel, wide || phone ? 1 : 3);
		}

		MixerToggle.IsVisible = !wide;
		ApplyPanelOrder();
		UpdateStudioPanel();
	}

	/// <summary>Pages opened on top go away with the screen, so the next one starts as if the app had just been opened.</summary>
	internal void OnScreenDestroyed()
	{
		_remoteOffered = false;
		_remoteOpen = ViewModels.RemoteViewModel.HasUsedRemote;
		UpdateActivity();
	}

#if ANDROID
	// By default Back destroys the screen, and reopening the app shows black while everything is rebuilt.
	protected override bool OnBackButtonPressed() =>
		Platform.CurrentActivity?.MoveTaskToBack(true) == true || base.OnBackButtonPressed();
#endif

	private async void OnRemoteClicked(object? sender, EventArgs e) => await OpenRemoteAsync();

	private async Task OpenRemoteAsync()
	{
		if (Navigation.ModalStack.Count == 0 && Handler?.MauiContext?.Services.GetService<RemotePage>() is { } page)
		{
			_remoteOffered = true; // after the first pairing, going back must not open it again
			_remoteOpen = true;
			UpdateActivity();
			page.Closed += (_, _) => { _remoteOpen = false; UpdateActivity(); };
			await Navigation.PushModalAsync(page);
		}
	}

	private void OnMixerClicked(object? sender, EventArgs e)
	{
		_showMixer = !_showMixer;
		UpdateStudioPanel(animate: true);
	}

	private void OnSectionClicked(object? sender, EventArgs e)
	{
		_showMixer = false;
		UpdateStudioPanel(animate: true);
	}

	private void UpdateStudioPanel(bool animate = false)
	{
		if (StackedLayout)
			_stackedPanels.Show(_showMixer ? MixerPanel : MainStage, animate);
		else
			_stackedPanels.ShowAll();
		MixerToggle.Text = _showMixer ? "Quay lại" : "Bộ trộn";
		UpdateActivity();
	}

	private void OnSliderDragCompleted(object? sender, EventArgs e) => _viewModel.RegisterGesture();

	private void OnMixerDragStarted(object? sender, EventArgs e) => _adjustingMixer = true;
	private void OnMixerDragCompleted(object? sender, EventArgs e) => _adjustingMixer = false;

	private void OnMixerTick(object? sender, EventArgs e)
	{
		var mixerVisible = MixerPanel.IsVisible && !_viewModel.IsCompactMode;
		if (mixerVisible && _viewModel.IsMonitoringSubTab)
			_viewModel.RefreshMicrophoneMeter();

		// Checked here because WinUI raises no visibility event when the window goes to the tray.
		SetWindowVisible(_viewModel.IsWindowOnScreen);
		if (!_windowVisible)
		{
			// In the tray only the output route has to be followed (for EQ and playback).
			_viewModel.RefreshOutputRouting(scanDevices: false);
			return;
		}

		if (++_mixerTicks >= 5)
		{
			_mixerTicks = 0;
			_viewModel.RefreshWebEqualizerStatus();
			if (mixerVisible && !_adjustingMixer)
				_viewModel.RefreshMixerChannelsInternal();
			else
				_viewModel.RefreshOutputRouting();
		}
	}

	private void OnApplyProfileClicked(object? sender, EventArgs e)
	{
		if (sender is Button { CommandParameter: Models.StudioProfile profile })
			_viewModel.ApplyProfileCommand.Execute(profile);
	}

	private void OnWindowDragPanUpdated(object? sender, PanUpdatedEventArgs e)
	{
		switch (e.StatusType)
		{
			case GestureStatus.Started:
				_lastPanX = 0;
				_lastPanY = 0;
				break;
			case GestureStatus.Completed:
				_viewModel.FinishMiniDrag();
				break;
			case GestureStatus.Running:
				var dx = e.TotalX - _lastPanX;
				var dy = e.TotalY - _lastPanY;
				_lastPanX = e.TotalX;
				_lastPanY = e.TotalY;
				_viewModel.MoveWindowBy((int)Math.Round(dx), (int)Math.Round(dy));
				break;
		}
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		_viewModel.StartStudioMonitoring();
		_viewModel.ConfigureWindow();
		_viewModel.RefreshOutputRouting();
		if (_mixerTimer is null)
		{
			_mixerTimer = Dispatcher.CreateTimer();
			_mixerTimer.Interval = TimeSpan.FromMilliseconds(200);
			_mixerTimer.Tick += OnMixerTick;
		}
		_mixerTimer.Start();
		RootGrid.Opacity = 0;
		await RootGrid.FadeToAsync(1, 180, Easing.CubicOut);
		// A phone that already controls a laptop goes straight there, once per start.
		if (!_remoteOffered && DeviceInfo.Platform == DevicePlatform.Android && ViewModels.RemoteViewModel.HasUsedRemote)
		{
			_remoteOffered = true;
			await OpenRemoteAsync();
		}
	}

	protected override void OnDisappearing()
	{
		_mixerTimer?.Stop();
		_adjustingMixer = false;
		_viewModel.StopStudioMonitoring();
		base.OnDisappearing();
	}
}
