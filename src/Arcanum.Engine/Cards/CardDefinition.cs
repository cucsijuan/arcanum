// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Mana;

namespace Arcanum.Engine.Cards;

/// <summary>A choice made as a permanent enters (rule 614.12).</summary>
/// <summary>One "if …, it enters with …" bonus of <see cref="CardDefinition.EntersWithIf"/>.</summary>
public sealed record EnterBonus(Abilities.Condition If, int Counters, IReadOnlyList<Keyword> Keywords, IReadOnlyList<Abilities.AbilityDefinition> Abilities)
{
    /// <summary>Counters of other kinds it enters with ("a trample counter on it").</summary>
    public IReadOnlyList<(Abilities.CounterKind Kind, int Count)> OtherCounters { get; init; } = Array.Empty<(Abilities.CounterKind, int)>();
}

public enum EnterChoice { None, Color, CreatureType, CardName, OddOrEven, PayLifeOrTapped, RevealOrTapped, BeholdOrTapped, BasicLandType, LookAtOpponentsHandThenCardName, NonbasicLandCardName, Creature, CounterOnPermanent,
    /// <summary>"As this enters, each opponent reveals their hand. You choose the name of a nonland card revealed this way."</summary>
    OpponentsRevealHandsThenNonlandName,
    /// <summary>"As this creature enters, choose a player" (any player, yourself included): <see cref="State.Card.ChosenPlayer"/>.</summary>
    Player,
    /// <summary>"As this creature enters, choose an opponent" (<see cref="State.Card.ChosenPlayer"/>); the counters it enters with may count what that player controls.</summary>
    Opponent,
    /// <summary>"As this enters, choose Khans or Dragons": one of <see cref="CardDefinition.EnterOptions"/>.</summary>
    Option,
    /// <summary>"As this enters, choose a number."</summary>
    Number,
    /// <summary>"As this enters, choose a card type."</summary>
    CardType,
    /// <summary>"As this enters, choose a nonland card name."</summary>
    NonlandCardName, LandType,
    /// <summary>"As this enters, choose two colors" (<see cref="State.Card.ChosenColors"/>).</summary>
    TwoColors,
    /// <summary>"You may reveal a [kind] card from your hand. If you do or if you control a [kind], this enters with a +1/+1 counter on it."</summary>
    RevealForCounters,
    /// <summary>"As this enters, choose a noncreature, nonland card name."</summary>
    NoncreatureNonlandCardName }

/// <summary>Replacement and rule-changing effects a permanent has while on the battlefield (rule 614).</summary>
[Flags]
public enum Replacements : long
{
    None = 0,
    /// <summary>Sources you control deal double damage to opponents and their permanents.</summary>
    DoubleDamageToOpponents = 1,
    /// <summary>Creatures you control deal double damage.</summary>
    DoubleCreatureDamage = 2,
    /// <summary>Effects create twice as many tokens under your control.</summary>
    DoubleTokens = 4,
    /// <summary>Twice as many counters are put on permanents you control.</summary>
    DoubleCounters = 8,
    /// <summary>Prevent all combat damage dealt to and by this creature.</summary>
    PreventCombatDamageToAndBySelf = 16,
    /// <summary>Prevent all noncombat damage that would be dealt to other creatures you control.</summary>
    PreventNoncombatDamageToYourOtherCreatures = 32,
    /// <summary>If you would gain life, you gain that much plus 1.</summary>
    ExtraLifeGain = 64,
    /// <summary>You can't lose the game and your opponents can't win.</summary>
    YouCantLose = 128,
    /// <summary>Instant and sorcery cards that would go to a graveyard from anywhere are exiled instead.</summary>
    ExileInstantsAndSorceries = 256,
    /// <summary>Creatures your opponents control enter tapped.</summary>
    OpponentsCreaturesEnterTapped = 512,
    /// <summary>If this card would be put into a graveyard from anywhere, it is shuffled into its owner's library instead (works in any zone).</summary>
    ShuffleIntoLibraryInsteadOfGraveyard = 1024,
    /// <summary>You may cast spells as though they had flash.</summary>
    YourSpellsHaveFlash = 2048,
    /// <summary>Your instant and sorcery spells can't be countered.</summary>
    YourInstantsAndSorceriesCantBeCountered = 4096,
    /// <summary>You have no maximum hand size.</summary>
    NoMaximumHandSize = 8192,
    /// <summary>You may cast spells from your hand without paying their mana costs.</summary>
    CastFromHandFree = 16384,
    /// <summary>You may cast creature spells from the top of your library (and look at it any time), spending mana of any type on them.</summary>
    CreaturesFromLibraryTop = 32768,
    /// <summary>During your turn, you may play cards you don't own with stash counters from exile, spending mana of any type.</summary>
    PlayStashedCards = 65536,
    /// <summary>During each of your turns, you may play a land and cast a permanent spell of each permanent type from your graveyard.</summary>
    PermanentsFromGraveyard = 131072,
    /// <summary>Activated abilities of sources with the name chosen as this entered can't be activated unless they're mana abilities.</summary>
    StopsChosenNameAbilities = 262144,
    /// <summary>Each other Angel you control enters with an additional +1/+1 counter for each Angel you already control.</summary>
    AngelsEnterWithCounters = 524288,
    /// <summary>You may play an additional land on each of your turns (while <see cref="CardDefinition.AdditionalLandPlayIf"/> holds).</summary>
    AdditionalLandPlay = 1048576,
    /// <summary>If you would draw a card except the first one you draw in each of your draw steps, draw two cards instead.</summary>
    DrawTwoExceptFirstInDrawStep = 2097152,
    /// <summary>If a creature an opponent controls would die, exile it instead (its "When you do" ability then triggers).</summary>
    OpponentsCreaturesExiledInsteadOfDying = 4194304,
    /// <summary>If you would create a Food token, instead create a Food token and a Treasure token.</summary>
    FoodAlsoTreasure = 8388608,
    /// <summary>You may look at the top card of your library and cast creature spells from there (paying normally).</summary>
    CastCreaturesFromLibraryTop = 16777216,
    /// <summary>If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead.</summary>
    ExtraFoodWithTokens = 1L << 25,
    /// <summary>If you would draw a card while you have no cards in hand, draw two cards instead.</summary>
    DrawTwoWithEmptyHand = 1L << 26,
    /// <summary>If you would gain life while you have 5 or less life, you gain twice that much life instead.</summary>
    DoubleLifeGainAtFiveOrLess = 1L << 27,
    /// <summary>You don't lose unspent green mana as steps and phases end.</summary>
    KeepGreenMana = 1L << 28,
    /// <summary>If +1/+1 counters would be put on an Army, Goblin, or Orc you control, that many plus one are put on it instead.</summary>
    ExtraCounterOnArmiesGoblinsOrcs = 1L << 29,
    /// <summary>During your turn, prevent all damage that would be dealt to this permanent.</summary>
    PreventDamageToSelfDuringYourTurn = 1L << 30,
    /// <summary>During your turn, you may activate equip abilities any time you could cast an instant.</summary>
    EquipAtInstantSpeedOnYourTurn = 1L << 31,
    /// <summary>If a legendary permanent or an artifact entering or leaving the battlefield causes a triggered ability of a permanent you control to trigger, it triggers an additional time.</summary>
    ExtraTriggersFromLegendariesAndArtifactsMoving = 1L << 32,
    /// <summary>Mana of any type can be spent to activate this permanent's abilities.</summary>
    AnyManaForItsAbilities = 1L << 33,
    /// <summary>If an opponent would draw a card except the first one they draw in each of their draw steps, instead that player skips that draw and you draw a card.</summary>
    StealsOpponentsExtraDraws = 1L << 36,
    /// <summary>You may look at the top card of your library any time.</summary>
    LookAtLibraryTop = 1L << 37,
    /// <summary>As long as an opponent controls more lands than you, you may play lands from the top of your library.</summary>
    PlayLandsFromLibraryTopWhileBehind = 1L << 38,
    /// <summary>"If a source an opponent controls would deal damage to you, prevent 1 of that damage."</summary>
    PreventOneDamageFromOpponentsSources = 1L << 39,
    /// <summary>"If damage would be dealt to this creature, prevent that damage and remove that many +1/+1 counters from it."</summary>
    PreventDamageRemoveCounters = 1L << 40,
    /// <summary>"Your opponents play with their hands revealed": this permanent's controller sees its opponents' hands.</summary>
    OpponentsPlayWithHandsRevealed = 1L << 41,
    /// <summary>"Play with the top card of your library revealed": every player sees its controller's top card.</summary>
    PlayWithTopCardRevealed = 1L << 42,
    /// <summary>You can't win the game and your opponents can't lose the game.</summary>
    OpponentsCantLoseYouCantWin = 1L << 34,
    /// <summary>If you control a creature, damage that would reduce your life total to less than 1 reduces it to 1 instead.</summary>
    DamageCantReduceYourLifeBelowOne = 1L << 35,
    /// <summary>"You may play lands from your graveyard" (no limit besides the land plays allowed).</summary>
    LandsFromGraveyard = 1L << 43,
    /// <summary>"If you would gain life, you gain twice that much life instead."</summary>
    DoubleLifeGain = 1L << 52,
    /// <summary>"If an opponent would gain life, that player loses that much life instead."</summary>
    OpponentsLifeGainBecomesLoss = 1L << 53,
    /// <summary>"If this creature would die, exile it instead."</summary>
    ExileInsteadOfDying = 1L << 54,
    /// <summary>"If a nontoken creature an opponent controls would die, instead exile that card" (and the "creatureExiledInstead" trigger).</summary>
    OpponentsNontokenCreaturesExiledInsteadOfDying = 1L << 55,
    /// <summary>"You don't lose unspent red mana as steps and phases end."</summary>
    KeepRedMana = 1L << 56,
    /// <summary>"Whenever you tap a permanent for {C}, add an additional {C}."</summary>
    ExtraColorlessWhenTappedForColorless = 1L << 57,
    /// <summary>"Whenever you tap a land for {C}, add an additional {C}."</summary>
    ExtraColorlessWhenLandTappedForColorless = 1L << 44,
    /// <summary>"The first time you flip one or more coins each turn, those coins come up heads and you win those flips."</summary>
    FirstCoinFlipEachTurnWins = 1L << 45,
    /// <summary>"If an opponent would mill one or more cards, they mill that many cards plus four instead."</summary>
    OpponentsMillFourMore = 1L << 46,
    /// <summary>"If a nontoken creature an opponent controls would die, instead exile it and you gain 2 life" (the card remembers it was exiled with this).</summary>
    OpponentsNontokenCreaturesExiledGainTwoLife = 1L << 47,
    /// <summary>"Damage isn't removed from this creature during cleanup steps."</summary>
    DamageNotRemovedInCleanup = 1L << 48,
    /// <summary>"All damage that would be dealt to you and other permanents you control is dealt to this creature instead."</summary>
    RedirectYourDamageToSelf = 1L << 49,
    /// <summary>"If a Wizard you control would deal damage to a permanent or player, it deals double that damage instead."</summary>
    DoubleWizardDamage = 1L << 50,
    /// <summary>"If one or more +1/+1 counters would be put on a creature you control, twice that many are put on it instead."</summary>
    DoubleCreaturePlusOneCounters = 1L << 51,
    /// <summary>"If one or more tokens would be created under your control, those tokens plus a 1/1 green Frog creature token are created instead."</summary>
    ExtraFrogWithTokens = 1L << 58,
    /// <summary>"If a land or Bird you control entering the battlefield causes a triggered ability of a permanent you control to trigger, it triggers an additional time."</summary>
    ExtraTriggersFromLandsAndBirdsEntering = 1L << 59,
    /// <summary>"You have protection from each of your opponents" (rule 702.16j).</summary>
    YouHaveProtectionFromOpponents = 1L << 60,
    /// <summary>"Lands you control enter untapped."</summary>
    YourLandsEnterUntapped = 1L << 61,
    /// <summary>"If a card or token would be put into your graveyard from anywhere, exile it instead."</summary>
    ExileInsteadOfYourGraveyard = 1L << 62,
    /// <summary>"If a permanent entering causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time."</summary>
    ExtraTriggersFromPermanentsEntering = 1L << 63,
}

/// <summary>
/// Immutable characteristics of a card as printed (oracle). Shared by every instance of the card.
/// </summary>
public sealed partial record CardDefinition
{
    public required string Name { get; init; }

    /// <summary>Stable identity of the card's rules text across printings, used to find its ability script.</summary>
    public string? OracleId { get; init; }
    public ManaCost ManaCost
    {
        get => _manaCost;
        init { _manaCost = value; _colorList = null; }
    }

    private ManaCost _manaCost = ManaCost.Zero;

    /// <summary>
    /// The card has no mana cost (a suspend card printed without one): its mana cost is unpayable, so it can be cast only without paying it
    /// or for an alternative cost that isn't based on its mana cost (rules 118.6, 202.1b).
    /// </summary>
    public bool NoManaCost { get; init; }
    public CardType Types { get; init; }
    public Supertype Supertypes { get; init; }
    public IReadOnlyList<string> Subtypes { get; init; } = Array.Empty<string>();
    public int? Power { get; init; }
    public int? Toughness { get; init; }

    /// <summary>Printed loyalty (planeswalkers): it enters with that many loyalty counters (rule 306.5b).</summary>
    public int? Loyalty { get; init; }

    /// <summary>An emblem: an object in the command zone with abilities that work from there (rule 114).</summary>
    public bool IsEmblem { get; init; }
    public string OracleText { get; init; } = "";

    /// <summary>Keyword abilities printed on the card (e.g. "Flying"), as listed by the card data source.</summary>
    public IReadOnlyList<string> Keywords
    {
        get => _keywords;
        init { _keywords = value; _parsedKeywords = null; } // "with" copies the cache: reset it
    }

    private IReadOnlyList<string> _keywords = Array.Empty<string>();

    /// <summary>
    /// Mana this permanent can add with an intrinsic "{T}: Add one mana of these types" ability.
    /// Card data fills it from basic land types and simple "{T}: Add ..." rules text.
    /// </summary>
    public IReadOnlyList<ManaType> TapForMana { get; init; } = Array.Empty<ManaType>();

    /// <summary>Mana added per activation of its mana ability, all of one chosen type ("{T}: Add {C}{C}").</summary>
    public int ManaAmount { get; init; } = 1;

    /// <summary>Mana added per activation, worked out continuously ("Add {G} for each Elf you control").</summary>
    public Quantity? ManaAmountFrom { get; init; }

    /// <summary>Its mana ability adds mana of the color chosen as it entered.</summary>
    public bool ManaFromChosenColor { get; init; }

    /// <summary>"{T}: Add {R} or one mana of the chosen color": the chosen color is one more type its mana ability can add.</summary>
    public bool ManaAlsoChosenColor { get; init; }

    /// <summary>An Aura: "Whenever enchanted land is tapped for mana, its controller adds an additional {G}."</summary>
    public bool EnchantedLandExtraGreen { get; init; }

    /// <summary>"Whenever you tap a Forest for mana, add an additional {G}."</summary>
    public bool YourForestsExtraGreen { get; init; }

    /// <summary>"Whenever you tap a land for mana, add {G}."</summary>
    public bool YourLandsExtraGreen { get; init; }

    /// <summary>"Whenever you tap a land for mana while you're the monarch, add an additional one mana of any color" (a triggered mana ability).</summary>
    public bool YourLandsExtraAnyColorWhileMonarch { get; init; }

    /// <summary>"If a source would deal damage to another [filter] you control, prevent all but 1 of that damage."</summary>
    public ObjectFilter? PreventAllButOneToYourOthers { get; init; }

