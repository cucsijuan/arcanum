// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;

namespace Arcanum.Engine.Abilities;

/// <summary>What kind of object or player a target must be.</summary>
public enum TargetKind
{
    /// <summary>"Any target": a creature, player or planeswalker (rule 115.4).</summary>
    Any,
    Creature,
    Player,
    Permanent,
    Artifact,
    Enchantment,
    Land,
    /// <summary>A spell on the stack.</summary>
    Spell,
    Planeswalker,
    /// <summary>"Target creature or planeswalker".</summary>
    CreatureOrPlaneswalker,
    /// <summary>"Target player or planeswalker".</summary>
    PlayerOrPlaneswalker,
    /// <summary>A spell or an activated/triggered ability on the stack (a filter applies to the spells).</summary>
    SpellOrAbility,
    /// <summary>An activated or triggered ability on the stack ("target activated or triggered ability you control").</summary>
    Ability,
    /// <summary>"Target spell or nonland permanent": a spell on the stack or a permanent.</summary>
    SpellOrPermanent,
    /// <summary>A spell or a creature permanent ("target spell or creature"; a filter applies to both).</summary>
    SpellOrCreature,
    /// <summary>"Target spell, nonland permanent, or card in a graveyard" (the filter applies to the spells and permanents; any graveyard card).</summary>
    SpellPermanentOrGraveyardCard,
    /// <summary>A card in a graveyard ("target creature card from your graveyard": controller filter = owner).</summary>
    GraveyardCard,
    /// <summary>A card in exile ("target creature card exiled with [this]": controller filter = owner).</summary>
    ExiledCard,
    /// <summary>A card in a graveyard or in exile ("target instant or sorcery card from your graveyard or exiled card with flashback you own").</summary>
    GraveyardOrExiledCard,
    /// <summary>"Target creatures from the battlefield and/or creature cards from graveyards" (a filter applies to both).</summary>
    CreatureOrGraveyardCreatureCard,
    /// <summary>"Target permanent or player".</summary>
    PermanentOrPlayer,
    /// <summary>"Target permanent or suspended card" (a suspended card is in exile with suspend and time counters, rule 702.62).</summary>
    PermanentOrSuspendedCard,
    /// <summary>"Target [filter] card in a graveyard or [filter] on the battlefield" (the filter applies to both).</summary>
    PermanentOrGraveyardCard,
}

/// <summary>Restriction on who controls the target ("target creature you control", "target opponent"...).</summary>
public enum ControllerFilter { Any, You, Opponent }

/// <summary>One target requirement of a spell or ability.</summary>
/// <param name="Filter">Further requirements ("artifact or enchantment", "with flying", "tapped"...); its controller is ignored.</param>
/// <param name="Optional">"Up to one target ...": the player may choose no object (<see cref="Target.None"/>).</param>
public sealed record TargetSpec(TargetKind Kind, ControllerFilter Controller = ControllerFilter.Any, ObjectFilter? Filter = null, bool Optional = false)
{
    /// <summary>"Any number of target ..." (only as the last requirement): the player picks as many different ones as they like (at least one unless optional).</summary>
    public bool AnyNumber { get; init; }

    /// <summary>
    /// Which "target" word of the text this requirement belongs to, when others are written the same way ("target creature gets +3/+0. Target
    /// creature gets +0/+3"; another mode; the other half of a fused spell): only requirements of one word need different objects (rule 115.3).
    /// </summary>
    public int Word { get; init; }

    /// <summary>The rule between this mode's targets (a mode's own "targetRule"), from <see cref="ModeStart"/> on.</summary>
    public TargetRule ModeRule { get; init; }

    /// <summary>"Any number of target nonland permanents with total mana value 6 or less": the targets chosen for specs with this limit add up to it at most.</summary>
    public int? TotalManaValueAtMost { get; init; }

    /// <summary>The same with X ("with total mana value X or less"): the X announced, or the X the permanent was cast with (rule 107.3m).</summary>
    public bool TotalManaValueAtMostX { get; init; }
    public int ModeStart { get; init; }

    /// <summary>The chosen object must be attached to the target chosen for requirement N ("Equipment attached to that creature").</summary>
    public int? AttachedToTarget { get; init; }

    /// <summary>For stack objects: only ones with a single target.</summary>
    public bool SingleTargetOnly { get; init; }

