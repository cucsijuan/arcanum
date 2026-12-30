// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Mana;

namespace Arcanum.Engine.Abilities;

/// <summary>A spell's effect or one of a permanent's abilities: what it targets and what it does.</summary>
public abstract record AbilityDefinition
{
    public IReadOnlyList<TargetSpec> Targets { get; init; } = Array.Empty<TargetSpec>();
    public IReadOnlyList<Effect> Effects { get; init; } = Array.Empty<Effect>();

    /// <summary>Rules text shown to players (e.g. on the stack).</summary>
    public string Text { get; init; } = "";

    /// <summary>For an ability granted by another permanent ("Equipped creature has ..."): that permanent.</summary>
    public Core.CardId? GrantedBy { get; init; }

    /// <summary>Eminence: a triggered ability that works from the command zone too.</summary>
    public bool FromCommandZone { get; init; }

    /// <summary>"This ability can't be copied."</summary>
    public bool CantBeCopied { get; init; }

    /// <summary>
    /// A Class's level section (rule 716.2c): the ability exists only while the Class is at this level or higher. 0 or 1:
    /// always (the first section, and the "[cost]: Level N" abilities themselves).
    /// </summary>
    public int ClassLevel { get; init; }

    /// <summary>
    /// "Max speed — [ability]" (rule 702.178a): "As long as you have max speed, this object has [ability]." The object has it only while
    /// the player whose speed counts (its controller, or its owner outside the battlefield and the stack) has speed 4.
    /// </summary>
    public bool MaxSpeed { get; init; }

    /// <summary>
    /// A Class's abilities with each level section after the lower ones (stable otherwise), so the abilities it has at any
    /// level are a prefix of its printed list and activation indices mean the same in both.
    /// </summary>
    public static IReadOnlyList<AbilityDefinition> InClassLevelOrder(IReadOnlyList<AbilityDefinition> abilities) =>
        abilities.Any(a => a.ClassLevel > 1) ? abilities.OrderBy(a => Math.Max(1, a.ClassLevel)).ToList() : abilities;

    /// <summary>
    /// For a triggered ability, an intervening "if" clause (rule 603.4): it triggers only if the condition holds,
    /// and does nothing on resolution unless it still holds. Null: unconditional.
    /// </summary>
    public Condition? Condition { get; init; }

    /// <summary>
    /// For a modal spell or ability ("Choose one —"): the modes. The controller picks <see cref="ModeCount"/>
    /// of them (or between 1 and that many when <see cref="UpToModes"/>) as it is cast, activated or put on the
    /// stack; <see cref="Targets"/> and <see cref="Effects"/> are then the chosen modes' ones, in order.
    /// </summary>
    public IReadOnlyList<Mode>? Modes { get; init; }

    public int ModeCount { get; init; } = 1;

    /// <summary>"Choose one or more" / "choose one or both": fewer modes than <see cref="ModeCount"/> may be picked.</summary>
    public bool UpToModes { get; init; }

    /// <summary>"Choose up to one —" / "choose any number —" on a triggered ability: no mode may be chosen (the ability is then removed, rule 603.3c).</summary>
    public bool ZeroModesAllowed { get; init; }

    /// <summary>"You may choose two": exactly <see cref="ModeCount"/> modes or none, and with none the ability does nothing (603.3c).</summary>
    public bool MayChooseModes { get; init; }

    /// <summary>"Choose one that hasn't been chosen": each mode can be chosen only once for this object.</summary>
    public bool ModesOncePerObject { get; init; }

    /// <summary>"Choose one that hasn't been chosen this turn".</summary>
    public bool ModesOncePerTurn { get; init; }

    /// <summary>"You may choose the same mode more than once."</summary>
    public bool ModesMayRepeat { get; init; }

    /// <summary>"Choose up to five {P} worth of modes": the pawprints the chosen modes may add up to; 0 for other modal abilities.</summary>
    public int PawprintBudget { get; init; }

    /// <summary>"Choose one at random": the mode is picked at random among those that can be chosen (rule 700.2).</summary>
    public bool RandomMode { get; init; }

    /// <summary>"Choose one at random. If [this holds], you choose one instead."</summary>
    public Condition? RandomModeUnless { get; init; }

    /// <summary>One more mode may be chosen if this holds as it is cast ("if you control a Wizard, you may choose two instead").</summary>
    public Condition? ExtraModeIf { get; init; }

    /// <summary>"Choose up to X, where X is …": the number of modes, counted as the modes are chosen.</summary>
    public Quantity? ModeCountFrom { get; init; }

    /// <summary>"Choose one. If [this holds], choose one or more instead": any number of the modes, at least one.</summary>
    public Condition? AllModesIf { get; init; }

    /// <summary>A rule tying the targets together.</summary>
    public TargetRule TargetRule { get; init; }

    /// <summary>"Any number of target creature cards with total mana value 6 or less": the chosen targets' total mana value is at most this.</summary>
    public int? TargetsTotalManaValueAtMost { get; init; }

    /// <summary>"When you do, put any number of target creature cards with total mana value X or less …": the limit is the trigger's amount.</summary>
    public bool TargetsTotalManaValueAtMostTriggerAmount { get; init; }

    /// <summary>"Any number of target creature cards with total power 10 or less".</summary>
    public int? TargetsTotalPowerAtMost { get; init; }

    /// <summary>"Target nonland permanent of that player's choice": the player the trigger is about chooses the targets (still legal for the ability's controller).</summary>
    public bool TargetsChosenByTriggeredPlayer { get; init; }

    /// <summary>What this spell does when kicked, when that changes its targets ("instead any number of target creatures").</summary>
    public AbilityDefinition? WhenKicked { get; init; }

    /// <summary>The spell as it is when its optional additional cost was paid ("If this spell's additional cost was paid, choose both instead").</summary>
    public AbilityDefinition? WhenAdditionalCostPaid { get; init; }
}

/// <summary>Constraints between the targets of one spell or ability.</summary>
public enum TargetRule
{
    None,
    /// <summary>Every target is a different object or player ("each of up to two other targets").</summary>
    AllDifferent,
    /// <summary>The targets are controlled by different players.</summary>
    DifferentControllers,
    /// <summary>Every target card is in the same graveyard ("from a single graveyard").</summary>
    SameGraveyard,
    /// <summary>Each target card is in the graveyard of the player targeted before it ("X target cards from target player's graveyard").</summary>
    TargetPlayersGraveyard,
    /// <summary>The targets share a card type ("two target nonland permanents that share a card type").</summary>
    ShareCardType,
    /// <summary>Different objects controlled by the same player ("another target creature that player controls").</summary>
    SameController,
    /// <summary>Different objects that share a creature type ("two target creature cards that share a creature type").</summary>
    ShareCreatureType,
    /// <summary>Different objects with different names ("up to six target creature cards with different names").</summary>
    DifferentNames,
    /// <summary>Different objects with different mana values ("any number of target creature cards that each have a different mana value").</summary>
    DifferentManaValues,
}

/// <summary>One mode of a modal spell or ability.</summary>
public sealed record Mode(string Text, IReadOnlyList<TargetSpec> Targets, IReadOnlyList<Effect> Effects)
{
    /// <summary>Tiered (rule 702.183): the additional cost paid for casting the spell with this mode chosen.</summary>
    public Mana.ManaCost? Cost { get; init; }

    /// <summary>The {P} (pawprint) symbols before this mode: what it uses of the spell's pawprint budget.</summary>
    public int Pawprints { get; init; }

    /// <summary>A rule between this mode's own targets ("two target creature cards that share a creature type").</summary>
    public TargetRule TargetRule { get; init; }
}

/// <summary>What an instant or sorcery does when it resolves.</summary>
public sealed record SpellAbility : AbilityDefinition
{
    /// <summary>"Exile [this spell]" as its last instruction: it goes to exile instead of the graveyard.</summary>
    public bool ExileAfterResolving { get; init; }
}

/// <summary>Costs of an activated ability, e.g. "{1}{R}, {T}, Sacrifice this".</summary>
public sealed record AbilityCost(ManaCost Mana, bool Tap = false, bool SacrificeSelf = false)
{
    /// <summary>{Q}, the untap symbol (rule 107.6): untap this permanent; only a tapped one can, and a creature's only after its controller's turn began with it (302.6).</summary>
    public bool UntapSelf { get; init; }

    /// <summary>Other costs: discard, sacrifice another permanent, pay life.</summary>
    public ExtraCost? Extra { get; init; }

    /// <summary>"Exile this card from your graveyard" / "Return this card from your graveyard": the ability works from the graveyard.</summary>
    public bool FromGraveyard { get; init; }

    /// <summary>"Activate only if this is on the battlefield or in your graveyard": the ability works from both zones.</summary>
    public bool AlsoFromGraveyard { get; init; }

    /// <summary>Remove this many counters (of <see cref="RemoveCounterKind"/>) from the source.</summary>
    public int RemoveCounters { get; init; }

    public CounterKind RemoveCounterKind { get; init; } = CounterKind.PlusOnePlusOne;

    /// <summary>"Exile this [permanent]" as a cost.</summary>
    public bool ExileSelf { get; init; }

    /// <summary>"Put this card from your graveyard on the bottom of your library" as the cost of an ability activated from the graveyard.</summary>
    public bool BottomFromGraveyard { get; init; }

    /// <summary>"Discard X cards" as a cost: X is announced (rule 601.2b) and that many cards are discarded.</summary>
    public bool DiscardX { get; init; }

    /// <summary>"Pay X life": X as announced for the ability's other costs (rule 601.2b via 602.2b).</summary>
    public bool PayLifeX { get; init; }

    /// <summary>"Pay X {E}": X is announced as the ability is activated (before targets), up to the energy the player has.</summary>
    public bool EnergyX { get; init; }

    /// <summary>"Exile X cards from your graveyard": X as announced.</summary>
    public bool ExileGraveyardX { get; init; }

    /// <summary>"Sacrifice X Squirrels" as a cost: X is announced and that many matching permanents (<see cref="Extra"/>'s filter) are sacrificed.</summary>
    public bool SacrificeX { get; init; }

    /// <summary>"Remove X counters from an artifact or creature you control": X is announced and X counters are removed from one permanent matching <see cref="Extra"/>'s filter.</summary>
    public bool RemoveCountersX { get; init; }

    /// <summary>"Remove all [kind] counters from this": X is how many it has, with nothing to choose.</summary>
    public bool RemoveSelfCountersAll { get; init; }

    /// <summary>
    /// "Exile a creature card from your graveyard and pay its mana cost": the mana to pay is the mana cost of the card exiled for the
    /// <see cref="Extra"/> cost, which is chosen first. A card with no mana cost can't be exiled for it (rule 118.6).
    /// </summary>
    public bool PaysExiledCardsManaCost { get; init; }

    /// <summary>"Remove any number of +1/+1 counters from this creature": X of <see cref="RemoveCounterKind"/>, chosen as it's activated.</summary>
    public bool RemoveSelfCountersX { get; init; }

    /// <summary>"Tap X untapped tokens you control" as a cost: X is announced and that many matching permanents (<see cref="Extra"/>'s tap filter) are tapped.</summary>
    public bool TapX { get; init; }

    /// <summary>"Reveal X white cards from your hand" as a cost: X is announced and that many matching cards (<see cref="Extra"/>'s reveal filter) are revealed.</summary>
    public bool RevealX { get; init; }

    /// <summary>Ninjutsu (rule 702.49): activated from the hand (or, for commander ninjutsu, the command zone) by returning an unblocked attacker you control to its owner's hand.</summary>
    public bool Ninjutsu { get; init; }

    /// <summary>A loyalty ability's cost: +N / −N loyalty counters (null: not a loyalty ability, rule 606).</summary>
    public int? Loyalty { get; init; }

    /// <summary>A loyalty cost of −X ("−X: … X damage"): X is chosen as it's activated, at most the loyalty it has.</summary>
    public bool LoyaltyX { get; init; }

    /// <summary>"Put a [kind] counter on this" as a cost.</summary>
    public int AddCounters { get; init; }
    public CounterKind AddCounterKind { get; init; } = CounterKind.PlusOnePlusOne;

    /// <summary>"Return this [permanent] to its owner's hand" as a cost.</summary>
    public bool ReturnSelfToHand { get; init; }

    /// <summary>"Unattach an Equipment from [this]" as a cost: the Equipment is remembered ("that Equipment's mana value").</summary>
    public bool UnattachEquipment { get; init; }

    /// <summary>"Unattach [this Equipment]" as the cost of an ability it grants ("Equipped creature has '{T}, Unattach ~: …'").</summary>
    public bool UnattachGranter { get; init; }

    /// <summary>"Unattach this Equipment" as the cost of the Equipment's own ability: it must be attached to a permanent.</summary>
    public bool UnattachSelf { get; init; }

    /// <summary>"Put this creature on the bottom of its owner's library" as a cost.</summary>
    public bool SelfToLibraryBottom { get; init; }

    /// <summary>"Exert this creature" as a cost: it won't untap during its controller's next untap step (rule 701.39).</summary>
    public bool ExertSelf { get; init; }

    /// <summary>"Tap [the permanent that granted this ability]" as a cost ("Tap this equipment").</summary>
    public bool TapGranter { get; init; }

    /// <summary>"Exile [the permanent that granted this ability]" as a cost (an Equipment's granted "Exile [this Equipment]: …").</summary>
    public bool ExileGranter { get; init; }

    /// <summary>"Sacrifice [the permanent that granted this ability]" as a cost (an Equipment's granted "{3}, {T}, Sacrifice [this Equipment]: …").</summary>
    public bool SacrificeGranter { get; init; }

    /// <summary>Activated from the hand by discarding this card (cycling, rule 702.29).</summary>
    public bool FromHand { get; init; }

    /// <summary>With <see cref="FromHand"/>: exiling this card from the hand face down is part of the cost instead (foretell, rule 702.143a).</summary>
    public bool ExileFaceDown { get; init; }

    /// <summary>With <see cref="FromHand"/>: "Exile this card from your hand" is the cost (face up), instead of discarding it.</summary>
    public bool ExileFromHand { get; init; }

    /// <summary>With <see cref="FromHand"/>: the card stays in the hand ("{4}: Put this card from your hand onto the battlefield").</summary>
    public bool StaysInHand { get; init; }