    /// <summary>"If a source would deal damage to you or a [filter] you control, prevent all but 1 of that damage" (itself included).</summary>
    public ObjectFilter? PreventAllButOneToYouAnd { get; init; }

    /// <summary>"If a creature you control would explore, instead it explores, then it explores again."</summary>
    public bool YourCreaturesExploreTwice { get; init; }

    /// <summary>"If a creature dying causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time."</summary>
    public bool YourDyingTriggersExtra { get; init; }

    /// <summary>"Whenever you tap a Swamp for mana, add an additional {B}."</summary>
    public bool YourSwampsExtraBlack { get; init; }

    /// <summary>"Each opponent can't draw more than one card each turn."</summary>
    public bool OpponentsDrawAtMostOne { get; init; }

    /// <summary>"Can't attack unless you return a [filter] you control to its owner's hand": a cost to attack (rule 508.1g).</summary>
    public Abilities.ObjectFilter? AttackCostReturn { get; init; }

    /// <summary>"Can't be blocked unless all creatures defending player controls block it."</summary>
    public bool CantBeBlockedUnlessAllBlock { get; init; }

    /// <summary>"Each player can't draw more than one card each turn."</summary>
    public bool PlayersDrawAtMostOne { get; init; }

    /// <summary>"Creatures you control are every creature type", and so are your creature spells and creature cards elsewhere.</summary>
    public bool YourCreaturesAreEveryType { get; init; }

    /// <summary>"Creature spells you cast gain offspring {2} as you cast them."</summary>
    public ManaCost? CreatureSpellsGainOffspring { get; init; }

    /// <summary>"The first spell you cast each turn that mana from a Treasure was spent to cast has cascade."</summary>
    public bool FirstTreasureSpellHasCascade { get; init; }

    /// <summary>"The first spell you cast each turn has cascade" (rule 702.85).</summary>
    public bool FirstSpellEachTurnHasCascade { get; init; }

    /// <summary>"Choose a color other than red": the color letter the choice made as it enters excludes.</summary>
    public string? ChosenColorExcept { get; init; }

    /// <summary>"Choose artifact, creature, enchantment, instant, or sorcery": the card types offered for <see cref="EnterChoice.CardType"/> (all when null).</summary>
    public IReadOnlyList<CardType>? ChoosableCardTypes { get; init; }

    /// <summary>"Choose a card type shared among two exiled cards used to craft it": the types offered are those two or more of them have.</summary>
    public bool ChooseCardTypeSharedByExiled { get; init; }
    /// <summary>"As this enters, look at an opponent's hand, then choose a card type".</summary>
    public bool LookAtOpponentsHandBeforeChoice { get; init; }

    /// <summary>"As this enters, choose a color / creature type."</summary>
    public EnterChoice ChooseOnEnter { get; init; }

    /// <summary>"Choose a number between 1 and 10": the range of a <see cref="EnterChoice.Number"/> choice (0 to 99 when the card names none).</summary>
    public (int Min, int Max) EnterNumberRange { get; init; } = (0, 99);

    /// <summary>"As this enters, put a [kind] counter on a [permanent matching the filter] you control" (see <see cref="EnterCounterKind"/>).</summary>
    public ObjectFilter? EnterCounterOn { get; init; }
    public Abilities.CounterKind EnterCounterKind { get; init; }

    /// <summary>"This enters with a [kind] counter for each creature you control of the chosen type."</summary>
    public Abilities.CounterKind? CountersPerChosenType { get; init; }

    /// <summary>Further mana abilities besides <see cref="TapForMana"/> (e.g. a restricted "Add one mana of any color").</summary>
    public IReadOnlyList<ManaOption> ExtraManaOptions { get; init; } = Array.Empty<ManaOption>();

    /// <summary>Its mana ability also sacrifices it: "{T}, Sacrifice this artifact: Add one mana of any color."</summary>
    public bool SacrificeForMana { get; init; }

    /// <summary>What an instant or sorcery does (null for permanents and spells without effects).</summary>
    public SpellAbility? Spell { get; init; }

    /// <summary>Activated and triggered abilities of the permanent.</summary>
    public IReadOnlyList<AbilityDefinition> Abilities { get; init; } = Array.Empty<AbilityDefinition>();

    /// <summary>For an Aura: what it can enchant; casting it targets one such object (rule 303.4a).</summary>
    public TargetSpec? EnchantTarget { get; init; }

    /// <summary>Replacement effect "This permanent enters tapped" (rule 614.1c).</summary>
    public bool EntersTapped { get; init; }

    /// <summary>Replacement effect "This creature enters with N +1/+1 counters on it" (rule 614.1c).</summary>
    public int EntersWithCounters { get; init; }

    /// <summary>"Enters with X +1/+1 counters, where X is ..." worked out as it enters.</summary>
    public Quantity? EntersWithCountersFrom { get; init; }

    /// <summary>The <see cref="EntersWithCounters"/> replacement applies only if this holds ("if you attacked this turn", "if it was kicked").</summary>
    public Condition? EntersWithCountersIf { get; init; }

    /// <summary>"Enters with two +1/+1 counters and a lifelink counter on it": counters of other kinds it enters with too (same condition).</summary>
    public IReadOnlyList<(Abilities.CounterKind Kind, int Count)>? EntersWithMoreCounters { get; init; }

    /// <summary>
    /// "If this creature was kicked with its {1}{G} kicker, it enters with two +1/+1 counters on it and with trample": each bonus whose
    /// condition holds as it enters (rule 614.1c) gives +1/+1 counters, and keywords and abilities it keeps while it stays on the battlefield.
    /// </summary>
    public IReadOnlyList<EnterBonus>? EntersWithIf { get; init; }

    /// <summary>"If a spell or ability an opponent controls causes you to discard this card, put it onto the battlefield instead."</summary>
    public bool OntoBattlefieldIfOpponentMakesYouDiscard { get; init; }

    /// <summary>"If a spell or ability an opponent controls causes you to discard a card, you may reveal that card and put it on top of your library instead of putting it anywhere else."</summary>
    public bool TopOfLibraryIfOpponentMakesYouDiscard { get; init; }

    /// <summary>The creature's own "if this creature would die, put it on the bottom of its owner's library instead".</summary>
    public bool LibraryBottomInsteadOfDying { get; init; }

    /// <summary>"This creature enters with X +1/+1 counters on it" (X as chosen when it was cast).</summary>
    public bool EntersWithXCounters { get; init; }

    /// <summary>"Enters with twice X +1/+1 counters": how many counters per point of X (with <see cref="EntersWithXCounters"/>).</summary>
    public int XCountersMultiplier { get; init; } = 1;

    /// <summary>"If X is N or more, it enters with an additional X +1/+1 counters on it": that N (0: none).</summary>
    public int ExtraXCountersIfXAtLeast { get; init; }

    /// <summary>Colors for objects without a mana cost to derive them from (tokens). Letters W, U, B, R, G.</summary>
    public IReadOnlyList<string> Colors
    {
        get => _colors;
        init { _colors = value; _colorList = null; }
    }

    private IReadOnlyList<string> _colors = Array.Empty<string>();

    /// <summary>
    /// Identifies the exact picture of this object in the content module's image source (e.g. a token's printing),
    /// for objects whose name alone is ambiguous. Null: look the image up by name.
    /// </summary>
    public string? ImageKey { get; init; }

    /// <summary>A token that's a copy of a card: its picture is that card's, looked up by name like a card's.</summary>
    public bool ImageByName { get; init; }

    /// <summary>A foil copy (how it looks only: a deck can ask for foil copies of printings that exist in foil).</summary>
    public bool Foil { get; init; }

    /// <summary>A surge foil copy (how it looks only).</summary>
    public bool Surge { get; init; }

    /// <summary>A foil-etched copy (how it looks only).</summary>
    public bool Etched { get; init; }

    /// <summary>The special treatment of a foil copy ("ripple", "galaxy", "halo", ...), or null (how it looks only).</summary>
    public string? SpecialFoil { get; init; }

    /// <summary>"This spell can't be countered."</summary>
    public bool CantBeCountered { get; init; }

    /// <summary>"If X is 5 or more, this spell can't be countered": the least X (null: never).</summary>
    public int? CantBeCounteredIfXAtLeast { get; init; }

    /// <summary>"This spell can't be copied."</summary>
    public bool CantBeCopied { get; init; }

    /// <summary>"You have hexproof." (while this permanent is on the battlefield)</summary>
    public bool GivesControllerHexproof { get; init; }

    /// <summary>"You have shroud": its controller can't be the target of spells or abilities (rule 702.18).</summary>
    public bool GivesControllerShroud { get; init; }

    /// <summary>"Your opponents and permanents your opponents control with hexproof can be the targets of spells and abilities you control as
    /// though they didn't have hexproof."</summary>
    public bool IgnoresOpponentsHexproof { get; init; }

    /// <summary>"Reveal the first card you draw on each of your turns" (with <c>youRevealFirstDraw</c> triggers).</summary>
    public bool RevealsFirstDrawEachTurn { get; init; }

    /// <summary>"As long as [condition], you … have hexproof": <see cref="GivesControllerHexproof"/> only while this holds.</summary>
    public Abilities.Condition? GivesControllerHexproofWhile { get; init; }

    /// <summary>"Hexproof from [color]": colors (W, U, B, R, G) of opponents' sources that can't target it.</summary>
    public IReadOnlyList<string> HexproofFromColors { get; init; } = Array.Empty<string>();

    /// <summary>"Players can't gain life." (while this permanent is on the battlefield)</summary>
    public bool PlayersCantGainLife { get; init; }

    /// <summary>"While voting, you get an additional vote": extra votes its controller casts with their own vote (rule 701.38).</summary>
    public int AdditionalVotes { get; init; }

    /// <summary>"Your opponents can't gain life."</summary>
    public bool OpponentsCantGainLife { get; init; }

    /// <summary>Multikicker (702.33c), replicate (702.56), squad (702.157): additional costs that may be paid any number of times.</summary>
    public ManaCost? Multikicker { get; init; }
    public ManaCost? Replicate { get; init; }

    /// <summary>"Replicate—Pay {E}{E}{E}": a replicate cost of that much energy (0: none).</summary>
    public int ReplicateEnergy { get; init; }
    public ManaCost? Squad { get; init; }

    /// <summary>
    /// Offspring (702.175a): "You may pay an additional [cost] as you cast this spell" and "When this permanent enters, if its
    /// offspring cost was paid, create a token that's a copy of it, except it's 1/1." The trigger is one of its abilities.
    /// </summary>
    public ManaCost? Offspring { get; init; }

    /// <summary>
    /// "Harmonize [cost]" (rule 702.180): "You may cast this card from your graveyard by paying [cost] rather than its mana cost"; cast
    /// that way, it's exiled instead of going anywhere else when it leaves the stack. As an additional cost, the caster may tap an
    /// untapped creature they control to reduce the cost by {X}, where X is that creature's power.
    /// </summary>
    public ManaCost? Harmonize { get; init; }

    /// <summary>
    /// "Beam me up [cost]": you may cast this card from your graveyard for [cost] if you also return a creature you control to its
    /// owner's hand; the spell is exiled whenever it leaves the stack.
    /// </summary>
    public ManaCost? BeamMeUp { get; init; }

    /// <summary>
    /// Dredge N (rule 702.52a): "If you would draw a card, you may mill N cards instead. If you do, return this card from your graveyard to your
    /// hand." Only with at least N cards in the library (702.52b).
    /// </summary>
    public int Dredge { get; init; }

    /// <summary>"Land cards in your graveyard have dredge 2": the dredge this permanent gives its controller's graveyard lands (0: none).</summary>
    public int GraveyardLandsHaveDredge { get; init; }

    /// <summary>
    /// Paradigm (rule 702.192a): "If this is the first time a spell you control with this spell's name has resolved this game, at the
    /// beginning of each of your precombat main phases for the rest of the game, create a copy of this object in exile. You may cast the
    /// copy without paying its mana cost" and "Exile this spell."
    /// </summary>
    public bool Paradigm { get; init; }

    /// <summary>
    /// Epic (rule 702.50a): as the spell resolves, "for the rest of the game, you can't cast spells" and "at the beginning of each of your
    /// upkeeps for the rest of the game, copy this spell except for its epic ability. If the spell has any targets, you may choose new
    /// targets for the copy."
    /// </summary>
    public bool Epic { get; init; }

    /// <summary>
    /// Offering (rule 702.48a): "You may cast this card any time you could cast an instant by sacrificing a [filter] permanent. If you do, the
    /// total cost to cast this card is reduced by the sacrificed permanent's mana cost."
    /// </summary>
    public Abilities.ObjectFilter? Offering { get; init; }

    /// <summary>"Counters remain on this as it moves to any zone other than a player's hand or library."</summary>
    public bool CountersRemainExceptHandOrLibrary { get; init; }

    /// <summary>
    /// Cipher (rule 702.99a): as the spell's last instruction, if it's represented by a card, its controller may exile it encoded on a creature
    /// they control; that creature has "Whenever this creature deals combat damage to a player, you may cast a copy of the encoded card without
    /// paying its mana cost" for as long as the card stays in exile and the creature on the battlefield.
    /// </summary>
    public bool Cipher { get; init; }

    /// <summary>
    /// For a Class whose card-wide rules (replacement effects, damage bonuses and the like) are printed in a level section: that
    /// level (rule 716.2c). Below it the permanent has none of them. 0: they always apply.
    /// </summary>
    public int CardRulesClassLevel { get; init; }

    /// <summary>"If you would put one or more counters on a permanent or player, put twice that many of each of those kinds of counters on that permanent or player instead."</summary>
    public bool DoublesCountersYouPut { get; init; }

    /// <summary>"If one or more counters would be put on a [filter] you control, twice that many of each of those kinds of counters are put on it instead."</summary>
    public Abilities.ObjectFilter? DoublesCountersOnYour { get; init; }

    /// <summary>
    /// "If you would put one or more [charge] counters on [an artifact] you control, put twice that many … instead": only counters its
    /// controller puts, on their permanents matching this filter (of <see cref="DoublesCountersYouPutKind"/> only, when set).
    /// </summary>
    public Abilities.ObjectFilter? DoublesCountersYouPutOnYour { get; init; }

    /// <summary>The one kind of counter <see cref="DoublesCountersYouPutOnYour"/> doubles (null: every kind).</summary>
    public CounterKind? DoublesCountersYouPutKind { get; init; }

    /// <summary>"Damage can't be prevented" (a static ability of the permanent).</summary>
    public bool DamageCantBePrevented { get; init; }

    /// <summary>"Each creature you control with toughness greater than its power stations permanents using its toughness rather than its power."</summary>
    public bool StationsWithToughness { get; init; }

    /// <summary>"Combat damage can't be prevented."</summary>
    public bool CombatDamageCantBePrevented { get; init; }

    /// <summary>"Creature spells you control can't be countered."</summary>
    public bool YourCreatureSpellsCantBeCountered { get; init; }

    /// <summary>"Enchantment spells you control can't be countered".</summary>
    public bool YourEnchantmentSpellsCantBeCountered { get; init; }

    /// <summary>"Instant and sorcery spells you control have lifelink."</summary>
    public bool YourInstantSorcerySpellsHaveLifelink { get; init; }

    /// <summary>"[Matching] spells you control have lifelink" ("Lesson spells you control have lifelink").</summary>
    public Abilities.ObjectFilter? YourSpellsHaveLifelink { get; init; }

    /// <summary>"If you controlled a Faerie as you cast this spell": checked as it is cast, read with the "asCastConditionHeld" condition.</summary>
    public Abilities.Condition? AsCastCondition { get; init; }

