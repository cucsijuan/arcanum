// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

public enum QuantityKind
{
    /// <summary>The life total last noted for the source.</summary>
    NotedLifeTotal,
    /// <summary>The greatest power among the creatures this effect sacrificed, as they last existed.</summary>
    GreatestSacrificedPower,
    /// <summary>The nontoken permanents the controller controlled that this effect returned to hands.</summary>
    YourNontokenPermanentsReturned,
    /// <summary>How many of the evergreen abilities (flying … vigilance) are found among the matching permanents.</summary>
    CombatKeywordsAmong,
    /// <summary>The greatest number of matching permanents one player controls.</summary>
    GreatestCountOfAPlayer,
    /// <summary>The opponents who control one or more of the permanents this effect put onto the battlefield.</summary>
    OpponentsControllingEntered,
    /// <summary>The counters of <see cref="Quantity.Counter"/> on the permanent a static ability affects.</summary>
    CountersOnAffected,
    /// <summary>The total toughness of creatures the controller controls.</summary>
    TotalToughness,
    /// <summary>The life the controller lost this turn.</summary>
    LifeLostThisTurn,
    /// <summary>Counters of every kind on the source.</summary>
    CountersOnSource,
    /// <summary>Tokens the controller created this turn.</summary>
    TokensCreatedThisTurn,
    /// <summary>Nontoken creatures that died this turn (any controller).</summary>
    NontokenCreaturesDiedThisTurn,
    /// <summary>Times the controller cast their commanders from the command zone this game.</summary>
    CommanderCasts,
    /// <summary>Times the first target player cast their commanders from the command zone this game.</summary>
    TargetCommanderCasts,
    /// <summary>Times the commander the trigger is about has been cast from the command zone this game (by its owner).</summary>
    TriggeredCommanderCasts,
    /// <summary>Creatures of the trigger's player attacking you and/or planeswalkers you control.</summary>
    TriggeredPlayerAttackersAtYou,
    /// <summary>Auras you controlled that were attached to the creature the trigger is about as it died.</summary>
    YourAurasOnTriggeredAtDeath,
    /// <summary>Different kinds of counters among creatures the controller controls.</summary>
    CounterKindsAmongYourCreatures,
    /// <summary>Cards put into the controller's graveyard from their hand or library this turn.</summary>
    CardsToGraveyardFromHandOrLibraryThisTurn,
    /// <summary>Half the affected player's life, rounded up.</summary>
    AffectedHalfLifeRoundedUp,
    /// <summary>Cards in all graveyards.</summary>
    CardsInAllGraveyards,
    /// <summary>+1/+1 counters on the object the trigger is about (as it last existed, if it left).</summary>
    TriggeredPlusOneCounters,
    /// <summary>Creatures attacking the affected player (not their planeswalkers).</summary>
    AttackersOfAffectedPlayer,
    /// <summary>The toughness of the creatures destroyed this way, as they last existed.</summary>
    DestroyedToughness,
    /// <summary>How many of the two colors chosen for the source the triggering spell is.</summary>
    TriggeredChosenColors,
    /// <summary>The number of creatures the source is blocking.</summary>
    CreaturesBlockedBySource,
    /// <summary>The controller's experience counters.</summary>
    ExperienceCounters,
    /// <summary>The controller's energy counters.</summary>
    EnergyCounters,
    /// <summary>The controller's speed (0 without speed).</summary>
    Speed,
    /// <summary>The number of targets of the spell the trigger is about.</summary>
    TriggeredSpellTargets,
    /// <summary>The greatest toughness among the controller's creatures other than the source.</summary>
    GreatestOtherToughness,
    /// <summary>The targets of the spell the trigger is about that are permanents or players.</summary>
    TriggeredSpellPermanentOrPlayerTargets,
    /// <summary>A printed number.</summary>
    Fixed,
    /// <summary>The value chosen for X when the spell was cast (or the ability activated).</summary>
    X,
    /// <summary>The number of permanents matching <see cref="Quantity.Filter"/> ("for each Goblin you control").</summary>
    PermanentCount,
    /// <summary>The number of cards in your graveyard matching <see cref="Quantity.Filter"/>.</summary>
    GraveyardCount,
    /// <summary>The source's power.</summary>
    SourcePower,
    /// <summary>The power of the source card as it is now, in whatever zone (scavenge: "this card's power" once it's exiled from the graveyard).</summary>
    SourceCardPower,
    /// <summary>The power of the target at <see cref="Quantity.Index"/>.</summary>
    TargetPower,
    /// <summary>The toughness of the target at <see cref="Quantity.Index"/>.</summary>
    TargetToughness,
    /// <summary>The mana value of the target at <see cref="Quantity.Index"/>.</summary>
    TargetManaValue,
    /// <summary>The life the controller gained this turn.</summary>
    LifeGainedThisTurn,
    /// <summary>The controller's life total.</summary>
    YourLife,
    /// <summary>The number of cards in the controller's hand.</summary>
    HandSize,
    /// <summary>The amount the trigger event was about ("that much life", "that many counters").</summary>
    TriggerAmount,
    /// <summary>How many players the trigger event was about ("for each opponent dealt damage").</summary>
    TriggeredPlayers,
    /// <summary>The power of the object the trigger event was about.</summary>
    TriggeredPower,
    /// <summary>The number of matching permanents among the attacking creatures ("for each attacking creature").</summary>
    AttackingCount,
    /// <summary>The number of <see cref="Quantity.Counter"/> counters on the source.</summary>
    SourceCounters,
    /// <summary>The number of cards in opponents' graveyards.</summary>
    OpponentsGraveyardCount,
    /// <summary>The greatest power among other creatures you control.</summary>
    GreatestOtherPower,
    /// <summary>Toughness / power of the permanent sacrificed by this spell or ability (cost or effect).</summary>
    SacrificedToughness,
    SacrificedPower,
    /// <summary>"The number of times you descended this turn."</summary>
    TimesDescendedThisTurn,
    /// <summary>"For each card you put on top of your library" by a surveil of this spell or ability.</summary>
    SurveilKeptOnTop,
    /// <summary>
    /// Power of the permanents tapped to pay this ability's costs ("the tapped creature's power", station, rule 702.184a),
    /// as each is when the ability resolves, or as it last existed on the battlefield if it left (rule 608.2h).
    /// </summary>
    TappedForCostPower,
    /// <summary>"The number of creatures tapped this way" to pay the cost.</summary>
    TappedForCostCount,
    /// <summary>Life lost by players through this effect ("life lost this way").</summary>
    LifeLostThisWay,
    /// <summary>Cards put into graveyards from libraries by this effect that match the filter.</summary>
    MilledThisWay,
    /// <summary>Permanents destroyed by this effect.</summary>
    DestroyedThisWay,
    /// <summary>How many permanents the effect dealt damage to ("a Mutagen token for each creature dealt damage this way").</summary>
    DamagedThisWay,

