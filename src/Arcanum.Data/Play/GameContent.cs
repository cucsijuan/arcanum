// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Localization;
using Arcanum.Games;

namespace Arcanum.Data.Play;

/// <summary>
/// What most games' content has in common: decks checked by size, copies and where each card is legal, and described by
/// their cards. A game extends it with how its match starts, and with the rules its decks have besides.
/// </summary>
public abstract class GameContent(ICardGuide guide, ICardCatalog cards, IReadOnlyList<FormatRules> formats) : IGameContent
{
    public ICardCatalog Cards => cards;
    public IReadOnlyList<FormatRules> Formats => formats;
    public virtual IReadOnlyList<ReadyDeck> ReadyDecks => Array.Empty<ReadyDeck>();

    public virtual ILimitedGame? Limited => null;

    public abstract MatchSetup Setup(MatchOrder order);
    public abstract OpeningHand Opening(DeckList deck, FormatRules format);

    /// <summary>The cards of each seat's deck, one listing per copy, of the kind the game's catalog has.</summary>
    protected IReadOnlyList<T> CardsOf<T>(IEnumerable<DeckEntry> entries) where T : CardListing =>
        entries.SelectMany(e => Enumerable.Repeat((T)(cards.Find(e.Name) ?? throw new ArgumentException($"Unknown card: {e.Name}.")), e.Count)).ToList();

    public virtual IReadOnlyList<DeckIssue> Check(DeckList deck, FormatRules format)
    {
        var issues = new List<DeckIssue>();
        int main = deck.Main.Sum(e => e.Count), side = deck.Sideboard.Sum(e => e.Count);
        if (main < format.MinDeckSize) issues.Add(new(IssueSeverity.Error, $"Deck has {main} cards; {format.Name} needs at least {format.MinDeckSize}."));
        if (format.MaxDeckSize is { } max && main > max) issues.Add(new(IssueSeverity.Error, $"Deck has {main} cards; {format.Name} allows at most {max}."));
        if (side > format.SideboardMax) issues.Add(new(IssueSeverity.Error, $"Sideboard has {side} cards; at most {format.SideboardMax}."));
        foreach (var group in deck.Main.Concat(deck.Sideboard).Concat(deck.Commander).GroupBy(e => cards.Find(e.Name)?.Name ?? e.Name, StringComparer.OrdinalIgnoreCase))
        {
            int copies = group.Sum(e => e.Count);
            if (cards.Find(group.Key) is not { } card)
            {
                issues.Add(new(IssueSeverity.Error, $"Unknown card: {group.Key}.", group.Key));
                continue;
            }
            string status = format.Legality is { } key ? card.Info.Legalities.GetValueOrDefault(key, "not_legal") : "legal";
            if (status is "banned" or "not_legal")
                issues.Add(new(IssueSeverity.Error, $"{card.Name} is {(status == "banned" ? "banned" : "not legal")} in {format.Name}.", card.Name));
            else if (status == "restricted" && copies > 1)
                issues.Add(new(IssueSeverity.Error, $"{card.Name} is restricted to one copy in {format.Name}.", card.Name));
            else if (copies > CopyLimit(card, format))
                issues.Add(new(IssueSeverity.Error, $"{copies} copies of {card.Name}; at most {CopyLimit(card, format)}.", card.Name));
            if (!card.IsSupported)
                issues.Add(new(IssueSeverity.Warning, $"{card.Name} isn't fully supported yet; some of its rules won't work.", card.Name));
        }
        return issues;
    }

    /// <summary>How many copies of a card a deck may have in a format.</summary>
    protected virtual int CopyLimit(CardListing card, FormatRules format) => format.MaxCopies;

    public virtual IReadOnlyList<FormatFact> Facts(FormatRules format)
    {
        var facts = new List<FormatFact> { DeckFact(format) };
        if (PlayersFact(format) is { } players) facts.Add(players);
        return facts;
    }

    /// <summary>"60+ cards, up to 4 of each".</summary>
    public static FormatFact DeckFact(FormatRules format)
    {
        string size = format.MaxDeckSize is { } max && max == format.MinDeckSize ? Loc.T($"{max} cards") : Loc.T($"{format.MinDeckSize}+ cards");
        string copies = format.MaxCopies == 1 ? Loc.T("one of each") : Loc.T($"up to {format.MaxCopies} of each");
        return new(Loc.T("Deck"), $"{size}, {copies}", $"{size}, {copies}");
    }

    /// <summary>How many can play, when the format says so.</summary>
    public static FormatFact? PlayersFact(FormatRules format)
    {
        if (format.Mode is null && format is { MinPlayers: 2, MaxPlayers: null }) return null;
        var (min, max) = (format.FewestPlayers, format.MostPlayers);
        return min == max ? new(Loc.T("Players"), $"{min}", Loc.T($"{min} players"))
            : new(Loc.T("Players"), Loc.T($"{min} to {max}"), Loc.T($"{min} to {max} players"));
    }

    public virtual DeckSummary Describe(DeckList deck, string? fileName)
    {
        var lines = deck.Commander.Concat(deck.Main).Select(e => (Line: e, Card: cards.Find(e.Name))).Where(x => x.Card is not null).ToList();
        var sets = lines.Where(x => x.Line.Set is not null).Select(x => x.Line.Set!.ToLowerInvariant()).Distinct().ToList();
        double? price = null;
        foreach (var (line, card) in lines)
            if (CardFilter.CheapestPrice(card!, euros: true) is { } each) price = (price ?? 0) + each * line.Count;
        return new DeckSummary(
            fileName is null ? DeckSummaries.Yours : Loc.T("Ready-made"),
            sets.Count == 1 && lines.All(x => x.Line.Set is not null) ? sets[0] : null,
            // The colors of its cards, the most played first.
            lines.GroupBy(x => guide.ColorOf(x.Card!).Frame).OrderByDescending(g => g.Sum(x => x.Line.Count)).Select(g => "#" + g.Key).Take(5).ToList(),
            deck.Commander.Sum(e => e.Count) + deck.Main.Sum(e => e.Count),
            price is { } total ? Math.Round(total, 2) : null,
            Covers(deck),
            formats.Where(f => !f.Limited && this.IsLegal(deck, f)).Select(f => f.Id).ToList());
    }

    /// <summary>The cards whose art stands for a deck: the one chosen, else its leaders, else its costliest card.</summary>
    protected virtual IReadOnlyList<string> Covers(DeckList deck)
    {
        if (deck.Cover is { } cover && cards.Find(cover) is { } chosen) return new[] { chosen.Name };
        if (deck.Commander.Count > 0) return deck.Commander.Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToList();
        return deck.Main.Select(e => cards.Find(e.Name)).OfType<CardListing>()
            .OrderByDescending(c => CardFilter.CheapestPrice(c, euros: true) ?? 0).ThenByDescending(c => guide.Cost.Of(c))
            .Take(1).Select(c => c.Name).ToList();
    }
}
