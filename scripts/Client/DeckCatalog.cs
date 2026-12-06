// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using Arcanum.Data.Decks;

namespace Arcanum.Client;

/// <summary>
/// What the deck picker shows of each deck (<see cref="DeckSummary"/>: kind, set, colors, price, cover art, legal
/// formats), worked out on a background thread the first time a deck is listed and kept until its file changes.
/// </summary>
public static class DeckCatalog
{
    private static readonly ConcurrentDictionary<string, (string Stamp, DeckSummary Summary)> Known = new(StringComparer.Ordinal);

    /// <summary>The deck's summary when it is known (null while it is still being worked out).</summary>
    public static DeckSummary? Get(DeckInfo info) =>
        Known.TryGetValue(info.Path, out var known) && known.Stamp == Stamp(info) ? known.Summary : null;

    /// <summary>
    /// Works out the summaries not known yet, in the background; the task ends when all are known. The deck lists are
    /// read here, on the calling (main) thread: a ready-made deck's list is shared with the module.
    /// </summary>
    public static Task DescribeAsync(IEnumerable<DeckInfo> decks)
    {
        if (App.Instance.Cards is not { } cards) return Task.CompletedTask;
        var formats = App.Instance.Formats.Where(f => !f.Limited).ToList();
        var wanted = decks.Where(d => Get(d) is null)
            .Select(d => (Info: d, Stamp: Stamp(d), Deck: TryPeek(d)))
            .Where(x => x.Deck is not null)
            .ToList();
        if (wanted.Count == 0) return Task.CompletedTask;
        return Task.Run(() =>
        {
            foreach (var (info, stamp, deck) in wanted)
            {
                var file = info.IsStarter ? System.IO.Path.GetFileNameWithoutExtension(info.Path) : null;
                Known[info.Path] = (stamp, DeckSummaries.Describe(deck!, file, cards, formats));
            }
        });
    }

    /// <summary>A deck was saved or deleted: its summary is worked out again next time.</summary>
    public static void Forget(DeckInfo info) => Known.TryRemove(info.Path, out _);

    private static DeckList? TryPeek(DeckInfo info)
    {
        try { return App.Instance.Decks.Peek(info); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { return null; }
    }

    /// <summary>What changes when the deck does: the module's version for a ready-made deck, the file's time and size for the player's.</summary>
    private static string Stamp(DeckInfo info)
    {
        if (info.IsStarter) return App.Instance.Module?.Manifest.Version ?? "";
        var file = new FileInfo(info.Path);
        return file.Exists ? $"{file.LastWriteTimeUtc.Ticks}:{file.Length}" : "";
    }
}
