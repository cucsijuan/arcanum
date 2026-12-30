// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Mana;

namespace Arcanum.Engine.Cards;

/// <summary>The deck condition of a companion ability ("Companion — [condition]", rule 702.139a): everything set here must hold.</summary>
public sealed record CompanionCondition
{
    /// <summary>"No card in your starting deck has more than one of the same mana symbol in its mana cost."</summary>
    public bool NoRepeatedManaSymbols { get; init; }

    /// <summary>The cards of the deck the rest is about ("each nonland card …"); null for every card.</summary>
    public CompanionCards? Among { get; init; }

    /// <summary>What each of those cards must be.</summary>
    public CompanionCards? Each { get; init; }

    /// <summary>"Each [such] card in your starting deck has a different name."</summary>
    public bool DifferentNames { get; init; }

    /// <summary>"Each [such] card in your starting deck shares a card type": one card type they all have.</summary>
    public bool ShareCardType { get; init; }

    /// <summary>"Your starting deck contains at least twenty cards more than the minimum deck size."</summary>
    public int ExtraCards { get; init; }
}

/// <summary>Which cards of a deck, by their characteristics as cards outside a game (rule 109.2 doesn't apply: only what's printed counts).</summary>
public sealed record CompanionCards
{
    /// <summary>A card with any of these card types.</summary>
    public CardType Types { get; init; }

    /// <summary>A card with none of these card types.</summary>
    public CardType NotTypes { get; init; }

    /// <summary>A card with any of these subtypes.</summary>
    public IReadOnlyList<string>? Subtypes { get; init; }

    public int? MinManaValue { get; init; }
    public int? MaxManaValue { get; init; }

    /// <summary>"even" or "odd" (zero is even).</summary>
    public string? ManaValueParity { get; init; }

    /// <summary>A card with one or more activated abilities (mana abilities, loyalty abilities and those of keywords included).</summary>
    public bool HasActivatedAbility { get; init; }

    public bool Match(CardDefinition definition)
    {
        // Outside the game, a card has its front face's characteristics (rule 712.8a), and a split card both halves' (rule 709.4).
        var card = new State.Card(default, definition, default);
        int value = definition.SplitHalves is { Count: > 0 } halves ? halves.Sum(h => h.ManaCost.ManaValue) : definition.ManaCost.ManaValue;
        return (Types == CardType.None || (card.Types & Types) != 0)
            && (card.Types & NotTypes) == 0
            && (Subtypes is not { } subtypes || subtypes.Any(card.HasSubtype))
            && !(value < MinManaValue) && !(value > MaxManaValue)
            && (ManaValueParity is not { } parity || (value % 2 == 0 ? "even" : "odd") == parity)
            && (!HasActivatedAbility || definition.Abilities.Any(a => a is Abilities.ActivatedAbility) || card.PrintedManaOptions().Any());
    }
}

/// <summary>Which lands tapped for mana give the bonus, and what it adds (<see cref="CardDefinition.LandManaBonus"/>).</summary>
public sealed record LandManaBonus(bool EnchantedLand, LandManaBonusKind Kind)
{
    /// <summary>"Whenever a player taps a Mountain, Forest, or Plains for mana": only lands with one of these types.</summary>
    public IReadOnlyList<string>? Subtypes { get; init; }
}

public enum LandManaBonusKind
{
    /// <summary>One mana of any color.</summary>
    AnyColor,
    /// <summary>Two mana in any combination of colors.</summary>
    TwoAnyColors,
    /// <summary>One mana of the permanent's chosen color.</summary>
    ChosenColor,
    /// <summary>"Whenever a basic land is tapped for mana of the chosen color": one more mana of that color (any player).</summary>
    ChosenColorFromBasic,
    /// <summary>One mana of any type the land produced, for a land with the same name as a card exiled with the permanent (any player).</summary>
    SameTypeFromNamesakeOfExiled,
    /// <summary>One mana of any type the land produced (any basic land, any player).</summary>
    SameTypeFromBasic,
    /// <summary>One mana of any type the land produced (any land, any player).</summary>
    SameTypeFromAnyLand,
    /// <summary>"Whenever you tap a land for mana, add one mana of any type that land produced."</summary>
    SameTypeFromYourLand,
}

public static class CompanionConditions
{
    /// <summary>Whether a starting deck (every one of its cards, copies and commanders included) fulfills the condition.</summary>
    /// <param name="minimumDeckSize">The fewest cards a deck can have in the game's format.</param>
    public static bool FulfilledBy(this CompanionCondition condition, IReadOnlyCollection<CardDefinition> startingDeck, int minimumDeckSize)
    {
        if (condition.NoRepeatedManaSymbols && startingDeck.Any(c => RepeatsASymbol(CardManaCost(c)))) return false;
        if (condition.ExtraCards > 0 && startingDeck.Count < minimumDeckSize + condition.ExtraCards) return false;
        var among = startingDeck.Where(c => condition.Among?.Match(c) != false).ToList();
        if (condition.Each is { } each && !among.All(each.Match)) return false;
        if (condition.DifferentNames && among.DistinctBy(c => c.Name).Count() != among.Count) return false;
        return !condition.ShareCardType || among.Count == 0 || among.Aggregate(~CardType.None, (types, c) => types & new State.Card(default, c, default).Types) != CardType.None;
    }

    /// <summary>
    /// A card's mana cost as a card in a deck: a split card's halves combined (rule 709.4); a double-faced card's front face, an
    /// adventurer card's main card (rules 712.8a, 715.4).
    /// </summary>
    private static IReadOnlyList<ManaCost> CardManaCost(CardDefinition card) =>
        card.SplitHalves is { Count: > 0 } halves ? halves.Select(h => h.ManaCost).ToList() : new[] { card.ManaCost };

    /// <summary>Whether the costs together hold one mana symbol more than once ({R}{R}, {X}{X}, {G/U}{G/U}); a generic {3} is one symbol.</summary>
    private static bool RepeatsASymbol(IReadOnlyList<ManaCost> costs)
    {
        var symbols = new List<string>();
        foreach (var cost in costs)
        {
            if (cost.Generic > 0) symbols.Add($"{{{cost.Generic}}}");
            symbols.AddRange(Enumerable.Repeat("{X}", cost.XCount));
            symbols.AddRange(cost.Pips.Select(p => $"{{{p.ToSymbol()}}}"));
            symbols.AddRange(cost.Hybrid.Select(h => h.ToString()));
            symbols.AddRange(cost.Phyrexian.Select(p => $"{{{p.ToSymbol()}/P}}"));
            symbols.AddRange(cost.MonoHybrid.Select(p => $"{{2/{p.ToSymbol()}}}"));
        }
        return symbols.Count != symbols.Distinct().Count();
    }
}
