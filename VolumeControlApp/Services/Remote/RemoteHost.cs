using System.Security.Cryptography;

namespace VolumeControlApp.Services.Remote;

/// <summary>
/// The laptop's side of the remote control, independent of how the phone is connected. A phone gets in only with the
/// token it received when it was added, and it is added only while a code is being shown on the laptop.
/// </summary>
public sealed class RemoteHost(string hostName, IDictionary<string, TrustedPhone> phones, Action<RemoteMessage> onCommand, Action onChanged)
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(2);
    private const int MaxAttempts = 5, MaxConnections = 4;
    private static readonly HashSet<string> Commands = ["volume", "mute", "dim", "select", "eqband", "eqbypass", "eqsystem", "eqadd", "eqremove", "eqreset", "output", "input"];

    private readonly Lock _lock = new();
    private readonly List<Connection> _connections = [];
    private string? _code;
    private long _codeExpires;
    private int _attempts;
    private RemoteState? _state;

    private sealed class Connection(RemoteChannel channel)
    {
        public readonly RemoteChannel Channel = channel;
        public string? PhoneId; // set once it is let in
        public RemoteState? Pending;
        public IReadOnlyList<RemoteTarget>? SentTargets;
        public RemoteEq? SentEq;
        public RemoteDevices? SentDevices;
        public bool Sending;
    }

    public string? Code { get { lock (_lock) return CurrentCode(); } }
    public IReadOnlyList<string> ConnectedNames
    {
        get { lock (_lock) return [.. _connections.Where(item => item.PhoneId is not null && phones.ContainsKey(item.PhoneId)).Select(item => phones[item.PhoneId!].Name).Distinct()]; }
    }
    public bool HasConnections { get { lock (_lock) return _connections.Any(item => item.PhoneId is not null); } }
    public IReadOnlyList<KeyValuePair<string, TrustedPhone>> Phones { get { lock (_lock) return [.. phones]; } }

    private string? CurrentCode()
    {
        if (_code is not null && Environment.TickCount64 > _codeExpires) _code = null;
        return _code;
    }

    public void ShowCode()
    {
        lock (_lock)
        {
            _code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
            _codeExpires = Environment.TickCount64 + (long)CodeLifetime.TotalMilliseconds;
            _attempts = 0;
        }
        onChanged();
    }

    public void HideCode()
    {
        lock (_lock) _code = null;
        onChanged();
    }

    public void Remove(string phoneId)
    {
        RemoteChannel[] open;
        lock (_lock)
        {
            phones.Remove(phoneId);
            open = [.. _connections.Where(item => item.PhoneId == phoneId).Select(item => item.Channel)];
        }
        foreach (var channel in open) channel.Dispose();
        onChanged();
    }

    public void DisconnectAll()
    {
        RemoteChannel[] open;
        lock (_lock) { open = [.. _connections.Select(item => item.Channel)]; _state = null; }
        foreach (var channel in open) channel.Dispose();
    }

    /// <summary>Sends the state to every phone that was let in. A slow link skips to the newest state instead of falling behind.</summary>
    public void Publish(RemoteState state)
    {
        lock (_lock)
        {
            _state = state;
            foreach (var connection in _connections.Where(item => item.PhoneId is not null)) Queue(connection, state);
        }
    }

    private void Queue(Connection connection, RemoteState state)
    {
        connection.Pending = state;
        if (connection.Sending) return;
        connection.Sending = true;
        _ = Task.Run(() => SendPendingAsync(connection));
    }

    private async Task SendPendingAsync(Connection connection)
    {
        try
        {
            while (true)
            {
                RemoteState? state;
                lock (_lock)
                {
                    state = connection.Pending;
                    connection.Pending = null;
                    if (state is null) { connection.Sending = false; return; }
                }
                var targets = state.Targets ?? [];
                // The list is by far the largest part and rarely changes while a knob is turned.
                var same = connection.SentTargets is { } sent && sent.SequenceEqual(targets);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                var changes = state with { Targets = same ? null : targets, Eq = Equals(connection.SentEq, state.Eq) ? null : state.Eq,
                    Devices = Equals(connection.SentDevices, state.Devices) ? null : state.Devices };
                await connection.Channel.SendAsync(new("state") { State = changes }, timeout.Token).ConfigureAwait(false);
                connection.SentTargets = targets;
                connection.SentEq = state.Eq;
                connection.SentDevices = state.Devices;
            }
        }
        catch { connection.Channel.Dispose(); }
    }

    public async Task ServeAsync(RemoteChannel channel)
    {
        var connection = new Connection(channel);
        lock (_lock)
        {
            if (_connections.Count >= MaxConnections) { channel.Dispose(); return; }
            _connections.Add(connection);
        }
        try
        {
            if (await AuthenticateAsync(channel).ConfigureAwait(false) is not { } phoneId) return;
            lock (_lock)
            {
                if (!phones.ContainsKey(phoneId)) return; // removed in the meantime
                connection.PhoneId = phoneId;
                if (_state is not null) Queue(connection, _state);
            }
            onChanged();
            while (true)
            {
                var message = await channel.ReceiveAsync(RemoteProtocol.SilenceLimit).ConfigureAwait(false);
                if (message.Type == "ping") await channel.SendAsync(new("pong")).ConfigureAwait(false);
                else if (IsAllowed(message)) onCommand(message);
            }
        }
        catch (Exception) { /* The phone left, went out of range or sent something invalid: drop it. */ }
        finally
        {
            channel.Dispose();
            lock (_lock) _connections.Remove(connection);
            onChanged();
        }
    }

    private async Task<string?> AuthenticateAsync(RemoteChannel channel)
    {
        var hello = await channel.ReceiveAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
        if (hello.Type != "hello" || !Guid.TryParseExact(hello.Id, "N", out _) || !RemoteProtocol.IsNonce(hello.Nonce)) return null;
        if (hello.Version != RemoteProtocol.Version)
        {
            await channel.SendAsync(new("denied") { Reason = "version" }).ConfigureAwait(false);
            return null;
        }
        var id = hello.Id!;
        var nonce = RemoteProtocol.NewSecret();
        TrustedPhone? phone;
        lock (_lock) phones.TryGetValue(id, out phone);
        await channel.SendAsync(new("challenge") { Nonce = nonce, Name = hostName, Known = phone is not null }).ConfigureAwait(false);

        while (true)
        {
            var answer = await channel.ReceiveAsync(CodeLifetime).ConfigureAwait(false);
            if (answer.Type == "proof")
            {
                if (phone is null || !RemoteProtocol.Same(answer.Proof, RemoteProtocol.Prove(phone.Token, "phone", id, hello.Nonce!, nonce)))
                {
                    await channel.SendAsync(new("denied") { Reason = "unknown" }).ConfigureAwait(false);
                    return null;
                }
                await channel.SendAsync(new("welcome") { Proof = RemoteProtocol.Prove(phone.Token, "host", id, hello.Nonce!, nonce) }).ConfigureAwait(false);
                return id;
            }
            if (answer.Type != "pair") return null;

            string? reason = null, token = null;
            lock (_lock)
            {
                if (CurrentCode() is not { } code) reason = "no-code";
                else if (!RemoteProtocol.Same(answer.Code, code))
                {
                    reason = "wrong-code";
                    // Guessing ends the code for everyone; a new one has to be requested on the laptop.
                    if (++_attempts >= MaxAttempts) _code = null;
                }
                else
                {
                    _code = null;
                    token = RemoteProtocol.NewSecret();
                    phones[id] = new(CleanName(hello.Name), token);
                }
            }
            onChanged();
            if (token is not null)
            {
                await channel.SendAsync(new("paired") { Token = token }).ConfigureAwait(false);
                return id;
            }
            await channel.SendAsync(new("denied") { Reason = reason }).ConfigureAwait(false);
        }
    }

    private static bool IsAllowed(RemoteMessage message) => Commands.Contains(message.Type)
        && message.Volume is null or (>= 0 and <= 1) && message.Key is null or { Length: <= 300 }
        && (message.Type == "eqband" ? message.Band is { IsValid: true } : message.Band is null);

    private static string CleanName(string? name)
    {
        var clean = new string([.. (name ?? "").Where(c => !char.IsControl(c)).Take(40)]).Trim();
        return clean.Length > 0 ? clean : "Điện thoại";
    }
}
