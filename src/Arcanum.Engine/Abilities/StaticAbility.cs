// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;

namespace Arcanum.Engine.Abilities;

/// <summary>Which permanents a static ability affects, relative to its source.</summary>
public enum AffectedScope
{
    /// <summary>The source itself.</summary>
    Self,
    /// <summary>Creatures the source's controller controls.</summary>
    YourCreatures,
    /// <summary>Creatures controlled by the source controller's opponents.</summary>
    OpponentsCreatures,
    /// <summary>Permanents your opponents control.</summary>
    OpponentsPermanents,
    /// <summary>Every creature.</summary>
    AllCreatures,
    /// <summary>The permanent this Aura is attached to.</summary>
    Enchanted,
    /// <summary>The creature this Equipment is attached to.</summary>
    Equipped,
    /// <summary>Permanents the source's controller controls.</summary>
    YourPermanents,
    /// <summary>Every permanent (with a filter: "each land", "each other creature").</summary>
    AllPermanents,
    /// <summary>Soulbond: "as long as this creature is paired with another creature, both creatures …" (nothing while unpaired).</summary>
    SelfAndPaired,
}

/// <summary>Damage a static ability prevents to the permanents it affects.</summary>
/// <summary>Which damage a static ability prevents to the affected permanents ("prevent all combat damage that would be dealt to this creature").</summary>
[Flags]
public enum StaticDamagePrevention
{
    None = 0, Noncombat = 1, Combat = 2, All = Noncombat | Combat,
    /// <summary>"Prevent all damage that would be dealt by [it]": the damage the affected permanents deal, not the damage dealt to them.</summary>
    DealtBy = 4,
    /// <summary>"Prevent all combat damage that would be dealt by [it]."</summary>
    CombatDealtBy = 8,
}

/// <summary>Filter for a static ability: scope, "other" (excludes the source) and an optional subtype.</summary>
public sealed record AffectedFilter(AffectedScope Scope, bool Other = false, string? Subtype = null);

