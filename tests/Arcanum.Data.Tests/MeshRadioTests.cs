// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Threading.Channels;
using Arcanum.Data.Career;
using Arcanum.Data.Mesh;

namespace Arcanum.Data.Tests;

/// <summary>
/// The mesh radio client against a simulated radio: the frames and messages of its client interface, the parts of long
/// messages, acknowledgements and losses, and the career check signed for a relay.
/// </summary>
public class MeshRadioTests
{
    private const uint Field = 0x0000F1E1, Home = 0x00A0B0C0;

    [Fact]
    public async Task ConnectingReadsThisNodeAndTheNodesItHeard()
    {
        var mesh = new SimulatedMesh();
        await using var radio = await mesh.Connect(Field, ("Home base", "HOME", Home), ("Hilltop", "HILL", 0x1234u));
        Assert.Equal(Field, radio.NodeNum);
        Assert.Equal(new[] { "Home base (HOME)", "Hilltop (HILL)" }.OrderBy(n => n), radio.Nodes.Select(n => n.Label).OrderBy(n => n));
        Assert.DoesNotContain(radio.Nodes, n => n.Num == Field);
    }

    [Fact]
    public async Task TheRadiosOwnLogLinesBetweenFramesAreSkipped()
    {
        var mesh = new SimulatedMesh { Chatter = true };
        await using var radio = await mesh.Connect(Field, ("Home base", "HOME", Home));
        Assert.Single(radio.Nodes);
    }

    [Fact]
    public async Task ALongMessageArrivesWholeInPartsAndTheReplyComesBack()
    {
        var mesh = new SimulatedMesh();
        await using var field = await mesh.Connect(Field, ("Home base", "HOME", Home));
        await using var home = await mesh.Connect(Home, ("Field", "FLD", Field));
        using var sender = new MeshMessenger(field);
        using var bridge = new MeshMessenger(home);
        bridge.RequestReceived += (from, id, body) => _ = bridge.ReplyAsync(from, id, MeshMessageKind.Reply, Enumerable.Reverse(body).ToArray());

        var body = Enumerable.Range(0, 1000).Select(i => (byte)(i * 7)).ToArray();
        var progress = new List<(int, int)>();
        var (kind, reply) = await sender.RequestAsync(Home, body, TimeSpan.FromSeconds(10), new SyncProgress(progress));
        Assert.Equal(MeshMessageKind.Reply, kind);
        Assert.Equal(Enumerable.Reverse(body), reply);
        int parts = (1000 + MeshMessenger.PartSize - 1) / MeshMessenger.PartSize;
        Assert.Equal(parts, mesh.Sent.Count(p => p.From == Field));
        Assert.All(mesh.Sent, p => Assert.True(p.Payload.Length <= MeshProto.MaxPayload));
        Assert.Equal((parts, parts), progress[^1]);
    }

    [Fact]
    public async Task ALostPartIsSentAgain()
    {
        var mesh = new SimulatedMesh { LoseFirstPackets = 2 };
        await using var field = await mesh.Connect(Field, ("Home base", "HOME", Home));
        await using var home = await mesh.Connect(Home);
        using var sender = new MeshMessenger(field);
        using var bridge = new MeshMessenger(home);
        var arrived = new TaskCompletionSource<byte[]>();
        bridge.RequestReceived += (_, _, body) => arrived.TrySetResult(body);
        await sender.SendAsync(Home, MeshMessageKind.Request, 7, Encoding.UTF8.GetBytes("hello"), null, default);
        Assert.Equal("hello", Encoding.UTF8.GetString(await arrived.Task.WaitAsync(TimeSpan.FromSeconds(5))));
    }

    [Fact]
    public async Task APartThatNeverGetsThroughGivesUpTheMessage()
    {
        var mesh = new SimulatedMesh { LoseFirstPackets = int.MaxValue };
        await using var field = await mesh.Connect(Field, ("Home base", "HOME", Home));
        using var sender = new MeshMessenger(field);
        var error = await Assert.ThrowsAsync<MeshSendException>(() => sender.SendAsync(Home, MeshMessageKind.Request, 1, new byte[10], null, default));
        Assert.Contains("No acknowledgement", error.Message);
        Assert.Equal(MeshMessenger.Attempts, mesh.Attempts);
    }