    /// <summary>Cards a "toGraveyard" effect of this ability put into a graveyard ("for each card put into a graveyard this way").</summary>
    PutIntoGraveyardThisWay,
    /// <summary>The coin flips won during this effect ("for each flip you win").</summary>
    CoinFlipsWon,
    /// <summary>The greatest power among the cards matching <see cref="Quantity.Filter"/> this effect put into a graveyard (0 if none).</summary>
    GreatestPowerPutIntoGraveyardThisWay,

    /// <summary>Half the starting life total, rounded up.</summary>
    HalfStartingLifeRoundedUp,
    /// <summary>The starting life total of the game.</summary>
    StartingLife,
    /// <summary>The matching cards opponents own in exile ("as long as an opponent owns a card in exile").</summary>
    OpponentsOwnedInExile,

    /// <summary>The source's mana value (as it last existed, when it has left).</summary>
    SourceManaValue,
    /// <summary>Damage dealt beyond lethal to the creature by this effect.</summary>
    ExcessDamage,

    /// <summary>"The damage dealt this way": all the damage this spell or ability dealt so far.</summary>
    DamageDealtThisWay,
    /// <summary>Cards exiled by this effect that match the filter.</summary>
    ExiledThisWay,
    /// <summary>The number of different mana values among matching permanents you control.</summary>
    DistinctManaValues,
    /// <summary>Different mana values among <see cref="Quantity.OfObjects"/> ("cards with five or more different mana values are exiled with [this]").</summary>
    DistinctManaValuesOf,
    /// <summary>The total power of <see cref="Quantity.OfObjects"/>.</summary>
    TotalPowerOf,
    /// <summary>The total mana value of <see cref="Quantity.OfObjects"/> ("the total mana value of those cards").</summary>
    TotalManaValueOf,
    /// <summary>The permanents matching the filter that the player the effect is affecting controls ("for each creature they control").</summary>
    AffectedControls,
    /// <summary>The amount a <see cref="NoteAmount"/> of this spell or ability worked out.</summary>
    NotedAmount,
    /// <summary>The greatest mana value among the permanents you control matching the filter ("the greatest mana value among artifacts you control").</summary>
    GreatestManaValue,
    /// <summary>Cards this effect found and moved ("when a creature is put onto the battlefield this way"): those taken from the top of the library.</summary>
    FoundThisWay,
    /// <summary>Colors of the spell or object the trigger was about.</summary>
    TriggeredColors,
    /// <summary>Spells matching the filter the controller cast this turn.</summary>
    SpellsCastThisTurn,
    /// <summary>Spells all players cast this turn (Thrasta: "for each other spell cast this turn", counted while it's being cast).</summary>
    AllSpellsCastThisTurn,
    /// <summary>"Each other spell cast this turn": spells cast this turn by all players, not counting the source if it was cast.</summary>
    OtherSpellsCastThisTurn,
    /// <summary>The number of cards in the controller's library.</summary>
    LibrarySize,
    /// <summary>Cards matching the filter exiled with delve to cast the source (still in exile).</summary>
    DelvedCards,
    /// <summary>"The number of Goblins it devoured": the creatures sacrificed to the source's devour, as they last existed on the battlefield.</summary>
    DevouredCreatures,
    /// <summary>Coin flips this effect's controller lost ("for each flip you lose").</summary>
    CoinFlipsLost,
    /// <summary>The number chosen by this effect ("choose a number between 1 and 5").</summary>
    ChosenNumber,
    /// <summary>Permanents this effect phased out ("for each creature that phased out this way").</summary>
    PhasedOutThisWay,

    /// <summary>The greatest mana value among the spells matching the filter you've cast this turn (as they were on the stack).</summary>
    GreatestManaValueSpellsCast,

