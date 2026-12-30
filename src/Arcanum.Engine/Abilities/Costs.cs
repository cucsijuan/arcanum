// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Mana;

namespace Arcanum.Engine.Abilities;

/// <summary>
/// Non-mana costs: "discard a card", "sacrifice a creature" / "sacrifice another creature", "pay 2 life".
/// </summary>
/// <param name="Sacrifice">What must be sacrificed (null: nothing); the filter's controller is ignored (you control it).</param>
public sealed record ExtraCost(int Discard = 0, ObjectFilter? Sacrifice = null, int SacrificeCount = 1, int PayLife = 0)
{
    /// <summary>"Discard a card at random": the cards are picked at random, not chosen.</summary>
    public bool DiscardAtRandom { get; init; }

    /// <summary>"Exile any number of black cards from your graveyard with fifteen or more black mana symbols among their mana costs" (with <see cref="ExileFromGraveyardFilter"/>).</summary>
    public int ExileBlackSymbols { get; init; }

    /// <summary>"Exile any number of other cards from your graveyard with four or more card types among them" (escape).</summary>
    public int ExileCardTypes { get; init; }

    /// <summary>"Ward—Get five poison counters": the payer gets this many poison counters (always payable).</summary>
    public int GetPoison { get; init; }

    /// <summary>"You may have an opponent gain N life" instead of paying a mana cost: an opponent who can gain life gains it.</summary>
    public int OpponentGainsLife { get; init; }

    /// <summary>With <see cref="RemoveCountersFromYourCreatures"/>: only counters of these kinds ("remove a +1/+1 counter or a charge counter").</summary>
    public IReadOnlyList<CounterKind>? RemoveCounterKinds { get; init; }

    /// <summary>"Sacrifice half the [filter] you control, rounded up": <see cref="SacrificeCount"/> is worked out when the cost is paid.</summary>
    public bool SacrificeHalfRoundedUp { get; init; }

    /// <summary>"Sacrifice three artifact tokens with different names": the sacrificed permanents must have different names.</summary>
    public bool SacrificeDifferentNames { get; init; }

    /// <summary>"Discard three cards with different names": the discarded cards must have different names.</summary>
    public bool DiscardDifferentNames { get; init; }

    /// <summary>"Discard two nonland cards with the same name": the discarded cards must share a name.</summary>
    public bool DiscardSameName { get; init; }

    /// <summary>"Tap N untapped [filter] you control" (e.g. ten Elves).</summary>
    public ObjectFilter? TapCreatures { get; init; }
    public int TapCount { get; init; }

    /// <summary>"Pay life equal to the number of colors in your commanders' color identity" (on top of <see cref="ExtraCost.PayLife"/>).</summary>
    public bool LifeFromCommanderColors { get; init; }

    /// <summary>"Pay 1 life for each card in your hand" (on top of <see cref="ExtraCost.PayLife"/>).</summary>
    public bool LifeFromHandSize { get; init; }

    /// <summary>With <see cref="ExileYouControl"/>: one permanent for each of these, all different ("artifacts you control named A and B").</summary>
    public IReadOnlyList<ObjectFilter>? ExileYouControlEachOf { get; init; }

    /// <summary>"Roll a d8" as a cost: the result is "rolled" for the ability (0: no roll).</summary>
    public int RollDie { get; init; }

    /// <summary>"Return an artifact you control to its owner's hand": one permanent matching this (the source too).</summary>
    public ObjectFilter? ReturnToHand { get; init; }

    /// <summary>A permanent that can't be the one returned for <see cref="ReturnToHand"/> (the source granting beam me up).</summary>
    public Arcanum.Engine.Core.CardId? ReturnToHandExcept { get; init; }

    /// <summary>The return pays a beam me up cost: a permanent that "can't be beamed up" can't be returned.</summary>
    public bool ReturnToHandBeam { get; init; }

    /// <summary>"Behold a [filter]": choose one you control or reveal one from your hand (rule 701.4).</summary>
    public ObjectFilter? Behold { get; init; }

    /// <summary>"Exile a creature you control": one permanent you control matching this, exiled and linked to the permanent the spell becomes (rule 607.2).</summary>
    public ObjectFilter? ExileYouControl { get; init; }

    /// <summary>"Exile … four other artifact creatures and/or Vehicles you control": how many <see cref="ExileYouControl"/> takes.</summary>
    public int ExileYouControlCount { get; init; } = 1;

    /// <summary>"Exile an instant or sorcery spell you control": one such spell on the stack (not the one being paid for).</summary>
    public ObjectFilter? ExileSpell { get; init; }

    /// <summary>"Behold a [filter] and exile it": the beheld card is exiled, linked to the permanent the spell becomes (rule 607.2).</summary>
    public bool BeholdExile { get; init; }

