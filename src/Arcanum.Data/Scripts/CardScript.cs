// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Data.CardData;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Mana;
using Replacements = Arcanum.Engine.Cards.Replacements;
using EnterChoice = Arcanum.Engine.Cards.EnterChoice;
using CardType = Arcanum.Engine.Cards.CardType;
using ManaOption = Arcanum.Engine.Cards.ManaOption;

namespace Arcanum.Data.Scripts;

/// <summary>Abilities parsed from a card script: the spell effect, the permanent's abilities and card-wide rules.</summary>
public sealed record CardScript(
    SpellAbility? Spell,
    IReadOnlyList<AbilityDefinition> Abilities,
    TargetSpec? Aura = null,
    bool EntersTapped = false,
    int EntersWithCounters = 0)
{
    public bool CantBeCountered { get; init; }
    public int? CantBeCounteredIfXAtLeast { get; init; }
    public bool GivesControllerHexproof { get; init; }
    public bool GivesControllerShroud { get; init; }
    public bool IgnoresOpponentsHexproof { get; init; }
    public bool RevealsFirstDrawEachTurn { get; init; }
    public Condition? GivesControllerHexproofWhile { get; init; }
    public IReadOnlyList<string> HexproofFrom { get; init; } = Array.Empty<string>();
    public bool PlayersCantGainLife { get; init; }
    public int AdditionalVotes { get; init; }
    public ManaCost? Kicker { get; init; }
    public ManaCost? Flashback { get; init; }
    public ManaCost? WardMana { get; init; }
    public int WardLife { get; init; }
    public ExtraCost? AdditionalCost { get; init; }
    public ExtraCost? OptionalAdditionalCost { get; init; }
    public ManaCost? Entwine { get; init; }
    public Quantity? MaxX { get; init; }
    public CompanionCondition? Companion { get; init; }
    public IReadOnlyList<string>? CreatureTypeChoices { get; init; }
    public ObjectFilter? SpellsHaveConvoke { get; init; }
    public bool CreatureSpellsHaveEmerge { get; init; }
    public ObjectFilter? SpellsHaveConspire { get; init; }
    public ObjectFilter? SpellsHaveCasualty { get; init; }
    public int SpellsHaveCasualtyN { get; init; } = 1;
    public ObjectFilter? SpellsFromHandGainEvoke { get; init; }
    public ManaCost? GrantedEvokeCost { get; init; }
    public CostReduction? CostReduction { get; init; }
    public bool AttacksEachCombat { get; init; }
    public string? AttacksMostLifeOpponentUnlessYouControl { get; init; }
    public bool DoesntUntap { get; init; }
    public bool MayNotUntap { get; init; }
    public bool EntersWithXCounters { get; init; }
    public Quantity? PowerFrom { get; init; }
    public Quantity? ToughnessFrom { get; init; }
    public ObjectFilter? CantBeBlockedBy { get; init; }
    public Replacements Replaces { get; init; }
    public Engine.Cards.ExtraRules ExtraRules { get; init; }
    public Condition? EntersWithCountersIf { get; init; }
    public IReadOnlyList<(CounterKind Kind, int Count)>? EntersWithMoreCounters { get; init; }
    public IReadOnlyList<EnterBonus>? EntersWithIf { get; init; }
    public ObjectFilter? Offering { get; init; }
    public bool CountersRemainExceptHandOrLibrary { get; init; }
    public bool OntoBattlefieldIfOpponentMakesYouDiscard { get; init; }
    public bool TopOfLibraryIfOpponentMakesYouDiscard { get; init; }
    public bool LibraryBottomInsteadOfDying { get; init; }
    public IReadOnlyList<ManaType>? TapForMana { get; init; }
    public int ManaAmount { get; init; } = 1;
    public Quantity? ManaAmountFrom { get; init; }
    public bool ManaFromChosenColor { get; init; }
    public bool ManaAlsoChosenColor { get; init; }
    public bool EnchantedLandExtraGreen { get; init; }
    public bool YourForestsExtraGreen { get; init; }
    public bool YourLandsExtraGreen { get; init; }
    public bool YourLandsExtraAnyColorWhileMonarch { get; init; }
    public ObjectFilter? PreventAllButOneToYourOthers { get; init; }
    public ObjectFilter? PreventAllButOneToYouAnd { get; init; }
    public bool YourCreaturesExploreTwice { get; init; }
    public bool YourSwampsExtraBlack { get; init; }
    public int UnlockCostsLess { get; init; }
    public CreatureOffBattlefield? CreatureOffBattlefield { get; init; }
    public bool YourDyingTriggersExtra { get; init; }
    public bool OpponentsDrawAtMostOne { get; init; }
    public ObjectFilter? AttackCostReturn { get; init; }
    public bool CantBeBlockedUnlessAllBlock { get; init; }
    public bool PlayersDrawAtMostOne { get; init; }
    public bool YourCreaturesAreEveryType { get; init; }
    public ManaCost? CreatureSpellsGainOffspring { get; init; }
    public bool FirstTreasureSpellHasCascade { get; init; }
    public bool FirstSpellEachTurnHasCascade { get; init; }
    public string? ChosenColorExcept { get; init; }
    public IReadOnlyList<CardType>? ChoosableCardTypes { get; init; }
    public EnterChoice ChooseOnEnter { get; init; }
    public (int Min, int Max)? EnterNumberRange { get; init; }
    public IReadOnlyList<CounterKind>? EscapesWithCounterChoice { get; init; }
    public bool NotLegendaryIfToken { get; init; }
    public bool ModularCountersPlusOne { get; init; }
    public ObjectFilter? EnterCounterOn { get; init; }
    public CounterKind EnterCounterKind { get; init; }
    public CounterKind? CountersPerChosenType { get; init; }
    public Quantity? EntersWithCountersFrom { get; init; }
    /// <summary>"asTurnedFaceUpCounters": quantity of +1/+1 counters put on it as it's turned face up.</summary>
    public Quantity? AsTurnedFaceUpCounters { get; init; }
    public Quantity? TurnFaceUpReduction { get; init; }
    public CardType HexproofFromTypes { get; init; }
    public bool ProtectionFromChosenCardType { get; init; }
    public IReadOnlyList<CostOption>? AdditionalCostOptions { get; init; }
    public AlternativeCost? AlternativeCost { get; init; }
    public ManaCost? FlashExtraCost { get; init; }
    public ExtraCost? FlashExtraCostExtra { get; init; }
    public int CostIncreaseIfTargets { get; init; }
    public ObjectFilter? CostIncreaseIfTargetsFilter { get; init; }
    public ObjectFilter? CastSpellsFree { get; init; }
    public ObjectFilter? BlocksAsThoughReach { get; init; }
    public ObjectFilter? MayRevealFromHand { get; init; }
    public ObjectFilter? AttachOnlyTo { get; init; }
    public int DashCostsLess { get; init; }
    public int Tribute { get; init; }
    public int AttackOrBlockCost { get; init; }
    public int EnchantedAttackOrBlockCost { get; init; }
    public bool StartsOnBattlefield { get; init; }
    public TriggeredAbility? OpeningHandReveal { get; init; }
    public bool WebSlingingCountersFromReturned { get; init; }
    public ManaRider ManaRider { get; init; }
    public ObjectFilter? ManaOnlyFor { get; init; }
    public CounterKind EntersWithCounterKind { get; init; } = CounterKind.PlusOnePlusOne;
    public ExtraCost? GraveyardCastCost { get; init; }
    public ManaCost? GraveyardAlternativeCost { get; init; }
    public IReadOnlyList<ManaOption>? ExtraMana { get; init; }

    /// <summary>For an adventurer card: the script of its Adventure (the card's second face).</summary>
    public CardScript? Adventure { get; init; }

    /// <summary>For a transforming double-faced card: the script of its back face.</summary>
    public CardScript? Back { get; init; }

    public CardDefinition? Gift { get; init; }
    public Condition? FlashIf { get; init; }
    public ObjectFilter? FlashIfTargets { get; init; }
    public ManaCost? AttackTax { get; init; }
    public Quantity? AttackTaxFrom { get; init; }
    public Condition? AttackTaxIf { get; init; }
    public ManaCost? BlockTax { get; init; }
    public Condition? BlockTaxIf { get; init; }
    public ObjectFilter? CantBeTargetedBy { get; init; }
    public bool CantBeTargetedByOnlyOpponentsAbilities { get; init; }
    public bool CantBeTargetedByOnlySpells { get; init; }
    public bool CantBeTargetedByOnlyOpponents { get; init; }
    public bool CounterBecomesExileAndPlay { get; init; }
    public bool PreventsDamageToSelfSourceControllerDraws { get; init; }
    public bool CastFromExileItself { get; init; }
    public Condition? CantBeCounteredIf { get; init; }
    public Condition? AdditionalLandPlayIf { get; init; }
    public Condition? EntersTappedUnless { get; init; }
    /// <summary>"This creature enters prepared."</summary>
    public bool EntersPrepared { get; init; }
    /// <summary>"Prowess, prowess": instances beyond the first.</summary>
    public int ExtraProwess { get; init; }
    public Condition? CastOnlyIf { get; init; }
    public bool EnteringArtifactsAndCreaturesDontTrigger { get; init; }
    public bool EnteringCreaturesDontTrigger { get; init; }
    public bool AllExiledInsteadOfGraveyard { get; init; }
    public ObjectFilter? ExiledInsteadOfGraveyard { get; init; }
    public int LoyaltyAbilitiesCostExtra { get; init; }
    public bool YourInstantsAndSorceriesHaveSplitSecond { get; init; }
    public bool SplitSecondIfKicked { get; init; }
    public bool NoSpellsOrAbilitiesDuringCombat { get; init; }
    public bool YourPlaneswalkersSurviveZeroLoyalty { get; init; }
    public bool ArtifactTokensBecomeDragons { get; init; }
    public bool ClueFoodTreasureEach { get; init; }
    public bool TokensPlusThatManySquirrels { get; init; }
    public bool FirstTokensCopyEquipped { get; init; }
    public bool SacrificeAtCleanupIfFlashed { get; init; }
    public bool WinInsteadOfEmptyLibraryDraw { get; init; }
    public bool FirstTokensCopyChosenCreatureOnYourTurn { get; init; }
    public bool FirstTokensCopyEnchanted { get; init; }
    public bool ProliferateTwice { get; init; }
    public bool PreventCombatDamageToYourAttackers { get; init; }
    public bool YourCreaturesActivateAsThoughHaste { get; init; }
    public bool EverythingIsChosenColor { get; init; }
    public bool EverythingIsColorless { get; init; }
    public bool PlayersSpendManaAsAnyColor { get; init; }
    public bool ExtraEnergy { get; init; }
    public bool DoubleEnergy { get; init; }
    public ObjectFilter? SpellsHaveDemonstrate { get; init; }
    public bool LandsTappedProduceBlackInstead { get; init; }
    public bool LandsTappedForTwoProduceColorless { get; init; }
    public bool AllCreaturesBlockIfAble { get; init; }
    public bool AttackingPlayerChoosesBlocks { get; init; }
    public ObjectFilter? CastExiledWithThis { get; init; }
    public bool CastExiledWithThisYourTurn { get; init; }
    public bool CastExiledWithThisEachPlayerNotOwned { get; init; }
    public bool CastExiledWithThisAnyMana { get; init; }
    public Engine.Mana.ManaCost? Emerge { get; init; }
    public bool EmergeFromArtifact { get; init; }
    public Engine.Mana.ManaCost? Prowl { get; init; }
    public Condition? OneAttackerAgainstYouWhile { get; init; }
    public int SacrificeAnyReductionEach { get; init; } = 1;
    public ObjectFilter? ProwlGrantedTo { get; init; }
    public Engine.Mana.ManaCost? GrantedProwlCost { get; init; }
    public ObjectFilter? OthersEnterWithCounterKindsOfThis { get; init; }
    public ObjectFilter? EntersDiscardingForKeywordCounters { get; init; }
    public bool CastExiledWithThisFinality { get; init; }
    public ExtraCost? CastExiledWithThisExtra { get; init; }
    public bool CastExiledWithThisPlay { get; init; }
    public bool CastExiledWithThisAnyOwner { get; init; }
    public bool CastExiledWithThisOneSpellPerTurn { get; init; }
    public Condition? CastExiledWithThisWhile { get; init; }
    public bool ArtifactsAndLandsEnterTapped { get; init; }
    public bool NonbasicLandsEnterTapped { get; init; }
    public bool OpponentsNonbasicLandsEnterTapped { get; init; }
    /// <summary>"[This] is also a Cleric, Rogue, Warrior, and Wizard": subtypes it has in every zone besides those printed on its type line.</summary>
    public IReadOnlyList<string>? AlsoSubtypes { get; init; }
    public bool OpponentsArtifactsAndCreaturesEnterTapped { get; init; }
    public bool OpponentsArtifactsEnterTapped { get; init; }
    public bool RedNoncombatDamageAtLeastPower { get; init; }
    public bool ScryBeforeExplore { get; init; }
    public bool DrawBeforeConnive { get; init; }
    public bool PowerUpExtraActivation { get; init; }
    public bool FreeFirstPowerUp { get; init; }
    public bool TriplesYourCreatureTokens { get; init; }
    public bool GraveyardCardsCantBeTargeted { get; init; }
    public bool DoublesEveryonesTokens { get; init; }
    public bool DoublesPlusOneCountersOnAnyCreature { get; init; }
    public bool TriplesDamageOfYourSources { get; init; }
    public bool DoublesDamageOfYourSources { get; init; }
    public bool DoublesAllDamage { get; init; }
    public bool DoublesDamageToOpponents { get; init; }
    public int SurveilExtraCards { get; init; }
    public bool PlaySurveilledForLife { get; init; }
    public bool DoublesDamageToOpponentsPermanents { get; init; }
    public bool PreventsHalfDamageToYou { get; init; }
    public bool DamageToYouAsInfectAtZeroLife { get; init; }
    public bool CreaturesDontUntap { get; init; }
    public bool UntapAtMostOneNonbasicLand { get; init; }
    public bool UntapAtMostOneCreature { get; init; }
    public bool NoncombatDamageToOpponentsCreaturesAsMinusCounters { get; init; }
    public bool YourCreaturesMinusCountersMinusOne { get; init; }
    public int OpponentsSearchTopOnly { get; init; }
    public int FreeCyclingWithHandSize { get; init; }
    public bool NoCountersOnPlayersOrMostPermanents { get; init; }
    public bool EnchantedPlayerOnlyManaAndLoyaltyAbilities { get; init; }
    public bool YourCyclingCardsExiledUnlessCycled { get; init; }
    public ObjectFilter? CastFromGraveyardMatching { get; init; }
    public int UntapAtMost { get; init; }
    public bool UntapAtMostWhileUntapped { get; init; }
    public int OpponentsUntapAtMost { get; init; }
    public Quantity? YourMaximumHandSizeFrom { get; init; }
    public bool CountersPlusOneByAnyone { get; init; }
    public bool YourPlayerCountersPlusOne { get; init; }
    public bool CreatureCardsInGraveyardsAndLibrariesCantEnter { get; init; }
    public bool PlayersCantCastFromGraveyardsOrLibraries { get; init; }
    public bool OneNonartifactSpellEachTurn { get; init; }
    public bool ExtraGreenWhenYouTapCreatureForMana { get; init; }
    public bool FreeUpToTimeCountersOncePerTurn { get; init; }
    public bool YourCreaturesCantHaveMinusCounters { get; init; }
    public bool UnspentManaBecomesColorless { get; init; }
    public bool UnspentManaBecomesRed { get; init; }
    public bool SkipYourDrawStep { get; init; }
    public int? YourMaximumHandSize { get; init; }
    public int Vanishing { get; init; }
    public Engine.Mana.ManaCost? Impending { get; init; }
    public Engine.Mana.ManaCost? Morph { get; init; }
    public int ImpendingCount { get; init; }
    public int CopyGetsVanishingIfNone { get; init; }
    public Quantity? CastFromHandFreeUpTo { get; init; }
    public Condition? CastExiledWithThisIf { get; init; }
    /// <summary>For a preparation card: the script of its prepare spell (the card's second face).</summary>
    public CardScript? Prepare { get; init; }
    public int EquipDiscount { get; init; }
    public Condition? FreeFirstEquipIf { get; init; }
    public bool ManaOnlyForAbilitiesToo { get; init; }
    public bool ManaOnlyForAnyAbility { get; init; }
    public bool ManaOnlyForXCosts { get; init; }
    public ExtraCost? WardCost { get; init; }
    public ManaCost? WardCostOrMana { get; init; }
    public int MinimumBlockers { get; init; }
    public Quantity? OthersEnterWithCounters { get; init; }
    public CounterKind? OthersEnterCounterKind { get; init; }
    public int Cascade { get; init; }
    public Condition? CascadeIf { get; init; }
    public int EnterLife { get; init; }
    public bool OpponentsCantGainLife { get; init; }
    public int CardRulesClassLevel { get; init; }
    public bool DoublesCountersYouPut { get; init; }
    public ObjectFilter? DoublesCountersOnYour { get; init; }
    public ObjectFilter? DoublesCountersYouPutOnYour { get; init; }
    public CounterKind? DoublesCountersYouPutKind { get; init; }
    public bool DamageCantBePrevented { get; init; }
    public bool CombatDamageCantBePrevented { get; init; }
    public bool StationsWithToughness { get; init; }
    public bool YourCreatureSpellsCantBeCountered { get; init; }
    public bool YourEnchantmentSpellsCantBeCountered { get; init; }

    /// <summary>"Instant and sorcery spells you control have lifelink."</summary>
    public bool YourInstantSorcerySpellsHaveLifelink { get; init; }
    public ObjectFilter? YourSpellsHaveLifelink { get; init; }
    public Condition? AsCastCondition { get; init; }
    public Quantity? AsCastQuantity { get; init; }
    public ObjectFilter? CastSacrificeAny { get; init; }
    public ObjectFilter? CastExileFromHandAny { get; init; }
    public ObjectFilter? CastTapAny { get; init; }
    public bool SacrificeAnyNoReduction { get; init; }
    public bool CopyPerSacrificed { get; init; }
    public ObjectFilter? GraveyardCastFilter { get; init; }
    public ExtraCost? GraveyardCastExtra { get; init; }
    public Condition? GraveyardCastWhile { get; init; }
    public bool GraveyardCastRightFinality { get; init; }
    public bool CantBeCopied { get; init; }
    public ObjectFilter? EnterReveal { get; init; }
    public ObjectFilter? EnterUntappedIfControl { get; init; }
    public bool EnterAlsoChooseColor { get; init; }
    public ManaCost? Multikicker { get; init; }
    public ManaCost? Replicate { get; init; }
    public int ReplicateEnergy { get; init; }
    public ManaCost? Squad { get; init; }
    public ManaCost? Dash { get; init; }
    public ManaCost? Warp { get; init; }
    public ManaCost? Blitz { get; init; }
    public ExtraCost? BlitzExtra { get; init; }
    public bool BlitzFromGraveyard { get; init; }
    public ExtraCost? BestowExtra { get; init; }
    public bool BestowFromGraveyard { get; init; }
    public bool MutateFromGraveyard { get; init; }
    public bool WarpFromGraveyard { get; init; }
    public bool FirstSpellEachTurnFree { get; init; }

    /// <summary>"You may pay N {E} rather than pay the mana cost for permanent spells you cast" (0: no).</summary>
    public int PermanentSpellsForEnergy { get; init; }
    public SpellsForEnergyGrant? SpellsForEnergy { get; init; }
    public int OthersBloodthirst { get; init; }
    public ObjectFilter? OthersBloodthirstFilter { get; init; }
    public int SpellsForEvidence { get; init; }
    public (ObjectFilter Cards, ManaCost Cost)? GrantsWarp { get; init; }
    public (ObjectFilter Spells, ManaCost Cost)? GrantsWebSlinging { get; init; }
    public ManaCost? Sneak { get; init; }
    public (ObjectFilter Cards, ManaCost Cost)? GraveyardSneak { get; init; }
    public ManaCost? Splice { get; init; }
    public ExtraCost? SpliceExtraCost { get; init; }
    public ManaCost? Miracle { get; init; }
    public bool Storm { get; init; }
    public bool Undaunted { get; init; }
    public bool Delve { get; init; }
    public bool Conspire { get; init; }
    public bool Exert { get; init; }
    public bool PayXLife { get; init; }
    public int XCountersTimes { get; init; }
    public int ExtraXCountersIfXAtLeast { get; init; }
    public ExtraCost? FlashbackExtra { get; init; }
    public bool FlashbackExilesX { get; init; }
    public Quantity? FlashbackReduction { get; init; }
    public IReadOnlyList<CardScript>? Split { get; init; }
    public bool CantBeSacrificed { get; init; }
    public int CantCastDuringFirstTurns { get; init; }
    public bool GraveyardCastFinality { get; init; }
    public Condition? GraveyardCastIf { get; init; }
    public Engine.Abilities.Quantity? GraveyardCastMoreFor { get; init; }
    public ObjectFilter? GrantsRetraceInGraveyard { get; init; }
    public bool GrantsRetraceYourTurnOnly { get; init; }
    public int GraveyardLandsHaveDredge { get; init; }
    public ManaCost? Escalate { get; init; }
    public ExtraCost? EscalateExtra { get; init; }
    public bool Improvise { get; init; }
    public bool GiftTapped { get; init; }
    public bool GiftCard { get; init; }
    public bool GiftExtraTurn { get; init; }
    public bool AttackTaxPlayerOnly { get; init; }
    public ObjectFilter? AttackTaxFilter { get; init; }
    public bool AttackTaxPerCounter { get; init; }
    public bool EntersAsCopyUntilEndOfTurn { get; init; }
    public bool EntersAsCopyWithHaste { get; init; }
    public bool EntersAsCopyFromGraveyards { get; init; }
    public bool EntersAsCopyExilingTwo { get; init; }
    public bool EntersAsCopyKeepName { get; init; }
    public bool CopyAsTurnedFaceUp { get; init; }
    public bool EntersAsCopyIfEmbalmed { get; init; }
    public bool OpponentsMustAttackYouWithOne { get; init; }
    public bool BecomesDayAsItEnters { get; init; }
    public bool EnchantedPlayersCreaturesEnterTapped { get; init; }
    public bool NotesLifeAsItEnters { get; init; }
    public bool PreventsSpellDamageToYouAndOtherPermanents { get; init; }
    public bool ExilesOpponentsDying { get; init; }
    public bool CastExiledWithThisFree { get; init; }
    public bool CastExiledWithThisOncePerTurn { get; init; }
    public int? SpellDamageToOpponentsPlus { get; init; }
    public int? ZeroLifeTransformsInto { get; init; }
    public CounterKind? PlaysOwnExiledWithCounterKind { get; init; }
    public Condition? OthersEnterWithCountersIf { get; init; }
    public ExileAnyFromGraveyard? CastExileGraveyardAny { get; init; }
    public TriggeredAbility? PreventsDamageToSelfRemovingCounters { get; init; }
    public ExtraCost? MadnessExtra { get; init; }
    public bool OpponentsCantCastEvenManaValues { get; init; }
    /// <summary>"If you would roll one or more dice, instead roll that many dice plus one and ignore the lowest roll."</summary>
    public bool RollsExtraDie { get; init; }
    public PrecinctRules? Precincts { get; init; }
    public ApexRules? Apex { get; init; }
    /// <summary>"… and may spend mana as though it were mana of any color" to cast a spell through that permission ({C} stays colorless).</summary>
    public bool CastExiledWithThisAnyColor { get; init; }
    /// <summary>"During each player's turn, that player may [play cards] from among cards exiled with this", whoever owns them.</summary>
    public bool CastExiledWithThisEachPlayer { get; init; }
    /// <summary>"As this enters, roll X d6. It enters with a number of +1/+1 counters on it equal to the total of those results."</summary>
    public (int Die, Quantity Count)? EntersRollingCounters { get; init; }
    /// <summary>"If a [filter] you control would die, exile it instead."</summary>
    public ObjectFilter? ExilesYourDying { get; init; }
    /// <summary>"The first spell you cast from exile each turn has cascade."</summary>
    public bool FirstExileSpellEachTurnHasCascade { get; init; }
    /// <summary>"Room abilities of dungeons you own trigger an additional time."</summary>
    public bool RoomAbilitiesTriggerAgain { get; init; }
    /// <summary>"Each opponent can't venture into the dungeon more than once each turn."</summary>
    public bool OpponentsVentureOncePerTurn { get; init; }
    public ObjectFilter? OpponentsCantBlockWith { get; init; }
    public EntersMayPay? EntersMayPay { get; init; }
    public bool PlayersCantCastFromGraveyards { get; init; }
    public bool GraveyardCardAbilitiesCantBeActivated { get; init; }
    public bool DoublesOwnCombatDamageToPlayers { get; init; }
    public Condition? EntersAsCopyIf { get; init; }
    public bool CantBeAttackedWhileAttached { get; init; }
    public ObjectFilter? AsEntersExileFromGraveyard { get; init; }
    public int AsEntersExileCountersEach { get; init; }
    public bool AsEntersExileOneFromAnyGraveyard { get; init; }
    public bool AsEntersExileOneFromYourGraveyard { get; init; }
    public bool AsEntersExileAnyNumber { get; init; }
    public bool DamageHealsOtherDamage { get; init; }
    public int? EntersAsCopyPower { get; init; }
    public int? EntersAsCopyToughness { get; init; }
    public bool EntersAsCopyExileOriginal { get; init; }
    public bool EntersTappedAsCopy { get; init; }
    public IReadOnlyList<string>? EntersAsCopyAddSubtypes { get; init; }
    public CardType EntersAsCopyAddTypes { get; init; }
    public CardType? EntersAsCopySetTypes { get; init; }
    public IReadOnlyList<string>? EntersAsCopyAddKeywords { get; init; }
    public IReadOnlyList<AbilityDefinition>? EntersAsCopyAddAbilities { get; init; }
    public ObjectFilter? OthersEnterWithCountersFilter { get; init; }
    public bool OthersEnterAnyType { get; init; }
    public int? OthersEnterManaValueAbove { get; init; }
    public int OthersEnterCountersAbove { get; init; }
    public ObjectFilter? LibraryTopCastFilter { get; init; }
    public Condition? LibraryTopCastIf { get; init; }
    public ObjectFilter? LibraryTopPlay { get; init; }
    public ExtraCost? KickerExtra { get; init; }
    public ExtraCost? BuybackExtra { get; init; }
    public IReadOnlyList<Effect>? AsTransformsInto { get; init; }
    public bool WardLifeFromPower { get; init; }
    public bool PlayFromGraveyardOnYourTurn { get; init; }
    public bool PlayFromGraveyard { get; init; }
    public string? MeldsWith { get; init; }
    public IReadOnlyList<string>? NamedCardChoices { get; init; }
    public bool PayLifeForBlackMana { get; init; }
    public bool WinsDrawingFromEmptyLibrary { get; init; }
    public bool SkipsDrawingFromEmptyLibrary { get; init; }
    public int ExtraLandPlays { get; init; }
    public int EachPlayerExtraLandPlays { get; init; }
    public bool OpponentsCastAtSorcerySpeed { get; init; }
    public bool OpponentsCantCastDuringYourTurnWhileAttached { get; init; }
    public bool OpponentsCardsExiledWithVoidCounter { get; init; }
    public bool AttacksPlayersWhoAttackedYouDespiteDefender { get; init; }
    public bool InstantSorceryTriggersTwice { get; init; }
    public bool OpponentsGroundCantBlockSmall { get; init; }
    public bool CreatureTokensBecomeAngels { get; init; }
    public bool XIsSacrificeCount { get; init; }
    public bool DoublesDamageOfCreaturesEnteredThisTurn { get; init; }
    public bool OpponentsSkipExtraTurns { get; init; }
    public bool PlayersSkipExtraTurns { get; init; }
    public bool ExiledForExtraTurnInsteadOfGraveyard { get; init; }
    public ObjectFilter? UntapMatchingDuringOthersUntapSteps { get; init; }
    public (ObjectFilter Target, int Less)? EquipCostsLessIfTargets { get; init; }
    public bool NontokenCreaturesHaveRiot { get; init; }
    public string? OtherSubtypeHaveUnleash { get; init; }
    public string? OtherSubtypeHaveRiot { get; init; }
    public bool GraveyardNonlandHaveMayhem { get; init; }
    public bool CountersPerArtifactManaSpent { get; init; }
    public bool CountersPerTreasureManaSpent { get; init; }
    public bool DrawTriggersTwice { get; init; }
    public bool LifeGainTriggersTwice { get; init; }
    public bool OpponentsMillTwice { get; init; }
    public bool ExtraMutagenWithTokens { get; init; }
    public bool ExtraThopterWithArtifactTokens { get; init; }
    public bool PreventsDamageToYourOtherCreaturesForCounters { get; init; }
    public bool PreventsDamageToEquippedForCounters { get; init; }
    public bool PreventsDamageToSelfForCounters { get; init; }
    public Condition? PreventsDamageToSelfForCountersWhile { get; init; }
    public bool RedirectsYourDamageToEnchanted { get; init; }
    public bool DoublesEquippedDamage { get; init; }
    public bool DoublesOwnDamage { get; init; }
    public bool DoublesDamageToChosenPlayer { get; init; }
    public ObjectFilter? CantTransform { get; init; }
    public int? OpponentsCantCastManaValueAtMost { get; init; }
    public bool DoublesDamageToSelf { get; init; }
    public bool DoublesDamageToYou { get; init; }
    public ObjectFilter? OffBattlefieldMadness { get; init; }
    public bool PreventsDamageToSelfRemovingCounter { get; init; }
    public bool DoublesCombatDamageToEquipped { get; init; }
    public bool DoublesEquippedCombatDamage { get; init; }
    public ObjectFilter? CombatDamageToPlayersMillsInstead { get; init; }
    public bool YourCreaturesEnterAsCopies { get; init; }
    public bool ChosenNameCantBeCast { get; init; }
    public bool EnchantedPlayerOneSpellPerTurn { get; init; }
    public bool DoublesDamageToEnchantedPlayer { get; init; }
    public CounterKind? PreventDamageToYouAddCounter { get; init; }
    public bool ControlsOpponentsSearches { get; init; }
    public bool PlayersCantSearchLibraries { get; init; }
    public bool OpponentsCantMakeThemSearch { get; init; }
    public bool PreventsNoncombatDamageToYouAndOtherPermanents { get; init; }
    public bool OpponentsCantMakeYouDiscardOrSacrifice { get; init; }
    public ManaCost? SearchBanIgnoreCost { get; init; }
    public bool CastWhileSearchingLibrary { get; init; }
    public bool DoublesDamageOfYourCreaturesWithCounters { get; init; }
    public bool PlayLandsFromGraveyard { get; init; }
    public string? PlayLandsFromGraveyardOption { get; init; }
    public bool GraveyardInstantsAndSorceriesHaveFlashback { get; init; }
    public bool GraveyardBeamMeUpInMainPhase { get; init; }
    public IReadOnlyList<GraveyardFlashbackGrant>? GraveyardFlashbackGrants { get; init; }
    public bool SpellsCantBeCountered { get; init; }
    public bool AbilitiesCantBeCountered { get; init; }
    public bool YourSpellsHaveDelve { get; init; }
    public bool LoyaltyAtInstantSpeedIfEnteredThisTurn { get; init; }
    public bool UntapDuringOthersUntapSteps { get; init; }
    public bool UntapArtifactsDuringOthersUntapSteps { get; init; }
    public Condition? UntapCreaturesDuringOthersUntapStepsWhile { get; init; }
    public bool NoPlaneswalkerLoyaltyAbilities { get; init; }
    public bool UntapSelfDuringOthersUntapSteps { get; init; }
    public bool OpponentsCantCastDuringYourTurn { get; init; }
    public bool DefendingPlayerCantCastWhileAttacking { get; init; }
    public bool OpponentsCastOnlyFromHand { get; init; }
    public bool OpponentsCantCastChosenColor { get; init; }
    public bool OpponentsWhoAttackedYouCantCast { get; init; }
    public bool ChooseCardTypeSharedByExiled { get; init; }
    public bool LookAtOpponentsHandBeforeChoice { get; init; }
    public bool CopyChosenExiledWhenAttached { get; init; }
    public bool OpponentsLoseDoubleLifeDuringYourTurn { get; init; }
    public bool EquippedLooksAtLibraryTop { get; init; }
    public bool CantAttackPlayerAttackedThisTurn { get; init; }
    public GraveyardCastOncePerTurn? GraveyardCastOncePerTurn { get; init; }
    public bool CreaturePlusOneCountersPlusOne { get; init; }
    public ObjectFilter? PlusOneCountersPlusOneOn { get; init; }
    public ObjectFilter? EntersRemovingCountersFrom { get; init; }
    public bool LibraryTopSpellsForLife { get; init; }
    public bool TripleManaFromPermanents { get; init; }
    public bool DoubleManaFromPermanents { get; init; }
    public bool PlaysMilledCards { get; init; }
    public bool EveryNonbasicLandType { get; init; }
    public bool TripleManaFromBasicLands { get; init; }
    public bool PayLifeExilesLibraryInstead { get; init; }
    public bool AnyColorForYourCreatureAbilities { get; init; }
    public ObjectFilter? AnyColorForSpells { get; init; }
    public bool ExtraManaFromNonlandPermanents { get; init; }
    public bool ExtraManaFromLands { get; init; }
    public LandManaBonus? LandManaBonus { get; init; }
    public bool YourSpellsCantBeCountered { get; init; }
    public ObjectFilter? YourSpellsCantBeCounteredFilter { get; init; }
    public bool LibraryTopPlayAsThoughFlash { get; init; }
    public IReadOnlyList<string>? OthersEnterAddSubtypes { get; init; }
    public bool CirclesTwoColors { get; init; }
    public bool DoublesDamageOfChosenType { get; init; }
    public bool AllDamageWither { get; init; }
    public bool PlayersCantDraw { get; init; }
    public bool DrawsOneMoreWithOneOrFewerInHand { get; init; }
    public bool ExtraTriggersFromAttacking { get; init; }
    public string? ExtraTriggersFromAttackingOption { get; init; }
    public ManaCost? Overload { get; init; }
    public SpellAbility? Overloaded { get; init; }
    public ManaCost? Cleave { get; init; }
    public SpellAbility? Cleaved { get; init; }
    public bool CleaveIsAwaken { get; init; }
    public ManaCost? Madness { get; init; }
    public ManaCost? Spectacle { get; init; }
    public ManaCost? Ninjutsu { get; init; }
    public bool CommanderNinjutsu { get; init; }
    public string? MeldInto { get; init; }
    public int GraveyardArtifactsForLife { get; init; }
    public Condition? LibraryTopPlayIf { get; init; }
    public bool LibraryTopPlayCounter { get; init; }
    public bool LibraryTopPlayOncePerTurn { get; init; }
    public ExtraCost? LibraryTopExtraCost { get; init; }
    public bool LibraryTopCastHaste { get; init; }
    public IReadOnlyList<string>? EnterOptions { get; init; }
    public bool ReadAhead { get; init; }
    public bool CantAttackIfPowerAboveHandSize { get; init; }
    public ObjectFilter? CantAttackUnless { get; init; }
    public ObjectFilter? CantBeBlockedIfDefenderControls { get; init; }
    public IReadOnlyList<string>? ProtectionFromSubtypes { get; init; }
    public int? ProtectionFromManaValueAtLeast { get; init; }
    public int? MinX { get; init; }
    public ObjectFilter? GraveyardCardsHaveEncore { get; init; }
    public ObjectFilter? GraveyardCardsHaveUnearth { get; init; }
    public ManaCost? HandCreaturesHaveNinjutsu { get; init; }
    public HandCycling? HandCardsHaveCycling { get; init; }
    public IReadOnlyList<Keyword>? EquippedHasKeywordsOfExiled { get; init; }
    public bool CantSpendManaToCast { get; init; }
    public ManaCost? GraveyardUnearthCost { get; init; }
    public ObjectFilter? GraveyardEnterBonus { get; init; }
    public int Devour { get; init; }
    public int Amplify { get; init; }
    public ObjectFilter? DevourFilter { get; init; }
    public Condition? ExertIf { get; init; }
    public bool StartsIfNotStarting { get; init; }
    public CounterKind? StartsWithCounter { get; init; }
    public int StartsExile { get; init; }
    public ObjectFilter? EntersAsCopy { get; init; }
    public ManaType? XManaType { get; init; }
    public int ExtraTargetCost { get; init; }
    public ManaCost? ExtraTargetCostMana { get; init; }
    public bool OpponentsCantCastChosenName { get; init; }
    public bool OpponentsCantCastExiledName { get; init; }
    public bool PlayersCantCastExiledName { get; init; }
    public bool CantAttackUnlessDefenderPoisoned { get; init; }
    public bool SpendOnlyCreatureManaToCast { get; init; }
    public bool SpendOnlyBasicLandManaToCast { get; init; }
    public bool YouCantGetPoisonCounters { get; init; }
    public bool ExtraManaOfChosenColorFromLands { get; init; }
    public int OpponentsMaximumHandSizeReduction { get; init; }
    public bool NoncreatureSpellsWithChosenManaValueCantBeCast { get; init; }
    public int OpponentSpellsTargetingThisCostLife { get; init; }
    public bool YourSpellsCostLessPerTarget { get; init; }
    public bool OpponentSpellsCostMorePerTarget { get; init; }
    public bool SacrificeToSaveEnchanted { get; init; }
    public IReadOnlyList<DamageBonus>? DamageBonuses { get; init; }

    /// <summary>"If you would draw a card, draw two cards instead" (<c>"drawTwoInstead": true</c> or a condition).</summary>
    public bool DrawTwoInstead { get; init; }
    public int DrawTwoInsteadLoseLife { get; init; }
    public bool DrawRevealKindInstead { get; init; }
    public bool PlayersPlayWithTopCardRevealed { get; init; }
    public IReadOnlyList<Effect>? DrawInstead { get; init; }
    public bool DrawInsteadOptional { get; init; }
    public bool DrawInsteadEmptyLibraryOnly { get; init; }
    public bool DrawInsteadAnyPlayer { get; init; }
    public string? DrawInsteadText { get; init; }
    public Condition? DrawInsteadWhile { get; init; }
    public bool FirstDrawEachTurnFourInstead { get; init; }
    public Condition? DrawTwoInsteadWhile { get; init; }

    // Card-wide keys of boast, foretell, snow and their neighbors (see CardDefinition.Skald.cs).
    public bool YourCreaturesBoastTwice { get; init; }
    public int ForetellReduction { get; init; }
    public bool ForetellOnAnyTurn { get; init; }
    public int HandCardsHaveForetell { get; init; }
    public ObjectFilter? DoublesDamageOf { get; init; }
    public bool HalvesCountersOpponentsPut { get; init; }
    public bool NonlandPermanentCardsInGraveyardsAndLibrariesCantEnter { get; init; }
    public ObjectFilter? OpponentsPermanentsEnterTapped { get; init; }
    public int PreventsFromEachOpponentSource { get; init; }
    public CounterKind? OpponentsNontokenCreaturesExiledWithCounter { get; init; }
    public CounterKind? CastOpponentsExiledWithCounterSnow { get; init; }
    public (ObjectFilter Spells, ManaCost Cost)? SpellsAlternativeCost { get; init; }
    public Condition? GraveyardAlternativeCostIf { get; init; }
    public bool GraveyardAlternativeCostExile { get; init; }
    public int EntersAsCopyCreatureCounters { get; init; }
    public IReadOnlyList<string>? EntersAsCopyCreatureKeywords { get; init; }
    public bool EntersAsCopySnow { get; init; }
    public (string Name, string Text)? EntersEmblem { get; init; }
    public bool DyingCreaturesDontTrigger { get; init; }
    public IReadOnlyList<ObjectFilter>? SpellsThatCantBeCast { get; init; }
    public bool UncastNontokenCreaturesExiled { get; init; }
    public bool YouHaveProtectionFromChosenName { get; init; }
    public bool ExileHandInsteadOfMulligan { get; init; }
    public bool YouCantPlayLands { get; init; }
    public bool ProtectionDoesntRemoveAuras { get; init; }
    public Quantity? PreventsFromEachSourceToEquipped { get; init; }
    public int DamageCantReduceYourLifeBelow { get; init; }
    public int SpellsCostAtLeastWhileUntapped { get; init; }
    public int? Defense { get; init; }
    public bool OpponentsWhoAttackedCantCast { get; init; }
    public bool OpponentsWhoCastCantAttack { get; init; }
    public bool PreventsDamageToSelfWhileCountered { get; init; }
    public ObjectFilter? PreventsCombatDamageToSelfFrom { get; init; }
    public ObjectFilter? GraveyardCardsHaveScavenge { get; init; }
    public bool DamageBySelfCantBePrevented { get; init; }
    public ObjectFilter? EntersRevealingForCounters { get; init; }
    public IReadOnlyList<Effect>? LoseGameInstead { get; init; }
    public bool CombatDamageToSelfExilesLibrary { get; init; }
    public bool NontokenCreaturesEnterAsEnchanted { get; init; }
    public bool TapAnyNoReduction { get; init; }
    public bool MayLookAtCardsExiledWithThis { get; init; }
    public bool IgnoresOpponentsCreaturesHexproof { get; init; }
    public bool YouCastOnlyDuringYourTurn { get; init; }
    public bool PlayersHaveNoMaximumHandSize { get; init; }
    public int YourSpellsPerTurnLimit { get; init; }
    public int CantAttackUnlessDefenderGraveyard { get; init; }
    public bool FirstForetellEachTurnFree { get; init; }

    /// <summary>"…you may activate exhaust abilities as though they haven't been activated" (<c>"exhaustAsThoughNotActivated": true</c>).</summary>
    public bool ExhaustAsThoughNotActivated { get; init; }
    public bool ExtraTriggersFromArtifactOrCreatureEntering { get; init; }
    public bool ExtraTriggersFromTurningFaceUp { get; init; }
    public bool CreaturesEnterAttackingWhileAttacking { get; init; }
    public bool OtherCreaturesWithCountersSurviveDestruction { get; init; }
    public bool EntersAsCopyNotLegendary { get; init; }
    public Quantity? EntersAsCopyPowerToughnessFrom { get; init; }
    public bool EntersAsCopyLegendary { get; init; }
    public bool EntersAsCopyWithItsCounters { get; init; }
    public bool EntersAsCopyExtraCounter { get; init; }
    public CounterKind? CountersPlusOneKind { get; init; }
    public bool CountersPlusOneAnyKind { get; init; }

    /// <summary>"Saddles Mounts and crews Vehicles as though its power were N greater" / "using its toughness rather than its power".</summary>
    public int CrewPowerBonus { get; init; }
    public bool CrewsWithToughness { get; init; }
    public bool CrewsAndStationsTripled { get; init; }
    public IReadOnlyList<DamageToYouReduction>? DamageToYouReductions { get; init; }

    /// <summary>Applies the card-wide rules of this script to a definition.</summary>
    public CardDefinition ApplyTo(CardDefinition d) => d with
    {
        CantBeCountered = d.CantBeCountered || CantBeCountered,
        CantBeCounteredIfXAtLeast = CantBeCounteredIfXAtLeast ?? d.CantBeCounteredIfXAtLeast,
        GivesControllerHexproof = GivesControllerHexproof,
        GivesControllerShroud = GivesControllerShroud || d.GivesControllerShroud,
        IgnoresOpponentsHexproof = IgnoresOpponentsHexproof || d.IgnoresOpponentsHexproof,
        RevealsFirstDrawEachTurn = RevealsFirstDrawEachTurn || d.RevealsFirstDrawEachTurn,
        GivesControllerHexproofWhile = GivesControllerHexproofWhile,
        HexproofFromColors = HexproofFrom.Count > 0 ? HexproofFrom : d.HexproofFromColors,
        PlayersCantGainLife = PlayersCantGainLife,
        AdditionalVotes = AdditionalVotes,
        Kicker = Kicker ?? d.Kicker,
        Flashback = Flashback ?? d.Flashback,
        WardMana = WardMana ?? d.WardMana,
        WardLife = WardLife > 0 ? WardLife : d.WardLife,
        AdditionalCost = AdditionalCost ?? d.AdditionalCost,
        OptionalAdditionalCost = OptionalAdditionalCost ?? d.OptionalAdditionalCost,
        Entwine = Entwine ?? d.Entwine,
        MaxX = MaxX ?? d.MaxX,
        Companion = Companion ?? d.Companion,
        CreatureTypeChoices = CreatureTypeChoices ?? d.CreatureTypeChoices,
        SpellsHaveConvoke = SpellsHaveConvoke ?? d.SpellsHaveConvoke,
        CreatureSpellsHaveEmerge = CreatureSpellsHaveEmerge || d.CreatureSpellsHaveEmerge,
        SpellsHaveConspire = SpellsHaveConspire ?? d.SpellsHaveConspire,
        SpellsHaveCasualty = SpellsHaveCasualty ?? d.SpellsHaveCasualty,
        SpellsHaveCasualtyN = SpellsHaveCasualty is not null ? SpellsHaveCasualtyN : d.SpellsHaveCasualtyN,
        SpellsFromHandGainEvoke = SpellsFromHandGainEvoke ?? d.SpellsFromHandGainEvoke,
        GrantedEvokeCost = GrantedEvokeCost ?? d.GrantedEvokeCost,
        SelfCostReduction = CostReduction ?? d.SelfCostReduction,
        AttacksEachCombat = d.AttacksEachCombat || AttacksEachCombat,
        AttacksMostLifeOpponentUnlessYouControl = AttacksMostLifeOpponentUnlessYouControl ?? d.AttacksMostLifeOpponentUnlessYouControl,
        DoesntUntap = DoesntUntap,
        MayNotUntap = MayNotUntap || d.MayNotUntap,
        EntersWithXCounters = EntersWithXCounters || XCountersTimes > 0 || d.EntersWithXCounters,
        PowerFrom = PowerFrom ?? d.PowerFrom,
        ToughnessFrom = ToughnessFrom ?? d.ToughnessFrom,
        CantBeBlockedBy = CantBeBlockedBy ?? d.CantBeBlockedBy,
        Replaces = d.Replaces | Replaces,
        ExtraRules = d.ExtraRules | ExtraRules,
        EntersWithCountersIf = EntersWithCountersIf ?? d.EntersWithCountersIf,
        EntersWithMoreCounters = EntersWithMoreCounters ?? d.EntersWithMoreCounters,
        EntersWithIf = EntersWithIf ?? d.EntersWithIf,
        Offering = Offering ?? d.Offering,
        CountersRemainExceptHandOrLibrary = CountersRemainExceptHandOrLibrary || d.CountersRemainExceptHandOrLibrary,
        OntoBattlefieldIfOpponentMakesYouDiscard = OntoBattlefieldIfOpponentMakesYouDiscard,
        TopOfLibraryIfOpponentMakesYouDiscard = TopOfLibraryIfOpponentMakesYouDiscard,
        LibraryBottomInsteadOfDying = LibraryBottomInsteadOfDying,
        TapForMana = TapForMana ?? d.TapForMana,
        ManaAmount = ManaAmount,
        ManaAmountFrom = ManaAmountFrom,
        ManaFromChosenColor = ManaFromChosenColor,
        ManaAlsoChosenColor = ManaAlsoChosenColor,
        EnchantedLandExtraGreen = EnchantedLandExtraGreen,
        YourForestsExtraGreen = YourForestsExtraGreen,
        YourLandsExtraGreen = YourLandsExtraGreen,
        YourLandsExtraAnyColorWhileMonarch = YourLandsExtraAnyColorWhileMonarch,
        PreventAllButOneToYourOthers = PreventAllButOneToYourOthers,
        PreventAllButOneToYouAnd = PreventAllButOneToYouAnd,
        YourCreaturesExploreTwice = YourCreaturesExploreTwice,
        YourSwampsExtraBlack = YourSwampsExtraBlack,
        UnlockCostsLess = UnlockCostsLess,
        CreatureOffBattlefield = CreatureOffBattlefield,
        YourDyingTriggersExtra = YourDyingTriggersExtra,
        OpponentsDrawAtMostOne = OpponentsDrawAtMostOne,
        AttackCostReturn = AttackCostReturn,
        CantBeBlockedUnlessAllBlock = CantBeBlockedUnlessAllBlock,
        PlayersDrawAtMostOne = PlayersDrawAtMostOne,
        YourCreaturesAreEveryType = YourCreaturesAreEveryType,
        CreatureSpellsGainOffspring = CreatureSpellsGainOffspring,
        FirstTreasureSpellHasCascade = FirstTreasureSpellHasCascade,
        FirstSpellEachTurnHasCascade = FirstSpellEachTurnHasCascade,
        ChosenColorExcept = ChosenColorExcept,
        ChoosableCardTypes = ChoosableCardTypes,
        ChooseCardTypeSharedByExiled = ChooseCardTypeSharedByExiled || d.ChooseCardTypeSharedByExiled,
        LookAtOpponentsHandBeforeChoice = LookAtOpponentsHandBeforeChoice || d.LookAtOpponentsHandBeforeChoice,
        CopyChosenExiledWhenAttached = CopyChosenExiledWhenAttached || d.CopyChosenExiledWhenAttached,
        OpponentsLoseDoubleLifeDuringYourTurn = OpponentsLoseDoubleLifeDuringYourTurn || d.OpponentsLoseDoubleLifeDuringYourTurn,
        EquippedLooksAtLibraryTop = EquippedLooksAtLibraryTop || d.EquippedLooksAtLibraryTop,
        ChooseOnEnter = ChooseOnEnter,
        EnterNumberRange = EnterNumberRange ?? d.EnterNumberRange,
        EscapesWithCounterChoice = EscapesWithCounterChoice ?? d.EscapesWithCounterChoice,
        NotLegendaryIfToken = NotLegendaryIfToken || d.NotLegendaryIfToken,
        ModularCountersPlusOne = ModularCountersPlusOne || d.ModularCountersPlusOne,
        EnterCounterOn = EnterCounterOn,
        EnterCounterKind = EnterCounterKind,
        CountersPerChosenType = CountersPerChosenType,
        EntersWithCountersFrom = EntersWithCountersFrom ?? d.EntersWithCountersFrom,
        AsTurnedFaceUpCounters = AsTurnedFaceUpCounters ?? d.AsTurnedFaceUpCounters,
        TurnFaceUpReduction = TurnFaceUpReduction ?? d.TurnFaceUpReduction,
        HexproofFromTypes = HexproofFromTypes,
        ProtectionFromChosenCardType = ProtectionFromChosenCardType,
        AdditionalCostOptions = AdditionalCostOptions,
        AlternativeCost = AlternativeCost,
        FlashExtraCost = FlashExtraCost,
        SacrificeAtCleanupIfFlashed = SacrificeAtCleanupIfFlashed,
        WinInsteadOfEmptyLibraryDraw = WinInsteadOfEmptyLibraryDraw,
        FlashExtraCostExtra = FlashExtraCostExtra ?? d.FlashExtraCostExtra,
        CostIncreaseIfTargets = CostIncreaseIfTargets != 0 ? CostIncreaseIfTargets : d.CostIncreaseIfTargets,
        CostIncreaseIfTargetsFilter = CostIncreaseIfTargetsFilter ?? d.CostIncreaseIfTargetsFilter,
        CastSpellsFree = CastSpellsFree ?? d.CastSpellsFree,
        BlocksAsThoughReach = BlocksAsThoughReach ?? d.BlocksAsThoughReach,
        MayRevealFromHand = MayRevealFromHand ?? d.MayRevealFromHand,
        AttachOnlyTo = AttachOnlyTo ?? d.AttachOnlyTo,
        DashCostsLess = DashCostsLess != 0 ? DashCostsLess : d.DashCostsLess,
        Tribute = Tribute != 0 ? Tribute : d.Tribute,
        EnchantedAttackOrBlockCost = EnchantedAttackOrBlockCost > 0 ? EnchantedAttackOrBlockCost : d.EnchantedAttackOrBlockCost,
        AttackOrBlockCost = AttackOrBlockCost > 0 ? AttackOrBlockCost : d.AttackOrBlockCost,
        StartsOnBattlefieldFromOpeningHand = StartsOnBattlefield,
        OpeningHandRevealFirstUpkeep = OpeningHandReveal ?? d.OpeningHandRevealFirstUpkeep,
        WebSlingingCountersFromReturned = WebSlingingCountersFromReturned,
        ManaRider = ManaRider,
        ManaOnlyFor = ManaOnlyFor,
        EntersWithCounterKind = EntersWithCounterKind,
        GraveyardCastCost = GraveyardCastCost,
        GraveyardAlternativeCost = GraveyardAlternativeCost,
        ExtraManaOptions = ExtraMana ?? d.ExtraManaOptions,
        Gift = Gift,
        FlashIf = FlashIf,
        FlashIfTargets = FlashIfTargets ?? d.FlashIfTargets,
        AttackTax = AttackTax,
        AttackTaxFrom = AttackTaxFrom,
        AttackTaxIf = AttackTaxIf,
        BlockTax = BlockTax ?? d.BlockTax,
        BlockTaxIf = BlockTaxIf ?? d.BlockTaxIf,
        CantBeTargetedBy = CantBeTargetedBy ?? d.CantBeTargetedBy,
        CantBeTargetedByOnlyOpponentsAbilities = CantBeTargetedByOnlyOpponentsAbilities || d.CantBeTargetedByOnlyOpponentsAbilities,
        CantBeTargetedByOnlySpells = CantBeTargetedByOnlySpells || d.CantBeTargetedByOnlySpells,
        CantBeTargetedByOnlyOpponents = CantBeTargetedByOnlyOpponents || d.CantBeTargetedByOnlyOpponents,
        CounterBecomesExileAndPlay = CounterBecomesExileAndPlay || d.CounterBecomesExileAndPlay,
        PreventsDamageToSelfSourceControllerDraws = PreventsDamageToSelfSourceControllerDraws || d.PreventsDamageToSelfSourceControllerDraws,
        CastFromExileItself = CastFromExileItself || d.CastFromExileItself,
        CantBeCounteredIf = CantBeCounteredIf ?? d.CantBeCounteredIf,
        AdditionalLandPlayIf = AdditionalLandPlayIf,
        EntersTappedUnless = EntersTappedUnless,
        EntersPrepared = EntersPrepared || d.EntersPrepared,
        ExtraProwess = ExtraProwess,
        CastOnlyIf = CastOnlyIf ?? d.CastOnlyIf,
        EnteringArtifactsAndCreaturesDontTrigger = EnteringArtifactsAndCreaturesDontTrigger,
        EnteringCreaturesDontTrigger = EnteringCreaturesDontTrigger,
        AllExiledInsteadOfGraveyard = AllExiledInsteadOfGraveyard,
        ExiledInsteadOfGraveyard = ExiledInsteadOfGraveyard,
        LoyaltyAbilitiesCostExtra = LoyaltyAbilitiesCostExtra,
        YourInstantsAndSorceriesHaveSplitSecond = YourInstantsAndSorceriesHaveSplitSecond,
        SplitSecondIfKicked = SplitSecondIfKicked,
        NoSpellsOrAbilitiesDuringCombat = NoSpellsOrAbilitiesDuringCombat,
        YourPlaneswalkersSurviveZeroLoyalty = YourPlaneswalkersSurviveZeroLoyalty,
        ArtifactTokensBecomeDragons = ArtifactTokensBecomeDragons,
        ClueFoodTreasureEach = ClueFoodTreasureEach,
        TokensPlusThatManySquirrels = TokensPlusThatManySquirrels,
        FirstTokensCopyEquipped = FirstTokensCopyEquipped,
        FirstTokensCopyChosenCreatureOnYourTurn = FirstTokensCopyChosenCreatureOnYourTurn,
        FirstTokensCopyEnchanted = FirstTokensCopyEnchanted,
        ProliferateTwice = ProliferateTwice,
        PreventCombatDamageToYourAttackers = PreventCombatDamageToYourAttackers,
        YourCreaturesActivateAsThoughHaste = YourCreaturesActivateAsThoughHaste,
        EverythingIsChosenColor = EverythingIsChosenColor,
        EverythingIsColorless = EverythingIsColorless,
        PlayersSpendManaAsAnyColor = PlayersSpendManaAsAnyColor,
        ExtraEnergy = ExtraEnergy || d.ExtraEnergy,
        DoubleEnergy = DoubleEnergy || d.DoubleEnergy,
        SpellsHaveDemonstrate = SpellsHaveDemonstrate ?? d.SpellsHaveDemonstrate,
        LandsTappedProduceBlackInstead = LandsTappedProduceBlackInstead,
        LandsTappedForTwoProduceColorless = LandsTappedForTwoProduceColorless,
        AllCreaturesBlockIfAble = AllCreaturesBlockIfAble,
        AttackingPlayerChoosesBlocks = AttackingPlayerChoosesBlocks,
        CastExiledWithThis = CastExiledWithThis,
        CastExiledWithThisYourTurn = CastExiledWithThisYourTurn,
        CastExiledWithThisEachPlayerNotOwned = CastExiledWithThisEachPlayerNotOwned,
        CastExiledWithThisAnyMana = CastExiledWithThisAnyMana,
        Emerge = Emerge ?? d.Emerge,
        EmergeFromArtifact = EmergeFromArtifact || d.EmergeFromArtifact,
        Prowl = Prowl ?? d.Prowl,
        OneAttackerAgainstYouWhile = OneAttackerAgainstYouWhile ?? d.OneAttackerAgainstYouWhile,
        SacrificeAnyReductionEach = SacrificeAnyReductionEach != 1 ? SacrificeAnyReductionEach : d.SacrificeAnyReductionEach,
        ProwlGrantedTo = ProwlGrantedTo ?? d.ProwlGrantedTo,
        GrantedProwlCost = GrantedProwlCost ?? d.GrantedProwlCost,
        OthersEnterWithCounterKindsOfThis = OthersEnterWithCounterKindsOfThis ?? d.OthersEnterWithCounterKindsOfThis,
        EntersDiscardingForKeywordCounters = EntersDiscardingForKeywordCounters ?? d.EntersDiscardingForKeywordCounters,
        CastExiledWithThisFinality = CastExiledWithThisFinality,
        CastExiledWithThisExtra = CastExiledWithThisExtra,
        CastExiledWithThisPlay = CastExiledWithThisPlay,
        CastExiledWithThisAnyOwner = CastExiledWithThisAnyOwner,
        CastExiledWithThisOneSpellPerTurn = CastExiledWithThisOneSpellPerTurn,
        CastExiledWithThisWhile = CastExiledWithThisWhile,
        ArtifactsAndLandsEnterTapped = ArtifactsAndLandsEnterTapped,
        NonbasicLandsEnterTapped = NonbasicLandsEnterTapped,
        OpponentsNonbasicLandsEnterTapped = OpponentsNonbasicLandsEnterTapped,
        OpponentsArtifactsAndCreaturesEnterTapped = OpponentsArtifactsAndCreaturesEnterTapped,
        OpponentsArtifactsEnterTapped = OpponentsArtifactsEnterTapped,
        GraveyardCardsCantBeTargeted = GraveyardCardsCantBeTargeted,
        DoublesEveryonesTokens = DoublesEveryonesTokens,
        RedNoncombatDamageAtLeastPower = RedNoncombatDamageAtLeastPower,
        ScryBeforeExplore = ScryBeforeExplore,
        DrawBeforeConnive = DrawBeforeConnive,
        PowerUpExtraActivation = PowerUpExtraActivation,
        FreeFirstPowerUp = FreeFirstPowerUp,
        TriplesYourCreatureTokens = TriplesYourCreatureTokens,
        DoublesPlusOneCountersOnAnyCreature = DoublesPlusOneCountersOnAnyCreature,
        TriplesDamageOfYourSources = TriplesDamageOfYourSources,
        DoublesDamageOfYourSources = DoublesDamageOfYourSources,
        DoublesAllDamage = DoublesAllDamage || d.DoublesAllDamage,
        DoublesDamageToOpponents = DoublesDamageToOpponents || DoublesDamageToOpponentsPermanents,
        SurveilExtraCards = SurveilExtraCards,
        PlaySurveilledForLife = PlaySurveilledForLife,
        DoublesDamageToOpponentsPermanents = DoublesDamageToOpponentsPermanents,
        PreventsHalfDamageToYou = PreventsHalfDamageToYou,
        DamageToYouAsInfectAtZeroLife = DamageToYouAsInfectAtZeroLife,
        CreaturesDontUntap = CreaturesDontUntap,
        UntapAtMostOneNonbasicLand = UntapAtMostOneNonbasicLand,
        UntapAtMostOneCreature = UntapAtMostOneCreature,
        NoncombatDamageToOpponentsCreaturesAsMinusCounters = NoncombatDamageToOpponentsCreaturesAsMinusCounters || d.NoncombatDamageToOpponentsCreaturesAsMinusCounters,
        YourCreaturesMinusCountersMinusOne = YourCreaturesMinusCountersMinusOne || d.YourCreaturesMinusCountersMinusOne,
        OpponentsSearchTopOnly = OpponentsSearchTopOnly != 0 ? OpponentsSearchTopOnly : d.OpponentsSearchTopOnly,
        FreeCyclingWithHandSize = FreeCyclingWithHandSize != 0 ? FreeCyclingWithHandSize : d.FreeCyclingWithHandSize,
        NoCountersOnPlayersOrMostPermanents = NoCountersOnPlayersOrMostPermanents || d.NoCountersOnPlayersOrMostPermanents,
        EnchantedPlayerOnlyManaAndLoyaltyAbilities = EnchantedPlayerOnlyManaAndLoyaltyAbilities || d.EnchantedPlayerOnlyManaAndLoyaltyAbilities,
        YourCyclingCardsExiledUnlessCycled = YourCyclingCardsExiledUnlessCycled || d.YourCyclingCardsExiledUnlessCycled,
        CastFromGraveyardMatching = CastFromGraveyardMatching ?? d.CastFromGraveyardMatching,
        UntapAtMost = UntapAtMost != 0 ? UntapAtMost : d.UntapAtMost,
        UntapAtMostWhileUntapped = UntapAtMostWhileUntapped || d.UntapAtMostWhileUntapped,
        OpponentsUntapAtMost = OpponentsUntapAtMost != 0 ? OpponentsUntapAtMost : d.OpponentsUntapAtMost,
        YourMaximumHandSizeFrom = YourMaximumHandSizeFrom ?? d.YourMaximumHandSizeFrom,
        CountersPlusOneByAnyone = CountersPlusOneByAnyone || d.CountersPlusOneByAnyone,
        YourPlayerCountersPlusOne = YourPlayerCountersPlusOne || d.YourPlayerCountersPlusOne,
        CreatureCardsInGraveyardsAndLibrariesCantEnter = CreatureCardsInGraveyardsAndLibrariesCantEnter,
        PlayersCantCastFromGraveyardsOrLibraries = PlayersCantCastFromGraveyardsOrLibraries,
        OneNonartifactSpellEachTurn = OneNonartifactSpellEachTurn,
        ExtraGreenWhenYouTapCreatureForMana = ExtraGreenWhenYouTapCreatureForMana,
        FreeUpToTimeCountersOncePerTurn = FreeUpToTimeCountersOncePerTurn,
        YourCreaturesCantHaveMinusCounters = YourCreaturesCantHaveMinusCounters,
        UnspentManaBecomesColorless = UnspentManaBecomesColorless,
        UnspentManaBecomesRed = UnspentManaBecomesRed,
        SkipYourDrawStep = SkipYourDrawStep,
        YourMaximumHandSize = YourMaximumHandSize ?? d.YourMaximumHandSize,
        Vanishing = Vanishing > 0 ? Vanishing : d.Vanishing,
        Impending = Impending ?? d.Impending,
        Morph = Morph ?? d.Morph,
        ImpendingCount = Impending is not null ? ImpendingCount : d.ImpendingCount,
        CopyGetsVanishingIfNone = CopyGetsVanishingIfNone,
        CastFromHandFreeUpTo = CastFromHandFreeUpTo ?? d.CastFromHandFreeUpTo,
        CastExiledWithThisIf = CastExiledWithThisIf ?? d.CastExiledWithThisIf,
        EquipDiscount = EquipDiscount,
        FreeFirstEquipIf = FreeFirstEquipIf,
        ManaOnlyForAbilitiesToo = ManaOnlyForAbilitiesToo,
        ManaOnlyForAnyAbility = ManaOnlyForAnyAbility,
        ManaOnlyForXCosts = ManaOnlyForXCosts,
        WardCost = WardCost ?? d.WardCost,
        WardCostOrMana = WardCostOrMana ?? d.WardCostOrMana,
        MinimumBlockers = MinimumBlockers,
        OthersEnterWithCounters = OthersEnterWithCounters,
        OthersEnterCounterKind = OthersEnterCounterKind,
        Cascade = Cascade > 0 ? Cascade : d.Cascade,
        CascadeIf = CascadeIf ?? d.CascadeIf,
        EnterLife = EnterLife,
        OpponentsCantGainLife = OpponentsCantGainLife,
        CardRulesClassLevel = CardRulesClassLevel,
        DoublesCountersYouPut = DoublesCountersYouPut,
        DoublesCountersOnYour = DoublesCountersOnYour,
        DoublesCountersYouPutOnYour = DoublesCountersYouPutOnYour,
        DoublesCountersYouPutKind = DoublesCountersYouPutKind,
        DamageCantBePrevented = DamageCantBePrevented,
        CombatDamageCantBePrevented = CombatDamageCantBePrevented || d.CombatDamageCantBePrevented,
        StationsWithToughness = StationsWithToughness || d.StationsWithToughness,
        YourCreatureSpellsCantBeCountered = YourCreatureSpellsCantBeCountered || d.YourCreatureSpellsCantBeCountered,
        YourEnchantmentSpellsCantBeCountered = YourEnchantmentSpellsCantBeCountered || d.YourEnchantmentSpellsCantBeCountered,
        YourInstantSorcerySpellsHaveLifelink = YourInstantSorcerySpellsHaveLifelink || d.YourInstantSorcerySpellsHaveLifelink,
        YourSpellsHaveLifelink = YourSpellsHaveLifelink ?? d.YourSpellsHaveLifelink,
        AsCastCondition = AsCastCondition ?? d.AsCastCondition,
        AsCastQuantity = AsCastQuantity ?? d.AsCastQuantity,
        CastSacrificeAny = CastSacrificeAny ?? d.CastSacrificeAny,
        CastExileFromHandAny = CastExileFromHandAny ?? d.CastExileFromHandAny,
        CastTapAny = CastTapAny ?? d.CastTapAny,
        SacrificeAnyNoReduction = SacrificeAnyNoReduction,
        CopyPerSacrificed = CopyPerSacrificed,
        GraveyardCastFilter = GraveyardCastFilter ?? d.GraveyardCastFilter,
        GraveyardCastRightFinality = GraveyardCastRightFinality || d.GraveyardCastRightFinality,
        GraveyardCastExtra = GraveyardCastExtra ?? d.GraveyardCastExtra,
        GraveyardCastWhile = GraveyardCastWhile ?? d.GraveyardCastWhile,
        CantBeCopied = CantBeCopied,
        EnterRevealFilter = EnterReveal ?? d.EnterRevealFilter,
        EnterUntappedIfControl = EnterUntappedIfControl ?? d.EnterUntappedIfControl,
        EnterAlsoChooseColor = EnterAlsoChooseColor || d.EnterAlsoChooseColor,
        Multikicker = Multikicker ?? d.Multikicker,
        Replicate = Replicate ?? d.Replicate,
        ReplicateEnergy = ReplicateEnergy > 0 ? ReplicateEnergy : d.ReplicateEnergy,
        Squad = Squad ?? d.Squad,
        Dash = Dash ?? d.Dash,
        Warp = Warp ?? d.Warp,
        Blitz = Blitz ?? d.Blitz,
        BlitzExtra = BlitzExtra ?? d.BlitzExtra,
        BlitzFromGraveyard = BlitzFromGraveyard || d.BlitzFromGraveyard,
        BestowExtra = BestowExtra ?? d.BestowExtra,
        BestowFromGraveyard = BestowFromGraveyard || d.BestowFromGraveyard,
        MutateFromGraveyard = MutateFromGraveyard || d.MutateFromGraveyard,
        WarpFromGraveyard = WarpFromGraveyard || d.WarpFromGraveyard,
        FirstSpellEachTurnFree = FirstSpellEachTurnFree || d.FirstSpellEachTurnFree,
        PermanentSpellsForEnergy = PermanentSpellsForEnergy > 0 ? PermanentSpellsForEnergy : d.PermanentSpellsForEnergy,
        SpellsForEnergy = SpellsForEnergy ?? d.SpellsForEnergy,
        OthersBloodthirst = OthersBloodthirst > 0 ? OthersBloodthirst : d.OthersBloodthirst,
        OthersBloodthirstFilter = OthersBloodthirstFilter ?? d.OthersBloodthirstFilter,
        SpellsForEvidence = SpellsForEvidence > 0 ? SpellsForEvidence : d.SpellsForEvidence,
        GrantsWarp = GrantsWarp ?? d.GrantsWarp,
        GrantsWebSlinging = GrantsWebSlinging ?? d.GrantsWebSlinging,
        Sneak = Sneak ?? d.Sneak,
        GraveyardSneak = GraveyardSneak ?? d.GraveyardSneak,
        Splice = Splice ?? d.Splice,
        SpliceExtraCost = SpliceExtraCost ?? d.SpliceExtraCost,
        Miracle = Miracle ?? d.Miracle,
        Storm = Storm || d.Storm,
        Undaunted = Undaunted || d.Undaunted,
        Delve = Delve || d.Delve,
        Conspire = Conspire || d.Conspire,
        Exert = Exert || d.Exert,
        PayXLife = PayXLife || d.PayXLife,
        XCountersMultiplier = XCountersTimes > 0 ? XCountersTimes : d.XCountersMultiplier,
        ExtraXCountersIfXAtLeast = ExtraXCountersIfXAtLeast > 0 ? ExtraXCountersIfXAtLeast : d.ExtraXCountersIfXAtLeast,
        FlashbackExtra = FlashbackExtra ?? d.FlashbackExtra,
        FlashbackExilesX = FlashbackExilesX || d.FlashbackExilesX,
        FlashbackReduction = FlashbackReduction ?? d.FlashbackReduction,
        CantBeSacrificed = CantBeSacrificed || d.CantBeSacrificed,
        CantCastDuringFirstTurns = CantCastDuringFirstTurns > 0 ? CantCastDuringFirstTurns : d.CantCastDuringFirstTurns,
        GraveyardCastIf = GraveyardCastIf ?? d.GraveyardCastIf,
        GraveyardCastMoreFor = GraveyardCastMoreFor ?? d.GraveyardCastMoreFor,
        GrantsRetraceInGraveyard = GrantsRetraceInGraveyard ?? d.GrantsRetraceInGraveyard,
        GrantsRetraceYourTurnOnly = GrantsRetraceYourTurnOnly || d.GrantsRetraceYourTurnOnly,
        GraveyardLandsHaveDredge = GraveyardLandsHaveDredge > 0 ? GraveyardLandsHaveDredge : d.GraveyardLandsHaveDredge,
        GraveyardCastFinality = GraveyardCastFinality || d.GraveyardCastFinality,
        Escalate = Escalate ?? d.Escalate,
        EscalateExtra = EscalateExtra ?? d.EscalateExtra,
        Improvise = Improvise || d.Improvise,
        GiftCard = GiftCard || d.GiftCard,
        GiftExtraTurn = GiftExtraTurn || d.GiftExtraTurn,
        GiftTapped = GiftTapped || d.GiftTapped,
        AttackTaxPlayerOnly = AttackTaxPlayerOnly || d.AttackTaxPlayerOnly,
        AttackTaxFilter = AttackTaxFilter ?? d.AttackTaxFilter,
        AttackTaxPerCounter = AttackTaxPerCounter || d.AttackTaxPerCounter,
        EntersAsCopyUntilEndOfTurn = EntersAsCopyUntilEndOfTurn || d.EntersAsCopyUntilEndOfTurn,
        EntersAsCopyWithHaste = EntersAsCopyWithHaste || d.EntersAsCopyWithHaste,
        EntersAsCopyFromGraveyards = EntersAsCopyFromGraveyards || d.EntersAsCopyFromGraveyards,
        EntersAsCopyExilingTwo = EntersAsCopyExilingTwo || d.EntersAsCopyExilingTwo,
        EntersAsCopyKeepName = EntersAsCopyKeepName || d.EntersAsCopyKeepName,
        CopyAsTurnedFaceUp = CopyAsTurnedFaceUp || d.CopyAsTurnedFaceUp,
        EntersAsCopyIfEmbalmed = EntersAsCopyIfEmbalmed || d.EntersAsCopyIfEmbalmed,
        OpponentsMustAttackYouWithOne = OpponentsMustAttackYouWithOne || d.OpponentsMustAttackYouWithOne,
        BecomesDayAsItEnters = BecomesDayAsItEnters || d.BecomesDayAsItEnters,
        EnchantedPlayersCreaturesEnterTapped = EnchantedPlayersCreaturesEnterTapped || d.EnchantedPlayersCreaturesEnterTapped,
        NotesLifeAsItEnters = NotesLifeAsItEnters || d.NotesLifeAsItEnters,
        PreventsSpellDamageToYouAndOtherPermanents = PreventsSpellDamageToYouAndOtherPermanents || d.PreventsSpellDamageToYouAndOtherPermanents,
        ExilesOpponentsDying = ExilesOpponentsDying || d.ExilesOpponentsDying,
        CastExiledWithThisFree = CastExiledWithThisFree || d.CastExiledWithThisFree,
        CastExiledWithThisOncePerTurn = CastExiledWithThisOncePerTurn || d.CastExiledWithThisOncePerTurn,
        SpellDamageToOpponentsPlus = SpellDamageToOpponentsPlus ?? d.SpellDamageToOpponentsPlus,
        ZeroLifeTransformsInto = ZeroLifeTransformsInto ?? d.ZeroLifeTransformsInto,
        PlaysOwnExiledWithCounterKind = PlaysOwnExiledWithCounterKind ?? d.PlaysOwnExiledWithCounterKind,
        OthersEnterWithCountersIf = OthersEnterWithCountersIf ?? d.OthersEnterWithCountersIf,
        CastExileGraveyardAny = CastExileGraveyardAny ?? d.CastExileGraveyardAny,
        PreventsDamageToSelfRemovingCounters = PreventsDamageToSelfRemovingCounters ?? d.PreventsDamageToSelfRemovingCounters,
        MadnessExtra = MadnessExtra ?? d.MadnessExtra,
        OpponentsCantCastEvenManaValues = OpponentsCantCastEvenManaValues || d.OpponentsCantCastEvenManaValues,
        RollsExtraDie = RollsExtraDie || d.RollsExtraDie,
        Precincts = Precincts ?? d.Precincts,
        Apex = Apex ?? d.Apex,
        CastExiledWithThisAnyColor = CastExiledWithThisAnyColor || d.CastExiledWithThisAnyColor,
        CastExiledWithThisEachPlayer = CastExiledWithThisEachPlayer || d.CastExiledWithThisEachPlayer,
        EntersRollingCounters = EntersRollingCounters ?? d.EntersRollingCounters,
        ExilesYourDying = ExilesYourDying ?? d.ExilesYourDying,
        FirstExileSpellEachTurnHasCascade = FirstExileSpellEachTurnHasCascade || d.FirstExileSpellEachTurnHasCascade,
        RoomAbilitiesTriggerAgain = RoomAbilitiesTriggerAgain || d.RoomAbilitiesTriggerAgain,
        OpponentsVentureOncePerTurn = OpponentsVentureOncePerTurn || d.OpponentsVentureOncePerTurn,
        OpponentsCantBlockWith = OpponentsCantBlockWith ?? d.OpponentsCantBlockWith,
        EntersMayPay = EntersMayPay ?? d.EntersMayPay,
        PlayersCantCastFromGraveyards = PlayersCantCastFromGraveyards || d.PlayersCantCastFromGraveyards,
        GraveyardCardAbilitiesCantBeActivated = GraveyardCardAbilitiesCantBeActivated || d.GraveyardCardAbilitiesCantBeActivated,
        DoublesOwnCombatDamageToPlayers = DoublesOwnCombatDamageToPlayers || d.DoublesOwnCombatDamageToPlayers,
        EntersAsCopyIf = EntersAsCopyIf ?? d.EntersAsCopyIf,
        CantBeAttackedWhileAttached = CantBeAttackedWhileAttached || d.CantBeAttackedWhileAttached,
        AsEntersExileFromGraveyard = AsEntersExileFromGraveyard ?? d.AsEntersExileFromGraveyard,
        AsEntersExileCountersEach = AsEntersExileCountersEach != 0 ? AsEntersExileCountersEach : d.AsEntersExileCountersEach,
        AsEntersExileOneFromAnyGraveyard = AsEntersExileOneFromAnyGraveyard || d.AsEntersExileOneFromAnyGraveyard,
        AsEntersExileAnyNumber = AsEntersExileAnyNumber || d.AsEntersExileAnyNumber,
        AsEntersExileOneFromYourGraveyard = AsEntersExileOneFromYourGraveyard || d.AsEntersExileOneFromYourGraveyard,
        DamageHealsOtherDamage = DamageHealsOtherDamage || d.DamageHealsOtherDamage,
        EntersAsCopyPower = EntersAsCopyPower ?? d.EntersAsCopyPower,
        EntersAsCopyToughness = EntersAsCopyToughness ?? d.EntersAsCopyToughness,
        EntersAsCopyExileOriginal = EntersAsCopyExileOriginal || d.EntersAsCopyExileOriginal,
        EntersTappedAsCopy = EntersTappedAsCopy || d.EntersTappedAsCopy,
        EntersAsCopyAddSubtypes = EntersAsCopyAddSubtypes ?? d.EntersAsCopyAddSubtypes,
        EntersAsCopyAddTypes = EntersAsCopyAddTypes | d.EntersAsCopyAddTypes,
        EntersAsCopySetTypes = EntersAsCopySetTypes ?? d.EntersAsCopySetTypes,
        EntersAsCopyAddKeywords = EntersAsCopyAddKeywords ?? d.EntersAsCopyAddKeywords,
        EntersAsCopyAddAbilities = EntersAsCopyAddAbilities ?? d.EntersAsCopyAddAbilities,
        OthersEnterWithCountersFilter = OthersEnterWithCountersFilter ?? d.OthersEnterWithCountersFilter,
        OthersEnterAnyType = OthersEnterAnyType || d.OthersEnterAnyType,
        OthersEnterManaValueAbove = OthersEnterManaValueAbove ?? d.OthersEnterManaValueAbove,
        OthersEnterCountersAbove = OthersEnterCountersAbove != 0 ? OthersEnterCountersAbove : d.OthersEnterCountersAbove,
        LibraryTopCastFilter = LibraryTopCastFilter ?? d.LibraryTopCastFilter,
        LibraryTopCastIf = LibraryTopCastIf ?? d.LibraryTopCastIf,
        LibraryTopPlay = LibraryTopPlay ?? d.LibraryTopPlay,
        KickerExtra = KickerExtra ?? d.KickerExtra,
        BuybackExtra = BuybackExtra ?? d.BuybackExtra,
        AsTransformsInto = AsTransformsInto ?? d.AsTransformsInto,
        WardLifeFromPower = WardLifeFromPower || d.WardLifeFromPower,
        PlayFromGraveyardOnYourTurn = PlayFromGraveyardOnYourTurn || d.PlayFromGraveyardOnYourTurn,
        PlayFromGraveyard = PlayFromGraveyard || d.PlayFromGraveyard,
        MeldsWith = MeldsWith ?? d.MeldsWith,
        NamedCardChoices = NamedCardChoices ?? d.NamedCardChoices,
        PayLifeForBlackMana = PayLifeForBlackMana || d.PayLifeForBlackMana,
        WinsDrawingFromEmptyLibrary = WinsDrawingFromEmptyLibrary || d.WinsDrawingFromEmptyLibrary,
        SkipsDrawingFromEmptyLibrary = SkipsDrawingFromEmptyLibrary || d.SkipsDrawingFromEmptyLibrary,
        ExtraLandPlays = ExtraLandPlays > 0 ? ExtraLandPlays : d.ExtraLandPlays,
        EachPlayerExtraLandPlays = EachPlayerExtraLandPlays,
        OpponentsCastAtSorcerySpeed = OpponentsCastAtSorcerySpeed || d.OpponentsCastAtSorcerySpeed,
        OpponentsCantCastDuringYourTurnWhileAttached = OpponentsCantCastDuringYourTurnWhileAttached || d.OpponentsCantCastDuringYourTurnWhileAttached,
        OpponentsCardsExiledWithVoidCounter = OpponentsCardsExiledWithVoidCounter || d.OpponentsCardsExiledWithVoidCounter,
        AttacksPlayersWhoAttackedYouDespiteDefender = AttacksPlayersWhoAttackedYouDespiteDefender || d.AttacksPlayersWhoAttackedYouDespiteDefender,
        InstantSorceryTriggersTwice = InstantSorceryTriggersTwice || d.InstantSorceryTriggersTwice,
        OpponentsGroundCantBlockSmall = OpponentsGroundCantBlockSmall || d.OpponentsGroundCantBlockSmall,
        CreatureTokensBecomeAngels = CreatureTokensBecomeAngels || d.CreatureTokensBecomeAngels,
        XIsSacrificeCount = XIsSacrificeCount || d.XIsSacrificeCount,
        DoublesDamageOfCreaturesEnteredThisTurn = DoublesDamageOfCreaturesEnteredThisTurn || d.DoublesDamageOfCreaturesEnteredThisTurn,
        OpponentsSkipExtraTurns = OpponentsSkipExtraTurns || d.OpponentsSkipExtraTurns,
        PlayersSkipExtraTurns = PlayersSkipExtraTurns || d.PlayersSkipExtraTurns,
        ExiledForExtraTurnInsteadOfGraveyard = ExiledForExtraTurnInsteadOfGraveyard || d.ExiledForExtraTurnInsteadOfGraveyard,
        UntapMatchingDuringOthersUntapSteps = UntapMatchingDuringOthersUntapSteps ?? d.UntapMatchingDuringOthersUntapSteps,
        EquipCostsLessIfTargets = EquipCostsLessIfTargets ?? d.EquipCostsLessIfTargets,
        NontokenCreaturesHaveRiot = NontokenCreaturesHaveRiot || d.NontokenCreaturesHaveRiot,
        OtherSubtypeHaveUnleash = OtherSubtypeHaveUnleash ?? d.OtherSubtypeHaveUnleash,
        OtherSubtypeHaveRiot = OtherSubtypeHaveRiot ?? d.OtherSubtypeHaveRiot,
        GraveyardNonlandHaveMayhem = GraveyardNonlandHaveMayhem || d.GraveyardNonlandHaveMayhem,
        CountersPerArtifactManaSpent = CountersPerArtifactManaSpent || d.CountersPerArtifactManaSpent,
        CountersPerTreasureManaSpent = CountersPerTreasureManaSpent || d.CountersPerTreasureManaSpent,
        DrawTriggersTwice = DrawTriggersTwice || d.DrawTriggersTwice,
        LifeGainTriggersTwice = LifeGainTriggersTwice || d.LifeGainTriggersTwice,
        OpponentsMillTwice = OpponentsMillTwice || d.OpponentsMillTwice,
        ExtraMutagenWithTokens = ExtraMutagenWithTokens || d.ExtraMutagenWithTokens,
        ExtraThopterWithArtifactTokens = ExtraThopterWithArtifactTokens || d.ExtraThopterWithArtifactTokens,
        PreventsDamageToYourOtherCreaturesForCounters = PreventsDamageToYourOtherCreaturesForCounters || d.PreventsDamageToYourOtherCreaturesForCounters,
        PreventsDamageToEquippedForCounters = PreventsDamageToEquippedForCounters || d.PreventsDamageToEquippedForCounters,
        PreventsDamageToSelfForCounters = PreventsDamageToSelfForCounters || d.PreventsDamageToSelfForCounters,
        PreventsDamageToSelfForCountersWhile = PreventsDamageToSelfForCountersWhile ?? d.PreventsDamageToSelfForCountersWhile,
        RedirectsYourDamageToEnchanted = RedirectsYourDamageToEnchanted || d.RedirectsYourDamageToEnchanted,
        DoublesEquippedDamage = DoublesEquippedDamage || d.DoublesEquippedDamage,
        DoublesOwnDamage = DoublesOwnDamage || d.DoublesOwnDamage,
        DoublesDamageToChosenPlayer = DoublesDamageToChosenPlayer || d.DoublesDamageToChosenPlayer,
        CantTransform = CantTransform ?? d.CantTransform,
        OpponentsCantCastManaValueAtMost = OpponentsCantCastManaValueAtMost,
        DoublesDamageToSelf = DoublesDamageToSelf,
        DoublesDamageToYou = DoublesDamageToYou,
        OffBattlefieldMadness = OffBattlefieldMadness,
        PreventsDamageToSelfRemovingCounter = PreventsDamageToSelfRemovingCounter || d.PreventsDamageToSelfRemovingCounter,
        DoublesCombatDamageToEquipped = DoublesCombatDamageToEquipped || d.DoublesCombatDamageToEquipped,
        DoublesEquippedCombatDamage = DoublesEquippedCombatDamage || d.DoublesEquippedCombatDamage,
        CombatDamageToPlayersMillsInstead = CombatDamageToPlayersMillsInstead ?? d.CombatDamageToPlayersMillsInstead,
        YourCreaturesEnterAsCopies = YourCreaturesEnterAsCopies || d.YourCreaturesEnterAsCopies,
        ChosenNameCantBeCast = ChosenNameCantBeCast || d.ChosenNameCantBeCast,
        EnchantedPlayerOneSpellPerTurn = EnchantedPlayerOneSpellPerTurn || d.EnchantedPlayerOneSpellPerTurn,
        DoublesDamageToEnchantedPlayer = DoublesDamageToEnchantedPlayer || d.DoublesDamageToEnchantedPlayer,
        PreventDamageToYouAddCounter = PreventDamageToYouAddCounter ?? d.PreventDamageToYouAddCounter,
        ControlsOpponentsSearches = ControlsOpponentsSearches || d.ControlsOpponentsSearches,
        PlayersCantSearchLibraries = PlayersCantSearchLibraries || d.PlayersCantSearchLibraries,
        OpponentsCantMakeThemSearch = OpponentsCantMakeThemSearch || d.OpponentsCantMakeThemSearch,
        PreventsNoncombatDamageToYouAndOtherPermanents = PreventsNoncombatDamageToYouAndOtherPermanents || d.PreventsNoncombatDamageToYouAndOtherPermanents,
        OpponentsCantMakeYouDiscardOrSacrifice = OpponentsCantMakeYouDiscardOrSacrifice || d.OpponentsCantMakeYouDiscardOrSacrifice,
        SearchBanIgnoreCost = SearchBanIgnoreCost ?? d.SearchBanIgnoreCost,
        CastWhileSearchingLibrary = CastWhileSearchingLibrary || d.CastWhileSearchingLibrary,
        DoublesDamageOfYourCreaturesWithCounters = DoublesDamageOfYourCreaturesWithCounters || d.DoublesDamageOfYourCreaturesWithCounters,
        PlayLandsFromGraveyard = PlayLandsFromGraveyard || d.PlayLandsFromGraveyard,
        PlayLandsFromGraveyardOption = PlayLandsFromGraveyardOption ?? d.PlayLandsFromGraveyardOption,
        GraveyardInstantsAndSorceriesHaveFlashback = GraveyardInstantsAndSorceriesHaveFlashback || d.GraveyardInstantsAndSorceriesHaveFlashback,
        GraveyardBeamMeUpInMainPhase = GraveyardBeamMeUpInMainPhase || d.GraveyardBeamMeUpInMainPhase,
        GraveyardFlashbackGrants = GraveyardFlashbackGrants ?? d.GraveyardFlashbackGrants,
        SpellsCantBeCountered = SpellsCantBeCountered || d.SpellsCantBeCountered,
        AbilitiesCantBeCountered = AbilitiesCantBeCountered || d.AbilitiesCantBeCountered,
        YourSpellsHaveDelve = YourSpellsHaveDelve || d.YourSpellsHaveDelve,
        LoyaltyAtInstantSpeedIfEnteredThisTurn = LoyaltyAtInstantSpeedIfEnteredThisTurn || d.LoyaltyAtInstantSpeedIfEnteredThisTurn,
        UntapDuringOthersUntapSteps = UntapDuringOthersUntapSteps || d.UntapDuringOthersUntapSteps,
        UntapArtifactsDuringOthersUntapSteps = UntapArtifactsDuringOthersUntapSteps || d.UntapArtifactsDuringOthersUntapSteps,
        UntapCreaturesDuringOthersUntapStepsWhile = UntapCreaturesDuringOthersUntapStepsWhile ?? d.UntapCreaturesDuringOthersUntapStepsWhile,
        NoPlaneswalkerLoyaltyAbilities = NoPlaneswalkerLoyaltyAbilities || d.NoPlaneswalkerLoyaltyAbilities,
        UntapSelfDuringOthersUntapSteps = UntapSelfDuringOthersUntapSteps || d.UntapSelfDuringOthersUntapSteps,
        OpponentsCantCastDuringYourTurn = OpponentsCantCastDuringYourTurn || d.OpponentsCantCastDuringYourTurn,
        DefendingPlayerCantCastWhileAttacking = DefendingPlayerCantCastWhileAttacking || d.DefendingPlayerCantCastWhileAttacking,
        OpponentsCastOnlyFromHand = OpponentsCastOnlyFromHand || d.OpponentsCastOnlyFromHand,
        OpponentsCantCastChosenColor = OpponentsCantCastChosenColor || d.OpponentsCantCastChosenColor,
        OpponentsWhoAttackedYouCantCast = OpponentsWhoAttackedYouCantCast || d.OpponentsWhoAttackedYouCantCast,
        CantAttackPlayerAttackedThisTurn = CantAttackPlayerAttackedThisTurn || d.CantAttackPlayerAttackedThisTurn,
        GraveyardCastOncePerTurn = GraveyardCastOncePerTurn ?? d.GraveyardCastOncePerTurn,
        CreaturePlusOneCountersPlusOne = CreaturePlusOneCountersPlusOne || d.CreaturePlusOneCountersPlusOne,
        PlusOneCountersPlusOneOn = PlusOneCountersPlusOneOn ?? d.PlusOneCountersPlusOneOn,
        EntersRemovingCountersFrom = EntersRemovingCountersFrom ?? d.EntersRemovingCountersFrom,
        LibraryTopSpellsForLife = LibraryTopSpellsForLife || d.LibraryTopSpellsForLife,
        TripleManaFromPermanents = TripleManaFromPermanents || d.TripleManaFromPermanents,
        DoubleManaFromPermanents = DoubleManaFromPermanents || d.DoubleManaFromPermanents,
        PlaysMilledCards = PlaysMilledCards || d.PlaysMilledCards,
        // "This land is every nonbasic land type" (a characteristic-defining ability, rule 604.3: in every zone).
        Subtypes = EveryNonbasicLandType ? d.Subtypes.Union(Engine.State.Card.NonbasicLandTypes).ToList() : AlsoSubtypes is { } also ? d.Subtypes.Union(also).ToList() : d.Subtypes,
        TripleManaFromBasicLands = TripleManaFromBasicLands || d.TripleManaFromBasicLands,
        PayLifeExilesLibraryInstead = PayLifeExilesLibraryInstead || d.PayLifeExilesLibraryInstead,
        AnyColorForYourCreatureAbilities = AnyColorForYourCreatureAbilities || d.AnyColorForYourCreatureAbilities,
        AnyColorForSpells = AnyColorForSpells ?? d.AnyColorForSpells,
        ExtraManaFromNonlandPermanents = ExtraManaFromNonlandPermanents || d.ExtraManaFromNonlandPermanents,
        ExtraManaFromLands = ExtraManaFromLands || d.ExtraManaFromLands,
        LandManaBonus = LandManaBonus ?? d.LandManaBonus,
        YourSpellsCantBeCountered = YourSpellsCantBeCountered || d.YourSpellsCantBeCountered,
        YourSpellsCantBeCounteredFilter = YourSpellsCantBeCounteredFilter ?? d.YourSpellsCantBeCounteredFilter,
        LibraryTopPlayAsThoughFlash = LibraryTopPlayAsThoughFlash || d.LibraryTopPlayAsThoughFlash,
        OthersEnterAddSubtypes = OthersEnterAddSubtypes ?? d.OthersEnterAddSubtypes,
        CirclesTwoColors = CirclesTwoColors || d.CirclesTwoColors,
        DoublesDamageOfChosenType = DoublesDamageOfChosenType || d.DoublesDamageOfChosenType,
        AllDamageWither = AllDamageWither || d.AllDamageWither,
        PlayersCantDraw = PlayersCantDraw || d.PlayersCantDraw,
        DrawsOneMoreWithOneOrFewerInHand = DrawsOneMoreWithOneOrFewerInHand || d.DrawsOneMoreWithOneOrFewerInHand,
        ExtraTriggersFromAttacking = ExtraTriggersFromAttacking || d.ExtraTriggersFromAttacking,
        ExtraTriggersFromArtifactOrCreatureEntering = ExtraTriggersFromArtifactOrCreatureEntering || d.ExtraTriggersFromArtifactOrCreatureEntering,
        ExtraTriggersFromTurningFaceUp = ExtraTriggersFromTurningFaceUp || d.ExtraTriggersFromTurningFaceUp,
        CreaturesEnterAttackingWhileAttacking = CreaturesEnterAttackingWhileAttacking || d.CreaturesEnterAttackingWhileAttacking,
        OtherCreaturesWithCountersSurviveDestruction = OtherCreaturesWithCountersSurviveDestruction || d.OtherCreaturesWithCountersSurviveDestruction,
        EntersAsCopyNotLegendary = EntersAsCopyNotLegendary || d.EntersAsCopyNotLegendary,
        EntersAsCopyPowerToughnessFrom = EntersAsCopyPowerToughnessFrom ?? d.EntersAsCopyPowerToughnessFrom,
        EntersAsCopyLegendary = EntersAsCopyLegendary || d.EntersAsCopyLegendary,
        EntersAsCopyWithItsCounters = EntersAsCopyWithItsCounters || d.EntersAsCopyWithItsCounters,
        EntersAsCopyExtraCounter = EntersAsCopyExtraCounter || d.EntersAsCopyExtraCounter,
        CountersPlusOneKind = CountersPlusOneKind ?? d.CountersPlusOneKind,
        CountersPlusOneAnyKind = CountersPlusOneAnyKind || d.CountersPlusOneAnyKind,
        ExtraTriggersFromAttackingOption = ExtraTriggersFromAttackingOption ?? d.ExtraTriggersFromAttackingOption,
        Overload = Overload ?? d.Overload,
        Overloaded = Overloaded ?? d.Overloaded,
        Cleave = Cleave ?? d.Cleave,
        Cleaved = Cleaved ?? d.Cleaved,
        CleaveIsAwaken = CleaveIsAwaken || d.CleaveIsAwaken,
        Madness = Madness ?? d.Madness,
        Spectacle = Spectacle ?? d.Spectacle,
        Ninjutsu = Ninjutsu ?? d.Ninjutsu,
        CommanderNinjutsu = CommanderNinjutsu || d.CommanderNinjutsu,
        GraveyardArtifactsForLife = GraveyardArtifactsForLife > 0 ? GraveyardArtifactsForLife : d.GraveyardArtifactsForLife,
        LibraryTopPlayIf = LibraryTopPlayIf ?? d.LibraryTopPlayIf,
        LibraryTopPlayCounter = LibraryTopPlayCounter || d.LibraryTopPlayCounter,
        LibraryTopPlayOncePerTurn = LibraryTopPlayOncePerTurn || d.LibraryTopPlayOncePerTurn,
        LibraryTopExtraCost = LibraryTopExtraCost ?? d.LibraryTopExtraCost,
        LibraryTopCastHaste = LibraryTopCastHaste || d.LibraryTopCastHaste,
        EnterOptions = EnterOptions ?? d.EnterOptions,
        ReadAhead = ReadAhead || d.ReadAhead,
        CantAttackIfPowerAboveHandSize = CantAttackIfPowerAboveHandSize || d.CantAttackIfPowerAboveHandSize,
        CantAttackUnlessDefenderControls = CantAttackUnless ?? d.CantAttackUnlessDefenderControls,
        CantBeBlockedIfDefenderControls = CantBeBlockedIfDefenderControls ?? d.CantBeBlockedIfDefenderControls,
        ProtectionFromSubtypes = ProtectionFromSubtypes ?? d.ProtectionFromSubtypes,
        ProtectionFromManaValueAtLeast = ProtectionFromManaValueAtLeast ?? d.ProtectionFromManaValueAtLeast,
        MinX = MinX ?? d.MinX,
        GraveyardCardsHaveEncore = GraveyardCardsHaveEncore ?? d.GraveyardCardsHaveEncore,
        GraveyardCardsHaveUnearth = GraveyardCardsHaveUnearth ?? d.GraveyardCardsHaveUnearth,
        HandCreaturesHaveNinjutsu = HandCreaturesHaveNinjutsu ?? d.HandCreaturesHaveNinjutsu,
        HandCardsHaveCycling = HandCardsHaveCycling ?? d.HandCardsHaveCycling,
        EquippedHasKeywordsOfExiled = EquippedHasKeywordsOfExiled ?? d.EquippedHasKeywordsOfExiled,
        CantSpendManaToCast = CantSpendManaToCast || d.CantSpendManaToCast,
        GraveyardUnearthCost = GraveyardUnearthCost ?? d.GraveyardUnearthCost,
        GraveyardEnterBonus = GraveyardEnterBonus ?? d.GraveyardEnterBonus,
        Devour = Devour > 0 ? Devour : d.Devour,
        Amplify = Amplify > 0 ? Amplify : d.Amplify,
        DevourFilter = DevourFilter ?? d.DevourFilter,
        ExertIf = ExertIf ?? d.ExertIf,
        StartsOnlyIfNotStartingPlayer = StartsIfNotStarting,
        StartsWithCounter = StartsWithCounter,
        StartsExilingFromHand = StartsExile,
        EntersAsCopyOf = EntersAsCopy ?? d.EntersAsCopyOf,
        XManaType = XManaType ?? d.XManaType,
        ExtraTargetCost = ExtraTargetCost > 0 ? ExtraTargetCost : d.ExtraTargetCost,
        ExtraTargetCostMana = ExtraTargetCostMana ?? d.ExtraTargetCostMana,
        OpponentsCantCastChosenName = OpponentsCantCastChosenName || d.OpponentsCantCastChosenName,
        OpponentsCantCastExiledName = OpponentsCantCastExiledName || d.OpponentsCantCastExiledName,
        PlayersCantCastExiledName = PlayersCantCastExiledName || d.PlayersCantCastExiledName,
        CantAttackUnlessDefenderPoisoned = CantAttackUnlessDefenderPoisoned || d.CantAttackUnlessDefenderPoisoned,
        SpendOnlyCreatureManaToCast = SpendOnlyCreatureManaToCast || d.SpendOnlyCreatureManaToCast,
        SpendOnlyBasicLandManaToCast = SpendOnlyBasicLandManaToCast || d.SpendOnlyBasicLandManaToCast,
        YouCantGetPoisonCounters = YouCantGetPoisonCounters || d.YouCantGetPoisonCounters,
        ExtraManaOfChosenColorFromLands = ExtraManaOfChosenColorFromLands || d.ExtraManaOfChosenColorFromLands,
        OpponentsMaximumHandSizeReduction = OpponentsMaximumHandSizeReduction > 0 ? OpponentsMaximumHandSizeReduction : d.OpponentsMaximumHandSizeReduction,
        NoncreatureSpellsWithChosenManaValueCantBeCast = NoncreatureSpellsWithChosenManaValueCantBeCast || d.NoncreatureSpellsWithChosenManaValueCantBeCast,
        OpponentSpellsTargetingThisCostLife = OpponentSpellsTargetingThisCostLife > 0 ? OpponentSpellsTargetingThisCostLife : d.OpponentSpellsTargetingThisCostLife,
        YourSpellsCostLessPerTarget = YourSpellsCostLessPerTarget || d.YourSpellsCostLessPerTarget,
        SacrificeToSaveEnchanted = SacrificeToSaveEnchanted || d.SacrificeToSaveEnchanted,
        OpponentSpellsCostMorePerTarget = OpponentSpellsCostMorePerTarget || d.OpponentSpellsCostMorePerTarget,
        DamageBonuses = DamageBonuses ?? d.DamageBonuses,
        DrawTwoInstead = DrawTwoInstead || d.DrawTwoInstead,
        DrawTwoInsteadLoseLife = Math.Max(DrawTwoInsteadLoseLife, d.DrawTwoInsteadLoseLife),
        DrawRevealKindInstead = DrawRevealKindInstead || d.DrawRevealKindInstead,
        PlayersPlayWithTopCardRevealed = PlayersPlayWithTopCardRevealed || d.PlayersPlayWithTopCardRevealed,
        DrawInstead = DrawInstead ?? d.DrawInstead,
        DrawInsteadOptional = DrawInsteadOptional || d.DrawInsteadOptional,
        DrawInsteadEmptyLibraryOnly = DrawInsteadEmptyLibraryOnly || d.DrawInsteadEmptyLibraryOnly,
        DrawInsteadAnyPlayer = DrawInsteadAnyPlayer || d.DrawInsteadAnyPlayer,
        DrawInsteadText = DrawInsteadText ?? d.DrawInsteadText,
        DrawInsteadWhile = DrawInsteadWhile ?? d.DrawInsteadWhile,
        FirstDrawEachTurnFourInstead = FirstDrawEachTurnFourInstead || d.FirstDrawEachTurnFourInstead,
        YourCreaturesBoastTwice = YourCreaturesBoastTwice || d.YourCreaturesBoastTwice,
        ForetellReduction = Math.Max(ForetellReduction, d.ForetellReduction),
        ForetellOnAnyTurn = ForetellOnAnyTurn || d.ForetellOnAnyTurn,
        HandCardsHaveForetell = Math.Max(HandCardsHaveForetell, d.HandCardsHaveForetell),
        DoublesDamageOf = DoublesDamageOf ?? d.DoublesDamageOf,
        HalvesCountersOpponentsPut = HalvesCountersOpponentsPut || d.HalvesCountersOpponentsPut,
        NonlandPermanentCardsInGraveyardsAndLibrariesCantEnter = NonlandPermanentCardsInGraveyardsAndLibrariesCantEnter || d.NonlandPermanentCardsInGraveyardsAndLibrariesCantEnter,
        OpponentsPermanentsEnterTapped = OpponentsPermanentsEnterTapped ?? d.OpponentsPermanentsEnterTapped,
        PreventsFromEachOpponentSource = Math.Max(PreventsFromEachOpponentSource, d.PreventsFromEachOpponentSource),
        OpponentsNontokenCreaturesExiledWithCounter = OpponentsNontokenCreaturesExiledWithCounter ?? d.OpponentsNontokenCreaturesExiledWithCounter,
        CastOpponentsExiledWithCounterSnow = CastOpponentsExiledWithCounterSnow ?? d.CastOpponentsExiledWithCounterSnow,
        SpellsAlternativeCost = SpellsAlternativeCost ?? d.SpellsAlternativeCost,
        GraveyardAlternativeCostIf = GraveyardAlternativeCostIf ?? d.GraveyardAlternativeCostIf,
        GraveyardAlternativeCostExile = GraveyardAlternativeCostExile || d.GraveyardAlternativeCostExile,
        EntersAsCopyCreatureCounters = Math.Max(EntersAsCopyCreatureCounters, d.EntersAsCopyCreatureCounters),
        EntersAsCopyCreatureKeywords = EntersAsCopyCreatureKeywords ?? d.EntersAsCopyCreatureKeywords,
        EntersAsCopySnow = EntersAsCopySnow || d.EntersAsCopySnow,
        EntersEmblem = EntersEmblem ?? d.EntersEmblem,
        OpponentsWhoCastCantAttack = OpponentsWhoCastCantAttack || d.OpponentsWhoCastCantAttack,
        OpponentsWhoAttackedCantCast = OpponentsWhoAttackedCantCast || d.OpponentsWhoAttackedCantCast,
        DamageCantReduceYourLifeBelow = Math.Max(DamageCantReduceYourLifeBelow, d.DamageCantReduceYourLifeBelow),
        Defense = Defense ?? d.Defense,
        SpellsCostAtLeastWhileUntapped = Math.Max(SpellsCostAtLeastWhileUntapped, d.SpellsCostAtLeastWhileUntapped),
        YouCantPlayLands = YouCantPlayLands || d.YouCantPlayLands,
        ProtectionDoesntRemoveAuras = ProtectionDoesntRemoveAuras || d.ProtectionDoesntRemoveAuras,
        PreventsFromEachSourceToEquipped = PreventsFromEachSourceToEquipped ?? d.PreventsFromEachSourceToEquipped,
        ExileHandInsteadOfMulligan = ExileHandInsteadOfMulligan || d.ExileHandInsteadOfMulligan,
        YouHaveProtectionFromChosenName = YouHaveProtectionFromChosenName || d.YouHaveProtectionFromChosenName,
        UncastNontokenCreaturesExiled = UncastNontokenCreaturesExiled || d.UncastNontokenCreaturesExiled,
        SpellsThatCantBeCast = SpellsThatCantBeCast ?? d.SpellsThatCantBeCast,
        DyingCreaturesDontTrigger = DyingCreaturesDontTrigger || d.DyingCreaturesDontTrigger,
        PreventsDamageToSelfWhileCountered = PreventsDamageToSelfWhileCountered || d.PreventsDamageToSelfWhileCountered,
        PreventsCombatDamageToSelfFrom = PreventsCombatDamageToSelfFrom ?? d.PreventsCombatDamageToSelfFrom,
        GraveyardCardsHaveScavenge = GraveyardCardsHaveScavenge ?? d.GraveyardCardsHaveScavenge,
        DamageBySelfCantBePrevented = DamageBySelfCantBePrevented || d.DamageBySelfCantBePrevented,
        EntersRevealingForCounters = EntersRevealingForCounters ?? d.EntersRevealingForCounters,
        LoseGameInstead = LoseGameInstead ?? d.LoseGameInstead,
        CombatDamageToSelfExilesLibrary = CombatDamageToSelfExilesLibrary || d.CombatDamageToSelfExilesLibrary,
        NontokenCreaturesEnterAsEnchanted = NontokenCreaturesEnterAsEnchanted || d.NontokenCreaturesEnterAsEnchanted,
        TapAnyNoReduction = TapAnyNoReduction || d.TapAnyNoReduction,
        MayLookAtCardsExiledWithThis = MayLookAtCardsExiledWithThis || d.MayLookAtCardsExiledWithThis,
        IgnoresOpponentsCreaturesHexproof = IgnoresOpponentsCreaturesHexproof || d.IgnoresOpponentsCreaturesHexproof,
        YouCastOnlyDuringYourTurn = YouCastOnlyDuringYourTurn || d.YouCastOnlyDuringYourTurn,
        PlayersHaveNoMaximumHandSize = PlayersHaveNoMaximumHandSize || d.PlayersHaveNoMaximumHandSize,
        YourSpellsPerTurnLimit = Math.Max(YourSpellsPerTurnLimit, d.YourSpellsPerTurnLimit),
        CantAttackUnlessDefenderGraveyard = Math.Max(CantAttackUnlessDefenderGraveyard, d.CantAttackUnlessDefenderGraveyard),
        FirstForetellEachTurnFree = FirstForetellEachTurnFree || d.FirstForetellEachTurnFree,
        ExhaustAsThoughNotActivated = ExhaustAsThoughNotActivated || d.ExhaustAsThoughNotActivated,
        CrewPowerBonus = CrewPowerBonus != 0 ? CrewPowerBonus : d.CrewPowerBonus,
        CrewsWithToughness = CrewsWithToughness || d.CrewsWithToughness,
        CrewsAndStationsTripled = CrewsAndStationsTripled || d.CrewsAndStationsTripled,
        DrawTwoInsteadWhile = DrawTwoInsteadWhile ?? d.DrawTwoInsteadWhile,
        DamageToYouReductions = DamageToYouReductions ?? d.DamageToYouReductions,
    };
}

/// <summary>
/// Parses card scripts: small JSON documents describing what a card does. Example:
/// <code>
/// { "spell": { "targets": ["any"], "effects": [{ "damage": 2, "to": "target" }] } }
/// { "abilities": [{ "trigger": "enters", "effects": [{ "draw": 1 }], "text": "When this enters, draw a card." }] }
/// { "abilities": [{ "cost": "{T}", "targets": ["any"], "effects": [{ "damage": 1, "to": "target" }] }] }
/// </code>
/// The full vocabulary is documented in docs/card-scripts.md.
/// </summary>
public static partial class CardScriptParser
{
    public static CardScript Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = doc.RootElement;
        SpellAbility? spell = null;
        if (root.TryGetProperty("spell", out var s))
            spell = WithModes(s, new SpellAbility { Targets = Targets(s), Effects = Effects(s), Text = Text(s), ExileAfterResolving = Bool(s, "exileAfter") });

        var abilities = new List<AbilityDefinition>();
        if (root.TryGetProperty("abilities", out var list))
        {
            foreach (var a in list.EnumerateArray())
            {
                if (a.TryGetProperty("static", out var st))
                {
                    abilities.Add(ParseStatic(st) with { Text = Text(a) });
                }
                else if (a.TryGetProperty("abilityCost", out var ac))
                {
                    abilities.Add(new AbilityCostReduction(ac.TryGetProperty("sources", out var acs) ? ParseFilter(acs, ControllerFilter.You) : ObjectFilter.Anything,
                        ac.GetProperty("amount") is { ValueKind: JsonValueKind.Number } acn ? acn.GetInt32() : 0, Bool(ac, "equipOnly"))
                    {
                        Text = Text(a), TargetingSelf = Bool(ac, "targetingSelf"), FirstTargetingYourCreatureOnYourTurn = Bool(ac, "firstTargetingYourCreatureOnYourTurn"),
                        AmountFrom = ac.GetProperty("amount") is { ValueKind: not JsonValueKind.Number } acq ? ParseQuantity(acq) : null,
                        LeavesOneMana = Bool(ac, "leavesOneMana"),
                        PlotOnly = Bool(ac, "plotOnly"),
                        CyclingOnly = Bool(ac, "cyclingOnly"),
                        NotManaAbilities = Bool(ac, "notManaAbilities"),
                        InYourGraveyard = Bool(ac, "inYourGraveyard"),
                        NinjutsuOnly = Bool(ac, "ninjutsuOnly"),
                        ExhaustOnly = Bool(ac, "exhaustOnly"),
                        BoastOnly = Bool(ac, "boastOnly"),
                        PowerUpOnly = Bool(ac, "powerUpOnly"),
                        FirstOfArtifactEachTurn = Bool(ac, "firstOfArtifactEachTurn"),
                        AllPlayers = Bool(ac, "everyone"),
                        While = ac.TryGetProperty("while", out var acw) ? ParseCondition(acw) : null,
                    });
                }
                else if (a.TryGetProperty("spellsHaveRebound", out var shrb))
                    abilities.Add(new SpellsHaveRebound(ParseFilter(shrb, ControllerFilter.Any)) { Text = Text(a) });
                else if (a.TryGetProperty("spellsHaveImprovise", out var shi))
                {
                    abilities.Add(new SpellsHaveImprovise(ParseFilter(shi, ControllerFilter.Any)) { Text = Text(a) });
                }
                else if (a.TryGetProperty("spellsHaveReplicate", out var shr))
                {
                    abilities.Add(new SpellsHaveReplicate(ParseFilter(shr, ControllerFilter.Any), a.GetProperty("cost").GetString() is var replicateCost && replicateCost == "manaCost" ? null : ManaCost.Parse(replicateCost!)) { Text = Text(a) });
                }
                else if (a.TryGetProperty("spellsHaveStorm", out var shs))
                {
                    abilities.Add(new SpellsHaveStorm(ParseFilter(shs, ControllerFilter.Any)) { Text = Text(a) });
                }
                else if (a.TryGetProperty("replacesTokenSubtype", out var rts))
                {
                    abilities.Add(new TokenReplacement(rts.GetString()!, ParseToken(a.GetProperty("instead")) with { IsToken = true }) { Text = Text(a), ClassLevel = a.TryGetProperty("level", out var trl) ? trl.GetInt32() : 0 });
                }
                else if (a.TryGetProperty("spellsHaveCascade", out var shc))
                {
                    abilities.Add(new SpellsHaveCascade(ParseFilter(shc, ControllerFilter.Any)) { Text = Text(a) });
                }
                else if (a.TryGetProperty("spellsHaveRipple", out var shrip))
                {
                    abilities.Add(new SpellsHaveRipple(ParseFilter(shrip, ControllerFilter.Any), a.GetProperty("ripple").GetInt32()) { Text = Text(a) });
                }
                else if (a.TryGetProperty("targetingCostIncrease", out var tci))
                {
                    abilities.Add(new TargetingCostIncrease(ParseFilter(tci.GetProperty("filter"), ControllerFilter.You), tci.GetProperty("amount").GetInt32())
                        { Text = Text(a), Spells = Bool(tci, "spells"), Abilities = Bool(tci, "abilities"), OrYou = Bool(tci, "orYou"),
                          While = tci.TryGetProperty("while", out var tciw) ? ParseCondition(tciw) : null });
                }
                else if (a.TryGetProperty("spellCostIncrease", out var sci))
                {
                    abilities.Add(new SpellCostIncrease(ParseFilter(sci.GetProperty("spells"), ControllerFilter.Any), sci.GetProperty("amount").GetInt32())
                        { Text = Text(a), While = sci.TryGetProperty("while", out var sciw) ? ParseCondition(sciw) : null, PerOtherSpellThisTurn = Bool(sci, "perOtherSpellThisTurn"), EnchantedPlayerOnly = Bool(sci, "enchantedPlayer"), ExceptOnCastersTurn = Bool(sci, "exceptOnCastersTurn") });
                }
                else if (a.TryGetProperty("abilityCostIncrease", out var aci))
                {
                    abilities.Add(new AbilityCostIncrease(aci.GetProperty("amount").GetInt32())
                        { Text = Text(a), OpponentsOnly = Bool(aci, "opponentsOnly"), While = aci.TryGetProperty("while", out var aciw) ? ParseCondition(aciw) : null,
                          Sources = aci.TryGetProperty("sources", out var acis) ? ParseFilter(acis, ControllerFilter.Any) : null });
                }
                else if (a.TryGetProperty("spellCost", out var sc))
                {
                    var amount = sc.GetProperty("amount");
                    abilities.Add(new SpellCostReduction(ParseFilter(sc.GetProperty("spells")), amount.ValueKind == JsonValueKind.Number ? amount.GetInt32() : 0)
                    {
                        Text = Text(a),
                        AmountFrom = amount.ValueKind == JsonValueKind.Number ? null : ParseQuantity(amount),
                        FirstOfTurn = Bool(sc, "firstOfTurn"),
                        NthOfTurn = sc.TryGetProperty("nth", out var scn) ? scn.GetInt32() : null,
                        GrantsFlash = Bool(sc, "grantsFlash"),
                        PerTypeSharedWithExiled = Bool(sc, "perTypeSharedWithExiled"),
                        Color = sc.TryGetProperty("color", out var scc) ? ParseManaTypes(scc.GetString()!).Single() : null,
                        Colors = sc.TryGetProperty("colors", out var sccs) ? ParseManaTypes(sccs.GetString()!).ToList() : null,
                        ReducesGeneric = Bool(sc, "reducesGeneric"),
                        FromCommandZone = Bool(sc, "fromCommandZone"),
                        AllPlayers = Bool(sc, "everyone"),
                        IfTargets = sc.TryGetProperty("ifTargets", out var scit) ? ParseFilter(scit, ControllerFilter.Any) : null,
                        OpponentsSpellsTargetingThis = Bool(sc, "opponentsSpellsTargetingThis"),
                        PerTarget = sc.TryGetProperty("perTarget", out var scpt) ? ParseFilter(scpt, ControllerFilter.Any) : null,
                        IfTargetsEnchantedPlayer = Bool(sc, "ifTargetsEnchantedPlayer"),
                        While = sc.TryGetProperty("while", out var scw) ? ParseCondition(scw) : null,
                    });
                }
                else if (a.TryGetProperty("trigger", out var trigger))
                {
                    abilities.Add(WithModes(a, new TriggeredAbility
                    {
                        Trigger = ParseTrigger(trigger.GetString()!), Targets = Targets(a), Effects = Effects(a), Text = Text(a),
                        Filter = a.TryGetProperty("filter", out var filter) ? ParseFilter(filter, ControllerFilter.You) : null,
                        Condition = a.TryGetProperty("if", out var condition) ? ParseCondition(condition) : null,
                        TriggerCondition = a.TryGetProperty("when", out var when) ? ParseCondition(when) : null,
                        NthOfTurn = a.TryGetProperty("nth", out var nth) ? nth.GetInt32() : null,
                        NthOrEarlier = Bool(a, "nthOrEarlier"),
                        AttachedToFilter = a.TryGetProperty("attachedTo", out var tatf) ? ParseFilter(tatf, ControllerFilter.You) : null,
                        AttachedToManaValueAtMostAttachment = Bool(a, "attachedToManaValueAtMostAttachment"),
                        ReachesCount = a.TryGetProperty("reachesCount", out var rcnt) ? rcnt.GetInt32() : null,
                        Expend = a.TryGetProperty("expend", out var expend) ? expend.GetInt32() : 0,
                        OnSelf = Bool(a, "onSelf"),
                        TargetedBySpell = a.TryGetProperty("targetedBySpell", out var tbsp) ? ParseFilter(tbsp, ControllerFilter.Any) : null,
                        PerCounter = Bool(a, "perCounter"),
                        FirstCountersThisTurn = Bool(a, "firstCountersThisTurn"),
                        FirstOfKindThisTurn = Bool(a, "firstOfKindThisTurn"),
                        SpellsToo = Bool(a, "spellsToo"),
                        SumBatchAmounts = Bool(a, "sumAmounts"),
                        NotFirstSpellOfTurn = Bool(a, "notFirstOfTurn"),
                        NotAsAttacker = Bool(a, "notAsAttacker"),
                        FromZone = a.TryGetProperty("fromZone", out var fz) ? Enum.Parse<Engine.State.Zone>(fz.GetString()!, ignoreCase: true) : null,
                        NotFromZone = a.TryGetProperty("notFromZone", out var nfz) ? Enum.Parse<Engine.State.Zone>(nfz.GetString()!, ignoreCase: true) : null,
                        OncePerTurn = Bool(a, "oncePerTurn") || a.TryGetProperty("oncePerTurnGroup", out _),
                        TimesPerTurn = a.TryGetProperty("timesPerTurn", out var tpt) ? tpt.GetInt32() : 0,
                        OncePerTurnGroup = a.TryGetProperty("oncePerTurnGroup", out var optg) ? optg.GetString() : null,
                        OnlyOnce = Bool(a, "onlyOnce"),
                        PartOfReplacement = Bool(a, "partOfReplacement"),
                        TargetsSource = Bool(a, "targetsSource"),
                        PlacedByYou = Bool(a, "placedByYou"),
                        OrPlayer = Bool(a, "orPlayer"),
                        FromGraveyard = Bool(a, "fromGraveyard"),
                        WhileSuspended = Bool(a, "whileSuspended"),
                        FromCommandZone = Bool(a, "fromCommandZone"),
                        CounterKind = a.TryGetProperty("counterKind", out var tck) && tck.GetString() != "any" ? ParseCounterKind(tck.GetString()) : CounterKind.PlusOnePlusOne,
                        Chapters = a.TryGetProperty("chapters", out var ch) ? ch.EnumerateArray().Select(x => x.GetInt32()).ToList() : Array.Empty<int>(),
                        Batched = Bool(a, "batched") || Bool(a, "batchedPerPlayer") || Bool(a, "batchedPerController"),
                        BatchedPerController = Bool(a, "batchedPerController"),
                        BatchedPerPlayer = Bool(a, "batchedPerPlayer"),
                        AnyCounterKind = a.TryGetProperty("counterKind", out var anyKind) && anyKind.GetString() == "any",
                        ExceptFirstInDrawStep = Bool(a, "exceptFirstInDrawStep"),
                        SpellTargets = a.TryGetProperty("spellTargets", out var spt) ? ParseFilter(spt, ControllerFilter.Any) : null,
                        SpellTargetsOpponent = Bool(a, "spellTargetsOpponent"),
                        ActivatedTargetsCreatureOrPlayer = Bool(a, "targetsCreatureOrPlayer"),
                        SpellTargetsOnlyOne = Bool(a, "spellTargetsOnlyOne"),
                        PlayersOnly = Bool(a, "playersOnly"),
                        FilterOrSpellTargets = Bool(a, "orSpellTargets"),
                    }));
                }
                else if (a.TryGetProperty("levelUp", out var levelUp))
                {
                    // "[Cost]: Level N": "[Cost]: This Class's level becomes N. Activate only if this Class is level N-1 and only as a sorcery." (rule 716.2a)
                    int level = levelUp.GetInt32();
                    abilities.Add(new ActivatedAbility
                    {
                        Cost = ParseCost(a.GetProperty("cost").GetString()!), Effects = new Effect[] { new BecomeClassLevel(level) }, Text = Text(a),
                        SorcerySpeed = true, ActivationCondition = new ClassLevelIs(level - 1),
                    });
                }
                else if (a.TryGetProperty("craft", out var craft))
                {
                    // "Craft with [materials] [cost]": "[cost], Exile this permanent, Exile [materials] from among other permanents you control
                    // and/or cards in your graveyard: Return this card to the battlefield transformed under its owner's control. Activate only
                    // as a sorcery." (rule 702.167a)
                    var craftCost = ParseCost(a.GetProperty("cost").GetString()!);
                    craftCost = craftCost with { ExileSelf = true, Extra = (craftCost.Extra ?? new ExtraCost()) with { Craft = ParseCraft(craft, Text(a)) } };
                    abilities.Add(new ActivatedAbility { Cost = craftCost, Effects = new Effect[] { new ReturnCrafted() }, Text = Text(a), SorcerySpeed = true });
                }
                else if (a.TryGetProperty("cost", out var cost))
                {
                    abilities.Add(WithModes(a, new ActivatedAbility
                    {
                        Cost = FromGraveyardRoot(a, WithDiscardFilter(ParseCost(cost.GetString()!), a)), Targets = Targets(a), Effects = Effects(a), Text = Text(a),
                        SorcerySpeed = Bool(a, "sorcery"),
                        OncePerTurn = Bool(a, "oncePerTurn"),
                        OnlyOnce = Bool(a, "onlyOnce") || Bool(a, "powerUp") || IsExhaust(a),
                        Exhaust = IsExhaust(a),
                        Boast = Bool(a, "boast"),
                        PowerUp = Bool(a, "powerUp"),
                        OnlyOpponents = Bool(a, "onlyOpponents"),
                        AnyPlayer = Bool(a, "anyPlayer"),
                        OnlyAttackedPlayer = Bool(a, "onlyAttackedPlayer"),
                        ActivationCondition = a.TryGetProperty("activateIf", out var ifc) ? ParseCondition(ifc) : null,
                        IsEquip = Bool(a, "equip"),
                        // "costOptions": [{ "cost": "{3}", "label": "Pay {3}" }, { "cost": "removeCounterFrom:self", "label": "Remove a counter" }]
                        CostOptions = a.TryGetProperty("costOptions", out var cop)
                            ? cop.EnumerateArray().Select(o => (WithDiscardFilter(ParseCost(o.GetProperty("cost").GetString()!), a), o.GetProperty("label").GetString()!)).ToList()
                            : null,
                        CostReductionPer = a.TryGetProperty("costReductionPer", out var crp) ? ParseFilter(crp, ControllerFilter.You) : null,
                        CostReductionPerCountersOn = a.TryGetProperty("costReductionPerCountersOn", out var crco) ? ParseFilter(crco, ControllerFilter.You) : null,
                        CostReductionPerTargetPower = Bool(a, "costReductionPerTargetPower"),
                        CostReductionPerSourceCounter = a.TryGetProperty("costReductionPerCounter", out var crpc) ? ParseCounterKind(crpc.GetString()) : null,
                        CostReductionPerTargetCounter = Bool(a, "costReductionPerTargetCounter"),
                        CostReductionPerTargetColor = Bool(a, "costReductionPerTargetColor"),
                        XFromSacrificedManaValue = a.TryGetProperty("xFromSacrificedManaValue", out var xsm),
                        XFromExiledManaValue = Bool(a, "xFromExiledManaValue"),
                        XFromDiscardedManaValue = Bool(a, "xFromDiscardedManaValue"),
                        TargetManaValueOffset = a.TryGetProperty("xFromSacrificedManaValue", out var xso) && xso.ValueKind == JsonValueKind.Object && xso.TryGetProperty("targetOffset", out var xto) ? xto.GetInt32() : 0,
                        TargetManaValueBelowX = a.TryGetProperty("xFromSacrificedManaValue", out var xsb) && xsb.ValueKind == JsonValueKind.Object && xsb.TryGetProperty("targetBelowX", out var xtb) && xtb.GetBoolean(),
                        CostReductionIf = a.TryGetProperty("costReductionIf", out var cri) ? ParseCondition(cri) : null,
                        CostReductionIfTargetsTwoOfYours = Bool(a, "costReductionIfTargetsTwoOfYours"),
                        CostReductionIfTargets = a.TryGetProperty("costReductionIfTargets", out var crt) ? ParseFilter(crt, ControllerFilter.Any) : null,
                        OnlyChosenColorMana = Bool(a, "onlyChosenColorMana"),
                        CostReductionAmount = a.TryGetProperty("costReductionAmount", out var cra) ? cra.GetInt32() : 0,
                        CostReductionMana = a.TryGetProperty("costReductionMana", out var crm) ? ManaCost.Parse(crm.GetString()!) : null,
                        CostReductionFrom = a.TryGetProperty("costReductionFrom", out var crf) ? ParseQuantity(crf) : null,
                        MinX = a.TryGetProperty("minX", out var mnx) ? mnx.GetInt32() : 0,
                        XIs = a.TryGetProperty("xIs", out var axis) ? ParseQuantity(axis) : null,
                        CantBeCopied = Bool(a, "cantBeCopied"),
                        TapCreaturesForMana = Bool(a, "tapCreaturesForMana"),
                        Waterbend = Bool(a, "waterbend"),
                        FromCommandZone = Bool(a, "fromCommandZone"),
                        FromExile = Bool(a, "fromExile"),
                    }));
                }
                else throw new FormatException("An ability needs a \"trigger\", a \"cost\" or a \"static\".");
                // A Class's level section (rule 716.2c).
                if (a.TryGetProperty("level", out var sectionLevel)) abilities[^1] = abilities[^1] with { ClassLevel = sectionLevel.GetInt32() };
                // "Max speed — [ability]" (rule 702.178a).
                if (Bool(a, "maxSpeed")) abilities[^1] = abilities[^1] with { MaxSpeed = true };
            }
        }
        return new CardScript(
            spell,
            AbilityDefinition.InClassLevelOrder(abilities).ToList(),
            root.TryGetProperty("aura", out var aura) ? ParseTarget(aura) : null,
            Bool(root, "entersTapped"),
            root.TryGetProperty("entersWithCounters", out var counters) && counters.ValueKind == JsonValueKind.Number ? counters.GetInt32() : 0)
        {
            EntersWithXCounters = root.TryGetProperty("entersWithCounters", out var xc) && xc.ValueKind == JsonValueKind.String && xc.GetString() == "X",
            CantBeCountered = Bool(root, "uncounterable"),
            CantBeCounteredIfXAtLeast = root.TryGetProperty("uncounterableIfXAtLeast", out var ucx) ? ucx.GetInt32() : null,
            GivesControllerHexproof = Bool(root, "givesHexproof") || root.TryGetProperty("givesHexproofWhile", out _),
            GivesControllerShroud = Bool(root, "givesShroud"),
            IgnoresOpponentsHexproof = root.TryGetProperty("ignoresOpponentsHexproof", out var ioh) && ioh.ValueKind == JsonValueKind.True,
            RevealsFirstDrawEachTurn = Bool(root, "revealsFirstDrawEachTurn"),
            GivesControllerHexproofWhile = root.TryGetProperty("givesHexproofWhile", out var ghw) ? ParseCondition(ghw) : null,
            HexproofFrom = root.TryGetProperty("hexproofFrom", out var hf) ? hf.EnumerateArray().Select(x => x.GetString()!).ToList() : Array.Empty<string>(),
            PlayersCantGainLife = Bool(root, "playersCantGainLife"),
            AdditionalVotes = root.TryGetProperty("additionalVotes", out var addVotes) ? addVotes.GetInt32() : 0,
            Kicker = root.TryGetProperty("kicker", out var kicker) ? ManaCost.Parse(kicker.GetString()!) : null,
            Flashback = root.TryGetProperty("flashback", out var flashback) ? ManaCost.Parse(flashback.GetString()!) : null,
            WardMana = root.TryGetProperty("ward", out var ward) ? ManaCost.Parse(ward.GetString()!) : null,
            WardLife = root.TryGetProperty("wardLife", out var wardLife) ? wardLife.GetInt32() : 0,
            AdditionalCost = root.TryGetProperty("additionalCost", out var extra) ? ParseExtraCost(extra) : null,
            OptionalAdditionalCost = root.TryGetProperty("optionalAdditionalCost", out var optionalExtra) ? ParseExtraCost(optionalExtra) : null,
            Entwine = root.TryGetProperty("entwine", out var entw) ? ManaCost.Parse(entw.GetString()!) : null,
            MaxX = root.TryGetProperty("maxX", out var maxX) ? ParseQuantity(maxX) : null,
            SpellsHaveConvoke = root.TryGetProperty("spellsHaveConvoke", out var shcv) ? ParseFilter(shcv, ControllerFilter.Any) : null,
            CreatureSpellsHaveEmerge = Bool(root, "creatureSpellsHaveEmerge"),
            SpellsFromHandGainEvoke = root.TryGetProperty("spellsFromHandGainEvoke", out var sge) ? ParseFilter(sge.GetProperty("filter"), ControllerFilter.Any) : null,
            GrantedEvokeCost = root.TryGetProperty("spellsFromHandGainEvoke", out var sgc) ? ManaCost.Parse(sgc.GetProperty("cost").GetString()!) : null,
            SpellsHaveConspire = root.TryGetProperty("spellsHaveConspire", out var shcs) ? ParseFilter(shcs, ControllerFilter.Any) : null,
            SpellsHaveCasualty = root.TryGetProperty("spellsHaveCasualty", out var shca) ? ParseFilter(shca, ControllerFilter.Any) : null,
            SpellsHaveCasualtyN = root.TryGetProperty("spellsHaveCasualtyN", out var shcn) ? shcn.GetInt32() : 1,
            CreatureTypeChoices = root.TryGetProperty("typeChoices", out var tch) ? tch.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            Companion = root.TryGetProperty("companion", out var companion) ? ParseCompanion(companion) : null,
            CostReduction = root.TryGetProperty("costReduction", out var cr) ? ParseCostReduction(cr) : null,
            AttacksEachCombat = Bool(root, "attacksEachCombat"),
            AttacksMostLifeOpponentUnlessYouControl = root.TryGetProperty("attacksMostLifeOpponentUnless", out var amlo) ? amlo.GetString() : null,
            DoesntUntap = Bool(root, "doesntUntap"),
            MayNotUntap = Bool(root, "mayNotUntap"),
            PowerFrom = root.TryGetProperty("powerFrom", out var pf) ? ParseQuantity(pf) : null,
            ToughnessFrom = root.TryGetProperty("toughnessFrom", out var tf) ? ParseQuantity(tf) : null,
            CantBeBlockedBy = root.TryGetProperty("cantBeBlockedBy", out var cbb) ? ParseFilter(cbb, ControllerFilter.Any) : null,
            EntersWithCountersIf = root.TryGetProperty("entersWithCountersIf", out var ewc) ? ParseCondition(ewc) : null,
            // "entersWithIf": [ { "if": condition, "counters": n, "keywords": [...], "abilities": [...] } ]
            Offering = root.TryGetProperty("offering", out var offr) ? ParseFilter(offr, ControllerFilter.You) : null,
            CountersRemainExceptHandOrLibrary = Bool(root, "countersRemainExceptHandOrLibrary"),
            EntersWithIf = root.TryGetProperty("entersWithIf", out var ewi)
                ? ewi.EnumerateArray().Select(b => new EnterBonus(ParseCondition(b.GetProperty("if")), b.TryGetProperty("counters", out var ebc) ? ebc.GetInt32() : 0,
                    ParseKeywords(b) ?? Array.Empty<Keyword>(),
                    b.TryGetProperty("abilities", out var eba) ? Parse("{\"abilities\":" + eba.GetRawText() + "}").Abilities : Array.Empty<AbilityDefinition>())
                    {
                        // "counterKinds": { "trample": 1 }: counters of other kinds it enters with.
                        OtherCounters = b.TryGetProperty("counterKinds", out var ebk) ? ebk.EnumerateObject().Select(k => (ParseCounterKind(k.Name), k.Value.GetInt32())).ToList() : Array.Empty<(CounterKind, int)>(),
                    }).ToList()
                : null,
            // "entersWithMoreCounters": { "lifelink": 1 } (besides "entersWithCounters", under the same condition)
            EntersWithMoreCounters = root.TryGetProperty("entersWithMoreCounters", out var ewm)
                ? ewm.EnumerateObject().Select(k => (ParseCounterKind(k.Name), k.Value.GetInt32())).ToList() : null,
            OntoBattlefieldIfOpponentMakesYouDiscard = Bool(root, "ontoBattlefieldIfDiscarded"),
            TopOfLibraryIfOpponentMakesYouDiscard = Bool(root, "topOfLibraryIfOpponentMakesYouDiscard"),
            LibraryBottomInsteadOfDying = Bool(root, "libraryBottomInsteadOfDying"),
            TapForMana = root.TryGetProperty("tapForMana", out var tfm) ? ParseManaTypes(tfm.GetString()!) : null,
            ManaAmount = root.TryGetProperty("manaAmount", out var mam) ? mam.GetInt32() : 1,
            ManaAmountFrom = root.TryGetProperty("manaAmountFrom", out var maf) ? ParseQuantity(maf) : null,
            ManaFromChosenColor = Bool(root, "manaFromChosenColor"),
            ManaAlsoChosenColor = Bool(root, "manaAlsoChosenColor"),
            EnchantedLandExtraGreen = Bool(root, "enchantedLandExtraGreen"),
            YourForestsExtraGreen = Bool(root, "yourForestsExtraGreen"),
            YourLandsExtraGreen = Bool(root, "yourLandsExtraGreen"),
            YourLandsExtraAnyColorWhileMonarch = Bool(root, "yourLandsExtraAnyColorWhileMonarch"),
            PreventAllButOneToYourOthers = root.TryGetProperty("preventAllButOneToYourOthers", out var pab1) ? ParseFilter(pab1, ControllerFilter.Any) : null,
            PreventAllButOneToYouAnd = root.TryGetProperty("preventAllButOneToYouAnd", out var pab2) ? ParseFilter(pab2, ControllerFilter.Any) : null,
            YourCreaturesExploreTwice = Bool(root, "yourCreaturesExploreTwice"),
            YourSwampsExtraBlack = Bool(root, "yourSwampsExtraBlack"),
            UnlockCostsLess = root.TryGetProperty("unlockCostsLess", out var ucl) ? ucl.GetInt32() : 0,
            // "creatureOffBattlefield": [power, toughness, "Subtype"]
            CreatureOffBattlefield = root.TryGetProperty("creatureOffBattlefield", out var cob)
                ? new CreatureOffBattlefield(cob[0].GetInt32(), cob[1].GetInt32(), cob[2].GetString()!) : null,
            YourDyingTriggersExtra = Bool(root, "yourDyingTriggersExtra"),
            OpponentsDrawAtMostOne = Bool(root, "opponentsDrawAtMostOne"),
            AttackCostReturn = root.TryGetProperty("attackCostReturn", out var acr) ? ParseFilter(acr, ControllerFilter.You) : null,
            CantBeBlockedUnlessAllBlock = Bool(root, "cantBeBlockedUnlessAllBlock"),
            PlayersDrawAtMostOne = Bool(root, "playersDrawAtMostOne"),
            YourCreaturesAreEveryType = Bool(root, "yourCreaturesAreEveryType"),
            CreatureSpellsGainOffspring = root.TryGetProperty("creatureSpellsGainOffspring", out var csgo) ? ManaCost.Parse(csgo.GetString()!) : null,
            FirstTreasureSpellHasCascade = Bool(root, "firstTreasureSpellHasCascade"),
            FirstSpellEachTurnHasCascade = Bool(root, "firstSpellEachTurnHasCascade"),
            ChosenColorExcept = root.TryGetProperty("chooseColorOtherThan", out var cce) ? cce.GetString() : null,
            ChooseCardTypeSharedByExiled = Bool(root, "chooseCardTypeSharedByExiled"),
            LookAtOpponentsHandBeforeChoice = Bool(root, "lookAtOpponentsHandFirst"),
            CopyChosenExiledWhenAttached = Bool(root, "copyChosenExiledWhenAttached"),
            OpponentsLoseDoubleLifeDuringYourTurn = Bool(root, "opponentsLoseDoubleLifeDuringYourTurn"),
            EquippedLooksAtLibraryTop = Bool(root, "equippedLooksAtLibraryTop"),
            ChoosableCardTypes = root.TryGetProperty("chooseCardTypeFrom", out var cctf) ? cctf.EnumerateArray().Select(t => Enum.Parse<CardType>(t.GetString()!, ignoreCase: true)).ToList() : null,
            EnterNumberRange = root.TryGetProperty("numberRange", out var nrg) ? (nrg[0].GetInt32(), nrg[1].GetInt32()) : null,
            NotLegendaryIfToken = Bool(root, "notLegendaryIfToken"),
            ModularCountersPlusOne = Bool(root, "modularCountersPlusOne"),
            EscapesWithCounterChoice = root.TryGetProperty("escapesWithCounterChoice", out var ewcc) ? ewcc.EnumerateArray().Select(k => ParseCounterKind(k.GetString())).ToList() : null,
            ChooseOnEnter = root.TryGetProperty("chooseOnEnter", out var coe) ? Enum.Parse<EnterChoice>(coe.GetString()!, ignoreCase: true)
                : root.TryGetProperty("entersCounterOn", out _) ? EnterChoice.CounterOnPermanent : EnterChoice.None,
            EnterCounterOn = root.TryGetProperty("entersCounterOn", out var eco) ? ParseFilter(eco.GetProperty("filter"), ControllerFilter.You) : null,
            EnterCounterKind = root.TryGetProperty("entersCounterOn", out var eck) ? ParseCounterKind(eck.GetProperty("kind").GetString()) : CounterKind.PlusOnePlusOne,
            CountersPerChosenType = root.TryGetProperty("countersPerChosenType", out var cpt) ? ParseCounterKind(cpt.GetString()) : null,
            HexproofFromTypes = root.TryGetProperty("hexproofFromTypes", out var hft) ? ParseTypes(hft) : 0,
            ProtectionFromChosenCardType = Bool(root, "protectionFromChosenCardType"),
            AdditionalCostOptions = root.TryGetProperty("additionalCostOptions", out var aco)
                ? aco.EnumerateArray().Select(o => new CostOption(o.TryGetProperty("mana", out var om) ? ManaCost.Parse(om.GetString()!) : null,
                    o.TryGetProperty("cost", out var oc) ? ParseExtraCost(oc) : null)).ToList()
                : null,
            AlternativeCost = root.TryGetProperty("alternativeCost", out var alt)
                ? new AlternativeCost(ManaCost.Parse(alt.GetProperty("cost").GetString()!), alt.TryGetProperty("if", out var altIf) ? ParseCondition(altIf) : null)
                {
                    Extra = alt.TryGetProperty("extra", out var altExtra) ? ParseExtraCost(altExtra) : null,
                    AsThoughFlash = Bool(alt, "flash"),
                }
                : null,
            SacrificeAtCleanupIfFlashed = Bool(root, "sacrificeAtCleanupIfFlashed"),
            WinInsteadOfEmptyLibraryDraw = Bool(root, "winInsteadOfEmptyLibraryDraw"),
            FlashExtraCost = root.TryGetProperty("flashExtraCost", out var fec) && fec.ValueKind == JsonValueKind.String ? ManaCost.Parse(fec.GetString()!) : null,
            FlashExtraCostExtra = root.TryGetProperty("flashExtraCost", out var fece) && fece.ValueKind == JsonValueKind.Object ? ParseExtraCost(fece) : null,
            CostIncreaseIfTargets = root.TryGetProperty("costIncreaseIfTargets", out var ciit) ? ciit.GetProperty("amount").GetInt32() : 0,
            CostIncreaseIfTargetsFilter = root.TryGetProperty("costIncreaseIfTargets", out var ciif) ? ParseFilter(ciif.GetProperty("filter"), ControllerFilter.Any) : null,
            CastSpellsFree = root.TryGetProperty("castSpellsFree", out var csf) ? ParseFilter(csf, ControllerFilter.Any) : null,
            BlocksAsThoughReach = root.TryGetProperty("blocksAsThoughReach", out var batr) ? ParseFilter(batr, ControllerFilter.Any) : null,
            MayRevealFromHand = root.TryGetProperty("mayRevealFromHand", out var mrfh) ? ParseFilter(mrfh, ControllerFilter.Any) : null,
            AttachOnlyTo = root.TryGetProperty("attachOnlyTo", out var aot) ? ParseFilter(aot, ControllerFilter.Any) : null,
            DashCostsLess = root.TryGetProperty("dashCostsLess", out var dcl) ? dcl.GetInt32() : 0,
            Tribute = root.TryGetProperty("tribute", out var trb) ? trb.GetInt32() : 0,
            EnchantedAttackOrBlockCost = root.TryGetProperty("enchantedAttackOrBlockCost", out var eaob) ? eaob.GetInt32() : 0,
            AttackOrBlockCost = root.TryGetProperty("attackOrBlockCost", out var aobc) ? aobc.GetInt32() : 0,
            StartsOnBattlefield = Bool(root, "startsOnBattlefield"),
            OpeningHandReveal = root.TryGetProperty("openingHandReveal", out var ohr) ? Parse("{\"abilities\":[" + ohr.GetRawText() + "]}").Abilities.OfType<TriggeredAbility>().FirstOrDefault() : null,
            WebSlingingCountersFromReturned = Bool(root, "webSlingingCountersFromReturned"),
            ManaRider = root.TryGetProperty("manaRider", out var mr) ? Enum.Parse<ManaRider>(mr.GetString()!, ignoreCase: true) : ManaRider.None,
            ManaOnlyFor = root.TryGetProperty("manaOnlyFor", out var mof) ? ParseFilter(mof, ControllerFilter.Any) : null,
            EntersWithCounterKind = root.TryGetProperty("entersWithCounterKind", out var ewk) ? ParseCounterKind(ewk.GetString()) : CounterKind.PlusOnePlusOne,
            GraveyardCastCost = root.TryGetProperty("graveyardCastCost", out var gcc) ? ParseExtraCost(gcc) : null,
            GraveyardAlternativeCost = root.TryGetProperty("graveyardAlternativeCost", out var gac) ? ManaCost.Parse(gac.GetString()!) : null,
            ExtraMana = root.TryGetProperty("extraMana", out var em)
                ? em.EnumerateArray().Select(m => new ManaOption(
                    m.TryGetProperty("types", out var mt) && mt.GetString() != "chosen" ? ParseManaTypes(mt.GetString()!) : Array.Empty<ManaType>(),
                    m.TryGetProperty("amount", out var ma) ? ma.GetInt32() : 1,
                    m.TryGetProperty("onlyFor", out var mo) ? mo.ValueKind == JsonValueKind.String && mo.GetString() == "none" ? ObjectFilter.Nothing : ParseFilter(mo, ControllerFilter.Any) : null,
                    Bool(m, "abilitiesToo"))
                    {
                        OneOfEach = Bool(m, "oneOfEach"),
                        AbilitiesOnly = Bool(m, "abilitiesOnly"),
                        AnyAbility = Bool(m, "anyAbility"),
                        ForForetell = Bool(m, "forForetell"), ForClassLevels = Bool(m, "forClassLevels"),
                        ForColorlessCosts = Bool(m, "forColorlessCosts"),
                        Combination = Bool(m, "combination"),
                        LifeCost = m.TryGetProperty("lifeCost", out var mlc) ? mlc.GetInt32() : 0,
                        Rider = m.TryGetProperty("rider", out var mrd) ? Enum.Parse<ManaRider>(mrd.GetString()!, ignoreCase: true) : ManaRider.None,
                        ColorsAmongYourPermanents = Bool(m, "colorsAmongYourPermanents") || m.TryGetProperty("colorsAmong", out _),
                        ColorsAmongMatching = m.TryGetProperty("colorsAmong", out var mca) ? ParseFilter(mca, ControllerFilter.You) : null,
                        ColorsAmongLegendaryCreatureCardsInGraveyard = Bool(m, "colorsAmongGraveyardLegends"),
                        ColorsAmongGraveyardCards = Bool(m, "colorsAmongGraveyard"),
                        EachPlayerLosesLife = m.TryGetProperty("eachPlayerLosesLife", out var mepl) ? mepl.GetInt32() : 0,
                        ColorsAmongExiledWithThis = Bool(m, "colorsAmongExiledWithThis"),
                        CommanderIdentity = Bool(m, "commanderIdentity"),
                        ColorsOpponentsLandsCouldProduce = Bool(m, "opponentsLands"),
                        TypesYourLandsCouldProduce = Bool(m, "yourLands"),
                        OfYourLandsWithSubtype = m.TryGetProperty("yourLandsWithSubtype", out var mls) ? mls.GetString() : null,
                        ColorsYourBasicLandsCouldProduce = Bool(m, "yourBasicLands"),
                        DamageToController = m.TryGetProperty("damage", out var mdmg) ? mdmg.GetInt32() : 0,
                        GainLife = m.TryGetProperty("gainLife", out var mgl) ? mgl.GetInt32() : 0,
                        GainLifeIf = m.TryGetProperty("gainLifeIf", out var mgli) ? ParseCondition(mgli) : null,
                        OpponentsGainLife = m.TryGetProperty("opponentsGainLife", out var mogl) ? mogl.GetInt32() : 0,
                        ChosenColorMana = m.TryGetProperty("types", out var mtc) && mtc.GetString() == "chosen",
                        While = m.TryGetProperty("while", out var mwh) ? ParseCondition(mwh) : null,
                        RemovesCounters = m.TryGetProperty("removeCounters", out var mrc) ? ParseCounterKind(mrc.GetString()) : null,
                        ExileSelf = Bool(m, "exileSelf"),
                        EquipOnly = Bool(m, "equipOnly"),
                        PowerUpOnly = Bool(m, "powerUpOnly"),
                        ForUnlock = Bool(m, "forUnlock"),
                        ForFaceUp = Bool(m, "forFaceUp"),
                        ForMorph = Bool(m, "forMorph"),
                        AddsCounter = m.TryGetProperty("addsCounter", out var mac2) ? ParseCounterKind(mac2.GetString()) : null,
                        CopyNextInstantOrSorcery = Bool(m, "copyNextInstantOrSorcery"),
                        WhenNextCast = m.TryGetProperty("whenNextCast", out var mwn)
                            ? (ParseFilter(mwn.GetProperty("spells"), ControllerFilter.Any), new TriggeredAbility
                            {
                                Trigger = TriggerEvent.YouCastSpell, Effects = EffectList(mwn.GetProperty("effects")),
                                Text = mwn.TryGetProperty("text", out var mwt) ? mwt.GetString() ?? "" : "",
                            })
                            : null,
                        CantPayGeneric = Bool(m, "cantPayGeneric"),
                    }).ToList()
                : null,
            EntersWithCountersFrom = root.TryGetProperty("entersWithCounters", out var ewcf) && (ewcf.ValueKind == JsonValueKind.Object || (ewcf.ValueKind == JsonValueKind.String && ewcf.GetString() != "X")) ? ParseQuantity(ewcf) : null,
            AsTurnedFaceUpCounters = root.TryGetProperty("asTurnedFaceUpCounters", out var atfu) ? ParseQuantity(atfu) : null,
            TurnFaceUpReduction = root.TryGetProperty("turnFaceUpReduction", out var tfur) ? ParseQuantity(tfur) : null,
            Adventure = root.TryGetProperty("adventure", out var adv) ? Parse(adv.GetRawText()) : null,
            Back = root.TryGetProperty("back", out var backFace) ? Parse(backFace.GetRawText()) : null,
            Gift = root.TryGetProperty("gift", out var gift) && !(gift.ValueKind == JsonValueKind.String && gift.GetString() is "card" or "extraTurn") ? ParseToken(gift) : null,
            GiftExtraTurn = root.TryGetProperty("gift", out var giftTurn) && giftTurn.ValueKind == JsonValueKind.String && giftTurn.GetString() == "extraTurn",
            GiftCard = root.TryGetProperty("gift", out var giftCard) && giftCard.ValueKind == JsonValueKind.String && giftCard.GetString() == "card",
            GiftTapped = Bool(root, "giftTapped"),
            FlashIf = root.TryGetProperty("flashIf", out var fli) ? ParseCondition(fli) : null,
            FlashIfTargets = root.TryGetProperty("flashIfTargets", out var flt) ? ParseFilter(flt, ControllerFilter.Any) : null,
            AttackTax = root.TryGetProperty("attackTax", out var atx) && atx.ValueKind == JsonValueKind.String ? ManaCost.Parse(atx.GetString()!) : null,
            AttackTaxFrom = root.TryGetProperty("attackTax", out var atq) && atq.ValueKind != JsonValueKind.String ? ParseQuantity(atq) : null,
            AttackTaxIf = root.TryGetProperty("attackTaxIf", out var ati) ? ParseCondition(ati) : null,
            BlockTax = root.TryGetProperty("blockTax", out var btx) ? ManaCost.Parse(btx.GetString()!) : null,
            BlockTaxIf = root.TryGetProperty("blockTaxIf", out var bti) ? ParseCondition(bti) : null,
            CantBeTargetedBy = root.TryGetProperty("cantBeTargetedBy", out var cbtb) ? ParseFilter(cbtb, ControllerFilter.Any)
                : root.TryGetProperty("cantBeTargetedByOpponentsAbilities", out var cbto) ? ParseFilter(cbto, ControllerFilter.Any)
                : root.TryGetProperty("cantBeTargetedBySpells", out var cbts) ? ParseFilter(cbts, ControllerFilter.Any) : null,
            CantBeTargetedByOnlyOpponents = Bool(root, "cantBeTargetedByOnlyOpponents"),
            CantBeTargetedByOnlySpells = root.TryGetProperty("cantBeTargetedBySpells", out _),
            CounterBecomesExileAndPlay = root.TryGetProperty("counterBecomesExileAndPlay", out var cbep) && cbep.GetBoolean(),
            PreventsDamageToSelfSourceControllerDraws = root.TryGetProperty("preventsDamageToSelfSourceControllerDraws", out var pdsd) && pdsd.GetBoolean(),
            CantBeTargetedByOnlyOpponentsAbilities = root.TryGetProperty("cantBeTargetedByOpponentsAbilities", out _),
            CastFromExileItself = Bool(root, "castFromExile"),
            CantBeCounteredIf = root.TryGetProperty("uncounterableIf", out var ucif) ? ParseCondition(ucif) : null,
            AdditionalLandPlayIf = root.TryGetProperty("additionalLandPlayIf", out var alp) ? ParseCondition(alp) : null,
            EntersTappedUnless = root.TryGetProperty("entersTappedUnless", out var etu) ? ParseCondition(etu) : null,
            EntersPrepared = Bool(root, "entersPrepared"),
            ExtraProwess = root.TryGetProperty("extraProwess", out var xpw) ? xpw.GetInt32() : 0,
            CastOnlyIf = root.TryGetProperty("castOnlyIf", out var coi) ? ParseCondition(coi) : null,
            EnteringArtifactsAndCreaturesDontTrigger = Bool(root, "enteringArtifactsAndCreaturesDontTrigger"),
            EnteringCreaturesDontTrigger = Bool(root, "enteringCreaturesDontTrigger"),
            AllExiledInsteadOfGraveyard = Bool(root, "allExiledInsteadOfGraveyard"),
            ExiledInsteadOfGraveyard = root.TryGetProperty("exiledInsteadOfGraveyard", out var eiog) ? ParseFilter(eiog, ControllerFilter.Any) : null,
            LoyaltyAbilitiesCostExtra = root.TryGetProperty("loyaltyAbilitiesCostExtra", out var lace) ? lace.GetInt32() : 0,
            YourInstantsAndSorceriesHaveSplitSecond = Bool(root, "yourInstantsAndSorceriesHaveSplitSecond"),
            SplitSecondIfKicked = Bool(root, "splitSecondIfKicked"),
            NoSpellsOrAbilitiesDuringCombat = Bool(root, "noSpellsOrAbilitiesDuringCombat"),
            YourPlaneswalkersSurviveZeroLoyalty = Bool(root, "yourPlaneswalkersSurviveZeroLoyalty"),
            ArtifactTokensBecomeDragons = Bool(root, "artifactTokensBecomeDragons"),
            ClueFoodTreasureEach = Bool(root, "clueFoodTreasureEach"),
            TokensPlusThatManySquirrels = Bool(root, "tokensPlusThatManySquirrels"),
            FirstTokensCopyEquipped = Bool(root, "firstTokensCopyEquipped"),
            FirstTokensCopyChosenCreatureOnYourTurn = Bool(root, "firstTokensCopyChosenCreatureOnYourTurn"),
            FirstTokensCopyEnchanted = Bool(root, "firstTokensCopyEnchanted"),
            ProliferateTwice = Bool(root, "proliferateTwice"),
            PreventCombatDamageToYourAttackers = Bool(root, "preventCombatDamageToYourAttackers"),
            YourCreaturesActivateAsThoughHaste = Bool(root, "yourCreaturesActivateAsThoughHaste"),
            EverythingIsChosenColor = Bool(root, "everythingIsChosenColor"),
            EverythingIsColorless = Bool(root, "everythingIsColorless"),
            PlayersSpendManaAsAnyColor = Bool(root, "playersSpendManaAsAnyColor"),
            ExtraEnergy = Bool(root, "extraEnergy"),
            DoubleEnergy = Bool(root, "doubleEnergy"),
            SpellsHaveDemonstrate = root.TryGetProperty("spellsHaveDemonstrate", out var shd) ? ParseFilter(shd, ControllerFilter.Any) : null,
            LandsTappedProduceBlackInstead = Bool(root, "landsTappedProduceBlackInstead"),
            LandsTappedForTwoProduceColorless = Bool(root, "landsTappedForTwoProduceColorless"),
            AllCreaturesBlockIfAble = Bool(root, "allCreaturesBlockIfAble"),
            AttackingPlayerChoosesBlocks = Bool(root, "attackingPlayerChoosesBlocks"),
            CastExiledWithThis = root.TryGetProperty("castExiledWithThis", out var cewt) ? ParseFilter(cewt.GetProperty("filter"), ControllerFilter.Any) : null,
            CastExiledWithThisYourTurn = root.TryGetProperty("castExiledWithThis", out var cewy) && Bool(cewy, "yourTurn"),
            CastExiledWithThisEachPlayerNotOwned = root.TryGetProperty("castExiledWithThis", out var cewn) && Bool(cewn, "eachPlayerNotOwned"),
            CastExiledWithThisAnyMana = root.TryGetProperty("castExiledWithThis", out var cewam) && Bool(cewam, "anyMana"),
            // "emerge": "{6}{U}"; "spellsHaveProwl": { "filter": f, "cost": "{2}{R}" }
            Emerge = root.TryGetProperty("emerge", out var emg) ? Engine.Mana.ManaCost.Parse(emg.GetString()!) : null,
            EmergeFromArtifact = root.TryGetProperty("emergeFrom", out var emf) && emf.GetString() == "artifact",
            Prowl = root.TryGetProperty("prowl", out var prw) ? Engine.Mana.ManaCost.Parse(prw.GetString()!) : null,
            // "oneAttackerAgainstYou": condition; "sacrificeAnyReduction": 2 (with "additionalSacrificeAny")
            OneAttackerAgainstYouWhile = root.TryGetProperty("oneAttackerAgainstYou", out var oaay) ? ParseCondition(oaay) : null,
            SacrificeAnyReductionEach = root.TryGetProperty("sacrificeAnyReduction", out var sare) ? sare.GetInt32() : 1,
            ProwlGrantedTo = root.TryGetProperty("spellsHaveProwl", out var shp) ? ParseFilter(shp.GetProperty("filter"), ControllerFilter.Any) : null,
            GrantedProwlCost = root.TryGetProperty("spellsHaveProwl", out var shpc) ? Engine.Mana.ManaCost.Parse(shpc.GetProperty("cost").GetString()!) : null,
            OthersEnterWithCounterKindsOfThis = root.TryGetProperty("othersEnterWithCounterKindsOfThis", out var oewk) ? ParseFilter(oewk, ControllerFilter.Any) : null,
            EntersDiscardingForKeywordCounters = root.TryGetProperty("entersDiscardingForKeywordCounters", out var edkc) ? ParseFilter(edkc, ControllerFilter.Any) : null,
            CastExiledWithThisFinality = root.TryGetProperty("castExiledWithThis", out var cewf) && Bool(cewf, "finality"),
            CastExiledWithThisExtra = root.TryGetProperty("castExiledWithThis", out var cewe) && cewe.TryGetProperty("extra", out var cewx) ? ParseExtraCost(cewx) : null,
            CastExiledWithThisPlay = root.TryGetProperty("castExiledWithThis", out var cewp) && Bool(cewp, "play"),
            CastExiledWithThisAnyOwner = root.TryGetProperty("castExiledWithThis", out var cewao) && Bool(cewao, "anyOwner"),
            CastExiledWithThisOneSpellPerTurn = root.TryGetProperty("castExiledWithThis", out var cewos) && Bool(cewos, "oneSpellPerTurn"),
            CastExiledWithThisWhile = root.TryGetProperty("castExiledWithThis", out var cewc) && cewc.TryGetProperty("while", out var cewcc) ? ParseCondition(cewcc) : null,
            ArtifactsAndLandsEnterTapped = Bool(root, "artifactsAndLandsEnterTapped"),
            NonbasicLandsEnterTapped = Bool(root, "nonbasicLandsEnterTapped"),
            OpponentsNonbasicLandsEnterTapped = Bool(root, "opponentsNonbasicLandsEnterTapped"),
            AlsoSubtypes = root.TryGetProperty("alsoSubtypes", out var alst) ? alst.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            OpponentsArtifactsAndCreaturesEnterTapped = Bool(root, "opponentsArtifactsAndCreaturesEnterTapped"),
            OpponentsArtifactsEnterTapped = Bool(root, "opponentsArtifactsEnterTapped"),
            GraveyardCardsCantBeTargeted = Bool(root, "graveyardCardsCantBeTargeted"),
            DoublesEveryonesTokens = Bool(root, "doublesEveryonesTokens"),
            RedNoncombatDamageAtLeastPower = Bool(root, "redNoncombatDamageAtLeastPower"),
            ScryBeforeExplore = Bool(root, "scryBeforeExplore"),
            DrawBeforeConnive = Bool(root, "drawBeforeConnive"),
            PowerUpExtraActivation = Bool(root, "powerUpExtraActivation"),
            FreeFirstPowerUp = Bool(root, "freeFirstPowerUp"),
            TriplesYourCreatureTokens = Bool(root, "triplesYourCreatureTokens"),
            DoublesPlusOneCountersOnAnyCreature = Bool(root, "doublesPlusOneCountersOnAnyCreature"),
            TriplesDamageOfYourSources = Bool(root, "triplesDamageOfYourSources"),
            DoublesDamageOfYourSources = Bool(root, "doublesDamageOfYourSources"),
            DoublesAllDamage = Bool(root, "doublesAllDamage"),
            DoublesDamageToOpponents = Bool(root, "doublesDamageToOpponents"),
            SurveilExtraCards = root.TryGetProperty("surveilExtraCards", out var sxc) ? sxc.GetInt32() : 0,
            PlaySurveilledForLife = Bool(root, "playSurveilledForLife"),
            DoublesDamageToOpponentsPermanents = Bool(root, "doublesDamageToOpponentsAndTheirPermanents"),
            PreventsHalfDamageToYou = Bool(root, "preventsHalfDamageToYou"),
            DamageToYouAsInfectAtZeroLife = Bool(root, "damageToYouAsInfectAtZeroLife"),
            CreaturesDontUntap = Bool(root, "creaturesDontUntap"),
            UntapAtMostOneNonbasicLand = Bool(root, "untapAtMostOneNonbasicLand"),
            UntapAtMostOneCreature = Bool(root, "untapAtMostOneCreature"),
            NoncombatDamageToOpponentsCreaturesAsMinusCounters = Bool(root, "noncombatDamageToOpponentsCreaturesAsMinusCounters"),
            YourCreaturesMinusCountersMinusOne = Bool(root, "yourCreaturesMinusCountersMinusOne"),
            OpponentsSearchTopOnly = root.TryGetProperty("opponentsSearchTopOnly", out var m2n) ? m2n.GetInt32() : 0,
            FreeCyclingWithHandSize = root.TryGetProperty("freeCyclingWithHandSize", out var m3n) ? m3n.GetInt32() : 0,
            NoCountersOnPlayersOrMostPermanents = Bool(root, "noCountersOnPlayersOrMostPermanents"),
            EnchantedPlayerOnlyManaAndLoyaltyAbilities = Bool(root, "enchantedPlayerOnlyManaAndLoyaltyAbilities"),
            YourCyclingCardsExiledUnlessCycled = Bool(root, "yourCyclingCardsExiledUnlessCycled"),
            CastFromGraveyardMatching = root.TryGetProperty("castFromGraveyardMatching", out var m7n) ? ParseFilter(m7n, ControllerFilter.Any) : null,
            UntapAtMost = root.TryGetProperty("untapAtMost", out var uam) ? uam.GetInt32() : 0,
            UntapAtMostWhileUntapped = Bool(root, "untapAtMostWhileUntapped"),
            OpponentsUntapAtMost = root.TryGetProperty("opponentsUntapAtMost", out var oum) ? oum.GetInt32() : 0,
            YourMaximumHandSizeFrom = root.TryGetProperty("yourMaximumHandSizeFrom", out var ymhf) ? ParseQuantity(ymhf) : null,
            CountersPlusOneByAnyone = Bool(root, "countersPlusOneByAnyone"),
            YourPlayerCountersPlusOne = Bool(root, "yourPlayerCountersPlusOne"),
            CreatureCardsInGraveyardsAndLibrariesCantEnter = Bool(root, "creatureCardsInGraveyardsAndLibrariesCantEnter"),
            PlayersCantCastFromGraveyardsOrLibraries = Bool(root, "playersCantCastFromGraveyardsOrLibraries"),
            OneNonartifactSpellEachTurn = Bool(root, "oneNonartifactSpellEachTurn"),
            ExtraGreenWhenYouTapCreatureForMana = Bool(root, "extraGreenWhenYouTapCreatureForMana"),
            FreeUpToTimeCountersOncePerTurn = Bool(root, "freeUpToTimeCountersOncePerTurn"),
            YourCreaturesCantHaveMinusCounters = Bool(root, "yourCreaturesCantHaveMinusCounters"),
            UnspentManaBecomesColorless = Bool(root, "unspentManaBecomesColorless"),
            UnspentManaBecomesRed = Bool(root, "unspentManaBecomesRed"),
            SkipYourDrawStep = Bool(root, "skipYourDrawStep"),
            YourMaximumHandSize = root.TryGetProperty("yourMaximumHandSize", out var ymh) ? ymh.GetInt32() : null,
            Vanishing = root.TryGetProperty("vanishing", out var van) ? van.GetInt32() : 0,
            // "Impending 4—{2}{W}{W}": { "count": 4, "cost": "{2}{W}{W}" }.
            Impending = root.TryGetProperty("impending", out var imp) ? ManaCost.Parse(imp.GetProperty("cost").GetString()!) : null,
            ImpendingCount = root.TryGetProperty("impending", out var imc) ? imc.GetProperty("count").GetInt32() : 0,
            Morph = root.TryGetProperty("morph", out var mor) ? ManaCost.Parse(mor.GetString()!) : null,
            CopyGetsVanishingIfNone = root.TryGetProperty("copyGetsVanishingIfNone", out var cgv) ? cgv.GetInt32() : 0,
            CastFromHandFreeUpTo = root.TryGetProperty("castFromHandFreeUpTo", out var cfh) ? ParseQuantity(cfh) : null,
            CastExiledWithThisIf = root.TryGetProperty("castExiledWithThisIf", out var cew) ? ParseCondition(cew) : null,
            Prepare = root.TryGetProperty("prepare", out var prep) ? Parse(prep.GetRawText()) : null,
            EquipDiscount = root.TryGetProperty("equipDiscount", out var eqd) ? eqd.GetInt32() : 0,
            FreeFirstEquipIf = root.TryGetProperty("freeFirstEquipIf", out var ffe) ? ParseCondition(ffe) : null,
            ManaOnlyForAbilitiesToo = Bool(root, "manaOnlyForAbilitiesToo"),
            ManaOnlyForAnyAbility = Bool(root, "manaOnlyForAnyAbility"),
            ManaOnlyForXCosts = Bool(root, "manaOnlyForXCosts"),
            WardCost = root.TryGetProperty("wardCost", out var wc) ? ParseExtraCost(wc) : null,
            WardCostOrMana = root.TryGetProperty("wardCostOrMana", out var wcm) ? ManaCost.Parse(wcm.GetString()!) : null,
            MinimumBlockers = root.TryGetProperty("minimumBlockers", out var mb) ? mb.GetInt32() : 0,
            OthersEnterWithCounters = root.TryGetProperty("othersEnterWithCounters", out var oec) ? ParseQuantity(oec) : null,
            OthersEnterCounterKind = root.TryGetProperty("othersEnterCounterKind", out var oeck) ? ParseCounterKind(oeck.GetString()) : null,
            Cascade = root.TryGetProperty("cascade", out var cas) ? cas.GetInt32() : 0,
            CascadeIf = root.TryGetProperty("cascadeIf", out var casIf) ? ParseCondition(casIf) : null,
            EnterLife = root.TryGetProperty("enterLife", out var el) ? el.GetInt32() : 0,
            OpponentsCantGainLife = Bool(root, "opponentsCantGainLife"),
            CardRulesClassLevel = root.TryGetProperty("cardRulesLevel", out var crl) ? crl.GetInt32() : 0,
            DoublesCountersYouPut = Bool(root, "doublesCountersYouPut"),
            DoublesCountersOnYour = root.TryGetProperty("doublesCountersOnYour", out var dcy) ? ParseFilter(dcy, ControllerFilter.Any) : null,
            DoublesCountersYouPutOnYour = root.TryGetProperty("doublesCountersYouPutOnYour", out var dcyp) ? ParseFilter(dcyp, ControllerFilter.Any) : null,
            DoublesCountersYouPutKind = root.TryGetProperty("doublesCountersYouPutKind", out var dcyk) ? ParseCounterKind(dcyk.GetString()) : null,
            DamageCantBePrevented = Bool(root, "damageCantBePrevented"),
            CombatDamageCantBePrevented = Bool(root, "combatDamageCantBePrevented"),
            StationsWithToughness = Bool(root, "stationsWithToughness"),
            YourCreatureSpellsCantBeCountered = Bool(root, "yourCreatureSpellsCantBeCountered"),
            YourEnchantmentSpellsCantBeCountered = Bool(root, "yourEnchantmentSpellsCantBeCountered"),
            YourInstantSorcerySpellsHaveLifelink = Bool(root, "yourInstantSorcerySpellsHaveLifelink"),
            YourSpellsHaveLifelink = root.TryGetProperty("yourSpellsHaveLifelink", out var yshl) ? ParseFilter(yshl, ControllerFilter.Any) : null,
            AsCastCondition = root.TryGetProperty("asCastCondition", out var acc) ? ParseCondition(acc) : null,
            AsCastQuantity = root.TryGetProperty("asCastQuantity", out var asCastQty) ? ParseQuantity(asCastQty) : null,
            CastSacrificeAny = root.TryGetProperty("additionalSacrificeAny", out var asa) ? ParseFilter(asa, ControllerFilter.You) : null,
            CastExileFromHandAny = root.TryGetProperty("additionalExileFromHandAny", out var aefa) ? ParseFilter(aefa, ControllerFilter.Any) : null,
            CastTapAny = root.TryGetProperty("additionalTapAny", out var ata) ? ParseFilter(ata, ControllerFilter.You) : null,
            SacrificeAnyNoReduction = Bool(root, "sacrificeAnyNoReduction"),
            CopyPerSacrificed = Bool(root, "copyPerSacrificed"),
            GraveyardCastFilter = root.TryGetProperty("castFromGraveyard", out var cfgy) ? ParseFilter(cfgy, ControllerFilter.Any) : null,
            GraveyardCastExtra = root.TryGetProperty("castFromGraveyardCost", out var cfgc) ? ParseExtraCost(cfgc) : null,
            GraveyardCastWhile = root.TryGetProperty("castFromGraveyardWhile", out var cfgw) ? ParseCondition(cfgw) : null,
            GraveyardCastRightFinality = Bool(root, "castFromGraveyardFinality"),
            CantBeCopied = Bool(root, "cantBeCopied"),
            EnterReveal = root.TryGetProperty("enterReveal", out var erv) ? ParseFilter(erv, ControllerFilter.Any) : null,
            EnterUntappedIfControl = root.TryGetProperty("enterUntappedIfControl", out var euic) ? ParseFilter(euic, ControllerFilter.Any) : null,
            EnterAlsoChooseColor = Bool(root, "enterAlsoChooseColor"),
            Multikicker = root.TryGetProperty("multikicker", out var mk) ? ManaCost.Parse(mk.GetString()!) : null,
            Replicate = root.TryGetProperty("replicate", out var rpl) ? ManaCost.Parse(rpl.GetString()!) : null,
            ReplicateEnergy = root.TryGetProperty("replicateEnergy", out var rple) ? rple.GetInt32() : 0,
            OthersBloodthirst = root.TryGetProperty("othersHaveBloodthirst", out var ohb) ? ohb.GetInt32() : 0,
            OthersBloodthirstFilter = root.TryGetProperty("othersBloodthirstFilter", out var obf) ? ParseFilter(obf, ControllerFilter.Any) : null,
            Squad = root.TryGetProperty("squad", out var sqd) ? ManaCost.Parse(sqd.GetString()!) : null,
            Dash = root.TryGetProperty("dash", out var dsh) ? ManaCost.Parse(dsh.GetString()!) : null,
            Warp = root.TryGetProperty("warp", out var wrp) ? ManaCost.Parse(wrp.GetString()!) : null,
            Blitz = root.TryGetProperty("blitz", out var blz) ? ManaCost.Parse(blz.GetString()!) : null,
            BlitzExtra = root.TryGetProperty("blitzExtra", out var blx) ? ParseExtraCost(blx) : null,
            BlitzFromGraveyard = Bool(root, "blitzFromGraveyard"),
            BestowExtra = root.TryGetProperty("bestowExtra", out var bex) ? ParseExtraCost(bex) : null,
            BestowFromGraveyard = Bool(root, "bestowFromGraveyard"),
            MutateFromGraveyard = Bool(root, "mutateFromGraveyard"),
            WarpFromGraveyard = Bool(root, "warpFromGraveyard"),
            FirstSpellEachTurnFree = Bool(root, "firstSpellEachTurnFree"),
            PermanentSpellsForEnergy = root.TryGetProperty("permanentSpellsForEnergy", out var psfe) ? psfe.GetInt32() : 0,
            // "spellsForEnergy": { "filter": f, "energy": 1, "flash": true }
            SpellsForEnergy = root.TryGetProperty("spellsForEnergy", out var sfe)
                ? new SpellsForEnergyGrant(ParseFilter(sfe.GetProperty("filter"), ControllerFilter.Any), sfe.TryGetProperty("energy", out var sfen) ? sfen.GetInt32() : 1,
                    sfe.TryGetProperty("flash", out var sffl) && sffl.GetBoolean())
                : null,
            SpellsForEvidence = root.TryGetProperty("spellsForEvidence", out var sfev) ? sfev.GetInt32() : 0,
            Sneak = root.TryGetProperty("sneak", out var snk) ? ManaCost.Parse(snk.GetString()!) : null,
            GraveyardSneak = root.TryGetProperty("graveyardSneak", out var gsn) ? (ParseFilter(gsn.GetProperty("filter"), ControllerFilter.Any), ManaCost.Parse(gsn.GetProperty("cost").GetString()!)) : null,
            GrantsWarp = root.TryGetProperty("grantsWarp", out var gw) ? (ParseFilter(gw.GetProperty("filter"), ControllerFilter.Any), ManaCost.Parse(gw.GetProperty("cost").GetString()!)) : null,
            GrantsWebSlinging = root.TryGetProperty("grantsWebSlinging", out var gws) ? (ParseFilter(gws.GetProperty("filter"), ControllerFilter.Any), ManaCost.Parse(gws.GetProperty("cost").GetString()!)) : null,
            Splice = root.TryGetProperty("splice", out var spl) ? ManaCost.Parse(spl.GetString()!) : null,
            // "spliceExtra": the non-mana part of the splice cost ("Splice onto Arcane—Exile four cards from your graveyard").
            SpliceExtraCost = root.TryGetProperty("spliceExtra", out var splx) ? ParseExtraCost(splx) : null,
            Miracle = root.TryGetProperty("miracle", out var mir) ? ManaCost.Parse(mir.GetString()!) : null,
            Storm = Bool(root, "storm"),
            Undaunted = Bool(root, "undaunted"),
            Delve = Bool(root, "delve"),
            Conspire = Bool(root, "conspire"),
            Exert = Bool(root, "exert"),
            PayXLife = Bool(root, "payXLife"),
            XCountersTimes = root.TryGetProperty("entersWithXCountersTimes", out var xct) ? xct.GetInt32() : 0,
            ExtraXCountersIfXAtLeast = root.TryGetProperty("extraXCountersIfXAtLeast", out var exc) ? exc.GetInt32() : 0,
            FlashbackExtra = root.TryGetProperty("flashbackExtra", out var fbe) ? ParseExtraCost(fbe) : null,
            FlashbackExilesX = Bool(root, "flashbackExilesX"),
            FlashbackReduction = root.TryGetProperty("flashbackReduction", out var fbr) ? ParseQuantity(fbr) : null,
            Split = root.TryGetProperty("split", out var spl2) ? spl2.EnumerateArray().Select(h => Parse(h.GetRawText())).ToList() : null,
            CantBeSacrificed = Bool(root, "cantBeSacrificed"),
            CantCastDuringFirstTurns = root.TryGetProperty("cantCastDuringFirstTurns", out var ccft) ? ccft.GetInt32() : 0,
            GraveyardCastIf = root.TryGetProperty("graveyardCastIf", out var gci) ? ParseCondition(gci) : null,
            GraveyardCastMoreFor = root.TryGetProperty("graveyardCastMoreFor", out var gcmf) ? ParseQuantity(gcmf) : null,
            GrantsRetraceInGraveyard = root.TryGetProperty("grantsRetraceInGraveyard", out var grig) ? ParseFilter(grig, ControllerFilter.Any) : null,
            GrantsRetraceYourTurnOnly = Bool(root, "retraceYourTurnOnly"),
            GraveyardLandsHaveDredge = root.TryGetProperty("graveyardLandsHaveDredge", out var glhd) ? glhd.GetInt32() : 0,
            GraveyardCastFinality = Bool(root, "graveyardCastFinality"),
            Escalate = root.TryGetProperty("escalate", out var esc) ? ManaCost.Parse(esc.GetString()!) : null,
            EscalateExtra = root.TryGetProperty("escalateExtra", out var escx) ? ParseExtraCost(escx) : null,
            Improvise = Bool(root, "improvise"),
            AttackTaxPlayerOnly = Bool(root, "attackTaxPlayerOnly"),
            AttackTaxFilter = root.TryGetProperty("attackTaxFilter", out var atf) ? ParseFilter(atf, ControllerFilter.Any) : null,
            AttackTaxPerCounter = Bool(root, "attackTaxPerCounter"),
            EntersAsCopyUntilEndOfTurn = Bool(root, "entersAsCopyUntilEndOfTurn"),
            EntersAsCopyWithHaste = Bool(root, "entersAsCopyWithHaste"),
            EntersAsCopyFromGraveyards = Bool(root, "entersAsCopyFromGraveyards"),
            EntersAsCopyExilingTwo = Bool(root, "entersAsCopyExilingTwo"),
            EntersAsCopyKeepName = Bool(root, "entersAsCopyKeepName"),
            CopyAsTurnedFaceUp = Bool(root, "copyAsTurnedFaceUp"),
            EntersAsCopyIfEmbalmed = Bool(root, "entersAsCopyIfEmbalmed"),
            OpponentsMustAttackYouWithOne = Bool(root, "opponentsMustAttackYouWithOne"),
            BecomesDayAsItEnters = Bool(root, "becomesDayAsItEnters"),
            EnchantedPlayersCreaturesEnterTapped = Bool(root, "enchantedPlayersCreaturesEnterTapped"),
            NotesLifeAsItEnters = Bool(root, "notesLifeAsItEnters"),
            PreventsSpellDamageToYouAndOtherPermanents = Bool(root, "preventsSpellDamageToYouAndOtherPermanents"),
            ExilesOpponentsDying = Bool(root, "exilesOpponentsDying"),
            CastExiledWithThisFree = root.TryGetProperty("castExiledWithThis", out var cewfr) && Bool(cewfr, "free"),
            CastExiledWithThisOncePerTurn = root.TryGetProperty("castExiledWithThis", out var cewon) && Bool(cewon, "oncePerTurn"),
            SpellDamageToOpponentsPlus = root.TryGetProperty("spellDamageToOpponentsPlus", out var sdop) ? sdop.GetInt32() : null,
            ZeroLifeTransformsInto = root.TryGetProperty("zeroLifeTransformsInto", out var zlti) ? zlti.GetInt32() : null,
            PlaysOwnExiledWithCounterKind = root.TryGetProperty("playsOwnExiledWithCounter", out var poec) ? ParseCounterKind(poec.GetString()) : null,
            OthersEnterWithCountersIf = root.TryGetProperty("othersEnterIf", out var oeif) ? ParseCondition(oeif) : null,
            CastExileGraveyardAny = root.TryGetProperty("additionalExileAnyFromGraveyard", out var aeag) ? new ExileAnyFromGraveyard(ParseFilter(aeag.GetProperty("filter"), ControllerFilter.Any), aeag.GetProperty("reducesEach").GetInt32()) : null,
            PreventsDamageToSelfRemovingCounters = root.TryGetProperty("preventsDamageToSelfRemovingCounters", out var pdrc) ? new TriggeredAbility { Trigger = TriggerEvent.Reflexive, Targets = Targets(pdrc), Effects = Effects(pdrc), Text = Text(pdrc) } : null,
            MadnessExtra = root.TryGetProperty("madnessExtra", out var madx) ? ParseExtraCost(madx) : null,
            OpponentsCantCastEvenManaValues = Bool(root, "opponentsCantCastEvenManaValues"),
            RollsExtraDie = Bool(root, "rollsExtraDie"),
            Precincts = ParsePrecincts(root),
            Apex = ParseApex(root),
            CastExiledWithThisAnyColor = root.TryGetProperty("castExiledWithThis", out var cewac) && Bool(cewac, "anyColorMana"),
            CastExiledWithThisEachPlayer = root.TryGetProperty("castExiledWithThis", out var cewep) && Bool(cewep, "eachPlayer"),
            EntersRollingCounters = root.TryGetProperty("entersRollingCounters", out var erlc) ? (erlc.GetProperty("die").GetInt32(), ParseQuantity(erlc.GetProperty("count"))) : null,
            ExilesYourDying = root.TryGetProperty("exilesYourDying", out var eyd) ? ParseFilter(eyd, ControllerFilter.Any) : null,
            FirstExileSpellEachTurnHasCascade = Bool(root, "firstExileSpellEachTurnHasCascade"),
            RoomAbilitiesTriggerAgain = Bool(root, "roomAbilitiesTriggerAgain"),
            OpponentsVentureOncePerTurn = Bool(root, "opponentsVentureOncePerTurn"),
            OpponentsCantBlockWith = root.TryGetProperty("opponentsCantBlockWith", out var ocbw) ? ParseFilter(ocbw, ControllerFilter.Any) : null,
            EntersMayPay = root.TryGetProperty("entersMayPay", out var emp) ? new EntersMayPay(ParseExtraCost(emp.GetProperty("cost")), emp.GetProperty("counters").GetInt32(), (emp.GetProperty("question").GetString()!)) : null,
            PlayersCantCastFromGraveyards = Bool(root, "playersCantCastFromGraveyards"),
            GraveyardCardAbilitiesCantBeActivated = Bool(root, "graveyardCardAbilitiesCantBeActivated"),
            DoublesOwnCombatDamageToPlayers = Bool(root, "doublesOwnCombatDamageToPlayers"),
            EntersAsCopyIf = root.TryGetProperty("entersAsCopyIf", out var eacIf) ? ParseCondition(eacIf) : null,
            CantBeAttackedWhileAttached = Bool(root, "cantBeAttackedWhileAttached"),
            // "asEntersExileFromGraveyard": { "filter": f, "countersEach": 3 }: exile up to X such cards from your graveyard as it enters.
            AsEntersExileFromGraveyard = root.TryGetProperty("asEntersExileFromGraveyard", out var aeeg) ? ParseFilter(aeeg.GetProperty("filter"), ControllerFilter.Any) : null,
            AsEntersExileCountersEach = root.TryGetProperty("asEntersExileFromGraveyard", out var aeec) && aeec.TryGetProperty("countersEach", out var aeecn) ? aeecn.GetInt32() : 0,
            AsEntersExileOneFromAnyGraveyard = root.TryGetProperty("asEntersExileFromGraveyard", out var aeeo) && aeeo.TryGetProperty("oneFromAnyGraveyard", out var aeeon) && aeeon.GetBoolean(),
            AsEntersExileAnyNumber = root.TryGetProperty("asEntersExileFromGraveyard", out var aeea) && aeea.TryGetProperty("anyNumber", out var aeean) && aeean.GetBoolean(),
            AsEntersExileOneFromYourGraveyard = root.TryGetProperty("asEntersExileFromGraveyard", out var aeey) && aeey.TryGetProperty("oneFromYourGraveyard", out var aeeyn) && aeeyn.GetBoolean(),
            DamageHealsOtherDamage = Bool(root, "damageHealsOtherDamage"),
            EntersAsCopyPower = root.TryGetProperty("entersAsCopySetPT", out var eapt) ? eapt[0].GetInt32() : null,
            EntersAsCopyToughness = root.TryGetProperty("entersAsCopySetPT", out var eatt) ? eatt[1].GetInt32() : null,
            EntersAsCopyExileOriginal = Bool(root, "entersAsCopyExileOriginal"),
            EntersTappedAsCopy = Bool(root, "entersTappedAsCopy"),
            EntersAsCopyAddTypes = root.TryGetProperty("entersAsCopyAddTypes", out var eact) ? ParseTypes(eact) : 0,
            EntersAsCopySetTypes = root.TryGetProperty("entersAsCopySetTypes", out var east) ? ParseTypes(east) : null,
            EntersAsCopyAddSubtypes = root.TryGetProperty("entersAsCopyAddSubtypes", out var eacs) ? eacs.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            EntersAsCopyAddKeywords = root.TryGetProperty("entersAsCopyAddKeywords", out var eack) ? eack.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            EntersAsCopyAddAbilities = root.TryGetProperty("entersAsCopyAddAbilities", out var eaca) ? Parse("{\"abilities\":" + eaca.GetRawText() + "}").Abilities : null,
            OthersEnterWithCountersFilter = root.TryGetProperty("othersEnterFilter", out var oef) ? ParseFilter(oef, ControllerFilter.Any) : null,
            OthersEnterAnyType = Bool(root, "othersEnterAnyType"),
            // "othersEnterIfManaValueAbove": [4, 3]: an entering permanent with mana value above 4 gets 3 instead.
            OthersEnterManaValueAbove = root.TryGetProperty("othersEnterIfManaValueAbove", out var oema) ? oema[0].GetInt32() : null,
            OthersEnterCountersAbove = root.TryGetProperty("othersEnterIfManaValueAbove", out var oemb) ? oemb[1].GetInt32() : 0,
            LibraryTopCastFilter = root.TryGetProperty("castFromLibraryTop", out var cflt) ? ParseFilter(cflt, ControllerFilter.Any) : null,
            LibraryTopCastIf = root.TryGetProperty("castFromLibraryTopIf", out var cfli) ? ParseCondition(cfli) : null,
            LibraryTopCastHaste = Bool(root, "castFromLibraryTopHaste"),
            LibraryTopPlay = root.TryGetProperty("playFromLibraryTop", out var pflt) ? ParseFilter(pflt, ControllerFilter.Any) : null,
            KickerExtra = root.TryGetProperty("kickerCost", out var kxc) ? ParseExtraCost(kxc) : null,
            BuybackExtra = root.TryGetProperty("buybackCost", out var bbc) ? ParseExtraCost(bbc) : null,
            AsTransformsInto = root.TryGetProperty("asTransformsInto", out var ati2) ? EffectList(ati2) : null,
            WardLifeFromPower = Bool(root, "wardLifeFromPower"),
            PlayFromGraveyardOnYourTurn = Bool(root, "playFromGraveyardOnYourTurn"),
            PlayFromGraveyard = Bool(root, "playFromGraveyard"),
            MeldsWith = root.TryGetProperty("meldsWith", out var mw) ? mw.GetString() : null,
            NamedCardChoices = root.TryGetProperty("namedCardChoices", out var ncc) ? ncc.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            PayLifeForBlackMana = Bool(root, "payLifeForBlackMana"),
            WinsDrawingFromEmptyLibrary = Bool(root, "winsDrawingFromEmptyLibrary"),
            SkipsDrawingFromEmptyLibrary = Bool(root, "skipsDrawingFromEmptyLibrary"),
            ExtraLandPlays = root.TryGetProperty("extraLandPlays", out var elp) ? elp.GetInt32() : 0,
            EachPlayerExtraLandPlays = root.TryGetProperty("eachPlayerExtraLandPlays", out var eelp) ? eelp.GetInt32() : 0,
            OpponentsCastAtSorcerySpeed = Bool(root, "opponentsCastAtSorcerySpeed"),
            OpponentsCantCastDuringYourTurnWhileAttached = Bool(root, "opponentsCantCastDuringYourTurnWhileAttached"),
            OpponentsCardsExiledWithVoidCounter = Bool(root, "opponentsCardsExiledWithVoid"),
            AttacksPlayersWhoAttackedYouDespiteDefender = Bool(root, "canAttackPlayersWhoAttackedYou"),
            InstantSorceryTriggersTwice = Bool(root, "instantSorceryTriggersTwice"),
            OpponentsGroundCantBlockSmall = Bool(root, "opponentsGroundCantBlockSmall"),
            CreatureTokensBecomeAngels = Bool(root, "creatureTokensBecomeAngels"),
            XIsSacrificeCount = Bool(root, "xIsSacrificeCount"),
            DoublesDamageOfCreaturesEnteredThisTurn = Bool(root, "doublesDamageOfCreaturesEnteredThisTurn"),
            OpponentsSkipExtraTurns = Bool(root, "opponentsSkipExtraTurns"),
            PlayersSkipExtraTurns = Bool(root, "playersSkipExtraTurns"),
            ExiledForExtraTurnInsteadOfGraveyard = Bool(root, "exiledForExtraTurnInsteadOfGraveyard"),
            UntapMatchingDuringOthersUntapSteps = root.TryGetProperty("untapDuringOthersUntapStepsEach", out var umdo) ? ParseFilter(umdo, ControllerFilter.You) : null,
            EquipCostsLessIfTargets = root.TryGetProperty("equipCostsLessIfTargets", out var eclt) ? (ParseFilter(eclt.GetProperty("filter"), ControllerFilter.Any), eclt.GetProperty("less").GetInt32()) : null,
            NontokenCreaturesHaveRiot = Bool(root, "nontokenCreaturesYouControlHaveRiot"),
            OtherSubtypeHaveUnleash = root.TryGetProperty("otherSubtypeHaveUnleash", out var osu) ? osu.GetString() : null,
            OtherSubtypeHaveRiot = root.TryGetProperty("otherSubtypeHaveRiot", out var osr) ? osr.GetString() : null,
            GraveyardNonlandHaveMayhem = Bool(root, "graveyardNonlandHaveMayhem"),
            CountersPerArtifactManaSpent = Bool(root, "countersPerArtifactManaSpent"),
            CountersPerTreasureManaSpent = Bool(root, "countersPerTreasureManaSpent"),
            DrawTriggersTwice = Bool(root, "drawTriggersTwice"),
            LifeGainTriggersTwice = Bool(root, "lifeGainTriggersTwice"),
            OpponentsMillTwice = Bool(root, "opponentsMillTwice"),
            ExtraMutagenWithTokens = Bool(root, "extraMutagenWithTokens"),
            ExtraThopterWithArtifactTokens = Bool(root, "extraThopterWithArtifactTokens"),
            PreventsDamageToYourOtherCreaturesForCounters = Bool(root, "preventsDamageToYourOtherCreaturesForCounters"),
            PreventsDamageToEquippedForCounters = Bool(root, "preventsDamageToEquippedForCounters"),
            PreventsDamageToSelfForCounters = Bool(root, "preventsDamageToSelfForCounters"),
            PreventsDamageToSelfForCountersWhile = root.TryGetProperty("preventsDamageToSelfForCountersWhile", out var pdscw) ? ParseCondition(pdscw) : null,
            RedirectsYourDamageToEnchanted = Bool(root, "redirectsYourDamageToEnchanted"),
            DoublesEquippedDamage = Bool(root, "doublesEquippedDamage"),
            DoublesOwnDamage = Bool(root, "doublesOwnDamage"),
            DoublesDamageToChosenPlayer = Bool(root, "doublesDamageToChosenPlayer"),
            OffBattlefieldMadness = root.TryGetProperty("offBattlefieldMadness", out var obmd) ? ParseFilter(obmd, ControllerFilter.Any) : null,
            DoublesDamageToYou = Bool(root, "doublesDamageToYou"),
            DoublesDamageToSelf = Bool(root, "doublesDamageToSelf"),
            OpponentsCantCastManaValueAtMost = root.TryGetProperty("opponentsCantCastManaValueAtMost", out var occm) ? occm.GetInt32() : null,
            CantTransform = root.TryGetProperty("cantTransform", out var ctfm) ? ParseFilter(ctfm, ControllerFilter.You) : null,
            PreventsDamageToSelfRemovingCounter = Bool(root, "preventsDamageToSelfRemovingCounter"),
            DoublesCombatDamageToEquipped = Bool(root, "doublesCombatDamageToEquipped"),
            DoublesEquippedCombatDamage = Bool(root, "doublesEquippedCombatDamage"),
            CombatDamageToPlayersMillsInstead = root.TryGetProperty("combatDamageToPlayersMillsInstead", out var cdmi) ? ParseFilter(cdmi, ControllerFilter.You) : null,
            YourCreaturesEnterAsCopies = Bool(root, "yourCreaturesEnterAsCopies"),
            ChosenNameCantBeCast = Bool(root, "chosenNameCantBeCast"),
            EnchantedPlayerOneSpellPerTurn = Bool(root, "enchantedPlayerOneSpellPerTurn"),
            DoublesDamageToEnchantedPlayer = Bool(root, "doublesDamageToEnchantedPlayer"),
            ControlsOpponentsSearches = Bool(root, "controlsOpponentsSearches"),
            PlayersCantSearchLibraries = Bool(root, "playersCantSearchLibraries"),
            OpponentsCantMakeThemSearch = Bool(root, "opponentsCantMakeThemSearch"),
            PreventsNoncombatDamageToYouAndOtherPermanents = Bool(root, "preventsNoncombatDamageToYouAndOtherPermanents"),
            OpponentsCantMakeYouDiscardOrSacrifice = Bool(root, "opponentsCantMakeYouDiscardOrSacrifice"),
            SearchBanIgnoreCost = root.TryGetProperty("searchBanIgnoreCost", out var sbic) ? ManaCost.Parse(sbic.GetString()!) : null,
            CastWhileSearchingLibrary = Bool(root, "castWhileSearchingLibrary"),
            PreventDamageToYouAddCounter = root.TryGetProperty("preventDamageToYouAddCounter", out var pdyac) ? ParseCounterKind(pdyac.GetString()) : null,
            DoublesDamageOfYourCreaturesWithCounters = Bool(root, "doublesDamageOfYourCreaturesWithCounters"),
            PlayLandsFromGraveyard = Bool(root, "playLandsFromGraveyard"),
            PlayLandsFromGraveyardOption = root.TryGetProperty("playLandsFromGraveyardOption", out var plgo) ? plgo.GetString() : null,
            GraveyardInstantsAndSorceriesHaveFlashback = Bool(root, "graveyardInstantsAndSorceriesHaveFlashback"),
            GraveyardBeamMeUpInMainPhase = Bool(root, "graveyardBeamMeUp"),
            GraveyardFlashbackGrants = root.TryGetProperty("graveyardFlashback", out var gfbg)
                ? gfbg.EnumerateArray().Select(g => new GraveyardFlashbackGrant(ParseFilter(g.GetProperty("filter"), ControllerFilter.Any),
                    g.TryGetProperty("cost", out var gfc) ? ManaCost.Parse(gfc.GetString()!) : null, Bool(g, "yourTurn"))).ToList()
                : null,
            SpellsCantBeCountered = Bool(root, "spellsCantBeCountered") || Bool(root, "spellsAndAbilitiesCantBeCountered"),
            AbilitiesCantBeCountered = Bool(root, "spellsAndAbilitiesCantBeCountered"),
            YourSpellsHaveDelve = Bool(root, "yourSpellsHaveDelve"),
            LoyaltyAtInstantSpeedIfEnteredThisTurn = Bool(root, "loyaltyAtInstantSpeedIfEnteredThisTurn"),
            UntapDuringOthersUntapSteps = Bool(root, "untapDuringOthersUntapSteps"),
            UntapArtifactsDuringOthersUntapSteps = Bool(root, "untapArtifactsDuringOthersUntapSteps"),
            UntapCreaturesDuringOthersUntapStepsWhile = root.TryGetProperty("untapCreaturesDuringOthersUntapStepsWhile", out var ucdw) ? ParseCondition(ucdw) : null,
            NoPlaneswalkerLoyaltyAbilities = Bool(root, "noPlaneswalkerLoyaltyAbilities"),
            UntapSelfDuringOthersUntapSteps = Bool(root, "untapSelfDuringOthersUntapSteps"),
            OpponentsCantCastDuringYourTurn = Bool(root, "opponentsCantCastDuringYourTurn"),
            DefendingPlayerCantCastWhileAttacking = Bool(root, "defendingPlayerCantCastWhileAttacking"),
            OpponentsCastOnlyFromHand = Bool(root, "opponentsCastOnlyFromHand"),
            OpponentsCantCastChosenColor = Bool(root, "opponentsCantCastChosenColor"),
            OpponentsWhoAttackedYouCantCast = Bool(root, "opponentsWhoAttackedYouCantCast"),
            CantAttackPlayerAttackedThisTurn = Bool(root, "cantAttackPlayerAttackedThisTurn"),
            CreaturePlusOneCountersPlusOne = Bool(root, "creaturePlusOneCountersPlusOne"),
            PlusOneCountersPlusOneOn = root.TryGetProperty("plusOneCountersPlusOneOn", out var pcpo) ? ParseFilter(pcpo, ControllerFilter.You) : null,
            EntersRemovingCountersFrom = root.TryGetProperty("entersRemovingCountersFrom", out var erc) ? ParseFilter(erc, ControllerFilter.Any) : null,
            GraveyardCastOncePerTurn = root.TryGetProperty("graveyardCastOncePerTurn", out var gco)
                ? new GraveyardCastOncePerTurn(ParseFilter(gco.GetProperty("filter"), ControllerFilter.Any), Bool(gco, "notFromBattlefieldThisTurn"), Bool(gco, "entersTapped"))
                    {
                        Extra = gco.TryGetProperty("cost", out var gcoc) ? ParseExtraCost(gcoc) : null,
                        Lands = Bool(gco, "lands"),
                        Grants = gco.TryGetProperty("grants", out var gcog) ? Parse("{\"abilities\":" + gcog.GetRawText() + "}").Abilities : null,
                        While = gco.TryGetProperty("while", out var gcow) ? ParseCondition(gcow) : null,
                        Finality = Bool(gco, "finality"),
                        FromOutside = Bool(gco, "fromOutside"),
                        ExileInstead = Bool(gco, "exileInstead"),
                    }
                : null,
            LibraryTopSpellsForLife = Bool(root, "libraryTopSpellsForLife"),
            TripleManaFromPermanents = Bool(root, "tripleManaFromPermanents"),
            DoubleManaFromPermanents = Bool(root, "doubleManaFromPermanents"),
            PlaysMilledCards = Bool(root, "playsMilledCards"),
            EveryNonbasicLandType = Bool(root, "everyNonbasicLandType"),
            TripleManaFromBasicLands = Bool(root, "tripleManaFromBasicLands"),
            PayLifeExilesLibraryInstead = Bool(root, "payLifeExilesLibraryInstead"),
            AnyColorForYourCreatureAbilities = Bool(root, "anyColorForYourCreatureAbilities"),
            AnyColorForSpells = root.TryGetProperty("anyColorForSpells", out var acfs) ? ParseFilter(acfs, ControllerFilter.Any) : null,
            ExtraManaFromNonlandPermanents = Bool(root, "extraManaFromNonlandPermanents"),
            ExtraManaFromLands = Bool(root, "extraManaFromLands"),
            YourSpellsCantBeCountered = Bool(root, "yourSpellsCantBeCountered"),
            YourSpellsCantBeCounteredFilter = root.TryGetProperty("yourMatchingSpellsCantBeCountered", out var ymsc) ? ParseFilter(ymsc, ControllerFilter.Any) : null,
            LibraryTopPlayAsThoughFlash = Bool(root, "playFromLibraryTopAsThoughFlash"),
            OthersEnterAddSubtypes = root.TryGetProperty("othersEnterAddSubtypes", out var oeas) ? oeas.EnumerateArray().Select(t => t.GetString()!).ToList() : null,
            CirclesTwoColors = Bool(root, "circlesTwoColors"),
            DoublesDamageOfChosenType = Bool(root, "doublesDamageOfChosenType"),
            AllDamageWither = Bool(root, "allDamageWither"),
            PlayersCantDraw = Bool(root, "playersCantDraw"),
            DrawsOneMoreWithOneOrFewerInHand = Bool(root, "drawsOneMoreWithOneOrFewerInHand"),
            // "landManaBonus": "enchantedAnyColor" | "enchantedTwoAnyColors" | "enchantedChosenColor" | "basicChosenColor" | "namesakeOfExiledSameType" | "basicSameType" | "anyLandSameType" | "anyLandSameType:Mountain+Forest"
            LandManaBonus = (root.TryGetProperty("landManaBonus", out var lmb) ? lmb.GetString() : null) switch
            {
                "enchantedAnyColor" => new LandManaBonus(true, LandManaBonusKind.AnyColor),
                "enchantedTwoAnyColors" => new LandManaBonus(true, LandManaBonusKind.TwoAnyColors),
                "enchantedChosenColor" => new LandManaBonus(true, LandManaBonusKind.ChosenColor),
                "basicChosenColor" => new LandManaBonus(false, LandManaBonusKind.ChosenColorFromBasic),
                "namesakeOfExiledSameType" => new LandManaBonus(false, LandManaBonusKind.SameTypeFromNamesakeOfExiled),
                "basicSameType" => new LandManaBonus(false, LandManaBonusKind.SameTypeFromBasic),
                "anyLandSameType" => new LandManaBonus(false, LandManaBonusKind.SameTypeFromAnyLand),
                "yourLandSameType" => new LandManaBonus(false, LandManaBonusKind.SameTypeFromYourLand),
                { } typed when typed.StartsWith("anyLandSameType:") => new LandManaBonus(false, LandManaBonusKind.SameTypeFromAnyLand) { Subtypes = typed[16..].Split('+') },
                _ => null,
            },
            ExtraTriggersFromAttacking = Bool(root, "extraTriggersFromAttacking"),
            ExtraTriggersFromArtifactOrCreatureEntering = Bool(root, "extraTriggersFromArtifactOrCreatureEntering"),
            ExtraTriggersFromTurningFaceUp = Bool(root, "extraTriggersFromTurningFaceUp"),
            CreaturesEnterAttackingWhileAttacking = Bool(root, "creaturesEnterAttackingWhileAttacking"),
            OtherCreaturesWithCountersSurviveDestruction = Bool(root, "otherCreaturesWithCountersSurviveDestruction"),
            EntersAsCopyNotLegendary = Bool(root, "entersAsCopyNotLegendary"),
            EntersAsCopyPowerToughnessFrom = root.TryGetProperty("entersAsCopyPowerToughnessFrom", out var eaptf) ? ParseQuantity(eaptf) : null,
            EntersAsCopyLegendary = Bool(root, "entersAsCopyLegendary"),
            EntersAsCopyWithItsCounters = Bool(root, "entersAsCopyWithItsCounters"),
            EntersAsCopyExtraCounter = Bool(root, "entersAsCopyExtraCounter"),
            CountersPlusOneKind = root.TryGetProperty("countersPlusOneKind", out var cpok) ? ParseCounterKind(cpok.GetString()) : null,
            CountersPlusOneAnyKind = Bool(root, "countersPlusOneAnyKind"),
            ExtraTriggersFromAttackingOption = root.TryGetProperty("extraTriggersFromAttackingOption", out var etao) ? etao.GetString() : null,
            Overload = root.TryGetProperty("overload", out var ovl) ? ManaCost.Parse(ovl.GetString()!) : null,
            Overloaded = root.TryGetProperty("overloaded", out var ovd) ? WithModes(ovd, new SpellAbility { Targets = Targets(ovd), Effects = Effects(ovd), Text = Text(ovd) }) : null,
            Cleave = root.TryGetProperty("cleave", out var clv) || root.TryGetProperty("awaken", out clv) ? ManaCost.Parse(clv.GetString()!) : null,
            CleaveIsAwaken = root.TryGetProperty("awaken", out _),
            Cleaved = root.TryGetProperty("cleaved", out var clvd) || root.TryGetProperty("awakened", out clvd) ? WithModes(clvd, new SpellAbility { Targets = Targets(clvd), Effects = Effects(clvd), Text = Text(clvd) }) : null,
            Madness = root.TryGetProperty("madness", out var mad) ? ManaCost.Parse(mad.GetString()!) : null,
            Spectacle = root.TryGetProperty("spectacle", out var spc) ? ManaCost.Parse(spc.GetString()!) : null,
            Ninjutsu = root.TryGetProperty("ninjutsu", out var nj) ? ManaCost.Parse(nj.GetString()!) : root.TryGetProperty("commanderNinjutsu", out var cnj) ? ManaCost.Parse(cnj.GetString()!) : null,
            CommanderNinjutsu = root.TryGetProperty("commanderNinjutsu", out _),
            MeldInto = root.TryGetProperty("meldInto", out var mi) ? mi.GetString() : null,
            GraveyardArtifactsForLife = root.TryGetProperty("graveyardArtifactsForLife", out var gafl) ? gafl.GetInt32() : 0,
            LibraryTopPlayIf = root.TryGetProperty("playFromLibraryTopIf", out var pfli) ? ParseCondition(pfli) : null,
            LibraryTopPlayCounter = Bool(root, "playFromLibraryTopCounter"),
            LibraryTopPlayOncePerTurn = Bool(root, "playFromLibraryTopOncePerTurn"),
            LibraryTopExtraCost = root.TryGetProperty("playFromLibraryTopCost", out var pflc) ? ParseExtraCost(pflc) : null,
            EnterOptions = root.TryGetProperty("enterOptions", out var eop) ? eop.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            ReadAhead = Bool(root, "readAhead"),
            CantAttackIfPowerAboveHandSize = Bool(root, "cantAttackIfPowerAboveHandSize"),
            CantAttackUnless = root.TryGetProperty("cantAttackUnlessDefenderControls", out var cau) ? ParseFilter(cau, ControllerFilter.Any) : null,
            CantBeBlockedIfDefenderControls = root.TryGetProperty("cantBeBlockedIfDefenderControls", out var cbi) ? ParseFilter(cbi, ControllerFilter.Any) : null,
            ProtectionFromManaValueAtLeast = root.TryGetProperty("protectionFromManaValueAtLeast", out var pfmv) ? pfmv.GetInt32() : null,
            MinX = root.TryGetProperty("minX", out var rminx) ? rminx.GetInt32() : null,
            GraveyardCardsHaveEncore = root.TryGetProperty("graveyardCardsHaveEncore", out var gche) ? ParseFilter(gche, ControllerFilter.Any) : null,
            CantSpendManaToCast = Bool(root, "cantSpendManaToCast"),
            // { "graveyardCardsHaveUnearth": { "filter": filter, "cost": "{2}" } }
            GraveyardCardsHaveUnearth = root.TryGetProperty("graveyardCardsHaveUnearth", out var gchu) ? ParseFilter(gchu.GetProperty("filter"), ControllerFilter.Any) : null,
            // { "handCardsHaveCycling": { "filter": filter, "cost": "{R}", "type": "Sliver" (typecycling), "eachPlayer": true } }
            HandCardsHaveCycling = root.TryGetProperty("handCardsHaveCycling", out var hchc)
                ? new HandCycling(ParseFilter(hchc.GetProperty("filter"), ControllerFilter.Any), ManaCost.Parse(hchc.GetProperty("cost").GetString()!),
                    hchc.TryGetProperty("type", out var hchcType) ? hchcType.GetString() : null,
                    hchc.TryGetProperty("eachPlayer", out var hchcEach) && hchcEach.GetBoolean())
                : null,
            HandCreaturesHaveNinjutsu = root.TryGetProperty("handCreaturesHaveNinjutsu", out var hchn) ? ManaCost.Parse(hchn.GetString()!) : null,
            // "protection" stands for every protection keyword.
            EquippedHasKeywordsOfExiled = root.TryGetProperty("equippedHasKeywordsOfExiled", out var ehke)
                ? ehke.EnumerateArray().Select(k => k.GetString()!).SelectMany(k => k.Equals("protection", StringComparison.OrdinalIgnoreCase)
                    ? Enum.GetValues<Keyword>().Where(p => p.ToString().StartsWith("ProtectionFrom", StringComparison.Ordinal))
                    : new[] { ParseKeyword(k) }).ToList() : null,
            GraveyardUnearthCost = root.TryGetProperty("graveyardCardsHaveUnearth", out var gchc) ? ManaCost.Parse(gchc.GetProperty("cost").GetString()!) : null,
            ProtectionFromSubtypes = root.TryGetProperty("protectionFromSubtypes", out var pfs) ? pfs.EnumerateArray().Select(t => t.GetString()!).ToList() : null,
            GraveyardEnterBonus = root.TryGetProperty("graveyardEnterBonus", out var geb) ? ParseFilter(geb, ControllerFilter.You) : null,
            Devour = root.TryGetProperty("devour", out var dvr) ? dvr.GetInt32() : 0,
            Amplify = root.TryGetProperty("amplify", out var amp) ? amp.GetInt32() : 0,
            DevourFilter = root.TryGetProperty("devourFilter", out var dvf) ? ParseFilter(dvf, ControllerFilter.You) : null,
            ExertIf = root.TryGetProperty("exertIf", out var exi) ? ParseCondition(exi) : null,
            StartsIfNotStarting = Bool(root, "startsIfNotStartingPlayer"),
            StartsWithCounter = root.TryGetProperty("startsWithCounter", out var swc) ? ParseCounterKind(swc.GetString()) : null,
            StartsExile = root.TryGetProperty("startsExilingFromHand", out var sef) ? sef.GetInt32() : 0,
            EntersAsCopy = root.TryGetProperty("entersAsCopy", out var eac) ? ParseFilter(eac, ControllerFilter.Any) : null,
            XManaType = root.TryGetProperty("xManaType", out var xmt) ? ParseManaTypes(xmt.GetString()!).Single() : null,
            ExtraTargetCost = root.TryGetProperty("extraTargetCost", out var etc) && etc.ValueKind == JsonValueKind.Number ? etc.GetInt32() : 0,
            ExtraTargetCostMana = root.TryGetProperty("extraTargetCost", out var etm) && etm.ValueKind == JsonValueKind.String ? ManaCost.Parse(etm.GetString()!) : null,
            OpponentsCantCastChosenName = Bool(root, "opponentsCantCastChosenName"),
            OpponentsCantCastExiledName = Bool(root, "opponentsCantCastExiledName"),
            PlayersCantCastExiledName = Bool(root, "playersCantCastExiledName"),
            CantAttackUnlessDefenderPoisoned = Bool(root, "cantAttackUnlessDefenderPoisoned"),
            SpendOnlyCreatureManaToCast = Bool(root, "spendOnlyCreatureManaToCast"),
            SpendOnlyBasicLandManaToCast = Bool(root, "spendOnlyBasicLandManaToCast"),
            YouCantGetPoisonCounters = Bool(root, "youCantGetPoisonCounters"),
            ExtraManaOfChosenColorFromLands = Bool(root, "extraManaOfChosenColorFromLands"),
            OpponentsMaximumHandSizeReduction = root.TryGetProperty("opponentsMaximumHandSizeReduction", out var omhr) ? omhr.GetInt32() : 0,
            NoncreatureSpellsWithChosenManaValueCantBeCast = Bool(root, "noncreatureSpellsWithChosenManaValueCantBeCast"),
            OpponentSpellsTargetingThisCostLife = root.TryGetProperty("opponentSpellsTargetingThisCostLife", out var ostl) ? ostl.GetInt32() : 0,
            YourSpellsCostLessPerTarget = Bool(root, "yourSpellsCostLessPerTarget"),
            SacrificeToSaveEnchanted = Bool(root, "sacrificeToSaveEnchanted"),
            OpponentSpellsCostMorePerTarget = Bool(root, "opponentSpellsCostMorePerTarget"),
            DrawTwoInsteadLoseLife = root.TryGetProperty("drawTwoInsteadLoseLife", out var dtll) ? dtll.GetInt32() : 0,
            DrawTwoInstead = root.TryGetProperty("drawTwoInstead", out var dti) && dti.ValueKind != JsonValueKind.False,
            DrawRevealKindInstead = Bool(root, "drawRevealKindInstead"),
            PlayersPlayWithTopCardRevealed = Bool(root, "playersPlayWithTopCardRevealed"),
            // "drawInstead": { "effects": [...], "optional": true, "emptyLibraryOnly": true, "text": "..." }
            DrawInstead = root.TryGetProperty("drawInstead", out var dri) ? EffectList(dri.GetProperty("effects")) : null,
            DrawInsteadOptional = root.TryGetProperty("drawInstead", out var drio) && Bool(drio, "optional"),
            DrawInsteadEmptyLibraryOnly = root.TryGetProperty("drawInstead", out var drie) && Bool(drie, "emptyLibraryOnly"),
            DrawInsteadAnyPlayer = root.TryGetProperty("drawInstead", out var drian) && Bool(drian, "anyPlayer"),
            DrawInsteadText = root.TryGetProperty("drawInstead", out var drit) && drit.TryGetProperty("text", out var dritt) ? dritt.GetString() : null,
            DrawInsteadWhile = root.TryGetProperty("drawInstead", out var driw) && driw.TryGetProperty("while", out var driww) ? ParseCondition(driww) : null,
            FirstDrawEachTurnFourInstead = Bool(root, "firstDrawEachTurnFourInstead"),
            YourCreaturesBoastTwice = Bool(root, "yourCreaturesBoastTwice"),
            ForetellReduction = root.TryGetProperty("foretellReduction", out var foretellReductionV) ? foretellReductionV.GetInt32() : 0,
            ForetellOnAnyTurn = Bool(root, "foretellOnAnyTurn"),
            HandCardsHaveForetell = root.TryGetProperty("handCardsHaveForetell", out var handCardsHaveForetellV) ? handCardsHaveForetellV.GetInt32() : 0,
            DoublesDamageOf = root.TryGetProperty("doublesDamageOf", out var doublesDamageOfV) ? ParseFilter(doublesDamageOfV, ControllerFilter.Any) : null,
            HalvesCountersOpponentsPut = Bool(root, "halvesCountersOpponentsPut"),
            NonlandPermanentCardsInGraveyardsAndLibrariesCantEnter = Bool(root, "nonlandPermanentCardsInGraveyardsAndLibrariesCantEnter"),
            OpponentsPermanentsEnterTapped = root.TryGetProperty("opponentsPermanentsEnterTapped", out var opponentsPermanentsEnterTappedV) ? ParseFilter(opponentsPermanentsEnterTappedV, ControllerFilter.Any) : null,
            PreventsFromEachOpponentSource = root.TryGetProperty("preventsFromEachOpponentSource", out var preventsFromEachOpponentSourceV) ? preventsFromEachOpponentSourceV.GetInt32() : 0,
            OpponentsNontokenCreaturesExiledWithCounter = root.TryGetProperty("opponentsNontokenCreaturesExiledWithCounter", out var oncV) ? ParseCounterKind(oncV.GetString()) : null,
            CastOpponentsExiledWithCounterSnow = root.TryGetProperty("castOpponentsExiledWithCounterSnow", out var coeV) ? ParseCounterKind(coeV.GetString()) : null,
            SpellsAlternativeCost = root.TryGetProperty("spellsAlternativeCost", out var sacV) ? (ParseFilter(sacV.GetProperty("spells"), ControllerFilter.Any), ManaCost.Parse(sacV.GetProperty("cost").GetString()!)) : null,
            GraveyardAlternativeCostIf = root.TryGetProperty("graveyardAlternativeCostIf", out var gaiV) ? ParseCondition(gaiV) : null,
            GraveyardAlternativeCostExile = Bool(root, "graveyardAlternativeCostExile"),
            EntersAsCopyCreatureCounters = root.TryGetProperty("entersAsCopyCreatureCounters", out var entersAsCopyCreatureCountersV) ? entersAsCopyCreatureCountersV.GetInt32() : 0,
            EntersAsCopyCreatureKeywords = root.TryGetProperty("entersAsCopyCreatureKeywords", out var eckV) ? eckV.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            EntersAsCopySnow = Bool(root, "entersAsCopySnow"),
            EntersEmblem = root.TryGetProperty("entersEmblem", out var eemV) ? (eemV.GetProperty("emblem").GetString()!, eemV.GetProperty("emblemText").GetString()!) : null,
            OpponentsWhoCastCantAttack = Bool(root, "opponentsWhoCastCantAttack"),
            OpponentsWhoAttackedCantCast = Bool(root, "opponentsWhoAttackedCantCast"),
            DamageCantReduceYourLifeBelow = root.TryGetProperty("damageCantReduceYourLifeBelow", out var dcrl) ? dcrl.GetInt32() : 0,
            Defense = root.TryGetProperty("defense", out var def) ? def.GetInt32() : null,
            SpellsCostAtLeastWhileUntapped = root.TryGetProperty("spellsCostAtLeastWhileUntapped", out var scal) ? scal.GetInt32() : 0,
            YouCantPlayLands = Bool(root, "youCantPlayLands"),
            ProtectionDoesntRemoveAuras = Bool(root, "protectionDoesntRemoveAuras"),
            PreventsFromEachSourceToEquipped = root.TryGetProperty("preventsFromEachSourceToEquipped", out var pfse) ? ParseQuantity(pfse) : null,
            ExileHandInsteadOfMulligan = Bool(root, "exileHandInsteadOfMulligan"),
            YouHaveProtectionFromChosenName = Bool(root, "youHaveProtectionFromChosenName"),
            UncastNontokenCreaturesExiled = Bool(root, "uncastNontokenCreaturesExiled"),
            SpellsThatCantBeCast = root.TryGetProperty("spellsThatCantBeCast", out var stcb) ? stcb.EnumerateArray().Select(f => ParseFilter(f, ControllerFilter.Any)).ToList() : null,
            DyingCreaturesDontTrigger = Bool(root, "dyingCreaturesDontTrigger"),
            PreventsDamageToSelfWhileCountered = Bool(root, "preventsDamageToSelfWhileCountered"),
            PreventsCombatDamageToSelfFrom = root.TryGetProperty("preventsCombatDamageToSelfFrom", out var pcds) ? ParseFilter(pcds, ControllerFilter.Any) : null,
            GraveyardCardsHaveScavenge = root.TryGetProperty("graveyardCardsHaveScavenge", out var gchs) ? ParseFilter(gchs, ControllerFilter.Any) : null,
            DamageBySelfCantBePrevented = Bool(root, "damageBySelfCantBePrevented"),
            EntersRevealingForCounters = root.TryGetProperty("entersRevealingForCounters", out var erfc) ? ParseFilter(erfc, ControllerFilter.Any) : null,
            LoseGameInstead = root.TryGetProperty("loseGameInstead", out var lgi) ? EffectList(lgi) : null,
            CombatDamageToSelfExilesLibrary = Bool(root, "combatDamageToSelfExilesLibrary"),
            NontokenCreaturesEnterAsEnchanted = Bool(root, "nontokenCreaturesEnterAsEnchanted"),
            TapAnyNoReduction = Bool(root, "tapAnyNoReduction"),
            MayLookAtCardsExiledWithThis = Bool(root, "mayLookAtExiledWithThis"),
            IgnoresOpponentsCreaturesHexproof = root.TryGetProperty("ignoresOpponentsHexproof", out var iohc) && iohc.ValueKind == JsonValueKind.String && iohc.GetString() == "creatures",
            YouCastOnlyDuringYourTurn = Bool(root, "youCastOnlyDuringYourTurn"),
            PlayersHaveNoMaximumHandSize = Bool(root, "playersHaveNoMaximumHandSize"),
            YourSpellsPerTurnLimit = root.TryGetProperty("yourSpellsPerTurnLimit", out var yourSpellsPerTurnLimitV) ? yourSpellsPerTurnLimitV.GetInt32() : 0,
            CantAttackUnlessDefenderGraveyard = root.TryGetProperty("cantAttackUnlessDefenderGraveyard", out var cantAttackUnlessDefenderGraveyardV) ? cantAttackUnlessDefenderGraveyardV.GetInt32() : 0,
            FirstForetellEachTurnFree = Bool(root, "firstForetellEachTurnFree"),
            ExhaustAsThoughNotActivated = Bool(root, "exhaustAsThoughNotActivated"),
            CrewPowerBonus = root.TryGetProperty("crewsAsThoughPowerGreater", out var rcb) ? rcb.GetInt32() : 0,
            CrewsWithToughness = Bool(root, "crewsWithToughness"),
            CrewsAndStationsTripled = Bool(root, "crewsAndStationsTripled"),
            DrawTwoInsteadWhile = root.TryGetProperty("drawTwoInstead", out var dtw) && dtw.ValueKind is JsonValueKind.String or JsonValueKind.Object ? ParseCondition(dtw) : null,
            DamageBonuses = root.TryGetProperty("damageBonus", out var dbo)
                ? new[] { new DamageBonus(dbo.TryGetProperty("sources", out var dbs) ? ParseFilter(dbs, ControllerFilter.You) : ObjectFilter.Anything with { Controller = ControllerFilter.You },
                    dbo.TryGetProperty("amount", out var dba) ? dba.GetInt32() : 1)
                    {
                        NoncombatOnly = dbo.TryGetProperty("noncombat", out var dbn) && dbn.GetBoolean(),
                        ToOpponentsOnly = dbo.TryGetProperty("toOpponents", out var dbt) && dbt.GetBoolean(),
                        ToOpponentPlayersOnly = dbo.TryGetProperty("toOpponentPlayers", out var dbp) && dbp.GetBoolean(),
                        While = dbo.TryGetProperty("while", out var dbw) ? ParseCondition(dbw) : null,
                        AmountCounters = dbo.TryGetProperty("amountCounters", out var dbc) ? ParseCounterKind(dbc.GetString()) : null,
                        AmountFrom = dbo.TryGetProperty("amountFrom", out var dbq) ? ParseQuantity(dbq) : null,
                    } }
                : null,
            DamageToYouReductions = root.TryGetProperty("preventDamageToYou", out var pdy)
                ? new[] { new DamageToYouReduction(pdy.TryGetProperty("sources", out var pdys) ? ParseFilter(pdys, ControllerFilter.Any) : ObjectFilter.Anything,
                    pdy.TryGetProperty("amount", out var pdya) ? pdya.ValueKind == System.Text.Json.JsonValueKind.String && pdya.GetString() == "all" ? int.MaxValue : pdya.GetInt32() : 1)
                    { ToYourPermanents = pdy.TryGetProperty("toYourPermanents", out var pdyp) ? pdyp.ValueKind == JsonValueKind.True ? ObjectFilter.Anything : ParseFilter(pdyp, ControllerFilter.Any) : null,
                      NotToYou = Bool(pdy, "notToYou"),
                      While = pdy.TryGetProperty("while", out var pdyw) ? ParseCondition(pdyw) : null, Then = pdy.TryGetProperty("then", out var pdyt) ? EffectList(pdyt) : null } }
                : null,
            Replaces = (root.TryGetProperty("replaces", out var rep)
                ? rep.EnumerateArray().Aggregate(Replacements.None, (acc, r) => acc | Enum.Parse<Replacements>(r.GetString()!, ignoreCase: true))
                : Replacements.None)
                | (Bool(root, "opponentsPlayWithHandsRevealed") ? Replacements.OpponentsPlayWithHandsRevealed : Replacements.None)
                | (Bool(root, "playWithTopCardRevealed") ? Replacements.PlayWithTopCardRevealed : Replacements.None),
            ExtraRules = root.TryGetProperty("rules", out var xr)
                ? xr.EnumerateArray().Aggregate(Engine.Cards.ExtraRules.None, (acc, r) => acc | Enum.Parse<Engine.Cards.ExtraRules>(r.GetString()!, ignoreCase: true))
                : Engine.Cards.ExtraRules.None,
        };
    }

    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.GetBoolean();

    private static CardType ParseTypes(JsonElement list) =>
        list.EnumerateArray().Aggregate((CardType)0, (acc, t) => acc | Enum.Parse<CardType>(t.GetString()!, ignoreCase: true));

    /// <summary>"modes": [{ "text": "...", "targets": [...], "effects": [...] }], "chooseCount": 2, "upTo": true</summary>
    private static T WithModes<T>(JsonElement e, T ability) where T : AbilityDefinition
    {
        ability = ability with
        {
            TargetRule = e.TryGetProperty("targetRule", out var rule) ? Enum.Parse<TargetRule>(rule.GetString()!, ignoreCase: true) : TargetRule.None,
            TargetsTotalManaValueAtMost = e.TryGetProperty("targetsTotalManaValueAtMost", out var ttm) && ttm.ValueKind == JsonValueKind.Number ? ttm.GetInt32() : null,
            TargetsTotalManaValueAtMostTriggerAmount = e.TryGetProperty("targetsTotalManaValueAtMost", out var ttmt) && ttmt.ValueKind == JsonValueKind.String && ttmt.GetString() == "triggerAmount",
            TargetsTotalPowerAtMost = e.TryGetProperty("targetsTotalPowerAtMost", out var ttp) ? ttp.GetInt32() : null,
            TargetsChosenByTriggeredPlayer = e.TryGetProperty("targetsChosenByTriggeredPlayer", out var tcbt) && tcbt.GetBoolean(),
            WhenKicked = e.TryGetProperty("whenKicked", out var wk) ? WithModes(wk, new SpellAbility { Targets = Targets(wk), Effects = Effects(wk), Text = Text(wk) }) : null,
            WhenAdditionalCostPaid = e.TryGetProperty("whenAdditionalCostPaid", out var wap) ? WithModes(wap, new SpellAbility { Targets = Targets(wap), Effects = Effects(wap), Text = Text(wap) }) : null,
        };
        if (!e.TryGetProperty("modes", out var modes)) return ability;
        return ability with
        {
            Modes = modes.EnumerateArray().Select(m => new Mode(Text(m), Targets(m), Effects(m))
            {
                Cost = m.TryGetProperty("cost", out var mc) ? ManaCost.Parse(mc.GetString()!) : null,
                Pawprints = m.TryGetProperty("pawprints", out var mpp) ? mpp.GetInt32() : 0,
                TargetRule = m.TryGetProperty("targetRule", out var mtr) ? Enum.Parse<TargetRule>(mtr.GetString()!, ignoreCase: true) : TargetRule.None,
            }).ToList(),
            PawprintBudget = e.TryGetProperty("pawprints", out var pbud) ? pbud.GetInt32() : 0,
            ModesOncePerObject = Bool(e, "modesOnce"),
            ModesOncePerTurn = Bool(e, "modesOncePerTurn"),
            ModesMayRepeat = Bool(e, "modesRepeat"),
            RandomMode = Bool(e, "randomMode"),
            RandomModeUnless = e.TryGetProperty("randomModeUnless", out var rmu) ? ParseCondition(rmu) : null,
            ExtraModeIf = e.TryGetProperty("extraModeIf", out var emi) ? ParseCondition(emi) : null,
            ModeCountFrom = e.TryGetProperty("chooseUpTo", out var cut) ? ParseQuantity(cut) : null,
            AllModesIf = e.TryGetProperty("allModesIf", out var ami) ? ParseCondition(ami) : null,
            ModeCount = e.TryGetProperty("chooseCount", out var n) ? n.GetInt32() : 1,
            UpToModes = Bool(e, "upTo") || Bool(e, "zeroModesAllowed") || e.TryGetProperty("chooseUpTo", out _),
            ZeroModesAllowed = Bool(e, "zeroModesAllowed"),
            MayChooseModes = Bool(e, "mayChooseModes"),
        };
    }

    /// <summary>{ "discard": 1, "sacrifice": filter, "sacrificeCount": 1, "life": 2 }</summary>
    public static ExtraCost ParseExtraCost(JsonElement e) => new(
        e.TryGetProperty("discard", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : 0,
        e.TryGetProperty("sacrifice", out var s) ? ParseFilter(s, ControllerFilter.You) : null,
        e.TryGetProperty("sacrificeCount", out var n) ? n.GetInt32() : 1,
        e.TryGetProperty("life", out var l) ? l.GetInt32() : 0)
    {
        TapCreatures = e.TryGetProperty("tap", out var t) ? ParseFilter(t, ControllerFilter.You) : null,
        RemoveCountersX = Bool(e, "removeCountersX"),
        ProcessOpponentsExiled = e.TryGetProperty("process", out var prc), // "put N cards your opponents own from exile into their owners' graveyards"
        ProcessCount = e.TryGetProperty("process", out var prn) && prn.ValueKind == JsonValueKind.Number ? prn.GetInt32() : 0,
        RevealFromHandOrPay = e.TryGetProperty("revealFromHandOrPay", out var rfho) ? ParseFilter(rfho, ControllerFilter.Any) : null,
        ExileFromHandSetsX = e.TryGetProperty("exileFromHandSetsX", out var efsx) && efsx.GetBoolean(),
        DiscardIncluding = e.TryGetProperty("discardIncluding", out var dinc) ? ParseFilter(dinc, ControllerFilter.Any) : null,
        RevealFromHand = e.TryGetProperty("revealFromHand", out var rfhc) ? ParseFilter(rfhc, ControllerFilter.Any) : null,
        RevealOrPay = e.TryGetProperty("orPay", out var rop) ? rop.GetInt32() : 0,
        DiscardAtRandom = e.TryGetProperty("discardAtRandom", out var dar) && dar.GetBoolean(),
        OpponentGainsLife = e.TryGetProperty("opponentGainsLife", out var ogl) ? ogl.GetInt32() : 0,
        GetPoison = e.TryGetProperty("poison", out var gpo) ? gpo.GetInt32() : 0,
        SacrificeHalfRoundedUp = e.TryGetProperty("sacrificeHalf", out var shru) && shru.GetBoolean(),
        TapCount = e.TryGetProperty("tapCount", out var tc) ? tc.GetInt32() : e.TryGetProperty("tap", out _) ? 1 : 0,
        CrewPower = e.TryGetProperty("crew", out var crew) ? crew.GetInt32() : e.TryGetProperty("teamwork", out var tmw) ? tmw.GetInt32() : 0,
        Teamwork = e.TryGetProperty("teamwork", out _),
        RemoveCountersFromYourCreatures = e.TryGetProperty("removeCountersFromCreatures", out var rc) ? rc.GetInt32() : 0,
        RemoveCountersFrom = e.TryGetProperty("removeCountersFrom", out var rcfm) ? ParseFilter(rcfm, ControllerFilter.You) : null,
        RemoveCountersKind = e.TryGetProperty("removeCountersKind", out var rck) ? ParseCounterKind(rck.GetString()) : null,
        RemoveCountersFromDifferent = e.TryGetProperty("removeCountersFromDifferent", out var rcd) && rcd.GetBoolean(),
        DiscardFilter = e.TryGetProperty("discardFilter", out var dfl) ? ParseFilter(dfl, ControllerFilter.Any) : null,
        ExileGraveyardX = e.TryGetProperty("exileGraveyard", out var exgx) && exgx.ValueKind == JsonValueKind.String && exgx.GetString() == "X",
        ExileFromGraveyard = e.TryGetProperty("exileGraveyard", out var exg) && exg.ValueKind == JsonValueKind.Number ? exg.GetInt32() : 0,
        CollectEvidence = e.TryGetProperty("collectEvidence", out var cev) && cev.ValueKind == JsonValueKind.Number ? cev.GetInt32() : 0,
        CollectEvidenceTargetsManaValue = e.TryGetProperty("collectEvidence", out var cevt) && cevt.ValueKind == JsonValueKind.String && cevt.GetString() == "targetsManaValue",
        CollectEvidenceX = e.TryGetProperty("collectEvidence", out var cevx) && cevx.ValueKind == JsonValueKind.String && cevx.GetString() == "X",
        ExileFromGraveyardFilter = e.TryGetProperty("exileGraveyardFilter", out var exgf) ? ParseFilter(exgf, ControllerFilter.Any) : null,
        ExileTopmostFromGraveyard = e.TryGetProperty("exileTopmost", out var extm) && extm.GetBoolean(),
        ReturnToHand = e.TryGetProperty("returnToHand", out var rth) ? ParseFilter(rth, ControllerFilter.You) : null,
        ExileFromHand = e.TryGetProperty("exileFromHand", out var efh) ? ParseFilter(efh, ControllerFilter.Any) : null,
        ExileFromHandCount = e.TryGetProperty("exileFromHandCount", out var efhc) ? efhc.GetInt32() : 1,
        ExileYouControl = e.TryGetProperty("exileYouControl", out var eyc) ? ParseFilter(eyc, ControllerFilter.You) : null,
        Behold = e.TryGetProperty("behold", out var bhc) ? ParseFilter(bhc, ControllerFilter.Any) : null,
        BeholdExile = e.TryGetProperty("beholdExile", out var bhx) && bhx.GetBoolean(),
        BeholdWarpedExile = e.TryGetProperty("beholdWarpedExile", out var bhw) && bhw.GetBoolean(),
        BeholdCount = e.TryGetProperty("beholdCount", out var bhn) ? bhn.GetInt32() : 1,
        BeholdChooseType = e.TryGetProperty("beholdChooseType", out var bct) && bct.GetBoolean(),
        Forage = e.TryGetProperty("forage", out var fg) && fg.GetBoolean(),
        Blight = e.TryGetProperty("putMinusCountersOnYourCreature", out var pmc) ? pmc.GetInt32() : e.TryGetProperty("blight", out var bl) && bl.ValueKind == JsonValueKind.Number ? bl.GetInt32() : 0,
        BlightUnnamed = e.TryGetProperty("putMinusCountersOnYourCreature", out _),
        DiscardX = e.TryGetProperty("discard", out var dsx) && dsx.ValueKind == JsonValueKind.String && dsx.GetString() == "X",
        BlightX = e.TryGetProperty("blight", out var blx) && blx.ValueKind == JsonValueKind.String && blx.GetString() == "X",
        Waterbend = e.TryGetProperty("waterbend", out var wb) && wb.ValueKind == JsonValueKind.Number ? wb.GetInt32() : 0,
        WaterbendX = e.TryGetProperty("waterbend", out var wbx) && wbx.ValueKind == JsonValueKind.String && wbx.GetString() == "X",
    };

    /// <summary>
    /// Craft materials: { "filter": f, "count": 2 } ("two creatures"), with "orMore" ("one or more Dinosaurs"), "eachOf": [f, …]
    /// ("a Dinosaur, a Merfolk, a Pirate, and a Vampire") or "shareCardType" ("two that share a card type"). "text" names them; by
    /// default it is read from the ability text ("Craft with artifact {2}{R}" → "artifact").
    /// </summary>
    private static CraftMaterials ParseCraft(JsonElement e, string abilityText)
    {
        var text = e.TryGetProperty("text", out var t) ? t.GetString()! : System.Text.RegularExpressions.Regex.Replace(abilityText, @"^Craft with (.*?)\s*(\{[^}]*\})+(\s*\(.*)?$", "$1");
        return new CraftMaterials(e.TryGetProperty("filter", out var f) ? ParseFilter(f, ControllerFilter.Any) : new ObjectFilter(Controller: ControllerFilter.Any),
            e.TryGetProperty("count", out var n) ? n.GetInt32() : 1)
        {
            OrMore = Bool(e, "orMore"),
            EachOf = e.TryGetProperty("eachOf", out var each) ? each.EnumerateArray().Select(x => ParseFilter(x, ControllerFilter.Any)).ToList() : null,
            ShareCardType = Bool(e, "shareCardType"),
            Text = text,
        };
    }

    /// <summary>"instant|sorcery": any of these card types.</summary>
    /// <summary>A mana restriction: a filter of the spells it may pay for, or "none" (only abilities, with "anyAbility").</summary>
    internal static ObjectFilter ParseOnlyFor(JsonElement e) =>
        e.ValueKind == JsonValueKind.String && e.GetString() == "none" ? ObjectFilter.Nothing : ParseFilter(e, ControllerFilter.Any);

    private static CardType ParseTypeList(string text) =>
        text.Split('|').Aggregate((CardType)0, (acc, t) => acc | Enum.Parse<CardType>(t, ignoreCase: true));

    /// <summary>{ "amount": 3, "if": condition } or { "amount": 1, "perPermanent": filter } or { "amount": 1, "perGraveyardCard": filter }</summary>
    public static CostReduction ParseCostReduction(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Array) return ParseOneCostReduction(e);
        CostReduction? chain = null;
        foreach (var one in e.EnumerateArray().Reverse()) chain = ParseOneCostReduction(one) with { Also = chain };
        return chain ?? throw new FormatException("An empty costReduction list.");
    }

    private static CostReduction ParseOneCostReduction(JsonElement e) => new(
        e.GetProperty("amount").GetInt32(),
        e.TryGetProperty("if", out var c) ? ParseCondition(c) : null,
        e.TryGetProperty("perPermanent", out var p) ? ParseFilter(p, ControllerFilter.You) : null,
        e.TryGetProperty("perGraveyardCard", out var g) ? ParseFilter(g, ControllerFilter.You) : null)
    {
        ByTotalPower = Bool(e, "byTotalPower"),
        PowerFilter = e.TryGetProperty("powerFilter", out var pfl) ? ParseFilter(pfl, ControllerFilter.You) : null,
        AmountFrom = e.TryGetProperty("amountFrom", out var caf) ? ParseQuantity(caf) : null,
        IfTargets = e.TryGetProperty("ifTargets", out var it) ? ParseFilter(it, ControllerFilter.Any) : null,
        Color = e.TryGetProperty("color", out var crc) ? ParseManaTypes(crc.GetString()!).Single() : null,
        IfAdditionalCostPaid = Bool(e, "ifAdditionalCostPaid"),
        ColorTimesAmount = Bool(e, "colorTimesAmount"),
    };

    /// <summary>{ "affects": "creatures:you", "other": true, "subtype": "Goblin", "pump": [1, 1], "keywords": ["Flying"] }</summary>
    private static StaticAbility ParseStatic(JsonElement s)
    {
        var scope = s.GetProperty("affects").GetString() switch
        {
            "self" => AffectedScope.Self,
            "creatures:you" => AffectedScope.YourCreatures,
            "creatures:opponents" => AffectedScope.OpponentsCreatures,
            "creatures" => AffectedScope.AllCreatures,
            "enchanted" => AffectedScope.Enchanted,
            "equipped" => AffectedScope.Equipped,
            "permanents:you" => AffectedScope.YourPermanents,
            "permanents" => AffectedScope.AllPermanents,
            "permanents:opponents" => AffectedScope.OpponentsPermanents,
            "selfAndPaired" => AffectedScope.SelfAndPaired,
            var unknown => throw new FormatException($"Unknown static scope '{unknown}'."),
        };
        var filter = new AffectedFilter(
            scope,
            Bool(s, "other"),
            s.TryGetProperty("subtype", out var subtype) ? subtype.GetString() : null);
        var pt = s.TryGetProperty("pump", out var pump) ? pump.EnumerateArray().Select(ParseQuantity).ToArray() : new Quantity[] { 0, 0 };
        int Fixed(Quantity q) => q.IsFixed ? q.Value * q.Multiplier : 0;
        return new StaticAbility(filter, Fixed(pt[0]), Fixed(pt[1]), ParseKeywords(s))
        {
            Filter = s.TryGetProperty("filter", out var f) ? ParseFilter(f, ControllerFilter.Any) : null,
            While = s.TryGetProperty("while", out var w) ? ParseCondition(w) : null,
            PowerBonus = pt[0].IsFixed ? null : pt[0],
            ToughnessBonus = pt[1].IsFixed ? null : pt[1],
            AddSubtypes = s.TryGetProperty("addSubtypes", out var st) ? st.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            EveryCreatureType = Bool(s, "everyCreatureType"),
            EveryLandType = Bool(s, "everyLandType"),
            SetChosenColor = Bool(s, "setChosenColor"),
            AddChosenType = Bool(s, "addChosenType"),
            SetChosenLandType = Bool(s, "setChosenLandType"),
            SetLandType = s.TryGetProperty("setLandType", out var slt)
                ? slt.ValueKind == JsonValueKind.Array ? slt.EnumerateArray().Select(t => t.GetString()!).ToList() : new[] { slt.GetString()! } : null, // "is a Mountain, Forest, and Plains": several
            GrantsAbilities = s.TryGetProperty("grants", out var gr) ? Parse("{\"abilities\":" + gr.GetRawText() + "}").Abilities : null,
            LosesAllAbilities = Bool(s, "losesAbilities"),
            LosesNonManaAbilities = Bool(s, "losesNonManaAbilities"),
            SetPower = s.TryGetProperty("setPower", out var sp) && sp.ValueKind == JsonValueKind.Number ? sp.GetInt32() : null,
            SetToughness = s.TryGetProperty("setToughness", out var stt) && stt.ValueKind == JsonValueKind.Number ? stt.GetInt32() : null,
            // "Base power and toughness each equal to its mana value": worked out for each affected object.
            SetPowerFrom = s.TryGetProperty("setPower", out var spq) && spq.ValueKind != JsonValueKind.Number ? ParseQuantity(spq) : null,
            SetToughnessFrom = s.TryGetProperty("setToughness", out var stq) && stq.ValueKind != JsonValueKind.Number ? ParseQuantity(stq) : null,
            SetTypes = s.TryGetProperty("setTypes", out var sty) ? ParseTypes(sty) : null,
            SetSubtypes = s.TryGetProperty("setSubtypes", out var sst) ? sst.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            SetColors = s.TryGetProperty("setColors", out var sc) ? sc.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            AddColors = s.TryGetProperty("addColors", out var adc) ? adc.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            SetName = s.TryGetProperty("setName", out var sn) ? sn.GetString() : null,
            AddTypes = s.TryGetProperty("addTypes", out var at) ? ParseTypes(at) : 0,
            GrantsMana = s.TryGetProperty("grantsMana", out var gm) ? ParseManaTypes(gm.GetString()!) : null,
            GrantsManaAmount = s.TryGetProperty("grantsManaAmount", out var gma) ? gma.GetInt32() : 1,
            GrantsManaLifeCost = s.TryGetProperty("grantsManaLifeCost", out var gmlc) ? gmlc.GetInt32() : 0,
            LosesLandTypes = Bool(s, "losesLandTypes"),
            NoLegendRuleForYou = s.TryGetProperty("noLegendRuleForYou", out var nlr) && nlr.GetBoolean(),
            NoLegendRuleForYourCreatures = s.TryGetProperty("noLegendRuleForYourCreatures", out var nlrc) && nlrc.GetBoolean(),
            NoLegendRuleFor = s.TryGetProperty("noLegendRuleFor", out var nlrf) ? ParseFilter(nlrf, ControllerFilter.You) : null,
            AddLegendary = s.TryGetProperty("addLegendary", out var sadl) && sadl.GetBoolean(),
            AddSnow = Bool(s, "addSnow"),
            GrantsManaSacrifice = s.TryGetProperty("grantsManaSacrifice", out var gmsac) && gmsac.GetBoolean(),
            GrantsManaOnlyFor = s.TryGetProperty("grantsManaOnlyFor", out var gmo) ? ParseFilter(gmo, ControllerFilter.Any) : null,
            GrantsManaAbilitiesToo = Bool(s, "grantsManaAbilitiesToo"),
            GrantsManaForClassLevels = Bool(s, "grantsManaForClassLevels"),
            GivesControl = Bool(s, "givesControl"),
            GivesControlToMonarch = Bool(s, "givesControlToMonarch"),
            CantAttackYou = Bool(s, "cantAttackYou"),
            CantBlockYourCreatures = Bool(s, "cantBlockYourCreatures"),
            CantAttackYouOrPlaneswalkers = Bool(s, "cantAttackYouOrPlaneswalkers"),
            Goads = Bool(s, "goads"),
            ProtectionFromRingBearers = Bool(s, "protectionFromRingBearers"),
            ProtectionFromChosenPlayer = Bool(s, "protectionFromChosenPlayer"),
            LandwalkChosenType = Bool(s, "landwalkChosenType"),
            ProtectionFromSubtypes = s.TryGetProperty("protectionFromSubtypes", out var spfs) ? spfs.EnumerateArray().Select(t => t.GetString()!).ToList() : null,
            ProtectionFromTypes = s.TryGetProperty("protectionFromTypes", out var pft) ? ParseTypes(pft) : 0,
            ProtectionFromChosenColor = Bool(s, "protectionFromChosenColor"),
            ProtectionFromCreaturesOfChosenType = Bool(s, "protectionFromCreaturesOfChosenType"),
            ProtectionFromOwnColors = Bool(s, "protectionFromOwnColors"),
            ProtectionFromColorsAmongYourPermanents = Bool(s, "protectionFromColorsAmongYourPermanents"),
            ProtectionFromEachColor = Bool(s, "protectionFromEachColor"),
            ProtectionFromColorsOutsideCommanderIdentity = Bool(s, "protectionFromColorsOutsideCommanderIdentity"),
            FromGraveyard = Bool(s, "fromGraveyard"),
            GrantsWard = s.TryGetProperty("grantsWard", out var gw) ? ManaCost.Parse(gw.GetString()!) : null,
            GrantsWardLife = s.TryGetProperty("grantsWardLife", out var gwl) ? gwl.GetInt32() : 0,
            ExtraTriggers = Bool(s, "extraTriggers"),
            ExtraTriggersAttached = Bool(s, "extraTriggersAttached"),
            ExtraTriggersSpells = Bool(s, "extraTriggersSpells"),
            GrantsDyingTriggerBonus = Bool(s, "grantsDyingTriggerBonus"),
            GrantsReplaces = s.TryGetProperty("grantsReplaces", out var sgr)
                ? sgr.EnumerateArray().Aggregate(Replacements.None, (acc, x) => acc | Enum.Parse<Replacements>(x.GetString()!)) : Replacements.None,
            RemoveTypes = s.TryGetProperty("removeTypes", out var rmt) ? ParseTypes(rmt) : 0,
            GrantsYourCreaturesAbilities = s.TryGetProperty("yourCreaturesAbilities", out var yca) || s.TryGetProperty("otherCreaturesAbilities", out yca) ? ParseFilter(yca, ControllerFilter.Any) : Bool(s, "allLandsAbilities") ? ObjectFilter.Anything : null,
            AbilitiesOfEachOtherCreature = s.TryGetProperty("otherCreaturesAbilities", out _),
            GraveyardAbilitiesFromAllGraveyards = Bool(s, "allGraveyards"),
            GrantsOtherPlaneswalkersLoyaltyAbilities = Bool(s, "otherPlaneswalkersLoyaltyAbilities"),
            GrantsTopOfLibraryAbilities = s.TryGetProperty("topOfLibraryAbilities", out var tola) ? ParseFilter(tola, ControllerFilter.Any) : null,
            GrantsGraveyardAbilities = s.TryGetProperty("graveyardAbilities", out var ga) ? ParseFilter(ga, ControllerFilter.Any) : null,
            GrantsExiledCreatureAbilities = Bool(s, "exiledCreatureAbilities"),
            GrantsChosenLinkedCardAbilities = Bool(s, "chosenExiledCardAbilities"),
            GrantsExiledCardAbilities = s.TryGetProperty("exiledCardAbilities", out var eca) ? ParseFilter(eca, ControllerFilter.Any) : null,
            GrantsOncePerTurn = Bool(s, "grantsOncePerTurn"),
            LosesKeywords = s.TryGetProperty("loseKeywords", out var lk) ? lk.EnumerateArray().Select(x => ParseKeyword(x.GetString()!)).ToList() : null,
            KeywordsFromExiled = s.TryGetProperty("keywordsFromExiled", out var kfe)
                ? kfe.EnumerateArray().Select(x => x.GetString()!).Where(x => x is not ("Protection" or "Landwalk")).Select(ParseKeyword).ToList() : null,
            KeywordsFromExiledLandwalk = s.TryGetProperty("keywordsFromExiled", out var kfel) && kfel.EnumerateArray().Any(x => x.GetString() == "Landwalk"),
            KeywordsFromGraveyards = Bool(s, "keywordsFromGraveyards"),
            MinimumBlockers = s.TryGetProperty("minimumBlockers", out var smb) ? smb.GetInt32() : 0,
            ProtectionFromChosenParity = Bool(s, "protectionFromChosenParity"),
            AbilitiesOfAllLands = Bool(s, "allLandsAbilities"),
            KeywordsFromExiledProtection = s.TryGetProperty("keywordsFromExiled", out var kfep) && kfep.EnumerateArray().Any(x => x.GetString() == "Protection"),
            PreventsDamage = s.TryGetProperty("preventDamage", out var pd) ? Enum.Parse<StaticDamagePrevention>(pd.GetString()!, ignoreCase: true) : StaticDamagePrevention.None,
            CantActivateAbilities = Bool(s, "cantActivate"),
            PreventsFromEachSource = s.TryGetProperty("preventsFromEachSource", out var pfes) ? pfes.GetInt32() : 0,
            CantBeSacrificed = Bool(s, "cantBeSacrificed"),
            LosesCreatureTypes = Bool(s, "loseCreatureTypes"),
            GrantsUntapDuringOthersUntapSteps = Bool(s, "grantsUntapDuringOthersUntapSteps"),
            UntargetableByOpponents = Bool(s, "untargetableByOpponents"),
            CopiesChosenCreature = Bool(s, "copyOfChosen"),
            GrantsCantBeBlockedBy = s.TryGetProperty("cantBeBlockedBy", out var gcbb) ? ParseFilter(gcbb, ControllerFilter.Any) : null,
            GrantsMustBeBlockedBy = s.TryGetProperty("mustBeBlockedBy", out var gmbb) ? ParseFilter(gmbb, ControllerFilter.Any) : null,
            GrantsCantBlock = s.TryGetProperty("cantBlock", out var gcbl) ? ParseFilter(gcbl, ControllerFilter.Any) : null,
            CreatureTypesOfLastExiled = Bool(s, "creatureTypesOfLastExiled"),
        };
    }

    private static IReadOnlyList<Keyword>? ParseKeywords(JsonElement e) =>
        e.TryGetProperty("keywords", out var k)
            ? k.EnumerateArray().Select(x => ParseKeyword(x.GetString()!)).ToList()
            : null;

    private static Keyword ParseKeyword(string name) =>
        Keywords.TryParse(name, out var kw) ? kw : throw new FormatException($"Unknown keyword '{name}'.");

    private static string Text(JsonElement e) => e.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";

    private static IReadOnlyList<TargetSpec> Targets(JsonElement e) =>
        e.TryGetProperty("targets", out var t) ? t.EnumerateArray().Select(ParseTarget).ToList() : Array.Empty<TargetSpec>();

    /// <summary>A target as a string ("creature:opponent") or an object { "kind": ..., "controller": ..., "filter": {...}, "optional": true, "text": "..." }.</summary>
    public static TargetSpec ParseTarget(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.String) return ParseTarget(e.GetString()!);
        var spec = ParseTarget(e.GetProperty("kind").GetString()!);
        if (e.TryGetProperty("controller", out var c)) spec = spec with { Controller = ParseController(c.GetString()!) };
        return spec with
        {
            Filter = e.TryGetProperty("filter", out var f) ? ParseFilter(f, ControllerFilter.Any) : null,
            Optional = Bool(e, "optional"),
            Text = e.TryGetProperty("text", out var text) ? text.GetString() : null,
            AnyNumber = Bool(e, "anyNumber"),
            Word = e.TryGetProperty("word", out var word) ? word.GetInt32() : 0,
            AttachedToTarget = e.TryGetProperty("attachedToTarget", out var att) ? ParseSubject(att.GetString()).Index : null,
            OwnedByTarget = e.TryGetProperty("ownedByTarget", out var obt) ? ParseSubject(obt.GetString()).Index : null,
            ControlledByPlayerTarget = e.TryGetProperty("controlledByPlayerTarget", out var cbpt) ? ParseSubject(cbpt.GetString()).Index : null,
            ChosenAtRandom = Bool(e, "atRandom"),
            SingleTargetOnly = Bool(e, "singleTarget"),
            SinglePermanentOrPlayerTargetOnly = Bool(e, "singlePermanentOrPlayerTarget"),
            ActivatedAbilitiesOnly = Bool(e, "activatedOnly"),
            TriggeredAbilitiesOnly = Bool(e, "triggeredOnly"),
            LoyaltyAbilitiesOnly = Bool(e, "loyaltyOnly"),
            TargetsYouOrYourCreature = Bool(e, "targetsYouOrYourCreature"),
            ControlledByTriggeredPlayer = Bool(e, "controlledByTriggeredPlayer"),
            NotTriggeredPlayer = Bool(e, "notTriggeredPlayer"),
            OpponentOfTriggeredPlayer = Bool(e, "opponentOfTriggeredPlayer"),
            PlayerMustBeOpponent = Bool(e, "playerOpponent"),
            MoreCardsInHandThanTriggeredPlayer = Bool(e, "moreCardsInHandThanTriggeredPlayer"),
            CombatDamagedBySourceThisTurn = Bool(e, "combatDamagedBySourceThisTurn"),
            LostLifeThisTurn = Bool(e, "lostLifeThisTurn"),
            ActivePlayerOnly = Bool(e, "activePlayer"),
            AttackingTriggeredPlayer = Bool(e, "attackingTriggeredPlayer"),
            ControlledByDefendingPlayer = Bool(e, "controlledByDefendingPlayer"),
            ChosenByOpponent = Bool(e, "chosenByOpponent"),
            RepeatFrom = e.TryGetProperty("upTo", out var upTo) ? ParseQuantity(upTo) : e.TryGetProperty("countOf", out var countOf) ? ParseQuantity(countOf) : null,
            RepeatExactly = e.TryGetProperty("countOf", out _),
            TotalManaValueAtMost = e.TryGetProperty("totalManaValueAtMost", out var tsmv) && tsmv.ValueKind == JsonValueKind.Number ? tsmv.GetInt32() : null,
            TotalManaValueAtMostX = tsmv.ValueKind == JsonValueKind.String && tsmv.GetString() == "X",
            PerPlayer = Bool(e, "perPlayer"),
            // "Tap two target permanents" after other targets: different from each other from that slot on, not from the earlier ones.
            ModeRule = e.TryGetProperty("distinctFrom", out _) ? TargetRule.AllDifferent : TargetRule.None,
            ModeStart = e.TryGetProperty("distinctFrom", out var dfr) ? dfr.GetInt32() : 0,
            OnlyIfGiftPromised = Bool(e, "onlyIfGiftPromised"),
            OnlyIfAdditionalCostPaid = Bool(e, "onlyIfAdditionalCostPaid"),
            OnlyIfKicked = Bool(e, "onlyIfKicked"),
            OnlyIfNotKicked = Bool(e, "onlyIfNotKicked"),
            OnlyIfCastDuringYourMainPhase = Bool(e, "onlyIfMainPhase"),
            OnlyIfGiftNotPromised = Bool(e, "onlyIfGiftNotPromised"),
        };
    }

    /// <summary>"any", "creature", "creature:you", "creature:opponent", "player", "opponent", "spell", "graveyardCard:you", ...</summary>
    public static TargetSpec ParseTarget(string text)
    {
        var parts = text.Split(':');
        if (parts[0] == "opponent") return new TargetSpec(TargetKind.Player, ControllerFilter.Opponent);
        if (!Enum.TryParse<TargetKind>(parts[0], ignoreCase: true, out var kind)) throw new FormatException($"Unknown target '{text}'.");
        var controller = parts.Length > 1 ? ParseController(parts[1]) : ControllerFilter.Any;
        return new TargetSpec(kind, controller);
    }

    private static ControllerFilter ParseController(string text) => text switch
    {
        "you" => ControllerFilter.You,
        "opponent" => ControllerFilter.Opponent,
        "any" => ControllerFilter.Any,
        _ => throw new FormatException($"Unknown controller '{text}'."),
    };

    /// <summary>"target" (first target), "target2", "you", "opponents", "everyone", "self", "targetController", "targetOwner".</summary>
    public static Subject ParseSubject(string? text) => text switch
    {
        null or "you" => Subject.You,
        "target" => Subject.TargetAt(0),
        "opponents" => Subject.EachOpponent,
        "randomOpponent" => new Subject(SubjectKind.RandomOpponent),
        "everyone" => new Subject(SubjectKind.EachPlayer),
        "self" => Subject.Self,
        "targetController" => new Subject(SubjectKind.TargetController),
        "targetPlayerOrController" => new Subject(SubjectKind.TargetPlayerOrController),
        "triggeredController" => new Subject(SubjectKind.TriggeredController),
        "triggeredOwner" => new Subject(SubjectKind.TriggeredOwner),
        "castThisWay" => new Subject(SubjectKind.CastThisWay),
        "playersOtherThanTargetController" => new Subject(SubjectKind.PlayersOtherThanTargetController),
        "attackersBlockedByTarget" => new Subject(SubjectKind.AttackersBlockedByTarget),
        "blockedByBatchThisTurn" => new Subject(SubjectKind.BlockedByBatchThisTurn),
        "blockedBySelfThisCombat" => new Subject(SubjectKind.BlockedBySelfThisCombat),
        "attachedOwner" => new Subject(SubjectKind.AttachedOwner),
        "attachedController" => new Subject(SubjectKind.AttachedController),
        "targetOwner" => new Subject(SubjectKind.TargetOwner),
        "triggered" => Subject.Triggered,
        "triggeredPlayer" => Subject.TriggeredPlayer,
        "triggeredPlayers" => Subject.TriggeredPlayers,
        "attached" => Subject.Attached,
        "pairedWithTarget" => new Subject(SubjectKind.PairedWithTarget),
        "attachedHost" => new Subject(SubjectKind.AttachedHost),
        "eachTarget" => new Subject(SubjectKind.EachTarget),
        "granter" => new Subject(SubjectKind.Granter),
        "sourceController" => new Subject(SubjectKind.SourceController),
        "sourceOwner" => new Subject(SubjectKind.SourceOwner),
        "playersOtherThanSourceOwner" => new Subject(SubjectKind.PlayersOtherThanSourceOwner),
        "granterPermanent" => new Subject(SubjectKind.GranterPermanent),
        "created" => new Subject(SubjectKind.Created),
        "becameCreature" => new Subject(SubjectKind.BecameCreature),
        "found" => new Subject(SubjectKind.Found),
        "foughtThisWay" => new Subject(SubjectKind.FoughtThisWay),
        "sacrificed" => new Subject(SubjectKind.Sacrificed),
        "tappedForCost" => new Subject(SubjectKind.TappedForCost),
        "sacrificers" => new Subject(SubjectKind.Sacrificers),
        "amassed" => new Subject(SubjectKind.Amassed),
        "discarded" => new Subject(SubjectKind.Discarded),
        "yourRingBearer" => new Subject(SubjectKind.RingBearer),
        "playerToYourRight" => new Subject(SubjectKind.PlayerToYourRight),
        "attackersOfTriggered" => new Subject(SubjectKind.AttackersOfTriggered),
        "attackers" => new Subject(SubjectKind.Attackers),
        "convokers" => new Subject(SubjectKind.Convokers),
        "batch" => new Subject(SubjectKind.Batch),
        "opponentsWhoDiscardedHand" => new Subject(SubjectKind.OpponentsWhoDiscardedHand),
        "chosen" => new Subject(SubjectKind.Chosen),
        "tappedThisWay" => new Subject(SubjectKind.TappedThisWay),
        "nontokenAttachedToTriggered" => new Subject(SubjectKind.NontokenAttachedToTriggered),
        "chosenPlayer" => new Subject(SubjectKind.ChosenPlayer),
        "targetsNotChosen" => new Subject(SubjectKind.TargetsNotChosen),
        "exiled" => new Subject(SubjectKind.ExiledThisWay),
        "exiledForCost" => new Subject(SubjectKind.ExiledForCost),
        "exiledWithThis" => new Subject(SubjectKind.ExiledWithSource),
        "assimilatedWithThis" => new Subject(SubjectKind.AssimilatedWithSource),
        "exiledWithThisOwner" => new Subject(SubjectKind.ExiledWithSourceOwners),
        "lastControlled" => new Subject(SubjectKind.ControlGainedThisWay),
        "opponentsDamagedBySameName" => new Subject(SubjectKind.OpponentsDamagedBySameName),
        "youAndChosenPlayer" => new Subject(SubjectKind.YouAndChosenPlayer),
        "opponentsWhoVotedWithYou" => new Subject(SubjectKind.OpponentsWhoVotedWithYou),
        "youAndOpponentsWhoVotedWithYou" => new Subject(SubjectKind.YouAndOpponentsWhoVotedWithYou),
        "controllersOfDestroyed" => new Subject(SubjectKind.ControllersOfDestroyed),
        "eachDestroyedToGraveyardController" => new Subject(SubjectKind.EachDestroyedToGraveyardController),
        "eachDestroyedController" => new Subject(SubjectKind.EachDestroyedController),
        "controllersOfExiled" => new Subject(SubjectKind.ControllersOfExiled),
        "playersDamagedThisWay" => new Subject(SubjectKind.PlayersDamagedThisWay),
        "opponentsWhoDiscardedSharingType" => new Subject(SubjectKind.OpponentsWhoDiscardedSharingType),
        "playersWhoDrewThisWay" => new Subject(SubjectKind.PlayersWhoDrewThisWay),
        "enchantedPlayer" => new Subject(SubjectKind.EnchantedPlayer),
        "playersWithoutMaxSpeed" => new Subject(SubjectKind.PlayersWithoutMaxSpeed),
        "activePlayer" => new Subject(SubjectKind.ActivePlayer),
        "otherPlayers" => new Subject(SubjectKind.OtherPlayers),
        "otherOpponents" => new Subject(SubjectKind.OtherOpponents),
        "triggeredControllerOpponents" => new Subject(SubjectKind.TriggeredControllerOpponents),
        "triggeredPlayerOpponents" => new Subject(SubjectKind.TriggeredPlayerOpponents),
        "attackedBySelf" => new Subject(SubjectKind.AttackedBySource),
        "defendingPlayer" => new Subject(SubjectKind.DefendingPlayer),
        "attackedByTriggered" => new Subject(SubjectKind.AttackedByTriggered),
        "playersAttackedBySelfThisTurn" => new Subject(SubjectKind.PlayersAttackedBySourceThisTurn),
        "enteredThisWay" => new Subject(SubjectKind.EnteredThisWay),
        _ when text.StartsWith("eachTarget") && int.TryParse(text[10..], out int et) => new Subject(SubjectKind.EachTarget, et - 1),
        _ when text.StartsWith("targetController") && int.TryParse(text[16..], out int c) => new Subject(SubjectKind.TargetController, c - 1),
        _ when text.StartsWith("target") && int.TryParse(text[6..], out int n) => Subject.TargetAt(n - 1),
        _ => throw new FormatException($"Unknown subject '{text}'."),
    };

    /// <summary>A subject string, or { "each": filter } for every matching permanent (controller defaults to any).</summary>
    public static Subject ParseSubject(JsonElement e) =>
        e.ValueKind == JsonValueKind.String ? ParseSubject(e.GetString())
        : e.TryGetProperty("playersWithLife", out var pwl) ? new Subject(SubjectKind.PlayersWithLife, pwl.GetInt32())
        // { "eachTarget": filter }: the targets matching the filter ("each of those creatures you don't control").
        : e.TryGetProperty("eachTarget", out var etf) ? new Subject(SubjectKind.EachTarget, 0, ParseFilter(etf, ControllerFilter.Any))
        : e.TryGetProperty("each", out var f) ? Subject.Each(ParseFilter(f, ControllerFilter.Any)) with
        {
            ControlledByTarget = e.TryGetProperty("controlledBy", out var cbt) && cbt.GetString() is not ("chosenPlayer" or "triggeredPlayer" or "defendingPlayer"),
            ControlledByDefendingPlayer = e.TryGetProperty("controlledBy", out var cbdp) && cbdp.GetString() == "defendingPlayer",
            ControlledByChosenPlayer = e.TryGetProperty("controlledBy", out var cbc) && cbc.GetString() == "chosenPlayer",
            ControlledByTriggeredPlayer = e.TryGetProperty("controlledBy", out var cbtp) && cbtp.GetString() == "triggeredPlayer",
            OwnedByTarget = e.TryGetProperty("ownedBy", out _),
            SameNameAsTarget = e.TryGetProperty("sameNameAs", out _),
            TargetAndSharingColor = Bool(e, "targetAndSharingColor"),
            ExceptTargets = Bool(e, "exceptTargets"),
            ExceptChosen = Bool(e, "exceptChosen"),
            ExceptTriggered = Bool(e, "exceptTriggered"),
            AttachedToTarget = e.TryGetProperty("attachedTo", out var attTo) && attTo.GetString() != "eachTarget",
            AttachedToEachTarget = e.TryGetProperty("attachedTo", out var attEach) && attEach.GetString() == "eachTarget",
            Index = e.TryGetProperty("attachedTo", out var att) ? ParseSubject(att.GetString()).Index
                : e.TryGetProperty("controlledBy", out var cb) && cb.GetString() is not ("chosenPlayer" or "triggeredPlayer" or "defendingPlayer") ? ParseSubject(cb.GetString()).Index
                : e.TryGetProperty("ownedBy", out var ob) ? ParseSubject(ob.GetString()).Index
                : e.TryGetProperty("sameNameAs", out var sna) ? ParseSubject(sna.GetString()).Index : 0,
        }
        // { "anyOf": [subject, …] }: "that card and the sacrificed card".
        : e.TryGetProperty("anyOf", out var several) ? new Subject(SubjectKind.AnyOf) { Parts = several.EnumerateArray().Select(ParseSubject).ToList() }
        : e.TryGetProperty("discarded", out var df) ? new Subject(SubjectKind.Discarded, Filter: ParseFilter(df, ControllerFilter.Any))
        : e.TryGetProperty("milled", out var mf) ? new Subject(SubjectKind.Milled, Filter: ParseFilter(mf, ControllerFilter.Any))
        : e.TryGetProperty("inYourGraveyard", out var iyg) ? new Subject(SubjectKind.InYourGraveyard, Filter: ParseFilter(iyg, ControllerFilter.Any))
        : e.TryGetProperty("exiledWithThis", out var ewt) ? new Subject(SubjectKind.ExiledWithSource, Filter: ParseFilter(ewt, ControllerFilter.Any))
        : e.TryGetProperty("choose", out var cf) ? new Subject(SubjectKind.ChooseOne, Filter: ParseFilter(cf, ControllerFilter.You))
        : e.TryGetProperty("damagedThisWay", out var dtw) ? new Subject(SubjectKind.DamagedThisWay, Filter: ParseFilter(dtw, ControllerFilter.Any))
        : throw new FormatException($"Unknown subject {e.GetRawText()}.");

    public static TriggerEvent ParseTrigger(string text) => text switch
    {
        "enters" => TriggerEvent.EntersBattlefield,
        "dies" => TriggerEvent.Dies,
        "attacks" => TriggerEvent.Attacks,
        "upkeep" => TriggerEvent.YourUpkeep,
        "endStep" => TriggerEvent.YourEndStep,
        "combatDamageToPlayer" => TriggerEvent.DealsCombatDamageToPlayer,
        "combatDamageToPlayerOrPlaneswalker" => TriggerEvent.DealsCombatDamageToPlayerOrPlaneswalker,
        "permanentLeaves" => TriggerEvent.PermanentLeaves,
        "permanentReturnedToHand" => TriggerEvent.PermanentReturnedToHand,
        "diesOrExiled" => TriggerEvent.DiesOrExiled,
        "blocks" => TriggerEvent.Blocks,
        "attacksOrBlocks" => TriggerEvent.AttacksOrBlocks,
        "creatureEnters" => TriggerEvent.CreatureEnters,
        "landfall" => TriggerEvent.LandEnters,
        "creatureDies" => TriggerEvent.CreatureDies,
        "gainLife" => TriggerEvent.YouGainLife,
        "castSpell" => TriggerEvent.YouCastSpell,
        "youPlayLand" => TriggerEvent.YouPlayLand,
        "opponentPlaysLand" => TriggerEvent.OpponentPlaysLand,
        "castOrCopy" => TriggerEvent.YouCastOrCopySpell,
        "attackedUnblockedByOpponent" => TriggerEvent.AttackedUnblockedByOpponent,
        "dealsDamageToCreatures" => TriggerEvent.DealsDamageToCreatures,
        "opponentSourceDamagesYouOrYours" => TriggerEvent.OpponentSourceDamagesYouOrYours,
        "sacrificedForEmerge" => TriggerEvent.SacrificedForEmerge,
        "creatureAttacksUnblocked" => TriggerEvent.CreatureAttacksUnblocked,
        "attacksPlayerUnblocked" => TriggerEvent.AttacksPlayerUnblocked,
        "hauntedCreatureDies" => TriggerEvent.HauntedCreatureDies,
        "youWinCoinFlip" => TriggerEvent.YouWinCoinFlip,
        "youRollDice" => TriggerEvent.YouRollDice,
        "youRollNatural20" => TriggerEvent.YouRollNatural20,
        "youRollHighestNatural" => TriggerEvent.YouRollHighestNatural,
        "youCompleteDungeon" => TriggerEvent.YouCompleteDungeon,
        "youGetEnergy" => TriggerEvent.YouGetEnergy,
        "dealsDamageToPlayer" => TriggerEvent.DealsDamageToPlayer,
        "opponentDealtDamage" => TriggerEvent.OpponentDealtDamage,
        "beginCombat" => TriggerEvent.YourBeginCombat,
        "youAttack" => TriggerEvent.YouAttack,
        "youAttackWith" => TriggerEvent.YouAttackWithMatching,
        "opponentCastsSpell" => TriggerEvent.OpponentCastsSpell,
        "opponentCastsFirstSpellOfGame" => TriggerEvent.OpponentCastsFirstSpellOfGame,
        "creatureAttacks" => TriggerEvent.CreatureAttacks,
        "opponentLosesLife" => TriggerEvent.OpponentLosesLife,
        "opponentBecomesMonarch" => TriggerEvent.OpponentBecomesMonarch,
        "dayNightChanges" => TriggerEvent.DayNightChanges,
        "trains" => TriggerEvent.Trains,
        "youPlayExiledWithThis" => TriggerEvent.YouPlayExiledWithThis,
        "playerPlaysExiledWithThis" => TriggerEvent.PlayerPlaysExiledWithThis,
        "youCastFromLibraryTopWithThis" => TriggerEvent.YouCastFromLibraryTopWithThis,
        "permanentDealtDamage" => TriggerEvent.PermanentDealtDamage,
        "enchantedPlayerCopiesSpell" => TriggerEvent.EnchantedPlayerCopiesSpell,
        "creaturesTargetedByActivatedAbility" => TriggerEvent.CreaturesYouControlTargetedByActivatedAbility,
        "draw" => TriggerEvent.YouDrawCard,
        "creatureCombatDamageToPlayer" => TriggerEvent.CreatureDealsCombatDamageToPlayer,
        "eachEndStep" => TriggerEvent.EachEndStep,
        "eachBeginCombat" => TriggerEvent.EachBeginCombat,
        "endOfCombat" => TriggerEvent.EndOfCombat,
        "eachUpkeep" => TriggerEvent.EachUpkeep,
        "countersPlaced" => TriggerEvent.CountersPlaced,
        "becomesTapped" => TriggerEvent.BecomesTapped,
        "opponentDraws" => TriggerEvent.OpponentDrawsCard,
        "eachDrawStep" => TriggerEvent.EachDrawStep,
        "anyPlayerCastsSpell" => TriggerEvent.AnyPlayerCastsSpell,
        "selfSacrificed" => TriggerEvent.SelfSacrificed,
        "noncombatDamageToOpponent" => TriggerEvent.YourSourceDealsNoncombatDamageToOpponent,
        "yourSpellDamagesItsOnlyCreatureTarget" => TriggerEvent.YourSpellDamagesItsOnlyCreatureTarget,
        "enchantedDealsDamageToOpponent" => TriggerEvent.EnchantedDealsDamageToOpponent,
        "enchantedDealsDamage" => TriggerEvent.EnchantedDealsDamage,
        "creatureDealtDamage" => TriggerEvent.CreatureDealtDamage,
        "opponentDestroysYourPermanent" => TriggerEvent.OpponentDestroysYourPermanent,
        "becomesSaddled" => TriggerEvent.BecomesSaddled,
        "becomesCrewed" => TriggerEvent.BecomesCrewed,
        "becomesPlotted" => TriggerEvent.BecomesPlotted,
        "creatureCombatDamage" => TriggerEvent.CreatureDealsCombatDamage,
        "dealsCombatDamage" => TriggerEvent.DealsCombatDamage,
        "dealsCombatDamageToCreature" => TriggerEvent.DealsCombatDamageToCreature,
        "opponentDiscards" => TriggerEvent.OpponentDiscards,
        "becomesUntapped" => TriggerEvent.BecomesUntapped,
        "chapter" => TriggerEvent.Chapter,
        "permanentEnters" => TriggerEvent.PermanentEnters,
        "leavesGraveyard" => TriggerEvent.LeavesGraveyard,
        "exiledFromLibraryOrGraveyard" => TriggerEvent.ExiledFromLibraryOrGraveyard,
        "exiledFromGraveyard" => TriggerEvent.ExiledFromGraveyard,
        "exiledFromGraveyardOrBattlefield" => TriggerEvent.ExiledFromGraveyardOrBattlefield,
        "creatureCombatDamageToPlayerOrPlaneswalker" => TriggerEvent.CreatureDealsCombatDamageToPlayerOrPlaneswalker,
        "creatureDamageToPlayerOrPlaneswalker" => TriggerEvent.CreatureDealsDamageToPlayerOrPlaneswalker,
        "youRevealFirstDraw" => TriggerEvent.YouRevealFirstDraw,
        "precombatMain" => TriggerEvent.YourPrecombatMain,
        "eachPrecombatMain" => TriggerEvent.EachPrecombatMain,
        "putIntoGraveyard" => TriggerEvent.PutIntoGraveyard,
        "becomesTarget" => TriggerEvent.BecomesTargetOfOpponent,
        "activateAbility" => TriggerEvent.YouActivateAbility,
        "playerLosesLife" => TriggerEvent.PlayerLosesLife,
        "youSacrifice" => TriggerEvent.YouSacrifice,
        "youForage" => TriggerEvent.YouForage,
        "youGiveGift" => TriggerEvent.YouGiveGift,
        "youGainOrLoseLife" => TriggerEvent.YouGainOrLoseLife,
        "leavesWithoutDying" => TriggerEvent.LeavesWithoutDying,
        "permanentLeavesWithoutDying" => TriggerEvent.PermanentLeavesWithoutDying,
        "yourSourceDealsDamageToYou" => TriggerEvent.YourSourceDealsDamageToYou,
        "creatureDealsDamageToYou" => TriggerEvent.CreatureDealsDamageToYou,
        "permanentDealsDamageToYou" => TriggerEvent.PermanentDealsDamageToYou,
        "becomesUnattached" => TriggerEvent.BecomesUnattached,
        "blocksOrBecomesBlocked" => TriggerEvent.BlocksOrBecomesBlocked,
        "youBecomeTargetOfSpell" => TriggerEvent.YouBecomeTargetOfSpell,
        "youExpend" => TriggerEvent.YouExpend,
        "becomesLevel" => TriggerEvent.BecomesClassLevel,
        "creatureExiledInstead" => TriggerEvent.CreatureExiledInstead,
        "dealtNoncombatDamage" => TriggerEvent.DealtNoncombatDamage,
        "dealtCombatDamage" => TriggerEvent.DealtCombatDamage,
        "becomesBlocked" => TriggerEvent.BecomesBlocked,
        "youScry" => TriggerEvent.YouScry,
        "youCommitCrime" => TriggerEvent.YouCommitCrime,
        "yourSourceNoncombatDamageEqualToToughness" => TriggerEvent.YourSourceNoncombatDamageEqualToToughness,
        "opponentCommitsCrime" => TriggerEvent.OpponentCommitsCrime,
        "youUnlockThisDoor" => TriggerEvent.YouUnlockThisDoor,
        "youFullyUnlockRoom" => TriggerEvent.YouFullyUnlockRoom,
        "yourSecondMainPhase" => TriggerEvent.YourSecondMainPhase,
        "youManifestDread" => TriggerEvent.YouManifestDread,
        "turnedFaceUp" => TriggerEvent.TurnedFaceUp,
        "anyPlayerDraws" => TriggerEvent.AnyPlayerDraws,
        "creatureDiesOrExiled" => TriggerEvent.CreatureDiesOrExiled,
        "permanentDiesOrExiled" => TriggerEvent.PermanentDiesOrExiled,
        "youPayLife" => TriggerEvent.YouPayLife,
        "opponentAttacksYourPlaneswalker" => TriggerEvent.OpponentAttacksYourPlaneswalker,
        "creatureExiledFromBattlefield" => TriggerEvent.CreatureExiledFromBattlefield,
        "permanentBecomesTargetOfOpponentSpell" => TriggerEvent.PermanentBecomesTargetOfOpponentSpell,
        "becomesTargetOfOpponentSpell" => TriggerEvent.BecomesTargetOfOpponentSpell,
        "thisPutIntoGraveyard" => TriggerEvent.ThisPutIntoGraveyard,
        "yourCreaturesAttackPlayer" => TriggerEvent.YourCreaturesAttackPlayer,
        "enchantedPlayerDealtDamage" => TriggerEvent.EnchantedPlayerDealtDamage,
        "enchantedPlayerCastsSpell" => TriggerEvent.EnchantedPlayerCastsSpell,
        "yourPermanentTurnedFaceUp" => TriggerEvent.YourPermanentTurnedFaceUp,
        "youSurveil" => TriggerEvent.YouSurveil,
        "youCollectEvidence" => TriggerEvent.YouCollectEvidence,
        "youBend" => TriggerEvent.YouBend,
        "youInvestigate" => TriggerEvent.YouInvestigate,
        "youAreDealtDamage" => TriggerEvent.YouAreDealtDamage,
        "youSolveCase" => TriggerEvent.YouSolveCase,
        "youDiscover" => TriggerEvent.YouDiscover,
        "creatureExplores" => TriggerEvent.CreatureExplores,
        "creatureConnives" => TriggerEvent.CreatureConnives,
        "creatureExploresLand" => TriggerEvent.CreatureExploresLand,
        "creatureExploresNonland" => TriggerEvent.CreatureExploresNonland,
        "exiledForCraft" => TriggerEvent.ExiledForCraft,
        "youUntapDuringUntapStep" => TriggerEvent.YouUntapDuringUntapStep,
        "permanentBecomesTapped" => TriggerEvent.PermanentBecomesTapped,
        "youScryOrSurveil" => TriggerEvent.YouScryOrSurveil,
        "youWinClash" => TriggerEvent.YouWinClash,
        "youActivateLoyaltyAbility" => TriggerEvent.YouActivateLoyaltyAbility,
        "opponentActivatesLoyaltyAbility" => TriggerEvent.OpponentActivatesLoyaltyAbility,
        "opponentDealtNoncombatDamage" => TriggerEvent.OpponentDealtNoncombatDamage,
        "attachedDealtDamage" => TriggerEvent.AttachedDealtDamage,
        "attachedBecomesTapped" => TriggerEvent.AttachedBecomesTapped,
        "opponentGainsControlFromYou" => TriggerEvent.OpponentGainsControlFromYou,
        "opponentGainsLife" => TriggerEvent.OpponentGainsLife,
        "creatureExploits" => TriggerEvent.CreatureExploits,
        "exploits" => TriggerEvent.SelfExploits,
        "youCopySpell" => TriggerEvent.YouCopySpell,
        "dealsDamage" => TriggerEvent.DealsDamage,
        "chosenCreatureLeaves" => TriggerEvent.ChosenCreatureLeaves,
        "chosenPlayerLoses" => TriggerEvent.ChosenPlayerLoses,
        "playerLoses" => TriggerEvent.PlayerLoses,
        "equippedAttacks" or "enchantedAttacks" => TriggerEvent.EquippedAttacks,
        "equippedAttacksOrBlocks" or "enchantedAttacksOrBlocks" => TriggerEvent.EquippedAttacksOrBlocks,
        "postcombatMain" => TriggerEvent.YourPostcombatMain,
        "enchantedPlayersPostcombatMain" => TriggerEvent.EnchantedPlayersPostcombatMain,
        "mainPhase" => TriggerEvent.YourMainPhase,
        "cardPutIntoGraveyard" => TriggerEvent.CardPutIntoGraveyardNotFromBattlefield,
        "cardPutIntoYourGraveyard" => TriggerEvent.CardPutIntoYourGraveyard,
        "cardPutIntoAnyGraveyard" => TriggerEvent.CardPutIntoAnyGraveyard,
        "equippedCombatDamageToPlayer" => TriggerEvent.EquippedCombatDamageToPlayer,
        "putIntoHandFromGraveyard" => TriggerEvent.PutIntoHandFromGraveyard,
        "combatDamageToYou" => TriggerEvent.CombatDamageToYou,
        "combatDamageToYouOrPlaneswalker" => TriggerEvent.CombatDamageToYouOrPlaneswalker,
        "finalChapterResolved" => TriggerEvent.FinalChapterResolved,
        "ringTempts" => TriggerEvent.RingTemptsYou,
        "leaves" => TriggerEvent.LeavesBattlefield,
        "championed" => TriggerEvent.Championed,
        "ringBearerChosen" => TriggerEvent.RingBearerChosen,
        "tokenCreated" => TriggerEvent.TokenCreated,
        "tokensCreated" => TriggerEvent.TokensCreated,
        "youAttackPlayer" => TriggerEvent.YouAttackPlayer,
        "attackBetweenYouAndEnchanted" => TriggerEvent.AttackBetweenYouAndEnchanted,
        "enchantedPlayerAttacked" => TriggerEvent.EnchantedPlayerAttacked,
        "dealsDamageTo" => TriggerEvent.DealsDamageToCreature,
        "excessNoncombatDamage" => TriggerEvent.ExcessNoncombatDamage,
        "becomesTargetOfSpell" => TriggerEvent.BecomesTargetOfSpell,
        "phasesIn" => TriggerEvent.PhasesIn,
        "equippedBlocksOrBlocked" => TriggerEvent.EquippedBlocksOrBecomesBlocked,
        "equippedBecomesBlocked" => TriggerEvent.EquippedBecomesBlocked,
        "equippedBlockedByCreature" => TriggerEvent.EquippedBecomesBlockedByCreature,
        "equippedBlocksCreature" => TriggerEvent.EquippedBlocksCreature,
        "opponentSourceDamagesYou" => TriggerEvent.OpponentSourceDamagesYou,
        "attachedDealsDamageToPlayer" => TriggerEvent.AttachedDealsDamageToPlayer,
        "permanentBecomesTarget" => TriggerEvent.PermanentBecomesTargetOfOpponent,
        "permanentBecomesTargetOfAny" => TriggerEvent.PermanentBecomesTargetOfAny,
        "cardsPutIntoLibrary" => TriggerEvent.CardsPutIntoLibrary,
        "opponentMills" => TriggerEvent.OpponentMills,
        "youFaceDilemma" => TriggerEvent.YouFaceDilemma,
        "monarchEndStep" => TriggerEvent.MonarchEndStep,
        "damageToYouPrevented" => TriggerEvent.DamageToYouPrevented,
        "playersFinishVoting" => TriggerEvent.PlayersFinishVoting,
        "opponentSacrifices" => TriggerEvent.OpponentSacrifices,
        "playerSacrifices" => TriggerEvent.PlayerSacrifices,
        "exerted" => TriggerEvent.Exerted,
        "transforms" => TriggerEvent.Transforms,
        "mutates" or "creatureMutates" => TriggerEvent.Mutates, // the second one with a filter: other creatures too
        "cycled" => TriggerEvent.Cycled,
        "castThis" => TriggerEvent.CastThis,
        "opponentActivatesAbility" => TriggerEvent.OpponentActivatesAbility,
        "playerActivatesAbility" => TriggerEvent.PlayerActivatesAbility,
        "opponentActivatesAnyAbility" => TriggerEvent.OpponentActivatesAnyAbility,
        "opponentTapsArtifactForMana" => TriggerEvent.OpponentTapsArtifactForMana,
        "creatureLeaves" => TriggerEvent.CreatureLeaves,
        "creaturesAttackOpponent" => TriggerEvent.CreaturesAttackOpponent,
        "playerAttacks" => TriggerEvent.PlayerAttacks,
        "playerAttacksYourOpponent" => TriggerEvent.PlayerAttacksYourOpponent,
        "opponentsAttacked" => TriggerEvent.OpponentsAttacked,
        "creaturesAttackMatching" => TriggerEvent.CreaturesAttackMatching,
        "youActivateNonManaAbility" => TriggerEvent.YouActivateNonManaAbility,
        "yourCreatureAttackingTriggersItsAbility" => TriggerEvent.YourCreatureAttackingTriggersItsAbility,
        "youActivateExhaust" => TriggerEvent.YouActivateExhaust,
        "youActivateBoast" => TriggerEvent.YouActivateBoast,
        "youForetell" => TriggerEvent.YouForetell,
        "youExileFromHandOrBattlefield" => TriggerEvent.YouExileFromHandOrBattlefield,
        "excessDamage" => TriggerEvent.ExcessDamage,
        "youActivateNinjutsu" => TriggerEvent.YouActivateNinjutsu,
        "youActivatePowerUp" => TriggerEvent.YouActivatePowerUp,
        "youActivateEmbalmOrEternalize" => TriggerEvent.YouActivateEmbalmOrEternalize,
        "youActivateThisOutlast" => TriggerEvent.YouActivateThisOutlast,
        "tappedForTeamwork" => TriggerEvent.TappedForTeamwork,
        "yourAbilityTargets" => TriggerEvent.YourAbilityTargets,
        "crewsOrSaddles" => TriggerEvent.CrewsOrSaddles,
        "enchantedControllersUpkeep" => TriggerEvent.EnchantedControllersUpkeep,
        "enchantedControllersDrawStep" => TriggerEvent.EnchantedControllersDrawStep,
        "equippedAbilityActivated" => TriggerEvent.EquippedAbilityActivated,
        "yourSpellDealsDamage" => TriggerEvent.YourSpellDealsDamage,
        "creatureCombatDamageToThis" => TriggerEvent.CreatureDealsCombatDamageToThis,
        "evolves" => TriggerEvent.ThisEvolves,
        "youTapThisForMana" => TriggerEvent.YouTapThisForMana,
        "enchantedPlayersFirstUpkeep" => TriggerEvent.EnchantedPlayersFirstUpkeep,
        "dealsDamageToOpponent" => TriggerEvent.DealsDamageToOpponent,
        "becomesTargetOfAny" => TriggerEvent.BecomesTarget,
        "becomesTargetFirstTimeEachTurn" => TriggerEvent.BecomesTargetFirstTimeEachTurn,
        "attachedBecomesTarget" => TriggerEvent.AttachedBecomesTarget,
        "attachedBecomesTargetOfSpell" => TriggerEvent.AttachedBecomesTargetOfSpell,
        "counterRemoved" => TriggerEvent.CounterRemoved,
        "playerTapsLandForMana" => TriggerEvent.PlayerTapsLandForMana,
        "spellCausesYouToGainLife" => TriggerEvent.SpellCausesYouToGainLife,
        "opponentTapsLandForMana" => TriggerEvent.OpponentTapsLandForMana,
        "blocksOrBlockedBy" => TriggerEvent.BlocksOrBecomesBlockedByCreature,
        "blockedByCreature" => TriggerEvent.BecomesBlockedByCreature,
        "blocksCreature" => TriggerEvent.BlocksCreature,
        "youBecomeTargetOfOpponent" => TriggerEvent.YouBecomeTargetOfOpponent,
        "discardedByOpponent" => TriggerEvent.DiscardedByOpponent,
        "discardedThis" => TriggerEvent.DiscardedThis,
        "creatureBlocks" => TriggerEvent.CreatureBlocks,
        "opponentsDealtCombatDamageDuringYourTurn" => TriggerEvent.OpponentsDealtCombatDamageDuringYourTurn,
        "opponentsDealtCombatDamage" => TriggerEvent.OpponentsDealtCombatDamage,
        "yourSourcesDealDamageToOpponents" => TriggerEvent.YourSourcesDealDamageToOpponents,
        "yourSourcesDealDamageToPlayers" => TriggerEvent.YourSourcesDealDamageToPlayers,
        "playerDiscards" => TriggerEvent.PlayerDiscards,
        "playerCycles" => TriggerEvent.PlayerCycles,
        "dealtDamage" => TriggerEvent.DealtDamage,
        "attachedBlocks" => TriggerEvent.AttachedBlocks,
        "becomesAttached" => TriggerEvent.BecomesAttached,
        "youTapOpponentsCreature" => TriggerEvent.YouTapOpponentsCreature,
        "permanentDies" => TriggerEvent.PermanentDies,
        "state" => TriggerEvent.StateTrigger,
        "becomesRenowned" => TriggerEvent.BecomesRenowned,
        "becomesMonstrous" => TriggerEvent.BecomesMonstrous,
        "creatureBecomesRenowned" => TriggerEvent.CreatureBecomesRenowned,
        "creatureBecomesBlocked" => TriggerEvent.CreatureBecomesBlocked,
        "creatureFights" => TriggerEvent.CreatureFights,
        "becomesTargetOfYours" => TriggerEvent.BecomesTargetOfYours,
        "opponentSearchesLibrary" => TriggerEvent.OpponentSearchesLibrary,
        "opponentShufflesLibrary" => TriggerEvent.OpponentShufflesLibrary,
        "yourSpellOrAbilityCountersSpell" => TriggerEvent.YourSpellOrAbilityCountersSpell,
        "yourSourceDealsDamageToOpponent" => TriggerEvent.YourSourceDealsDamageToOpponent,
        "yourSourceDealsDamageToPlayer" => TriggerEvent.YourSourceDealsDamageToPlayer,
        "creatureCombatDamageToPlaneswalker" => TriggerEvent.CreatureDealsCombatDamageToPlaneswalker,
        "creatureCombatDamageToCreature" => TriggerEvent.CreatureDealsCombatDamageToCreature,
        _ => throw new FormatException($"Unknown trigger '{text}'."),
    };

    /// <summary>
    /// { "types": ["instant", "sorcery"], "not": ["creature"], "subtype": "Elf", "controller": "you", "other": true,
    ///   "minPower": 4, "maxPower": 2, "minToughness": 4, "minManaValue": 6, "maxManaValue": 2, "colors": ["B", "R"],
    ///   "keyword": "Flying", "without": "Flying", "tapped": true, "inCombat": true, "attacking": true, "blocking": true,
    ///   "multicolored": true, "colorless": true, "enchanted": true, "equipped": true, "commander": true,
    ///   "token": false, "supertype": "basic", "notSubtype": "Human" }
    /// </summary>
    public static ObjectFilter ParseFilter(JsonElement f) => ParseFilter(f, ControllerFilter.You);

    public static ObjectFilter ParseFilter(JsonElement f, ControllerFilter defaultController)
    {
        CardType Types(string name) => f.TryGetProperty(name, out var list)
            ? list.EnumerateArray().Aggregate((CardType)0, (acc, t) => acc | (Enum.TryParse<CardType>(t.GetString(), ignoreCase: true, out var type) ? type : throw new FormatException($"Unknown card type '{t}'.")))
            : 0;
        int? Int(string name) => f.TryGetProperty(name, out var v) ? v.GetInt32() : null;
        bool? OptBool(string name) => f.TryGetProperty(name, out var v) ? v.GetBoolean() : null;
        return new ObjectFilter(
            Types("types"),
            Types("not"),
            f.TryGetProperty("subtype", out var subtype) ? subtype.GetString() : null,
            f.TryGetProperty("controller", out var controller) ? ParseController(controller.GetString()!) : defaultController,
            Bool(f, "other"),
            Int("minPower"),
            OptBool("token"),
            Int("maxPower"),
            Int("minToughness"),
            Int("minManaValue"),
            Int("maxManaValue"),
            f.TryGetProperty("colors", out var colors) ? colors.EnumerateArray().Select(c => c.GetString()!).ToList() : null,
            f.TryGetProperty("keyword", out var kw) ? ParseKeyword(kw.GetString()!) : null,
            f.TryGetProperty("without", out var without) && without.ValueKind == JsonValueKind.String ? ParseKeyword(without.GetString()!) : null,
            OptBool("tapped"),
            OptBool("inCombat"),
            OptBool("attacking"),
            f.TryGetProperty("supertype", out var st) ? Enum.Parse<Supertype>(st.GetString()!, ignoreCase: true) : 0,
            f.TryGetProperty("notSubtype", out var ns) ? ns.GetString() : null,
            f.TryGetProperty("name", out var nm) ? nm.GetString() : null,
            OptBool("hasCounters"),
            f.TryGetProperty("anyOf", out var anyOf) ? anyOf.EnumerateArray().Select(x => ParseFilter(x, ControllerFilter.Any)).ToList() : null,
            Bool(f, "attachedToSource"),
            Bool(f, "chosenColor"),
            Bool(f, "chosenType"),
            Bool(f, "damagedBySource"),
            Bool(f, "maxManaValueSourcePower"),
            OptBool("attached"),
            f.TryGetProperty("notSupertype", out var nst) ? Enum.Parse<Supertype>(nst.GetString()!, ignoreCase: true) : 0,
            Bool(f, "maxManaValueLandCount"),
            Bool(f, "ownedByYou"),
            Bool(f, "putIntoZoneThisTurn"),
            OptBool("blocking"),
            OptBool("multicolored"),
            OptBool("colorless"),
            OptBool("enchanted"),
            OptBool("equipped"),
            OptBool("commander"),
            OptBool("inHand"),
            Bool(f, "fromBattlefieldThisTurn"),
            Bool(f, "paidWithTreasure"),
            Bool(f, "chosenParity"),
            Bool(f, "sharesNameWithYourLegendary"),
            Int("maxToughness"),
            Bool(f, "notChosenType"),
            Bool(f, "leastPower"),
            Bool(f, "damagedThisTurn"),
            Bool(f, "blockingSource"),
            Bool(f, "dealtCombatDamageToYou"),
            Bool(f, "maxManaValueTriggerAmount"))
        {
            MaxPowerTriggered = Bool(f, "maxPowerTriggered"),
            FaceDown = f.TryGetProperty("faceDown", out var fdn) ? fdn.GetBoolean() : null,
            NotAttachedToSource = Bool(f, "notAttachedToSource"),
            NotGranter = Bool(f, "notGranter"),
            IsGranter = Bool(f, "isGranter"),
            NotPutThereThisCombat = Bool(f, "notPutThereThisCombat"),
            HasNonManaActivatedAbility = Bool(f, "hasNonManaActivatedAbility"),
            HasActivatedAbility = Bool(f, "hasActivatedAbility"),
            DoubleFaced = Bool(f, "doubleFaced"),
            CastWithManaFromSource = Bool(f, "castWithManaFromThis"),
            NotNamedLikeYourRooms = Bool(f, "notNamedLikeYourRooms"),
            NotNamedLikeSource = Bool(f, "notNamedLikeSource"),
            NamedLikeSource = Bool(f, "namedLikeSource"),
            NotNamedLikeYourTokens = Bool(f, "notNamedLikeYourTokens"),
            NotNamedLikeYour = f.TryGetProperty("notNamedLikeYour", out var nnly) ? nnly.GetString() : null,
            NotNamedLikeYourOtherPermanents = Bool(f, "notNamedLikeYourOtherPermanents"),
            PowerParityChosen = Bool(f, "powerParityChosen"),
            ManaValueParityChosen = Bool(f, "manaValueParityChosen"),
            TwoOrMoreCardTypes = Bool(f, "twoOrMoreCardTypes"),
            Historic = Bool(f, "historic"),
            HasToxic = Bool(f, "hasToxic"),
            LessManaValueThanSourcePower = Bool(f, "lessManaValueThanSourcePower"),
            PowerIsX = Bool(f, "powerIsX"),
            DamagedThisTurnByYourSpider = Bool(f, "damagedThisTurnByYourSpider"),
            DamagedThisTurnByYourPermanentOrSpell = f.TryGetProperty("damagedThisTurnByYourPermanentOrSpell", out var dtps) ? ParseFilter(dtps, ControllerFilter.Any) : null,
            SnowManaOfItsColorsSpent = Bool(f, "snowManaOfItsColorsSpent"),
            IsSpell = Bool(f, "isSpell"),
            AsAdventure = Bool(f, "asAdventure"),
            HasForetell = Bool(f, "hasForetell"),
            AttachedToThis = Bool(f, "attachedToThis"),
            LesserPowerThanSource = Bool(f, "lesserPower"),
            PowerGreaterThan = f.TryGetProperty("powerGreaterThan", out var pgt) ? ParseQuantity(pgt) : null,
            ManaValueGreaterThan = f.TryGetProperty("manaValueGreaterThan", out var mvgt) ? ParseQuantity(mvgt) : null,
            WithLevelUp = Bool(f, "withLevelUp"),
            CreatedWithThis = Bool(f, "createdWithThis"),
            Played = f.TryGetProperty("played", out var fpl) ? fpl.GetBoolean() : null,
            PowerLessThan = f.TryGetProperty("powerLessThan", out var plt) ? ParseQuantity(plt) : null,
            ToughnessLessThanSourcePower = Bool(f, "toughnessLessThanPower"),
            GreaterPowerThanSource = Bool(f, "greaterPower"),
            GreaterToughnessThanSource = Bool(f, "greaterToughness"),
            BlockedOrBlockedByLegendaryThisTurn = Bool(f, "blockedOrBlockedByLegendary"),
            BlockedOrBlockedByThisTurn = f.TryGetProperty("blockedOrBlockedBy", out var bbt) ? ParseFilter(bbt, ControllerFilter.Any) : null,
            HasCycling = Bool(f, "hasCycling"),
            HasEmbalmOrEternalize = Bool(f, "hasEmbalmOrEternalize"),
            DiscardedThisTurn = Bool(f, "discardedThisTurn"),
            SharesColorWithYourLegendaryCreature = Bool(f, "sharesColorWithYourLegendary"),
            NoSharedCreatureTypeWithYours = Bool(f, "noSharedCreatureType"),
            Renowned = Bool(f, "renowned"),
            PreparedSpell = Bool(f, "preparedSpell"),
            IsRemembered = Bool(f, "remembered"),
            ToughnessAbovePower = Bool(f, "toughnessAbovePower"),
            MaxPowerPlusToughness = f.TryGetProperty("maxPowerPlusToughness", out var mppt) ? mppt.GetInt32() : null,
            MaxPowerFrom = f.TryGetProperty("maxPowerFrom", out var mpf) ? ParseQuantity(mpf) : null,
            MaxToughnessFrom = f.TryGetProperty("maxToughnessFrom", out var mtf) ? ParseQuantity(mtf) : null,
            MaxManaValueFrom = f.TryGetProperty("maxManaValueFrom", out var mmvf) ? ParseQuantity(mmvf) : null,
            EnteredFromHand = Bool(f, "enteredFromHand"),
            DealtDamageThisTurnByYourSource = Bool(f, "dealtDamageThisTurnByYourSource"),
            MinPowerFrom = f.TryGetProperty("minPowerFrom", out var mnpf) ? ParseQuantity(mnpf) : null,
            BasePowerOrToughnessAtMost = f.TryGetProperty("basePowerOrToughnessAtMost", out var bpt) ? bpt.GetInt32() : null,
            Transformed = OptBool("transformed"),
            WithCounterKind = f.TryGetProperty("hasCounterKind", out var hck) ? ParseCounterKind(hck.GetString()) : null,
            WithoutCounterKind = f.TryGetProperty("noCounterKind", out var nck) ? ParseCounterKind(nck.GetString()) : null,
            AttackingYou = Bool(f, "attackingYou"),
            LeastPowerOnBattlefield = Bool(f, "leastPowerOnBattlefield"),
            DamagedByAttached = Bool(f, "damagedByAttached"),
            AttackingEnchantedPlayer = Bool(f, "attackingEnchantedPlayer"),
            AttackingYouDirectly = Bool(f, "attackingYouDirectly"),
            AttackingYourOpponent = Bool(f, "attackingYourOpponent"),
            CrewedSourceThisTurn = Bool(f, "crewedSourceThisTurn"),
            SaddledSourceThisTurn = Bool(f, "saddledSourceThisTurn"),
            MaxManaValueYourCounters = Bool(f, "maxManaValueYourCounters"),
            FromGraveyard = Bool(f, "fromGraveyard"),
            ManaValuePowerOrToughnessIsChosenNumber = Bool(f, "manaValuePowerOrToughnessIsChosenNumber"),
            ManaValueIsChosenNumber = Bool(f, "manaValueIsChosenNumber"),
            HasAttachedSubtype = f.TryGetProperty("hasAttachedSubtype", out var has) ? has.GetString() : null,
            EnteredOrCastFromExile = Bool(f, "enteredOrCastFromExile"),
            SnowOrCouldProduceColorless = Bool(f, "snowOrCouldProduceColorless"),
            CouldProduceColorless = Bool(f, "couldProduceColorless"),
            ManaCostIs = f.TryGetProperty("manaCostIs", out var mci) ? mci.EnumerateArray().Select(m => m.GetString()!).ToList() : null,
            EnteredFromExile = Bool(f, "enteredFromExile"),
            EnteredOrCastFromGraveyard = Bool(f, "enteredOrCastFromGraveyard"),
            CastWithMana = Bool(f, "castWithMana"),
            Modal = Bool(f, "modal"),
            CastFromGraveyardOrExile = Bool(f, "castFromGraveyardOrExile"),
            HasXInCost = Bool(f, "hasX"),
            PhyrexianManaInCost = Bool(f, "phyrexianManaInCost"),
            CastFromHand = Bool(f, "castFromHand"),
            Kicked = Bool(f, "kicked"),
            NotCastFromHand = Bool(f, "notCastFromHand"),
            CastNotFromHand = Bool(f, "castNotFromHand"),
            BasePower = f.TryGetProperty("basePower", out var fbp) ? fbp.GetInt32() : null,
            BaseToughness = f.TryGetProperty("baseToughness", out var fbtg) ? fbtg.GetInt32() : null,
            BasePowerOrToughness = f.TryGetProperty("basePowerOrToughness", out var fbpt) ? fbpt.GetInt32() : null,
            PowerAboveBase = Bool(f, "powerAboveBase"),
            ControlledByMonarch = Bool(f, "controlledByMonarch"),
            DiscardedOrMilledThisTurn = Bool(f, "discardedOrMilledThisTurn"),
            ControllerCombatDamagedBySubtype = f.TryGetProperty("controllerCombatDamagedBy", out var fccd) ? fccd.GetProperty("subtype").GetString() : null,
            ControllerCombatDamagedBySubtypeCount = f.TryGetProperty("controllerCombatDamagedBy", out var fccn) && fccn.TryGetProperty("count", out var fccc) ? fccc.GetInt32() : 1,
            MaxManaValueGraveyardCount = f.TryGetProperty("maxManaValueGraveyardCount", out var mvgc) ? ParseFilter(mvgc, ControllerFilter.Any) : null,
            WasCast = f.TryGetProperty("wasCast", out var fwc) ? fwc.GetBoolean() : null,
            FromExile = Bool(f, "fromExile"),
            ExiledWithSource = Bool(f, "exiledWithSource"),
            ManaValueIsX = Bool(f, "manaValueIsX"),
            SharesCreatureTypeWithTriggered = Bool(f, "sharesCreatureTypeWithTriggered"),
            SharesCreatureTypeWithYourCreature = Bool(f, "sharesCreatureTypeWithYourCreature"),
            NotColors = f.TryGetProperty("notColors", out var notColors) ? notColors.EnumerateArray().Select(c => c.GetString()!).ToList() : null,
            ChosenName = Bool(f, "chosenName"),
            ManaValueIsTriggerAmount = Bool(f, "manaValueIsTriggerAmount"),
            SameNameAsTriggered = Bool(f, "sameNameAsTriggered"),
            IsSource = Bool(f, "self"),
            WithoutKeywords = f.TryGetProperty("without", out var withoutAll) && withoutAll.ValueKind == JsonValueKind.Array
                ? withoutAll.EnumerateArray().Select(k => ParseKeyword(k.GetString()!)).ToList() : null,
            PowerNotEqualToughness = Bool(f, "powerNotEqualToughness"),
            NotOwnedByYou = Bool(f, "notOwnedByYou"),
            OwnedByOpponent = Bool(f, "ownedByOpponent"),
            NotOwnedByItsController = Bool(f, "notOwnedByController"),
            OwnedByYou = Bool(f, "ownedByYou"),
            AttackedThisTurn = Bool(f, "attackedThisTurn"),
            AttackedThisCombat = Bool(f, "attackedThisCombat"),
            EnteredThisTurn = Bool(f, "enteredThisTurn"),
            AmongFound = Bool(f, "amongFound"),
            Modified = Bool(f, "modified"),
            Blocked = Bool(f, "blocked"),
            Unblocked = Bool(f, "unblocked"),
            AttackingAlone = Bool(f, "attackingAlone"),
            CastUsingTeamwork = Bool(f, "castUsingTeamwork"),
            FirstTappedThisTurn = Bool(f, "firstTappedThisTurn"),
            Monstrous = Bool(f, "monstrous"),
            SharesCreatureTypeWithSource = Bool(f, "sharesCreatureTypeWithSource"),
            ControlledByDefender = Bool(f, "controlledByDefender"),
            AttackingTriggeredDefender = Bool(f, "attackingTriggeredDefender"),
            NotTriggered = Bool(f, "notTriggered"),
            LesserManaValueThanTriggered = Bool(f, "lesserManaValueThanTriggered"),
            AtMostManaValueOfTriggered = Bool(f, "atMostManaValueOfTriggered"),
            SameManaValueAsTriggered = Bool(f, "sameManaValueAsTriggered"),
            MaxManaValueTriggeredCounters = Bool(f, "maxManaValueTriggeredCounters"),
            NotTriggeredCard = Bool(f, "notTriggeredCard"),
            SingleTargetSpell = Bool(f, "singleTarget"),
            NotPutByThis = Bool(f, "notPutByThis"),
            NotName = f.TryGetProperty("notName", out var nnm) ? nnm.GetString() : null,
            NotInZone = f.TryGetProperty("notZone", out var nfz) ? Enum.Parse<Engine.State.Zone>(nfz.GetString()!, ignoreCase: true) : null,
            MaxManaValueSpentOnSource = Bool(f, "maxManaValueSpent"),
            HasWarp = Bool(f, "hasWarp"),
            HasModular = Bool(f, "hasModular"),
            CastForWarp = Bool(f, "castForWarp"),
            MaxManaValueX = Bool(f, "maxManaValueX"),
            ManaValueLessThanX = Bool(f, "manaValueLessThanX"),
            MaxToughnessX = Bool(f, "maxToughnessX"),
            ChosenCardType = Bool(f, "chosenCardType"),
            SharesNameWithYourGraveyard = Bool(f, "sharesNameWithYourGraveyard"),
            SharesNameWithItsControllersGraveyard = Bool(f, "sharesNameWithItsControllersGraveyard"),
            SameNameAsExiledWithSource = Bool(f, "sameNameAsExiledWithSource"),
            SharesCardTypeWithExiledWithSource = Bool(f, "sharesCardTypeWithExiledWithSource"),
            SharesNameWithAPermanent = Bool(f, "sharesNameWithAPermanent"),
            HasAnyCounters = OptBool("hasAnyCounters"),
            CountersAtLeast = f.TryGetProperty("countersAtLeast", out var cal) ? (ParseCounterKind(cal.GetProperty("kind").GetString()), cal.GetProperty("count").GetInt32()) : null,
            MaxManaValueSourceX = Bool(f, "maxManaValueSourceX"),
            NoAbilities = Bool(f, "noAbilities"),
            EnchantedByYours = Bool(f, "enchantedByYours"),
            AttachedToCreature = Bool(f, "attachedToCreature"),
            HostOfSource = Bool(f, "hostOfSource"),
            AttachedToYourPermanent = Bool(f, "attachedToYours"),
            EnchantedByAnotherAura = Bool(f, "enchantedByAnotherAura"),
            AttachedToSourcesHost = Bool(f, "attachedToSourcesHost"),
            ControlledByEnchantedPlayer = Bool(f, "controlledByEnchantedPlayer"),
            AttachedToEnchantedPlayer = Bool(f, "attachedToEnchantedPlayer"),
            AttachedToYou = Bool(f, "attachedToYou"),
            NotNamedLikeCursesOnEnchantedPlayer = Bool(f, "notNamedLikeCursesOnEnchantedPlayer"),
            SharesCreatureTypeWithHost = Bool(f, "sharesCreatureTypeWithHost"),
            TargetsMatching = f.TryGetProperty("targets", out var ftm) ? ParseFilter(ftm, ControllerFilter.You) : null,
            MaxManaValueLifeLostThisTurn = Bool(f, "maxManaValueLifeLost"),
            MaxManaValueLifeGainedThisTurn = Bool(f, "maxManaValueLifeGained"),
            MaxManaValueColorsSpentOnSource = Bool(f, "maxManaValueColorsSpent"),
            MaxManaValueControllersGraveyard = Bool(f, "maxManaValueControllersGraveyard"),
            Monocolored = Bool(f, "monocolored"),
            Goaded = Bool(f, "goaded"),
            Suspected = f.TryGetProperty("suspected", out var sus) ? sus.GetBoolean() : null,
            TurnedFaceUpThisTurn = Bool(f, "turnedFaceUpThisTurn"),
            YouPutCounterOnThisTurn = Bool(f, "youPutCounterOnThisTurn"),
            YouPutPlusOneCounterOnThisTurn = Bool(f, "youPutPlusOneCounterOnThisTurn"),
            DealtDamageThisTurn = Bool(f, "dealtDamageThisTurn"),
            DealtDamageToYouThisTurn = Bool(f, "dealtDamageToYouThisTurn"),
            ControlledByChosenPlayer = Bool(f, "controlledByChosenPlayer"),
            HasDisguise = Bool(f, "hasDisguise"),
            TargetsYou = Bool(f, "targetsYou"),
            TargetsAPlayer = Bool(f, "targetsAPlayer"),
            OnlyCreatureOfItsController = Bool(f, "onlyCreatureOfItsController"),
            SpellNumberOfTurn = f.TryGetProperty("spellNumberOfTurn", out var snot) ? snot.GetInt32() : null,
            TargetsYouOrYourPermanent = Bool(f, "targetsYouOrYourPermanent"),
            TargetsYourPermanent = Bool(f, "targetsYourPermanent"),
            MaxManaValueCountYouControl = f.TryGetProperty("maxManaValueCount", out var mvcy) ? ParseFilter(mvcy) : null,
            DamagedThisTurnByRemembered = Bool(f, "damagedThisTurnByThat"),
            AllTypes = Types("allTypes"),
            GreatestPowerAmongItsController = Bool(f, "greatestPower"),
            PowerGreaterThanEachOtherCreature = Bool(f, "powerGreaterThanEachOther"),
            ManaValueIsSourcePower = Bool(f, "manaValueIsSourcePower"),
            ManaValueIsSourceCounters = f.TryGetProperty("manaValueIsSourceCounters", out var mvsc) ? ParseCounterKind(mvsc.GetString()) : null,
            GreatestManaValueAmongItsController = Bool(f, "greatestManaValueAmongTheirs"),
            NotSubtypes = f.TryGetProperty("notSubtypes", out var nsts) ? nsts.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            AllSubtypes = f.TryGetProperty("allSubtypes", out var alst) ? alst.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            InZone = f.TryGetProperty("zone", out var fz) ? Enum.Parse<Engine.State.Zone>(fz.GetString()!, ignoreCase: true) : null,
            HasFlashback = Bool(f, "hasFlashback"),
            HasDisturb = Bool(f, "hasDisturb"),
            CastWithDisturb = Bool(f, "castWithDisturb"),
            HasManaAbility = f.TryGetProperty("hasManaAbility", out var hma) ? hma.GetBoolean() : null,
            SharesNoLandTypeWithYours = Bool(f, "sharesNoLandTypeWithYours"),
            HasKicker = Bool(f, "hasKicker"),
            BlockedThisTurn = Bool(f, "blockedThisTurn"),
            ControllerGraveyardAtLeast = f.TryGetProperty("controllerGraveyardAtLeast", out var cgal) ? cgal.GetInt32() : null,
            HasAdventure = Bool(f, "hasAdventure"),
            HasAwaken = Bool(f, "hasAwaken"),
            HasMutate = Bool(f, "hasMutate"),
            EvenManaValue = Bool(f, "evenManaValue"),
            OddManaValue = Bool(f, "oddManaValue"),
            NoXInCost = Bool(f, "noXInCost"),
            BlockingTriggered = Bool(f, "blockingTriggered"),
            GreaterManaValueThanExiled = Bool(f, "greaterManaValueThanExiled"),
            Devoid = Bool(f, "devoid"),
            ChosenColors = Bool(f, "chosenColors"),
            CastFromLibrary = Bool(f, "castFromLibrary"),
            BlockingOrBlockedBySource = Bool(f, "blockingOrBlockedBySource"),
        };
    }

    /// <summary>
    /// "raid", "morbid", "threshold", "ferocious", "kicked", "opponentLostLife", "yourTurn", or { "gainedLife": 1 },
    /// { "graveyard": 7 }, { "control": filter, "count": 2 }, { "life": 10 }, { "counters": 3 }, { "not": condition }.
    /// </summary>
    public static Condition ParseCondition(JsonElement c)
    {
        if (c.ValueKind == JsonValueKind.String)
        {
            return c.GetString() switch
            {
                "raid" => new AttackedThisTurn(),
                "anotherCreatureEnteredLastTurn" => new AnotherCreatureEnteredLastTurn(),
                "morbid" => new CreatureDiedThisTurn(),
                "threshold" => new CardsInGraveyard(7),
                "ferocious" => new YouControl(new ObjectFilter(CardType.Creature, MinPower: 4)),
                "gainedLife" => new GainedLifeThisTurn(),
                "kicked" => new WasKicked(),
                "additionalCostPaid" => new AdditionalCostWasPaid(),
                "alternativeCostPaid" => new AlternativeCostWasPaid(),
                "madnessCostPaid" => new MadnessCostWasPaid(),
                "attachedDealtNoCombatDamageToCreatureThisTurn" => new AttachedDealtNoCombatDamageToCreatureThisTurn(),
                "evoked" => new WasEvoked(),
                "escaped" => new Escaped(),
                "prowled" => new Prowled(),
                "spectaclePaid" => new SpectacleCostWasPaid(),
                "surveilledThisTurn" => new SurveilledThisTurn(),
                "enteredOrCastFromLibrary" => new EnteredOrCastFromLibrary(),
                "foretold" => new WasForetold(),
                "sneaked" => new WasSneaked(),
                "castUsingWebSlinging" => new CastUsingWebSlinging(),
                "mayhemPaid" => new MayhemCostPaid(),
                "sneakedThisTurn" => new WasSneaked(ThisTurn: true),
                "yourMainPhase" => new YourMainPhase(),
                "yourEndStep" => new YourEndStep(),
                "yourUpkeep" => new YourUpkeep(),
                "opponentLostLife" => new OpponentLostLifeThisTurn(),
                "opponentLostLifeLastTurn" => new LostLifeLastTurn(true),
                "youLostLifeLastTurn" => new LostLifeLastTurn(false),
                "controlEachGreatestPower" => new ControlEachGreatestPower(),
                "yourTurn" => new YourTurn(),
                "extraTurn" => new DuringExtraTurn(),
                "sourceInExile" => new SourceInExile(),
                "sourceSuspended" => new SourceSuspended(),
                "opponentsEndStep" => new OpponentsEndStep(),
                "opponentSearchedLibraryThisTurn" => new OpponentSearchedLibraryThisTurn(),
                "opponentGainedLifeThisTurn" => new OpponentGainedLifeThisTurn(),
                "noncreaturePermanentDestroyedByOpponentThisTurn" => new NoncreaturePermanentDestroyedByOpponentThisTurn(),
                "enchantmentPutIntoYourGraveyardFromBattlefieldThisTurn" => new EnchantmentPutIntoYourGraveyardFromBattlefieldThisTurn(),
                "creatureSpellCounteredByOpponentThisTurn" => new CreatureSpellCounteredByOpponentThisTurn(),
                "asCastConditionHeld" => new AsCastConditionHeld(),
                "createdThisWay" => new CreatedThisWay(),
                "untapped" => new SourceUntapped(),
                "saddled" => new SourceSaddled(),
                "noSpellFromHandThisTurn" => new NoSpellFromHandThisTurn(),
                "playedOrCastNotFromHandThisTurn" => new PlayedOrCastNotFromHandThisTurn(),
                "committedCrime" => new CommittedCrimeThisTurn(),
                "attacking" => new SourceAttacking(),
                "creatureAttackingYou" => new CreatureAttackingYou(),
                "triggeredWasAttacking" => new TriggeredWasAttacking(),
                "triggeredExploitedBySource" => new TriggeredExploitedBySource(),
                "youSacrificed" => new YouSacrificedThisWay(),
                "returnedHadNonbasicLandType" => new ReturnedForCostHadNonbasicLandType(),
                "spellCouldTargetAnotherOpponentsPermanent" => new SpellCouldTargetAnotherOpponentsPermanent(),
                "youDiscarded" => new YouDiscardedThisWay(),
                "sourceEnteredThisTurn" => new SourceEnteredThisTurn(),
                "primeLandCount" => new PrimeLandCount(),
                "coven" => new Coven(),
                "pairedWithSoulbond" => new PairedWithKeyword(Engine.Cards.Keyword.Soulbond),
                "milledShareAllTypes" => new MilledShareAllTypes(),
                "sourcePowerEven" => new SourcePowerParity(false),
                "sourcePowerOdd" => new SourcePowerParity(true),
                "always" => new All(Array.Empty<Condition>()), // "you may cast this card from your graveyard" (no condition)
                "faceDownActivityThisTurn" => new FaceDownActivityThisTurn(),
                "faceDownEnteredThisTurn" => new FaceDownEnteredThisTurn(),
                "triggeredPlayerFirstLossOnTheirTurn" => new TriggeredPlayerFirstLossOnTheirTurn(),
                "triggeredPlayerFirstLossThisTurn" => new TriggeredPlayerFirstLossThisTurn(),
                "notTriggeredPlayersTurn" => new NotTriggeredPlayersTurn(),
                "modifiedCreatureDiedThisTurn" => new ModifiedCreatureDiedThisTurn(),
                "castThisWay" => new CastThisWay(),
                "castFromHand" => new WasCastFromHand(),
                "revealedOrControlledAsCast" => new RevealedOrControlledAsCast(),
                "tributeNotPaid" => new TributeNotPaid(),
                "firstSpellOfGame" => new FirstSpellOfGame(),
                "begunExtraTurnThisGame" => new BegunExtraTurnThisGame(),
                "permanentReturnedToYourHandThisTurn" => new PermanentReturnedToYourHandThisTurn(),
                "wasCast" => new WasCast(),
                "enduringStory" => new HasEnduringStory(),
                "castFromGraveyard" => new WasCastFromGraveyard(),
                "castFromExile" => new WasCastFromExile(),
                "triggeredControllerHasMoreLands" => new TriggeredPlayerHasMoreLands(),
                "plusOneCounterPutOnYourPermanentThisTurn" => new TurnHappened(TurnEvent.PlusOneCounterPutOnYourPermanent),
                "youPutCounterOnCreatureThisTurn" => new TurnHappened(TurnEvent.YouPutCounterOnCreature),
                "counterPutOnSelfThisTurn" => new TurnHappened(TurnEvent.CounterPutOnSource),
                "youPutCounterOnSelfThisTurn" => new TurnHappened(TurnEvent.YouPutCounterOnSource),
                "cardLeftYourGraveyardThisTurn" => new TurnHappened(TurnEvent.CardLeftYourGraveyard),
                "descended" => new TurnHappened(TurnEvent.YouDescended),
                "bentAllFour" => new TurnHappened(TurnEvent.YouBentAllFour),
                "youLostLifeThisTurn" => new TurnHappened(TurnEvent.YouLostLife),
                "fullParty" => new FullParty(),
                "attackersMatchChosenNumber" => new AttackersMatchChosenNumber(),
                "attachedToCreature" => new SourceAttachedToCreature(),
                "creatureBlocking" => new CreatureBlocking(),
                "triggeredPlayerIsActive" => new TriggeredPlayerIsActive(),
                "giftPromised" => new GiftPromised(),
                "citysBlessing" => new HasCitysBlessing(),
                "itsNight" => new ItIsNight(),
                "playerDamagedThisWay" => new PlayerDamagedThisWay(),
                "castAnotherSpellThisTurn" => new CastAnotherSpellThisTurn(),
                "completedDungeon" => new CompletedDungeon(null),
                "itsDay" => new ItIsDay(),
                "attachedToAnotherPlayers" => new AttachedToAnotherPlayers(),
                "opponentHasMostLife" => new OpponentHasMostLife(),
                "youHaveMostLife" => new YouHaveMostLife(),
                "moreLifeThanAnOpponent" => new YouHaveMoreLifeThanAnOpponent(),
                "ringBearer" => new IsRingBearer(),
                "hasRingBearer" => new HasRingBearer(),
                "yourPermanentLeft" => new YourPermanentLeftThisTurn(),
                "void" => new VoidThisTurn(),
                "attackedThisTurn" => new SourceAttackedThisTurn(),
                "controlledSinceTurnStart" => new SourceControlledSinceTurnStart(),
                "attackedOrBlockedThisCombat" => new SourceAttackedOrBlockedThisCombat(),
                "castAnotherSpellOfThisNameThisGame" => new CastAnotherSpellOfThisNameThisGame(),
                "attackedOrBlockedThisTurn" => new SourceAttackedOrBlockedThisTurn(),
                "greatestPower" => new YouControlGreatestPower(),
                "greatestToughness" => new YouControlGreatestToughness(),
                "triggeredPlayerAttackedYou" => new TriggeredPlayerAttackedYou(),
                "playerAttackedYouDuringTheirLastTurn" => new PlayerAttackedYouDuringTheirLastTurn(),
                "youAttackedWithCommanderThisTurn" => new YouAttackedWithCommanderThisTurn(),
                "youControlYourCommander" => new YouControlYourCommander(),
                "triggeredPlayerIsYou" => new TriggeredPlayerIsYou(),
                "triggeredPlayerIsChosen" => new TriggeredPlayerIsChosen(),
                "triggeredPlayerIsEnchanted" => new TriggeredPlayerIsEnchanted(),
                "triggeredPlayerIsOpponent" => new TriggeredPlayerIsOpponent(),
                "triggeredNameUnique" => new TriggeredNameUnique(),
                "defenderHasMoreLifeThanAnotherOpponent" => new DefenderHasMoreLifeThanAnotherOpponent(),
                "defenderHasMoreLifeThanYou" => new DefenderHasMoreLifeThanYou(),
                "triggeredAbilityCostHasX" => new TriggeredAbilityCostHasX(),
                "triggeredInGraveyard" => new TriggeredInGraveyard(),
                "triggeredInHand" => new TriggeredInHand(),
                "triggeredInExile" => new TriggeredInExile(),
                "monarch" => new IsMonarch(),
                "maxSpeed" => new HasMaxSpeed(),
                "sourceCountersEven" => new SourceCountersParity(true),
                "sourceCountersOdd" => new SourceCountersParity(false),
                "attachedControllerIsMonarch" => new AttachedControllerIsMonarch(),
                "creatureCardExiledWithThis" => new CreatureCardExiledWithSource(),
                "cardsExiledWithThis" => new CardsExiledWithSource(),
                "cardsExiledWithThisShareType" => new CardsExiledWithSourceShareType(),
                "discardedSharingCardType" => new DiscardedSharingCardType(),
                "noMonarch" => new NoMonarch(),
                "defenderIsOpponentMonarch" => new DefenderIsOpponentMonarch(),
                "defenderIsMonarch" => new DefenderIsMonarch(),
                "defendingPlayerPoisoned" => new DefenderPoisoned(),
                "harnessed" => new SourceHarnessed(),
                "dealtDamageToAnotherCreatureThisTurn" => new SourceDealtDamageToAnotherCreatureThisTurn(),
                "noVotes" => new ReceivedNoVotes(),
                "renowned" => new SourceRenowned(),
                "solved" => new SourceSolved(),
                "prepared" => new SourcePrepared(),
                "transformed" => new SourceTransformed(),
                "frontFaceUp" => new SourceFrontFaceUp(),
                "dealtDamage" => new SourceHasDealtDamage(),
                "dealtCombatDamage" => new SourceHasDealtCombatDamage(),
                "scriedOrSurveilledThisTurn" => new ScriedOrSurveilledThisTurn(),
                "activatedLoyaltyAbilityThisTurn" => new ActivatedLoyaltyAbilityThisTurn(),
                "libraryEmpty" => new LibraryEmpty(),
                "createdTokenThisTurn" => new CreatedTokenThisTurn(),
                "playedLandThisTurn" => new PlayedLandThisTurn(),
                "youControlMostCreatures" => new YouControlMostCreatures(),
                "enchantedPlayersTurn" => new EnchantedPlayersTurn(),
                "triggeredAttacksPlayerAlone" => new TriggeredAttacksPlayerAlone(),
                "triggeredAttacksPlayer" => new TriggeredAttacksPlayer(),
                "opponentDealtNoncombatDamageThisTurn" => new OpponentDealtNoncombatDamage(false),
                "opponentDealtNoncombatDamageLastTurn" => new OpponentDealtNoncombatDamage(true),
                "triggeredHadCounters" => new TriggeredHadCounters(),
                "hasAnyCounters" => new SourceHasAnyCounters(),
                "castDuringMainPhase" => new CastDuringYourMainPhase(),
                "exertedThisTurn" => new ExertedThisTurn(),
                "triggeredPlayerMostLife" => new TriggeredPlayerHasMostLife(),
                "lifeAtMostHalfStarting" => new LifeAtMostHalfStarting(),
                "opponentBelowHalfStartingLife" => new OpponentBelowHalfStartingLife(),
                "opponentDealtCombatDamageByLegendary" => new OpponentDealtCombatDamageByLegendary(),
                "firstCombatPhase" => new FirstCombatPhase(),
                "duringCombat" => new DuringCombat(),
                "yourTurnBeforeAttackers" => new YourTurnBeforeAttackers(),
                "beforeAttackers" => new BeforeAttackers(),
                "beforeBlockers" => new BeforeBlockers(),
                "triggeredPlayerIsGranter" => new TriggeredPlayerIsGranter(),
                "facedDilemmaThisTurn" => new FacedDilemmaThisTurn(),
                "sourceWasNonlandCreature" => new SourceWasNonlandCreature(),
                "firstTappedThisTurn" => new FirstTappedThisTurn(),
                "addedManaWithThisThisTurn" => new AddedManaWithThisThisTurn(),
                "crewedBySource" => new TriggeredCrewedBySource(),
                var unknown => throw new FormatException($"Unknown condition '{unknown}'."),
            };
        }
        // "if at least three mana of the same color was spent to cast it": { "sameColorSpent": 3 }
        if (c.TryGetProperty("sameColorSpent", out var scs)) return new SameColorSpentToCast(scs.GetInt32());
        // "if {W}{W} was spent to cast it": { "spentToCast": "{W}{W}" }
        if (c.TryGetProperty("spentToCast", out var stc) && ManaCost.Parse(stc.GetString()!) is { Pips.Count: > 0 } spent)
            return new ManaSpentToCast(spent.Pips[0], spent.Pips.Count);
        if (c.TryGetProperty("completedDungeon", out var cdn)) return new CompletedDungeon(cdn.GetString());
        if (c.TryGetProperty("ownNamedInEachZone", out var onez)) return new OwnNamedInEachZone(onez.GetString()!);
        if (c.TryGetProperty("castNth", out var castNth)) return new WasNthSpellCast(castNth.GetInt32());
        if (c.TryGetProperty("gainedLife", out var gained)) return new GainedLifeThisTurn(gained.GetInt32());
        if (c.TryGetProperty("cardsInExile", out var cie)) return new CardsInExile(cie.GetInt32());
        if (c.TryGetProperty("playerCombatDamagedBy", out var pcdb)) return new PlayerCombatDamagedBySubtype(pcdb.GetString()!);
        if (c.TryGetProperty("graveyard", out var graveyard))
            return new CardsInGraveyard(graveyard.GetInt32(), c.TryGetProperty("filter", out var gf) ? ParseFilter(gf, ControllerFilter.Any) : null);
        if (c.TryGetProperty("attackers", out var attackers)) return new AttackingCreatures(attackers.GetInt32());
        // Trap conditions: { "opponentHadEnter": ["artifact"], "count": 1 }, { "opponentDrew": 3 }, { "opponentCardsToGraveyard": 3 },
        // { "creaturesDealtDamageToYou": 2 }, { "creaturesAttacking": 4 }.
        if (c.TryGetProperty("opponentHadEnter", out var ohe))
            return new OpponentHadPermanentsEnterThisTurn(ohe.EnumerateArray().Aggregate((CardType)0, (acc, t) => acc | Enum.Parse<CardType>(t.GetString()!, ignoreCase: true)),
                c.TryGetProperty("count", out var ohec) ? ohec.GetInt32() : 1)
                { Filter = c.TryGetProperty("matching", out var ohem) ? ParseFilter(ohem, ControllerFilter.Any) : null };
        if (c.TryGetProperty("opponentDrew", out var odr)) return new OpponentDrewThisTurn(odr.GetInt32());
        if (c.TryGetProperty("opponentCardsToGraveyard", out var octg)) return new OpponentCardsPutIntoGraveyardThisTurn(octg.GetInt32());
        if (c.TryGetProperty("creaturesDealtDamageToYou", out var cdty)) return new CreaturesDealtDamageToYouThisTurn(cdty.GetInt32());
        if (c.TryGetProperty("creaturesAttacking", out var cat)) return new CreaturesAttackingAtLeast(cat.GetInt32());
        if (c.TryGetProperty("control", out var control))
            return new YouControl(ParseFilter(control), c.TryGetProperty("count", out var count) ? count.GetInt32() : 1)
                { ExceptTarget = c.TryGetProperty("exceptTarget", out var yce) && yce.GetBoolean() };
        if (c.TryGetProperty("life", out var life)) return new LifeAtLeast(life.GetInt32());
        if (c.TryGetProperty("counters", out var anyCounters) && c.TryGetProperty("kind", out var anyKind) && anyKind.GetString() == "any")
            return new SourceHasCountersOfAnyKind(anyCounters.GetInt32());
        if (c.TryGetProperty("counters", out var counters))
            return new SourceHasCounters(counters.GetInt32(), c.TryGetProperty("kind", out var ck) ? ParseCounterKind(ck.GetString()) : CounterKind.PlusOnePlusOne)
                { AtMost = c.TryGetProperty("atMost", out var cam) ? cam.GetInt32() : null };
        if (c.TryGetProperty("targetLifeExactly", out var tle)) return new TargetLifeExactly(c.TryGetProperty("target", out var tl) ? ParseSubject(tl.GetString()).Index : 0, tle.GetInt32());
        if (c.TryGetProperty("xAtLeast", out var xal)) return new XAtLeast(xal.GetInt32());
        if (c.TryGetProperty("opponentCastSpellsThisTurn", out var ocst)) return new OpponentCastSpellsThisTurnAtLeast(ocst.GetInt32());
        if (c.TryGetProperty("castXAtLeast", out var cxal)) return new CastXAtLeast(cxal.GetInt32());
        if (c.TryGetProperty("anyPlayerHandAtMost", out var aph)) return new AnyPlayerHandAtMost(aph.GetInt32());
        if (c.TryGetProperty("triggeredPlayerCastSpellThisTurn", out var tpcs)) return new TriggeredPlayerCastSpellThisTurn(ParseFilter(tpcs, ControllerFilter.Any));
        if (c.TryGetProperty("opponentCastSpellThisTurn", out var ocs)) return new OpponentCastSpellThisTurn(ParseFilter(ocs, ControllerFilter.Any));
        if (c.TryGetProperty("createdHas", out var chas)) return new CreatedHas(ParseFilter(chas, ControllerFilter.Any));
        if (c.TryGetProperty("foundHas", out var fhas)) return new FoundHas(ParseFilter(fhas, ControllerFilter.Any));
        if (c.TryGetProperty("cardsExiledThisTurn", out var cet)) return new CardsExiledThisTurn(cet.GetInt32());
        if (c.TryGetProperty("sourceWas", out var swf) && swf.ValueKind == JsonValueKind.Object) return new SourceWasMatching(ParseFilter(swf, ControllerFilter.Any));
        if (c.TryGetProperty("sourceWas", out var sw)) return new SourceWasSubtype(sw.GetString()!);
        if (c.TryGetProperty("sourceHadCounters", out var shc)) return new SourceHadCounters(shc.GetString() == "any" ? null : ParseCounterKind(shc.GetString()));
        if (c.TryGetProperty("differentNames", out var dn)) return new DifferentNames(ParseFilter(dn), c.GetProperty("count").GetInt32());
        if (c.TryGetProperty("activatedThisTurn", out var att)) return new ActivatedThisTurn(att.GetInt32());
        if (c.TryGetProperty("classLevelAtLeast", out var cla)) return new ClassLevelAtLeast(cla.GetInt32());
        if (c.TryGetProperty("resolvedThisTurn", out var rtt)) return new ResolvedThisTurn(rtt.GetInt32(), Bool(c, "exactly"));
        if (c.TryGetProperty("targetControlledByYou", out var tcy)) return new TargetControlledByYou(ParseSubject(tcy.GetString()).Index);
        if (c.TryGetProperty("targetLostLife", out var tll)) return new TargetPlayerLostLife(ParseSubject(tll.GetString()).Index);
        if (c.TryGetProperty("drawn", out var drn)) return new CardsDrawnThisTurn(drn.GetInt32());
        if (c.TryGetProperty("triggered", out var trg)) return new TriggeredMatches(ParseFilter(trg, ControllerFilter.Any));
        if (c.TryGetProperty("triggeredPlayerControls", out var tpcf)) return new TriggeredPlayerControls(ParseFilter(tpcf, ControllerFilter.Any));
        if (c.TryGetProperty("attackersExactly", out var axe)) return new AttackingCreaturesExactly(axe.GetInt32());
        if (c.TryGetProperty("attackedWith", out var awi))
            return new AttackedWithAtLeast(awi.GetInt32()) { Filter = c.TryGetProperty("filter", out var awf) ? ParseFilter(awf, ControllerFilter.Any) : null };
        if (c.TryGetProperty("attackedThisCombatWithOthers", out var atco)) return new SourceAndOthersAttackedThisCombat(atco.GetInt32());
        if (c.TryGetProperty("attackingPower", out var apw)) return new AttackingPowerAtLeast(apw.GetInt32());
        if (c.TryGetProperty("triggeredCounters", out var trc)) return new TriggeredHasCounters(trc.GetInt32());
        if (c.TryGetProperty("targetAttachedTo", out var tat))
            return new TargetAttachedTo(ParseSubject(tat.GetString()).Index, ParseSubject(c.GetProperty("to").GetString()).Index);
        if (c.TryGetProperty("lessThan", out var lsth)) return new QuantityLessThan(ParseQuantity(lsth[0]), ParseQuantity(lsth[1]));
        if (c.TryGetProperty("kickedWith", out var kwi)) return new WasKickedWith(kwi.GetInt32()); // 1: its first kicker, 2: its second
        if (c.TryGetProperty("atLeast", out var al)) return new QuantityAtLeast(ParseQuantity(al), c.GetProperty("value").GetInt32());
        if (c.TryGetProperty("sourceIs", out var sis)) return new SourceIs(ParseFilter(sis, ControllerFilter.Any));
        if (c.TryGetProperty("delvedCreatureWith", out var dcw)) return new DelvedCreatureCardWith(ParseKeyword(dcw.GetString()!));
        if (c.TryGetProperty("attachedIs", out var ais)) return new AttachedIs(ParseFilter(ais, ControllerFilter.Any));
        if (c.TryGetProperty("yourCreaturesDied", out var ycd)) return new YourCreaturesDied(ycd.GetInt32());
        if (c.TryGetProperty("opponentsCreaturesDied", out var ocd)) return new OpponentsCreaturesDied(ocd.GetInt32());
        if (c.TryGetProperty("playerDealtCombatDamage", out var pdcd)) return new PlayerDealtCombatDamage(pdcd.GetInt32());
        if (c.TryGetProperty("yourTurnNumberAtMost", out var ytn)) return new YourTurnNumberAtMost(ytn.GetInt32());
        if (c.TryGetProperty("equippedInCombatWith", out var eicw)) return new EquippedInCombatWith(ParseFilter(eicw, ControllerFilter.Any));
        if (c.TryGetProperty("cardsLeftYourGraveyard", out var clg)) return new TurnHappened(TurnEvent.CardLeftYourGraveyard, clg.GetInt32());
        if (c.TryGetProperty("sacrificedThisTurn", out var stt))
            return new SacrificedThisTurn(ParseFilter(stt, ControllerFilter.Any), c.TryGetProperty("count", out var sttc) ? sttc.GetInt32() : 1);
        if (c.TryGetProperty("chosenIs", out var chi)) return new ChosenMatches(ParseFilter(chi, ControllerFilter.Any));
        if (c.TryGetProperty("controlGreaterManaValueThanTarget", out var cgmv)) return new ControlGreaterManaValueThanTarget(ParseFilter(cgmv, ControllerFilter.You));
        if (c.TryGetProperty("targetGreatestPower", out var tgp)) return new TargetHasGreatestPower(ParseSubject(tgp.GetString()).Index);
        if (c.TryGetProperty("additionalCostOptionPaid", out var acopi)) return new AdditionalCostOptionPaid(acopi.GetInt32());
        if (c.TryGetProperty("sacrificed", out var sacd)) return new SacrificedMatches(ParseFilter(sacd, ControllerFilter.Any));
        if (c.TryGetProperty("not", out var inner)) return new Not(ParseCondition(inner));
        if (c.TryGetProperty("step", out var stp)) return new DuringStep(Enum.Parse<Engine.State.Step>(stp.GetString()!, ignoreCase: true));
        if (c.TryGetProperty("chosenOption", out var cop)) return new ChoseOption(cop.GetString()!);
        if (c.TryGetProperty("opponentsControlTotal", out var oct))
            return new OpponentsControlTotal(ParseFilter(oct, ControllerFilter.Any), c.TryGetProperty("count", out var octc) ? octc.GetInt32() : 1);
        if (c.TryGetProperty("aPlayerControlsNone", out var apcn)) return new APlayerControlsNone(ParseFilter(apcn, ControllerFilter.Any));
        if (c.TryGetProperty("opponentControlsNone", out var ocnf)) return new OpponentControlsNone(ParseFilter(ocnf, ControllerFilter.Any));
        if (c.TryGetProperty("opponentControls", out var ocf)) return new OpponentControls(ParseFilter(ocf, ControllerFilter.Any), c.TryGetProperty("count", out var occ) ? occ.GetInt32() : 1);
        if (c.TryGetProperty("youDealtDamage", out var ydd)) return new YouDealtDamageThisTurn(ydd.GetInt32());
        if (c.TryGetProperty("opponentDealtDamage", out var odd)) return new OpponentDealtDamageThisTurn(odd.GetInt32());
        if (c.TryGetProperty("greatestManaValue", out var gmv)) return new YouControlGreatestManaValue(ParseFilter(gmv));
        if (c.TryGetProperty("batchHas", out var bhf)) return new BatchHas(ParseFilter(bhf, ControllerFilter.Any));
        if (c.TryGetProperty("sameName", out var snm)) return new YouControlSameName(ParseFilter(snm), c.GetProperty("count").GetInt32());
        if (c.TryGetProperty("topOfLibrary", out var tol)) return new TopOfLibrary(ParseFilter(tol, ControllerFilter.Any));
        if (c.TryGetProperty("aPlayerHandAtMost", out var aphm)) return new APlayerHandAtMost(aphm.GetInt32());
        if (c.TryGetProperty("aLibraryAtMost", out var alam)) return new ALibraryAtMost(alam.GetInt32());
        if (c.TryGetProperty("triggeredControllerHadAnotherEnter", out var tcae)) return new TriggeredControllerHadAnotherEnter(ParseFilter(tcae, ControllerFilter.Any));
        if (c.TryGetProperty("enteredThisWay", out var etw)) return new EnteredThisWayMatches(ParseFilter(etw, ControllerFilter.Any));
        if (c.TryGetProperty("target", out var ti)) return new TargetMatches(ParseSubject(ti.GetString()).Index, ParseFilter(c.GetProperty("is"), ControllerFilter.Any));
        if (c.TryGetProperty("lifeAboveStarting", out var las)) return new LifeAboveStarting(las.GetInt32());
        if (c.TryGetProperty("all", out var all)) return new All(all.EnumerateArray().Select(ParseCondition).ToList());
        if (c.TryGetProperty("anyOf", out var anyCondition)) return new AnyOf(anyCondition.EnumerateArray().Select(ParseCondition).ToList());
        if (c.TryGetProperty("totalPower", out var tp)) return new TotalPowerAtLeast(tp.GetInt32());
        if (c.TryGetProperty("cardTypesInGraveyard", out var ctg)) return new CardTypesInGraveyard(ctg.GetInt32());
        if (c.TryGetProperty("opponentHasMore", out var ohm)) return new OpponentHasMore(ohm.GetString()!);
        if (c.TryGetProperty("playersLostAtLeast", out var pla)) return new PlayersLostAtLeast(pla.GetInt32());
        if (c.TryGetProperty("sameNameAtLeast", out var sna)) return new SameNameAtLeast(c.TryGetProperty("filter", out var snf) ? ParseFilter(snf, ControllerFilter.Any) : ObjectFilter.Anything, sna.GetInt32());
        if (c.TryGetProperty("triggeredPlayerHasMore", out var thm)) return new TriggeredPlayerHasMore(thm.GetString()!);
        if (c.TryGetProperty("enteredThisTurn", out var ett)) return new EnteredThisTurn(ParseFilter(ett, ControllerFilter.Any), c.TryGetProperty("count", out var etc2) ? etc2.GetInt32() : 1);
        if (c.TryGetProperty("moreVotes", out var mvo)) return new MoreVotes(mvo.GetInt32());
        if (c.TryGetProperty("allChose", out var acho)) return new AllChose(acho.GetInt32());
        if (c.TryGetProperty("playerChose", out var pcho)) return new PlayerChose(pcho.GetInt32());
        if (c.TryGetProperty("opponents", out var opc)) return new OpponentsAtLeast(opc.GetInt32());
        if (c.TryGetProperty("eachPlayerLifeAtMost", out var eplam)) return new EachPlayerLifeAtMost(eplam.GetInt32());
        if (c.TryGetProperty("opponentLifeAtMost", out var olam)) return new OpponentLifeAtMost(olam.GetInt32());
        if (c.TryGetProperty("aPlayerLifeAtMost", out var palm))
            return palm.ValueKind == JsonValueKind.String && palm.GetString() == "halfStarting" ? new APlayerLifeAtMostHalfStarting() : new APlayerLifeAtMost(palm.GetInt32());
        if (c.TryGetProperty("creatureDied", out var cdt)) return new CreatureDiedThisTurn { Filter = ParseFilter(cdt, ControllerFilter.Any) };
        if (c.TryGetProperty("defendingPlayerControls", out var dpc)) return new DefendingPlayerControls(ParseFilter(dpc, ControllerFilter.Any));
        if (c.TryGetProperty("spellsCastLastTurn", out var sclt)) return new SpellsCastLastTurn(sclt.GetInt32());
        if (c.TryGetProperty("playerLostLife", out var pll)) return new TurnHappened(TurnEvent.PlayerLostLife, pll.GetInt32());
        if (c.TryGetProperty("opponentGraveyard", out var ogy)) return new OpponentGraveyardAtLeast(ogy.GetInt32());
        if (c.TryGetProperty("blockedAttackingYourOpponent", out var bay)) return new TriggeredBlockedAttackingYourOpponent(bay.GetInt32());
        if (c.TryGetProperty("dealtDamageThisTurn", out var ddtt)) return new SourceDealtDamageThisTurn(ddtt.GetInt32());
        throw new FormatException($"Unknown condition {c.GetRawText()}.");
    }

    /// <summary>
    /// A number: 3, "X", "-X", "lifeGained", "life", "handSize", or { "count": filter, "times": 2 },
    /// { "graveyard": filter }, { "power": "self" | "target" | "target2" }, { "toughness": "target" }, { "manaValue": "target" }.
    /// </summary>
    public static Quantity ParseQuantity(JsonElement e)
    {
        var quantity = ParseBareQuantity(e);
        // { …, "offset": 3 }: "3 plus the number of …", whatever is counted.
        return quantity.Offset == 0 && e.ValueKind == JsonValueKind.Object && e.TryGetProperty("offset", out var plus) ? quantity with { Offset = plus.GetInt32() } : quantity;
    }

    private static Quantity ParseBareQuantity(JsonElement e)
    {
        if (ParseFractureQuantity(e) is { } fracture) return fracture;
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("colorsAmong", out var amongQuantity)) return new Quantity(0, QuantityKind.ColorsAmongYourPermanents, ParseFilter(amongQuantity, ControllerFilter.You));
        if (e.ValueKind == JsonValueKind.String)
            switch (e.GetString())
            {
                case "triggeredChosenColors": return new Quantity(0, QuantityKind.TriggeredChosenColors);
                case "creaturesBlockedBySource": return new Quantity(0, QuantityKind.CreaturesBlockedBySource);
            }
        if (ParseAcademyQuantity(e) is { } academy) return academy;
        if (ParseHeroesCommanderQuantity(e) is { } heroesCommander) return heroesCommander;
        if (ParseHeroesQuantity(e) is { } heroes) return heroes;
        switch (e.ValueKind)
        {
            case JsonValueKind.Number:
                return e.GetInt32();
            case JsonValueKind.String:
                return e.GetString() switch
                {
                    "X" => Quantity.X,
                    "-X" => Quantity.X with { Multiplier = -1 },
                    "lifeGained" => new Quantity(0, QuantityKind.LifeGainedThisTurn),
                    "totalToughness" => new Quantity(0, QuantityKind.TotalToughness),
                    "lifeLost" => new Quantity(0, QuantityKind.LifeLostThisTurn),
                    "countersOnSelf" => new Quantity(0, QuantityKind.CountersOnSource),
                    "tokensCreatedThisTurn" => new Quantity(0, QuantityKind.TokensCreatedThisTurn),
                    "nontokenCreaturesDiedThisTurn" => new Quantity(0, QuantityKind.NontokenCreaturesDiedThisTurn),
                    "commanderCasts" => new Quantity(0, QuantityKind.CommanderCasts),
                    "colorsAmongYourPermanentsAndSpellsThisTurn" => new Quantity(0, QuantityKind.ColorsAmongYourPermanentsAndSpellsThisTurn),
                    "blockersOfTriggered" => new Quantity(0, QuantityKind.BlockersOfTriggered),
                    "unattachedManaValue" => new Quantity(0, QuantityKind.UnattachedForCostManaValue),
                    "targetCommanderCasts" => new Quantity(0, QuantityKind.TargetCommanderCasts),
                    "triggeredPlayerAttackersAtYou" => new Quantity(0, QuantityKind.TriggeredPlayerAttackersAtYou),
                    "yourAurasOnTriggeredAtDeath" => new Quantity(0, QuantityKind.YourAurasOnTriggeredAtDeath),
                    "counterKindsAmongYourCreatures" => new Quantity(0, QuantityKind.CounterKindsAmongYourCreatures),
                    "cardsToGraveyardFromHandOrLibraryThisTurn" => new Quantity(0, QuantityKind.CardsToGraveyardFromHandOrLibraryThisTurn),
                    "cardsPutIntoGraveyardThisTurn" => new Quantity(0, QuantityKind.CardsPutIntoGraveyardThisTurn),
                    "creatureCardsPutIntoGraveyardThisTurn" => new Quantity(0, QuantityKind.CreatureCardsPutIntoGraveyardThisTurn),
                    "artifactsPutIntoGraveyardThisTurn" => new Quantity(0, QuantityKind.ArtifactsPutIntoGraveyardThisTurn),
                    "affectedHalfLife" => new Quantity(0, QuantityKind.AffectedHalfLifeRoundedUp),
                    "cardsInAllGraveyards" => new Quantity(0, QuantityKind.CardsInAllGraveyards),
                    "allSpellsCastThisTurn" => new Quantity(0, QuantityKind.AllSpellsCastThisTurn),
                    "otherSpellsCastThisTurn" => new Quantity(0, QuantityKind.OtherSpellsCastThisTurn),
                    "librarySize" => new Quantity(0, QuantityKind.LibrarySize),
                    "experience" => new Quantity(0, QuantityKind.ExperienceCounters),
                    "energy" => new Quantity(0, QuantityKind.EnergyCounters),
                    "speed" => new Quantity(0, QuantityKind.Speed),
                    "triggeredPlusOneCounters" => new Quantity(0, QuantityKind.TriggeredPlusOneCounters),
                    "attackersOfAffectedPlayer" => new Quantity(0, QuantityKind.AttackersOfAffectedPlayer),
                    "destroyedToughness" => new Quantity(0, QuantityKind.DestroyedToughness),
                    "triggeredSpellTargets" => new Quantity(0, QuantityKind.TriggeredSpellTargets),
                    "greatestOtherToughness" => new Quantity(0, QuantityKind.GreatestOtherToughness),
                    "triggeredSpellPermanentOrPlayerTargets" => new Quantity(0, QuantityKind.TriggeredSpellPermanentOrPlayerTargets),
                    "foundThisWay" => new Quantity(0, QuantityKind.FoundThisWay),
                    "damagedThisWay" => new Quantity(0, QuantityKind.DamagedThisWay),
                    "-lifeGained" => new Quantity(0, QuantityKind.LifeGainedThisTurn, Multiplier: -1),
                    "life" => new Quantity(0, QuantityKind.YourLife),
                    "handSize" => new Quantity(0, QuantityKind.HandSize),
                    "-handSize" => new Quantity(0, QuantityKind.HandSize, Multiplier: -1),
                    "defendingPlayerHandSize" => new Quantity(0, QuantityKind.DefendingPlayerHandSize),
                    "opponentCount" => new Quantity(0, QuantityKind.OpponentCount),
                    "opponentsAttackedThisTurn" => new Quantity(0, QuantityKind.OpponentsAttackedThisTurn),
                    "exiledForCostPower" => new Quantity(0, QuantityKind.ExiledForCostPower),
                    "exiledForCostManaValue" => new Quantity(0, QuantityKind.ExiledForCostManaValue),
                    "revealedForCostManaValue" => new Quantity(0, QuantityKind.RevealedForCostManaValue),
                    "otherRolled" => new Quantity(0, QuantityKind.OtherRolled),
                    "dungeonsCompleted" => new Quantity(0, QuantityKind.DungeonsCompleted),
                    "revealedForCostPower" => new Quantity(0, QuantityKind.RevealedForCostPower),
                    "lowestLifeTotal" => new Quantity(0, QuantityKind.LowestLifeTotal),
                    "cardsInAllHands" => new Quantity(0, QuantityKind.CardsInAllHands),
                    "timesMutated" => new Quantity(0, QuantityKind.TimesMutated),
                    "greatestCommanderManaValue" => new Quantity(0, QuantityKind.GreatestCommanderManaValue),
                    "putIntoLibraryThisWay" => new Quantity(0, QuantityKind.PutIntoLibraryThisWay),
                    "countersPutThisWay" => new Quantity(0, QuantityKind.CountersPutThisWay),
                    "greatestCommanderManaValueYouControl" => new Quantity(0, QuantityKind.GreatestCommanderManaValueYouControl),
                    "greatestCommanderManaValueAnywhere" => new Quantity(0, QuantityKind.GreatestCommanderManaValueAnywhere),
                    "otherAttackersSharingType" => new Quantity(0, QuantityKind.OtherAttackersSharingTypeWithTriggered),
                    "timesKicked" => new Quantity(0, QuantityKind.TimesKicked),
                    "triggeredTimesKicked" => new Quantity(0, QuantityKind.TriggeredTimesKicked),
                    "unspentGreenMana" => new Quantity(0, QuantityKind.UnspentGreenMana),
                    "squadPaid" => new Quantity(0, QuantityKind.SquadPaid),
                    "offspringPaid" => new Quantity(0, QuantityKind.OffspringPaid),
                    "votesReceived" => new Quantity(0, QuantityKind.VotesReceived),
                    "opponentsVotedOtherwise" => new Quantity(0, QuantityKind.OpponentsVotedOtherwise),
                    "affectedHandSize" => new Quantity(0, QuantityKind.AffectedHandSize),
                    "affectedCardsDrawnThisTurn" => new Quantity(0, QuantityKind.AffectedCardsDrawnThisTurn),
                    "affectedAttacksThisTurn" => new Quantity(0, QuantityKind.AffectedAttacksThisTurn),
                    "triggeredPlayerHandSize" => new Quantity(0, QuantityKind.TriggeredPlayerHandSize),
                    "cardTypesExiledWithSource" => new Quantity(0, QuantityKind.CardTypesExiledWithSource),
                    "cardsExiledWithSource" => new Quantity(0, QuantityKind.CardsExiledWithSource),
                    "toughnessExiledWithSource" => new Quantity(0, QuantityKind.ToughnessExiledWithSource),
                    "powerExiledWithSource" => new Quantity(0, QuantityKind.PowerExiledWithSource),
                    "manaValueExiledWithSource" => new Quantity(0, QuantityKind.ManaValueExiledWithSource),
                    "colorsExiledWithSource" => new Quantity(0, QuantityKind.ColorsExiledWithSource),
                    "differentlyNamedTokens" => new Quantity(0, QuantityKind.DifferentlyNamedTokens),
                    "opponentsCreaturesExiledThisTurn" => new Quantity(0, QuantityKind.OpponentsCreaturesExiledThisTurn),
                    "yourCreaturesDiedThisTurn" => new Quantity(0, QuantityKind.YourCreaturesDiedThisTurn),
                    "damageDealtToSelfThisTurn" => new Quantity(0, QuantityKind.DamageDealtToSelfThisTurn),
                    "creaturesAttackedThisTurn" => new Quantity(0, QuantityKind.CreaturesAttackedThisTurn),
                    "greatestOpponentPoison" => new Quantity(0, QuantityKind.GreatestOpponentPoison),
                    "creaturesPutIntoYourGraveyardFromBattlefieldThisTurn" => new Quantity(0, QuantityKind.CreaturesPutIntoYourGraveyardFromBattlefieldThisTurn),
                    "affectedLifeLostThisTurn" => new Quantity(0, QuantityKind.AffectedLifeLostThisTurn),
                    "triggerAmount" => new Quantity(0, QuantityKind.TriggerAmount),
                    "triggeredPlayers" => new Quantity(0, QuantityKind.TriggeredPlayers),
                    "-triggerAmount" => new Quantity(0, QuantityKind.TriggerAmount, Multiplier: -1),
                    "triggeredPower" => new Quantity(0, QuantityKind.TriggeredPower),
                    "triggeredToughness" => new Quantity(0, QuantityKind.TriggeredToughness),
                    "playersWhoDrewThisWay" => new Quantity(0, QuantityKind.PlayersWhoDrewThisWay),
                    "triggeredPlayerAttackers" => new Quantity(0, QuantityKind.TriggeredPlayerAttackers),
                    "discoverShortfall" => new Quantity(0, QuantityKind.DiscoverShortfall),
                    "lastExiledCreaturePower" => new Quantity(0, QuantityKind.LastExiledCreaturePower),
                    "lastExiledCreatureToughness" => new Quantity(0, QuantityKind.LastExiledCreatureToughness),
                    "opponentsGraveyards" => new Quantity(0, QuantityKind.OpponentsGraveyardCount),
                    "greatestOtherPower" => new Quantity(0, QuantityKind.GreatestOtherPower),
                    "sacrificedToughness" => new Quantity(0, QuantityKind.SacrificedToughness),
                    "notedLifeTotal" => new Quantity(0, QuantityKind.NotedLifeTotal),
                    "greatestSacrificedPower" => new Quantity(0, QuantityKind.GreatestSacrificedPower),
                    "yourNontokenPermanentsReturned" => new Quantity(0, QuantityKind.YourNontokenPermanentsReturned),
                    "opponentsControllingEntered" => new Quantity(0, QuantityKind.OpponentsControllingEntered),
                    "sacrificedPower" => new Quantity(0, QuantityKind.SacrificedPower),
                    "timesDescendedThisTurn" => new Quantity(0, QuantityKind.TimesDescendedThisTurn),
                    "surveilKeptOnTop" => new Quantity(0, QuantityKind.SurveilKeptOnTop),
                    "tappedPower" => new Quantity(0, QuantityKind.TappedForCostPower),
                    "tappedForCost" => new Quantity(0, QuantityKind.TappedForCostCount),
                    "lifeLostThisWay" => new Quantity(0, QuantityKind.LifeLostThisWay),
                    "destroyedThisWay" => new Quantity(0, QuantityKind.DestroyedThisWay),
                    "destroyedThisWayTheirs" => new Quantity(0, QuantityKind.AffectedDestroyedThisWay),
                    "cycledThisTurn" => new Quantity(0, QuantityKind.CardsCycledThisTurn),
                    "nonartifactCreaturesDestroyedThisWay" => new Quantity(0, QuantityKind.NonartifactCreaturesDestroyedThisWay),
                    "putIntoGraveyardThisWay" => new Quantity(0, QuantityKind.PutIntoGraveyardThisWay),
                    "startingLife" => new Quantity(0, QuantityKind.StartingLife),
                    "opponentsOwnedInExile" => new Quantity(0, QuantityKind.OpponentsOwnedInExile),
                    "halfStartingLife" => new Quantity(0, QuantityKind.HalfStartingLifeRoundedUp),
                    "excessDamage" => new Quantity(0, QuantityKind.ExcessDamage),
                    "damageDealtThisWay" => new Quantity(0, QuantityKind.DamageDealtThisWay),
                    "triggeredColors" => new Quantity(0, QuantityKind.TriggeredColors),
                    "manaSpent" => new Quantity(0, QuantityKind.ManaSpent),
                    "returned" => new Quantity(0, QuantityKind.ReturnedThisWay),
                    "enteredThisWay" => new Quantity(0, QuantityKind.EnteredThisWay),
                    "treasureManaSpent" => new Quantity(0, QuantityKind.TreasureManaSpentOnSource),
                    "desertManaSpent" => new Quantity(0, QuantityKind.DesertManaSpentOnSource),
                    "caveManaSpent" => new Quantity(0, QuantityKind.CaveManaSpentOnSource),
                    "batchTotalPower" => new Quantity(0, QuantityKind.BatchTotalPower),
                    "batchCount" => new Quantity(0, QuantityKind.BatchCount),
                    "redNoncombatDamageThisTurn" => new Quantity(0, QuantityKind.RedNoncombatDamageThisTurn),
                    "creaturesLeftYourControlThisTurn" => new Quantity(0, QuantityKind.CreaturesLeftYourControlThisTurn),
                    "greatestDiscardedByAPlayer" => new Quantity(0, QuantityKind.GreatestDiscardedByAPlayerThisWay),
                    "greatestManaValueDiscarded" => new Quantity(0, QuantityKind.GreatestManaValueDiscardedThisWay),
                    "evidenceX" => new Quantity(0, QuantityKind.EvidenceX),
                    "creatureCardsPutIntoGraveyardsThisTurn" => new Quantity(0, QuantityKind.CreatureCardsPutIntoGraveyardsThisTurn),
                    "yourSourcesThatDealtDamageThisTurn" => new Quantity(0, QuantityKind.YourSourcesThatDealtDamageThisTurn),
                    "targetsTotalPower" => new Quantity(0, QuantityKind.TargetsTotalPower),
                    "targetsTotalManaValue" => new Quantity(0, QuantityKind.TargetsTotalManaValue),
                    "tappedThisWayPower" => new Quantity(0, QuantityKind.TappedPower),
                    "yourSacrificedToughness" => new Quantity(0, QuantityKind.YourSacrificedToughness),
                    "opponentsBelowHalfStartingLife" => new Quantity(0, QuantityKind.OpponentsBelowHalfStartingLife),
                    "opponentsWhoDrewTwoThisTurn" => new Quantity(0, QuantityKind.OpponentsWhoDrewTwoThisTurn),
                    "opponentsWithTwoLandsEnteredThisTurn" => new Quantity(0, QuantityKind.OpponentsWithTwoLandsEnteredThisTurn),
                    "colorPairsAmongYourPermanents" => new Quantity(0, QuantityKind.ColorPairsAmongYourPermanents),
                    "colorsSpentToCast" => new Quantity(0, QuantityKind.ColorsSpentToCast),
                    "snowManaSpent" => new Quantity(0, QuantityKind.SnowManaSpent),
                    "foretoldInExile" => new Quantity(0, QuantityKind.ForetoldInExile),
                    "coinFlipsWon" => new Quantity(0, QuantityKind.CoinFlipsWon),
                    "coinFlipsLost" => new Quantity(0, QuantityKind.CoinFlipsLost),
                    "chosenNumber" => new Quantity(0, QuantityKind.ChosenNumber),
                    "phasedOutThisWay" => new Quantity(0, QuantityKind.PhasedOutThisWay),
                    "yourUnlockedDoors" => new Quantity(0, QuantityKind.YourUnlockedDoors),
                    "beheldPower" => new Quantity(0, QuantityKind.BeheldPower),
                    "spellX" => new Quantity(0, QuantityKind.SourceSpellX),
                    "opponentsLifeLostThisTurn" => new Quantity(0, QuantityKind.OpponentsLifeLostThisTurn),
                    "energyPaidOrLostThisTurn" => new Quantity(0, QuantityKind.EnergyPaidOrLostThisTurn),
                    "createdThisWay" => new Quantity(0, QuantityKind.CreatedThisWay),
                    "playersWhoLostTheGame" => new Quantity(0, QuantityKind.PlayersWhoLostTheGame),
                    "greatestManaValueMilled" => new Quantity(0, QuantityKind.GreatestManaValueMilledThisWay),
                    "revealedUntilThisWay" => new Quantity(0, QuantityKind.RevealedUntilThisWay),
                    "chosenTotalPower" => new Quantity(0, QuantityKind.ChosenTotalPower),
                    "notedAmount" => new Quantity(0, QuantityKind.NotedAmount),
                    "chosenTotalToughness" => new Quantity(0, QuantityKind.ChosenTotalToughness),
                    "yourNontokenCreaturesDiedThisTurn" => new Quantity(0, QuantityKind.YourNontokenCreaturesDiedThisTurn),
                    "triggeredExcessDamageThisTurn" => new Quantity(0, QuantityKind.TriggeredExcessDamageThisTurn),
                    "greatestManaValueInExile" => new Quantity(0, QuantityKind.GreatestManaValueInExile),
                    "timesThisResolvedThisTurn" => new Quantity(0, QuantityKind.TimesThisResolvedThisTurn),
                    "greatestOpponentLifeLostThisTurn" => new Quantity(0, QuantityKind.GreatestOpponentLifeLostThisTurn),
                    "destroyedManaValue" => new Quantity(0, QuantityKind.DestroyedManaValue),
                    "targetsOnBattlefield" => new Quantity(0, QuantityKind.TargetsOnBattlefield),
                    "cardTypesAmongBatch" => new Quantity(0, QuantityKind.CardTypesAmongBatch),
                    "yourUnlockedDoorNames" => new Quantity(0, QuantityKind.YourUnlockedDoorNames),
                    "triggeredPowerToughnessDifference" => new Quantity(0, QuantityKind.TriggeredPowerToughnessDifference),
                    "chosenPowerDifference" => new Quantity(0, QuantityKind.ChosenPowerDifference),
                    "chosenPlayerHandSize" => new Quantity(0, QuantityKind.ChosenPlayerHandSize),
                    "chosenPlayerExtraCardsInHand" => new Quantity(0, QuantityKind.ChosenPlayerExtraCardsInHand),
                    "greatestPower" => new Quantity(0, QuantityKind.GreatestPower),
                    "manaSpentToCast" => new Quantity(0, QuantityKind.ManaSpentToCastSource),
                    "allHandSizes" => new Quantity(0, QuantityKind.AllHandSizes),
                    "convokedCount" => new Quantity(0, QuantityKind.ConvokedCount),
                    "partySize" => new Quantity(0, QuantityKind.PartySize),
                    "highestLifeTotal" => new Quantity(0, QuantityKind.HighestLifeTotal),
                    "highestOpponentLifeTotal" => new Quantity(0, QuantityKind.HighestOpponentLifeTotal),
                    "plusOneCountersPutOnYourCreaturesThisTurn" => new Quantity(0, QuantityKind.PlusOneCountersPutOnYourCreaturesThisTurn),
                    "greatestToughness" => new Quantity(0, QuantityKind.GreatestToughness),
                    "otherSpellsManaValue" => new Quantity(0, QuantityKind.ManaValueOfOtherSpellsThisTurn),
                    "milledManaValue" => new Quantity(0, QuantityKind.MilledManaValue),
                    "tapped" => new Quantity(0, QuantityKind.TappedThisWay),
                    "nonlandRevealed" => new Quantity(0, QuantityKind.NonlandRevealedThisWay),
                    "greatestManaValueRevealed" => new Quantity(0, QuantityKind.GreatestManaValueRevealedThisWay),
                    "ringLevel" => new Quantity(0, QuantityKind.RingLevel),
                    "attached" => new Quantity(0, QuantityKind.AttachedThisWay),
                    "ringBearerPower" => new Quantity(0, QuantityKind.RingBearerPower),
                    "permanentsSacrificedThisTurn" => new Quantity(0, QuantityKind.PermanentsSacrificedThisTurn),
                    "youSacrificedThisTurn" => new Quantity(0, QuantityKind.YouSacrificedThisTurn),
                    "sacrificedThisWay" => new Quantity(0, QuantityKind.SacrificedThisWay),
                    "amassedPower" => new Quantity(0, QuantityKind.AmassedPower),
                    "halfLibrary" => new Quantity(0, QuantityKind.HalfLibrary),
                    "halfLibraryUp" => new Quantity(0, QuantityKind.HalfLibraryUp),
                    "otherCreaturesSharingType" => new Quantity(0, QuantityKind.OtherCreaturesSharingTypeWithAffected),
                    "asCastQuantity" => new Quantity(0, QuantityKind.AsCastQuantity),
                    "otherCreaturesYouControlNamedLikeAffected" => new Quantity(0, QuantityKind.OtherCreaturesYouControlNamedLikeAffected),
                    "equipmentAttachedToAffected" => new Quantity(0, QuantityKind.EquipmentAttachedToAffected),
                    "yourCreaturesSharingACreatureType" => new Quantity(0, QuantityKind.YourCreaturesSharingACreatureType),
                    var unknown => throw new FormatException($"Unknown quantity '{unknown}'."),
                };
        }
        if (e.TryGetProperty("attackingPower", out var apq)) return new Quantity(0, QuantityKind.AttackingPower, ParseFilter(apq));
        if (e.TryGetProperty("damageTakenThisTurn", out var dtt)) return new Quantity(0, QuantityKind.DamageTakenThisTurn, Index: ParseSubject(dtt.GetString()).Index);
        if (e.TryGetProperty("cardsExiledWithSource", out var cews)) return new Quantity(0, QuantityKind.CardsExiledWithSource, ParseFilter(cews, ControllerFilter.Any));
        if (e.TryGetProperty("greatestPowerAmong", out var gpa)) return new Quantity(0, QuantityKind.GreatestPowerAmong, ParseFilter(gpa));
        if (e.TryGetProperty("greatestPowerOf", out var gpo)) return new Quantity(0, QuantityKind.TargetPlayersGreatestPower, Index: ParseSubject(gpo.GetString()).Index);
        if (e.TryGetProperty("votes", out var votesFor)) return new Quantity(votesFor.GetInt32(), QuantityKind.VotesFor);
        if (e.TryGetProperty("sum", out var sum)) return new Quantity(0, QuantityKind.Sum) { Parts = sum.EnumerateArray().Select(ParseQuantity).ToList() };
        if (e.TryGetProperty("either", out var either)) return new Quantity(0, QuantityKind.Either) { Parts = either.EnumerateArray().Select(ParseQuantity).ToList(), When = ParseCondition(e.GetProperty("if")) };
        if (e.TryGetProperty("maxOf", out var maxOf)) return new Quantity(0, QuantityKind.MaxOf) { Parts = maxOf.EnumerateArray().Select(ParseQuantity).ToList() };
        if (e.TryGetProperty("halfUp", out var halfUp)) return new Quantity(0, QuantityKind.HalfRoundedUp) { Parts = new[] { ParseQuantity(halfUp) } };
        if (e.TryGetProperty("opponentsWithHandAtLeast", out var owhal)) return new Quantity(0, QuantityKind.OpponentsWithHandAtLeast, Index: owhal.GetInt32());
        if (e.TryGetProperty("opponentsWithFewer", out var owf)) return new Quantity(0, QuantityKind.OpponentsWithFewer) { Measure = owf.GetString() };
        if (e.TryGetProperty("opponentsWithMore", out var owm)) return new Quantity(0, QuantityKind.OpponentsWithMore) { Measure = owm.GetString() };
        if (e.TryGetProperty("halfDown", out var halfDown)) return new Quantity(0, QuantityKind.HalfRoundedDown) { Parts = new[] { ParseQuantity(halfDown) } };
        if (e.TryGetProperty("dividedDown", out var dividedDown))
            return new Quantity(0, QuantityKind.DividedRoundedDown, Index: e.GetProperty("by").GetInt32()) { Parts = new[] { ParseQuantity(dividedDown) } };
        if (e.TryGetProperty("devotion", out var devotion))
            return new Quantity(0, QuantityKind.Devotion, new ObjectFilter(Colors: devotion.ValueKind == JsonValueKind.Array
                ? devotion.EnumerateArray().Select(c => c.GetString()!).ToList() : new[] { devotion.GetString()! }));
        int times = e.TryGetProperty("times", out var t) ? t.GetInt32() : 1;
        int offset = e.TryGetProperty("offset", out var off) ? off.GetInt32() : 0;
        // { "quantity": "cardTypesInGraveyard", "times": -1 }: any quantity, multiplied ("-X/-X, where X is …").
        // { "quantity": "sacrificedManaValue", "offset": 1 }: "1 plus the sacrificed artifact's mana value".
        if (e.TryGetProperty("quantity", out var inner))
        {
            var innerQuantity = ParseQuantity(inner);
            return innerQuantity with { Multiplier = times, Offset = innerQuantity.Offset + offset };
        }
        if (e.TryGetProperty("greatestPowerInAllGraveyards", out var gpag)) return new Quantity(0, QuantityKind.GreatestPowerInAllGraveyards, ParseFilter(gpag, ControllerFilter.Any), times);
        if (e.TryGetProperty("greatestPowerInGraveyard", out var gpg)) return new Quantity(0, QuantityKind.GreatestPowerInYourGraveyard, ParseFilter(gpg, ControllerFilter.Any), times);
        if (e.TryGetProperty("milled", out var mil)) return new Quantity(0, QuantityKind.MilledThisWay, ParseFilter(mil, ControllerFilter.Any), times, Offset: offset);
        if (e.TryGetProperty("targetPlayersNotDiscarding", out var tpnd)) return new Quantity(0, QuantityKind.TargetPlayersNotDiscarding, ParseFilter(tpnd, ControllerFilter.Any));
        if (e.TryGetProperty("youSacrificedThisTurn", out var yst) && yst.ValueKind == JsonValueKind.Object) return new Quantity(0, QuantityKind.YouSacrificedThisTurn, ParseFilter(yst, ControllerFilter.Any), times, Offset: offset);
        if (e.TryGetProperty("discarded", out var dsc)) return new Quantity(0, QuantityKind.DiscardedThisWay, ParseFilter(dsc, ControllerFilter.Any), times, Offset: offset) { OfPlayers = e.TryGetProperty("by", out var dscb) ? ParseSubject(dscb) : null };
        if (e.TryGetProperty("greatestAmongOpponents", out var gao)) return new Quantity(0, QuantityKind.GreatestAmongOpponents, ParseFilter(gao, ControllerFilter.Any), times, Offset: offset);
        if (e.TryGetProperty("ownedInExile", out var oie)) return new Quantity(0, QuantityKind.OwnedInExile, ParseFilter(oie, ControllerFilter.Any), times, Offset: offset) { OfPlayers = e.TryGetProperty("by", out var oieb) ? ParseSubject(oieb) : null };
        if (e.TryGetProperty("opponentsWithHandAtMost", out var owh)) return new Quantity(owh.GetInt32(), QuantityKind.OpponentsWithHandAtMost);
        // { "putIntoGraveyardThisWay": filter }: "for each land card put into a graveyard this way".
        if (e.TryGetProperty("colorsOf", out var affectedColors) && affectedColors.GetString() == "affected") return new Quantity(0, QuantityKind.AffectedColors, Multiplier: times);
        if (e.TryGetProperty("colorsOf", out var colorsOf) && ParseSubject(colorsOf.GetString()).Kind != SubjectKind.Target)
            throw new FormatException($"colorsOf: \"{colorsOf}\" isn't a target or \"affected\"");
        if (e.TryGetProperty("colorsOf", out colorsOf)) return new Quantity(0, QuantityKind.TargetColors, Multiplier: times, Index: ParseSubject(colorsOf.GetString()).Index);
        if (e.TryGetProperty("allCountersOn", out var aco)) return new Quantity(0, QuantityKind.TargetAllCounters, Multiplier: times, Index: ParseSubject(aco.GetString()).Index);
        if (e.TryGetProperty("greatestPowerPutIntoGraveyardThisWay", out var gppg)) return new Quantity(0, QuantityKind.GreatestPowerPutIntoGraveyardThisWay, ParseFilter(gppg, ControllerFilter.Any), times);
        if (e.TryGetProperty("putIntoGraveyardThisWay", out var pigf)) return new Quantity(0, QuantityKind.PutIntoGraveyardThisWay, ParseFilter(pigf, ControllerFilter.Any), times);
        if (e.TryGetProperty("countersAmong", out var cam))
        {
            var camKind = e.TryGetProperty("kind", out var cak) ? cak.GetString() : null;
            Subject? camOf = e.TryGetProperty("controlledBy", out var cac) ? ParseSubject(cac) : null;
            return new Quantity(0, QuantityKind.CountersAmong, camOf is null ? ParseFilter(cam) : ParseFilter(cam, ControllerFilter.Any), times, Counter: camKind == "any" ? CounterKind.PlusOnePlusOne : ParseCounterKind(camKind), Offset: offset)
            {
                AnyCounterKind = camKind == "any",
                OfPlayers = camOf,
            };
        }
        if (e.TryGetProperty("graveyardsWith", out var gyw)) return new Quantity(gyw.GetInt32(), QuantityKind.GraveyardsWithAtLeast, Multiplier: times, Offset: offset);
        if (e.TryGetProperty("destroyed", out var dsy)) return new Quantity(0, QuantityKind.DestroyedMatching, ParseFilter(dsy, ControllerFilter.You), times, Offset: offset);
        if (e.TryGetProperty("exiled", out var exl)) return new Quantity(0, QuantityKind.ExiledThisWay, ParseFilter(exl, ControllerFilter.Any), times, Offset: offset);
        if (e.TryGetProperty("countersOnCreator", out var coc)) return new Quantity(0, QuantityKind.CountersOnCreator, null, times, Offset: offset, Counter: ParseCounterKind(coc.GetString()));
        if (e.TryGetProperty("greatestManaValue", out var gmv)) return new Quantity(0, QuantityKind.GreatestManaValue, ParseFilter(gmv), times, Offset: offset);
        if (e.TryGetProperty("distinctManaValuesInGraveyard", out var dmvg)) return new Quantity(0, QuantityKind.DistinctManaValuesInYourGraveyard, ParseFilter(dmvg, ControllerFilter.Any), times, Offset: offset);
        if (e.TryGetProperty("distinctPowers", out var dpw)) return new Quantity(0, QuantityKind.DistinctPowers, ParseFilter(dpw), times, Offset: offset);
        if (e.TryGetProperty("distinctManaValues", out var dmv)) return new Quantity(0, QuantityKind.DistinctManaValues, ParseFilter(dmv), times, Offset: offset);
        // { "distinctManaValuesOf": "exiledWithThis" }, { "totalPowerOf": { "each": filter, "controlledBy": "target" } }.
        if (e.TryGetProperty("distinctManaValuesOf", out var dmo)) return new Quantity(0, QuantityKind.DistinctManaValuesOf, Multiplier: times, Offset: offset) { OfObjects = ParseSubject(dmo) };
        if (e.TryGetProperty("combatKeywordsAmong", out var cka)) return new Quantity(0, QuantityKind.CombatKeywordsAmong, ParseFilter(cka));
        if (e.TryGetProperty("greatestCountOfAPlayer", out var gcp)) return new Quantity(0, QuantityKind.GreatestCountOfAPlayer, ParseFilter(gcp, ControllerFilter.Any));
        if (e.TryGetProperty("countersOnAffected", out var coa)) return new Quantity(0, QuantityKind.CountersOnAffected, Multiplier: times, Counter: ParseCounterKind(coa.GetString()));
        if (e.TryGetProperty("totalPowerOf", out var tpo)) return new Quantity(0, QuantityKind.TotalPowerOf, Multiplier: times, Offset: offset) { OfObjects = ParseSubject(tpo) };
        if (e.TryGetProperty("affectedControls", out var actl)) return new Quantity(0, QuantityKind.AffectedControls, ParseFilter(actl, ControllerFilter.Any), Multiplier: times, Offset: offset);
        if (e.TryGetProperty("totalManaValueOf", out var tmvo)) return new Quantity(0, QuantityKind.TotalManaValueOf, Multiplier: times, Offset: offset) { OfObjects = ParseSubject(tmvo) };
        if (e.TryGetProperty("spellsCastBefore", out var scb)) return new Quantity(0, QuantityKind.SpellsCastBeforeTriggered, ParseFilter(scb, ControllerFilter.Any), times, Offset: offset);
        if (e.TryGetProperty("greatestManaValueCast", out var gmc)) return new Quantity(0, QuantityKind.GreatestManaValueSpellsCast, ParseFilter(gmc, ControllerFilter.Any), times, Offset: offset);
        // { "delved": { "types": ["instant", "sorcery"] } }: cards exiled with delve to cast it ("each … card exiled with it").
        if (e.TryGetProperty("devoured", out var dvr)) return new Quantity(0, QuantityKind.DevouredCreatures, ParseFilter(dvr, ControllerFilter.Any), times, Offset: offset);
        if (e.TryGetProperty("delved", out var dlv)) return new Quantity(0, QuantityKind.DelvedCards, ParseFilter(dlv, ControllerFilter.Any), times, Offset: offset);
        if (e.TryGetProperty("spellsCast", out var sct)) return new Quantity(0, QuantityKind.SpellsCastThisTurn, ParseFilter(sct, ControllerFilter.Any), times, Offset: offset);
        if (e.TryGetProperty("cardTypesAmong", out var ctam)) return new Quantity(0, QuantityKind.CardTypesAmongPermanents, ParseFilter(ctam), times, Offset: offset);
        if (e.TryGetProperty("count", out var count))
            return new Quantity(0, QuantityKind.PermanentCount, ParseFilter(count), times,
                Index: e.TryGetProperty("controlledBy", out var qcb) && qcb.GetString() is not ("triggeredPlayer" or "attachedController" or "defendingPlayer" or "eachTarget" or "affected") ? ParseSubject(qcb.GetString()).Index : 0)
            {
                ControlledByTarget = e.TryGetProperty("controlledBy", out var qcb2) && qcb2.GetString() is not ("triggeredPlayer" or "attachedController" or "defendingPlayer" or "eachTarget" or "affected"),
                OfAffectedPlayer = e.TryGetProperty("controlledBy", out var qcb7) && qcb7.GetString() == "affected",
                ControlledByEachTarget = e.TryGetProperty("controlledBy", out var qcb6) && qcb6.GetString() == "eachTarget",
                ControlledByDefendingPlayer = e.TryGetProperty("controlledBy", out var qcb5) && qcb5.GetString() == "defendingPlayer",
                ControlledByAttachedController = e.TryGetProperty("controlledBy", out var qcb4) && qcb4.GetString() == "attachedController",
                ControlledByTriggeredPlayer = e.TryGetProperty("controlledBy", out var qcb3) && qcb3.GetString() == "triggeredPlayer",
            };
        if (e.TryGetProperty("graveyard", out var gy))
        {
            // "of": a target ("target"), "affected" (the player being affected), "everyone" (all graveyards) or "opponents".
            var of = e.TryGetProperty("of", out var gof) ? gof.GetString() : null;
            bool special = of is "affected" or "everyone" or "opponents" or "sourceController" or "defendingPlayer" or "targetController" or "attachedController";
            return new Quantity(0, QuantityKind.GraveyardCount, ParseFilter(gy), times, Index: of is not null && !special ? ParseSubject(of).Index : 0, Offset: offset)
            {
                ControlledByTarget = of is not null && !special,
                OfAffectedPlayer = of == "affected",
                OfEveryone = of == "everyone",
                OfOpponents = of == "opponents",
                OfSourceController = of == "sourceController",
                // "that land's controller": the controller of the target (as it last existed, once destroyed).
                OfPlayers = of is "defendingPlayer" or "targetController" or "attachedController" ? ParseSubject(of) : null,
            };
        }
        if (e.TryGetProperty("poisonCounters", out var pcq)) return new Quantity(0, QuantityKind.PoisonCountersOf, Multiplier: times) { OfPlayers = ParseSubject(pcq) };
        if (e.TryGetProperty("attacking", out var att)) return new Quantity(0, QuantityKind.AttackingCount, ParseFilter(att), times);
        // { "counters": "+1/+1", "on": "target" }: the counters of that kind on a target.
        if (e.TryGetProperty("counters", out var tctr) && e.TryGetProperty("on", out var con))
            return new Quantity(0, QuantityKind.TargetCounters, Multiplier: times, Index: ParseSubject(con.GetString()).Index, Counter: ParseCounterKind(tctr.GetString()));
        if (e.TryGetProperty("counters", out var ctr))
            return ctr.GetString() == "any" ? new Quantity(0, QuantityKind.SourceCountersAll, Multiplier: times)
                : new Quantity(0, QuantityKind.SourceCounters, Multiplier: times, Counter: ParseCounterKind(ctr.GetString()));
        if (e.TryGetProperty("power", out var foundPower) && foundPower.GetString() == "found") return new Quantity(0, QuantityKind.FoundPower, Multiplier: times);
        if (e.TryGetProperty("toughness", out var foundToughness) && foundToughness.GetString() == "found") return new Quantity(0, QuantityKind.FoundToughness, Multiplier: times);
        if (e.TryGetProperty("manaValue", out var affectedValue) && affectedValue.GetString() == "affected") return new Quantity(0, QuantityKind.AffectedManaValue, Multiplier: times);
        if (e.TryGetProperty("power", out var power))
        {
            var subject = ParseSubject(power.GetString());
            if (subject.Kind == SubjectKind.Attached) return new Quantity(0, QuantityKind.AttachedPower, Multiplier: times);
            if (subject.Kind == SubjectKind.Triggered) return new Quantity(0, QuantityKind.TriggeredPower, Multiplier: times); // "its power" (the triggering creature)
            if (subject.Kind is not (SubjectKind.Self or SubjectKind.Target)) throw new FormatException($"No \"power\" of \"{power.GetString()}\".");
            return subject.Kind == SubjectKind.Self
                ? new Quantity(0, QuantityKind.SourcePower, Multiplier: times)
                : new Quantity(0, QuantityKind.TargetPower, Multiplier: times, Index: subject.Index);
        }
        if (e.TryGetProperty("toughness", out var triggeredToughness) && ParseSubject(triggeredToughness.GetString()).Kind == SubjectKind.Triggered)
            return new Quantity(0, QuantityKind.TriggeredToughness, Multiplier: times);
        if (e.TryGetProperty("toughness", out var toughness))
            return ParseSubject(toughness.GetString()).Kind == SubjectKind.Self
                ? new Quantity(0, QuantityKind.SourceToughness, Multiplier: times)
                : new Quantity(0, QuantityKind.TargetToughness, Multiplier: times, Index: ParseSubject(toughness.GetString()).Index);
        if (e.TryGetProperty("manaValue", out var selfValue) && selfValue.GetString() == "self") return new Quantity(0, QuantityKind.SourceManaValue, Multiplier: times);
        if (e.TryGetProperty("manaValue", out var trigValue) && trigValue.GetString() == "triggered") return new Quantity(0, QuantityKind.TriggeredManaValue, Multiplier: times);
        if (e.TryGetProperty("manaValue", out var foundValue) && foundValue.GetString() == "found") return new Quantity(0, QuantityKind.FoundManaValue, Multiplier: times);
        if (e.TryGetProperty("manaValue", out var manaValue))
            return new Quantity(0, QuantityKind.TargetManaValue, Multiplier: times, Index: ParseSubject(manaValue.GetString()).Index);
        throw new FormatException($"Unknown quantity {e.GetRawText()}.");
    }

    /// <summary>
    /// "discardFilter": the cards discarded to pay the cost must match it; "sacrificeFilter": what a "sacrifice:" / "sacrificeAny:" cost
    /// sacrifices ("another black creature"); "tapFilter": what a "tapPermanents:" / "tapCreatures:" cost taps ("three untapped Zombies").
    /// </summary>
    private static AbilityCost WithDiscardFilter(AbilityCost cost, JsonElement a)
    {
        // "Exile a face-down permanent you control face up": a permanent you control, exiled as the cost.
        if (a.TryGetProperty("exileYouControl", out var eyc))
            cost = cost with { Extra = (cost.Extra ?? new ExtraCost()) with
            {
                ExileYouControl = ParseFilter(eyc, ControllerFilter.You),
                ExileYouControlCount = a.TryGetProperty("exileYouControlCount", out var eycn) ? eycn.GetInt32() : 1,
            } };
        // "Exile an instant or sorcery spell you control": a spell on the stack, exiled as the cost.
        if (a.TryGetProperty("exileSpell", out var exs) && exs.ValueKind == JsonValueKind.Object)
            cost = cost with { Extra = (cost.Extra ?? new ExtraCost()) with { ExileSpell = ParseFilter(exs, ControllerFilter.You) } };
        // "{T}, Collect evidence 3: …" (rule 701.59a as part of an activated ability's cost).
        if (a.TryGetProperty("collectEvidence", out var ace) && ace.ValueKind == JsonValueKind.Number)
            cost = cost with { Extra = (cost.Extra ?? new ExtraCost()) with { CollectEvidence = ace.GetInt32() } };
        if (Bool(a, "revealChosenPlayer"))
            cost = cost with { Extra = (cost.Extra ?? new ExtraCost()) with { RevealChosenPlayer = true } };
        // "Exile any number of black cards from your graveyard with fifteen or more black mana symbols among their mana costs."
        if (a.TryGetProperty("exileBlackSymbols", out var ebs))
            cost = cost with { Extra = (cost.Extra ?? new ExtraCost()) with { ExileBlackSymbols = ebs.GetInt32(), ExileFromGraveyardFilter = new ObjectFilter(Colors: new[] { "B" }, Controller: ControllerFilter.Any) } };
        if (cost.Extra is not { } extra) return cost;
        if (Bool(a, "exileLinked")) extra = extra with { ExileLinked = true };
        if (a.TryGetProperty("revealFilter", out var rvf)) extra = extra with { RevealFromHand = ParseFilter(rvf, ControllerFilter.Any) };
        // "Remove a +1/+1 counter or a charge counter from a permanent you control": the kinds a "removeCounterFrom:" cost takes.
        if (a.TryGetProperty("removeCounterKinds", out var rck)) extra = extra with { RemoveCounterKinds = rck.EnumerateArray().Select(k => ParseCounterKind(k.GetString())).ToList() };
        if (a.TryGetProperty("discardFilter", out var df)) extra = extra with { DiscardFilter = ParseFilter(df, ControllerFilter.Any) };
        // "Exile this card and two other cards named …": what the exiled graveyard cards must be.
        if (a.TryGetProperty("exileGraveyardFilter", out var egf)) extra = extra with { ExileFromGraveyardFilter = ParseFilter(egf, ControllerFilter.Any) };
        if (a.TryGetProperty("sacrificeFilter", out var sf) && extra.Sacrifice is { } sacrifice)
            extra = extra with { Sacrifice = ParseFilter(sf, ControllerFilter.You) is var limit ? limit with { Other = sacrifice.Other || limit.Other } : sacrifice };
        if (a.TryGetProperty("sacrificeDifferentNames", out var sdn) && sdn.GetBoolean()) extra = extra with { SacrificeDifferentNames = true };
        if (a.TryGetProperty("discardDifferentNames", out var ddn) && ddn.GetBoolean()) extra = extra with { DiscardDifferentNames = true };
        if (Bool(a, "discardSameName")) extra = extra with { DiscardSameName = true };
        // "returnFilter": what a "returnPermanent:" cost returns ("a tapped creature you control").
        if (a.TryGetProperty("returnFilter", out var rtf) && extra.ReturnToHand is not null) extra = extra with { ReturnToHand = ParseFilter(rtf, ControllerFilter.You) };
        if (a.TryGetProperty("tapFilter", out var tf) && extra.TapCreatures is { } tap)
        {
            var tapped = ParseFilter(tf, ControllerFilter.You);
            extra = extra with { TapCreatures = tapped with { Other = tap.Other || tapped.Other } };
        }
        return cost with { Extra = extra };
    }

    /// <summary>
    /// "{2}{R}, {T}, sacrifice" plus "discard", "discard:2", "life:2", "sacrifice:creature" (another creature you control),
    /// "sacrifice:artifact|creature" (another artifact or creature), "sacrifice:Goblin" (another Goblin), "sacrificeAny:Goblin"
    /// (a Goblin, this permanent too), "exileGraveyardCards:1:creature" (one creature card from your graveyard),
    /// "removeCounters:5", "exileFromGraveyard" (activated from the graveyard, exiling this card), "fromGraveyard".
    /// </summary>
    /// <summary>
    /// An ability with <c>"fromGraveyard": true</c> beside its cost is activated from the graveyard; "exile" in that cost ("Exile this card from your
    /// graveyard") exiles the card from there, as "exileFromGraveyard" does.
    /// </summary>
    private static AbilityCost FromGraveyardRoot(JsonElement a, AbilityCost cost) =>
        !Bool(a, "fromGraveyard") || cost.FromGraveyard ? cost : cost with { FromGraveyard = true, SacrificeSelf = cost.SacrificeSelf || cost.ExileSelf, ExileSelf = false };

    public static AbilityCost ParseCost(string text)
    {
        var mana = ManaCost.Zero;
        bool untapSelf = false;
        bool tap = false, sacrifice = false, fromGraveyard = false, alsoFromGraveyard = false, bottomFromGraveyard = false, unattachEquipment = false, unattachGranter = false, unattachSelf = false;
        int discard = 0, life = 0, removeCounters = 0;
        var removeKind = CounterKind.PlusOnePlusOne;
        bool forage = false;
        int blight = 0;
        int energy = 0;
        bool discardHand = false, payLifeX = false, exileGraveyardX = false, energyX = false;
        int returnCount = 1;
        bool lifeFromHandSize = false;
        int rollDie = 0;
        List<ObjectFilter>? exileEach = null;
        List<ObjectFilter>? sacrificeEach = null;
        ObjectFilter? discardFilter = null;
        bool selfToLibraryBottom = false;
        bool exertSelf = false;
        bool insteadOfCrew = false, exileSelf = false, returnToHand = false, tapGranter = false, exileGranter = false, sacrificeGranter = false, lifeFromCommanderColors = false, ninjutsu = false, discardX = false, sacrificeX = false, tapX = false, revealX = false, removeCountersX = false, removeCountersAmongX = false, removeSelfCountersAll = false, paysExiledCardsManaCost = false, removeSelfCountersX = false, discardThis = false, exileFromHand = false, staysInHand = false, revealFromHand = false;
        ObjectFilter? returnPermanent = null, exileOtherFromHand = null;
        int? loyalty = null;
        bool loyaltyX = false;
        int addCounters = 0, tapCount = 0, crew = 0, sacrificeCount = 1, exileGraveyard = 0, snow = 0, mill = 0, removeCounterCount = 0;
        ObjectFilter? removeCounterFrom = null;
        var addKind = CounterKind.PlusOnePlusOne;
        ObjectFilter? tapFilter = null;
        ObjectFilter? sacrificeOther = null;
        ObjectFilter? returnExiled = null, exileGraveyardFilter = null;
        bool processExiled = false;
        CounterKind? removeCounterKind = null;
        bool removeCountersAlsoSuspended = false;
        foreach (var raw in text.Split(','))
        {
            var part = raw.Trim();
            var lower = part.ToLowerInvariant();
            if (part == "{T}") tap = true;
            else if (part == "{Q}") untapSelf = true;
            else if (System.Text.RegularExpressions.Regex.IsMatch(part, @"^([+\-\u2212]\d+|0)$"))
                loyalty = int.Parse(part.Replace('\u2212', '-'));
            else if (part is "-X" or "\u2212X") loyaltyX = true;
            else if (lower == "sacrifice") sacrifice = true;
            else if (lower == "exilefromgraveyard") { sacrifice = true; fromGraveyard = true; }
            else if (lower == "bottomfromgraveyard") { sacrifice = true; fromGraveyard = true; bottomFromGraveyard = true; }
            else if (lower == "fromgraveyard") fromGraveyard = true;
            else if (lower == "alsofromgraveyard") alsoFromGraveyard = true; // "Activate only if this is on the battlefield or in your graveyard"
            else if (lower == "forage") forage = true; // exile three cards from your graveyard or sacrifice a Food (rule 701.61a)
            else if (lower == "discard") discard = 1;
            else if (lower == "discardthis") discardThis = true; // "Discard this card": activated from the hand
            else if (lower == "exilefromhand") { discardThis = true; exileFromHand = true; } // "Exile this card from your hand"
            else if (lower == "fromhand") { discardThis = true; staysInHand = true; } // activated from the hand, no card cost
            else if (lower == "revealfromhand") { discardThis = true; staysInHand = true; revealFromHand = true; } // "Reveal this card from your hand" (forecast)
            else if (lower == "exilecardfromhand") exileOtherFromHand = new ObjectFilter(Controller: ControllerFilter.Any); // "Exile a card from your hand"
            else if (lower == "exilecardfromhand:nonland") exileOtherFromHand = new ObjectFilter(Controller: ControllerFilter.Any, ExcludedTypes: CardType.Land); // "Exile a nonland card from your hand"
            else if (lower == "discard:x") discardX = true;
            else if (lower == "discardhand") discardHand = true; // "Discard your hand"
            else if (lower.StartsWith("discard:") && !char.IsDigit(lower[8])) { discard = 1; discardFilter = new ObjectFilter(ParseTypeList(part[8..]), Controller: ControllerFilter.Any); } // "discard:creature", a creature card
            else if (lower.StartsWith("discard:")) discard = int.Parse(lower[8..]);
            else if (lower == "life:x") payLifeX = true; // "Pay X life"
            else if (lower == "energy:x") energyX = true; // "Pay X {E}"
            else if (lower == "life:commandercolors") lifeFromCommanderColors = true;
            else if (lower == "life:handsize") lifeFromHandSize = true; // "Pay 1 life for each card in your hand"
            else if (lower.StartsWith("rolldie:")) rollDie = int.Parse(lower[8..]); // "Roll a d8"
            else if (lower.StartsWith("exileeachnamed:")) // "Exile … artifacts you control named A and B": one of each
                exileEach = part[15..].Split('+').Select(n => new ObjectFilter(Types: CardType.Artifact, Name: n.Trim())).ToList();
            else if (lower.StartsWith("returnpermanent:"))
            {
                // "returnPermanent:land*2": two lands.
                var what = part[16..];
                if (what.Contains('*')) { returnCount = int.Parse(what[(what.IndexOf('*') + 1)..]); what = what[..what.IndexOf('*')]; }
                returnPermanent = new ObjectFilter(ParseTypeList(what));
            }
            else if (lower.StartsWith("sacrificeeachnamed:"))
            {
                // "sacrificeEachNamed:First Name+Second Name": "Sacrifice a creature named …, a creature named …": one of each, different permanents.
                sacrificeEach = part[19..].Split('+').Select(n => new ObjectFilter(Types: CardType.Creature, Name: n.Trim())).ToList();
                sacrificeOther = new ObjectFilter(AnyOf: sacrificeEach);
                sacrificeCount = sacrificeEach.Count;
            }
            else if (lower.StartsWith("sacrificeeachcolor:"))
            {
                // "sacrificeEachColor:W+U+B": "Sacrifice a white creature, a blue creature, and a black creature": one of each, different creatures.
                sacrificeEach = part[19..].Split('+').Select(c => new ObjectFilter(Types: CardType.Creature, Colors: new[] { c })).ToList();
                sacrificeOther = new ObjectFilter(AnyOf: sacrificeEach);
                sacrificeCount = sacrificeEach.Count;
            }
            else if (lower.StartsWith("sacrificeeach:"))
            {
                // "sacrificeEach:Swamp+Forest": one of each, different permanents.
                sacrificeEach = part[14..].Split('+').Select(t => new ObjectFilter(Subtype: t)).ToList();
                sacrificeOther = new ObjectFilter(AnyOf: sacrificeEach);
                sacrificeCount = sacrificeEach.Count;
            }
            else if (lower.StartsWith("life:")) life = int.Parse(lower[5..]);
            else if (lower.StartsWith("removecounters:x"))
            {
                var bits = lower[15..].Split(':');
                removeSelfCountersX = true;
                if (bits.Length > 1) removeKind = ParseCounterKind(bits[1]);
            }
            else if (lower.StartsWith("removecounters:all"))
            {
                // "removeCounters:all:eyeball": "remove all eyeball counters from this artifact"; X is how many.
                var bits = lower[15..].Split(':');
                removeSelfCountersX = removeSelfCountersAll = true;
                if (bits.Length > 1) removeKind = ParseCounterKind(bits[1]);
            }
            else if (lower.StartsWith("removecounters:"))
            {
                var bits = lower[15..].Split(':');
                removeCounters = int.Parse(bits[0]);
                if (bits.Length > 1) removeKind = ParseCounterKind(bits[1]);
            }
            else if (lower == "exile") exileSelf = true;
            else if (lower == "ninjutsu") ninjutsu = true;
            else if (lower == "returntohand") returnToHand = true;
            else if (lower == "librarybottom") selfToLibraryBottom = true;
            else if (lower == "exert") exertSelf = true; // "Exert this creature"
            else if (lower == "tapgranter") tapGranter = true;
            else if (lower == "exilegranter") exileGranter = true;
            else if (lower == "sacrificegranter") sacrificeGranter = true;
            else if (lower.StartsWith("addcounters:"))
            {
                var bits = lower[12..].Split(':');
                addCounters = int.Parse(bits[0]);
                if (bits.Length > 1) addKind = ParseCounterKind(bits[1]);
            }
            else if (lower == "revealfromhand:x") revealX = true; // "Reveal X [filter] cards from your hand": the ability's "revealFilter"
            else if (lower == "taptokens:x")
            {
                // "Tap X untapped tokens you control".
                tapX = true;
                tapCount = 0;
                tapFilter = new ObjectFilter { Token = true };
            }
            else if (lower.StartsWith("tapcreatures:"))
            {
                var bits = part[13..].Split(':');
                tapCount = int.Parse(bits[0]);
                tapFilter = new ObjectFilter(CardType.Creature, Subtype: bits.Length > 1 ? bits[1] : null, Other: true);
            }
            else if (lower.StartsWith("tappermanents:x:"))
            {
                // "tapPermanents:X:artifact": "tap X untapped artifacts you control", X announced with the ability.
                tapX = true;
                tapCount = 0;
                tapFilter = new ObjectFilter(ParseTypeList(part[16..]));
            }
            else if (lower.StartsWith("tappermanents:"))
            {
                // "tapPermanents:2:artifact" is "tap two untapped artifacts you control" (this permanent too; "artifact|creature" for either).
                var bits = part[14..].Split(':');
                tapCount = int.Parse(bits[0]);
                tapFilter = bits.Length < 2 ? new ObjectFilter()
                    : bits[1].Split('|').All(k => Enum.TryParse<CardType>(k, ignoreCase: true, out _)) ? new ObjectFilter(ParseTypeList(bits[1]))
                    : new ObjectFilter(Subtype: bits[1]); // "tapPermanents:3:Merfolk": three untapped Merfolk you control, this one too
            }
            else if (lower.StartsWith("crew:")) crew = int.Parse(lower[5..]);
            else if (lower.StartsWith("mill:")) mill = int.Parse(lower[5..]);
            else if (lower.StartsWith("energy:")) energy = int.Parse(lower[7..]); // "Pay {E}{E}": that many energy counters
            else if (lower.StartsWith("blight:")) blight = int.Parse(lower[7..]); // put N -1/-1 counters on a creature you control
            else if (lower.StartsWith("removeplusonecounterfrom:"))
            {
                // "removePlusOneCounterFrom:creature": "remove a +1/+1 counter from a creature you control".
                removeCounterCount = 1;
                removeCounterFrom = new ObjectFilter(ParseTypeList(part[25..]));
                removeCounterKind = CounterKind.PlusOnePlusOne;
            }
            else if (lower.StartsWith("removexcountersfrom:"))
            {
                // "removeXCountersFrom:artifact|creature": "remove X counters from an artifact or creature you control".
                removeCountersX = true;
                removeCounterFrom = new ObjectFilter(ParseTypeList(part[20..]));
                removeCounterKind = null;
            }
            else if (lower.StartsWith("removecountersfromamong:"))
            {
                // "removeCountersFromAmong:3:artifact|creature|planeswalker:other": "remove three counters from among other artifacts,
                // creatures, and planeswalkers you control" (any kinds, from one or several of them).
                var among = part[24..].Split(':');
                // "removeCountersFromAmong:X:creature:+1/+1": X chosen as the cost is paid.
                removeCountersX = removeCountersAmongX = among[0].Equals("X", StringComparison.OrdinalIgnoreCase);
                removeCounterCount = removeCountersX ? 0 : int.Parse(among[0]);
                // "removeCountersFromAmong:2:creature:+1/+1": only counters of that kind.
                removeCounterFrom = new ObjectFilter(ParseTypeList(among[1]), Other: among.Skip(2).Any(x => x.Equals("other", StringComparison.OrdinalIgnoreCase)));
                removeCounterKind = among.Skip(2).FirstOrDefault(x => !x.Equals("other", StringComparison.OrdinalIgnoreCase)) is { } amongKind ? ParseCounterKind(amongKind) : null;
            }
            else if (lower == "removeloyaltyinsteadofcrew")
            {
                // "You may remove a loyalty counter from a planeswalker you control rather than pay this Vehicle's crew cost."
                removeCounterCount = 1;
                removeCounterFrom = new ObjectFilter(CardType.Planeswalker);
                removeCounterKind = CounterKind.Loyalty;
                insteadOfCrew = true;
            }
            else if (lower == "removetimecounterfrompermanentorsuspended")
            {
                // "Remove a time counter from a permanent you control or suspended card you own".
                removeCounterCount = 1;
                removeCounterFrom = new ObjectFilter();
                removeCounterKind = CounterKind.Time;
                removeCountersAlsoSuspended = true;
            }
            else if (lower.StartsWith("removecounterfrom:"))
            {
                // "removeCounterFrom:nonland" is "remove a counter from a nonland permanent you control"; "removeCounterFrom:permanent", any.
                // "removeCounterFrom:self": "remove a counter from this creature", of any kind; "removeCounterFrom:self:2", two.
                var rcf = lower[18..].Split(':');
                removeCounterCount = rcf.Length > 1 ? int.Parse(rcf[1]) : 1;
                removeCounterFrom = rcf[0] switch
                {
                    "nonland" => new ObjectFilter(ExcludedTypes: CardType.Land),
                    "self" => new ObjectFilter { IsSource = true },
                    "other" => new ObjectFilter(Other: true),
                    _ => new ObjectFilter(),
                };
            }
            else if (lower.StartsWith("exilegraveyardcards:"))
            {
                // "exileGraveyardCards:1:creature": one creature card.
                var bits = part[20..].Split(':');
                if (bits[0] is "X" or "x") exileGraveyardX = true; // "Exile X cards from your graveyard"
                else exileGraveyard = int.Parse(bits[0]);
                if (bits.Length > 1) exileGraveyardFilter = new ObjectFilter(ParseTypeList(bits[1]), Controller: ControllerFilter.Any);
            }
            else if (lower == "payexiledcardscost") paysExiledCardsManaCost = true; // "Exile a creature card from your graveyard and pay its mana cost"
            else if (lower == "unattachequipment") unattachEquipment = true; // "Unattach an Equipment from [this]"
            else if (lower == "unattachgranter") unattachGranter = true; // "Unattach ~" (the Equipment that grants the ability)
            else if (lower == "unattachself") unattachSelf = true; // "Unattach this Equipment" (the Equipment's own ability)
            else if (lower == "processexiled") processExiled = true; // "put a card an opponent owns from exile into that player's graveyard"
            else if (lower.StartsWith("returnexiled:")) returnExiled = new ObjectFilter(Enum.Parse<CardType>(part[13..], ignoreCase: true), Controller: ControllerFilter.Any);
            else if (lower.StartsWith("sacrifice:") || lower.StartsWith("sacrificeany:"))
            {
                // "sacrificeAny:creature" is "sacrifice a creature" (this permanent too); "sacrifice:creature" is "another creature".
                bool anyPermanent = lower.StartsWith("sacrificeany:");
                var what = part[(anyPermanent ? 13 : 10)..];
                // "sacrifice:Food*3": sacrifice three Foods.
                if (what.EndsWith("*X")) { sacrificeX = true; sacrificeCount = 0; what = what[..^2]; } // "Sacrifice X Squirrels"
                else if (what.Contains('*')) { sacrificeCount = int.Parse(what[(what.IndexOf('*') + 1)..]); what = what[..what.IndexOf('*')]; }
                bool legendary = what.StartsWith("legendary ", StringComparison.OrdinalIgnoreCase);
                if (legendary) what = what[10..];
                // "sacrifice:nontoken creature": "sacrifice another nontoken creature".
                bool nontoken = what.StartsWith("nontoken ", StringComparison.OrdinalIgnoreCase);
                if (nontoken) what = what[9..];
                if (what.Contains(':')) throw new FormatException($"Unknown sacrifice cost \"{part}\": \"sacrifice:\" is already \"another\", other limits go in \"sacrificeFilter\".");
                var kinds = what.Split('|');
                // "sacrificeAny:artifact&creature": "sacrifice an artifact creature" (every listed type).
                if (what.Contains('&')) sacrificeOther = new ObjectFilter(Other: !anyPermanent)
                    { AllTypes = what.Split('&').Aggregate((CardType)0, (acc, k) => acc | Enum.Parse<CardType>(k, ignoreCase: true)), Supertype = legendary ? Supertype.Legendary : 0 };
                else sacrificeOther = (kinds.All(k => Enum.TryParse<CardType>(k, ignoreCase: true, out _))
                    ? new ObjectFilter(kinds.Aggregate((CardType)0, (acc, k) => acc | Enum.Parse<CardType>(k, ignoreCase: true)), Other: !anyPermanent)
                    : new ObjectFilter(Subtype: what, Other: !anyPermanent)) with { Supertype = legendary ? Supertype.Legendary : 0 };
                if (nontoken) sacrificeOther = sacrificeOther with { Token = false };
            }
            else if (part.Length > 0)
            {
                // {S}: mana from a snow source, paid on its own.
                snow += System.Text.RegularExpressions.Regex.Matches(part, @"\{S\}").Count;
                var rest = part.Replace("{S}", "");
                if (rest.Length > 0) mana = ManaCost.Parse(rest);
            }
        }
        var extra = lifeFromHandSize || rollDie > 0 || exileEach is not null || revealX || discard > 0 || life > 0 || lifeFromCommanderColors || returnPermanent is not null || sacrificeOther is not null || tapFilter is not null || crew > 0 || exileGraveyard > 0 || returnExiled is not null || processExiled
                    || mill > 0 || removeCounterFrom is not null || forage || blight > 0 || energy > 0 || discardHand || exileGraveyardFilter is not null || exileOtherFromHand is not null
            ? new ExtraCost(discard, sacrificeOther, sacrificeCount, life)
            {
                LifeFromHandSize = lifeFromHandSize, RollDie = rollDie,
                ExileYouControl = exileEach is null ? null : new ObjectFilter(AnyOf: exileEach), ExileYouControlCount = exileEach?.Count ?? 1, ExileYouControlEachOf = exileEach,
                DiscardHand = discardHand, DiscardFilter = discardFilter, ReturnToHandCount = returnCount, SacrificeEachOf = sacrificeEach, TapCreatures = tapFilter, TapCount = tapCount, LifeFromCommanderColors = lifeFromCommanderColors, ReturnToHand = returnPermanent, CrewPower = crew, ExileFromGraveyard = exileGraveyard, ExileFromGraveyardFilter = exileGraveyardFilter, ReturnExiledWithSource = returnExiled,
                InsteadOfCrew = insteadOfCrew, Mill = mill, RemoveCountersFrom = removeCounterFrom, RemoveCountersFromYourCreatures = removeCounterCount, RemoveCountersKind = removeCounterKind, RemoveCountersAlsoFromSuspended = removeCountersAlsoSuspended, RemoveCountersFromOne = removeCountersX && !removeCountersAmongX, Forage = forage, Blight = blight, Energy = energy, ExileFromHand = exileOtherFromHand, ProcessOpponentsExiled = processExiled }
            : null;
        return new AbilityCost(mana, tap, sacrifice)
        {
            RemoveSelfCountersAll = removeSelfCountersAll, PaysExiledCardsManaCost = paysExiledCardsManaCost,
            Extra = extra, UntapSelf = untapSelf, FromGraveyard = fromGraveyard, AlsoFromGraveyard = alsoFromGraveyard, BottomFromGraveyard = bottomFromGraveyard, RemoveCounters = removeCounters, RemoveCounterKind = removeKind, ExileSelf = exileSelf, Ninjutsu = ninjutsu, DiscardX = discardX, SacrificeX = sacrificeX, TapX = tapX, RevealX = revealX, RemoveCountersX = removeCountersX, RemoveSelfCountersX = removeSelfCountersX,
            Loyalty = loyalty, LoyaltyX = loyaltyX, FromHand = discardThis, ExileFromHand = exileFromHand, StaysInHand = staysInHand, RevealFromHand = revealFromHand,
            AddCounters = addCounters, AddCounterKind = addKind, ReturnSelfToHand = returnToHand, UnattachEquipment = unattachEquipment, UnattachGranter = unattachGranter, UnattachSelf = unattachSelf, SelfToLibraryBottom = selfToLibraryBottom, ExertSelf = exertSelf, TapGranter = tapGranter, ExileGranter = exileGranter, SacrificeGranter = sacrificeGranter, SnowMana = snow,
            PayLifeX = payLifeX, ExileGraveyardX = exileGraveyardX, EnergyX = energyX,
        };
    }

    private static IReadOnlyList<Effect> Effects(JsonElement e) =>
        e.TryGetProperty("effects", out var list) ? EffectList(list)
        : e.TryGetProperty("modes", out _) ? Array.Empty<Effect>()
        : throw new FormatException("Missing \"effects\".");

    private static IReadOnlyList<Effect> EffectList(JsonElement list) => TogetherAsOneDamage(list.EnumerateArray().Select(ParseEffect).ToList());

    /// <summary>
    /// "Deals N damage to each creature and each player", written as two effects one after the other: one damage event (rule 120.3), so
    /// "whenever a spell deals damage" and the like see it once.
    /// </summary>
    private static IReadOnlyList<Effect> TogetherAsOneDamage(List<Effect> effects)
    {
        static bool Objects(Subject to) => to.Kind == SubjectKind.Each;
        static bool Players(Subject to) => to.Kind is SubjectKind.EachPlayer or SubjectKind.EachOpponent;
        for (int i = 0; i + 1 < effects.Count; i++)
            if (effects[i] is DealDamage a && effects[i + 1] is DealDamage b && a.Amount == b.Amount && a.From == b.From
                && (Objects(a.To) && Players(b.To) || Players(a.To) && Objects(b.To)))
            {
                effects[i] = new Simultaneously(new Effect[] { a, b });
                effects.RemoveAt(i + 1);
            }
        return effects;
    }

    private static Effect ParseEffect(JsonElement e)
    {
        // A {"choose": filter} subject is resolved only where an Aura or Equipment is attached; anything else would silently
        // affect nothing, so it is an error (the "choose" effect followed by "chosen" says it).
        if (e.ValueKind == JsonValueKind.Object)
            foreach (var p in e.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("choose", out _) && p.Name is not ("attach" or "to"))
                    throw new FormatException($"A {{\"choose\": …}} subject is only for attaching ('{p.Name}'); use a \"choose\" effect, then \"chosen\".");
        string? Str(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int Int(string name) => e.GetProperty(name).GetInt32();
        bool Flag(string name) => e.TryGetProperty(name, out var v) && v.GetBoolean();
        Quantity Qty(string name) => ParseQuantity(e.GetProperty(name));
        Subject Subj(string name, string fallback) => e.TryGetProperty(name, out var v) ? ParseSubject(v) : ParseSubject(fallback);
        Subject? Value(string name) => e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Object ? ParseSubject(v) : null;

        if (ParseCrossoverEffect(e) is { } crossover) return crossover;
        if (ParseGuildsEffect(e) is { } guilds) return guilds;
        if (ParseAngelsEffect(e) is { } angels) return angels;
        if (ParseShardsEffect(e) is { } shards) return shards;
        if (ParseInventionsEffect(e) is { } inventions) return inventions;
        if (ParseMonumentsEffect(e) is { } monuments) return monuments;
        if (ParseMoonsEffect(e) is { } moons) return moons;
        if (ParseTidesEffect(e) is { } tides) return tides;
        if (ParseApexEffect(e) is { } apex) return apex;
        if (ParsePrecinctsEffect(e) is { } precincts) return precincts;
        if (ParseDungeonsEffect(e) is { } dungeons) return dungeons;
        if (ParseVoyagesEffect(e) is { } voyages) return voyages;
        if (ParseOriginsEffect(e) is { } origins) return origins;
        if (ParseHorizonsEffect(e) is { } horizons) return horizons;
        if (ParseCursesEffect(e) is { } curses) return curses;
        if (ParseRelicsEffect(e) is { } relics) return relics;
        if (ParseSkaldEffect(e) is { } skald) return skald;
        if (ParseFableEffect(e) is { } fable) return fable;
        if (ParseAlmanacEffect(e) is { } almanac) return almanac;
        if (ParseHeroesCommanderEffect(e) is { } heroesCommander) return heroesCommander;
        if (ParseAcademyEffect(e) is { } academy) return academy;
        if (ParseEnergySpeedEffect(e) is { } energySpeed) return energySpeed;
        if (ParseHeroesEffect(e) is { } heroes) return heroes;
        if (e.TryGetProperty("scry", out var scryN)) return scryN.ValueKind == JsonValueKind.Number ? new Scry(scryN.GetInt32()) { Who = Value("who") } : new Scry(0) { CountFrom = ParseQuantity(scryN), Who = Value("who") };
        if (e.TryGetProperty("surveil", out var svq))
            return svq.ValueKind == JsonValueKind.Number ? new Surveil(svq.GetInt32()) : new Surveil(0) { CountFrom = ParseQuantity(svq) };
        if (e.TryGetProperty("blight", out _)) return new Blight(Qty("blight"), Subj("who", "you"));
        if (e.TryGetProperty("endure", out _)) return new Endure(Qty("endure"), Subj("what", "self"));
        if (e.TryGetProperty("mobilize", out _)) return new Mobilize(Qty("mobilize"));
        if (Value("putTriggeredCounters") is { } ptcTo) return new PutTriggeredCounters(ptcTo);
        if (Value("exilesCreatureAndGraveyard") is { } ecag) return new ExilesCreatureAndGraveyard(ecag);
        if (Flag("exileRandomFromGraveyardPlayable")) return new ExileRandomFromGraveyardPlayable();
        if (Value("grantHarmonize") is { } ghm) return new GrantHarmonize(ghm);
        if (e.TryGetProperty("counterPerColorWinOnFive", out var cpc)) return new CounterPerColorWinOnFive(ParseFilter(cpc, ControllerFilter.You));
        if (Flag("exiledCopyAttackingEachOpponent")) return new ExiledCopyAttackingEachOpponent();
        if (Value("countersEqualToOwnToughness") is { } ceot) return new CountersEqualToOwnToughness(ceot);
        if (e.TryGetProperty("opponentChoosesFromYourGraveyard", out var ocfg)) return new OpponentChoosesFromYourGraveyard(ParseFilter(ocfg, ControllerFilter.Any))
        {
            Chooser = e.TryGetProperty("chooser", out var ocfgc) ? ParseSubject(ocfgc.GetString()) : null, ChooseOnly = Flag("chooseOnly"),
        };
        if (Flag("doubleTokensThisTurn")) return new DoubleTokensThisTurn();
        if (Value("attacksThisCombat") is { } atc) return new AttacksThisCombat(atc);
        if (Flag("opponentShufflesOneCastRestFree")) return new OpponentShufflesOneCastRestFree();
        if (Str("playOpponentsExiledWithCounterFree") is { } poec) return new PlayOpponentsExiledWithCounterFree(ParseCounterKind(poec));
        if (Flag("youCantCastSpellsThisTurn")) return new YouCantCastSpellsThisTurn();
        if (Flag("youCantCastSpellsUntilYourNextTurn")) return new YouCantCastSpellsUntilYourNextTurn();
        if (Flag("attackRandomOpponentNotAttackedLastCombat")) return new AttackRandomOpponentNotAttackedLastCombat();
        if (Flag("putOneOfBatchOntoBattlefield")) return new PutOneOfBatchOntoBattlefield();
        if (Flag("castCounteredExiledFree")) return new CastCounteredExiledFree();
        if (Flag("getExperienceCounter")) return new GetExperienceCounter();
        if (e.TryGetProperty("getExperienceCounters", out _)) return new GetExperienceCounter { Count = Qty("getExperienceCounters") };
        if (Value("returnToBattlefieldOrHandByManaValue") is { } rbh) return new ReturnToBattlefieldOrHandByManaValue(rbh, Qty("maxManaValue"));
        if (Flag("commanderOntoBattlefieldUntilEndStep")) return new CommanderOntoBattlefieldUntilEndStep();
        if (Flag("handBottomExileOfThree")) return new HandBottomExileOfThree();
        if (e.TryGetProperty("chooseNumberDestroyPowerAtLeast", out _)) return new ChooseNumberDestroyPowerAtLeast(Int("chooseNumberDestroyPowerAtLeast"));
        if (e.TryGetProperty("eachKeepsTotalPowerAtMost", out _)) return new EachKeepsTotalPowerAtMost(Int("eachKeepsTotalPowerAtMost"));
        if (e.TryGetProperty("exiledControllersCreate", out var ecc)) return new ExiledControllersCreateToken(ParseToken(ecc));
        if (e.TryGetProperty("preventNextFromChosenSource", out var pncs))
            return new PreventNextFromChosenSource(EffectList(pncs.GetProperty("effects")), pncs.TryGetProperty("text", out var pnct) ? pnct.GetString()! : "When damage is prevented this way") { Immediately = Bool(pncs, "immediately"), Amount = pncs.TryGetProperty("amount", out var pnca) ? ParseQuantity(pnca) : null, AndYourPermanents = Bool(pncs, "andYourPermanents") };
        if (e.TryGetProperty("suspendTriggeredSpell", out _)) return new SuspendTriggeredSpell(Int("suspendTriggeredSpell"));
        if (e.TryGetProperty("searchOneOfEachColor", out var sooc))
            return new SearchOneOfEachColor(sooc.EnumerateArray().Select(x => x.GetString()!).ToList(), Str("to") == "graveyard" ? Engine.State.Zone.Graveyard : Engine.State.Zone.Hand);
        if (e.TryGetProperty("graveyardToLibraryTop", out _)) return new GraveyardToLibraryTop(Int("graveyardToLibraryTop"))
            { Filter = e.TryGetProperty("filter", out var gltf) ? ParseFilter(gltf, ControllerFilter.Any) : null, UpTo = Flag("upTo") };
        if (e.TryGetProperty("lookTopToHandOrGraveyard", out var lthg)) return new LookTopToHandOrGraveyard(ParseFilter(lthg, ControllerFilter.Any));
        if (Value("untargetableByOpponents") is { } ubo) return new UntargetableByOpponentsThisTurn(ubo);
        if (e.TryGetProperty("yourPermanentsUntargetableBySpells", out var ypus)) return new YourPermanentsUntargetableBySpellsThisTurn(ParseFilter(ypus, ControllerFilter.Any));
        if (e.TryGetProperty("castFromGraveyardFree", out var cfgf))
            return new CastFromGraveyardFree(ParseFilter(cfgf, ControllerFilter.Any), e.TryGetProperty("maxManaValue", out var cfgm) ? ParseQuantity(cfgm) : 99, Flag("exileAfter")) { AnyNumber = Flag("anyNumber") };
        if (e.TryGetProperty("manifest", out _)) return new Manifest(Subj("who", "you"), Int("manifest")) { FromLibraryOf = Value("of") };
        if (Value("cantGainLifeForRestOfGame") is { } cgl) return new CantGainLifeForRestOfGame(cgl);
        if (Value("revealFaceDown") is { } rfd) return new RevealFaceDown(rfd);
        if (e.TryGetProperty("targetControllerChooses", out var tcc)) return new TargetControllerChoosesOne(EffectList(tcc));
        if (Flag("millTwoWhileSharingType")) return new MillTwoWhileSharingType();
        if (Value("millTwoWhileSharingColor") is { } mtsc) return new MillTwoWhileSharingColor(mtsc);
        if (Flag("opponentsCreaturesMustAttackOthers")) return new OpponentsCreaturesMustAttackOthers();
        if (Flag("eachCreatureMustAttackOthers")) return new EachCreatureMustAttackOthers();
        if (Value("turnFaceUp") is { } tfu) return new TurnFaceUpFree(tfu);
        if (e.TryGetProperty("eachPlayerReanimates", out var epr)) return new EachPlayerReanimates(ParseFilter(epr, ControllerFilter.Any));
        if (Value("shardsBecomeCopies") is { } sbc) return new ShardsBecomeCopies(sbc);
        if (e.TryGetProperty("nthResolutionThisTurn", out var nrt))
            return new NthResolutionThisTurn(nrt.EnumerateArray().Select(EffectList).ToList()) { Otherwise = e.TryGetProperty("otherwise", out var nro) ? EffectList(nro) : null };
        if (e.TryGetProperty("eachCreatureDamagesController", out var ecdc)) return new EachCreatureDamagesController(ecdc.GetInt32());
        if (e.TryGetProperty("returnRandomToHand", out var rrth)) return new ReturnRandomToHand(ParseQuantity(rrth)) { Filter = e.TryGetProperty("filter", out var rrthf) ? ParseFilter(rrthf, ControllerFilter.Any) : null };
        if (e.TryGetProperty("reanimateRandom", out var rrnd)) return new ReanimateRandom(rrnd.GetInt32(), ParseFilter(e.GetProperty("filter"), ControllerFilter.Any)) { ExileIfLeaves = Flag("exileIfLeaves"), From = Value("from") };
        if (e.TryGetProperty("manifestFromHand", out var mfh))
            return new ManifestFromHand { Count = mfh.ValueKind == JsonValueKind.Number ? mfh.GetInt32() : 1, Who = e.TryGetProperty("who", out var mfw) ? ParseSubject(mfw) : null };
        if (Flag("eachPlayerChoosesCreatureToDestroy")) return new EachPlayerChoosesYourOpponentsCreatureToDestroy();
        // "Starting with you, each player may choose an artifact or enchantment you don't control. Destroy each permanent chosen this way."
        if (e.TryGetProperty("eachPlayerChoosesToDestroy", out var epcd))
            return new EachPlayerChoosesYourOpponentsCreatureToDestroy
            {
                Filter = ParseFilter(epcd, ControllerFilter.Any), StartWithYou = Flag("startWithYou"), Optional = Flag("may"),
            };
        // "Starting with you, each player chooses up to one permanent with mana value 3 or greater from among permanents your opponents control. Exile those permanents."
        if (e.TryGetProperty("eachPlayerChoosesToExile", out var epce))
            return new EachPlayerChoosesYourOpponentsCreatureToDestroy
            {
                Filter = ParseFilter(epce, ControllerFilter.Any), StartWithYou = Flag("startWithYou"), Optional = Flag("may"), Exile = true,
            };
        if (Flag("handTopBottom")) return new HandTopBottom();
        if (Flag("chooseParity")) return new ChooseParityNow();
        if (Flag("randomGraveyardCardBack")) return new RandomGraveyardCardBack();
        if (Flag("exiledForCostPlayable")) return new ExiledForCostPlayableThisTurn();
        if (Flag("attacksRandomOpponent")) return new AttacksRandomOpponent();
        if (e.TryGetProperty("exileGraveyardWithTypesReturnOne", out var egr)) return new ExileGraveyardWithTypesReturnOne(egr.GetInt32());
        if (Flag("sacrificeSharingTypeToReturnTarget")) return new SacrificeSharingTypeToReturnTarget();
        if (Flag("revealTopCastIfLesser")) return new RevealTopCastIfLesser();
        if (e.TryGetProperty("revealTopCastAtMostOrLandThenDraw", out var rtcl)) return new RevealTopCastAtMostOrLandThenDraw(ParseQuantity(rtcl));
        if (e.TryGetProperty("targetMayCastFreeYouCopyElseDraw", out _)) return new TargetMayCastFreeYouCopyElseDraw();
        if (e.TryGetProperty("exileTopCastOnePerType", out var etcp)) return new ExileTopCastOnePerType(etcp.GetInt32());
        if (e.TryGetProperty("exileAllCreaturesFractals", out var eacf)) return new ExileAllCreaturesFractals(ParseToken(eacf));
        // "Whenever a nontoken creature an opponent controls enters this turn, [effects]" (filter controller relative to you).
        if (e.TryGetProperty("wheneverCreatureEntersThisTurn", out var wcet))
            return new WheneverCreatureDiesThisTurn(new TriggeredAbility
            {
                Trigger = TriggerEvent.CreatureEnters, Effects = EffectList(wcet), Text = Str("text") ?? "Whenever a creature enters this turn",
                Filter = e.TryGetProperty("filter", out var wcef) ? ParseFilter(wcef, ControllerFilter.Any) : null,
            });
        // { "wheneverCreatureDealsCombatDamageThisTurn": [effects], "filter": f, "to": "target", "text": ... }
        if (e.TryGetProperty("wheneverCreatureDealsCombatDamageThisTurn", out var wcdc))
            return new WheneverCreatureDealsCombatDamageThisTurn(new TriggeredAbility
            {
                Trigger = TriggerEvent.Reflexive, Effects = EffectList(wcdc), Text = Str("text") ?? "Whenever a creature deals combat damage to a player this turn",
                Filter = e.TryGetProperty("filter", out var wcdcf) ? ParseFilter(wcdcf, ControllerFilter.You) : null,
            }, e.TryGetProperty("to", out var wcdto) ? ParseSubject(wcdto) : null);
        if (e.TryGetProperty("atBeginningOfEachCombatThisTurn", out var aecc))
            return new WheneverCreatureDiesThisTurn(new TriggeredAbility
            {
                Trigger = TriggerEvent.EachBeginCombat, Effects = EffectList(aecc), Text = Str("text") ?? "At the beginning of each combat this turn",
            });
        if (e.TryGetProperty("wheneverCreatureDiesThisTurn", out var wcdt))
            return new WheneverCreatureDiesThisTurn(new TriggeredAbility
            {
                Trigger = TriggerEvent.Reflexive, Effects = EffectList(wcdt), Text = Str("text") ?? "Whenever a creature dies this turn",
                // "Whenever another creature dies": which creatures it watches ("other": not the source itself).
                Filter = e.TryGetProperty("filter", out var wcdf) ? ParseFilter(wcdf, ControllerFilter.Any) : null,
            });
        if (e.TryGetProperty("reorderTopOf", out var rto)) return new ReorderTopOf(ParseSubject(rto.GetString()), Int("count"));
        if (Value("controllersMayExile") is { } cme) return new ControllersMayExile(cme);
        if (Value("unlessSacrificesTarget") is { } ust) return new UnlessSacrificesTarget(ust, EffectList(e.GetProperty("otherwise")));
        if (Value("unlessTapsIt") is { } uti) return new UnlessTapsIt(uti, EffectList(e.GetProperty("otherwise")));
        if (e.TryGetProperty("revealTopDifferentPowers", out var rtdp)) return new RevealTopTakeDifferentPowers(ParseQuantity(rtdp), ParseFilter(e.GetProperty("filter"), ControllerFilter.Any));
        if (Flag("manifestDread")) return new ManifestDread(e.TryGetProperty("who", out _) ? Subj("who", "you") : null) { Times = e.TryGetProperty("times", out var mdt) ? ParseQuantity(mdt) : null };
        if (e.TryGetProperty("unlockDoor", out var ud))
            return new UnlockADoor(ud.ValueKind == JsonValueKind.String ? ParseSubject(ud.GetString()!) : null, Flag("orLock"));
        if (Flag("clash"))
            return new Clash(e.TryGetProperty("ifWin", out var cw) ? EffectList(cw) : Array.Empty<Effect>(), e.TryGetProperty("else", out var ce) ? EffectList(ce) : null) { WithDefendingPlayer = Str("with") == "defendingPlayer" };
        if (Str("fight") is { } fighter) return new Fight(ParseSubject(fighter), ParseSubject(Str("with") ?? "target2"));
        if (e.TryGetProperty("discard", out _)) return new Discard(Qty("discard"), Subj("who", "you")) { AtRandom = Flag("random"), OtherwiseLoseLife = e.TryGetProperty("otherwiseLoseLife", out var dol) ? dol.GetInt32() : 0 };
        if (e.TryGetProperty("if", out var condition))
            return new IfThen(ParseCondition(condition), EffectList(e.GetProperty("then")), e.TryGetProperty("else", out var otherwise) ? EffectList(otherwise) : null);
        if (Str("may") is { } prompt) return new MayDo(prompt, Effects(e)) { OncePerTurn = Flag("oncePerTurn"), Who = Value("who"), Else = e.TryGetProperty("else", out var mde) ? EffectList(mde) : null };
        if (e.TryGetProperty("damage", out _)) return new DealDamage(Qty("damage"), Subj("to", "target")) { ExcessToController = Flag("excessToController"), Unpreventable = Flag("cantBePrevented"), From = Value("from") };
        if (e.TryGetProperty("draw", out _)) return new DrawCards(Qty("draw"), Subj("who", "you")) { Reveal = Flag("reveal") };
        if (e.TryGetProperty("gainLife", out _)) return new GainLife(Qty("gainLife"), Subj("who", "you"));
        if (e.TryGetProperty("loseLife", out _)) return new LoseLife(Qty("loseLife"), Subj("who", "you"));
        if (e.TryGetProperty("exileTopOfLibrary", out _)) return new ExileTopOfLibrary(Qty("exileTopOfLibrary"), Subj("who", "you")) { FaceDown = Flag("faceDown") };
        if (e.TryGetProperty("mill", out _)) return new Mill(Qty("mill"), Subj("who", "you")) { RepeatWhileNonlandShareColor = Flag("repeatIfShareColor"), FromBottom = Flag("fromBottom") };
        if (Value("destroy") is { } destroy) return new Destroy(destroy) { CantBeRegenerated = Flag("noRegeneration"), ExceptCreatedThisWay = Flag("exceptCreated"), ManaValueIs = e.TryGetProperty("manaValueIs", out var dmv) ? ParseQuantity(dmv) : null };
        if (Value("exile") is { } exile)
            return new ExileIt(exile) { WithCounter = Str("withCounter") is { } wc ? ParseCounterKind(wc) : null, ExceptCreatedThisWay = Flag("exceptCreated"), Linked = Flag("linked"), PlayableThisTurn = Flag("mayPlayThisTurn"),
                CastableUntilEndOfNextTurn = Flag("mayCastUntilEndOfNextTurn") || Flag("mayPlayUntilEndOfNextTurn"), PlayableUntilEndOfNextTurn = Flag("mayPlayUntilEndOfNextTurn"), CastWithAnyColorMana = Flag("anyColorMana"), OwnerMayPlayUntilEndOfTheirNextTurn = Flag("ownerMayPlayUntilEndOfNextTurn"), Airbend = Flag("airbend"), WaterbendCast = Flag("waterbendCast"),
                OwnerMayPlay = Flag("ownerMayPlay"), YouMayPlayAnyMana = Flag("youMayPlayAnyMana"), YouMayCastColorlessAsAnyColor = Flag("youMayCastColorlessAsAnyColor"), AlsoSameName = Flag("alsoSameName"),
                CastThisTurnAnyManaExileInstead = Flag("mayCastThisTurnAnyMana"), YouMayPlayWhileYouControlSource = Flag("youMayPlayWhileYouControlThis"),
                MaxManaValue = e.TryGetProperty("maxManaValue", out var exmv) ? ParseQuantity(exmv) : null };
        if (Flag("ownersMayCastLinkedFree")) return new OwnersMayCastLinkedFree();
        if (Value("noteStats") is { } nst) return new NoteStats(nst);
        if (Flag("loseGame")) return new LoseGame { Who = e.TryGetProperty("who", out var lgw) ? ParseSubject(lgw) : null,
            UnlessControls = e.TryGetProperty("unlessControls", out var lguc) ? ParseFilter(lguc, ControllerFilter.Any) : null };
        if (e.TryGetProperty("exileHandCardOrPermanent", out var ehcp)) return new ExileHandCardOrPermanent(ParseSubject(ehcp));
        if (e.TryGetProperty("nameNonlandRevealTop", out _)) return new NameNonlandRevealTop(Int("nameNonlandRevealTop"));
        if (Value("removeFromCombat") is { } rfc) return new RemoveFromCombat(rfc);
        if (e.TryGetProperty("guessTop", out _)) return new GuessTopCard(Int("guessTop"), EffectList(e.GetProperty("right")), EffectList(e.GetProperty("wrong")));
        if (e.TryGetProperty("sacrificeAnyNumber", out var sany)) return new SacrificeAnyNumber(ParseFilter(sany, ControllerFilter.You)) { Max = e.TryGetProperty("max", out var sanyMax) ? sanyMax.GetInt32() : 0 };
        if (e.TryGetProperty("revealTopPutAny", out _)) return new RevealTopPutAny(Qty("revealTopPutAny"), e.TryGetProperty("filter", out var rtpf) ? ParseFilter(rtpf, ControllerFilter.Any) : ObjectFilter.Anything);
        if (Flag("noteCreatureType")) return new NoteCreatureType();
        if (e.TryGetProperty("atNextEndStepOf", out var aneo))
            return new AtPlayersNextEndStep(ParseSubject(aneo), new TriggeredAbility { Trigger = TriggerEvent.NextUpkeep, Targets = Targets(e), Effects = Effects(e), Text = Text(e) })
            {
                About = e.TryGetProperty("about", out var aneab) ? ParseSubject(aneab) : null,
            };
        if (e.TryGetProperty("moveCounterOfEachMissingKind", out var mcm))
            return new MoveCounterOfEachMissingKind(ParseSubject(mcm.GetProperty("from")), ParseSubject(mcm.GetProperty("to")));
        // "moveCounter": { "kind": "+1/+1", "from": "self", "to": "triggered", "count": 1 }: counters of that kind (Graft).
        if (e.TryGetProperty("moveCounter", out var mck))
            return new MoveCounters(mck.TryGetProperty("count", out var mckn) ? mckn.GetInt32() : 1, ParseCounterKind(mck.GetProperty("kind").GetString()),
                ParseSubject(mck.GetProperty("from")), ParseSubject(mck.GetProperty("to")));
        if (e.TryGetProperty("moveCounters", out var mvc))
            return new MoveChosenCounters(mvc.TryGetProperty("from", out var mvf) && mvf.ValueKind == JsonValueKind.String ? ParseSubject(mvf.GetString()) : Subject.Self,
                ParseSubject(mvc.GetProperty("to")), e.TryGetProperty("then", out var mvt) ? EffectList(mvt) : Array.Empty<Effect>())
            {
                Single = mvc.TryGetProperty("count", out var mvn) && mvn.GetInt32() == 1,
                FromEach = mvc.TryGetProperty("fromEach", out var mve) ? ParseFilter(mve, ControllerFilter.You) : null,
                Kind = mvc.TryGetProperty("kind", out var mvk) ? ParseCounterKind(mvk.GetString()) : null,
            };
        if (Value("loseAllAbilities") is { } laa) return new LoseAllAbilitiesUntilEndOfTurn(laa);
        if (Value("attacksThisTurnIfAble") is { } atia) return new AttacksThisTurnIfAble(atia);
        if (Value("bounce") is { } bounce) return new ReturnToHand(bounce)
        {
            OneToBattlefieldFilter = e.TryGetProperty("oneToBattlefield", out var otb) ? ParseFilter(otb, ControllerFilter.Any) : null,
            OneToBattlefieldIf = e.TryGetProperty("oneToBattlefieldIf", out var otbi) ? ParseCondition(otbi) : null,
            AlsoSameName = Flag("alsoSameName"),
        };
        if (Value("tap") is { } tap) return new TapIt(tap);
        if (Value("untap") is { } untap) return new UntapIt(untap);
        if (Flag("counterAllOfOpponents")) return new CounterAllOfOpponents { SpellsOnly = Flag("spellsOnly") };
        if (e.TryGetProperty("champion", out var championFilter)) return new Champion(ParseFilter(championFilter, ControllerFilter.You));
        if (Flag("revealNonlandExileOnePerColor")) return new RevealNonlandExileOnePerColor();
        if (Str("exileWithCounterWhenResolves") is { } ewk) return new ExileWithCounterWhenResolves(ParseCounterKind(ewk));
        if (e.TryGetProperty("revealFromHandYouChooseExile", out _)) return new RevealFromHandYouChooseExile(Qty("revealFromHandYouChooseExile"), Subj("who", "target"));
        if (Flag("sacrificeNotSharingTypeWithChosen")) return new SacrificeNotSharingTypeWithChosen();
        if (Value("counter") is { } counter)
            return new CounterSpell(counter)
            {
                UnlessPays = e.TryGetProperty("unlessPays", out var up) && up.ValueKind == JsonValueKind.String && up.GetString()!.StartsWith('{') ? ManaCost.Parse(up.GetString()!) : null,
                UnlessPaysGeneric = e.TryGetProperty("unlessPays", out var upq) && !(upq.ValueKind == JsonValueKind.String && upq.GetString()!.StartsWith('{')) ? ParseQuantity(upq) : null,
                ExileIfCountered = Flag("exileIfCountered"),
                BattlefieldInsteadIf = e.TryGetProperty("battlefieldInsteadIf", out var cbif) ? ParseFilter(cbif, ControllerFilter.Any) : null,
                ExilePermanentPlayable = Flag("exilePermanentPlayable"),
                AbilitySourceLosesAbilities = Flag("sourceLosesAbilities"),
                IfPaid = e.TryGetProperty("ifPaid", out var cip) ? EffectList(cip) : null,
                ExilePlayable = Flag("exilePlayable"),
                ToHandIfCountered = Flag("toHandIfCountered"),
                TopOrBottomIfCountered = Flag("topOrBottomIfCountered"),
                TopIfCountered = Flag("topIfCountered"),
            };
        if (Flag("attachToRandomOtherOpponent")) return new AttachToRandomOtherOpponent();
        if (Value("attach") is { } attach) return e.TryGetProperty("to", out var attachTo) ? new Attach(attach, ParseSubject(attachTo)) : new AttachSelf(attach) { Reconfigure = Flag("reconfigure") };
        if (Value("reanimate") is { } reanimate) return ParseEntering(e, reanimate);
        if (Value("toGraveyard") is { } toGraveyard) return new PutIntoGraveyard(toGraveyard);
        if (e.TryGetProperty("lifeBecomes", out _)) return new LifeTotalBecomes(Qty("lifeBecomes"), Subj("who", "you"));
        if (Value("toLibrary") is { } toLibrary)
            return new PutIntoLibrary(toLibrary, Flag("bottom")) { Top = Flag("top"), Position = e.TryGetProperty("position", out var pos) && pos.ValueKind == JsonValueKind.Number ? pos.GetInt32() : 0,
                PositionFrom = pos.ValueKind == JsonValueKind.Object ? ParseQuantity(pos) : null, OrBottom = Flag("orBottom") };
        if (e.TryGetProperty("counterChoice", out var cch))
            return new AddChosenCounter(cch.EnumerateArray().Select(k => ParseCounterKind(k.GetString())).ToList(), Subj("what", "self"));
        if (Value("countersOfTriggeredKinds") is { } coktk) return new AddCountersOfTriggeredKinds(coktk) { SameNumber = Flag("sameNumber") };
        if (e.TryGetProperty("chooseEffect", out var cho))
            return new ChooseOneEffect(cho.EnumerateArray().Select(o => new EffectChoice(Text(o), Effects(o))).ToList())
                { UpTo = e.TryGetProperty("upTo", out var chu) ? ParseQuantity(chu) : null, AtRandom = Flag("atRandom") };
        if (Value("gainControl") is { } gain)
            return new GainControl(gain, Flag("untilEndOfTurn"), e.TryGetProperty("to", out var gto) ? ParseSubject(gto) : null) { WhileYouControlSource = Flag("whileYouControl"), WhileSourceRemains = Flag("whileSource") || Flag("whileSourceTapped"), WhileSourceTapped = Flag("whileSourceTapped"), UntilEndOfYourNextTurn = Flag("untilEndOfYourNextTurn"), WhileTriggeredPlayerIsMonarch = Flag("whileTriggeredPlayerIsMonarch"), WhileCounter = Str("whileCounter") is { } gwc ? ParseCounterKind(gwc) : null, WhileTriggeringAttachmentAttached = Flag("whileAttachmentAttached") };
        if (Str("mayPay") is { } payPrompt)
            return new MayPay(payPrompt, e.TryGetProperty("mana", out var pm) ? ManaCost.Parse(pm.GetString()!) : null,
                e.TryGetProperty("cost", out var pc) ? ParseExtraCost(pc) : null, Effects(e))
            {
                Options = e.TryGetProperty("options", out var mpo)
                    ? mpo.EnumerateArray().Select(o => new CostOption(o.TryGetProperty("mana", out var om) ? ManaCost.Parse(om.GetString()!) : null,
                        o.TryGetProperty("cost", out var oc) ? ParseExtraCost(oc) : null)).ToList()
                    : null,
                Else = e.TryGetProperty("else", out var mpe) ? EffectList(mpe) : null,
                LifeFrom = e.TryGetProperty("lifeFrom", out var mplf) ? ParseQuantity(mplf) : null,
                EnergyFrom = e.TryGetProperty("energyFrom", out var mpef) ? ParseQuantity(mpef) : null,
                OncePerTurn = Flag("oncePerTurn"),
                PayZero = Flag("payZero"),
                Must = Flag("must"),
                ManaTimes = e.TryGetProperty("manaTimes", out var mpmt) ? ParseQuantity(mpmt) : null,
                Who = Value("who"),
            };
        if (e.TryGetProperty("revealTop", out var rvt))
            return new RevealTop(ParseFilter(rvt, ControllerFilter.Any), Flag("optional"), Effects(e)) { Else = e.TryGetProperty("else", out var rvte) ? EffectList(rvte) : null, LookFirst = Flag("lookFirst"), RevealAny = Flag("revealAny") };
        if (Flag("damageCantBePrevented") && !e.TryGetProperty("extraTurn", out _)) return new DamageCantBePreventedThisTurn();
        if (Flag("playersCantGainLifeThisTurn")) return new PlayersCantGainLifeThisTurn();
        if (Flag("opponentsCantGainLifeThisTurn")) return new PlayersCantGainLifeThisTurn { OpponentsOnly = true };
        if (Flag("permanentsEnterTappedThisTurn")) return new PermanentsEnterTappedThisTurn();
        if (Value("exileTopLandOrCastFree") is { } omenWho) return new ExileTopLandOrCastFree(omenWho);
        if (Flag("restartGame")) return new RestartGame(e.TryGetProperty("keepExiledWithSource", out var rgk) ? ParseFilter(rgk, ControllerFilter.Any) : null);
        if (Flag("lookAtFaceDownThisTurn")) return new LookAtFaceDownThisTurn();
        if (Value("lookAtFaceDown") is { } lafd) return new LookAtFaceDown(lafd);
        if (Value("ungoad") is { } ungoad) return new Ungoad(ungoad);
        if (e.TryGetProperty("eachPlayerMayPutCounters", out _)) return new EachPlayerMayPutCounters(Int("eachPlayerMayPutCounters")) { GoadThem = Flag("goadThem"), CantAttackYou = Flag("cantAttackYou") };
        if (Value("turnFaceUpElseExileCast") is { } tfuec) return new TurnFaceUpElseExileCast(tfuec);
        if (e.TryGetProperty("putOneExiledOntoBattlefield", out var poeb)) return new PutOneExiledOntoBattlefield(ParseFilter(poeb, ControllerFilter.Any)) { All = Flag("all") };
        if (Flag("chooseUnchosenNameCreateCopy")) return new ChooseUnchosenNameCreateCopy();
        if (Value("stealCopyRetargetAtRandom") is { } scra) return new StealCopyRetargetAtRandom(scra);
        if (Value("chooseAmong") is { } chooseAmong)
            return new ChooseAmong(chooseAmong, Qty("upTo")) { Filter = e.TryGetProperty("filter", out var caf) ? ParseFilter(caf, ControllerFilter.Any) : null, Required = Flag("required") };
        if (Value("gainControlOfSpell") is { } gcos) return new GainControlOfSpell(gcos) { InExchangeFor = Value("inExchangeFor") };
        if (e.TryGetProperty("simultaneously", out var sim)) return new Simultaneously(sim.EnumerateArray().Select(ParseEffect).ToList());
        if (Value("suspect") is { } suspect) return new Suspect(suspect);
        if (Value("unsuspect") is { } unsuspect) return new Suspect(unsuspect, No: true);
        if (e.TryGetProperty("cloak", out _)) return new Cloak(Subj("who", "you"), Int("cloak")) { FromLibraryOf = Value("of"), FromHand = Str("from") == "hand" };
        if (Value("cloakCards") is { } cloakCards) return new CloakCards(cloakCards);
        if (Value("manifestCards") is { } manifestCards) return new ManifestCards(manifestCards);
        if (e.TryGetProperty("manifestOneOfTop", out _)) return new ManifestOneOfTop(Int("manifestOneOfTop"));
        if (Value("turnFaceDown") is { } turnDown) return new TurnFaceDown(turnDown);
        if (Value("goad") is { } goad) return new Goad(goad) { ForRestOfGame = Bool(e, "forRestOfGame"), WhileSource = Flag("whileSource") || Flag("whileYouControlSource"), WhileYouControlSource = Flag("whileYouControlSource") };
        if (Value("restrict") is { } restrict)
            return new LingeringRestrict(restrict) { Goad = Flag("goad"), CantAttackYou = Flag("cantAttackYou"), CantBlockYourCreatures = Flag("cantBlockYourCreatures"),
                WhileCounter = Str("whileCounter") is { } rwc ? ParseCounterKind(rwc) : null };
        if (Value("eachToADifferentOpponent") is { } toOpponents) return new EachToADifferentOpponent(toOpponents);
        if (Value("protectionFromChosenType") is { } pfct) return new ProtectionFromChosenType(pfct);
        if (Value("protectionFromColorsOf") is { } pfco) return new ProtectionFromColorsOf(pfco, Subj("what", "self"));
        if (Flag("exileSpellWithThisAsItResolves")) return new MayExileTriggeredSpellWithSource { Mandatory = true };
        if (Value("exileHand") is { } exh) return new ExileHand(exh) { FaceDown = Flag("faceDown"), Linked = Flag("linked") };
        if (Value("turnExiledFaceUp") is { } tefu) return new TurnExiledFaceUp(tefu);
        if (Value("grantJumpStart") is { } gjs) return new GrantJumpStart(gjs);
        if (e.TryGetProperty("whenLeaves", out var wlv))
            return new WhenLeaves(ParseSubject(wlv), EffectList(e.GetProperty("effects")), e.TryGetProperty("text", out var wlt) ? wlt.GetString()! : "When it leaves the battlefield")
                { CarryExiled = Flag("carryExiled"), CarryExiledForCost = Flag("carryExiledForCost") };
        if (e.TryGetProperty("exileHandDownTo", out _)) return new ExileHandDownTo(Int("exileHandDownTo"), Subj("who", "you"));
        if (e.TryGetProperty("returnFromGraveyard", out var rfg))
            return new ReturnFromGraveyard(ParseFilter(rfg, ControllerFilter.Any), e.TryGetProperty("count", out var rc) && rc.ValueKind == JsonValueKind.Number ? rc.GetInt32() : 1,
                Str("to") == "battlefield" ? Engine.State.Zone.Battlefield : Engine.State.Zone.Hand, Flag("upTo"))
            {
                CountFrom = e.TryGetProperty("count", out var rcq) && rcq.ValueKind != JsonValueKind.Number ? ParseQuantity(rcq) : null,
                EnterCounters = e.TryGetProperty("counters", out var rgec) ? ParseQuantity(rgec) : null,
                ExcludeSacrificed = Flag("excludeSacrificed"),
                Tapped = Flag("tapped"),
                DifferentManaValues = Flag("differentManaValues"),
                AnyGraveyard = Flag("anyGraveyard"),
                EntersWithCounter = Str("withCounter") is { } rwc ? ParseCounterKind(rwc) : null,
                AmongDestroyed = Flag("amongDestroyed"),
                DifferentNames = Flag("differentNames"),
                TotalManaValueAtMost = e.TryGetProperty("totalManaValueAtMost", out var rtm) ? rtm.GetInt32() : null,
            };
        if (Value("discardHand") is { } dh) return new DiscardHand(dh) { Filter = e.TryGetProperty("filter", out var dhf) ? ParseFilter(dhf, ControllerFilter.Any) : null };
        if (Flag("chooseNewTargetsForOthers")) return new ChooseNewTargetsForOthers();
        if (e.TryGetProperty("lookAtTopRoutes", out var ltr))
            return new LookAtTopRoutes(ltr.EnumerateArray().Select(r => new TopRoute(ParseFilter(r.GetProperty("filter"), ControllerFilter.Any),
                    r.GetProperty("to").GetString() switch { "battlefield" => Engine.State.Zone.Battlefield, "hand" => Engine.State.Zone.Hand, "graveyard" => Engine.State.Zone.Graveyard,
                        var bad => throw new FormatException($"Unknown route '{bad}'.") },
                    r.TryGetProperty("reveal", out var rr) && rr.GetBoolean())).ToList(),
                Str("otherwise") == "graveyard" ? Engine.State.Zone.Graveyard : null);
        if (Flag("opponentsRevealUntilCreatureAssimilateOne")) return new OpponentsRevealUntilCreatureAssimilateOne();
        if (Value("assimilate") is { } asm)
            return new Assimilate(asm) { ChooseOne = Flag("chooseOne"), IfCant = e.TryGetProperty("ifCant", out var aic) ? EffectList(aic) : null };
        if (e.TryGetProperty("searchLibraryTakeOnto", out var slto)) return new SearchLibraryTakeOnto(Subj("whose", "target"), ParseFilter(slto, ControllerFilter.Any)) { ExilePlayableThisTurn = Flag("exilePlayable"), ExileFaceDownPlayable = Flag("exileFaceDownPlayable"), Count = e.TryGetProperty("count", out var sltc) ? sltc.GetInt32() : 1, ToGraveyard = Str("to") == "graveyard", ToExile = Str("to") == "exile", Exactly = Flag("exactly") };
        if (Value("changeTarget") is { } ctg) return new ChangeTarget(ctg) { ToSource = Str("to") == "self", ToAttached = Str("to") == "attached", AllTargets = Flag("allTargets"), Must = Flag("must") };
        if (Value("destroySameName") is { } dsn) return new DestroySameName(dsn);
        if (e.TryGetProperty("distributeCounters", out var dcq))
            return new DistributeCounters(dcq.ValueKind == JsonValueKind.Number ? dcq.GetInt32() : 0)
            {
                TotalFrom = dcq.ValueKind == JsonValueKind.Number ? null : ParseQuantity(dcq),
                LeadingTargets = e.TryGetProperty("leadingTargets", out var dclt) ? dclt.GetInt32() : 0,
                Kind = ParseCounterKind(Str("kind")),
            };
        if (e.TryGetProperty("revealUntilPerDestroyed", out var rupd))
            return new RevealUntilPerDestroyed(ParseFilter(rupd, ControllerFilter.Any));
        if (e.TryGetProperty("revealUntil", out var ru))
            return new RevealUntil(ParseFilter(ru, ControllerFilter.Any), Str("to") switch { "library" => Engine.State.Zone.Library, "battlefield" => Engine.State.Zone.Battlefield, "graveyard" => Engine.State.Zone.Graveyard, "exile" => Engine.State.Zone.Exile, _ => Engine.State.Zone.Hand })
            {
                ManaValue = e.TryGetProperty("manaValue", out var rumv) ? ParseQuantity(rumv) : null,
                BattlefieldIf = e.TryGetProperty("battlefieldIf", out var bif) ? ParseFilter(bif, ControllerFilter.Any) : null,
                MayBattlefield = Flag("mayBattlefield"),
                HitStaysExiled = Flag("hitStaysExiled"),
                CastThisTurn = Flag("castThisTurn") || Flag("foundOnly"),
                FoundOnly = Flag("foundOnly"),
                CountFrom = e.TryGetProperty("count", out var ruc) ? ParseQuantity(ruc) : null,
                AnyNumber = Flag("anyNumber"),
                Tapped = Flag("tapped") || Flag("attacking"),
                Attacking = Flag("attacking"),
                RestToGraveyard = Str("rest") == "graveyard",
                RestToHand = Str("rest") == "hand",
                RestShuffled = Str("rest") == "shuffle",
                RestBottomAnyOrder = Str("rest") == "bottomAnyOrder",
                RevealerPuts = Flag("revealerPuts"),
                From = e.TryGetProperty("from", out var ruf) ? ParseSubject(ruf) : null,
                CastFree = Flag("castFree"),
                CastByDiscarding = Flag("castByDiscarding"),
                CastForEnergy = Flag("castForEnergy"),
                CastForLife = Flag("castForLife"),
                RestStaysExiled = Str("rest") == "exile",
                CreatureHasteAndSacrifice = Flag("creatureHasteAndSacrifice"),
                AttachTo = e.TryGetProperty("attachTo", out var ruat) ? ParseSubject(ruat) : null,
                SharesCreatureTypeWith = e.TryGetProperty("sharesCreatureTypeWith", out var rusw) ? ParseSubject(rusw) : null,
            };
        if (Value("unless") is { } unlessWho)
            return new Unless(unlessWho, e.GetProperty("options").EnumerateArray().Select(ParseExtraCost).ToList(), EffectList(e.GetProperty("otherwise"))) { Must = Flag("must"), NotTheTarget = Flag("notTheTarget") };
        if (e.TryGetProperty("opponentMaySacrifice", out var oms)) return new OpponentMaySacrifice(ParseFilter(oms, ControllerFilter.Any), Effects(e)) { Otherwise = e.TryGetProperty("otherwise", out var omso) ? EffectList(omso) : Array.Empty<Effect>() };
        if (e.TryGetProperty("piles", out _)) return new Piles(e.GetProperty("piles").ValueKind == JsonValueKind.Number ? Int("piles") : 0) { CountFrom = e.GetProperty("piles").ValueKind == JsonValueKind.Number ? null : ParseQuantity(e.GetProperty("piles")), Separator = e.TryGetProperty("separator", out var plsp) ? ParseSubject(plsp) : null, OpponentSeparates = Flag("opponentSeparates"), Revealed = Flag("revealed"), RestOnBottom = Flag("restOnBottom") };
        if (Flag("winGame")) return new WinGame();
        if (e.TryGetProperty("untapUpTo", out _))
            return new UntapUpTo(e.GetProperty("untapUpTo").ValueKind == JsonValueKind.Number ? Int("untapUpTo") : 0, e.TryGetProperty("filter", out var uf) ? ParseFilter(uf) : new ObjectFilter(CardType.Land))
                { CountFrom = e.GetProperty("untapUpTo").ValueKind != JsonValueKind.Number ? ParseQuantity(e.GetProperty("untapUpTo")) : null };
        if (e.TryGetProperty("poison", out _)) return new AddPoison(Int("poison"), Subj("who", "triggeredPlayer")) { UpTo = e.TryGetProperty("upTo", out var pup) ? pup.GetInt32() : 0 };
        if (Flag("endTurn")) return new EndTheTurn();
        if (Flag("endCombatPhase")) return new EndTheCombatPhase();
        if (Flag("shareCombatKeywords")) return new ShareCombatKeywordsAmongYourCreatures();
        if (Flag("extraTurn")) return new ExtraTurn(Subj("who", "you")) 
        {
            NoPowerUp = Flag("noPowerUp"),
            DamageCantBePrevented = Flag("damageCantBePrevented"),
            AtItsEndStep = e.TryGetProperty("atItsEndStep", out var aies) ? new TriggeredAbility { Trigger = TriggerEvent.NextUpkeep, Effects = Effects(aies), Text = Text(aies) } : null,
        };
        if (Flag("additionalCombat")) return new AdditionalCombat(Flag("untapCreatures"))
        {
            OnlyAttackers = e.TryGetProperty("onlyAttackers", out var aoa) ? ParseFilter(aoa, ControllerFilter.Any) : null,
        };
        if (Flag("additionalCombatAfterThisMain"))
            return new AdditionalCombatAfterThisMain(e.TryGetProperty("atItsBeginning", out var aib) ? Effects(aib) : null,
                e.TryGetProperty("atItsBeginning", out var aibt) ? Text(aibt) : "");
        if (Flag("additionalCombatAfterSecondMain"))
            return new AdditionalCombatAfterSecondMain(e.TryGetProperty("atItsBeginning", out var asb) ? Effects(asb) : null,
                e.TryGetProperty("atItsBeginning", out var asbt) ? Text(asbt) : "");
        if (Flag("additionalCombatAndMain")) return new AdditionalCombat(false) { AfterThisMainWithMain = true };
        if (Value("copySpell") is { } copySpell)
            return new CopySpell(copySpell, e.TryGetProperty("count", out var csc) ? ParseQuantity(csc) : 1) {
                SetPower = e.TryGetProperty("setPower", out var cssp) ? cssp.GetInt32() : null, SetToughness = e.TryGetProperty("setToughness", out var csst) ? csst.GetInt32() : null,
                AddSubtypes = e.TryGetProperty("addSubtypes", out var csas) ? csas.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
                NotLegendary = Flag("notLegendary"), EachOtherPlayer = Flag("eachOtherPlayer"), Optional = Flag("optional"), CounteredThisWay = Flag("counteredThisWay"),
                GainsHasteAndSacrifice = Flag("gainsHasteAndSacrifice"), GainsHaste = Flag("gainsHaste"), By = Value("by"),
                SpellsGain = e.TryGetProperty("spellsGain", out var csg) ? csg.EnumerateArray().Select(k => ParseKeyword(k.GetString()!)).ToList() : null,
            };
        if (e.TryGetProperty("opponentsMaySacrificeSharingType", out var omst))
            return new OpponentsMaySacrificeSharingType(omst.TryGetProperty("loseLife", out var oml) ? oml.GetInt32() : 0, omst.TryGetProperty("draw", out var omd) ? omd.GetInt32() : 0);
        if (e.TryGetProperty("addManaAnyColor", out var amac))
            return new AddManaOfAnyColor(amac.ValueKind == JsonValueKind.Number ? amac.GetInt32() : 1)
            {
                CountFrom = amac.ValueKind == JsonValueKind.Number ? null : ParseQuantity(amac),
                Who = e.TryGetProperty("who", out var amw) ? ParseSubject(amw) : null,
                CommanderIdentity = Flag("commanderIdentity"),
                EachSeparately = Flag("eachSeparately") || Flag("differentColors"),
                DifferentColors = Flag("differentColors"),
                Rider = Str("rider") is { } amr ? Enum.Parse<ManaRider>(amr, ignoreCase: true) : ManaRider.None,
                SourceBecomesThatColor = Flag("sourceBecomesThatColor"),
                DevotionToThatColor = Flag("devotionToThatColor"),
                UntilEndOfTurn = Flag("untilEndOfTurn"),
                OnlyFor = e.TryGetProperty("onlyFor", out var amof) ? ParseFilter(amof, ControllerFilter.You) : null,
            };
        if (e.TryGetProperty("incubate", out _)) return new Incubate(Qty("incubate"));
        if (e.TryGetProperty("putExiledWithThisIntoGraveyard", out _))
            return new PutExiledWithThisIntoGraveyard(EffectList(e.GetProperty("ifLand")), EffectList(e.GetProperty("ifNonland")));
        if (Flag("returnExiledWithThis")) return new ReturnExiledWithThis { Keywords = e.TryGetProperty("keywords", out var rewk) ? rewk.EnumerateArray().Select(k => ParseKeyword(k.GetString()!)).ToList() : Array.Empty<Keyword>(), Count = e.TryGetProperty("count", out var rewc) ? rewc.GetInt32() : 0, ToBattlefield = Str("to") == "battlefield",
            UnderYourControl = Flag("underYourControl"), Filter = e.TryGetProperty("filter", out var rewf) ? ParseFilter(rewf, ControllerFilter.Any) : null };
        if (e.TryGetProperty("searchExileWithThis", out var sew))
            return new SearchAndExileWithThis(ParseFilter(sew, ControllerFilter.Any)) { Count = e.TryGetProperty("count", out var sewc) ? sewc.GetInt32() : 1, DifferentNames = Flag("differentNames") };
        if (e.TryGetProperty("eachExilesTopPlayableUntilYourNextTurn", out var eetp)) return new EachExilesTopPlayableUntilYourNextTurn(eetp.GetInt32());
        if (e.TryGetProperty("putRandomExiledWithThis", out var prew))
            return new PutRandomExiledWithThisOntoBattlefield(prew.ValueKind == JsonValueKind.Object && prew.TryGetProperty("tapped", out var prewt) && prewt.GetBoolean())
            {
                ToHand = prew.ValueKind == JsonValueKind.Object && prew.TryGetProperty("toHand", out var prewh) && prewh.GetBoolean(),
            };
        if (Value("plot") is { } plotWhat) return new BecomePlotted(plotWhat);
        if (Flag("copyExiledWhileAttached")) return new CopyExiledWhileAttached();
        if (e.TryGetProperty("noncombatDamagePlusThisTurn", out var ndpt)) return new NoncombatDamageBonusThisTurn(ParseQuantity(ndpt));
        if (Flag("yourCreatureCountersPlusOneThisTurn")) return new YourCreatureCountersPlusOneThisTurn();
        if (Flag("yourCountersPlusOneThisTurn")) return new YourCreatureCountersPlusOneThisTurn { AnyKindAnyPermanent = true };
        if (Value("putExiledIntoGraveyard") is { } peg) return new PutExiledCardIntoGraveyard(peg) { Filter = e.TryGetProperty("filter", out var pegf) ? ParseFilter(pegf, ControllerFilter.Any) : null };
        if (Value("plotOnResolution") is { } plotRes) return new PlotOnResolution(plotRes);
        if (Value("exileSpell") is { } exSpell)
            return new ExileSpell(exSpell) { Plot = Flag("plotted"), Linked = Flag("linked"), DelayCounters = e.TryGetProperty("delayCounters", out var exd) ? ParseQuantity(exd) : null };
        if (Value("grantEmbalm") is { } gem) return new GrantEmbalm(gem);
        if (Value("grantFlashback") is { } gfb) return new GrantFlashback(gfb) { Cost = Str("cost") is { } gfc ? ManaCost.Parse(gfc) : null };
        if (e.TryGetProperty("grantFlashbackEach", out var gfe)) return new GrantFlashback(Subject.Self) { EachInYourGraveyard = ParseFilter(gfe, ControllerFilter.Any) };
        if (e.TryGetProperty("castFromGraveyardThisTurnEach", out var cfge))
            return new PlayableFromGraveyardThisTurn(Subject.Self) { EachInYourGraveyard = ParseFilter(cfge, ControllerFilter.Any) };
        if (Value("castFromGraveyardThisTurn") is { } cfg) return new PlayableFromGraveyardThisTurn(cfg) { EntersTapped = Flag("entersTapped"), ExileInstead = Flag("exileInstead"), OneOnly = Flag("oneOnly") };
        if (Value("become") is { } become)
            return new Become(become,
                e.TryGetProperty("power", out var bp) ? bp.GetInt32() : null,
                e.TryGetProperty("toughness", out var bt) ? bt.GetInt32() : null,
                e.TryGetProperty("addTypes", out var bat) ? ParseTypes(bat) : 0,
                e.TryGetProperty("addSubtypes", out var bas) ? bas.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
                ParseKeywords(e),
                e.TryGetProperty("abilities", out var bab) ? Parse("{\"abilities\":" + bab.GetRawText() + "}").Abilities : null,
                Flag("permanent"))
            {
                SetSubtypes = e.TryGetProperty("setSubtypes", out var bss) ? bss.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
                SetColors = e.TryGetProperty("setColors", out var bsc) ? bsc.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
                AddColors = e.TryGetProperty("addColors", out var bac) ? bac.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
                PowerFrom = e.TryGetProperty("powerFrom", out var bpf) ? ParseQuantity(bpf) : null,
                SetName = e.TryGetProperty("setName", out var bsn) ? bsn.GetString() : null,
                AddSupertypes = e.TryGetProperty("addSupertypes", out var bsup) ? bsup.EnumerateArray().Aggregate((Supertype)0, (acc, x) => acc | Enum.Parse<Supertype>(x.GetString()!, ignoreCase: true)) : 0,
                ToughnessFrom = e.TryGetProperty("toughnessFrom", out var btf) ? ParseQuantity(btf) : null,
                Continuous = Flag("continuous"),
                WhileSourceRemains = Flag("whileSource"),
                WhileYouControlSource = Flag("whileYouControlSource"),
                WhileSourceTapped = Flag("whileSourceTapped"),
                LosesAbilities = Flag("loseAbilities"),
                EveryCreatureType = Flag("everyCreatureType"),
                SetTypes = e.TryGetProperty("setTypes", out var bst) ? ParseTypes(bst) : null,
                WhileCounter = Str("whileCounter") is { } bwc ? ParseCounterKind(bwc) : null,
                UntilYourNextTurn = Flag("untilYourNextTurn"),
                UntilEndOfYourNextTurn = Flag("untilEndOfYourNextTurn"),
                PowerOnlyIfCreature = Flag("statsIfCreature"),
                LosesLandTypes = Flag("loseLandTypes"),
                SetLandType = Str("setLandType"),
                LosesCreatureTypes = Flag("loseCreatureTypes"),
                SetChosenColor = Flag("setChosenColor"),
                GrantsWard = Str("ward") is { } bwd ? ManaCost.Parse(bwd) : null,
                GrantsMana = Str("grantsMana") is { } bgm ? ParseManaTypes(bgm) : null,
                GrantsReplaces = e.TryGetProperty("grantsReplaces", out var bgr)
                    ? bgr.EnumerateArray().Aggregate(Replacements.None, (acc, x) => acc | Enum.Parse<Replacements>(x.GetString()!)) : Replacements.None,
            };
        if (Str("mayPayX") is { } payX) return new MayPayX(payX, Effects(e)) { Max = e.TryGetProperty("max", out var mpxm) ? ParseQuantity(mpxm) : null, ManaType = e.TryGetProperty("manaType", out var mpxt) ? ParseManaTypes(mpxt.GetString()!).Single() : null,
            EachTime = e.TryGetProperty("eachTime", out var mpxe) ? ManaCost.Parse(mpxe.GetString()!) : null,
            Plus = e.TryGetProperty("plus", out var mpxp) ? ManaCost.Parse(mpxp.GetString()!) : null, Energy = Flag("energy"), EvenZero = Flag("evenZero") };
        if (Flag("noMaxHandSize")) return new NoMaximumHandSizeForever { UntilYourNextTurn = Flag("untilYourNextTurn") };
        if (Flag("ignoreHexproof")) return new IgnoreHexproofThisTurn();
        if (Value("gainHexproof") is { } ghp) return new PlayersGainHexproof(ghp) { UntilYourNextTurn = Flag("untilYourNextTurn") };
        if (Value("gainShroud") is { } gsh) return new PlayersGainHexproof(gsh) { Shroud = true };
        if (e.TryGetProperty("searchAndCastFree", out var sacf)) return new SearchAndCastFree(ParseFilter(sacf, ControllerFilter.Any));
        if (e.TryGetProperty("searchDifferentNamesOpponentPicks", out var sdn))
            return new SearchDifferentNamesOpponentPicks(sdn.GetInt32(), e.TryGetProperty("picks", out var sdnp) ? sdnp.GetInt32() : 2, e.TryGetProperty("chooser", out var sdnc) ? ParseSubject(sdnc) : new Subject(SubjectKind.Target)) { Exactly = Flag("exactly"), ChosenToHand = Flag("chosenToHand"), Filter = e.TryGetProperty("filter", out var sdnf) ? ParseFilter(sdnf, ControllerFilter.Any) : null };
        if (e.TryGetProperty("castFoundFreeElseToHand", out var cffh))
            return new CastFoundFreeElseToHand(ParseFilter(cffh, ControllerFilter.Any), e.TryGetProperty("castIf", out var cfhi) ? ParseCondition(cfhi) : null);
        if (Flag("castExiledThisWay")) return new CastExiledThisWay { Found = Flag("found"), FreeThisTurn = Flag("freeThisTurn"), PlayUntilEndOfNextTurn = Flag("untilEndOfNextTurn") };
        if (e.TryGetProperty("exileYouControl", out var eyc))
            return new PlayerExilesPermanents(Qty("exileYouControl"), e.TryGetProperty("filter", out var eycf) ? ParseFilter(eycf, ControllerFilter.Any) : new ObjectFilter(), Subj("who", "you"));
        if (Value("topCardToHand") is { } tch) return new TopCardToHand(tch);
        if (e.TryGetProperty("revealExileOnePerType", out _))
            return new RevealExileOnePerType(Qty("revealExileOnePerType"), e.TryGetProperty("castIfAtLeast", out var rxc) ? rxc.GetInt32() : 4);
        if (e.TryGetProperty("damageEachPlayerPer", out var dep)) return new DamageEachPlayerByCount(ParseFilter(dep, ControllerFilter.Any));
        if (e.TryGetProperty("exileFromOwnHand", out _))
            return new ExileFromOwnHand(Qty("exileFromOwnHand"), Subj("who", "you"))
            { Filter = e.TryGetProperty("filter", out var efhf) ? ParseFilter(efhf, ControllerFilter.Any) : null, UpTo = Flag("upTo"), Linked = Flag("linked"), FaceDown = Flag("faceDown") };
        if (e.TryGetProperty("mayCastFromGraveyard", out var mcg))
            return new MayCastFromGraveyardThisTurn(ParseFilter(mcg, ControllerFilter.Any))
            { Extra = e.TryGetProperty("cost", out var mcgc) ? ParseExtraCost(mcgc) : null, Finality = Flag("finality"),
              AddSubtypes = e.TryGetProperty("addSubtypes", out var mcgs) ? mcgs.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
              OneSpell = Flag("oneSpell") };
        if (e.TryGetProperty("mayCastFromGraveyardOf", out var mcgo))
            return new MayCastFromPlayersGraveyardThisTurn(ParseSubject(mcgo), ParseFilter(e.GetProperty("filter"), ControllerFilter.Any)) { AnyColor = Flag("anyColorMana") };
        if (e.TryGetProperty("counterTriggeringUnlessCost", out var ctuc)) return new CounterTriggeringUnlessPays(ManaCost.Zero) { Extra = ParseExtraCost(ctuc) };
        if (Str("counterTriggeringUnlessPays") is { } ctup) return new CounterTriggeringUnlessPays(ManaCost.Parse(ctup));
        if (Flag("counterTriggering")) return new CounterTriggering();
        if (Flag("copyNextInstantOrSorcery"))
            return new CopyNextInstantOrSorcery
            {
                Copies = e.TryGetProperty("copies", out var cnc) && cnc.ValueKind == JsonValueKind.Number ? cnc.GetInt32() : 1,
                EachThisTurn = Flag("eachThisTurn"),
                MaxManaValue = e.TryGetProperty("maxManaValue", out var cnmv) ? cnmv.GetInt32() : null,
                PerCommanderCast = e.TryGetProperty("copies", out var cnp) && cnp.ValueKind == JsonValueKind.String && cnp.GetString() == "commanderCasts",
            };
        if (Flag("copyNextSpell")) return new CopyNextInstantOrSorcery { Copies = e.TryGetProperty("copies", out var cns) ? cns.GetInt32() : 1, AnySpell = true };
        if (Flag("castFromLibraryTopsFree")) return new CastFromEachLibraryTopFree();
        if (Str("returnNextEndStepOneFewer") is { } rnk) return new ReturnAtNextEndStepWithOneFewer(ParseCounterKind(rnk));
        if (Flag("destroyManaValueXDamaged")) return new DestroyManaValueXOfDamagedPlayers();
        if (Str("addManaUntilEndOfTurn") is { } amu)
            return new AddManaUntilEndOfTurn(ManaCost.Parse(amu).Pips) { Times = e.TryGetProperty("times", out var amt) ? ParseQuantity(amt) : null };
        if (Str("emblem") is { } emblemName) return new CreateEmblem(emblemName, Parse(e.GetRawText()).Abilities)
        {
            Replaces = Parse(e.GetRawText()).Replaces,
            EmblemText = Str("emblemText"),
            GrantsRetraceInGraveyard = e.TryGetProperty("grantsRetraceInGraveyard", out var emblemRetrace) ? ParseFilter(emblemRetrace, ControllerFilter.Any) : null,
            CastFromGraveyardExiling = e.TryGetProperty("castFromGraveyardExiling", out var emblemCasts) ? ParseFilter(emblemCasts, ControllerFilter.Any) : null,
            PreventAllButOneToYouAnd = e.TryGetProperty("preventAllButOneToYouAnd", out var emblemAllButOne) ? ParseFilter(emblemAllButOne, ControllerFilter.Any) : null,
            OpponentsCantCastNoncreatureSpells = Flag("opponentsCantCastNoncreatureSpells"),
            UntapsYoursAndDrawsInOpponentsTurns = Flag("untapsYoursAndDrawsInOpponentsTurns"),
            OpponentsUntapAtMost = e.TryGetProperty("opponentsUntapAtMost", out var emblemUntap) ? emblemUntap.GetInt32() : 0,
            YouCantLoseWhileControlling = e.TryGetProperty("youCantLoseWhileControlling", out var emblemKeeps) ? ParseFilter(emblemKeeps, ControllerFilter.You) : null,
            UntilEndOfTurn = Flag("untilEndOfTurn"),
            UntilYourNextTurn = Flag("untilYourNextTurn"),
            UntilEndOfYourNextTurn = Flag("untilEndOfYourNextTurn"),
            For = e.TryGetProperty("for", out var emblemFor) ? ParseSubject(emblemFor) : null,
            About = e.TryGetProperty("about", out var emblemAbout) ? ParseSubject(emblemAbout) : null,
        };
        if (e.TryGetProperty("exileTopPlayable", out var etp))
            return new ExileTopPlayable(etp.ValueKind == JsonValueKind.Number ? etp.GetInt32() : 0, !e.TryGetProperty("chooseOne", out var co) || co.GetBoolean(), Flag("untilNextTurn") || Flag("duringYourNextTurn"), Flag("free"))
            {
                CountFrom = etp.ValueKind == JsonValueKind.Number ? null : ParseQuantity(etp),
                UntilAnotherExiled = Flag("untilAnotherExiled"),
                UntilTotalManaValue = e.TryGetProperty("untilTotalManaValue", out var utmv) ? utmv.GetInt32() : 0,
                From = e.TryGetProperty("of", out var of) ? ParseSubject(of) : null,
                PayLife = Flag("payLife"),
                AnyManaType = Flag("anyMana") || Flag("anyColorMana"),
                AnyColorOnly = Flag("anyColorMana"),
                Forever = Flag("forever"), Linked = Flag("linked"),
                WhileSourceOnBattlefield = Flag("whileSourceOnBattlefield"),
                FaceDown = Flag("faceDown"),
                CastOnly = Flag("castOnly"),
                LandsOnly = Flag("landsOnly"),
                PermanentsOnly = Flag("permanentsOnly"),
                FromBottom = Flag("fromBottom"),
                ChooseOnePerOwner = e.TryGetProperty("chooseOnePerOwner", out var copo) ? ParseFilter(copo, ControllerFilter.Any) : null,
                Player = e.TryGetProperty("player", out var etpl) ? ParseSubject(etpl) : null,
                UntilYourNextEndStep = Flag("untilYourNextEndStep"),
                CastTypes = e.TryGetProperty("castTypes", out var etct) ? ParseTypes(etct) : 0,
                NotCastTypes = e.TryGetProperty("notCastTypes", out var etnct) ? ParseTypes(etnct) : 0,
                CastFilter = e.TryGetProperty("castFilter", out var etcf) ? ParseFilter(etcf, ControllerFilter.Any) : null,
                PlayableIf = e.TryGetProperty("playableIf", out var etpi) ? ParseFilter(etpi, ControllerFilter.Any) : null,
                UntilYourNextTurn = Flag("untilYourNextTurn"),
                WhileYouControlSource = Flag("whileYouControlSource"),
                OnceEachTurnThisTurn = Flag("onceEachTurnThisTurn"),
                OneOfThemThisTurn = Flag("oneOfThemThisTurn") || Flag("oneOfThem"), WithExiled = Flag("withExiled"),
                PlayLimit = e.TryGetProperty("playLimit", out var etpl2) ? etpl2.GetInt32() : 0,
                DuringYourNextTurn = Flag("duringYourNextTurn"),
                MaxManaValue = e.TryGetProperty("maxManaValue", out var etmv) ? ParseQuantity(etmv) : null,
                DamagePerStillExiled = e.TryGetProperty("damagePerStillExiled", out var dpse) ? dpse.GetInt32() : 0,
                While = e.TryGetProperty("while", out var etw) ? ParseCondition(etw) : null,
                WhenPlayed = e.TryGetProperty("whenPlayed", out var whp)
                    ? new TriggeredAbility { Trigger = TriggerEvent.Reflexive, Targets = Targets(whp), Effects = Effects(whp), Text = Text(whp) }
                    : null,
            };
        if (e.TryGetProperty("divideDamage", out var ddv))
            return (ddv.ValueKind == JsonValueKind.Number ? new DealDamageDivided(ddv.GetInt32()) : new DealDamageDivided(0) { TotalFrom = ParseQuantity(ddv) })
                with { TrailingTargets = e.TryGetProperty("notAmongLast", out var nal) ? nal.GetInt32() : 0 };
        if (Value("keepOneOfEachType") is { } keep)
            return new KeepOneOfEachType(keep)
            {
                Chooser = e.TryGetProperty("chooser", out var kch) ? ParseSubject(kch) : null,
                Kinds = e.TryGetProperty("kinds", out var kk) ? kk.EnumerateArray().Select(t => Enum.Parse<CardType>(t.GetString()!, ignoreCase: true)).ToList() : null,
                NonlandOnly = Flag("nonlandOnly"),
                DestroyRest = Flag("destroyRest"),
            };
        if (e.TryGetProperty("millUntil", out var mu)) return new MillUntil(Subj("who", "you"), ParseFilter(mu, ControllerFilter.Any)) { Count = e.TryGetProperty("count", out var muc) ? ParseQuantity(muc) : 1 };
        if (Value("exileUntilLeaves") is { } eul) return new ExileUntilSourceLeaves(eul) { Castable = Flag("castable"), AndSameNameOfItsController = e.TryGetProperty("andSameName", out var euls) ? ParseFilter(euls, ControllerFilter.Any) : null };
        if (Value("flicker") is { } flick) return new ExileAndReturnAtEndStep(flick, Flag("yours")) { ReturnCounter = Str("withCounter") is { } fwc ? ParseCounterKind(fwc) : null, CounterIfCreature = Flag("counterIfCreature"), ReturnTapped = Flag("tapped"), ReturnLandsTapped = Flag("landsTapped") };
        if (Value("copy") is { } copyOf)
            return new CreateTokenCopy(copyOf, e.TryGetProperty("count", out var cc) ? ParseQuantity(cc) : 1, Flag("haste"), Flag("sacrificeAtEndStep"))
            {
                EnterCounters = e.TryGetProperty("enterCounters", out var tcec) && tcec.ValueKind == JsonValueKind.Number ? tcec.GetInt32() : 0,
                EnterCountersFrom = tcec.ValueKind is JsonValueKind.Undefined or JsonValueKind.Number ? null : ParseQuantity(tcec),
                SacrificeAtEndOfCombat = Flag("sacrificeAtEndOfCombat"),
                AddSubtypes = e.TryGetProperty("addSubtypes", out var cas) ? cas.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
                NotLegendary = Flag("notLegendary"),
                AddLegendary = Flag("addLegendary"),
                OneOf = e.TryGetProperty("oneOf", out var oof) && oof.ValueKind is JsonValueKind.True or JsonValueKind.Object,
                OneOfFilter = e.TryGetProperty("oneOf", out var oofl) && oofl.ValueKind == JsonValueKind.Object ? ParseFilter(oofl, ControllerFilter.Any) : null,
                For = e.TryGetProperty("for", out var cfor) ? ParseSubject(cfor) : null,
                SetPower = e.TryGetProperty("setPower", out var csp) ? csp.GetInt32() : null,
                SetPowerFrom = e.TryGetProperty("setPowerFrom", out var cspf) ? ParseQuantity(cspf) : null,
                SetToughnessFrom = e.TryGetProperty("setToughnessFrom", out var cstf) ? ParseQuantity(cstf) : null,
                SetToughness = e.TryGetProperty("setToughness", out var cst) ? cst.GetInt32() : null,
                SetLoyalty = e.TryGetProperty("setLoyalty", out var cslo) ? cslo.GetInt32() : null,
                SetColors = e.TryGetProperty("setColors", out var csc2) ? csc2.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
                AddColors = e.TryGetProperty("addColors", out var cac2) ? cac2.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
                SetTypes = e.TryGetProperty("setTypes", out var csty) ? ParseTypes(csty) : null,
                SetSubtypes = e.TryGetProperty("setSubtypes", out var cssub) ? cssub.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
                AddTypes = e.TryGetProperty("addTypes", out var cadt) ? ParseTypes(cadt) : 0,
                LoseKeywords = e.TryGetProperty("loseKeywords", out var clk) ? clk.EnumerateArray().Select(x => x.GetString()!).ToList() : Array.Empty<string>(),
                AddKeywords = e.TryGetProperty("addKeywords", out var cak) ? cak.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
                AddAbilities = e.TryGetProperty("abilities", out var cab) ? Parse("{\"abilities\":" + cab.GetRawText() + "}").Abilities : null,
                Tapped = Flag("tapped"),
                Attacking = Flag("attacking"),
                AtNextEndStep = e.TryGetProperty("atNextEndStep", out var cane) ? EffectList(cane) : null,
                AtNextEndStepUnless = e.TryGetProperty("atNextEndStepUnless", out var canu) ? ParseCondition(canu) : null,
                ExileAtEndOfCombat = Flag("exileAtEndOfCombat"),
                AttackingTriggeredPlayer = Flag("attackingTriggeredPlayer"),
                GainsHaste = Flag("gainsHaste"),
                Each = Flag("each"),
                OnlyMatching = e.TryGetProperty("onlyMatching", out var com) ? ParseFilter(com, ControllerFilter.Any) : null,
                AttachTo = e.TryGetProperty("attachTo", out var tcat) ? ParseSubject(tcat) : null,
                ForItsController = Flag("forItsController"),
                SacrificeAtNextUpkeep = Flag("sacrificeAtNextUpkeep"),
                SacrificeAtYourNextEndStep = Flag("sacrificeAtYourNextEndStep"),
            };
        if (Value("sacrificeIt") is { } sacIt) return new SacrificeIt(sacIt) { By = Value("by") };
        if (Value("exileIfDies") is { } eid) return new ExileIfDiesThisTurn(eid);
        if (Flag("opponentsCreaturesExiledIfDieThisTurn")) return new OpponentsCreaturesExiledIfDieThisTurn();
        if (Flag("creaturesExiledIfDieThisTurn")) return new OpponentsCreaturesExiledIfDieThisTurn { AllCreatures = true };
        if (Flag("playFromLibraryTopThisTurn")) return new PlayFromLibraryTopThisTurn { ForLife = Flag("forLife") };
        if (Flag("keepRedManaThisTurn")) return new KeepRedManaThisTurn();
        if (Flag("eachPlayerDiscardsHandDrawsOneFewer")) return new EachPlayerDiscardsHandDrawsOneFewer();
        if (Value("skipCombatPhasesNextTurn") is { } scp) return new SkipCombatPhasesNextTurn(scp);
        if (e.TryGetProperty("chooseExiledWithThis", out _))
            return new ChooseLinkedExiledCard(e.GetProperty("chooseExiledWithThis").ValueKind == JsonValueKind.Object
                ? ParseFilter(e.GetProperty("chooseExiledWithThis"), ControllerFilter.Any) : ObjectFilter.Anything);
        if (Value("gainsRebound") is { } grb) return new GainsRebound(grb);
        if (Value("exileWhenSourceLeaves") is { } ewsl) return new ExileWhenSourceLeaves(ewsl);
        if (Value("revealRandomFromHand") is { } rrfh) return new RevealRandomFromHand(rrfh);
        if (Value("revealTopLoseOthersManaValue") is { } rtlo) return new RevealTopLoseOthersManaValue(rtlo);
        if (Flag("countersForPowerAboveBase")) return new CountersForPowerAboveBase();
        if (Value("preventCombatDamage") is { } pcd) return new PreventCombatDamageTo(pcd);
        if (e.TryGetProperty("lookAtTop", out var lat))
            return new LookAtTopTake(lat.ValueKind == JsonValueKind.Number ? lat.GetInt32() : 0, e.TryGetProperty("filter", out var lf) ? ParseFilter(lf, ControllerFilter.Any) : null,
                e.TryGetProperty("take", out var take) && take.ValueKind == JsonValueKind.Number ? take.GetInt32() : 1,
                Str("to") switch { null or "hand" => Engine.State.Zone.Hand, "battlefield" or "cloak" => Engine.State.Zone.Battlefield, "top" => Engine.State.Zone.Library, "exile" => Engine.State.Zone.Exile,
                    "graveyard" => Engine.State.Zone.Graveyard, // "you may put it into your graveyard" (not a mill)
                    var unknown => throw new FormatException($"Unknown destination '{unknown}'.") },
                Str("rest") == "graveyard")
            {
                Tapped = Flag("tapped"),
                BeforeTake = e.TryGetProperty("beforeTake", out var lbt) ? EffectList(lbt) : null,
                TakeIf = e.TryGetProperty("takeIf", out var lti) ? ParseCondition(lti) : null,
                RestShuffled = Str("rest") == "shuffle",
                RestToHand = Str("rest") == "hand",
                RestExiled = Str("rest") == "exile",
                RestOnTop = Str("rest") == "top",
                RestMayBottom = Str("rest") == "mayBottom",
                RestOrder = Flag("restAnyOrder") || Str("rest") == "bottomAnyOrder" ? RestOrder.Chosen : RestOrder.Random,
                Of = e.TryGetProperty("of", out var latOf) ? ParseSubject(latOf) : null,
                PlayableThisTurn = Flag("mayPlayThisTurn"),
                CountIsX = Flag("countIsX"),
                MaxManaValueX = Flag("maxManaValueX"),
                MaxManaValueFrom = e.TryGetProperty("maxManaValue", out var latmv) ? ParseQuantity(latmv) : null,
                Reveal = Flag("reveal"),
                RevealAll = Flag("revealAll"),
                Required = Flag("required"),
                Attacking = Flag("attacking"),
                CastTakenFree = Flag("castFree"),
                MayTransform = Flag("mayTransform"),
                LandsToBattlefieldTapped = Flag("landsToBattlefieldTapped"),
                ElseOneToHand = Flag("elseOneToHand"),
                Cloak = Str("to") == "cloak",
                FaceDown = Flag("faceDown"),
                ExileCounter = Str("exileCounter") is { } latCounter ? ParseCounterKind(latCounter) : null,
                EnterCountersIf = e.TryGetProperty("enterCountersIf", out var latec)
                    ? (ParseCounterKind(latec.TryGetProperty("kind", out var lateck) ? lateck.GetString() : null), latec.GetProperty("count").GetInt32(), ParseFilter(latec.GetProperty("if"), ControllerFilter.Any)) : null,
                MaxTotalManaValue = e.TryGetProperty("maxTotalManaValue", out var lmtv) ? lmtv.GetInt32() : 0,
                MaxTotalCards = e.TryGetProperty("maxTotalManaValue", out _) && e.TryGetProperty("take", out var ltc) && ltc.ValueKind == JsonValueKind.Number ? ltc.GetInt32() : 0,
                CountFrom = lat.ValueKind == JsonValueKind.Number ? null : ParseQuantity(lat),
                TakeFrom = e.TryGetProperty("take", out var takeQ) && takeQ.ValueKind != JsonValueKind.Number ? ParseQuantity(takeQ) : null,
                BattlefieldIfYourTurnElseHand = Flag("battlefieldIfYourTurn"),
                BattlefieldIfElseHand = e.TryGetProperty("battlefieldIf", out var lbi) ? ParseFilter(lbi, ControllerFilter.Any) : null,
                EachOf = e.TryGetProperty("eachOf", out var leo) ? leo.EnumerateArray().Select(f => ParseFilter(f, ControllerFilter.Any)).ToList() : null,
            };
        if (Value("discardChosen") is { } dchosen)
            return new DiscardChosenByYou(dchosen, e.TryGetProperty("filter", out var df) ? ParseFilter(df, ControllerFilter.Any) : null, e.TryGetProperty("count", out var dn) ? dn.GetInt32() : 1)
            {
                CountFrom = e.TryGetProperty("countFrom", out var dcf) ? ParseQuantity(dcf) : null,
                Optional = Flag("optional"),
                ExileInstead = Flag("exileInstead"),
                And = e.TryGetProperty("and", out var dcand) ? ParseFilter(dcand, ControllerFilter.Any) : null,
                BottomInstead = Flag("bottomInstead"),
                ShuffleInstead = Flag("shuffleInstead"),
                LookOnly = Flag("lookOnly"),
                RevealCount = e.TryGetProperty("revealCount", out var drc) ? ParseQuantity(drc) : null,
                Else = e.TryGetProperty("else", out var dce) ? EffectList(dce) : null,
                Then = e.TryGetProperty("then", out var dct) ? EffectList(dct) : null,
            };
        if (Value("exileGraveyard") is { } eg)
            return new ExileGraveyard(eg) { Filter = e.TryGetProperty("filter", out var egf) ? ParseFilter(egf, ControllerFilter.Any) : null, Playable = Flag("playable"), Linked = Flag("linked"), CastableThisTurn = Flag("castableThisTurn") };
        if (e.TryGetProperty("whenYouDo", out var reflexive))
            return new ReflexiveTrigger(WithModes(reflexive, new TriggeredAbility
            {
                Trigger = TriggerEvent.Reflexive, Targets = Targets(reflexive), Effects = Effects(reflexive), Text = Text(reflexive),
            }), reflexive.TryGetProperty("if", out var rif) ? ParseCondition(rif) : null)
            {
                About = reflexive.TryGetProperty("about", out var rab) ? ParseSubject(rab) : null,
                Amount = reflexive.TryGetProperty("amount", out var ram) ? ParseQuantity(ram) : null,
                CarryFound = Bool(reflexive, "carryFound"),
                CarryExiled = Bool(reflexive, "carryExiled"),
            };
        if (Value("doubleCounters") is { } dbl)
            return new DoubleCounters(dbl, e.TryGetProperty("kind", out var dk) ? ParseCounterKind(dk.GetString()) : null);
        if (e.TryGetProperty("removeCounters", out _)) return new RemoveCounters(Qty("removeCounters"), Subj("what", "self"), ParseCounterKind(Str("kind")));
        if (Value("shuffleGraveyard") is { } sg) return new ShuffleGraveyardIntoLibrary(sg);
        if (e.TryGetProperty("addManaColorsAmong", out var amca))
            return amca.ValueKind == JsonValueKind.String && amca.GetString() == "exiledWithThis"
                ? new AddManaColorsAmong(new ObjectFilter()) { ExiledWithSource = true } // "the exiled cards used to craft this creature"
                : new AddManaColorsAmong(ParseFilter(amca, ControllerFilter.You));
        if (Str("addMana") is { } addMana)
            return new AddMana(ManaCost.Parse(addMana).Pips)
            {
                Times = e.TryGetProperty("times", out var amt) ? ParseQuantity(amt) : null,
                OnlyFor = e.TryGetProperty("onlyFor", out var amo2) ? ParseOnlyFor(amo2) : null,
                ForUnlock = Flag("forUnlock"),
                ForForetell = Flag("forForetell"),
                AnyAbility = Flag("anyAbility"),
                AbilitiesToo = Flag("abilitiesToo"),
                NotForSpellsFromHand = Flag("notForSpellsFromHand"),
                Rider = Str("rider") is { } addRider ? Enum.Parse<ManaRider>(addRider, ignoreCase: true) : ManaRider.None,
                XCostsOnly = Flag("xCostsOnly"),
                Who = Value("who"),
            };
        if (Value("bite") is { } biter) return new DealsDamageEqualToPower(biter, Subj("to", "target2"))
        {
            ExcessToControllerIfTrample = Flag("excessIfTrample"), Times = e.TryGetProperty("times", out var bt2) ? bt2.GetInt32() : 1,
        };
        if (e.TryGetProperty("reanimateAll", out var raf))
            return new ReanimateAll(Subj("from", "you"), ParseFilter(raf, ControllerFilter.Any)) { As = ParseEntering(e, Subject.You), AurasEnchantCreaturesOnly = Flag("aurasEnchantCreaturesOnly"), ExceptSacrificed = Flag("exceptSacrificed") };
        if (Flag("aurasOntoCreated")) return new AurasOntoCreated();
        if (e.TryGetProperty("bounceAll", out var baf)) return new BounceAll(ParseFilter(baf, ControllerFilter.Any), e.TryGetProperty("relativeTo", out var rt) ? ParseSubject(rt) : null) { AndGraveyards = Flag("andGraveyards") };
        if (e.TryGetProperty("search", out var search))
        {
            var to = Str("to") switch
            {
                null or "hand" => Engine.State.Zone.Hand,
                "battlefield" => Engine.State.Zone.Battlefield,
                "graveyard" => Engine.State.Zone.Graveyard,
                "top" => Engine.State.Zone.Library,
                "exile" => Engine.State.Zone.Exile,
                var unknown => throw new FormatException($"Unknown search destination '{unknown}'."),
            };
            var searchCount = e.TryGetProperty("count", out var c) ? c : default;
            return new SearchLibrary(ParseFilter(search, ControllerFilter.Any), searchCount.ValueKind == JsonValueKind.Number ? searchCount.GetInt32()
                    : e.TryGetProperty("each", out var sec) ? sec.GetArrayLength() : 1, to, Flag("tapped"))
            {
                CountFrom = searchCount.ValueKind is JsonValueKind.String or JsonValueKind.Object ? ParseQuantity(searchCount) : null,
                OneToBattlefieldRestToHand = Flag("split"),
                NoShuffle = Flag("noShuffle"),
                OneToHandRestToGraveyard = Flag("oneToHandRestToGraveyard"),
                OpponentChoosesToGraveyard = e.TryGetProperty("opponentChoosesToGraveyard", out var octg) ? octg.GetInt32() : 0,
                FaceDown = Flag("faceDown"),
                Linked = Flag("linked"),
                MayBattlefieldIf = e.TryGetProperty("mayBattlefieldIf", out var mbi) ? ParseCondition(mbi) : null,
                MayBattlefieldUntapped = Flag("mayBattlefieldUntapped"),
                BattlefieldInsteadIf = e.TryGetProperty("battlefieldInsteadIf", out var bii) ? ParseCondition(bii) : null,
                BattlefieldInsteadIfFound = e.TryGetProperty("battlefieldInsteadIfFound", out var biif) ? ParseFilter(biif, ControllerFilter.Any) : null,
                Who = e.TryGetProperty("who", out var sw) ? ParseSubject(sw) : null,
                LibraryOf = e.TryGetProperty("libraryOf", out var slibof) ? ParseSubject(slibof) : null,
                Optional = Flag("optional"),
                Reveal = Flag("reveal"),
                SharesCreatureTypeWithSacrificed = Flag("sharesCreatureTypeWithSacrificed"),
                MaxManaValueX = Flag("maxManaValueX"),
                ManaValueIs = e.TryGetProperty("manaValueIs", out var smvi) ? ParseQuantity(smvi) : null,
                SameNameAs = e.TryGetProperty("sameNameAs", out var ssna) ? ParseSubject(ssna) : null,
                MaxManaValueFrom = e.TryGetProperty("maxManaValue", out var smmv) ? ParseQuantity(smmv) : null,
                AttachTo = e.TryGetProperty("attachTo", out var sato) ? ParseSubject(sato) : null,
                UnderControlOf = e.TryGetProperty("underControlOf", out var suco) ? ParseSubject(suco) : null,
                ShareLandType = Flag("shareLandType"),
                TotalManaValueAtMost = e.TryGetProperty("totalManaValueAtMost", out var stmv) ? stmv.GetInt32() : null,
                WithExiled = Flag("withExiled"),
                DifferentNames = Flag("differentNames"),
                EntersWithCounter = Str("withCounter") is { } swc ? ParseCounterKind(swc) : null,
                EntersWithCounterCount = e.TryGetProperty("withCounterCount", out var swcc) ? swcc.GetInt32() : 1,
                HandOrGraveyard = Flag("handOrGraveyard"),
                Each = e.TryGetProperty("each", out var se) ? se.EnumerateArray().Select(f => ParseFilter(f, ControllerFilter.Any)).ToList() : null,
            };
        }
        if (e.TryGetProperty("sacrifice", out _))
            return new Sacrifice(Qty("sacrifice"), e.TryGetProperty("filter", out var sf) ? ParseFilter(sf, ControllerFilter.Any) : new ObjectFilter(CardType.Creature), Subj("who", "you"))
                { OtherwiseDiscard = e.TryGetProperty("otherwiseDiscard", out var sod) ? sod.GetInt32() : 0, And = e.TryGetProperty("and", out var sand) ? ParseFilter(sand, ControllerFilter.Any) : null };
        if (e.TryGetProperty("pump", out var pump))
        {
            var pt = pump.EnumerateArray().Select(ParseQuantity).ToArray();
            return new PumpUntilEndOfTurn(pt[0], pt[1], Subj("what", "target"), ParseKeywords(e))
            {
                WhileSourceRemains = Flag("whileSource") || Flag("whileYouControl") || Flag("whileSourceTapped"),
                WhileSourceTapped = Flag("whileSourceTapped"),
                WhileYouControlSource = Flag("whileYouControl"),
                UntilYourNextTurn = Flag("untilYourNextTurn"),
                Permanent = Flag("permanent"),
                LoseKeywords = e.TryGetProperty("loseKeywords", out var lk) ? lk.EnumerateArray().Select(x => ParseKeyword(x.GetString()!)).ToList() : null,
                CantHaveLostKeywords = Flag("cantHave"),
                CantBeBlockedBy = e.TryGetProperty("cantBeBlockedBy", out var pcb) ? ParseFilter(pcb, ControllerFilter.Any) : null,
                ProtectionFromChosenColor = Flag("protectionFromChosenColor"),
                ProtectionFromTypes = e.TryGetProperty("protectionFromTypes", out var pfts) ? ParseTypes(pfts) : 0,
                ProtectionFrom = e.TryGetProperty("protectionFrom", out var pfrom) ? ParseFilter(pfrom, ControllerFilter.Any) : null,
                PerObject = Flag("perObject"),
            };
        }
        // Before "counters" on its own: "return it to the battlefield with a +1/+1 counter on it".
        if (Value("blink") is { } blink) return new Blink(blink) { FaceDown = Flag("faceDown"), And = Value("and"), Tapped = Flag("tapped") || Flag("attacking"), Attacking = Flag("attacking"), UnderYourControl = Flag("underYourControl"), UnderAnOpponentsControl = Flag("underAnOpponentsControl"), Transformed = Flag("transformed"), EnterCounters = e.TryGetProperty("counters", out var blc) ? blc.GetInt32() : 0 };
        if (e.TryGetProperty("counters", out _))
        {
            return new AddCounters(Qty("counters"), Subj("what", "target"), ParseCounterKind(Str("kind"))) { By = Value("by"), FromModular = Flag("modular") };
        }
        if (Flag("recruit"))
            return new Recruit(new CardDefinition
            {
                Name = "Human Soldier", Types = CardType.Creature, Subtypes = new[] { "Human", "Soldier" }, Power = 1, Toughness = 1, Colors = new[] { "W" }, IsToken = true,
            }, Subj("who", "you"));
        if (e.TryGetProperty("takeMilled", out var tkm))
            return new TakeMilled(tkm.ValueKind == JsonValueKind.Object ? ParseFilter(tkm, ControllerFilter.Any) : null, e.TryGetProperty("count", out var tkc) ? tkc.GetInt32() : -1) { ToTop = Str("to") == "top", ToBattlefield = Str("to") == "battlefield", Required = Flag("required"), Tapped = Flag("tapped"),
                FromGraveyardOf = e.TryGetProperty("fromGraveyardOf", out var tkg) ? ParseSubject(tkg) : null };
        if (Flag("chooseColor")) return new ChooseColorNow();
        if (Flag("chooseColorOrColorless")) return new ChooseColorNow { OrColorless = true };
        if (Value("exchangeLifeWithToughness") is { } elt) return new ExchangeLifeWithToughness(elt);
        if (Value("exchangeLifeTotals") is { } elts) return new ExchangeLifeTotals(elts) { With = e.TryGetProperty("with", out var eltw) ? ParseSubject(eltw) : null };
        if (e.TryGetProperty("exileFromHand", out _))
            return new ExileCardsFromHand(Qty("exileFromHand"), Subj("who", "you")) { OwnerMayPlay = Flag("ownerMayPlay"), YouMayPlay = Flag("youMayPlay"), UpTo = Flag("upTo"), Linked = Flag("linked"),
                Filter = e.TryGetProperty("filter", out var efhf) ? ParseFilter(efhf, ControllerFilter.Any) : null, PlayCostMore = e.TryGetProperty("playCostMore", out var pcm) ? pcm.GetInt32() : 0, LandsEnterTapped = Flag("landsEnterTapped") };
        if (e.TryGetProperty("graveyardToLibraryBottom", out _)) return new GraveyardToLibraryBottom(Subj("graveyardToLibraryBottom", "you"));
        if (Value("removeAllCounters") is { } rac) return new RemoveAllCounters(rac) { Kind = Str("kind") is { } rack ? ParseCounterKind(rack) : null };
        if (e.TryGetProperty("exileUncastEntering", out var eue)) return new ExileUncastEntering(ParseFilter(eue, ControllerFilter.Any));
        if (e.TryGetProperty("revealTopPut", out var rtp)) return new RevealTopPutOntoBattlefield(Subj("who", "you"), ParseFilter(rtp, ControllerFilter.Any));
        if (e.TryGetProperty("exileLibraryAllBut", out var elb)) return new ExileLibraryAllButBottom(Subj("who", "target"), elb.GetInt32()) { FaceDown = Flag("faceDown") };
        if (Value("cantHaveCounters") is { } chc) return new PreventCounters(chc);
        if (Value("shuffleIntoLibrary") is { } sil) return new ShuffleIntoLibrary(sil);
        if (e.TryGetProperty("additionalLand", out var addl) && addl.ValueKind != JsonValueKind.False)
            return new AdditionalLandThisTurn(addl.ValueKind == JsonValueKind.True ? 1 : ParseQuantity(addl));
        if (Flag("yourLandsEnterTappedThisTurn")) return new YourLandsEnterTappedThisTurn();
        if (Str("unattachFromYourCreature") is { } ufyc) return new UnattachFromYourCreature(ufyc, Effects(e));
        if (Flag("noSpellsThisTurn")) return new NoSpellsThisTurn();
        if (Flag("playTopFree")) return new PlayTopFreeOrExile { StaysOnTop = Flag("staysOnTop") };
        if (Flag("warpWorld")) return new WarpWorld { YoursPermanentsThenAuras = Flag("yoursPermanentsThenAuras") };
        if (e.TryGetProperty("rebuildLibraryFromExile", out _)) return new RebuildLibraryFromExile(Int("rebuildLibraryFromExile"));
        if (Value("exileGraveyardAndNamesakes") is { } egn)
            return new ExileGraveyardAndNamesakes(egn, e.TryGetProperty("filter", out var egnf) ? ParseFilter(egnf, ControllerFilter.Any) : null);
        if (Value("searchThenNameCard") is { } stn)
            return new SearchThenNameCard(stn, e.TryGetProperty("filter", out var stnf) ? ParseFilter(stnf, ControllerFilter.Any) : ObjectFilter.Anything);
        if (Value("shuffle") is { } shuffleWho) return new ShuffleLibrary(shuffleWho);
        if (Flag("opponentsCantCastSpells")) return new OpponentsCantCastSpellsThisTurn();
        if (Flag("opponentsCantCastSameManaValueUntilYourNextTurn")) return new OpponentsCantCastSameManaValueUntilYourNextTurn();
        if (e.TryGetProperty("addOrRemoveEachCounterKind", out var aorc)) return new AddOrRemoveEachCounterKind(ParseSubject(aorc.GetString()));
        if (e.TryGetProperty("nextEnchantmentCreaturesEnterWithCounters", out var necc)) return new NextEnchantmentCreaturesEnterWithCounters(necc.GetInt32());
        if (e.TryGetProperty("opponentSpellsCostMoreUntilYourNextTurn", out var oscm))
            return new OpponentSpellsCostMoreUntilYourNextTurn(ParseFilter(oscm, ControllerFilter.Any), Int("amount"));
        if (e.TryGetProperty("anyPlayerMayPay", out var apmp)) return new AnyPlayerMayPay(ParseExtraCost(apmp), Effects(e));
        if (e.TryGetProperty("nextDrawThisTurnInstead", out var ndti)) return new NextDrawThisTurnInstead(EffectList(ndti), Str("text") ?? "instead of drawing");
        if (Value("cantCastNoncreatureUntilYourNextTurn") is { } ccnu) return new CantCastNoncreatureUntilYourNextTurn(ccnu);
        if (Value("cantCastSpellsThisTurn") is { } ccst) return new OpponentsCantCastSpellsThisTurn { Who = ccst };
        if (Value("cantCastNoncreatureSpellsThisTurn") is { } ccns) return new OpponentsCantCastSpellsThisTurn { Who = ccns, NoncreatureOnly = true };
        if (Flag("opponentsCastOnlyFromHandUntilYourNextTurn")) return new OpponentsCastOnlyFromHandUntilYourNextTurn();
        if (Flag("opponentsCantCastNoncreatureSpells")) return new OpponentsCantCastSpellsThisTurn { NoncreatureOnly = true };
        if (Flag("rotateNonlandControl")) return new RotateNonlandControl();
        if (Value("exchangeControl") is { } exc) return new ExchangeControl(exc, Subj("with", "target2"));
        if (e.TryGetProperty("atTheNextEndStep", out var ane))
            return new AtNextUpkeep(new TriggeredAbility { Trigger = TriggerEvent.NextUpkeep, Targets = Targets(ane), Effects = Effects(ane), Text = Text(ane),
                    Condition = ane.TryGetProperty("if", out var aneif) ? ParseCondition(aneif) : null },
                e.TryGetProperty("amount", out var anea2) ? ParseQuantity(anea2) : null)
            { EndStep = true, AboutAll = e.TryGetProperty("aboutAll", out var aneall) ? ParseSubject(aneall) : null };
        if (e.TryGetProperty("atNextUpkeep", out var anu))
            return new AtNextUpkeep(new TriggeredAbility { Trigger = TriggerEvent.NextUpkeep, Targets = Targets(anu), Effects = Effects(anu), Text = Text(anu) },
                e.TryGetProperty("amount", out var anua) ? ParseQuantity(anua) : null)
            {
                Yours = Flag("yours"),
                Player = e.TryGetProperty("player", out var anup) ? ParseSubject(anup) : null,
                AboutCard = e.TryGetProperty("about", out var anuab) ? ParseSubject(anuab) : null,
                AboutAll = e.TryGetProperty("aboutAll", out var anuall) ? ParseSubject(anuall) : null,
                Theirs = Flag("theirs"),
                UnlessPaid = e.TryGetProperty("unlessPaid", out var anuup) ? ManaCost.Parse(anuup.GetString()!) : null,
            };
        if (Flag("eachPlayerChoosesTypeReanimate")) return new EachPlayerChoosesTypeReanimate();
        if (Flag("chooseType")) return new ChooseCreatureType
        {
            Options = e.TryGetProperty("options", out var ctop) ? ctop.EnumerateArray().Select(x => x.GetString()!).ToList() : null,
            Secret = Flag("secret"),
        };
        if (Flag("revealChosenType")) return new RevealChosenType();
        if (e.TryGetProperty("revealTopRandom", out _))
            return new RevealTopPutRandom(Int("revealTopRandom"), e.TryGetProperty("filter", out var rtf) ? ParseFilter(rtf, ControllerFilter.Any) : ObjectFilter.Anything,
                Str("to") == "battlefield" ? Engine.State.Zone.Battlefield : Engine.State.Zone.Hand);
        if (e.TryGetProperty("searchHandOrLibrary", out var shl))
            return new SearchHandOrLibrary(ParseFilter(shl, ControllerFilter.Any), Str("to") == "battlefield" ? Engine.State.Zone.Battlefield : Engine.State.Zone.Hand)
                { AlsoGraveyard = Flag("alsoGraveyard"), AttachTo = e.TryGetProperty("attachTo", out var shla) ? ParseSubject(shla) : null };
        if (e.TryGetProperty("addManaCombination", out _))
            return new AddManaInAnyCombination(Qty("addManaCombination"), e.TryGetProperty("onlyFor", out var amo) ? ParseFilter(amo, ControllerFilter.Any) : null, Flag("keepThisTurn"))
            {
                AbilitiesToo = Flag("abilitiesToo"), Types = Str("types") is { } amt ? ParseManaTypes(amt) : null,
            };
        if (e.TryGetProperty("behold", out var bh)) return new Behold(ParseFilter(bh, ControllerFilter.You), Effects(e));
        if (e.TryGetProperty("castFromGraveyard", out var cfgy))
            return new CastFromGraveyardNow(ParseFilter(cfgy, ControllerFilter.Any))
            {
                Of = e.TryGetProperty("of", out var cgo) ? ParseSubject(cgo) : null,
                Free = Flag("free"),
                MaxManaValue = e.TryGetProperty("maxManaValue", out var cgm) ? ParseQuantity(cgm) : null,
                Card = e.TryGetProperty("card", out var cgc) ? ParseSubject(cgc) : null,
                FromMilled = Flag("fromMilled"),
                AnyMana = Flag("anyMana"),
                PerPlayer = Flag("perPlayer"),
                NoExile = Flag("noExile"),
                FromExile = Flag("fromExile"),
                ExileInstead = Flag("exileInstead"),
                AlsoFromHand = Flag("alsoFromHand"),
                Count = e.TryGetProperty("count", out var cgn) ? cgn.GetInt32() : 1,
                TotalManaValueAtMost = e.TryGetProperty("totalManaValueAtMost", out var cgt) ? cgt.GetInt32() : null,
            };
        if (Value("preventDamageBy") is { } pdb) return new PreventDamageBy(pdb);
        if (Value("phaseOut") is { } po) return new PhaseOut(po) { UntilSourceLeaves = Flag("untilLeaves"), TapAsItPhasesIn = Flag("tapAsItPhasesIn") };
        if (Flag("returnLinkedExiled")) return new ReturnLinkedExiled { Tapped = Flag("tapped"), ToHand = Str("to") == "hand" };
        if (Flag("linkExiledToCreated")) return new LinkExiledToCreated();
        if (e.TryGetProperty("changeCreatureTypeText", out var cctt)) return new ChangeCreatureTypeText(ParseSubject(cctt), Str("to") ?? "Vampire");
        if (Flag("returnOtherExiledWithThisToGraveyard")) return new ReturnOtherExiledWithThisToGraveyard();
        if (e.TryGetProperty("putFromHandOfAttacking", out var pfha))
            return new PutFromHandOfAttacking(ParseSubject(pfha), e.TryGetProperty("filter", out var pfhf) ? ParseFilter(pfhf, ControllerFilter.Any) : new ObjectFilter(CardType.Creature));
        if (e.TryGetProperty("linkedExiledOwnerCreates", out var leoc)) return new LinkedExiledOwnerCreatesToken(ParseToken(leoc));
        if (e.TryGetProperty("cantBlockThisTurn", out var cbt)) return new CantBlockThisTurn(ParseFilter(cbt, ControllerFilter.Any)) { OtherThanTarget = Flag("otherThanTarget"), ControlledByTargetController = Flag("controlledByTargetController"), ControlledBy = Value("controlledBy") };
        if (Value("cantBlockSourceThisTurn") is { } cbst) return new CantBlockSourceThisTurn(cbst);
        if (Value("unblockableByMostLifePlayer") is { } ubm) return new UnblockableByMostLifePlayer(ubm);
        if (Flag("ringTempts")) return new RingTemptsYou();
        if (Value("becomeMonarch") is { } monarch) return new BecomeMonarch(monarch);
        if (Value("cantBecomeMonarchThisTurn") is { } noMonarch) return new CantBecomeMonarchThisTurn(noMonarch);
        if (Value("exileUntilOpponentMonarch") is { } eom) return new ExileUntilOpponentIsMonarch(eom);
        if (e.TryGetProperty("playerMayPay", out _)) return new PlayerMayPay(Subj("who", "triggeredPlayer"), Qty("playerMayPay"), EffectList(e.GetProperty("ifNot")));
        if (Value("cantAttackYouThisCombat") is { } cay) return new CantAttackYouThisCombat(cay);
        if (e.TryGetProperty("preventDamage", out var pdm))
            return new PreventDamageThisTurn(Flag("combatOnly"), e.TryGetProperty("dealtBy", out var pdb2) ? ParseSubject(pdb2) : null,
                e.TryGetProperty("sources", out var pds) ? ParseFilter(pds, ControllerFilter.Any) : null, Flag("toYou") || (pdm.ValueKind == JsonValueKind.String && pdm.GetString() == "toYou"))
            {
                ToYourCreatures = Flag("toYourCreatures"),
                ToPlayersOnly = pdm.ValueKind == JsonValueKind.String && pdm.GetString() == "toPlayers",
                ToYourPlaneswalkers = Flag("toYourPlaneswalkers"),
                ToYourPermanents = Flag("toYourPermanents"),
                ExceptTarget = Flag("exceptTarget"),
                SourcesNotYours = Flag("fromOthers"),
                Immediately = Flag("immediately"),
                NextTime = Flag("nextTime"),
                SourcesControlledBy = e.TryGetProperty("sourcesControlledBy", out var pdsc) ? ParseSubject(pdsc) : null,
                UntilYourNextTurn = Flag("untilYourNextTurn"),
                To = e.TryGetProperty("to", out var pdto) ? ParseSubject(pdto) : null,
                Next = e.TryGetProperty("next", out _) ? Qty("next") : null,
                CountersInstead = Flag("putCounters"),
                SourcesOfOpponents = Flag("fromOpponents"),
                FromChosenSource = Flag("fromChosenSource"),
                ToMatching = e.TryGetProperty("toMatching", out var pdtm) ? ParseFilter(pdtm, ControllerFilter.Any) : null,
                WhenCreatureDamagePrevented = e.TryGetProperty("whenCreatureDamagePrevented", out var wcdp) ? EffectList(wcdp) : null,
                WhenPrevented = e.TryGetProperty("whenPrevented", out var wpv) ? EffectList(wpv) : null,
                WhenPreventedText = e.TryGetProperty("whenPreventedText", out var wpt) ? wpt.GetString() : null,
            };
        if (Flag("tripleDamage")) return new TripleDamageThisTurn();
        if (Flag("doubleDamageOfYourSources")) return new DoubleDamageOfYourSourcesThisTurn();
        if (e.TryGetProperty("divideEvenly", out _)) return new DealDamageDividedEvenly(Qty("divideEvenly"));
        if (Value("destroyRandom") is { } destroyRandom) return new DestroyOneAtRandom(destroyRandom);
        if (e.TryGetProperty("redirectDamage", out _)) return new RedirectNextDamage(Qty("redirectDamage"), Subj("to", "target")) { From = e.TryGetProperty("from", out var redirectFrom) ? ParseSubject(redirectFrom) : null };
        if (e.TryGetProperty("vote", out var vote))
            return new Vote(vote.ValueKind == JsonValueKind.Array ? vote.EnumerateArray().Select(x => x.GetString()!).ToList() : Array.Empty<string>(), Flag("secret"),
                vote.ValueKind == JsonValueKind.String ? Enum.Parse<VoteFor>(vote.GetString()!, ignoreCase: true) : VoteFor.Options,
                e.TryGetProperty("filter", out var vf) ? ParseFilter(vf, ControllerFilter.Any) : null);
        if (Value("damageToYouGoesTo") is { } dtyg) return new DamageToYouGoesTo(dtyg);
        if (e.TryGetProperty("secretlyChoose", out var scho))
            return new SecretlyChoose(Subj("who", "opponents"), scho.EnumerateArray().Select(x => x.GetString()!).ToList());
        if (Flag("stunVoted")) return new StunVotedCreatures();
        if (Flag("exileMostVoted")) return new ExileMostVotedPermanents();
        if (Str("nextSpellThisTurnHas") == "undaunted")
            return new NextSpellThisTurnGains(ParseFilter(e.GetProperty("filter"), ControllerFilter.Any), false) { Undaunted = true };
        if (Str("nextSpellThisTurnHas") == "improvise")
            return new NextSpellThisTurnGains(e.TryGetProperty("filter", out var nsif) ? ParseFilter(nsif, ControllerFilter.Any) : ObjectFilter.Anything, false) { Improvise = true };
        if (Str("nextSpellThisTurnHas") is { } nsk)
            return new NextSpellThisTurnGains(ParseFilter(e.GetProperty("filter"), ControllerFilter.Any), nsk switch
            {
                "cascade" => true,
                "storm" => false,
                _ => throw new FormatException($"Unknown granted keyword '{nsk}'."),
            });
        if (Value("cantAttackPlayerThisTurn") is { } capt) return new CantAttackPlayerThisTurn(capt);
        if (Value("cantSacrificeThisTurn") is { } cstt) return new CantSacrificeThisTurn(cstt);
        if (Value("protectionFromOpponents") is { } pfo) return new ProtectionFromOpponents(pfo) { Permanent = Flag("permanent") };
        if (Value("exileTopFaceDown") is { } etfd) return new ExileTopFaceDown(etfd) { Optional = Flag("optional"), Unseen = Flag("unseen") };
        if (Flag("playOneExiledFree")) return new PlayOneExiledWithThisFree { CastOnly = Flag("castOnly") };
        if (Flag("playOneExiledWithThis")) return new PlayOneExiledWithThisFree { Paying = true };
        if (Value("becomeChosenColorHexproof") is { } bcch) return new BecomeChosenColorWithHexproof(bcch);
        if (Flag("returnLinkedCreatureRestToHand")) return new ReturnLinkedCreatureRestToHand();
        if (Value("reanimateWithSameName") is { } rsn) return new ReanimateWithSameName(rsn, Flag("tapped"));
        if (Value("returnWithSameName") is { } wsn) return new ReanimateWithSameName(wsn, false) { ToHand = true };
        if (Flag("takeCountersOfTriggered")) return new TakeCountersOfTriggered { Onto = e.TryGetProperty("onto", out var tco) ? ParseSubject(tco) : null };
        if (e.TryGetProperty("moveAllCounters", out var mac)) return new MoveAllCounters(ParseSubject(mac.GetProperty("from")), ParseSubject(mac.GetProperty("to")))
            { Kind = mac.TryGetProperty("kind", out var mack) ? ParseCounterKind(mack.GetString()) : null };
        if (Flag("mayBounceSharingType")) return new MayBounceAnotherSharingType();
        if (Flag("copyTriggeredAbility")) return new CopyTriggeredAbility();
        if (Flag("copyCausedAbility")) return new CopyCausedAbility();
        if (e.TryGetProperty("swapGraveyardAndBattlefield", out var sgb)) return new SwapGraveyardAndBattlefield(ParseFilter(sgb, ControllerFilter.Any));
        if (Str("temptingOffer") is { } toPrompt) return new TemptingOffer(toPrompt, Effects(e));
        if (e.TryGetProperty("temptingOfferSearch", out var tos)) return new TemptingOfferSearch(ParseFilter(tos, ControllerFilter.Any));
        if (e.TryGetProperty("copyEachYouControl", out var cey)) return new CopyEachYouControl(ParseFilter(cey, ControllerFilter.You)) { NotLegendary = Flag("notLegendary") };
        if (e.TryGetProperty("copyEachOf", out var ceo))
            return new CopyEachYouControl(ParseFilter(ceo, ControllerFilter.Any)) { Of = ParseSubject(e.GetProperty("of").GetString()!) };
        if (e.TryGetProperty("opponentsExileGreatestPower", out var oeg))
            return new OpponentsExileGreatestPower(e.TryGetProperty("damageIf", out var oegd) ? ParseCondition(oegd) : null);
        if (Flag("chooseOpponent")) return new ChooseAnOpponent { AtRandom = Flag("atRandom"), Secret = Flag("secret") };
        if (Flag("parley")) return new Parley();
        if (Value("destroyPowerAbove") is { } dpa) return new DestroyPowerAbove(dpa);
        if (e.TryGetProperty("exileFromGraveyardChosen", out var efgc)) return new ExileChosenFromGraveyard(ParseFilter(efgc, ControllerFilter.Any)) { Count = e.TryGetProperty("count", out var efgn) && efgn.ValueKind == JsonValueKind.Number ? efgn.GetInt32() : 1, CountFrom = efgn.ValueKind is JsonValueKind.String or JsonValueKind.Object ? ParseQuantity(efgn) : null, AnyNumber = Flag("anyNumber"), UpToOneFromAnyGraveyard = Flag("upToOneFromAnyGraveyard"), OneFromAnyGraveyard = Flag("oneFromAnyGraveyard"), UpToOne = Flag("upToOne"), Linked = Flag("linked") };
        if (e.TryGetProperty("sacrificeOthersReturnTheRest", out var sort)) return new SacrificeOthersReturnTheRest(ParseFilter(sort, ControllerFilter.Any));
        if (e.TryGetProperty("returnFromGraveyardAll", out var rfga)) return new ReturnAllFromGraveyardToHand(ParseFilter(rfga, ControllerFilter.Any)) { Who = Value("who"), ToBattlefield = Str("to") == "battlefield" };
        if (Flag("copyIfOpponentsTopSharesType")) return new CopyIfOpponentsTopSharesType();
        if (e.TryGetProperty("suspendWhenResolves", out _)) return new SuspendWhenResolves(Int("suspendWhenResolves"));
        if (e.TryGetProperty("choose", out var chf) && chf.ValueKind == JsonValueKind.Object)
            return new ChooseObjects(Subj("chooser", "you"), ParseFilter(chf, ControllerFilter.Any), Flag("optional")) { Among = Value("among"), PerOpponent = Flag("perOpponent"), PerPlayer = Flag("perPlayer"), AtRandom = Flag("atRandom"), Count = e.TryGetProperty("count", out var chooseCount) ? chooseCount.GetInt32() : 1 };
        if (Value("bounceSameManaValue") is { } bsm) return new BounceSameManaValue(bsm);
        if (Value("cantActivateWhileTapped") is { } cwt) return new CantActivateWhileTapped(cwt);
        if (Value("cantActivateThisTurn") is { } catt) return new CantActivateThisTurn(catt) { UntilYourNextTurn = Flag("untilYourNextTurn"), Permanent = Flag("permanent") };
        if (Value("spellGains") is { } sgw) return new SpellGains(sgw, e.GetProperty("keywords").EnumerateArray().Select(x => ParseKeyword(x.GetString()!)).ToList());
        if (Value("blocksThisCombatIfAble") is { } btca) return new BlocksThisCombatIfAble(btca, e.TryGetProperty("attacker", out var btcat) ? ParseSubject(btcat) : Subject.Self) { ThisTurn = Flag("thisTurn") };
        if (Value("cantAttackYouOrPlaneswalkersThisTurn") is { } caypw) return new CantAttackYouOrPlaneswalkersThisTurn(caypw);
        if (Value("attacksYouThisTurn") is { } ayt) return new AttacksYouThisTurn(ayt);
        if (Value("attacksSourceNextTurn") is { } asnt) return new AttacksSourceNextTurn(asnt);
        if (Value("skipNextUntap") is { } snu) return new SkipNextUntap(snu, Value("player"));
        if (Value("doesntUntapWhileYouControlSource") is { } duwc) return new DoesntUntapWhileYouControlSource(duwc);
        if (Value("doesntUntapWhileSourceTapped") is { } duwt) return new DoesntUntapWhileSourceTapped(duwt);
        if (e.TryGetProperty("tapAllToDamage", out var tatd)) return new TapAllToDamage(ParseFilter(tatd, ControllerFilter.You), Subj("to", "target"));
        if (e.TryGetProperty("atNextEndStepAbout", out var anea))
            return new AtNextEndStepAbout(ParseSubject(anea), EffectList(e.GetProperty("effects"))) { Targets = Targets(e), Text = Str("text") };
        if (Value("addCounterOfChosenKind") is { } anotherCounter) return new AddCounterOfChosenKind(anotherCounter);
        if (Value("playerCantAttackThisTurn") is { } noAttack) return new PlayerCantAttackThisTurn(noAttack);
        if (Flag("creaturesCantAttackYouUntilYourNextTurn")) return new CreaturesCantAttackYouUntilYourNextTurn();
        if (Value("extraTriggersWhileTapped") is { } extraWhileTapped) return new ExtraTriggersWhileSourceTapped(extraWhileTapped);
        if (Value("lookAtHand") is { } lookHand) return new LookAtHand(lookHand) { Reveal = Flag("reveal") };
        if (e.TryGetProperty("drawUpTo", out _)) return new DrawUpTo(Int("drawUpTo"), Subj("who", "you"));
        if (e.TryGetProperty("hideaway", out _)) return new Hideaway(Int("hideaway"));
        if (Flag("playHiddenFree")) return new PlayLinkedExiledFree();
        if (Value("becomeRenowned") is { } renowned) return new BecomeRenowned(renowned);
        if (Value("becomePrepared") is { } prepared) return new BecomePrepared(prepared);
        if (Value("becomeUnprepared") is { } unprepared) return new BecomePrepared(unprepared, Prepared: false);
        if (e.TryGetProperty("empowerJace", out _)) return new EmpowerJace(Qty("empowerJace"));
        if (Str("loyaltyAtInstantSpeed") is { } instantSubtype) return new LoyaltyAbilitiesAtInstantSpeed(instantSubtype);
        if (e.TryGetProperty("removeUpToCounters", out _))
            return new RemoveUpToCounters(e.GetProperty("removeUpToCounters").ValueKind == JsonValueKind.Number ? Int("removeUpToCounters") : 0, Subj("from", "target"))
            {
                MaxFrom = e.GetProperty("removeUpToCounters").ValueKind == JsonValueKind.Number ? null : ParseQuantity(e.GetProperty("removeUpToCounters")),
                Kind = Str("kind") is { } ruk ? ParseCounterKind(ruk) : null, Among = Flag("among"), Exactly = Flag("exactly") };
        if (Flag("nextSpellUncounterable")) return new NextSpellUncounterable();
        if (Flag("nextNoncreatureSpellAffinityForArtifacts")) return new NextNoncreatureSpellAffinity();
        if (Flag("nextSpellMayPayLife")) return new NextSpellMayPayLife();
        if (Flag("nextSpellOfChosenTypeFree")) return new NextSpellOfChosenTypeFree();
        if (e.TryGetProperty("nextSpellFree", out var nsf)) return new NextSpellFree(ParseFilter(nsf, ControllerFilter.Any));
        if (Flag("nextSpellOfChosenTypeFlash")) return new NextSpellOfChosenTypeFlash();
        if (e.TryGetProperty("grantEscapeThisTurn", out var gett))
            return new GrantEscapeThisTurn(ParseFilter(gett, ControllerFilter.Any), ManaCost.Parse(e.GetProperty("cost").GetString()!), e.GetProperty("exile").GetInt32());
        if (e.TryGetProperty("spellsCostLessThisTurn", out var sclt))
            return new SpellsCostLessThisTurn(ParseFilter(sclt.GetProperty("filter"), ControllerFilter.Any), ParseQuantity(sclt.GetProperty("amount")),
                sclt.TryGetProperty("next", out var scltNext) && scltNext.GetBoolean()) { UntilYourNextTurn = sclt.TryGetProperty("untilYourNextTurn", out var scltU) && scltU.GetBoolean() };
        if (Flag("repeatProcess")) return new RepeatProcess();
        if (Value("lookAtTopMayBottom") is { } ltb) return new LookAtTopMayBottom(ltb) { Count = e.TryGetProperty("count", out _) ? Int("count") : 1, IfYouDo = e.TryGetProperty("ifYouDo", out var ltbY) ? EffectList(ltbY) : null, Otherwise = e.TryGetProperty("otherwise", out var ltbN) ? EffectList(ltbN) : null };
        if (Value("exileLibrary") is { } exl) return new ExileLibrary(exl);
        if (Flag("attackersAttackAgainNotYou")) return new AttackersAttackAgainNotYou();
        if (e.TryGetProperty("fromOutsideToHand", out var foth)) return new FromOutsideOrExileToHand(ParseFilter(foth, ControllerFilter.Any)) { OutsideOnly = true };
        if (e.TryGetProperty("anyPlayerMayTakeDamage", out var apmtd))
            return new AnyPlayerMayTakeDamage(apmtd.GetInt32(), e.TryGetProperty("ifNoOne", out var apno) ? EffectList(apno) : Array.Empty<Effect>());
        if (e.TryGetProperty("sacrificeUnlessPaysManaCost", out var supm))
            return new SacrificeUnlessPaysManaCost(ParseSubject(supm), e.TryGetProperty("reducedBy", out var supr) ? supr.GetInt32() : 0);
        if (e.TryGetProperty("redirectDamageFromThisTurn", out var rdft)) return new RedirectDamageFromThisTurn(ParseSubject(rdft), Subj("to", "target"));
        if (e.TryGetProperty("rememberPlayer", out var rpl)) return new RememberPlayer(ParseSubject(rpl));
        if (e.TryGetProperty("fromOutsideOrExileToHand", out var foe)) return new FromOutsideOrExileToHand(ParseFilter(foe, ControllerFilter.Any));
        if (e.TryGetProperty("revealTopCastOneFree", out _))
            return new RevealTopCastOneFree(Qty("revealTopCastOneFree"), e.TryGetProperty("filter", out var rtcf) ? ParseFilter(rtcf, ControllerFilter.Any) : new ObjectFilter())
            {
                MaxManaValue = e.TryGetProperty("maxManaValue", out var rtmv) ? ParseQuantity(rtmv) : null, Look = Flag("look"),
            };
        if (Value("returnAtEndOfCombat") is { } raec) return new ReturnToHandAtEndOfCombat(raec);
        if (Flag("eachDrawsDamageDealtToThis")) return new EachDrawsDamageDealtToSource();
        if (Flag("selfAndBlockedOnTopThenShuffle")) return new SelfAndBlockedOnTopThenShuffle { AndBlocking = Flag("andBlocking") };
        if (Value("skipNextTurn") is { } snt) return new SkipNextTurn(snt);
        if (Value("skipNextUntapStep") is { } snus) return new SkipNextUntapStep(snus);
        if (e.TryGetProperty("tokenWithDestroyedStats", out var twds)) return new TokenWithDestroyedStats(ParseToken(twds));
        if (e.TryGetProperty("copiesOfDestroyedHalved", out _)) return new CopiesOfDestroyedHalved(Int("copiesOfDestroyedHalved"));
        if (Value("gainSunburst") is { } gsb) return new GainSunburst(gsb);
        if (Value("controlPlayerNextTurn") is { } cpn) return new ControlPlayerNextTurn(cpn) { ThenExtraTurn = Flag("thenExtraTurn") };
        if (Value("controlPlayerNextCombat") is { } cpnc) return new ControlPlayerNextTurn(cpnc) { CombatPhaseOnly = true };
        if (Value("switchPowerToughness") is { } spt) return new SwitchPowerToughness(spt);
        if (e.TryGetProperty("discardOrSacrifice", out var dos)) return new DiscardOrSacrifice(dos.EnumerateArray().Select(ParseSubject).ToList());
        if (Value("shuffleHandIntoLibrary") is { } shHand) return new ShuffleHandIntoLibrary(shHand, Flag("withGraveyard")) { DrawThatMany = Flag("drawThatMany") };
        if (Flag("creatureSpellsUncounterableThisTurn")) return new CreatureSpellsUncounterableThisTurn();
        if (Flag("noLegendRuleThisTurn")) return new NoLegendRuleThisTurn();
        if (Value("cantAttackYourPlaneswalkers") is { } cayp) return new CantAttackYourPlaneswalkersThisTurn(cayp, Str("subtype") ?? "");
        if (Value("protectionAndLifeLock") is { } pll) return new ProtectionAndLifeLockUntilTheirTurn(pll);
        if (Value("lifeCantChangeThisTurn") is { } lcct) return new LifeCantChangeThisTurn(lcct);
        if (Value("lockAndPlayFromHand") is { } lpfh) return new LockPlayerAndPlayFromTheirHandThisTurn(lpfh);
        if (Flag("mountainsAddExtraRedThisTurn")) return new MountainsAddExtraRedThisTurn();
        if (e.TryGetProperty("revealLibraryOpponentChooses", out var rloc))
            return new RevealLibraryOpponentChooses(rloc.EnumerateArray().Select(f => ParseFilter(f, ControllerFilter.Any)).ToList());
        if (Flag("revealTwoFromOutsideOpponentChooses")) return new RevealTwoFromOutsideOpponentChooses();
        if (Flag("outsideCardToHand")) return new OutsideCardToHand { ToLibraryTop = Flag("toLibraryTop"), Filter = e.TryGetProperty("filter", out var octh) ? ParseFilter(octh, ControllerFilter.Any) : null };
        if (e.TryGetProperty("exileUntilLinked", out var eulk)) return new ExileUntilLinked(ParseFilter(eulk, ControllerFilter.Any), Subj("who", "opponents"));
        if (Flag("castOneExiledWithThisFree")) return new CastOneExiledWithSourceFree
        {
            Filter = e.TryGetProperty("filter", out var coef) ? ParseFilter(coef, ControllerFilter.Any) : null, OtherThanExiledThisWay = Flag("otherThanExiledThisWay"),
        };
        if (e.TryGetProperty("searchLibraryAndOutside", out var slo))
            return new SearchLibraryAndOutsideOpponentChooses(ParseFilter(slo, ControllerFilter.Any), Int("count"), Int("opponentChooses"));
        if (Flag("payAnyLife")) return new PayAnyLife(Effects(e));
        if (e.TryGetProperty("payLifeRounds", out var plr)) return new PayLifeRounds(EffectList(plr));
        if (e.TryGetProperty("castCopiesOfExiledFree", out var ccef))
            return ccef.ValueKind == JsonValueKind.String && ccef.GetString() == "exiledWithThis"
                ? new CastCopiesOfExiledFree(int.MaxValue) { ExiledWithSource = true }
                : ccef.ValueKind == JsonValueKind.String && ccef.GetString() == "exiledForCost"
                    ? new CastCopiesOfExiledFree(int.MaxValue) { ExiledForCost = true, MaxCount = e.TryGetProperty("max", out var ccefm) ? ccefm.GetInt32() : int.MaxValue }
                : new CastCopiesOfExiledFree(Int("castCopiesOfExiledFree"));
        if (e.TryGetProperty("putExiledOntoBattlefield", out var peob))
            return new PutOwnedExiledOntoBattlefield(ParseFilter(peob, ControllerFilter.Any), Subj("ownedBy", "you"));
        if (e.TryGetProperty("castFromHandOfFree", out var cfhf))
            return new CastFromPlayersHandFree(ParseSubject(cfhf)) { Revealed = e.TryGetProperty("revealed", out var cfhr) ? ParseFilter(cfhr, ControllerFilter.Any) : null, TheyChoose = e.TryGetProperty("theyChoose", out var cfhc) ? ParseQuantity(cfhc) : null };
        if (e.TryGetProperty("mayRemoveCounterFromExiled", out var mrce))
            return new MayRemoveCounterFromExiled(ParseCounterKind(mrce.GetString()), Subj("ownedBy", "you"), EffectList(e.GetProperty("then")));
        if (e.TryGetProperty("eachOpponentChooses", out var eoc))
            return new EachOpponentChoosesOption(eoc.EnumerateArray().Select(o => o.GetString()!).ToList(),
                e.GetProperty("then").EnumerateArray().Select(list => (IReadOnlyList<Effect>)EffectList(list)).ToList());
        if (e.TryGetProperty("lookAtTopExileOneFaceDown", out var latx))
            return new LookAtTopExileOneFaceDown(latx.GetInt32(), Subj("of", "target"))
            {
                RestToGraveyard = Str("rest") == "graveyard", CastOnly = Flag("castOnly"), AnyColorOnly = Flag("anyColorMana"),
                CastTypes = e.TryGetProperty("castTypes", out var latct) ? ParseTypes(latct) : 0,
                NormalMana = Flag("normalMana"), RestAnyOrder = Flag("restAnyOrder"), OnlyExile = Flag("noPlay"),
                ExileCount = e.TryGetProperty("exileCount", out var latxn) ? latxn.GetInt32() : 1,
            };
        if (e.TryGetProperty("exileRandomFromGraveyard", out var erfg))
            return new ExileRandomFromYourGraveyard(erfg.GetInt32(), ParseFilter(e.GetProperty("filter"), ControllerFilter.Any)) { Linked = Flag("linked") };
        if (Value("grantManaUntilCastFromExile") is { } gmc)
            return new GrantManaUntilCastFromExile(gmc, ManaCost.Parse(Str("mana") ?? "{C}").Pips.Distinct().ToList(), ManaCost.Parse(Str("mana") ?? "{C}").ManaValue);
        if (e.TryGetProperty("surveilledToHand", out var sth))
            return new SurveilledToHand(ParseFilter(sth, ControllerFilter.Any), e.TryGetProperty("maxManaValue", out var sthm) ? ParseQuantity(sthm) : null);
        if (Flag("exileTopMayCast")) return new ExileTopMayCast(e.TryGetProperty("ifNot", out var etn) ? EffectList(etn) : Array.Empty<Effect>());
        if (Value("ownerMayPutOnTop") is { } ompt) return new OwnerMayPutOnTop(ompt, e.TryGetProperty("ifTop", out var oit) ? EffectList(oit) : Array.Empty<Effect>());
        if (Value("transform") is { } transform) return new Transform(transform);
        if (Value("regenerate") is { } regen) return new Regenerate(regen);
        if (Flag("populate")) return new Populate();
        if (e.TryGetProperty("fabricate", out var fabn) && fabn.ValueKind == JsonValueKind.Number) return new Fabricate(fabn.GetInt32()); // a granted "fabricate N"
        if (Flag("myriad"))
            return new Myriad { Mandatory = Flag("mandatory"), PlayerOnly = Flag("playerOnly"), NotLegendary = Flag("notLegendary"), SacrificeAtEndOfCombat = Flag("sacrificeAtEndOfCombat") };
        if (Flag("proliferate")) return new Proliferate { ThenPhaseOutChosen = Flag("thenPhaseOutChosen") };
        if (Flag("discardAnyNumber"))
            return new DiscardAnyNumber { Who = e.TryGetProperty("who", out var danw) ? ParseSubject(danw) : null, Filter = e.TryGetProperty("filter", out var danf) ? ParseFilter(danf, ControllerFilter.Any) : null };
        if (e.TryGetProperty("discardUpTo", out var dut)) return new DiscardAnyNumber { Max = dut.GetInt32() };
        if (Value("reselectAttack") is { } rsa) return new ReselectAttack(rsa) { PlayersOnly = Flag("playersOnly") };
        if (e.TryGetProperty("tokensFightOpponentsCreatures", out var tfoc)) return new TokensFightOpponentsCreatures(ParseToken(tfoc));
        if (e.TryGetProperty("discover", out var disc)) return new DiscoverCards(ParseQuantity(disc)) { AnyNonland = Flag("anyNonland"), RestStaysExiled = Flag("restStaysExiled"), NotCastStaysExiled = Flag("notCastStaysExiled"), Who = e.TryGetProperty("who", out var dw) ? ParseSubject(dw) : null };
        if (Value("doublePowerAndToughness") is { } dpt) return new DoublePowerAndToughness(dpt);
        if (e.TryGetProperty("repeat", out _)) return new Repeat(Qty("repeat"), Effects(e)) { Fresh = Flag("fresh") };
        if (Flag("exileThisSpell")) return new ExileThisSpell();
        if (Flag("thisSpellToLibraryBottom")) return new ThisSpellToLibraryBottom();
        if (Flag("thisSpellToHand")) return new ThisSpellToHand();
        if (e.TryGetProperty("votersGiveCreatures", out _)) return new VotersGiveCreatures(Int("votersGiveCreatures"));
        if (e.TryGetProperty("gainVotersPermanents", out _)) return new GainVotersPermanents(Int("gainVotersPermanents"));
        if (e.TryGetProperty("eachPlayer", out var epl))
            return new ForEachPlayer(e.TryGetProperty("who", out var epw) ? ParseSubject(epw) : new Subject(SubjectKind.EachPlayer),
                e.TryGetProperty("onlyIf", out var epi) ? ParseCondition(epi) : null, EffectList(epl));
        if (Flag("cantLoseThisTurn")) return new CantLoseThisTurn();
        if (e.TryGetProperty("ownersGainControl", out var ogc)) return new OwnersGainControl(ParseFilter(ogc, ControllerFilter.Any));
        if (Flag("playerProtection")) return new PlayerProtection();
        if (e.TryGetProperty("castFromHandFree", out var cfh))
            return new CastFromHandFree(ParseFilter(cfh, ControllerFilter.Any), e.TryGetProperty("maxManaValue", out _) ? Qty("maxManaValue") : e.TryGetProperty("manaValue", out _) ? Qty("manaValue") : 99)
                { Exactly = e.TryGetProperty("manaValue", out _), LesserSharingTypeWithTriggered = Flag("lesserSharingTypeWithTriggered"), SharingTypeWithTarget = Flag("sharingTypeWithTarget"), AnyNumber = Flag("anyNumber") };
        if (e.TryGetProperty("revealAnyNumberFromHand", out var ranh)) return new RevealAnyNumberFromHand(ParseFilter(ranh, ControllerFilter.Any));
        if (e.TryGetProperty("revealHandOrTopPut", out var rhot)) return new RevealHandOrTopPut(ParseFilter(rhot, ControllerFilter.Any));
        if (e.TryGetProperty("putFromHand", out var pfh))
            return new PutFromHand(ParseFilter(pfh, ControllerFilter.Any))
            {
                FaceDownAs = e.TryGetProperty("faceDownAs", out var pfhfd) ? ParseToken(pfhfd) with { IsToken = false } : null,
                One = Flag("one"), Tapped = Flag("tapped"), Attacking = Flag("attacking") || Flag("attackingSameDefender"), OrGraveyard = Flag("orGraveyard"),
                AttackingSameDefender = Flag("attackingSameDefender"),
                Who = e.TryGetProperty("who", out var pfw) ? ParseSubject(pfw) : null,
                WithCounter = Str("withCounter") is { } pwc ? ParseCounterKind(pwc) : null,
                EnterCountersIf = e.TryGetProperty("enterCountersIf", out var peci)
                    ? peci.EnumerateArray().Select(x => (ParseCounterKind(x.GetProperty("kind").GetString()!), ParseQuantity(x.GetProperty("count")), ParseFilter(x.GetProperty("if"), ControllerFilter.Any))).ToList()
                    : null,
                TappedAttackingIf = e.TryGetProperty("tappedAttackingIf", out var tai) ? ParseFilter(tai, ControllerFilter.Any) : null,
                MaxManaValue = e.TryGetProperty("maxManaValue", out var phmv) ? ParseQuantity(phmv) : null,
                AttachTo = e.TryGetProperty("attachTo", out var pfhat) ? ParseSubject(pfhat) : null,
                UpTo = e.TryGetProperty("upTo", out var phut) ? ParseQuantity(phut) : null,
                IfYouDo = e.TryGetProperty("ifYouDo", out var phyd) ? EffectList(phyd) : null,
            };
        if (e.TryGetProperty("destroyAllBut", out var dab)) return new DestroyAllButChosen(ParseFilter(dab, ControllerFilter.Any), Int("keep"));
        if (e.TryGetProperty("handToBottom", out _)) return e.GetProperty("handToBottom").ValueKind == JsonValueKind.String
            ? e.GetProperty("handToBottom").GetString() switch
            {
                "any" => new HandToBottom(0) { AnyNumber = true },
                "all" => new HandToBottom(HandToBottom.WholeHand),
                var other => throw new FormatException($"handToBottom: \"{other}\" isn't \"any\", \"all\" or a number"),
            } : new HandToBottom(Int("handToBottom"));
        if (e.TryGetProperty("tapAnyNumber", out var tan)) return new TapAnyNumber(ParseFilter(tan, ControllerFilter.You)) { Max = e.TryGetProperty("max", out var tanm) ? tanm.GetInt32() : 0 };
        if (Str("opponentChooses") is { } ocPrompt) return new OpponentChooses(ocPrompt, EffectList(e.GetProperty("yes")), EffectList(e.GetProperty("no")));
        // { "exileUntil": filter, "gains": [abilities] }: exile cards from the top of your library until you exile one matching the filter; that card gains the abilities.
        if (e.TryGetProperty("exileUntil", out var exu))
            return new ExileUntilGains(ParseFilter(exu, ControllerFilter.Any), e.TryGetProperty("gains", out var exg) ? Parse("{\"abilities\":" + exg.GetRawText() + "}").Abilities : Array.Empty<AbilityDefinition>());
        if (Value("castCopy") is { } castCopy)
            return new CastCopyOfExiled(castCopy) { Cost = Str("cost") is { } castCopyCost ? ManaCost.Parse(castCopyCost) : null, PayManaCost = Flag("payManaCost"), Must = Flag("must"), InPlace = Flag("inPlace"), CostLess = e.TryGetProperty("costLess", out var ccl) ? ccl.GetInt32() : 0,
                Times = e.TryGetProperty("times", out var cct) ? ParseQuantity(cct) : null };
        if (e.TryGetProperty("amass", out _))
        {
            var type = Str("type") ?? "Orc";
            var army = new CardDefinition
            {
                Name = $"{type} Army", Types = CardType.Creature, Subtypes = new[] { type, "Army" }, Power = 0, Toughness = 0, Colors = new[] { "B" },
                IsToken = true,
            };
            return new Amass(Qty("amass"), type, army, Subj("who", "you"));
        }
        if (e.TryGetProperty("tokens", out _))
            return new CreateTokens(ParseToken(e.GetProperty("token")), Qty("tokens"), Subj("for", "you"), Flag("tapped"))
            {
                Investigate = e.GetProperty("token") is { ValueKind: JsonValueKind.String } invTok && invTok.GetString() == "Clue",
                HasteUntilEndOfTurn = Flag("hasteUntilEndOfTurn"), Attacking = Flag("attacking") || Flag("attackingChosenDefender"), SacrificeAtEndOfCombat = Flag("sacrificeAtEndOfCombat"), ExileAtEndOfCombat = Flag("exileAtEndOfCombat"), SacrificeAtEndStepOfYourNextTurn = Flag("sacrificeAtEndStepOfYourNextTurn"),
                SacrificeAtYourNextUpkeep = Flag("sacrificeAtYourNextUpkeep"), WithTriggersOfExiledForCost = Flag("withTriggersOfExiledForCost"),
                AttackingEachOpponent = Flag("attackingEachOpponent"), AttackingChosenDefender = Flag("attackingChosenDefender"), BlockingTriggered = Flag("blockingTriggered"),
                AttackingTriggerDefender = Flag("attackingTriggerDefender"),
                ForEachOpponentMustAttack = Flag("forEachOpponentMustAttack"),
                AttachTo = e.TryGetProperty("attachTo", out var tat) ? ParseSubject(tat) : null,
                AttachToEach = Flag("attachToEach"),
                PowerAndToughness = e.TryGetProperty("size", out var tsz) ? ParseQuantity(tsz) : null,
                Stats = e.TryGetProperty("tokenPower", out var tkpw) ? (ParseQuantity(tkpw), ParseQuantity(e.GetProperty("tokenToughness"))) : null,
            };
        throw new FormatException($"Unknown effect {e.GetRawText()}.");
    }

    /// <summary>A card put onto the battlefield: tapped, under its owner's control, with counters, attached, and what it becomes.</summary>
    private static PutOntoBattlefield ParseEntering(JsonElement e, Subject what)
    {
        bool Flag(string name) => e.TryGetProperty(name, out var v) && v.GetBoolean();
        List<string>? Strings(string name) => e.TryGetProperty(name, out var v) ? v.EnumerateArray().Select(x => x.GetString()!).ToList() : null;
        return new PutOntoBattlefield(what, Flag("tapped"), Flag("ownerControl"))
        {
            Attacking = Flag("attacking") || Flag("attackingTriggeredPlayer"),
            AttackingTriggeredPlayer = Flag("attackingTriggeredPlayer"),
            Counters = e.TryGetProperty("counters", out var rcn) && rcn.ValueKind == JsonValueKind.Number ? rcn.GetInt32() : 0,
            CountersFrom = e.TryGetProperty("counters", out var rcq) && rcq.ValueKind != JsonValueKind.Number ? ParseQuantity(rcq) : null,
            CounterKind = ParseCounterKind(e.TryGetProperty("counterKind", out var rck) ? rck.GetString() : null),
            CounterKinds = e.TryGetProperty("counterKinds", out var rcks) ? rcks.EnumerateArray().Select(k => ParseCounterKind(k.GetString())).ToList() : null,
            AddSubtypes = Strings("addSubtypes"),
            AddColors = Strings("addColors"),
            AddKeywords = ParseKeywords(e),
            NoAbilities = Flag("noAbilities"),
            AttachTo = e.TryGetProperty("attachTo", out var at) ? ParseSubject(at) : null,
            Transformed = Flag("transformed"),
            ExileIfLeaves = Flag("exileIfLeaves"),
            Matching = e.TryGetProperty("matching", out var pobm) ? ParseFilter(pobm, ControllerFilter.Any) : null,
            PermanentCardsOnly = Flag("permanentCardsOnly"),
            SetTypes = e.TryGetProperty("setTypes", out var st) ? ParseTypes(st) : null,
            SetName = e.TryGetProperty("setName", out var esn) ? esn.GetString() : null,
            GrantsMana = e.TryGetProperty("grantsMana", out var egm) ? ParseManaTypes(egm.GetString()!) : null,
            AddTypes = e.TryGetProperty("addTypes", out var eat) ? ParseTypes(eat) : 0,
            SetSubtypes = Strings("setSubtypes"),
            AddAbilities = e.TryGetProperty("abilities", out var ab) ? Parse("{\"abilities\":" + ab.GetRawText() + "}").Abilities : null,
            SetPower = e.TryGetProperty("setPower", out var esp) ? esp.GetInt32() : null,
            SetToughness = e.TryGetProperty("setToughness", out var est) ? est.GetInt32() : null,
            FaceDown = Flag("faceDown"),
            FaceDownChoice = Flag("faceUpOrDown"),
            // "Face down … It's a Forest land": the face-down permanent's characteristics.
            FaceDownAs = e.TryGetProperty("faceDownAs", out var fda) ? ParseToken(fda) with { IsToken = false } : null,
        };
    }

    /// <summary>"any" (one of the five colors) or mana symbols "{C}" / "{R}{G}" (one of those types).</summary>
    private static IReadOnlyList<ManaType> ParseManaTypes(string text)
    {
        if (text == "any") return new[] { ManaType.White, ManaType.Blue, ManaType.Black, ManaType.Red, ManaType.Green };
        var pips = ManaCost.Parse(text).Pips;
        // The list is the choice of types: "{C}{C}" would silently make one mana.
        if (pips.Distinct().Count() < pips.Count) throw new FormatException($"\"{text}\" repeats a type of mana: use \"manaAmount\" for the amount.");
        return pips.ToList();
    }

    private static CounterKind ParseCounterKind(string? kind) => kind switch
    {
        null or "+1/+1" => CounterKind.PlusOnePlusOne,
        "-1/-1" => CounterKind.MinusOneMinusOne,
        "-0/-1" => CounterKind.MinusZeroMinusOne,
        _ => Enum.Parse<CounterKind>(kind.Replace(" ", "").Replace("-", ""), ignoreCase: true), // "first strike"
    };

    /// <summary>
    /// The Role tokens the rules define by name (rule 111.10): colorless Aura enchantment tokens with the Role subtype and "Enchant
    /// creature", written in script vocabulary.
    /// </summary>
    private static readonly Dictionary<string, string> RoleTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Cursed Role"] = """
            { "static": { "affects": "enchanted", "setPower": 1, "setToughness": 1 }, "text": "Enchanted creature is 1/1." }
            """,
        ["Monster Role"] = """
            { "static": { "affects": "enchanted", "pump": [1, 1], "keywords": ["Trample"] }, "text": "Enchanted creature gets +1/+1 and has trample." }
            """,
        ["Royal Role"] = """
            { "static": { "affects": "enchanted", "pump": [1, 1], "grantsWard": "{1}" }, "text": "Enchanted creature gets +1/+1 and has ward {1}." }
            """,
        ["Sorcerer Role"] = """
            { "static": { "affects": "enchanted", "pump": [1, 1], "grants": [ { "trigger": "attacks", "effects": [ { "scry": 1 } ], "text": "Whenever this creature attacks, scry 1." } ] },
              "text": "Enchanted creature gets +1/+1 and has \"Whenever this creature attacks, scry 1.\"" }
            """,
        ["Virtuous Role"] = """
            { "static": { "affects": "enchanted", "pump": [ { "count": { "types": ["enchantment"] } }, { "count": { "types": ["enchantment"] } } ] },
              "text": "Enchanted creature gets +1/+1 for each enchantment you control." }
            """,
        ["Wicked Role"] = """
            { "static": { "affects": "enchanted", "pump": [1, 1] }, "text": "Enchanted creature gets +1/+1." },
            { "trigger": "putIntoGraveyard", "effects": [ { "loseLife": 1, "who": "opponents" } ], "text": "When this Aura is put into a graveyard, each opponent loses 1 life." }
            """,
        ["Young Hero Role"] = """
            { "static": { "affects": "enchanted", "pump": [0, 0], "grants": [ { "trigger": "attacks", "if": { "sourceIs": { "maxToughness": 3 } }, "effects": [ { "counters": 1, "what": "self" } ],
                "text": "Whenever this creature attacks, if its toughness is 3 or less, put a +1/+1 counter on it." } ] },
              "text": "Enchanted creature has \"Whenever this creature attacks, if its toughness is 3 or less, put a +1/+1 counter on it.\"" }
            """,
    };

    private static readonly Dictionary<string, CardDefinition> RoleCache = new(StringComparer.OrdinalIgnoreCase);

    private static CardDefinition? RoleToken(string name)
    {
        if (!RoleTokens.TryGetValue(name, out var abilities)) return null;
        lock (RoleCache)
        {
            if (RoleCache.TryGetValue(name, out var cached)) return cached;
            using var list = JsonDocument.Parse("[" + abilities + "]");
            var text = string.Join("\n", list.RootElement.EnumerateArray().Select(a => a.GetProperty("text").GetString()).Prepend("Enchant creature"));
            var json = "{ \"name\": " + JsonSerializer.Serialize(RoleTokens.Keys.First(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)))
                       + ", \"types\": \"Enchantment — Aura Role\", \"colors\": [], \"aura\": \"creature\", \"text\": " + JsonSerializer.Serialize(text)
                       + ", \"abilities\": [" + abilities + "] }";
            using var doc = JsonDocument.Parse(json);
            return RoleCache[name] = ParseToken(doc.RootElement);
        }
    }

    /// <summary>A token described in full, or the name of a token the rules define (Treasure, Food, Clue, the Roles).</summary>
    private static CardDefinition ParseToken(JsonElement t)
    {
        if (t.ValueKind == JsonValueKind.String)
            return PredefinedTokens.ByName(t.GetString()!) ?? RoleToken(t.GetString()!) ?? throw new FormatException($"Unknown predefined token '{t}'.");
        var (supertypes, types, subtypes) = TypeLine.Parse(t.GetProperty("types").GetString()!);
        var abilities = t.TryGetProperty("abilities", out _) ? Parse(t.GetRawText()).Abilities : Array.Empty<AbilityDefinition>();
        return new CardDefinition
        {
            Name = t.GetProperty("name").GetString()!,
            Types = types,
            Supertypes = supertypes,
            Subtypes = subtypes,
            Power = t.TryGetProperty("power", out var p) ? p.GetInt32() : null,
            Toughness = t.TryGetProperty("toughness", out var th) ? th.GetInt32() : null,
            Keywords = t.TryGetProperty("keywords", out var k) ? k.EnumerateArray().Select(x => x.GetString()!).ToList() : Array.Empty<string>(),
            Colors = t.TryGetProperty("colors", out var c) ? c.EnumerateArray().Select(x => x.GetString()!).ToList() : Array.Empty<string>(),
            Abilities = abilities,
            // A land token with a basic land type has that type's mana ability (rule 305.6): a "Forest Tentacle land creature token" taps for {G}.
            // "{T}: Add {R} or {G}" on a token: "tapForMana": "{R}{G}".
            TapForMana = t.TryGetProperty("tapForMana", out var ttm) ? ParseManaTypes(ttm.GetString()!)
                : types.HasFlag(CardType.Land)
                ? subtypes.Select(s => s switch { "Plains" => (ManaType?)ManaType.White, "Island" => ManaType.Blue, "Swamp" => ManaType.Black, "Mountain" => ManaType.Red, "Forest" => ManaType.Green, _ => null })
                    .OfType<ManaType>().Distinct().ToList()
                : Array.Empty<ManaType>(),
            // A token with a mana cost (a Gingerbrute token has {1}).
            ManaCost = t.TryGetProperty("manaCost", out var tmc) ? ManaCost.Parse(tmc.GetString()!) : ManaCost.Zero,
            // "{T}, Sacrifice this token: Add three mana of any one color": "sacrificeForMana": true, "manaAmount": 3.
            SacrificeForMana = t.TryGetProperty("sacrificeForMana", out var tsm) && tsm.GetBoolean(),
            ManaAmount = t.TryGetProperty("manaAmount", out var tma) ? tma.GetInt32() : 1,
            OracleText = t.TryGetProperty("text", out var text) ? text.GetString() ?? "" : "",
            IsToken = true,
            // "This token's power and toughness are each equal to …": a characteristic-defining ability (rule 604.3).
            PowerFrom = t.TryGetProperty("powerFrom", out var tpf) ? ParseQuantity(tpf) : null,
            ToughnessFrom = t.TryGetProperty("toughnessFrom", out var ttf) ? ParseQuantity(ttf) : null,
            Toxic = t.TryGetProperty("toxic", out var ttx) ? ttx.GetInt32() : 0,
            Devour = t.TryGetProperty("devour", out var tdv) ? tdv.GetInt32() : 0,
            // An Aura token ("a white Aura enchantment token named Contract … The token has enchant creature").
            EnchantTarget = t.TryGetProperty("aura", out var tau) ? ParseTarget(tau) : null,
            // "This token saddles Mounts and crews Vehicles as though its power were 2 greater."
            CrewPowerBonus = t.TryGetProperty("crewsAsThoughPowerGreater", out var tcb) ? tcb.GetInt32() : 0,
            CrewPowerBonusCrewOnly = t.TryGetProperty("crewOnly", out var tco) && tco.GetBoolean(),
            // "Permanents can't phase in."
            PermanentsCantPhaseIn = t.TryGetProperty("permanentsCantPhaseIn", out var tcp) && tcp.GetBoolean(),
        };
    }
}
