using VolumeControlApp.ViewModels;

namespace VolumeControlApp;

/// <summary>Controls the laptop from the phone over Bluetooth.</summary>
public partial class RemotePage : ContentPage
{
    private readonly RemoteViewModel _viewModel;
    private Window? _window;

    public event EventHandler? Closed;

    public RemotePage(RemoteViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        viewModel.EqChanged += (_, _) => EqCurve.Invalidate();
#if ANDROID
        // The window of this page exists only once its content is on screen.
        Loaded += (_, _) => VolumeKeyListener.Attach(viewModel.StepMaster);
#endif
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_window is null && Window is not null)
        {
            _window = Window;
            _window.Stopped += OnStopped;
            _window.Resumed += OnResumed;
        }
        _ = _viewModel.Update.CheckDailyAsync();
        await _viewModel.ResumeAsync();
    }

    protected override void OnDisappearing()
    {
        if (_window is not null)
        {
            _window.Stopped -= OnStopped;
            _window.Resumed -= OnResumed;
            _window = null;
        }
        _viewModel.Pause();
        base.OnDisappearing();
    }

    private void OnBandDragged(object? sender, EventArgs e) => _viewModel.SendSelectedBand();
    private async void OnResetEqClicked(object? sender, EventArgs e)
    {
        if (await DisplayAlertAsync("Đặt lại EQ?", "Các điểm EQ đang chỉnh trên laptop sẽ trở về mặc định.", "Đặt lại", "Không")) _viewModel.ResetEqCommand.Execute(null);
    }

    private void OnStopped(object? sender, EventArgs e) => _viewModel.Pause();
    private async void OnResumed(object? sender, EventArgs e) => await _viewModel.ResumeAsync();
    private async void OnBackClicked(object? sender, EventArgs e) => await Navigation.PopModalAsync();

    // Also covers the system back gesture, which does not go through the button.
    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        if (Navigation.ModalStack.Contains(this)) return;
        Closed?.Invoke(this, EventArgs.Empty);
    }
}
