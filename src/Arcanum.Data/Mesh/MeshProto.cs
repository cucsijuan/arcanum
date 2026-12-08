// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;

namespace Arcanum.Data.Mesh;

/// <summary>
/// The few protocol buffer messages a mesh radio's client interface uses (its serial or TCP stream API), written and
/// read by hand: field numbers and types as the radio firmware's published schema gives them.
/// </summary>
public static class MeshProto
{
    /// <summary>
    /// Most bytes an application payload may carry in one packet to one node. The radio fits the encoded Data in one
    /// transmission of 255 bytes: 16 of header and, for a direct message encrypted with the node's public key, 12 more,
    /// leave 227. The Data takes 3 bytes for the private port, 3 for the payload's field and length, and 2 for the
    /// bitfield the radio adds to what a client sends: 219 for the payload (233, the field's own limit, is refused as too
    /// large).
    /// </summary>
    public const int MaxPayload = 219;

    /// <summary>Port numbers: the routing replies (acknowledgements), and the one private applications use.</summary>
    public const int RoutingPort = 5, PrivatePort = 256;

    /// <summary>The address that reaches every node.</summary>
    public const uint Broadcast = 0xFFFFFFFF;

    /// <summary>ToRadio.packet with a MeshPacket that asks for an acknowledgement (want_ack) from <paramref name="to"/>.</summary>
    public static byte[] ToRadioPacket(uint to, uint id, int port, ReadOnlySpan<byte> payload, uint hopLimit, uint channel = 0)
    {
        var data = new ProtoWriter();
        data.Varint(1, (ulong)port);
        data.Bytes(2, payload);
        var packet = new ProtoWriter();
        packet.Fixed32(2, to);
        if (channel != 0) packet.Varint(3, channel);
        packet.Message(4, data);
        packet.Fixed32(6, id);
        packet.Varint(9, hopLimit);
        packet.Varint(10, 1);
        var toRadio = new ProtoWriter();
        toRadio.Message(1, packet);
        return toRadio.ToArray();
    }

    /// <summary>ToRadio.want_config_id: the radio answers with its node and the nodes it knows, then config_complete_id.</summary>
    public static byte[] ToRadioWantConfig(uint nonce)
    {
        var toRadio = new ProtoWriter();
        toRadio.Varint(3, nonce);
        return toRadio.ToArray();
    }

    /// <summary>ToRadio.heartbeat: keeps a serial connection open.</summary>
    public static byte[] ToRadioHeartbeat(uint nonce)
    {
        var beat = new ProtoWriter();
        beat.Varint(1, nonce);
        var toRadio = new ProtoWriter();
        toRadio.Message(7, beat);
        return toRadio.ToArray();
    }

    /// <summary>ToRadio.disconnect: the client is going.</summary>
    public static byte[] ToRadioDisconnect()
    {
        var toRadio = new ProtoWriter();
        toRadio.Varint(4, 1);
        return toRadio.ToArray();
    }

    /// <summary>Reads a FromRadio message: only the parts a client of this game uses; anything else gives <see cref="FromRadio.Other"/>.</summary>
    public static FromRadio ReadFromRadio(ReadOnlySpan<byte> bytes)
    {
        FromRadio result = new FromRadio.Other();
        var reader = new ProtoReader(bytes);
        while (reader.Next(out int field, out int wire))
        {
            switch (field, wire)
            {
                case (2, 2): result = ReadPacket(reader.Bytes()); break;
                case (3, 2): result = ReadMyInfo(reader.Bytes()); break;
                case (4, 2): result = ReadNodeInfo(reader.Bytes()); break;
                case (7, 0): result = new FromRadio.ConfigComplete((uint)reader.Varint()); break;
                case (8, 0): reader.Varint(); result = new FromRadio.Rebooted(); break;
                case (11, 2): result = ReadQueueStatus(reader.Bytes()); break;
                default: reader.Skip(wire); break;
            }
        }
        return result;
    }

