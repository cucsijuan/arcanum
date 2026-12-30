// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;

namespace Arcanum.Engine.State;

/// <summary>
/// A continuous effect from a resolved spell or ability on one specific object (card + version): P/T changes, keyword
/// and ability grants, type changes. Kept until end of turn, or until the object leaves the battlefield
/// (<see cref="GameState.LastingEffects"/>). Applied in its layers in timestamp order (rule 613.7).
/// </summary>
public sealed record UntilEndOfTurnEffect(CardId Card, int Version, int Power, int Toughness, IReadOnlyList<Cards.Keyword> Keywords)
{
    /// <summary>"Becomes a 3/3 creature": card types added and base power/toughness set (layers 4, 7b).</summary>
    public Cards.CardType AddTypes { get; init; }

    /// <summary>"Become a legendary Equipment artifact named …": the name it gets (layer 4 with types) and the supertypes it gains.</summary>
    public string? SetName { get; init; }
    public Cards.Supertype AddSupertypes { get; init; }
    public int? SetPower { get; init; }
    public int? SetToughness { get; init; }
    public IReadOnlyList<string>? AddSubtypes { get; init; }
    /// <summary>"Gains all creature types" (layer 4).</summary>
    public bool AddsEveryCreatureType { get; init; }

    /// <summary>Replaces its subtypes ("becomes a Human Faerie Detective").</summary>
    public IReadOnlyList<string>? SetSubtypes { get; init; }

    /// <summary>Colors it has from now on ("becomes a green creature") / colors added ("is black in addition to its other colors"), layer 5.</summary>
    public IReadOnlyList<string>? SetColors { get; init; }
    public IReadOnlyList<string>? AddColors { get; init; }

    /// <summary>Abilities gained ("gains 'When this creature dies, ...'").</summary>
    public IReadOnlyList<Abilities.AbilityDefinition>? Abilities { get; init; }

    /// <summary>It loses all abilities (those it gained from earlier effects too).</summary>
    public bool LosesAbilities { get; init; }

    /// <summary>"Switch this creature's power and toughness until end of turn" (layer 7d, rule 613.4d).</summary>
    public bool SwitchesPowerToughness { get; init; }

    /// <summary>When the effect began (rule 613.7a).</summary>
    public long Timestamp { get; init; }

    /// <summary>"Can't be blocked by creatures that player controls this turn."</summary>
    public PlayerId? UnblockableBy { get; init; }

    /// <summary>"Gains protection from non-Human creatures": from sources matching this.</summary>
    public Abilities.ObjectFilter? ProtectionFrom { get; init; }

    /// <summary>"Gains all activated abilities of that card": the mana abilities among them.</summary>
    public IReadOnlyList<Cards.ManaOption>? GrantsManaOptions { get; init; }

    /// <summary>Ward it gains (layer 6).</summary>
    public Mana.ManaCost? GrantsWard { get; init; }

    /// <summary>Keywords it loses (layer 6).</summary>
    public IReadOnlyList<Cards.Keyword>? LoseKeywords { get; init; }

    /// <summary>Its card types from now on (layer 4).</summary>
    public Cards.CardType? SetTypes { get; init; }

    /// <summary>Base power/toughness worked out continuously ("equal to the number of lands you control").</summary>
    public Abilities.Quantity? SetPowerFrom { get; init; }
    public Abilities.Quantity? SetToughnessFrom { get; init; }

    /// <summary>Ends once the permanent has no counter of this kind ("for as long as that land has a blight counter on it").</summary>
    public Abilities.CounterKind? WhileCounter { get; init; }

    /// <summary>The basic land type it was set to (layer 4, rule 305.7), if it's a land.</summary>
    public string? SetLandType { get; init; }

    /// <summary>It loses all land types (layer 4).</summary>
    public bool LosesLandTypes { get; init; }

    /// <summary>It loses all creature types (layer 4).</summary>
    public bool LosesCreatureTypes { get; init; }

    /// <summary>A mana ability it has from this effect (layer 6), as the mana types it can add.</summary>
    public IReadOnlyList<Mana.ManaType>? GrantsMana { get; init; }

    /// <summary>How much mana the granted ability adds ("{T}: Add {C}{C}").</summary>
    public int GrantsManaAmount { get; init; } = 1;

    /// <summary>Ends when this card (id, version, in exile) is cast ("until this card is cast from exile").</summary>
    public (CardId Card, int Version)? UntilCastFromExile { get; init; }

    /// <summary>Ends once this card (id, version) leaves exile ("for as long as the encoded card remains in exile", cipher).</summary>
    public (CardId Card, int Version)? WhileExiled { get; init; }

    /// <summary>Ends when this permanent (id, version) leaves the battlefield ("for as long as this Saga remains").</summary>
    public (CardId Card, int Version)? WhileSource { get; init; }

    /// <summary>Also ends once this player no longer controls <see cref="WhileSource"/> ("for as long as you control").</summary>
    public PlayerId? WhileControlledBy { get; init; }

    /// <summary>Ends as this player's next turn begins ("until your next turn").</summary>
    public PlayerId? UntilTurnOf { get; init; }

    /// <summary>Ends at the cleanup of this player's next turn after <see cref="MadeOnTurn"/> ("until the end of your next turn").</summary>
    public PlayerId? UntilEndOfNextTurnOf { get; init; }
    public int MadeOnTurn { get; init; }

    /// <summary>Protection from these players (layer 6).</summary>
    public IReadOnlyList<PlayerId>? ProtectionFromPlayers { get; init; }

    /// <summary>It has "This creature can't attack its owner" (layer 6).</summary>
    public bool CantAttackOwner { get; init; }

    /// <summary>Its activated abilities can't be activated (layer 6).</summary>
    public bool CantActivateAbilities { get; init; }

    /// <summary>Ends once the permanent is untapped ("for as long as it remains tapped").</summary>
    public bool WhileTapped { get; init; }

    /// <summary>With <see cref="WhileSource"/>: ends once that source is untapped ("for as long as this creature remains tapped").</summary>
    public bool WhileSourceTapped { get; init; }

    /// <summary>"If a triggered ability of that creature triggers, that ability triggers an additional time" while this lasts.</summary>
    public bool ExtraTriggers { get; init; }

    /// <summary>Rule-changing effects it gains (layer 6): "gains 'You may play lands from your graveyard'".</summary>
    public Cards.Replacements GrantsReplaces { get; init; }

    /// <summary>Protection from these card types (layer 6).</summary>
    public Cards.CardType ProtectionFromTypes { get; init; }

    /// <summary>Protection from these creature types, from mana value N or greater, and from Ring-bearers (layer 6).</summary>
    public IReadOnlyList<string>? ProtectionFromSubtypes { get; init; }
    public int? ProtectionFromManaValueAtLeast { get; init; }
    public bool ProtectionFromRingBearers { get; init; }

    /// <summary>It can't attack this player or planeswalkers they control (layer 6).</summary>
    public PlayerId? CantAttackPlayerAndPlaneswalkers { get; init; }

    /// <summary>"Can't be blocked by [filter] creatures" (layer 6): blockers matching it can't block the creature.</summary>
    public Abilities.ObjectFilter? CantBeBlockedBy { get; init; }
}

/// <summary>
/// A control-changing effect from a resolved spell or ability (layer 2), applied with the control-changing static abilities
/// in timestamp order (rule 613.7). It ends with the turn, at the end of a player's next turn, once its source leaves or
/// changes controller, or never; and always when its object leaves the battlefield.
/// </summary>
public sealed record ControlEffect(CardId Card, int Version, PlayerId NewController, long Timestamp)
{
    /// <summary>With <see cref="WhileSource"/>: "for as long as [it] remains on the battlefield", whoever controls it.</summary>
    public bool WhileSourceRemainsOnly { get; init; }

    /// <summary>With <see cref="WhileSource"/>: "for as long as [it] remains tapped" (it ends when the source untaps or leaves).</summary>
    public bool WhileSourceTapped { get; init; }

    public bool UntilEndOfTurn { get; init; }

    /// <summary>"Until the end of your next turn": ends at the cleanup of that player's first turn after the effect began.</summary>
    public PlayerId? UntilEndOfNextTurnOf { get; init; }
    public int MadeOnTurn { get; init; }

    /// <summary>"For as long as you control [source]".</summary>
    public (CardId Card, int Version)? WhileSource { get; init; }

    /// <summary>"For as long as they're the monarch": ends once this player isn't the monarch.</summary>
    public PlayerId? WhileMonarch { get; init; }

    /// <summary>"For as long as it has a shield counter on it": ends once the permanent has no counter of this kind.</summary>
    public Abilities.CounterKind? WhileCounter { get; init; }

    /// <summary>"For as long as that Aura is attached to it": ends once this Aura leaves or is attached to something else.</summary>
    public (CardId Card, int Version)? WhileAttached { get; init; }
}

/// <summary>A card exiled until a source leaves the battlefield.</summary>
public sealed record LinkedExile(CardId Source, int SourceVersion, CardId Exiled, int ExiledVersion)
{
    /// <summary>The card was exiled from a hand: it returns to its owner's hand (rule 610.3c).</summary>
    public bool ToHand { get; init; }
}

/// <summary>
/// "Until end of turn, you may play cards exiled with [this]. Spells you cast this way cost {N} less to cast": every card exiled with that
/// object (rule 607.2a), including ones it exiles later that turn.
/// </summary>
public sealed record ExiledWithPlayRight(CardId Source, int SourceVersion, PlayerId Player, int Turn, int CostLess)
{
    /// <summary>"You may cast spells from among them": lands can't be played this way.</summary>
    public bool CastOnly { get; init; }

    /// <summary>"You may spend mana as though it were mana of any color to cast those spells".</summary>
    public bool AnyColor { get; init; }

    /// <summary>"You may cast a creature spell from among them": only matching cards, and with <see cref="OneSpell"/> only one spell.</summary>
    public Abilities.ObjectFilter? Filter { get; init; }
    public bool OneSpell { get; init; }
}

