using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;

namespace VolumeControlApp.Platforms.Windows;

internal sealed class WindowsTrayIcon : IDisposable
{
    private const uint AddIcon = 0;
    private const uint DeleteIcon = 2;
    private const uint ReturnFocus = 3;
    private const uint SetIconVersion = 4;
    private const uint CallbackMessage = 0x8000 + 1; // WM_APP + 1
    private const uint IconId = 1;
    private const uint SubclassId = 1;
    private const uint ContextMenu = 0x007B;
    private const uint LeftButtonUp = 0x0202;
    private const uint Select = 0x0400; // NIN_SELECT
    private const uint KeySelect = 0x0401; // NIN_KEYSELECT
    private const uint OpenCommand = 1;
    private const uint ExitCommand = 2;

    private readonly AppWindow _window;
    private readonly nint _hwnd;
    private readonly Action _exit;
    private readonly SubclassProcedure _subclass;
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly bool _ownsIcon;
    private NotificationData _data;
    private bool _subclassInstalled;
    private bool _iconAdded;
    private bool _hidden;

    public WindowsTrayIcon(AppWindow window, nint hwnd, Action exit)
    {
        _window = window;
        _hwnd = hwnd;
        _exit = exit;
        _subclass = HandleMessage;

        const uint imageIcon = 1;
        const uint loadFromFile = 0x0010;
        var icon = LoadImage(0, Path.Combine(AppContext.BaseDirectory, "appicon.ico"), imageIcon, 32, 32, loadFromFile);
        _ownsIcon = icon != 0;

        const uint notificationMessage = 0x1;
        const uint notificationIcon = 0x2;
        const uint notificationTip = 0x4;
        const uint showTip = 0x80;
        _data = new NotificationData
        {
            Size = (uint)Marshal.SizeOf<NotificationData>(),
            Window = hwnd,
            Id = IconId,
            Flags = notificationMessage | notificationIcon | notificationTip | showTip,
            Callback = CallbackMessage,
            Icon = _ownsIcon ? icon : LoadIcon(0, 32512), // IDI_APPLICATION, shared by Windows
            Tip = "Virtual Volume",
            Info = string.Empty,
            InfoTitle = string.Empty,
            Version = 4
        };
    }

    public bool TryHideWindow()
    {
        if (_hidden)
            return true;

        if (!_subclassInstalled)
            _subclassInstalled = SetWindowSubclass(_hwnd, _subclass, SubclassId, 0);

        if (!_subclassInstalled || _data.Icon == 0 || !TryAddIcon())
            return false;

        _hidden = true;
        _window.Hide();
        return true;
    }

    private bool TryAddIcon()
    {
        _iconAdded = ShellNotifyIcon(AddIcon, ref _data);
        if (_iconAdded && ShellNotifyIcon(SetIconVersion, ref _data))
            return true;

        RemoveIcon();
        return false;
    }

    private void RestoreWindow()
    {
        _window.Show(activateWindow: true);
        _hidden = false;
        RemoveIcon();
    }

    private void RemoveIcon()
    {
        if (!_iconAdded)
            return;

        ShellNotifyIcon(DeleteIcon, ref _data);
        _iconAdded = false;
    }

    private nint HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (_hidden && message == CallbackMessage && ((lParam >> 16) & 0xffff) == IconId)
        {
            switch ((uint)lParam & 0xffff)
            {
                case Select or KeySelect or LeftButtonUp:
                    RestoreWindow();
                    break;
                case ContextMenu:
                    var command = ShowMenu();
                    if (command == OpenCommand)
                        RestoreWindow();
                    else if (command == ExitCommand)
                        _exit();
                    else
                        ShellNotifyIcon(ReturnFocus, ref _data);
                    break;
            }

            return 0;
        }

        if (_hidden && _taskbarCreated != 0 && message == _taskbarCreated)
        {
            // Explorer can broadcast TaskbarCreated while an icon is already registered.
            RemoveIcon();
            if (!TryAddIcon())
                RestoreWindow();
        }

        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private uint ShowMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == 0)
            return 0;

        try
        {
            if (!AppendMenu(menu, 0, OpenCommand, "&Open Virtual Volume")
                || !AppendMenu(menu, 0, ExitCommand, "E&xit"))
                return 0;

            var icon = new NotificationIdentifier
            {
                Size = (uint)Marshal.SizeOf<NotificationIdentifier>(),
                Window = _hwnd,
                Id = IconId
            };
            GetCursorPos(out var anchor);
            if (ShellNotifyIconGetRect(ref icon, out var bounds) == 0)
                anchor = new Point { X = bounds.Left, Y = bounds.Top };

            const uint returnCommand = 0x0100;
            const uint noNotify = 0x0080;
            const uint rightButton = 0x0002;
            SetForegroundWindow(_hwnd);
            var command = TrackPopupMenu(menu, returnCommand | noNotify | rightButton, anchor.X, anchor.Y, 0, _hwnd, 0);
            PostMessage(_hwnd, 0, 0, 0); // WM_NULL lets the shell dismiss the next popup correctly.
            return command;
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        RemoveIcon();
        if (_subclassInstalled)
        {
            RemoveWindowSubclass(_hwnd, _subclass, SubclassId);
            _subclassInstalled = false;
        }

        if (_ownsIcon && _data.Icon != 0)
        {
            DestroyIcon(_data.Icon);
            _data.Icon = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotificationData
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid GuidItem;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotificationIdentifier
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public Guid GuidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint SubclassProcedure(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    private static extern bool ShellNotifyIcon(uint message, ref NotificationData data);

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconGetRect")]
    private static extern int ShellNotifyIconGetRect(ref NotificationIdentifier identifier, out Rect bounds);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProcedure procedure, nuint id, nuint data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProcedure procedure, nuint id);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadImage(nint instance, string name, uint type, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern nint LoadIcon(nint instance, nint resource);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(nint menu, uint flags, nuint id, string text);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(nint menu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(nint hwnd, uint message, nuint wParam, nint lParam);
}