/// <summary>
/// A static ability that changes other objects' characteristics while its source is on the battlefield
/// (rule 604): "Other Goblins you control get +1/+1", "Enchanted creature gets +2/+0 and has trample", ...
/// Applied in layer 6 (keywords) and layer 7c (P/T changes) — rule 613.
/// </summary>
public sealed record StaticAbility(AffectedFilter Affects, int Power = 0, int Toughness = 0, IReadOnlyList<Keyword>? Keywords = null)
    : AbilityDefinition
{
    public IReadOnlyList<Keyword> GrantedKeywords => Keywords ?? Array.Empty<Keyword>();

    /// <summary>Further requirements on the affected objects ("with flying", "attacking", "green", "with +1/+1 counters").</summary>
    public ObjectFilter? Filter { get; init; }

    /// <summary>The ability applies only while this holds ("as long as you have 25 or more life", "during your turn").</summary>
    public Condition? While { get; init; }

    /// <summary>Extra P/T worked out continuously ("+1/+1 for each Forest you control").</summary>
    public Quantity? PowerBonus { get; init; }
    public Quantity? ToughnessBonus { get; init; }

    /// <summary>Creature types added ("is an Angel in addition to its other types").</summary>
    public IReadOnlyList<string>? AddSubtypes { get; init; }

    /// <summary>"Is all creature types" (layer 4).</summary>
    public bool EveryCreatureType { get; init; }

    /// <summary>"Loses all creature types" (layer 4).</summary>
    public bool LosesCreatureTypes { get; init; }

    /// <summary>"Is every land type in addition to its other types" (layer 4): basic land types bring their mana abilities (rule 305.6).</summary>
    public bool EveryLandType { get; init; }

    /// <summary>"Enchanted land is the chosen color" (layer 5): the source's chosen color replaces the affected object's colors.</summary>
    public bool SetChosenColor { get; init; }

    /// <summary>Abilities granted ("Enchanted creature has '{T}: ...'", "Equipped creature has '...'").</summary>
    public IReadOnlyList<AbilityDefinition>? GrantsAbilities { get; init; }

    /// <summary>"Loses all abilities" (layer 6).</summary>
    public bool LosesAllAbilities { get; init; }

    /// <summary>"Loses all abilities except mana abilities" (layer 6).</summary>
    public bool LosesNonManaAbilities { get; init; }

    /// <summary>Sets base power/toughness ("with base power and toughness 1/1", layer 7b).</summary>
    public int? SetPower { get; init; }
    public int? SetToughness { get; init; }

    /// <summary>Base power/toughness worked out for each affected object on its own ("equal to its mana value", layer 7b).</summary>
    public Quantity? SetPowerFrom { get; init; }
    public Quantity? SetToughnessFrom { get; init; }

    /// <summary>Replaces card types / creature types / colors / name (layers 4, 5, 1-ish).</summary>
    public Cards.CardType? SetTypes { get; init; }
    public IReadOnlyList<string>? SetSubtypes { get; init; }
    public IReadOnlyList<string>? SetColors { get; init; }
    /// <summary>"Is a black Zombie in addition to its other colors and types": colors added (layer 5).</summary>
    public IReadOnlyList<string>? AddColors { get; init; }
    public string? SetName { get; init; }

    /// <summary>Card types added ("is an artifact in addition").</summary>
    public Cards.CardType AddTypes { get; init; }

    /// <summary>Grants a mana ability: "{T}: Add [types]" (amount mana of one of them), in addition to its own.</summary>
    public IReadOnlyList<Mana.ManaType>? GrantsMana { get; init; }
    public int GrantsManaAmount { get; init; } = 1;

    /// <summary>"The 'legend rule' doesn't apply to permanents you control" (rule 704.5j).</summary>
    public bool NoLegendRuleForYou { get; init; }

    /// <summary>"The 'legend rule' doesn't apply to creatures you control" (rule 704.5j).</summary>
    public bool NoLegendRuleForYourCreatures { get; init; }

    /// <summary>"The legend rule doesn't apply to Spiders you control": the permanents of yours it doesn't apply to.</summary>
    public ObjectFilter? NoLegendRuleFor { get; init; }

    /// <summary>"… is legendary in addition to its other types" (a type-changing effect, layer 4).</summary>
    public bool AddLegendary { get; init; }

    /// <summary>"Enchanted land is snow": it has that supertype too.</summary>
    public bool AddSnow { get; init; }

    /// <summary>The granted mana ability also sacrifices the permanent as part of its cost ("{T}, Sacrifice this creature: Add …").</summary>
    public bool GrantsManaSacrifice { get; init; }

    /// <summary>With <see cref="GrantsManaOnlyFor"/>: "… or activate an ability of an artifact source" (the restriction covers abilities too).</summary>
    public bool GrantsManaAbilitiesToo { get; init; }

    /// <summary>With <see cref="GrantsManaOnlyFor"/>: "… or to gain a Class level".</summary>
    public bool GrantsManaForClassLevels { get; init; }

    /// <summary>The granted mana's spending restriction ("Spend this mana only to cast a creature spell").</summary>
    public ObjectFilter? GrantsManaOnlyFor { get; init; }

    /// <summary>"You control enchanted permanent" (layer 2).</summary>
    public bool GivesControl { get; init; }

    /// <summary>"The monarch controls enchanted creature" (layer 2; no effect while there is no monarch).</summary>
    public bool GivesControlToMonarch { get; init; }

    /// <summary>"[Affected creatures] can't attack you" (the source's controller).</summary>
    public bool CantAttackYou { get; init; }

    /// <summary>"[Affected creatures] can't block creatures you control" (the source's controller's creatures).</summary>
    public bool CantBlockYourCreatures { get; init; }

    /// <summary>"[Affected creatures] can't attack you or planeswalkers you control" (the source's controller).</summary>
    public bool CantAttackYouOrPlaneswalkers { get; init; }

    /// <summary>"Enchanted creature is goaded" (by the source's controller, rule 701.15).</summary>
    public bool Goads { get; init; }

    /// <summary>"Have protection from Ring-bearers".</summary>
    public bool ProtectionFromRingBearers { get; init; }

    /// <summary>"Has protection from the chosen player" (the player chosen as the source entered).</summary>
    public bool ProtectionFromChosenPlayer { get; init; }

    /// <summary>"Cats you control have protection from Rats": protection from the creature types listed (rule 702.16).</summary>
    public IReadOnlyList<string>? ProtectionFromSubtypes { get; init; }

    /// <summary>"[They] have protection from creatures of the chosen type": the type chosen for the source.</summary>
    public bool ProtectionFromCreaturesOfChosenType { get; init; }

    /// <summary>"Enchanted creature has landwalk of the chosen type" (rule 702.14): the land type chosen for the source.</summary>
    public bool LandwalkChosenType { get; init; }

    /// <summary>"Has protection from creatures" (rule 702.16): from sources of these card types.</summary>
    public Cards.CardType ProtectionFromTypes { get; init; }

    /// <summary>"Has protection from the chosen color. This effect doesn't remove this Aura" (the source's chosen color).</summary>
    public bool ProtectionFromChosenColor { get; init; }

    /// <summary>"Each creature has protection from each of its colors": each affected object, from its own current colors.</summary>
    public bool ProtectionFromOwnColors { get; init; }

    /// <summary>"Has protection from each color among permanents you control. This effect doesn't remove this Aura."</summary>
    public bool ProtectionFromColorsAmongYourPermanents { get; init; }

    /// <summary>"Has protection from each color. This effect doesn't remove Auras."</summary>
    public bool ProtectionFromEachColor { get; init; }

    /// <summary>"Has protection from each color that's not in your commander's color identity" (with no commander, from each color, rule 903.4f).</summary>
    public bool ProtectionFromColorsOutsideCommanderIdentity { get; init; }

    /// <summary>The ability works while its card is in its owner's graveyard ("As long as this card is in your graveyard, …").</summary>
    public bool FromGraveyard { get; init; }

    /// <summary>Adds the creature type chosen as the source entered ("is the chosen type in addition to its other types").</summary>
    public bool AddChosenType { get; init; }

    /// <summary>"Enchanted land is the chosen type": sets its land type to the basic land type chosen as the source entered (rule 305.7).</summary>
    public bool SetChosenLandType { get; init; }

    /// <summary>"Nonbasic lands are Mountains": sets the land type of the lands it affects to this basic land type (rule 305.7).</summary>
    public IReadOnlyList<string>? SetLandType { get; init; }

    /// <summary>"Loses all land types" (layer 4).</summary>
    public bool LosesLandTypes { get; init; }

    /// <summary>The life each use of the mana ability it grants costs ("{T}, Pay 1 life: Add …").</summary>
    public int GrantsManaLifeCost { get; init; }

    /// <summary>Grants ward with this cost ("artifacts and creatures you control have ward {1}").</summary>
    public Mana.ManaCost? GrantsWard { get; init; }

    /// <summary>"Have 'Ward—Pay 2 life'": a ward that costs this much life.</summary>
    public int GrantsWardLife { get; init; }

    /// <summary>"If a triggered ability of [an affected permanent] triggers, that ability triggers an additional time."</summary>
    public bool ExtraTriggers { get; init; }

    /// <summary>"Has all activated abilities of all [filter] cards in your graveyard."</summary>
    public ObjectFilter? GrantsGraveyardAbilities { get; init; }

    /// <summary>"As long as the top card of your library is [a matching card], has all activated abilities of that card" (mana abilities included).</summary>
    public ObjectFilter? GrantsTopOfLibraryAbilities { get; init; }

    /// <summary>With <see cref="GrantsGraveyardAbilities"/>: "… cards in all graveyards" (mana abilities included).</summary>
    public bool GraveyardAbilitiesFromAllGraveyards { get; init; }

    /// <summary>"Has all activated abilities of [filter] creatures you control that don't have the same name as this creature."</summary>
    public ObjectFilter? GrantsYourCreaturesAbilities { get; init; }

    /// <summary>With <see cref="GrantsYourCreaturesAbilities"/>: "of each other [filter] creature", whoever controls it and whatever its name.</summary>
    public bool AbilitiesOfEachOtherCreature { get; init; }

    /// <summary>"Has all loyalty abilities of all other planeswalkers on the battlefield."</summary>
    public bool GrantsOtherPlaneswalkersLoyaltyAbilities { get; init; }

    /// <summary>"Have all activated abilities of all creature cards exiled with this creature."</summary>
    public bool GrantsExiledCreatureAbilities { get; init; }

    /// <summary>"Have all activated abilities of all land cards exiled with this creature": those cards' activated and mana abilities.</summary>
    public ObjectFilter? GrantsExiledCardAbilities { get; init; }

    /// <summary>"You may activate each of those abilities only once each turn": the abilities <see cref="GrantsExiledCardAbilities"/> grants.</summary>
    public bool GrantsOncePerTurn { get; init; }

    /// <summary>"Has all activated and triggered abilities of the last chosen card" (a card exiled with this, <see cref="State.Card.ChosenLinkedCard"/>).</summary>
    public bool GrantsChosenLinkedCardAbilities { get; init; }

    /// <summary>Keywords the affected permanents lose ("loses flying", layer 6).</summary>
    public IReadOnlyList<Keyword>? LosesKeywords { get; init; }

    /// <summary>
    /// "Has flying as long as an exiled card used to craft it has flying. The same is true for …": these keywords, when a card exiled with
    /// the source has them (with <see cref="KeywordsFromExiledProtection"/>, every kind of protection and hexproof from too).
    /// </summary>
    public IReadOnlyList<Keyword>? KeywordsFromExiled { get; init; }

    /// <summary>Protection (and hexproof from) of any kind is among <see cref="KeywordsFromExiled"/>.</summary>
    public bool KeywordsFromExiledProtection { get; init; }

    /// <summary>With <see cref="KeywordsFromExiled"/>: from the creature cards in all graveyards instead ("as long as a creature card with flying is in a graveyard, …").</summary>
    public bool KeywordsFromGraveyards { get; init; }

    /// <summary>Every kind of landwalk is among <see cref="KeywordsFromExiled"/>.</summary>
    public bool KeywordsFromExiledLandwalk { get; init; }

    /// <summary>"Can't be blocked except by [N] or more creatures."</summary>
    public int MinimumBlockers { get; init; }

    /// <summary>"Protection from each mana value of the chosen quality": odd or even, as chosen for the source.</summary>
    public bool ProtectionFromChosenParity { get; init; }

    /// <summary>With <see cref="GrantsYourCreaturesAbilities"/>: "all activated abilities of all lands on the battlefield".</summary>
    public bool AbilitiesOfAllLands { get; init; }

    /// <summary>"Prevent all [noncombat] damage that would be dealt to [affected permanents]".</summary>
    public StaticDamagePrevention PreventsDamage { get; init; }

    /// <summary>"If a source would deal damage to you or a creature you control, prevent N of that damage" (as an ability of the affected permanent).</summary>
    public int PreventsFromEachSource { get; init; }

    /// <summary>"Enchanted creature is a copy of the chosen creature": a continuous copy effect (layer 1) of the creature chosen as the source entered.</summary>
    public bool CopiesChosenCreature { get; init; }

    /// <summary>The affected creatures can't be blocked by creatures matching this ("Juggernauts you control can't be blocked by Walls").</summary>
    public ObjectFilter? GrantsCantBeBlockedBy { get; init; }

    /// <summary>"[Equipped creature] must be blocked by a Horror if able": one creature matching this has to block it (rule 509.1c).</summary>
    public ObjectFilter? GrantsMustBeBlockedBy { get; init; }

    /// <summary>"[Affected] can't block Detectives": attackers matching this it can't block.</summary>
    public ObjectFilter? GrantsCantBlock { get; init; }

    /// <summary>The affected permanent has the creature types of the last creature card exiled with the source, and is still a Shapeshifter.</summary>
    public bool CreatureTypesOfLastExiled { get; init; }

    /// <summary>Card types the affected permanent loses ("isn't a creature", layer 4).</summary>
    public Cards.CardType RemoveTypes { get; init; }

    /// <summary>
    /// The affected creature has "If a creature dying causes a triggered ability of this creature or an emblem you own to trigger, that ability
    /// triggers an additional time."
    /// </summary>
    public bool GrantsDyingTriggerBonus { get; init; }

    /// <summary>The affected permanents have these replacement rules, as if printed ("equipped creature has 'You can't lose the game and
    /// your opponents can't win the game'").</summary>
    public Cards.Replacements GrantsReplaces { get; init; }

    /// <summary>With <see cref="ExtraTriggers"/>: Equipment attached to the source trigger an additional time too ("of Cloud or an Equipment attached to it").</summary>
    public bool ExtraTriggersAttached { get; init; }

    /// <summary>With <see cref="ExtraTriggers"/>: also triggered abilities of its controller's spells that match the filter ("a colorless spell you control").</summary>
    public bool ExtraTriggersSpells { get; init; }

    /// <summary>"Its activated abilities can't be activated" (mana abilities included).</summary>
    public bool CantActivateAbilities { get; init; }

    /// <summary>"Can't be sacrificed": the affected permanents can't be sacrificed (by any player or effect).</summary>
    public bool CantBeSacrificed { get; init; }

    /// <summary>The affected permanents have "Untap this during each other player's untap step".</summary>
    public bool GrantsUntapDuringOthersUntapSteps { get; init; }

    /// <summary>"Enchanted creature can't be the target of spells or abilities your opponents control": the opponents of the
    /// controller of this ability's source can't target the affected permanents.</summary>
    public bool UntargetableByOpponents { get; init; }
}

