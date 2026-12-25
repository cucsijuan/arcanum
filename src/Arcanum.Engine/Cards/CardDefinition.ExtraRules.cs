// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Cards;

/// <summary>More card-wide rules a permanent has while it is on the battlefield with its abilities (<see cref="Replacements"/> is full).</summary>
[Flags]
public enum ExtraRules : long
{
    None = 0,
    /// <summary>"You may look at face-down creatures your opponents control any time."</summary>
    LookAtOpponentsFaceDownCreatures = 1,
    /// <summary>"Creature spells you cast have convoke."</summary>
    YourCreatureSpellsHaveConvoke = 2,
    /// <summary>"Untap each creature you control during each other player's untap step."</summary>
    UntapYourCreaturesDuringOthersUntap = 4,
    /// <summary>"Creatures your opponents control can be the targets of spells and abilities as though they didn't have hexproof. Ward abilities of those creatures don't trigger."</summary>
    OpponentsCreaturesTargetableAndWardless = 8,
    /// <summary>"If a card would be put into an opponent's graveyard from anywhere, exile it instead."</summary>
    OpponentsCardsExiledInsteadOfGraveyard = 16,
    /// <summary>"You don't lose the game for having 0 or less life."</summary>
    NoLossForZeroLife = 32,
    /// <summary>"You may pay {W}{U}{B}{R}{G} rather than pay the mana cost for spells you cast."</summary>
    YourSpellsForFiveColors = 64,
    /// <summary>"If a source you control would deal damage to an opponent, prevent that damage and each opponent mills that many cards."</summary>
    YourDamageToOpponentsMillsInstead = 128,
    /// <summary>"If a card you didn't control would be put into an opponent's graveyard from anywhere, exile it instead" (exiled with this permanent).</summary>
    OpponentsCardsExiledWithThis = 256,
    /// <summary>"During your turn, you may play cards exiled with this. If you cast a spell this way, pay life equal to its mana value rather than pay its mana cost."</summary>
    PlayExiledWithThisOnYourTurnForLife = 512,
    /// <summary>"Delirium — If a source you control would deal noncombat damage to a permanent or player while there are four or more card types among cards in your graveyard, it deals double that damage instead."</summary>
    YourNoncombatDamageDoubledWithDelirium = 1024,
    /// <summary>"Creatures you control are the chosen type in addition to their other types. The same is true for creature spells you control and creature cards you own that aren't on the battlefield."</summary>
    YourCreaturesAreChosenType = 2048,
    /// <summary>An Aura's "as long as enchanted creature is face down, it can't be turned face up".</summary>
    EnchantedCantBeTurnedFaceUp = 4096,
    /// <summary>"Delirium — As long as there are four or more card types among cards in your graveyard, each opponent's maximum hand size is equal to seven minus the number of those card types."</summary>
    OpponentsHandSizeSevenMinusCardTypes = 8192,
    /// <summary>An Aura's "enchanted player can't gain life".</summary>
    EnchantedPlayerCantGainLife = 16384,
    /// <summary>"Once each turn, you may pay {0} rather than pay the mana cost for a spell you cast from exile."</summary>
    FreeFromExileOncePerTurn = 32768,
    /// <summary>"Stun counters can't be removed from permanents your opponents control."</summary>
    OpponentsStunCountersStay = 65536,
    /// <summary>"Once during each of your turns, you may cast a spell from your hand or the top of your library without paying its mana cost."</summary>
    FreeFromHandOrTopOncePerTurn = 131072,
    /// <summary>"During your turn, if an opponent lost life this turn, you may play lands and cast spells from among cards exiled with this."</summary>
    PlayExiledWithThisOnYourTurnIfOpponentLostLife = 262144,
    /// <summary>"You may play Forests from your graveyard."</summary>
    PlayForestsFromGraveyard = 524288,
    /// <summary>"Once during each of your turns, you may cast a spell from your hand by paying life equal to its mana value rather than paying its mana cost."</summary>
    LifeCastFromHandOncePerTurn = 1048576,
    /// <summary>"Once during each of your turns, you may cast an enchantment spell by paying life equal to its mana value rather than paying its mana cost."</summary>
    LifeCastEnchantmentOncePerTurn = 2097152,
    /// <summary>"Nonland permanents you control and permanent spells you control are enchantments in addition to their other types" (the spell part; a static gives the permanents).</summary>
    YourNonlandPermanentsAndPermanentSpellsAreEnchantments = 4194304,
    /// <summary>"Each enchantment card in your graveyard has escape. The escape cost is equal to the card's mana cost plus exile three other cards from your graveyard."</summary>
    GraveyardEnchantmentsHaveEscape = 8388608,
    /// <summary>"Each enchantment card in your hand has miracle. Its miracle cost is equal to its mana cost reduced by {4}."</summary>
    HandEnchantmentsHaveMiracle = 16777216,
    /// <summary>"Whenever a player taps a land for mana, if this creature is tapped, that player adds one mana of any type that land produced. Then that land deals 1 damage to that player."</summary>
    LandsTappedAddOneAndDamageWhileTapped = 33554432,
    /// <summary>"Each instant and sorcery card in your hand has miracle {2}."</summary>
    HandInstantsAndSorceriesHaveMiracleTwo = 67108864,
    /// <summary>"Once during each of your turns, you may cast an instant or sorcery spell from your hand without paying its mana cost."</summary>
    FreeInstantOrSorceryFromHandOncePerTurn = 134217728,
    /// <summary>"If an effect causes you to discard a card, discard it, but you may put it on top of your library instead of into your graveyard."</summary>
    EffectDiscardsMayGoOnTop = 268435456,
    /// <summary>"You can't cast permanent spells."</summary>
    YouCantCastPermanentSpells = 536870912,
    /// <summary>"Each player can't cast more than one noncreature spell each turn."</summary>
    EachPlayerOneNoncreatureSpellPerTurn = 1073741824,
    /// <summary>"Each nonland card in your graveyard has escape. The escape cost is equal to the card's mana cost plus exile three other cards from your graveyard."</summary>
    GraveyardNonlandCardsHaveEscape = 2147483648,
    /// <summary>"Each player can't cast more than one spell each turn."</summary>
    EachPlayerOneSpellPerTurn = 4294967296,
    /// <summary>"Whenever you tap an artifact token for mana, add one mana of any type that artifact token produced" (a triggered mana ability).</summary>
    ArtifactTokensTappedAddOne = 8589934592,
    /// <summary>"The top card of your library has plot. The plot cost is equal to its mana cost. You may plot nonland cards from the top of your library."</summary>
    LibraryTopHasPlot = 17179869184,
    /// <summary>"You may play Desert lands from your graveyard."</summary>
    PlayDesertsFromGraveyard = 34359738368,
    /// <summary>"If a land entering causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time."</summary>
    ExtraTriggersFromLandsEntering = 68719476736,
    /// <summary>"If a creature you control dealing combat damage to a player causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time."</summary>
    ExtraTriggersFromCombatDamageToPlayer = 137438953472,