    /// <summary>
    /// "Choose a creature you control or a warped creature card you own in exile": chosen like <see cref="Behold"/>, but among the
    /// warped cards its payer owns in exile instead of the cards in their hand (nothing is revealed).
    /// </summary>
    public bool BeholdWarpedExile { get; init; }

    /// <summary>"Behold three Elementals": how many different objects (1 when not said).</summary>
    public int BeholdCount { get; init; } = 1;

    /// <summary>"Choose a creature type and behold N creatures of that type": the type is chosen as the cost is paid (the spell's chosen type).</summary>
    public bool BeholdChooseType { get; init; }

    /// <summary>Crew N: tap untapped creatures you control with total power N or greater (rule 702.122).</summary>
    public int CrewPower { get; init; }

    /// <summary>"You may remove a loyalty counter from a planeswalker you control rather than pay this Vehicle's crew cost": paying this activates its crew ability.</summary>
    public bool InsteadOfCrew { get; init; }

    /// <summary>Remove N counters from among creatures you control (or, with <see cref="RemoveCountersFrom"/>, among those permanents).</summary>
    public int RemoveCountersFromYourCreatures { get; init; }

    /// <summary>"Remove X loyalty counters from among planeswalkers you control": the X announced for the spell (at least 1).</summary>
    public bool RemoveCountersX { get; init; }

    /// <summary>The permanents you control the counters are removed from ("remove a counter from a nonland permanent you control").</summary>
    public ObjectFilter? RemoveCountersFrom { get; init; }

    /// <summary>Only counters of this kind ("remove a +1/+1 counter from …").</summary>
    public CounterKind? RemoveCountersKind { get; init; }

    /// <summary>"… from a permanent you control or suspended card you own": the player's suspended cards in exile may give the counters too.</summary>
    public bool RemoveCountersAlsoFromSuspended { get; init; }

    /// <summary>"From each of two creatures": every counter comes from a different permanent.</summary>
    public bool RemoveCountersFromDifferent { get; init; }

    /// <summary>All the counters come off one permanent ("remove X counters from an artifact or creature you control").</summary>
    public bool RemoveCountersFromOne { get; init; }

    /// <summary>"Mill N cards" as a cost (it can't be paid with fewer cards in the library, rule 701.13b).</summary>
    public int Mill { get; init; }

    /// <summary>The discarded cards must match this ("discard a legendary card with the same name as …").</summary>
    public ObjectFilter? DiscardFilter { get; init; }

    /// <summary>"Exile three cards from your graveyard".</summary>
    public int ExileFromGraveyard { get; init; }

    /// <summary>Collect evidence N (rule 701.59a): exile any number of cards from your graveyard with total mana value N or greater.</summary>
    public int CollectEvidence { get; init; }

    /// <summary>"Collect evidence X, where X is the total mana value of the permanents this spell targets": set once the targets are chosen.</summary>
    public bool CollectEvidenceTargetsManaValue { get; init; }

    /// <summary>"You may collect evidence X": the payer chooses X as they pay (the X is what "this deals X damage" counts).</summary>
    public bool CollectEvidenceX { get; init; }

    /// <summary>The cards exiled from the graveyard for this cost are linked to the source ("cards exiled with it", rule 607.2).</summary>
    public bool ExileLinked { get; init; }

    /// <summary>"Reveal the player you chose": only once a player was (secretly) chosen; the choice is shown to all as the cost is paid.</summary>
    public bool RevealChosenPlayer { get; init; }

    /// <summary>Bargain (rule 702.166a): the optional sacrifice of an artifact, enchantment, or token, named so in prompts.</summary>
    public bool Bargain { get; init; }

    /// <summary>Teamwork N: with <see cref="CrewPower"/>, tapping creatures with total power N or more is a spell's cost, not crewing.</summary>
    public bool Teamwork { get; init; }

    /// <summary>Saddle N (rule 702.171a): with <see cref="CrewPower"/>, tapping other creatures with total power N or more saddles the source (plain power, not crewing).</summary>
    public bool Saddle { get; init; }

    /// <summary>The exiled cards must match this ("exile a creature card from your graveyard").</summary>
    public ObjectFilter? ExileFromGraveyardFilter { get; init; }

    /// <summary>"Exile the top creature card of your graveyard": only the topmost card matching <see cref="ExileFromGraveyardFilter"/> can be exiled.</summary>
    public bool ExileTopmostFromGraveyard { get; init; }

    /// <summary>"Put a card an opponent owns from exile into that player's graveyard" (processors).</summary>
    public bool ProcessOpponentsExiled { get; init; }

