// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Arcanum.Data.Career;
using Godot;
using HttpClient = System.Net.Http.HttpClient;

namespace Arcanum.Client;

/// <summary>
/// The career service's check of the career (docs/career-mode.md, *Trust*): after the cloud copy, the actions it hasn't
/// checked go to it; it replays them with the rules and its own clock and seals them. Online events need a checked
/// career. A career the service doesn't accept keeps playing here; the player may go back to the checked one.
/// </summary>
public sealed partial class CareerService
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>Where the career stands with the career service, for the player.</summary>
    public string CheckStatus { get; private set; } = "";

    /// <summary>The service has a checked career that this one went apart from (its actions weren't accepted, or another device's were).</summary>
    public bool CheckedCareerDiffers { get; private set; }

    /// <summary>Whether the career service checked every action of the career (needed for online events).</summary>
    public bool IsChecked => _save is { Seal: { } seal } save && seal.Count == save.Journal.Count && Covered(seal, save.Journal);

    // The last seal found to cover a journal. A journal only grows, so a seal that covers it keeps covering it.
    private (CareerSeal Seal, List<CareerAction> Journal)? _covered;

    /// <summary>
    /// Whether the seal covers the start of the journal (worked out once for each: it goes through the whole journal).
    /// </summary>
    private bool Covered(CareerSeal seal, List<CareerAction> journal)
    {
        if (IsKnownCovered(seal, journal)) return true;
        if (!CareerSeals.Covers(seal, journal)) return false;
        _covered = (seal, journal);
        return true;
    }

    /// <summary><see cref="Covered"/>, worked out on a worker thread (a long journal takes a while on slow devices).</summary>
    private async Task<bool> CoveredAsync(CareerSeal seal, List<CareerAction> journal)
    {
        if (IsKnownCovered(seal, journal)) return true;
        var actions = journal.ToArray(); // the career may go on meanwhile
        if (!await Task.Run(() => CareerSeals.Covers(seal, actions))) return false;
        _covered = (seal, journal);
        return true;
    }

    private bool IsKnownCovered(CareerSeal seal, List<CareerAction> journal) =>
        _covered is { } known && ReferenceEquals(known.Seal, seal) && ReferenceEquals(known.Journal, journal);

    private static HttpClient Service(string token)
    {
        var http = new HttpClient { BaseAddress = Account.ServiceUrl, Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    /// <summary>Sends what the service hasn't checked; true when the career changed (its seal), so the cloud gets it too.</summary>
    private async Task<bool> CheckOnce()
    {
        if (await UncheckedAsync() == 0) return false;
        if (await App.Instance.Online.IdTokenAsync() is not { } token)
        {
            SetCheck(Loc.T("Not checked by the career service: sign in (Settings, Account; online events need a checked career)."), differs: false);
            return false;
        }
        using var http = await Task.Run(() => Service(token));
        return await CheckWith(Loc.T("by the career service"), async request =>
        {
            using var body = new ByteArrayContent(await Task.Run(() => JsonSerializer.SerializeToUtf8Bytes(request, Web)));
            body.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            using var reply = await Task.Run(() => http.PostAsync("career/sync", body));
            if (!reply.IsSuccessStatusCode) return (null, Loc.T($"Not checked by the career service ({(int)reply.StatusCode})."));
            var answer = await reply.Content.ReadAsByteArrayAsync();
            return (await Task.Run(() => JsonSerializer.Deserialize<CareerSyncResponse>(answer, Web)) ?? throw new InvalidDataException(Loc.T("The career service's answer is empty.")), null);
        });
    }

    /// <summary>How many of the career's actions the career service hasn't checked.</summary>
    public async Task<int> UncheckedAsync()
    {
        if (_save is not { } save || save.Journal.Count == 0 || CareerSeals.PublicKeys.Count == 0) return 0;
        int checkedCount = save.Seal is { } seal && await CoveredAsync(seal, save.Journal) ? seal.Count : 0;
        int count = save.Journal.Count - checkedCount;
        if (count == 0) SetCheck(Loc.T("Checked by the career service."), differs: false);
        return count;
    }

    /// <summary>
    /// Sends what the service hasn't checked with <paramref name="send"/> (which gives the service's answer, or why there is
    /// none) and takes the answer; true when the career changed (its seal). <paramref name="how"/> ends the status lines.
    /// </summary>
    private async Task<bool> CheckWith(string how, Func<CareerSyncRequest, Task<(CareerSyncResponse? Response, string? Failure)>> send)
    {
        if (_save is not { } save || save.Journal.Count == 0 || CareerSeals.PublicKeys.Count == 0) return false;
        int checkedCount = save.Seal is { } seal && await CoveredAsync(seal, save.Journal) ? seal.Count : 0;
        if (checkedCount == save.Journal.Count)
        {
            SetCheck(Loc.T("Checked by the career service."), differs: false);
            return false;
        }
        for (int attempt = 0; attempt < 2; attempt++)
        {
            // What is sent is this moment's career, put together here (a state the career may change is copied) and
            // written out on a worker thread; the answer is read on one too.
            if (!ReferenceEquals(_save, save)) return false; // another career took its place meanwhile
            var journal = save.Journal.ToArray();
            // The states kept at version changes go only for the actions not checked yet.
            var versions = save.Versions.Select(v => v.From > checkedCount ? v : v with { Before = null }).ToList();
            var state = checkedCount == 0 ? CareerChecker.Copy(save.State) : null;
            int start = checkedCount;
            var request = await Task.Run(() => new CareerSyncRequest(_contentId, OnlineService.Version, start, CareerSeals.Hash(journal, start),
                journal.Skip(start).ToList(), state, versions));
            var (response, failure) = await send(request);
            if (response is null)
            {
                SetCheck(failure ?? Loc.T($"Not checked {how}."), differs: false);
                return false;
            }
            var genuine = await Task.Run(() => response.Seal is { } s && s.Count <= journal.Length && CareerSeals.Covers(s, journal) ? s : null);
            if (!ReferenceEquals(_save, save)) return false; // another career took its place meanwhile
            switch (response.Status)
            {
                case CareerSyncStatus.Ok when genuine is not null:
                    save.Seal = genuine;
                    _covered = (genuine, save.Journal);
                    DropCheckedVersionStates(save);
                    Write();
                    SetCheck(Loc.T("Checked by the career service."), differs: false);
                    return true;
                case CareerSyncStatus.Conflict when genuine is not null && genuine.Count > checkedCount:
                    checkedCount = genuine.Count; // another device's sync checked more of this same career: build on it
                    continue;
                case CareerSyncStatus.Rejected:
                    if (genuine is not null) { save.Seal = genuine; _covered = (genuine, save.Journal); DropCheckedVersionStates(save); Write(); }
                    SetCheck(Loc.T($"The career service doesn't accept this career's latest actions: {Loc.Said(response.Reason ?? "")} You can go back to the checked career."), differs: true);
                    return genuine is not null;
                case CareerSyncStatus.Unsupported:
                    SetCheck(Loc.T($"Not checked yet: {Loc.Said(response.Reason ?? "")}"), differs: false);
                    return false;
                default:
                    SetCheck(Loc.T("The career service has a checked career that this one went apart from. You can go back to the checked career."), differs: true);
                    return false;
            }
        }
        return false;
    }

    /// <summary>
    /// Sends the actions the career service hasn't checked through a mesh radio (<see cref="MeshRelay"/>), for a device
    /// without the internet; the status says how it went. False when there was nothing to send or it didn't get through.
    /// </summary>
    public async Task<bool> CheckByRadioAsync(IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        if (IsCopy) return false;
        int count = await UncheckedAsync();
        if (count == 0) return false;
        progress?.Report(Loc.N(count, $"Sending {count} action over the radio…", $"Sending {count} actions over the radio…"));
        bool changed = await CheckWith(Loc.T("over the radio"), request => MeshRelay.SyncAsync(request, progress, cancel));
        if (changed) SyncSoon(); // the cloud gets the seal once the internet is back
        return changed;
    }

    /// <summary>
    /// Replaces the career here with the one the career service checked (this device's files are kept in a backup zip).
    /// </summary>
    public async Task<bool> TakeCheckedCareerAsync()
    {
        if (await App.Instance.Online.IdTokenAsync() is not { } token) return false;
        using var http = Service(token);
        using var reply = await http.GetAsync("career/profile");
        if (!reply.IsSuccessStatusCode) return false;
        var profile = await reply.Content.ReadFromJsonAsync<CareerProfile>(Web);
        if (profile is null || profile.Seal.Count != profile.Journal.Count || !CareerSeals.Covers(profile.Seal, profile.Journal)) return false;
        if (LocalBundle() is { } local) Backup(local, "unchecked");
        _save = new CareerSave { Content = _contentId, Journal = profile.Journal, State = profile.State, Seal = profile.Seal,
            Versions = { new CareerVersion(profile.Journal.Count, OnlineService.Version, _contentId) } };
        Write();
        _events = null;
        Problem = null;
        Load();
        SetCheck(Loc.T("Checked by the career service."), differs: false);
        SyncSoon();
        return true;
    }

    /// <summary>The states kept at version changes the service has checked past are no longer needed.</summary>
    private static void DropCheckedVersionStates(CareerSave save)
    {
        for (int i = 0; i < save.Versions.Count; i++)
            if (save.Versions[i] is { Before: not null } v && v.From <= save.Seal!.Count) save.Versions[i] = v with { Before = null };
    }

    private void SetCheck(string status, bool differs)
    {
        if (status != CheckStatus) GD.Print($"Career: {status}");
        CheckStatus = status;
        CheckedCareerDiffers = differs;
        CloudChanged?.Invoke();
    }
}
