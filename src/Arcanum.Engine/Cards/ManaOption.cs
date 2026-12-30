// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Mana;

namespace Arcanum.Engine.Cards;

/// <summary>
/// One mana ability of a permanent: "{T}: Add [Amount] mana of one of [Types]". Mana from it may be restricted to
/// spells matching <see cref="OnlyFor"/> (and, with <see cref="AbilitiesToo"/>, abilities of sources matching it).
/// </summary>
public sealed record ManaOption(IReadOnlyList<ManaType> Types, int Amount = 1, ObjectFilter? OnlyFor = null, bool AbilitiesToo = false)
{
    /// <summary>Adds one mana of each of <see cref="Types"/> at once instead of <see cref="Amount"/> mana of one type.</summary>
    public bool OneOfEach { get; init; }

    /// <summary>"You may activate each of those abilities only once each turn": used at most once a turn (Card.ManaOptionsUsedThisTurn).</summary>
    public bool OncePerTurn { get; init; }

    /// <summary>The source's additional {R}/{G}/{B} for being tapped for mana is already among <see cref="Types"/> (Card.ManaOptions).</summary>
    public bool ExtrasIncluded { get; init; }

    /// <summary>"Add two mana in any combination of {U}, {B}, and/or {R}": each of the <see cref="Amount"/> mana is chosen among <see cref="Types"/>.</summary>
    public bool Combination { get; init; }

    /// <summary>Every combination it can add (for a <see cref="Combination"/> ability), as sorted lists of types.</summary>
    public IEnumerable<IReadOnlyList<ManaType>> Combinations()
    {
        var types = Types.Distinct().OrderBy(t => t).ToList();
        IEnumerable<List<ManaType>> From(int start, int left) =>
            left == 0 ? new[] { new List<ManaType>() }
            : Enumerable.Range(start, types.Count - start).SelectMany(i => From(i, left - 1).Select(rest => rest.Prepend(types[i]).ToList()));
        return From(0, Amount);
    }

    /// <summary>The most combinations offered as a list; past it the player says how much of each type.</summary>
    public const int MostListedCombinations = 60;

    /// <summary>How many <see cref="Combinations"/> there are, without making them.</summary>
    public double CombinationCount
    {
        get
        {
            double count = 1;
            int types = Types.Distinct().Count();
            for (int i = 1; i < types; i++) count = count * (Amount + i) / i;
            return count;
        }
    }

    /// <summary>
    /// The combinations that matter to pay <paramref name="cost"/>, in the order of <see cref="Combinations"/>: only the first of those
    /// that leave the same to pay. A type past its symbols in the cost is as good as any other, so the mana with no symbol to pay is all of
    /// one type. (30 mana of five colors has 46,376 combinations; for a cost of {4}{G}{G} three of them matter.)
    /// </summary>
    public IEnumerable<IReadOnlyList<ManaType>> CombinationsFor(ManaCost cost)
    {
        var types = Types.Distinct().OrderBy(t => t).ToList();
        var needed = types.Select(t => cost.Pips.Count(p => p == t)).ToList();
        IEnumerable<List<ManaType>> From(int index, int left, bool spare)
        {
            if (index == types.Count) return left == 0 ? new[] { new List<ManaType>() } : Array.Empty<List<ManaType>>();
            // Most of this type first (the order of Combinations). Past its symbols it takes the spare mana, if no earlier type could have.
            int most = spare ? Math.Min(left, needed[index]) : left;
            return Enumerable.Range(0, most + 1).Select(i => most - i).SelectMany(n => From(index + 1, left - n, spare || n >= needed[index])
                .Select(rest => Enumerable.Repeat(types[index], n).Concat(rest).ToList()));
        }
        return From(0, Amount, false);
    }

    /// <summary>Besides the spells it may pay for, it may pay for foretelling a card from hand.</summary>
    public bool ForForetell { get; init; }

    /// <summary>Besides the spells it may pay for, it may pay for gaining a Class level.</summary>
    public bool ForClassLevels { get; init; }

    /// <summary>"… or pay a cost that contains {C}" (besides the spells of <see cref="OnlyFor"/>).</summary>
    public bool ForColorlessCosts { get; init; }

    /// <summary>Life paid to activate it ("{T}, Pay 1 life: Add {B} or {R}").</summary>
    public int LifeCost { get; init; }

    /// <summary>What happens when its mana is spent (this ability only; otherwise the card's own rider).</summary>
    public Abilities.ManaRider Rider { get; init; }

    /// <summary>Its types are the colors among permanents its controller controls ("for each color among permanents you control").</summary>
    public bool ColorsAmongYourPermanents { get; init; }

    /// <summary>With <see cref="ColorsAmongYourPermanents"/>: only among the permanents matching this ("among legendary creatures and planeswalkers you control").</summary>
    public Abilities.ObjectFilter? ColorsAmongMatching { get; init; }

    /// <summary>Its types are the colors among legendary creature cards in its controller's graveyard.</summary>
    public bool ColorsAmongLegendaryCreatureCardsInGraveyard { get; init; }

    /// <summary>Its types are the colors of the cards in its controller's graveyard ("choose a color of a card in your graveyard").</summary>
    public bool ColorsAmongGraveyardCards { get; init; }