    /// <summary>With <see cref="StaysInHand"/>: "Reveal this card from your hand" is part of the cost (forecast, rule 702.57a).</summary>
    public bool RevealFromHand { get; init; }

    /// <summary>With <see cref="FromHand"/>: plotting (rule 702.170a): the card is exiled from the hand face up and becomes plotted.</summary>
    public bool Plot { get; init; }

    /// <summary>{S} symbols: each paid with one mana from a snow source (rule 107.4h).</summary>
    public int SnowMana { get; init; }

    public static readonly AbilityCost TapOnly = new(ManaCost.Zero, Tap: true);
}

/// <summary>"[Cost]: [Effect]." (rule 602).</summary>
public sealed record ActivatedAbility : AbilityDefinition
{
    public required AbilityCost Cost { get; init; }

    /// <summary>"Activate only if this card is exiled": the ability works only while its card is in exile (and only there).</summary>
    public bool FromExile { get; init; }

    /// <summary>
    /// "Equip—Pay {3} or remove a counter from this Equipment": the costs its controller chooses between as it activates the ability
    /// (<see cref="Cost"/> is the first), with how each is shown.
    /// </summary>
    public IReadOnlyList<(AbilityCost Cost, string Label)>? CostOptions { get; init; }

    /// <summary>"For each mana in this ability's activation cost, you may tap an untapped creature you control rather than pay that mana."</summary>
    public bool TapCreaturesForMana { get; init; }

    /// <summary>"Waterbend {N}: …": the generic mana of the cost (with its X) is a waterbend cost, so untapped artifacts and creatures the activator controls may be tapped to pay for {1} each.</summary>
    public bool Waterbend { get; init; }

    /// <summary>"X can't be 0": the smallest X that can be announced.</summary>
    public int MinX { get; init; }

    /// <summary>"X is the mana value of that card": X isn't chosen, it's this quantity as the ability is activated (rule 107.3b).</summary>
    public Quantity? XIs { get; init; }

    /// <summary>"Activate only as a sorcery."</summary>
    public bool SorcerySpeed { get; init; }

    /// <summary>A special action (rule 116), not an activated ability: done at once when the costs are paid, without using the stack.</summary>
    public bool SpecialAction { get; init; }

    /// <summary>Only when its card could begin to be cast from where it is (suspend, rule 702.62a): the card's own timing, flash included.</summary>
    public bool TimingAsCast { get; init; }

    /// <summary>"Activate only once each turn."</summary>
    public bool OncePerTurn { get; init; }

    /// <summary>"Activate only once" (for as long as the permanent stays on the battlefield).</summary>
    public bool OnlyOnce { get; init; }

    /// <summary>An exhaust ability (rule 702.177a): activated only once (<see cref="OnlyOnce"/>), and "exhaust ability" for the cards that refer to them.</summary>
    public bool Exhaust { get; init; }

    /// <summary>A boast ability (rule 702.142a): "Activate only if this creature attacked this turn and only once each turn."</summary>
    public bool Boast { get; init; }

    /// <summary>
    /// Power-up: "This ability costs {X} less to activate, where X is this permanent's mana cost, if it entered the battlefield this turn.
    /// Activate only once." (with <see cref="OnlyOnce"/>).
    /// </summary>
    public bool PowerUp { get; init; }

    /// <summary>An outlast ability (rule 702.107a), for "whenever you activate this creature's outlast ability".</summary>
    public bool Outlast { get; init; }

    /// <summary>"Only your opponents may activate this ability": its controller's opponents may, its controller may not (rule 602.1b).</summary>
    public bool OnlyOpponents { get; init; }

    /// <summary>"Any player may activate this ability": its controller and every other player may (rule 602.1b); the player who activates it controls it.</summary>
    public bool AnyPlayer { get; init; }

    /// <summary>"Only the player this creature is attacking may activate this ability."</summary>
    public bool OnlyAttackedPlayer { get; init; }

    /// <summary>"Activate only if [condition]."</summary>
    public Condition? ActivationCondition { get; init; }

    /// <summary>An equip ability (rule 702.6): affected by "equip abilities you activate cost less" effects.</summary>
    public bool IsEquip { get; init; }

    /// <summary>A cycling or typecycling ability (rule 702.29): activating it is cycling the card ("when you cycle this card").</summary>
    public bool IsCycling { get; init; }

    /// <summary>"This ability costs {1} less to activate for each [filter] you control."</summary>
    public ObjectFilter? CostReductionPer { get; init; }

    /// <summary>"This ability costs {1} less to activate for each +1/+1 counter on creatures you control": the permanents whose +1/+1 counters count.</summary>
    public ObjectFilter? CostReductionPerCountersOn { get; init; }

    /// <summary>"This ability costs {1} less to activate for each page counter on this artifact": the counter kind on the source.</summary>
    public CounterKind? CostReductionPerSourceCounter { get; init; }

    /// <summary>"This ability costs {X} less to activate, where X is the power of the creature it targets."</summary>
    public bool CostReductionPerTargetPower { get; init; }

    /// <summary>"This ability costs {1} less to activate for each +1/+1 counter on the creature it targets."</summary>
    public bool CostReductionPerTargetCounter { get; init; }

    /// <summary>"This ability costs {1} less to activate for each color of the creature it targets" (before targets are chosen, the best legal one).</summary>
    public bool CostReductionPerTargetColor { get; init; }

    /// <summary>
    /// "Sacrifice a creature you control with mana value X: return target creature card with mana value X plus 1": X is announced first (rule 601.2b),
    /// then the sacrifice must have mana value X and the target mana value X plus <see cref="TargetManaValueOffset"/>.
    /// </summary>
    public bool XFromSacrificedManaValue { get; init; }

    /// <summary>"Discard a card with mana value X: … target [spell] with mana value X": X is announced first, among the mana values of the cards in hand.</summary>
    public bool XFromDiscardedManaValue { get; init; }

    /// <summary>"Exile one or more other [ExileYouControl] you control with total mana value X": X is the total of the permanents chosen to exile;
    /// its targets have mana value X or less.</summary>
    public bool XFromExiledManaValue { get; init; }
    public int TargetManaValueOffset { get; init; }

    /// <summary>With <see cref="XFromSacrificedManaValue"/>: "target … with mana value less than X" instead of exactly X plus the offset.</summary>
    public bool TargetManaValueBelowX { get; init; }

    /// <summary>"This ability costs {N} less to activate if [condition]."</summary>
    public Condition? CostReductionIf { get; init; }

    /// <summary>"This ability costs {N} less to activate if it targets two creatures you control" (N is <c>CostReductionAmount</c>).</summary>
    public bool CostReductionIfTargetsTwoOfYours { get; init; }

    /// <summary>"This ability costs {1} less to activate if it targets a creature with power 3 or less" (before targets: the best legal one).</summary>
    public ObjectFilter? CostReductionIfTargets { get; init; }

    /// <summary>"Spend only mana of the chosen color to activate this ability": its generic mana is paid with the source's chosen color.</summary>
    public bool OnlyChosenColorMana { get; init; }
    public int CostReductionAmount { get; init; }

    /// <summary>"This ability costs {1}{U} less to activate if …": the mana (colored symbols too) <see cref="CostReductionIf"/> takes off.</summary>
    public Mana.ManaCost? CostReductionMana { get; init; }

    /// <summary>"This ability costs {X} less to activate, where X is …": generic mana less by this quantity.</summary>
    public Quantity? CostReductionFrom { get; init; }
}

/// <summary>"[Spells matching the filter] you cast cost {N} less to cast" while the source is on the battlefield.</summary>
/// <summary>"Activated abilities of Foods you control cost {1} less to activate" / "Equip abilities you activate cost {1} less" (generic mana only).</summary>
public sealed record AbilityCostReduction(ObjectFilter Sources, int Amount, bool EquipOnly) : AbilityDefinition
{
    /// <summary>Only while this holds ("during your turn, … equip abilities you activate cost {1} less").</summary>
    public Condition? While { get; init; }

    /// <summary>"Activated abilities of creatures cost {1} less": it applies to every player's abilities, not only its controller's.</summary>
    public bool AllPlayers { get; init; }

    /// <summary>"Plotting cards from your hand costs {2} less": only the plot special action (rule 702.170a).</summary>
    public bool PlotOnly { get; init; }

    /// <summary>"Activated abilities of [creature] cards in your graveyard cost {1} less to activate."</summary>
    public bool InYourGraveyard { get; init; }

    /// <summary>"Ninjutsu abilities you activate cost {1} less to activate": only ninjutsu (and commander ninjutsu) abilities.</summary>
    public bool NinjutsuOnly { get; init; }

    /// <summary>"Exhaust abilities of other permanents you control cost {2} less to activate": only exhaust abilities.</summary>
    public bool ExhaustOnly { get; init; }

    /// <summary>"Cycling abilities you activate cost {2} less": only cycling abilities (typecycling too).</summary>
    public bool CyclingOnly { get; init; }

    /// <summary>"Abilities you activate that aren't mana abilities cost {2} less."</summary>
    public bool NotManaAbilities { get; init; }

    /// <summary>"Boast abilities you activate cost {1} less": only boast abilities.</summary>
    public bool BoastOnly { get; init; }

    /// <summary>"Power-up abilities of other creatures you control cost {3} less to activate": only power-up abilities.</summary>
    public bool PowerUpOnly { get; init; }

    /// <summary>"The first activated ability of an artifact you activate each turn costs {2} less to activate."</summary>
    public bool FirstOfArtifactEachTurn { get; init; }

    /// <summary>"Equip abilities you activate that target [this] cost {2} less": only when the ability targets the reducer itself.</summary>
    public bool TargetingSelf { get; init; }

    /// <summary>
    /// "The first activated ability you activate during your turn that targets a creature you control costs {N} less": it must target a creature its
    /// activator controls, on their turn, and be the first such activation that turn.
    /// </summary>
    public bool FirstTargetingYourCreatureOnYourTurn { get; init; }

    /// <summary>"Cost {X} less, where X is [this creature]'s power": the amount, worked out for the reducer (instead of <see cref="Amount"/>).</summary>
    public Quantity? AmountFrom { get; init; }

    /// <summary>"This effect can't reduce the mana in that cost to less than one mana."</summary>
    public bool LeavesOneMana { get; init; }
}

/// <summary>"[Spells matching the filter] cost {N} more to cast" (every player's, while the source is on the battlefield).</summary>
public sealed record SpellCostIncrease(ObjectFilter Spells, int Amount) : AbilityDefinition
{
    /// <summary>"Spells … enchanted player casts cost {N} more": only that player pays it.</summary>
    public bool EnchantedPlayerOnly { get; init; }

    /// <summary>"Costs {1} more to cast for each other spell that player has cast this turn": <see cref="Amount"/> times that count.</summary>
    public bool PerOtherSpellThisTurn { get; init; }

    /// <summary>"… except during its controller's turn": only spells cast on another player's turn cost more.</summary>
    public bool ExceptOnCastersTurn { get; init; }

    /// <summary>"During your turn, …": the increase applies only while this holds for the source's controller.</summary>
    public Condition? While { get; init; }
}

/// <summary>
/// "Spells your opponents cast that target a [filter] you control cost {N} more to cast" (<see cref="Spells"/>) and "abilities your
/// opponents activate that target a [filter] you control cost {N} more to activate" (<see cref="Abilities"/>): once per spell or ability,
/// however many such permanents it targets.
/// </summary>
public sealed record TargetingCostIncrease(ObjectFilter Targeted, int Amount) : AbilityDefinition
{
    public bool Spells { get; init; }
    public bool Abilities { get; init; }

    /// <summary>"… that target you or a permanent you control": targeting the source's controller counts too.</summary>
    public bool OrYou { get; init; }

    /// <summary>Only while this holds (a Siege's chosen mode).</summary>
    public Condition? While { get; init; }
}

/// <summary>
/// "Abilities your opponents activate cost {1} more to activate unless they're mana abilities": activated abilities other than
/// mana abilities whose activator is an opponent of the source's controller (or any player, without <see cref="OpponentsOnly"/>).
/// </summary>
public sealed record AbilityCostIncrease(int Amount) : AbilityDefinition
{
    public bool OpponentsOnly { get; init; }
    public Condition? While { get; init; }

    /// <summary>
    /// "Activated abilities of sources with the chosen name cost {2} more to activate": only abilities of matching sources, mana
    /// abilities included (without it, mana abilities are left alone).
    /// </summary>
    public ObjectFilter? Sources { get; init; }
}

public sealed record SpellCostReduction(ObjectFilter Spells, int Amount) : AbilityDefinition
{
    /// <summary>"… less to cast for each card type they share with cards exiled with this."</summary>
    public bool PerTypeSharedWithExiled { get; init; }

    /// <summary>"Instant and sorcery spells cost {2} less to cast": every player's spells, not only its controller's.</summary>
    public bool AllPlayers { get; init; }

    /// <summary>The amount worked out from the source ("{X} less, where X is equipped creature's power").</summary>
    public Quantity? AmountFrom { get; init; }

    /// <summary>Only the first such spell each turn ("the first creature spell you cast each turn").</summary>
    public bool FirstOfTurn { get; init; }

    /// <summary>Only the Nth spell its controller casts each turn ("the second spell you cast each turn costs {2} less"), counting every spell.</summary>
    public int? NthOfTurn { get; init; }

    /// <summary>Those spells can also be cast as though they had flash.</summary>
    public bool GrantsFlash { get; init; }

    /// <summary>Only while this holds for its controller ("during your turn, spells you cast cost …").</summary>
    public Condition? While { get; init; }

    /// <summary>"Costs {U} less": the amount is of this color's mana, not generic (rule 118.7c).</summary>
    public Mana.ManaType? Color { get; init; }

    /// <summary>"Costs {W}{U}{B}{R}{G} less": the amount of each of these colors (rule 118.7c).</summary>
    public IReadOnlyList<Mana.ManaType>? Colors { get; init; }

    /// <summary>"(This can reduce generic costs.)": a colored amount the spell's colored requirement can't take reduces its generic part.</summary>
    public bool ReducesGeneric { get; init; }

    /// <summary>Eminence: it also works while its card is in the command zone.</summary>
    public bool FromCommandZone { get; init; }