    /// <summary>A quantity worked out as this spell is cast, read back on resolution with the quantity <c>"asCastQuantity"</c>.</summary>
    public Abilities.Quantity? AsCastQuantity { get; init; }

    /// <summary>
    /// "As an additional cost to cast this spell, you may sacrifice any number of [filter]. This spell costs {1} less to cast for
    /// each permanent sacrificed this way."
    /// </summary>
    public Abilities.ObjectFilter? CastSacrificeAny { get; init; }

    /// <summary>"As an additional cost to cast this spell, you may exile any number of [filter] cards from your hand."</summary>
    public Abilities.ObjectFilter? CastExileFromHandAny { get; init; }

    /// <summary>"As an additional cost to cast this spell, you may tap any number of untapped [filter] you control" ({1} less each).</summary>
    public Abilities.ObjectFilter? CastTapAny { get; init; }

    /// <summary>With <see cref="CastExileFromHandAny"/>: the generic mana each exiled card takes off the cost.</summary>
    public int ExileFromHandAnyReductionEach { get; init; } = 2;

    /// <summary>With <see cref="CastSacrificeAny"/>: the sacrifices don't reduce the cost ("you may sacrifice one or more creatures").</summary>
    public bool SacrificeAnyNoReduction { get; init; }

    /// <summary>"When you do, copy this spell for each creature sacrificed this way" (with <see cref="CastSacrificeAny"/>).</summary>
    public bool CopyPerSacrificed { get; init; }

    /// <summary>"During your turn, you may cast instant and sorcery spells from your graveyard by paying 1 life in addition to their other costs."</summary>
    public Abilities.ObjectFilter? GraveyardCastFilter { get; init; }
    public Abilities.ExtraCost? GraveyardCastExtra { get; init; }
    public Abilities.Condition? GraveyardCastWhile { get; init; }
    /// <summary>With <see cref="GraveyardCastFilter"/>: "if you cast a spell this way, that creature enters with a finality counter on it".</summary>
    public bool GraveyardCastRightFinality { get; init; }

    /// <summary>Dash (702.109): cast for this cost, it gains haste and returns to its owner's hand at the next end step.</summary>
    public ManaCost? Dash { get; init; }

    /// <summary>Warp (702.185): cast from the hand for this cost, it's exiled at the next end step and its owner may cast it from exile on a later turn.</summary>
    public ManaCost? Warp { get; init; }

    /// <summary>"Warp—{B}, Pay 2 life": life paid along with the warp cost.</summary>
    public int WarpLife { get; init; }

    /// <summary>"You may cast this card from your graveyard using its warp ability."</summary>
    public bool WarpFromGraveyard { get; init; }

    /// <summary>"The first spell each player casts during each of their turns may be cast without paying its mana cost."</summary>
    public bool FirstSpellEachTurnFree { get; init; }

    /// <summary>"You may pay N {E} rather than pay the mana cost for permanent spells you cast" (0: no).</summary>
    public int PermanentSpellsForEnergy { get; init; }

    /// <summary>
    /// "You may cast creature spells with mana value 3 or less by paying {E} rather than paying their mana costs. If you cast a spell this way,
    /// you may cast it as though it had flash": the spells, the energy and whether it gives flash.
    /// </summary>
    public SpellsForEnergyGrant? SpellsForEnergy { get; init; }

    /// <summary>"Each other colorless creature you control has bloodthirst 2": the creatures matching <see cref="OthersBloodthirstFilter"/> enter with that many +1/+1 counters if an opponent was dealt damage this turn (rule 702.54a).</summary>
    public int OthersBloodthirst { get; init; }
    public Abilities.ObjectFilter? OthersBloodthirstFilter { get; init; }

    /// <summary>"You may collect evidence N rather than pay the mana cost for spells you cast" (0: no).</summary>
    public int SpellsForEvidence { get; init; }

    /// <summary>"Artifact cards and red creature cards in your hand have warp {2}{R}": the cards in its controller's hand it gives warp, and the cost.</summary>
    public (ObjectFilter Cards, ManaCost Cost)? GrantsWarp { get; init; }

    /// <summary>"Each legendary spell you cast that's one or more colors has web-slinging {G}{W}{U}": the spells and the cost.</summary>
    public (ObjectFilter Spells, ManaCost Cost)? GrantsWebSlinging { get; init; }

    /// <summary>
    /// Sneak {cost}: during the declare blockers step it may be cast from the hand for this cost and by returning an
    /// unblocked attacker its caster controls to its owner's hand. A permanent spell cast this way enters tapped, and a creature enters
    /// attacking what the returned creature was attacking.
    /// </summary>
    public ManaCost? Sneak { get; init; }

    /// <summary>
    /// Web-slinging {cost}: the spell may be cast by paying this cost and returning a tapped creature its caster controls
    /// to its owner's hand rather than paying its mana cost.
    /// </summary>
    public ManaCost? WebSlinging { get; init; }
    /// <summary>"If it was cast using web-slinging, it enters with X +1/+1 counters on it, where X is the mana value of the returned creature."</summary>
    public bool WebSlingingCountersFromReturned { get; init; }

    /// <summary>
    /// "Creature cards in your graveyard have sneak {3}{B}. You may cast creature spells from your graveyard using their sneak abilities":
    /// the cards of its controller's graveyard given that sneak cost, which (with their own sneak costs) may be cast from there that way only.
    /// </summary>
    public (ObjectFilter Cards, ManaCost Cost)? GraveyardSneak { get; init; }

    /// <summary>
    /// Impending N—[cost] (702.176): cast for this cost, it enters with N time counters, isn't a creature while it has one, and at the
    /// beginning of its controller's end step a time counter is removed from it.
    /// </summary>
    public ManaCost? Impending { get; init; }

    /// <summary>Morph [cost] (702.37): may be cast face down as a 2/2 creature for {3}, and turned face up for this cost.</summary>
    public ManaCost? Morph { get; init; }

    /// <summary>"Morph—Reveal a [color] card in your hand": the color (W, U, B, R, G) of the card revealed to pay it; <see cref="Morph"/> is {0} then.</summary>
    public string? MorphRevealsColor { get; init; }

    /// <summary>"Morph—Return two Islands you control to their owner's hand": what is paid to turn it face up besides <see cref="Morph"/> ({0} then).</summary>
    public Abilities.ExtraCost? MorphExtraCost { get; init; }

    /// <summary>Megamorph (702.37b): <see cref="Morph"/> is its megamorph cost; turned face up for it, it gets a +1/+1 counter.</summary>
    public bool Megamorph { get; init; }

    /// <summary>
    /// Disguise [cost] (702.168a): "You may cast this card as a 2/2 face-down creature with ward {2}, no name, no subtypes, and no mana cost
    /// by paying {3} rather than paying its mana cost" and "You may turn this permanent face up any time you have priority by paying this cost".
    /// </summary>
    public ManaCost? Disguise { get; init; }

    /// <summary>The cost that turns it face up as a special action: its morph cost or its disguise cost (702.37e, 702.168d).</summary>
    public ManaCost? TurnFaceUpCost => Morph ?? Disguise;

    /// <summary>"As this creature is turned face up, put N +1/+1 counters on it" (a replacement on turning it face up, so its
    /// turned-face-up triggers see them).</summary>
    public Quantity? AsTurnedFaceUpCounters { get; init; }

    /// <summary>"[Disguise cost]. This cost is reduced by {1} for each ...": generic mana less to turn it face up.</summary>
    public Quantity? TurnFaceUpReduction { get; init; }
    public int ImpendingCount { get; init; }

    /// <summary>
    /// Blitz (702.152): cast for this cost (and <see cref="BlitzExtra"/>), it has haste and "when this is put into a graveyard from the
    /// battlefield, draw a card", and is sacrificed at the beginning of the next end step.
    /// </summary>
    public ManaCost? Blitz { get; init; }

    /// <summary>
    /// Evoke (702.74a): it may be cast for this cost (and <see cref="EvokeExtra"/>) rather than its mana cost; "when this enters,
    /// if its evoke cost was paid, its controller sacrifices it" (the trigger the card factory adds).
    /// </summary>
    public ManaCost? Evoke { get; init; }

    /// <summary>Its companion ability's deck condition ("Companion — …", rule 702.139a).</summary>
    public CompanionCondition? Companion { get; init; }

    /// <summary>The creature types a "choose a creature type" as it enters is limited to ("choose Elemental, Elf, Faerie, …"); null: any.</summary>
    public IReadOnlyList<string>? CreatureTypeChoices { get; init; }

    /// <summary>"Creature spells you cast have convoke": the spells this permanent gives convoke.</summary>
    public Abilities.ObjectFilter? SpellsHaveConvoke { get; init; }

    /// <summary>"Each creature spell you cast has emerge. The emerge cost is equal to its mana cost."</summary>
    public bool CreatureSpellsHaveEmerge { get; init; }

    /// <summary>"Each noncreature spell you cast has conspire": the spells this permanent gives conspire.</summary>
    public Abilities.ObjectFilter? SpellsHaveConspire { get; init; }

    /// <summary>
    /// Casualty N (rule 702.153a): "As an additional cost to cast this spell, you may sacrifice a creature with power N or greater" and "When
    /// you cast this spell, if a casualty cost was paid for it, copy it." 0: none.
    /// </summary>
    public int Casualty { get; init; }

    /// <summary>"Each instant and sorcery spell you cast has casualty 1": the spells (and <see cref="SpellsHaveCasualtyN"/>).</summary>
    public Abilities.ObjectFilter? SpellsHaveCasualty { get; init; }
    public int SpellsHaveCasualtyN { get; init; } = 1;

    /// <summary>"[Filter] permanent spells you cast from your hand gain evoke [cost] as you cast them" (with <see cref="GrantedEvokeCost"/>).</summary>
    public Abilities.ObjectFilter? SpellsFromHandGainEvoke { get; init; }
    public ManaCost? GrantedEvokeCost { get; init; }

    /// <summary>The non-mana part of an evoke cost ("Evoke—Exile a green card from your hand").</summary>
    public Abilities.ExtraCost? EvokeExtra { get; init; }

    /// <summary>The non-mana part of the blitz cost ("Blitz—{2}{R}{R}, Discard a card").</summary>
    public Abilities.ExtraCost? BlitzExtra { get; init; }

    /// <summary>"You may cast this card from your graveyard using its blitz ability."</summary>
    public bool BlitzFromGraveyard { get; init; }

    /// <summary>
    /// Escape (702.138): it may be cast from its owner's graveyard for this cost (and <see cref="EscapeExtra"/>) rather than its mana
    /// cost. Read from "Escape—{3}{B}{B}, Exile four other cards from your graveyard".
    /// </summary>
    public ManaCost? Escape { get; init; }

    /// <summary>The non-mana part of the escape cost (exile N other cards from your graveyard).</summary>
    public Abilities.ExtraCost? EscapeExtra { get; init; }

    /// <summary>"This creature escapes with N +1/+1 counters on it" (702.138c): the counters it enters with when cast with escape.</summary>
    public int EscapesWithCounters { get; init; }

    /// <summary>"Escapes with your choice of a +1/+1 counter or a flying counter on it": the kinds to choose one from.</summary>
    public IReadOnlyList<Abilities.CounterKind>? EscapesWithCounterChoice { get; init; }

    /// <summary>Foretell (702.143): the cost of casting it from exile on a later turn after it was foretold. Read from "Foretell {cost}".</summary>
    public ManaCost? Foretell { get; init; }

    /// <summary>Mayhem: "You may cast this card from your graveyard for [cost] if you discarded it this turn." Read from "Mayhem {cost}".</summary>
    public ManaCost? Mayhem { get; init; }

    /// <summary>"Each nonland card in your graveyard has mayhem. The mayhem cost is equal to its mana cost."</summary>
    public bool GraveyardNonlandHaveMayhem { get; init; }

    /// <summary>A land with mayhem: "You may play this card from your graveyard if you discarded it this turn."</summary>
    public bool LandMayhem { get; init; }

    /// <summary>"If damage would be dealt to this, instead that damage is dealt, but all other damage already dealt to it is healed."</summary>
    public bool DamageHealsOtherDamage { get; init; }

    /// <summary>Splice onto instant or sorcery (702.47): revealed from the hand and paid as such a spell is cast, adding this card's effects.</summary>
    public ManaCost? Splice { get; init; }

    /// <summary>"Splice onto Arcane": only onto Arcane spells (otherwise onto any instant or sorcery spell).</summary>
    public bool SpliceOntoArcane { get; init; }

    /// <summary>The non-mana part of the splice cost ("Splice onto Arcane—Sacrifice two Mountains").</summary>
    public Abilities.ExtraCost? SpliceExtraCost { get; init; }

    /// <summary>Miracle (702.94): cast for this cost when drawn as the first card of the turn.</summary>
    public ManaCost? Miracle { get; init; }

    /// <summary>"As an additional cost to cast this spell, pay X life" (X chosen as it's cast).</summary>
    public bool PayXLife { get; init; }

    /// <summary>"Spend only [color] mana on X": the X of its mana cost is paid with mana of this type only.</summary>
    public Mana.ManaType? XManaType { get; init; }

    /// <summary>"This spell costs {N} more to cast for each target beyond the first" (rule 601.2f).</summary>
    public int ExtraTargetCost { get; init; }

    /// <summary>"Spells your opponents cast that target this creature cost an additional 3 life to cast" (an additional cost, rule 601.2f).</summary>
    public int OpponentSpellsTargetingThisCostLife { get; init; }

    /// <summary>"If enchanted land would be destroyed, instead sacrifice this Aura and that land gains indestructible until end of turn."</summary>
    public bool SacrificeToSaveEnchanted { get; init; }

    /// <summary>"Spells you cast cost {1} less to cast for each target."</summary>
    public bool YourSpellsCostLessPerTarget { get; init; }

    /// <summary>"Spells your opponents cast cost {1} more to cast for each target."</summary>
    public bool OpponentSpellsCostMorePerTarget { get; init; }

    /// <summary>Strive (rule 702.112): "this spell costs {2}{R} more to cast for each target beyond the first".</summary>
    public ManaCost? ExtraTargetCostMana { get; init; }

    /// <summary>Flashback with more than mana: "Flashback—{1}{U}, Pay 3 life"; "Exile X cards from your graveyard" (X is the number exiled); a reduction of the flashback cost.</summary>
    public ExtraCost? FlashbackExtra { get; init; }
    public bool FlashbackExilesX { get; init; }
    public Quantity? FlashbackReduction { get; init; }

    /// <summary>"Unlock costs you pay cost {N} less" (a static ability of a permanent): N.</summary>
    public int UnlockCostsLess { get; init; }

    /// <summary>A split card (rule 709): its two halves; the second may be an aftermath half (cast only from a graveyard, then exiled).</summary>
    public IReadOnlyList<CardDefinition>? SplitHalves { get; init; }
    public bool Aftermath { get; init; }

    /// <summary>"This artifact can't be sacrificed."</summary>
    public bool CantBeSacrificed { get; init; }

    /// <summary>"You can't cast this spell during your first, second, or third turns of the game": that many of its owner's first turns.</summary>
    public int CantCastDuringFirstTurns { get; init; }

    /// <summary>Escalate (rule 702.120): this cost is paid once for each mode chosen beyond the first.</summary>
    public ManaCost? Escalate { get; init; }

    /// <summary>Entwine (rule 702.42): choosing all modes of the spell adds this cost.</summary>
    public ManaCost? Entwine { get; init; }

    /// <summary>A non-mana escalate cost ("Escalate—Tap an untapped creature you control"), paid once for each mode beyond the first.</summary>
    public Abilities.ExtraCost? EscalateExtra { get; init; }