    /// <summary>Its types are the colors of the cards exiled with this permanent ("any of the exiled card's colors", imprint).</summary>
    public bool ColorsAmongExiledWithThis { get; init; }

    /// <summary>Its types are the colors in its controller's commander's color identity (none without a commander, rule 903.4f).</summary>
    public bool CommanderIdentity { get; init; }

    /// <summary>Its types are the colors a land an opponent controls could produce ("Exotic"-style lands).</summary>
    public bool ColorsOpponentsLandsCouldProduce { get; init; }

    /// <summary>Its types are the types (colorless included) a land its controller controls could produce.</summary>
    public bool TypesYourLandsCouldProduce { get; init; }

    /// <summary>With <see cref="TypesYourLandsCouldProduce"/>: only among your lands with this subtype ("any type that a Gate you control could produce").</summary>
    public string? OfYourLandsWithSubtype { get; init; }

    /// <summary>Its types are the colors a basic land its controller controls could produce.</summary>
    public bool ColorsYourBasicLandsCouldProduce { get; init; }

    /// <summary>"This land deals 1 damage to you": damage its source deals to its controller when activated.</summary>
    public int DamageToController { get; init; }

    /// <summary>"Each player loses 1 life": life each player loses when it is activated.</summary>
    public int EachPlayerLosesLife { get; init; }

    /// <summary>"You gain 1 life": life its controller gains when it is activated.</summary>
    public int GainLife { get; init; }

    /// <summary>"If you control a [filter], you gain 2 life": <see cref="GainLife"/> only while the condition holds as the mana is made.</summary>
    public Abilities.Condition? GainLifeIf { get; init; }

    /// <summary>The ability adds mana only while this holds ("if it has a luck counter on it, instead …").</summary>
    public Abilities.Condition? While { get; init; }

    /// <summary>
    /// "{T}, Remove any number of [kind] counters from this: Add [type] for each counter removed this way": removing the counters is
    /// part of the cost (rule 605.1a still makes it a mana ability). <see cref="Amount"/> is how many it has now, the most it can add.
    /// </summary>
    public Abilities.CounterKind? RemovesCounters { get; init; }

    /// <summary>"{T}: Add {C}. Put a point counter on this artifact": a counter its source gets as part of the mana ability.</summary>
    public Abilities.CounterKind? AddsCounter { get; init; }

    /// <summary>"Spend this mana only to cast an Equipment spell or activate an equip ability": besides <see cref="OnlyFor"/> spells, equip abilities only.</summary>
    public bool EquipOnly { get; init; }

    /// <summary>"Spend this mana only to activate power-up abilities".</summary>
    public bool PowerUpOnly { get; init; }

    /// <summary>"Spend this mana only to activate abilities of [filter] sources": no spells, only abilities of <see cref="OnlyFor"/> sources.</summary>
    public bool AbilitiesOnly { get; init; }

    /// <summary>"Spend this mana only to cast an artifact spell or to activate an ability": besides <see cref="OnlyFor"/> spells, any activated ability.</summary>
    public bool AnyAbility { get; init; }

    /// <summary>"…, unlock a door, or turn a permanent face up": besides <see cref="OnlyFor"/> spells, it may pay to unlock doors.</summary>
    public bool ForUnlock { get; init; }

    /// <summary>"Spend this mana only to turn permanents face up": besides <see cref="OnlyFor"/> spells (<see cref="Abilities.ObjectFilter.Nothing"/>: none), it may pay for that.</summary>
    public bool ForFaceUp { get; init; }

    /// <summary>"…, pay a mana cost to turn a manifested creature face up, or pay a morph cost": it may pay those (not disguise or cloak costs).</summary>
    public bool ForMorph { get; init; }

    /// <summary>"{T}, Exile this artifact: Add {U}": exiling its source is part of the cost.</summary>
    public bool ExileSelf { get; init; }

    /// <summary>"{T}, Sacrifice this creature: Add three mana of any one color": sacrificing its source is part of the cost.</summary>
    public bool SacrificeSelf { get; init; }

    /// <summary>"… When you next cast an instant or sorcery spell this turn, copy that spell": the delayed ability it creates as it resolves.</summary>
    public bool CopyNextInstantOrSorcery { get; init; }

    /// <summary>"This mana can't be spent to pay generic mana costs."</summary>
    public bool CantPayGeneric { get; init; }

    /// <summary>"Spend this mana only on costs that contain {X}".</summary>
    public bool XCostsOnly { get; init; }

    /// <summary>"… When you next cast a [filter] spell this turn, [ability]": the delayed ability its activation creates (the spell is what it is about).</summary>
    public (Abilities.ObjectFilter Spells, Abilities.TriggeredAbility Ability)? WhenNextCast { get; init; }

    /// <summary>"Three times as much of that mana" for a <see cref="OneOfEach"/> or <see cref="Combination"/> ability: its mana, this many times over.</summary>
    /// <summary>Its type is the color chosen as its permanent entered ("Add two mana of the chosen color"); none before a choice.</summary>
    public bool ChosenColorMana { get; init; }

    /// <summary>"Each opponent gains 1 life": life each opponent of its controller gains when it is activated.</summary>
    public int OpponentsGainLife { get; init; }

    public int Times { get; init; } = 1;

    /// <summary>How many mana one activation adds.</summary>
    public int Produces => OneOfEach ? Types.Count * Times : Combination ? Amount * Times : Amount;
}
