using System.Diagnostics;
using System.Runtime.InteropServices;
namespace VolumeControlApp.Services;

public static class SmartProfileMatcher
{
    public static bool IsWithinHours(int hour, int start, int end) => start == end || (start < end ? hour >= start && hour < end : hour >= start || hour < end);
    public static bool Matches(Models.SmartProfileRule rule, string foreground, IReadOnlySet<string> active, int hour)
    {
        if (!rule.Enabled || !IsWithinHours(hour, rule.StartHour, rule.EndHour)) return false;
        var processes = rule.ProcessNames.Split(new[] { ',', ';' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p[..^4] : p).ToArray();
        return processes.Length == 0 || processes.Any(p => rule.ForegroundOnly ? p.Equals(foreground, StringComparison.OrdinalIgnoreCase) : active.Contains(p));
    }
    public static string ForegroundProcess()
    {
#if WINDOWS
        try { GetWindowThreadProcessId(GetForegroundWindow(), out var pid); using var process = Process.GetProcessById((int)pid); return process.ProcessName; } catch { }
#endif
        return string.Empty;
    }
#if WINDOWS
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
#endif
}