/// <summary>A card in exile <paramref name="Player"/> may play until turn <paramref name="UntilTurn"/> ends (free when <paramref name="WithoutPaying"/>).</summary>
public sealed record PlayableFromExile(CardId Card, int Version, PlayerId Player, int UntilTurn, bool WithoutPaying = false)
{
    /// <summary>"If that spell would be put into a graveyard, put it on the bottom of its owner's library instead."</summary>
    public bool BottomInsteadOfGraveyard { get; init; }

    /// <summary>Cast by paying life equal to its mana value rather than its mana cost.</summary>
    public bool PayLife { get; init; }

    /// <summary>A permission kept in step with "play cards in your graveyard you've surveilled this turn" (<see cref="Cards.CardDefinition.PlaySurveilledForLife"/>).</summary>
    public bool FromSurveilled { get; init; }

    /// <summary>A permission kept in step with a <see cref="PlayersGraveyardCastRight"/>.</summary>
    public bool FromPlayersGraveyard { get; init; }

    /// <summary>A permission kept in step with "play a land and cast a spell from among cards put into graveyards from libraries this turn"
    /// (<see cref="Cards.CardDefinition.PlaysMilledCards"/>): the permanent that gives it.</summary>
    public (CardId Card, int Version)? MilledHolder { get; init; }

    /// <summary>Cast for this cost rather than its mana cost (airbend: "its owner may cast it for {2}"); only spells, no land play.</summary>
    public Mana.ManaCost? AltCost { get; init; }

    /// <summary>The <see cref="AltCost"/>'s generic mana is a waterbend cost (artifacts and creatures tapped help pay it).</summary>
    public bool AltWaterbend { get; init; }

    /// <summary>"Until you exile another card with [this]": the permission ends when this object exiles another card this way.</summary>
    public (CardId Source, int Version)? UntilAnotherFrom { get; init; }

    /// <summary>Playable only while this holds for the player.</summary>
    public Abilities.Condition? While { get; init; }

    /// <summary>Mana of any type can be spent to cast it.</summary>
    public bool AnyManaType { get; init; }

    /// <summary>With <see cref="AnyManaType"/>: only "as though it were mana of any color", so a {C} still needs colorless mana.</summary>
    public bool AnyColorOnly { get; init; }

    /// <summary>"You may spend colorless mana as though it were mana of any color to cast that spell."</summary>
    public bool ColorlessAsAnyColor { get; init; }

    /// <summary>"Until the end of your next turn": lasts through that player's first turn after <see cref="MadeOnTurn"/>.</summary>
    public PlayerId? UntilEndOfNextTurnOf { get; init; }
    public int MadeOnTurn { get; init; }

    /// <summary>"On a later turn": not on the turn it was made (<see cref="MadeOnTurn"/>).</summary>
    public bool LaterTurnOnly { get; init; }

    /// <summary>"Until your next end step": the permission ends as that player's next end step begins (a later one if made during an end step of theirs).</summary>
    public PlayerId? UntilNextEndStepOf { get; init; }
    public bool MadeDuringEndStep { get; init; }

    /// <summary>"For as long as you control [this]": the permanent (object) whose control keeps the permission.</summary>
    public (CardId Card, int Version)? WhileControlling { get; init; }

    /// <summary>Only while this permanent (object) is on the battlefield, whoever controls it.</summary>
    public (CardId Card, int Version)? WhileOnBattlefield { get; init; }

    /// <summary>"During any turn you put a lore counter on this Saga, you may play that card": only during turns that Saga (object) got one.</summary>
    public (CardId Card, int Version)? LoreSource { get; init; }

    /// <summary>"You may cast" (not play): a land can't be played this way.</summary>
    public bool CastOnly { get; init; }

    /// <summary>"Each spell cast this way costs {N} more to cast."</summary>
    public int CostMore { get; init; }

    /// <summary>"If you do, it enters tapped": whatever is played with this permission.</summary>
    public bool EntersTapped { get; init; }

    /// <summary>"You may play lands from among those cards."</summary>
    public bool LandsOnly { get; init; }

    /// <summary>"Each land played this way enters tapped."</summary>
    public bool LandEntersTapped { get; init; }

    /// <summary>"You may play a card exiled with [this]" / "a spell from among those cards": playing one of the group ends the others' permission (0: none).</summary>
    public int Group { get; init; }

    /// <summary>What the group's permission is ("an artifact spell"), when a card can use one of several groups.</summary>
    public string? GroupLabel { get; init; }

    /// <summary>"A spell with mana value less than or equal to [quantity]" (evaluated for the source in <see cref="WhileControlling"/>, as cast).</summary>
    public Abilities.Quantity? MaxManaValue { get; init; }

    /// <summary>"Until your next turn": the permission ends as this player's next turn begins.</summary>
    public PlayerId? UntilTurnOf { get; init; }

    /// <summary>"You may cast it if it's an instant or sorcery spell": only a spell with one of these types (0: any).</summary>
    public Cards.CardType CastTypes { get; init; }

    /// <summary>"You may cast noncreature spells from among them": not a spell with any of these types (0: none ruled out).</summary>
    public Cards.CardType NotCastTypes { get; init; }

    /// <summary>"You may cast red spells from among them": only a spell matching this (null: any).</summary>
    public Abilities.ObjectFilter? CastFilter { get; init; }

    /// <summary>"When you play a card this way": the source and its ability that triggers then.</summary>
    public (CardId Source, Abilities.TriggeredAbility Ability)? WhenPlayed { get; init; }

    /// <summary>A spell cast with this permission is exiled instead of being put into a graveyard.</summary>
    public bool ExileInstead { get; init; }

    /// <summary>"You may cast it from your graveyard as an Adventure": only as its Adventure (rule 715.3).</summary>
    public bool AdventureOnly { get; init; }

    /// <summary>"You may cast permanent spells from among them": only a permanent card (with <see cref="CastOnly"/>).</summary>
    public bool PermanentsOnly { get; init; }

    /// <summary>"You may cast them as though they had flash."</summary>
    public bool AsThoughFlash { get; init; }
}

/// <summary>
/// "Prevent all [combat] damage that would be dealt [by a creature / by matching sources / to a player] this turn" (rule 615).
/// </summary>
public sealed record PreventionShield(int Turn, bool CombatOnly)
{
    /// <summary>"Until your next turn": it lasts until that player's next turn begins, not only this turn.</summary>
    public PlayerId? UntilTurnOf { get; init; }

    /// <summary>Whether it applies on <paramref name="turn"/>.</summary>
    public bool ActiveOn(int turn) => Turn == turn || (UntilTurnOf is not null && Turn < turn);

    /// <summary>"Prevent all damage that would be dealt to [it] this turn": only damage to this object.</summary>
    public (CardId Card, int Version)? ToObject { get; init; }

    public (CardId Card, int Version)? DealtBy { get; init; }
    public Abilities.ObjectFilter? SourceFilter { get; init; }
    public PlayerId FilterController { get; init; }
    public PlayerId? ToPlayer { get; init; }

    /// <summary>Only damage to permanents matching this as it would be dealt ("artifact creatures").</summary>
    public Abilities.ObjectFilter? ToMatching { get; init; }

    /// <summary>"… and creatures you control": also damage to creatures this player controls when it would be dealt.</summary>
    public PlayerId? ToCreaturesOf { get; init; }

    /// <summary>"… and planeswalkers you control": also damage to planeswalkers this player controls.</summary>
    public PlayerId? ToPlaneswalkersOf { get; init; }
    /// <summary>"That would be dealt to players": any player, no permanent.</summary>
    public bool ToPlayersOnly { get; init; }

    /// <summary>"By sources you don't control": only damage from sources this player doesn't control.</summary>
    public PlayerId? SourceNotControlledBy { get; init; }

    /// <summary>"By creatures other than target creature": the one whose damage isn't prevented.</summary>
    public (CardId Card, int Version)? ExceptSource { get; init; }

    /// <summary>Identifies the shield among the others (a replacement option is applied once per damage part).</summary>
    public long Id { get; init; }

    /// <summary>The player whose effect it is, and the card it came from (for the trigger below).</summary>
    public PlayerId Controller { get; init; }
    public CardId? SourceCard { get; init; }

    /// <summary>"Prevent that damage and put that many +1/+1 counters on it" (<see cref="ToObject"/> is the creature).</summary>
    public bool CountersInstead { get; init; }

    /// <summary>Only damage from sources an opponent of this player controls.</summary>
    public PlayerId? SourceOpponentsOf { get; init; }

    /// <summary>"Whenever damage from a creature is prevented this way, …": triggers (about the creature) each time this shield prevents such damage.</summary>
    public Abilities.TriggeredAbility? WhenCreatureDamagePrevented { get; init; }

    /// <summary>"The next time …": the shield is used up by the first damage it prevents.</summary>
    public bool NextTimeOnly { get; init; }

    /// <summary>With <see cref="NextTimeOnly"/>: all the damage of that one event, whoever it would be dealt to ("the next time that creature would deal damage").</summary>
    public bool WholeEvent { get; init; }

    /// <summary>A <see cref="WholeEvent"/> shield that has prevented damage: it goes before the next damage event.</summary>
    public bool UsedUp { get; set; }

    /// <summary>Only damage from sources this player controls ("by creatures target opponent controls").</summary>
    public PlayerId? SourceControlledBy { get; init; }

    /// <summary>"Prevent the next N damage …": how much it can still prevent; it goes when this reaches 0 (null: no limit).</summary>
    public int? Remaining { get; set; }

    /// <summary>"When damage is prevented this way, …": a reflexive trigger about the source (its controller as the player, the amount prevented).</summary>
    public Abilities.TriggeredAbility? WhenPrevented { get; init; }

    /// <summary>"If damage is prevented this way, …": <see cref="WhenPrevented"/> happens right after the damage event, not as a trigger.</summary>
    public bool WhenPreventedImmediately { get; init; }

    /// <summary>"… to you and/or permanents you control": also damage to any permanent this player controls.</summary>
    public PlayerId? ToPermanentsOf { get; init; }