    [Fact]
    public async Task APartSentAgainAfterTheMessageWasWholeIsNotTakenForANewOne()
    {
        var mesh = new SimulatedMesh();
        await using var field = await mesh.Connect(Field);
        await using var home = await mesh.Connect(Home);
        using var sender = new MeshMessenger(field);
        using var bridge = new MeshMessenger(home);
        int requests = 0;
        bridge.RequestReceived += (_, _, _) => Interlocked.Increment(ref requests);
        await sender.SendAsync(Home, MeshMessageKind.Request, 9, new byte[5], null, default);
        await sender.SendAsync(Home, MeshMessageKind.Request, 9, new byte[5], null, default);
        await Task.Delay(100);
        Assert.Equal(1, requests);
    }

    [Fact]
    public void NodeIdsReadAsTheRadiosAppsWriteThem()
    {
        Assert.Equal("!00a0b0c0", MeshNode.IdOf(Home));
        Assert.True(MeshNode.TryParse("!00a0b0c0", out uint num));
        Assert.Equal(Home, num);
        Assert.True(MeshNode.TryParse("10531008", out num));
        Assert.Equal(Home, num);
    }

    [Fact]
    public void ARelayedCheckIsReadOnlyWithItsKeyAndItsAnswerOnlyForItsRequest()
    {
        var key = CareerRelay.NewKey();
        var other = CareerRelay.NewKey();
        var request = new CareerSyncRequest("test 1.0.0", "9.9.9", 3, "hash", Array.Empty<CareerAction>());
        var bytes = CareerRelay.Request(key, request);
        Assert.Equal(key.Id, CareerRelay.KeyIdOf(bytes));
        Assert.Equal(3, CareerRelay.Open(key.KeyBytes(), bytes)!.Base);
        Assert.Null(CareerRelay.Open(other.KeyBytes(), bytes));
        var tampered = (byte[])bytes.Clone();
        tampered[12] ^= 1;
        Assert.Null(CareerRelay.Open(key.KeyBytes(), tampered));

        var answer = CareerRelay.Answer(key.KeyBytes(), bytes, new CareerSyncResponse(CareerSyncStatus.Rejected, null, "no"));
        Assert.Equal("no", CareerRelay.ReadAnswer(key, bytes, answer)!.Reason);
        Assert.Null(CareerRelay.ReadAnswer(other, bytes, answer));
        var second = CareerRelay.Request(key, request with { Base = 4 });
        Assert.Null(CareerRelay.ReadAnswer(key, second, answer)); // an answer to another request
    }

    [Fact]
    public void ADaysPlayFitsInAFewPackets()
    {
        // A sync of a dozen actions after the first, as a device sends it from the field.
        var t = new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
        var actions = Enumerable.Range(0, 12).Select(i => (CareerAction)(i % 3 == 0 ? new StartDaily(t.AddMinutes(i), "cash")
            : i % 3 == 1 ? new FinishMatch(t.AddMinutes(i), i % 2 == 0) : new OpenBooster(t.AddMinutes(i), "abc"))).ToList();
        var versions = Enumerable.Range(0, 19).Select(i => new CareerVersion(i * 20, $"0.{30 + i}.0", $"content 0.{20 + i}.0")).ToList();
        var request = new CareerSyncRequest("content 0.40.0", "0.58.1", 300, Convert.ToBase64String(new byte[32]), actions, null, versions);
        var bytes = CareerRelay.Request(CareerRelay.NewKey(), request);
        Assert.True(MeshMessenger.Cut(MeshMessageKind.Request, 1, bytes).Count <= 4, $"{bytes.Length} bytes");
    }

    private sealed class SyncProgress(List<(int, int)> seen) : IProgress<(int Sent, int Parts)>
    {
        public void Report((int Sent, int Parts) value)
        {
            lock (seen) seen.Add(value);
        }
    }

    /// <summary>
    /// Radios on a mesh, as their client interface shows them: each answers the configuration request, carries packets to
    /// the radio they are for, and reports to the sender the destination's acknowledgement.
    /// </summary>
    [Fact]
    public async Task APacketTheRadioRefusesSaysTheRadiosOwnCode()
    {
        var mesh = new SimulatedMesh { RefuseWith = 35 };
        await using var field = await mesh.Connect(Field, ("Home base", "HOME", Home));
        using var sender = new MeshMessenger(field) { BusyWait = TimeSpan.Zero };
        var error = await Assert.ThrowsAsync<MeshSendException>(() => sender.SendAsync(Home, MeshMessageKind.Request, 1, new byte[10], null, default));
        Assert.Contains("didn't take the packet", error.Message);
        Assert.Contains("code 35", error.Message);
        Assert.Contains("12 free places", error.Message);
    }

