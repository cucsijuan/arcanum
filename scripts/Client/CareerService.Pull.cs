// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Career;
using Godot;

namespace Arcanum.Client;

/// <summary>
/// The latest career brought over a mesh radio (<see cref="CareerPull"/>, <see cref="MeshRelay"/>): a device without the
/// internet asks the career service for what its career lacks of the cloud's copy, and takes it as the cloud sync would
/// (this device's files are kept in a backup zip first).
/// </summary>
public sealed partial class CareerService
{
    /// <summary>
    /// Brings the cloud's career over the radio; the answer says how it went, for the player. When this device's career
    /// and the cloud's went apart, <paramref name="takeTheirs"/> asks the player (where they meet, this device's journal
    /// length, the cloud's) whether to take the cloud's.
    /// </summary>
    public async Task<string> PullByRadioAsync(Func<int, int, int, Task<bool>> takeTheirs, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        if (IsCopy) return CopyStatus;
        if (World is not { } world) return Loc.T("Card data isn't available: the career can't be brought.");
        var local = LocalBundle();
        var mine = _save;
        var journal = (IReadOnlyList<CareerAction>?)mine?.Journal.ToArray() ?? Array.Empty<CareerAction>();
        var files = local?.Files.Where(f => f.Key != CareerBundle.SaveName).ToDictionary(f => f.Key, f => CareerPull.FileHash(f.Value)) ?? new Dictionary<string, string>();
        // Without a career here every action would have to be played from the start, through every version since: the
        // state comes too.
        var request = await Task.Run(() => new CareerPullRequest(journal.Count, CareerPull.Marks(journal), files, WithState: mine is null), cancel);
        progress?.Report(Loc.T("Asking for the latest career over the radio…"));
        var (response, failure) = await MeshRelay.PullAsync(request, progress, cancel);
        if (response is null) return failure ?? Loc.T("Not brought over the radio.");
        if (!ReferenceEquals(_save, mine)) return Loc.T("The career changed meanwhile: ask again.");

        switch (CareerPull.StatusFor(journal, response))
        {
            case CareerPullStatus.NoCareer:
                return response.Reason is { } none ? Loc.Said(none) : Loc.T("The cloud has no career.");
            case CareerPullStatus.Same:
                return Loc.T("This device already has the latest career.");
            case CareerPullStatus.Ahead:
                return Loc.T("This device's career went further than the cloud's: nothing to bring (Check now sends its actions).");
            case CareerPullStatus.Ended:
                if (local is not null && local.SavedUtc >= response.SavedUtc)
                    return Loc.T("The career was ended on another device before this one's latest change: this one stays.");
                TakeBundle(new CareerBundle { SavedUtc = response.SavedUtc }, local);
                return Loc.T("The career was ended on another device: it is ended here too.");
            case CareerPullStatus.Apart when response.Actions is null:
                return response.Reason is { } other ? Loc.Said(other) : Loc.T("This device's career and the cloud's aren't the same career.");
            case CareerPullStatus.Apart:
                if (!await takeTheirs(response.From, journal.Count, response.Count)) return Loc.T("This device's career stays as it is.");
                break;
        }

        CareerSave? Merge(CareerSave from, CareerPullResponse answer)
        {
            try { return CareerPull.Merge(from, answer, world); }
            catch (InvalidDataException e) { GD.Print($"Career: the career brought over the radio doesn't fit: {e.Message}"); return null; }
        }
        // The same actions on both sides with other decks or event files: the newer side's stay, as the cloud sync does.
        if (response.Status == CareerPullStatus.Behind && response.Actions is { Count: 0 } && response.From == journal.Count
            && local is not null && local.SavedUtc >= response.SavedUtc)
            return Loc.T("This device's decks and event are newer than the cloud's: nothing to bring.");
        var save = mine is null ? null : await Task.Run(() => Merge(mine, response), cancel);
        if (save is null && response.State is null)
        {
            // Playing the actions here doesn't come to the cloud's state (or can't, from where both meet): the state comes too.
            progress?.Report(Loc.T("Asking for the career's state too over the radio…"));
            (response, failure) = await MeshRelay.PullAsync(request with { WithState = true }, progress, cancel);
            if (response is null) return failure ?? Loc.T("Not brought over the radio.");
            if (response.Status is not (CareerPullStatus.Behind or CareerPullStatus.Apart)) return Loc.T("The cloud's career changed meanwhile: ask again.");
        }
        if (!ReferenceEquals(_save, mine)) return Loc.T("The career changed meanwhile: ask again.");
        save ??= await Task.Run(() => Merge(mine ?? new CareerSave(), response), cancel);
        if (save is null) return Loc.T("The cloud's career doesn't come out the same here: bring it with the internet.");

        var remote = new CareerBundle { SavedUtc = response.SavedUtc };
        if (local is not null)
            foreach (var (path, data) in local.Files)
                if (path != CareerBundle.SaveName) remote.Files[path] = data;
        foreach (var (path, data) in response.Files ?? new Dictionary<string, byte[]?>())
            if (data is null) remote.Files.Remove(path);
            else remote.Files[path] = data;
        remote.Files[CareerBundle.SaveName] = await Task.Run(() => save.Write(CareerSave.DefaultKey), cancel);
        int brought = save.Journal.Count - response.From, changed = response.Files?.Count ?? 0;
        TakeBundle(remote, local);
        GD.Print($"Career: brought over the radio, {brought} action{(brought == 1 ? "" : "s")} from action {response.From}, " +
            $"{changed} file{(changed == 1 ? "" : "s")} changed ({string.Join(", ", response.Files?.Keys ?? Enumerable.Empty<string>())}).");
        var actions = Loc.N(brought, $"{brought} action played elsewhere", $"{brought} actions played elsewhere");
        var decks = Loc.N(changed, $"{changed} deck or event file changed elsewhere", $"{changed} deck or event files changed elsewhere");
        return Loc.T($"The latest career is here: {string.Join(", ", new[] { brought > 0 ? actions : null, changed > 0 ? decks : null }.OfType<string>())}.");
    }
}
