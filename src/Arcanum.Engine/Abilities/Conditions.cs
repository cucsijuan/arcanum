// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>A game-state check an ability or effect depends on ("if you attacked this turn", ...).</summary>
public abstract record Condition;

/// <summary>"If you attacked this turn" (raid).</summary>
public sealed record AttackedThisTurn : Condition;

/// <summary>"If a creature died this turn" (morbid).</summary>
public sealed record CreatureDiedThisTurn : Condition
{
    /// <summary>"If a non-Zombie creature died this turn": the dead creature, as it last existed, matches this.</summary>
    public ObjectFilter? Filter { get; init; }
}

/// <summary>"If you gained life this turn" / "if you gained N or more life this turn".</summary>
public sealed record GainedLifeThisTurn(int AtLeast = 1) : Condition;

/// <summary>"If there are N or more cards in your graveyard" (threshold: seven).</summary>
public sealed record CardsInGraveyard(int AtLeast, ObjectFilter? Filter = null) : Condition;

/// <summary>"If you control [N or more] [objects]" — e.g. ferocious is a creature with power 4 or greater.</summary>
public sealed record YouControl(ObjectFilter Filter, int AtLeast = 1) : Condition
{
    /// <summary>"… other than that creature": the (first) target doesn't count.</summary>
    public bool ExceptTarget { get; init; }
}

/// <summary>"If you have N or more life".</summary>
public sealed record LifeAtLeast(int Amount) : Condition;

/// <summary>"If [condition] isn't true" / "unless".</summary>
public sealed record Not(Condition Inner) : Condition;

/// <summary>"As long as the top card of your library is [filter]" (false while the library is empty).</summary>
public sealed record TopOfLibrary(ObjectFilter Filter) : Condition;

/// <summary>"If it was kicked" / "if this spell was kicked".</summary>
public sealed record WasKicked : Condition;

/// <summary>"If it was kicked with its {W} kicker": the first (1) or second (2) kicker cost of "Kicker {W} and/or {2}{B}" was paid.</summary>
public sealed record WasKickedWith(int Kicker) : Condition;

/// <summary>"If this spell's additional cost was paid": its optional additional cost (<see cref="Cards.CardDefinition.OptionalAdditionalCost"/>).</summary>
public sealed record AdditionalCostWasPaid : Condition;

/// <summary>"If the {1}{B} cost was paid": the spell was cast for its alternative cost (<see cref="Cards.CardDefinition.AlternativeCost"/>).</summary>
public sealed record AlternativeCostWasPaid : Condition;

/// <summary>"If its evoke cost was paid" (rule 702.74a): the permanent was cast for its evoke cost.</summary>
public sealed record WasEvoked : Condition;

/// <summary>"Unless it escaped": the source permanent was cast with escape (rule 702.138).</summary>
public sealed record Escaped : Condition;

/// <summary>"If its prowl cost was paid": the source permanent was cast for a prowl cost (rule 702.76).</summary>
public sealed record Prowled : Condition;

/// <summary>"If this spell was foretold": cast for its foretell cost.</summary>
public sealed record WasForetold : Condition;

/// <summary>"If it was a creature": the source as it last existed on the battlefield.</summary>
public sealed record SourceWasMatching(ObjectFilter Filter) : Condition;

/// <summary>"If it was the second spell you cast this turn": which spell of its caster's turn the source was.</summary>
public sealed record WasNthSpellCast(int Nth) : Condition;
/// <summary>"If its sneak cost was paid" (the spell, or the permanent it became); with <see cref="ThisTurn"/>, "… was paid this turn".</summary>
public sealed record WasSneaked(bool ThisTurn = false) : Condition;
/// <summary>"If it was cast using web-slinging" (the source, as a spell or as the permanent it became).</summary>
public sealed record CastUsingWebSlinging : Condition;
/// <summary>"If this spell's mayhem cost was paid".</summary>
public sealed record MayhemCostPaid : Condition;

/// <summary>"Activate only if this Class is level N" (rule 716.2a).</summary>
public sealed record ClassLevelIs(int Level) : Condition;

/// <summary>"If they lost life this turn": the target player (at that target index) lost life this turn.</summary>
public sealed record TargetPlayerLostLife(int Index) : Condition;

/// <summary>"If an opponent lost life this turn".</summary>
public sealed record OpponentLostLifeThisTurn : Condition;

/// <summary>"If you lost life last turn" / "if an opponent lost life last turn" (the turn before this one, whoever's it was).</summary>
public sealed record LostLifeLastTurn(bool Opponent) : Condition;

/// <summary>"If you control each creature on the battlefield with the greatest power" (false with no creatures).</summary>
public sealed record ControlEachGreatestPower : Condition;

/// <summary>"If it's your turn" / "during your turn".</summary>
public sealed record YourTurn : Condition;

/// <summary>"During extra turns": the current turn is an extra turn (of any player).</summary>
public sealed record DuringExtraTurn : Condition;

/// <summary>"During each opponent's end step".</summary>
public sealed record OpponentsEndStep : Condition;

