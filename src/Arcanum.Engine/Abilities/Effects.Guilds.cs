// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;

namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Guilds.cs</c>, first needed by a block of guild cards (see "Guilds" in docs/card-scripts.md).</summary>
public abstract record GuildsEffect : Effect;

/// <summary>
/// "[Player] reveals the top N cards of their library, may put a [filter] card from among them onto the battlefield, then puts the rest into
/// their graveyard." Each player in turn order; the choice is that player's.
/// </summary>
public sealed record RevealTopMayPut(Quantity Count, ObjectFilter Filter, Subject Who) : GuildsEffect;

/// <summary>"If two creatures are put onto the battlefield this way, those creatures fight each other."</summary>
public sealed record EnteredFightEachOther : GuildsEffect;

/// <summary>"Return a [filter] card exiled with this to its owner's hand": the controller chooses it.</summary>
public sealed record ExiledWithThisToHand(ObjectFilter Filter) : GuildsEffect
{
    /// <summary>"Return up to X cards": as many as this at most, all at once (exactly one when null).</summary>
    public Quantity? UpTo { get; init; }
}

/// <summary>"This turn, each creature you control enters with N additional +1/+1 counters on it."</summary>
public sealed record YourCreaturesEnterWithCountersThisTurn(Quantity Count) : GuildsEffect;

/// <summary>The effects done once for each target still legal, that target being "target" ("for each opponent, … that player gains life equal to its power").</summary>
public sealed record ForEachTarget(IReadOnlyList<Effect> Effects) : GuildsEffect;

/// <summary>"[Players] reveal the top card of their library, lose life equal to that card's mana value, then put it into their hand."</summary>
public sealed record RevealTopLoseLifeToHand(Subject Who) : GuildsEffect;

/// <summary>"Shuffle [this] and [the targets] into their owners' libraries": all at once.</summary>
public sealed record ShuffleSelfAndTargetsIntoLibraries : GuildsEffect;

/// <summary>
/// "Search your library for N [filter] cards and reveal them. If you reveal N cards with different names, choose one of them at random and put
/// that card into your hand. Shuffle the rest into your library."
/// </summary>
public sealed record SearchRevealRandomToHand(ObjectFilter Filter, int Count) : GuildsEffect;

/// <summary>"[Players] sacrifice an artifact, a creature, an enchantment …": one for each filter, as many different permanents as they can, all at once.</summary>
public sealed record SacrificeOneOfEach(IReadOnlyList<ObjectFilter> Each, Subject Who) : GuildsEffect;

/// <summary>
/// About the spell the ability triggered on: "that player exiles it, then exiles cards from the top of their library until they exile a card that
/// shares a card type with it. That player may cast that card without paying its mana cost. Then they put all cards exiled with this on the
/// bottom of their library in a random order."
/// </summary>
public sealed record ExileForSharedTypeCastFree : GuildsEffect;

/// <summary>Evolve's effect (rule 702.100a): a +1/+1 counter on the source, which then "evolved" (rule 702.100b).</summary>
public sealed record EvolveSource : GuildsEffect;

/// <summary>
/// "Change the text of [permanent] by replacing all instances of one color word with another or one basic land type with another until end of
/// turn" (rule 612).
/// </summary>
public sealed record ChangeColorOrLandTypeText(Subject What) : GuildsEffect;

/// <summary>"[Creature] can't attack this combat."</summary>
public sealed record CantAttackThisCombat(Subject What) : GuildsEffect;

/// <summary>"[Creature] blocks this combat if able."</summary>
public sealed record BlocksThisCombat(Subject What) : GuildsEffect;
