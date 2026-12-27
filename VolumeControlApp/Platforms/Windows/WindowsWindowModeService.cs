using Microsoft.UI.Windowing;
using WinRT.Interop;
using VolumeControlApp.Services;

namespace VolumeControlApp.Platforms.Windows;

public sealed partial class WindowsWindowModeService : IWindowModeService
{
    private AppWindow? _configuredWindow;
    private nint _configuredWindowHandle;
    private bool _minimizeToTray = true;
    private WindowsTrayIcon? _trayIcon;

    public bool IsSupported => true;

    public void ConfigureMainWindow()
    {
        var (nativeWindow, appWindow, presenter) = GetWindowObjects();
        if (nativeWindow is null || appWindow is null || presenter is null)
            return;

        var handle = WindowNative.GetWindowHandle(nativeWindow);
        if (_configuredWindowHandle == handle)
            return;

        RemoveTrayIcon();
        _configuredWindow = appWindow;
        _configuredWindowHandle = handle;
        _trayIcon = new WindowsTrayIcon(appWindow, handle, CloseWindow, () => _minimizeToTray);
        appWindow.Destroying += OnWindowDestroying;
        presenter.SetBorderAndTitleBar(true, false);
        presenter.IsResizable = true;
        presenter.IsMaximizable = true;
        FitMainWindow(appWindow, true);
    }

    public void SetMinimizeToTray(bool enabled) => _minimizeToTray = enabled;

    public void SetCompactMode(bool isCompact, bool alwaysOnTop = true)
    {
        var (_, appWindow, presenter) = GetWindowObjects();
        if (appWindow is null || presenter is null)
            return;

        presenter.SetBorderAndTitleBar(true, false);
        presenter.IsAlwaysOnTop = isCompact && alwaysOnTop;
        presenter.IsResizable = !isCompact;
        presenter.IsMaximizable = !isCompact;
        _miniActive = isCompact;
        if (isCompact)
            appWindow.ResizeClient(MiniSize(false));
        else
            FitMainWindow(appWindow, false);
        if (isCompact) RestoreMiniPosition();
    }

    // AppWindow works in physical pixels, so the 1180x740 design size must be scaled and kept on screen.
    private void FitMainWindow(AppWindow window, bool center)
    {
        var scale = Math.Max(1, GetDpiForWindow(_configuredWindowHandle) / 96d);
        var area = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Nearest).WorkArea;
        var width = Math.Min((int)Math.Round(1180 * scale), area.Width);
        var height = Math.Min((int)Math.Round(740 * scale), area.Height);
        var x = center ? area.X + (area.Width - width) / 2 : Math.Clamp(window.Position.X, area.X, area.X + area.Width - width);
        var y = center ? area.Y + (area.Height - height) / 2 : Math.Clamp(window.Position.Y, area.Y, area.Y + area.Height - height);
        window.MoveAndResize(new global::Windows.Graphics.RectInt32(x, y, width, height));
    }

    public void MinimizeWindow(bool toTray)
    {
        SetMinimizeToTray(toTray);
        ConfigureMainWindow();
        if (toTray && _trayIcon?.TryHideWindow() == true)
            return;

        var (_, _, presenter) = GetWindowObjects();
        presenter?.Minimize();
    }

    public void CloseWindow()
    {
        RemoveTrayIcon();
        Microsoft.Maui.Controls.Application.Current?.Quit();
    }

    private void RemoveTrayIcon()
    {
        if (_configuredWindow is not null)
            _configuredWindow.Destroying -= OnWindowDestroying;
        _trayIcon?.Dispose();
        _trayIcon = null;
        _configuredWindow = null;
        _configuredWindowHandle = 0;
    }

    private void OnWindowDestroying(AppWindow sender, object args) => RemoveTrayIcon();

    public void MoveWindowBy(int deltaX, int deltaY)
    {
        var (_, appWindow, _) = GetWindowObjects();
        if (appWindow is null)
            return;

        var pos = appWindow.Position;
        var scale = Math.Max(1, GetDpiForWindow(_configuredWindowHandle) / 96d);
        appWindow.Move(new global::Windows.Graphics.PointInt32(pos.X + (int)Math.Round(deltaX * scale), pos.Y + (int)Math.Round(deltaY * scale)));
    }

    private static (Microsoft.UI.Xaml.Window? NativeWindow, AppWindow? AppWindow, OverlappedPresenter? Presenter) GetWindowObjects()
    {
        var mauiWindow = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault();
        if (mauiWindow?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window nativeWindow)
            return (null, null, null);

        var handle = WindowNative.GetWindowHandle(nativeWindow);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(handle);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        if (appWindow.Presenter is not OverlappedPresenter)
            appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);

        return (nativeWindow, appWindow, appWindow.Presenter as OverlappedPresenter);
    }
}
