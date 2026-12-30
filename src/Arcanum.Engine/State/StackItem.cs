// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;

namespace Arcanum.Engine.State;

/// <summary>A chosen target plus the version of the object when it was chosen (a changed version is illegal).</summary>
public readonly record struct ChosenTarget(Target Target, int Version);

/// <summary>An object on the stack: a spell or an activated/triggered ability.</summary>
public abstract record StackItem(PlayerId Controller, IReadOnlyList<ChosenTarget> Targets)
{
    /// <summary>Identifies the object on the stack (abilities can be targeted by it).</summary>
    public int Id { get; init; }

    /// <summary>The value chosen for X.</summary>
    public int X { get; init; }

    /// <summary>
    /// How damage or counters are divided among the targets (rule 601.2d), by target index; announced as it's cast or put on
    /// the stack (null: nothing divided).
    /// </summary>
    public IReadOnlyList<int>? Division { get; init; }

    /// <summary>The kicker cost was paid.</summary>
    public bool Kicked { get; init; }

    /// <summary>The buyback cost was paid: the spell goes to its owner's hand as it resolves (rule 702.27a).</summary>
    public bool BuybackPaid { get; init; }

    /// <summary>Permanents sacrificed to pay its costs (for "the sacrificed creature's toughness").</summary>
    public IReadOnlyList<CardId> SacrificedForCost { get; init; } = Array.Empty<CardId>();

    /// <summary>Cards discarded to pay its costs (for "if the discarded card was a creature card").</summary>
    public IReadOnlyList<CardId> DiscardedForCost { get; init; } = Array.Empty<CardId>();

    /// <summary>Cards exiled from a graveyard to pay its costs ("the exiled cards").</summary>
    public IReadOnlyList<CardId> ExiledForCost { get; init; } = Array.Empty<CardId>();

    /// <summary>The mana value of the card revealed from hand to pay its costs ("the revealed card's mana value").</summary>
    public int RevealedForCostManaValue { get; init; }

    /// <summary>The power of the card revealed from hand to pay its costs.</summary>
    public int RevealedForCostPower { get; init; }

    /// <summary>Permanents tapped to pay its costs, with the object version they had ("the tapped creature's power").</summary>
    public IReadOnlyList<(CardId Card, int Version)> TappedForCost { get; init; } = Array.Empty<(CardId, int)>();

    /// <summary>The Equipment unattached to pay its cost.</summary>
    public IReadOnlyList<(CardId Card, int Version)> UnattachedForCost { get; init; } = Array.Empty<(CardId, int)>();

    /// <summary>Permanents returned to their owner's hand to pay its costs, with the object version they had on the battlefield.</summary>
    public IReadOnlyList<(CardId Card, int Version)> ReturnedForCost { get; init; } = Array.Empty<(CardId, int)>();

    /// <summary>The card the spell is, or the source of the ability.</summary>
    public abstract CardId SourceCard { get; }
}

public sealed record SpellOnStack(CardId Card, PlayerId Controller, IReadOnlyList<ChosenTarget>? ChosenTargets = null)
    : StackItem(Controller, ChosenTargets ?? Array.Empty<ChosenTarget>())
{
    public override CardId SourceCard => Card;

    /// <summary>The spell's ability narrowed to the chosen modes (null: the card's own).</summary>
    public AbilityDefinition? Ability { get; init; }

    /// <summary>Cast with flashback: exiled instead of going anywhere else when it leaves the stack.</summary>
    public bool Flashback { get; init; }

    /// <summary>The opponent the caster promised the gift to.</summary>
    public PlayerId? GiftTo { get; init; }

    /// <summary>Times its multikicker cost was paid (rule 702.33c).</summary>
    public int KickCount { get; init; }

    /// <summary>Times its squad cost was paid (rule 702.157).</summary>
    public int SquadCount { get; init; }

    /// <summary>Cast for its dash cost (rule 702.109).</summary>
    public bool Dashed { get; init; }

    /// <summary>Its warp cost was paid (rule 702.185).</summary>
    public bool Warped { get; init; }

    /// <summary>
    /// Cast for its sneak cost: what the returned unblocked attacker was attacking. A permanent enters tapped, and a creature
    /// enters attacking that player or planeswalker.
    /// </summary>
    public (Core.PlayerId Defender, Core.CardId? Planeswalker)? SneakAttack { get; init; }

    /// <summary>Its blitz cost was paid (rule 702.152); a copy copies that (707.10).</summary>
    public bool Blitzed { get; init; }
    /// <summary>Cast for its evoke cost (rule 702.74a).</summary>
    public bool Evoked { get; init; }
    /// <summary>Cast using web-slinging (rule 702.188a), and the mana value of the creature returned to pay for it.</summary>
    public bool WebSlung { get; init; }
    public int WebSlungReturnedManaValue { get; init; }
    /// <summary>Compleated (rule 702.150a): the loyalty counters fewer it enters with.</summary>
    public int CompleatedFewer { get; init; }

    /// <summary>Cast for its impending cost (rule 702.176a).</summary>
    public bool Impended { get; init; }

    /// <summary>Cast with escape (rule 702.138): the permanent it becomes "escaped".</summary>
    public bool Escaped { get; init; }

    /// <summary>Cast for a prowl cost (rule 702.76).</summary>
    public bool Prowled { get; init; }

    /// <summary>Cast for its spectacle cost (rule 702.137).</summary>
    public bool SpectaclePaid { get; init; }

    /// <summary>Instances of riot the spell gained ("if that mana is spent on a creature spell, it gains riot").</summary>
    public int GainedRiot { get; init; }

    /// <summary>It was cast from its player's library.</summary>
    public bool CastFromLibrary { get; init; }

    /// <summary>Which kicker costs were paid: 1 the first, 2 the second (<see cref="Cards.CardDefinition.Kicker2"/>), 3 both.</summary>
    public int KickedWith { get; init; }

    /// <summary>Its offspring cost was paid (rule 702.175a).</summary>
    public bool OffspringPaid { get; init; }

    /// <summary>How many gained offspring abilities had their cost paid ("creature spells you cast gain offspring {2}").</summary>
    public int GrantedOffspringPaid { get; init; }
}

