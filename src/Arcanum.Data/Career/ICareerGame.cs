// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Engine.Cards;
using Arcanum.Games.Cards;

namespace Arcanum.Data.Career;

/// <summary>
/// What the career's rules ask a game about its cards and decks. The store, the collection, the events, the market and the
/// weekly challenges know no game: they work with printings, rarities and the answers given here.
/// </summary>
/// <remarks>
/// The answers decide what a career's days bring (prices, rivals' decks), and the career service works the same days out
/// again to check a career: they must be the same everywhere for the same content.
/// </remarks>
public interface ICareerGame
{
    ICardCatalog Cards { get; }

    /// <summary>The format of the store's everyday matches, and of the events that name none.</summary>
    FormatRules Casual { get; }

    /// <summary>The format of the events for several players (<see cref="CareerRules.Commander"/>).</summary>
    FormatRules Multiplayer { get; }

    /// <summary>A card everyone has as many of as they want: worth nothing, never sold nor missing from a deck.</summary>
    bool IsFree(CardListing card);

    /// <summary>A computer player improving or changing a deck may take this card out, or put it in (not what a deck needs to work at all).</summary>
    bool IsSwappable(CardListing card);

    /// <summary>About how late in a game the card is played: a card is swapped for one of about the same cost.</summary>
    int CostOf(CardListing card);

    /// <summary>The card's colors (or classes, or whatever keeps cards apart in decks), a letter each; swaps stay within the deck's.</summary>
    IEnumerable<char> ColorsOf(CardListing card);

    /// <summary>What is wrong with a deck in a format, whoever owns the cards.</summary>
    IReadOnlyList<DeckIssue> Check(DeckList deck, FormatRules format);
}

/// <summary>The classic game's answers.</summary>
/// <param name="formats">The module's formats (for the rules of the format for several players).</param>
public sealed class ClassicCareer(CardDatabase cards, IEnumerable<FormatRules>? formats = null) : ICareerGame
{
    public ICardCatalog Cards => cards;
    public FormatRules Casual => FormatRules.Casual;

    /// <summary>The module's Commander format, or the usual one.</summary>
    public FormatRules Multiplayer { get; } = formats?.FirstOrDefault(f => f.Commander) ?? new FormatRules
    {
        Id = "commander", Name = "Commander", MinDeckSize = 100, MaxDeckSize = 100, MaxCopies = 1, Commander = true, StartingLife = 40,
    };

    public bool IsFree(CardListing card) => card is CardEntry { IsBasicLand: true };
    public bool IsSwappable(CardListing card) => card is CardEntry entry && (entry.Types & CardType.Land) == 0;
    public int CostOf(CardListing card) => ((CardEntry)card).ManaValue;
    public IEnumerable<char> ColorsOf(CardListing card) => ((CardEntry)card).ManaCost.ToString().Where(c => "WUBRG".Contains(c));
    public IReadOnlyList<DeckIssue> Check(DeckList deck, FormatRules format) => DeckValidator.Validate(deck, format, cards);
}