    /// <summary>The card has escalate (a mana or a non-mana cost).</summary>
    public bool HasEscalate => Escalate is not null || EscalateExtra is not null;

    /// <summary>Improvise (rule 702.126): untapped artifacts can be tapped to pay for {1} each of its generic mana.</summary>
    public bool Improvise { get; init; }

    /// <summary>Convoke (rule 702.51): each creature tapped while paying pays for {1} or one mana of its color. Read from the keyword.</summary>
    public bool Convoke => Keywords.Any(k => k.Equals("Convoke", StringComparison.OrdinalIgnoreCase));

    /// <summary>Its <see cref="AttackTax"/> is only on attacking its controller, not their planeswalkers ("creatures can't attack you unless …").</summary>
    public bool AttackTaxPlayerOnly { get; init; }

    /// <summary>Its <see cref="AttackTax"/> is only on attacking creatures that match ("nonblack creatures can't attack you unless …").</summary>
    public ObjectFilter? AttackTaxFilter { get; init; }

    /// <summary>
    /// "Each creature with one or more counters on it can't attack you or planeswalkers you control unless its controller pays {X},
    /// where X is the number of counters on that creature."
    /// </summary>
    public bool AttackTaxPerCounter { get; init; }

    /// <summary>Its <see cref="EntersAsCopyOf"/> lasts until end of turn.</summary>
    public bool EntersAsCopyUntilEndOfTurn { get; init; }

    /// <summary>Its <see cref="EntersAsCopyOf"/> copy has haste ("except it has haste").</summary>
    public bool EntersAsCopyWithHaste { get; init; }

    /// <summary>"Enter as a copy of any land card in a graveyard": the cards to copy are in graveyards, not on the battlefield.</summary>
    public bool EntersAsCopyFromGraveyards { get; init; }

    /// <summary>
    /// "As this enters, you may exile two [EntersAsCopyOf] cards from graveyards. If you do, it enters as a copy of one of those cards with a
    /// number of additional +1/+1 counters on it equal to the power of the other card."
    /// </summary>
    public bool EntersAsCopyExilingTwo { get; init; }

    /// <summary>"Except his name is [this card's name]": the copy keeps this card's name (rule 707.9b).</summary>
    public bool EntersAsCopyKeepName { get; init; }

    /// <summary>
    /// "As this creature enters or is turned face up, you may choose another creature. If you do, until this creature is turned face
    /// down, it becomes a copy of it": the <see cref="EntersAsCopyOf"/> choice is made too as it's turned face up, and the copy ends as
    /// it's turned face down.
    /// </summary>
    public bool CopyAsTurnedFaceUp { get; init; }

    /// <summary>"Except if this creature was embalmed, the token has no mana cost, it's white, and it's a Zombie in addition to its other types."</summary>
    public bool EntersAsCopyIfEmbalmed { get; init; }

    /// <summary>"As long as this is attached to a creature, it can't be attacked" (a planeswalker that's also an Equipment).</summary>
    public bool CantBeAttackedWhileAttached { get; init; }

    /// <summary>
    /// "As this enters, exile up to X creature cards from your graveyard. It enters with three +1/+1 counters on it for each creature card
    /// exiled this way": the cards that may be exiled (X is the spell's X), exiled with it, and the counters for each.
    /// </summary>
    public Abilities.ObjectFilter? AsEntersExileFromGraveyard { get; init; }
    public int AsEntersExileCountersEach { get; init; }

    /// <summary>With <see cref="AsEntersExileFromGraveyard"/>: "as this enters, exile a creature card from a graveyard" (imprint) — exactly
    /// one card if any can be, from any player's graveyard, not up to X from yours.</summary>
    public bool AsEntersExileOneFromAnyGraveyard { get; init; }
    /// <summary>"As this creature enters, exile an instant or sorcery card from your graveyard": exactly one, from its controller's graveyard.</summary>
    public bool AsEntersExileOneFromYourGraveyard { get; init; }
    /// <summary>"As this creature enters, exile any number of creature cards from your graveyard."</summary>
    public bool AsEntersExileAnyNumber { get; init; }

    /// <summary>A token created by an embalm ability (not copiable in practice: a copy of it sets this anew).</summary>
    public bool Embalmed { get; init; }

    /// <summary>"This token saddles Mounts and crews Vehicles as though its power were 2 greater": added to its power when it crews.</summary>
    public int CrewPowerBonus { get; init; }

    /// <summary>"This token crews Vehicles as though its power were 2 greater": <see cref="CrewPowerBonus"/> doesn't apply to saddling.</summary>
    public bool CrewPowerBonusCrewOnly { get; init; }

    /// <summary>"This creature saddles Mounts and crews Vehicles using its toughness rather than its power."</summary>
    public bool CrewsWithToughness { get; init; }

    /// <summary>"[This creature] stations Spacecraft and crews Vehicles as though its power were tripled."</summary>
    public bool CrewsAndStationsTripled { get; init; }

    /// <summary>"Except he's a 4/4": the copy's power and toughness (rule 707.9b).</summary>
    public int? EntersAsCopyPower { get; init; }
    public int? EntersAsCopyToughness { get; init; }

    /// <summary>"When you do, exile that card": a reflexive trigger exiling the card copied, once this has entered as its copy.</summary>
    public bool EntersAsCopyExileOriginal { get; init; }

    /// <summary>"You may have this land enter tapped as a copy of …": it enters tapped when it enters as a copy.</summary>
    public bool EntersTappedAsCopy { get; init; }

    /// <summary>"Except it's a Bird in addition to its other types and it has flying": subtypes and keywords the copy also has (rule 707.9b).</summary>
    public IReadOnlyList<string>? EntersAsCopyAddSubtypes { get; init; }

    /// <summary>"Except it's an artifact in addition to its other types": card types the copy gets (rule 707.9b).</summary>
    public CardType EntersAsCopyAddTypes { get; init; }

    /// <summary>"Except it's a Vehicle artifact … and it loses all other card types": the copy's card types (subtypes of other types go, rule 205.3d).</summary>
    public CardType? EntersAsCopySetTypes { get; init; }
    public IReadOnlyList<string>? EntersAsCopyAddKeywords { get; init; }

    /// <summary>"Except … it has '[ability]'": abilities the copy also has (rule 707.9b).</summary>
    public IReadOnlyList<Abilities.AbilityDefinition>? EntersAsCopyAddAbilities { get; init; }

    /// <summary>"You may cast creature spells [matching this] from the top of your library."</summary>
    public ObjectFilter? LibraryTopCastFilter { get; init; }

    /// <summary>Only while this holds ("as long as this Equipment is attached to a creature, you may cast creature spells from the top of your library").</summary>
    public Abilities.Condition? LibraryTopCastIf { get; init; }

    /// <summary>"If you cast a creature spell this way, it gains haste until end of turn."</summary>
    public bool LibraryTopCastHaste { get; init; }

    /// <summary>The named options of <see cref="EnterChoice.Option"/> ("Khans", "Dragons").</summary>
    public IReadOnlyList<string>? EnterOptions { get; init; }

    /// <summary>Read ahead (rule 702.155): a Saga that enters with as many lore counters as the chapter its controller chooses.</summary>
    public bool ReadAhead { get; init; }

    /// <summary>"Creatures with power greater than the number of cards in your hand can't attack."</summary>
    public bool CantAttackIfPowerAboveHandSize { get; init; }

    /// <summary>"This creature can't attack unless defending player controls [a permanent matching this]" (an Island...).</summary>
    public ObjectFilter? CantAttackUnlessDefenderControls { get; init; }

    /// <summary>"This creature can't be blocked as long as defending player controls an artifact."</summary>
    public ObjectFilter? CantBeBlockedIfDefenderControls { get; init; }

    /// <summary>Protection from these creature types ("protection from Demons and from Dragons", rule 702.16): from sources with any of them.</summary>
    public IReadOnlyList<string> ProtectionFromSubtypes { get; init; } = Array.Empty<string>();

    /// <summary>"Protection from mana value 3 or greater" (rule 702.16): from sources with at least this mana value.</summary>
    public int? ProtectionFromManaValueAtLeast { get; init; }

    /// <summary>"Each outlaw creature card in your graveyard has encore {X}, where X is its mana value": which cards.</summary>
    public Abilities.ObjectFilter? GraveyardCardsHaveEncore { get; init; }

    /// <summary>"As long as a card exiled with this has flying, equipped creature has flying. The same is true for …": the keywords passed on.</summary>
    public IReadOnlyList<Keyword>? EquippedHasKeywordsOfExiled { get; init; }

    /// <summary>"Each creature card in your hand has ninjutsu {2}{U}{B}": the ninjutsu cost given.</summary>
    public Mana.ManaCost? HandCreaturesHaveNinjutsu { get; init; }

    /// <summary>"Each land card in your hand has cycling {R}": which cards, and how they cycle.</summary>
    public HandCycling? HandCardsHaveCycling { get; init; }

    /// <summary>"Each Sliver creature card in your graveyard has unearth {2}": which cards, and the unearth cost.</summary>
    public Abilities.ObjectFilter? GraveyardCardsHaveUnearth { get; init; }

    /// <summary>"You can't spend mana to cast this spell": its total cost must be paid some other way (convoke, delve).</summary>
    public bool CantSpendManaToCast { get; init; }
    public Mana.ManaCost? GraveyardUnearthCost { get; init; }

    /// <summary>"X can't be 0": the smallest X that can be announced as it's cast (also for "Kicker {X}").</summary>
    public int MinX { get; init; }

    /// <summary>"As long as this card is in your graveyard, each [filter] you control enters with an additional +1/+1 counter."</summary>
    public ObjectFilter? GraveyardEnterBonus { get; init; }

    /// <summary>"You and creatures you control have protection from the chosen card type" (<see cref="EnterChoice.CardType"/>).</summary>
    public bool ProtectionFromChosenCardType { get; init; }

    /// <summary>Toxic N (702.164): combat damage this creature deals to a player also gives that player N poison counters.</summary>
    public int Toxic { get; init; }

    /// <summary>Devour N (702.82): as it enters, its controller may sacrifice any number of [filter: creatures]; it enters with N +1/+1 counters for each.</summary>
    public int Devour { get; init; }
    /// <summary>Amplify N (702.38a): as it enters, its controller reveals any number of cards from their hand that share a creature type with it;
    /// it enters with N +1/+1 counters for each.</summary>
    public int Amplify { get; init; }
    public ObjectFilter? DevourFilter { get; init; }

    /// <summary>"You may exert this creature as it attacks" (701.39), when <see cref="ExertIf"/> holds (if set).</summary>
    public bool Exert { get; init; }
    public Condition? ExertIf { get; init; }

    /// <summary>Storm (702.40), undaunted (702.125), delve (702.66), conspire (702.78).</summary>
    public bool Storm { get; init; }
    public bool Undaunted { get; init; }
    public bool Delve { get; init; }
    public bool Conspire { get; init; }

    /// <summary>Kicker cost: an optional additional cost paid as the spell is cast (rule 702.33).</summary>
    public ManaCost? Kicker { get; init; }

    /// <summary>The second kicker cost of "Kicker {W} and/or {2}{B}" (rule 702.33c): paid on its own, either, both or neither.</summary>
    public ManaCost? Kicker2 { get; init; }

    /// <summary>Flashback cost: the card may be cast from the graveyard for it, then exiled (rule 702.34).</summary>
    public ManaCost? Flashback { get; init; }

    /// <summary>Ward: opponents' spells and abilities that target it are countered unless they pay this (rule 702.21).</summary>
    public ManaCost? WardMana { get; init; }

    /// <summary>Ward life payment ("Ward—Pay 3 life"); combined with <see cref="WardMana"/> when both are printed.</summary>
    public int WardLife { get; init; }

    /// <summary>Costs paid in addition to the mana cost ("As an additional cost to cast this spell, discard a card").</summary>
    public ExtraCost? AdditionalCost { get; init; }

    /// <summary>"As an additional cost to cast this spell, you may [cost]": asked as it is cast (rule 601.2b); see <see cref="State.Card.AdditionalCostPaid"/>.</summary>
    public ExtraCost? OptionalAdditionalCost { get; init; }

    /// <summary>"X can't be greater than [quantity]": the most X can be announced as when casting it.</summary>
    public Abilities.Quantity? MaxX { get; init; }

    /// <summary>"This spell costs {N} less to cast if [condition]" — or for each matching object, see <see cref="CostReduction"/>.</summary>
    public CostReduction? SelfCostReduction { get; init; }

    /// <summary>"This creature attacks each combat if able."</summary>
    public bool AttacksEachCombat { get; init; }

    /// <summary>"Attacks an opponent with the most life among your opponents each combat if able unless you control a creature named [this]" ("" for no exception).</summary>
    public string? AttacksMostLifeOpponentUnlessYouControl { get; init; }

    /// <summary>"This creature doesn't untap during your untap step."</summary>
    public bool DoesntUntap { get; init; }

    /// <summary>"You may choose not to untap this creature during your untap step."</summary>
    public bool MayNotUntap { get; init; }

    /// <summary>"Hexproof from instants" and similar: card types of opponents' sources that can't target it.</summary>
    public CardType HexproofFromTypes { get; init; }

    /// <summary>
    /// "As an additional cost to cast this spell, you may reveal a Dragon card from your hand": what may be revealed, and what controlling
    /// as it is cast counts the same ("if you revealed a Dragon card or controlled a Dragon as you cast this spell").
    /// </summary>
    public ObjectFilter? MayRevealFromHand { get; init; }

    /// <summary>Additional costs of which the caster pays exactly one ("sacrifice a creature or pay {3}{B}").</summary>
    public IReadOnlyList<CostOption>? AdditionalCostOptions { get; init; }

    /// <summary>An alternative cost ("You may pay {B} rather than pay this spell's mana cost if ...").</summary>
    public AlternativeCost? AlternativeCost { get; init; }

    /// <summary>"You may cast this spell as though it had flash if you pay {2} more to cast it."</summary>
    public ManaCost? FlashExtraCost { get; init; }

    /// <summary>"If you cast it any time a sorcery couldn't have been cast, the controller of the permanent it becomes sacrifices it at the beginning of the next cleanup step."</summary>
    public bool SacrificeAtCleanupIfFlashed { get; init; }

    /// <summary>"If you would draw a card while your library has no cards in it, you win the game instead." (a replacement effect, 614.1a)</summary>
    public bool WinInsteadOfEmptyLibraryDraw { get; init; }

    /// <summary>"You may cast this spell as though it had flash if you [non-mana cost] as an additional cost to cast it."</summary>
    public ExtraCost? FlashExtraCostExtra { get; init; }

    /// <summary>"This spell costs {N} more to cast if it targets a [filter]": the amount, with <see cref="CostIncreaseIfTargetsFilter"/>.</summary>
    public int CostIncreaseIfTargets { get; init; }
    public ObjectFilter? CostIncreaseIfTargetsFilter { get; init; }

    /// <summary>"You may cast [filter] spells without paying their mana costs" (a permanent's static ability).</summary>
    /// <summary>Tribute N (rule 702.104a): as it enters, an opponent of its controller's choice may put N +1/+1 counters on it.</summary>
    public int Tribute { get; init; }

    /// <summary>"Your opponents can't cast noncreature spells" (an emblem).</summary>
    public bool OpponentsCantCastNoncreatureSpells { get; init; }

    /// <summary>"Dash costs you pay cost {2} less (as long as this creature is on the battlefield)": the generic amount.</summary>
    public int DashCostsLess { get; init; }

    /// <summary>"This Equipment can be attached only to a creature with toughness 4 or greater" (rule 301.5c): what it may be attached to.</summary>
    public ObjectFilter? AttachOnlyTo { get; init; }

