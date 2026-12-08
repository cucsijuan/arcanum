// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Arcanum.Data.Mesh;

/// <summary>
/// A mesh radio driven through its client interface: a byte stream (USB serial, or TCP to a radio on the network) of
/// frames, each 0x94 0xC3, the length (two bytes, high first) and a protocol buffer message (<see cref="MeshProto"/>).
/// Bytes outside frames are the radio's own log lines and are skipped. On connecting it asks for the radio's
/// configuration, which gives this node's number and the nodes it knows; then it sends packets and hands on the ones
/// that arrive.
/// </summary>
public sealed class MeshRadio : IAsyncDisposable
{
    private const byte Start1 = 0x94, Start2 = 0xC3;
    private const int MaxFrame = 512;

    /// <summary>How many nodes a packet may pass through: the radio firmware's own default.</summary>
    public const uint DefaultHopLimit = 3;

    private readonly Stream _stream;
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<uint, TaskCompletionSource<MeshSendResult>> _waiting = new();
    private readonly ConcurrentDictionary<uint, MeshNode> _nodes = new();
    private TaskCompletionSource<bool> _configured = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private uint _configNonce;
    private Task? _reading, _beating;

    /// <summary>The time the radio has to say whether a packet arrived, before it is taken as lost.</summary>
    public TimeSpan AckTimeout { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>How many nodes each packet may pass through.</summary>
    public uint HopLimit { get; init; } = DefaultHopLimit;

    /// <summary>This radio's node number (its address on the mesh).</summary>
    public uint NodeNum { get; private set; }

    /// <summary>The nodes this radio knows, this one left out, the ones heard last first.</summary>
    public IReadOnlyList<MeshNode> Nodes =>
        _nodes.Values.Where(n => n.Num != NodeNum).OrderByDescending(n => n.LastHeard ?? DateTime.MinValue).ThenBy(n => n.Label).ToList();

    /// <summary>A packet for an application reached this node (raised on the reading thread).</summary>
    public event Action<FromRadio.Packet>? Received;

    /// <summary>The stream ended or broke: the radio is gone (raised once, on the reading thread).</summary>
    public event Action<Exception?>? Closed;

    public MeshRadio(Stream stream) => _stream = stream;

    /// <summary>Starts reading and asks for the radio's configuration; done once the radio sent it all.</summary>
    public async Task ConnectAsync(CancellationToken cancel = default, TimeSpan? timeout = null)
    {
        _reading = Task.Run(ReadLoop);
        // A radio that was printing its log (or asleep) switches to frames on the first one; a run of the second start
        // byte wakes it without being taken for the start of a frame.
        await WriteRaw(Enumerable.Repeat(Start2, 32).ToArray(), cancel);
        await Task.Delay(100, cancel);
        _configNonce = (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue);
        await SendAsync(MeshProto.ToRadioWantConfig(_configNonce), cancel);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(20));
        try { await _configured.Task.WaitAsync(limit.Token); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new TimeoutException("The radio didn't answer: is it a mesh radio, and is it on?");
        }
        _beating = Task.Run(BeatLoop);
    }

