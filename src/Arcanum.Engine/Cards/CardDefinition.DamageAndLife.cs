// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;

namespace Arcanum.Engine.Cards;

/// <summary>
/// "If a [matching] source you control would deal damage to a permanent or player, it deals that much damage plus
/// <paramref name="Amount"/> to that permanent or player instead" (a replacement effect, rule 614.1a).
/// <paramref name="Sources"/> is judged with the permanent that has this ability as the source ("another red source").
/// </summary>
public sealed record DamageBonus(ObjectFilter Sources, int Amount)
{
    /// <summary>Only noncombat damage ("would deal noncombat damage").</summary>
    public bool NoncombatOnly { get; init; }

    /// <summary>Only damage to an opponent of the bonus's controller or a permanent an opponent controls.</summary>
    public bool ToOpponentsOnly { get; init; }

    /// <summary>Only damage to an opponent (a player, not their permanents).</summary>
    public bool ToOpponentPlayersOnly { get; init; }

    /// <summary>Only while this condition holds for the permanent's controller ("Max speed — …").</summary>
    public Condition? While { get; init; }

    /// <summary>"Plus an amount of damage equal to the number of [kind] counters on this permanent" instead of <see cref="Amount"/>.</summary>
    public CounterKind? AmountCounters { get; init; }

    /// <summary>"Plus X, where X is [this permanent's power]": worked out as the damage is dealt.</summary>
    public Quantity? AmountFrom { get; init; }
}

/// <summary>
/// "If a [matching] source would deal damage to you, prevent <paramref name="Amount"/> of that damage" (a prevention effect,
/// rule 615): applies once to each source's damage in each damage event.
/// </summary>
public sealed record DamageToYouReduction(ObjectFilter Sources, int Amount)
{
    /// <summary>"… to you and permanents you control" / "to a planeswalker you control": which of your permanents it covers too (null: none).</summary>
    public ObjectFilter? ToYourPermanents { get; init; }

    /// <summary>With <see cref="ToYourPermanents"/>: only damage to those permanents, not to you.</summary>
    public bool NotToYou { get; init; }

    /// <summary>"During your turn, prevent …": only while this holds.</summary>
    public Condition? While { get; init; }

    /// <summary>"Prevent that damage. [Effects] for each 1 damage prevented this way": the amount prevented is the event's amount.</summary>
    public IReadOnlyList<Effect>? Then { get; init; }
}

public sealed partial record CardDefinition
{
    /// <summary>Damage replacement effects of this permanent that add to damage its controller's sources deal.</summary>
    public IReadOnlyList<DamageBonus>? DamageBonuses { get; init; }

    /// <summary>
    /// "During your turn, as long as you haven't activated an exhaust ability this turn, you may activate exhaust abilities as though they
    /// haven't been activated."
    /// </summary>
    public bool ExhaustAsThoughNotActivated { get; init; }

    /// <summary>"If you would draw a card, draw two cards instead" (a replacement effect of its controller's draws).</summary>
    public bool DrawTwoInstead { get; init; }

    /// <summary>"… instead you draw two cards and you lose 1 life": the life lost with <see cref="DrawTwoInstead"/>.</summary>
    public int DrawTwoInsteadLoseLife { get; init; }

    /// <summary>
    /// "If you would draw a card, you may instead choose land or nonland and reveal cards from the top of your library until you
    /// reveal a card of the chosen kind. Put that card into your hand and the rest on the bottom of your library in a random order."
    /// </summary>
    public bool DrawRevealKindInstead { get; init; }

    /// <summary>"Players play with the top card of their libraries revealed."</summary>
    public bool PlayersPlayWithTopCardRevealed { get; init; }

    /// <summary>
    /// "If you would draw a card[ while your library has no cards in it], [you may] [effects] instead": a replacement of each of
    /// its controller's draws (see <see cref="DrawInsteadOptional"/>, <see cref="DrawInsteadEmptyLibraryOnly"/>).
    /// </summary>
    public IReadOnlyList<Effect>? DrawInstead { get; init; }

    /// <summary>"You may … instead": the player chooses whether this replacement applies.</summary>
    public bool DrawInsteadOptional { get; init; }

    /// <summary>"… while your library has no cards in it".</summary>
    public bool DrawInsteadEmptyLibraryOnly { get; init; }

    /// <summary>"If a player would draw a card, that player … instead": every player's draws, not only its controller's (the drawer is "you" for the effects).</summary>
    public bool DrawInsteadAnyPlayer { get; init; }

    /// <summary>How the replacement is offered ("put a study counter on it instead").</summary>
    public string? DrawInsteadText { get; init; }

    /// <summary>"As long as [condition], if you would draw a card, …": <see cref="DrawInstead"/> applies only while this holds.</summary>
    public Abilities.Condition? DrawInsteadWhile { get; init; }

    /// <summary>"The first time you would draw a card each turn except the first card you draw during each of your draw steps, you draw four cards instead."</summary>
    public bool FirstDrawEachTurnFourInstead { get; init; }

    /// <summary>The condition <see cref="DrawTwoInstead"/> applies under (null: always), e.g. "Max speed — …".</summary>
    public Condition? DrawTwoInsteadWhile { get; init; }

    /// <summary>Prevention effects of this permanent that reduce damage dealt to its controller.</summary>
    public IReadOnlyList<DamageToYouReduction>? DamageToYouReductions { get; init; }
}