/// <summary>"If you control eight or more artifacts with the same name as one another".</summary>
public sealed record SameNameAtLeast(ObjectFilter Filter, int Count) : Condition;

/// <summary>"If two or more players have lost the game".</summary>
public sealed record PlayersLostAtLeast(int Count) : Condition;

/// <summary>"While it's exiled": the source is in exile.</summary>
public sealed record SourceInExile : Condition;

/// <summary>"If this card is suspended" (rule 702.62): in exile with suspend and time counters.</summary>
public sealed record SourceSuspended : Condition;

/// <summary>"If an opponent searched their library this turn."</summary>
public sealed record OpponentSearchedLibraryThisTurn : Condition;

/// <summary>"If an opponent had N or more [type] enter the battlefield under their control this turn" (Traps).</summary>
public sealed record OpponentHadPermanentsEnterThisTurn(Cards.CardType Types, int AtLeast) : Condition
{
    /// <summary>"If an opponent had a green creature enter the battlefield under their control this turn": the permanents
    /// that count must also match this (checked as they entered, or as they last existed).</summary>
    public ObjectFilter? Filter { get; init; }
}

/// <summary>"If an opponent gained life this turn".</summary>
public sealed record OpponentGainedLifeThisTurn : Condition;

/// <summary>"If an opponent drew N or more cards this turn".</summary>
public sealed record OpponentDrewThisTurn(int AtLeast) : Condition;

/// <summary>"If an opponent had N or more cards put into their graveyard from anywhere this turn".</summary>
public sealed record OpponentCardsPutIntoGraveyardThisTurn(int AtLeast) : Condition;

/// <summary>"If you've been dealt damage by N or more creatures this turn" (different creatures, as they were then).</summary>
public sealed record CreaturesDealtDamageToYouThisTurn(int AtLeast) : Condition;

/// <summary>"If a noncreature permanent under your control was destroyed this turn by a spell or ability an opponent controlled".</summary>
public sealed record NoncreaturePermanentDestroyedByOpponentThisTurn : Condition;
/// <summary>"If an enchantment was put into your graveyard from the battlefield this turn".</summary>
public sealed record EnchantmentPutIntoYourGraveyardFromBattlefieldThisTurn : Condition;

/// <summary>"If a creature spell you cast this turn was countered by a spell or ability an opponent controlled".</summary>
public sealed record CreatureSpellCounteredByOpponentThisTurn : Condition;

/// <summary>"If N or more creatures are attacking" (whoever controls them).</summary>
public sealed record CreaturesAttackingAtLeast(int AtLeast) : Condition;

/// <summary>"If an opponent cast [N] or more spells this turn."</summary>
public sealed record OpponentCastSpellsThisTurnAtLeast(int Count) : Condition;

/// <summary>"If you haven't cast a spell from your hand this turn".</summary>
public sealed record NoSpellFromHandThisTurn : Condition;
/// <summary>"if you've played a land or cast a spell this turn from anywhere other than your hand".</summary>
public sealed record PlayedOrCastNotFromHandThisTurn : Condition;

/// <summary>"If you've committed a crime this turn".</summary>
public sealed record CommittedCrimeThisTurn : Condition;

/// <summary>"If the source has N or more +1/+1 counters on it".</summary>
public sealed record SourceHasCounters(int AtLeast, CounterKind Kind = CounterKind.PlusOnePlusOne) : Condition
{
    /// <summary>And no more than this many ("LEVEL 2-3" on a leveler, rule 711.2a).</summary>
    public int? AtMost { get; init; }
}

/// <summary>"If there are twenty or more counters on it": counters of every kind together.</summary>
public sealed record SourceHasCountersOfAnyKind(int AtLeast) : Condition;

/// <summary>"As long as it's attacking".</summary>
public sealed record SourceAttacking : Condition;

/// <summary>"If a creature is attacking you" (you, not a permanent of yours).</summary>
public sealed record CreatureAttackingYou : Condition;

/// <summary>"If it's a Zombie card" / "if it was a creature card": the target at <paramref name="Index"/> matches.</summary>
public sealed record TargetMatches(int Index, ObjectFilter Filter) : Condition;

/// <summary>"As long as your life total is at least N greater than your starting life total".</summary>
public sealed record LifeAboveStarting(int AtLeast) : Condition;

/// <summary>"If [condition A] and [condition B]".</summary>
public sealed record All(IReadOnlyList<Condition> Conditions) : Condition;

/// <summary>One or another of several conditions ("if the result is greater than the damage dealt or the result is 12").</summary>
public sealed record AnyOf(IReadOnlyList<Condition> Conditions) : Condition;

/// <summary>"Cast this spell only before combat or during combat before blockers are declared", whoever's turn it is (rule 506.7).</summary>
public sealed record BeforeBlockers : Condition;

/// <summary>"… deals damage to the player who cast [this]": the triggering player is the one whose effect granted the ability (bound as it's granted).</summary>
public sealed record TriggeredPlayerIsGranter(Arcanum.Engine.Core.PlayerId? Granter = null) : Condition;