    private static FromRadio ReadPacket(ReadOnlySpan<byte> bytes)
    {
        uint from = 0, to = 0, id = 0, channel = 0;
        int port = 0;
        byte[]? payload = null;
        uint requestId = 0;
        bool decoded = false;
        var reader = new ProtoReader(bytes);
        while (reader.Next(out int field, out int wire))
        {
            switch (field, wire)
            {
                case (1, 5): from = reader.Fixed32(); break;
                case (2, 5): to = reader.Fixed32(); break;
                case (3, 0): channel = (uint)reader.Varint(); break;
                case (6, 5): id = reader.Fixed32(); break;
                case (4, 2):
                    decoded = true;
                    var data = new ProtoReader(reader.Bytes());
                    while (data.Next(out int f, out int w))
                    {
                        switch (f, w)
                        {
                            case (1, 0): port = (int)data.Varint(); break;
                            case (2, 2): payload = data.Bytes().ToArray(); break;
                            case (6, 5): requestId = data.Fixed32(); break;
                            default: data.Skip(w); break;
                        }
                    }
                    break;
                default: reader.Skip(wire); break;
            }
        }
        if (!decoded) return new FromRadio.Other(); // a packet the radio couldn't decrypt
        payload ??= Array.Empty<byte>();
        if (port == RoutingPort)
        {
            // Routing.error_reason (field 3): 0 is NONE, delivered.
            int error = 0;
            var routing = new ProtoReader(payload);
            while (routing.Next(out int f, out int w))
            {
                if (f == 3 && w == 0) error = (int)routing.Varint();
                else routing.Skip(w);
            }
            return new FromRadio.Routing(from, requestId, error);
        }
        return new FromRadio.Packet(from, to, id, channel, port, payload);
    }

    private static FromRadio ReadMyInfo(ReadOnlySpan<byte> bytes)
    {
        uint num = 0;
        var reader = new ProtoReader(bytes);
        while (reader.Next(out int field, out int wire))
        {
            if (field == 1 && wire == 0) num = (uint)reader.Varint();
            else reader.Skip(wire);
        }
        return new FromRadio.MyInfo(num);
    }

    private static FromRadio ReadNodeInfo(ReadOnlySpan<byte> bytes)
    {
        uint num = 0, lastHeard = 0;
        string id = "", longName = "", shortName = "";
        var reader = new ProtoReader(bytes);
        while (reader.Next(out int field, out int wire))
        {
            switch (field, wire)
            {
                case (1, 0): num = (uint)reader.Varint(); break;
                case (5, 5): lastHeard = reader.Fixed32(); break;
                case (2, 2):
                    var user = new ProtoReader(reader.Bytes());
                    while (user.Next(out int f, out int w))
                    {
                        switch (f, w)
                        {
                            case (1, 2): id = Encoding.UTF8.GetString(user.Bytes()); break;
                            case (2, 2): longName = Encoding.UTF8.GetString(user.Bytes()); break;
                            case (3, 2): shortName = Encoding.UTF8.GetString(user.Bytes()); break;
                            default: user.Skip(w); break;
                        }
                    }
                    break;
                default: reader.Skip(wire); break;
            }
        }
        return new FromRadio.Node(new MeshNode(num, id, longName, shortName,
            lastHeard == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(lastHeard).UtcDateTime));
    }

    private static FromRadio ReadQueueStatus(ReadOnlySpan<byte> bytes)
    {
        int result = 0;
        uint free = 0, packetId = 0;
        var reader = new ProtoReader(bytes);
        while (reader.Next(out int field, out int wire))
        {
            switch (field, wire)
            {
                case (1, 0): result = (int)reader.Varint(); break;
                case (2, 0): free = (uint)reader.Varint(); break;
                case (4, 0): packetId = (uint)reader.Varint(); break;
                default: reader.Skip(wire); break;
            }
        }
        return new FromRadio.QueueStatus(result, free, packetId);
    }
}

/// <summary>A node of the mesh as the radio knows it.</summary>
/// <param name="Num">Its node number (its address).</param>
/// <param name="Id">Its user id, "!" and the number in hex.</param>
public sealed record MeshNode(uint Num, string Id, string LongName, string ShortName, DateTime? LastHeard)
{
    /// <summary>How the player sees it: its name and short name, or its id when it has none.</summary>
    public string Label => LongName.Length > 0 ? (ShortName.Length > 0 ? $"{LongName} ({ShortName})" : LongName) : IdOf(Num);

    /// <summary>A node number as the radio's apps write it ("!" and eight hex digits).</summary>
    public static string IdOf(uint num) => $"!{num:x8}";

