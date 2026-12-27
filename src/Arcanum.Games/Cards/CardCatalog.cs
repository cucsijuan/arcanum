// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Cards;

/// <summary>A game's cards as the platform's screens and services ask for them: by name, by set, or searched.</summary>
public interface ICardCatalog
{
    int Count { get; }

    /// <summary>Every card a deck can have, in name order.</summary>
    IEnumerable<CardListing> Cards { get; }

    /// <summary>The card with this name; null when the game doesn't know it.</summary>
    CardListing? Find(string name);

    /// <summary>Every set any card was printed in, newest first.</summary>
    IReadOnlyList<SetInfo> Sets { get; }

    SetInfo? FindSet(string code) => Sets.FirstOrDefault(s => s.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    /// <summary>Each printing in a set with its card, in collector number order.</summary>
    IEnumerable<(CardListing Card, Printing Printing)> PrintingsOf(string set);

    /// <summary>Reads a search in the card search language, with the game's own words and this catalog's sets.</summary>
    CardFilter Filter(string text, SearchTerms? extra = null);

    /// <summary>Whether the card can be a foil copy in this printing (or, without a set, in its default printing).</summary>
    bool CanBeFoil(string name, string? set, string? collectorNumber) =>
        Find(name) is { } card && ((set is null ? null : card.Info.FindPrinting(set, collectorNumber)) ?? card.Info.DefaultPrinting)?.Foil == true;
}

/// <summary>What the search of a deck screen asks for.</summary>
/// <param name="Text">In the card search language.</param>
/// <param name="Tests">What a card must pass besides (<see cref="CardFacet.Test"/>).</param>
/// <param name="LegalIn">Legality key of a format: only cards legal (or restricted) there.</param>
/// <param name="Set">Only cards printed in this set.</param>
public sealed record CardCriteria(string Text, IReadOnlyList<Func<CardListing, bool>>? Tests = null, bool SupportedOnly = false, string? LegalIn = null, string? Set = null);

public static class CardCatalogs
{
    /// <summary>The cards found, in the order the search asks for (by name when it asks for none).</summary>
    public static IEnumerable<CardListing> Search(this ICardCatalog catalog, CardCriteria wanted)
    {
        var filter = catalog.Filter(wanted.Text);
        return filter.Sort(catalog.Cards.Where(card => (!wanted.SupportedOnly || card.IsSupported)
            && (wanted.LegalIn is not { } format || card.Info.Legalities.GetValueOrDefault(format) is "legal" or "restricted")
            && (wanted.Set is not { } set || card.Info.FindPrinting(set) is not null)
            && (wanted.Tests?.All(test => test(card)) ?? true)
            && filter.Matches(card)));
    }
}

/// <summary>A catalog of cards already made, for a game that reads them from its content (or writes them in its code).</summary>
public sealed class CardCatalog : ICardCatalog
{
    private readonly IReadOnlyList<CardListing> _cards;
    private readonly Dictionary<string, CardListing> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly ICardSearchLanguage _language;
    private readonly Lazy<ILookup<string, (CardListing Card, Printing Printing)>> _bySet;

    /// <param name="language">The game's words in a search (<see cref="ICardGuide.Search"/>).</param>
    public CardCatalog(IEnumerable<CardListing> cards, ICardSearchLanguage language)
    {
        _language = language;
        foreach (var card in cards) _byName.TryAdd(card.Name, card);
        _cards = _byName.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var card in _cards)
            foreach (var name in card.SearchNames) _byName.TryAdd(name, card); // a face's name finds its card too
        Sets = _cards.SelectMany(c => c.Info.Printings).GroupBy(p => p.Set, StringComparer.OrdinalIgnoreCase)
            .Select(g => new SetInfo(g.Key, g.First().SetName, g.Min(p => p.Released) ?? "", g.First().SetType, g.Count()))
            .OrderByDescending(s => s.Released, StringComparer.Ordinal).ThenBy(s => s.Name, StringComparer.Ordinal).ToList();
        _bySet = new(() => _cards.SelectMany(c => c.Info.Printings.Select(p => (Card: c, Printing: p)))
            .OrderBy(x => x.Printing.CollectorNumber, Comparer<string>.Create(CollectorNumbers.Compare))
            .ToLookup(x => x.Printing.Set, StringComparer.OrdinalIgnoreCase));
    }

    public int Count => _cards.Count;
    public IEnumerable<CardListing> Cards => _cards;
    public CardListing? Find(string name) => _byName.GetValueOrDefault(name);
    public IReadOnlyList<SetInfo> Sets { get; }
    public IEnumerable<(CardListing Card, Printing Printing)> PrintingsOf(string set) => _bySet.Value[set];
    public CardFilter Filter(string text, SearchTerms? extra = null) => CardSearch.Parse(text, _language, ((ICardCatalog)this).FindSet, extra);
}

public static class CollectorNumbers
{
    /// <summary>Collector numbers in numeric order ("9" before "10"), with any letters after the digits breaking ties.</summary>
    public static int Compare(string a, string b)
    {
        // The first digits, read by hand: sorting a set asks for them thousands of times, which is slow through a substring.
        static int Number(string n)
        {
            int i = 0;
            while (i < n.Length && !char.IsDigit(n[i])) i++;
            int start = i;
            long value = 0;
            while (i < n.Length && char.IsDigit(n[i]))
            {
                if (n[i] is < '0' or > '9') return int.MaxValue;
                value = Math.Min(value * 10 + (n[i++] - '0'), int.MaxValue);
            }
            return i > start ? (int)value : int.MaxValue;
        }
        int na = Number(a), nb = Number(b);
        return na != nb ? na.CompareTo(nb) : string.CompareOrdinal(a, b);
    }
}