/// <summary>"If creatures you control have total power N or greater".</summary>
public sealed record TotalPowerAtLeast(int Amount) : Condition;

/// <summary>"If you attacked with N or more creatures" (counts creatures you control that are attacking).</summary>
public sealed record AttackingCreatures(int AtLeast) : Condition;

/// <summary>The target player at <paramref name="Index"/> has exactly <paramref name="Life"/> life.</summary>
public sealed record TargetLifeExactly(int Index, int Life) : Condition;

/// <summary>The value chosen for X is at least <paramref name="AtLeast"/>.</summary>
public sealed record XAtLeast(int AtLeast) : Condition;

/// <summary>The object the trigger was about was attacking when it left the battlefield.</summary>
public sealed record TriggeredWasAttacking : Condition;

/// <summary>"If it exploited that creature": the triggering creature was sacrificed for this source's exploit.</summary>
public sealed record TriggeredExploitedBySource : Condition;

/// <summary>The source had the subtype when it was last on the battlefield ("if it wasn't a Demon").</summary>
public sealed record SourceWasSubtype(string Subtype) : Condition;

/// <summary>The source had counters of a kind when it was last on the battlefield.</summary>
public sealed record SourceHadCounters(CounterKind? Kind) : Condition;

/// <summary>This effect sacrificed at least one permanent of yours.</summary>
public sealed record YouSacrificedThisWay : Condition;

/// <summary>"That land had a nonbasic land type": a permanent returned to hand to pay the ability's cost, as it last existed on the battlefield.</summary>
public sealed record ReturnedForCostHadNonbasicLandType : Condition;

/// <summary>"If another opponent controls one or more nonland permanents that spell could target" (about the triggering spell's single target).</summary>
public sealed record SpellCouldTargetAnotherOpponentsPermanent : Condition;

/// <summary>"If you do" after "you may cast that card": the effect cast a spell.</summary>
public sealed record CastThisWay : Condition;

/// <summary>This effect created at least one token so far ("When you do" after "create …").</summary>
public sealed record CreatedThisWay : Condition;

/// <summary>You control at least <paramref name="AtLeast"/> matching permanents with different names.</summary>
public sealed record DifferentNames(ObjectFilter Filter, int AtLeast) : Condition;

/// <summary>This ability has resolved at least <paramref name="Times"/> times this turn (including now).</summary>
public sealed record ResolvedThisTurn(int Times, bool Exactly = false) : Condition;

/// <summary>"If this ability has been activated N or more times this turn" (checked as it resolves; every activation counts).</summary>
public sealed record ActivatedThisTurn(int Times) : Condition;

/// <summary>"If you cast it from your hand" / "if you cast it".</summary>
public sealed record WasCastFromHand : Condition;

/// <summary>"If this spell is the first spell you've cast this game".</summary>
public sealed record FirstSpellOfGame : Condition;

/// <summary>"If a permanent was returned to your hand from the battlefield this turn".</summary>
public sealed record PermanentReturnedToYourHandThisTurn : Condition;

/// <summary>You have begun an extra turn this game (scripts negate it for "if you haven't begun an extra turn this game").</summary>
public sealed record BegunExtraTurnThisGame : Condition;

/// <summary>The object the trigger was about has at least <paramref name="AtLeast"/> +1/+1 counters.</summary>
public sealed record TriggeredHasCounters(int AtLeast) : Condition;

/// <summary>The target at <paramref name="Attached"/> is attached to the target at <paramref name="To"/>.</summary>
public sealed record TargetAttachedTo(int Attached, int To) : Condition;

/// <summary>The source currently matches the filter ("if this creature is a Scout").</summary>
public sealed record SourceIs(ObjectFilter Filter) : Condition;

/// <summary>A quantity is at least <paramref name="AtLeast"/> ("if at least one creature card was exiled this way").</summary>
public sealed record QuantityAtLeast(Quantity Quantity, int AtLeast) : Condition;

/// <summary>One quantity is less than another ("if the amount of mana spent to cast that spell was less than its mana value").</summary>
public sealed record QuantityLessThan(Quantity Left, Quantity Right) : Condition;

/// <summary>
/// Increment (rule 702.191a): "if this permanent is a creature and the amount of mana spent to cast that spell is greater than this
/// creature's power or this creature's toughness" — the spell of the cast trigger.
/// </summary>
public sealed record IncrementHolds : Condition;

/// <summary>The X the source was cast with is at least <paramref name="AtLeast"/> (0 if it wasn't cast): "if X is 3 or more" as it enters.</summary>
public sealed record CastXAtLeast(int AtLeast) : Condition;

/// <summary>Echo (rule 702.30a): "if this permanent came under your control since the beginning of your last upkeep".</summary>
public sealed record EchoDue : Condition;

/// <summary>"If one or more cards were put into exile this turn" (any cards, from anywhere).</summary>
public sealed record CardsExiledThisTurn(int AtLeast) : Condition;

/// <summary>"If you cast it" (from anywhere).</summary>
public sealed record WasCast : Condition;

