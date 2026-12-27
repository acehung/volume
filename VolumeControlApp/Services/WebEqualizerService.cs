using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using VolumeControlApp.Models;

namespace VolumeControlApp.Services;

public sealed class WebEqualizerService : IDisposable
{
    private const int Port = 38962;
    private readonly object _stateLock = new();
    private long _sessionId;
    private TcpListener? _listener;
    private CancellationTokenSource? _lifetime;
    private volatile byte[] _settings = "{\"revision\":0,\"bypassed\":true,\"gain\":1,\"filters\":[]}"u8.ToArray();
    private long _lastRequest;
    private long _lastApplied;
    private long _appliedRevision = -1;
    private long _revision;
    private volatile bool _bypassed;
    private volatile bool _everApplied;

    public string Status => Environment.TickCount64 - Interlocked.Read(ref _lastApplied) < 2500 && _everApplied
        ? Interlocked.Read(ref _appliedRevision) == Interlocked.Read(ref _revision)
            ? (_bypassed ? "Tab đang phát âm gốc · EQ đang bỏ qua." : "Tab đang áp dụng EQ.")
            : "Tab đã kết nối · Đang cập nhật EQ…"
        : _everApplied ? "Mất kết nối với tab. Tiện ích sẽ thử kết nối lại."
        : IsConnected ? "Đã ghép mã · Bấm biểu tượng tiện ích trên tab nhạc để bật EQ."
        : "Đang chờ ghép mã với tiện ích Chrome hoặc Edge.";

    public bool IsConnected => Interlocked.Read(ref _lastRequest) is var request && request != 0
        && Environment.TickCount64 - request < 2500;

    public void Start(string code)
    {
        if (_listener is not null)
            return;

        if (code.Length != 64 || code.Any(c => !Uri.IsHexDigit(c))) throw new ArgumentException("Invalid bridge credential");
        var listener = new TcpListener(IPAddress.Loopback, Port) { ExclusiveAddressUse = true };
        listener.Start(8);
        _listener = listener;
        _lifetime = new CancellationTokenSource();
        _ = ListenAsync(listener, code, Interlocked.Increment(ref _sessionId), _lifetime.Token);
    }

    public void Update(IEnumerable<EqBand> bands, bool bypassed)
    {
        var filters = bypassed ? [] : bands.Where(band => band.IsEnabled && double.IsFinite(band.Frequency)
                && double.IsFinite(band.GainDb) && double.IsFinite(band.Q)).Take(8).Select(EqFilterCoefficients.Create).ToArray();
        _bypassed = bypassed;
        var revision = Interlocked.Increment(ref _revision);
        _settings = JsonSerializer.SerializeToUtf8Bytes(new
        {
            revision,
            bypassed,
            gain = Math.Pow(10, -EqFilterCoefficients.CalculateHeadroom(filters) / 20),
            filters = filters.Select(filter => new[] { filter.B0, filter.B1, filter.B2, filter.A1, filter.A2 })
        });
    }

    public void Stop()
    {
        lock (_stateLock) Interlocked.Increment(ref _sessionId);
        _lifetime?.Cancel();
        _listener?.Stop();
        _lifetime?.Dispose();
        _lifetime = null;
        _listener = null;
        Interlocked.Exchange(ref _lastRequest, 0);
        Interlocked.Exchange(ref _lastApplied, 0);
        _everApplied = false;
    }

    public async Task StopAsync()
    {
        Update([], true);
        // Allow the running tab to receive a neutral filter before closing the bridge.
        await Task.Delay(400);
        Stop();
    }

    public void Dispose() => Stop();

