// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.Mana;

namespace Arcanum.Engine.State;

public sealed class Player
{
    public PlayerId Id { get; }
    public string Name { get; }
    public int Life { get; set; }

    /// <summary>Index 0 is the top of the library.</summary>
    public List<CardId> Library { get; } = new();
    public List<CardId> Hand { get; } = new();
    public List<CardId> Graveyard { get; } = new();
    public List<CardId> Exile { get; } = new();
    public List<CardId> Command { get; } = new();

    /// <summary>The player's cards outside the game (their sideboard, rule 400.11b): private to them.</summary>
    public List<CardId> Outside { get; } = new();

    /// <summary>The companion this player revealed before the game began (rule 103.2b), if any.</summary>
    public CardId? Companion { get; set; }

    /// <summary>The player has put their companion into their hand (once during the game, rule 702.139a).</summary>
    public bool CompanionTaken { get; set; }

    public ManaPool ManaPool { get; } = new();
    public int LandsPlayedThisTurn { get; set; }

    /// <summary>How many turns this player has begun ("your first, second, or third turns of the game").</summary>
    public int TurnsTaken { get; set; }

    /// <summary>This player attacked with at least one creature this turn (raid).</summary>
    public bool AttackedThisTurn { get; set; }

    /// <summary>Activated a loyalty ability this turn.</summary>
    public bool ActivatedLoyaltyThisTurn { get; set; }

    /// <summary>Subtypes of planeswalkers whose loyalty abilities this player may activate at instant speed this turn.</summary>
    public HashSet<string> InstantLoyaltySubtypes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Total life gained this turn.</summary>
    public int LifeGainedThisTurn { get; set; }

    /// <summary>The kinds of bending this player did this turn (waterbend, earthbend, firebend, airbend).</summary>
    public Bending BentThisTurn { get; set; }

    /// <summary>Total mana spent to cast spells this turn (for expend).</summary>
    public int ManaSpentOnSpellsThisTurn { get; set; }

    /// <summary>Permanent types already used this turn to play cards from the graveyard ("a permanent spell of each permanent type").</summary>
    public Cards.CardType GraveyardTypesUsedThisTurn { get; set; }

    /// <summary>"You have no maximum hand size for the rest of the game."</summary>
    public bool NoMaximumHandSize { get; set; }

    /// <summary>The timestamp of <see cref="NoMaximumHandSize"/>: a later "your maximum hand size is N" wins.</summary>
    public long NoMaximumHandSizeSince { get; set; }

    /// <summary>"You have no maximum hand size until your next turn" (cleared as their next turn begins).</summary>
    public bool NoMaximumHandSizeUntilNextTurn { get; set; }

    /// <summary>The timestamp of <see cref="NoMaximumHandSizeUntilNextTurn"/>.</summary>
    public long NoMaximumHandSizeUntilNextTurnSince { get; set; }

    /// <summary>Spells this player has cast this game.</summary>
    public int SpellsCastThisGame { get; set; }

    /// <summary>The names of the spells cast this game, one entry for each ("if you've cast another spell named … this game").</summary>
    public List<string> SpellNamesCastThisGame { get; } = new();

    /// <summary>The turn during which this player can't become the monarch ("you can't become the monarch this turn").</summary>
    public int CantBecomeMonarchTurn { get; set; } = -1;

    /// <summary>The names of the cards this player has cycled this game, once per cycle ("if you've cycled a card named ~ four or more times this game").</summary>
    public List<string> CycledNamesThisGame { get; } = new();

    /// <summary>The turn this player last cycled a card, and how many they cycled that turn.</summary>
    public (int Turn, int Count) Cycled { get; set; }

    /// <summary>The turn this player last created tokens, and how many times they did that turn ("one or more tokens for the first time each turn").</summary>
    public (int Turn, int Count) TokenBatches { get; set; }

    public int CyclesThisTurn(int turn) => Cycled.Turn == turn ? Cycled.Count : 0;

    /// <summary>The last turn a permanent entered the battlefield face down under their control, and the last turn they turned one face up.</summary>
    public int FaceDownEnteredTurn { get; set; } = -1;

    /// <summary>The turn during which this player doesn't lose unspent red mana as steps and phases end ("until end of turn").</summary>
    public int KeepRedManaTurn { get; set; } = -1;
    public int TurnedFaceUpTurn { get; set; } = -1;