/// <summary>"As long as it's untapped": the source permanent is untapped.</summary>
public sealed record SourceUntapped : Condition;

/// <summary>The target at <paramref name="Index"/> was controlled by the ability's controller (as it last existed if it left).</summary>
public sealed record TargetControlledByYou(int Index) : Condition;

/// <summary>"If this spell was cast from a graveyard".</summary>
public sealed record WasCastFromGraveyard : Condition;

/// <summary>"If you've drawn N or more cards this turn".</summary>
public sealed record CardsDrawnThisTurn(int AtLeast) : Condition;

/// <summary>"Creatures with total power N or greater" are attacking for the controller.</summary>
public sealed record AttackingPowerAtLeast(int Amount) : Condition;

/// <summary>"If the gift was promised".</summary>
public sealed record GiftPromised : Condition;

/// <summary>The object the trigger was about matches the filter as the ability resolves ("if that creature is legendary").</summary>
public sealed record TriggeredMatches(ObjectFilter Filter) : Condition;

/// <summary>An opponent has the most life or is tied for it.</summary>
public sealed record OpponentHasMostLife : Condition;

/// <summary>"If you have the city's blessing" (ascend).</summary>
public sealed record HasCitysBlessing : Condition;

/// <summary>"As long as another player controls enchanted creature": the permanent this is attached to is controlled by someone else.</summary>
public sealed record AttachedToAnotherPlayers : Condition;

/// <summary>"If enchanted creature is untapped": the permanent the source is attached to matches the filter.</summary>
public sealed record AttachedIs(ObjectFilter Filter) : Condition;

/// <summary>"If the modified creature was sacrificed": this spell was cast paying the additional cost alternative at that index.</summary>
public sealed record AdditionalCostOptionPaid(int Index) : Condition;

/// <summary>"If you revealed a Dragon card or controlled a Dragon as you cast this spell" (<see cref="Cards.CardDefinition.MayRevealFromHand"/>).</summary>
public sealed record RevealedOrControlledAsCast : Condition;

/// <summary>"If tribute wasn't paid" (rule 702.104b): no opponent put the tribute counters on this permanent as it entered.</summary>
public sealed record TributeNotPaid : Condition;

/// <summary>Exactly N creatures are attacking ("attacks alone": 1, the only creature declared as an attacker).</summary>
public sealed record AttackingCreaturesExactly(int Count) : Condition;

/// <summary>"If you attacked with N or more creatures this turn".</summary>
public sealed record AttackedWithAtLeast(int Count) : Condition
{
    /// <summary>"Attacked with three or more Merfolk this turn": only attackers matching this (as they are now, or as they last were).</summary>
    public ObjectFilter? Filter { get; init; }
}

/// <summary>"If [this] and at least N other creatures attacked this combat": declared as attackers this combat (even if they left combat since).</summary>
public sealed record SourceAndOthersAttackedThisCombat(int Others) : Condition;

/// <summary>"As long as you have an enduring story" (storied).</summary>
public sealed record HasEnduringStory : Condition;

/// <summary>The source is its controller's Ring-bearer.</summary>
public sealed record IsRingBearer : Condition;

/// <summary>"If you control a Ring-bearer" (your Ring-bearer is on the battlefield under your control).</summary>
public sealed record HasRingBearer : Condition;

/// <summary>"If a creature died under your control this turn" (at least that many).</summary>
public sealed record YourCreaturesDied(int AtLeast) : Condition;

/// <summary>"If a creature died under an opponent's control this turn."</summary>
public sealed record OpponentsCreaturesDied(int AtLeast) : Condition;

/// <summary>"Activate only during combat."</summary>
public sealed record DuringCombat : Condition;

/// <summary>"Activate only during your turn, before attackers are declared."</summary>
public sealed record YourTurnBeforeAttackers : Condition;

/// <summary>"Before attackers are declared", on any player's turn.</summary>
public sealed record BeforeAttackers : Condition;

/// <summary>"If you faced a dilemma this turn".</summary>
public sealed record FacedDilemmaThisTurn : Condition;

/// <summary>"When [this] dies, if it was a nonland creature": as it last existed on the battlefield.</summary>
public sealed record SourceWasNonlandCreature : Condition;

/// <summary>"Whenever this becomes tapped for the first time [this turn]": the tapping that triggered is its first this turn.</summary>
public sealed record FirstTappedThisTurn : Condition;

/// <summary>"If you haven't added mana with this ability this turn."</summary>
public sealed record AddedManaWithThisThisTurn : Condition;

/// <summary>"If it's the first combat phase of the turn."</summary>
public sealed record FirstCombatPhase : Condition;

/// <summary>"Your first, second, or third turn of the game": it's your turn and you have taken at most this many turns.</summary>
public sealed record YourTurnNumberAtMost(int Turns) : Condition;

/// <summary>"A Vehicle crewed by [this] this turn": the object the trigger is about was crewed by the source this turn.</summary>
public sealed record TriggeredCrewedBySource : Condition;