    /// <summary>"Spells you cast that target a creature cost {2} less": only spells with a target matching this filter.</summary>
    public ObjectFilter? IfTargets { get; init; }

    /// <summary>"Spells your opponents cast that target this creature cost {1} less to cast": the reduction is for its controller's opponents.</summary>
    public bool OpponentsSpellsTargetingThis { get; init; }

    /// <summary>"Spells you cast that target enchanted player cost {1} less to cast."</summary>
    public bool IfTargetsEnchantedPlayer { get; init; }

    /// <summary>"Costs {1} less to cast for each creature it targets": the amount once for each different target matching this filter.</summary>
    public ObjectFilter? PerTarget { get; init; }
}

public enum TriggerEvent
{
    /// <summary>"When this enters" (the source itself enters the battlefield).</summary>
    EntersBattlefield,
    /// <summary>A reflexive trigger ("When you do, …"): created by an effect, never by an event.</summary>
    Reflexive,
    /// <summary>"When this dies" (the source goes from the battlefield to a graveyard).</summary>
    Dies,
    /// <summary>"Whenever this attacks".</summary>
    Attacks,
    /// <summary>"At the beginning of your upkeep".</summary>
    YourUpkeep,
    /// <summary>"At the beginning of your end step".</summary>
    YourEndStep,
    /// <summary>"Whenever this deals combat damage to a player".</summary>
    DealsCombatDamageToPlayer,
    /// <summary>"Whenever this blocks".</summary>
    Blocks,
    /// <summary>"Whenever this attacks or blocks".</summary>
    AttacksOrBlocks,
    /// <summary>"Whenever [another] creature [you control] enters" — matched against <see cref="TriggeredAbility.Filter"/>.</summary>
    CreatureEnters,
    /// <summary>"Whenever a land you control enters" (landfall).</summary>
    LandEnters,
    /// <summary>"Whenever [another] creature [you control] dies" — matched against <see cref="TriggeredAbility.Filter"/>.</summary>
    CreatureDies,
    /// <summary>"Whenever you gain life".</summary>
    YouGainLife,
    /// <summary>"Whenever you cast a [noncreature / instant or sorcery / ...] spell" — matched against the filter.</summary>
    YouCastSpell,
    /// <summary>"Whenever you play a land [from exile]" (rule 305.1: playing it, not putting it onto the battlefield) — matched against the filter.</summary>
    YouPlayLand,
    /// <summary>A delayed ability: "at the beginning of that player's next declare attackers step".</summary>
    NextDeclareAttackers,
    /// <summary>"Whenever you cast or copy an instant or sorcery spell" (magecraft): your spells as they're cast and the copies you make.</summary>
    YouCastOrCopySpell,
    /// <summary>"Whenever you win a coin flip".</summary>
    YouWinCoinFlip,
    /// <summary>"Whenever you roll one or more dice": once for each roll, the amount being its highest result.</summary>
    YouRollDice,
    /// <summary>"When you roll a natural 20" (rule 706.2a: the number on the die, before anything is added).</summary>
    YouRollNatural20,
    /// <summary>"Whenever you roll a die's highest natural result": for each such die.</summary>
    YouRollHighestNatural,
    /// <summary>"Whenever you complete a dungeon" (rule 309.7).</summary>
    YouCompleteDungeon,
    /// <summary>"When you move your venture marker into this room" (rule 309.4c): a dungeon's room abilities.</summary>
    DungeonRoomEntered,
    /// <summary>"Whenever you get one or more {E}": once for each time its controller gets energy counters.</summary>
    YouGetEnergy,
    /// <summary>"Whenever this creature deals damage to a player" (combat or noncombat; the triggered player is that player, the amount the damage).</summary>
    DealsDamageToPlayer,
    /// <summary>"Whenever an opponent is dealt damage": once for each source dealing damage to an opponent (the triggered player; the amount that source's damage).</summary>
    OpponentDealtDamage,
    /// <summary>
    /// "Whenever one or more creatures an opponent controls attack you and aren't blocked": once blockers are declared, once for each
    /// opponent with an unblocked creature attacking you (not your planeswalkers); <c>"triggeredPlayer"</c> is that opponent.
    /// </summary>
    AttackedUnblockedByOpponent,
    /// <summary>"At the beginning of combat on your turn".</summary>
    YourBeginCombat,
    /// <summary>"Whenever you attack" (one or more creatures you control attack).</summary>
    YouAttack,
    /// <summary>"Whenever one or more [filter] you control attack": once per declaration with any matching attacker (amount: how many).</summary>
    YouAttackWithMatching,
    /// <summary>"Whenever an opponent casts a [filter] spell" (the filter's controller is ignored).</summary>
    OpponentCastsSpell,
    /// <summary>"When each opponent casts their first spell of the game" (an opening-hand reveal's delayed ability).</summary>
    OpponentCastsFirstSpellOfGame,
    /// <summary>"Whenever a [filter] creature attacks" (another creature, usually one you control).</summary>
    CreatureAttacks,
    /// <summary>"Whenever an opponent loses life".</summary>
    OpponentLosesLife,
    /// <summary>"Whenever an opponent becomes the monarch" (rule 724): <c>"triggeredPlayer"</c> is that opponent. A player who already is the monarch doesn't become it again.</summary>
    OpponentBecomesMonarch,
    /// <summary>"Whenever day becomes night or night becomes day."</summary>
    DayNightChanges,
    /// <summary>"Whenever this creature trains": its training ability resolved and put one or more +1/+1 counters on it (rule 702.149c).</summary>
    Trains,
    /// <summary>"When you play a card exiled with this": a land played or a spell cast from among them.</summary>
    YouPlayExiledWithThis,
    /// <summary>"When [a player] does" about playing a card exiled with this, whoever plays it (the triggering player).</summary>
    PlayerPlaysExiledWithThis,
    /// <summary>"When you cast [a filter spell] this way" about casting spells from the top of your library through this permanent.</summary>
    YouCastFromLibraryTopWithThis,
    /// <summary>"Whenever a permanent you control is dealt damage" (once for each source; the amount is the damage).</summary>
    PermanentDealtDamage,
    /// <summary>"Whenever enchanted player … copies a spell."</summary>
    EnchantedPlayerCopiesSpell,
    /// <summary>"Whenever one or more creatures you control become the target of an activated ability": once for each such ability put on the stack; <c>"triggeredPlayer"</c> is its controller.</summary>
    CreaturesYouControlTargetedByActivatedAbility,
    /// <summary>"Whenever you draw a card" (with <see cref="TriggeredAbility.NthOfTurn"/>: "your second card each turn").</summary>
    YouDrawCard,
    /// <summary>"Whenever a [filter] creature deals combat damage to a player".</summary>
    CreatureDealsCombatDamageToPlayer,
    /// <summary>"Whenever a [filter] creature deals combat damage to a player or planeswalker".</summary>
    CreatureDealsCombatDamageToPlayerOrPlaneswalker,
    /// <summary>"Whenever a [filter] creature deals damage to a player or planeswalker" (any damage; the creature is "triggered").</summary>
    CreatureDealsDamageToPlayerOrPlaneswalker,
    /// <summary>"Whenever you reveal a [filter] card this way" (the first card drawn on each of your turns, <c>RevealsFirstDrawEachTurn</c>).</summary>
    YouRevealFirstDraw,
    /// <summary>"At the beginning of each end step" / "the end step".</summary>
    EachEndStep,
    /// <summary>"At the beginning of each combat".</summary>
    EachBeginCombat,
    /// <summary>"At the beginning of each upkeep".</summary>
    EachUpkeep,
    /// <summary>"Whenever one or more +1/+1 counters are put on [filter]" (this creature: filter "self").</summary>
    CountersPlaced,
    /// <summary>"Whenever this creature becomes tapped".</summary>
    BecomesTapped,
    /// <summary>"Whenever a player casts a spell" (any player, including you).</summary>
    AnyPlayerCastsSpell,
    /// <summary>"When you sacrifice this [permanent]".</summary>
    SelfSacrificed,
    /// <summary>"Whenever a source you control deals noncombat damage to an opponent".</summary>
    YourSourceDealsNoncombatDamageToOpponent,
    /// <summary>"Whenever a [filter] creature deals combat damage" (to anything).</summary>
    CreatureDealsCombatDamage,
    /// <summary>"Whenever this creature deals combat damage" (to anything).</summary>
    DealsCombatDamage,
    /// <summary>"Whenever this creature deals combat damage to a creature": that creature is "triggered".</summary>
    DealsCombatDamageToCreature,
    /// <summary>"Whenever an opponent discards a card".</summary>
    OpponentDiscards,
    /// <summary>"Whenever this permanent becomes untapped" / "Whenever [filter] becomes untapped".</summary>
    BecomesUntapped,
    /// <summary>"Whenever an opponent draws a card".</summary>
    OpponentDrawsCard,
    /// <summary>"At the beginning of each player's draw step".</summary>
    EachDrawStep,
    /// <summary>A Saga's chapter ability (rule 714.2): triggers when lore counters reach one of <see cref="TriggeredAbility.Chapters"/>.</summary>
    Chapter,
    /// <summary>"Whenever [another] [permanent matching the filter] enters" (any permanent type; tokens, artifacts, ...).</summary>
    PermanentEnters,
    /// <summary>"Whenever a [filter] card leaves your graveyard".</summary>
    LeavesGraveyard,
    /// <summary>"Whenever one or more cards are put into exile from your library and/or your graveyard" (with <c>batched</c>; filter controller: the owner).</summary>
    ExiledFromLibraryOrGraveyard,
    /// <summary>"Whenever one or more cards are put into exile from your graveyard" (with batched).</summary>
    ExiledFromGraveyard,
    /// <summary>"At the beginning of your first main phase" (precombat main).</summary>
    YourPrecombatMain,
    /// <summary>"At the beginning of each player's first main phase" (the triggering player is the active player).</summary>
    EachPrecombatMain,
    /// <summary>"When this is put into a graveyard from the battlefield" (any permanent, not only creatures).</summary>
    PutIntoGraveyard,
    /// <summary>"Whenever this becomes the target of a spell or ability an opponent controls".</summary>
    BecomesTargetOfOpponent,
    /// <summary>"Whenever you activate an ability of a [filter]".</summary>
    YouActivateAbility,
    /// <summary>"Whenever a player loses life".</summary>
    PlayerLosesLife,
    /// <summary>"Whenever you sacrifice a [filter]".</summary>
    YouSacrifice,
    /// <summary>"Whenever you forage" (rule 701.61).</summary>
    YouForage,
    /// <summary>"Whenever you give a gift" (rule 702.174).</summary>
    YouGiveGift,
    /// <summary>"Whenever you gain or lose life".</summary>
    YouGainOrLoseLife,
    /// <summary>"When this leaves the battlefield without dying" (to any zone but a graveyard).</summary>
    LeavesWithoutDying,
    /// <summary>"Whenever another creature you control leaves the battlefield without dying" (an observer of other permanents).</summary>
    PermanentLeavesWithoutDying,
    /// <summary>"Whenever a source you control deals damage to you".</summary>
    YourSourceDealsDamageToYou,
    /// <summary>"Whenever a creature deals damage to you" (combat or not): about that creature.</summary>
    CreatureDealsDamageToYou,

    /// <summary>"Whenever a permanent deals damage to you" (about the permanent, as it last existed if it left).</summary>
    PermanentDealsDamageToYou,

    /// <summary>"Whenever this becomes unattached from a permanent": about the permanent it was attached to (rule 701.3d: leaving the battlefield too).</summary>
    BecomesUnattached,

    /// <summary>"Whenever this creature blocks or becomes blocked": once a combat, however many creatures there are.</summary>
    BlocksOrBecomesBlocked,

    /// <summary>"Whenever you become the target of a spell" (anyone's).</summary>
    YouBecomeTargetOfSpell,
    /// <summary>"Whenever you expend N": as you spend your Nth total mana to cast spells this turn.</summary>
    YouExpend,
    /// <summary>"When this Class becomes level N" (rule 716.2d): N is the ability's own <see cref="AbilityDefinition.ClassLevel"/>.</summary>
    BecomesClassLevel,
    /// <summary>A creature an opponent controls would have died and was exiled instead by this permanent ("When you do, …").</summary>
    CreatureExiledInstead,
    /// <summary>A delayed ability: "at the beginning of the next upkeep".</summary>
    NextUpkeep,
    /// <summary>"Whenever this is dealt noncombat damage" (amount: the damage).</summary>
    DealtNoncombatDamage,
    /// <summary>"Whenever this creature is dealt combat damage" (once for each source; "batched" with "sumAmounts": once for all of it).</summary>
    DealtCombatDamage,
    /// <summary>"Whenever this creature becomes blocked".</summary>
    BecomesBlocked,
    /// <summary>"Whenever you scry" (amount: cards looked at).</summary>
    YouScry,
    /// <summary>
    /// "Whenever you commit a crime" (rule 700.13): you cast a spell, activate an ability or put a triggered ability on the stack
    /// that targets an opponent, something an opponent controls or a card in an opponent's graveyard; once for each.
    /// </summary>
    YouCommitCrime,
    /// <summary>"Whenever an opponent commits a crime" (rule 700.13): the opponent is the triggered player.</summary>
    OpponentCommitsCrime,
    /// <summary>"Whenever a [filter] card is put into a graveyard from anywhere" (any graveyard, the battlefield included).</summary>
    CardPutIntoAnyGraveyard,
    /// <summary>"Whenever you surveil."</summary>
    YouSurveil,
    /// <summary>"Whenever you discover" (the amount is the discover value).</summary>
    YouDiscover,
    /// <summary>"Whenever a creature you control explores" (the filter says which; the subject is the explorer).</summary>
    CreatureExplores,
    /// <summary>"Whenever a creature you control connives" (the filter says which; the subject is the conniver).</summary>
    CreatureConnives,
    /// <summary>"Whenever a creature you control explores a land card".</summary>
    CreatureExploresLand,
    /// <summary>"Whenever a creature you control explores a nonland card".</summary>
    CreatureExploresNonland,
    /// <summary>"When this is exiled from the battlefield while you're activating a craft ability" (it triggers from exile, looking back).</summary>
    ExiledForCraft,
    /// <summary>"Whenever you untap one or more permanents during your untap step" (the amount is how many).</summary>
    YouUntapDuringUntapStep,
    /// <summary>"Whenever [a permanent matching the filter] becomes tapped" (with batched: "one or more … become tapped").</summary>
    PermanentBecomesTapped,
    /// <summary>"Whenever you scry or surveil": one event for either.</summary>
    YouScryOrSurveil,

