// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.Mana;
using Arcanum.Engine.State;

namespace Arcanum.Engine.Events;

/// <summary>
/// Something that happened in the game. The UI animates from events, the log prints them and
/// the network layer forwards them (filtered per player for hidden information).
/// </summary>
public abstract record GameEvent;

public sealed record GameStarted(PlayerId StartingPlayer, ulong Seed) : GameEvent;

/// <summary>The game ended with no winner and a new one begins (rule 727), restarted by an effect <see cref="By"/> controlled.</summary>
public sealed record GameRestarted(PlayerId By) : GameEvent;
public sealed record MulliganTaken(PlayerId Player, int Count) : GameEvent;
public sealed record HandKept(PlayerId Player, int HandSize) : GameEvent;
public sealed record TurnBegan(int TurnNumber, PlayerId ActivePlayer) : GameEvent;
public sealed record StepBegan(Step Step, PlayerId ActivePlayer) : GameEvent;
public sealed record PriorityGiven(PlayerId Player) : GameEvent;

/// <param name="LastController">Who controlled the card just before it moved (for "dies" triggers).</param>
public sealed record CardMoved(CardId Card, PlayerId Owner, Zone From, Zone To, PlayerId LastController) : GameEvent;
public sealed record CardDrawn(PlayerId Player, CardId Card) : GameEvent;
public sealed record LibraryShuffled(PlayerId Player) : GameEvent;
/// <summary>A land was played; FromHand when it was played from its owner's hand.</summary>
public sealed record LandPlayed(PlayerId Player, CardId Card, bool FromHand = false) : GameEvent;
public sealed record SpellCast(PlayerId Player, CardId Card) : GameEvent;
public sealed record SpellResolved(CardId Card) : GameEvent;
public sealed record PermanentTapped(CardId Card) : GameEvent
{
    /// <summary>The player whose spell or ability tapped it ("whenever you tap an untapped creature an opponent controls"), if any.</summary>
    public PlayerId? By { get; init; }
}
public sealed record PermanentUntapped(CardId Card) : GameEvent;
public sealed record ManaAdded(PlayerId Player, ManaType Type, CardId? Source) : GameEvent;

public sealed record AttackerDeclared(CardId Attacker, PlayerId Defender) : GameEvent;
/// <summary>All attackers have been declared; <paramref name="Count"/> creatures attack.</summary>
public sealed record AttacksDeclared(PlayerId Player, int Count) : GameEvent;
public sealed record BlockerDeclared(CardId Blocker, CardId Attacker) : GameEvent;
public sealed record DamageDealt(CardId Source, CardId? TargetCard, PlayerId? TargetPlayer, int Amount, bool IsCombat = false) : GameEvent;
public sealed record AbilityActivated(PlayerId Player, CardId Source, string Text) : GameEvent;
/// <summary>A permanent was tapped to activate a mana ability ("whenever a player taps an artifact for mana").</summary>
public sealed record TappedForMana(PlayerId Player, CardId Source) : GameEvent;

/// <summary>An Aura, Equipment or Fortification became attached to a permanent (also as it entered attached).</summary>
public sealed record BecameAttached(CardId Attachment, CardId Host) : GameEvent;

/// <summary>A Mount became saddled (rule 702.171b).</summary>
public sealed record BecameSaddled(CardId Mount) : GameEvent;
/// <summary>A Vehicle's crew ability resolved: the Vehicle became crewed (rule 702.122d).</summary>
public sealed record BecameCrewed(CardId Vehicle) : GameEvent;

