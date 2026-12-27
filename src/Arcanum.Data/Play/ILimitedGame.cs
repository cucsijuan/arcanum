// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Limited;
using Arcanum.Games.Cards;

namespace Arcanum.Data.Play;

/// <summary>A cube the game comes with, to draft from.</summary>
/// <param name="Cards">A deck list; its counts are the copies in the cube.</param>
/// <param name="Boosters">Boosters each player drafts.</param>
/// <param name="SealedBoosters">Boosters each player opens in a sealed event.</param>
public sealed record GameCube(string Id, string Name, string Cards, int BoosterSize = 15, int Boosters = 3, int SealedBoosters = 6);

/// <summary>
/// How a game is played with the cards of boosters (draft, sealed). The boosters, the table and the rounds are the
/// platform's; which card a computer player takes, the deck it builds and the decks allowed are the game's. The
/// boosters come from its content module's sets and cubes, and from <see cref="Cubes"/>.
/// </summary>
public interface ILimitedGame
{
    /// <summary>The rules of a deck made from a pool.</summary>
    FormatRules Format { get; }

    IReadOnlyList<GameCube> Cubes => Array.Empty<GameCube>();

    /// <summary>
    /// The cards a deck may have besides its pool's, as many as its player wants (none in most games), in the printing of
    /// the set the boosters are of when it has one.
    /// </summary>
    /// <param name="set">The set's code; null for a cube.</param>
    IReadOnlyList<FreeCard> FreeCards(string? set) => Array.Empty<FreeCard>();

    /// <summary>What <see cref="FreeCards"/> are called over their counters.</summary>
    string FreeCardsTitle => "";

    /// <summary>
    /// The name of a pool card with its other side up, for a card its player brings to a match on the side they choose; null
    /// (every card of most games) when there is no choice. Turning it again gives the first name back. A deck has the name
    /// of the side chosen, the pool the one its booster gave.
    /// </summary>
    string? Turned(string card) => null;

    /// <summary>How the deck builder explains itself, over the pool.</summary>
    string BuilderHint { get; }

    /// <summary>What the button that builds the deck does, in its tooltip.</summary>
    string AutoBuildHint { get; }

    /// <summary>The piles a pool is shown in.</summary>
    CardGrouping Piles { get; }

    /// <summary>The card a computer player takes from a booster: its place in <paramref name="pack"/>.</summary>
    /// <param name="skill">How well it knows what it does, 0–1.</param>
    /// <param name="ratings">The set's draft statistics, when there are.</param>
    int Pick(IReadOnlyList<PoolCard> pack, IReadOnlyList<PoolCard> picks, Random random, double skill, DraftRatings? ratings);

    /// <summary>A deck built from a pool the way a computer player does; the cards left out are its sideboard.</summary>
    DeckList Build(IReadOnlyList<PoolCard> pool, string? set, double skill, DraftRatings? ratings);

    /// <summary>What is wrong with a deck made from a pool.</summary>
    IReadOnlyList<DeckIssue> Check(DeckList deck, IReadOnlyList<PoolCard> pool);

    /// <summary>How strong a deck is next to others, above 0: it settles the matches between computer players without playing them.</summary>
    double Strength(DeckList deck);

    /// <summary>A deck in a word or two, beside its player's name ("WU"); "" for nothing.</summary>
    string InShort(DeckList deck) => "";
}

/// <param name="Color">Its counter's color, "rrggbb".</param>
public sealed record FreeCard(DeckEntry Card, string Color);

public static class LimitedDecks
{
    /// <summary>
    /// The rules every limited deck has: the format's smallest size, and no card its pool doesn't have but the free ones
    /// (<paramref name="isFree"/>).
    /// </summary>
    public static List<DeckIssue> Check(DeckList deck, FormatRules format, IReadOnlyList<PoolCard> pool, ICardCatalog cards, Func<CardListing, bool>? isFree = null)
    {
        var issues = new List<DeckIssue>();
        int main = deck.Main.Sum(e => e.Count);
        if (main < format.MinDeckSize) issues.Add(new(IssueSeverity.Error, $"Deck has {main} cards; {format.Name} needs at least {format.MinDeckSize}."));
        var available = pool.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var group in deck.Commander.Concat(deck.Main).GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
        {
            var name = group.First().Name;
            if (cards.Find(name) is not { } card) { issues.Add(new(IssueSeverity.Error, $"Unknown card: {name}.", name)); continue; }
            int copies = group.Sum(e => e.Count), have = available.GetValueOrDefault(name);
            if (copies > have && isFree?.Invoke(card) != true)
                issues.Add(new(IssueSeverity.Error, have == 0 ? $"{name} isn't in your pool." : $"{copies} copies of {name}; your pool has {have}.", name));
            if (!card.IsSupported)
                issues.Add(new(IssueSeverity.Warning, $"{name} isn't fully supported yet; some of its rules won't work.", name));
        }
        return issues;
    }

    /// <summary>A deck of these cards of a pool (their places in it), the rest in the sideboard.</summary>
    public static DeckList FromPool(IReadOnlyList<PoolCard> pool, IReadOnlyCollection<int> chosen)
    {
        var deck = new DeckList();
        foreach (var index in chosen) Add(deck.Main, pool[index]);
        for (int i = 0; i < pool.Count; i++)
            if (!chosen.Contains(i)) Add(deck.Sideboard, pool[i]);
        return deck;
    }

    private static void Add(List<DeckEntry> section, PoolCard card)
    {
        var entry = card.ToEntry();
        DeckList.Adjust(section, entry.Name, 1, entry.Set, entry.Number);
    }
}