    /// <summary>"Whenever you win a clash" (any clash, whoever started it).</summary>
    YouWinClash,
    /// <summary>"Whenever you activate a loyalty ability" (amount: loyalty counters removed to activate it).</summary>
    YouActivateLoyaltyAbility,
    /// <summary>"Whenever an opponent activates a loyalty ability" (the triggered player is that opponent).</summary>
    OpponentActivatesLoyaltyAbility,
    /// <summary>"Whenever an opponent is dealt noncombat damage" (by any source; the opponent is the triggered player, the damage the amount).</summary>
    OpponentDealtNoncombatDamage,
    /// <summary>"When enchanted creature is dealt damage": once for each source dealing damage to the permanent this is attached to.</summary>
    AttachedDealtDamage,
    /// <summary>"When enchanted/equipped creature becomes tapped" (about that creature).</summary>
    AttachedBecomesTapped,
    /// <summary>"Whenever an opponent gains control of a permanent from you": the permanent is "triggered", that opponent "triggeredPlayer".</summary>
    OpponentGainsControlFromYou,
    /// <summary>"Whenever an opponent gains life".</summary>
    OpponentGainsLife,
    /// <summary>"Whenever a creature you control exploits a creature": the exploited (sacrificed) creature is "triggered", as it last existed.</summary>
    CreatureExploits,
    /// <summary>"When this creature exploits a creature": the exploited creature is "triggered"; it triggers even if it exploited itself (rule 603.10a).</summary>
    SelfExploits,
    /// <summary>"Whenever you copy a spell": the copies you make (not the spells you cast).</summary>
    YouCopySpell,
    /// <summary>"Whenever this deals damage": once for each damage event it deals damage in, with the total dealt ("that much").</summary>
    DealsDamage,
    /// <summary>"When the chosen creature leaves the battlefield" (the creature this permanent remembers, <c>rememberChosen</c>).</summary>
    ChosenCreatureLeaves,
    /// <summary>"When the chosen player loses the game."</summary>
    ChosenPlayerLoses,
    /// <summary>"Whenever a player loses the game".</summary>
    PlayerLoses,
    /// <summary>"At the beginning of each of your postcombat main phases."</summary>
    YourPostcombatMain,
    /// <summary>"At the beginning of each of your main phases" (precombat and postcombat).</summary>
    YourMainPhase,
    /// <summary>"Whenever a [filter] card is put into a graveyard from anywhere other than the battlefield."</summary>
    CardPutIntoGraveyardNotFromBattlefield,
    /// <summary>A card matching the filter is put into your graveyard from anywhere (with "batched": "one or more").</summary>
    CardPutIntoYourGraveyard,
    /// <summary>"Whenever equipped/enchanted creature attacks" (an Equipment's or Aura's own ability): the creature is "triggered".</summary>
    EquippedAttacks,
    /// <summary>"Whenever enchanted (or equipped) creature attacks or blocks".</summary>
    EquippedAttacksOrBlocks,
    /// <summary>"Whenever equipped creature deals combat damage to a player" (an Equipment's own ability): amount, that player.</summary>
    EquippedCombatDamageToPlayer,
    /// <summary>"Whenever one or more creatures deal combat damage to you".</summary>
    CombatDamageToYou,
    /// <summary>"When this card is put into your hand from your graveyard."</summary>
    PutIntoHandFromGraveyard,
    /// <summary>"Whenever combat damage is dealt to you or a planeswalker you control": once for each of them in a combat damage step, however many creatures deal it.</summary>
    CombatDamageToYouOrPlaneswalker,
    /// <summary>"When one or more of your opponents are dealt combat damage during your turn": once per combat damage step.</summary>
    OpponentsDealtCombatDamageDuringYourTurn,
    /// <summary>"Whenever your opponents are dealt combat damage" (any turn): once per combat damage step; batch: the creatures that dealt it.</summary>
    OpponentsDealtCombatDamage,
    /// <summary>"Whenever one or more [filter] you control deal damage to your opponents" (once per batch of damage; the trigger's players are those opponents).</summary>
    YourSourcesDealDamageToOpponents,
    /// <summary>"Whenever one or more [filter] you control deal damage to a player" (once per batch of damage).</summary>
    YourSourcesDealDamageToPlayers,
    /// <summary>"Whenever the final chapter ability of a Saga you control resolves".</summary>
    FinalChapterResolved,
    /// <summary>"Whenever the Ring tempts you".</summary>
    RingTemptsYou,
    /// <summary>"When this leaves the battlefield" (to any zone).</summary>
    LeavesBattlefield,
    /// <summary>"Whenever you choose a creature as your Ring-bearer".</summary>
    RingBearerChosen,
    /// <summary>"Whenever you create a token" (once per token).</summary>
    TokenCreated,
    /// <summary>"Whenever you create one or more [filter] tokens": once for each effect that creates them.</summary>
    TokensCreated,
    /// <summary>"Whenever one or more [filter] you control attack a player": once per player attacked (amount: how many).</summary>
    YouAttackPlayer,
    /// <summary>"When you attack enchanted opponent or a planeswalker they control or when they attack you or a planeswalker you control."</summary>
    AttackBetweenYouAndEnchanted,
    /// <summary>"Whenever enchanted player is attacked" (the player, not their planeswalkers; triggered player: the attacking player).</summary>
    EnchantedPlayerAttacked,
    /// <summary>"Whenever this creature deals damage to a [filter]" (subject: the creature dealt damage).</summary>
    DealsDamageToCreature,
    /// <summary>"Whenever a [filter] is dealt excess noncombat damage" (amount: the excess).</summary>
    ExcessNoncombatDamage,
    /// <summary>"Whenever [filter] becomes the target of a spell" (subject: that permanent).</summary>
    BecomesTargetOfSpell,
    /// <summary>"Whenever [filter] phases in".</summary>
    PhasesIn,
    /// <summary>"Whenever equipped creature blocks or becomes blocked by a creature" (once per such creature; subject: that creature).</summary>
    EquippedBlocksOrBecomesBlocked,
    /// <summary>"Whenever a [filter] becomes the target of a spell or ability an opponent controls" (subject: that permanent).</summary>
    PermanentBecomesTargetOfOpponent,
    /// <summary>"Whenever [a permanent you control matching the filter] becomes the target of a spell or ability" (anyone's).</summary>
    PermanentBecomesTargetOfAny,
    /// <summary>"Whenever one or more cards are put into a library from anywhere": once for the cards put there together.</summary>
    CardsPutIntoLibrary,
    /// <summary>"Whenever an opponent mills one or more cards": once per mill.</summary>
    OpponentMills,
    /// <summary>"Whenever you face a dilemma": each time you choose one or more modes for a spell or ability.</summary>
    YouFaceDilemma,
    /// <summary>"At the beginning of the monarch's end step" (the trigger is about the monarch: "that player").</summary>
    MonarchEndStep,
    /// <summary>"Whenever damage that would be dealt to you is prevented" (amount: the damage prevented).</summary>
    DamageToYouPrevented,
    /// <summary>"Whenever players finish voting".</summary>
    PlayersFinishVoting,
    /// <summary>"Whenever an opponent sacrifices a [filter]" (subject: the sacrificed card; player: who sacrificed it).</summary>
    OpponentSacrifices,
    /// <summary>"Whenever a player sacrifices a creature": any player, the filter matching the sacrificed permanent.</summary>
    PlayerSacrifices,
    /// <summary>"When you exert this creature" / "whenever you exert a creature" (with a filter: any creature you exert).</summary>
    Exerted,
    /// <summary>
    /// "Whenever this permanent transforms" (rule 701.27); with a filter, "transforms into [a permanent matching it]", judged
    /// right after it transforms (701.27e). Without <c>OnSelf</c>, a filter watches other permanents ("whenever a permanent you control transforms").
    /// </summary>
    Transforms,
    /// <summary>"Whenever this creature mutates" (rule 702.140d); with a filter: whenever a creature matching it mutates.</summary>
    Mutates,
    /// <summary>"When you cycle this card" (works from the graveyard it was discarded to; amount: X paid).</summary>
    Cycled,
    /// <summary>"When you cast this spell" (the spell's own ability, from the stack).</summary>
    CastThis,
    /// <summary>"Whenever an opponent activates an ability of a [filter] on the battlefield" (not a mana ability).</summary>
    OpponentActivatesAbility,
    /// <summary>"Whenever a player activates an ability that isn't a mana ability" (any player, from any zone; the player is the triggering one).</summary>
    PlayerActivatesAbility,
    /// <summary>"Whenever an opponent activates an ability of a source with the chosen name": any ability, mana abilities too, from any zone.</summary>
    OpponentActivatesAnyAbility,
    /// <summary>"Whenever an opponent taps an artifact for mana" (subject: that artifact).</summary>
    OpponentTapsArtifactForMana,
    /// <summary>"Whenever a [filter] creature you control leaves the battlefield" (subject: that creature as it last existed).</summary>
    CreatureLeaves,
    /// <summary>"Whenever one or more creatures attack one of your opponents or a planeswalker they control" (player: that opponent).</summary>
    CreaturesAttackOpponent,
    /// <summary>"Whenever a player attacks you" / "whenever a player attacks" (player: the attacking player).</summary>
    PlayerAttacks,
    /// <summary>
    /// "Whenever a player attacks one of your opponents": once for each opponent attacked by creatures of the attacking player
    /// (player: the attacking player; defender: that opponent).
    /// </summary>
    PlayerAttacksYourOpponent,

    /// <summary>"Whenever one or more of your opponents are attacked": once per declaration of attackers attacking any of them.</summary>
    OpponentsAttacked,
    /// <summary>"Whenever one or more creatures [filter] attack" (any player's): once per declaration with a matching attacker (amount: how many).</summary>
    CreaturesAttackMatching,
    /// <summary>"Whenever you activate an ability that isn't a mana ability" (amount: the ability's stack object).</summary>
    YouActivateNonManaAbility,
    /// <summary>"Whenever a creature you control attacking causes a triggered ability of that creature to trigger" (Info.Subject: that creature, Info.CausedAbility: that ability).</summary>
    YourCreatureAttackingTriggersItsAbility,
    /// <summary>"Whenever you activate an exhaust ability" (mana abilities too; the trigger's amount is the ability's stack object, 0 for a mana ability).</summary>
    YouActivateExhaust,

    /// <summary>"Whenever you activate a boast ability."</summary>
    YouActivateBoast,

    /// <summary>"Whenever one or more cards are put into exile from your hand or a spell or ability you control exiles one or more permanents from the battlefield"
    /// (with "batched"; the batch is those cards and permanents).</summary>
    YouExileFromHandOrBattlefield,

    /// <summary>"Whenever you foretell a card" (the subject is the exiled card).</summary>
    YouForetell,

    /// <summary>"Whenever a [filter] is dealt excess damage", combat damage too (the amount is the excess), once for each permanent in a damage event.</summary>
    ExcessDamage,
    /// <summary>"Whenever you activate a ninjutsu ability" (commander ninjutsu too).</summary>
    YouActivateNinjutsu,
    /// <summary>"Whenever you activate a power-up ability".</summary>
    YouActivatePowerUp,
    /// <summary>"Whenever you activate an eternalize or embalm ability".</summary>
    YouActivateEmbalmOrEternalize,
    /// <summary>"Whenever you activate this creature's outlast ability".</summary>
    YouActivateThisOutlast,
    /// <summary>"Whenever this creature becomes tapped to pay a teamwork cost".</summary>
    TappedForTeamwork,
    /// <summary>"Whenever a player or permanent becomes the target of an ability you control".</summary>
    YourAbilityTargets,
    /// <summary>"Whenever this creature saddles a Mount or crews a Vehicle" (rules 702.171c, 702.122d; the trigger is about that Mount or Vehicle).</summary>
    CrewsOrSaddles,
    /// <summary>"At the beginning of the upkeep of enchanted creature's controller" (that player is the triggered player).</summary>
    EnchantedControllersUpkeep,
    /// <summary>"At the beginning of the draw step of enchanted creature's controller" (that player is the triggered player).</summary>
    EnchantedControllersDrawStep,
    /// <summary>"Whenever an ability of equipped creature is activated, if it isn't a mana ability" (amount: the ability's id on the stack, for "copy that ability").</summary>
    EquippedAbilityActivated,
    /// <summary>"Whenever [an instant or sorcery] spell you control deals damage": once for the damage it deals at one time (amount: all of it).</summary>
    YourSpellDealsDamage,
    /// <summary>"Whenever a creature deals combat damage to [this]" (that creature is "triggered").</summary>
    CreatureDealsCombatDamageToThis,
    /// <summary>"Whenever this creature evolves" (rule 702.100b).</summary>
    ThisEvolves,
    /// <summary>"Whenever you tap this creature for mana".</summary>
    YouTapThisForMana,
    /// <summary>"Whenever this creature deals damage to an opponent" (combat or noncombat; player: that opponent, amount: the damage).</summary>
    DealsDamageToOpponent,
    /// <summary>"When this becomes the target of a spell or ability" (anyone's; player: that spell or ability's controller).</summary>
    BecomesTarget,
    /// <summary>"Whenever this creature becomes the target of a spell or ability for the first time each turn" (the stack object in the amount).</summary>
    BecomesTargetFirstTimeEachTurn,
    /// <summary>"When enchanted/equipped creature becomes the target of a spell or ability" (subject: that creature).</summary>
    AttachedBecomesTarget,
    /// <summary>"When enchanted creature becomes the target of a spell."</summary>
    AttachedBecomesTargetOfSpell,
    /// <summary>"Whenever a [kind] counter is removed from this": once for each counter removed.</summary>
    CounterRemoved,
    /// <summary>"Whenever a player taps a land for mana" (player: that player, subject: the land).</summary>
    PlayerTapsLandForMana,