/// <summary>"While saddled" / "if this creature is saddled": the source is saddled (rule 702.171b).</summary>
public sealed record SourceSaddled : Condition;

/// <summary>"If a player was dealt 6 or more combat damage this turn."</summary>
public sealed record PlayerDealtCombatDamage(int AtLeast) : Condition;

/// <summary>"If an opponent was dealt combat damage by a legendary creature this turn."</summary>
public sealed record OpponentDealtCombatDamageByLegendary : Condition;

/// <summary>"If your life total is less than or equal to half your starting life total."</summary>
public sealed record LifeAtMostHalfStarting : Condition;

/// <summary>"If you sacrificed a Food this turn": you sacrificed at least that many permanents matching the filter.</summary>
public sealed record SacrificedThisTurn(ObjectFilter Filter, int AtLeast = 1) : Condition;

/// <summary>"If a permanent you controlled left the battlefield this turn".</summary>
public sealed record YourPermanentLeftThisTurn : Condition;

/// <summary>Void: "if a nonland permanent left the battlefield this turn or a spell was warped this turn".</summary>
public sealed record VoidThisTurn : Condition;

/// <summary>"If this creature attacked this turn".</summary>
public sealed record SourceAttackedThisTurn : Condition;

/// <summary>The source has been under its controller's control continuously since the turn began (its negation: "it came under your control this turn").</summary>
public sealed record SourceControlledSinceTurnStart : Condition;

/// <summary>"If this creature attacked or blocked this turn".</summary>
public sealed record SourceAttackedOrBlockedThisTurn : Condition;

/// <summary>"If the sacrificed creature was legendary": a permanent sacrificed for this spell or ability matches (as it last existed).</summary>
public sealed record SacrificedMatches(ObjectFilter Filter) : Condition;

/// <summary>"If they attacked you that turn": the player the trigger is about attacked the controller this turn.</summary>
public sealed record TriggeredPlayerAttackedYou : Condition;
/// <summary>"If a player attacked you during their last turn".</summary>
public sealed record PlayerAttackedYouDuringTheirLastTurn : Condition;

/// <summary>"During any turn you attacked with a commander": a commander attacked under your control this turn.</summary>
public sealed record YouAttackedWithCommanderThisTurn : Condition;
/// <summary>"If you control your commander": a commander you own is on the battlefield under your control.</summary>
public sealed record YouControlYourCommander : Condition;

/// <summary>"If any of that damage was dealt by a Warrior": one of the trigger's batch (as it last existed) matches.</summary>
public sealed record BatchHas(ObjectFilter Filter) : Condition;

/// <summary>The player the event happened to is you ("deals combat damage to you").</summary>
public sealed record TriggeredPlayerIsYou : Condition;

/// <summary>The player the trigger is about is the source's chosen player ("at the beginning of the chosen player's upkeep").</summary>
public sealed record TriggeredPlayerIsChosen : Condition;

/// <summary>The player the trigger is about is the one the source Aura enchants ("deals combat damage to enchanted player").</summary>
public sealed record TriggeredPlayerIsEnchanted : Condition;

/// <summary>The player the trigger is about is one of your opponents ("deals combat damage to an opponent").</summary>
public sealed record TriggeredPlayerIsOpponent : Condition;

/// <summary>"If it doesn't have the same name as another creature you control or a creature card in your graveyard" (the triggered card).</summary>
public sealed record TriggeredNameUnique : Condition;

/// <summary>"If that opponent has more life than another of your opponents" (that opponent: the trigger's defending player).</summary>
public sealed record DefenderHasMoreLifeThanAnotherOpponent : Condition;
/// <summary>"Whenever this attacks a player who has more life than you": the attacked player (the trigger's defender) has more life than its controller.</summary>
public sealed record DefenderHasMoreLifeThanYou : Condition;

/// <summary>"If a player has one or fewer cards in hand": some player has at most that many.</summary>
public sealed record AnyPlayerHandAtMost(int Count) : Condition;

/// <summary>"If that ability's activation cost contains {X}" (the activated ability the trigger is about, by its stack object).</summary>
public sealed record TriggeredAbilityCostHasX : Condition;

/// <summary>"If an Equipment is put onto the battlefield this way": a card the effect found (took, revealed) matches the filter.</summary>
public sealed record FoundHas(ObjectFilter Filter) : Condition;

/// <summary>"If the token is an Aura": a token created by this effect matches the filter.</summary>
public sealed record CreatedHas(ObjectFilter Filter) : Condition;

/// <summary>"If an opponent has cast a [blue or black] spell this turn" (the spell's characteristics as it is now, or last were on the stack).</summary>
public sealed record OpponentCastSpellThisTurn(ObjectFilter Filter) : Condition;

/// <summary>The card the trigger is about is still in a graveyard, as the same object ("you may exile that card from your graveyard").</summary>
public sealed record TriggeredInGraveyard : Condition;

/// <summary>The object the trigger is about is now in a hand ("is returned to its owner's hand").</summary>
public sealed record TriggeredInHand : Condition;

/// <summary>The object the trigger is about is now in exile ("is exiled from the battlefield").</summary>
public sealed record TriggeredInExile : Condition;