    /// <summary>"This creature can block Dragons as though it had reach": attackers matching this it may block as if it had reach (702.17b).</summary>
    public ObjectFilter? BlocksAsThoughReach { get; init; }

    public ObjectFilter? CastSpellsFree { get; init; }

    /// <summary>"If this card is in your opening hand, you may begin the game with it on the battlefield."</summary>
    public bool StartsOnBattlefieldFromOpeningHand { get; init; }

    /// <summary>"You may reveal this card from your opening hand. If you do, at the beginning of your first upkeep, …": that delayed ability.</summary>
    public Abilities.TriggeredAbility? OpeningHandRevealFirstUpkeep { get; init; }

    /// <summary>
    /// The opening-hand option (<see cref="StartsOnBattlefieldFromOpeningHand"/>) only for a player who isn't the starting player,
    /// with a counter on it, and exiling cards from the hand if they do.
    /// </summary>
    public bool StartsOnlyIfNotStartingPlayer { get; init; }
    public CounterKind? StartsWithCounter { get; init; }
    public int StartsExilingFromHand { get; init; }

    /// <summary>What happens when mana from this source is spent.</summary>
    public ManaRider ManaRider { get; init; }

    /// <summary>Mana from this source can only be spent on spells matching this filter (rule 106.6).</summary>
    public ObjectFilter? ManaOnlyFor { get; init; }

    /// <summary>Counter kind for <see cref="EntersWithCounters"/> (default +1/+1).</summary>
    public CounterKind EntersWithCounterKind { get; init; } = CounterKind.PlusOnePlusOne;

    /// <summary>Extra cost to cast it from your graveyard ("by removing six counters from among creatures you control").</summary>
    public ExtraCost? GraveyardCastCost { get; init; }

    /// <summary>"You may cast this card from your graveyard by paying {2}{W} rather than paying its mana cost."</summary>
    public Mana.ManaCost? GraveyardAlternativeCost { get; init; }

    /// <summary>"You may cast this card from your graveyard as long as [condition]" (no extra cost).</summary>
    public Condition? GraveyardCastIf { get; init; }

    /// <summary>"If you pay {1} more to cast it for each other creature card in your graveyard": generic mana added when cast from a graveyard.</summary>
    public Quantity? GraveyardCastMoreFor { get; init; }

    /// <summary>"Merfolk and Druid cards in your graveyard have retrace": the cards of its controller's graveyard that match (rule 702.81).</summary>
    public ObjectFilter? GrantsRetraceInGraveyard { get; init; }

    /// <summary>"During your turn, … cards in your graveyard have retrace": the retrace above only during its controller's turn.</summary>
    public bool GrantsRetraceYourTurnOnly { get; init; }

    /// <summary>"If you do [cast it from your graveyard this way], it enters with a finality counter on it."</summary>
    public bool GraveyardCastFinality { get; init; }

    /// <summary>Characteristic-defining power/toughness ("equal to the number of creatures you control").</summary>
    public Quantity? PowerFrom { get; init; }
    public Quantity? ToughnessFrom { get; init; }

    /// <summary>"Can't be blocked by [filter]" (Walls, Humans, creatures with power 2 or less...).</summary>
    public ObjectFilter? CantBeBlockedBy { get; init; }

    /// <summary>Replacement and rule-changing effects of this permanent while it is on the battlefield.</summary>
    public Replacements Replaces { get; init; }

    /// <summary>Meld (rule 712.4, 701.42): the name of the card this one melds with, and the melded permanent's characteristics (its combined back face).</summary>
    public string? MeldsWith { get; init; }
    public CardDefinition? MeldResult { get; init; }

    /// <summary>
    /// "Choose a card name … from among [names]. Create a copy of the card with the chosen name": the names, and the cards they name
    /// (linked by the card database; a name it doesn't know has none).
    /// </summary>
    public IReadOnlyList<string>? NamedCardChoices { get; init; }
    public IReadOnlyList<CardDefinition>? NamedCards { get; init; }

    /// <summary>The combined back face of a meld pair: not a card of its own (it can't be put in a deck or opened in a booster).</summary>
    public bool IsMeldResult { get; init; }

    /// <summary>"If you would draw a card while your library has no cards in it, you win the game instead."</summary>
    public bool WinsDrawingFromEmptyLibrary { get; init; }

    /// <summary>"If you would draw a card while your library has no cards in it, skip that draw instead."</summary>
    public bool SkipsDrawingFromEmptyLibrary { get; init; }

    /// <summary>"You may play N additional lands on each of your turns."</summary>
    public int ExtraLandPlays { get; init; }

    /// <summary>"Each player may play an additional land on each of their turns."</summary>
    public int EachPlayerExtraLandPlays { get; init; }

    /// <summary>"Each opponent can cast spells only any time they could cast a sorcery."</summary>
    public bool OpponentsCastAtSorcerySpeed { get; init; }

    /// <summary>
    /// "As this enters, remove all counters from any number of [filter]. It enters with X +1/+1 counters on it, where X is twice the number of
    /// counters removed this way."
    /// </summary>
    public Abilities.ObjectFilter? EntersRemovingCountersFrom { get; init; }

    /// <summary>"If one or more +1/+1 counters would be put on a creature you control, that many plus one +1/+1 counters are put on it instead."</summary>
    public bool CreaturePlusOneCountersPlusOne { get; init; }

    /// <summary>"If one or more +1/+1 counters would be put on [another creature / a permanent / an artifact or creature] you control, that many plus one … instead."</summary>
    public Abilities.ObjectFilter? PlusOneCountersPlusOneOn { get; init; }

    /// <summary>"Once during each of your turns, you may cast a [filter] spell from your graveyard" (and its riders).</summary>
    public GraveyardCastOncePerTurn? GraveyardCastOncePerTurn { get; init; }

    /// <summary>"As long as this Equipment is attached to a creature, your opponents can't cast spells during your turn."</summary>
    public bool OpponentsCantCastDuringYourTurnWhileAttached { get; init; }

    /// <summary>"If a card would be put into an opponent's graveyard from anywhere, instead exile it with a void counter on it."</summary>
    public bool OpponentsCardsExiledWithVoidCounter { get; init; }

    /// <summary>"This creature can attack players who attacked you during their last turn as though it didn't have defender."</summary>
    public bool AttacksPlayersWhoAttackedYouDespiteDefender { get; init; }

    /// <summary>If you casting or copying an instant or sorcery spell causes a triggered ability of a permanent you control to trigger, it triggers an additional time.</summary>
    public bool InstantSorceryTriggersTwice { get; init; }

    /// <summary>Creatures your opponents control without flying or reach can't block creatures with power 2 or less.</summary>
    public bool OpponentsGroundCantBlockSmall { get; init; }

    /// <summary>If one or more creature tokens would be created under your control, that many 4/4 white Angel creature tokens with flying and vigilance are created instead.</summary>
    public bool CreatureTokensBecomeAngels { get; init; }

    /// <summary>X is the number of permanents sacrificed for its "sacrifice X" additional cost (announced with it).</summary>
    public bool XIsSacrificeCount { get; init; }

    /// <summary>If a creature you control that entered this turn would deal damage, it deals twice that much damage instead.</summary>
    public bool DoublesDamageOfCreaturesEnteredThisTurn { get; init; }

    /// <summary>"If an opponent would begin an extra turn, that player skips that turn instead."</summary>
    public bool OpponentsSkipExtraTurns { get; init; }

    /// <summary>"If a player would begin an extra turn, that player skips that turn instead."</summary>
    public bool PlayersSkipExtraTurns { get; init; }

    /// <summary>"If [this] would be put into a graveyard from the battlefield, instead exile it and take an extra turn after this one."</summary>
    public bool ExiledForExtraTurnInsteadOfGraveyard { get; init; }

    /// <summary>"Nontoken creatures you control have riot" (they choose a +1/+1 counter or haste as they enter, rule 614.12).</summary>
    public bool NontokenCreaturesHaveRiot { get; init; }

    /// <summary>"Other Dogs you control have unleash": the creature type it gives unleash to (they choose as they enter, rule 614.12).</summary>
    public string? OtherSubtypeHaveUnleash { get; init; }

    /// <summary>"Other Spiders you control have riot": applies to them as they enter (rule 614.12).</summary>
    public string? OtherSubtypeHaveRiot { get; init; }

    /// <summary>"Each creature you control enters with an additional +1/+1 counter on it for each mana from an artifact source spent to cast it."</summary>
    public bool CountersPerArtifactManaSpent { get; init; }

    /// <summary>"Other creatures you control enter with an additional +1/+1 counter on them for each mana from a Treasure spent to cast them."</summary>
    public bool CountersPerTreasureManaSpent { get; init; }

    /// <summary>"If a player drawing a card causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time."</summary>
    public bool DrawTriggersTwice { get; init; }

    /// <summary>"If you gaining life causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time."</summary>
    public bool LifeGainTriggersTwice { get; init; }

    /// <summary>"If an opponent would mill one or more cards, they mill twice that many cards instead."</summary>
    public bool OpponentsMillTwice { get; init; }

    /// <summary>"If one or more tokens would be created under your control, those tokens plus a Mutagen token are created instead."</summary>
    public bool ExtraMutagenWithTokens { get; init; }

    /// <summary>"If one or more artifact tokens would be created under your control, those tokens plus an additional 1/1 colorless Thopter artifact creature token with flying are created instead."</summary>
    public bool ExtraThopterWithArtifactTokens { get; init; }

    /// <summary>"If damage would be dealt to another creature you control, prevent that damage. Put a +1/+1 counter on that creature for each 1 damage prevented this way."</summary>
    public bool PreventsDamageToYourOtherCreaturesForCounters { get; init; }

    /// <summary>"If equipped creature would be dealt damage, prevent that damage and put that many +1/+1 counters on it."</summary>
    public bool PreventsDamageToEquippedForCounters { get; init; }
    /// <summary>"If damage would be dealt to this creature, prevent that damage and put that many +1/+1 counters on it."</summary>
    public bool PreventsDamageToSelfForCounters { get; init; }

    /// <summary>"If damage would be dealt to this creature while you're the monarch, prevent that damage and put that many +1/+1 counters on it": only while this holds.</summary>
    public Abilities.Condition? PreventsDamageToSelfForCountersWhile { get; init; }
    /// <summary>An Aura: "All damage that would be dealt to you is dealt to enchanted creature instead."</summary>
    public bool RedirectsYourDamageToEnchanted { get; init; }

    /// <summary>"Double all damage equipped creature would deal."</summary>
    public bool DoublesEquippedDamage { get; init; }

    /// <summary>"Double all damage [this creature] would deal."</summary>
    public bool DoublesOwnDamage { get; init; }

    /// <summary>"If a source would deal damage to the chosen player or a permanent they control, it deals double that damage instead."</summary>
    public bool DoublesDamageToChosenPlayer { get; init; }

    /// <summary>"Non-Human Werewolves you control can't transform."</summary>
    public Abilities.ObjectFilter? CantTransform { get; init; }

    /// <summary>"Each [filter] card you own that isn't on the battlefield has madness. The madness cost is equal to its mana cost."</summary>
    public Abilities.ObjectFilter? OffBattlefieldMadness { get; init; }

    /// <summary>"If a source would deal damage to you, it deals double that damage to you instead."</summary>
    public bool DoublesDamageToYou { get; init; }

    /// <summary>"If a source would deal damage to this creature, it deals double that damage to this creature instead."</summary>
    public bool DoublesDamageToSelf { get; init; }

    /// <summary>"Your opponents can't cast spells with mana value N or less" (0: no such rule).</summary>
    public int? OpponentsCantCastManaValueAtMost { get; init; }

    /// <summary>"If this creature would be dealt damage, prevent that damage and remove a +1/+1 counter from it": one counter for each damage event.</summary>
    public bool PreventsDamageToSelfRemovingCounter { get; init; }

    /// <summary>"If another creature would deal combat damage to equipped creature, it deals double that damage to equipped creature instead."</summary>
    public bool DoublesCombatDamageToEquipped { get; init; }

    /// <summary>"If equipped creature would deal combat damage, it deals double that damage instead."</summary>
    public bool DoublesEquippedCombatDamage { get; init; }

    /// <summary>"If a [creature] you control would deal combat damage to a player, instead that player mills that many cards."</summary>
    public Abilities.ObjectFilter? CombatDamageToPlayersMillsInstead { get; init; }

    /// <summary>"Creatures you control enter as a copy of this creature."</summary>
    public bool YourCreaturesEnterAsCopies { get; init; }

    /// <summary>"Spells with the chosen name can't be cast" (by any player).</summary>
    public bool ChosenNameCantBeCast { get; init; }

    /// <summary>On an Aura on a player: "Enchanted player can't cast more than one spell each turn."</summary>
    public bool EnchantedPlayerOneSpellPerTurn { get; init; }

    /// <summary>On an Aura on a player: "If a source would deal damage to enchanted player, it deals double that damage to that player instead."</summary>
    public bool DoublesDamageToEnchantedPlayer { get; init; }

    /// <summary>"If a source would deal damage to you, prevent that damage and put a [kind] counter on this."</summary>
    public Abilities.CounterKind? PreventDamageToYouAddCounter { get; init; }

    /// <summary>
    /// "You control your opponents while they're searching their libraries. While an opponent is searching their library, they exile each
    /// card they find. You may play those cards for as long as they remain exiled, and you may spend mana as though it were mana of any color."
    /// </summary>
    public bool ControlsOpponentsSearches { get; init; }

    /// <summary>"Players can't search libraries." (With <see cref="SearchBanIgnoreCost"/>: "any player may pay [it] for that player to ignore this effect until end of turn".)</summary>
    public bool PlayersCantSearchLibraries { get; init; }

    /// <summary>"Prevent all noncombat damage that would be dealt to you and other permanents you control."</summary>
    public bool PreventsNoncombatDamageToYouAndOtherPermanents { get; init; }

    /// <summary>"Spells and abilities your opponents control can't cause their controller to search their library."</summary>
    public bool OpponentsCantMakeThemSearch { get; init; }

    /// <summary>"Spells and abilities your opponents control can't cause you to discard cards or sacrifice permanents."</summary>
    public bool OpponentsCantMakeYouDiscardOrSacrifice { get; init; }

    /// <summary>The cost any player may pay (a special action, rule 116.2) to ignore this permanent's "players can't search libraries" until end of turn.</summary>
    public Mana.ManaCost? SearchBanIgnoreCost { get; init; }

    /// <summary>"While you're searching your library, you may cast this card from your library."</summary>
    public bool CastWhileSearchingLibrary { get; init; }

    /// <summary>"Double all damage that creatures you control with counters on them would deal."</summary>
    public bool DoublesDamageOfYourCreaturesWithCounters { get; init; }

    /// <summary>You may play lands from your graveyard.</summary>
    public bool PlayLandsFromGraveyard { get; init; }

    /// <summary>With <see cref="PlayLandsFromGraveyard"/>: only while this option was chosen as it entered ("• Sultai — …").</summary>
    public string? PlayLandsFromGraveyardOption { get; init; }

    /// <summary>Each instant and sorcery card in your graveyard has flashback; the flashback cost is its mana cost.</summary>
    public bool GraveyardInstantsAndSorceriesHaveFlashback { get; init; }

    /// <summary>"During your main phase, each card in your graveyard has beam me up" for its mana cost; this permanent can't be the one returned.</summary>
    public bool GraveyardBeamMeUpInMainPhase { get; init; }

    /// <summary>
    /// "During your turn, each Lesson card in your graveyard has flashback {1}": cards in its controller's graveyard matching a filter have
    /// flashback, its cost the given one or (null) the card's mana cost.
    /// </summary>
    public IReadOnlyList<GraveyardFlashbackGrant> GraveyardFlashbackGrants { get; init; } = Array.Empty<GraveyardFlashbackGrant>();