public sealed record AbilityOnStack(CardId Source, AbilityDefinition Ability, PlayerId Controller, IReadOnlyList<ChosenTarget> ChosenTargets)
    : StackItem(Controller, ChosenTargets)
{
    public override CardId SourceCard => Source;

    /// <summary>For a triggered ability: what the trigger event was about.</summary>
    public TriggerInfo? Trigger { get; init; }

    /// <summary>The result of a die rolled to pay its cost.</summary>
    public int? Rolled { get; init; }

    /// <summary>
    /// The source's object version when the ability triggered or was activated: "return it" works only on that same
    /// object (a card that changed zones since then is a new object, rule 400.7).
    /// </summary>
    public int? SourceVersion { get; init; }

    /// <summary>For an activated ability: its index among its source's abilities.</summary>
    public int? AbilityIndex { get; init; }

    /// <summary>For an activated ability: how much of the mana spent to activate it was from Treasures.</summary>
    public int TreasureManaSpent { get; init; }

    /// <summary>For ninjutsu: what the returned attacker was attacking (the ninja enters attacking it).</summary>
    public (Core.PlayerId Defender, Core.CardId? Planeswalker)? NinjutsuAttack { get; init; }

    /// <summary>
    /// How many times its source had transformed when it was put on the stack (for a delayed ability: when it was created).
    /// An ability of a permanent transforms it only if it hasn't transformed since (rule 701.27f).
    /// </summary>
    public int? SourceTransforms { get; init; }
}

/// <summary>What a trigger event was about: an object (with its version then), a player and an amount.</summary>
public sealed record TriggerInfo(CardId? Subject = null, int SubjectVersion = 0, PlayerId? Player = null, int Amount = 0)
{
    /// <summary>For counters put on a permanent: each kind put on it in the event ("those kinds of counters").</summary>
    public List<Abilities.CounterKind>? CounterKinds { get; init; }

    /// <summary>For "causes a triggered ability of that creature to trigger": that ability ("copy that ability").</summary>
    public Abilities.TriggeredAbility? CausedAbility { get; init; }

    /// <summary>
    /// For an attack trigger: the player the creature attacked when it was declared (the controller of the planeswalker it
    /// attacked), the "defending player" once the creature is no longer attacking (rule 508.5).
    /// </summary>
    public PlayerId? Defender { get; init; }

    /// <summary>For "whenever a creature attacks": the planeswalker it attacked when the trigger happened, if any.</summary>
    public CardId? AttackedPlaneswalker { get; init; }

    /// <summary>For a "one or more" (batched) trigger: every object of the event, as the objects they are now ("one of them").</summary>
    public List<(CardId Card, int Version)>? Batch { get; init; }

    /// <summary>For a trigger about several players at once ("those opponents").</summary>
    public List<PlayerId>? Players { get; init; }

    /// <summary>For a reflexive ability: the cards the effect that created it found ("one of them").</summary>
    public IReadOnlyList<CardId>? Found { get; init; }

    /// <summary>For a cast trigger: the mana spent to cast the spell ("if at least four mana was spent to cast it"), as it was cast.</summary>
    public int? SpellManaSpent { get; init; }

    /// <summary>"When you cast this spell": the spell's X, remembered if the spell leaves the stack before the trigger resolves.</summary>
    public int? SpellX { get; init; }

    /// <summary>For "when you spend this mana to activate an ability, copy that ability": that ability, as it was put on the stack.</summary>
    public AbilityOnStack? AbilityObject { get; init; }

    /// <summary>For "whenever players finish voting": every vote cast, in order (voter, choice).</summary>
    public IReadOnlyList<(PlayerId Voter, string Choice)>? Votes { get; init; }

    /// <summary>For "whenever an Aura becomes attached to …": that Aura, as the object it was then.</summary>
    public (CardId Card, int Version)? Attachment { get; init; }
}