    /// <summary>Spells matching the filter you cast this turn before the spell that triggered the ability ("each other … you've cast before it this turn").</summary>
    SpellsCastBeforeTriggered,
    /// <summary>Cards discarded by this effect that match the filter.</summary>
    DiscardedThisWay,
    /// <summary>Graveyards with at least <see cref="Quantity.Value"/> cards in them.</summary>
    GraveyardsWithAtLeast,
    /// <summary>Mana spent to cast the spell the trigger was about.</summary>
    ManaSpent,
    /// <summary>Permanents returned to their owners' hands by this effect.</summary>
    ReturnedThisWay,
    /// <summary>The power of the creature the source is attached to.</summary>
    AttachedPower,
    /// <summary>The source's toughness.</summary>
    SourceToughness,
    /// <summary>The greatest power / toughness among creatures you control.</summary>
    GreatestPower,
    GreatestToughness,
    /// <summary>The greatest number of permanents matching the filter one opponent controls.</summary>
    GreatestAmongOpponents,
    /// <summary>The number of creatures in the controller's party (rule 700.8).</summary>
    PartySize,
    /// <summary>"For each creature that convoked it", whatever became of those creatures.</summary>
    ConvokedCount,
    /// <summary>"The total number of cards in all players' hands".</summary>
    AllHandSizes,
    /// <summary>One quantity if a condition holds as it's worked out, another otherwise (<see cref="Quantity.Parts"/>, <see cref="Quantity.When"/>).</summary>
    Either,
    /// <summary>"For each mana spent to cast it": the mana spent on the source itself.</summary>
    ManaSpentToCastSource,
    /// <summary>The highest life total among all players.</summary>
    HighestLifeTotal,
    /// <summary>"The highest life total among your opponents."</summary>
    HighestOpponentLifeTotal,
    /// <summary>The +1/+1 counters the controller put this turn on creatures that were then under their control.</summary>
    PlusOneCountersPutOnYourCreaturesThisTurn,
    /// <summary>Counters of <see cref="Quantity.Counter"/> kind among permanents matching the filter.</summary>
    CountersAmong,
    /// <summary>Total mana value of the other spells the controller cast this turn.</summary>
    ManaValueOfOtherSpellsThisTurn,
    /// <summary>Total mana value of the cards milled by this effect.</summary>
    MilledManaValue,
    /// <summary>Permanents tapped by this effect.</summary>
    TappedThisWay,
    /// <summary>Parley: "for each nonland card revealed this way".</summary>
    NonlandRevealedThisWay,
    /// <summary>Parley: "the greatest mana value among cards revealed this way".</summary>
    GreatestManaValueRevealedThisWay,
    /// <summary>"The number of nonartifact creatures destroyed this way" (as they last existed on the battlefield).</summary>
    NonartifactCreaturesDestroyedThisWay,
    /// <summary>"The number of cards in defending player's hand".</summary>
    DefendingPlayerHandSize,
    /// <summary>Times the Ring has tempted the controller.</summary>
    RingLevel,
    /// <summary>Auras and Equipment this effect attached.</summary>
    AttachedThisWay,
    /// <summary>The power of the controller's Ring-bearer.</summary>
    RingBearerPower,
    /// <summary>The sum of <see cref="Quantity.Parts"/> ("the number of creatures you control plus the number of Foods you control").</summary>
    Sum,
    /// <summary>The greatest of <see cref="Quantity.Parts"/> ("2 or the greatest power among Dinosaurs you control, whichever is greater").</summary>
    MaxOf,
    /// <summary>The total power of the objects in the triggering batch ("the total power of those creatures", as they last existed).</summary>
    BatchTotalPower,
    /// <summary>Noncombat damage red sources you controlled dealt this turn.</summary>
    RedNoncombatDamageThisTurn,
    /// <summary>Creatures that left the battlefield under your control this turn.</summary>
    CreaturesLeftYourControlThisTurn,
    /// <summary>As a spell: how much of the mana spent to cast it was from Caves.</summary>
    CaveManaSpentOnSource,
    /// <summary>The number of opponents the controller has.</summary>
    OpponentCount,
    /// <summary>How many different opponents you attacked this turn (attacking their planeswalkers or battles doesn't count).</summary>
    OpponentsAttackedThisTurn,
    /// <summary>The total mana value of the cards exiled to pay the cost of the resolving ability or spell.</summary>
    ExiledForCostManaValue,
    /// <summary>The total power of the cards exiled to pay this spell's cost ("damage equal to the exiled card's power").</summary>
    ExiledForCostPower,
    /// <summary>The counters of kind <see cref="Quantity.Counter"/> on the target at <see cref="Quantity.Index"/> ("the number of +1/+1 counters on that creature").</summary>
    TargetCounters,
    /// <summary>The number of counters of all kinds on the target at <see cref="Quantity.Index"/> (as it last existed on the battlefield).</summary>
    TargetAllCounters,
    /// <summary>Total power of your attacking creatures matching the filter ("their total power").</summary>
    AttackingPower,
    /// <summary>Cards in all players' hands.</summary>
    CardsInAllHands,
    /// <summary>Damage dealt to the target player at <see cref="Quantity.Index"/> this turn.</summary>
    DamageTakenThisTurn,
    /// <summary>The greatest power among creatures the target player at <see cref="Quantity.Index"/> controls.</summary>
    TargetPlayersGreatestPower,
    /// <summary>The greatest mana value of a commander the controller owns on the battlefield or in the command zone.</summary>
    GreatestCommanderManaValue,
    /// <summary>The number of times this creature has mutated (as it last was on the battlefield).</summary>
    TimesMutated,
    /// <summary>The cards you cycled this turn.</summary>
    CardsCycledThisTurn,
    /// <summary>For each player it's worked out for: how many permanents they controlled were destroyed this way.</summary>
    AffectedDestroyedThisWay,
    /// <summary>Other attacking creatures that share a creature type with the creature a trigger is about.</summary>
    OtherAttackersSharingTypeWithTriggered,
    /// <summary>Times the source's multikicker / squad cost was paid.</summary>
    TimesKicked,
    /// <summary>Times the spell a trigger is about was kicked ("the number of times that spell was kicked"): its multikicker
    /// payments, or one for each kicker cost paid.</summary>
    TriggeredTimesKicked,
    /// <summary>"For each unspent green mana you have": the green mana in the controller's mana pool.</summary>
    UnspentGreenMana,
    SquadPaid,
    /// <summary>1 if the source's offspring cost was paid (as it last existed on the battlefield once it left), else 0.</summary>
    OffspringPaid,
    /// <summary>The number of cards in the hand of the player the trigger is about ("if that player has one or fewer cards in hand").</summary>
    TriggeredPlayerHandSize,
    /// <summary>Cards the controller owns in exile that match the filter.</summary>
    OwnedInExile,
    /// <summary>Creatures that died under the controller's control this turn.</summary>
    YourCreaturesDiedThisTurn,
    /// <summary>"The amount of damage dealt to it this turn": all damage dealt to the source this turn (as it last existed on the battlefield).</summary>
    DamageDealtToSelfThisTurn,
    /// <summary>"For each creature that attacked this turn".</summary>
    CreaturesAttackedThisTurn,
    /// <summary>Creatures exiled from the battlefield this turn under the controller's opponents' control.</summary>
    OpponentsCreaturesExiledThisTurn,
    /// <summary>Card types among the cards exiled with the source (as it is now).</summary>
    CardTypesExiledWithSource,
    /// <summary>Cards exiled with the source (as it is now): "if three or more cards have been exiled with this artifact".</summary>
    CardsExiledWithSource,
    /// <summary>The total power of the cards exiled with the source ("the total power of the exiled cards used to craft it").</summary>
    PowerExiledWithSource,
    /// <summary>The total toughness of the cards exiled with the source.</summary>
    ToughnessExiledWithSource,
    /// <summary>The total mana value of the cards exiled with the source ("the mana value of the exiled card used to craft it").</summary>
    ManaValueExiledWithSource,
    /// <summary>The colors among the cards exiled with the source (0 to 5).</summary>
    ColorsExiledWithSource,
    /// <summary>"The number of differently named tokens you control".</summary>
    DifferentlyNamedTokens,
    /// <summary>Opponents who lost life this turn ("for each opponent who lost life this turn").</summary>
    OpponentsWhoLostLifeThisTurn,
    /// <summary>Opponents with <see cref="Quantity.Value"/> or fewer cards in hand ("for each opponent who has one or fewer cards in hand").</summary>
    OpponentsWithHandAtMost,
    /// <summary>Votes for the option numbered <see cref="Quantity.Value"/>.</summary>
    VotesFor,
    /// <summary>Votes the player being affected received.</summary>
    VotesReceived,
    /// <summary>Opponents who voted for a choice the controller didn't vote for (from the votes a trigger is about).</summary>
    OpponentsVotedOtherwise,
    /// <summary>Cards in the hand of the player an effect is being applied to ("the number of cards in their hand").</summary>
    AffectedHandSize,
    /// <summary>Permanents sacrificed this turn by all players.</summary>
    PermanentsSacrificedThisTurn,
    /// <summary>Permanents sacrificed by this effect ("for each creature sacrificed this way").</summary>
    SacrificedThisWay,
    /// <summary>The power of the Army amassed by this effect.</summary>
    AmassedPower,
    /// <summary>Other creatures on the battlefield that share a creature type with the object a static ability is affecting ("for each other creature … that shares at least one creature type with it").</summary>
    OtherCreaturesSharingTypeWithAffected,
    /// <summary>"For each Equipment attached to it": Equipment attached to the affected creature (worked out for each one a static affects).</summary>
    EquipmentAttachedToAffected,
    /// <summary>The greatest number of creatures you control that have a creature type in common.</summary>
    YourCreaturesSharingACreatureType,
    /// <summary>Half the cards in the library of the player being affected (or else the controller's), rounded down.</summary>
    HalfLibrary,
    /// <summary>Half the library of the player being affected, rounded up ("mills half their library, rounded up").</summary>
    HalfLibraryUp,
    /// <summary>Half of <see cref="Quantity.Parts"/>[0], rounded up (rule 107.1a: "round up each time").</summary>
    HalfRoundedUp,
    /// <summary>The mana value of the object a static ability is being applied to ("equal to its mana value").</summary>
    AffectedManaValue,
    /// <summary>The number of colors of the object a static ability is being applied to ("gets +1/+0 for each of its colors").</summary>
    AffectedColors,
    /// <summary>"For each time it has attacked this turn": of the object a static ability affects.</summary>
    AffectedAttacksThisTurn,
    /// <summary>"Gets +1/+1 for each of its creature types, to a maximum of [Value]": the affected creature's creature types (all of them for a changeling).</summary>
    AffectedCreatureTypes,
    /// <summary>The number of cards the affected player ("that player") has drawn this turn.</summary>
    AffectedCardsDrawnThisTurn,
    /// <summary>The life the player being affected (or else the controller) lost this turn.</summary>
    AffectedLifeLostThisTurn,
    /// <summary>The most poison counters an opponent has ("as long as an opponent has three or more poison counters").</summary>
    GreatestOpponentPoison,
    /// <summary>The poison counters the players of <see cref="Quantity.OfPlayers"/> have, together ("for each poison counter your opponents have").</summary>
    PoisonCountersOf,
    /// <summary>Creatures put into your graveyard from the battlefield this turn.</summary>
    CreaturesPutIntoYourGraveyardFromBattlefieldThisTurn,
    /// <summary>The power / toughness of the card a reveal found, as it was when revealed ("equal to its power").</summary>
    FoundPower,
    FoundToughness,
    /// <summary>The toughness of the object the trigger event was about ("life equal to that creature's toughness").</summary>
    TriggeredToughness,
    /// <summary>Half of <see cref="Quantity.Parts"/>' single quantity, rounded down ("half the number of Zombies you control, rounded down").</summary>
    HalfRoundedDown,
    /// <summary><see cref="Quantity.Parts"/>' single quantity divided by <see cref="Quantity.Index"/>, rounded down ("for each five counters removed this way").</summary>
    DividedRoundedDown,
    /// <summary>Devotion to the color in <see cref="Quantity.Filter"/>: the mana symbols of that color among the mana costs of permanents you control (rule 700.5).</summary>
    Devotion,
    /// <summary>Players who drew a card in an earlier draw effect of this spell or ability (opponents only with an opponent <see cref="Quantity.Filter"/>).</summary>
    PlayersWhoDrewThisWay,
    /// <summary>Opponents with more of <see cref="Quantity.Measure"/> (life, creatures, lands, cards in hand) than the controller.</summary>
    OpponentsWithMore,
    /// <summary>The greatest mana value among the commanders the controller owns, wherever they are ("among your commanders").</summary>
    GreatestCommanderManaValueAnywhere,
    /// <summary>"The greatest mana value among commanders you control" (on the battlefield).</summary>
    GreatestCommanderManaValueYouControl,
    /// <summary>"If you put two or more counters on creatures this way": the counters the counter effects of this spell or ability put on.</summary>
    CountersPutThisWay,
    /// <summary>Cards an effect of this spell or ability put into a library.</summary>
    PutIntoLibraryThisWay,
    /// <summary>The creatures attacking this combat that the player the trigger is about controls ("attacks with two or more creatures").</summary>
    TriggeredPlayerAttackers,
    /// <summary>Opponents the controller attacked with a creature this combat (melee, rule 702.121a).</summary>
    OpponentsAttackedThisCombat,
    /// <summary><see cref="Quantity.Parts"/>[0] minus [1] ("the difference"; an effect does nothing with a result below one).</summary>
    Difference,
    /// <summary>"The difference between" two numbers: never negative.</summary>
    AbsoluteDifference,
    /// <summary><see cref="Quantity.Parts"/>[0] divided by <see cref="Quantity.Value"/>, rounded down ("for every seven cards").</summary>
    Per,
    /// <summary>Card types among cards in all graveyards (artifact, battle, creature, enchantment, instant, kindred, land, planeswalker, sorcery).</summary>
    CardTypesInAllGraveyards,
    /// <summary>Loyalty counters on the first target ("deals damage equal to its loyalty").</summary>
    TargetLoyalty,
    /// <summary>Different powers among creatures the controller controls.</summary>
    DistinctPowersAmongYourCreatures,
    /// <summary>The greatest mana value among cards matching <see cref="Quantity.Filter"/> in the controller's graveyard.</summary>
    GreatestManaValueInYourGraveyard,
    /// <summary>Cards put into the first target player's graveyard from their library this turn.</summary>
    TargetPlayerMilledThisTurn,
    /// <summary>The number of players who discarded a card this turn.</summary>
    PlayersWhoDiscardedThisTurn,
    /// <summary>"For each time you faced a dilemma this turn".</summary>
    DilemmasThisTurn,
    /// <summary>"The number of creature types among non-Borg creatures you control" (Federation; a changeling is a Borg).</summary>
    CreatureTypesAmongNonBorg,
    /// <summary>Cards drawn by an earlier effect of this spell or ability ("the number of cards drawn this way").</summary>
    DrawnThisWay,
    /// <summary>Basic land types among lands the controller controls (domain).</summary>
    Domain,
    /// <summary>Cards the controller discarded this turn.</summary>
    DiscardedThisTurn,
    /// <summary>Planeswalker types among planeswalkers the controller controls.</summary>
    PlaneswalkerTypesAmongYours,
    /// <summary>Colors among permanents the controller controls that match <see cref="Quantity.Filter"/> ("each color among other artifacts you control").</summary>
    ColorsAmongYourMatching,
    /// <summary>The unspent mana in the controller's mana pool.</summary>
    UnspentMana,
    /// <summary>Opponents who discarded fewer than <see cref="Quantity.Value"/> cards matching the filter this way.</summary>
    OpponentsWhoDiscardedFewer,
    /// <summary>Colors among permanents the controller controls (W, U, B, R, G: 0 to 5).</summary>
    ColorsAmongYourPermanents,
    /// <summary>Card types among permanents you control and cards in your graveyard.</summary>
    CardTypesAmongPermanentsAndGraveyard,
    /// <summary>"For each permanent you own that your opponents control".</summary>
    YourPermanentsOpponentsControl,
    /// <summary>Different kinds of counters on the source ("for each kind of counter on it").</summary>
    CounterKindsOnSource,
    /// <summary>The total mana value of the cards this spell or ability exiled ("that card's mana value").</summary>
    ExiledManaValue,
    /// <summary>Players who lost life this turn.</summary>
    PlayersWhoLostLifeThisTurn,
    /// <summary>"The greatest power among creatures you controlled as you cast this spell".</summary>
    GreatestPowerAsCast,
    /// <summary>The number of counters of every kind on the object the trigger is about, as it last existed on the battlefield ("that number").</summary>
    TriggeredCounterCount,
    /// <summary>The total mana value of the permanents sacrificed by this spell or ability (as they last existed).</summary>
    SacrificedManaValue,
    /// <summary>The damage dealt to the controller's opponents this turn (bloodthirst X).</summary>
    DamageToOpponentsThisTurn,
    /// <summary>"If it has dealt 10 or more damage to that player this turn": the damage the source dealt to the triggering player this turn.</summary>
    SourceDamageToTriggeredPlayerThisTurn,
    /// <summary>Permanents matching the filter that entered the battlefield under your control this turn (and are still those objects there).</summary>
    EnteredThisTurnCount,
    /// <summary>Permanents matching the filter that entered under the controller's control this turn, also those no longer there (as they last existed).</summary>
    EnteredThisTurnEver,
    /// <summary>Opponents who control a permanent matching the filter ("opponents who control a creature with power 4 or greater").</summary>
    OpponentsControlling,
    /// <summary>Opponents dealt combat damage this turn by the source (as this object) or by a Dragon.</summary>
    OpponentsCombatDamagedBySourceOrDragon,
    /// <summary>How far the discovered card's mana value is below the N it was discovered for (none without a discovered card).</summary>
    DiscoverShortfall,
    /// <summary>The power / toughness of the last creature card exiled with the source ("imprint").</summary>
    LastExiledCreaturePower,
    LastExiledCreatureToughness,
    /// <summary>The total mana value of the permanents matching the filter ("the total mana value of other permanents you control").</summary>
    ManaValueSum,
    /// <summary>"The number of colors among permanents you control and spells you've cast this turn".</summary>
    ColorsAmongYourPermanentsAndSpellsThisTurn,
    /// <summary>The number of creatures blocking the triggering attacker ("for each creature blocking it").</summary>
    BlockersOfTriggered,
    /// <summary>"That Equipment's mana value": the Equipment unattached to pay the cost.</summary>
    UnattachedForCostManaValue,
    /// <summary>Permanents whose control this effect gave (or took) that are still on the battlefield ("if they do").</summary>
    ControlGainedThisWay,
    /// <summary>The mana value of the last card a reveal or look found ("you lose life equal to its mana value").</summary>
    FoundManaValue,
    /// <summary>Card types among the cards this effect discarded ("a card for each card type among cards discarded this way").</summary>
    CardTypesAmongDiscarded,
    /// <summary>Card types among the spells the controller cast this turn, as each was cast.</summary>
    CardTypesAmongSpellsCastThisTurn,
    /// <summary>Creatures that died this turn ("for each creature that died this turn").</summary>
    CreaturesDiedThisTurn,
    /// <summary>The result of this effect's die roll.</summary>
    Rolled,
    /// <summary>Opponents that were dealt combat damage this turn.</summary>
    OpponentsDealtCombatDamage,
    /// <summary>Counters this effect removed ("for each lore counter removed this way").</summary>
    CountersRemovedThisWay,
    /// <summary>"For each spell and ability countered this way".</summary>
    SpellsAndAbilitiesCounteredThisWay,
    /// <summary>Cards this effect found (put into a hand, revealed …) that match the filter ("if you put a Town card into your hand this way").</summary>
    FoundMatching,
    /// <summary>The total mana value of the cards this effect discarded ("loses life equal to the discarded card's mana value").</summary>
    DiscardedManaValue,
    /// <summary>The power of the cards discarded this way.</summary>
    DiscardedPower,
    /// <summary>"The greatest power among [filter]" (0 when nothing matches).</summary>
    GreatestPowerAmong,
    /// <summary>Converge: the number of colors of mana spent to cast the source.</summary>
    ColorsSpentToCast,
    /// <summary>"If that player has more cards in hand than you, … equal to the difference" (the chosen player; 0 otherwise).</summary>
    ChosenPlayerExtraCardsInHand,
    /// <summary>"The number of cards in the chosen player's hand": the player chosen as the source entered (none once they've left the game).</summary>
    ChosenPlayerHandSize,
    /// <summary>"The difference between its power and toughness" (the creature the trigger is about).</summary>
    TriggeredPowerToughnessDifference,
    /// <summary>"The difference between the chosen creatures' powers" (two chosen this way).</summary>
    ChosenPowerDifference,
    /// <summary>"The number of unlocked doors among Rooms you control" (rule 709.5).</summary>
    YourUnlockedDoors,
    /// <summary>The number of different names among unlocked doors of Rooms you control.</summary>
    YourUnlockedDoorNames,
    /// <summary>"The number of card types among cards in your graveyard."</summary>
    CardTypesInYourGraveyard,
    /// <summary>"The number of permanent types among cards in your graveyard".</summary>
    PermanentTypesInYourGraveyard,
    /// <summary>{ "destroyed": filter }: cards destroyed this way matching the filter as they last existed on the battlefield.</summary>
    DestroyedMatching,
    /// <summary>"For each opponent who controlled a creature returned this way".</summary>
    OpponentsWhosePermanentsReturned,
    /// <summary>"Each card type among permanents you've sacrificed this turn" (as they last existed on the battlefield).</summary>
    CardTypesYouSacrificedThisTurn,
    /// <summary>"The number of counters on this" (every kind).</summary>
    SourceCountersAll,
    /// <summary>"The power of the creature you chose or the card you revealed" (a behold cost): as it is, or as it last was if it moved.</summary>
    BeheldPower,
    /// <summary>"The greatest power among [filter] cards in your graveyard" (0 without one).</summary>
    GreatestPowerInYourGraveyard,
    /// <summary>"The greatest power among creature cards in all graveyards" (the filter), counting the power a characteristic-defining ability gives.</summary>
    GreatestPowerInAllGraveyards,
    /// <summary>The X of the source spell on the stack ("when you cast this spell, … X …").</summary>
    SourceSpellX,
    /// <summary>"The total amount of life your opponents lost this turn" / "for each 1 life your opponents have lost this turn".</summary>
    OpponentsLifeLostThisTurn,
    /// <summary>The most life any one opponent lost this turn ("if an opponent lost 2 or more life this turn").</summary>
    GreatestOpponentLifeLostThisTurn,
    /// <summary>"The total mana value of permanents destroyed this way" (as they last existed).</summary>
    DestroyedManaValue,
    /// <summary>"The number of card types among those cards" (the trigger's batch).</summary>
    CardTypesAmongBatch,
    /// <summary>"If one or more of the chosen permanents are still on the battlefield, … up to that many": the targets still on the battlefield.</summary>
    TargetsOnBattlefield,
    /// <summary>"The number of cards you've drawn this turn."</summary>
    CardsYouDrewThisTurn,
    /// <summary>The X of the spell a cast trigger is about, as it is on the stack now or as it last existed there.</summary>
    TriggeredSpellX,
    /// <summary>"The amount of mana spent to cast this spell" (0 for a copy, which wasn't cast).</summary>
    ManaSpentOnSource,
    /// <summary>"The amount of mana spent to cast that spell": the target spell at <see cref="Quantity.Index"/>.</summary>
    ManaSpentOnTarget,
    /// <summary>"2ˣ": two to the power of the quantity in <see cref="Quantity.Parts"/>.</summary>
    TwoToThe,
    /// <summary>"Half their life", "half the cards in their hand", "half the permanents they control", rounded down: of the affected player.</summary>
    AffectedHalfLifeRoundedDown,
    AffectedHalfHandRoundedDown,
    AffectedHalfPermanentsRoundedDown,
    /// <summary>"The number of colors of mana spent to cast it": the spell a cast trigger is about.</summary>
    TriggeredSpellColorsSpent,
    /// <summary>"The number of cards in target opponent's hand": the target player at <see cref="Quantity.Index"/>.</summary>
    TargetHandSize,
    /// <summary>"The number of differently named lands you control": distinct names among your permanents matching <see cref="Quantity.Filter"/>.</summary>
    DifferentlyNamedYouControl,
    /// <summary>"Each permanent that was put into a graveyard from the battlefield this turn" (tokens too).</summary>
    PermanentsPutIntoGraveyardThisTurn,
    /// <summary>"For each nontoken creature you controlled that was destroyed this way" (as each last existed on the battlefield).</summary>
    YourNontokenCreaturesDestroyedThisWay,
    /// <summary>"The number of permanents you've sacrificed this turn".</summary>
    YouSacrificedThisTurn,
    /// <summary>"The total mana value of cards you own in exile".</summary>
    ManaValueOwnedInExile,
    /// <summary>"The number of cards put into their graveyard from anywhere this turn" (the affected player's, else yours).</summary>
    CardsPutIntoGraveyardThisTurn,
    /// <summary>"The number of creature cards put into your graveyard from anywhere this turn" (the affected player's, else yours).</summary>
    CreatureCardsPutIntoGraveyardThisTurn,
    /// <summary>"The number of artifacts that were put into graveyards from the battlefield this turn" (tokens too).</summary>
    ArtifactsPutIntoGraveyardThisTurn,
    /// <summary>"Half the cards in their hand, rounded up" (the affected player's, else yours).</summary>
    AffectedHalfHandRoundedUp,
    /// <summary>"Half the creatures they control, rounded up" (the affected player's, else yours).</summary>
    AffectedHalfCreaturesRoundedUp,
    /// <summary>"The number of noncreature spells they've cast this turn" (the player the trigger is about).</summary>
    TriggeredPlayerNoncreatureSpellsThisTurn,
    /// <summary>"Equal to its mana value": the mana value of the object the trigger is about, as it last existed.</summary>
    TriggeredManaValue,
    /// <summary>"That many": the blue mana symbols in the triggering spell's mana cost (hybrid and Phyrexian ones with blue count).</summary>
    TriggeredBlueSymbols,
    /// <summary>"For each creature that crewed it this turn": the different creatures that crewed the source this turn.</summary>
    CrewersOfSourceThisTurn,
    /// <summary>"For each of those opponents who didn't discard a card with mana value 4 or greater": the target players none of whose cards discarded this way matches the filter.</summary>
    TargetPlayersNotDiscarding,
    /// <summary>"The number of times you chose a mode for that spell": the triggering spell.</summary>
    TriggeredSpellModeChoices,
    /// <summary>"A third of their life, rounded up": the affected player's (else your) life divided by three, rounded up.</summary>
    AffectedThirdLifeRoundedUp,
    /// <summary>"Create that many …": the cards an earlier part of this effect put onto the battlefield.</summary>
    EnteredThisWay,
    /// <summary>"The greatest number of cards a player discarded this way".</summary>
    GreatestDiscardedByAPlayerThisWay,
    /// <summary>"The greatest mana value among cards discarded this way".</summary>
    GreatestManaValueDiscardedThisWay,
    /// <summary>The X of "collect evidence X" paid by this effect.</summary>
    EvidenceX,
    /// <summary>"Creature cards were put into graveyards from anywhere this turn" (all players).</summary>
    CreatureCardsPutIntoGraveyardsThisTurn,
    /// <summary>"Sources you controlled dealt damage this turn": how many different ones.</summary>
    YourSourcesThatDealtDamageThisTurn,
    /// <summary>"The number of different color pairs among permanents you control that are exactly two colors".</summary>
    ColorPairsAmongYourPermanents,
    /// <summary>"The total power of creatures goaded this way": the legal target creatures still on the battlefield.</summary>
    TargetsTotalPower,