    /// <summary>How many cards <see cref="ProcessOpponentsExiled"/> puts ("put two cards your opponents own from exile into their owners' graveyards"); 0 means one.</summary>
    public int ProcessCount { get; init; }

    /// <summary>"Put a [filter] card exiled with [this] into its owner's graveyard".</summary>
    public ObjectFilter? ReturnExiledWithSource { get; init; }

    /// <summary>Forage (rule 701.61a): "exile three cards from your graveyard or sacrifice a Food", the player's choice.</summary>
    public bool Forage { get; init; }

    /// <summary>"Reveal a Dinosaur card from your hand or pay {1}": the card to reveal, and the generic mana paid instead (<see cref="RevealOrPay"/>).</summary>
    public ObjectFilter? RevealFromHandOrPay { get; init; }
    public int RevealOrPay { get; init; }

    /// <summary>"Pay {E}{E}" (rule 107.14): remove that many energy counters from the payer.</summary>
    public int Energy { get; init; }

    /// <summary>Blight N (a keyword action): "put N -1/-1 counters on a creature you control", the creature chosen as the cost is paid.</summary>
    public int Blight { get; init; }

    /// <summary>"Put a -1/-1 counter on a creature you control" without the word blight: the same payment, but nobody blights.</summary>
    public bool BlightUnnamed { get; init; }

    /// <summary>"Blight X": the spell's X counters (<see cref="Blight"/> once X is announced).</summary>
    public bool BlightX { get; init; }

    /// <summary>"Exile X cards from your graveyard": the spell's X cards (<see cref="ExileFromGraveyard"/> once X is announced).</summary>
    public bool ExileGraveyardX { get; init; }

    /// <summary>"Discard X land cards": the spell's X cards (<see cref="Discard"/> once X is announced).</summary>
    public bool DiscardX { get; init; }

    /// <summary>
    /// Waterbend {N} (a keyword action): pay {N}, where the payer may tap untapped artifacts and creatures they control, each paying for
    /// {1}. It is generic mana added to what is paid, not a non-mana cost.
    /// </summary>
    public int Waterbend { get; init; }

    /// <summary>"Waterbend {X}": the spell's X (<see cref="Waterbend"/> once X is announced; the spell asks for X even with no {X} in its cost).</summary>
    public bool WaterbendX { get; init; }

    /// <summary>"Exile a green card from your hand": one matching card other than the spell being cast, revealed as it is exiled.</summary>
    public ObjectFilter? ExileFromHand { get; init; }

    /// <summary>How many such cards ("exile two blue cards from your hand").</summary>
    public int ExileFromHandCount { get; init; } = 1;

    /// <summary>"Reveal a creature card from your hand" (the source isn't one of them).</summary>
    public ObjectFilter? RevealFromHand { get; init; }

    /// <summary>"Reveal X white cards from your hand": how many are revealed.</summary>
    public int RevealFromHandCount { get; init; } = 1;

    /// <summary>With <see cref="ExileFromHand"/>: "a blue card with mana value X": the card exiled says what X is (chosen as the spell is cast).</summary>
    public bool ExileFromHandSetsX { get; init; }

    /// <summary>"Discard an Island card and another card": one of the cards discarded matches this.</summary>
    public ObjectFilter? DiscardIncluding { get; init; }

    /// <summary>"Discard your hand": every card in the hand (an empty hand pays it too).</summary>
    public bool DiscardHand { get; init; }

    /// <summary>"Return two lands you control to their owner's hand": how many permanents matching <see cref="ReturnToHand"/>.</summary>
    public int ReturnToHandCount { get; init; } = 1;

    /// <summary>"Sacrifice a Swamp and a Forest": with <see cref="Sacrifice"/> (matching any of them), one different permanent for each of these.</summary>
    public IReadOnlyList<ObjectFilter>? SacrificeEachOf { get; init; }

    /// <summary>Craft's materials (rule 702.167a): exiled from among other permanents you control and/or cards in your graveyard.</summary>
    public CraftMaterials? Craft { get; init; }
}

/// <summary>
/// "Craft with [materials]" (rule 702.167): <see cref="Count"/> objects matching <see cref="Filter"/> ("two creatures"), or at
/// least that many with <see cref="OrMore"/> ("one or more Dinosaurs"), or one different object for each of <see cref="EachOf"/>
/// ("a Dinosaur, a Merfolk, a Pirate, and a Vampire"). Each is another permanent you control or a card in your graveyard
/// (rule 702.167b). <see cref="ShareCardType"/>: the chosen objects share a card type ("two that share a card type").
/// </summary>
public sealed record CraftMaterials(ObjectFilter Filter, int Count = 1)
{
    public bool OrMore { get; init; }
    public IReadOnlyList<ObjectFilter>? EachOf { get; init; }
    public bool ShareCardType { get; init; }