    /// <summary>The targets of the spell that made the shield, for what happens when it prevents damage ("deals that much damage to any target").</summary>
    public IReadOnlyList<ChosenTarget> Targets { get; init; } = Array.Empty<ChosenTarget>();
}

/// <summary>
/// "The next N damage that a source of your choice would deal to you and/or permanents you control this turn is dealt to
/// [the target] instead" (a redirection effect, rule 614.9): <see cref="Remaining"/> goes down as damage is redirected.
/// </summary>
public sealed record RedirectShield(int Id, PlayerId Controller, CardId Card, CardId Source, int SourceVersion, ChosenTarget To, int Turn)
{
    public int Remaining { get; set; }

    /// <summary>Only damage that would be dealt to this permanent, from any source (instead of from the chosen source to its controller and their permanents).</summary>
    public (CardId Card, int Version)? Protects { get; init; }
}

/// <summary>A delayed triggered ability waiting for its moment ("at the beginning of the next upkeep").</summary>
/// <summary>A paradigm delayed ability: its source spell, its controller, and the spell's characteristics as it resolved (the object it copies).</summary>
public sealed record ParadigmTrigger(CardId Source, PlayerId Controller, Cards.CardDefinition Spell);

/// <summary>An epic spell's delayed ability (rule 702.50a): the spell as it resolved (its choices and targets) and its characteristics without epic.</summary>
/// <summary>A spell (<paramref name="AbilityText"/> null) or an ability of <paramref name="Source"/>, while it is being cast, activated, put on the stack or resolved.</summary>
public sealed record ActingObject(CardId Source, PlayerId Controller, string? AbilityText, IReadOnlyList<ChosenTarget> Targets);

public sealed record EpicTrigger(CardId Source, PlayerId Controller, SpellOnStack Spell, Cards.CardDefinition Definition);

/// <summary>
/// A spell exiled with delay counters: the exiled card (and its version in exile), the player whose upkeeps count down, and the spell as it
/// was on the stack (with what its card carried: kicker, additional costs), to put it back as a copy of the original spell.
/// </summary>
public sealed record DelayedSpell(CardId Card, int Version, PlayerId Player, SpellOnStack Spell, bool Kicked, int KickedWith, int TimesKicked, bool AdditionalCostPaid);

/// <summary>A delayed "when [that object] leaves the battlefield" ability: the object (version), its source and controller, and the cards it is about.</summary>
public sealed record LeavesWatch(CardId Card, int Version, CardId Source, PlayerId Controller, Abilities.TriggeredAbility Ability, List<CardId> Found);

public sealed record DelayedTrigger(CardId Source, Abilities.TriggeredAbility Ability, PlayerId Controller, int Amount)
{
    /// <summary>"Your next first main phase": released only as a precombat main phase begins.</summary>
    public bool FirstMainOnly { get; init; }

    /// <summary>"… this turn": only on this turn.</summary>
    public int? OnlyOnTurn { get; init; }

    /// <summary>Only at this player's upkeep ("your next upkeep").</summary>
    public PlayerId? OnlyAtUpkeepOf { get; init; }

    /// <summary>"That player" for the delayed ability.</summary>
    public PlayerId? About { get; init; }

    /// <summary>How many times its source had transformed when it was created (rule 701.27f).</summary>
    public int? SourceTransforms { get; init; }

    /// <summary>The source object (version) that created it: "this" in the delayed ability means only that object (rule 400.7).</summary>
    public int? SourceVersion { get; init; }

    /// <summary>The object the delayed ability is about ("sacrifice that token").</summary>
    public (CardId Card, int Version)? AboutCard { get; init; }

    /// <summary>"Those cards": the objects the delayed ability is about, as the trigger's batch.</summary>
    public List<(CardId Card, int Version)>? AboutBatch { get; init; }

    /// <summary>The delayed ability triggers for creatures with this name (whoever controls them), not for its controller's creatures.</summary>
    public string? CreatureNamed { get; init; }

    /// <summary>"On your next turn": only on the first turn of that player after this turn number.</summary>
    public int? NextTurnAfter { get; init; }

    /// <summary>"Unless they pay {2} before that step": <see cref="About"/> may pay this as a special action to remove the delayed ability.</summary>
    public Mana.ManaCost? AvoidCost { get; init; }
}

/// <summary>"Prevent all damage that would be dealt by" a permanent, while a source stays on the battlefield.</summary>
public sealed record DamagePrevention(CardId Card, int Version, CardId Source, int SourceVersion);

/// <summary>A delayed action: return a card to the battlefield, or sacrifice a permanent.</summary>
public sealed record DelayedAction(CardId Card, int Version, bool Return, PlayerId Controller)
{
    /// <summary>Counters it returns with.</summary>
    public (Abilities.CounterKind Kind, int Count)? Counters { get; init; }

    /// <summary><see cref="Counters"/> only if it returns as a creature.</summary>
    public bool CountersIfCreature { get; init; }

    /// <summary>It returns tapped ("return it to the battlefield tapped").</summary>
    public bool Tapped { get; init; }

    /// <summary>With <see cref="Return"/> false: "return it to its owner's hand" instead of sacrificing it.</summary>
    public bool ToHand { get; init; }
}

/// <summary>Damage dealt by a source (object as it was then) to a permanent (object) or a player during a turn.</summary>
public sealed record DamageRecord(int Turn, CardId Source, int SourceVersion, CardId? TargetCard, int TargetVersion, PlayerId? TargetPlayer, int Amount)
{
    /// <summary>Who controlled the source as it dealt the damage ("damage dealt to it this turn by sources they controlled").</summary>
    public PlayerId? SourceController { get; init; }

    /// <summary>The source was a creature as it dealt the damage ("dealt damage by two or more creatures this turn").</summary>
    public bool SourceWasCreature { get; init; }

    /// <summary>The source was a spell on the stack as it dealt the damage.</summary>
    public bool SourceWasSpell { get; init; }

    /// <summary>It was combat damage.</summary>
    public bool Combat { get; init; }

    /// <summary>It was dealt to a creature (as the damage was dealt).</summary>
    public bool TargetWasCreature { get; init; }
}

/// <summary>
/// "You may cast [filter] spells from your graveyard" (this turn, or for as long as a permanent says so): with an extra cost to pay ("by
/// paying 1 life", "by foraging") and whether a creature cast this way enters with a finality counter.
/// </summary>
/// <summary>
/// Restrictions on one permanent that last as long as something stays true ("as long as this enchantment remains on the battlefield, that
/// creature is also goaded"; "for as long as that creature has a duty counter on it, it is goaded, can't attack you …"). <see cref="Player"/> is
/// the goader, and the player it can't attack or whose creatures it can't block.
/// </summary>
public sealed record LingeringRestriction(CardId Card, int Version, PlayerId Player)
{
    public bool Goad { get; init; }
    public bool CantAttack { get; init; }
    public bool CantBlockCreatures { get; init; }
    public (CardId Card, int Version)? WhileSource { get; init; }
    /// <summary>"For as long as you control [the source]": also ends when <see cref="Player"/> no longer controls it.</summary>
    public bool WhilePlayerControlsSource { get; init; }
    public Abilities.CounterKind? WhileCounter { get; init; }
}

/// <summary>"You may cast a [filter] spell from that player's graveyard this turn": one spell, among the cards there as it's cast.</summary>
public sealed record PlayersGraveyardCastRight(PlayerId Player, PlayerId Of, int Turn, Abilities.ObjectFilter Filter, bool AnyColor, int Group);

public sealed record GraveyardCastRight(PlayerId Player, int Turn, Abilities.ObjectFilter Filter)
{
    /// <summary>"If a spell cast this way would be put into your graveyard, exile it instead."</summary>
    public bool ExileInstead { get; init; }

    public Abilities.ExtraCost? Extra { get; init; }
    public bool Finality { get; init; }

    /// <summary>"You may cast a [filter] spell from your graveyard this turn": good for one spell, then gone.</summary>
    public bool OneSpell { get; init; }

    /// <summary>A creature cast this way is these creature types in addition to its other types.</summary>
    public IReadOnlyList<string>? AddSubtypes { get; init; }
}

/// <summary>Complete, authoritative state of a game. Only the engine mutates it.</summary>
public sealed partial class GameState
{
    public IReadOnlyList<Player> Players { get; }
    public Dictionary<CardId, Card> Cards { get; } = new();
    public List<CardId> Battlefield { get; } = new();

    /// <summary>Last element is the top of the stack.</summary>
    public List<StackItem> Stack { get; } = new();

    /// <summary>Next stack object id.</summary>
    public int NextStackId { get; set; } = 1;

    /// <summary>
    /// The spell or ability being cast, activated, put on the stack or resolving, for the choices it asks for (shown with them);
    /// null between them.
    /// </summary>
    public ActingObject? Acting { get; set; }

    /// <summary>"Until end of turn" modifications, removed in the cleanup step (rule 514.2).</summary>
    public List<UntilEndOfTurnEffect> UntilEndOfTurn { get; } = new();

    /// <summary>Effects that last as long as their object stays on the battlefield ("it's a Demon in addition to its other types").</summary>
    public List<UntilEndOfTurnEffect> LastingEffects { get; } = new();

    /// <summary>Players who will take extra turns, in the order they were created (the last one is taken first).</summary>
    public List<PlayerId> ExtraTurns { get; } = new();

    /// <summary>Positions in <see cref="ExtraTurns"/> of extra turns during which power-up abilities can't be activated.</summary>
    public List<int> NoPowerUpExtraTurns { get; } = new();

    /// <summary>"At the beginning of that turn's end step, …": delayed abilities of extra turns still to come, by position in <see cref="ExtraTurns"/>.</summary>
    public List<(int Turn, DelayedTrigger Trigger)> ExtraTurnEndStepTriggers { get; } = new();

    /// <summary>"During that turn, power-up abilities can't be activated": the current turn is such a turn.</summary>
    public bool PowerUpsForbidden { get; set; }