    /// <summary>"The total mana value of those targets".</summary>
    TargetsTotalManaValue,

    /// <summary>The power of the creatures tapped this way ("the tapped creature's power").</summary>
    TappedPower,

    /// <summary>"The toughness of the creature you sacrificed this way", when every player sacrificed one.</summary>
    YourSacrificedToughness,
    /// <summary>"For each opponent whose life total is less than half their starting life total".</summary>
    OpponentsBelowHalfStartingLife,
    /// <summary>"For each opponent who drew two or more cards this turn".</summary>
    OpponentsWhoDrewTwoThisTurn,
    /// <summary>"For each opponent who had two or more lands enter the battlefield under their control this turn".</summary>
    OpponentsWithTwoLandsEnteredThisTurn,
    /// <summary>"The number of your opponents with N or more cards in hand" (N in <see cref="Quantity.Index"/>).</summary>
    OpponentsWithHandAtLeast,
    /// <summary>"The number of card types among cards in your opponents' graveyards".</summary>
    CardTypesInOpponentsGraveyards,
    /// <summary>"For each mana from a Desert spent to cast this spell".</summary>
    DesertManaSpentOnSource,

    /// <summary>"Each opponent who controls fewer creatures than you" (<see cref="Quantity.Measure"/>).</summary>
    OpponentsWithFewer,

