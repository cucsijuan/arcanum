// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Cards;

/// <summary>A card as the screens list, search and build decks with it; each game extends it with what it plays.</summary>
public abstract class CardListing
{
    /// <summary>The name the card is found and listed by.</summary>
    public abstract string Name { get; }

    public abstract CardInfo Info { get; }

    /// <summary>Whether the game plays every rule of the card.</summary>
    public abstract bool IsSupported { get; }

    /// <summary>A card every player has as many of as they want, that a booster's sheet may ask for or leave out ("basic").</summary>
    public virtual bool IsBasic => false;

    /// <summary>Every name a search by name finds the card by (its own, its faces').</summary>
    public virtual IEnumerable<string> SearchNames => new[] { Info.Name };
}