    /// <summary>The current turn is an extra turn ("can't attack during extra turns").</summary>
    public bool IsExtraTurn { get; set; }

    /// <summary>The latest timestamp handed out (rule 613.7).</summary>
    public long LastTimestamp { get; set; }

    /// <summary>Control-changing effects of resolved spells and abilities (layer 2).</summary>
    public List<ControlEffect> ControlEffects { get; } = new();

    /// <summary>The turn number each player's current or latest turn has (for "until the end of your next turn").</summary>
    public Dictionary<PlayerId, int> LastTurnOf { get; } = new();

    /// <summary>Cards exiled "until [source] leaves the battlefield".</summary>
    public List<LinkedExile> LinkedExiles { get; } = new();

    /// <summary>"Exile those tokens when [source] leaves the battlefield" (a delayed trigger, rule 603.7): the source and each object.</summary>
    public List<LinkedExile> ExileWhenSourceLeaves { get; } = new();

    /// <summary>Things to do at the beginning of the next end step (delayed triggered abilities, rule 603.7).</summary>
    public List<DelayedAction> AtNextEndStep { get; } = new();

    /// <summary>Cards in exile their controller may play for a while (until <c>UntilTurn</c> ends).</summary>
    public List<PlayableFromExile> PlayableFromExile { get; } = new();

    /// <summary>"Until end of turn, you may play cards exiled with [this]" permissions.</summary>
    public List<ExiledWithPlayRight> ExiledWithPlayRights { get; } = new();

    /// <summary>Cards in graveyards that can be cast this turn (flashback granted, or cast from the graveyard).</summary>
    public List<PlayableFromExile> PlayableFromGraveyard { get; } = new();
    public List<PlayableFromExile> FlashbackGranted { get; } = new();

    /// <summary>"Target creature card in your graveyard gains embalm until end of turn": the card, the granting permanent and the turn.</summary>
    public List<(CardId Card, int Version, CardId Granter, int Turn)> EmbalmGranted { get; } = new();

    /// <summary>Cards in a graveyard that have jump-start until the end of that turn ("target instant or sorcery card in your graveyard gains jump-start").</summary>
    public List<(CardId Card, int Version, int Turn)> JumpStartGranted { get; } = new();

    /// <summary>"Until end of turn, if you would put one or more +1/+1 counters on a creature you control, put that many plus one … instead."</summary>
    public List<(PlayerId Player, int Turn)> CountersPlusOneThisTurn { get; } = new();

    /// <summary>"Until end of turn, if one or more counters would be put on a permanent you control, that many plus one of each of those kinds … instead."</summary>
    public List<(PlayerId Player, int Turn)> AnyCountersPlusOneThisTurn { get; } = new();

    /// <summary>"Until end of turn, whenever you cast a spell, copy it."</summary>
    public List<(PlayerId Player, int Turn)> CopyEachSpellThisTurn { get; } = new();

    /// <summary>"The next instant or sorcery spell you cast this turn has storm" / "… has cascade": used up by the first matching spell.</summary>
    public List<(PlayerId Player, int Turn, Abilities.ObjectFilter Spells, bool Cascade)> NextSpellGrants { get; } = new();

    /// <summary>"The next [matching] spell you cast this turn has undaunted": each grant until a matching spell is cast.</summary>
    public List<(PlayerId Player, int Turn, Abilities.ObjectFilter Spells)> NextSpellUndaunted { get; } = new();

    /// <summary>"The next spell you cast this turn has improvise": each grant until a matching spell is cast.</summary>
    public List<(PlayerId Player, int Turn, Abilities.ObjectFilter Spells)> NextSpellImprovise { get; } = new();

    /// <summary>"If a source you control would deal noncombat damage to a permanent or player this turn, it deals that much damage plus X instead."</summary>
    public List<(PlayerId Player, CardId Source, int Amount, int Turn)> NoncombatDamageBonusThisTurn { get; } = new();

    /// <summary>
    /// "For as long as this Equipment remains attached to it, that creature becomes a copy of a creature card exiled with this Equipment":
    /// the Equipment and the creature as the objects they were, the card copied, and the effect's timestamp.
    /// </summary>
    public List<(CardId Attachment, int AttachmentVersion, CardId Host, int HostVersion, CardId Copied, long Timestamp)> AttachedCopies { get; } = new();

    /// <summary>"When you next cast an instant or sorcery spell this turn, copy that spell" (player, turn; copies -1: one for each time the player cast their commander from the command zone).</summary>
    public List<(PlayerId Player, int Turn, int Copies, bool AnySpell, int MaxManaValue)> CopyNextInstantOrSorcery { get; } = new();

    /// <summary>"Until your next turn, … damage to that player or a permanent that player controls is doubled": the player, the effect's controller and its source.</summary>
    public List<(PlayerId Victim, PlayerId Until, CardId Source)> DamageDoubledAgainst { get; } = new();

    /// <summary>Creatures that crewed a Vehicle this turn ("a Vehicle crewed by [this] this turn").</summary>
    public List<(CardId Vehicle, CardId Crewer, int Turn)> CrewedThisTurn { get; } = new();

    /// <summary>Creatures that saddled a Mount this turn (rule 702.171c: tapped to pay its saddle cost), as the objects they were.</summary>
    public List<(CardId Mount, CardId Saddler, int SaddlerVersion, int Turn)> SaddledThisTurn { get; } = new();

    /// <summary>
    /// Each time a Mount became saddled (rule 702.171b): it stays saddled until end of turn (the cleanup step) or until it leaves the
    /// battlefield (a new object).
    /// </summary>
    public List<(CardId Mount, int Version, int Turn)> Saddled { get; } = new();

    /// <summary>Each time a Vehicle's crew ability resolved (it "became crewed", rule 702.122d), with its object version and the turn.</summary>
    public List<(CardId Vehicle, int Version, int Turn)> Crewed { get; } = new();

    /// <summary>Each time a permanent became the target of a spell or ability, and that spell's or ability's controller ("for the first time each turn").</summary>
    public List<(CardId Card, int Version, PlayerId By, int Turn)> TargetedThisTurn { get; } = new();

    /// <summary>Each creature declared as an attacker, by turn ("each creature that attacked this turn", even one gone since).</summary>
    public HashSet<(CardId Card, int Version, int Turn)> AttackersThisTurn { get; } = new();

    /// <summary>Spells (object versions) that enter with a finality counter as they resolve ("that artifact enters with a finality counter on it").</summary>
    public HashSet<(CardId Card, int Version)> FinalityOnEnter { get; } = new();

    /// <summary>Spells that gained sunburst ("that spell gains sunburst"): the permanent they become has one more instance of it (rule 702.44).</summary>
    public HashSet<(CardId Card, int Version)> SunburstOnEnter { get; } = new();

    /// <summary>Spells (as these objects on the stack) whose permanent enters tapped ("if you cast a spell this way, that artifact enters tapped").</summary>
    public HashSet<(CardId Card, int Version)> EntersTappedFromStack { get; } = new();

    /// <summary>"When that creature dies this turn, …": delayed triggers watching one creature (as that object) for the rest of the turn.</summary>
    public List<(CardId Card, int Version, int Turn, CardId Source, PlayerId Controller, Abilities.TriggeredAbility Ability, bool UnderControllersControl, bool OrExiled)> WhenDiesThisTurn { get; } = new();

    /// <summary>"Whenever that creature is dealt damage this turn, …" (a delayed triggered ability about that object, for that turn).</summary>
    public List<(CardId Card, int Version, int Turn, CardId Source, PlayerId Controller, Abilities.TriggeredAbility Ability)> WhenDealtDamageThisTurn { get; } = new();

    /// <summary>"When that token leaves the battlefield, …": delayed abilities watching one object (rule 603.7c), used once.</summary>
    public List<LeavesWatch> WhenLeaves { get; } = new();

    /// <summary>"Gains harmonize until end of turn. Its harmonize cost is equal to its mana cost": cards in graveyards, as those objects.</summary>
    public List<(CardId Card, int Version, int Turn)> HarmonizeGranted { get; } = new();

    /// <summary>Permanents assimilated by a source object, as those objects ("the Borg assimilated with this Saga").</summary>
    public List<(CardId Source, int SourceVersion, CardId Card, int Version)> Assimilated { get; } = new();

    /// <summary>Attack taxes on attacking a player until that player's next turn.</summary>
    public List<(PlayerId Protected, Mana.ManaCost Tax, bool PlaneswalkersToo)> AttackTaxesUntilNextTurn { get; } = new();

    /// <summary>"Players can't cast [filter] spells until the end of your next turn": whose next turn, and the turn it was made.</summary>
    public List<(Abilities.ObjectFilter Spells, PlayerId Until, int MadeOnTurn)> SpellsForbiddenUntilEndOfNextTurn { get; } = new();

    /// <summary>"[A player] can't cast [filter] spells during their next turn": the first turn of theirs after the one it was made on.</summary>
    public List<(PlayerId Player, Abilities.ObjectFilter Spells, int MadeOnTurn)> CantCastDuringNextTurn { get; } = new();

    /// <summary>"Each token that would be created under an opponent's control this turn is created under your control instead": for whom, and the turn.</summary>
    public List<(PlayerId Player, int Turn, CardId Source)> TokensCreatedForThisTurn { get; } = new();

    /// <summary>"The next time target creature adapts this turn, it adapts as though it had no +1/+1 counters on it."</summary>
    public HashSet<(CardId Card, int Version, int Turn)> AdaptsAsWithoutCounters { get; } = new();

    /// <summary>"Until your next turn, your opponents can't cast spells from anywhere other than their hands": the restricted player and whose next turn ends it.</summary>
    public List<(PlayerId Restricted, PlayerId Until)> CastOnlyFromHand { get; } = new();

    /// <summary>"Until your next turn, players can't play cards from their hand": one entry per such effect, the player whose next turn ends it.</summary>
    public List<PlayerId> NoPlaysFromHandUntil { get; } = new();