    /// <summary>A spell matching the filter causes its controller's life total to rise ("whenever a white instant or sorcery spell causes you to gain life"): its effect or its own lifelink.</summary>
    SpellCausesYouToGainLife,
    /// <summary>"Whenever an opponent taps a land for mana" (uses the stack when it adds no mana, rule 605.1b); the land is the triggered card.</summary>
    OpponentTapsLandForMana,
    /// <summary>"Whenever this creature blocks or becomes blocked by a creature": once per such creature (subject: that creature).</summary>
    BlocksOrBecomesBlockedByCreature,
    /// <summary>"Whenever a creature blocks this creature": once per blocking creature (subject: that creature).</summary>
    BecomesBlockedByCreature,
    /// <summary>"Whenever this creature blocks a creature": once per creature it blocks (subject: that creature, rule 509.3d).</summary>
    BlocksCreature,
    /// <summary>"Whenever you become the target of a spell or ability an opponent controls" (player: that opponent, amount: the stack object).</summary>
    YouBecomeTargetOfOpponent,
    /// <summary>"When a spell or ability an opponent controls causes you to discard this card" (works from the graveyard it went to).</summary>
    DiscardedByOpponent,
    /// <summary>"When you discard this card" (whatever caused it; the card's own ability, from wherever it went).</summary>
    DiscardedThis,
    /// <summary>"Whenever a creature [matching filter] blocks": once per blocking creature (the triggered player is its controller).</summary>
    CreatureBlocks,
    /// <summary>"Whenever a player discards one or more cards" (the triggered player is the discarder; use batchedPerPlayer).</summary>
    PlayerDiscards,
    /// <summary>"Whenever this creature is dealt damage" (combat or not; amount: the damage, one trigger per source).</summary>
    DealtDamage,
    /// <summary>"When enchanted/equipped creature blocks" (once however many creatures it blocks; subject: that creature).</summary>
    AttachedBlocks,
    /// <summary>"Whenever a [filter] permanent you control dies" (any permanent put into a graveyard from the battlefield; subject: that permanent as it last existed).</summary>
    PermanentDies,
    /// <summary>A state trigger (rule 603.8): "When you control no [permanents]…": triggers once its condition (<see cref="TriggeredAbility.TriggerCondition"/>) is true, and not again until it has left the stack.</summary>
    StateTrigger,
    /// <summary>"At end of combat": at the beginning of each end of combat step (rule 511.2).</summary>
    EndOfCombat,
    /// <summary>"When this creature becomes renowned" (rule 702.112b: it goes from not renowned to renowned on the battlefield, whatever made it).</summary>
    BecomesRenowned,
    /// <summary>"When this creature becomes monstrous" (rule 701.37b: its monstrosity ability resolved and made it monstrous).</summary>
    BecomesMonstrous,
    /// <summary>"Whenever a [filter] creature becomes renowned" (subject: that creature; the observer sees itself too).</summary>
    CreatureBecomesRenowned,
    /// <summary>"Whenever a [filter] creature becomes blocked": once per attacker as it becomes blocked (rule 509.3c; subject: that attacker).</summary>
    CreatureBecomesBlocked,

    /// <summary>"Whenever a creature you control fights" (rule 701.14): about each creature that fights, once per fight.</summary>
    CreatureFights,
    /// <summary>"Whenever a [filter] permanent becomes the target of a spell or ability you control" (subject: that permanent), also when a target is changed to it.</summary>
    BecomesTargetOfYours,
    /// <summary>"Whenever this deals combat damage to a player or planeswalker": once for each player or planeswalker dealt damage (amount: that damage).</summary>
    DealsCombatDamageToPlayerOrPlaneswalker,
    /// <summary>"Whenever another permanent you control leaves the battlefield" — matched against <see cref="TriggeredAbility.Filter"/> as it last existed.</summary>
    PermanentLeaves,
    /// <summary>"Whenever one or more noncreature permanents are returned to hand": a permanent went from the battlefield to a hand (judged as it last existed there).</summary>
    PermanentReturnedToHand,
    /// <summary>"When this dies or is put into exile from the battlefield."</summary>
    DiesOrExiled,
    /// <summary>"When a [type] is championed with this creature" (rule 702.72): the trigger is about the exiled card.</summary>
    Championed,
    /// <summary>"When you unlock this door" (rule 709.5): the door the ability is printed on became unlocked, also as a Room spell cast as it enters.</summary>
    YouUnlockThisDoor,
    /// <summary>"Whenever you fully unlock a Room": a door of a Room you control became unlocked and both its doors are unlocked now.</summary>
    YouFullyUnlockRoom,
    /// <summary>"At the beginning of your second main phase": the second main phase of each of your turns (rule 505.1).</summary>
    YourSecondMainPhase,
    /// <summary>"Whenever you manifest dread" (rule 701.62).</summary>
    YouManifestDread,
    /// <summary>"Whenever a [filter] creature dies or is put into exile" from the battlefield (as it last existed).</summary>
    CreatureDiesOrExiled,
    /// <summary>"When enchanted permanent dies or is put into exile": any kind of permanent (as it last existed).</summary>
    PermanentDiesOrExiled,
    /// <summary>"Whenever you pay life" (amount: that much).</summary>
    YouPayLife,
    /// <summary>"Whenever an opponent attacks a planeswalker you control with one or more creatures": once for each planeswalker attacked (player: the opponent).</summary>
    OpponentAttacksYourPlaneswalker,
    /// <summary>"Whenever a [filter] creature is exiled from the battlefield" (as it last existed).</summary>
    CreatureExiledFromBattlefield,
    /// <summary>"Whenever this becomes the target of a spell an opponent controls" (player: that opponent).</summary>
    BecomesTargetOfOpponentSpell,
    /// <summary>"Whenever a creature you control … becomes the target of a spell an opponent controls" (an opponent of the permanent's controller; it matches the filter).</summary>
    PermanentBecomesTargetOfOpponentSpell,
    /// <summary>"Whenever a player draws a card" (subject player: the drawer).</summary>
    AnyPlayerDraws,
    /// <summary>"When this is put into a graveyard from anywhere" (it triggers from the graveyard).</summary>
    ThisPutIntoGraveyard,
    /// <summary>"Whenever one or more [filter] creatures you control attack a player": once per player attacked (that player).</summary>
    YourCreaturesAttackPlayer,
    /// <summary>"Whenever enchanted player is dealt damage" (amount: that damage).</summary>
    EnchantedPlayerDealtDamage,
    /// <summary>"Whenever enchanted player casts a [filter] spell" (player: the caster).</summary>
    EnchantedPlayerCastsSpell,
    /// <summary>"When this permanent is turned face up" (rule 708.8).</summary>
    TurnedFaceUp,
    /// <summary>"Whenever a [filter] permanent you control is turned face up" (subject: that permanent; the observer sees itself too).</summary>
    YourPermanentTurnedFaceUp,
    /// <summary>"Whenever an opponent plays a land" (the land is what it is about; the player is the opponent).</summary>
    OpponentPlaysLand,
    /// <summary>"At the beginning of enchanted player's first upkeep each turn" (an Aura attached to a player; the player is the active player).</summary>
    EnchantedPlayersFirstUpkeep,
    /// <summary>"Whenever an opponent searches their library" (rule 701.23; the player is that opponent).</summary>
    OpponentSearchesLibrary,
    /// <summary>"Whenever an Aura you control becomes attached to a creature you control": Filter is the attachment, AttachedToFilter the host.</summary>
    BecomesAttached,
    /// <summary>"Whenever you tap an untapped creature an opponent controls" (with a spell or ability you control).</summary>
    YouTapOpponentsCreature,
    /// <summary>"Whenever an instant or sorcery spell you control that targets only a single creature deals damage to that creature" (the amount is the damage).</summary>
    YourSpellDamagesItsOnlyCreatureTarget,
    /// <summary>"Whenever enchanted creature deals damage to an opponent" (combat or noncombat; an opponent of the Aura's controller).</summary>
    EnchantedDealsDamageToOpponent,
    /// <summary>"Whenever enchanted creature deals damage": once per damage event; the amount is all it dealt in it.</summary>
    EnchantedDealsDamage,
    /// <summary>"Whenever a creature is dealt damage" (the filter says which; the amount is the damage, the player its controller).</summary>
    CreatureDealtDamage,
    /// <summary>"Whenever a spell or ability an opponent controls destroys a permanent you control" (the filter says which; the player is that opponent).</summary>
    OpponentDestroysYourPermanent,
    /// <summary>"Whenever this creature becomes saddled" (with "nth": 1, "for the first time each turn").</summary>
    BecomesSaddled,
    /// <summary>"When this card becomes plotted" (it triggers in exile).</summary>
    BecomesPlotted,
    /// <summary>"Whenever a source you control deals noncombat damage to a creature equal to that creature's toughness".</summary>
    YourSourceNoncombatDamageEqualToToughness,
    /// <summary>"Whenever one or more cards are put into exile from graveyards and/or the battlefield" (batched; the filter says whose).</summary>
    ExiledFromGraveyardOrBattlefield,
    /// <summary>"Whenever you collect evidence".</summary>
    YouCollectEvidence,
    /// <summary>"Whenever you waterbend, earthbend, firebend, or airbend".</summary>
    YouBend,
    /// <summary>"Whenever you investigate".</summary>
    YouInvestigate,
    /// <summary>"Whenever you're dealt damage" (Amount = the damage).</summary>
    YouAreDealtDamage,
    /// <summary>"Whenever you solve a Case".</summary>
    YouSolveCase,
    /// <summary>"Whenever this creature attacks a player and isn't blocked" (Player = the defending player).</summary>
    AttacksPlayerUnblocked,
    /// <summary>"Whenever a [creature] you control attacks and isn't blocked" (it matches the filter; its attacks on planeswalkers too).</summary>
    CreatureAttacksUnblocked,
    /// <summary>"Whenever this deals damage to one or more creatures": once per damage event.</summary>
    DealsDamageToCreatures,
    /// <summary>"Whenever a source an opponent controls deals damage to you or a permanent you control": once for each; "that player" is the source's controller.</summary>
    OpponentSourceDamagesYouOrYours,
    /// <summary>"When you sacrifice this creature while casting a spell with emerge."</summary>
    SacrificedForEmerge,
    /// <summary>Haunt: "when the creature it haunts dies" (of the exiled card haunting it, rule 702.55c).</summary>
    HauntedCreatureDies,
    /// <summary>"Whenever a player cycles a card" on a permanent (Player = who cycled; Card = the card cycled). "You cycle" adds the
    /// triggered-player-is-you condition; "another card" needs nothing more, since a permanent on the battlefield isn't cycled.</summary>
    PlayerCycles,
    /// <summary>"Whenever an opponent shuffles their library" (Player = that opponent).</summary>
    OpponentShufflesLibrary,
    /// <summary>"Whenever a spell or ability you control counters a spell" (Subject = the countered spell, as a card in its new zone).</summary>
    YourSpellOrAbilityCountersSpell,
    /// <summary>"Whenever a source you control deals damage to an opponent" (each source and each opponent; Subject = that source, Player = that opponent).</summary>
    YourSourceDealsDamageToOpponent,
    /// <summary>"Whenever [a filtered source] you control deals damage to a player" (each source and each player; Subject = that source, Player = that player).</summary>
    YourSourceDealsDamageToPlayer,
    /// <summary>"Whenever a creature you control deals combat damage to a creature" (Filter = the creature dealing it; Subject = that creature).</summary>
    CreatureDealsCombatDamageToCreature,
    /// <summary>"Whenever a creature you control deals combat damage to a planeswalker" (the creature matches the filter; that planeswalker is "triggered").</summary>
    CreatureDealsCombatDamageToPlaneswalker,
    /// <summary>"At the beginning of each of enchanted player's postcombat main phases" (player: that player).</summary>
    EnchantedPlayersPostcombatMain,
    /// <summary>"Whenever this Vehicle becomes crewed": its crew ability resolved (rule 702.122d).</summary>
    BecomesCrewed,
    /// <summary>"Whenever equipped creature becomes blocked": once however many creatures block it; about that creature.</summary>
    EquippedBecomesBlocked,
    /// <summary>"Whenever equipped creature becomes blocked by a creature": once for each blocker, about it.</summary>
    EquippedBecomesBlockedByCreature,
    /// <summary>"Whenever equipped creature blocks a creature": about the creature it blocks.</summary>
    EquippedBlocksCreature,
    /// <summary>"Whenever a source an opponent controls deals damage to you": about the source, the amount dealt.</summary>
    OpponentSourceDamagesYou,
    /// <summary>"Whenever enchanted creature deals damage to a player".</summary>
    AttachedDealsDamageToPlayer,
}

/// <summary>"When/Whenever/At [event], [effect]." (rule 603).</summary>
public sealed record TriggeredAbility : AbilityDefinition
{
    /// <summary>For cast triggers: "a spell other than the first spell they cast each turn".</summary>
    public bool NotFirstSpellOfTurn { get; init; }

    /// <summary>For "becomes tapped" triggers: "if it isn't being declared as an attacker".</summary>
    public bool NotAsAttacker { get; init; }

    /// <summary>For cast triggers: the spell must target something matching ("a spell that targets a creature you don't control").</summary>
    public ObjectFilter? SpellTargets { get; init; }

    /// <summary>For cast triggers: the spell may instead target an opponent ("a spell that targets an opponent or a creature an opponent controls").</summary>
    public bool SpellTargetsOpponent { get; init; }

    /// <summary>For "whenever you activate an ability": only an ability that targets a creature or a player ("an ability that targets a creature or player").</summary>
    public bool ActivatedTargetsCreatureOrPlayer { get; init; }

    /// <summary>With <see cref="SpellTargets"/>: "a spell that targets only a single [filter]" (one target in all, matching).</summary>
    public bool SpellTargetsOnlyOne { get; init; }

    /// <summary>For "creatures attack one of your opponents": only attacks on the player, not on their planeswalkers.</summary>
    public bool PlayersOnly { get; init; }

    /// <summary>For cast triggers: the spell matches the filter OR targets what <see cref="SpellTargets"/> describes ("an Equipment spell or a spell that targets …").</summary>
    public bool FilterOrSpellTargets { get; init; }