/// <summary>"As long as [equipped creature] is blocking or blocked by a [filter]".</summary>
public sealed record EquippedInCombatWith(ObjectFilter Filter) : Condition;

/// <summary>"If you control a creature with the greatest power among creatures on the battlefield" (ties included).</summary>
public sealed record YouControlGreatestPower : Condition;

/// <summary>"If you control the creature with the greatest toughness or tied for the greatest toughness" among creatures on the battlefield.</summary>
public sealed record YouControlGreatestToughness : Condition;

/// <summary>"If a creature card with [keyword] was exiled with this creature's delve ability" (the cards exiled to cast it, as they are in exile).</summary>
public sealed record DelvedCreatureCardWith(Cards.Keyword Keyword) : Condition;

/// <summary>"if no other creature has greater power": the target creature is on the battlefield and no other creature's power exceeds its.</summary>
public sealed record TargetHasGreatestPower(int Index) : Condition;

/// <summary>"If another Desert was returned this way": a card chosen earlier in the effect matched the filter as it last existed ("other": not the source).</summary>
public sealed record ChosenMatches(ObjectFilter Filter) : Condition;

/// <summary>"If you have two or more opponents".</summary>
public sealed record OpponentsAtLeast(int Count) : Condition;

/// <summary>"As long as an opponent has N or less life".</summary>
public sealed record OpponentLifeAtMost(int Life) : Condition;

/// <summary>"A player has N or less life" (any player, you included).</summary>
public sealed record APlayerLifeAtMost(int Life) : Condition;

/// <summary>"If a player's life total is less than or equal to half their starting life total."</summary>
public sealed record APlayerLifeAtMostHalfStarting : Condition;

/// <summary>"As long as an opponent's life total is less than half their starting life total."</summary>
public sealed record OpponentBelowHalfStartingLife : Condition;

/// <summary>"If you discarded a card this way" (the resolving effect made its controller discard).</summary>
public sealed record YouDiscardedThisWay : Condition;

/// <summary>"As long as this [permanent] entered this turn."</summary>
public sealed record SourceEnteredThisTurn : Condition;

/// <summary>The spell's <see cref="Cards.CardDefinition.AsCastCondition"/> held as it was cast.</summary>
public sealed record AsCastConditionHeld : Condition;

/// <summary>"If you control a prime number of lands" (2, 3, 5, 7, …).</summary>
public sealed record PrimeLandCount : Condition;

/// <summary>Coven: "if you control three or more creatures with different powers".</summary>
public sealed record Coven : Condition;

/// <summary>"If two cards that share all their card types were milled this way."</summary>
public sealed record MilledShareAllTypes : Condition;

/// <summary>"As long as [this]'s power is even" (or odd with <paramref name="Odd"/>).</summary>
public sealed record SourcePowerParity(bool Odd) : Condition;

/// <summary>"If a permanent entered the battlefield face down under your control this turn or you turned a permanent face up this turn."</summary>
public sealed record FaceDownActivityThisTurn : Condition;
/// <summary>"If a face-down creature entered the battlefield under your control this turn."</summary>
public sealed record FaceDownEnteredThisTurn : Condition;

/// <summary>"Whenever an opponent loses life for the first time during each of their turns": the life-losing player's first loss this turn, on their turn.</summary>
public sealed record TriggeredPlayerFirstLossOnTheirTurn : Condition;

/// <summary>"Whenever you lose life for the first time each turn": the trigger's life loss is all that player lost this turn.</summary>
public sealed record TriggeredPlayerFirstLossThisTurn : Condition;

/// <summary>"If it's not their turn": the triggering player isn't the active player.</summary>
public sealed record NotTriggeredPlayersTurn : Condition;

/// <summary>"While you have the most life or are tied for most life".</summary>
public sealed record YouHaveMostLife : Condition;

/// <summary>"If you have more life than an opponent".</summary>
public sealed record YouHaveMoreLifeThanAnOpponent : Condition;

/// <summary>"If a player has N or fewer cards in hand".</summary>
public sealed record APlayerHandAtMost(int Count) : Condition;

/// <summary>"If a library has twenty or fewer cards in it": any living player's library.</summary>
public sealed record ALibraryAtMost(int Count) : Condition;

/// <summary>"If you put a Cave onto the battlefield this way": a permanent that entered through this ability matches.</summary>
public sealed record EnteredThisWayMatches(ObjectFilter Filter) : Condition;

/// <summary>"If a modified creature died under your control this turn".</summary>
public sealed record ModifiedCreatureDiedThisTurn : Condition;

/// <summary>"If defending player controls a [filter]" (the player this attacking source attacks).</summary>
public sealed record DefendingPlayerControls(ObjectFilter Filter) : Condition;

/// <summary>"If [option] gets more votes": strictly more than each other option.</summary>
public sealed record MoreVotes(int Option) : Condition;

/// <summary>"If each opponent chose silence": every choice made (there is at least one) is this option.</summary>
public sealed record AllChose(int Option) : Condition;