    /// <summary>"Once during each of your turns, you may cast … from your graveyard": the permanents (as these objects) whose permission was used, by turn.</summary>
    public HashSet<(CardId Source, int Version, int Turn)> GraveyardCastsUsed { get; } = new();

    /// <summary>The land and the spell already played this turn through each permanent that lets cards put into graveyards from libraries be played.</summary>
    public HashSet<(CardId Source, int Version, int Turn, bool Land)> MilledPlaysUsed { get; } = new();

    /// <summary>The permanents whose "once each turn, you may cast … from the top of your library" was used, by turn.</summary>
    public HashSet<(CardId Source, int Version, int Turn)> LibraryTopCastsUsed { get; } = new();

    /// <summary>Lore counters put on a permanent (object version) during a turn: "during any turn you put a lore counter on this Saga".</summary>
    public HashSet<(CardId Card, int Version, int Turn)> LoreCounterTurns { get; } = new();

    /// <summary>"When you next cast a creature spell this turn, it gains haste / that creature enters with an additional +1/+1 counter."</summary>
    public List<(PlayerId Player, int Turn, bool Haste, int Counters)> NextCreatureSpell { get; } = new();

    /// <summary>"When you lose control of that Equipment this turn, if it's attached to a creature you control, unattach it": the permanent, the player, the turn and the delayed ability's source.</summary>
    public List<(CardId Card, int Version, PlayerId Player, int Turn, CardId Source)> UnattachWhenControlLost { get; } = new();

    /// <summary>Emblems in the command zone (rule 114).</summary>
    public List<CardId> Emblems { get; } = new();

    /// <summary>Emblems that end with the turn ("whenever you attack this turn, …").</summary>
    public List<CardId> EmblemsUntilEndOfTurn { get; } = new();

    /// <summary>Emblems that last until their owner's next turn begins.</summary>
    public List<CardId> EmblemsUntilOwnersNextTurn { get; } = new();

    /// <summary>Emblems that last until the end of their owner's next turn, with the turn they were made.</summary>
    public List<(CardId Emblem, int MadeOnTurn)> EmblemsUntilEndOfOwnersNextTurn { get; } = new();

    /// <summary>"Creatures [Attacker] controls can't attack [Subtype] planeswalkers [Protected] controls this turn."</summary>
    public List<(PlayerId Attacker, PlayerId Protected, string Subtype, int Turn)> PlaneswalkerAttackBans { get; } = new();

    /// <summary>Permanents that entered and still need their "as this enters, choose..." choice.</summary>
    public List<(CardId Card, int Version)> PendingEnterChoices { get; } = new();

    /// <summary>Creatures that entered attacking by a replacement and still need their controller to choose whom they attack (rule 508.4).</summary>
    public List<(CardId Card, int Version)> PendingAttackDefenderChoices { get; } = new();

    /// <summary>Objects that are exiled instead if they would die this turn.</summary>
    public HashSet<(CardId Card, int Version)> ExileIfDies { get; } = new();

    /// <summary>Players whose opponents' creatures are exiled instead if they would die this turn.</summary>
    public HashSet<PlayerId> OpponentsCreaturesExileIfDie { get; } = new();

    /// <summary>The turn during which every creature that would die is exiled instead ("If a creature would die this turn, exile it instead").</summary>
    public int AllCreaturesExileIfDieTurn { get; set; }

    /// <summary>Permanents (card, version) that are exiled instead if they would leave the battlefield, for as long as they stay.</summary>
    public HashSet<(CardId Card, int Version)> ExileIfLeaves { get; } = new();

    /// <summary>"Until end of turn, you may cast [filter] spells from your graveyard": the player, the turn and what they may cast.</summary>
    public List<GraveyardCastRight> GraveyardCastRights { get; } = new();

    public List<PlayersGraveyardCastRight> PlayersGraveyardCastRights { get; } = new();

    /// <summary>"Creatures without flying can't block this turn": filters (with the player whose effect it is) for this turn.</summary>
    public List<(Abilities.ObjectFilter Filter, PlayerId Controller, int Turn)> CantBlockThisTurn { get; } = new();

    /// <summary>"Target creature can't block this creature this turn": the blocker and the attacker it can't block, for that turn.</summary>
    public List<(CardId Blocker, int BlockerVersion, CardId Attacker, int AttackerVersion, int Turn)> CantBlockSourceThisTurn { get; } = new();

    /// <summary>
    /// "It can't have counters put on it for as long as this creature remains on the battlefield" / "that player can't get counters":
    /// the object or player (card and version, or player) and the permanent (card and version) whose presence keeps the ban.
    /// </summary>
    public List<(CardId? Card, int CardVersion, PlayerId? Player, CardId Source, int SourceVersion)> CounterBans { get; } = new();

    /// <summary>"Until end of turn, if a [creature] would enter the battlefield and it wasn't cast, exile it instead": the filter, the effect's controller and the turn.</summary>
    public List<(Abilities.ObjectFilter Filter, PlayerId Controller, int Turn)> ExileUncastEntering { get; } = new();

    /// <summary>Phased-out permanents (rule 702.26), with the player whose untap step phases them in.</summary>
    public List<(CardId Card, PlayerId Controller)> PhasedOut { get; } = new();

    /// <summary>Phased-out permanents that phase in when the source leaves the battlefield, not during an untap step.</summary>
    public List<(CardId Card, CardId Source, int SourceVersion, bool Tap)> PhasedOutUntilLeaves { get; } = new();

    /// <summary>Creatures to be sacrificed by their controllers at end of combat (the Ring's third ability).</summary>
    public List<(CardId Card, int Version)> SacrificeAtEndOfCombat { get; } = new();

    /// <summary>Permanents that can't be sacrificed this turn ("you can't sacrifice those creatures this turn"), with the player that applies to.</summary>
    public List<(CardId Card, int Version, PlayerId Player, int Turn)> CantSacrificeThisTurn { get; } = new();

    /// <summary>Objects (card, version) that are exiled instead if they would be put into a graveyard ("if that spell would be put into a graveyard, exile it instead").</summary>
    public HashSet<(CardId Card, int Version)> ExileInsteadOfGraveyard { get; } = new();

    /// <summary>"If [that spell] is countered this way, put that card onto the battlefield under your control instead of into its owner's graveyard."</summary>
    public Dictionary<(CardId Card, int Version), PlayerId> BattlefieldInsteadOfGraveyard { get; } = new();

    /// <summary>Spells cast with "if that spell would be put into a graveyard, put it on the bottom of its owner's library instead".</summary>
    public HashSet<(CardId Card, int Version)> BottomInsteadOfGraveyard { get; } = new();

    /// <summary>Spells (card, version on the stack) that have these abilities once they enter ("if you do, it gains '…'").</summary>
    public Dictionary<(CardId Card, int Version), IReadOnlyList<Abilities.AbilityDefinition>> AbilitiesOnEnter { get; } = new();

    /// <summary>Spells that will be these creature types in addition to their other types once they enter (by their version on the stack).</summary>
    public Dictionary<(CardId Card, int Version), IReadOnlyList<string>> SubtypesOnEnter { get; } = new();

    /// <summary>Spells (card, version) exiled with time counters instead of going to the graveyard as they resolve, gaining suspend.</summary>
    public Dictionary<(CardId Card, int Version), int> SuspendOnResolution { get; } = new();

    /// <summary>Spells exiled with a counter of this kind instead of going to the graveyard as they resolve.</summary>
    public Dictionary<(CardId Card, int Version), Abilities.CounterKind> ExileWithCounterOnResolution { get; } = new();

    /// <summary>"Exile that spell instead of putting it into your graveyard as it resolves. If you do, it becomes plotted."</summary>
    public HashSet<(CardId Card, int Version)> PlotOnResolution { get; } = new();

    /// <summary>"The next time you cast an instant or sorcery spell from your hand this turn, put that card into your hand instead of into your graveyard as it resolves": the player and the turn.</summary>
    public List<(PlayerId Player, int Turn)> NextInstantSorceryFromHandToHand { get; } = new();

    /// <summary>"You can't cast more than one spell this way each turn": the permanents whose exiled cards were cast from this turn.</summary>
    public HashSet<(CardId Holder, int Version, int Turn)> ExiledWithSpellsCast { get; } = new();

    /// <summary>"Permanents you control can't be the targets of [blue or black] spells your opponents control this turn": the player, the turn and the spells.</summary>
    public List<(PlayerId Player, int Turn, Abilities.ObjectFilter Spells)> PermanentsUntargetableBySpells { get; } = new();

    /// <summary>"Spells you control can't be countered by [matching] spells this turn, and creatures you control can't be the targets of [matching] spells this turn."</summary>
    public List<(PlayerId Player, int Turn, Abilities.ObjectFilter Spells)> WardedFromSpells { get; } = new();

    /// <summary>Spells (as cast) that go to their owner's hand instead of the graveyard as they resolve.</summary>
    public HashSet<(CardId Card, int Version)> ToHandOnResolution { get; } = new();

    /// <summary>Spells exiled as they resolve and returned to their owner's hand at the next end step, with the permanent whose ability does it.</summary>
    public Dictionary<(CardId Card, int Version), CardId> ExileThenToHandOnResolution { get; } = new();

    /// <summary>"You may exile that spell instead of putting it into its owner's graveyard as it resolves": the permanent it's exiled with and who chooses.</summary>
    public Dictionary<(CardId Card, int Version), (CardId Source, int SourceVersion, PlayerId? Chooser)> ExileWithSourceOnResolution { get; } = new();

    /// <summary>Permanents exiled at end of combat ("exile the token at end of combat").</summary>
    public List<(CardId Card, int Version)> ExileAtEndOfCombat { get; } = new();

    /// <summary>Turn in which players can't cast spells (-1: none).</summary>
    public int SpellsForbiddenTurn { get; set; } = -1;

