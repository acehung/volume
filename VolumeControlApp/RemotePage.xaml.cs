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