    /// <summary>For spells: only ones that target only a single permanent or player (one object, however many times targeted).</summary>
    public bool SinglePermanentOrPlayerTargetOnly { get; init; }

    /// <summary>For abilities on the stack: only activated ones ("counter target activated ability").</summary>
    public bool ActivatedAbilitiesOnly { get; init; }

    /// <summary>For abilities on the stack: only triggered ones ("counter target triggered ability or colorless spell").</summary>
    public bool TriggeredAbilitiesOnly { get; init; }

    /// <summary>"Target loyalty ability": only activated loyalty abilities (rule 606.3).</summary>
    public bool LoyaltyAbilitiesOnly { get; init; }

    /// <summary>A spell or ability "that targets you or a creature you control" (the controller of the ability choosing).</summary>
    public bool TargetsYouOrYourCreature { get; init; }

    /// <summary>The controller must be the player the trigger event was about ("that player controls").</summary>
    public bool ControlledByTriggeredPlayer { get; init; }

    /// <summary>"Another target player": not the player the trigger is about (the spell's caster).</summary>
    public bool NotTriggeredPlayer { get; init; }

    /// <summary>"Target player who … is their opponent": an opponent of the player the trigger is about (for a permanent: its controller is one).</summary>
    public bool OpponentOfTriggeredPlayer { get; init; }

    /// <summary>"Target permanent or opponent": the player choices are only the controller's opponents.</summary>
    public bool PlayerMustBeOpponent { get; init; }

    /// <summary>"Target player who has more cards in hand than they do": than the player the trigger is about.</summary>
    public bool MoreCardsInHandThanTriggeredPlayer { get; init; }

    /// <summary>"Target player who was dealt combat damage by [this] this turn".</summary>
    public bool CombatDamagedBySourceThisTurn { get; init; }

    /// <summary>"Target player who lost life this turn".</summary>
    public bool LostLifeThisTurn { get; init; }

    /// <summary>Only the player whose turn it is ("target opponent whose turn it is").</summary>
    public bool ActivePlayerOnly { get; init; }

    /// <summary>"Target creature that's attacking that player": attacking the player the trigger is about (not a planeswalker).</summary>
    public bool AttackingTriggeredPlayer { get; init; }

    /// <summary>The controller must be the player the creature a trigger is about is attacking ("defending player controls").</summary>
    public bool ControlledByDefendingPlayer { get; init; }

    /// <summary>"Target creature of an opponent's choice": an opponent (one you choose) picks this target, after your own targets.</summary>
    public bool ChosenByOpponent { get; init; }

    /// <summary>
    /// "For each player, choose target [permanent] that player controls": the requirement becomes one for each player who has a legal
    /// choice (<see cref="OnlyControlledBy"/>), worked out as the ability is put on the stack.
    /// </summary>
    public bool PerPlayer { get; init; }

    /// <summary>A target the spell has only if a gift was promised as it was cast ("if the gift was promised, return target …").</summary>
    public bool OnlyIfGiftPromised { get; init; }

    /// <summary>A target the spell has only if its optional additional cost was paid ("If this spell was bargained, target land you control …").</summary>
    public bool OnlyIfAdditionalCostPaid { get; init; }

    /// <summary>"If this spell was kicked, it deals 5 damage to target player": the spell has this target only if it was kicked (rule 601.2c).</summary>
    public bool OnlyIfKicked { get; init; }

    /// <summary>The target exists only if the spell wasn't kicked ("If this spell was kicked, instead choose target creature").</summary>
    public bool OnlyIfNotKicked { get; init; }

    /// <summary>"If you cast this spell during your main phase, you may [also target] …": the target exists only then.</summary>
    public bool OnlyIfCastDuringYourMainPhase { get; init; }

    /// <summary>A target the spell has only when the gift wasn't promised ("Counter target creature spell. If the gift was promised, instead counter target spell.").</summary>
    public bool OnlyIfGiftNotPromised { get; init; }

    /// <summary>The controller must be this player (set when a <see cref="PerPlayer"/> requirement is split up).</summary>
    public PlayerId? OnlyControlledBy { get; init; }

    /// <summary>Text shown when choosing; set by card scripts so the player sees the printed wording.</summary>
    public string? Text { get; init; }

