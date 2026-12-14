using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using VolumeControlApp.Models;

namespace VolumeControlApp.Services;

public sealed class WebEqualizerService : IDisposable
{
    private const int Port = 38962;
    private TcpListener? _listener;
    private CancellationTokenSource? _lifetime;
    private volatile byte[] _settings = "{\"gain\":1,\"filters\":[]}"u8.ToArray();
    private long _lastRequest;

    public bool IsConnected => Interlocked.Read(ref _lastRequest) is var request && request != 0
        && Environment.TickCount64 - request < 2500;

    public void Start(string code)
    {
        if (_listener is not null)
            return;

        var listener = new TcpListener(IPAddress.Loopback, Port) { ExclusiveAddressUse = true };
        listener.Start();
        _listener = listener;
        _lifetime = new CancellationTokenSource();
        _ = ListenAsync(listener, $"/eq/{code}", _lifetime.Token);
    }

    public void Update(IEnumerable<EqBand> bands, bool bypassed)
    {
        var filters = bypassed ? [] : bands.Where(band => band.IsEnabled && double.IsFinite(band.Frequency)
                && double.IsFinite(band.GainDb) && double.IsFinite(band.Q)).Select(EqFilterCoefficients.Create).ToArray();
        _settings = JsonSerializer.SerializeToUtf8Bytes(new
        {
            gain = Math.Pow(10, -EqFilterCoefficients.CalculateHeadroom(filters) / 20),
            filters = filters.Select(filter => new[] { filter.B0, filter.B1, filter.B2, filter.A1, filter.A2 })
        });
    }

    public void Stop()
    {
        _lifetime?.Cancel();
        _listener?.Stop();
        _lifetime?.Dispose();
        _lifetime = null;
        _listener = null;
        Interlocked.Exchange(ref _lastRequest, 0);
    }

    public void Dispose() => Stop();

    private async Task ListenAsync(TcpListener listener, string route, CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                using var connection = await listener.AcceptTcpClientAsync(stopping).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                await RespondAsync(connection.GetStream(), route, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is SocketException or IOException or OperationCanceledException or ObjectDisposedException)
            {
                if (stopping.IsCancellationRequested)
                    return;
            }
        }
    }

    private async Task RespondAsync(NetworkStream stream, string route, CancellationToken cancellation)
    {
        var request = new byte[4096];
        var used = 0;
        string[]? headers = null;
        while (used < request.Length)
        {
            var read = await stream.ReadAsync(request.AsMemory(used), cancellation).ConfigureAwait(false);
            if (read == 0)
                return;
            used += read;
            var end = request.AsSpan(0, used).IndexOf("\r\n\r\n"u8);
            if (end >= 0)
            {
                headers = Encoding.ASCII.GetString(request, 0, end).Split("\r\n");
                break;
            }
        }

        var ok = headers is not null && headers[0] == $"GET {route} HTTP/1.1"
            && headers.Any(line => line.Equals($"Host: 127.0.0.1:{Port}", StringComparison.OrdinalIgnoreCase));
        var response = ok ? _settings : [];
        var status = ok ? "200 OK" : "404 Not Found";
        var prefix = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nCache-Control: no-store\r\nContent-Length: {response.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(prefix, cancellation).ConfigureAwait(false);
        if (ok)
        {
            await stream.WriteAsync(response, cancellation).ConfigureAwait(false);
            Interlocked.Exchange(ref _lastRequest, Environment.TickCount64);
        }
    }
}
