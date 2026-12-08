// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Arcanum.Data.Mesh;

/// <summary>
/// Messages longer than a packet over a <see cref="MeshRadio"/>: each is cut into numbered parts, sent one at a time
/// on the private application port, each acknowledged by the other node (and sent again when it isn't), and put back
/// together where it arrives. A request is answered with a reply that carries the request's number.
/// <para>
/// A part's first five bytes: the protocol (high four bits, <see cref="Version"/>) and kind (low four bits,
/// <see cref="MeshMessageKind"/>), the message number (two bytes, high first), the part's index and the number of parts.
/// </para>
/// </summary>
public sealed class MeshMessenger : IDisposable
{
    public const int Version = 1, HeaderSize = 5;

    /// <summary>Bytes of the message in each part.</summary>
    public const int PartSize = MeshProto.MaxPayload - HeaderSize;

    /// <summary>The longest message: 255 parts.</summary>
    public const int MaxMessage = PartSize * 255;

    /// <summary>How many times a part is sent before the message is given up.</summary>
    public const int Attempts = 4;

    /// <summary>How long to wait before sending again when the radio was busy (refused the packet, airtime, rate limit).</summary>
    public TimeSpan BusyWait { get; init; } = TimeSpan.FromSeconds(30);

    private readonly MeshRadio _radio;
    private readonly ConcurrentDictionary<(uint From, MeshMessageKind Kind, ushort Id), Incoming> _incoming = new();
    private readonly ConcurrentDictionary<(uint From, MeshMessageKind Kind, ushort Id), DateTime> _done = new();
    private readonly ConcurrentDictionary<(uint From, ushort Id), TaskCompletionSource<(MeshMessageKind, byte[])>> _replies = new();
    private readonly ConcurrentDictionary<(uint From, ushort Id), Action<int, int>> _replyParts = new();

    /// <summary>A whole request arrived: its sender, its number and its bytes (raised on the radio's reading thread).</summary>
    public event Action<uint, ushort, byte[]>? RequestReceived;

    public MeshMessenger(MeshRadio radio)
    {
        _radio = radio;
        _radio.Received += OnPacket;
    }

    /// <summary>
    /// Sends a request to <paramref name="to"/> and waits for its reply (a <see cref="MeshMessageKind.Reply"/> or
    /// <see cref="MeshMessageKind.Error"/>). <paramref name="progress"/> hears each part sent and the part count;
    /// <paramref name="received"/> each part of the reply that arrives and theirs. The wait runs out
    /// <paramref name="replyTimeout"/> after the request went or the reply's last part came, so a long reply has time.
    /// </summary>
    public async Task<(MeshMessageKind Kind, byte[] Body)> RequestAsync(uint to, byte[] body, TimeSpan replyTimeout,
        IProgress<(int Sent, int Parts)>? progress = null, CancellationToken cancel = default, IProgress<(int Got, int Parts)>? received = null)
    {
        ushort id;
        TaskCompletionSource<(MeshMessageKind, byte[])> reply;
        do
        {
            id = (ushort)RandomNumberGenerator.GetInt32(1, ushort.MaxValue);
            reply = new TaskCompletionSource<(MeshMessageKind, byte[])>(TaskCreationOptions.RunContinuationsAsynchronously);
        } while (!_replies.TryAdd((to, id), reply));
        try
        {
            await SendAsync(to, MeshMessageKind.Request, id, body, progress, cancel);
            long last = DateTime.UtcNow.Ticks;
            _replyParts[(to, id)] = (got, parts) =>
            {
                Interlocked.Exchange(ref last, DateTime.UtcNow.Ticks);
                received?.Report((got, parts));
            };
            while (true)
            {
                var left = replyTimeout - (DateTime.UtcNow - new DateTime(Interlocked.Read(ref last), DateTimeKind.Utc));
                if (left <= TimeSpan.Zero) throw new TimeoutException("No reply came over the mesh.");
                var check = left < TimeSpan.FromSeconds(5) ? left : TimeSpan.FromSeconds(5);
                if (await Task.WhenAny(reply.Task, Task.Delay(check, cancel)) == reply.Task) return await reply.Task;
                cancel.ThrowIfCancellationRequested();
            }
        }
        finally
        {
            _replies.TryRemove((to, id), out _);
            _replyParts.TryRemove((to, id), out _);
        }
    }

    /// <summary>Answers request <paramref name="id"/> of <paramref name="to"/>.</summary>
    public Task ReplyAsync(uint to, ushort id, MeshMessageKind kind, byte[] body, CancellationToken cancel = default) =>
        SendAsync(to, kind, id, body, null, cancel);

