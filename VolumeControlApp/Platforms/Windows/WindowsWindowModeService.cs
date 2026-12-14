using Microsoft.UI.Windowing;
using WinRT.Interop;
using VolumeControlApp.Services;

namespace VolumeControlApp.Platforms.Windows;

public sealed class WindowsWindowModeService : IWindowModeService
{
    private bool _configured;
    private WindowsTrayIcon? _trayIcon;

    public bool IsSupported => true;

    public void ConfigureMainWindow()
    {
        if (_configured)
            return;

        var (_, appWindow, presenter) = GetWindowObjects();
        if (appWindow is null || presenter is null)
            return;

        _configured = true;
        presenter.SetBorderAndTitleBar(true, false);
        presenter.IsResizable = true;
        presenter.IsMaximizable = true;
        appWindow.Resize(new global::Windows.Graphics.SizeInt32(1180, 740));
    }

    public void SetCompactMode(bool isCompact, bool alwaysOnTop = true)
    {
        var (_, appWindow, presenter) = GetWindowObjects();
        if (appWindow is null || presenter is null)
            return;

        presenter.SetBorderAndTitleBar(true, false);
        presenter.IsAlwaysOnTop = isCompact && alwaysOnTop;
        presenter.IsResizable = !isCompact;
        presenter.IsMaximizable = !isCompact;
        appWindow.Resize(isCompact
            ? new global::Windows.Graphics.SizeInt32(360, 310)
            : new global::Windows.Graphics.SizeInt32(1180, 740));
    }

    public void MinimizeWindow(bool toTray)
    {
        var (nativeWindow, appWindow, presenter) = GetWindowObjects();
        if (toTray && nativeWindow is not null && appWindow is not null)
        {
            if (_trayIcon is null)
            {
                _trayIcon = new WindowsTrayIcon(appWindow, WindowNative.GetWindowHandle(nativeWindow), CloseWindow);
                appWindow.Destroying += (_, _) => RemoveTrayIcon();
            }

            if (_trayIcon.TryHideWindow())
                return;
        }

        presenter?.Minimize();
    }

    public void CloseWindow()
    {
        RemoveTrayIcon();
        Microsoft.Maui.Controls.Application.Current?.Quit();
    }

    private void RemoveTrayIcon()
    {
        _trayIcon?.Dispose();
        _trayIcon = null;
    }

    public void MoveWindowBy(int deltaX, int deltaY)
    {
        var (_, appWindow, _) = GetWindowObjects();
        if (appWindow is null)
            return;

        var pos = appWindow.Position;
        appWindow.Move(new global::Windows.Graphics.PointInt32(pos.X + deltaX, pos.Y + deltaY));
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