    private sealed class SimulatedMesh
    {
        public int RefuseWith;
        private readonly Dictionary<uint, SimulatedRadio> _radios = new();
        public readonly List<FromRadio.Packet> Sent = new();
        public int LoseFirstPackets;
        public int Attempts;
        public bool Chatter;

        public async Task<MeshRadio> Connect(uint num, params (string Long, string Short, uint Num)[] heard)
        {
            var radio = new SimulatedRadio(this, num, heard);
            lock (_radios) _radios[num] = radio;
            var client = new MeshRadio(radio.ClientSide) { AckTimeout = TimeSpan.FromMilliseconds(300) };
            await client.ConnectAsync(timeout: TimeSpan.FromSeconds(5));
            return client;
        }

        public void Carry(uint from, uint to, uint id, byte[] payload)
        {
            SimulatedRadio? sender, target;
            bool lost;
            lock (_radios)
            {
                _radios.TryGetValue(from, out sender);
                _radios.TryGetValue(to, out target);
                Attempts++;
                lost = LoseFirstPackets > 0;
                if (lost) LoseFirstPackets--;
                else Sent.Add(new FromRadio.Packet(from, to, id, 0, MeshProto.PrivatePort, payload));
            }
            if (lost || target is null) return; // no acknowledgement: the sender's wait runs out
            target.Deliver(from, to, id, payload);
            sender?.Acknowledge(to, id);
        }
    }

    private sealed class SimulatedRadio
    {
        private readonly SimulatedMesh _mesh;
        private readonly uint _num;
        private readonly (string Long, string Short, uint Num)[] _heard;
        private readonly Channel<byte[]> _toClient = Channel.CreateUnbounded<byte[]>();
        public readonly Stream ClientSide;

        public SimulatedRadio(SimulatedMesh mesh, uint num, (string, string, uint)[] heard)
        {
            _mesh = mesh;
            _num = num;
            _heard = heard;
            ClientSide = new Link(this);
        }

        private void Send(ProtoWriter fromRadio)
        {
            var message = fromRadio.ToArray();
            var frame = new byte[4 + message.Length];
            frame[0] = 0x94;
            frame[1] = 0xC3;
            frame[2] = (byte)(message.Length >> 8);
            frame[3] = (byte)message.Length;
            message.CopyTo(frame, 4);
            if (_mesh.Chatter) _toClient.Writer.TryWrite(Encoding.ASCII.GetBytes("INFO | radio log line \x94 stray\r\n"));
            _toClient.Writer.TryWrite(frame);
        }

        /// <summary>A frame from the client: a configuration request, or a packet to carry.</summary>
        private void Receive(byte[] message)
        {
            var reader = new ProtoReaderBox(message);
            if (reader.Field(3) is ulong nonce)
            {
                var my = new ProtoWriter();
                my.Varint(1, _num);
                var info = new ProtoWriter();
                info.Message(3, my);
                Send(info);
                foreach (var (name, shortName, num) in _heard.Append(("Self", "ME", _num)))
                {
                    var user = new ProtoWriter();
                    user.Bytes(1, Encoding.UTF8.GetBytes(MeshNode.IdOf(num)));
                    user.Bytes(2, Encoding.UTF8.GetBytes(name));
                    user.Bytes(3, Encoding.UTF8.GetBytes(shortName));
                    var node = new ProtoWriter();
                    node.Varint(1, num);
                    node.Message(2, user);
                    var from = new ProtoWriter();
                    from.Message(4, node);
                    Send(from);
                }
                var done = new ProtoWriter();
                done.Varint(7, nonce);
                Send(done);
            }
            else if (reader.Packet() is { } packet)
            {
                if (_mesh.RefuseWith != 0)
                {
                    var queue = new ProtoWriter();
                    queue.Varint(1, (ulong)_mesh.RefuseWith);
                    queue.Varint(2, 12);
                    queue.Varint(4, packet.Id);
                    var refused = new ProtoWriter();
                    refused.Message(11, queue);
                    Send(refused);
                    return;
                }
                _ = Task.Run(() => _mesh.Carry(_num, packet.To, packet.Id, packet.Payload));
            }
        }