    /// <summary>Reads "!1a2b3c4d", "1a2b3c4d" or a decimal number.</summary>
    public static bool TryParse(string text, out uint num)
    {
        text = text.Trim();
        if (text.StartsWith('!')) return uint.TryParse(text[1..], System.Globalization.NumberStyles.HexNumber, null, out num);
        return uint.TryParse(text, out num) || uint.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out num);
    }
}

/// <summary>What a radio sends its client (the FromRadio parts this game reads).</summary>
public abstract record FromRadio
{
    /// <summary>An application packet that reached this node.</summary>
    public sealed record Packet(uint From, uint To, uint Id, uint Channel, int Port, byte[] Payload) : FromRadio;
    /// <summary>The fate of a packet this node sent (<paramref name="RequestId"/>): <paramref name="Error"/> 0 is delivered.</summary>
    public sealed record Routing(uint From, uint RequestId, int Error) : FromRadio;
    public sealed record MyInfo(uint NodeNum) : FromRadio;
    public sealed record Node(MeshNode Info) : FromRadio;
    public sealed record ConfigComplete(uint Nonce) : FromRadio;
    public sealed record Rebooted : FromRadio;
    /// <summary>The radio's send queue: <paramref name="Result"/> other than 0 means the packet wasn't queued.</summary>
    public sealed record QueueStatus(int Result, uint Free, uint PacketId) : FromRadio;
    public sealed record Other : FromRadio;
}

/// <summary>Writes protocol buffer fields.</summary>
internal sealed class ProtoWriter
{
    private readonly MemoryStream _out = new();

    public void Varint(int field, ulong value)
    {
        Raw((ulong)field << 3);
        Raw(value);
    }

    public void Fixed32(int field, uint value)
    {
        Raw((ulong)field << 3 | 5);
        Span<byte> b = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(b, value);
        _out.Write(b);
    }

    public void Bytes(int field, ReadOnlySpan<byte> value)
    {
        Raw((ulong)field << 3 | 2);
        Raw((ulong)value.Length);
        _out.Write(value);
    }

    public void Message(int field, ProtoWriter message) => Bytes(field, message._out.GetBuffer().AsSpan(0, (int)message._out.Length));

    public byte[] ToArray() => _out.ToArray();

    private void Raw(ulong value)
    {
        while (value >= 0x80)
        {
            _out.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        _out.WriteByte((byte)value);
    }
}

/// <summary>Reads protocol buffer fields; a malformed message throws <see cref="InvalidDataException"/>.</summary>
internal ref struct ProtoReader
{
    private readonly ReadOnlySpan<byte> _bytes;
    private int _at;

    public ProtoReader(ReadOnlySpan<byte> bytes)
    {
        _bytes = bytes;
        _at = 0;
    }

    public bool Next(out int field, out int wire)
    {
        if (_at >= _bytes.Length)
        {
            field = wire = 0;
            return false;
        }
        ulong key = Varint();
        field = (int)(key >> 3);
        wire = (int)(key & 7);
        return true;
    }

    public ulong Varint()
    {
        ulong value = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            if (_at >= _bytes.Length) throw new InvalidDataException("A message ends inside a number.");
            byte b = _bytes[_at++];
            value |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return value;
        }
        throw new InvalidDataException("A number is too long.");
    }

    public uint Fixed32()
    {
        if (_at + 4 > _bytes.Length) throw new InvalidDataException("A message ends inside a number.");
        uint value = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(_bytes.Slice(_at, 4));
        _at += 4;
        return value;
    }

    public ReadOnlySpan<byte> Bytes()
    {
        ulong length = Varint();
        if (length > (ulong)(_bytes.Length - _at)) throw new InvalidDataException("A message ends inside a field.");
        var value = _bytes.Slice(_at, (int)length);
        _at += (int)length;
        return value;
    }

    public void Skip(int wire)
    {
        switch (wire)
        {
            case 0: Varint(); break;
            case 1: Advance(8); break;
            case 2: Bytes(); break;
            case 5: Advance(4); break;
            default: throw new InvalidDataException($"Unknown field kind {wire}.");
        }
    }

    private void Advance(int count)
    {
        if (_at + count > _bytes.Length) throw new InvalidDataException("A message ends inside a field.");
        _at += count;
    }
}
