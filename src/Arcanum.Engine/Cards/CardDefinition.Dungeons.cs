// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;

namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>The rooms of a dungeon card (rule 309).</summary>
    public DungeonPlan? Dungeon { get; init; }

    /// <summary>"If you would roll one or more dice, instead roll that many dice plus one and ignore the lowest roll."</summary>
    public bool RollsExtraDie { get; init; }

    /// <summary>"Room abilities of dungeons you own trigger an additional time."</summary>
    public bool RoomAbilitiesTriggerAgain { get; init; }

    /// <summary>"Each opponent can't venture into the dungeon more than once each turn."</summary>
    public bool OpponentsVentureOncePerTurn { get; init; }

    /// <summary>"… and may spend mana as though it were mana of any color" to cast a spell through that permission ({C} stays colorless).</summary>
    public bool CastExiledWithThisAnyColor { get; init; }

    /// <summary>"During each player's turn, that player may [play cards] from among cards exiled with this", whoever owns them.</summary>
    public bool CastExiledWithThisEachPlayer { get; init; }

    /// <summary>"As this enters, roll X d6. It enters with a number of +1/+1 counters on it equal to the total of those results."</summary>
    public (int Die, Quantity Count)? EntersRollingCounters { get; init; }

    /// <summary>"If a [filter] you control would die, exile it instead."</summary>
    public ObjectFilter? ExilesYourDying { get; init; }

    /// <summary>"The first spell you cast from exile each turn has cascade."</summary>
    public bool FirstExileSpellEachTurnHasCascade { get; init; }
}

/// <summary>A dungeon's rooms, the topmost one first (rule 309.4).</summary>
public sealed record DungeonPlan(IReadOnlyList<DungeonRoom> Rooms);

/// <summary>A room: its ability and the rooms its arrows lead to (none: the bottommost room).</summary>
public sealed record DungeonRoom(string Name, TriggeredAbility Ability, IReadOnlyList<int> LeadsTo);