    public required TriggerEvent Trigger { get; init; }

    /// <summary>Which objects the event must involve, for events about other objects (creature enters, spell cast...).</summary>
    public ObjectFilter? Filter { get; init; }

    /// <summary>With <see cref="TriggerEvent.BecomesAttached"/>: what the attachment became attached to.</summary>
    public ObjectFilter? AttachedToFilter { get; init; }

    /// <summary>With <see cref="TriggerEvent.BecomesAttached"/>: "with mana value less than or equal to that Aura's mana value".</summary>
    public bool AttachedToManaValueAtMostAttachment { get; init; }

    /// <summary>"When the twelfth hour counter is put on [this]": a counters-placed trigger only for the placement that reaches this many.</summary>
    public int? ReachesCount { get; init; }

    /// <summary>
    /// A condition of the trigger event itself ("whenever you attack with three or more creatures", "attacks while you
    /// control …"): checked only when the event happens, unlike an intervening "if" (<see cref="Condition"/>), which is
    /// checked again on resolution (rule 603.4).
    /// </summary>
    public Condition? TriggerCondition { get; init; }

    /// <summary>Only the Nth such event of the turn counts ("your second card each turn", "for the first time each turn").</summary>
    public int? NthOfTurn { get; init; }

    /// <summary>With <see cref="NthOfTurn"/>: it also triggers on the earlier ones ("your first or second card each turn").</summary>
    public bool NthOrEarlier { get; init; }

    /// <summary>For <see cref="TriggerEvent.YouExpend"/>: N of "whenever you expend N".</summary>
    public int Expend { get; init; }

    /// <summary>An ability an effect gives "until your next turn" about its own source: the object it is about.</summary>
    public int? OnlyForVersion { get; init; }

    /// <summary>For <see cref="TriggerEvent.CountersPlaced"/>: only counters put on the source itself.</summary>
    public bool OnSelf { get; init; }

    /// <summary>For "becomes the target of …" triggers of any permanent: only of a spell matching this ("of an instant or sorcery spell").</summary>
    public ObjectFilter? TargetedBySpell { get; init; }

    /// <summary>For <see cref="TriggerEvent.CountersPlaced"/>: once for each counter ("whenever a +1/+1 counter is put on …"), not once per event.</summary>
    public bool PerCounter { get; init; }

    /// <summary>"If it's the first time counters have been put on that creature this turn" (counters-placed triggers).</summary>
    public bool FirstCountersThisTurn { get; init; }

    /// <summary>"Whenever one or more [charge] counters are put on [it] for the first time each turn": the first placement of that kind this turn.</summary>
    public bool FirstOfKindThisTurn { get; init; }

    /// <summary>Becomes-the-target triggers: "a creature you control or a creature spell you control" (spells on the stack too).</summary>
    public bool SpellsToo { get; init; }

    /// <summary>Put-into-your-graveyard triggers: only cards that came from this zone ("from your library").</summary>
    public State.Zone? FromZone { get; init; }

    /// <summary>"From anywhere other than the battlefield": the zone the card must not have come from.</summary>
    public State.Zone? NotFromZone { get; init; }

    /// <summary>A batched trigger whose amount is the total of the batch ("that much damage" from one or more creatures).</summary>
    public bool SumBatchAmounts { get; init; }

    /// <summary>Not a triggered ability but the rest of a replacement ("instead exile that card and create a token"): it happens at once, without the stack.</summary>
    public bool PartOfReplacement { get; init; }

    /// <summary>"This ability triggers only once each turn."</summary>
    public bool OncePerTurn { get; init; }

    /// <summary>"This ability triggers only twice each turn": at most this many times per turn for each object (0: no limit).</summary>
    public int TimesPerTurn { get; init; }

    /// <summary>With <see cref="OncePerTurn"/>: one ability written as several triggers ("when this enters and whenever you gain life") shares the limit.</summary>
    public string? OncePerTurnGroup { get; init; }

    /// <summary>"This ability triggers only once" (for as long as the object stays where it is).</summary>
    public bool OnlyOnce { get; init; }

    /// <summary>For spell-cast triggers: only spells that target the source ("a spell that targets this creature").</summary>
    public bool TargetsSource { get; init; }

    /// <summary>The ability works while its card is in its owner's graveyard (and not on the battlefield).</summary>
    public bool FromGraveyard { get; init; }

    /// <summary>"If this card is suspended": a spell-cast trigger that works only while its card is suspended in exile (rule 702.62).</summary>
    public bool WhileSuspended { get; init; }

    /// <summary>For counter triggers: only counters put by you ("Whenever you put one or more counters on").</summary>
    public bool PlacedByYou { get; init; }

    /// <summary>For counter triggers: counters put on a player count too ("on a permanent or player"), the triggered player being that player.</summary>
    public bool OrPlayer { get; init; }

    /// <summary>For counter triggers: the kind of counters (default +1/+1).</summary>
    public CounterKind CounterKind { get; init; } = CounterKind.PlusOnePlusOne;

    /// <summary>For a chapter ability: its chapter numbers ("III, IV —").</summary>
    public IReadOnlyList<int> Chapters { get; init; } = Array.Empty<int>();

    /// <summary>"Whenever one or more …": triggers once for events that happen at the same time.</summary>
    public bool Batched { get; init; }

    /// <summary>With <see cref="Batched"/>: once per player the simultaneous events are about ("whenever one or more creatures you control deal combat damage to a player").</summary>
    public bool BatchedPerPlayer { get; init; }

    /// <summary>With <see cref="Batched"/>: once per controller of the objects in the simultaneous events ("whenever one or more creatures an opponent controls deal combat damage …": once for each such opponent).</summary>
    public bool BatchedPerController { get; init; }

    /// <summary>For counter triggers: counters of any kind ("one or more counters").</summary>
    public bool AnyCounterKind { get; init; }

    /// <summary>For draw triggers: not the first card a player draws in their own draw step.</summary>
    public bool ExceptFirstInDrawStep { get; init; }
}

