namespace VolumeControlApp;

public partial class MainPage : ContentPage
{
	private readonly ViewModels.MainViewModel _viewModel;
	private bool _stackedLayout;
	private bool _showMixer;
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
		EqEditor.BandAdjusted += (_, _) => _viewModel.NotifyEqBandAdjusted();
		_viewModel.EqCurveInvalidated += (_, _) => EqEditor.Invalidate();
	}

	private void OnPageSizeChanged(object? sender, EventArgs e)
	{
		if (Width <= 0)
			return;

		var stackedLayout = Width < 1000;
		if (_stackedLayout == stackedLayout)
			return;

		_stackedLayout = stackedLayout;
		StudioGrid.Padding = stackedLayout ? new Thickness(8) : new Thickness(14);
		StudioGrid.ColumnDefinitions[0].Width = stackedLayout ? GridLength.Star : new GridLength(172);
		StudioGrid.ColumnDefinitions[1].Width = stackedLayout ? new GridLength(0) : GridLength.Star;
		StudioGrid.ColumnDefinitions[2].Width = stackedLayout ? new GridLength(0) : new GridLength(0.88, GridUnitType.Star);
		StudioGrid.RowDefinitions[1].Height = stackedLayout ? GridLength.Auto : GridLength.Star;
		StudioGrid.RowDefinitions[2].Height = stackedLayout ? GridLength.Star : new GridLength(0);

		Grid.SetRowSpan(NavigationPanel, stackedLayout ? 1 : 2);
		SidebarBrand.IsVisible = !stackedLayout;
		NavigationMenu.Direction = stackedLayout ? Microsoft.Maui.Layouts.FlexDirection.Row : Microsoft.Maui.Layouts.FlexDirection.Column;
		NavigationMenu.Wrap = stackedLayout ? Microsoft.Maui.Layouts.FlexWrap.Wrap : Microsoft.Maui.Layouts.FlexWrap.NoWrap;
		NavigationPanel.Padding = stackedLayout ? new Thickness(4) : new Thickness(10);

		Grid.SetRow(StudioHeader, stackedLayout ? 1 : 0);
		Grid.SetColumn(StudioHeader, stackedLayout ? 0 : 1);
		Grid.SetColumnSpan(StudioHeader, stackedLayout ? 1 : 2);
		Grid.SetRow(MainStage, stackedLayout ? 2 : 1);
		Grid.SetColumn(MainStage, stackedLayout ? 0 : 1);
		Grid.SetRow(MixerPanel, stackedLayout ? 2 : 1);
		Grid.SetColumn(MixerPanel, stackedLayout ? 0 : 2);

		MixerToggle.IsVisible = stackedLayout;
		UpdateStudioPanel();
	}

	private void OnMixerClicked(object? sender, EventArgs e)
	{
		_showMixer = !_showMixer;
		UpdateStudioPanel();
	}

	private void OnSectionClicked(object? sender, EventArgs e)
	{
		_showMixer = false;
		UpdateStudioPanel();
	}

	private void UpdateStudioPanel()
	{
		MainStage.IsVisible = !_stackedLayout || !_showMixer;
		MixerPanel.IsVisible = !_stackedLayout || _showMixer;
		MixerToggle.Text = _showMixer ? "Return" : "Mixer";
	}

	private void OnSliderDragCompleted(object? sender, EventArgs e) => _viewModel.RegisterGesture();

	private void OnMixerDragStarted(object? sender, EventArgs e) => _adjustingMixer = true;
	private void OnMixerDragCompleted(object? sender, EventArgs e) => _adjustingMixer = false;

	private void OnMixerTick(object? sender, EventArgs e)
	{
		var mixerVisible = MixerPanel.IsVisible && !_viewModel.IsCompactMode;
		if (mixerVisible && _viewModel.IsMonitoringSubTab)
			_viewModel.RefreshMicrophoneMeter();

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
	}

	protected override void OnDisappearing()
	{
		_mixerTimer?.Stop();
		_adjustingMixer = false;
		_viewModel.StopStudioMonitoring();
		base.OnDisappearing();
	}
}
