using System.Runtime.InteropServices;
using Microsoft.Maui.Storage;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Media;

namespace VolumeControlApp.Platforms.Windows;

public sealed partial class WindowsWindowModeService
{
    private bool _miniActive;
    private const int GwlExStyle = -20;
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint hwnd, uint colorKey, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    public bool IsWindowOnScreen => _configuredWindowHandle == 0 || (IsWindowVisible(_configuredWindowHandle) && !IsIconic(_configuredWindowHandle));
    private global::Windows.Graphics.SizeInt32 MiniSize(bool collapsed)
    {
        var scale = Math.Max(1, GetDpiForWindow(_configuredWindowHandle) / 96d);
        return new((int)Math.Round(360 * scale), (int)Math.Round((collapsed ? 78 : 388) * scale));
    }
    public void SetMiniPresentation(bool collapsed, double opacity)
    {
        var (_, appWindow, _) = GetWindowObjects();
        if (appWindow is null) return;
        if (_miniActive)
        {
            appWindow.ResizeClient(MiniSize(collapsed));
            var style = GetWindowLong(_configuredWindowHandle, GwlExStyle);
            SetWindowLong(_configuredWindowHandle, GwlExStyle, style | 0x80000);
            SetLayeredWindowAttributes(_configuredWindowHandle, 0, (byte)(Math.Clamp(opacity, .45, 1) * 255), 2);
            ClampMiniPosition(appWindow, false);
        }
        else
        {
            SetLayeredWindowAttributes(_configuredWindowHandle, 0, 255, 2);
            SetWindowLong(_configuredWindowHandle, GwlExStyle, GetWindowLong(_configuredWindowHandle, GwlExStyle) & ~0x80000);
        }
    }
    private void RestoreMiniPosition()
    {
        var (_, window, _) = GetWindowObjects();
        if (window is null) return;
        window.Move(new(Preferences.Default.Get("miniWindowX", window.Position.X), Preferences.Default.Get("miniWindowY", window.Position.Y)));
        ClampMiniPosition(window, false);
    }
    public void SnapMiniWindow()
    {
        var (_, window, _) = GetWindowObjects();
        if (window is not null && _miniActive) ClampMiniPosition(window, true);
    }
    private void ClampMiniPosition(AppWindow window, bool snap)
    {
        var area = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Nearest).WorkArea;
        var p = window.Position; var size = window.Size;
        var maxX = Math.Max(area.X, area.X + area.Width - size.Width);
        var maxY = Math.Max(area.Y, area.Y + area.Height - size.Height);
        var x = Math.Clamp(p.X, area.X, maxX); var y = Math.Clamp(p.Y, area.Y, maxY);
        var threshold = (int)(24 * Math.Max(1, GetDpiForWindow(_configuredWindowHandle) / 96d));
        if (snap) { if (Math.Abs(x-area.X) < threshold) x=area.X; else if (Math.Abs(x-maxX)<threshold) x=maxX; if (Math.Abs(y-area.Y)<threshold) y=area.Y; else if (Math.Abs(y-maxY)<threshold) y=maxY; }
        window.Move(new(x,y)); Preferences.Default.Set("miniWindowX",x); Preferences.Default.Set("miniWindowY",y);
    }
    public bool SetMaterial(string material)
    {
        var (native, _, _) = GetWindowObjects();
        if (native is null) return false;
        try
        {
            if (new global::Windows.UI.ViewManagement.AccessibilitySettings().HighContrast) material="Solid";
            native.SystemBackdrop = material switch
            {
                "Mica" when Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported() => new MicaBackdrop(),
                "Acrylic" when Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported() => new DesktopAcrylicBackdrop(),
                _ => null
            };
        }
        catch { native.SystemBackdrop = null; }
        return native.SystemBackdrop is not null;
    }
}
