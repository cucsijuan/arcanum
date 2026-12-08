// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Arcanum.Data.Career;

/// <summary>
/// A career check sent without the internet, through a relay that passes it on to the career service (a mesh radio and
/// a node at home, say). The device can't sign in there, so it signs the request with a relay key the service gave it
/// while it was online (<c>POST /career/relay-key</c>); the relay only carries bytes and holds no secret. The service
/// signs its answer with the same key, so the device knows it came from the service.
/// <para>
/// A request: <see cref="Version"/>, <see cref="SyncOp"/>, the key id (<see cref="KeyIdSize"/> bytes), the
/// <see cref="CareerSyncRequest"/> as deflated JSON, then <see cref="MacSize"/> bytes of HMAC-SHA256 (key) of all
/// before. An answer: the <see cref="CareerSyncResponse"/> as deflated JSON, then the HMAC of the request's MAC and that.
/// Sending a request again does nothing more: a sync builds on the seal it names (<see cref="CareerSyncRequest.Base"/>).
/// </para>
/// </summary>
public static class CareerRelay
{
    public const byte Version = 1, SyncOp = 1;
    public const int KeyIdSize = 8, KeySize = 32, MacSize = 16;
    private const int HeaderSize = 2 + KeyIdSize;

    /// <summary>The most a request may unpack to: a long time away from the internet is still far below it.</summary>
    public const int MaxJson = 4 << 20;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>A new key, as the service gives it.</summary>
    public static RelayKey NewKey() => new(Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeyIdSize)), Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeySize)));

    public static byte[] Request(RelayKey key, CareerSyncRequest request)
    {
        var keyId = key.IdBytes();
        using var body = new MemoryStream();
        body.WriteByte(Version);
        body.WriteByte(SyncOp);
        body.Write(keyId);
        using (var deflate = new DeflateStream(body, CompressionLevel.SmallestSize, leaveOpen: true))
            JsonSerializer.Serialize(deflate, request, Web);
        body.Write(Mac(key.KeyBytes(), body.GetBuffer().AsSpan(0, (int)body.Length)));
        return body.ToArray();
    }

    /// <summary>The key id a request names, or null when it isn't one.</summary>
    public static string? KeyIdOf(ReadOnlySpan<byte> request) =>
        request.Length < HeaderSize + MacSize || request[0] != Version || request[1] != SyncOp ? null : Convert.ToBase64String(request.Slice(2, KeyIdSize));

    /// <summary>The request, when <paramref name="key"/> signed it; null otherwise.</summary>
    public static CareerSyncRequest? Open(byte[] key, byte[] request)
    {
        if (KeyIdOf(request) is null) return null;
        var signed = request.AsSpan(0, request.Length - MacSize);
        if (!CryptographicOperations.FixedTimeEquals(Mac(key, signed), request.AsSpan(request.Length - MacSize))) return null;
        using var deflate = new DeflateStream(new MemoryStream(request, HeaderSize, signed.Length - HeaderSize), CompressionMode.Decompress);
        using var limited = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = deflate.Read(buffer)) > 0)
        {
            if (limited.Length + read > MaxJson) throw new InvalidDataException("The request is too large.");
            limited.Write(buffer, 0, read);
        }
        return JsonSerializer.Deserialize<CareerSyncRequest>(limited.ToArray(), Web);
    }

    /// <summary>The service's answer to <paramref name="request"/>, signed.</summary>
    public static byte[] Answer(byte[] key, byte[] request, CareerSyncResponse response)
    {
        using var body = new MemoryStream();
        using (var deflate = new DeflateStream(body, CompressionLevel.SmallestSize, leaveOpen: true))
            JsonSerializer.Serialize(deflate, response, Web);
        body.Write(AnswerMac(key, request, body.GetBuffer().AsSpan(0, (int)body.Length)));
        return body.ToArray();
    }

    /// <summary>The service's answer, when it signed it for this <paramref name="request"/>; null otherwise.</summary>
    public static CareerSyncResponse? ReadAnswer(RelayKey key, byte[] request, byte[] answer)
    {
        if (answer.Length <= MacSize) return null;
        var signed = answer.AsSpan(0, answer.Length - MacSize);
        if (!CryptographicOperations.FixedTimeEquals(AnswerMac(key.KeyBytes(), request, signed), answer.AsSpan(answer.Length - MacSize))) return null;
        using var deflate = new DeflateStream(new MemoryStream(answer, 0, signed.Length), CompressionMode.Decompress);
        return JsonSerializer.Deserialize<CareerSyncResponse>(deflate, Web);
    }

    private static byte[] AnswerMac(byte[] key, byte[] request, ReadOnlySpan<byte> answer)
    {
        var message = new byte[MacSize + answer.Length];
        request.AsSpan(request.Length - MacSize).CopyTo(message);
        answer.CopyTo(message.AsSpan(MacSize));
        return Mac(key, message);
    }

    private static byte[] Mac(byte[] key, ReadOnlySpan<byte> message) => HMACSHA256.HashData(key, message)[..MacSize];
}

/// <summary>A relay key: its id and secret, both base64.</summary>
public sealed record RelayKey(string Id, string Key)
{
    public byte[] IdBytes() => Convert.FromBase64String(Id) is { Length: CareerRelay.KeyIdSize } id ? id : throw new InvalidDataException("A relay key id is 8 bytes.");
    public byte[] KeyBytes() => Convert.FromBase64String(Key) is { Length: CareerRelay.KeySize } key ? key : throw new InvalidDataException("A relay key is 32 bytes.");
}
