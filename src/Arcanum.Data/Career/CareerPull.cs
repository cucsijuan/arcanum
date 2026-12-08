// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Arcanum.Data.Career;

/// <summary>
/// Brings a device without the internet the latest of its career through a relay (<see cref="CareerRelay"/>): the career
/// service keeps the cloud's copy, so it answers with what the device's career lacks, the actions played elsewhere since
/// the two went the same way. The device says where its journal is (<see cref="CareerPullRequest"/>), the service finds
/// the latest point both share and answers with the actions after it (<see cref="CareerPullResponse"/>); the device plays
/// them with the career rules and takes the result only when it comes to the cloud's state, otherwise it asks again for
/// the state itself. A relay carries little, so nothing the device already has is sent.
/// </summary>
public static class CareerPull
{
    /// <summary>Hex digits of a hash kept in a mark or a file's hash (8 bytes: enough to tell journals and files apart).</summary>
    public const int HashDigits = 16;

    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>
    /// Points of the journal to find the latest one the cloud's shares: its end, then 1, 2, 4… actions before it, and
    /// its start. The service answers from the latest mark both have, so at most half the actions after it come again.
    /// </summary>
    public static List<CareerMark> Marks(IReadOnlyList<CareerAction> journal)
    {
        var counts = new SortedSet<int> { 0, journal.Count };
        for (int back = 1; back < journal.Count; back *= 2) counts.Add(journal.Count - back);
        var marks = new List<CareerMark>();
        var hash = CareerSeals.Hash(journal, 0);
        for (int count = 0; count <= journal.Count; count++)
        {
            if (counts.Contains(count)) marks.Add(new CareerMark(count, hash[..HashDigits]));
            if (count < journal.Count) hash = CareerSeals.Extend(hash, journal[count]);
        }
        marks.Reverse();
        return marks;
    }

    /// <summary>A file's hash, to tell whether the other side has the same one.</summary>
    public static string FileHash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant()[..HashDigits];

    /// <summary>
    /// The state's hash, with every object's members in name order: a state read back from a save and the same state
    /// reached by playing the actions write their maps in different orders.
    /// </summary>
    public static string StateHash(CareerState state)
    {
        var node = JsonSerializer.SerializeToNode(state, Options);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(node)))).ToLowerInvariant();
    }

    private static string Canonical(JsonNode? node) => node switch
    {
        JsonObject o => "{" + string.Join(",", o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p.Key) + ":" + Canonical(p.Value))) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(Canonical)) + "]",
        null => "null",
        _ => node.ToJsonString(),
    };

    /// <summary>
    /// The service's answer to <paramref name="request"/> from the cloud's copy of the career (<paramref name="cloud"/>,
    /// null when there is none), read with <paramref name="key"/>.
    /// </summary>
    public static CareerPullResponse Answer(CareerBundle? cloud, CareerPullRequest request, byte[] key)
    {
        if (cloud is null) return new(CareerPullStatus.NoCareer);
        if (cloud.Save is null) return new(CareerPullStatus.Ended, SavedUtc: cloud.SavedUtc);
        if (CareerCloud.Read(cloud, key) is not { } save) return new(CareerPullStatus.NoCareer, Reason: "The cloud's career can't be read.");

        // The latest mark the cloud's journal shares.
        var hashes = new Dictionary<int, string>();
        var wanted = request.Marks.Where(m => m.Count >= 0 && m.Count <= save.Journal.Count).Select(m => m.Count).ToHashSet();
        var hash = CareerSeals.Hash(save.Journal, 0);
        for (int count = 0; count <= save.Journal.Count; count++)
        {
            if (wanted.Contains(count)) hashes[count] = hash[..HashDigits];
            if (count < save.Journal.Count) hash = CareerSeals.Extend(hash, save.Journal[count]);
        }
        int from = request.Marks.Where(m => hashes.TryGetValue(m.Count, out var h) && h == m.Hash).Select(m => m.Count).DefaultIfEmpty(-1).Max();
        if (from < 0) return new(CareerPullStatus.Apart, Reason: "This device's career and the cloud's aren't the same career.");

        var files = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        foreach (var (path, data) in cloud.Files)
            if (path != CareerBundle.SaveName && (!request.Files.TryGetValue(path, out var theirs) || theirs != FileHash(data))) files[path] = data;
        foreach (var path in request.Files.Keys)
            if (path != CareerBundle.SaveName && !cloud.Files.ContainsKey(path)) files[path] = null;

        bool deviceAhead = from == save.Journal.Count;
        if (deviceAhead && request.Count == from && files.Count == 0) return new(CareerPullStatus.Same, From: from);
        if (deviceAhead && request.Count > from) return new(CareerPullStatus.Ahead, From: from);

        var status = request.Count == from ? CareerPullStatus.Behind : CareerPullStatus.Apart;
        // The device keeps the states it has at version changes up to where both meet; after that it needs the cloud's
        // where the service hasn't checked the career yet (they are big, and the service no longer needs the others).
        int sealedTo = save.Seal?.Count ?? 0;
        var versions = save.Versions.Select(v => v.From > from && v.From > sealedTo ? v : v with { Before = null }).ToList();
        return new(status, from, save.Journal.Skip(from).ToList(), versions, save.Seal, save.Content, save.Version, StateHash(save.State),
            request.WithState ? save.State : null, files, cloud.SavedUtc, save.Journal.Count, Hash: CareerSeals.Hash(save.Journal, save.Journal.Count));
    }

    /// <summary>
    /// The answer's status for this device's <paramref name="journal"/>: the service finds where both meet only at the
    /// device's marks, so a device that went on from the cloud's career between two marks looks apart to it; the cloud's
    /// journal hash tells.
    /// </summary>
    public static CareerPullStatus StatusFor(IReadOnlyList<CareerAction> journal, CareerPullResponse response) =>
        response.Status == CareerPullStatus.Apart && response.Hash is { } hash && journal.Count > response.Count
        && CareerSeals.Hash(journal, response.Count) == hash ? CareerPullStatus.Ahead : response.Status;

    /// <summary>
    /// The device's career with the cloud's actions after <see cref="CareerPullResponse.From"/>: played with the career
    /// rules from <paramref name="local"/>'s state (which must be at that point), or the cloud's state when the answer
    /// carries it. Null when playing them doesn't come to the cloud's state: then ask again for the state.
    /// </summary>
    public static CareerSave? Merge(CareerSave local, CareerPullResponse response, CareerWorld world, IReadOnlyDictionary<string, string>? sealKeys = null)
    {
        if (response.Actions is not { } actions || response.Versions is not { } versions || response.StateHash is not { } stateHash)
            throw new InvalidDataException("The answer has no career.");
        if (response.From > local.Journal.Count) throw new InvalidDataException("The answer starts after this device's career.");
        var journal = local.Journal.Take(response.From).Concat(actions).ToList();

        CareerState state;
        if (response.State is { } given) state = given;
        else
        {
            if (response.From != local.Journal.Count) return null; // the state here is past where they meet
            state = CareerChecker.Copy(local.State);
            for (int i = 0; i < actions.Count; i++)
            {
                try { CareerRules.Apply(state, actions[i], world); }
                catch (Exception e) when (e is CareerRuleException or KeyNotFoundException or InvalidOperationException or ArgumentException or FormatException)
                {
                    // Played with another version whose rules gave something else: the game kept the state at the next
                    // change of version, so it goes on from there, as the service does.
                    int index = response.From + i;
                    if (versions.FirstOrDefault(v => v.From > index && v.Before is not null) is not { } next || next.From > journal.Count) return null;
                    state = CareerChecker.Copy(next.Before!);
                    i = next.From - response.From - 1;
                }
            }
        }
        if (StateHash(state) != stateHash) return null;

        // The states at version changes: the cloud's where it sent them, this device's own up to where both meet.
        var mine = local.Versions.Where(v => v.Before is not null).GroupBy(v => v.From).ToDictionary(g => g.Key, g => g.First().Before);
        var merged = versions.Select(v => v.Before is null && v.From <= response.From && mine.TryGetValue(v.From, out var before) ? v with { Before = before } : v).ToList();
        // The seal that vouches for more of the journal.
        var seal = new[] { response.Seal, local.Seal }.Where(s => s is not null && CareerSeals.Covers(s, journal, sealKeys)).MaxBy(s => s!.Count);
        return new CareerSave
        {
            Version = response.SaveVersion ?? local.Version,
            Content = response.Content ?? local.Content,
            Journal = journal,
            State = state,
            Seal = seal,
            Versions = merged,
        };
    }
}

