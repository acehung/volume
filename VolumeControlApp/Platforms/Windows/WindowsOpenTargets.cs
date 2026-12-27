using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Interop.UIAutomationClient;
using VolumeControlApp.Models;

namespace VolumeControlApp.Platforms.Windows;

/// <summary>
/// Lists apps that have a window open and the tabs of open browsers. Tab titles come from the browser's
/// tab strip through UI Automation; pages themselves are never read and nothing is stored.
/// </summary>
public static partial class WindowsOpenTargets
{
    private const int ControlTypeProperty = 30003, TabControl = 50018, TabItem = 50019, Document = 50030;
    private static readonly Dictionary<string, string> AppNames = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<nint, List<IUIAutomationElement>> TabStrips = [];
    private static readonly Lock Gate = new();
    private static IUIAutomation? _automation;

    // Another process can be slow to answer, so this never runs on the UI thread.
    public static Task<IReadOnlyList<VolumeTarget>> ReadAsync() => Task.Run(() => { lock (Gate) return Read(); });

    private static IReadOnlyList<VolumeTarget> Read()
    {
        var apps = new Dictionary<string, (string Name, List<nint> Windows)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (window, processId) in OpenWindows())
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                var id = process.ProcessName;
                if (!apps.TryGetValue(id, out var app)) apps[id] = app = (AppName(process), []);
                app.Windows.Add(window);
            }
            catch { /* The app closed in the meantime. */ }
        }

        var result = new List<VolumeTarget>();
        var browserWindows = new HashSet<nint>();
        foreach (var (id, app) in apps.OrderBy(a => a.Value.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            result.Add(new VolumeTarget("app:" + id.ToLowerInvariant(), app.Name, id));
            if (!WindowsSystemVolumeService.IsBrowser(id)) continue;
            foreach (var window in app.Windows)
            {
                browserWindows.Add(window);
                result.AddRange(ReadTabs(window).Select(tab => new VolumeTarget("tab:" + tab.Id, tab.Title, id, app.Name)));
            }
        }
        foreach (var closed in TabStrips.Keys.Where(w => !browserWindows.Contains(w)).ToArray()) TabStrips.Remove(closed);
        return result;
    }

    private static List<(string Id, string Title)> ReadTabs(nint window)
    {
        try
        {
            _automation ??= new CUIAutomation();
            if (TabStrips.TryGetValue(window, out var strips))
            {
                try { if (ReadStrips(strips) is { Count: > 0 } known) return known; }
                catch (COMException) { /* The strip was rebuilt; look for it again. */ }
            }
            TabStrips[window] = strips = FindTabStrips(_automation.ElementFromHandle(window));
            return ReadStrips(strips);
        }
        catch { return []; }
    }

    private static List<(string, string)> ReadStrips(List<IUIAutomationElement> strips)
    {
        var tabs = new List<(string, string)>();
        var isTab = _automation!.CreatePropertyCondition(ControlTypeProperty, TabItem);
        foreach (var strip in strips)
        {
            var items = strip.FindAll(TreeScope.TreeScope_Descendants, isTab);
            for (var i = 0; i < items.Length; i++)
            {
                var item = items.GetElement(i);
                var title = CleanTitle(item.CurrentName ?? "");
                if (title.Length > 0) tabs.Add((string.Join('.', item.GetRuntimeId().Cast<object>()), title));
            }
        }
        return tabs;
    }

    // Walks only the browser's own frame. Entering a Document would load the page's whole accessibility tree.
    private static List<IUIAutomationElement> FindTabStrips(IUIAutomationElement root)
    {
        var found = new List<IUIAutomationElement>();
        var walker = _automation!.ControlViewWalker;
        var queue = new Queue<(IUIAutomationElement Element, int Depth)>();
        queue.Enqueue((root, 0));
        for (var visited = 0; queue.Count > 0 && visited < 400; visited++)
        {
            var (element, depth) = queue.Dequeue();
            for (var child = walker.GetFirstChildElement(element); child is not null; child = walker.GetNextSiblingElement(child))
            {
                var type = child.CurrentControlType;
                if (type == TabControl) found.Add(child);
                else if (type != Document && depth < 14) queue.Enqueue((child, depth + 1));
            }
        }
        return found;
    }

    // Chromium appends state to the tab name: "Title - Audio playing - Memory usage - 641 MB".
    private static string CleanTitle(string name)
    {
        name = MemorySuffix().Replace(name, "");
        var audible = AudioSuffix().IsMatch(name);
        name = AudioSuffix().Replace(name, "").Trim();
        if (name.Length > 60) name = name[..59].TrimEnd() + "…";
        return audible && name.Length > 0 ? "♪ " + name : name;
    }

    [GeneratedRegex(@" [-–—] [^-–—]+ [-–—] [\d.,]+\s?[KMG]B$")] private static partial Regex MemorySuffix();
    [GeneratedRegex(@" [-–—] (Audio playing|Đang phát âm thanh)$", RegexOptions.IgnoreCase)] private static partial Regex AudioSuffix();

    private static string AppName(Process process)
    {
        var id = process.ProcessName;
        if (AppNames.TryGetValue(id, out var name)) return name;
        try { name = process.MainModule?.FileVersionInfo.FileDescription; }
        catch { /* Elevated apps do not reveal their file. */ }
        return AppNames[id] = string.IsNullOrWhiteSpace(name) ? id : name.Trim();
    }

    private static List<(nint Window, int ProcessId)> OpenWindows()
    {
        var windows = new List<(nint, int)>();
        EnumWindows((window, _) =>
        {
            // The same rules as the taskbar: visible, titled, not owned, not a tool window, not suspended.
            if (!IsWindowVisible(window) || GetWindow(window, 4) != 0 || GetWindowTextLength(window) == 0
                || (GetWindowLongPtr(window, -20) & 0x80) != 0
                || DwmGetWindowAttribute(window, 14, out var cloaked, 4) == 0 && cloaked != 0) return true;
            var className = new StringBuilder(64);
            GetClassName(window, className, className.Capacity);
            if (className.ToString() == "Progman") return true;
            GetWindowThreadProcessId(window, out var processId);
            if (className.ToString() == "ApplicationFrameWindow")
            {
                // Store apps live in a child window owned by the real process.
                var frame = processId;
                EnumChildWindows(window, (child, _) =>
                {
                    GetWindowThreadProcessId(child, out var owner);
                    if (owner == frame) return true;
                    processId = owner;
                    return false;
                }, 0);
                if (processId == frame) return true;
            }
            if (processId != Environment.ProcessId) windows.Add((window, processId));
            return true;
        }, 0);
        return windows;
    }

    private delegate bool WindowCallback(nint window, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, WindowCallback callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int capacity);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int processId);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