    /// <summary>"The amount of {S} spent to cast this spell."</summary>
    SnowManaSpent,
    /// <summary>How much of the mana spent on it was from Treasures: on the activation for an activated ability, else to cast the source.</summary>
    TreasureManaSpentOnSource,

    /// <summary>"Each foretold card you own in exile."</summary>
    ForetoldInExile,
    /// <summary>"For each different mana value among instant and sorcery cards in your graveyard".</summary>
    DistinctManaValuesInYourGraveyard,
    /// <summary>"The number of card types among other nonland permanents you control" (<see cref="Quantity.Filter"/>).</summary>
    CardTypesAmongPermanents,
    /// <summary>"Creatures with different powers": the number of different powers among matching permanents you control.</summary>
    DistinctPowers,
    /// <summary>"The number of times you've cycled a card with this card's name this game".</summary>
    TimesYouCycledThisName,
    /// <summary>"For each creature type among creatures you control", at most Value (when above 0): a creature with every creature type has them all.</summary>
    CreatureTypesAmongYours,
    /// <summary>"For each of its colors": the number of colors of the chosen object, as it last existed if it left.</summary>
    TargetColors,
    /// <summary>How many of the trigger's batch of objects are still the same objects ("if any of those cards remain exiled").</summary>
    BatchCount,
    /// <summary>Energy the controller paid or lost this turn.</summary>
    EnergyPaidOrLostThisTurn,
    /// <summary>How many objects this effect created (tokens, manifested cards: "for each card manifested this way").</summary>
    CreatedThisWay,
    /// <summary>The greatest mana value among cards in exile (all players').</summary>
    GreatestManaValueInExile,
    /// <summary>The excess damage (rule 120.4a) the triggering creature was dealt this turn ("if that creature was dealt excess damage this turn, … that excess damage").</summary>
    TriggeredExcessDamageThisTurn,
    /// <summary>How many players have lost the game ("for each player who has lost the game").</summary>
    PlayersWhoLostTheGame,
    /// <summary>"The greatest mana value among the milled cards".</summary>
    GreatestManaValueMilledThisWay,
    /// <summary>"For each card revealed this way" (<see cref="MillUntil"/>).</summary>
    RevealedUntilThisWay,
    /// <summary>In a token's own abilities: the number of counters on the permanent that created it ("the number of slime counters on [that permanent]").</summary>
    CountersOnCreator,
    /// <summary>Nontoken creatures that died under the controller's control this turn.</summary>
    YourNontokenCreaturesDiedThisTurn,
    /// <summary>The total power of the objects chosen by this effect ("the total power of those creatures").</summary>
    ChosenTotalPower,
    /// <summary>The total toughness of the objects chosen by this effect.</summary>
    ChosenTotalToughness,
    /// <summary>How many times the resolving ability has resolved this turn, this time included ("the number of times this ability has resolved this turn").</summary>
    TimesThisResolvedThisTurn,
    /// <summary>The other creatures the affected creature's controller controls with the same name as it.</summary>
    OtherCreaturesYouControlNamedLikeAffected,
    /// <summary>The source spell's <c>AsCastQuantity</c>, as it stood when it was cast.</summary>
    AsCastQuantity,
    /// <summary>"The revealed card's mana value" (the card revealed from hand as a cost).</summary>
    RevealedForCostManaValue,
    /// <summary>"The revealed card's power" (the card revealed from hand as a cost).</summary>
    RevealedForCostPower,
    /// <summary>"The other result": of two dice, the one not chosen.</summary>
    OtherRolled,
    /// <summary>"For each differently named dungeon you've completed".</summary>
    DungeonsCompleted,
    /// <summary>"The lowest life total among all players."</summary>
    LowestLifeTotal,
}