/// <summary>Attach the source Aura/Equipment to a permanent ("Equip {2}").</summary>
public sealed record AttachSelf(Subject To) : Effect
{
    /// <summary>Reconfigure (rule 702.151): attached this way, the Equipment stops being a creature until it becomes unattached (702.151b).</summary>
    public bool Reconfigure { get; init; }
}

/// <summary>"This permanent becomes saddled until end of turn" (saddle, rule 702.171a).</summary>
public sealed record BecomeSaddled : Effect
{
    /// <summary>"Target Mount … becomes saddled until end of turn": these Mounts instead of the source (permanents that aren't Mounts are skipped).</summary>
    public Subject? Who { get; init; }
}

/// <summary>"It becomes plotted" (702.170): an exiled card becomes plotted; its owner may cast it on a later turn without paying its mana cost.</summary>
public sealed record BecomePlotted(Subject What) : Effect;

/// <summary>"Exile that spell instead of putting it into your graveyard as it resolves. If you do, it becomes plotted." (the spell the trigger is about)</summary>
public sealed record PlotOnResolution(Subject What) : Effect;

/// <summary>"Until end of turn, if you would put one or more +1/+1 counters on a creature you control, put that many plus one +1/+1 counters on it instead."</summary>
public sealed record YourCreatureCountersPlusOneThisTurn : Effect
{
    /// <summary>Every kind of counter, on any permanent you control (not only +1/+1 counters on creatures).</summary>
    public bool AnyKindAnyPermanent { get; init; }
}