        public void Deliver(uint from, uint to, uint id, byte[] payload)
        {
            var data = new ProtoWriter();
            data.Varint(1, MeshProto.PrivatePort);
            data.Bytes(2, payload);
            var packet = new ProtoWriter();
            packet.Fixed32(1, from);
            packet.Fixed32(2, to);
            packet.Message(4, data);
            packet.Fixed32(6, id);
            var fromRadio = new ProtoWriter();
            fromRadio.Message(2, packet);
            Send(fromRadio);
        }

        public void Acknowledge(uint from, uint requestId)
        {
            var routing = new ProtoWriter();
            routing.Varint(3, 0);
            var data = new ProtoWriter();
            data.Varint(1, MeshProto.RoutingPort);
            data.Bytes(2, routing.ToArray());
            data.Fixed32(6, requestId);
            var packet = new ProtoWriter();
            packet.Fixed32(1, from);
            packet.Fixed32(2, _num);
            packet.Message(4, data);
            var fromRadio = new ProtoWriter();
            fromRadio.Message(2, packet);
            Send(fromRadio);
        }

        /// <summary>The client's end of the link: writes are framed messages to the radio, reads its frames.</summary>
        private sealed class Link(SimulatedRadio radio) : Stream
        {
            private readonly List<byte> _written = new();
            private byte[] _pending = Array.Empty<byte>();
            private int _at;

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
            {
                if (_at >= _pending.Length)
                {
                    try { _pending = await radio._toClient.Reader.ReadAsync(cancel); }
                    catch (ChannelClosedException) { return 0; }
                    _at = 0;
                }
                int take = Math.Min(buffer.Length, _pending.Length - _at);
                _pending.AsMemory(_at, take).CopyTo(buffer);
                _at += take;
                return take;
            }

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancel = default)
            {
                lock (_written)
                {
                    _written.AddRange(buffer.ToArray());
                    // Frames only; the wake-up run of start bytes before the first one is dropped.
                    while (true)
                    {
                        int start = _written.FindIndex(b => b == 0x94);
                        if (start < 0) { _written.Clear(); break; }
                        if (start > 0) _written.RemoveRange(0, start);
                        if (_written.Count < 4) break;
                        int length = _written[2] << 8 | _written[3];
                        if (_written.Count < 4 + length) break;
                        var message = _written.GetRange(4, length).ToArray();
                        _written.RemoveRange(0, 4 + length);
                        radio.Receive(message);
                    }
                }
                return ValueTask.CompletedTask;
            }

            public override Task FlushAsync(CancellationToken cancel) => Task.CompletedTask;
            protected override void Dispose(bool disposing)
            {
                radio._toClient.Writer.TryComplete();
                base.Dispose(disposing);
            }

            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().Result;
            public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer.AsMemory(offset, count)).AsTask().Wait();
            public override bool CanRead => true;
            public override bool CanWrite => true;
            public override bool CanSeek => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
        }
    }

    /// <summary>Reads the ToRadio fields the simulated radio acts on.</summary>
    private sealed class ProtoReaderBox(byte[] message)
    {
        public ulong? Field(int number)
        {
            var reader = new ProtoReader(message);
            while (reader.Next(out int field, out int wire))
            {
                if (field == number && wire == 0) return reader.Varint();
                reader.Skip(wire);
            }
            return null;
        }

        public (uint To, uint Id, byte[] Payload)? Packet()
        {
            var reader = new ProtoReader(message);
            while (reader.Next(out int field, out int wire))
            {
                if (field != 1 || wire != 2)
                {
                    reader.Skip(wire);
                    continue;
                }
                uint to = 0, id = 0;
                byte[] payload = Array.Empty<byte>();
                var packet = new ProtoReader(reader.Bytes());
                while (packet.Next(out int f, out int w))
                {
                    switch (f, w)
                    {
                        case (2, 5): to = packet.Fixed32(); break;
                        case (6, 5): id = packet.Fixed32(); break;
                        case (4, 2):
                            var data = new ProtoReader(packet.Bytes());
                            while (data.Next(out int df, out int dw))
                            {
                                if (df == 2 && dw == 2) payload = data.Bytes().ToArray();
                                else data.Skip(dw);
                            }
                            break;
                        default: packet.Skip(w); break;
                    }
                }
                return (to, id, payload);
            }
            return null;
        }
    }
}