    /// <summary>"Up to X target …": this requirement is repeated X times (worked out as the ability is put on the stack), all optional and different.</summary>
    public Quantity? RepeatFrom { get; init; }

    /// <summary>"Each of X target …": with <see cref="RepeatFrom"/>, exactly that many (not "up to").</summary>
    public bool RepeatExactly { get; init; }

    /// <summary>"Target cards from their graveyard": cards owned by the player chosen for this earlier target (its index).</summary>
    public int? OwnedByTarget { get; init; }

    /// <summary>"Up to one target creature they control": controlled by the player chosen as the target at this index.</summary>
    public int? ControlledByPlayerTarget { get; init; }

    /// <summary>"Target … chosen at random": the target is picked at random among the legal ones.</summary>
    public bool ChosenAtRandom { get; init; }

    public string Describe()
    {
        if (Text is not null) return Text;
        if (Kind == TargetKind.GraveyardCard) return Controller == ControllerFilter.You ? "target card in your graveyard" : "target card in a graveyard";
        if (Kind == TargetKind.Any) return "any target";
        if (Kind == TargetKind.CreatureOrPlaneswalker) return Controller == ControllerFilter.Opponent ? "target creature or planeswalker an opponent controls" : "target creature or planeswalker";
        if (Kind == TargetKind.PlayerOrPlaneswalker) return "target player or planeswalker";
        if (Kind == TargetKind.PermanentOrPlayer) return "target permanent or player";
        if (Kind == TargetKind.Player && Controller == ControllerFilter.Opponent) return "target opponent";
        var noun = Kind.ToString().ToLowerInvariant();
        return Controller switch
        {
            ControllerFilter.You => $"target {noun} you control",
            ControllerFilter.Opponent => $"target {noun} an opponent controls",
            _ => $"target {noun}",
        };
    }
}

/// <summary>A chosen target: a card (permanent or spell) or a player.</summary>
public readonly record struct Target(CardId? Card, PlayerId? Player, int? StackObject = null)
{
    public static Target Of(CardId card) => new(card, null);
    public static Target Of(PlayerId player) => new(null, player);

    /// <summary>An ability on the stack (by its stack object id).</summary>
    public static Target OfStack(int stackObject) => new(null, null, stackObject);

    /// <summary>No object chosen for an optional ("up to one") target.</summary>
    public static readonly Target None = new(null, null);

    public bool IsNone => Card is null && Player is null && StackObject is null;

    public override string ToString() => Card is { } c ? c.ToString() : Player is { } p ? p.ToString() : StackObject is { } s ? $"stack#{s}" : "none";
}