/// <summary>"If a source you control would deal noncombat damage to a permanent or player this turn, it deals that much damage plus X instead."</summary>
public sealed record NoncombatDamageBonusThisTurn(Quantity Amount) : Effect;

/// <summary>
/// "Whenever this Equipment becomes attached to a creature, for as long as this Equipment remains attached to it, that creature becomes a
/// copy of a creature card exiled with this Equipment": about the creature the trigger names.
/// </summary>
public sealed record CopyExiledWhileAttached : Effect;

/// <summary>"You may put a face-up exiled card they own into their graveyard": the controller picks one (or none) of the player's face-up exiled cards.</summary>
public sealed record PutExiledCardIntoGraveyard(Subject Owner) : Effect
{
    /// <summary>"A card that has an Adventure": only the matching exiled cards.</summary>
    public ObjectFilter? Filter { get; init; }
}

/// <summary>"Exile target spell. It becomes plotted.": the spell leaves the stack for exile without being countered (a copy ceases to exist).</summary>
public sealed record ExileSpell(Subject What) : Effect
{
    /// <summary>"It becomes plotted" (its owner may cast it as a sorcery on a later turn without paying its mana cost).</summary>
    public bool Plot { get; init; }

    /// <summary>"Exile target spell" for a later "the exiled card" / "a card exiled with it": linked to the source.</summary>
    public bool Linked { get; init; }

    /// <summary>
    /// "Exiles it with X delay counters on it. At the beginning of each of that player's upkeeps, if that card is exiled, remove a delay
    /// counter from it. If the card has no delay counters on it, the player puts it onto the stack as a copy of the original spell."
    /// </summary>
    public Quantity? DelayCounters { get; init; }
}
