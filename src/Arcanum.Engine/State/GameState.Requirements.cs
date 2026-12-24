// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;

namespace Arcanum.Engine.State;

/// <summary>
/// "[Creature] attacks [planeswalker] during its controller's next turn if able": the creature and the planeswalker as the
/// objects they were, and the player whose next turn it is. <see cref="ActiveTurn"/> is that turn once it has begun.
/// </summary>
public sealed record AttackPlaneswalkerRequirement(CardId Card, int Version, CardId Planeswalker, int PlaneswalkerVersion, PlayerId Player)
{
    public int? ActiveTurn { get; set; }
}

/// <summary>Every creature the player controls attacks that planeswalker during their next turn if able (<see cref="ActiveTurn"/> once it has begun).</summary>
public sealed record AllAttackPlaneswalkerRequirement(CardId Planeswalker, int PlaneswalkerVersion, PlayerId Player)
{
    public int? ActiveTurn { get; set; }
}

public sealed partial class GameState
{
    /// <summary>"You choose which creatures block this combat and how those creatures block": who chooses, the combat and the source. Unlike
    /// <see cref="BlocksChosenThisTurn"/>, nothing has to block.</summary>
    public List<(PlayerId Chooser, int Combat, CardId Source)> BlocksChosenThisCombat { get; } = new();

    /// <summary>Requirements to attack a given planeswalker during a player's next turn.</summary>
    public List<AttackPlaneswalkerRequirement> AttackPlaneswalkerRequirements { get; } = new();

    /// <summary>"During target opponent's next turn, creatures that player controls attack [this planeswalker] if able": every creature, later ones too.</summary>
    public List<AllAttackPlaneswalkerRequirement> AllAttackPlaneswalkerRequirements { get; } = new();

    /// <summary>"Activated abilities of sources with the chosen name can't be activated": those names, kept up to date with the continuous effects.</summary>
    public List<string> NamesThatCantActivate { get; } = new();

    /// <summary>"Players can't pay life or sacrifice nonland permanents to cast spells or activate abilities" (worked out again with the continuous effects).</summary>
    public bool CostsCantTakeLifeOrNonlands { get; set; }

    /// <summary>"Creatures can't be blocked this turn": what it applies to (rule 611.2c: creatures that arrive later too), with the effect's controller.</summary>
    public List<(Abilities.ObjectFilter Filter, PlayerId Controller, int Turn)> CantBeBlockedThisTurn { get; } = new();

    /// <summary>Whether the object has that name (either half of a split card).</summary>
    private static bool HasName(Card card, string name) =>
        string.Equals(card.Name, name, StringComparison.OrdinalIgnoreCase)
        || (card.PrintedDefinition.SplitHalves?.Any(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase)) ?? false);
}