/// <summary>A card became plotted (rule 702.170a: plotted by its owner, or by an effect).</summary>
public sealed record BecamePlotted(CardId Card) : GameEvent;
public sealed record AbilityTriggered(PlayerId Controller, CardId Source, string Text) : GameEvent;
public sealed record AbilityResolved(CardId Source, string Text) : GameEvent;
/// <summary>A spell or ability whose targets all became illegal does nothing (rule 608.2b).</summary>
public sealed record FizzledOnResolution(CardId Source) : GameEvent;
/// <summary>A triggered ability with no legal targets is removed from the stack instead of being put on it (rule 603.3d).</summary>
public sealed record TriggerRemovedNoTargets(PlayerId Controller, CardId Source, string Text) : GameEvent;
/// <summary>A spell was countered; <paramref name="By"/> controlled the spell or ability that countered it.</summary>
public sealed record SpellCountered(CardId Card, PlayerId? By = null) : GameEvent;
/// <param name="By">The player whose spell, ability or cost put them (null: not known).</param>
/// <summary>Counters were removed from a permanent.</summary>
public sealed record CountersRemoved(CardId Card, Abilities.CounterKind Kind, int Count) : GameEvent;
public sealed record CountersPlaced(CardId Card, Abilities.CounterKind Kind, int Count, PlayerId? By = null) : GameEvent
{
    /// <summary>How many counters of that kind it has right after this placement.</summary>
    public int Total { get; init; } = -1;
}
/// <summary>Cards shown to every player ("reveal it").</summary>
public sealed record CardsRevealed(PlayerId Player, IReadOnlyList<CardId> Cards) : GameEvent;
public sealed record TokenCreated(CardId Card, PlayerId Controller) : GameEvent;
/// <summary>A face-down permanent was turned face up (rule 702.37e).</summary>
public sealed record TurnedFaceUp(CardId Card, PlayerId Player) : GameEvent;
/// <summary>The tokens one effect created together, after each <see cref="TokenCreated"/>.</summary>
public sealed record TokensCreated(IReadOnlyList<CardId> Cards, PlayerId Controller) : GameEvent;
/// <param name="By">The controller of the spell or ability that destroyed it (null when a rule or a replacement did).</param>
public sealed record PermanentDestroyed(CardId Card, PlayerId? By = null) : GameEvent;
public sealed record CommanderReturned(CardId Card, PlayerId Owner) : GameEvent;
public sealed record LifeChanged(PlayerId Player, int OldLife, int NewLife) : GameEvent
{
    /// <summary>The resolving spell whose effect (or lifelink) made the player gain this life.</summary>
    public CardId? CausingSpell { get; init; }
}

/// <summary>A player's speed changed (rule 702.179): got speed 1, increased, or was reduced by an effect of <c>Source</c>.</summary>
public sealed record SpeedChanged(PlayerId Player, int OldSpeed, int NewSpeed, CardId? Source) : GameEvent;

/// <summary>A player got (<c>Amount</c> &gt; 0) or paid (&lt; 0) energy counters; <c>Total</c> is what they have now.</summary>
public sealed record EnergyChanged(PlayerId Player, int Amount, int Total, CardId? Source) : GameEvent;
public sealed record CreatureDied(CardId Card) : GameEvent;
public sealed record AbilityCountered(CardId Source) : GameEvent;
public sealed record SpellCopied(CardId Copy, CardId Original, PlayerId Controller) : GameEvent;
public sealed record PoisonGiven(PlayerId Player, int Count) : GameEvent;

/// <summary>Counters were put on a player (poison, experience), by <paramref name="By"/> (the controller of what put them).</summary>
public sealed record PlayerCountersPut(PlayerId Player, int Count, PlayerId? By) : GameEvent;
public sealed record EmblemCreated(CardId Emblem, PlayerId Owner) : GameEvent;
public sealed record ChoiceMade(CardId Card, string Choice) : GameEvent
{
    /// <summary><see cref="Choice"/> is a whole sentence ("X is paired with Y"), shown as it is rather than as "card: choice chosen".</summary>
    public bool Sentence { get; init; }
}

/// <summary>A player flipped <paramref name="Count"/> coins for the source; <paramref name="Heads"/> came up heads (rule 705).</summary>
public sealed record CoinsFlipped(CardId Source, PlayerId Player, int Count, int Heads) : GameEvent;

/// <summary>A player's turn was skipped (rule 614.10: "skips their next turn").</summary>
public sealed record TurnSkipped(PlayerId Player) : GameEvent;