/// <summary>Who or what an effect applies to.</summary>
public enum SubjectKind
{
    /// <summary>The targets that weren't chosen by a "choose one of them" of this effect ("return the other …").</summary>
    TargetsNotChosen,
    /// <summary>The Nth chosen target.</summary>
    Target,
    /// <summary>The controller of the spell or ability ("you").</summary>
    You,
    EachOpponent,
    /// <summary>"Each other player": everyone but the controller.</summary>
    OtherPlayers,
    EachPlayer,
    /// <summary>Each player who doesn't have max speed (speed below 4, rule 702.179e).</summary>
    PlayersWithoutMaxSpeed,
    /// <summary>The source object itself ("this creature").</summary>
    Self,
    /// <summary>The controller of the Nth target ("its controller").</summary>
    TargetController,
    /// <summary>Every permanent matching <see cref="Subject.Filter"/> ("each creature", "creatures you control").</summary>
    Each,
    /// <summary>The owner of the Nth target.</summary>
    TargetOwner,
    /// <summary>The object the trigger event was about ("that creature", "that spell", "that card").</summary>
    Triggered,
    /// <summary>The player the trigger event was about ("that player").</summary>
    TriggeredPlayer,
    /// <summary>The players the trigger event was about ("each of those opponents").</summary>
    TriggeredPlayers,
    /// <summary>The permanent the source Aura/Equipment is attached to ("enchanted creature", "equipped creature").</summary>
    Attached,
    /// <summary>The creature the enchanted Equipment is attached to ("if enchanted Equipment is attached to a creature, destroy that creature").</summary>
    AttachedHost,
    /// <summary>Every chosen target (from <see cref="Subject.Index"/> on): "each of those creatures".</summary>
    EachTarget,
    /// <summary>A specific player fixed when an ability was granted ("you" of the spell that granted it).</summary>
    FixedPlayer,
    /// <summary>In a granted ability: the controller of the spell or ability that granted it (bound when granted).</summary>
    Granter,
    /// <summary>The opponents who discarded their hand this way ("each opponent who discarded their hand this way").</summary>
    OpponentsWhoDiscardedHand,
    /// <summary>Every object a "one or more" trigger is about, as the objects they are now ("one of them").</summary>
    Batch,
    /// <summary>The controller of the source ("your graveyard" inside "each opponent …", where "you" is that opponent).</summary>
    SourceController,
    /// <summary>In a granted ability: the permanent that grants it.</summary>
    GranterPermanent,
    /// <summary>The Army this spell or ability amassed ("the amassed Army").</summary>
    Amassed,
    /// <summary>Tokens this spell or ability created ("attach this Equipment to it").</summary>
    Created,
    /// <summary>The permanents a "becomes" effect of this resolution changed that are creatures now ("each artifact that became a creature this way").</summary>
    BecameCreature,
    /// <summary>Cards discarded by this spell or ability, matching <see cref="Subject.Filter"/> ("if you discard a land card this way, put it …").</summary>
    Discarded,
    /// <summary>Cards this spell or ability found in a library ("untap that land").</summary>
    Found,
    /// <summary>The creatures that fought in an earlier fight of this spell or ability ("a creature that fought this way").</summary>
    FoughtThisWay,
    /// <summary>"That card": the permanents sacrificed by this ability (its cost or an earlier effect), wherever they are now.</summary>
    /// <summary>The creatures tapped to pay this spell's or ability's cost, while they are still on the battlefield.</summary>
    TappedForCost,
    Sacrificed,
    /// <summary>One permanent matching <see cref="Subject.Filter"/>, chosen (not targeted) as the effect happens.</summary>
    ChooseOne,
    /// <summary>The creatures attacking the player (or planeswalker) a trigger is about ("those creatures").</summary>
    AttackersOfTriggered,
    /// <summary>Every attacking creature.</summary>
    Attackers,
    /// <summary>The creatures that convoked this spell (rule 702.51c), each as the object it was when tapped.</summary>
    Convokers,
    /// <summary>The player chosen by the last "choose an opponent" of this spell or ability; and that player with you.</summary>
    ChosenPlayer,
    YouAndChosenPlayer,
    /// <summary>Permanents this spell or ability gained control of ("those creatures").</summary>
    ControlGainedThisWay,
    /// <summary>Opponents dealt combat damage this game by a creature with the source's name.</summary>
    OpponentsDamagedBySameName,
    /// <summary>Cards this spell or ability exiled ("the exiled card").</summary>
    ExiledThisWay,
    /// <summary>"The exiled card": the cards exiled to pay the ability's cost, while still in exile.</summary>
    ExiledForCost,
    /// <summary>Cards in exile exiled with the source object ("an instant or sorcery card exiled with this Saga", rule 607.2a).</summary>
    ExiledWithSource,
    /// <summary>The permanents assimilated with the source object that are still the same objects ("the Borg assimilated with this Saga").</summary>
    AssimilatedWithSource,
    /// <summary>The objects chosen by the last "chooses" of this spell or ability.</summary>
    Chosen,
    /// <summary>"The player to your right": the previous living player in turn order (turn order goes to the left).</summary>
    PlayerToYourRight,
    /// <summary>The controller's Ring-bearer, if they have one.</summary>
    RingBearer,
    /// <summary>Opponents who voted for a choice the controller voted for (from the votes a trigger is about).</summary>
    OpponentsWhoVotedWithYou,
    /// <summary>The controller and the opponents who voted for a choice the controller voted for.</summary>
    YouAndOpponentsWhoVotedWithYou,
    /// <summary>Permanents this spell or ability dealt damage to, matching <see cref="Subject.Filter"/> ("if a Dragon is dealt damage this way").</summary>
    DamagedThisWay,
    /// <summary>The object the effect being applied picked at random.</summary>
    ChosenAtRandom,
    /// <summary>"A random opponent": one opponent still in the game, picked at random as the effect is applied.</summary>
    RandomOpponent,
    /// <summary>The players who sacrificed a permanent as this spell or ability resolved ("each player who sacrificed a permanent this way"), in turn order.</summary>
    Sacrificers,
    /// <summary>The players dealt damage by this spell or ability so far ("each player dealt damage this way"), in turn order.</summary>
    PlayersDamagedThisWay,
    /// <summary>"Each opponent who discarded a card that shares a card type with the card you discarded" (this way).</summary>
    OpponentsWhoDiscardedSharingType,
    /// <summary>"Each player with exactly N life" (N in <see cref="Subject.Index"/>).</summary>
    PlayersWithLife,
    /// <summary>"For each land destroyed this way, its controller …": the controllers of the permanents destroyed this way, once each destroyed permanent.</summary>
    ControllersOfDestroyed,
    /// <summary>The controller of each permanent destroyed and put into a graveyard this way, once per permanent (APNAP order).</summary>
    EachDestroyedToGraveyardController,
    /// <summary>"For each creature destroyed this way, its controller …": the controller of each permanent destroyed this way, once per permanent (APNAP order), wherever it went.</summary>
    EachDestroyedController,
    /// <summary>The controllers of the permanents exiled this way, one entry for each permanent ("its controller draws a card").</summary>
    ControllersOfExiled,
    /// <summary>"Each player who drew a card this way".</summary>
    PlayersWhoDrewThisWay,
    /// <summary>The player the source Aura enchants.</summary>
    EnchantedPlayer,
    /// <summary>Each opponent other than the player the trigger is about ("each other opponent").</summary>
    OtherOpponents,
    /// <summary>The player or planeswalker the source is attacking ("the player or planeswalker it's attacking").</summary>
    AttackedBySource,
    /// <summary>The defending player of the attack the source (or the trigger's creature) is in ("defending player").</summary>
    DefendingPlayer,
    /// <summary>Cards milled by this effect, matching <see cref="Subject.Filter"/> ("each creature card milled this way").</summary>
    Milled,
    /// <summary>Cards this effect put onto the battlefield ("they gain haste", "return those creatures").</summary>
    EnteredThisWay,
    /// <summary>The controller of the object the trigger is about ("its controller loses 1 life"), as it last was if it left.</summary>
    TriggeredController,
    /// <summary>The owner of the source ("its owner draws that many cards").</summary>
    SourceOwner,
    /// <summary>Each player other than the source's owner ("each other player", after "its owner").</summary>
    PlayersOtherThanSourceOwner,
    /// <summary>The owners of the cards exiled with the source ("the exiled card's owner").</summary>
    ExiledWithSourceOwners,
    /// <summary>"That player" for the player whose turn it is.</summary>
    ActivePlayer,
    /// <summary>"The player or planeswalker that creature is attacking", for the creature of a "whenever a creature attacks" trigger, as it was when it triggered.</summary>
    AttackedByTriggered,
    /// <summary>"Each player this creature attacked this turn" (not its attacks on planeswalkers).</summary>
    PlayersAttackedBySourceThisTurn,
    /// <summary>"Each of its controller's opponents": the opponents of the controller of the trigger's object, as it last existed, in turn order.</summary>
    TriggeredControllerOpponents,
    /// <summary>"Each of that player's opponents": the opponents of the trigger's player, in turn order.</summary>
    TriggeredPlayerOpponents,
    /// <summary>"Its owner": the owner of the object the trigger is about.</summary>
    TriggeredOwner,
    /// <summary>"Those spells": the spells this effect cast, still on the stack.</summary>
    CastThisWay,
    /// <summary>"Creatures that were blocked by that creature this combat": the attackers the first target blocked in the current combat.</summary>
    AttackersBlockedByTarget,
    /// <summary>"Each creature that was blocked by one of those creatures this turn": blocked by an object of the batch the ability is about (even one that left).</summary>
    BlockedByBatchThisTurn,
    /// <summary>"That card and the sacrificed card": the objects of every subject in <see cref="Subject.Parts"/>.</summary>
    AnyOf,
    /// <summary>"Each creature it blocked this combat": the attackers the source blocked in the current combat (even after it left the battlefield).</summary>
    BlockedBySelfThisCombat,
    /// <summary>"Its owner" of the permanent the source is attached to ("enchanted creature deals 1 damage to its owner").</summary>
    AttachedOwner,
    /// <summary>The controller of the permanent the source is attached to.</summary>
    AttachedController,
    /// <summary>"Each player other than its controller": every player except the first target's controller (as it last existed), in turn order.</summary>
    PlayersOtherThanTargetController,
    /// <summary>"That permanent's controller or that player": the target player, or the controller of the target permanent (as it last existed).</summary>
    TargetPlayerOrController,
    /// <summary>Permanents this spell or ability tapped ("creatures tapped this way").</summary>
    TappedThisWay,
    /// <summary>The nontoken permanents attached to the triggering object ("for each nontoken permanent attached to it").</summary>
    NontokenAttachedToTriggered,
    /// <summary>"For each creature card in your graveyard": the cards in the controller's graveyard matching the filter.</summary>
    InYourGraveyard,
    /// <summary>"If it's paired with a creature, that creature": the partner of the first target (soulbond).</summary>
    PairedWithTarget,
}