    /// <summary>"They can't gain life for the rest of the game."</summary>
    public bool CantGainLifeForRestOfGame { get; set; }

    /// <summary>Additional lands this player may play this turn ("you may play an additional land this turn").</summary>
    public int ExtraLandsThisTurn { get; set; }

    /// <summary>"Lands you control enter tapped this turn": the turn that says so.</summary>
    public int LandsEnterTappedTurn { get; set; } = -1;

    /// <summary>+1/+1 counters this player put this turn on creatures they controlled then.</summary>
    public int PlusOneCountersPutOnYourCreaturesThisTurn { get; set; }

    /// <summary>Kicked spells this player cast this turn ("the first kicked spell you cast each turn").</summary>
    public int KickedSpellsCastThisTurn { get; set; }

    /// <summary>Spells this player cast from exile this turn.</summary>
    public int SpellsCastFromExileThisTurn { get; set; }

    /// <summary>Equip abilities activated this turn.</summary>
    public int EquipsThisTurn { get; set; }

    /// <summary>Power-up abilities this player activated this turn.</summary>
    public int PowerUpsThisTurn { get; set; }

    /// <summary>Abilities activated this turn (their own turn) that targeted a creature they control (for "the first … costs less").</summary>
    public int OwnCreatureAbilityActivationsThisTurn { get; set; }

    /// <summary>Activated abilities of artifacts (mana abilities included) this player activated this turn.</summary>
    public int ArtifactAbilityActivationsThisTurn { get; set; }

    /// <summary>The first card of this turn's draw step has been drawn.</summary>
    public bool DrewInDrawStep { get; set; }

    /// <summary>Has the city's blessing for the rest of the game (ascend).</summary>
    public bool HasCitysBlessing { get; set; }

    /// <summary>Times the Ring has tempted this player, and their Ring-bearer (card, version).</summary>
    public int RingLevel { get; set; }
    public (Core.CardId Card, int Version)? RingBearer { get; set; }

    /// <summary>The dungeon this player has in the command zone, with the room their venture marker is on (rule 309).</summary>
    public Core.CardId? Dungeon { get; set; }
    public int DungeonRoom { get; set; }

    /// <summary>The names of the dungeons this player has completed, one for each time.</summary>
    public List<string> CompletedDungeons { get; } = new();

    /// <summary>The last turn this player ventured into the dungeon.</summary>
    public int LastVentureTurn { get; set; }

    /// <summary>Protection from everything until the turn with this number begins for them (-1: none).</summary>
    public bool Protected { get; set; }

    /// <summary>Most creatures this player attacked with in one combat this turn.</summary>
    public int AttackersThisTurn { get; set; }

    /// <summary>Has an enduring story for the rest of the game (storied).</summary>
    public bool HasEnduringStory { get; set; }

    /// <summary>Poison counters (ten or more: the player loses, rule 704.5c).</summary>
    public int Poison { get; set; }

    /// <summary>Experience counters (rule 122.1e): they stay for the rest of the game.</summary>
    public int Experience { get; set; }

    /// <summary>Energy counters (rule 122.1b, the {E} symbol, 107.14): got and paid by effects and costs.</summary>
    public int Energy { get; set; }

    /// <summary>Energy paid or lost this turn ("if you've paid or lost four or more {E} this turn").</summary>
    public int EnergyPaidOrLostThisTurn { get; set; }

    /// <summary>
    /// The player's speed (rule 702.179): 0 while they have none, otherwise 1 to 4. It stays for the rest of the game, even after the
    /// permanents with "Start your engines!" leave.
    /// </summary>
    public int Speed { get; set; }

    /// <summary>The last turn this player's inherent speed ability triggered ("This ability triggers only once each turn"; -1: never).</summary>
    public int SpeedTriggeredTurn { get; set; } = -1;

    /// <summary>The object that names this player's inherent speed ability on the stack (made the first time it triggers).</summary>
    public Core.CardId? SpeedDesignation { get; set; }

    /// <summary>The last turn this player activated an exhaust ability (-1: never).</summary>
    public int ExhaustActivatedTurn { get; set; } = -1;

    /// <summary>The last turn this player foretold a card (-1: never).</summary>
    public int ForetoldACardTurn { get; set; } = -1;

