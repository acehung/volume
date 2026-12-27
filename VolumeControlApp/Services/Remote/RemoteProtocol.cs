using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using VolumeControlApp.Models;

namespace VolumeControlApp.Services.Remote;

/// <summary>Something open on the laptop. <paramref name="Volume"/> is null while it cannot be adjusted (or is not known yet).</summary>
public sealed record RemoteTarget(string Key, string Name, string? Detail, double? Volume, bool IsTab);

/// <summary>One point of the laptop's equalizer.</summary>
public sealed record RemoteBand(string Id, double Frequency, double Gain, double Q, EqFilterType Type, bool On)
{
    /// <summary>The limits of the equalizer itself. Whatever a phone sends is checked against them.</summary>
    [JsonIgnore]
    public bool IsValid => Id is { Length: > 0 and <= 40 } && Frequency is >= 20 and <= 20000 && Gain is >= -12 and <= 12 && Q is >= 0.3 and <= 8 && Enum.IsDefined(Type);
}

/// <summary>The laptop's equalizer. <paramref name="System"/> is null when it cannot be applied to all sound of the laptop.</summary>
public sealed record RemoteEq(bool Bypassed, bool? System, string Note, IReadOnlyList<RemoteBand> Bands)
{
    public bool Equals(RemoteEq? other) => other is not null && Bypassed == other.Bypassed && System == other.System && Note == other.Note && Bands.SequenceEqual(other.Bands);
    public override int GetHashCode() => HashCode.Combine(Bypassed, System, Note, Bands.Count);
}

/// <summary>A speaker, headset or microphone of the laptop. A null id follows the default device of Windows.</summary>
public sealed record RemoteAudioDevice(string? Id, string Name);

/// <summary>What the laptop can play to and record from, and the ids chosen on it.</summary>
public sealed record RemoteDevices(IReadOnlyList<RemoteAudioDevice> Outputs, IReadOnlyList<RemoteAudioDevice> Inputs, string? Output, string? Input)
{
    public bool Equals(RemoteDevices? other) => other is not null && Output == other.Output && Input == other.Input
        && Outputs.SequenceEqual(other.Outputs) && Inputs.SequenceEqual(other.Inputs);
    public override int GetHashCode() => HashCode.Combine(Output, Input, Outputs.Count, Inputs.Count);
}

/// <summary>
/// What the phone shows. A null volume means that the channel is not available; null targets, devices or a null equalizer
/// have not changed since the last message (a laptop with an older version never sends an equalizer or devices).
/// </summary>
public sealed record RemoteState(double Master, bool Muted, bool Dimmed, double Player, double? Mic, double? Music, double? Browser,
    string Output, IReadOnlyList<RemoteTarget>? Targets, RemoteEq? Eq = null, RemoteDevices? Devices = null);

/// <summary>Every message in either direction; <see cref="Type"/> says which fields matter.</summary>
public sealed record RemoteMessage(string Type)
{
    public int? Version { get; init; }
    public string? Id { get; init; }
    public string? Name { get; init; }
    public string? Nonce { get; init; }
    public string? Proof { get; init; }
    public string? Code { get; init; }
    public string? Token { get; init; }
    public string? Reason { get; init; }
    public bool? Known { get; init; }
    public string? Key { get; init; }
    public double? Volume { get; init; }
    public bool? On { get; init; }
    public RemoteBand? Band { get; init; }
    public RemoteState? State { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(RemoteMessage))]
[JsonSerializable(typeof(Dictionary<string, TrustedPhone>))]
internal sealed partial class RemoteJson : JsonSerializerContext;

internal static class RemoteWire
{
    /// <summary>Writes accented letters as they are. Escaped, a long list of tabs would grow past the message limit.</summary>
    public static readonly RemoteJson Json = new(new JsonSerializerOptions(RemoteJson.Default.Options) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}

public sealed record TrustedPhone(string Name, string Token);

public static class RemoteProtocol
{
    public const int Version = 1;
    /// <summary>Bluetooth service that the laptop offers and the phone looks for.</summary>
    public static readonly Guid ServiceId = new("6f0f2d6e-9c1b-4b7e-8a53-2d1c0e7a4b91");
    public static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(14);

    public static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>Proves knowledge of the token without sending it. Both nonces are covered, so a recording cannot be replayed.</summary>
    public static string Prove(string token, string role, string phoneId, string phoneNonce, string hostNonce) =>
        Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(token), Encoding.UTF8.GetBytes($"{role}|{phoneId}|{phoneNonce}|{hostNonce}")));

    public static bool Same(string? left, string? right) => left is not null && right is not null
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));

    public static bool IsNonce(string? value) => value is { Length: 44 } && Convert.TryFromBase64String(value, new byte[33], out var length) && length == 32;
}

/// <summary>Length-prefixed JSON messages over any connected stream.</summary>
public sealed class RemoteChannel(Stream input, Stream output, IDisposable? owner = null) : IDisposable
{
    private const int MaxMessage = 64 * 1024;
    private readonly SemaphoreSlim _writing = new(1, 1);
    private int _disposed;

    public async Task SendAsync(RemoteMessage message, CancellationToken cancellation = default)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message, RemoteWire.Json.RemoteMessage);
        if (body.Length > MaxMessage) throw new InvalidDataException("Message too large.");
        var frame = new byte[body.Length + 4];
        BinaryPrimitives.WriteInt32BigEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        await _writing.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            await output.WriteAsync(frame, cancellation).ConfigureAwait(false);
            await output.FlushAsync(cancellation).ConfigureAwait(false);
        }
        finally { _writing.Release(); }
    }

    /// <summary>Waits for the next message. Closes the connection when nothing arrives in time, because Bluetooth reads cannot always be cancelled.</summary>
    public async Task<RemoteMessage> ReceiveAsync(TimeSpan limit, CancellationToken cancellation = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(limit);
        await using var closing = timeout.Token.Register(Dispose);
        try
        {
            var head = new byte[4];
            await input.ReadExactlyAsync(head, timeout.Token).ConfigureAwait(false);
            var length = BinaryPrimitives.ReadInt32BigEndian(head);
            if (length is <= 0 or > MaxMessage) throw new InvalidDataException("Invalid message length.");
            var body = new byte[length];
            await input.ReadExactlyAsync(body, timeout.Token).ConfigureAwait(false);
            return JsonSerializer.Deserialize(body, RemoteJson.Default.RemoteMessage) ?? throw new InvalidDataException("Empty message.");
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid message.", error); }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { owner?.Dispose(); } catch { /* The other side may be gone already. */ }
        try { input.Dispose(); } catch { }
        try { output.Dispose(); } catch { }
    }
}