    /// <summary>Sends every part, each until acknowledged (at most <see cref="Attempts"/> times).</summary>
    /// <exception cref="MeshSendException">A part didn't get through.</exception>
    public async Task SendAsync(uint to, MeshMessageKind kind, ushort id, byte[] body, IProgress<(int Sent, int Parts)>? progress, CancellationToken cancel)
    {
        var parts = Cut(kind, id, body);
        progress?.Report((0, parts.Count));
        for (int i = 0; i < parts.Count; i++)
        {
            string? why = null;
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                try
                {
                    var sent = await _radio.SendPacketAsync(to, MeshProto.PrivatePort, parts[i], cancel);
                    int error = sent.Error;
                    if (error == 0)
                    {
                        why = null;
                        break;
                    }
                    why = sent.Refused
                        ? $"the radio didn't take the packet ({RoutingError(error)}, code {error}; {sent.Free} free places in its send queue)"
                        : $"{RoutingError(error)} (code {error})";
                    if (sent.Refused || error is 9 or 38) await Task.Delay(BusyWait, cancel); // queue full, airtime or rate limit: wait first
                }
                catch (TimeoutException e) { why = e.Message; }
            }
            if (why is not null) throw new MeshSendException($"Part {i + 1} of {parts.Count} didn't get through: {why}");
            progress?.Report((i + 1, parts.Count));
        }
    }

    /// <summary>The parts of a message.</summary>
    public static List<byte[]> Cut(MeshMessageKind kind, ushort id, byte[] body)
    {
        if (body.Length > MaxMessage) throw new ArgumentException($"A message carries at most {MaxMessage} bytes.", nameof(body));
        int count = Math.Max(1, (body.Length + PartSize - 1) / PartSize);
        var parts = new List<byte[]>(count);
        for (int i = 0; i < count; i++)
        {
            int start = i * PartSize, length = Math.Min(PartSize, body.Length - start);
            var part = new byte[HeaderSize + length];
            part[0] = (byte)(Version << 4 | (int)kind);
            part[1] = (byte)(id >> 8);
            part[2] = (byte)id;
            part[3] = (byte)i;
            part[4] = (byte)count;
            Array.Copy(body, start, part, HeaderSize, length);
            parts.Add(part);
        }
        return parts;
    }

    private void OnPacket(FromRadio.Packet packet)
    {
        if (packet.Port != MeshProto.PrivatePort || packet.Payload.Length < HeaderSize || packet.Payload[0] >> 4 != Version) return;
        var kind = (MeshMessageKind)(packet.Payload[0] & 0x0F);
        if (kind is not (MeshMessageKind.Request or MeshMessageKind.Reply or MeshMessageKind.Error)) return;
        ushort id = (ushort)(packet.Payload[1] << 8 | packet.Payload[2]);
        int index = packet.Payload[3], count = packet.Payload[4];
        if (count == 0 || index >= count) return;
        var key = (packet.From, kind, id);
        Forget();
        if (_done.ContainsKey(key)) return; // a part sent again after the message was whole
        var incoming = _incoming.GetOrAdd(key, _ => new Incoming(count));
        if (incoming.Parts.Length != count) return;
        incoming.Parts[index] ??= packet.Payload[HeaderSize..];
        incoming.Last = DateTime.UtcNow;
        if (kind != MeshMessageKind.Request && _replyParts.TryGetValue((packet.From, id), out var heard))
            heard(incoming.Parts.Count(p => p is not null), count);
        if (incoming.Parts.Any(p => p is null)) return;
        _incoming.TryRemove(key, out _);
        _done[key] = DateTime.UtcNow;
        var body = incoming.Parts.SelectMany(p => p!).ToArray();
        if (kind == MeshMessageKind.Request) RequestReceived?.Invoke(packet.From, id, body);
        else if (_replies.TryGetValue((packet.From, id), out var waiting)) waiting.TrySetResult((kind, body));
    }

    /// <summary>Drops messages left half-arrived for an hour, and the record of whole ones after a day.</summary>
    private void Forget()
    {
        var now = DateTime.UtcNow;
        foreach (var (key, incoming) in _incoming)
            if (now - incoming.Last > TimeSpan.FromHours(1)) _incoming.TryRemove(key, out _);
        foreach (var (key, at) in _done)
            if (now - at > TimeSpan.FromDays(1)) _done.TryRemove(key, out _);
    }

    /// <summary>What the radio's routing error numbers mean, for the player.</summary>
    public static string RoutingError(int error) => error switch
    {
        1 => "no route to the node",
        2 => "the node refused it",
        3 => "timed out",
        4 => "the radio has no way to send",
        5 => "no acknowledgement after every retry",
        6 => "no such channel",
        7 => "too large",
        8 => "no answer",
        9 => "the radio used its share of airtime (duty cycle); it waits before sending again",
        32 => "bad request",
        33 => "not authorized",
        34 or 39 => "the encryption to that node failed",
        35 => "the radio doesn't have that node's public key yet",
        38 => "too many packets: the radio is holding back",
        _ => "an error the game doesn't know",
    };

    public void Dispose() => _radio.Received -= OnPacket;

    private sealed class Incoming
    {
        public readonly byte[]?[] Parts;
        public DateTime Last = DateTime.UtcNow;
        public Incoming(int count) => Parts = new byte[]?[count];
    }
}

public enum MeshMessageKind
{
    Request = 1,
    Reply = 2,
    /// <summary>A reply saying the request couldn't be carried out; its body is a short text.</summary>
    Error = 3,
}

/// <summary>A message couldn't be sent over the mesh.</summary>
public sealed class MeshSendException(string message) : Exception(message);