    /// <summary>"When you next activate an exhaust ability that isn't a mana ability this turn, copy it": the source and the turn.</summary>
    public (Core.CardId Source, int Turn)? CopyNextExhaust { get; set; }

    /// <summary>The last turn this player searched their own library (-1: never).</summary>
    public int SearchedLibraryTurn { get; set; } = -1;

    /// <summary>Spells this player cast this turn, in order.</summary>
    public List<CardId> SpellsCastThisTurn { get; } = new();

    /// <summary>Noncreature spells this player cast this turn (what they were as they were cast).</summary>
    public int NoncreatureSpellsCastThisTurn { get; set; }

    /// <summary>Spells this player cast from their hand this turn.</summary>
    public int SpellsCastFromHandThisTurn { get; set; }

    /// <summary>Whether this player played a land or cast a spell from anywhere other than their hand this turn.</summary>
    public bool PlayedOrCastNotFromHandThisTurn { get; set; }

    /// <summary>Crimes this player committed this turn (targeting an opponent or what an opponent controls or owns in a graveyard).</summary>
    public int CrimesThisTurn { get; set; }

    /// <summary>The mana value each spell of <see cref="SpellsCastThisTurn"/> had on the stack as it was cast (X included), in the same order.</summary>
    public List<int> SpellManaValuesThisTurn { get; } = new();

    /// <summary>The card types each spell of <see cref="SpellsCastThisTurn"/> had as it was cast, in the same order.</summary>
    public List<Cards.CardType> SpellTypesThisTurn { get; } = new();

    /// <summary>The colors each spell of <see cref="SpellsCastThisTurn"/> had as it was cast, in the same order.</summary>
    public List<IReadOnlyList<string>> SpellColorsThisTurn { get; } = new();

    /// <summary>A modified creature (counters, Equipment, or an Aura its controller controlled) died under this player's control this turn.</summary>
    public bool ModifiedCreatureDiedThisTurn { get; set; }

    /// <summary>Spells this player cast during the previous turn ("if a player cast two or more spells last turn").</summary>
    public int SpellsCastLastTurn { get; set; }

    /// <summary>Cards drawn this turn.</summary>
    public int CardsDrawnThisTurn { get; set; }

    /// <summary>Times this player faced a dilemma this turn (chose one or more modes for a spell or ability).</summary>
    public int DilemmasThisTurn { get; set; }

    /// <summary>The cards this player drew this turn (for "cards in your hand drawn this turn").</summary>
    public List<CardId> DrawnThisTurn { get; } = new();

    /// <summary>Separate life gain events this turn.</summary>
    public int LifeGainsThisTurn { get; set; }

    /// <summary>Total life lost this turn.</summary>
    public int LifeLostThisTurn { get; set; }

    /// <summary>Set when the player tried to draw from an empty library; checked as a state-based action.</summary>
    public bool AttemptedDrawFromEmptyLibrary { get; set; }

    /// <summary>Creatures that died under this player's control this turn.</summary>
    public int CreaturesDiedThisTurn { get; set; }

    /// <summary>Creatures put into this player's graveyard from the battlefield this turn (they own them; tokens too).</summary>
    public int OwnedCreaturesDiedThisTurn { get; set; }

    /// <summary>Nontoken creatures that died under this player's control this turn.</summary>
    public int NontokenCreaturesDiedThisTurn { get; set; }

    /// <summary>Tokens this player created this turn.</summary>
    public int TokensCreatedThisTurn { get; set; }

    /// <summary>"Until end of turn, if one or more tokens would be created under your control, twice that many are created": the turns of each such effect.</summary>
    public List<int> TokenDoublingsThisTurn { get; } = new();

    /// <summary>Cards put into this player's graveyard from their hand or library this turn.</summary>
    public int CardsToGraveyardFromHandOrLibraryThisTurn { get; set; }

    /// <summary>Permanents this player sacrificed this turn.</summary>
    public List<Core.CardId> SacrificedThisTurn { get; } = new();

    /// <summary>Players this player attacked this turn (with creatures attacking them, not their planeswalkers).</summary>
    public HashSet<Core.PlayerId> PlayersAttackedThisTurn { get; } = new();