/// <summary>"Each opponent who chose silence": the player (the one each player's effect is about) chose this option.</summary>
public sealed record PlayerChose(int Option) : Condition;

/// <summary>"Each player who received no votes" (the player being affected).</summary>
public sealed record ReceivedNoVotes : Condition;

/// <summary>"If [another] [filter] entered the battlefield under your control this turn".</summary>
public sealed record EnteredThisTurn(ObjectFilter Filter, int AtLeast = 1) : Condition;

/// <summary>"If it isn't renowned" / "a renowned creature": the source is renowned.</summary>
public sealed record SourceRenowned : Condition;

/// <summary>"Solved": the source is a solved Case (rule 719.3).</summary>
public sealed record SourceSolved : Condition;

/// <summary>"If this creature isn't prepared" (with not): the source is prepared.</summary>
public sealed record SourcePrepared : Condition;

/// <summary>"If this permanent is transformed": the source is a double-faced permanent with its back face up (rule 701.27g).</summary>
public sealed record SourceTransformed : Condition;

/// <summary>"As long as it's front face up": the source is a double-faced permanent with its front face up.</summary>
public sealed record SourceFrontFaceUp : Condition;

/// <summary>"As long as it hasn't dealt damage yet": the source has dealt damage since it came to the battlefield (rule 400.7).</summary>
public sealed record SourceHasDealtDamage : Condition;

/// <summary>"As long as it hasn't dealt combat damage yet" (with not): the source has dealt combat damage since it came to the battlefield.</summary>
public sealed record SourceHasDealtCombatDamage : Condition;

/// <summary>"If you've scried or surveilled this turn."</summary>
public sealed record ScriedOrSurveilledThisTurn : Condition;

/// <summary>"If you've activated a loyalty ability this turn."</summary>
public sealed record ActivatedLoyaltyAbilityThisTurn : Condition;

/// <summary>"If your library has no cards in it."</summary>
public sealed record LibraryEmpty : Condition;

/// <summary>"If you created a token this turn".</summary>
public sealed record CreatedTokenThisTurn : Condition;

/// <summary>"If you played a land this turn".</summary>
public sealed record PlayedLandThisTurn : Condition;

/// <summary>"Each player who controls the most creatures" (ties included).</summary>
public sealed record YouControlMostCreatures : Condition;

/// <summary>"At the beginning of enchanted player's end step": it's the turn of the player this Aura enchants.</summary>
public sealed record EnchantedPlayersTurn : Condition;

/// <summary>This Class is level N or higher (a level section's card-wide rule, rule 716.2d).</summary>
public sealed record ClassLevelAtLeast(int Level) : Condition;

/// <summary>"Unless your opponents control eight or more lands": counted across all opponents together.</summary>
public sealed record OpponentsControlTotal(ObjectFilter Filter, int AtLeast) : Condition;

/// <summary>"Whenever a creature … attacks a player alone": the triggered creature attacks a player and no other creature attacks that player.</summary>
public sealed record TriggeredAttacksPlayerAlone : Condition;

/// <summary>"Whenever this creature attacks a player": the triggering attacker attacks a player, not a planeswalker or battle.</summary>
public sealed record TriggeredAttacksPlayer : Condition;

/// <summary>"If an opponent has been dealt noncombat damage this turn" (or, with <paramref name="LastTurn"/>, "… last turn").</summary>
public sealed record OpponentDealtNoncombatDamage(bool LastTurn) : Condition;

/// <summary>"If it's attacking the player with the most life or tied for most life": the player the trigger is about.</summary>
public sealed record TriggeredPlayerHasMostLife : Condition;

/// <summary>"If this creature hasn't been exerted this turn".</summary>
public sealed record ExertedThisTurn : Condition;

/// <summary>"If there are N or more card types among cards in your graveyard" (delirium: four).</summary>
public sealed record CardTypesInGraveyard(int AtLeast) : Condition;

/// <summary>"If an opponent has more life / controls more creatures / lands / has more cards in hand than you".</summary>
public sealed record OpponentHasMore(string What) : Condition;

/// <summary>"If that player controls more creatures than you": the player the trigger is about has more of <paramref name="What"/>.</summary>
public sealed record TriggeredPlayerHasMore(string What) : Condition;

/// <summary>"If you cast this spell during your main phase" (addendum).</summary>
public sealed record CastDuringYourMainPhase : Condition;

/// <summary>"If it had counters on it" (the object a trigger is about, as it last existed).</summary>
public sealed record TriggeredHadCounters : Condition;

/// <summary>"If [this] has counters on it" (any kind).</summary>
public sealed record SourceHasAnyCounters : Condition;

/// <summary>"If you're the monarch".</summary>
public sealed record IsMonarch : Condition;

/// <summary>"If you have max speed" (rule 702.179e: a player with speed 4 has max speed).</summary>
public sealed record HasMaxSpeed : Condition;

/// <summary>"If there are seven or more cards in exile" (all players' exile).</summary>
public sealed record CardsInExile(int Count) : Condition;