public sealed record Subject(SubjectKind Kind, int Index = 0, ObjectFilter? Filter = null)
{
    /// <summary>For <see cref="SubjectKind.AnyOf"/>: the subjects joined.</summary>
    public IReadOnlyList<Subject> Parts { get; init; } = Array.Empty<Subject>();

    /// <summary>For <see cref="SubjectKind.Each"/>: only permanents the target player at <see cref="Index"/> controls ("creatures target player controls").</summary>
    public bool ControlledByTarget { get; init; }

    /// <summary>With <see cref="SubjectKind.Each"/>: only permanents the target player at <see cref="Index"/> owns ("all artifacts target player owns").</summary>
    public bool OwnedByTarget { get; init; }

    /// <summary>With <see cref="SubjectKind.Each"/>: only permanents with the same name as the target at <see cref="Index"/> ("target creature and all other creatures with the same name").</summary>
    public bool SameNameAsTarget { get; init; }

    /// <summary>With <see cref="SubjectKind.Each"/>: only permanents the chosen player ("choose an opponent") controls.</summary>
    public bool ControlledByChosenPlayer { get; init; }

    /// <summary>With <see cref="SubjectKind.Each"/>: only permanents the triggering player ("that player") controls.</summary>
    public bool ControlledByTriggeredPlayer { get; init; }