    /// <summary>Players this player attacked this turn, or whose planeswalkers they attacked.</summary>
    public HashSet<Core.PlayerId> PlayersOrPlaneswalkersAttackedThisTurn { get; } = new();

    /// <summary>"During any turn you attacked with a commander": a commander attacked under this player's control this turn.</summary>
    public bool AttackedWithCommanderThisTurn { get; set; }

    /// <summary>Players this player attacked during their most recent turn that has ended.</summary>
    public HashSet<Core.PlayerId> PlayersAttackedDuringLastTurn { get; } = new();

    /// <summary>The <see cref="GameState.CombatSerial"/> of this player's current or latest combat, and of the one before it.</summary>
    public int LatestCombat { get; set; } = -1;
    public int PreviousCombat { get; set; } = -1;

    /// <summary>A permanent this player controlled left the battlefield this turn.</summary>
    public bool PermanentLeftThisTurn { get; set; }

    public bool HasLost { get; set; }

    /// <summary>Damage dealt to this player this turn.</summary>
    public int DamageTakenThisTurn { get; set; }

    /// <summary>Damage dealt to this player this turn by each source object ("if it has dealt 10 or more damage to that player this turn").</summary>
    public Dictionary<(CardId Card, int Version), int> DamageBySourceThisTurn { get; } = new();

    /// <summary>Combat damage dealt to this player this turn, and whether a legendary creature dealt some of it.</summary>
    public int CombatDamageTakenThisTurn { get; set; }
    public bool CombatDamagedByLegendaryThisTurn { get; set; }

    /// <summary>The objects that dealt combat damage to this player this turn, and whether a Dragon did.</summary>
    public HashSet<(CardId Card, int Version)> CombatDamageSourcesThisTurn { get; } = new();
    public bool CombatDamagedByDragonThisTurn { get; set; }

    /// <summary>Each creature subtype of each source that dealt combat damage to this player this turn, with the source.</summary>
    public HashSet<(CardId Card, int Version, string Subtype)> CombatDamageSourceSubtypesThisTurn { get; } = new();

