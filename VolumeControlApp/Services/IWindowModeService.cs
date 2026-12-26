namespace VolumeControlApp.Services;

public interface IWindowModeService
{
    bool IsSupported { get; }

    void ConfigureMainWindow();

    void SetMinimizeToTray(bool enabled);

    void SetCompactMode(bool isCompact, bool alwaysOnTop = true);

    void MinimizeWindow(bool toTray);

    void CloseWindow();

    void MoveWindowBy(int deltaX, int deltaY);
}

public sealed class UnsupportedWindowModeService : IWindowModeService
{
    public bool IsSupported => false;
    public void ConfigureMainWindow() { }
    public void SetMinimizeToTray(bool enabled) { }
    public void SetCompactMode(bool isCompact, bool alwaysOnTop = true) { }
    public void MinimizeWindow(bool toTray) { }
    public void CloseWindow() { }
    public void MoveWindowBy(int deltaX, int deltaY) { }
}