    /// <summary>
    /// Sends <paramref name="payload"/> to <paramref name="to"/> on <paramref name="port"/> and waits for the mesh's word on
    /// it: error 0 when the other node acknowledged it, else the radio's routing error, or its refusal when it didn't
    /// queue the packet (<see cref="MeshSendResult.Refused"/>).
    /// </summary>
    /// <exception cref="TimeoutException">No word in <see cref="AckTimeout"/>.</exception>
    public async Task<MeshSendResult> SendPacketAsync(uint to, int port, byte[] payload, CancellationToken cancel = default)
    {
        if (payload.Length > MeshProto.MaxPayload) throw new ArgumentException($"A packet carries at most {MeshProto.MaxPayload} bytes.", nameof(payload));
        uint id;
        TaskCompletionSource<MeshSendResult> done;
        do
        {
            id = (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue);
            done = new TaskCompletionSource<MeshSendResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        } while (!_waiting.TryAdd(id, done));
        _destinations[id] = to;
        try
        {
            await SendAsync(MeshProto.ToRadioPacket(to, id, port, payload, HopLimit), cancel);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel, _stop.Token);
            limit.CancelAfter(AckTimeout);
            try { return await done.Task.WaitAsync(limit.Token); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested && !_stop.IsCancellationRequested)
            {
                throw new TimeoutException("No acknowledgement from the other node.");
            }
        }
        finally
        {
            _waiting.TryRemove(id, out _);
            _destinations.TryRemove(id, out _);
        }
    }

    private readonly ConcurrentDictionary<uint, uint> _destinations = new();

    /// <summary>Sends a ToRadio message in a frame.</summary>
    private async Task SendAsync(byte[] message, CancellationToken cancel)
    {
        if (message.Length > MaxFrame) throw new ArgumentException("The message is too long for a frame.");
        var frame = new byte[4 + message.Length];
        frame[0] = Start1;
        frame[1] = Start2;
        frame[2] = (byte)(message.Length >> 8);
        frame[3] = (byte)message.Length;
        message.CopyTo(frame, 4);
        await WriteRaw(frame, cancel);
    }

    private async Task WriteRaw(byte[] bytes, CancellationToken cancel)
    {
        await _writing.WaitAsync(cancel);
        try
        {
            await _stream.WriteAsync(bytes, cancel);
            await _stream.FlushAsync(cancel);
        }
        finally { _writing.Release(); }
    }

    private async Task BeatLoop()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(60), _stop.Token);
                await SendAsync(MeshProto.ToRadioHeartbeat((uint)RandomNumberGenerator.GetInt32(1, int.MaxValue)), _stop.Token);
            }
        }
        catch (Exception) { /* closed: the reading side says why */ }
    }

    private async Task ReadLoop()
    {
        Exception? why = null;
        try
        {
            var buffer = new byte[4096];
            var frame = new byte[MaxFrame];
            int state = 0, length = 0, have = 0;
            while (!_stop.IsCancellationRequested)
            {
                int count = await _stream.ReadAsync(buffer, _stop.Token);
                if (count == 0) break;
                for (int i = 0; i < count; i++)
                {
                    byte b = buffer[i];
                    switch (state)
                    {
                        case 0: if (b == Start1) state = 1; break;
                        case 1: state = b == Start2 ? 2 : b == Start1 ? 1 : 0; break;
                        case 2: length = b << 8; state = 3; break;
                        case 3:
                            length |= b;
                            have = 0;
                            state = length > MaxFrame ? 0 : length == 0 ? 0 : 4;
                            break;
                        case 4:
                            frame[have++] = b;
                            if (have == length)
                            {
                                state = 0;
                                Handle(frame.AsSpan(0, length));
                            }
                            break;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception e) { why = e; }
        _configured.TrySetException(why ?? new IOException("The radio closed the connection."));
        foreach (var waiting in _waiting.Values) waiting.TrySetException(why ?? new IOException("The radio closed the connection."));
        if (!_stop.IsCancellationRequested) Closed?.Invoke(why);
    }

    private void Handle(ReadOnlySpan<byte> bytes)
    {
        FromRadio message;
        try { message = MeshProto.ReadFromRadio(bytes); }
        catch (InvalidDataException) { return; } // a damaged frame: the stream picks up at the next one
        switch (message)
        {
            case FromRadio.MyInfo my: NodeNum = my.NodeNum; break;
            case FromRadio.Node node: _nodes[node.Info.Num] = node.Info; break;
            case FromRadio.ConfigComplete done when done.Nonce == _configNonce: _configured.TrySetResult(true); break;
            case FromRadio.Routing routing when _waiting.TryGetValue(routing.RequestId, out var waiting):
                // For a packet to one node, only that node's acknowledgement says it arrived; this radio's own "none" is
                // only that a neighbour passed it on. Errors come from this radio.
                if (routing.Error != 0 || !_destinations.TryGetValue(routing.RequestId, out uint to) || to == MeshProto.Broadcast || routing.From == to)
                    waiting.TrySetResult(new MeshSendResult(routing.Error));
                break;
            case FromRadio.QueueStatus queue when queue.Result != 0 && _waiting.TryGetValue(queue.PacketId, out var refused):
                refused.TrySetResult(new MeshSendResult(queue.Result, Refused: true, Free: queue.Free));
                break;
            case FromRadio.Packet packet:
                Received?.Invoke(packet);
                break;
            case FromRadio.Rebooted:
                // A radio that restarted forgets this client: ask again for its configuration.
                _configured = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _ = SendAsync(MeshProto.ToRadioWantConfig(_configNonce), _stop.Token);
                break;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested) return;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await SendAsync(MeshProto.ToRadioDisconnect(), limit.Token);
        }
        catch (Exception) { /* already gone */ }
        _stop.Cancel();
        await _stream.DisposeAsync();
        foreach (var task in new[] { _reading, _beating })
        {
            if (task is null) continue;
            try { await task.WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (Exception) { /* closing */ }
        }
        _stop.Dispose();
    }
}

/// <summary>
/// What became of a packet sent: <paramref name="Error"/> 0 when the other node acknowledged it, else the radio's error
/// number. <paramref name="Refused"/>: the radio didn't take the packet into its send queue at all (its answer to the
/// packet), with <paramref name="Free"/> places left in that queue.
/// </summary>
public readonly record struct MeshSendResult(int Error, bool Refused = false, uint Free = 0);