    private async Task ListenAsync(TcpListener listener, string credential, long sessionId, CancellationToken stopping)
    {
        using var slots = new SemaphoreSlim(4);
        var pending = new List<Task>();
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                await slots.WaitAsync(stopping).ConfigureAwait(false);
                TcpClient connection;
                try { connection = await listener.AcceptTcpClientAsync(stopping).ConfigureAwait(false); }
                catch { slots.Release(); throw; }
                pending.RemoveAll(task => task.IsCompleted);
                pending.Add(HandleAsync(connection));
            }
        }
        catch (Exception error) when (error is SocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
        finally { await Task.WhenAll(pending).ConfigureAwait(false); }

        async Task HandleAsync(TcpClient connection)
        {
            using (connection)
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                try { await RespondAsync(connection.GetStream(), credential, sessionId, timeout.Token).ConfigureAwait(false); }
                catch (Exception error) when (error is SocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
                finally { slots.Release(); }
            }
        }
    }
    // Constant-time so response timing reveals nothing about the code.
    private static bool IsAuthorized(string? header, string credential) =>
        header is not null && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(header), Encoding.UTF8.GetBytes("Bearer " + credential));
    private async Task RespondAsync(NetworkStream stream, string credential, long sessionId, CancellationToken cancellation)
    {
        var request = new byte[4096]; int used = 0, bodyStart = -1;
        while (used < request.Length)
        {
            int read = await stream.ReadAsync(request.AsMemory(used), cancellation).ConfigureAwait(false);
            if (read == 0) return;
            used += read;
            int end = request.AsSpan(0, used).IndexOf("\r\n\r\n"u8);
            if (end >= 0) { bodyStart = end + 4; break; }
        }
        byte[] response = "{}"u8.ToArray(); string status = "400 Bad Request";
        if (bodyStart >= 0)
        {
            var lines = Encoding.ASCII.GetString(request, 0, bodyStart - 4).Split("\r\n");
            var parts = lines[0].Split(' ');
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool valid = parts.Length == 3 && parts[2] == "HTTP/1.1";
            foreach (var line in lines.Skip(1))
            {
                int colon = line.IndexOf(':');
                if (colon <= 0 || !headers.TryAdd(line[..colon], line[(colon + 1)..].Trim())) { valid = false; break; }
            }
            valid &= headers.GetValueOrDefault("Host") == $"127.0.0.1:{Port}" && !headers.ContainsKey("Transfer-Encoding");
            if (valid && IsAuthorized(headers.GetValueOrDefault("Authorization"), credential))
            {
                string method = parts[0], path = parts[1];
                int length = 0;
                if (headers.TryGetValue("Content-Length", out var rawLength) && (!int.TryParse(rawLength, out length) || length < 0 || length > 128)) valid = false;
                if (method == "GET" && path == "/eq" && length == 0 && used == bodyStart && valid)
                {
                    response = _settings; status = "200 OK";
                    lock (_stateLock) { if (sessionId != Interlocked.Read(ref _sessionId)) return; Interlocked.Exchange(ref _lastRequest, Environment.TickCount64); }
                }
                else if (method == "POST" && path is "/eq/status" or "/eq/stop" && valid && length > 0 && bodyStart + length <= request.Length
                    && headers.GetValueOrDefault("Content-Type") == "application/json" && used <= bodyStart + length)
                {
                    while (used < bodyStart + length)
                    {
                        int read = await stream.ReadAsync(request.AsMemory(used, bodyStart + length - used), cancellation).ConfigureAwait(false);
                        if (read == 0) return;
                        used += read;
                    }
                    try
                    {
                        using var json = JsonDocument.Parse(request.AsMemory(bodyStart, length));
                        if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.EnumerateObject().Count() == 1)
                        {
                            if (path == "/eq/status" && json.RootElement.TryGetProperty("applied", out var applied) && applied.TryGetInt64(out long revision)
                                && revision >= 0 && revision <= Interlocked.Read(ref _revision))
                            {
                                lock (_stateLock) { if (sessionId != Interlocked.Read(ref _sessionId)) return; Interlocked.Exchange(ref _appliedRevision, revision); Interlocked.Exchange(ref _lastApplied, Environment.TickCount64); _everApplied = true; status = "200 OK"; }
                            }
                            else if (path == "/eq/stop" && json.RootElement.TryGetProperty("stopped", out var stopped) && stopped.ValueKind == JsonValueKind.True)
                            {
                                lock (_stateLock) { if (sessionId != Interlocked.Read(ref _sessionId)) return; Interlocked.Exchange(ref _lastApplied, 0); _everApplied = false; status = "200 OK"; }
                            }
                        }
                    }
                    catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException) { }
                }
            }
            else if (valid) status = "401 Unauthorized";
        }
        cancellation.ThrowIfCancellationRequested();
        if (sessionId != Interlocked.Read(ref _sessionId)) return;
        var prefix = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Length: {response.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(prefix, cancellation).ConfigureAwait(false);
        await stream.WriteAsync(response, cancellation).ConfigureAwait(false);
    }
}