/// <summary>"If a player was dealt combat damage by a Zombie this turn".</summary>
public sealed record PlayerCombatDamagedBySubtype(string Subtype) : Condition;

/// <summary>"If it has an even number of counters on it" (zero is even) / odd: all kinds counted together.</summary>
public sealed record SourceCountersParity(bool Even) : Condition;

/// <summary>"If your speed is less than 4": the intervening "if" of the inherent speed ability (rule 702.179d); a player with no speed has no such ability.</summary>
public sealed record SpeedBelowMax : Condition;

/// <summary>"If there is no monarch".</summary>
public sealed record NoMonarch : Condition;
/// <summary>"Whenever a creature attacks one of your opponents, if that player is the monarch": the attacked player is an opponent and the monarch.</summary>
public sealed record DefenderIsOpponentMonarch : Condition;
/// <summary>"Whenever that creature attacks the monarch": the attacked player is the monarch.</summary>
public sealed record DefenderIsMonarch : Condition;

/// <summary>"If defending player is poisoned" (rule 702.164: one or more poison counters), about the attack the trigger was for.</summary>
public sealed record DefenderPoisoned : Condition;

/// <summary>"If that player had another [land] enter the battlefield under their control this turn": the controller of the permanent the trigger was about.</summary>
public sealed record TriggeredControllerHadAnotherEnter(ObjectFilter Filter) : Condition;
/// <summary>The source has been harnessed: its infinity (∞) abilities function.</summary>
public sealed record SourceHarnessed : Condition;
/// <summary>"If [this] dealt damage to another creature this turn".</summary>
public sealed record SourceDealtDamageToAnotherCreatureThisTurn : Condition;
/// <summary>"If you control a [filter] with greater mana value than that creature": compared with the first target.</summary>
public sealed record ControlGreaterManaValueThanTarget(ObjectFilter Filter) : Condition;

/// <summary>"If an opponent was dealt [N] or more damage this turn".</summary>
public sealed record OpponentDealtDamageThisTurn(int AtLeast) : Condition;

/// <summary>"If you were dealt N or more damage this turn".</summary>
public sealed record YouDealtDamageThisTurn(int AtLeast) : Condition;

/// <summary>"If you control the [filter] with the greatest mana value or tied for the greatest mana value" (among all such permanents).</summary>
public sealed record YouControlGreatestManaValue(ObjectFilter Filter) : Condition;

/// <summary>"If you control [N] or more [filter] permanents with the same name".</summary>
public sealed record YouControlSameName(ObjectFilter Filter, int AtLeast) : Condition;

/// <summary>"If the controller of the permanent this is attached to is the monarch" ("unless that player is the monarch").</summary>
public sealed record AttachedControllerIsMonarch : Condition;

/// <summary>"If an opponent controls [N] or more [filter]" (any one opponent).</summary>
public sealed record OpponentControls(ObjectFilter Filter, int AtLeast) : Condition;

/// <summary>"If a player controls no creatures": some player in the game (you too) controls no matching permanent.</summary>
public sealed record APlayerControlsNone(ObjectFilter Filter) : Condition;

/// <summary>"If an opponent controls no basic lands": some opponent controls no matching permanent.</summary>
public sealed record OpponentControlsNone(ObjectFilter Filter) : Condition;

/// <summary>"[Option] — …": the source chose that option as it entered.</summary>
public sealed record ChoseOption(string Option) : Condition;

/// <summary>"As long as a card exiled with this is a creature card".</summary>
public sealed record CreatureCardExiledWithSource : Condition;

/// <summary>"If there are cards exiled with it": a card exiled by this object (hideaway and other linked exiles, rule 607) is still in exile.</summary>
public sealed record CardsExiledWithSource : Condition;

/// <summary>"If all cards exiled with this Saga share a card type": there is one and some card type is common to all of them.</summary>
public sealed record CardsExiledWithSourceShareType : Condition;

/// <summary>"During the declare attackers step" (or another step).</summary>
public sealed record DuringStep(State.Step Step) : Condition;

/// <summary>"If it's your main phase": your turn, during a main phase.</summary>
public sealed record YourMainPhase : Condition;

/// <summary>"During your end step".</summary>
public sealed record YourEndStep : Condition;
/// <summary>"Activate only during your upkeep" (forecast).</summary>
public sealed record YourUpkeep : Condition;

/// <summary>"If {W}{W} was spent to cast it": at least <paramref name="Count"/> mana of that type paid for the source as it was cast.</summary>
public sealed record ManaSpentToCast(Mana.ManaType Type, int Count) : Condition;

/// <summary>"If this spell's madness cost was paid" (rule 702.35).</summary>
public sealed record MadnessCostWasPaid : Condition;

/// <summary>"If equipped creature didn't deal combat damage to a creature this turn": the permanent this is attached to now, whatever it was then.</summary>
public sealed record AttachedDealtNoCombatDamageToCreatureThisTurn : Condition;

/// <summary>"If each player has 10 or less life."</summary>
public sealed record EachPlayerLifeAtMost(int Life) : Condition;