/// <summary>A point of a journal: its first <paramref name="Count"/> actions and the start of their hash (<see cref="CareerSeals.Hash"/>).</summary>
public sealed record CareerMark(int Count, string Hash);

/// <summary>
/// What a device asks for: its journal's length and marks (<see cref="CareerPull.Marks"/>), its career folder's other
/// files by their hash (<see cref="CareerPull.FileHash"/>), and whether to send the state itself.
/// </summary>
public sealed record CareerPullRequest(int Count, IReadOnlyList<CareerMark> Marks, IReadOnlyDictionary<string, string> Files, bool WithState = false);

public enum CareerPullStatus
{
    /// <summary>The cloud has no career.</summary>
    NoCareer,
    /// <summary>The career was ended on another device.</summary>
    Ended,
    /// <summary>The device has the cloud's career.</summary>
    Same,
    /// <summary>The device went on from the cloud's career: nothing to take.</summary>
    Ahead,
    /// <summary>The cloud went on from the device's career: the answer has what it lacks.</summary>
    Behind,
    /// <summary>Both went on separately from <see cref="CareerPullResponse.From"/>: the player chooses one.</summary>
    Apart,
}

/// <summary>
/// The service's answer: where the device's journal and the cloud's meet (<paramref name="From"/>), the cloud's actions
/// after it, its version changes (with the states the device needs), seal, content, save version and state's hash
/// (<see cref="CareerPull.StateHash"/>), the state itself when asked, the career folder's files that differ (null: the
/// cloud doesn't have it), when the cloud's copy was saved, how long its journal is and its hash
/// (<see cref="CareerSeals.Hash"/>).
/// </summary>
public sealed record CareerPullResponse(CareerPullStatus Status, int From = 0, IReadOnlyList<CareerAction>? Actions = null,
    IReadOnlyList<CareerVersion>? Versions = null, CareerSeal? Seal = null, string? Content = null, int? SaveVersion = null, string? StateHash = null,
    CareerState? State = null, IReadOnlyDictionary<string, byte[]?>? Files = null, DateTime SavedUtc = default, int Count = 0, string? Reason = null, string? Hash = null);
