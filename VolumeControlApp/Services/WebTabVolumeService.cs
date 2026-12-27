using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace VolumeControlApp.Services;

public sealed record WebTab(string Browser, int Id, string Title, bool IsAudible, double? Volume);

/// <summary>
/// Local channel to the browser extension for per-tab volume. The browser sets the Origin header itself, so
/// only the extension with this fixed ID is accepted; web pages cannot reach it.
/// </summary>
public sealed class WebTabVolumeService : IDisposable
{
    private const int Port = 38963, MaxRequest = 128 * 1024;
    // Derived from "key" in BrowserExtension/manifest.json.
    private const string ExtensionOrigin = "chrome-extension://iedodinilpngjglbiflaepgcmbpkbpib";
    private static readonly string[] KnownBrowsers = ["brave", "chrome", "msedge", "opera", "vivaldi"];

    private sealed class BrowserState
    {
        public long LastSeen;
        public int Waiting;
        public IReadOnlyList<WebTab> Tabs = [];
        public readonly Dictionary<int, double> Pending = [];
        public readonly Dictionary<int, (double Volume, long At)> Requested = [];
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<string, BrowserState> _browsers = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _lifetime = new();
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TcpListener? _listener;
    private (string Browser, int Id)? _watched;
    private bool _active;

    public void Start()
    {
        if (_listener is not null) return;
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, Port) { ExclusiveAddressUse = true };
            listener.Start(8);
            _listener = listener;
            _ = ListenAsync(listener);
        }
        catch (SocketException) { /* Another copy of the app owns the port; tabs stay read-only here. */ }
    }

    public bool IsConnected(string browser)
    {
        lock (_lock) return _browsers.TryGetValue(browser, out var state) && IsAlive(state);
    }

    public IReadOnlyList<WebTab> GetTabs(string browser)
    {
        lock (_lock) return _browsers.TryGetValue(browser, out var state) && IsAlive(state) ? state.Tabs : [];
    }

    public WebTab? GetTab(string browser, int id) => GetTabs(browser).FirstOrDefault(tab => tab.Id == id);

    public void SetVolume(string browser, int id, double volume)
    {
        lock (_lock)
        {
            if (!_browsers.TryGetValue(browser, out var state)) return;
            volume = Math.Round(Math.Clamp(volume, 0, 1), 3);
            state.Pending[id] = volume;
            state.Requested[id] = (volume, Environment.TickCount64);
            state.Tabs = state.Tabs.Select(tab => tab.Id == id ? tab with { Volume = volume } : tab).ToArray();
            Signal();
        }
    }

    /// <summary>While the mini window is in use the extension reports every second, otherwise rarely.</summary>
    public void SetFocus(bool active, string? browser, int? id)
    {
        (string, int)? watched = active && browser is not null && id is { } tab ? (browser, tab) : null;
        lock (_lock)
        {
            if (_active == active && _watched == watched) return;
            _active = active;
            _watched = watched;
            Signal();
        }
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _listener?.Stop();
        _listener = null;
    }

    private static bool IsAlive(BrowserState state) => state.Waiting > 0 || Environment.TickCount64 - state.LastSeen < 5000;

    private void Signal()
    {
        _changed.TrySetResult();
        _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private async Task ListenAsync(TcpListener listener)
    {
        using var slots = new SemaphoreSlim(8);
        try
        {
            while (true)
            {
                await slots.WaitAsync(_lifetime.Token).ConfigureAwait(false);
                var connection = await listener.AcceptTcpClientAsync(_lifetime.Token).ConfigureAwait(false);
                _ = HandleAsync(connection);
            }
        }
        catch (Exception error) when (error is SocketException or OperationCanceledException or ObjectDisposedException) { }

        async Task HandleAsync(TcpClient connection)
        {
            using (connection)
            {
                try { await RespondAsync(connection.GetStream()).ConfigureAwait(false); }
                catch (Exception error) when (error is SocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
                finally { try { slots.Release(); } catch (ObjectDisposedException) { } }
            }
        }
    }

    private async Task RespondAsync(NetworkStream stream)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        var body = await ReadAuthorizedBodyAsync(stream, timeout.Token).ConfigureAwait(false);
        var reported = body is null ? null : ParseReport(body);
        if (reported is not { } report)
        {
            await WriteAsync(stream, "403 Forbidden", "{}"u8.ToArray(), timeout.Token).ConfigureAwait(false);
            return;
        }

        BrowserState state;
        Task changed;
        TimeSpan pause;
        lock (_lock)
        {
            if (!_browsers.TryGetValue(report.Browser, out state!)) _browsers[report.Browser] = state = new();
            state.Tabs = Merge(state, report.Tabs);
            state.Waiting++;
            // Answer at once when something is already queued.
            changed = state.Pending.Count > 0 ? Task.CompletedTask : _changed.Task;
            pause = TimeSpan.FromSeconds(_active ? 1 : 10);
        }
        try
        {
            await Task.WhenAny(changed, Task.Delay(pause, _lifetime.Token)).ConfigureAwait(false);
            byte[] reply;
            lock (_lock)
            {
                int? watch = _watched is { } watched && watched.Browser.Equals(report.Browser, StringComparison.OrdinalIgnoreCase) ? watched.Id : null;
                reply = JsonSerializer.SerializeToUtf8Bytes(new { watch, set = state.Pending.Select(item => new { id = item.Key, volume = item.Value }) });
                state.Pending.Clear();
            }
            using var writing = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            writing.CancelAfter(TimeSpan.FromSeconds(2));
            await WriteAsync(stream, "200 OK", reply, writing.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_lock) { state.Waiting--; state.LastSeen = Environment.TickCount64; }
        }
    }

    // A report sent before the last change must not make the knob jump back.
    private static WebTab[] Merge(BrowserState state, IReadOnlyList<WebTab> tabs)
    {
        var now = Environment.TickCount64;
        foreach (var id in state.Requested.Where(item => now - item.Value.At > 1500).Select(item => item.Key).ToArray()) state.Requested.Remove(id);
        return tabs.Select(tab => state.Requested.TryGetValue(tab.Id, out var requested) ? tab with { Volume = requested.Volume } : tab).ToArray();
    }

    private static (string Browser, List<WebTab> Tabs)? ParseReport(byte[] body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var browser = json.RootElement.GetProperty("browser").GetString();
            if (!KnownBrowsers.Contains(browser)) return null;
            var tabs = new List<WebTab>();
            foreach (var item in json.RootElement.GetProperty("tabs").EnumerateArray().Take(100))
            {
                var volume = item.GetProperty("volume");
                tabs.Add(new WebTab(browser!, item.GetProperty("id").GetInt32(), item.GetProperty("title").GetString() ?? "",
                    item.GetProperty("audible").GetBoolean(), volume.ValueKind == JsonValueKind.Number ? Math.Clamp(volume.GetDouble(), 0, 1) : null));
            }
            return (browser!, tabs);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { return null; }
    }

    private static async Task<byte[]?> ReadAuthorizedBodyAsync(NetworkStream stream, CancellationToken cancellation)
    {
        var request = new byte[8192];
        int used = 0, bodyStart = -1;
        while (bodyStart < 0)
        {
            if (used == request.Length) return null;
            var read = await stream.ReadAsync(request.AsMemory(used), cancellation).ConfigureAwait(false);
            if (read == 0) return null;
            used += read;
            var end = request.AsSpan(0, used).IndexOf("\r\n\r\n"u8);
            if (end >= 0) bodyStart = end + 4;
        }
        var lines = Encoding.ASCII.GetString(request, 0, bodyStart - 4).Split("\r\n");
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0 || !headers.TryAdd(line[..colon], line[(colon + 1)..].Trim())) return null;
        }
        if (lines[0] != "POST /tabs HTTP/1.1" || headers.GetValueOrDefault("Host") != $"127.0.0.1:{Port}"
            || headers.GetValueOrDefault("Origin") != ExtensionOrigin || headers.GetValueOrDefault("Content-Type") != "application/json"
            || !int.TryParse(headers.GetValueOrDefault("Content-Length"), out var length) || length is <= 0 or > MaxRequest || used - bodyStart > length) return null;
        var body = new byte[length];
        request.AsSpan(bodyStart, used - bodyStart).CopyTo(body);
        await stream.ReadExactlyAsync(body.AsMemory(used - bodyStart), cancellation).ConfigureAwait(false);
        return body;
    }

    private static async Task WriteAsync(NetworkStream stream, string status, byte[] body, CancellationToken cancellation)
    {
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, cancellation).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellation).ConfigureAwait(false);
    }
}
