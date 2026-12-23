// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Cards;

/// <summary>A rarity printings have, as the card data writes it ("rare").</summary>
/// <param name="Short">What stands for it in a search ("r").</param>
/// <param name="Ranked">Whether it is higher than the ranked ones before it, so a search can compare it (<c>r&gt;=rare</c>).</param>
/// <param name="Color">The color of its letter in the filters ("rrggbb"; null: plain).</param>
public sealed record Rarity(string Id, string Short, bool Ranked = true, string? Color = null, string? Name = null);

/// <summary>
/// What a game adds to the card search language (<see cref="CardSearch"/>): the terms about its own facts. The terms
/// about names, printings, prices and legality are the same in every game.
/// </summary>
public interface ICardSearchLanguage
{
    /// <summary>
    /// The term for one of the game's keywords (<c>t:goblin</c>: key "t", operator ":"), or null when it isn't one.
    /// A value it can't use is a <see cref="SearchTermException"/>.
    /// </summary>
    /// <param name="key">The keyword, in lower case.</param>
    /// <param name="op">":", "=", "!=", "&lt;", "&lt;=", "&gt;" or "&gt;=".</param>
    /// <param name="raw">The value as typed, quotes included (<see cref="CardTerm.Unquote"/>).</param>
    CardTerm? Keyword(string key, string op, string raw);

    /// <summary>The test of an <c>is:</c> value of the game's own, in lower case; null when it isn't one.</summary>
    CardTerm? Is(string value);

    /// <summary>Whether an <c>is:</c> value is one only the module's search tags decide: without them the game knows it exists, not its cards.</summary>
    bool LacksData(string value);

    /// <summary>The card's numbers a number term may compare with ("prints&gt;pow"), by name.</summary>
    IReadOnlyDictionary<string, Func<CardListing, double?>> Numbers { get; }

    /// <summary>The orders of the game's own (<c>order:mv</c>), by name.</summary>
    IReadOnlyDictionary<string, Func<CardListing, IComparable>> Orders { get; }

    /// <summary>The rarities printings have, lowest first.</summary>
    IReadOnlyList<Rarity> Rarities { get; }

    /// <summary>The game's keywords explained, a line for each few, for the search box's help; the ones every game has are explained by the box.</summary>
    string Help => "";
}