    /// <summary>
    /// "Noncreature spells your opponents cast cost {2} more to cast until your next turn": spells matching the filter cast by an
    /// opponent of <c>Owner</c> cost that much more, until <c>Owner</c>'s next turn begins.
    /// </summary>
    public List<(PlayerId Owner, Abilities.ObjectFilter Spells, int Amount)> OpponentSpellTaxesUntilYourNextTurn { get; } = new();

    /// <summary>"The next time one or more enchantment creatures you control enter this turn, each enters with N additional +1/+1 counters": (player, turn, N).</summary>
    public List<(PlayerId Player, int Turn, int Counters)> NextEnchantmentCreaturesEnterWithCounters { get; } = new();

    /// <summary>"Your opponents can't cast spells with the same mana value as that spell until your next turn": (owner, forbidden player, mana value).</summary>
    public List<(PlayerId Owner, PlayerId Player, int ManaValue)> ManaValuesForbiddenUntilYourNextTurn { get; } = new();

    /// <summary>"Until your next turn, your opponents can't cast spells with the chosen name": whose next turn ends it, who can't cast, and the name.</summary>
    public List<(PlayerId Owner, PlayerId Player, string Name)> NamesForbiddenUntilYourNextTurn { get; } = new();

    /// <summary>"Until your next turn, target player can't cast noncreature spells": (whose next turn ends it, the player).</summary>
    public List<(PlayerId Owner, PlayerId Restricted)> NoncreatureForbiddenUntilYourNextTurn { get; } = new();

    /// <summary>"The next time you would draw a card this turn, [effects] instead": one shield each, used up by the draw it replaces.</summary>
    public List<DrawShield> NextDrawShields { get; } = new();

    /// <summary>Players who can't cast spells during a given turn ("your opponents can't cast spells this turn").</summary>
    public List<(PlayerId Player, int Turn)> SpellsForbiddenFor { get; } = new();

    /// <summary>Players who can't activate abilities (mana abilities included) on that turn.</summary>
    public List<(PlayerId Player, int Turn)> AbilitiesForbiddenFor { get; } = new();

    /// <summary>Players who play with their hand revealed on that turn.</summary>
    public List<(PlayerId Player, int Turn)> HandsRevealedFor { get; } = new();

    /// <summary>"You may play lands and cast spells from that player's hand this turn": who may, whose hand, which turn.</summary>
    public List<(PlayerId Player, PlayerId HandOwner, int Turn)> PlayFromHandOf { get; } = new();

    /// <summary>"You may look at the top card of their library any time, you may play the top card of their library, and you may spend mana as though it
    /// were mana of any color to cast spells this way": who may, whose library, which turn.</summary>
    public List<(PlayerId Player, PlayerId Owner, int Turn)> PlayFromLibraryTopOf { get; } = new();

    /// <summary>"You may play a card you own from outside the game this turn": one card for each entry.</summary>
    public List<(PlayerId Player, int Turn)> PlayOneFromOutside { get; } = new();

    /// <summary>"Your opponents can't cast noncreature spells this turn."</summary>
    public List<(PlayerId Player, int Turn)> NoncreatureSpellsForbiddenFor { get; } = new();

    /// <summary>Delayed abilities that trigger at the beginning of the next upkeep.</summary>
    public List<DelayedTrigger> AtNextUpkeep { get; } = new();

    /// <summary>Delayed abilities "at end of combat" (rule 603.7): they trigger as the next end of combat step begins.</summary>
    public List<DelayedTrigger> AtEndOfCombat { get; } = new();

    /// <summary>"At the beginning of the next combat this turn": the delayed ability and the turn it was made in (it lapses when that turn ends).</summary>
    public List<(DelayedTrigger Trigger, int Turn)> AtNextCombatThisTurn { get; } = new();

    /// <summary>
    /// The paradigm delayed abilities (rule 702.192a): each triggers at the beginning of each of its controller's precombat main phases for
    /// the rest of the game, and copies the spell as it resolved (<see cref="ParadigmTrigger.Spell"/>), whatever happened to its card since.
    /// </summary>
    public List<ParadigmTrigger> Paradigms { get; } = new();

    /// <summary>
    /// The epic delayed abilities (rule 702.50a): each triggers at the beginning of each of its controller's upkeeps for the rest of the game
    /// and copies the spell as it resolved, except for its epic ability.
    /// </summary>
    public List<EpicTrigger> Epics { get; } = new();

    /// <summary>"Any player may pay {2} for that player to ignore this effect until end of turn": the player, the permanent (its version) and the turn.</summary>
    public HashSet<(PlayerId Player, CardId Card, int Version, int Turn)> SearchBanIgnored { get; } = new();

    /// <summary>Spells exiled with delay counters (<see cref="DelayedSpell"/>).</summary>
    public List<DelayedSpell> DelayedSpells { get; } = new();

    /// <summary>Delayed abilities "at the beginning of your next main phase" (precombat or postcombat), for their controller.</summary>
    public List<(CardId Card, int Version, Mana.ManaCost Cost)> MadnessCosts { get; } = new();

    public List<DelayedTrigger> AtYourNextMainPhase { get; } = new();

    /// <summary>"When each opponent casts their first spell of the game": delayed abilities from opening-hand reveals, for the whole game.</summary>
    public List<DelayedTrigger> WhenOpponentCastsFirstSpellOfGame { get; } = new();

    /// <summary>"Whenever that creature deals combat damage to a player this combat": the delayed ability (about the creature) and the combat (<see cref="CombatSerial"/>).</summary>
    public List<(DelayedTrigger Trigger, int Combat)> WhenDealsCombatDamageThisCombat { get; } = new();

    /// <summary>"Whenever that creature attacks [the monarch] this turn": delayed abilities about one creature, with the turn they last.</summary>
    public List<(DelayedTrigger Trigger, int Turn)> WhenAttacksThisTurn { get; } = new();

    /// <summary>"Whenever a creature you control deals combat damage to a player this turn, …": the delayed ability (about an object, e.g. the exiled card) and the turn.</summary>
    public List<(DelayedTrigger Trigger, int Turn)> WhenYourCreatureDealsCombatDamageThisTurn { get; } = new();

    /// <summary>"When you next cast a [filter] spell this turn, [ability]" from a mana ability: the delayed ability, the spells it waits for and the turn.</summary>
    public List<(DelayedTrigger Trigger, Abilities.ObjectFilter Spells, int Turn)> WhenNextCast { get; } = new();

    /// <summary>"Whenever you cast a spell this turn, …": delayed abilities that trigger on every such spell this turn.</summary>
    public List<(DelayedTrigger Trigger, Abilities.ObjectFilter Spells, int Turn)> WheneverCastThisTurn { get; } = new();

    /// <summary>The controllers of the Auras attached to a creature as it died (the card and its version in the graveyard): "for each Aura you controlled that was attached to it".</summary>
    public Dictionary<(CardId Card, int Version), List<PlayerId>> AurasAtDeath { get; } = new();

    /// <summary>The names of the spells each player controlled that have resolved this game (paradigm's "the first time … has resolved").</summary>
    public HashSet<(PlayerId Player, string Name)> ResolvedSpellNames { get; } = new();

    /// <summary>Delayed abilities that trigger at the beginning of the next end step, with an amount worked out when they were made.</summary>
    public List<DelayedTrigger> AtNextEndStepTriggers { get; } = new();

    /// <summary>Delayed abilities "at the beginning of that player's next declare attackers step", with that player.</summary>
    public List<(DelayedTrigger Trigger, PlayerId Whose)> AtNextDeclareAttackers { get; } = new();

    /// <summary>"At the beginning of the next end step, exile that token unless …": per token made.</summary>
    public List<(CardId Source, PlayerId Controller, CardId Token, int TokenVersion, IReadOnlyList<Abilities.Effect> Effects, Abilities.Condition? Unless, int? SourceTransforms)> AtNextEndStepEffects { get; } = new();

    /// <summary>"When you next cast a creature spell of that type this turn, that creature enters with an additional +1/+1 counter."</summary>
    public List<(PlayerId Player, string Type, int Turn)> NextCreatureSpellBonus { get; } = new();

    /// <summary>Cast creature spells (card, version on the stack) that enter with additional +1/+1 counters.</summary>
    public Dictionary<(CardId Card, int Version), int> ExtraCountersOnEnter { get; } = new();

    /// <summary>Counters of other kinds a spell's permanent enters with ("that planeswalker enters with an additional loyalty counter").</summary>
    public List<(CardId Card, int Version, Abilities.CounterKind Kind, int Count)> OtherExtraCountersOnEnter { get; } = new();

    /// <summary>Creature spells (card, version on the stack) that gained bloodthirst N: the total N, checked as they enter.</summary>
    public Dictionary<(CardId Card, int Version), int> GrantedBloodthirst { get; } = new();

    /// <summary>Creature spells on the stack that gain haste and a sacrifice at the beginning of the end step as they enter ("it gains haste and 'At the beginning of the end step, sacrifice this creature'").</summary>
    public HashSet<(CardId Card, int Version)> HasteAndSacrificeOnEnter { get; } = new();

    /// <summary>The last turn each player created tokens ("the first time you would create one or more tokens each turn").</summary>
    public Dictionary<PlayerId, int> TokensCreatedOnTurn { get; } = new();

    /// <summary>Delayed abilities waiting for a given player's next end step (and the turn they were made, so it's a later one).</summary>
    public List<(DelayedTrigger Trigger, PlayerId Whose, int MadeOnTurn, bool MadeDuringEndStep)> AtPlayersNextEndStep { get; } = new();

    /// <summary>Permanents whose damage is prevented while a source stays.</summary>
    public List<DamagePrevention> DamagePreventions { get; } = new();

    /// <summary>Objects combat damage to which is prevented this turn.</summary>
    public HashSet<(CardId Card, int Version)> CombatDamagePrevented { get; } = new();

    /// <summary>"This creature assigns no combat damage this combat": the creature and the combat (<see cref="CombatSerial"/>).</summary>
    public List<(CardId Card, int Version, int Combat)> NoCombatDamageThisCombat { get; } = new();