/// <summary>
/// Describes a set of objects relative to an ability's controller and source: "another Elf you control",
/// "a noncreature spell", "an instant or sorcery spell", "a creature with power 4 or greater".
/// </summary>
/// <param name="Types">The object must have at least one of these types (no restriction when 0).</param>
/// <param name="ExcludedTypes">The object must have none of these types ("noncreature").</param>
/// <param name="Other">Excludes the source itself ("another").</param>
/// <param name="Colors">The object must have at least one of these colors (W, U, B, R, G).</param>
/// <param name="Keyword">The object must have this keyword ability ("creature with flying").</param>
/// <param name="WithoutKeyword">The object must not have this keyword ability ("creature without flying").</param>
/// <param name="InCombat">Attacking or blocking.</param>
public sealed record ObjectFilter(
    Cards.CardType Types = 0,
    Cards.CardType ExcludedTypes = 0,
    string? Subtype = null,
    ControllerFilter Controller = ControllerFilter.You,
    bool Other = false,
    int? MinPower = null,
    bool? Token = null,
    int? MaxPower = null,
    int? MinToughness = null,
    int? MinManaValue = null,
    int? MaxManaValue = null,
    IReadOnlyList<string>? Colors = null,
    Cards.Keyword? Keyword = null,
    Cards.Keyword? WithoutKeyword = null,
    bool? Tapped = null,
    bool? InCombat = null,
    bool? Attacking = null,
    Cards.Supertype Supertype = 0,
    string? ExcludedSubtype = null,
    string? Name = null,
    bool? HasCounters = null,
    IReadOnlyList<ObjectFilter>? AnyOf = null,
    bool AttachedToSource = false,
    bool ChosenColor = false,
    bool ChosenType = false,
    bool DamagedBySource = false,
    bool MaxManaValueSourcePower = false,
    bool? Attached = null,
    Cards.Supertype ExcludedSupertype = 0,
    bool MaxManaValueLandCount = false,
    bool OwnedByYou = false,
    bool PutIntoZoneThisTurn = false,
    bool? Blocking = null,
    bool? Multicolored = null,
    bool? Colorless = null,
    bool? Enchanted = null,
    bool? Equipped = null,
    bool? Commander = null,
    bool? InHand = null,
    bool FromBattlefieldThisTurn = false,
    bool PaidWithTreasure = false,
    bool ChosenParity = false,
    bool SharesNameWithYourLegendary = false,
    int? MaxToughness = null,
    bool NotChosenType = false,
    bool LeastPower = false,
    bool DamagedThisTurn = false,
    bool BlockingSource = false,
    bool DealtCombatDamageToYou = false,
    bool MaxManaValueTriggerAmount = false)
{
    /// <summary>"With mana value less than or equal to the amount of life you lost this turn" (the ability's controller).</summary>
    public bool MaxManaValueLifeLostThisTurn { get; init; }

    /// <summary>"A goaded creature": goaded by anyone (rule 701.15).</summary>
    public bool Goaded { get; init; }

    /// <summary>"A suspected creature" (true) or "if it's not suspected" (false), rule 701.60.</summary>
    public bool? Suspected { get; init; }
    /// <summary>"That was turned face up this turn."</summary>
    public bool TurnedFaceUpThisTurn { get; init; }

    /// <summary>"[A permanent] that you've put a counter on this turn" (you: the controller of the source).</summary>
    public bool YouPutCounterOnThisTurn { get; init; }

    /// <summary>"That you've put one or more +1/+1 counters on this turn".</summary>
    public bool YouPutPlusOneCounterOnThisTurn { get; init; }
    /// <summary>"That dealt damage this turn" (as a source).</summary>
    public bool DealtDamageThisTurn { get; init; }

    /// <summary>"That dealt damage to you this turn": to the player the filter is for (the ability's controller).</summary>
    public bool DealtDamageToYouThisTurn { get; init; }

    /// <summary>"If it's controlled by the chosen player": the player the source chose (as it entered).</summary>
    public bool ControlledByChosenPlayer { get; init; }
    /// <summary>"With disguise" (its printed card has a disguise cost).</summary>
    public bool HasDisguise { get; init; }

    /// <summary>"A card with two or more card types."</summary>
    public bool TwoOrMoreCardTypes { get; init; }

    /// <summary>"A Room card that doesn't have the same name as a Room you control" (the filter's controller's Rooms).</summary>
    public bool NotNamedLikeYourRooms { get; init; }

    /// <summary>"Not named [this card]": a different name from the source's.</summary>
    public bool NotNamedLikeSource { get; init; }

    /// <summary>"With the same name as this creature": the object has the source's name.</summary>
    public bool NamedLikeSource { get; init; }

    /// <summary>"That doesn't have the same name as a token you control" (the filter's controller's tokens).</summary>
    public bool NotNamedLikeYourTokens { get; init; }

    /// <summary>"With a different name than each Aura you control": the subtype of the filter's controller's permanents it mustn't share a name with.</summary>
    public string? NotNamedLikeYour { get; init; }

    /// <summary>"That doesn't have the same name as another permanent you control".</summary>
    public bool NotNamedLikeYourOtherPermanents { get; init; }

    /// <summary>"Each creature with power of the chosen quality": its power has the parity the source chose.</summary>
    public bool PowerParityChosen { get; init; }

    /// <summary>Its mana value has the parity the source chose ("of the chosen quality"; zero is even).</summary>
    public bool ManaValueParityChosen { get; init; }

    /// <summary>Its mana value is "odd" or "even": the parity a lasting effect fixed as it began (the chosen quality then).</summary>
    public string? ManaValueParity { get; init; }

    /// <summary>"Each with base power or toughness N or less" (the base values, rule 208.4): either one at most this.</summary>
    public int? BasePowerOrToughnessAtMost { get; init; }

    /// <summary>"Other than enchanted creature": not the object the source is attached to.</summary>
    public bool NotAttachedToSource { get; init; }

    /// <summary>
    /// In a granted ability: not the permanent that granted it ("an artifact other than [this Equipment]" in what an Equipment
    /// grants). A cost a granted ability pays turns it into <see cref="NotCard"/>.
    /// </summary>
    public bool NotGranter { get; init; }

    /// <summary>In a granted ability: the permanent that granted it ("you may sacrifice [this Equipment]"); a cost turns it into <see cref="OnlyCard"/>.</summary>
    public bool IsGranter { get; init; }

    /// <summary>Only this object.</summary>
    public Core.CardId? OnlyCard { get; init; }

    /// <summary>With <see cref="OnlyCard"/>: only that object, this version of it (rule 400.7).</summary>
    public int? OnlyCardVersion { get; init; }

    /// <summary>Controlled by the player the source Aura enchants ("creatures enchanted player controls").</summary>
    public bool ControlledByEnchantedPlayer { get; init; }

    /// <summary>Attached to the player the source Aura enchants ("the number of Curses attached to them").</summary>
    public bool AttachedToEnchantedPlayer { get; init; }

    /// <summary>Attached to the ability's controller ("all Curses attached to you").</summary>
    public bool AttachedToYou { get; init; }

    /// <summary>"That doesn't have the same name as a Curse attached to enchanted player".</summary>
    public bool NotNamedLikeCursesOnEnchantedPlayer { get; init; }

    /// <summary>"That shares a creature type with enchanted creature": the permanent the source is attached to.</summary>
    public bool SharesCreatureTypeWithHost { get; init; }

    /// <summary>Not this object.</summary>
    public Core.CardId? NotCard { get; init; }

    /// <summary>"With activated abilities": it has an activated ability (mana abilities included).</summary>
    public bool HasActivatedAbility { get; init; }

    /// <summary>"Double-faced": a transforming or modal double-faced card (rule 712.1).</summary>
    public bool DoubleFaced { get; init; }

    /// <summary>"Using mana produced by [this]": a spell cast with mana from the source.</summary>
    public bool CastWithManaFromSource { get; init; }

    /// <summary>"A face-down permanent" (true) or a face-up one (false; rule 708).</summary>
    public bool? FaceDown { get; init; }

    /// <summary>Power at most that of the object the ability is about ("with power less than or equal to the amassed Army's power").</summary>
    public bool MaxPowerTriggered { get; init; }

    /// <summary>Dealt damage this turn by a Spider its controller controlled.</summary>
    public bool DamagedThisTurnByYourSpider { get; init; }

    /// <summary>A source its controller controlled that matched this (as it last existed if it's gone), or a spell they controlled, dealt damage to it this turn.</summary>
    public ObjectFilter? DamagedThisTurnByYourPermanentOrSpell { get; init; }

    /// <summary>"If {S} of any of that spell's colors was spent to cast it."</summary>
    public bool SnowManaOfItsColorsSpent { get; init; }

    /// <summary>It is a spell (on the stack), not a card or permanent.</summary>
    public bool IsSpell { get; init; }

    /// <summary>"An Adventure instant or sorcery spell": cast as its Adventure (rule 715.3).</summary>
    public bool AsAdventure { get; init; }

    /// <summary>Shares a creature type with this object, as it last existed on the battlefield (set as an effect happens).</summary>
    public Core.CardId? SharesCreatureTypeWith { get; init; }

    /// <summary>"A card with foretell."</summary>
    public bool HasForetell { get; init; }

    /// <summary>"Equipment attached to this creature": it is attached to the source.</summary>
    public bool AttachedToThis { get; init; }

    /// <summary>Historic: an artifact, a legendary or a Saga (rule 700.6).</summary>
    public bool Historic { get; init; }

    /// <summary>"Creatures with toxic".</summary>
    public bool HasToxic { get; init; }

    /// <summary>"With mana value less than this creature's power".</summary>
    public bool LessManaValueThanSourcePower { get; init; }

    /// <summary>Power exactly X ("target creature with power X").</summary>
    public bool PowerIsX { get; init; }

    /// <summary>Toughness less than the source's power ("with toughness less than this creature's power").</summary>
    public bool ToughnessLessThanSourcePower { get; init; }

    /// <summary>Power less than the source's ("with lesser power").</summary>
    public bool LesserPowerThanSource { get; init; }

    /// <summary>"Each creature with power greater than the number of cards in your hand": power above this quantity (for the source's controller).</summary>
    public Quantity? PowerGreaterThan { get; init; }

    /// <summary>"With mana value greater than [quantity]" ("… than the number of experience counters you have").</summary>
    public Quantity? ManaValueGreaterThan { get; init; }

    /// <summary>"Creature … with level up": it has a level up ability (rule 702.87), an activated ability whose text starts "Level up".</summary>
    public bool WithLevelUp { get; init; }

    /// <summary>"Tokens created with this creature": tokens this object's effects created (this object, not an earlier one of the same card).</summary>
    public bool CreatedWithThis { get; init; }

    /// <summary>"Lands that enter without being played": false for a land that entered by being played (rule 305.1).</summary>
    public bool? Played { get; init; }

    /// <summary>"Each creature with power less than the number of cards in your hand".</summary>
    public Quantity? PowerLessThan { get; init; }

    /// <summary>Power greater than the source's ("with greater power").</summary>
    public bool GreaterPowerThanSource { get; init; }

    /// <summary>"Its toughness is greater than this creature's toughness".</summary>
    public bool GreaterToughnessThanSource { get; init; }

    /// <summary>Blocked, or was blocked by, a legendary creature this turn.</summary>
    public bool BlockedOrBlockedByLegendaryThisTurn { get; init; }

    /// <summary>"That blocked or was blocked by a [filter] this turn": looked at as the other creature is, or last was on the battlefield.</summary>
    public ObjectFilter? BlockedOrBlockedByThisTurn { get; init; }

    /// <summary>"[Cards] with cycling" / "that have a cycling ability" (typecycling counts, rule 702.29e).</summary>
    public bool HasCycling { get; init; }

    /// <summary>"With eternalize or embalm".</summary>
    public bool HasEmbalmOrEternalize { get; init; }

    /// <summary>"That you cycled or discarded this turn": a card in a graveyard put there by being discarded this turn.</summary>
    public bool DiscardedThisTurn { get; init; }

    /// <summary>Shares a color with a legendary creature the ability's controller controls.</summary>
    public bool SharesColorWithYourLegendaryCreature { get; init; }

    /// <summary>Attacking the filter's controller or a planeswalker they control ("a creature attacks you or a planeswalker you control").</summary>
    public bool AttackingYou { get; init; }

    /// <summary>"A creature [that] attacks enchanted player": the player, not their planeswalkers (the source is the Aura).</summary>
    public bool AttackingEnchantedPlayer { get; init; }

    /// <summary>Attacking the filter's controller, not a planeswalker ("creatures attacking you").</summary>
    public bool AttackingYouDirectly { get; init; }

    /// <summary>"With the least power among creatures on the battlefield" (tied creatures all match).</summary>
    public bool LeastPowerOnBattlefield { get; init; }

    /// <summary>"Dealt damage this turn by equipped creature": by the creature the source is attached to now.</summary>
    public bool DamagedByAttached { get; init; }

    /// <summary>"That's attacking one of your opponents": attacking an opponent of the source's controller (not a planeswalker or battle).</summary>
    public bool AttackingYourOpponent { get; init; }

    /// <summary>"Target creature that crewed it this turn": a creature tapped to pay a crew cost of the source this turn.</summary>
    public bool CrewedSourceThisTurn { get; init; }

    /// <summary>"A creature that saddled it this turn": a creature tapped to pay a saddle cost of the source this turn (rule 702.171c).</summary>
    public bool SaddledSourceThisTurn { get; init; }

    /// <summary>"With mana value less than or equal to the number of counters among permanents you control."</summary>
    public bool MaxManaValueYourCounters { get; init; }

    /// <summary>A spell cast from a graveyard / a permanent that entered from a graveyard.</summary>
    public bool FromGraveyard { get; init; }

    /// <summary>A permanent that entered from a graveyard or was cast from a graveyard.</summary>
    public bool EnteredOrCastFromGraveyard { get; init; }

    /// <summary>A permanent that is snow or one of whose mana abilities could produce {C} ("target land that is snow or could produce {C}").</summary>
    public bool SnowOrCouldProduceColorless { get; init; }

    /// <summary>"A land that could produce {C}": one of its mana abilities can add colorless mana.</summary>
    public bool CouldProduceColorless { get; init; }

    /// <summary>"With mana cost {0} or {1}": its printed mana cost is one of these (a card with no mana cost never matches).</summary>
    public IReadOnlyList<string>? ManaCostIs { get; init; }

    /// <summary>A permanent that was cast with mana spent to cast it (Satoru: "if none of them were cast or no mana was spent to cast them").</summary>
    public bool CastWithMana { get; init; }

    /// <summary>"A modal spell": a spell with modes chosen as it was cast (or, off the stack, a card whose spell has modes).</summary>
    public bool Modal { get; init; }

    /// <summary>A spell being cast from a graveyard or from exile ("spells you cast from your graveyard or from exile cost {2} less").</summary>
    public bool CastFromGraveyardOrExile { get; init; }

    /// <summary>A permanent that entered from exile or was cast from exile.</summary>
    public bool EnteredOrCastFromExile { get; init; }

    /// <summary>"Whenever a permanent you control enters from exile": it was put onto the battlefield from exile (not cast from there).</summary>
    public bool EnteredFromExile { get; init; }

    /// <summary>"A spell with mana value, power, or toughness equal to the chosen number" (the source's chosen number).</summary>
    public bool ManaValuePowerOrToughnessIsChosenNumber { get; init; }

    /// <summary>"A spell with mana value equal to the chosen number" (the source's number chosen as it entered).</summary>
    public bool ManaValueIsChosenNumber { get; init; }

    /// <summary>"A creature with a Communicator attached to it": a permanent of this subtype is attached to it.</summary>
    public string? HasAttachedSubtype { get; init; }

    /// <summary>A spell cast from its owner's hand.</summary>
    public bool CastFromHand { get; init; }

    /// <summary>"A kicked spell": a spell for which a kicker or multikicker cost was paid.</summary>
    public bool Kicked { get; init; }

    /// <summary>A spell cast from anywhere other than its owner's hand (still in the hand while the cast is being considered).</summary>
    public bool NotCastFromHand { get; init; }

    /// <summary>"If you cast it from anywhere other than your hand": a permanent that was cast, and not from its owner's hand.</summary>
    public bool CastNotFromHand { get; init; }

    /// <summary>"With base power 1" (base power and toughness after copy and setting effects, before modifications).</summary>
    public int? BasePower { get; init; }

    /// <summary>"With base toughness 1".</summary>
    public int? BaseToughness { get; init; }

    /// <summary>"With base power or toughness 1".</summary>
    public int? BasePowerOrToughness { get; init; }

    /// <summary>"With power greater than its base power".</summary>
    public bool PowerAboveBase { get; init; }

    /// <summary>"Controlled by a player who was dealt combat damage by three or more Pirates this turn": the subtype and how many sources.</summary>
    public string? ControllerCombatDamagedBySubtype { get; init; }

    public int ControllerCombatDamagedBySubtypeCount { get; init; } = 1;

    /// <summary>"Creatures the monarch controls".</summary>
    public bool ControlledByMonarch { get; init; }

    /// <summary>"A card in a graveyard that was discarded or put there from a library this turn".</summary>
    public bool DiscardedOrMilledThisTurn { get; init; }

    /// <summary>"With mana value less than or equal to the number of [filter] cards in your graveyard".</summary>
    public ObjectFilter? MaxManaValueGraveyardCount { get; init; }

    /// <summary>"If it wasn't cast" (false) / "if it was cast" (true): a permanent that entered as a cast spell resolved.</summary>
    public bool? WasCast { get; init; }

    /// <summary>A spell cast from exile / a land played (or permanent put) onto the battlefield from exile.</summary>
    public bool FromExile { get; init; }

    /// <summary>A spell with {X} in its mana cost.</summary>
    public bool HasXInCost { get; init; }

    /// <summary>"A spell with {P} in its mana cost": a Phyrexian mana symbol (hybrid Phyrexian ones too, rule 107.4f).</summary>
    public bool PhyrexianManaInCost { get; init; }

    /// <summary>Exiled with the source ("a creature card exiled with this permanent").</summary>
    public bool ExiledWithSource { get; init; }

    /// <summary>Mana value exactly X ("target creature card with mana value X"; X is announced first).</summary>
    public bool ManaValueIsX { get; init; }

    /// <summary>Shares a creature type with the object a trigger is about.</summary>
    public bool SharesCreatureTypeWithTriggered { get; init; }

    /// <summary>"That shares a creature type with a creature you control".</summary>
    public bool SharesCreatureTypeWithYourCreature { get; init; }

    /// <summary>Renowned ("a renowned creature").</summary>
    public bool Renowned { get; init; }

    /// <summary>A copy of a prepare spell cast from exile ("a prepared spell").</summary>
    public bool PreparedSpell { get; init; }

    /// <summary>The object an emblem (or other source) remembers ("that creature").</summary>
    public bool IsRemembered { get; init; }

    /// <summary>Toughness greater than its own power.</summary>
    public bool ToughnessAbovePower { get; init; }

    /// <summary>"With total power and toughness 5 or less".</summary>
    public int? MaxPowerPlusToughness { get; init; }

    /// <summary>"With power less than or equal to [a quantity]" (evaluated as the effect resolves: "that land's power").</summary>
    public Quantity? MaxPowerFrom { get; init; }

    /// <summary>"With power X or greater" (with <see cref="MaxPowerFrom"/> too: "power equal to X"), X worked out as the effect resolves.</summary>
    public Quantity? MinPowerFrom { get; init; }

    /// <summary>"With toughness X or less, where X is [a quantity]": worked out for the source's controller when the object is
    /// checked (as targets are chosen and again as the ability resolves).</summary>
    public Quantity? MaxToughnessFrom { get; init; }

    /// <summary>"With mana value X or less, where X is [a quantity]": worked out like <see cref="MaxToughnessFrom"/>.</summary>
    public Quantity? MaxManaValueFrom { get; init; }

    /// <summary>"Enters from your hand": it was put onto the battlefield straight from a hand (ninjutsu, "put … from your hand"), not cast.</summary>
    public bool EnteredFromHand { get; init; }

    /// <summary>"A creature dealt damage this turn by a source you controlled": the filter's controller (the source's controller) controlled such a source.</summary>
    public bool DealtDamageThisTurnByYourSource { get; init; }

    /// <summary>"A transformed permanent" (true: back face up, rule 701.27g) or a double-faced permanent front face up (false).</summary>
    public bool? Transformed { get; init; }

    /// <summary>Has at least one counter of this kind on it ("a permanent with a phylactery counter on it").</summary>
    public CounterKind? WithCounterKind { get; init; }

    /// <summary>"Without a +1/+1 counter on it": no counter of this kind.</summary>
    public CounterKind? WithoutCounterKind { get; init; }

    /// <summary>Doesn't share a creature type with a creature the ability's controller controls.</summary>
    public bool NoSharedCreatureTypeWithYours { get; init; }

    /// <summary>Has none of these colors ("nonblack": ["B"]).</summary>
    public IReadOnlyList<string>? NotColors { get; init; }

    /// <summary>Has the card name the source chose as it entered ("lands with the chosen name").</summary>
    public bool ChosenName { get; init; }

    /// <summary>Mana value exactly the amount the trigger is about ("with mana value X" once X was paid for a reflexive ability).</summary>
    public bool ManaValueIsTriggerAmount { get; init; }

    /// <summary>"With the same name as that spell": as the object the ability triggered about (as it was then, if it has moved since).</summary>
    public bool SameNameAsTriggered { get; init; }

    /// <summary>Only the source itself ("sacrifice this enchantment").</summary>
    public bool IsSource { get; init; }

    /// <summary>Has none of these keywords ("except by creatures with flying or reach": blockers without both).</summary>
    public IReadOnlyList<Cards.Keyword>? WithoutKeywords { get; init; }

    /// <summary>"Whose power and toughness aren't equal".</summary>
    public bool PowerNotEqualToughness { get; init; }

    /// <summary>Owned by a player other than the ability's controller ("a permanent owned by another player").</summary>
    public bool NotOwnedByYou { get; init; }

    /// <summary>With the same owner as the source ("with the same owner as this spell").</summary>
    public bool SameOwnerAsSource { get; init; }

    /// <summary>It has mutate ("creature spell with mutate").</summary>
    public bool HasMutate { get; init; }

    /// <summary>Owned by an opponent of the ability's controller ("a nontoken creature an opponent owns").</summary>
    public bool OwnedByOpponent { get; init; }

    /// <summary>"A spell they don't own": its owner isn't its controller.</summary>
    public bool NotOwnedByItsController { get; init; }

    /// <summary>Controlled by an opponent of this player (a filter fixed when an effect is created: "creatures your opponents control").</summary>
    public Core.PlayerId? OpponentOf { get; init; }

    /// <summary>One of the cards a reflexive ability carries ("target creature card exiled this way").</summary>
    public bool AmongFound { get; init; }

    /// <summary>A permanent that entered the battlefield this turn ("target commander that entered this turn").</summary>
    public bool EnteredThisTurn { get; init; }

    /// <summary>Attacked this turn ("a creature … that attacked this turn").</summary>
    public bool AttackedThisTurn { get; init; }

    /// <summary>Attacked this combat ("if a Pirate and a Vehicle attacked this combat"), even if it has left combat since.</summary>
    public bool AttackedThisCombat { get; init; }

    /// <summary>Modified (rule 700.9): it has a counter on it, or is equipped, or is enchanted by an Aura its controller controls.</summary>
    public bool Modified { get; init; }

    /// <summary>A blocked creature: an attacking creature a creature blocked this combat (it stays blocked if the blockers leave combat, rule 509.1h).</summary>
    public bool Blocked { get; init; }

    /// <summary>"Unblocked attacking": an attacking creature that isn't blocked, once blockers are declared (rule 509.1h).</summary>
    public bool Unblocked { get; init; }

    /// <summary>"A creature that's attacking alone": the only creature attacking in this combat.</summary>
    public bool AttackingAlone { get; init; }

    /// <summary>"A spell cast using teamwork": its optional teamwork cost was paid.</summary>
    public bool CastUsingTeamwork { get; init; }

    /// <summary>"If it's the first time that creature has become tapped this turn".</summary>
    public bool FirstTappedThisTurn { get; init; }

    /// <summary>"As long as this creature is monstrous" (rule 701.37b).</summary>
    public bool Monstrous { get; init; }

    /// <summary>"That shares a creature type with it" (with the source).</summary>
    public bool SharesCreatureTypeWithSource { get; init; }

    /// <summary>"Each artifact defending player controls": controlled by the player the source is attacking.</summary>
    public bool ControlledByDefender { get; init; }

    /// <summary>"Creatures attacking that player": attacking the player the triggering attacker attacks (rule 508.5).</summary>
    public bool AttackingTriggeredDefender { get; init; }

    /// <summary>Not the object the trigger is about ("for each other creature you control" than the attacking one).</summary>
    public bool NotTriggered { get; init; }

    /// <summary>With lesser mana value than the object the trigger is about, as it is or last existed ("target creature you control with lesser mana value").</summary>
    public bool LesserManaValueThanTriggered { get; init; }

    /// <summary>"With equal or lesser mana value" than the object the trigger is about.</summary>
    public bool AtMostManaValueOfTriggered { get; init; }

    /// <summary>"If it has the same mana value as [the triggering spell]".</summary>
    public bool SameManaValueAsTriggered { get; init; }

    /// <summary>"With mana value less than or equal to the number of counters on that creature" (the object the trigger is about).</summary>
    public bool MaxManaValueTriggeredCounters { get; init; }

    /// <summary>Not the card the trigger is about, as whatever object it is now ("another target permanent card" after it died).</summary>
    public bool NotTriggeredCard { get; init; }

    /// <summary>"A spell with a single target": a spell on the stack whose targets are one object or player.</summary>
    public bool SingleTargetSpell { get; init; }

    /// <summary>"If it wasn't put onto the battlefield with this ability": not put there by the source's own effect.</summary>
    public bool NotPutByThis { get; init; }

    /// <summary>Not named this ("an Otter spell other than [this card's name]").</summary>
    public string? NotName { get; init; }

    /// <summary>Not in this zone now ("leave the battlefield without dying": not in a graveyard).</summary>
    public State.Zone? NotInZone { get; init; }

    /// <summary>Mana value at most the mana spent to cast the source ("with mana value less than or equal to the amount of mana spent to cast this creature").</summary>
    public bool MaxManaValueSpentOnSource { get; init; }

    /// <summary>"A card with warp": the object has warp (rule 702.185).</summary>
    public bool HasWarp { get; init; }
    /// <summary>"Each creature you control with modular": the object has modular (rule 702.43) and hasn't lost its abilities.</summary>
    public bool HasModular { get; init; }

    /// <summary>"That was cast for its warp cost": a permanent that resolved as a warped spell.</summary>
    public bool CastForWarp { get; init; }

    /// <summary>"Monocolored": exactly one color.</summary>
    public bool Monocolored { get; init; }

    /// <summary>"With mana value less than or equal to the number of colors of mana spent to cast this creature."</summary>
    public bool MaxManaValueColorsSpentOnSource { get; init; }

    /// <summary>"With mana value less than or equal to the number of cards in its controller's graveyard" (a spell's or a permanent's controller).</summary>
    public bool MaxManaValueControllersGraveyard { get; init; }

    /// <summary>"With mana value X or less, where X is the amount of life you gained this turn" (the ability's controller).</summary>
    public bool MaxManaValueLifeGainedThisTurn { get; init; }

    /// <summary>Mana value X or less, X being the resolving spell's ("with mana value X or less").</summary>
    public bool MaxManaValueX { get; init; }

    /// <summary>"With mana value less than X": X as announced for the spell.</summary>
    public bool ManaValueLessThanX { get; init; }

    /// <summary>Toughness X or less, X being the resolving spell's ("destroy all creatures with toughness X or less").</summary>
    public bool MaxToughnessX { get; init; }

    /// <summary>"Of the chosen type", where the source's choice is a card type ("Spells you cast of the chosen type").</summary>
    public bool ChosenCardType { get; init; }

    /// <summary>"That has the same name as a card in your graveyard" (the graveyard of the filter's controller; not the object itself).</summary>
    public bool SharesNameWithYourGraveyard { get; init; }

    /// <summary>"With the same name as a card in their graveyard": a card in the graveyard of the object's controller (not the object itself).</summary>
    public bool SharesNameWithItsControllersGraveyard { get; init; }

    /// <summary>"With the same name as the exiled card": shares a name with a card exiled with the source.</summary>
    public bool SameNameAsExiledWithSource { get; init; }

    /// <summary>"That share a card type with the exiled card": a card type of a face-up card exiled with the source.</summary>
    public bool SharesCardTypeWithExiledWithSource { get; init; }

    /// <summary>"If it has the same name as a permanent": a permanent anyone controls (not the object itself).</summary>
    public bool SharesNameWithAPermanent { get; init; }

    /// <summary>"With three or more level counters on it."</summary>
    public (CounterKind Kind, int Count)? CountersAtLeast { get; init; }

    /// <summary>"With no abilities": no rules text in other zones; on the battlefield, none left (lost) or none at all.</summary>
    public bool NoAbilities { get; init; }

    /// <summary>Mana value X or less, X being the one the source permanent was cast with ("when this creature enters, destroy … with mana value X or less").</summary>
    public bool MaxManaValueSourceX { get; init; }

    /// <summary>"That's enchanted by an Aura you control" (you: the source's controller).</summary>
    public bool EnchantedByYours { get; init; }

    /// <summary>The permanent the source is attached to ("enchanted creature").</summary>
    public bool HostOfSource { get; init; }

    /// <summary>"[An Aura] that's attached to a creature".</summary>
    public bool AttachedToCreature { get; init; }

    /// <summary>"Auras attached to permanents you control": attached to a permanent the source's controller controls.</summary>
    public bool AttachedToYourPermanent { get; init; }

    /// <summary>"Enchant creature with another Aura attached to it": an Aura other than the source is attached to it.</summary>
    public bool EnchantedByAnotherAura { get; init; }

    /// <summary>"For each Aura and Equipment attached to it" on an Aura: attached to the same permanent as the source.</summary>
    public bool AttachedToSourcesHost { get; init; }

    /// <summary>A spell on the stack that targets a permanent matching this ("an Aura spell that targets a modified permanent you control").</summary>
    public ObjectFilter? TargetsMatching { get; init; }

    /// <summary>A spell or ability on the stack with the ability's controller among its targets ("spell that targets you").</summary>
    public bool TargetsYou { get; init; }

    /// <summary>"Spell that targets a player."</summary>
    public bool TargetsAPlayer { get; init; }

    /// <summary>"Its controller controls no other creatures."</summary>
    public bool OnlyCreatureOfItsController { get; init; }

    /// <summary>"Spell that's the Nth spell cast this turn", whoever cast the others.</summary>
    public int? SpellNumberOfTurn { get; init; }

    /// <summary>"Spell that targets you or a permanent you control": a spell on the stack with that player or one of their permanents among its targets.</summary>
    public bool TargetsYouOrYourPermanent { get; init; }

    /// <summary>"Spell that targets a permanent you control": a spell on the stack with a target that is a permanent the source's controller controls.</summary>
    public bool TargetsYourPermanent { get; init; }

    /// <summary>"With mana value X or less, where X is the number of Faeries you control": counted for the source's controller as the filter is checked.</summary>
    public ObjectFilter? MaxManaValueCountYouControl { get; init; }
    /// <summary>Dealt damage this turn by the object the source remembers ("a creature dealt damage by that creature this turn"), by object (rule 400.7).</summary>
    public bool DamagedThisTurnByRemembered { get; init; }

    /// <summary>Card types it must all have ("artifact creature"), where <see cref="Types"/> asks for any one of them.</summary>
    public Cards.CardType AllTypes { get; init; }

    /// <summary>A creature with the greatest power among creatures its controller controls ("a creature with the greatest power among creatures they control").</summary>
    public bool GreatestPowerAmongItsController { get; init; }

    /// <summary>"Its power is greater than each other creature's power": a creature whose power is above every other creature's on the battlefield.</summary>
    public bool PowerGreaterThanEachOtherCreature { get; init; }
    /// <summary>"With mana value equal to [this]'s power".</summary>
    public bool ManaValueIsSourcePower { get; init; }
    /// <summary>"With mana value equal to the number of [kind] counters on [this]".</summary>
    public CounterKind? ManaValueIsSourceCounters { get; init; }

    /// <summary>A creature with the greatest mana value among creatures its controller controls.</summary>
    public bool GreatestManaValueAmongItsController { get; init; }

    /// <summary>Is in this zone ("from your graveyard", "exiled card").</summary>
    public State.Zone? InZone { get; init; }

    /// <summary>Has flashback (printed or given by an effect).</summary>
    public bool HasFlashback { get; init; }

    /// <summary>Has disturb (printed on its front face).</summary>
    public bool HasDisturb { get; init; }

    /// <summary>A spell being cast for its disturb cost.</summary>
    public bool CastWithDisturb { get; init; }

    /// <summary>Has (true) or doesn't have (false) a mana ability.</summary>
    public bool? HasManaAbility { get; init; }

    /// <summary>"That doesn't share a land type with a land you control."</summary>
    public bool SharesNoLandTypeWithYours { get; init; }

    /// <summary>"With a kicker ability".</summary>
    public bool HasKicker { get; init; }

    /// <summary>"That blocked this turn".</summary>
    public bool BlockedThisTurn { get; init; }

    /// <summary>"Whose controller has eight or more cards in their graveyard": at least this many.</summary>
    public int? ControllerGraveyardAtLeast { get; init; }

    /// <summary>"A card that has an Adventure" (rule 715.1: an adventurer card; an Omen card doesn't count).</summary>
    public bool HasAdventure { get; init; }

    /// <summary>"A card with awaken."</summary>
    public bool HasAwaken { get; init; }

    /// <summary>A card in a graveyard that "wasn't put there this combat".</summary>
    public bool NotPutThereThisCombat { get; init; }

    /// <summary>"With an activated ability that isn't a mana ability."</summary>
    public bool HasNonManaActivatedAbility { get; init; }

    /// <summary>"With an even mana value" (zero is even).</summary>
    public bool EvenManaValue { get; init; }

    /// <summary>"With an odd mana value."</summary>
    public bool OddManaValue { get; init; }

    /// <summary>"That's blocking it": the creature a "becomes blocked" trigger is about (in sacrifices).</summary>
    public bool BlockingTriggered { get; init; }

    /// <summary>"Without {X} in its mana cost."</summary>
    public bool NoXInCost { get; init; }

    /// <summary>"With greater mana value [than the permanent exiled this way]", as it last existed there.</summary>
    public bool GreaterManaValueThanExiled { get; init; }

    /// <summary>Has none of these subtypes ("each creature that isn't a Kraken, Leviathan, Merfolk, Octopus, or Serpent").</summary>
    public IReadOnlyList<string>? NotSubtypes { get; init; }
    /// <summary>Has every one of these subtypes ("a Spider Hero card").</summary>
    public IReadOnlyList<string>? AllSubtypes { get; init; }
    /// <summary>Has devoid (rule 702.114): "a spell with devoid".</summary>
    public bool Devoid { get; init; }

    /// <summary>Isn't this object ("other creatures" than the one an effect chose).</summary>
    public (Core.CardId Card, int Version)? NotObject { get; init; }
    /// <summary>Is controlled by this player ("creatures that player controls", the player settled as the effect happened).</summary>
    public Core.PlayerId? OfPlayer { get; init; }
    /// <summary>"With a counter on it" (true) or "with no counters on it" (false): counters of any kind, unlike <see cref="HasCounters"/> (+1/+1 only).</summary>
    public bool? HasAnyCounters { get; init; }
    /// <summary>Is one or both of the two colors chosen for the source ("choose two colors").</summary>
    public bool ChosenColors { get; init; }
    /// <summary>A spell cast from a library.</summary>
    public bool CastFromLibrary { get; init; }
    /// <summary>"Creatures blocking or blocked by [this]".</summary>
    public bool BlockingOrBlockedBySource { get; init; }

    public static readonly ObjectFilter Anything = new(Controller: ControllerFilter.Any);

    /// <summary>Matches no object: mana "spent only to turn permanents face up" pays for no spell.</summary>
    public static readonly ObjectFilter Nothing = new(Controller: ControllerFilter.Any, Name: "\0");

    public static readonly ObjectFilter YourCreatures = new(Cards.CardType.Creature);
}