    /// <summary>Spells can't be countered.</summary>
    public bool SpellsCantBeCountered { get; init; }
    /// <summary>"Spells and abilities can't be countered": activated and triggered abilities too.</summary>
    public bool AbilitiesCantBeCountered { get; init; }

    /// <summary>Spells you cast have delve.</summary>
    public bool YourSpellsHaveDelve { get; init; }

    /// <summary>"As long as this planeswalker entered this turn, you may activate its loyalty abilities any time you could cast an instant."</summary>
    public bool LoyaltyAtInstantSpeedIfEnteredThisTurn { get; init; }

    /// <summary>Untap all permanents you control during each other player's untap step.</summary>
    public bool UntapDuringOthersUntapSteps { get; init; }

    /// <summary>"Untap all artifacts you control during each other player's untap step."</summary>
    public bool UntapArtifactsDuringOthersUntapSteps { get; init; }

    /// <summary>"As long as [condition], untap all creatures you control during each other player's untap step."</summary>
    public Abilities.Condition? UntapCreaturesDuringOthersUntapStepsWhile { get; init; }

    /// <summary>"Untap each creature you control with a +1/+1 counter on it during each other player's untap step": the permanents that untap.</summary>
    public Abilities.ObjectFilter? UntapMatchingDuringOthersUntapSteps { get; init; }

    /// <summary>"This Equipment's equip ability costs {N} less to activate if it targets [a matching creature]."</summary>
    public (Abilities.ObjectFilter Target, int Less)? EquipCostsLessIfTargets { get; init; }

    /// <summary>"Players can't activate planeswalkers' loyalty abilities."</summary>
    public bool NoPlaneswalkerLoyaltyAbilities { get; init; }

    /// <summary>"Untap this artifact during each other player's untap step": this permanent only.</summary>
    public bool UntapSelfDuringOthersUntapSteps { get; init; }

    /// <summary>Your opponents can't cast spells during your turn.</summary>
    public bool OpponentsCantCastDuringYourTurn { get; init; }

    /// <summary>"As long as this creature is attacking, defending player can't cast spells."</summary>
    public bool DefendingPlayerCantCastWhileAttacking { get; init; }

    /// <summary>"Your opponents can't cast spells from anywhere other than their hands."</summary>
    public bool OpponentsCastOnlyFromHand { get; init; }

    /// <summary>"Your opponents can't cast spells of the chosen color" (the color chosen as it entered).</summary>
    public bool OpponentsCantCastChosenColor { get; init; }

    /// <summary>"Each opponent who attacked you or a planeswalker you control this turn can't cast spells."</summary>
    public bool OpponentsWhoAttackedYouCantCast { get; init; }

    /// <summary>
    /// "As this Equipment becomes attached to a creature, choose an exiled creature card used to craft this Equipment. Equipped creature is a
    /// copy of the last chosen card."
    /// </summary>
    public bool CopyChosenExiledWhenAttached { get; init; }

    /// <summary>"If an opponent would lose life during your turn, they lose twice that much life instead."</summary>
    public bool OpponentsLoseDoubleLifeDuringYourTurn { get; init; }

    /// <summary>"Equipped creature has 'You may look at the top card of your library any time'": the equipped creature's controller may.</summary>
    public bool EquippedLooksAtLibraryTop { get; init; }

    /// <summary>"This creature can't attack a player it has already attacked this turn."</summary>
    public bool CantAttackPlayerAttackedThisTurn { get; init; }

    /// <summary>"If you cast a spell this way [from the top of your library], pay life equal to its mana value rather than pay its mana cost."</summary>
    public bool LibraryTopSpellsForLife { get; init; }

    /// <summary>"If you would pay life while your library has at least that many cards in it, exile that many cards from the top of your library instead."</summary>
    public bool PayLifeExilesLibraryInstead { get; init; }

    /// <summary>"You may spend mana as though it were mana of any color to activate abilities of creatures you control."</summary>
    public bool AnyColorForYourCreatureAbilities { get; init; }

    /// <summary>"You may spend mana as though it were mana of any color to cast [these] spells."</summary>
    public Abilities.ObjectFilter? AnyColorForSpells { get; init; }

    /// <summary>"If you tap a permanent for mana, it produces twice as much of that mana instead."</summary>
    public bool DoubleManaFromPermanents { get; init; }

    /// <summary>"During each of your turns, you may play a land and cast a spell from among cards in graveyards that were put there from libraries this turn."</summary>
    public bool PlaysMilledCards { get; init; }

    /// <summary>"If you tap a permanent for mana, it produces three times as much of that mana instead."</summary>
    public bool TripleManaFromPermanents { get; init; }

    /// <summary>"If you tap a basic land for mana, it produces three times as much of that mana instead."</summary>
    public bool TripleManaFromBasicLands { get; init; }

    /// <summary>"Whenever you tap a nonland permanent for mana, add one mana of any type that permanent produced."</summary>
    public bool ExtraManaFromNonlandPermanents { get; init; }

    /// <summary>"Whenever you tap a land for mana, add one mana of any type that land produced" (a triggered mana ability, rule 605.1b).</summary>
    public bool ExtraManaFromLands { get; init; }

    /// <summary>
    /// "Whenever enchanted land is tapped for mana, its controller adds an additional one mana of any color" (or of the chosen color),
    /// "whenever a player taps a basic land for mana, that player adds one mana of any type that land produced": a triggered mana ability.
    /// </summary>
    public LandManaBonus? LandManaBonus { get; init; }

    /// <summary>"Spells you control can't be countered."</summary>
    public bool YourSpellsCantBeCountered { get; init; }

    /// <summary>"Green spells you control can't be countered."</summary>
    public Abilities.ObjectFilter? YourSpellsCantBeCounteredFilter { get; init; }

    /// <summary>With <see cref="LibraryTopPlay"/>: "if you cast a spell this way, you may cast it as though it had flash."</summary>
    public bool LibraryTopPlayAsThoughFlash { get; init; }

    /// <summary>"Each other creature you control enters … as a Mutant in addition to its other types": the subtypes, with <see cref="OthersEnterWithCounters"/>.</summary>
    public IReadOnlyList<string>? OthersEnterAddSubtypes { get; init; }

    /// <summary>"As you create your deck, circle two of the colors below": the colors are chosen for each card of the deck before the game begins.</summary>
    public bool CirclesTwoColors { get; init; }

    /// <summary>"Double all damage that sources you control of the chosen type would deal."</summary>
    public bool DoublesDamageOfChosenType { get; init; }

    /// <summary>"All damage is dealt as though its source had wither."</summary>
    public bool AllDamageWither { get; init; }

    /// <summary>"Players can't draw cards."</summary>
    public bool PlayersCantDraw { get; init; }

    /// <summary>"As long as you have one or fewer cards in hand, if you would draw one or more cards, you draw that many cards plus one instead."</summary>
    public bool DrawsOneMoreWithOneOrFewerInHand { get; init; }

    /// <summary>"If a creature attacking causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time."</summary>
    public bool ExtraTriggersFromAttacking { get; init; }

    /// <summary>"If an artifact or creature entering the battlefield causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time."</summary>
    public bool ExtraTriggersFromArtifactOrCreatureEntering { get; init; }
    /// <summary>"If turning a face-down permanent face up causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time."</summary>
    public bool ExtraTriggersFromTurningFaceUp { get; init; }

    /// <summary>"If a creature you control would enter while you control an attacking creature, instead it enters tapped and attacking."</summary>
    public bool CreaturesEnterAttackingWhileAttacking { get; init; }

    /// <summary>"If another creature you control with a +1/+1 counter on it would be destroyed, instead remove all +1/+1 counters from it and all damage already dealt to it is healed."</summary>
    public bool OtherCreaturesWithCountersSurviveDestruction { get; init; }

    /// <summary>"Permanents can't phase in."</summary>
    public bool PermanentsCantPhaseIn { get; init; }

    /// <summary>Entering as a copy: "except it isn't legendary".</summary>
    public bool EntersAsCopyNotLegendary { get; init; }

    /// <summary>"[This] isn't legendary if it's a token" (a characteristic-defining part of its type line).</summary>
    public bool NotLegendaryIfToken { get; init; }

    /// <summary>"If a modular triggered ability would put one or more +1/+1 counters on a creature you control, that many plus one … instead."</summary>
    public bool ModularCountersPlusOne { get; init; }

    /// <summary>"Except it has 'This creature's power and toughness are each equal to [quantity]'" (a characteristic-defining ability of the copy).</summary>
    public Quantity? EntersAsCopyPowerToughnessFrom { get; init; }

    /// <summary>"Except … she's legendary in addition to her other types."</summary>
    public bool EntersAsCopyLegendary { get; init; }

    /// <summary>Entering as a copy: "it enters with additional counters on it equal to the same number and kinds of counters the copied permanent has on it".</summary>
    public bool EntersAsCopyWithItsCounters { get; init; }

    /// <summary>Entering as a copy: "except it enters with an additional +1/+1 counter on it if it's a creature, … an additional loyalty counter on it if it's a planeswalker".</summary>
    public bool EntersAsCopyExtraCounter { get; init; }

    /// <summary>The kind of counter <see cref="PlusOneCountersPlusOneOn"/> adds one more of (+1/+1 by default; "charge counters").</summary>
    public Abilities.CounterKind? CountersPlusOneKind { get; init; }

    /// <summary>
    /// With <see cref="PlusOneCountersPlusOneOn"/>: "if you would put one or more counters on a permanent you control, put that many plus
    /// one of each of those kinds of counters on that permanent instead": every kind, only counters this permanent's controller puts.
    /// </summary>
    public bool CountersPlusOneAnyKind { get; init; }

    /// <summary>Only while this option was chosen as it entered ("• Mardu — If a creature attacking causes …").</summary>
    public string? ExtraTriggersFromAttackingOption { get; init; }

    /// <summary>"Overload {cost}" (rule 702.96): cast for this cost, the spell is <see cref="Overloaded"/> ("target" becomes "each").</summary>
    public Mana.ManaCost? Overload { get; init; }
    public Abilities.SpellAbility? Overloaded { get; init; }

    /// <summary>"Cleave {cost}" (rule 702.148): cast for this cost, the spell is <see cref="Cleaved"/> (its text without the words in square brackets).</summary>
    public Mana.ManaCost? Cleave { get; init; }
    public Abilities.SpellAbility? Cleaved { get; init; }

    /// <summary><see cref="Cleave"/> is an awaken cost (rule 702.113): the spell as cast for it also puts counters on a land you control, which becomes a creature.</summary>
    public bool CleaveIsAwaken { get; init; }

    /// <summary>
    /// "Madness {cost}" (rule 702.35): discarded, it's exiled instead of put into the graveyard, and its owner may then cast it for this cost
    /// (or puts it into their graveyard).
    /// </summary>
    public Mana.ManaCost? Madness { get; init; }

    /// <summary>"Spectacle {cost}" (rule 702.137): castable for this cost rather than its mana cost if an opponent lost life this turn.</summary>
    public Mana.ManaCost? Spectacle { get; init; }

    /// <summary>Ninjutsu / commander ninjutsu cost (rule 702.49): put it onto the battlefield tapped and attacking by returning an unblocked attacker.</summary>
    public Mana.ManaCost? Ninjutsu { get; init; }
    public bool CommanderNinjutsu { get; init; }

    /// <summary>"For each {B} in a cost, you may pay 2 life rather than pay that mana."</summary>
    public bool PayLifeForBlackMana { get; init; }

    /// <summary>"During your turn, you may play cards from your graveyard."</summary>
    public bool PlayFromGraveyardOnYourTurn { get; init; }

    /// <summary>"You may play lands and cast spells from your graveyard" (at any time their timing allows).</summary>
    public bool PlayFromGraveyard { get; init; }

    /// <summary>"You may cast artifact spells from your graveyard by paying N life in addition to paying their other costs. If you cast a spell
    /// this way, that artifact enters with a finality counter on it."</summary>
    public int GraveyardArtifactsForLife { get; init; }

    /// <summary>"Ward—Pay life equal to [this creature]'s power."</summary>
    public bool WardLifeFromPower { get; init; }

    /// <summary>"As this creature transforms into [this face], …" (a back face's own replacement effect, rule 614.1e): done as it transforms.</summary>
    public IReadOnlyList<Abilities.Effect>? AsTransformsInto { get; init; }

    /// <summary>"Kicker—Sacrifice an artifact or creature": a kicker cost that isn't mana (rule 702.33a).</summary>
    public Abilities.ExtraCost? KickerExtra { get; init; }

    /// <summary>Buyback (rule 702.27a): an optional additional mana cost; if paid, the spell goes to its owner's hand as it resolves.</summary>
    public ManaCost? Buyback { get; init; }

    /// <summary>"Buyback—Sacrifice a land": a buyback cost that isn't mana.</summary>
    public Abilities.ExtraCost? BuybackExtra { get; init; }

    /// <summary>"You may play lands and cast Bird spells from the top of your library": the cards on top its controller may play (rule 601.2a).</summary>
    public Abilities.ObjectFilter? LibraryTopPlay { get; init; }

    /// <summary>Only while this holds ("as long as this attacked this turn").</summary>
    public Abilities.Condition? LibraryTopPlayIf { get; init; }

    /// <summary>With <see cref="LibraryTopPlay"/>: "if you cast a creature spell this way, that creature enters with an additional +1/+1 counter on it."</summary>
    public bool LibraryTopPlayCounter { get; init; }

    /// <summary>With <see cref="LibraryTopPlay"/>: "once each turn, you may cast … from the top of your library".</summary>
    public bool LibraryTopPlayOncePerTurn { get; init; }

    /// <summary>"You may cast spells from the top of your library by sacrificing a nonland permanent in addition to paying their other costs."</summary>
    public Abilities.ExtraCost? LibraryTopExtraCost { get; init; }

    /// <summary>"You may have this creature enter as a copy of any [filter] on the battlefield" (rule 707.2, 614.1c).</summary>
    public ObjectFilter? EntersAsCopyOf { get; init; }

    /// <summary>
    /// "Your opponents can't cast spells with the chosen name (as long as this creature is on the battlefield)": a static ability
    /// about the name chosen as it entered (it stops applying if the permanent loses its abilities).
    /// </summary>
    public bool OpponentsCantCastChosenName { get; init; }

    /// <summary>"Your opponents can't cast spells with the same name as the exiled card": the cards exiled with this permanent.</summary>
    public bool OpponentsCantCastExiledName { get; init; }

    /// <summary>"Players can't cast spells with the same name as the exiled card."</summary>
    public bool PlayersCantCastExiledName { get; init; }

    /// <summary>"This creature can't attack unless defending player is poisoned."</summary>
    public bool CantAttackUnlessDefenderPoisoned { get; init; }

    /// <summary>"Spend only mana produced by creatures to cast this spell."</summary>
    public bool SpendOnlyCreatureManaToCast { get; init; }

    /// <summary>"Spend only mana produced by basic lands to cast this spell."</summary>
    public bool SpendOnlyBasicLandManaToCast { get; init; }

    /// <summary>"You can't get poison counters."</summary>
    public bool YouCantGetPoisonCounters { get; init; }

    /// <summary>"Whenever a land's ability causes you to add one or more mana of the chosen color, add an additional one mana of that color."</summary>
    public bool ExtraManaOfChosenColorFromLands { get; init; }

    /// <summary>"Each opponent's maximum hand size is reduced by N" (rule 402.2).</summary>
    public int OpponentsMaximumHandSizeReduction { get; init; }