    /// <summary>Creatures (as objects) that "can't attack this combat".</summary>
    public List<(CardId Card, int Version, int Combat)> CreaturesCantAttackThisCombat { get; } = new();

    /// <summary>"This creature can't attack those players or planeswalkers they control this combat."</summary>
    public List<(CardId Card, int Version, PlayerId Player, int Combat)> CreatureCantAttackPlayerThisCombat { get; } = new();

    /// <summary>Creatures (as objects) that "block this combat if able".</summary>
    public List<(CardId Card, int Version, int Combat)> BlocksThisCombat { get; } = new();

    /// <summary>"This turn, each creature you control enters with N additional +1/+1 counters on it."</summary>
    public List<(PlayerId Player, int Count, int Turn)> CreaturesEnterWithCountersThisTurn { get; } = new();

    /// <summary>Creatures (as objects) that "can't block this combat".</summary>
    public List<(CardId Card, int Version, int Combat)> CantBlockThisCombat { get; } = new();

    public int TurnNumber { get; set; }
    public PlayerId ActivePlayer { get; set; }
    public PlayerId? PriorityPlayer { get; set; }
    public Step Step { get; set; }
    public CombatState? Combat { get; set; }

    /// <summary>Creatures that died this turn (morbid).</summary>
    public int CreaturesDiedThisTurn { get; set; }

    /// <summary>A nonland permanent (anyone's) left the battlefield this turn (for void).</summary>
    public bool NonlandPermanentLeftThisTurn { get; set; }

    /// <summary>A spell (anyone's) was cast for its warp cost this turn ("a spell was warped this turn", for void).</summary>
    public bool SpellWarpedThisTurn { get; set; }

    /// <summary>The creatures that died this turn (each as it last existed on the battlefield).</summary>
    public List<CardId> CreatureDeathsThisTurn { get; } = new();

    /// <summary>Nontoken creatures that died this turn.</summary>
    public int NontokenCreaturesDiedThisTurn { get; set; }

    /// <summary>Permanents sacrificed this turn by all players.</summary>
    public int PermanentsSacrificedThisTurn { get; set; }

    /// <summary>
    /// "You control target player during that player's next turn" effects waiting for that turn (rule 722.1): the most recent
    /// one applies when the player's next turn begins, so a skipped turn doesn't use them up.
    /// </summary>
    public List<(PlayerId Controlled, PlayerId Controller, long Timestamp)> PendingPlayerControl { get; } = new();

    /// <summary>"After that turn, that player takes an extra turn": the players who will, once the next turn they actually take is over (one entry for each such turn).</summary>
    public List<PlayerId> ExtraTurnAfterNextTurn { get; } = new();

    /// <summary>The player controlling the active player during this turn (rule 722), or null: the active player controls themselves.</summary>
    public PlayerId? ActivePlayerControlledBy { get; set; }

    /// <summary>"You control target opponent during their next combat phase": waiting for that player's next combat phase.</summary>
    public List<(PlayerId Controlled, PlayerId Controller, long Timestamp)> PendingCombatControl { get; } = new();

    /// <summary>A combat phase's control of the active player is in effect: who controlled them before it (restored as it ends).</summary>
    public (PlayerId? Before, bool Active) CombatControl { get; set; }

    /// <summary>The player <paramref name="viewer"/> controls this turn (rule 722), if any: they see what that player sees (722.3).</summary>
    public PlayerId? PlayerControlledBy(PlayerId viewer) =>
        ActivePlayerControlledBy == viewer && ActivePlayer != viewer && !GetPlayer(viewer).HasLost ? ActivePlayer : null;

    /// <summary>Permanents (tokens too) put into a graveyard from the battlefield this turn: gravestorm (rule 702.69a).</summary>
    public int PermanentsPutIntoGraveyardThisTurn { get; set; }

    /// <summary>Artifacts (tokens too) put into graveyards from the battlefield this turn.</summary>
    public int ArtifactsPutIntoGraveyardThisTurn { get; set; }

    /// <summary>Cards (not tokens or copies) put into exile from anywhere this turn: "if one or more cards were put into exile this turn".</summary>
    public int CardsPutIntoExileThisTurn { get; set; }

    /// <summary>Blocks declared this turn: (blocker, its version, attacker, its version).</summary>
    public List<(CardId Blocker, int BlockerVersion, CardId Attacker, int AttackerVersion)> BlocksThisTurn { get; } = new();

    /// <summary>The turn during which damage can't be prevented.</summary>
    public int DamageCantBePreventedTurn { get; set; } = -1;
    /// <summary>"Players can't gain life this turn": the turn it applies to.</summary>
    public int PlayersCantGainLifeTurn { get; set; } = -1;

    /// <summary>"Your opponents can't gain life this turn": the player whose opponents can't, and the turn.</summary>
    public List<(PlayerId Player, int Turn)> OpponentsCantGainLifeThisTurn { get; } = new();

    /// <summary>The turn during which permanents enter tapped ("Permanents enter tapped this turn"), or -1.</summary>
    public int PermanentsEnterTappedTurn { get; set; } = -1;

    /// <summary>"[Creature] attacks [player] this turn if able": the creature (card, version), the player and the turn.</summary>
    public List<(CardId Card, int Version, PlayerId Player, int Turn)> AttackPlayerRequirements { get; } = new();

    /// <summary>"Until the end of your next turn, [creature] attacks that player each combat if able": over once the next turn of Until ends.</summary>
    public List<(CardId Card, int Version, PlayerId Player, PlayerId Until, int MadeOnTurn)> AttackPlayerUntilEndOfNextTurn { get; } = new();

    /// <summary>"Attacks that player this combat if able": the creature, the player and the combat (<see cref="CombatSerial"/>).</summary>
    public List<(CardId Card, int Version, PlayerId Player, int Combat)> AttackPlayerThisCombat { get; } = new();

    /// <summary>"Attacks this combat if able": the creature and the combat (<see cref="CombatSerial"/>).</summary>
    public List<(CardId Card, int Version, int Combat)> AttacksThisCombat { get; } = new();

    /// <summary>"Can't block with more than one creature this combat": the player and the combat (<see cref="CombatSerial"/>).</summary>
    public List<(PlayerId Player, int Combat)> OneBlockerThisCombat { get; } = new();

    /// <summary>"Creatures your opponents control block this turn if able, and you choose how those creatures block": that player, the turn and the source.</summary>
    public List<(PlayerId Chooser, int Turn, CardId Source)> BlocksChosenThisTurn { get; } = new();

    /// <summary>"Target creature blocks that creature this combat if able": the blocker, the attacker and the combat.</summary>
    public List<(CardId Blocker, int BlockerVersion, CardId Attacker, int AttackerVersion, int Combat)> BlockRequirementsThisCombat { get; } = new();

    /// <summary>Combats begun this game, numbering each one.</summary>
    public int CombatSerial { get; set; }

    /// <summary>
    /// "Target creature attacks this turn if able": the creature attacks in the first combat this turn in which it's able to (the
    /// entry goes once it has attacked).
    /// </summary>
    public List<(CardId Card, int Version, int Turn)> AttacksThisTurnIfAble { get; } = new();

    /// <summary>For the next combat this turn: the creature attacks if able and can't attack this player or their planeswalkers.</summary>
    public List<(CardId Card, int Version, PlayerId Protected, int Turn)> NextCombatRules { get; } = new();

    /// <summary>
    /// "Doesn't untap during its controller's next untap step" (no player) or "during [player]'s next untap step": the
    /// permanent (card, version) and the player whose next untap step it is.
    /// </summary>
    public List<(CardId Card, int Version, PlayerId? Player)> SkipNextUntap { get; } = new();

    /// <summary>"Creatures target opponent controls attack this turn if able": the player and the turn.</summary>
    public HashSet<(PlayerId Player, int Turn)> CreaturesAttackThisTurn { get; } = new();

    /// <summary>"[Permanents] you control don't untap during your next untap step": whose step, and which of the permanents they control then.</summary>
    public List<(PlayerId Player, Abilities.ObjectFilter Filter)> DontUntapNextStep { get; } = new();

    /// <summary>"Doesn't untap during its controller's untap step for as long as you control [source]": the permanent, the source and the player who must keep controlling it.</summary>
    public List<(CardId Card, int Version, CardId Source, int SourceVersion, PlayerId Controller)> DoesntUntapWhileControlled { get; } = new();

    /// <summary>"Doesn't untap during its controller's untap step for as long as [source] remains tapped": ends when the source untaps or leaves.</summary>
    public List<(CardId Card, int Version, CardId Source, int SourceVersion)> DoesntUntapWhileSourceTapped { get; } = new();

    /// <summary>Goaded creatures (card, version) and who goaded them, until that player's next turn (rule 701.15).</summary>
    public List<(CardId Card, int Version, PlayerId Goader)> Goads { get; } = new();

    /// <summary>Goads that last for the rest of the game.</summary>
    public List<(CardId Card, int Version, PlayerId Goader)> GoadsForever { get; } = new();

    /// <summary>"Until your next turn, creatures your opponents control attack each combat if able and attack a player other than you if able": the players with such an effect.</summary>
    public List<PlayerId> OpponentsCreaturesMustAttackOthers { get; } = new();

    /// <summary>"Until your next turn, each creature attacks each combat if able and attacks a player other than you if able": those players.</summary>
    public List<PlayerId> EachCreatureMustAttackOthers { get; } = new();

    /// <summary>"Whenever a creature dies this turn, …": delayed triggers of a source for the turn they were made in.</summary>
    public List<(CardId Source, PlayerId Controller, Abilities.TriggeredAbility Ability, int Turn)> CreatureDiesThisTurnTriggers { get; } = new();

    /// <summary>"Until your next turn, whenever …": delayed triggered abilities, ended as their controller's next turn begins.</summary>
    public List<(CardId Source, PlayerId Controller, Abilities.TriggeredAbility Ability)> UntilYourNextTurnTriggers { get; } = new();