/// <summary>A player skipped their untap step ("skips their next untap step").</summary>
public sealed record UntapStepSkipped(PlayerId Player) : GameEvent;
/// <summary>A player controls the active player during this turn (rule 722).</summary>
public sealed record PlayerControlled(PlayerId Controlled, PlayerId Controller) : GameEvent;
/// <summary>A creature became prepared (a copy of its prepare spell waits in exile), or was unprepared by an effect.</summary>
public sealed record PreparedChanged(CardId Card, bool Prepared) : GameEvent;
/// <summary>A Class became level <see cref="Level"/> (rule 716.2a).</summary>
public sealed record ClassLevelChanged(CardId Card, int Level) : GameEvent;
/// <summary>A player got an enduring story (storied) for the rest of the game.</summary>
public sealed record EnduringStoryGained(PlayerId Player) : GameEvent;
/// <summary>A player got the city's blessing (ascend).</summary>
public sealed record CitysBlessingGained(PlayerId Player) : GameEvent;
/// <summary>The Ring tempted a player; <paramref name="Bearer"/> is their Ring-bearer now (if any).</summary>
public sealed record RingTempted(PlayerId Player, int Level, CardId? Bearer) : GameEvent;
/// <summary>Permanents phased out or in.</summary>
public sealed record PhasedOut(CardId Card) : GameEvent;
public sealed record PhasedIn(CardId Card) : GameEvent;
/// <summary>A player reveals their hand; <paramref name="Chooser"/>, when set, looks through it to choose cards from it.</summary>
public sealed record HandRevealed(PlayerId Player, IReadOnlyList<CardId> Cards, PlayerId? Chooser = null) : GameEvent;
/// <summary><paramref name="Looker"/> looks at <paramref name="Player"/>'s hand: only they (and its owner) see those cards.</summary>
public sealed record HandLookedAt(PlayerId Looker, PlayerId Player, IReadOnlyList<CardId> Cards) : GameEvent;
/// <summary><paramref name="Looker"/> looks at the top cards of <paramref name="Player"/>'s library: only they see those cards.</summary>
public sealed record LibraryTopLookedAt(PlayerId Looker, PlayerId Player, IReadOnlyList<CardId> Cards) : GameEvent;
/// <summary><paramref name="Chooser"/> chose these cards from <paramref name="Player"/>'s hand (for that player to discard).</summary>
public sealed record ChosenFromHand(PlayerId Chooser, PlayerId Player, IReadOnlyList<CardId> Cards) : GameEvent;
public sealed record PermanentSacrificed(CardId Card) : GameEvent;
/// <summary>A player foraged (rule 701.61a: exiled three cards from their graveyard or sacrificed a Food).</summary>
public sealed record Foraged(PlayerId Player) : GameEvent;
/// <summary>A player investigated (the Nth time this turn).</summary>
public sealed record Investigated(PlayerId Player, int TimesThisTurn) : GameEvent;
/// <summary>A player solved a Case.</summary>
public sealed record CaseSolved(CardId Case, PlayerId Player) : GameEvent;
/// <summary>A player collected evidence (exiled cards with enough total mana value from their graveyard to pay that cost).</summary>
public sealed record EvidenceCollected(PlayerId Player, int Amount) : GameEvent;
/// <summary>A player blighted: put that many -1/-1 counters on a creature they control.</summary>
public sealed record Blighted(PlayerId Player, CardId Card, int Count) : GameEvent;
/// <summary>A player manifested a card: it entered the battlefield face down as a 2/2 creature.</summary>
public sealed record Manifested(PlayerId Player, CardId Card) : GameEvent;
/// <summary>A player cloaked a card (rule 701.58a): it entered the battlefield face down as a 2/2 creature with ward {2}.</summary>
public sealed record Cloaked(PlayerId Player, CardId Card) : GameEvent;
/// <summary>A creature became suspected (rule 701.60a), or stopped being suspected when <paramref name="No"/>.</summary>
public sealed record Suspected(CardId Card, PlayerId By, bool No = false) : GameEvent;
/// <summary>A player manifested dread (rule 701.62a): looked at the top two cards, manifested one and put the rest into their graveyard.</summary>
public sealed record ManifestedDread(PlayerId Player, CardId? Card, IReadOnlyList<CardId> ToGraveyard) : GameEvent;
/// <summary>A player unlocked a door of a Room (rule 709.5): <paramref name="Door"/> 0 is the left one; <paramref name="Fully"/> when both are unlocked now.</summary>
public sealed record DoorUnlocked(CardId Card, PlayerId Player, int Door, bool Fully, string DoorName) : GameEvent;
/// <summary>A door of a Room became locked.</summary>
public sealed record DoorLocked(CardId Card, PlayerId Player, int Door, string DoorName) : GameEvent;
/// <summary>A player revealed their companion from outside the game before the game began (rule 103.2b).</summary>
public sealed record CompanionRevealed(PlayerId Player, CardId Card) : GameEvent;
/// <summary>A player paid {3} and put their companion into their hand.</summary>
public sealed record CompanionPutIntoHand(PlayerId Player, CardId Card) : GameEvent;
/// <summary>A clash: the cards each player revealed (null: an empty library) and who won (null: nobody).</summary>
public sealed record Clashed(PlayerId Player, PlayerId Opponent, CardId? PlayerCard, CardId? OpponentCard, PlayerId? Winner) : GameEvent;
/// <summary>A player gave a gift they promised (rule 702.174): the giftee drew or got the gift token.</summary>
public sealed record GiftGiven(PlayerId Giver, PlayerId Giftee, CardId Source) : GameEvent;
/// <summary>A player spent mana to cast a spell: their total for the turn went from <see cref="Before"/> to <see cref="After"/> (expend).</summary>
public sealed record ManaSpentOnSpell(PlayerId Player, int Before, int After) : GameEvent;
public sealed record ControlChanged(CardId Card, PlayerId NewController) : GameEvent
{
    /// <summary>Who controlled it before.</summary>
    public PlayerId? Previous { get; init; }
}
public sealed record CardDiscarded(PlayerId Player, CardId Card) : GameEvent;
/// <summary>Scry (<paramref name="Scry"/> true) or surveil: <paramref name="Moved"/> of the <paramref name="Looked"/> cards left the top.</summary>
public sealed record LookedAtTop(PlayerId Player, int Looked, int Moved, bool Scry) : GameEvent;