    /// <summary>Creature types of the creatures this player controlled that dealt combat damage to a player this turn, as they dealt it (prowl).</summary>
    public HashSet<string> ProwlTypesThisTurn { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>One of those creatures had every creature type (prowl works for any creature spell).</summary>
    public bool ProwlEveryTypeThisTurn { get; set; }

    /// <summary>A card left this player's graveyard this turn.</summary>
    public bool CardLeftGraveyardThisTurn { get; set; }

    /// <summary>How many cards left this player's graveyard this turn ("if three or more cards left your graveyard this turn").</summary>
    public int CardsLeftGraveyardThisTurn { get; set; }

    /// <summary>Cards (not tokens) put into this player's graveyard from anywhere this turn.</summary>
    public int CardsPutIntoGraveyardThisTurn { get; set; }

    /// <summary>Creature cards (not tokens) put into this player's graveyard from anywhere this turn.</summary>
    /// <summary>"If an enchantment was put into your graveyard from the battlefield this turn".</summary>
    public bool EnchantmentPutIntoGraveyardFromBattlefieldThisTurn { get; set; }
    public int CreatureCardsPutIntoGraveyardThisTurn { get; set; }

    /// <summary>A creature spell this player cast was countered this turn by a spell or ability an opponent controlled.</summary>
    public bool CreatureSpellCounteredByOpponentThisTurn { get; set; }

    /// <summary>A noncreature permanent this player controlled was destroyed this turn by a spell or ability an opponent controlled.</summary>
    public bool NoncreaturePermanentDestroyedByOpponentThisTurn { get; set; }

    /// <summary>A permanent card was put into this player's graveyard from anywhere this turn (descend).</summary>
    public bool DescendedThisTurn { get; set; }

    /// <summary>"The number of times you descended this turn": permanent cards put into your graveyard from anywhere this turn.</summary>
    public int TimesDescendedThisTurn { get; set; }

    /// <summary>Creatures exiled from the battlefield this turn while this player controlled them.</summary>
    public int CreaturesExiledThisTurn { get; set; }

    /// <summary>Creatures that left the battlefield under this player's control this turn.</summary>
    public int CreaturesLeftThisTurn { get; set; }

    /// <summary>Noncombat damage red sources this player controlled dealt this turn.</summary>
    public int RedNoncombatDamageThisTurn { get; set; }

    /// <summary>Scried or surveilled this turn.</summary>
    public bool ScriedOrSurveilledThisTurn { get; set; }
    /// <summary>Times this player surveilled this turn ("whenever you surveil for the first time each turn").</summary>
    public int SurveilledThisTurn { get; set; }
    /// <summary>Times this player investigated this turn ("whenever you investigate for the first time each turn").</summary>
    public int InvestigatedThisTurn { get; set; }

    /// <summary>Cards put into this player's graveyard from their library this turn.</summary>
    public int MilledThisTurn { get; set; }

    /// <summary>"The next noncreature spell you cast this turn has affinity for artifacts": how many such instances wait for that spell.</summary>
    public int NextNoncreatureSpellAffinityThisTurn { get; set; }

    /// <summary>"Rather than pay the mana cost of the next spell you cast this turn, you may pay life equal to that spell's mana value."</summary>
    public bool NextSpellMayPayLifeThisTurn { get; set; }

    /// <summary>"You can cast only one more spell this turn": the most spells they can have cast in that turn.</summary>
    public (int Turn, int Spells)? SpellTotalThisTurn { get; set; }

    /// <summary>"Until end of turn, you may look at face-down creatures you don't control any time": the turn it applies to (0: none).</summary>
    public int LooksAtFaceDownTurn { get; set; }

    /// <summary>"You can't cast spells until your next turn": ends as this player's next turn begins.</summary>
    public bool CantCastSpellsUntilNextTurn { get; set; }

    /// <summary>Epic (rule 702.50a): "for the rest of the game, you can't cast spells".</summary>
    public bool CantCastSpellsRestOfGame { get; set; }

    /// <summary>"The next creature card you play this turn can be played as though it had flash" (until a creature spell is cast).</summary>
    public bool NextCreatureSpellFlashThisTurn { get; set; }

    /// <summary>The life the player lost during the turn before this one ("if you lost life last turn").</summary>
    public int LifeLostLastTurn { get; set; }

    /// <summary>"The next [sorcery] spell you cast this turn can be cast as though it had flash": which spells, one entry for each effect.</summary>
    public List<Abilities.ObjectFilter> NextSpellFlashThisTurn { get; } = new();

    /// <summary>"You may cast [Goblin] spells this turn as though they had flash": which spells, any number of them.</summary>
    public List<Abilities.ObjectFilter> SpellsFlashThisTurn { get; } = new();

    /// <summary>"The next creature spell you cast this turn … can't be countered."</summary>
    public bool NextCreatureSpellUncounterableThisTurn { get; set; }

    /// <summary>"Skips all combat phases of their next turn": waiting for this player's next turn.</summary>
    public bool SkipCombatsNextTurn { get; set; }

    /// <summary>"Skips their next combat phase": how many of this player's combat phases to come are skipped.</summary>
    public int CombatPhasesToSkip { get; set; }

    /// <summary>The turn whose combat phases this player skips (-1: none).</summary>
    public int SkipCombatsTurn { get; set; } = -1;

    /// <summary>"They can't attack this turn": the turn on which no creature this player controls can attack (-1: none).</summary>
    public int CantAttackTurn { get; set; } = -1;

    /// <summary>The last turn a permanent was returned to this player's hand from the battlefield (-1: never).</summary>
    public int ReturnedToHandFromBattlefieldTurn { get; set; } = -1;

    /// <summary>This player has begun an extra turn this game.</summary>
    public bool BegunExtraTurn { get; set; }

    /// <summary>"The next spell of the chosen type you cast this turn can be cast as though it had flash": the creature types still waiting for their spell.</summary>
    public List<string> NextSpellOfSubtypeFlashThisTurn { get; } = new();

    /// <summary>"Until end of turn, each creature card in your graveyard gains escape": which cards, the escape cost and how many other cards it exiles.</summary>
    public List<(Abilities.ObjectFilter Filter, Mana.ManaCost Cost, int Exile, int Turn)> EscapeGrantsThisTurn { get; } = new();

    /// <summary>"The next spell you cast this turn of the chosen type can be cast without paying its mana cost": the types, one entry per permission.</summary>
    public List<Cards.CardType> NextSpellOfTypeFreeThisTurn { get; } = new();

    /// <summary>"The next [kind of] spell you cast this turn can be cast without paying its mana cost": one entry per such effect.</summary>
    public List<Abilities.ObjectFilter> NextSpellFreeThisTurn { get; } = new();

    /// <summary>"Spells you cast this turn that are black and/or red cost {X} less to cast": the reductions this player has this turn (X fixed on resolution).</summary>
    public List<SpellCostReductionThisTurn> SpellCostReductionsThisTurn { get; } = new();

    /// <summary>"The next spell you cast this turn can't be countered": waiting for that spell.</summary>
    public bool NextSpellUncounterableThisTurn { get; set; }

    /// <summary>"Creature spells you cast this turn can't be countered."</summary>
    public bool CreatureSpellsUncounterableThisTurn { get; set; }

    /// <summary>Spells cast this turn that mana from a Treasure was spent to cast.</summary>
    public int TreasureSpellsThisTurn { get; set; }

    /// <summary>The legend rule doesn't apply to this player's permanents this turn.</summary>
    public bool NoLegendRuleThisTurn { get; set; }

    /// <summary>"Their life total can't change" until this player's next turn.</summary>
    public bool LifeCantChange { get; set; }

    /// <summary>The player can't lose life now ("you can't lose life this turn", or their life total can't change).</summary>
    public bool CantLoseLifeNow(int turn) => CantLoseLifeTurn == turn || LifeLocked;

    /// <summary>"Until end of turn, your life total can't change" (ends at cleanup, rule 514.2).</summary>
    public bool LifeCantChangeThisTurn { get; set; }

    /// <summary>The player's life total can't change now.</summary>
    public bool LifeLocked => LifeCantChange || LifeCantChangeThisTurn || LifeLockedByPermanent;

    /// <summary>A permanent the player controls says their life total can't change (kept up to date with the continuous effects).</summary>
    public bool LifeLockedByPermanent { get; set; }

    /// <summary>"Until end of turn, whenever you tap a Mountain for mana, add an additional {R}": instances this turn.</summary>
    public int ExtraRedFromMountainsThisTurn { get; set; }

    /// <summary>"If you created a token this turn".</summary>
    public bool CreatedTokenThisTurn { get; set; }

    /// <summary>Cards this player discarded this turn.</summary>
    public int CardsDiscardedThisTurn { get; set; }

    /// <summary>Noncombat damage dealt to this player during the previous turn.</summary>
    public int NoncombatDamageTakenLastTurn { get; set; }

    /// <summary>This player put a counter on a creature this turn.</summary>
    public bool PutCounterOnCreatureThisTurn { get; set; }

    /// <summary>A +1/+1 counter was put this turn, by anyone, on a permanent this player controlled then.</summary>
    public bool PlusOneCounterPutOnPermanentThisTurn { get; set; }

    /// <summary>Names of creatures that dealt combat damage to this player this game.</summary>
    public HashSet<string> CombatDamagedByNames { get; } = new();

    /// <summary>Permanents that entered the battlefield under this player's control this turn (card, version).</summary>
    public List<(CardId Card, int Version)> EnteredThisTurn { get; } = new();

    /// <summary>Creatures that entered the battlefield under this player's control this turn, and last turn (card, version).</summary>
    public List<(CardId Card, int Version)> CreaturesEnteredThisTurn { get; } = new();
    public List<(CardId Card, int Version)> CreaturesEnteredLastTurn { get; } = new();

    /// <summary>"You can't lose life this turn" / "you can't lose the game this turn and your opponents can't win the game this turn": the turn it applies to.</summary>
    public int CantLoseLifeTurn { get; set; } = -1;

    /// <summary>The turn this player has hexproof until its end ("you gain hexproof until end of turn").</summary>
    public int HexproofTurn { get; set; } = -1;

    /// <summary>The turn this player has shroud until its end ("you gain shroud until end of turn"): nothing can target them.</summary>
    public int ShroudTurn { get; set; } = -1;

    /// <summary>"You gain hexproof until your next turn": cleared as this player's next turn begins.</summary>
    public bool HexproofUntilNextTurn { get; set; }

    /// <summary>"You gain protection from the color of your choice until end of turn": the colors, and the turn.</summary>
    public (int Turn, IReadOnlyList<string> Colors) ProtectedFromColorsThisTurn { get; set; } = (-1, Array.Empty<string>());

    /// <summary>"You gain hexproof from blue and from black until end of turn": the colors, and the turn.</summary>
    public (int Turn, IReadOnlyList<string> Colors) HexproofFromColorsThisTurn { get; set; } = (-1, Array.Empty<string>());

    /// <summary>"Spells you control can't be countered this turn": the turn.</summary>
    public int SpellsCantBeCounteredTurn { get; set; } = -1;

    /// <summary>"Until end of turn, damage that would reduce your life total to less than 1 reduces it to 1 instead": the turn.</summary>
    public int DamageCantReduceLifeBelowOneTurn { get; set; } = -1;

    /// <summary>The last turn this player flipped a coin ("the first time you flip one or more coins each turn").</summary>
    /// <summary>When the player's current (latest) upkeep began, and the one before it: "since the beginning of your last upkeep" (echo).</summary>
    public long UpkeepStamp { get; set; } = -1;
    public long PreviousUpkeepStamp { get; set; } = -1;

    /// <summary>How many of their next turns the player skips ("skips their next X turns", rule 614.10).</summary>
    public int TurnsToSkip { get; set; }

    /// <summary>How many of their next untap steps the player skips ("skips their next untap step", rule 614.10): nothing happens in it, not even phasing.</summary>
    public int UntapStepsToSkip { get; set; }

    public int CoinFlipTurn { get; set; } = -1;
    /// <summary>The turn this player may cast spells from their hand without paying their mana costs ("this turn"); -1 for none.</summary>
    public int CastFromHandFreeTurn { get; set; } = -1;
    public int CantLoseGameTurn { get; set; } = -1;

    /// <summary>The turn this player may look at and play the top card of their library (until end of turn).</summary>
    public int PlayFromLibraryTopTurn { get; set; } = -1;
    /// <summary>"Until end of turn, you may play cards from the top of your library. If you cast a spell this way, pay life equal to its
    /// mana value rather than pay its mana cost": the turn it applies.</summary>
    public int PlayFromLibraryTopForLifeTurn { get; set; } = -1;

    /// <summary>The turn this player's spells and abilities can target hexproof opponents and their hexproof creatures ("as though they didn't have hexproof").</summary>
    public int IgnoresHexproofTurn { get; set; } = -1;

    /// <summary>"Until end of turn, creatures you control with toughness greater than their power assign combat damage equal to their toughness": the turn it applies.</summary>
    public int ToughnessAboveAssignsTurn { get; set; } = -1;

    /// <summary>Times each of this player's commanders has been cast from the command zone (commander tax).</summary>
    public Dictionary<CardId, int> CommanderCasts { get; } = new();

    /// <summary>Combat damage this player has taken from each commander (rule 903.10a).</summary>
    public Dictionary<CardId, int> CommanderDamageTaken { get; } = new();

    public Player(PlayerId id, string name, int life)
    {
        Id = id;
        Name = name;
        Life = life;
    }

    public List<CardId> GetZone(Zone zone) => zone switch
    {
        Zone.Library => Library,
        Zone.Hand => Hand,
        Zone.Graveyard => Graveyard,
        Zone.Exile => Exile,
        Zone.Command => Command,
        Zone.Outside => Outside,
        _ => throw new ArgumentException($"{zone} is not a per-player zone.", nameof(zone)),
    };

    public override string ToString() => $"{Name} ({Id})";
}

/// <summary>A reduction that lasts the turn: spells matching <paramref name="Filter"/> the player casts cost <paramref name="Amount"/> less.</summary>
/// <param name="Next">Only the next matching spell this turn ("the next instant or sorcery spell you cast this turn costs {X} less").</param>
public sealed record SpellCostReductionThisTurn(Arcanum.Engine.Abilities.ObjectFilter Filter, int Amount, bool Next = false)
{
    /// <summary>"Until your next turn, …": lasts until its player's next turn begins.</summary>
    public bool UntilYourNextTurn { get; init; }
}

/// <summary>The four kinds of bending (keyword actions): waterbend, earthbend, firebend, airbend.</summary>
[Flags]
public enum Bending
{
    None = 0,
    Water = 1,
    Earth = 2,
    Fire = 4,
    Air = 8,
    All = Water | Earth | Fire | Air,
}
