// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Cards;

/// <summary>
/// What a game tells the deck screens about its cards, so they can filter, sort, group and count them without knowing
/// its rules. Texts come ready to show, in the player's language: ask again rather than keep them.
/// </summary>
public interface ICardGuide
{
    ICardSearchLanguage Search { get; }

    /// <summary>The filters beside the search box, in their order.</summary>
    IReadOnlyList<CardFacet> Facets { get; }

    /// <summary>The orders of the search's results, the first one chosen at start.</summary>
    IReadOnlyList<CardSort> Sorts { get; }

    /// <summary>The ways a deck's cards are put in piles, the first one chosen at start.</summary>
    IReadOnlyList<CardGrouping> Groupings { get; }

    /// <summary>The number a pile is sorted by (what a card costs).</summary>
    CardNumber Cost { get; }

    /// <summary>The color of a card's frame.</summary>
    CardColor ColorOf(CardListing card);

    /// <summary>A deck at a glance, beside its cards or in the list of decks.</summary>
    DeckGlance Glance(IReadOnlyList<DeckLine> deck);

    /// <summary>The panels of a deck's statistics, in their order.</summary>
    IReadOnlyList<DeckPanel> Panels(DeckCount deck);
}

/// <summary>A color cards are told apart by, as "rrggbb".</summary>
/// <param name="Frame">Of a card's frame and the filter.</param>
/// <param name="Chart">Of the statistics' bars.</param>
/// <param name="DarkText">Text over it is dark.</param>
public sealed record CardColor(string Id, string Name, string Frame, string Chart, bool DarkText = false);

public enum FacetLook
{
    /// <summary>A disc of each option's color.</summary>
    Discs,

    /// <summary>A row of small buttons.</summary>
    Toggles,

    /// <summary>A list to choose one option from; the first one is chosen at start.</summary>
    Menu,
}

/// <param name="Label">What its button says.</param>
/// <param name="Name">What it is called in a list of the filters in use.</param>
/// <param name="Alone">Can't be chosen with the other options (colorless with a color).</param>
/// <param name="Matches">Null: every card (no filter).</param>
public sealed record CardOption(string Id, string Label, string Name, string Tip, Func<CardListing, bool>? Matches, CardColor? Color = null, bool Alone = false);

/// <summary>A filter: options a card is found by.</summary>
/// <param name="All">A card must match every option chosen, instead of any of them.</param>
public sealed record CardFacet(string Id, string Name, FacetLook Look, IReadOnlyList<CardOption> Options, bool All = false)
{
    /// <summary>The options chosen in a few words, when it isn't their names one after the other.</summary>
    public Func<IReadOnlyList<CardOption>, string>? InShort { get; init; }

    /// <summary>The test the chosen options make together; null when they don't filter.</summary>
    public Func<CardListing, bool>? Test(IEnumerable<CardOption> chosen)
    {
        var tests = chosen.Select(o => o.Matches).OfType<Func<CardListing, bool>>().ToList();
        if (tests.Count == 0) return null;
        return All ? card => tests.TrueForAll(t => t(card)) : card => tests.Exists(t => t(card));
    }

    public string Describe(IReadOnlyList<CardOption> chosen) => InShort?.Invoke(chosen) ?? string.Join(" · ", chosen.Select(o => o.Name));
}

/// <param name="Terms">The search terms that give the order ("order:rarity dir:desc"; empty: by name).</param>
public sealed record CardSort(string Name, string Terms);

public sealed record CardNumber(string Name, Func<CardListing, int> Of);

/// <summary>A pile of a deck's cards.</summary>
/// <param name="Order">Its place among the piles.</param>
public sealed record CardGroup(string Id, string Title, int Order)
{
    /// <summary>From this place on, the piles of cards that aren't played like the rest (lands, cards not known): lists leave them for the end.</summary>
    public const int Apart = 99;
}

/// <param name="GroupOf">A card's pile (null: a card not known).</param>
public sealed record CardGrouping(string Name, Func<CardListing?, CardGroup> GroupOf);