/// <summary>A double-faced permanent transformed (rule 701.27); <paramref name="BackFaceUp"/>: it is transformed now.</summary>
public sealed record PermanentTransformed(CardId Card, bool BackFaceUp) : GameEvent
{
    /// <summary>It was turned over because it became day or night (daybound, nightbound).</summary>
    public bool ByDayNight { get; init; }
}

/// <summary>A player rolled dice: the results kept (as shown on the dice), those ignored, and what was added to the result.</summary>
public sealed record DiceRolled(PlayerId Player, CardId Source, int Sides, IReadOnlyList<int> Results, IReadOnlyList<int> Ignored, int Added) : GameEvent
{
    /// <summary>What the roll comes to, once the additions are made.</summary>
    public int Total => Results.Sum() + Added;
}

/// <summary>A player moved their venture marker into a room of the dungeon (rule 701.49).</summary>
public sealed record VenturedIntoDungeon(PlayerId Player, CardId Dungeon, string DungeonName, string Room, string RoomText) : GameEvent;

/// <summary>A player completed a dungeon (rule 309.7).</summary>
public sealed record DungeonCompleted(PlayerId Player, CardId Dungeon, string DungeonName) : GameEvent;

/// <summary>It became day (<paramref name="Day"/>) or night (rule 731); <paramref name="First"/>: it was neither until now.</summary>
public sealed record DayNightChanged(bool Day, bool First) : GameEvent;

/// <summary>A mutating creature spell merged with a creature (rule 702.140c): <paramref name="With"/> is the card or copy put on top of it or under it.</summary>
public sealed record CreatureMutated(CardId Creature, CardId With, bool OnTop, string Before, string WithName) : GameEvent;

/// <summary>Another card of a merged permanent that left the battlefield (the permanent itself is announced with <see cref="CardMoved"/>).</summary>
public sealed record MergedPartMoved(CardId Card, PlayerId Owner, Zone To, CardId Permanent) : GameEvent;

/// <summary>A flip card permanent was flipped (rule 701.20): <paramref name="FromName"/> is the name it had before.</summary>
public sealed record PermanentFlipped(CardId Card, string FromName) : GameEvent;

/// <summary>A player became the monarch (rule 724).</summary>
public sealed record MonarchChanged(PlayerId Player) : GameEvent;

/// <summary>A player goes infinite: they want to repeat a loop <paramref name="Times"/> times, beginning with <paramref name="Source"/> (rule 732.2a).</summary>
public sealed record LoopProposed(PlayerId Player, CardId Source, int Times) : GameEvent;

/// <summary>Another player acts after <paramref name="After"/> rounds of the loop, as they had said (rule 732.2b).</summary>
public sealed record LoopAnswered(PlayerId Player, CardId Source, int After) : GameEvent;

/// <summary>The loop's shortcut is over: <paramref name="Times"/> whole rounds were played.</summary>
public sealed record LoopEnded(PlayerId Player, CardId Source, int Times) : GameEvent;

public sealed record PlayerLost(PlayerId Player, string Reason) : GameEvent;
public sealed record GameEnded(PlayerId? Winner) : GameEvent;

/// <summary>
/// A tournament round's time ran out during the game (the end-of-match procedure): the turn in progress (turn
/// <see cref="TurnNumber"/>, "turn 0") is finished, then <see cref="AdditionalTurns"/> more turns are played; a game
/// not over by then is a draw.
/// </summary>
public sealed record TimeCalled(int TurnNumber, int AdditionalTurns) : GameEvent;

/// <summary>The game mode (see <see cref="GameModes.IGameMode"/>) tells the players something, or that it stopped working.</summary>
public sealed record ModeAnnounced(string Mode, string Text) : GameEvent;

/// <summary>A player waterbent, earthbent, firebent or airbent ("whenever you waterbend, earthbend, firebend, or airbend").</summary>
public sealed record Bent(PlayerId Player, Bending Kind) : GameEvent;