    /// <summary>The materials as the card names them ("an artifact", "two creatures").</summary>
    public string Text { get; init; } = "the materials";

    /// <summary>The fewest objects that pay it.</summary>
    public int Least => EachOf?.Count ?? Count;
}

/// <summary>
/// "Costs {N} less to cast": a fixed amount when <see cref="Condition"/> holds, or that amount for each permanent
/// matching <see cref="PerPermanent"/> (or each card in your graveyard matching <see cref="PerGraveyardCard"/>).
/// Only generic mana is reduced (rule 601.2f).
/// </summary>
public sealed record CostReduction(int Amount, Condition? Condition = null, ObjectFilter? PerPermanent = null, ObjectFilter? PerGraveyardCard = null)
{
    /// <summary>"Costs {N} less to cast if it targets a [filter]."</summary>
    public ObjectFilter? IfTargets { get; init; }

    /// <summary>"Costs {X} less, where X is [quantity]."</summary>
    public Quantity? AmountFrom { get; init; }

    /// <summary>"Costs {1}{U} less": also one mana symbol of this color less, when the reduction applies (rule 118.7c).</summary>
    public Mana.ManaType? Color { get; init; }

    /// <summary>"Costs {U} less for each …": <see cref="AmountFrom"/> times <see cref="Color"/>, not generic mana.</summary>
    public bool ColorTimesAmount { get; init; }

    /// <summary>"Costs {X} less, where X is the total power of creatures you control" (those matching <see cref="PowerFilter"/>).</summary>
    public bool ByTotalPower { get; init; }
    public ObjectFilter? PowerFilter { get; init; }

    /// <summary>"This spell costs {N} less to cast if it's bargained": only when its optional additional cost is paid (rule 601.2f).</summary>
    public bool IfAdditionalCostPaid { get; init; }

    /// <summary>"…{1} less to cast if you control an artifact and {1} less to cast if you control an enchantment": another reduction
    /// of the same ability, checked on its own (written as an array of reductions).</summary>
    public CostReduction? Also { get; init; }
}

/// <summary>One way to pay a cost when there are alternatives ("sacrifice a creature or pay {3}{B}").</summary>
public sealed record CostOption(Mana.ManaCost? Mana, ExtraCost? Extra);

/// <summary>"You may pay [cost] rather than pay this spell's mana cost if [condition]".</summary>
public sealed record AlternativeCost(Mana.ManaCost Cost, Condition? If = null)
{
    /// <summary>"… and as though it had flash": paying it, the spell can be cast any time its caster could cast an instant.</summary>
    public bool AsThoughFlash { get; init; }

    /// <summary>Non-mana parts of the alternative cost ("pay {W} and tap four untapped creatures you control with flying").</summary>
    public ExtraCost? Extra { get; init; }
}

/// <summary>Riders on mana from a source (rule 106.6): what happens when it's spent on matching spells.</summary>
public enum ManaRider { None, HasteForDragonCreatureSpells, CopyRedInstantOrSorcery, LegendaryUncounterable, Uncounterable, InstantOrSorceryUncounterable, ScryIfSharesTypeWithCommander, CommanderEntersWithCastCountCounters,
    /// <summary>"When you spend this mana to cast your commander, scry X, where X is the number of times it's been cast from the command zone this game."</summary>
    ScryCommanderCasts,
    /// <summary>"When you spend this mana to cast an instant or sorcery spell with mana value 3 or less, you may exile that spell instead of putting
    /// it into its owner's graveyard as it resolves" (exiled with the mana's source).</summary>
    MayExileSmallInstantOrSorceryWithSource,
    /// <summary>"If that mana is spent to cast a non-Human creature spell, that creature enters with an additional +1/+1 counter on it" (one per such mana).</summary>
    NonHumanCreatureEntersWithCounter,
    /// <summary>"If any of that mana is spent on a creature spell, it gains haste until end of turn."</summary>
    HasteForCreatureSpells,
    /// <summary>"When you spend this mana to cast a spell or activate an ability, copy that spell or ability. You may choose new targets for the copy."</summary>
    CopySpellOrAbility,
    /// <summary>"When that mana is spent to cast an instant or sorcery spell, copy that spell and you may choose new targets for the copy."</summary>
    CopyInstantOrSorcery,
    /// <summary>"If that mana is spent on a creature spell, it gains riot."</summary>
    CreatureGainsRiot,
    /// <summary>"If that mana is spent on a multicolored creature spell, that creature enters with an additional +1/+1 counter on it" (one per such mana).</summary>
    MulticoloredCreatureEntersWithCounter,
}
