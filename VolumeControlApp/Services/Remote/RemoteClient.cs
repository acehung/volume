namespace VolumeControlApp.Services.Remote;

public enum RemoteDenial { WrongCode, NoCode, Unknown, Version, Impostor }

public sealed class RemoteDeniedException(RemoteDenial reason) : Exception(reason.ToString())
{
    public RemoteDenial Reason { get; } = reason;
}

/// <summary>The phone's side of one connection.</summary>
public sealed class RemoteClient(RemoteChannel channel, string phoneId, string phoneName) : IDisposable
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, RemoteMessage> _outgoing = [];
    private readonly SemaphoreSlim _ready = new(0);
    private readonly CancellationTokenSource _lifetime = new();

    public string HostName { get; private set; } = "";
    /// <summary>Set once a code was accepted; has to be stored for the next connection.</summary>
    public string? NewToken { get; private set; }

    /// <summary>Returns true when connected, false when the laptop wants a code first.</summary>
    public async Task<bool> OpenAsync(string? token)
    {
        var nonce = RemoteProtocol.NewSecret();
        await channel.SendAsync(new("hello") { Version = RemoteProtocol.Version, Id = phoneId, Name = phoneName, Nonce = nonce }).ConfigureAwait(false);
        var challenge = await channel.ReceiveAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
        if (challenge.Type == "denied") throw Denied(challenge);
        if (challenge.Type != "challenge" || !RemoteProtocol.IsNonce(challenge.Nonce)) throw new InvalidDataException("Unexpected answer.");
        HostName = challenge.Name ?? "";
        if (token is null || challenge.Known != true) return false;
        await channel.SendAsync(new("proof") { Proof = RemoteProtocol.Prove(token, "phone", phoneId, nonce, challenge.Nonce!) }).ConfigureAwait(false);
        var welcome = await channel.ReceiveAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
        if (welcome.Type != "welcome") throw Denied(welcome);
        // The laptop proves itself too, so that another device with the same name cannot take its place.
        if (!RemoteProtocol.Same(welcome.Proof, RemoteProtocol.Prove(token, "host", phoneId, nonce, challenge.Nonce!))) throw new RemoteDeniedException(RemoteDenial.Impostor);
        return true;
    }

    public async Task PairAsync(string code)
    {
        await channel.SendAsync(new("pair") { Code = code }).ConfigureAwait(false);
        var answer = await channel.ReceiveAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
        if (answer.Type != "paired" || !RemoteProtocol.IsNonce(answer.Token)) throw Denied(answer);
        NewToken = answer.Token;
    }

    private static RemoteDeniedException Denied(RemoteMessage message) => new(message.Reason switch
    {
        "wrong-code" => RemoteDenial.WrongCode,
        "no-code" => RemoteDenial.NoCode,
        "version" => RemoteDenial.Version,
        _ => RemoteDenial.Unknown
    });

    /// <summary>Only the newest value per control is sent, so a fast turn never queues up behind a slow link.</summary>
    public void Send(RemoteMessage message)
    {
        lock (_lock) _outgoing[message.Type is "output" or "input" or "select" ? message.Type : $"{message.Type}:{message.Key}"] = message;
        try { if (_ready.CurrentCount == 0) _ready.Release(); } catch (ObjectDisposedException) { }
    }

    /// <summary>Runs until the connection ends, then throws or returns.</summary>
    public async Task RunAsync(Action<RemoteState> onState)
    {
        var sending = SendLoopAsync();
        try
        {
            while (true)
            {
                var message = await channel.ReceiveAsync(RemoteProtocol.SilenceLimit, _lifetime.Token).ConfigureAwait(false);
                if (message is { Type: "state", State: { } state }) onState(state);
            }
        }
        finally
        {
            Dispose();
            try { await sending.ConfigureAwait(false); } catch { /* Ended together with the connection. */ }
        }
    }

    private async Task SendLoopAsync()
    {
        try
        {
            while (true)
            {
                var wanted = await _ready.WaitAsync(RemoteProtocol.PingInterval, _lifetime.Token).ConfigureAwait(false);
                RemoteMessage[] messages;
                lock (_lock) { messages = [.. _outgoing.Values]; _outgoing.Clear(); }
                if (!wanted && messages.Length == 0) messages = [new("ping")];
                foreach (var message in messages) await channel.SendAsync(message, _lifetime.Token).ConfigureAwait(false);
                await Task.Delay(25, _lifetime.Token).ConfigureAwait(false);
            }
        }
        catch { channel.Dispose(); }
    }

    public void Dispose()
    {
        if (!_lifetime.IsCancellationRequested) _lifetime.Cancel();
        channel.Dispose();
    }
}

public sealed record RemoteDevice(string Address, string Name);

/// <summary>How the phone reaches laptops.</summary>
public interface IRemoteLink
{
    bool IsOn { get; }
    Task<bool> RequestAccessAsync();
    IReadOnlyList<RemoteDevice> GetPairedComputers();
    Task<RemoteChannel> ConnectAsync(RemoteDevice device, CancellationToken cancellation);
    void OpenSettings();
}