    /// <summary>"Land cards you own that aren't on the battlefield are Deserts in addition to their other types."</summary>
    YourLandCardsOffBattlefieldAreDeserts = 274877906944,
    /// <summary>"All damage that would be dealt to you is dealt to enchanted creature instead."</summary>
    RedirectYourDamageToEnchanted = 549755813888,
    /// <summary>"During your turn, your opponents can't cast spells or activate abilities of artifacts, creatures, or enchantments."</summary>
    OpponentsCantCastOrActivateDuringYourTurn = 1099511627776,
    /// <summary>"If you would create one or more artifact tokens, instead create those tokens plus an additional Map token."</summary>
    ExtraMapWithArtifactTokens = 2199023255552,
    /// <summary>"You may spend mana as though it were mana of any color" (its controller, for every cost).</summary>
    SpendManaAsAnyColor = 4398046511104,
    /// <summary>"If a creature you control being dealt damage causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time."</summary>
    ExtraTriggersFromYourCreaturesDamaged = 8796093022208,
    /// <summary>"Each Dinosaur card in your graveyard has escape. The escape cost is equal to the card's mana cost plus exile three other cards from your graveyard."</summary>
    GraveyardDinosaursHaveEscape = 17592186044416,
    /// <summary>"Permanents your opponents control can't be turned face up during your turn."</summary>
    OpponentsCantTurnFaceUpDuringYourTurn = 1L << 45,
    /// <summary>"Enchanted creature can't become suspected."</summary>
    EnchantedCantBecomeSuspected = 1L << 46,
    /// <summary>"Solved — If one or more tokens would be created under your control, those tokens plus a Clue token are created instead."</summary>
    ExtraClueWithTokensWhileSolved = 1L << 47,
    /// <summary>"Solved — You may look at the top card of your library any time."</summary>
    LookAtLibraryTopWhileSolved = 1L << 48,
    /// <summary>"Once during each of your turns, you may cast a noncreature or Robot spell from your hand without paying its mana cost."</summary>
    FreeNoncreatureOrRobotFromHandOncePerTurn = 1L << 49,
    /// <summary>"Nonland cards in your hand have miracle {0}."</summary>
    HandNonlandsHaveMiracleZero = 1L << 50,
    /// <summary>"You can't cast more than one spell each turn."</summary>
    YouOneSpellPerTurn = 1L << 51,
    /// <summary>"If you would flip a coin, instead flip two coins and ignore one" (each instance doubles the coins; the player keeps one result).</summary>
    FlipTwoCoinsIgnoreOne = 1L << 52,
    /// <summary>"This creature can block an additional creature each combat for each Equipment attached to this creature."</summary>
    BlocksAdditionalPerEquipment = 1L << 53,
    /// <summary>"If you would create one or more Treasure tokens, instead create those tokens plus an additional Treasure token."</summary>
    ExtraTreasureWithTreasures = 1L << 54,
    /// <summary>"Combat damage that would be dealt by creatures you control can't be prevented."</summary>
    YourCreaturesCombatDamageUnpreventable = 1L << 55,
    /// <summary>"You may look at face-down creatures you don't control any time."</summary>
    LookAtFaceDownCreaturesYouDontControl = 1L << 56,
    /// <summary>"Your life total can't change."</summary>
    YourLifeTotalCantChange = 1L << 57,
    /// <summary>"Activated abilities of sources with the chosen name can't be activated" (mana abilities too, in any zone).</summary>
    ChosenNameCantBeActivated = 1L << 58,
    /// <summary>"Spells and abilities your opponents control can't cause you to sacrifice permanents."</summary>
    OpponentsCantMakeYouSacrifice = 1L << 59,
    /// <summary>"If damage would be dealt to this creature, prevent that damage. Put a -1/-1 counter on this creature for each 1 damage prevented this way."</summary>
    PreventsDamageToSelfForMinusCounters = 1L << 60,
    /// <summary>"If a red instant or sorcery spell you control would deal damage, it deals double that damage instead."</summary>
    DoublesDamageOfYourRedInstantsAndSorceries = 1L << 61,
    /// <summary>"Players can't pay life or sacrifice nonland permanents to cast spells or activate abilities."</summary>
    NoLifeOrNonlandSacrificeForCosts = 1L << 62,
    /// <summary>"Players can't pay life or sacrifice creatures to cast spells or activate abilities."</summary>
    NoLifeOrCreatureSacrificeForCosts = 1L << 63,
}

public sealed partial record CardDefinition
{
    /// <summary>Card-wide rules beyond <see cref="Replaces"/>.</summary>
    public ExtraRules ExtraRules { get; init; }
}