/// <summary>
/// A number an effect uses: printed ("3"), or worked out on resolution ("X", "for each creature you control",
/// "equal to its power"), times <see cref="Multiplier"/> (use -1 for "-X/-X").
/// </summary>
public sealed record Quantity(int Value, QuantityKind Kind = QuantityKind.Fixed, ObjectFilter? Filter = null, int Multiplier = 1, int Index = 0,
    CounterKind Counter = CounterKind.PlusOnePlusOne, int Offset = 0)
{
    /// <summary>For <see cref="QuantityKind.PermanentCount"/>: count only what the target player at <see cref="Index"/> controls.</summary>
    public bool ControlledByTarget { get; init; }

    /// <summary>For <see cref="QuantityKind.CountersOnCreator"/>: the object the text names, fixed as the token is created (rule 201.5a).</summary>
    public (Core.CardId Card, int Version)? BoundTo { get; init; }

    /// <summary>For <see cref="QuantityKind.PermanentCount"/>: count what all the target players control ("the total number of creatures those players control").</summary>
    public bool ControlledByEachTarget { get; init; }

    /// <summary>For <see cref="QuantityKind.PermanentCount"/>: count only what the player the trigger was about controls.</summary>
    public bool ControlledByTriggeredPlayer { get; init; }

    /// <summary>For <see cref="QuantityKind.GraveyardCount"/>: the graveyard of the player the effect is affecting ("in that player's graveyard").</summary>
    public bool OfAffectedPlayer { get; init; }

    /// <summary>For <see cref="QuantityKind.GraveyardCount"/>: every player's graveyard ("in all graveyards").</summary>
    public bool OfEveryone { get; init; }

    /// <summary>For <see cref="QuantityKind.GraveyardCount"/>: the graveyards of the controller's opponents ("in your opponents' graveyards").</summary>
    public bool OfOpponents { get; init; }

    /// <summary>With <see cref="QuantityKind.GraveyardCount"/>: the graveyard of the source's controller ("your graveyard" inside "each opponent …").</summary>
    public bool OfSourceController { get; init; }

    /// <summary>A graveyard count of the players a subject names ("defending player's graveyard").</summary>
    /// <summary>The objects a quantity is about (<see cref="QuantityKind.DistinctManaValuesOf"/>, <see cref="QuantityKind.TotalPowerOf"/>).</summary>
    public Subject? OfObjects { get; init; }

    public Subject? OfPlayers { get; init; }

    /// <summary>With <see cref="QuantityKind.CountersAmong"/>: counters of every kind ("the number of counters among creatures you control").</summary>
    public bool AnyCounterKind { get; init; }

    /// <summary>With <see cref="QuantityKind.PermanentCount"/>: permanents controlled by the controller of the permanent the source is attached to.</summary>
    public bool ControlledByAttachedController { get; init; }

    /// <summary>Count permanents the defending player controls ("the number of artifacts they control", of a creature that attacks).</summary>
    public bool ControlledByDefendingPlayer { get; init; }

    /// <summary>For <see cref="QuantityKind.OpponentsWithMore"/>: what is compared ("life", "creatures", "lands", "cards").</summary>
    public string? Measure { get; init; }

    /// <summary>For <see cref="QuantityKind.Sum"/>: the quantities added together.</summary>
    public IReadOnlyList<Quantity>? Parts { get; init; }

    /// <summary>For <see cref="QuantityKind.Either"/>: the first of <see cref="Parts"/> if this holds, the second otherwise.</summary>
    public Condition? When { get; init; }

    public static implicit operator Quantity(int value) => new(value);

    public static readonly Quantity X = new(0, QuantityKind.X);

    public bool IsFixed => Kind == QuantityKind.Fixed;

    /// <summary>A rough value for planning (computer players): exact when printed.</summary>
    public int Estimate => (IsFixed ? Value : 2) * Multiplier;

    public override string ToString() => IsFixed ? (Value * Multiplier).ToString() : $"{(Multiplier == -1 ? "-" : Multiplier != 1 ? Multiplier + "×" : "")}{Kind}";
}
