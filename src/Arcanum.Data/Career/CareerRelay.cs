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
/// A request: <see cref="Version"/>, what it asks (<see cref="SyncOp"/>: a <see cref="CareerSyncRequest"/>;
/// <see cref="PullOp"/>: a <see cref="CareerPullRequest"/>), the key id (<see cref="KeyIdSize"/> bytes), the request as
/// deflated JSON, then <see cref="MacSize"/> bytes of HMAC-SHA256 (key) of all before. An answer: the response
/// (<see cref="CareerSyncResponse"/> or <see cref="CareerPullResponse"/>) as deflated JSON, then the HMAC of the request's
/// MAC and that. Sending a request again does nothing more: a sync builds on the seal it names
/// (<see cref="CareerSyncRequest.Base"/>), and a pull only reads.
/// </para>
/// </summary>
public static class CareerRelay
{
    public const byte Version = 1, SyncOp = 1, PullOp = 2;
    public const int KeyIdSize = 8, KeySize = 32, MacSize = 16;
    private const int HeaderSize = 2 + KeyIdSize;

    /// <summary>The most a request may unpack to: a long time away from the internet is still far below it.</summary>
    public const int MaxJson = 4 << 20;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>A new key, as the service gives it.</summary>
    public static RelayKey NewKey() => new(Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeyIdSize)), Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeySize)));

    public static byte[] Request(RelayKey key, CareerSyncRequest request) => Request(key, SyncOp, request);

    public static byte[] Request(RelayKey key, CareerPullRequest request) => Request(key, PullOp, request);

    private static byte[] Request<T>(RelayKey key, byte op, T request)
    {
        var keyId = key.IdBytes();
        using var body = new MemoryStream();
        body.WriteByte(Version);
        body.WriteByte(op);
        body.Write(keyId);
        using (var deflate = new DeflateStream(body, CompressionLevel.SmallestSize, leaveOpen: true))
            JsonSerializer.Serialize(deflate, request, Web);
        body.Write(Mac(key.KeyBytes(), body.GetBuffer().AsSpan(0, (int)body.Length)));
        return body.ToArray();
    }

    /// <summary>The key id a request names, or null when it isn't one.</summary>
    public static string? KeyIdOf(ReadOnlySpan<byte> request) =>
        request.Length < HeaderSize + MacSize || request[0] != Version || request[1] is not (SyncOp or PullOp) ? null : Convert.ToBase64String(request.Slice(2, KeyIdSize));

    /// <summary>What a request asks (<see cref="SyncOp"/> or <see cref="PullOp"/>); read it once <see cref="KeyIdOf"/> took it.</summary>
    public static byte OpOf(ReadOnlySpan<byte> request) => request[1];

    /// <summary>The sync, when <paramref name="key"/> signed it; null otherwise.</summary>
    public static CareerSyncRequest? Open(byte[] key, byte[] request) => OpOf(request) == SyncOp ? Open<CareerSyncRequest>(key, request) : null;

    /// <summary>The pull, when <paramref name="key"/> signed it; null otherwise.</summary>
    public static CareerPullRequest? OpenPull(byte[] key, byte[] request) => OpOf(request) == PullOp ? Open<CareerPullRequest>(key, request) : null;

    private static T? Open<T>(byte[] key, byte[] request) where T : class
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
        return JsonSerializer.Deserialize<T>(limited.ToArray(), Web);
    }

    /// <summary>The service's answer to <paramref name="request"/>, signed.</summary>
    public static byte[] Answer(byte[] key, byte[] request, CareerSyncResponse response) => Answer<CareerSyncResponse>(key, request, response);

    public static byte[] Answer(byte[] key, byte[] request, CareerPullResponse response) => Answer<CareerPullResponse>(key, request, response);

    private static byte[] Answer<T>(byte[] key, byte[] request, T response)
    {
        using var body = new MemoryStream();
        using (var deflate = new DeflateStream(body, CompressionLevel.SmallestSize, leaveOpen: true))
            JsonSerializer.Serialize(deflate, response, Web);
        body.Write(AnswerMac(key, request, body.GetBuffer().AsSpan(0, (int)body.Length)));
        return body.ToArray();
    }

    /// <summary>The service's answer, when it signed it for this <paramref name="request"/>; null otherwise.</summary>
    public static CareerSyncResponse? ReadAnswer(RelayKey key, byte[] request, byte[] answer) => ReadAnswer<CareerSyncResponse>(key, request, answer);

    public static CareerPullResponse? ReadPullAnswer(RelayKey key, byte[] request, byte[] answer) => ReadAnswer<CareerPullResponse>(key, request, answer);

    private static T? ReadAnswer<T>(RelayKey key, byte[] request, byte[] answer) where T : class
    {
        if (answer.Length <= MacSize) return null;
        var signed = answer.AsSpan(0, answer.Length - MacSize);
        if (!CryptographicOperations.FixedTimeEquals(AnswerMac(key.KeyBytes(), request, signed), answer.AsSpan(answer.Length - MacSize))) return null;
        using var deflate = new DeflateStream(new MemoryStream(answer, 0, signed.Length), CompressionMode.Decompress);
        return JsonSerializer.Deserialize<T>(deflate, Web);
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