    /// <summary>"Noncreature spells with mana value equal to the chosen number can't be cast" (every player, while it's on the battlefield).</summary>
    public bool NoncreatureSpellsWithChosenManaValueCantBeCast { get; init; }

    /// <summary>Marks a token definition (tokens cease to exist outside the battlefield, rule 111.7).</summary>
    public bool IsToken { get; init; }

    /// <summary>Ward paid with a non-mana cost ("Ward—Sacrifice a legendary artifact or legendary creature").</summary>
    public ExtraCost? WardCost { get; init; }

    /// <summary>"Ward—[cost] or pay {2}": mana that may be paid instead of <see cref="WardCost"/>.</summary>
    public ManaCost? WardCostOrMana { get; init; }

    /// <summary>"This creature can't be blocked except by N or more creatures."</summary>
    public int MinimumBlockers { get; init; }

    /// <summary>"Each other creature you control enters with additional +1/+1 counters equal to …".</summary>
    public Quantity? OthersEnterWithCounters { get; init; }

    /// <summary>The kind of those counters ("face-down creatures you control enter with a flying counter"); +1/+1 when not set.</summary>
    public Abilities.CounterKind? OthersEnterCounterKind { get; init; }

    /// <summary>Only creatures matching this get <see cref="OthersEnterWithCounters"/> ("each Dragon you control", "of the chosen type").</summary>
    public ObjectFilter? OthersEnterWithCountersFilter { get; init; }

    /// <summary>
    /// "Each other Vehicle and creature you control enters with an additional +1/+1 counter on it if its mana value is 4 or less. Otherwise, it
    /// enters with three additional +1/+1 counters": noncreature permanents matching <see cref="OthersEnterWithCountersFilter"/> get them too,
    /// and an entering permanent with mana value above <see cref="OthersEnterManaValueAbove"/> gets <see cref="OthersEnterCountersAbove"/> instead.
    /// </summary>
    public bool OthersEnterAnyType { get; init; }
    public int? OthersEnterManaValueAbove { get; init; }
    public int OthersEnterCountersAbove { get; init; }

    /// <summary>Cascade instances (rule 702.85).</summary>
    public int Cascade { get; init; }

    /// <summary>"This spell has cascade as long as [condition]": checked as the spell is cast.</summary>
    public Abilities.Condition? CascadeIf { get; init; }

    /// <summary>
    /// Gravestorm instances (rule 702.69): "When you cast this spell, copy it for each permanent that was put into a graveyard from the
    /// battlefield this turn" (counted as the ability resolves).
    /// </summary>
    public int Gravestorm { get; init; }

    /// <summary>Its color identity (rule 903.4): W, U, B, R, G. Empty: the colors of its mana cost.</summary>
    public IReadOnlyList<string> ColorIdentity { get; init; } = Array.Empty<string>();

    /// <summary>With <see cref="EnterChoice.RevealOrTapped"/>: the cards that may be revealed from the hand so it enters untapped.</summary>
    public ObjectFilter? EnterRevealFilter { get; init; }

    /// <summary>With a reveal-or-tapped choice: "… unless you revealed a Dragon card this way or you control a Dragon" (the permanents that also do).</summary>
    public ObjectFilter? EnterUntappedIfControl { get; init; }

    /// <summary>With a reveal-or-tapped choice: "As this land enters, choose a color" as well.</summary>
    public bool EnterAlsoChooseColor { get; init; }

    /// <summary>The life paid with <see cref="EnterChoice.PayLifeOrTapped"/>.</summary>
    public int EnterLife { get; init; }

    /// <summary>"Gift a [token]" (rule 702.174): an opponent the caster promises it to creates this token before the spell's other effects.</summary>
    public CardDefinition? Gift { get; init; }

    /// <summary>"Gift a card": the promised opponent draws a card.</summary>
    public bool GiftCard { get; init; }

    /// <summary>"Gift an extra turn": the promised opponent takes an extra turn after this one.</summary>
    public bool GiftExtraTurn { get; init; }

    /// <summary>The card has a gift to promise (a token, a card or an extra turn).</summary>
    public bool HasGift => Gift is not null || GiftCard || GiftExtraTurn;

    /// <summary>What the gift is, as the promise names it.</summary>
    public string GiftName => GiftCard ? "a card" : GiftExtraTurn ? "an extra turn" : Gift?.Name ?? "";

    /// <summary>"Gift a tapped Fish": the gift token enters tapped.</summary>
    public bool GiftTapped { get; init; }

    /// <summary>"You may cast this spell as though it had flash if [condition]."</summary>
    public Condition? FlashIf { get; init; }

    /// <summary>"You may cast this spell as though it had flash if it targets a [filter]" (one target requirement): it can be cast at instant speed only with such a target.</summary>
    public ObjectFilter? FlashIfTargets { get; init; }

    /// <summary>"Creatures can't attack you unless their controller pays [cost] for each of those creatures" (while <see cref="AttackTaxIf"/> holds).</summary>
    /// <summary>"This creature can't attack or block unless you pay {2}": generic mana its controller pays for it to attack or to block (rules 508.1d, 509.1d).</summary>
    public int AttackOrBlockCost { get; init; }

    /// <summary>"Enchanted creature can't attack or block unless its controller pays {3}": the same cost, for the creature this is attached to.</summary>
    public int EnchantedAttackOrBlockCost { get; init; }

    public ManaCost? AttackTax { get; init; }
    public Condition? AttackTaxIf { get; init; }

    /// <summary>"Unless their controller pays {X} for each of those creatures, where X is …": the generic tax, worked out now.</summary>
    public Abilities.Quantity? AttackTaxFrom { get; init; }

    /// <summary>"Creatures can't block unless their controller pays [cost] for each of those creatures" (while <see cref="BlockTaxIf"/> holds).</summary>
    public ManaCost? BlockTax { get; init; }
    public Condition? BlockTaxIf { get; init; }

    /// <summary>"Can't be the target of [spells or abilities from sources matching this]" (e.g. nongreen sources): matched against the source.</summary>
    public ObjectFilter? CantBeTargetedBy { get; init; }

    /// <summary>"Can't be the target of abilities from [artifact] sources your opponents control": <see cref="CantBeTargetedBy"/> stops only abilities whose source an opponent controls.</summary>
    public bool CantBeTargetedByOnlyOpponentsAbilities { get; init; }

    /// <summary>"Can't be the target of [blue or black] spells": <see cref="CantBeTargetedBy"/> stops only spells, not abilities.</summary>
    public bool CantBeTargetedByOnlySpells { get; init; }

    /// <summary>"Can't be the target of [black or red] spells your opponents control": <see cref="CantBeTargetedBy"/> stops only what an opponent controls.</summary>
    public bool CantBeTargetedByOnlyOpponents { get; init; }

    /// <summary>"If a spell or ability you control would counter a spell, instead exile that spell and you may play that card without paying its mana cost."</summary>
    public bool CounterBecomesExileAndPlay { get; init; }

    /// <summary>"If a source would deal damage to this creature, prevent that damage. The source's controller draws cards equal to the damage prevented this way."</summary>
    public bool PreventsDamageToSelfSourceControllerDraws { get; init; }

    /// <summary>"You may cast this card from exile" (its owner, while it's exiled face up).</summary>
    public bool CastFromExileItself { get; init; }

    /// <summary>"If [condition], this spell can't be countered" (spell mastery): checked whenever something tries to counter it.</summary>
    public Condition? CantBeCounteredIf { get; init; }

    /// <summary>The <see cref="Replacements.AdditionalLandPlay"/> applies only while this holds ("as long as you control another Elf").</summary>
    public Condition? AdditionalLandPlayIf { get; init; }

    /// <summary>"This land enters tapped unless [condition]."</summary>
    public Condition? EntersTappedUnless { get; init; }

    /// <summary>"Equip abilities you activate that target this creature cost {N} less to activate."</summary>
    public int EquipDiscount { get; init; }

    /// <summary>"You may pay {0} rather than pay the equip cost of the first equip ability you activate each turn" (while this holds).</summary>
    public Condition? FreeFirstEquipIf { get; init; }

    /// <summary>Its restricted mana (<see cref="ManaOnlyFor"/>) may also pay for abilities of matching sources.</summary>
    public bool ManaOnlyForAbilitiesToo { get; init; }

    /// <summary>
    /// Its restricted mana (<see cref="ManaOnlyFor"/>) may also pay for any activated ability ("this mana can't be spent to cast a
    /// nonartifact spell": artifact spells and every ability).
    /// </summary>
    public bool ManaOnlyForAnyAbility { get; init; }

    /// <summary>The mana of its <see cref="TapForMana"/> ability may be spent only on costs that contain {X}.</summary>
    public bool ManaOnlyForXCosts { get; init; }

    /// <summary>
    /// For an adventurer card (rule 715): its Adventure, an instant or sorcery the card can be cast as instead. After
    /// that spell resolves the card is exiled, and its owner may cast the card itself from exile later.
    /// </summary>
    public CardDefinition? Adventure { get; init; }

    /// <summary>
    /// The spell subtype of the alternative spell above as players call it: "Omen" for an Omen card (shuffled into its owner's
    /// library as it resolves), otherwise "Adventure".
    /// </summary>
    public string AlternativeSpellKind => Adventure?.Subtypes.Contains("Omen") == true ? "Omen" : "Adventure";

    /// <summary>
    /// For a preparation card: its prepare spell, an alternative set of characteristics that is never cast from the card itself (the card
    /// is a creature card in every zone). While the creature is prepared, a copy of this spell waits in exile and the creature's
    /// controller may cast it ("While it's prepared, you may cast a copy of its spell. Doing so unprepares it.").
    /// </summary>
    public CardDefinition? PrepareSpell { get; init; }

    /// <summary>"This creature enters prepared": it is prepared as it enters, before anything sees it enter.</summary>
    public bool EntersPrepared { get; init; }

    /// <summary>Instances of prowess beyond one printed on the card ("Prowess, prowess": each triggers, rule 702.108b).</summary>
    public int ExtraProwess { get; init; }

    /// <summary>"You can't cast this spell unless [condition]" (checked for its caster, every way of casting it).</summary>
    public Abilities.Condition? CastOnlyIf { get; init; }

    /// <summary>"Artifacts and creatures entering the battlefield don't cause abilities to trigger" (while on the battlefield).</summary>
    public bool EnteringArtifactsAndCreaturesDontTrigger { get; init; }

    /// <summary>"Creatures entering the battlefield don't cause abilities to trigger" (while on the battlefield).</summary>
    public bool EnteringCreaturesDontTrigger { get; init; }

    /// <summary>"If a card or token would be put into a graveyard from anywhere, exile it instead" (while on the battlefield).</summary>
    public bool AllExiledInsteadOfGraveyard { get; init; }

    /// <summary>"Planeswalkers' loyalty abilities you activate cost an additional [+N] to activate" (while on the battlefield).</summary>
    public int LoyaltyAbilitiesCostExtra { get; init; }

    /// <summary>"If a [filter] permanent, spell, or card not on the battlefield would be put into a graveyard, exile it instead"
    /// (while on the battlefield).</summary>
    public Abilities.ObjectFilter? ExiledInsteadOfGraveyard { get; init; }

    /// <summary>"Instant and sorcery spells you control have split second" (while on the battlefield).</summary>
    public bool YourInstantsAndSorceriesHaveSplitSecond { get; init; }

    /// <summary>"If this spell was kicked, it has split second" (while it is a kicked spell on the stack).</summary>
    public bool SplitSecondIfKicked { get; init; }

    /// <summary>"During combat, players can't cast spells or activate abilities that aren't mana abilities" (while on the battlefield).</summary>
    public bool NoSpellsOrAbilitiesDuringCombat { get; init; }

    /// <summary>"Planeswalkers you control aren't put into their owners' graveyards for having 0 loyalty" (while on the battlefield).</summary>
    public bool YourPlaneswalkersSurviveZeroLoyalty { get; init; }

    /// <summary>"If one or more artifact tokens would be created under your control, that many 5/5 red Dragon creature tokens with flying are created instead."</summary>
    public bool ArtifactTokensBecomeDragons { get; init; }

    /// <summary>"If you would create a Clue, Food, or Treasure token, instead create one of each" (for each such token, one of each).</summary>
    public bool ClueFoodTreasureEach { get; init; }

    /// <summary>"If one or more tokens would be created under your control, those tokens plus that many 1/1 green Squirrel creature tokens are created instead."</summary>
    public bool TokensPlusThatManySquirrels { get; init; }

    /// <summary>"As long as this Equipment is attached to a creature, the first time you would create one or more tokens each turn, you may instead create that many tokens that are copies of equipped creature."</summary>
    public bool FirstTokensCopyEquipped { get; init; }

    /// <summary>"The first time you would create one or more tokens each turn, you may instead create that many tokens that are copies of enchanted permanent."</summary>
    public bool FirstTokensCopyEnchanted { get; init; }

    /// <summary>"The first time you would create one or more tokens during each of your turns, you may instead choose a creature other than this and create that many tokens that are copies of that creature."</summary>
    public bool FirstTokensCopyChosenCreatureOnYourTurn { get; init; }

    /// <summary>"If you would proliferate, proliferate twice instead."</summary>
    public bool ProliferateTwice { get; init; }

    /// <summary>"Prevent all combat damage that would be dealt to attacking creatures you control."</summary>
    public bool PreventCombatDamageToYourAttackers { get; init; }

    /// <summary>"You may activate abilities of creatures you control as though those creatures had haste."</summary>
    public bool YourCreaturesActivateAsThoughHaste { get; init; }

    /// <summary>"All cards that aren't on the battlefield, spells, and permanents are the chosen color in addition to their other colors."</summary>
    public bool EverythingIsChosenColor { get; init; }

    /// <summary>
    /// "All cards that aren't on the battlefield and spells are colorless" (the permanents part is a static ability that sets their colors):
    /// in timestamp order with <see cref="EverythingIsChosenColor"/>.
    /// </summary>
    public bool EverythingIsColorless { get; init; }

    /// <summary>"All creatures block each combat if able."</summary>
    public bool AllCreaturesBlockIfAble { get; init; }

    /// <summary>"The attacking player chooses how each creature blocks each combat": the active player declares every defending player's blocks.</summary>
    public bool AttackingPlayerChoosesBlocks { get; init; }

    /// <summary>"If a land is tapped for mana, it produces {B} instead of any other type and amount" (every land).</summary>
    public bool LandsTappedProduceBlackInstead { get; init; }

    /// <summary>"If a land is tapped for two or more mana, it produces {C} instead of any other type and amount" (every land).</summary>
    public bool LandsTappedForTwoProduceColorless { get; init; }

    /// <summary>"Players may spend mana as though it were mana of any color" (every player, every cost).</summary>
    public bool PlayersSpendManaAsAnyColor { get; init; }

    /// <summary>"If you would get one or more {E}, you get that many plus one {E} instead."</summary>
    public bool ExtraEnergy { get; init; }

    /// <summary>"If you would get one or more {E}, you get twice that many {E} instead."</summary>
    public bool DoubleEnergy { get; init; }

    /// <summary>"Creature spells you cast have demonstrate": the spells matching it get a demonstrate trigger as they're cast.</summary>
    public Abilities.ObjectFilter? SpellsHaveDemonstrate { get; init; }

    /// <summary>
    /// "[During your turn,] you may cast [filter] spells from among cards you own exiled with this [by paying an additional cost]":
    /// the cards it exiled (linked, rule 607) that its controller owns.
    /// </summary>
    public Abilities.ObjectFilter? CastExiledWithThis { get; init; }
    public bool CastExiledWithThisYourTurn { get; init; }