    /// <summary>For <see cref="SubjectKind.Each"/>: the target at <see cref="Index"/> and each other permanent that shares a color with it (radiance).</summary>
    public bool TargetAndSharingColor { get; init; }

    /// <summary>For <see cref="SubjectKind.Each"/>: leaves out the chosen targets ("each other creature you control").</summary>
    public bool ExceptTargets { get; init; }

    /// <summary>With <see cref="SubjectKind.Each"/>: only permanents the defending player controls (of the attacking creature the trigger is about, or the source).</summary>
    public bool ControlledByDefendingPlayer { get; init; }

    /// <summary>For <see cref="SubjectKind.Each"/>: leaves out the object the trigger is about ("each other creature" than that creature).</summary>
    public bool ExceptTriggered { get; init; }

    /// <summary>For <see cref="SubjectKind.Each"/>: not the objects chosen earlier in the effect ("creatures other than … and the chosen creature").</summary>
    public bool ExceptChosen { get; init; }

    /// <summary>For <see cref="SubjectKind.Each"/>: only permanents attached to the target at <see cref="Index"/> ("all Equipment attached to that creature").</summary>
    public bool AttachedToTarget { get; init; }

    /// <summary>"All Auras attached to them": attached to any of the targets that are still legal.</summary>
    public bool AttachedToEachTarget { get; init; }

    /// <summary>For <see cref="SubjectKind.FixedPlayer"/>.</summary>
    public PlayerId? Player { get; init; }

    public static Subject Each(ObjectFilter filter) => new(SubjectKind.Each, Filter: filter);
    public static readonly Subject Triggered = new(SubjectKind.Triggered);
    public static readonly Subject TriggeredPlayer = new(SubjectKind.TriggeredPlayer);
    public static readonly Subject TriggeredPlayers = new(SubjectKind.TriggeredPlayers);
    public static readonly Subject Attached = new(SubjectKind.Attached);

    public static readonly Subject You = new(SubjectKind.You);
    public static readonly Subject Self = new(SubjectKind.Self);
    public static readonly Subject EachOpponent = new(SubjectKind.EachOpponent);
    public static Subject TargetAt(int index) => new(SubjectKind.Target, index);
}