    /// <summary>"At the beginning of the next end step, target … [does something to] that creature": the delayed ability (with its targets) and the object it's about.</summary>
    public List<(CardId Source, PlayerId Controller, CardId About, int AboutVersion, Abilities.TriggeredAbility Ability, int SourceTransforms)> AtNextEndStepTargeted { get; } = new();

    /// <summary>"Whenever a creature you control deals combat damage to that player this turn": the watched player, if any.</summary>
    public List<(CardId Source, PlayerId Controller, Abilities.TriggeredAbility Ability, int Turn, PlayerId? Player)> CombatDamageThisTurnTriggers { get; } = new();


    /// <summary>Damage prevention shields that last this turn.</summary>
    public List<PreventionShield> PreventionShields { get; } = new();

    /// <summary>Damage redirection shields that last this turn.</summary>
    public List<RedirectShield> RedirectShields { get; } = new();

    /// <summary>"All damage that would be dealt this turn to you and permanents you control is dealt to the chosen permanent instead (if it's still on the battlefield)".</summary>
    public List<(PlayerId Controller, CardId Card, int Version, int Turn)> DamageSpongesThisTurn { get; } = new();
    public int NextRedirectShieldId { get; set; } = 1;

    /// <summary>"If a source you control would deal damage this turn to an opponent or a permanent an opponent controls, it deals triple that damage instead."</summary>
    public List<(PlayerId Player, int Turn)> DamageTripled { get; } = new();

    /// <summary>"If any source you control would deal damage … this turn, it deals double that damage instead": one entry per such effect.</summary>
    public List<(PlayerId Player, int Turn)> DamageDoubled { get; } = new();

    /// <summary>The monarch (rule 724), if there is one, and the object standing for the monarch's inherent triggered abilities.</summary>
    public PlayerId? Monarch { get; set; }

    /// <summary>Whether it's day (true) or night (false); null: neither (rule 731.1).</summary>
    public bool? IsDay { get; set; }

    /// <summary>How many spells the previous turn's active player cast during that turn; null before there is one.</summary>
    public int? PreviousTurnActiveSpells { get; set; }

    /// <summary>"Until your next turn, you may cast creature spells as though they had flash, and each creature you control enters with an additional +1/+1 counter on it."</summary>
    public List<(PlayerId Player, int Counters)> CreaturesUntilNextTurn { get; } = new();

    /// <summary>"Until your next turn, you … gain protection from that player."</summary>
    public List<(PlayerId Player, PlayerId From)> PlayerProtectionsUntilYourNextTurn { get; } = new();

    /// <summary>Attachments whose controller chooses a color as they become attached, not asked yet.</summary>
    public List<(CardId Card, int Version)> PendingAttachChoices { get; } = new();

    /// <summary>"Your maximum hand size is reduced by three for the rest of the game."</summary>
    public List<(PlayerId Player, int By, long Timestamp)> MaximumHandSizeReductions { get; } = new();

    /// <summary>The extra turns (their place in <see cref="ExtraTurns"/>) during which damage can't be prevented.</summary>
    public List<int> UnpreventableExtraTurns { get; } = new();

    public CardId? MonarchDesignation { get; set; }

    /// <summary>Cards exiled "until an opponent becomes the monarch", with the player whose ability exiled them.</summary>
    public List<(CardId Card, int Version, PlayerId Controller)> ExiledUntilOpponentIsMonarch { get; } = new();

    /// <summary>Damage dealt this turn, after prevention and replacement: each source and target by object (card, version), with the turn.</summary>
    public List<DamageRecord> DamageLog { get; } = new();

    /// <summary>Spells cast this turn by all players (storm).</summary>
    public int SpellsCastThisTurnCount { get; set; }

    /// <summary>Combats begun this turn (for "this combat").</summary>
    public int CombatsThisTurn { get; set; }

    /// <summary>"[Attacking player] can't attack [protected player] this combat" (turn, combat number).</summary>
    public List<(PlayerId Attacker, PlayerId Protected, int Turn, int Combat)> CantAttackThisCombat { get; } = new();

    /// <summary>"Creatures that player controls can't attack you or planeswalkers you control until your next turn": ends as the protected player's turn begins.</summary>
    public List<(PlayerId Attacker, PlayerId Protected)> CantAttackUntilProtectedsTurn { get; } = new();

    /// <summary>"Creatures other than [it] can't attack this turn": every other creature, whenever it entered.</summary>
    public List<(CardId Card, int Version, int Turn)> OnlyMayAttackThisTurn { get; } = new();

    /// <summary>"If [matching permanents] would enter under an opponent's control this turn, they enter under your control instead."</summary>
    public List<(long Id, PlayerId Controller, Abilities.ObjectFilter Filter, int Turn, CardId Source)> EnterUnderYourControl { get; } = new();

    /// <summary>"Until end of turn, all damage that would be dealt to you and creatures you control is dealt to the chosen creature instead."</summary>
    public List<(PlayerId Controller, CardId Card, int Version, int Turn)> RedirectToChosenThisTurn { get; } = new();

    /// <summary>"All damage that would be dealt to it this turn is dealt to target creature instead": from which object, to which one.</summary>
    public List<(CardId From, int FromVersion, CardId To, int ToVersion)> DamageMovedThisTurn { get; } = new();

    /// <summary>"Until your next turn, all damage that would be dealt to creatures you control is dealt to that creature instead."</summary>
    public List<(PlayerId Controller, CardId Card, int Version)> RedirectCreaturesUntilYourNextTurn { get; } = new();

    /// <summary>"If a permanent you control would be put into a graveyard from the battlefield this turn, exile it instead. Return it … at the beginning of the next end step."</summary>
    public List<(PlayerId Controller, int Turn)> DyingPermanentsReturn { get; } = new();

    /// <summary>Abilities cards gained as they were exiled ("Exile this. If you do, it gains …"), while they stay that object in exile.</summary>
    public List<(CardId Card, int Version, Abilities.TriggeredAbility Ability)> ExiledCardAbilities { get; } = new();

    /// <summary>"The next time one or more creatures or planeswalkers enter this turn, they enter as copies of the chosen creature": the creature, and the turn.</summary>
    public List<(CardId Card, int Version, int Turn, int Id)> NextEnteringAreCopies { get; } = new();

    /// <summary>"That player can't attack you or permanents you control during their next turn": the attacker's next turn after <c>Made</c>.</summary>
    public List<(PlayerId Attacker, PlayerId Protected, int Made)> CantAttackDuringNextTurn { get; } = new();

    /// <summary>Cards put into a graveyard by a surveil (with their version there, and the turn): "cards in your graveyard you've surveilled this turn".</summary>
    public List<(CardId Card, int Version, int Turn)> SurveilledIntoGraveyard { get; } = new();

    /// <summary>Restrictions lasting while a source remains or a counter stays (<see cref="LingeringRestriction"/>).</summary>
    public List<LingeringRestriction> LingeringRestrictions { get; } = new();

    /// <summary>Permanents their controller sacrifices at the beginning of the next cleanup step.</summary>
    public List<(CardId Card, int Version)> SacrificeAtNextCleanup { get; } = new();

    public bool IsGameOver { get; set; }
    public PlayerId? Winner { get; set; }

    public GameState(IReadOnlyList<Player> players)
    {
        Players = players;
    }

    public Player GetPlayer(PlayerId id) => Players[id.Value];

    public Card GetCard(CardId id) => Cards[id];

    public IEnumerable<Player> LivingPlayers => Players.Where(p => !p.HasLost);

    public IEnumerable<Card> PermanentsControlledBy(PlayerId player) =>
        Battlefield.Select(GetCard).Where(c => c.Controller == player);

    /// <summary>"During your turn, your opponents can't cast spells or activate abilities of artifacts, creatures, or enchantments": <paramref name="player"/> is such an opponent now.</summary>
    public bool OpponentLockedDuringActiveTurn(PlayerId player) =>
        player != ActivePlayer && OpponentsOf(ActivePlayer).Contains(player)
        && PermanentsControlledBy(ActivePlayer).Any(c => c.HasTextAbilities && (c.Definition.ExtraRules & global::Arcanum.Engine.Cards.ExtraRules.OpponentsCantCastOrActivateDuringYourTurn) != 0);

    /// <summary><paramref name="player"/> can't activate this permanent's abilities now (an artifact, creature or enchantment, during the turn of a player who forbids it).</summary>
    public bool ActivationLockedFor(Card source, PlayerId player) =>
        AbilitiesForbiddenFor.Contains((player, TurnNumber)) ||
        (NamesThatCantActivate.Count > 0 && NamesThatCantActivate.Any(n => HasName(source, n))) ||
        source.Zone == Zone.Battlefield && (source.IsArtifact || source.IsCreature || source.Is(global::Arcanum.Engine.Cards.CardType.Enchantment)) && OpponentLockedDuringActiveTurn(player);

    /// <summary>Next living player after <paramref name="from"/> in turn order.</summary>
    public PlayerId NextLivingPlayer(PlayerId from)
    {
        for (int i = 1; i <= Players.Count; i++)
        {
            var candidate = Players[(from.Value + i) % Players.Count];
            if (!candidate.HasLost) return candidate.Id;
        }
        return from;
    }

    /// <summary>Living players in APNAP order starting with the active player (rule 101.4).</summary>
    public IEnumerable<PlayerId> ApnapOrder()
    {
        for (int i = 0; i < Players.Count; i++)
        {
            var p = Players[(ActivePlayer.Value + i) % Players.Count];
            if (!p.HasLost) yield return p.Id;
        }
    }

    public IEnumerable<PlayerId> OpponentsOf(PlayerId player) =>
        LivingPlayers.Where(p => p.Id != player).Select(p => p.Id);
}

/// <summary>A one-time draw replacement: <paramref name="Effects"/> (with the targets chosen as it was created) instead of <paramref name="Player"/>'s next draw this turn.</summary>
public sealed record DrawShield(PlayerId Player, CardId Source, int Turn, IReadOnlyList<Abilities.Effect> Effects, IReadOnlyList<ChosenTarget> Targets, string Text);