    /// <summary>"During each player's turn, that player may cast a spell from among the cards they don't own exiled with this": for every
    /// player on their own turn, cards they don't own (not the controller's own cards).</summary>
    public bool CastExiledWithThisEachPlayerNotOwned { get; init; }

    /// <summary>"Mana of any type can be spent to cast it" (a spell cast through <see cref="CastExiledWithThis"/>).</summary>
    public bool CastExiledWithThisAnyMana { get; init; }

    /// <summary>Emerge (rule 702.119): cast it by sacrificing a creature and paying this cost reduced by that creature's mana value.</summary>
    public ManaCost? Emerge { get; init; }

    /// <summary>"Emerge from artifact": the permanent sacrificed for emerge is an artifact instead of a creature.</summary>
    public bool EmergeFromArtifact { get; init; }

    /// <summary>"Prowl [cost]" (rule 702.76a): an alternative cost once the caster dealt combat damage to a player this turn with a creature sharing a creature type with it.</summary>
    public ManaCost? Prowl { get; init; }

    /// <summary>"As long as [condition], no more than one creature can attack you each combat" (you, not your planeswalkers).</summary>
    public Abilities.Condition? OneAttackerAgainstYouWhile { get; init; }

    /// <summary>With <see cref="CastSacrificeAny"/>: how much generic mana each sacrifice takes off the cost (1 unless the card says more).</summary>
    public int SacrificeAnyReductionEach { get; init; } = 1;

    /// <summary>"[Filter] spells you cast have prowl [cost]" (rule 702.76): the spells (see <see cref="GrantedProwlCost"/>).</summary>
    public ObjectFilter? ProwlGrantedTo { get; init; }

    public ManaCost? GrantedProwlCost { get; init; }

    /// <summary>"For each kind of counter on this, each other [filter] you control enters with a counter of that kind on it."</summary>
    public ObjectFilter? OthersEnterWithCounterKindsOfThis { get; init; }

    /// <summary>
    /// "As this enters, discard any number of [filter] cards. It enters with a flying counter on it if a card discarded this way has
    /// flying. The same is true for first strike, …" (each keyword counter kind a discarded card's keyword names).
    /// </summary>
    public ObjectFilter? EntersDiscardingForKeywordCounters { get; init; }

    /// <summary>A spell cast through <see cref="CastExiledWithThis"/> enters with a finality counter.</summary>
    public bool CastExiledWithThisFinality { get; init; }
    public Abilities.ExtraCost? CastExiledWithThisExtra { get; init; }
    /// <summary>"You may play cards exiled with this": lands too (a land play), not only spells.</summary>
    public bool CastExiledWithThisPlay { get; init; }
    /// <summary>"You may play lands and cast spells from among cards exiled with this": its controller may, whoever owns them.</summary>
    public bool CastExiledWithThisAnyOwner { get; init; }
    /// <summary>"You can't cast more than one spell this way each turn" (lands may still be played).</summary>
    public bool CastExiledWithThisOneSpellPerTurn { get; init; }
    /// <summary>"As long as [condition], you may play cards exiled with this": the permission applies only while it holds.</summary>
    public Abilities.Condition? CastExiledWithThisWhile { get; init; }

    /// <summary>"Artifacts and lands enter tapped" (every player's, while this is on the battlefield).</summary>
    public bool ArtifactsAndLandsEnterTapped { get; init; }

    /// <summary>"Artifacts and creatures your opponents control enter tapped."</summary>
    public bool OpponentsArtifactsAndCreaturesEnterTapped { get; init; }

    /// <summary>"Artifacts your opponents control enter tapped."</summary>
    public bool OpponentsArtifactsEnterTapped { get; init; }

    /// <summary>"Nonbasic lands enter tapped" (every player's, while this is on the battlefield).</summary>
    public bool NonbasicLandsEnterTapped { get; init; }

    /// <summary>"Nonbasic lands your opponents control enter tapped."</summary>
    public bool OpponentsNonbasicLandsEnterTapped { get; init; }

    /// <summary>"Cards in graveyards can't be the targets of spells or abilities."</summary>
    public bool GraveyardCardsCantBeTargeted { get; init; }

    /// <summary>"If one or more tokens would be created, twice that many of those tokens are created instead" (any player's).</summary>
    public bool DoublesEveryonesTokens { get; init; }

    /// <summary>"If a red source you control would deal an amount of noncombat damage less than this creature's power to an opponent, that source deals damage equal to its power instead."</summary>
    public bool RedNoncombatDamageAtLeastPower { get; init; }

    /// <summary>"If a creature you control would explore, instead you scry 1, then that creature explores."</summary>
    public bool ScryBeforeExplore { get; init; }

    /// <summary>"If a creature you control would connive, instead you draw a card, then that creature connives."</summary>
    public bool DrawBeforeConnive { get; init; }

    /// <summary>"Each power-up ability of permanents you control can be activated an additional time."</summary>
    public bool PowerUpExtraActivation { get; init; }

    /// <summary>"You may pay {0} rather than pay the power-up cost of the first power-up ability you activate during each of your turns."</summary>
    public bool FreeFirstPowerUp { get; init; }

    /// <summary>"If one or more creature tokens would be created under your control, three times that many of those tokens are created instead."</summary>
    public bool TriplesYourCreatureTokens { get; init; }

    /// <summary>"If one or more +1/+1 counters would be put on a creature, twice that many … instead" (any player's creature).</summary>
    public bool DoublesPlusOneCountersOnAnyCreature { get; init; }

    /// <summary>"If a source you control would deal damage to a permanent or player, it deals triple that damage … instead."</summary>
    public bool TriplesDamageOfYourSources { get; init; }

    /// <summary>"If a source you control would deal damage to a permanent or player, it deals double that damage to that permanent or player instead."</summary>
    public bool DoublesDamageOfYourSources { get; init; }

    /// <summary>"If a source would deal damage to a permanent or player, it deals double that damage … instead" (every source).</summary>
    public bool DoublesAllDamage { get; init; }

    /// <summary>"If a source would deal damage to an opponent, it deals double that damage to that player instead" (any source).</summary>
    public bool DoublesDamageToOpponents { get; init; }

    /// <summary>"You may look at an additional N cards each time you surveil."</summary>
    public int SurveilExtraCards { get; init; }

    /// <summary>"You may play lands and cast spells from among cards in your graveyard you've surveilled this turn. If you cast a spell this way, you pay life equal to its mana value rather than paying its mana cost."</summary>
    public bool PlaySurveilledForLife { get; init; }

    /// <summary>With <see cref="DoublesDamageToOpponents"/>: "… to an opponent or a permanent an opponent controls".</summary>
    public bool DoublesDamageToOpponentsPermanents { get; init; }

    /// <summary>"If a source would deal damage to you or a permanent you control, prevent half that damage, rounded up."</summary>
    public bool PreventsHalfDamageToYou { get; init; }

    /// <summary>"As long as you have 0 or less life, all damage is dealt to you as though its source had infect."</summary>
    public bool DamageToYouAsInfectAtZeroLife { get; init; }

    /// <summary>"Creatures don't untap during their controllers' untap steps."</summary>
    public bool CreaturesDontUntap { get; init; }

    /// <summary>"Players can't untap more than one nonbasic land during their untap steps."</summary>
    public bool UntapAtMostOneNonbasicLand { get; init; }

    /// <summary>"Players can't untap more than one creature during their untap steps."</summary>
    public bool UntapAtMostOneCreature { get; init; }

    /// <summary>"Creature cards in graveyards and libraries can't enter the battlefield."</summary>
    public bool CreatureCardsInGraveyardsAndLibrariesCantEnter { get; init; }

    /// <summary>"Players can't cast spells from graveyards or libraries."</summary>
    public bool PlayersCantCastFromGraveyardsOrLibraries { get; init; }

    /// <summary>"Each player who has cast a nonartifact spell this turn can't cast additional nonartifact spells" (while on the battlefield).</summary>
    public bool OneNonartifactSpellEachTurn { get; init; }

    /// <summary>"Whenever you tap a creature for mana, add an additional {G}."</summary>
    public bool ExtraGreenWhenYouTapCreatureForMana { get; init; }

    /// <summary>"Once each turn, you may pay {0} rather than pay the mana cost for a spell you cast with mana value X or less, where X is the number of time counters on this."</summary>
    public bool FreeUpToTimeCountersOncePerTurn { get; init; }

    /// <summary>"Creatures you control can't have -1/-1 counters put on them."</summary>
    public bool YourCreaturesCantHaveMinusCounters { get; init; }

    /// <summary>"If you would lose unspent mana, that mana becomes colorless instead."</summary>
    public bool UnspentManaBecomesColorless { get; init; }

    /// <summary>"If you would lose unspent mana, that mana becomes red instead."</summary>
    public bool UnspentManaBecomesRed { get; init; }

    /// <summary>"Skip your draw step."</summary>
    public bool SkipYourDrawStep { get; init; }

    /// <summary>"Your maximum hand size is N."</summary>
    public int? YourMaximumHandSize { get; init; }

    /// <summary>Vanishing N (rule 702.63): enters with N time counters; at the beginning of your upkeep remove one; when the last is removed, sacrifice it.</summary>
    public int Vanishing { get; init; }

    /// <summary>Vanishing without a number (rule 702.63b): the upkeep and sacrifice abilities only, no time counters as it enters.</summary>
    public bool VanishingWithoutNumber { get; init; }

    /// <summary>Fading N (rule 702.32a): enters with N fade counters; at the beginning of your upkeep remove one, or sacrifice it if you can't.</summary>
    public int Fading { get; init; }

    /// <summary>Has vanishing, with a number or without.</summary>
    public bool HasVanishing => Vanishing > 0 || VanishingWithoutNumber;

    /// <summary>Modular N (rule 702.43): enters with N +1/+1 counters; its dies trigger is one of its abilities.</summary>
    public int Modular { get; init; }

    /// <summary>"Modular—Sunburst" (rule 702.43b): it has modular, and enters with a +1/+1 counter for each color of mana spent to cast it (sunburst).</summary>
    public bool ModularSunburst { get; init; }

    /// <summary>
    /// Sunburst (rule 702.44a), one per instance (702.44d): entering from the stack as a resolving spell, it enters with a +1/+1
    /// counter for each color of mana spent to cast it if it enters as a creature (ignoring type-changing effects), otherwise
    /// with that many charge counters (702.44b).
    /// </summary>
    public int Sunburst { get; init; }

    /// <summary>With <see cref="EntersAsCopy"/>: "except it has vanishing N if that creature doesn't have vanishing".</summary>
    public int CopyGetsVanishingIfNone { get; init; }

    /// <summary>"You may cast spells with mana value less than or equal to [quantity] from your hand without paying their mana costs."</summary>
    public Abilities.Quantity? CastFromHandFreeUpTo { get; init; }

    /// <summary>"As long as [condition], you may cast the exiled card, and mana of any type can be spent to cast that spell" (the cards exiled with it).</summary>
    public Abilities.Condition? CastExiledWithThisIf { get; init; }

    /// <summary>
    /// For a nonmodal double-faced card (rule 712.2): its back face. This definition is the front face; the card is cast
    /// with it up and has only its characteristics everywhere but the battlefield (712.8a). On the battlefield it can
    /// transform (701.27) and then has only the back face's characteristics, whose mana value is the front face's (712.8e).
    /// </summary>
    public CardDefinition? BackFace { get; init; }

    /// <summary>
    /// A flip card's bottom half (rule 710.1): a flipped permanent has only these characteristics, with the card's mana cost and colors
    /// (710.1a). Everywhere but the battlefield, and on it until flipped, the card has its top half's (710.2).
    /// </summary>
    public CardDefinition? FlippedFace { get; init; }

    /// <summary>
    /// A modal double-faced card (rule 712.3): <see cref="BackFace"/> is a face of its own. It's cast with the face its caster
    /// chooses (712.11b) or played as a land with a land face up (712.12); on the stack and the battlefield it has only that
    /// face's characteristics, its mana value from that face's own mana cost (712.8f), and elsewhere its front face's (712.8a).
    /// </summary>
    public bool IsModalDoubleFaced { get; init; }

    public bool Is(CardType type) => (Types & type) != 0;

    public bool IsCreature() => Is(CardType.Creature);

    /// <summary>A Saga's final chapter number (rule 714.2c); 0 for anything else.</summary>
    public int FinalChapter => Abilities.OfType<TriggeredAbility>().SelectMany(a => a.Chapters).DefaultIfEmpty(0).Max();

    private IReadOnlyList<string>? _colorList;

    /// <summary>Colors: none with devoid, otherwise the explicit <see cref="Colors"/>, otherwise those of the mana cost's colored symbols.</summary>
    public IReadOnlyList<string> ColorList => _colorList ??= Devoid ? Array.Empty<string>() : Colors.Count > 0 ? Colors : ManaCost.Colors();

    /// <summary>Devoid (rule 702.114a): "This object is colorless", a characteristic-defining ability that works in every zone.</summary>
    public bool Devoid { get; init; }

    private IReadOnlySet<Keyword>? _parsedKeywords;

    /// <summary>Engine-supported keywords among <see cref="Keywords"/>.</summary>
    public IReadOnlySet<Keyword> KeywordAbilities => _parsedKeywords ??= Cards.Keywords.ParseAll(Keywords);
}

/// <summary>
/// "Once during each of your turns, you may cast a [filter] spell from your graveyard" — with <see cref="NotFromBattlefieldThisTurn"/>: "from among
/// cards in your graveyard that were put there from anywhere other than the battlefield this turn"; with <see cref="EntersTapped"/>: "if you cast a
/// spell this way, that [permanent] enters tapped". Each permanent with it gives its own permission.
/// </summary>
public sealed record GraveyardCastOncePerTurn(Abilities.ObjectFilter Filter, bool NotFromBattlefieldThisTurn, bool EntersTapped)
{
    /// <summary>"By exiling three other cards from your graveyard in addition to paying its other costs".</summary>
    public Abilities.ExtraCost? Extra { get; init; }

    /// <summary>"You may play a land … or cast …": land cards matching the filter may be played this way too.</summary>
    public bool Lands { get; init; }

    /// <summary>"If you do, it gains '…'": abilities the permanent played or cast this way has (for as long as it stays on the battlefield).</summary>
    public IReadOnlyList<Abilities.AbilityDefinition>? Grants { get; init; }

    /// <summary>Only while this holds for the permanent ("8+ | Once during each of your turns, …" on a Spacecraft).</summary>
    public Abilities.Condition? While { get; init; }

    /// <summary>"If you cast a spell this way, that [permanent] enters with a finality counter on it."</summary>
    public bool Finality { get; init; }

    /// <summary>"If a spell cast this way would be put into your graveyard, exile it instead."</summary>
    public bool ExileInstead { get; init; }

    /// <summary>"… a permanent card you own from outside the game or from your graveyard": cards outside the game qualify too (rule 400.11b).</summary>
    public bool FromOutside { get; init; }
}

/// <summary>Flashback a permanent gives cards in its controller's graveyard: those matching <paramref name="Filter"/>, for <paramref name="Cost"/>
/// (null: the card's mana cost), only during that player's turn when <paramref name="YourTurnOnly"/>.</summary>
public sealed record GraveyardFlashbackGrant(ObjectFilter Filter, ManaCost? Cost, bool YourTurnOnly);

/// <summary>
/// The cycling a permanent gives to cards in hand (rule 702.29): which cards and for what cost; with <paramref name="Type"/> it is typecycling
/// ("slivercycling"), and with <paramref name="EachPlayer"/> the cards in every player's hand have it.
/// </summary>
public sealed record HandCycling(Abilities.ObjectFilter Filter, Mana.ManaCost Cost, string? Type = null, bool EachPlayer = false);
