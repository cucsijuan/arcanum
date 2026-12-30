// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;

using Arcanum.Engine.Core;

namespace Arcanum.Engine.Abilities;

/// <summary>One instruction carried out when a spell or ability resolves (rule 608.2).</summary>
public abstract record Effect;

public sealed record DealDamage(Quantity Amount, Subject To) : Effect
{
    /// <summary>"The damage can't be prevented" (this damage only, rule 615.12).</summary>
    public bool Unpreventable { get; init; }

    /// <summary>"Excess damage is dealt to that creature's controller instead".</summary>
    public bool ExcessToController { get; init; }

    /// <summary>The object that deals the damage, when it isn't the source of the effect ("it deals X damage", "that creature deals damage").</summary>
    public Subject? From { get; init; }
}
public sealed record DrawCards(Quantity Count, Subject Who) : Effect
{
    /// <summary>"Draw a card and reveal it": the cards drawn are revealed and found.</summary>
    public bool Reveal { get; init; }
}
public sealed record GainLife(Quantity Amount, Subject Who) : Effect;
public sealed record LoseLife(Quantity Amount, Subject Who) : Effect;
public sealed record Destroy(Subject What) : Effect
{
    /// <summary>"They can't be regenerated."</summary>
    public bool CantBeRegenerated { get; init; }

    /// <summary>"Destroy all other creatures": skip tokens this spell or ability created.</summary>
    public bool ExceptCreatedThisWay { get; init; }

    /// <summary>"… with mana value equal to [quantity]": only those (the quantity is counted as the effect resolves).</summary>
    public Quantity? ManaValueIs { get; init; }
}
public sealed record ExileIt(Subject What) : Effect
{
    /// <summary>"Exile each … with mana value less than or equal to [quantity]": the quantity worked out as this effect happens.</summary>
    public Quantity? MaxManaValue { get; init; }

    /// <summary>"… and all other permanents with the same name as that permanent", exiled at the same time.</summary>
    public bool AlsoSameName { get; init; }

    /// <summary>"Exile it with a [kind] counter on it."</summary>
    public CounterKind? WithCounter { get; init; }

    /// <summary>"You may play that card from exile this turn": the effect's controller may play each card exiled this way this turn.</summary>
    public bool PlayableThisTurn { get; init; }

    /// <summary>"Until the end of your next turn, you may cast that card": the effect's controller may cast it (not play a land).</summary>
    public bool CastableUntilEndOfNextTurn { get; init; }

    /// <summary>With <see cref="CastableUntilEndOfNextTurn"/>: "you may play that card", a land too.</summary>
    public bool PlayableUntilEndOfNextTurn { get; init; }

    /// <summary>"… and you may spend mana as though it were mana of any color to cast that spell" (with <see cref="CastableUntilEndOfNextTurn"/>).</summary>
    public bool CastWithAnyColorMana { get; init; }

    /// <summary>"Its owner may play it until the end of their next turn."</summary>
    public bool OwnerMayPlayUntilEndOfTheirNextTurn { get; init; }

    /// <summary>"For each card exiled this way, you may play that card for as long as it remains exiled, and mana of any type can be
    /// spent to cast that spell."</summary>
    public bool YouMayPlayAnyMana { get; init; }

    /// <summary>"You may cast that card for as long as it remains exiled, and you may spend colorless mana as though it were mana of any color
    /// to cast that spell."</summary>
    public bool YouMayCastColorlessAsAnyColor { get; init; }

    /// <summary>"Its owner may play it for as long as it remains exiled."</summary>
    public bool OwnerMayPlay { get; init; }

    /// <summary>Airbend: the owner exiles it; while it remains exiled, its owner may cast it for {2} rather than its mana cost.</summary>
    public bool Airbend { get; init; }

    /// <summary>
    /// "For as long as you control [this], you may cast the exiled card during your turn by waterbending {X} rather than paying its mana
    /// cost, where X is its mana value": the effect's controller may cast it so.
    /// </summary>
    public bool WaterbendCast { get; init; }

    /// <summary>
    /// "You may cast it this turn, and mana of any type can be spent to cast that spell. If that spell would be put into a graveyard, exile it
    /// instead."
    /// </summary>
    public bool CastThisTurnAnyManaExileInstead { get; init; }

    /// <summary>"You may play it for as long as you control [this]".</summary>
    public bool YouMayPlayWhileYouControlSource { get; init; }

    /// <summary>"All other ...": skip tokens this spell or ability created.</summary>
    public bool ExceptCreatedThisWay { get; init; }

    /// <summary>Linked to this object (rule 607): a later "return the exiled card" of the same object finds it.</summary>
    public bool Linked { get; init; }
}
public sealed record ReturnToHand(Subject What) : Effect
{
    /// <summary>"You may put one of those cards with mana value 4 or less onto the battlefield instead of putting it into your hand": the cards that may go.</summary>
    public ObjectFilter? OneToBattlefieldFilter { get; init; }

    /// <summary>When the one-onto-the-battlefield option applies ("if this spell was bargained").</summary>
    public Condition? OneToBattlefieldIf { get; init; }

    /// <summary>"…and all other permanents with the same name as that permanent": those return at the same time.</summary>
    public bool AlsoSameName { get; init; }
}
public sealed record TapIt(Subject What) : Effect;
public sealed record UntapIt(Subject What) : Effect;
/// <summary>"Target opponent exiles the top X cards of their library" (face up; the cards are "exiled this way").</summary>
public sealed record ExileTopOfLibrary(Quantity Count, Subject Who) : Effect
{
    /// <summary>"… exile it and the top card of your library in a face-down pile": exiled face down.</summary>
    public bool FaceDown { get; init; }
}

public sealed record Mill(Quantity Count, Subject Who) : Effect
{
    /// <summary>"If two nonland cards that share a color were milled this way, repeat this process."</summary>
    public bool RepeatWhileNonlandShareColor { get; init; }

    /// <summary>"Puts the bottom card of their library into their graveyard": from the bottom, which isn't milling (rule 701.13).</summary>
    public bool FromBottom { get; init; }
}
/// <summary>
/// "For each player, you choose a creature that player controls. Then each player sacrifices all other creatures they control
/// that don't share a creature type with the chosen creature they control."
/// </summary>
public sealed record SacrificeNotSharingTypeWithChosen : Effect;

/// <summary>
/// "Target opponent reveals X cards from their hand. You choose one of those cards. That player exiles it. If an instant or sorcery
/// card is exiled this way, you may cast it for as long as you control this creature, and mana of any type can be spent to cast that spell."
/// </summary>
public sealed record RevealFromHandYouChooseExile(Quantity Count, Subject Who) : Effect;

/// <summary>"Exile that card with a [kind] counter on it instead of putting it into your graveyard as it resolves" (the spell the trigger is about).</summary>
public sealed record ExileWithCounterWhenResolves(CounterKind Kind) : Effect;

/// <summary>
/// "Reveal cards from the top of your library until you reveal X nonland cards, where X is the number of colors among permanents you
/// control. For each of those colors, you may exile a card of that color from among the revealed cards. Then shuffle. You may cast the
/// exiled cards this turn."
/// </summary>
public sealed record RevealNonlandExileOnePerColor : Effect;

/// <summary>
/// Champion a [filter] (rule 702.72a): "When this enters, sacrifice it unless you exile another [filter] you control." The card
/// exiled is linked to this permanent (it comes back when this leaves, with "returnLinkedExiled") and triggers "championed".
/// </summary>
public sealed record Champion(ObjectFilter Filter) : Effect;

/// <summary>"Counter all spells your opponents control and all abilities your opponents control."</summary>
public sealed record CounterAllOfOpponents : Effect
{
    /// <summary>"Counter each spell you don't control": no abilities.</summary>
    public bool SpellsOnly { get; init; }
}

public sealed record CounterSpell(Subject What) : Effect
{
    /// <summary>"Unless its controller pays {N}".</summary>
    public Mana.ManaCost? UnlessPays { get; init; }

    /// <summary>A countered ability's source that is an artifact, creature, or planeswalker loses all abilities for as long as this remains on the battlefield.</summary>
    public bool AbilitySourceLosesAbilities { get; init; }

    /// <summary>A permanent spell countered this way is exiled, and its countering player may cast it for free while it stays exiled.</summary>
    public bool ExilePermanentPlayable { get; init; }

    /// <summary>"Unless its controller pays {X}" / "{1} for each card in your graveyard": generic mana worked out as it resolves.</summary>
    public Quantity? UnlessPaysGeneric { get; init; }

    /// <summary>"If that spell is countered this way, exile it instead of putting it into its owner's graveyard."</summary>
    /// <summary>"If they do, surveil 2": what happens when the controller pays.</summary>
    public IReadOnlyList<Effect>? IfPaid { get; init; }

    /// <summary>Exiled instead of going to the graveyard (any spell), and its caster's opponent may cast it free while it stays exiled.</summary>
    public bool ExilePlayable { get; init; }

    public bool ExileIfCountered { get; init; }

    /// <summary>"If that spell is countered this way, put it into its owner's hand instead of into that player's graveyard."</summary>
    public bool ToHandIfCountered { get; init; }

    /// <summary>"If that spell is countered this way, put that card on your choice of the top or bottom of its owner's library instead of into that player's graveyard."</summary>
    public bool TopOrBottomIfCountered { get; init; }

    /// <summary>"If that spell is countered this way, put it on top of its owner's library instead of into that player's graveyard."</summary>
    public bool TopIfCountered { get; init; }

    /// <summary>"If an artifact or creature spell is countered this way, put that card onto the battlefield under your control instead of into its owner's graveyard."</summary>
    public ObjectFilter? BattlefieldInsteadIf { get; init; }
}

/// <summary>"Target creature gets +N/+N (and gains a keyword) until end of turn."</summary>
public sealed record PumpUntilEndOfTurn(Quantity Power, Quantity Toughness, Subject What, IReadOnlyList<Keyword>? Keywords = null) : Effect
{
    /// <summary>Keywords it loses until end of turn ("loses indestructible").</summary>
    public IReadOnlyList<Keyword>? LoseKeywords { get; init; }

    /// <summary>"… and can't have [those keywords]": the loss applies after every grant, whatever its timestamp.</summary>
    public bool CantHaveLostKeywords { get; init; }

    /// <summary>"It loses defender and gains trample" with no duration.</summary>
    public bool Permanent { get; init; }

    /// <summary>Lasts as long as the source stays on the battlefield instead of until end of turn.</summary>
    public bool WhileSourceRemains { get; init; }

    /// <summary>"For as long as this artifact remains tapped" (with <see cref="WhileSourceRemains"/>): also ends once the source untaps.</summary>
    public bool WhileSourceTapped { get; init; }

    /// <summary>"For as long as you control this Saga": also ends once the ability's controller stops controlling the source.</summary>
    public bool WhileYouControlSource { get; init; }

    /// <summary>Lasts until the ability's controller's next turn instead of until end of turn.</summary>
    public bool UntilYourNextTurn { get; init; }

    /// <summary>"Can't be blocked by [filter] creatures" ("except by Spirits": the creatures that aren't): blockers matching this can't block it.</summary>
    public ObjectFilter? CantBeBlockedBy { get; init; }

    /// <summary>"Gain protection from the color of your choice" (after a "chooseColor" effect: the source's chosen color).</summary>
    /// <summary>"Each attacking creature gets +1/+0 for each … defending player controls": the amounts are worked out for each creature on its own.</summary>
    public bool PerObject { get; init; }

    public bool ProtectionFromChosenColor { get; init; }

    /// <summary>"Gains protection from artifacts until end of turn": protection from these card types.</summary>
    public Cards.CardType ProtectionFromTypes { get; init; }

    /// <summary>"Gain protection from non-Human creatures until end of turn": protection from sources matching this.</summary>
    public ObjectFilter? ProtectionFrom { get; init; }
}

/// <summary>Put +1/+1 (or -1/-1) counters on a creature.</summary>
public sealed record AddCounters(Quantity Count, Subject What, CounterKind Kind = CounterKind.PlusOnePlusOne) : Effect
{
    /// <summary>A modular triggered ability's counters (rule 702.43a), which "modular counters plus one" replacements change.</summary>
    public bool FromModular { get; init; }

    /// <summary>The player who puts the counters ("that player may put a +1/+1 counter on this creature"); the controller when null.</summary>
    public Subject? By { get; init; }
}

/// <param name="Tapped">The tokens enter tapped.</param>
public sealed record CreateTokens(CardDefinition Token, Quantity Count, Subject Controller, bool Tapped = false) : Effect
{
    /// <summary>"… and all triggered abilities of the exiled cards": those exiled to pay for this.</summary>
    public bool WithTriggersOfExiledForCost { get; init; }

    /// <summary>"Investigate" (701.16a): each Clue is one investigation, which "whenever you investigate" sees.</summary>
    public bool Investigate { get; init; }
    /// <summary>"For each opponent, create … tapped and attacking that player or a planeswalker they control."</summary>
    public bool AttackingEachOpponent { get; init; }

    /// <summary>"Tapped and attacking" with the defending player or planeswalker chosen by the token's controller (rule 508.4).</summary>
    public bool AttackingChosenDefender { get; init; }

    /// <summary>"… that's blocking that creature": they enter blocking the attacking creature the ability is about (rule 509.4).</summary>
    public bool BlockingTriggered { get; init; }

    /// <summary>"Tapped and attacking that opponent": attacking the trigger's defending player.</summary>
    public bool AttackingTriggerDefender { get; init; }

    /// <summary>"For each opponent, create [tokens] that attack that opponent this turn if able."</summary>
    public bool ForEachOpponentMustAttack { get; init; }

    /// <summary>
    /// "An Aura token … attached to target creature": the Aura token enters attached to the first of these it can enchant. When there is
    /// none, the Aura token isn't created (rule 303.4h: an Aura put onto the battlefield attached to something it can't enchant stays where it is).
    /// </summary>
    public Subject? AttachTo { get; init; }

    /// <summary>With <see cref="AttachTo"/>: "for each of those, create [an Aura token] attached to it" (one batch per host it can enchant).</summary>
    public bool AttachToEach { get; init; }

    /// <summary>"Sacrifice that token at end of combat".</summary>
    public bool SacrificeAtEndOfCombat { get; init; }

    /// <summary>"Exile that token at end of combat."</summary>
    public bool ExileAtEndOfCombat { get; init; }

    /// <summary>"At the beginning of the end step on your next turn, sacrifice that token" (a delayed trigger, rule 603.7).</summary>
    public bool SacrificeAtEndStepOfYourNextTurn { get; init; }

    /// <summary>"Sacrifice those tokens at the beginning of your next upkeep" (a delayed trigger, rule 603.7).</summary>
    public bool SacrificeAtYourNextUpkeep { get; init; }

    /// <summary>"Tapped and attacking": they attack the player (or planeswalker) the triggering creature attacks.</summary>
    public bool Attacking { get; init; }

    /// <summary>"They gain haste until end of turn."</summary>
    public bool HasteUntilEndOfTurn { get; init; }

    /// <summary>"An X/X token": its power and toughness worked out as it's created.</summary>
    public Quantity? PowerAndToughness { get; init; }

    /// <summary>"With power equal to … and toughness equal to …": worked out as it's created, each on its own.</summary>
    public (Quantity Power, Quantity Toughness)? Stats { get; init; }
}

public enum CounterKind { PlusOnePlusOne, MinusOneMinusOne, Loyalty, Stun, Divinity, Revival, Page, Wish, Soul, Incubation, Fellowship, Bait, Stash, Lore, Hone, Quest, Trample, Indestructible, Lifelink, Shadow, Hope, Influence, Burden, Despair,
    FirstStrike, DoubleStrike, Deathtouch, Flying, Haste, Hexproof, Menace, Reach, Vigilance, Verse, Charge, Ribbon, Luck, Unity, Time, Corpse, Gold, Phylactery, Storage, Finality, Blight, Point, Shield, Vow, Cell, Story, Flood, Supply, Coin, Hoofprint, Ingredient, Acorn, Growth, Dream, Tower, Decayed, MinusZeroMinusOne, Rally, Experience, Void, Possession, Nest, Rev, Slumber, Study, Hatchling, Pressure, Hour, Skewer, Loot, Bounty, Hit, Level, Net, Chorus, Dread, Landmark, Bore, Bloodstain, Unlock, Impostor, Duty, Fire, Conqueror, Ice, Age, Promotion, Peace, Plan, Invasion, Saurian, Incarnation, Film, Ingenuity, Fuse, Corruption, Mining, Blaze, Doom, Training, Strife, Soot, Blood, Feather, Fade, Delay, Eon, Exalted, Collection, Oil, Fate, Everything, Hatching, Ki, Spore, Gem, Slime, Eyeball, Awakening, Night, Voyage, Ghostform, Knowledge, Petrification, Defense, Invitation, Omen, Plot, Manifestation, Filibuster, Muster, Bribery, Velocity, Brick, Prey, Valor, Ember, Flame, Ritual, Judgment, Bloodline, Suspect, Croak, Crystal, Isolation, Enlightened, Harmony, Component, Silver, Foreshadow, Fetch }

/// <summary>Look at the top N cards of your library; put any number on the bottom, the rest back on top (rule 701.22).</summary>
public sealed record Scry(int Count) : Effect
{
    /// <summary>"Target player scries N": who scries (you when null).</summary>
    public Subject? Who { get; init; }

    /// <summary>"Scry X": the number worked out as it happens.</summary>
    public Quantity? CountFrom { get; init; }
}

/// <summary>Look at the top N cards of your library; put any number into your graveyard, the rest back on top (rule 701.25).</summary>
public sealed record Surveil(int Count) : Effect
{
    /// <summary>"Surveil X, where X is …": the count worked out as the effect happens (instead of <see cref="Count"/>).</summary>
    public Quantity? CountFrom { get; init; }
}

/// <summary>Each of two creatures deals damage equal to its power to the other (rule 701.14).</summary>
public sealed record Fight(Subject First, Subject Second) : Effect;

/// <summary>"[Player] discards N cards" — the discarding player chooses.</summary>
public sealed record Discard(Quantity Count, Subject Who) : Effect
{
    /// <summary>"Discards N cards at random" (rule 701.9b): the cards are chosen at random, not by the player.</summary>
    public bool AtRandom { get; init; }

    /// <summary>"Each opponent who can't loses N life": a player with no card in hand to discard loses this much life instead.</summary>
    public int OtherwiseLoseLife { get; init; }
}

/// <summary>Effects that happen only if a condition holds when the effect is reached ("If you control a Wizard, ...").</summary>
public sealed record IfThen(Condition Condition, IReadOnlyList<Effect> Then, IReadOnlyList<Effect>? Else = null) : Effect;

/// <summary>"You may [effects]": the controller chooses whether to carry them out as the ability resolves.</summary>
public sealed record MayDo(string Prompt, IReadOnlyList<Effect> Effects) : Effect
{
    /// <summary>"Do this only once each turn": not offered again this turn once done.</summary>
    public bool OncePerTurn { get; init; }

    /// <summary>"If you don't, …".</summary>
    public IReadOnlyList<Effect>? Else { get; init; }

    /// <summary>Who decides ("that creature's controller may have …"); the controller when absent. The effects stay the source's.</summary>
    public Subject? Who { get; init; }
}

/// <summary>Put cards (from a graveyard, usually) onto the battlefield; "under your control" unless <paramref name="UnderOwnersControl"/>.</summary>
public sealed record PutOntoBattlefield(Subject What, bool Tapped = false, bool UnderOwnersControl = false) : Effect
{
    /// <summary>"If it enters as a creature, it enters with an additional +1/+1 counter on it": its counters only then.</summary>
    public bool CountersIfCreature { get; init; }

    /// <summary>Only the matching cards among them ("put all artifact cards from among them onto the battlefield").</summary>
    public ObjectFilter? Matching { get; init; }

    /// <summary>"It … has no abilities": it loses all abilities from then on (with its new types).</summary>
    public bool NoAbilities { get; init; }

    /// <summary>"Return it to the battlefield face down" (a 2/2 creature, or <see cref="FaceDownAs"/>); with <see cref="FaceDownChoice"/> its controller chooses face up or face down.</summary>
    public bool FaceDown { get; init; }
    public bool FaceDownChoice { get; init; }
    public Cards.CardDefinition? FaceDownAs { get; init; }

    /// <summary>"Each of them is a 1/1 Spirit …": its base power and toughness from now on.</summary>
    public int? SetPower { get; init; }
    public int? SetToughness { get; init; }

    /// <summary>"Tapped and attacking": it attacks a player or planeswalker its controller chooses (rule 508.4).</summary>
    public bool Attacking { get; init; }

    /// <summary>With <see cref="Attacking"/>: it attacks the player the trigger is about ("it enters tapped and attacking that player").</summary>
    public bool AttackingTriggeredPlayer { get; init; }

    /// <summary>An Aura returned "attached to" this (a target creature).</summary>
    public Subject? AttachTo { get; init; }

    /// <summary>"They're an artifact" / "They are Food artifacts": its card types (and subtypes) from now on.</summary>
    public Cards.CardType? SetTypes { get; init; }
    public IReadOnlyList<string>? SetSubtypes { get; init; }

    /// <summary>"It's a land named Moon": the name it has on the battlefield.</summary>
    public string? SetName { get; init; }

    /// <summary>"It gains '{T}: Add {C}.'": a mana ability it has on the battlefield.</summary>
    public IReadOnlyList<Mana.ManaType>? GrantsMana { get; init; }

    /// <summary>Abilities it has from now on, besides its own.</summary>
    public IReadOnlyList<AbilityDefinition>? AddAbilities { get; init; }

    /// <summary>It enters with these +1/+1 counters, and keeps these extra creature types and keywords.</summary>
    public int Counters { get; init; }

    /// <summary>"With X additional +1/+1 counters on it": the number worked out as it resolves (instead of <see cref="Counters"/>).</summary>
    public Quantity? CountersFrom { get; init; }
    public CounterKind CounterKind { get; init; } = CounterKind.PlusOnePlusOne;

    /// <summary>"With a vigilance counter and a lifelink counter on it": one counter of each kind.</summary>
    public IReadOnlyList<CounterKind>? CounterKinds { get; init; }
    public IReadOnlyList<string>? AddSubtypes { get; init; }
    public IReadOnlyList<Cards.Keyword>? AddKeywords { get; init; }

    /// <summary>"That creature is black in addition to its other colors."</summary>
    public IReadOnlyList<string>? AddColors { get; init; }

    /// <summary>
    /// "Return it to the battlefield transformed": a double-faced card enters with its back face up (rule 712.14a); a card
    /// that isn't double-faced stays where it is.
    /// </summary>
    public bool Transformed { get; init; }

    /// <summary>"If it would leave the battlefield, exile it instead of putting it anywhere else" (rule 614.1a), for as long as it stays.</summary>
    public bool ExileIfLeaves { get; init; }

    /// <summary>"If it's a permanent card": an instant or sorcery card stays where it is.</summary>
    public bool PermanentCardsOnly { get; init; }

    /// <summary>"It's a 1/1 Spirit creature … in addition to its other types": card types it gets.</summary>
    public CardType AddTypes { get; init; }
}

/// <summary>
/// Search the controller's library for up to <paramref name="Count"/> cards matching <paramref name="Filter"/>,
/// put them into <paramref name="To"/> (hand, battlefield, graveyard or the top of the library), then shuffle.
/// </summary>
public sealed record SearchLibrary(ObjectFilter Filter, int Count, State.Zone To, bool Tapped = false) : Effect
{
    /// <summary>The library isn't shuffled yet: another part of the same search follows ("Then repeat this process for… Then shuffle").</summary>
    public bool NoShuffle { get; init; }

    /// <summary>"… that shares a creature type with the sacrificed creature" (as it last existed on the battlefield).</summary>
    public bool SharesCreatureTypeWithSacrificed { get; init; }

    /// <summary>"Put that card onto the battlefield attached to [this creature]": the Aura's host; one it can't enchant leaves the Aura in the library (303.4g).</summary>
    public Subject? AttachTo { get; init; }

    /// <summary>"Put it onto the battlefield tapped under [that player]'s control."</summary>
    public Subject? UnderControlOf { get; init; }

    /// <summary>The player <see cref="UnderControlOf"/> names, found as the effect resolves.</summary>
    public Core.PlayerId? UnderPlayer { get; init; }

    /// <summary>"Attached to [that player]": the player <see cref="AttachTo"/> names, found as the effect resolves (a Curse).</summary>
    public Core.PlayerId? AttachToPlayer { get; init; }

    /// <summary>The host <see cref="AttachTo"/> names, found as the effect resolves.</summary>
    public Core.CardId? AttachToCard { get; init; }

    /// <summary>"Search target player's library": whose library the controller searches (that player shuffles it after).</summary>
    public Subject? LibraryOf { get; init; }

    /// <summary>"Exile it face down": the card found is exiled face down (the searcher knows it).</summary>
    public bool FaceDown { get; init; }

    /// <summary>The card exiled this way is linked to the source ("the exiled card" in its later abilities).</summary>
    public bool Linked { get; init; }

    /// <summary>"Any number of cards with total mana value N or less": chosen one at a time, within what is left of the total.</summary>
    public int? TotalManaValueAtMost { get; init; }

    /// <summary>"Search your library for a Forest card and a Plains card": one card for each of these filters, chosen one at a time.</summary>
    public IReadOnlyList<ObjectFilter>? Each { get; init; }

    /// <summary>"Put it into your hand or graveyard": the searcher chooses, for each card found, instead of <see cref="To"/>.</summary>
    public bool HandOrGraveyard { get; init; }

    /// <summary>"Onto the battlefield … with a stun counter on it": the counter it enters with.</summary>
    public CounterKind? EntersWithCounter { get; init; }

    /// <summary>How many <see cref="EntersWithCounter"/> counters it enters with ("with seven charge counters on it").</summary>
    public int EntersWithCounterCount { get; init; } = 1;

    /// <summary>"If [condition] and the revealed card is [filter], put that card onto the battlefield instead of putting it into your hand."</summary>
    public Condition? BattlefieldInsteadIf { get; init; }
    public ObjectFilter? BattlefieldInsteadIfFound { get; init; }

    /// <summary>"If [condition], you may put that card onto the battlefield tapped. If you don't, put it into your hand": decided once it's found.</summary>
    public Condition? MayBattlefieldIf { get; init; }

    /// <summary>With <see cref="MayBattlefieldIf"/>: it is put onto the battlefield untapped (the card doesn't say "tapped").</summary>
    public bool MayBattlefieldUntapped { get; init; }

    /// <summary>Up to this many instead of <see cref="Count"/> ("that many basic land cards").</summary>
    public Quantity? CountFrom { get; init; }

    /// <summary>"With different names": the cards found all have different names.</summary>
    public bool DifferentNames { get; init; }

    /// <summary>"Put one onto the battlefield tapped and the other into your hand."</summary>
    public bool OneToBattlefieldRestToHand { get; init; }

    /// <summary>"Put one into your hand and the other into your graveyard" (a single one found goes into the hand).</summary>
    public bool OneToHandRestToGraveyard { get; init; }
    /// <summary>"An opponent chooses two of those cards. Put the chosen cards into your graveyard and the rest [where it goes]."</summary>
    public int OpponentChoosesToGraveyard { get; init; }

    /// <summary>Whose library (and who searches): the controller by default.</summary>
    public Subject? Who { get; init; }

    /// <summary>"May search": the searching player is asked first.</summary>
    public bool Optional { get; init; }

    /// <summary>"Reveal it": the card found is shown to every player.</summary>
    public bool Reveal { get; init; }

    /// <summary>"With mana value X or less" (the X of the spell or ability).</summary>
    public bool MaxManaValueX { get; init; }

    /// <summary>"With mana value equal to 1 plus the sacrificed artifact's mana value": worked out on resolution.</summary>
    public Quantity? ManaValueIs { get; init; }

    /// <summary>"A card with the same name as that creature": the name of this subject's object as it resolves.</summary>
    public Subject? SameNameAs { get; init; }

    /// <summary>"With mana value less than or equal to [quantity]" (your devotion to black, ...).</summary>
    public Quantity? MaxManaValueFrom { get; init; }

    /// <summary>"Basic land cards that share a land type".</summary>
    public bool ShareLandType { get; init; }

    /// <summary>"Put both cards onto the battlefield": the cards this effect exiled earlier enter together with what's found.</summary>
    public bool WithExiled { get; init; }
}

/// <summary>"[Players] sacrifice N [permanents] of their choice."</summary>
public sealed record Sacrifice(Quantity Count, ObjectFilter Filter, Subject Who) : Effect
{
    /// <summary>"Sacrifices a creature and a planeswalker": also one permanent matching this, another than the first (each if able).</summary>
    public ObjectFilter? And { get; init; }

    /// <summary>"Each player who can't discards a card": how many cards a player who sacrificed nothing discards.</summary>
    public int OtherwiseDiscard { get; init; }
}

/// <summary>Put a target creature on the top or bottom of its owner's library (the owner chooses: "on their choice").</summary>
/// <summary>"Put each card exiled with this into its owner's graveyard": the cards move at once (not a mill or a discard).</summary>
public sealed record PutIntoGraveyard(Subject What) : Effect;

/// <summary>"Your life total becomes N": the player gains or loses the difference (rule 119.5).</summary>
public sealed record LifeTotalBecomes(Quantity Amount, Subject Who) : Effect;

public sealed record PutIntoLibrary(Subject What, bool Bottom = false) : Effect
{
    /// <summary>Always on top (no choice).</summary>
    public bool Top { get; init; }

    /// <summary>"Second from the top" (2), "fifth from the top" (5): that position, or the bottom of a shorter library.</summary>
    public int Position { get; init; }

    /// <summary>The position as a quantity ("just beneath the top X cards of that library": X plus one), instead of <see cref="Position"/>.</summary>
    public Quantity? PositionFrom { get; init; }

    /// <summary>"Second from the top or on the bottom": its owner chooses between <see cref="Position"/> and the bottom.</summary>
    public bool OrBottom { get; init; }
}

/// <summary>"Put your choice of a counter from among first strike, vigilance, … on it".</summary>
public sealed record AddChosenCounter(IReadOnlyList<CounterKind> Kinds, Subject What) : Effect;

/// <summary>"Put one of each of those kinds of counters on …": the kinds the trigger was about.</summary>
public sealed record AddCountersOfTriggeredKinds(Subject What) : Effect
{
    /// <summary>"The same number and kind of counters": as many of each kind as were put (the trigger's amount), not one.</summary>
    public bool SameNumber { get; init; }
}

/// <summary>One of the choices of <see cref="ChooseOneEffect"/>.</summary>
public sealed record EffectChoice(string Text, IReadOnlyList<Effect> Effects);

/// <summary>"Gains your choice of lifelink or indestructible": the controller chooses one as it resolves (not a modal spell).</summary>
public sealed record ChooseOneEffect(IReadOnlyList<EffectChoice> Choices) : Effect
{
    /// <summary>"Choose up to X —": any number of different choices up to this many, done in the order printed.</summary>
    public Quantity? UpTo { get; init; }

    /// <summary>"Choose one at random."</summary>
    public bool AtRandom { get; init; }
}

/// <summary>The spell's controller gains control of the subject (until end of turn when <paramref name="UntilEndOfTurn"/>).</summary>
public sealed record GainControl(Subject What, bool UntilEndOfTurn = false, Subject? NewController = null) : Effect
{
    /// <summary>"For as long as this creature remains on the battlefield" (not only while you control it).</summary>
    public bool WhileSourceRemains { get; init; }

    /// <summary>"For as long as this artifact remains tapped" (rule 611.2b: nothing happens if it is already untapped).</summary>
    public bool WhileSourceTapped { get; init; }

    /// <summary>"For as long as you control this creature": ends once the source leaves or its controller changes (rule 611.2b).</summary>
    public bool WhileYouControlSource { get; init; }

    /// <summary>"Until the end of your next turn".</summary>
    public bool UntilEndOfYourNextTurn { get; init; }

    /// <summary>"For as long as they're the monarch": the player the trigger is about; nothing happens if they aren't the monarch as this resolves.</summary>
    public bool WhileTriggeredPlayerIsMonarch { get; init; }

    /// <summary>"For as long as it has a [kind] counter on it".</summary>
    public CounterKind? WhileCounter { get; init; }

    /// <summary>"For as long as that Aura is attached to it": the Aura the trigger is about.</summary>
    public bool WhileTriggeringAttachmentAttached { get; init; }
}

/// <summary>
/// Effects of one chosen mode of a modal spell: their target indices start at <paramref name="TargetOffset"/> in the
/// stack object's targets. Built by the engine when modes are chosen.
/// </summary>
public sealed record ModeEffects(int TargetOffset, IReadOnlyList<Effect> Effects) : Effect;

/// <summary>Exile until the source leaves the battlefield ("until this enchantment leaves the battlefield").</summary>
public sealed record ExileUntilSourceLeaves(Subject What) : Effect
{
    /// <summary>"… and all other [filter] permanents that player controls with the same name as that permanent."</summary>
    public ObjectFilter? AndSameNameOfItsController { get; init; }

    /// <summary>"You may cast that card for as long as it remains exiled, and mana of any type can be spent to cast that spell."</summary>
    public bool Castable { get; init; }
}

/// <summary>Exile, then return to the battlefield at the beginning of the next end step (under its owner's control, or yours).</summary>
public sealed record ExileAndReturnAtEndStep(Subject What, bool UnderYourControl = false) : Effect
{
    /// <summary>"Return it … with a +1/+1 counter on it" / "with a flying counter on it".</summary>
    public CounterKind? ReturnCounter { get; init; }

    /// <summary>"Return it to the battlefield tapped".</summary>
    public bool ReturnTapped { get; init; }

    /// <summary>With <see cref="ReturnCounter"/>: "if it enters as a creature, it enters with an additional … counter on it".</summary>
    public bool CounterIfCreature { get; init; }

    /// <summary>"If a land enters this way, it enters tapped."</summary>
    public bool ReturnLandsTapped { get; init; }
}

/// <summary>Create token copies of a permanent, optionally with haste and "sacrifice it at the beginning of the next end step".</summary>
public sealed record CreateTokenCopy(Subject Of, Quantity Count, bool Haste = false, bool SacrificeAtEndStep = false) : Effect
{
    /// <summary>"Sacrifice that token at end of combat."</summary>
    public bool SacrificeAtEndOfCombat { get; init; }

    /// <summary>With <see cref="Each"/>: only those that match ("for each creature card revealed this way").</summary>
    public ObjectFilter? OnlyMatching { get; init; }

    /// <summary>"Except it … loses soulbond": keyword abilities the copy doesn't have.</summary>
    public IReadOnlyList<string> LoseKeywords { get; init; } = Array.Empty<string>();

    /// <summary>"Except it enters with an additional +1/+1 counter on it."</summary>
    public int EnterCounters { get; init; }

    /// <summary>The same, worked out as the copy is created ("it enters with half that many +1/+1 counters").</summary>
    public Quantity? EnterCountersFrom { get; init; }

    /// <summary>"Its controller creates a token that's a copy of that creature": the copied permanent's controller creates it.</summary>
    public bool ForItsController { get; init; }

    /// <summary>"A copy of one of those permanents": the controller chooses one of the objects <see cref="Of"/> names, as this resolves.</summary>
    public bool OneOf { get; init; }

    /// <summary>With <see cref="OneOf"/>: only those still matching this as it resolves ("other permanents you control").</summary>
    public ObjectFilter? OneOfFilter { get; init; }

    /// <summary>"Target player creates a token that's a copy of …": the player who creates it (default: you).</summary>
    public Subject? For { get; init; }

    /// <summary>For a copy of "exiled": the card most recently exiled by this effect only.</summary>
    public bool OnlyLastExiled { get; init; }

    /// <summary>"For each creature target player controls, create a token that's a copy of that creature": one copy of each object.</summary>
    public bool Each { get; init; }

    /// <summary>"Create a token that's a copy of that permanent attached to that creature": an Aura or Equipment copy enters attached to it.</summary>
    public Subject? AttachTo { get; init; }

    /// <summary>"Sacrifice that token at the beginning of the next upkeep."</summary>
    public bool SacrificeAtNextUpkeep { get; init; }

    /// <summary>"Sacrifice it at the beginning of your next end step."</summary>
    public bool SacrificeAtYourNextEndStep { get; init; }

    /// <summary>"Exile the token at end of combat."</summary>
    public bool ExileAtEndOfCombat { get; init; }

    /// <summary>With <see cref="Attacking"/>: "attacking that player" (the player the trigger is about).</summary>
    public bool AttackingTriggeredPlayer { get; init; }

    /// <summary>"Except the tokens aren't legendary."</summary>
    public bool NotLegendary { get; init; }

    /// <summary>"Except it's legendary": the copy has the legendary supertype in addition to its copied ones (rule 707.9b).</summary>
    public bool AddLegendary { get; init; }

    /// <summary>"With no mana cost" (embalm, eternalize): the copy's mana cost is none, so its colors are only those it's given.</summary>
    public bool NoManaCost { get; init; }

    /// <summary>The token is made by embalm ("if this creature was embalmed").</summary>
    public bool Embalm { get; init; }

    /// <summary>The token is made by eternalize.</summary>
    public bool Eternalize { get; init; }

    /// <summary>"Except it's a Nightmare in addition to its other types."</summary>
    public IReadOnlyList<string>? AddSubtypes { get; init; }

    /// <summary>"Except it's a 3/3 black Wraith with menace" / "except it's a Food artifact … and it loses all other card types".</summary>
    /// <summary>"Except its power is equal to the total power of those creatures": worked out as the effect resolves (overrides <see cref="SetPower"/>).</summary>
    public Quantity? SetPowerFrom { get; init; }
    public Quantity? SetToughnessFrom { get; init; }

    /// <summary>"Except its starting loyalty is 1".</summary>
    public int? SetLoyalty { get; init; }
    public int? SetPower { get; init; }
    public int? SetToughness { get; init; }
    /// <summary>"A red Balloon in addition to its other colors": colors added to the copied ones.</summary>
    public IReadOnlyList<string>? AddColors { get; init; }
    public IReadOnlyList<string>? SetColors { get; init; }
    public CardType? SetTypes { get; init; }
    public IReadOnlyList<string>? SetSubtypes { get; init; }
    /// <summary>"A … creature in addition to its other types".</summary>
    public CardType AddTypes { get; init; }
    public IReadOnlyList<string>? AddKeywords { get; init; }
    public IReadOnlyList<AbilityDefinition>? AddAbilities { get; init; }

    public bool Tapped { get; init; }

    /// <summary>"Tapped and attacking".</summary>
    public bool Attacking { get; init; }

    /// <summary>"At the beginning of the next end step, [this effect] to that token" (unless the condition holds then).</summary>
    public IReadOnlyList<Effect>? AtNextEndStep { get; init; }
    public Condition? AtNextEndStepUnless { get; init; }

    /// <summary>
    /// "That token gains haste": an effect on the token (for as long as it stays on the battlefield), not part of the copy — so it isn't
    /// copiable (rule 707.9b covers only "except" exceptions) and a copy of the token doesn't have it.
    /// </summary>
    public bool GainsHaste { get; init; }
}

/// <summary>
/// "Look at the top N cards of your library, put them back in any order, then choose land or nonland. An opponent guesses
/// whether the top card of your library is the chosen kind. Reveal that card. If they guessed right, [right]. Otherwise, [wrong]."
/// </summary>
public sealed record GuessTopCard(int Look, IReadOnlyList<Effect> Right, IReadOnlyList<Effect> Wrong) : Effect;

/// <summary>"Sacrifice any number of [filter]" (the number is counted by "sacrificed this way").</summary>
public sealed record SacrificeAnyNumber(ObjectFilter Filter) : Effect
{
    /// <summary>"Up to three": no more than this many (0: any number).</summary>
    public int Max { get; init; }
}

/// <summary>
/// "Reveal the top X cards. Choose any number of [filter] cards revealed this way. Put all nonland cards chosen onto the
/// battlefield, then all land cards chosen onto the battlefield tapped, then the rest on the bottom in a random order."
/// </summary>
public sealed record RevealTopPutAny(Quantity Count, ObjectFilter Filter) : Effect;

/// <summary>"Note a creature type that hasn't been noted for [this]. When you next cast a creature spell of that type this turn, it enters with an additional +1/+1 counter."</summary>
public sealed record NoteCreatureType : Effect;

/// <summary>Sacrifice the subject (usually the source itself).</summary>
public sealed record SacrificeIt(Subject What) : Effect
{
    /// <summary>"That player sacrifices it": only while that player controls it (rule 701.21a).</summary>
    public Subject? By { get; init; }
}

/// <summary>If the subject would die this turn, exile it instead.</summary>
public sealed record ExileIfDiesThisTurn(Subject What) : Effect;

/// <summary>"If a creature an opponent controls would die this turn, exile it instead" (every such creature, including ones that enter later).</summary>
public sealed record OpponentsCreaturesExiledIfDieThisTurn : Effect
{
    /// <summary>"If a creature would die this turn, exile it instead": every player's creatures, not only opponents'.</summary>
    public bool AllCreatures { get; init; }
}

/// <summary>"Until end of turn, you may look at the top card of your library any time, and you may play lands and cast spells from the top of your library."</summary>
/// <summary>"Exile those tokens when [this] leaves the battlefield": a delayed trigger for the objects, set up while the source is there.</summary>
public sealed record ExileWhenSourceLeaves(Subject What) : Effect;

/// <summary>Exile these objects, as the objects they were (a delayed trigger's own effect).</summary>
public sealed record ExileListed(IReadOnlyList<(Core.CardId Card, int Version)> Objects) : Effect;

public sealed record PlayFromLibraryTopThisTurn : Effect
{
    /// <summary>"If you cast a spell this way, pay life equal to its mana value rather than pay its mana cost."</summary>
    public bool ForLife { get; init; }
}

/// <summary>"It gains rebound" (a spell on the stack).</summary>
public sealed record GainsRebound(Subject What) : Effect;

/// <summary>"For each creature you control with power greater than its base power, put a number of +1/+1 counters on it equal to the difference."</summary>
public sealed record CountersForPowerAboveBase : Effect;

/// <summary>Prevent all combat damage that would be dealt to the subject this turn.</summary>
public sealed record PreventCombatDamageTo(Subject What) : Effect;

/// <summary>How the cards left over from a look at the top of the library are ordered.</summary>
public enum RestOrder
{
    /// <summary>"In a random order" (bottom); on top they stay as they were.</summary>
    Random,

    /// <summary>"In any order": the player chooses.</summary>
    Chosen,
}

/// <summary>Look at the top cards of your library; take up to <paramref name="Take"/> matching ones, the rest go to the bottom (or graveyard).</summary>
public sealed record LookAtTopTake(int Count, ObjectFilter? Filter, int Take, State.Zone TakeTo, bool RestToGraveyard = false) : Effect
{
    /// <summary>Whose library ("the top two cards of that library"); null: the controller's.</summary>
    public Subject? Of { get; init; }

    /// <summary>"Exile one of them face down" (its owner may look at it).</summary>
    public bool FaceDown { get; init; }

    /// <summary>"… with a hatching counter on it": the taken card is exiled with one counter of this kind.</summary>
    public CounterKind? ExileCounter { get; init; }

    /// <summary>"If that card has mana value 3 or less, it enters with three additional +1/+1 counters on it": counters for a matching card put onto the battlefield.</summary>
    public (CounterKind Kind, int Count, ObjectFilter If)? EnterCountersIf { get; init; }

    /// <summary>"You may put a creature card and/or a land card from among them into your hand": up to one card matching each filter.</summary>
    public IReadOnlyList<ObjectFilter>? EachOf { get; init; }

    /// <summary>"Put all land cards revealed this way onto the battlefield tapped and put all creature cards revealed this way into your hand": taken lands go onto the battlefield tapped instead.</summary>
    public bool LandsToBattlefieldTapped { get; init; }

    /// <summary>"If you don't, put a card from among them into your hand": when nothing was taken, one of the cards (any) goes to the hand.</summary>
    public bool ElseOneToHand { get; init; }
    /// <summary>"Cloak N of them": the cards taken are cloaked (put onto the battlefield face down as 2/2 creatures with ward {2}).</summary>
    public bool Cloak { get; init; }

    /// <summary>"And the rest into your hand."</summary>
    public bool RestToHand { get; init; }

    /// <summary>"Put one into your hand and exile the rest."</summary>
    public bool RestExiled { get; init; }

    /// <summary>"Onto the battlefield tapped and attacking" (attacking what the creature the trigger is about attacks).</summary>
    public bool Attacking { get; init; }

    /// <summary>"If it's a double-faced card, you may transform it": a transforming card put onto the battlefield may enter back face up.</summary>
    public bool MayTransform { get; init; }

    /// <summary>The cards not taken stay on top of the library (a look at the top card).</summary>
    public bool RestOnTop { get; init; }

    /// <summary>"If you don't put it into your hand, you may put it on the bottom of your library": each card not taken stays on top unless the player puts it on the bottom.</summary>
    public bool RestMayBottom { get; init; }

    /// <summary>How the rest are ordered when they go to the bottom (random by default) or back on top (as they were by default).</summary>
    public RestOrder RestOrder { get; init; }

    /// <summary>How many cards, worked out on resolution ("the top X cards, where X is that creature's mana value").</summary>
    public Quantity? CountFrom { get; init; }

    /// <summary>The cards taken onto the battlefield enter tapped.</summary>
    public bool Tapped { get; init; }

    /// <summary>"Exile one of those cards … You may play the exiled card this turn."</summary>
    public bool PlayableThisTurn { get; init; }

    /// <summary>"Then shuffle": the rest stay and the library is shuffled.</summary>
    public bool RestShuffled { get; init; }

    /// <summary>Look at X cards (X of the spell) instead of <see cref="Count"/>.</summary>
    public bool CountIsX { get; init; }

    /// <summary>Only cards with mana value X or less qualify.</summary>
    public bool MaxManaValueX { get; init; }

    /// <summary>"With mana value X or less", X worked out on resolution ("the spell's X" for a cast trigger).</summary>
    public Quantity? MaxManaValueFrom { get; init; }

    /// <summary>"Reveal it": the card taken is shown to every player.</summary>
    public bool Reveal { get; init; }

    /// <summary>"Reveal the top X cards": every card looked at is shown to every player.</summary>
    public bool RevealAll { get; init; }

    /// <summary>"Put one of them into your hand" (no "may"): exactly <see cref="Take"/> cards are taken, as many as there are matching ones.</summary>
    public bool Required { get; init; }

    /// <summary>With the cards taken exiled: "You may cast the exiled card without paying its mana cost" (after the rest went to the bottom).</summary>
    public bool CastTakenFree { get; init; }

    /// <summary>"Put X cards from among them into your hand": the number taken worked out as it resolves.</summary>
    public Quantity? TakeFrom { get; init; }

    /// <summary>The taken card may go onto the battlefield if it's the player's turn; otherwise (or if they don't) into their hand.</summary>
    public bool BattlefieldIfYourTurnElseHand { get; init; }

    /// <summary>"If that card has mana value 2 or less, you may put it onto the battlefield. If you didn't, put it into your hand."</summary>
    public ObjectFilter? BattlefieldIfElseHand { get; init; }

    /// <summary>"Any number of [filter] cards with total mana value N or less": chosen one at a time among those that still fit.</summary>
    public int MaxTotalManaValue { get; init; }

    /// <summary>With <see cref="MaxTotalManaValue"/>: at most this many cards ("up to two … with total mana value 6 or less"); 0 for any number.</summary>
    public int MaxTotalCards { get; init; }

    /// <summary>Done after looking and before choosing ("look at the top seven cards. Then you may sacrifice a creature. If you do, …"):
    /// the filter's <see cref="MaxManaValueFrom"/> is worked out after these.</summary>
    public IReadOnlyList<Effect>? BeforeTake { get; init; }

    /// <summary>With <see cref="BeforeTake"/>: nothing is taken unless this holds afterwards ("if you do").</summary>
    public Condition? TakeIf { get; init; }
}

/// <summary>"[Player] reveals their hand; you choose a [filter] card from it; they discard it."</summary>
public sealed record DiscardChosenByYou(Subject Who, ObjectFilter? Filter, int Count = 1) : Effect
{
    /// <summary>"Choose X nonland cards from it": the number worked out as it happens, instead of <see cref="Count"/>.</summary>
    public Quantity? CountFrom { get; init; }

    /// <summary>"A nonland card with mana value 3 or less and a card with mana value 4 or greater": also a second card, another one matching this.</summary>
    public ObjectFilter? And { get; init; }

    /// <summary>"Look at that player's hand and choose a card from it": only the controller sees the hand (it isn't revealed).</summary>
    public bool LookOnly { get; init; }

    /// <summary>"Reveals a number of cards from their hand equal to …": that player picks which to reveal; you choose among those only.</summary>
    public Quantity? RevealCount { get; init; }

    /// <summary>"You may choose …": choosing none is allowed.</summary>
    public bool Optional { get; init; }

    /// <summary>"Exile that card" instead of discarding it, linked to the source ("the exiled card").</summary>
    public bool ExileInstead { get; init; }

    /// <summary>"That player reveals the chosen card, puts it on the bottom of their library" instead of discarding it.</summary>
    public bool BottomInstead { get; init; }

    /// <summary>"That player shuffles that card into their library" instead of discarding it.</summary>
    public bool ShuffleInstead { get; init; }

    /// <summary>"If you don't, …": done for that player when no card was chosen (none could be, or you chose none).</summary>
    public IReadOnlyList<Effect>? Else { get; init; }

    /// <summary>"If you do, that player exiles that card, then draws a card": done for that player after the chosen cards are gone.</summary>
    public IReadOnlyList<Effect>? Then { get; init; }
}

/// <summary>Exile every card in the subject players' graveyards.</summary>
public sealed record ExileGraveyard(Subject Who) : Effect
{
    /// <summary>Only the matching cards.</summary>
    public ObjectFilter? Filter { get; init; }

    /// <summary>The controller may cast spells from among them while they stay exiled, spending mana of any type.</summary>
    public bool Playable { get; init; }

    /// <summary>The cards are exiled with the source ("assimilate a creature card exiled with it").</summary>
    public bool Linked { get; init; }

    /// <summary>"You may cast spells from among those cards this turn, and mana of any type can be spent to cast them."</summary>
    public bool CastableThisTurn { get; init; }
}

/// <summary>"Double the number of [kind] counters on it"; with no kind, every kind of counter on it.</summary>
public sealed record DoubleCounters(Subject What, CounterKind? Kind = null) : Effect;

/// <summary>Remove counters from the subject.</summary>
public sealed record RemoveCounters(Quantity Count, Subject What, CounterKind Kind = CounterKind.PlusOnePlusOne) : Effect;

/// <summary>
/// "Blight N" / "each opponent blights N": each of those players puts N -1/-1 counters on a creature they control, chosen as it
/// happens; a player who controls no such creature does nothing.
/// </summary>
public sealed record Blight(Quantity Count, Subject Who) : Effect;

/// <summary>
/// "[It] endures N" (rule 701.63a): its controller may put N +1/+1 counters on it; if they don't, they create an N/N white Spirit
/// creature token. Endure 0 does nothing (701.63b). A permanent no longer on the battlefield can't have the counters: its controller creates the token.
/// </summary>
public sealed record Endure(Quantity Count, Subject What) : Effect;

/// <summary>
/// Mobilize's effect (rule 702.181a): "create N 1/1 red Warrior creature tokens. Those tokens enter tapped and attacking.
/// Sacrifice them at the beginning of the next end step."
/// </summary>
public sealed record Mobilize(Quantity Count) : Effect;

/// <summary>
/// Fabricate N's effect (rule 702.123a): "you may put N +1/+1 counters on it. If you don't, create N 1/1 colorless Servo artifact creature
/// tokens."
/// </summary>
public sealed record Fabricate(int Count) : Effect;

/// <summary>Decayed's trigger (rule 702.147a): "sacrifice it at end of combat".</summary>
public sealed record SacrificeSelfAtEndOfCombat : Effect;

/// <summary>Demonstrate's trigger (rule 702.144a): "you may copy it. If you do, choose an opponent to also copy it."</summary>
public sealed record Demonstrate : Effect;

/// <summary>Suspend's special action, after the card is exiled from the hand (rule 702.62a): it gets N time counters and is suspended.</summary>
public sealed record SuspendFromHand(int TimeCounters) : Effect;

/// <summary>"Put its counters on [subject]": the counters the object the trigger is about had, as it last existed, each kind put on the subject.</summary>
public sealed record PutTriggeredCounters(Subject To) : Effect;

/// <summary>
/// "You may cast a [filter] spell with mana value N or less from your graveyard without paying its mana cost" (one); with
/// <see cref="ExileAfter"/>, "if that spell would be put into your graveyard, exile it instead".
/// </summary>
/// <summary>"If that creature dies this way, create a [token]. Its power is equal to that creature's power and its toughness is equal to that creature's toughness" (each creature destroyed this way that died).</summary>
public sealed record TokenWithDestroyedStats(CardDefinition Token) : Effect;

/// <summary>"Put this creature and each creature it's blocking on top of their owners' libraries, then those players shuffle."</summary>
public sealed record SelfAndBlockedOnTopThenShuffle : Effect
{
    /// <summary>"… and each creature blocking or blocked by it …".</summary>
    public bool AndBlocking { get; init; }
}

/// <summary>"Skip your next turn": each such player skips their next turn (one more turn to skip).</summary>
public sealed record SkipNextTurn(Subject Who) : Effect;

/// <summary>"Target player skips their next untap step."</summary>
public sealed record SkipNextUntapStep(Subject Who) : Effect;

/// <summary>"Target creature can't be the target of spells or abilities your opponents control this turn."</summary>
public sealed record UntargetableByOpponentsThisTurn(Subject What) : Effect;

/// <summary>
/// "Permanents you control can't be the targets of blue or black spells your opponents control this turn": every permanent the controller
/// controls this turn, those that come later too (the effect changes no characteristics, rule 611.2c).
/// </summary>
public sealed record YourPermanentsUntargetableBySpellsThisTurn(ObjectFilter Spells) : Effect;

public sealed record CastFromGraveyardFree(ObjectFilter Filter, Quantity MaxManaValue, bool ExileAfter) : Effect
{
    /// <summary>"Cast any number of …": the controller keeps casting matching cards, one at a time, until they stop.</summary>
    public bool AnyNumber { get; init; }
}

/// <summary>"Target opponent exiles a creature they control and their graveyard": that player chooses the creature.</summary>
public sealed record ExilesCreatureAndGraveyard(Subject Who) : Effect;

/// <summary>"Exile a card at random from your graveyard. You may play that card this turn."</summary>
public sealed record ExileRandomFromGraveyardPlayable : Effect;

/// <summary>"Search your library for a black card, a green card, and a blue card. Put those cards into your graveyard": one card of each color, each chosen separately.</summary>
public sealed record SearchOneOfEachColor(IReadOnlyList<string> Colors, State.Zone To) : Effect;

/// <summary>"Put N cards from your graveyard on top of your library in any order" (the player chooses them and their order).</summary>
public sealed record GraveyardToLibraryTop(int Count) : Effect
{
    /// <summary>"You may put a land card from your graveyard on top of your library": only these cards.</summary>
    public ObjectFilter? Filter { get; init; }

    /// <summary>"You may": up to that many.</summary>
    public bool UpTo { get; init; }
}

/// <summary>"Exile the spell you cast with N time counters on it. If it doesn't have suspend, it gains suspend": the spell the trigger is about, from the stack.</summary>
public sealed record SuspendTriggeredSpell(int TimeCounters) : Effect;

/// <summary>"[Card in a graveyard] gains harmonize until end of turn. Its harmonize cost is equal to its mana cost."</summary>
public sealed record GrantHarmonize(Subject What) : Effect;

/// <summary>
/// "The next time a source of your choice would deal damage to you this turn, prevent that damage. When damage is prevented this way, [effects]"
/// (the reflexive ability is about that source: its controller is the triggered player and the amount prevented the trigger amount).
/// </summary>
public sealed record PreventNextFromChosenSource(IReadOnlyList<Effect> WhenPrevented, string Text) : Effect
{
    /// <summary>"If damage is prevented this way, …": part of the prevention effect (done right after the damage event), not a reflexive trigger.</summary>
    public bool Immediately { get; init; }

    /// <summary>"Prevent the next N damage that a source of your choice would deal …": how much it prevents (null: the next time, all of it).</summary>
    public Quantity? Amount { get; init; }

    /// <summary>"… to you and/or permanents you control": damage to the controller's permanents is prevented too.</summary>
    public bool AndYourPermanents { get; init; }
}

/// <summary>
/// "For each color, put a +1/+1 counter on a [filter] you control of that color. If you put +1/+1 counters on five [of them] this way, you win the game."
/// </summary>
public sealed record CounterPerColorWinOnFive(ObjectFilter Filter) : Effect;

/// <summary>
/// "For each opponent, create a tapped token that's a copy of the exiled card attacking that opponent. At the beginning of your next end step, sacrifice
/// those tokens" (the card exiled with this permanent).
/// </summary>
public sealed record ExiledCopyAttackingEachOpponent : Effect;

/// <summary>"Put a number of +1/+1 counters on each [filter] equal to that creature's toughness" (each one's own toughness, worked out as the counters are put).</summary>
public sealed record CountersEqualToOwnToughness(Subject What) : Effect;

/// <summary>"Return a [filter] card of an opponent's choice from your graveyard to your hand" (the controller picks the opponent who chooses).</summary>
public sealed record OpponentChoosesFromYourGraveyard(ObjectFilter Filter) : Effect
{
    /// <summary>The player who chooses ("defending player chooses a nonland card in your graveyard"); null: an opponent of the controller's choice.</summary>
    public Subject? Chooser { get; init; }

    /// <summary>The card is only chosen ("you return that card to the battlefield with …" follows): it stays in the graveyard, found.</summary>
    public bool ChooseOnly { get; init; }
}

/// <summary>"Until end of turn, if one or more tokens would be created under your control, twice that many of those tokens are created instead."</summary>
public sealed record DoubleTokensThisTurn : Effect;

/// <summary>"[It] attacks this combat if able" (only the combat in progress or about to be declared).</summary>
public sealed record AttacksThisCombat(Subject What) : Effect;

/// <summary>
/// "An opponent chooses one of those cards. Shuffle that card into your library. You may cast the other cards without paying their
/// mana costs": over the cards found (exiled) this way.
/// </summary>
public sealed record OpponentShufflesOneCastRestFree : Effect;

/// <summary>"Choose an exiled card an opponent owns with a [kind] counter on it. You may play it this turn without paying its mana cost."</summary>
public sealed record PlayOpponentsExiledWithCounterFree(CounterKind Counter) : Effect;

/// <summary>
/// "Choose an opponent at random that this creature didn't attack during your last combat. This creature attacks that player this
/// combat if able. If you can't choose an opponent this way, tap this creature."
/// </summary>
public sealed record AttackRandomOpponentNotAttackedLastCombat : Effect;

/// <summary>"Put one of them onto the battlefield": one card of the trigger's batch still in its graveyard, chosen by the controller.</summary>
public sealed record PutOneOfBatchOntoBattlefield : Effect;

/// <summary>"If that spell is countered this way, exile it instead …, then you may cast it without paying its mana cost" (the spells countered and exiled by this ability).</summary>
public sealed record CastCounteredExiledFree : Effect;

/// <summary>
/// "You may put a commander you own from the command zone onto the battlefield. It gains haste. Return it to the command zone at the beginning of the
/// next end step."
/// </summary>
public sealed record CommanderOntoBattlefieldUntilEndStep : Effect;

/// <summary>Put the subject (a commander) into its owner's command zone.</summary>
public sealed record ReturnToCommandZone(Subject What) : Effect;

/// <summary>"You get an experience counter."</summary>
public sealed record GetExperienceCounter : Effect
{
    /// <summary>"You get an experience counter for each …": how many (one when absent).</summary>
    public Quantity? Count { get; init; }
}

/// <summary>"You get {E}{E}" (rule 107.14): the player gets that many energy counters.</summary>
public sealed record GetEnergy(Quantity Amount) : Effect;

/// <summary>"Your speed increases by 1" (rule 702.179d): up to 4, only for a player who has speed.</summary>
public sealed record IncreaseSpeed : Effect;

/// <summary>"Double the number of each kind of counter you have" (poison, experience, energy).</summary>
public sealed record DoublePlayerCounters(Subject Who) : Effect;

/// <summary>"When you next activate an exhaust ability that isn't a mana ability this turn, copy it. You may choose new targets for the copy."</summary>
public sealed record CopyNextExhaustThisTurn : Effect;

/// <summary>
/// "If that opponent's speed is greater than each other player's speed, reduce that opponent's speed by 1. This effect can't reduce their
/// speed below 1." The player is the subject (the targeted permanent's controller as the ability resolves).
/// </summary>
public sealed record ReduceSpeedIfFastest(Subject Who) : Effect;

/// <summary>
/// "Choose target creature card in your graveyard. If that card's mana value is less than or equal to [quantity], return it to the battlefield.
/// Otherwise, put it into your hand."
/// </summary>
public sealed record ReturnToBattlefieldOrHandByManaValue(Subject What, Quantity MaxManaValue) : Effect;

/// <summary>"Look at the top three cards. Put one into your hand, one on the bottom of your library, and exile one. You may play the exiled card this turn."</summary>
public sealed record HandBottomExileOfThree : Effect;

/// <summary>"Choose a number between 0 and N. Destroy all creatures with power greater than or equal to the chosen number."</summary>
public sealed record ChooseNumberDestroyPowerAtLeast(int Max) : Effect;

/// <summary>"Each player chooses any number of creatures they control with total power N or less, then sacrifices all other creatures they control."</summary>
public sealed record EachKeepsTotalPowerAtMost(int Total) : Effect;

/// <summary>"For each creature exiled this way, its controller creates [token]" (its controller as it last existed on the battlefield).</summary>
public sealed record ExiledControllersCreateToken(CardDefinition Token) : Effect;

/// <summary>
/// "Look at the top card of your library. If it's a [filter] card, you may reveal it and put it into your hand. If you don't put the card into your
/// hand, you may put it into your graveyard."
/// </summary>
public sealed record LookTopToHandOrGraveyard(ObjectFilter Filter) : Effect;

/// <summary>Shuffle the subject players' graveyards into their libraries.</summary>
public sealed record ShuffleGraveyardIntoLibrary(Subject Who) : Effect;

/// <summary>Add mana to the controller's pool.</summary>
public sealed record AddMana(IReadOnlyList<Mana.ManaType> Types) : Effect
{
    /// <summary>A rider on the mana ("if any of that mana is spent on a creature spell, it gains haste until end of turn").</summary>
    public ManaRider Rider { get; init; }

    /// <summary>"Spend this mana only on costs that contain {X}."</summary>
    public bool XCostsOnly { get; init; }

    /// <summary>"Add {R} for each …": the mana is added this many times.</summary>
    public Quantity? Times { get; init; }

    /// <summary>"Spend this mana only to cast Room spells and unlock doors": the spells it may pay for, and whether it may pay to unlock a door.</summary>
    public ObjectFilter? OnlyFor { get; init; }
    public bool ForUnlock { get; init; }

    /// <summary>"Spend this mana only to foretell cards or …".</summary>
    public bool ForForetell { get; init; }

    /// <summary>"This mana can't be spent to cast spells from your hand."</summary>
    public bool NotForSpellsFromHand { get; init; }

    /// <summary>"… or activate abilities": it may also pay for any activated ability ("Spend this mana only to activate abilities": nothing in OnlyFor).</summary>
    public bool AnyAbility { get; init; }

    /// <summary>"… or activate abilities of creatures": it may also pay for abilities of sources matching <see cref="OnlyFor"/>.</summary>
    public bool AbilitiesToo { get; init; }

    /// <summary>The player who adds the mana ("they add {C}"); the controller when null.</summary>
    public Subject? Who { get; init; }
}

/// <summary>The subject (a creature) deals damage equal to its power to the other subject ("bite").</summary>
public sealed record DealsDamageEqualToPower(Subject Source, Subject To) : Effect
{
    /// <summary>"If [it] has trample, excess damage is dealt to that creature's controller instead."</summary>
    public bool ExcessToControllerIfTrample { get; init; }

    /// <summary>"Deals twice that much damage instead."</summary>
    public int Times { get; init; } = 1;
}

/// <summary>Put cards from the subject players' graveyards matching the filter onto the battlefield under your control.</summary>
public sealed record ReanimateAll(Subject Who, ObjectFilter Filter) : Effect
{
    /// <summary>What they become as they enter (types, subtypes, abilities), as for <see cref="PutOntoBattlefield"/>.</summary>
    public PutOntoBattlefield? As { get; init; }

    /// <summary>"Only creatures can be enchanted this way": Auras returned this way may enchant only creatures.</summary>
    public bool AurasEnchantCreaturesOnly { get; init; }

    /// <summary>"Return all other Klingon creature cards": not the cards sacrificed earlier by this spell or ability.</summary>
    public bool ExceptSacrificed { get; init; }
}

/// <summary>
/// "For each of those tokens, you may put an Aura card from your hand and/or graveyard onto the battlefield attached to it": for each
/// permanent created this way, up to one Aura card from the controller's hand or graveyard that can enchant it.
/// </summary>
public sealed record AurasOntoCreated : Effect;

/// <summary>Return every permanent matching the filter to its owner's hand (filter controller relative to <paramref name="RelativeTo"/>).</summary>
public sealed record BounceAll(ObjectFilter Filter, Subject? RelativeTo = null) : Effect
{
    /// <summary>"Return all creatures on the battlefield and all creature cards in graveyards to their owners' hands."</summary>
    public bool AndGraveyards { get; init; }
}

/// <summary>"You may [pay a cost]. If you do, [effects]."</summary>
public sealed record MayPay(string Prompt, Mana.ManaCost? Mana, ExtraCost? Extra, IReadOnlyList<Effect> Effects) : Effect
{
    /// <summary>The player who may pay and decides (the first of the subject); the controller when null.</summary>
    public Subject? Who { get; init; }

    /// <summary>"Pay [cost] for each …": <see cref="Mana"/> paid this many times (cumulative upkeep).</summary>
    public Quantity? ManaTimes { get; init; }

    /// <summary>With <see cref="LifeFrom"/>: X may be 0 and paying 0 life still does the effects ("create a token and put X counters on it").</summary>
    public bool PayZero { get; init; }

    /// <summary>"Do this only once each turn": not offered again this turn once paid.</summary>
    public bool OncePerTurn { get; init; }

    /// <summary>"You may sacrifice a Food or pay {2}{W}": the player pays one of these instead.</summary>
    public IReadOnlyList<CostOption>? Options { get; init; }

    /// <summary>"Otherwise, …": what happens when nothing is paid.</summary>
    public IReadOnlyList<Effect>? Else { get; init; }

    /// <summary>"Remove a counter from a creature you control. If you do, …": paid without asking whenever it can be.</summary>
    public bool Must { get; init; }

    /// <summary>"You may pay X life, where X is …": the life, worked out as it resolves.</summary>
    public Quantity? LifeFrom { get; init; }

    /// <summary>"You may pay an amount of {E} equal to …": the energy, worked out as it resolves.</summary>
    public Quantity? EnergyFrom { get; init; }
}

/// <summary>"You may reveal the top card of your library. If it's a [filter] card, [effects]" (the card is "found").</summary>
public sealed record RevealTop(ObjectFilter Filter, bool Optional, IReadOnlyList<Effect> Effects) : Effect
{
    /// <summary>"Otherwise, ...": done when the revealed card doesn't match (it is "found" for these effects too).</summary>
    public IReadOnlyList<Effect>? Else { get; init; }

    /// <summary>Kinship: "look at the top card … If it shares a creature type with this creature, you may reveal it. If you do, …": only a matching card is revealed.</summary>
    public bool LookFirst { get; init; }

    /// <summary>With <see cref="LookFirst"/>: "you may reveal that card", whatever it is, before it's checked.</summary>
    public bool RevealAny { get; init; }
}

/// <summary>Several effects that are one event ("put a +1/+1 counter and a lifelink counter on it"): "one or more" triggers see it once.</summary>
public sealed record Simultaneously(IReadOnlyList<Effect> Effects) : Effect;

/// <summary>
/// "The next N damage that a source of your choice would deal to you and/or permanents you control this turn is dealt to
/// [target] instead": the source is chosen as it resolves.
/// </summary>
public sealed record RedirectNextDamage(Quantity Amount, Subject To) : Effect
{
    /// <summary>"The next N damage that would be dealt to [this creature] this turn is dealt to [the target] instead", from any source.</summary>
    public Subject? From { get; init; }
}

/// <summary>"[Subject] deals X damage divided evenly, rounded down, among [the targets]": among the targets still legal as it resolves.</summary>
public sealed record DealDamageDividedEvenly(Quantity Total) : Effect;

/// <summary>"Destroy one of them at random": one of the still-legal chosen targets (from <see cref="Subject.Index"/> on), chosen at random.</summary>
public sealed record DestroyOneAtRandom(Subject Among) : Effect;

/// <summary>"Damage can't be prevented this turn."</summary>
public sealed record DamageCantBePreventedThisTurn : Effect;

/// <summary>"Players can't gain life this turn."</summary>
public sealed record PlayersCantGainLifeThisTurn : Effect
{
    /// <summary>"Your opponents can't gain life this turn": only the controller's opponents.</summary>
    public bool OpponentsOnly { get; init; }
}

/// <summary>
/// "That player exiles the top card of their library. If it's a land card, the player puts it onto the battlefield. Otherwise, the player casts
/// it without paying its mana cost if able."
/// </summary>
public sealed record ExileTopLandOrCastFree(Subject Who) : Effect;

/// <summary>
/// "Restart the game, leaving in exile all non-Aura permanent cards exiled with [this]. Then put those cards onto the battlefield under your
/// control" (rule 727): <see cref="KeepExiledWithSource"/> picks the cards exiled with the source that stay.
/// </summary>
public sealed record RestartGame(ObjectFilter? KeepExiledWithSource) : Effect;

/// <summary>"Permanents enter tapped this turn" (a replacement effect for the rest of the turn, rule 614.12).</summary>
public sealed record PermanentsEnterTappedThisTurn : Effect;

/// <summary>"Until end of turn, you may look at face-down creatures you don't control any time" (the ability's controller).</summary>
public sealed record LookAtFaceDownThisTurn : Effect;

/// <summary>"You may look at each face-down creature that's attacking or blocking": the controller learns what those face-down permanents are.</summary>
public sealed record LookAtFaceDown(Subject What) : Effect;

/// <summary>"Each creature you control is no longer goaded": the goad effects on them end.</summary>
public sealed record Ungoad(Subject What) : Effect;

/// <summary>
/// "Each player may put two +1/+1 counters on a creature they control" (in turn order). <see cref="GoadThem"/>: "goad each creature that had
/// counters put on it this way"; <see cref="CantAttackYou"/>: "if a player does, creatures that player controls can't attack you or
/// planeswalkers you control until your next turn".
/// </summary>
public sealed record EachPlayerMayPutCounters(int Count) : Effect
{
    public bool GoadThem { get; init; }
    public bool CantAttackYou { get; init; }
}

/// <summary>"You may put a creature card exiled this way onto the battlefield": up to one matching card exiled by this effect, under your control (it becomes the found card).</summary>
public sealed record PutOneExiledOntoBattlefield(ObjectFilter Filter) : Effect
{
    /// <summary>"Put all permanent cards exiled this way onto the battlefield": every matching card, together, with no choice.</summary>
    public bool All { get; init; }
}

/// <summary>
/// "Turn this creature face up. If you can't, exile it, then you may cast the exiled card without paying its mana cost."
/// It can't be turned face up if something says so or if it's an instant or sorcery card.
/// </summary>
public sealed record TurnFaceUpElseExileCast(Subject What) : Effect;

/// <summary>"Suspect [it]" (rule 701.60a): it becomes suspected (menace and can't block, 701.60c). With <see cref="No"/>: "it's no longer suspected".</summary>
public sealed record Suspect(Subject What, bool No = false) : Effect;

/// <summary>"[Who] cloaks the top card of their library" (rule 701.58a), <see cref="Count"/> times: face down as a 2/2 creature with ward {2}.</summary>
public sealed record Cloak(Subject Who, int Count = 1) : Effect
{
    /// <summary>"Cloak the top card of that player's library": whose library (the cloaking player's own when null).</summary>
    public Subject? FromLibraryOf { get; init; }
    /// <summary>"Cloak a card from your hand": the player chooses the card(s) from their hand.</summary>
    public bool FromHand { get; init; }
}

/// <summary>"Cloak [those cards]": the given cards are cloaked by the ability's controller, one at a time (rule 701.58a).</summary>
/// <summary>"Turn this enchantment face down. (It becomes a 2/2 creature.)" (rule 708.2).</summary>
public sealed record TurnFaceDown(Subject What) : Effect;

public sealed record CloakCards(Subject What) : Effect;

/// <summary>
/// "Manifest those cards" (rule 701.40a): the given cards (out of the battlefield and the stack) go onto the battlefield face down as 2/2
/// creatures under the ability's controller, one at a time, in a random order (a pile that was shuffled face down).
/// </summary>
public sealed record ManifestCards(Subject What) : Effect;

/// <summary>
/// "Look at the top two cards of your library. Manifest one of those cards, then put the other on the top or bottom of your library."
/// </summary>
public sealed record ManifestOneOfTop(int Look) : Effect;

/// <summary>"Goad target creature" (rule 701.15): it attacks each combat if able, and a player other than the goader if able, until the goader's next turn.</summary>
public sealed record Goad(Subject What) : Effect
{
    /// <summary>"They're goaded for the rest of the game" (not only until the goader's next turn).</summary>
    public bool ForRestOfGame { get; init; }

    /// <summary>"As long as this [permanent] remains on the battlefield, that creature is also goaded."</summary>
    public bool WhileSource { get; init; }

    /// <summary>"… are goaded for as long as you control [this]" (with <see cref="WhileSource"/>).</summary>
    public bool WhileYouControlSource { get; init; }
}

/// <summary>
/// "For as long as that creature has a duty counter on it, it is goaded, can't attack you or a permanent you control, and can't block creatures you control"
/// (<see cref="WhileCounter"/>; without it, for as long as it stays on the battlefield).
/// </summary>
public sealed record LingeringRestrict(Subject What) : Effect
{
    public bool Goad { get; init; }
    public bool CantAttackYou { get; init; }
    public bool CantBlockYourCreatures { get; init; }
    public CounterKind? WhileCounter { get; init; }
}

/// <summary>"For each of those permanents, choose a different opponent. Each opponent gains control of the permanent for which they were chosen."</summary>
public sealed record EachToADifferentOpponent(Subject What) : Effect;

/// <summary>"Gains protection from the card type of your choice until end of turn".</summary>
public sealed record ProtectionFromChosenType(Subject What) : Effect;

/// <summary>"Gain protection from each of that creature's colors until end of turn".</summary>
public sealed record ProtectionFromColorsOf(Subject Of, Subject What) : Effect;

/// <summary>"If its controller has more than four cards in hand, they exile cards from their hand equal to the difference".</summary>
public sealed record ExileHandDownTo(int Keep, Subject Who) : Effect;

/// <summary>"Exile your hand": every card in the player's hand, at once (the cards are "exiled this way").</summary>
public sealed record ExileHand(Subject Who) : Effect
{
    public bool FaceDown { get; init; }

    /// <summary>They are "exiled with" the source: another ability of it finds them ("return the exiled cards").</summary>
    public bool Linked { get; init; }
}

/// <summary>"Turn the exiled card face up": those exiled face down are turned face up (revealed to all); all of them are "found" for what follows.</summary>
public sealed record TurnExiledFaceUp(Subject What) : Effect;

/// <summary>"Target instant or sorcery card in your graveyard gains jump-start until end of turn" (rule 702.133).</summary>
public sealed record GrantJumpStart(Subject What) : Effect;

/// <summary>
/// "When that token leaves the battlefield, [effects]": a delayed triggered ability (rule 603.7) about that object. With
/// <see cref="CarryExiled"/>, the cards this ability exiled are "found" for its effects ("put the exiled card into your hand").
/// </summary>
public sealed record WhenLeaves(Subject What, IReadOnlyList<Effect> Effects, string Text) : Effect
{
    public bool CarryExiled { get; init; }

    /// <summary>The cards exiled to pay the ability's cost are the ones the trigger acts on ("return all cards exiled with this").</summary>
    public bool CarryExiledForCost { get; init; }
}

/// <summary>"You may pay {X}. When you do, [effects]" — the effects use the X paid.</summary>
public sealed record MayPayX(string Prompt, IReadOnlyList<Effect> Effects) : Effect
{
    /// <summary>"Where X is less than or equal to …".</summary>
    public Quantity? Max { get; init; }

    /// <summary>"Pay any amount of {R}": X is paid with mana of this type only.</summary>
    public Mana.ManaType? ManaType { get; init; }

    /// <summary>"You may pay {2}{R} any number of times": X is the number of times this cost is paid (all of it at once).</summary>
    public Mana.ManaCost? EachTime { get; init; }

    /// <summary>"You may pay {X}{R}": the mana paid besides {X}, once.</summary>
    public Mana.ManaCost? Plus { get; init; }

    /// <summary>"You may pay one or more {E}": X is paid in energy counters (1 or more), not mana.</summary>
    public bool Energy { get; init; }

    /// <summary>The effects happen even when nothing is paid ("with mana value less than or equal to the amount of {E} paid": X is 0).</summary>
    public bool EvenZero { get; init; }
}

/// <summary>"Choose a counter on [it]. Put another counter of that kind on it."</summary>
public sealed record AddCounterOfChosenKind(Subject What) : Effect;

/// <summary>
/// "For as long as [this source] remains tapped, if a triggered ability of [that creature] triggers, that ability triggers an
/// additional time."
/// </summary>
public sealed record ExtraTriggersWhileSourceTapped(Subject What) : Effect;

/// <summary>"[That player] can't attack this turn": no creature they control can attack this turn.</summary>
public sealed record PlayerCantAttackThisTurn(Subject Who) : Effect;

/// <summary>"Look at target opponent's hand": the controller sees the cards; nothing else happens.</summary>
public sealed record LookAtHand(Subject Whose) : Effect
{
    /// <summary>"Target player reveals their hand": every player sees it.</summary>
    public bool Reveal { get; init; }
}

/// <summary>"Until your next turn, creatures can't attack you."</summary>
public sealed record CreaturesCantAttackYouUntilYourNextTurn : Effect;

/// <summary>"You have no maximum hand size for the rest of the game."</summary>
public sealed record NoMaximumHandSizeForever : Effect
{
    /// <summary>"Until your next turn" instead of for the rest of the game.</summary>
    public bool UntilYourNextTurn { get; init; }
}

/// <summary>"When you next cast an instant or sorcery spell this turn, copy that spell."</summary>
public sealed record CopyNextInstantOrSorcery : Effect
{
    /// <summary>How many copies ("copy it twice").</summary>
    public int Copies { get; init; } = 1;

    /// <summary>"The next instant or sorcery spell with mana value 2 or less": only spells of at most this mana value; null: any.</summary>
    public int? MaxManaValue { get; init; }

    /// <summary>"Copy the next spell you cast this turn": any spell, not only an instant or sorcery.</summary>
    public bool AnySpell { get; init; }

    /// <summary>"Copy it for each time you've cast your commander from the command zone this game" (counted as the copies are made).</summary>
    public bool PerCommanderCast { get; init; }

    /// <summary>"Until end of turn, whenever you cast a spell, copy it": every spell the player casts this turn, not only the next.</summary>
    public bool EachThisTurn { get; init; }
}

/// <summary>Exile the top card of each player's library; you may cast any number of spells from among them without paying their mana costs.</summary>
public sealed record CastFromEachLibraryTopFree : Effect;

/// <summary>Return this card from the graveyard to the battlefield at the beginning of the next end step, with one fewer <paramref name="Kind"/> counter than it had.</summary>
public sealed record ReturnAtNextEndStepWithOneFewer(CounterKind Kind) : Effect;

/// <summary>Destroy each nonland permanent with mana value X whose controller was dealt combat damage by the source this turn.</summary>
public sealed record DestroyManaValueXOfDamagedPlayers : Effect;

/// <summary>Add mana that stays until end of turn.</summary>
public sealed record AddManaUntilEndOfTurn(IReadOnlyList<Mana.ManaType> Types) : Effect
{
    /// <summary>"Add {R} for each card in target opponent's hand": the mana, this many times.</summary>
    public Quantity? Times { get; init; }
}

/// <summary>Choose cards (not targeted) from your graveyard and put them into <paramref name="To"/> ("return an instant or sorcery card from your graveyard to your hand").</summary>
public sealed record ReturnFromGraveyard(ObjectFilter? Filter, int Count, State.Zone To, bool UpTo = false) : Effect
{
    /// <summary>"… to the battlefield with a number of additional +1/+1 counters on it equal to …".</summary>
    public Quantity? EnterCounters { get; init; }

    /// <summary>"Return that many creature cards": the number, worked out as the effect happens (replaces <c>Count</c>).</summary>
    public Quantity? CountFrom { get; init; }

    /// <summary>"Up to two creature cards with total mana value 4 or less": chosen one at a time within what is left of the total.</summary>
    public int? TotalManaValueAtMost { get; init; }

    /// <summary>"Another" card: not one sacrificed by this effect.</summary>
    public bool ExcludeSacrificed { get; init; }

    /// <summary>"Onto the battlefield tapped".</summary>
    public bool Tapped { get; init; }

    /// <summary>"Any number of cards with different mana values".</summary>
    public bool DifferentManaValues { get; init; }

    /// <summary>"From a graveyard" (any player's) instead of yours.</summary>
    public bool AnyGraveyard { get; init; }

    /// <summary>"Return it to the battlefield with a [kind] counter on it": it enters with one (rule 614.1c).</summary>
    public CounterKind? EntersWithCounter { get; init; }

    /// <summary>"A creature card put into your graveyard this way": only cards this spell or ability destroyed.</summary>
    /// <summary>"With different names": no two chosen cards share a name.</summary>
    public bool DifferentNames { get; init; }

    public bool AmongDestroyed { get; init; }
}

/// <summary>"[Players] discard their hand."</summary>
public sealed record DiscardHand(Subject Who) : Effect
{
    /// <summary>"Reveals their hand and discards all [filter] cards": only the cards matching this are discarded, and the hand is revealed.</summary>
    public ObjectFilter? Filter { get; init; }
}

/// <summary>"Each player discards all the cards in their hand, then draws that many cards minus one."</summary>
public sealed record EachPlayerDiscardsHandDrawsOneFewer : Effect;

/// <summary>"Target opponent skips all combat phases of their next turn."</summary>
public sealed record SkipCombatPhasesNextTurn(Subject Who) : Effect;

/// <summary>"[Players] reveal cards from the top of their library until they reveal a [filter] card, then put those cards into their graveyard."</summary>
public sealed record MillUntil(Subject Who, ObjectFilter Until) : Effect
{
    /// <summary>"Until they reveal X land cards": how many matching cards stop it.</summary>
    public Quantity Count { get; init; } = 1;
}

/// <summary>Create an emblem for the controller: an object in the command zone with these abilities.</summary>
public sealed record CreateEmblem(string Name, IReadOnlyList<AbilityDefinition> Abilities) : Effect
{
    /// <summary>An emblem with "Your opponents can't cast noncreature spells."</summary>
    public bool OpponentsCantCastNoncreatureSpells { get; init; }

    /// <summary>"Your opponents can't untap more than two permanents during their untap steps" (0: no such limit).</summary>
    public int OpponentsUntapAtMost { get; init; }

    /// <summary>"Untap all permanents you control during each opponent's untap step. You draw a card during each opponent's draw step."</summary>
    public bool UntapsYoursAndDrawsInOpponentsTurns { get; init; }

    /// <summary>An emblem with "As long as you control a [filter], you can't lose the game and your opponents can't win the game."</summary>
    public ObjectFilter? YouCantLoseWhileControlling { get; init; }

    /// <summary>Rule-changing effects of the emblem ("You may cast spells from your hand without paying their mana costs").</summary>
    public Cards.Replacements Replaces { get; init; }

    /// <summary>The emblem's rules text when it isn't the text of its abilities (a rule-changing effect).</summary>
    public string? EmblemText { get; init; }

    /// <summary>"[Cards] in your graveyard have retrace" (rule 702.81): the cards of its owner's graveyard it grants retrace to.</summary>
    public ObjectFilter? GrantsRetraceInGraveyard { get; init; }

    /// <summary>"You may cast [filter] spells from your graveyard. If a spell cast this way would be put into your graveyard, exile it instead."</summary>
    public ObjectFilter? CastFromGraveyardExiling { get; init; }

    /// <summary>"If a source would deal damage to you or a [filter] you control, prevent all but 1 of that damage."</summary>
    public ObjectFilter? PreventAllButOneToYouAnd { get; init; }

    /// <summary>The picture of the emblem's printing (set from the card data); null shows the card that made it.</summary>
    public string? ImageKey { get; init; }

    /// <summary>The emblem lasts only until end of turn (a delayed "whenever … this turn" ability).</summary>
    public bool UntilEndOfTurn { get; init; }

    /// <summary>The emblem lasts until its owner's next turn begins ("until your next turn, whenever …").</summary>
    public bool UntilYourNextTurn { get; init; }

    /// <summary>"Until the end of your next turn": the ability lasts through its owner's next turn.</summary>
    public bool UntilEndOfYourNextTurn { get; init; }

    /// <summary>The players who get an emblem each (they own it: "each player dealt damage this way gets an emblem"); null: the controller.</summary>
    public Subject? For { get; init; }

    /// <summary>The object its abilities call "that creature" (remembered by object, rule 400.7).</summary>
    public Subject? About { get; init; }
}

/// <summary>Exile the top N cards of your library; you choose one (or all with <paramref name="ChooseOne"/> false) and may play it this turn.</summary>
public sealed record ExileTopPlayable(int Count, bool ChooseOne = true, bool UntilEndOfNextTurn = false, bool WithoutPaying = false) : Effect
{
    /// <summary>"You may play lands from among those cards."</summary>
    public bool LandsOnly { get; init; }

    /// <summary>The cards are "exiled with" the source, for its other abilities to find.</summary>
    public bool Linked { get; init; }

    /// <summary>"Once each turn, you may cast a spell … from among cards exiled with [this] this turn": one cast per turn among all of them.</summary>
    public bool OnceEachTurnThisTurn { get; init; }

    /// <summary>"Until end of turn, you may play one of those cards": one play among the cards this resolution exiled.</summary>
    public bool OneOfThemThisTurn { get; init; }

    /// <summary>"Exile it. If you do, exile the top card of your library. You may play one of those cards": the cards exiled earlier by this effect too.</summary>
    public bool WithExiled { get; init; }

    /// <summary>"You may play up to two of those cards": how many of the exiled cards may be played in all (0: no limit).</summary>
    public int PlayLimit { get; init; }

    /// <summary>"During your next turn, you may play that card": only during the controller's next turn (with <c>UntilEndOfNextTurn</c>).</summary>
    public bool DuringYourNextTurn { get; init; }

    /// <summary>"With mana value less than or equal to [quantity]", checked when the spell would be cast.</summary>
    public Quantity? MaxManaValue { get; init; }

    /// <summary>"Until they have exiled cards with total mana value N or greater this way" (each listed player); 0: a fixed count.</summary>
    public int UntilTotalManaValue { get; init; }

    /// <summary>"You may play that card for as long as you control [this]."</summary>
    public bool WhileYouControlSource { get; init; }

    /// <summary>"You may play that card until you exile another card with [this]".</summary>
    public bool UntilAnotherExiled { get; init; }

    /// <summary>"Mana of any type can be spent to cast those spells."</summary>
    public bool AnyManaType { get; init; }

    /// <summary>"You may spend mana as though it were mana of any color to cast that spell" (with <see cref="AnyManaType"/>; {C} stays colorless).</summary>
    public bool AnyColorOnly { get; init; }

    /// <summary>"When you play a card this way, …": a triggered ability of the source when one of these cards is played.</summary>
    public TriggeredAbility? WhenPlayed { get; init; }

    /// <summary>Exile this many instead of <see cref="Count"/> (X).</summary>
    public Quantity? CountFrom { get; init; }

    /// <summary>Whose library (the controller's by default): "target opponent's library".</summary>
    public Subject? From { get; init; }

    /// <summary>"Pay life equal to its mana value rather than pay its mana cost."</summary>
    public bool PayLife { get; init; }

    /// <summary>"For as long as they remain exiled" instead of this turn.</summary>
    public bool Forever { get; init; }

    /// <summary>Playable only while the source (that object) stays on the battlefield, whoever controls it (a static "players may play cards exiled with [this]").</summary>
    public bool WhileSourceOnBattlefield { get; init; }

    /// <summary>"You may play those cards until your next end step."</summary>
    /// <summary>"You may cast it if it's an instant or sorcery spell": only spells with one of these types (the face being cast).</summary>
    public Cards.CardType CastTypes { get; init; }

    /// <summary>"You may cast noncreature spells from among those cards": not spells with any of these types.</summary>
    public Cards.CardType NotCastTypes { get; init; }

    /// <summary>"You may cast red spells from among them": only spells matching this (the face being cast).</summary>
    public ObjectFilter? CastFilter { get; init; }

    /// <summary>"Exile the top card of your library. If it's red, you may cast it": only the exiled cards matching this can be played.</summary>
    public ObjectFilter? PlayableIf { get; init; }

    /// <summary>"Until your next turn, you may cast it": the permission ends as the controller's next turn begins.</summary>
    public bool UntilYourNextTurn { get; init; }

    public bool UntilYourNextEndStep { get; init; }

    /// <summary>"At the beginning of your next end step, [this] deals N damage to each opponent for each of those cards that are still exiled."</summary>
    public int DamagePerStillExiled { get; init; }

    /// <summary>Exiled face down: only the controller may look at them.</summary>
    public bool FaceDown { get; init; }

    /// <summary>They may be played only while this holds ("if you control a Wizard").</summary>
    public Condition? While { get; init; }

    /// <summary>"You may cast spells from among them": lands can't be played.</summary>
    public bool CastOnly { get; init; }

    /// <summary>"You may cast permanent spells from among them" (with <see cref="CastOnly"/>).</summary>
    public bool PermanentsOnly { get; init; }

    /// <summary>"Exile the bottom card of each opponent's library" instead of the top.</summary>
    public bool FromBottom { get; init; }

    /// <summary>
    /// "For each opponent, choose a land card that player owns exiled this way": one card of each owner matching this filter
    /// is chosen, and only those may be played.
    /// </summary>
    public ObjectFilter? ChooseOnePerOwner { get; init; }

    /// <summary>
    /// The player who looks at the cards (face down), exiles them and may play them ("target opponent looks at the top card of
    /// your library, then exiles it face down"); the controller by default.
    /// </summary>
    public Subject? Player { get; init; }
}

/// <summary>Divide damage as you choose among the chosen targets (at least 1 to each, rule 601.2d).</summary>
public sealed record DealDamageDivided(int Total) : Effect
{
    /// <summary>A total worked out as the division is announced ("where X is the greatest power among creatures you control as you cast this spell").</summary>
    public Quantity? TotalFrom { get; init; }

    /// <summary>The last target slots aren't part of the division ("… among any number of targets. Tap two target permanents.").</summary>
    public int TrailingTargets { get; init; }
}

/// <summary>"Each [player] chooses a permanent they control of each permanent type and sacrifices the rest."</summary>
public sealed record KeepOneOfEachType(Subject Who) : Effect
{
    /// <summary>Who chooses what each player keeps ("for each player, you choose …"); null: each player chooses for themselves.</summary>
    public Subject? Chooser { get; init; }

    /// <summary>The kinds kept, one of each (default: artifact, creature, enchantment, land, planeswalker).</summary>
    public IReadOnlyList<Cards.CardType>? Kinds { get; init; }

    /// <summary>"Sacrifices all other nonland permanents": lands are never sacrificed.</summary>
    public bool NonlandOnly { get; init; }

    /// <summary>"Each player chooses a creature they control. Destroy the rest": the others of <see cref="Kinds"/> are destroyed, not sacrificed.</summary>
    public bool DestroyRest { get; init; }
}

/// <summary>
/// The subject becomes a creature (and/or gains types, subtypes, keywords, abilities) until end of turn, or for as long
/// as it stays on the battlefield when <paramref name="Permanent"/>.
/// </summary>
public sealed record Become(Subject What, int? Power = null, int? Toughness = null, Cards.CardType AddTypes = 0,
    IReadOnlyList<string>? AddSubtypes = null, IReadOnlyList<Cards.Keyword>? Keywords = null, IReadOnlyList<AbilityDefinition>? Abilities = null,
    bool Permanent = false) : Effect
{
    /// <summary>"Becomes the color of your choice": the color chosen earlier in this resolution.</summary>
    public bool SetChosenColor { get; init; }

    /// <summary>"Becomes a 7/7 blue Giant creature with ward {3}".</summary>
    public Mana.ManaCost? GrantsWard { get; init; }

    /// <summary>"Become a legendary Equipment artifact named Everflame": the new name and the supertypes gained.</summary>
    public string? SetName { get; init; }
    public Cards.Supertype AddSupertypes { get; init; }

    /// <summary>Base power and toughness worked out: once as the effect starts ("equal to this creature's power"), or continuously when <see cref="Continuous"/>.</summary>
    public Quantity? PowerFrom { get; init; }
    public Quantity? ToughnessFrom { get; init; }
    public bool Continuous { get; init; }

    /// <summary>Lasts as long as the source stays on the battlefield ("for as long as this Saga remains on the battlefield").</summary>
    public bool WhileSourceRemains { get; init; }

    /// <summary>"For as long as you control this Saga": ends once the source leaves or another player gains control of it.</summary>
    public bool WhileYouControlSource { get; init; }

    /// <summary>"For as long as this creature remains tapped": ends once the source leaves or untaps (nothing happens if it's already untapped).</summary>
    public bool WhileSourceTapped { get; init; }

    /// <summary>Replaces its creature types ("becomes a Human Faerie Detective").</summary>
    public IReadOnlyList<string>? SetSubtypes { get; init; }

    /// <summary>Its colors from now on ("becomes a 4/5 green Treefolk creature").</summary>
    public IReadOnlyList<string>? SetColors { get; init; }

    /// <summary>"It's a black Zombie in addition to its other colors and types."</summary>
    public IReadOnlyList<string>? AddColors { get; init; }

    /// <summary>It also loses all abilities (one effect: "loses all abilities and becomes a blue Frog …").</summary>
    public bool LosesAbilities { get; init; }

    /// <summary>"Gains all creature types" (layer 4; a later effect setting its creature types replaces them).</summary>
    public bool EveryCreatureType { get; init; }

    /// <summary>"Becomes a Treasure artifact … and loses all other card types": its card types from now on.</summary>
    public Cards.CardType? SetTypes { get; init; }

    /// <summary>"For as long as that land has a blight counter on it": the effect lasts while the permanent has a counter of this kind.</summary>
    public CounterKind? WhileCounter { get; init; }

    /// <summary>"Until your next turn" instead of until end of turn.</summary>
    public bool UntilYourNextTurn { get; init; }

    /// <summary>"Until the end of your next turn".</summary>
    public bool UntilEndOfYourNextTurn { get; init; }

    /// <summary>Only creatures among the affected objects get the base power and toughness ("If it's a creature, it also has base power and toughness 2/2").</summary>
    public bool PowerOnlyIfCreature { get; init; }

    /// <summary>
    /// "Becomes an Island" / "becomes the basic land type of your choice" ("choice", chosen as this happens): a land's type is set, so it loses its
    /// other land types and the abilities of its rules text (rule 305.7).
    /// </summary>
    public string? SetLandType { get; init; }

    /// <summary>"Loses all land types" (layer 4; its other subtypes stay).</summary>
    public bool LosesLandTypes { get; init; }

    /// <summary>"Loses all creature types" (layer 4; its other subtypes stay, and changeling's every creature type is lost too).</summary>
    public bool LosesCreatureTypes { get; init; }

    /// <summary>A mana ability it has ("and has '{T}: Add {C}.'"), as the mana types it can add.</summary>
    public IReadOnlyList<Mana.ManaType>? GrantsMana { get; init; }

    /// <summary>Rule-changing abilities it gains ("gains 'You may play an additional land on each of your turns'").</summary>
    public Cards.Replacements GrantsReplaces { get; init; }
}

/// <summary>Destroy the target and every other permanent with the same name.</summary>
public sealed record DestroySameName(Subject What) : Effect;

/// <summary>Distribute N +1/+1 counters among the chosen targets (at least one each).</summary>
public sealed record DistributeCounters(int Total) : Effect
{
    /// <summary>The kind of counter distributed ("distribute two -1/-1 counters").</summary>
    public CounterKind Kind { get; init; } = CounterKind.PlusOnePlusOne;

    /// <summary>"Distribute X +1/+1 counters": the total worked out as the division is announced.</summary>
    public Quantity? TotalFrom { get; init; }

    /// <summary>The ability's first targets that aren't among those the counters are distributed among ("destroy target land. Distribute … other target creatures").</summary>
    public int LeadingTargets { get; init; }
}

/// <summary>Reveal cards from the top of your library until a matching card; put it into <paramref name="To"/>, the rest on the bottom in a random order.</summary>
/// <summary>
/// "For each permanent destroyed this way, its controller reveals cards from the top of their library until [a matching] card is revealed
/// and exiles that card. Those players put the exiled cards onto the battlefield, then shuffle."
/// </summary>
public sealed record RevealUntilPerDestroyed(ObjectFilter Filter) : Effect;

/// <summary>"For each color among [matching] permanents you control, add one mana of that color."</summary>
public sealed record AddManaColorsAmong(ObjectFilter Filter) : Effect
{
    /// <summary>Among the cards exiled with the source instead ("for each color among the exiled cards used to craft this creature").</summary>
    public bool ExiledWithSource { get; init; }
}

public sealed record RevealUntil(ObjectFilter Filter, State.Zone To) : Effect
{
    /// <summary>"… with mana value equal to the result": exactly this, worked out as the effect begins.</summary>
    public Quantity? ManaValue { get; init; }

    /// <summary>"A creature card that shares a creature type with [it]" (as it last existed, if it left the battlefield).</summary>
    public Subject? SharesCreatureTypeWith { get; init; }

    /// <summary>"Put that card onto the battlefield attached to [it]".</summary>
    public Subject? AttachTo { get; init; }

    /// <summary>Until this many matching cards are revealed ("until you reveal X land cards").</summary>
    public Quantity? CountFrom { get; init; }

    /// <summary>"Put any number of those cards onto the battlefield": the controller chooses which of the cards found move.</summary>
    public bool AnyNumber { get; init; }

    /// <summary>The cards found enter tapped.</summary>
    public bool Tapped { get; init; }

    /// <summary>"Put that card onto the battlefield tapped and attacking" (rule 508.4).</summary>
    public bool Attacking { get; init; }

    /// <summary>The other revealed cards go to the graveyard (instead of the bottom in a random order).</summary>
    public bool RestToGraveyard { get; init; }

    /// <summary>"Put all cards revealed this way into your hand": the other revealed cards go to the hand with the one found.</summary>
    public bool RestToHand { get; init; }

    /// <summary>Whose library ("that player exiles cards from the top of their library"): the controller's by default.</summary>
    public Subject? From { get; init; }

    /// <summary>The cards are exiled, and the one found may be cast without paying its mana cost; the others go to the bottom.</summary>
    public bool CastFree { get; init; }

    /// <summary>The card found goes onto the battlefield instead when it also matches this ("if its mana value is less than or equal to …").</summary>
    public ObjectFilter? BattlefieldIf { get; init; }

    /// <summary>"You may put that card onto the battlefield. If you don't, put it into your hand."</summary>
    public bool MayBattlefield { get; init; }

    /// <summary>With castFree: "exile that card and put the rest on the bottom": the card revealed stays exiled if it isn't cast.</summary>
    public bool HitStaysExiled { get; init; }

    /// <summary>"Exile cards from the top of your library until you exile a nonland card. You may cast that card this turn": every card stays exiled
    /// (with <see cref="CastFree"/>: "until end of turn, you may cast that card without paying its mana cost").</summary>
    public bool CastThisTurn { get; init; }

    /// <summary>With <see cref="CastThisTurn"/>: the found card is only noted ("found") for the effects that follow, with no permission yet.</summary>
    public bool FoundOnly { get; init; }

    /// <summary>"Then shuffles all other cards revealed this way into their library" (instead of the bottom in a random order).</summary>
    public bool RestShuffled { get; init; }

    /// <summary>"The rest on the bottom of their library in any order" (instead of a random order).</summary>
    public bool RestBottomAnyOrder { get; init; }

    /// <summary>"The player puts that card onto the battlefield": under the revealing player's control (not the ability's controller's).</summary>
    public bool RevealerPuts { get; init; }

    /// <summary>With <see cref="CastFree"/>: "you may cast that card by discarding a card rather than paying its mana cost".</summary>
    public bool CastByDiscarding { get; init; }

    /// <summary>With <see cref="CastFree"/>: "you may cast that card by paying an amount of {E} equal to its mana value rather than paying its mana cost".</summary>
    public bool CastForEnergy { get; init; }

    /// <summary>"You may cast that card by paying life equal to the spell's mana value rather than paying its mana cost."</summary>
    public bool CastForLife { get; init; }

    /// <summary>With <see cref="CastFree"/>: the other exiled cards stay in exile (instead of going to the bottom of the library).</summary>
    public bool RestStaysExiled { get; init; }

    /// <summary>With <see cref="CastFree"/>: "If you cast a creature spell this way, it gains haste and 'At the beginning of the end step, sacrifice this creature.'"</summary>
    public bool CreatureHasteAndSacrifice { get; init; }
}

/// <summary>
/// Each subject player may pay one of the options (discard a card, sacrifice a permanent, pay life...);
/// a player who doesn't suffers <paramref name="Otherwise"/> ("loses 3 life unless they ...").
/// </summary>
public sealed record Unless(Subject Who, IReadOnlyList<ExtraCost> Options, IReadOnlyList<Effect> Otherwise) : Effect
{
    /// <summary>"That player sacrifices a creature. If the player can't, …": not a choice, one of the costs is paid whenever it can be.</summary>
    public bool Must { get; init; }

    /// <summary>"Its controller loses 3 life unless they sacrifice another nonland permanent": a permanent other than the target.</summary>
    public bool NotTheTarget { get; init; }
}

/// <summary>"Any opponent may sacrifice a [filter]. If a player does, [effects]."</summary>
public sealed record OpponentMaySacrifice(ObjectFilter Filter, IReadOnlyList<Effect> Effects) : Effect
{
    /// <summary>"If no one does, …"</summary>
    public IReadOnlyList<Effect> Otherwise { get; init; } = Array.Empty<Effect>();
}

/// <summary>Look at the top N, split them into a face-down and a face-up pile; an opponent picks the pile you put into your hand, the other goes to your graveyard.</summary>
public sealed record Piles(int Count) : Effect
{
    /// <summary>A worked-out number of cards ("the top X plus one cards").</summary>
    public Quantity? CountFrom { get; init; }

    /// <summary>With <see cref="OpponentSeparates"/>: who separates them ("target opponent looks at …"), when it isn't an opponent of the controller's choice.</summary>
    public Subject? Separator { get; init; }

    /// <summary>"Reveal the top N cards …": both piles are face up.</summary>
    public bool Revealed { get; init; }

    /// <summary>An opponent separates the piles and the controller chooses one ("they … separate them … Put one pile into your hand").</summary>
    public bool OpponentSeparates { get; init; }

    /// <summary>"Put one pile into your hand and the other on the bottom of your library in any order" (instead of into the graveyard).</summary>
    public bool RestOnBottom { get; init; }
}

/// <summary>"You win the game" (when the condition holds).</summary>
public sealed record WinGame : Effect;

/// <summary>"Untap up to N lands."</summary>
public sealed record UntapUpTo(int Count, ObjectFilter Filter) : Effect
{
    /// <summary>"Untap up to X lands, where X is …" (worked out as it resolves, instead of <see cref="Count"/>).</summary>
    public Quantity? CountFrom { get; init; }
}

/// <summary>Give players poison counters.</summary>
public sealed record AddPoison(int Count, Subject Who) : Effect
{
    /// <summary>"If they have fewer than nine poison counters, they get the difference": up to this many in all (Count is ignored).</summary>
    public int UpTo { get; init; }
}

/// <summary>Incubate N (rule 701.53): <see cref="Token"/> is the Incubator token, with the picture of the card that incubates.</summary>
public sealed record Incubate(Quantity Amount) : Effect
{
    public CardDefinition Token { get; init; } = PredefinedTokens.Incubator;
}

/// <summary>
/// "Put a card exiled with this into its owner's graveyard. If it's a land card, [IfLand]. If it's a nonland card, [IfNonland]."
/// The controller chooses the card among those this object exiled.
/// </summary>
public sealed record PutExiledWithThisIntoGraveyard(IReadOnlyList<Effect> IfLand, IReadOnlyList<Effect> IfNonland) : Effect;

/// <summary>"End the turn" (rule 724).</summary>
public sealed record EndTheTurn : Effect;

/// <summary>
/// "End the combat phase" (rule 723.2): spells and abilities on the stack are exiled (this one too), waiting triggered abilities are
/// dropped, all creatures are removed from combat, and the game skips to the postcombat main phase. Nothing outside a combat phase.
/// </summary>
public sealed record EndTheCombatPhase : Effect;

/// <summary>
/// "Creatures you control gain flying until end of turn if a creature you control has flying. The same is true for fear, first
/// strike, double strike, landwalk, protection, trample, and vigilance": each landwalk and each protection quality on its own.
/// </summary>
public sealed record ShareCombatKeywordsAmongYourCreatures : Effect;

/// <summary>An additional combat phase after this one; <paramref name="UntapCreatures"/> untaps your creatures first.</summary>
public sealed record AdditionalCombat(bool UntapCreatures) : Effect
{
    /// <summary>"There is an additional combat phase after this [main] phase followed by an additional main phase" (rule 505.1a).</summary>
    public bool AfterThisMainWithMain { get; init; }

    /// <summary>"Only [matching] creatures can attack during that combat phase."</summary>
    public ObjectFilter? OnlyAttackers { get; init; }
}

/// <summary>
/// "If it's your main phase, there's an additional combat phase after this phase. At the beginning of that combat, [effects]": a combat
/// phase (no additional main phase) right after the current main phase, with a delayed ability for its beginning of combat step.
/// </summary>
public sealed record AdditionalCombatAfterThisMain(IReadOnlyList<Effect>? AtItsBeginning, string Text) : Effect;

/// <summary>
/// "After the second main phase this turn, there's an additional combat phase followed by an additional main phase. At the beginning of
/// that combat, [effects]": nothing once the turn's second main phase is over.
/// </summary>
public sealed record AdditionalCombatAfterSecondMain(IReadOnlyList<Effect>? AtItsBeginning, string Text) : Effect;

/// <summary>"Take an extra turn after this one" for the subject players.</summary>
public sealed record ExtraTurn(Subject Who) : Effect
{
    /// <summary>"During that turn, damage can't be prevented."</summary>
    public bool DamageCantBePrevented { get; init; }

    /// <summary>"During that turn, power-up abilities can't be activated."</summary>
    public bool NoPowerUp { get; init; }

    /// <summary>"At the beginning of that turn's end step, you lose the game": a delayed ability of that turn only.</summary>
    public TriggeredAbility? AtItsEndStep { get; init; }
}

/// <summary>Copy the target spell (or the spell the trigger was about); the copy's controller may choose new targets.</summary>
public sealed record CopySpell(Subject What, Quantity Count) : Effect
{
    /// <summary>"Except the copy is a 1/1 Spirit in addition to its other types."</summary>
    public int? SetPower { get; init; }
    public int? SetToughness { get; init; }
    public IReadOnlyList<string>? AddSubtypes { get; init; }

    /// <summary>"Those spells gain [keyword]": the original and its copies, while they are on the stack.</summary>
    public IReadOnlyList<Cards.Keyword>? SpellsGain { get; init; }

    /// <summary>"Each other player copies that spell": every player but the spell's controller gets a copy, made in APNAP order.</summary>
    public bool EachOtherPlayer { get; init; }

    /// <summary>"Each other player may copy that spell": each of them is asked.</summary>
    public bool Optional { get; init; }

    /// <summary>"Except the copy isn't legendary".</summary>
    public bool NotLegendary { get; init; }

    /// <summary>"Copy the spell countered this way": the spells an earlier counter effect of the same spell or ability countered.</summary>
    public bool CounteredThisWay { get; init; }

    /// <summary>
    /// "The copy gains haste and 'At the beginning of the end step, sacrifice this token.'" (a copy of a permanent spell): the token it
    /// becomes keeps both from that effect, not as copiable values (rule 707.10f).
    /// </summary>
    public bool GainsHasteAndSacrifice { get; init; }

    /// <summary>"If the copy is a permanent spell, it gains haste": the permanent it becomes keeps haste (rule 707.10f).</summary>
    public bool GainsHaste { get; init; }

    /// <summary>"That player may copy this spell": the player who copies it and controls the copy (null: this spell's or ability's controller).</summary>
    public Subject? By { get; init; }
}

/// <summary>Add one mana of any color (the controller chooses).</summary>
/// <summary>
/// "Each opponent may sacrifice a permanent of their choice that shares a card type with it. For each opponent who doesn't, that
/// player loses <paramref name="LifeLoss"/> life and you draw <paramref name="Draw"/> cards": "it" is the permanent this ability
/// sacrificed. The opponents choose in turn order and sacrifice together.
/// </summary>
public sealed record OpponentsMaySacrificeSharingType(int LifeLoss, int Draw) : Effect;

public sealed record AddManaOfAnyColor(int Count = 1) : Effect
{
    /// <summary>"One mana of any color for each …": the color of each mana is chosen on its own.</summary>
    public bool EachSeparately { get; init; }

    /// <summary>"Add two mana of different colors" (with <see cref="EachSeparately"/>): each color chosen once.</summary>
    public bool DifferentColors { get; init; }

    /// <summary>Colors already chosen for this ability's earlier mana ("of different colors").</summary>
    public IReadOnlyList<Mana.ManaType>? ExceptColors { get; init; }
    /// <summary>"Add X mana of any one color": the amount, when it isn't a number.</summary>
    public Quantity? CountFrom { get; init; }

    /// <summary>The player who adds the mana (and chooses its color): "target player adds one mana of any color". Default: you.</summary>
    public Subject? Who { get; init; }

    /// <summary>"One mana of any color in your commander's color identity" (none if that identity has no color, rule 903.4f).</summary>
    public bool CommanderIdentity { get; init; }

    /// <summary>What spending this mana does ("if you spend this mana to cast your commander, …").</summary>
    public ManaRider Rider { get; init; }

    /// <summary>"This creature becomes that color until end of turn."</summary>
    public bool SourceBecomesThatColor { get; init; }

    /// <summary>"Add an amount of mana of that color equal to your devotion to that color" (instead of <see cref="Count"/>).</summary>
    public bool DevotionToThatColor { get; init; }

    /// <summary>"Until end of turn, you don't lose this mana as steps and phases end."</summary>
    public bool UntilEndOfTurn { get; init; }

    /// <summary>"Spend this mana only to cast your commander": the spells it may pay for.</summary>
    public ObjectFilter? OnlyFor { get; init; }
}

/// <summary>"[They] can't attack you or planeswalkers you control this turn": the players' creatures, for the rest of the turn.</summary>
public sealed record CantAttackYouOrPlaneswalkersThisTurn(Subject Who) : Effect;

/// <summary>"Its activated abilities can't be activated for as long as it remains tapped": the subject's permanents, while each stays tapped.</summary>
public sealed record CantActivateWhileTapped(Subject What) : Effect;

/// <summary>"Its activated abilities can't be activated this turn."</summary>
public sealed record CantActivateThisTurn(Subject What) : Effect
{
    /// <summary>"Its activated abilities can't be activated" with no duration: for as long as it's on the battlefield.</summary>
    public bool Permanent { get; init; }

    /// <summary>"Until your next turn" instead of this turn.</summary>
    public bool UntilYourNextTurn { get; init; }
}

/// <summary>"That spell gains deathtouch and lifelink": keywords for a spell on the stack.</summary>
public sealed record SpellGains(Subject What, IReadOnlyList<Cards.Keyword> Keywords) : Effect;

/// <summary>"Target creature blocks that creature this combat if able."</summary>
public sealed record BlocksThisCombatIfAble(Subject Blocker, Subject Attacker) : Effect
{
    /// <summary>"… blocks it this turn if able": the requirement holds in every combat of this turn.</summary>
    public bool ThisTurn { get; init; }
}

/// <summary>
/// Craft's effect: "Return this card to the battlefield transformed under its owner's control" (rule 702.167a). The cards exiled to
/// pay the craft cost become the "exiled cards used to craft it" of the permanent it returns as (rule 702.167c): cards exiled with it.
/// </summary>
public sealed record ReturnCrafted : Effect;

/// <summary>Put cards exiled by this permanent ("with it") into their owners' hands.</summary>
public sealed record ReturnExiledWithThis : Effect
{
    /// <summary>"They gain decayed": keywords the returned permanents have for as long as they stay.</summary>
    public IReadOnlyList<Cards.Keyword> Keywords { get; init; } = Array.Empty<Cards.Keyword>();

    /// <summary>Only this many, chosen ("put a card exiled with this Saga into its owner's hand"); 0: all of them.</summary>
    public int Count { get; init; }

    /// <summary>"Return those cards to the battlefield under their owner's control" instead of to hand.</summary>
    public bool ToBattlefield { get; init; }

    /// <summary>With <see cref="ToBattlefield"/>: "under your control" (the effect's controller) rather than their owners'.</summary>
    public bool UnderYourControl { get; init; }

    /// <summary>Only exiled cards matching this ("each creature card exiled with this artifact").</summary>
    public ObjectFilter? Filter { get; init; }
}

/// <summary>Search your library and exile the card, linked to this permanent (for a later "the exiled card").</summary>
public sealed record SearchAndExileWithThis(ObjectFilter Filter) : Effect
{
    /// <summary>Up to this many cards.</summary>
    public int Count { get; init; } = 1;

    /// <summary>"Cards that have different names".</summary>
    public bool DifferentNames { get; init; }
}

/// <summary>"Choose a card at random exiled with this [permanent] and put it onto the battlefield (tapped)."</summary>
public sealed record PutRandomExiledWithThisOntoBattlefield(bool Tapped) : Effect
{
    /// <summary>"Return a card exiled with it at random to its owner's hand" instead (the source may have left already).</summary>
    public bool ToHand { get; init; }
}

/// <summary>
/// "Each player exiles the top N cards of their library. Until your next turn, players may play cards they exiled this way, and they
/// can't play cards from their hand."
/// </summary>
public sealed record EachExilesTopPlayableUntilYourNextTurn(int Count) : Effect;

/// <summary>The target card in your graveyard gains flashback (cost: its mana cost) until end of turn.</summary>
public sealed record GrantFlashback(Subject What) : Effect
{
    /// <summary>"Each [filter] card in your graveyard gains flashback until end of turn": the cards there now (rule 611.2c).</summary>
    public ObjectFilter? EachInYourGraveyard { get; init; }

    /// <summary>"That card gains flashback {0} until end of turn": this flashback cost instead of the card's mana cost.</summary>
    public Mana.ManaCost? Cost { get; init; }
}

/// <summary>"Target creature card in your graveyard gains embalm until end of turn. The embalm cost is equal to its mana cost."</summary>
public sealed record GrantEmbalm(Subject What) : Effect;

/// <summary>"You may cast the target card from your graveyard this turn."</summary>
public sealed record PlayableFromGraveyardThisTurn(Subject What) : Effect
{
    /// <summary>"You may play that card this turn. If you do, it enters tapped" (a land played or a permanent spell cast).</summary>
    public bool EntersTapped { get; init; }

    /// <summary>"You may cast a spell from among those cards": one of them only (casting one ends the permission for the others).</summary>
    public bool OneOnly { get; init; }

    /// <summary>"If that spell would be put into your graveyard, exile it instead": a spell cast with this permission gets that replacement.</summary>
    public bool ExileInstead { get; init; }

    /// <summary>"[Filter] cards in your graveyard gain 'You may cast this card from your graveyard' until end of turn": those cards there now.</summary>
    public ObjectFilter? EachInYourGraveyard { get; init; }
}

/// <summary>"You lose the game."</summary>
public sealed record LoseGame : Effect
{
    /// <summary>Who loses: the controller by default ("that player loses the game").</summary>
    public Subject? Who { get; init; }

    /// <summary>"Each opponent who doesn't control a [filter] loses the game": only those who control none.</summary>
    public ObjectFilter? UnlessControls { get; init; }
}

/// <summary>
/// "Each opponent exiles a card from their hand or a permanent they control": each player chooses one (in turn order), then they're
/// exiled at once.
/// </summary>
public sealed record ExileHandCardOrPermanent(Subject Who) : Effect;

/// <summary>
/// "Choose a nonland card name, then reveal the top N cards of your library. Put all cards with the chosen name from among them into
/// your hand and the rest into your graveyard."
/// </summary>
public sealed record NameNonlandRevealTop(int Count) : Effect;

/// <summary>"At the beginning of [that player]'s next end step, …" (a delayed triggered ability, rule 603.7).</summary>
public sealed record AtPlayersNextEndStep(Subject Whose, TriggeredAbility Ability) : Effect
{
    /// <summary>The object the delayed ability is about ("exile it"): its effects reach it as "triggered".</summary>
    public Subject? About { get; init; }
}

/// <summary>"Move a counter of each kind not on [to] from [from] onto [to]".</summary>
public sealed record MoveCounterOfEachMissingKind(Subject From, Subject To) : Effect;

/// <summary>"Move one or more counters from [from] onto [to]. If you do, [then]".</summary>
public sealed record MoveChosenCounters(Subject From, Subject To, IReadOnlyList<Effect> Then) : Effect
{
    /// <summary>"Move a counter": exactly one counter (of a kind the player chooses), when there is one.</summary>
    public bool Single { get; init; }

    /// <summary>"Move any number of +1/+1 counters from other permanents you control onto this creature": every permanent matching it (other than the destination) is a source; <see cref="From"/> is ignored.</summary>
    public ObjectFilter? FromEach { get; init; }

    /// <summary>Only counters of this kind move ("+1/+1 counters").</summary>
    public CounterKind? Kind { get; init; }
}

/// <summary>"Remove it from combat" (rule 506.4).</summary>
public sealed record RemoveFromCombat(Subject What) : Effect;

/// <summary>"It loses all abilities until end of turn".</summary>
public sealed record LoseAllAbilitiesUntilEndOfTurn(Subject What) : Effect;

/// <summary>"Change the target of target spell or ability with a single target" (to another legal one, chosen by the controller).</summary>
/// <summary>One way a looked-at top card may go: "If it's a [filter] card, you may put it [there]", revealing it first when it says so.</summary>
public sealed record TopRoute(ObjectFilter Filter, State.Zone To, bool Reveal = false);

/// <summary>
/// "Look at the top card of your library. If it's a Bison card, you may put it onto the battlefield. If it's a creature card, you may
/// reveal it and put it into your hand. Otherwise, you may put it into your graveyard": the ways that apply, or leaving it there.
/// </summary>
public sealed record LookAtTopRoutes(IReadOnlyList<TopRoute> Routes, State.Zone? Otherwise) : Effect;

/// <summary>"Search target opponent's library for a [filter] card and put that card onto the battlefield under your control. Then that player shuffles."</summary>
public sealed record SearchLibraryTakeOnto(Subject Whose, ObjectFilter Filter) : Effect
{
    /// <summary>"…for an artifact card and exile it. Then that player shuffles. Until end of turn, you may play that card."</summary>
    public bool ExilePlayableThisTurn { get; init; }

    /// <summary>"…for a card and exile it face down. Then that player shuffles. You may play that card for as long as it remains exiled."</summary>
    public bool ExileFaceDownPlayable { get; init; }

    /// <summary>"…for up to three creature cards": the most cards found (each found card is optional).</summary>
    public int Count { get; init; } = 1;

    /// <summary>"…and put them into their graveyard" (not milled, not discarded).</summary>
    public bool ToGraveyard { get; init; }

    /// <summary>"…for three cards and exile them": the found cards are exiled.</summary>
    public bool ToExile { get; init; }

    /// <summary>"…for three cards" (no stated quality, rule 701.19b): that many must be found if the library holds them.</summary>
    public bool Exactly { get; init; }
}

public sealed record ChangeTarget(Subject What) : Effect
{
    /// <summary>With <see cref="ToSource"/>: "change a target of target spell or ability to this creature" (not "you may"): a legal change is made.</summary>
    public bool Must { get; init; }

    /// <summary>"You may choose new targets for target spell or ability": every target, not only a single one.</summary>
    public bool AllTargets { get; init; }

    /// <summary>
    /// "You may change a target of target spell or ability to this creature": one target (of any number) becomes the source,
    /// only if the source is a legal choice for it (rule 115.7); with no legal change, nothing happens.
    /// </summary>
    public bool ToSource { get; init; }

    /// <summary>"Change the target to enchanted creature if able": like <see cref="ToSource"/>, to the permanent the source is attached to.</summary>
    public bool ToAttached { get; init; }
}

/// <summary>
/// "You may choose new targets for any number of other spells and/or abilities" (rule 115.7d): for each one on the stack with targets, the
/// controller of this effect may choose new targets, each legal for that spell or ability (an unchanged target may stay).
/// </summary>
public sealed record ChooseNewTargetsForOthers : Effect;

/// <summary>"Counter it unless its controller pays [cost]" for the stack object <paramref name="StackObject"/> (ward).</summary>
public sealed record CounterUnlessPays(int StackObject, Mana.ManaCost Mana, int Life) : Effect
{
    /// <summary>A spell countered this way is exiled instead of going to its owner's graveyard.</summary>
    public bool ExileIfCountered { get; init; }

    /// <summary>"Pay life equal to [this permanent]'s power": the life to pay, worked out as it resolves.</summary>
    public CardId? LifeFromPowerOf { get; init; }

    /// <summary>A non-mana cost instead ("Ward—Discard an enchantment, instant, or sorcery card").</summary>
    public ExtraCost? Extra { get; init; }

    /// <summary>"Ward—Discard a card or pay {2}": the other way to pay instead of <see cref="Extra"/>.</summary>
    public Mana.ManaCost? OrMana { get; init; }

    /// <summary>What happens when the controller pays ("If they do, surveil 2").</summary>
    public IReadOnlyList<Effect>? IfPaid { get; init; }
}

/// <summary>"When you do, …": creates a reflexive triggered ability (with its own targets) if <see cref="If"/> shows the action before it happened.</summary>
public sealed record ReflexiveTrigger(TriggeredAbility Ability, Condition? If = null) : Effect
{
    /// <summary>What the reflexive ability is about ("that creature"), and an amount worked out now ("that creature's power").</summary>
    public Subject? About { get; init; }
    public Quantity? Amount { get; init; }

    /// <summary>The reflexive ability knows the cards the effect found ("you may attach one of them").</summary>
    public bool CarryFound { get; init; }

    /// <summary>The cards this spell or ability exiled go with the reflexive ability ("target creature card exiled this way": filter "amongFound").</summary>
    public bool CarryExiled { get; init; }
}

/// <summary>
/// Amass [type] N (rule 701.47): if the player controls no Army, they create <paramref name="Token"/> (a 0/0 black
/// [type] Army); then they put N +1/+1 counters on an Army they control, which becomes a [type] in addition.
/// </summary>
public sealed record Amass(Quantity Count, string Subtype, CardDefinition Token, Subject Who) : Effect;

/// <summary>Recruit: the player draws a card, then discards a card; if a nonland card was discarded, they create <paramref name="Token"/> (a 1/1 white Human Soldier).</summary>
public sealed record Recruit(CardDefinition Token, Subject Who) : Effect;

/// <summary>"Then attach this Aura to another one of your opponents chosen at random" (an Aura that enchants a player).</summary>
public sealed record AttachToRandomOtherOpponent : Effect;

/// <summary>Attach Auras or Equipment (<paramref name="What"/>) to a permanent (<paramref name="To"/>).</summary>
public sealed record Attach(Subject What, Subject To) : Effect;

/// <summary>Put cards milled by this effect into their owner's hand: all matching ones (<paramref name="Count"/> &lt; 0) or up to <paramref name="Count"/> chosen.</summary>
public sealed record TakeMilled(ObjectFilter? Filter, int Count) : Effect
{
    /// <summary>"Then put an instant … card from among the milled cards into your hand": not optional (as many as there are, up to the count).</summary>
    public bool Required { get; init; }

    /// <summary>"Put any number of land cards from among them onto the battlefield tapped": they enter tapped (with <see cref="ToBattlefield"/>).</summary>
    public bool Tapped { get; init; }

    /// <summary>"Put a creature or land card from among the milled cards on top of your library" instead of into the hand.</summary>
    public bool ToTop { get; init; }

    /// <summary>"You may put a permanent card from among them onto the battlefield" (under the effect's controller's control).</summary>
    public bool ToBattlefield { get; init; }

    /// <summary>"… an artifact card from that player's graveyard": any card of that graveyard, not only the milled ones.</summary>
    public Subject? FromGraveyardOf { get; init; }
}

/// <summary>"[Who] puts all the cards from their graveyard on the bottom of their library in a random order."</summary>
public sealed record GraveyardToLibraryBottom(Subject Who) : Effect;

/// <summary>"Choose a color" as the effect resolves: it becomes the source's chosen color.</summary>
public sealed record ChooseColorNow : Effect
{
    /// <summary>"Colorless or the color of your choice" (a one-mana protector): colorless is one of the options (recorded as "C").</summary>
    public bool OrColorless { get; init; }
}

/// <summary>
/// "Exchange target opponent's life total with this creature's toughness" (rule 701.12): the player gains or loses life to the
/// toughness, and the creature's base toughness becomes the old life total; nothing happens if either can't change.
/// </summary>
public sealed record ExchangeLifeWithToughness(Subject Player) : Effect;
/// <summary>"Exchange life totals with [player]" (rule 701.12b): the life you lost this way is in the results.</summary>
public sealed record ExchangeLifeTotals(Subject Player) : Effect
{
    /// <summary>The other player of the exchange ("two target players exchange life totals"); null: you.</summary>
    public Subject? With { get; init; }
}

/// <summary>"Target opponent exiles two cards from their hand": each of those players chooses that many and exiles them.</summary>
public sealed record ExileCardsFromHand(Quantity Count, Subject Who) : Effect
{
    /// <summary>"And may play that card for as long as it remains exiled": its owner gets that permission.</summary>
    public bool OwnerMayPlay { get; init; }

    /// <summary>"You may play that card for as long as it remains exiled": the effect's controller gets that permission.</summary>
    public bool YouMayPlay { get; init; }

    /// <summary>With <see cref="OwnerMayPlay"/>: "each spell cast this way costs {N} more to cast".</summary>
    public int PlayCostMore { get; init; }

    /// <summary>With <see cref="OwnerMayPlay"/>: "each land played this way enters tapped".</summary>
    public bool LandsEnterTapped { get; init; }

    /// <summary>Only cards that match ("a nonartifact, nonland card").</summary>
    public ObjectFilter? Filter { get; init; }

    /// <summary>"You may exile …": up to that many.</summary>
    public bool UpTo { get; init; }

    /// <summary>The exiled cards are linked to the source ("imprint", rule 607.2).</summary>
    public bool Linked { get; init; }
}

/// <summary>
/// Remove every counter from the subject: from a permanent, or from a player (poison counters, the only counters players get).
/// </summary>
public sealed record RemoveAllCounters(Subject What) : Effect
{
    /// <summary>"Remove all +1/+1 counters from it": only counters of this kind (null: every kind).</summary>
    public CounterKind? Kind { get; init; }
}

/// <summary>
/// "Until end of turn, if a [filter] would enter the battlefield and it wasn't cast, exile it instead" (a replacement effect, rule 614.1a):
/// a card entering from anywhere but the stack is exiled.
/// </summary>
public sealed record ExileUncastEntering(ObjectFilter Filter) : Effect;

/// <summary>
/// Each of the subject players reveals the top card of their library, then puts it onto the battlefield (under their control) if it
/// matches the filter ("…if it's a permanent card"). The players do so at the same time, in turn order.
/// </summary>
public sealed record RevealTopPutOntoBattlefield(Subject Who, ObjectFilter Filter) : Effect;

/// <summary>"[Two players] each reveal the top card of their library. They each lose life equal to the mana value of the card revealed
/// by the other player. Then they each put the card they revealed into their hand."</summary>
public sealed record RevealTopLoseOthersManaValue(Subject Who) : Effect;

/// <summary>"Target opponent reveals a card at random from their hand": the revealed card is found ("that card's mana value": "foundManaValue").</summary>
public sealed record RevealRandomFromHand(Subject Who) : Effect;

/// <summary>"Exile all but the bottom [N] card(s) of target player's library": every card of each subject player's library but the bottom <paramref name="Keep"/> goes to exile.</summary>
public sealed record ExileLibraryAllButBottom(Subject Who, int Keep) : Effect
{
    /// <summary>"Exiles all but the bottom six cards of their library face down."</summary>
    public bool FaceDown { get; init; }
}

/// <summary>
/// "It can't have counters put on it for as long as this permanent remains on the battlefield" (for a player: "that player can't get
/// counters"): the subject, as it is now, can't have counters put on it while the source stays on the battlefield.
/// </summary>
public sealed record PreventCounters(Subject What) : Effect;

/// <summary>Exile the subject, then return it to the battlefield at once under its owner's control.</summary>
public sealed record Blink(Subject What) : Effect
{
    /// <summary>"Then return it to the battlefield face down": a face-down 2/2 creature (rule 708.2), turned face up by its morph cost.</summary>
    public bool FaceDown { get; init; }

    /// <summary>"Exile it and up to one [other], then return those cards": these are exiled and returned with it, at the same time.</summary>
    public Subject? And { get; init; }

    /// <summary>They return tapped.</summary>
    public bool Tapped { get; init; }

    /// <summary>"Return it to the battlefield … tapped and attacking" (rule 508.4).</summary>
    public bool Attacking { get; init; }

    /// <summary>"Return that card to the battlefield under your control" (instead of its owner's).</summary>
    public bool UnderYourControl { get; init; }

    /// <summary>"Then return him to the battlefield under an opponent's control" (you choose the opponent).</summary>
    public bool UnderAnOpponentsControl { get; init; }

    /// <summary>"Return it to the battlefield … with a +1/+1 counter on it": the counters they return with.</summary>
    public int EnterCounters { get; init; }

    /// <summary>The same, worked out as the copy is created ("it enters with half that many +1/+1 counters").</summary>
    public Quantity? EnterCountersFrom { get; init; }

    /// <summary>"Return it to the battlefield transformed": a double-faced card returns with its back face up; any other card stays exiled (rule 712.14a).</summary>
    public bool Transformed { get; init; }
}

/// <summary>Its owner shuffles the subject into their library.</summary>
public sealed record ShuffleIntoLibrary(Subject What) : Effect;

/// <summary>"You may play an additional land this turn."</summary>
public sealed record AdditionalLandThisTurn(Quantity Count) : Effect;

/// <summary>"Lands you control enter tapped this turn."</summary>
public sealed record YourLandsEnterTappedThisTurn : Effect;

/// <summary>"You may unattach an Equipment from a creature you control. If you do, …": that creature is found.</summary>
public sealed record UnattachFromYourCreature(string Prompt, IReadOnlyList<Effect> Effects) : Effect;

/// <summary>"Players can't cast spells this turn."</summary>
public sealed record NoSpellsThisTurn : Effect;

/// <summary>
/// "Reveal the top card of your library. You may play that card without paying its mana cost. If you don't, exile it."
/// A land is played only on the player's turn with a land play left, and counts as their land play (rule 305.3).
/// </summary>
public sealed record PlayTopFreeOrExile : Effect
{
    /// <summary>"You may play that card without paying its mana cost" (already revealed): if it isn't played, it stays on top.</summary>
    public bool StaysOnTop { get; init; }
}

/// <summary>
/// World Warp: each player shuffles all permanents they own into their library, reveals that many cards from the top, puts
/// the artifact, creature and land cards revealed onto the battlefield, then the enchantment cards, then the rest on the bottom.
/// </summary>
public sealed record WarpWorld : Effect
{
    /// <summary>
    /// "Shuffle all permanents you own into your library, then reveal that many cards from the top of your library. Put all non-Aura
    /// permanent cards revealed this way onto the battlefield, then do the same for Aura cards, then put the rest on the bottom of
    /// your library in a random order": the controller only, every permanent card type.
    /// </summary>
    public bool YoursPermanentsThenAuras { get; init; }
}

/// <summary>"Choose up to N face-up exiled cards you own. Exile all the cards from your library, then put the chosen cards on top of your library."</summary>
public sealed record RebuildLibraryFromExile(int Count) : Effect;

/// <summary>
/// "Exile all [filter] cards from [player]'s graveyard. For each card exiled this way, search that player's library for all cards
/// with the same name as that card and exile them. Then that player shuffles." (The search may find fewer, rule 701.19b.)
/// </summary>
public sealed record ExileGraveyardAndNamesakes(Subject Who, ObjectFilter? Filter) : Effect;

/// <summary>
/// "Search [player]'s library for a card, then that player chooses a card name. If you searched for a [filter] card that doesn't
/// have that name, you may put it onto the battlefield under your control. Then that player shuffles."
/// </summary>
public sealed record SearchThenNameCard(Subject Whose, ObjectFilter Filter) : Effect;

/// <summary>"[Player] shuffles their library."</summary>
public sealed record ShuffleLibrary(Subject Who) : Effect;

/// <summary>"You can't cast additional spells this turn."</summary>
public sealed record YouCantCastSpellsThisTurn : Effect;

/// <summary>"You can't cast spells until your next turn."</summary>
public sealed record YouCantCastSpellsUntilYourNextTurn : Effect;

/// <summary>"Until your next turn, your opponents can't cast spells from anywhere other than their hands."</summary>
public sealed record OpponentsCastOnlyFromHandUntilYourNextTurn : Effect;

/// <summary>"Your opponents can't cast spells this turn."</summary>
/// <summary>"Choose a creature card exiled with [this]": remembered as <see cref="State.Card.ChosenLinkedCard"/>.</summary>
public sealed record ChooseLinkedExiledCard(ObjectFilter Filter) : Effect;

/// <summary>"Until end of turn, you don't lose unspent red mana as steps and phases end."</summary>
public sealed record KeepRedManaThisTurn : Effect;

/// <summary>"[Filter] spells your opponents cast cost {N} more to cast until your next turn."</summary>
public sealed record OpponentSpellsCostMoreUntilYourNextTurn(ObjectFilter Spells, int Amount) : Effect;

/// <summary>"The next time you would draw a card this turn, [effects] instead" (the ability's targets go with it).</summary>
public sealed record NextDrawThisTurnInstead(IReadOnlyList<Effect> Effects, string Text) : Effect;

/// <summary>"Any player may pay [cost]. If a player does, [effects]": each player in turn order may pay, until one does.</summary>
public sealed record AnyPlayerMayPay(ExtraCost Cost, IReadOnlyList<Effect> Effects) : Effect;

/// <summary>
/// "Any player may have this deal N damage to them. If no one does, …": each player is asked in turn order from the active player, until
/// one accepts; the damage is dealt then, and <paramref name="IfNoOne"/> happens only when nobody accepted.
/// </summary>
public sealed record AnyPlayerMayTakeDamage(int Amount, IReadOnlyList<Effect> IfNoOne) : Effect;

/// <summary>"Sacrifice it unless you pay its mana cost reduced by {N}": asked of the controller for each object (X is 0).</summary>
public sealed record SacrificeUnlessPaysManaCost(Subject What, int ReducedBy) : Effect;

/// <summary>"All damage that would be dealt to this creature this turn is dealt to target creature instead."</summary>
public sealed record RedirectDamageFromThisTurn(Subject From, Subject To) : Effect;

/// <summary>Keeps a player as the source's chosen player ("that player" in its later abilities).</summary>
public sealed record RememberPlayer(Subject Who) : Effect;

/// <summary>"Until your next turn, [players] can't cast noncreature spells."</summary>
public sealed record CantCastNoncreatureUntilYourNextTurn(Subject Who) : Effect;

/// <summary>"For each kind of counter on target permanent, put another counter of that kind on it or remove one from it."</summary>
public sealed record AddOrRemoveEachCounterKind(Subject What) : Effect;

/// <summary>"The next time one or more enchantment creatures you control enter this turn, each enters with two additional +1/+1 counters on it."</summary>
public sealed record NextEnchantmentCreaturesEnterWithCounters(int Counters) : Effect;

/// <summary>"Your opponents can't cast spells with the same mana value as that spell until your next turn" (the triggering spell).</summary>
public sealed record OpponentsCantCastSameManaValueUntilYourNextTurn : Effect;

public sealed record OpponentsCantCastSpellsThisTurn : Effect
{
    /// <summary>"Target player can't cast spells this turn": these players instead of the controller's opponents.</summary>
    public Subject? Who { get; init; }

    /// <summary>"Your opponents can't cast noncreature spells this turn."</summary>
    public bool NoncreatureOnly { get; init; }
}

/// <summary>Exchange control of two permanents.</summary>
public sealed record ExchangeControl(Subject First, Subject Second) : Effect;

/// <summary>"Choose left or right. Each player gains control of all nonland permanents other than [this] controlled by the next player in the chosen direction."</summary>
public sealed record RotateNonlandControl : Effect;

/// <summary>A delayed triggered ability: "at the beginning of the next upkeep, …", with an amount worked out now.</summary>
public sealed record AtNextUpkeep(TriggeredAbility Ability, Quantity? Amount = null) : Effect
{
    /// <summary>"At the beginning of your next upkeep" (not the next upkeep of any player).</summary>
    public bool Yours { get; init; }

    /// <summary>The player the delayed ability will call "that player" ("its controller may draw …"), worked out now.</summary>
    public Subject? Player { get; init; }

    /// <summary>"At the beginning of the next end step" instead of the next upkeep.</summary>
    public bool EndStep { get; init; }

    /// <summary>The delayed ability is about this object ("that card"): its first card.</summary>
    public Subject? AboutCard { get; init; }

    /// <summary>The delayed ability is about all these objects ("those cards"): subject <c>batch</c> when it triggers.</summary>
    public Subject? AboutAll { get; init; }

    /// <summary>"At the beginning of their next upkeep": only at the upkeep of <see cref="Player"/>.</summary>
    public bool Theirs { get; init; }

    /// <summary>"… unless they pay {2} before that step": <see cref="Player"/> may pay this any time they have priority to remove the delayed ability.</summary>
    public Mana.ManaCost? UnlessPaid { get; init; }
}

/// <summary>"Choose a creature type": the source remembers it (for "creatures of that type").</summary>
/// <summary>
/// "Each player chooses a creature type. Each player returns all creature cards of a type chosen this way from their graveyard to
/// the battlefield": the choices in turn order (rule 101.4), then every matching card returns at once.
/// </summary>
public sealed record EachPlayerChoosesTypeReanimate : Effect;

public sealed record ChooseCreatureType : Effect
{
    /// <summary>"Choose Human, Merfolk, or Goblin": only these (null: any creature type).</summary>
    public IReadOnlyList<string>? Options { get; init; }

    /// <summary>"Secretly choose": the opponents don't see the choice until it's revealed.</summary>
    public bool Secret { get; init; }
}

/// <summary>"Reveal the creature type you chose": the secretly chosen type is shown to everyone.</summary>
public sealed record RevealChosenType : Effect;

/// <summary>Reveal the top N cards, put a random matching one into <paramref name="To"/>, the rest on the bottom in a random order.</summary>
public sealed record RevealTopPutRandom(int Count, ObjectFilter Filter, State.Zone To) : Effect;

/// <summary>Search your hand and/or library for a matching card and put it into <paramref name="To"/>; shuffle.</summary>
public sealed record SearchHandOrLibrary(ObjectFilter Filter, State.Zone To) : Effect
{
    /// <summary>"Search your graveyard, hand, and/or library."</summary>
    public bool AlsoGraveyard { get; init; }

    /// <summary>"Put it onto the battlefield attached to this creature": only Auras that can enchant it (and Equipment) are offered.</summary>
    public Subject? AttachTo { get; init; }
}

/// <summary>Add mana in any combination of colors, spendable only on spells matching <paramref name="OnlyFor"/>.</summary>
public sealed record AddManaInAnyCombination(Quantity Count, ObjectFilter? OnlyFor, bool KeepThisTurn = false) : Effect
{
    /// <summary>"In any combination of {U} and/or {R}": the types each mana can be (every color when null).</summary>
    public IReadOnlyList<Mana.ManaType>? Types { get; init; }

    /// <summary>The restricted mana can also pay for activated abilities of matching sources ("or activate abilities of Dragons").</summary>
    public bool AbilitiesToo { get; init; }
}

/// <summary>"You may behold a [filter]" (choose one you control or reveal one from your hand); if you do, <paramref name="Effects"/>.</summary>
public sealed record Behold(ObjectFilter Filter, IReadOnlyList<Effect> Effects) : Effect;

/// <summary>"You may cast a [filter] spell from your graveyard"; an instant or sorcery cast this way is exiled instead of going to the graveyard.</summary>
/// <summary>Cipher's granted trigger: "you may cast a copy of the encoded card without paying its mana cost" (that card, while it stays in exile).</summary>
/// <summary>The trigger of <see cref="ManaRider.MayExileSmallInstantOrSorceryWithSource"/>: that spell may be exiled with the source as it resolves.</summary>
public sealed record MayExileTriggeredSpellWithSource : Effect
{
    /// <summary>"Exile it instead of putting it into a graveyard as it resolves": nobody chooses.</summary>
    public bool Mandatory { get; init; }
}

public sealed record CastEncodedCopy(Core.CardId Card, int Version) : Effect;

public sealed record CastFromGraveyardNow(ObjectFilter Filter) : Effect
{
    /// <summary>Whose graveyard (default: yours); "that player's graveyard".</summary>
    public Subject? Of { get; init; }

    /// <summary>"Without paying its mana cost"; with <see cref="MaxManaValue"/>: "with mana value X or less".</summary>
    public bool Free { get; init; }
    public Quantity? MaxManaValue { get; init; }

    /// <summary>The card is the target at this index rather than a card chosen now.</summary>
    public Subject? Card { get; init; }

    /// <summary>"Mana of any type can be spent to cast that spell."</summary>
    public bool AnyMana { get; init; }

    /// <summary>Only among cards milled by this effect ("from among them").</summary>
    public bool FromMilled { get; init; }

    /// <summary>"For each player, you may cast a card that player milled this way": one cast among each owner's cards.</summary>
    public bool PerPlayer { get; init; }

    /// <summary>With <see cref="FromExile"/>: "if that spell would be put into your graveyard, exile it instead".</summary>
    public bool ExileInstead { get; init; }

    /// <summary>From among cards you own in exile ("cast a spell from among cards you own in exile with …"); it goes where it would.</summary>
    public bool FromExile { get; init; }

    /// <summary>The spell goes wherever it would (no "if it would be put into a graveyard, exile it instead").</summary>
    public bool NoExile { get; init; }

    /// <summary>"From your graveyard and/or hand": cards in the hand may be cast too.</summary>
    public bool AlsoFromHand { get; init; }

    /// <summary>"Up to two … spells": how many may be cast, one after another.</summary>
    public int Count { get; init; } = 1;

    /// <summary>"With total mana value 6 or less": the spells cast this way add up to this at most.</summary>
    public int? TotalManaValueAtMost { get; init; }
}

/// <summary>Prevent all damage the subject would deal, for as long as the source remains on the battlefield.</summary>
public sealed record PreventDamageBy(Subject What) : Effect;

/// <summary>The subject permanents phase out (rule 702.26): treated as though they don't exist until their controller's next untap step.</summary>
public sealed record PhaseOut(Subject What) : Effect
{
    /// <summary>"Phase out until this [permanent] leaves the battlefield": they don't phase in during untap steps, but when it leaves.</summary>
    public bool UntilSourceLeaves { get; init; }

    /// <summary>With <see cref="UntilSourceLeaves"/>: "Tap that creature as it phases in this way" (only the permanent named, not what phased out with it).</summary>
    public bool TapAsItPhasesIn { get; init; }
}

/// <summary>"The Ring tempts you" (rule 701.52): the Ring gains its next ability and you choose your Ring-bearer.</summary>
public sealed record RingTemptsYou : Effect;

/// <summary>"You gain protection from everything until your next turn."</summary>
public sealed record PlayerProtection : Effect;

/// <summary>Cascade (rule 702.85) for a spell of the given mana value (the trigger amount).</summary>
public sealed record CascadeEffect : Effect;

/// <summary>
/// Ripple N as it resolves (rule 702.60a): you may reveal the top N cards of your library, cast any of them with the same name as the
/// spell without paying their mana costs, and put the rest on the bottom of your library in any order.
/// </summary>
public sealed record RippleEffect(int Count) : Effect;

/// <summary>"You may cast a [filter] spell with mana value [max] or less from your hand without paying its mana cost."</summary>
public sealed record CastFromHandFree(ObjectFilter Filter, Quantity MaxManaValue) : Effect
{
    /// <summary>"A spell with mana value equal to …": exactly that, not at most.</summary>
    public bool Exactly { get; init; }

    /// <summary>"A spell with lesser mana value that shares a card type with it": compared with the triggering spell.</summary>
    public bool LesserSharingTypeWithTriggered { get; init; }

    /// <summary>"A spell that shares a card type with it": compared with the first target (a spell this one countered), any mana value.</summary>
    public bool SharingTypeWithTarget { get; init; }

    /// <summary>"You may cast any number of spells from your hand without paying their mana costs": one at a time until the player stops.</summary>
    public bool AnyNumber { get; init; }
}

/// <summary>"Put any number of [filter] cards from your hand onto the battlefield."</summary>
public sealed record PutFromHand(ObjectFilter Filter) : Effect
{
    /// <summary>"… onto the battlefield attached to it": only cards that can be attached to that permanent, which has to be there.</summary>
    public Subject? AttachTo { get; init; }

    /// <summary>"Put … onto the battlefield face down. They're 5/5 artifact creatures": what the face-down permanents are; null: face up.</summary>
    public Cards.CardDefinition? FaceDownAs { get; init; }

    /// <summary>"Tapped and attacking that opponent": attacking the player the source attacks (the trigger's attacker), not a chosen one.</summary>
    public bool AttackingSameDefender { get; init; }

    /// <summary>"Target opponent may put a creature card from their hand onto the battlefield": that player chooses, from their own hand (null: you).</summary>
    public Subject? Who { get; init; }

    /// <summary>"Up to N of them" (N worked out as it resolves; null: any number, or one with <see cref="One"/>).</summary>
    public Quantity? UpTo { get; init; }

    /// <summary>"If that card is an enchantment card, it enters tapped and attacking": only cards matching this.</summary>
    public ObjectFilter? TappedAttackingIf { get; init; }

    /// <summary>"A creature card with mana value X or less", X worked out as it resolves.</summary>
    public Quantity? MaxManaValue { get; init; }

    /// <summary>At most one card ("you may put a creature card … onto the battlefield").</summary>
    public bool One { get; init; }

    /// <summary>"If you do, …": applied when a card was put onto the battlefield this way.</summary>
    public IReadOnlyList<Effect>? IfYouDo { get; init; }

    public bool Tapped { get; init; }

    /// <summary>"Tapped and attacking".</summary>
    public bool Attacking { get; init; }

    /// <summary>"From your hand or graveyard".</summary>
    public bool OrGraveyard { get; init; }

    /// <summary>"With a finality counter on it": a counter of this kind it enters with.</summary>
    public CounterKind? WithCounter { get; init; }

    /// <summary>"It enters with X additional +1/+1 counters on it if it's a creature and X charge counters if it's a Spacecraft".</summary>
    public IReadOnlyList<(CounterKind Kind, Quantity Count, ObjectFilter If)>? EnterCountersIf { get; init; }
}

/// <summary>"Choose up to N [filter], then destroy the rest."</summary>
public sealed record DestroyAllButChosen(ObjectFilter Filter, int Keep) : Effect;

/// <summary>"Put a card from your hand on the bottom of your library" (N cards).</summary>
public sealed record HandToBottom(int Count) : Effect
{
    /// <summary>The count of "put the cards in your hand on the bottom of your library in any order": all of them.</summary>
    public const int WholeHand = int.MaxValue;

    /// <summary>"Any number of cards from your hand": as many as you choose, counted as put into the library this way.</summary>
    public bool AnyNumber { get; init; }
}

/// <summary>"Reveal any number of [filter] cards in your hand": the revealed cards are found ("for each card revealed this way").</summary>
public sealed record RevealAnyNumberFromHand(ObjectFilter Filter) : Effect;

/// <summary>"Reveal a card from your hand or the top card of your library. If you reveal a [filter] card this way, put it onto the battlefield."</summary>
public sealed record RevealHandOrTopPut(ObjectFilter Filter) : Effect;

/// <summary>"Tap any number of untapped [filter] you control" (counted as tapped this way).</summary>
public sealed record TapAnyNumber(ObjectFilter Filter) : Effect
{
    /// <summary>"Tap up to one": at most this many (0: any number).</summary>
    public int Max { get; init; }
}

/// <summary>An opponent chooses: <paramref name="IfYes"/> when they agree to <paramref name="Prompt"/>, otherwise <paramref name="IfNo"/>.</summary>
public sealed record OpponentChooses(string Prompt, IReadOnlyList<Effect> IfYes, IReadOnlyList<Effect> IfNo) : Effect;

/// <summary>
/// Paradigm's delayed ability (rule 702.192a): "create a copy of this object in exile. You may cast the copy without paying its mana
/// cost." An uncast copy ceases to exist (rule 707.10a).
/// </summary>
public sealed record CastParadigmCopy(Cards.CardDefinition Spell) : Effect;

/// <summary>Epic's delayed ability (rule 702.50a): a copy of the spell as it resolved, without epic; its controller may choose new targets.</summary>
public sealed record CopyEpicSpell(State.EpicTrigger Epic) : Effect;

/// <summary>The upkeep ability of a spell exiled with delay counters (<see cref="State.DelayedSpell"/>): remove one, and with none left, put it onto the stack.</summary>
public sealed record CountDownDelayedSpell(State.DelayedSpell Delayed) : Effect;

/// <summary>
/// Exile the target card, copy it, and you may cast the copy without paying its mana cost — or, with <see cref="Cost"/>, "by paying [cost]
/// rather than paying its mana cost".
/// </summary>
/// <summary>
/// "Exile cards from the top of your library until you exile a [filter] card. That card gains [abilities]": the other cards stay exiled; the
/// found card keeps the abilities while it remains exiled (they work from exile; see <see cref="ActivatedAbility.FromExile"/>).
/// </summary>
public sealed record ExileUntilGains(ObjectFilter Filter, IReadOnlyList<AbilityDefinition> Abilities) : Effect;

/// <summary>
/// "Choose a card name that hasn't been chosen from among [the source's named cards]. Create a copy of the card with the chosen name.
/// You may cast the copy. (You still pay its costs.)": the copy is made in exile; if it isn't cast, it ceases to exist.
/// </summary>
public sealed record ChooseUnchosenNameCreateCopy : Effect;

public sealed record CastCopyOfExiled(Subject What) : Effect
{
    public Mana.ManaCost? Cost { get; init; }

    /// <summary>"You may cast the copy" paying its own mana cost (not free).</summary>
    public bool PayManaCost { get; init; }

    /// <summary>"Cast the copy if able": not a choice.</summary>
    public bool Must { get; init; }

    /// <summary>The card copied stays where it is ("copy that card"), and the copy is cast for its costs, alternative ones included, less this much.</summary>
    public bool InPlace { get; init; }
    public int CostLess { get; init; }

    /// <summary>"Copy that card X times. You may cast the copies": this many copies, each offered in turn.</summary>
    public Quantity? Times { get; init; }
}

/// <summary>
/// "Mill two cards. If two cards that share a card type were milled this way, draw a card and repeat this process" (until they don't, or the
/// library runs out).
/// </summary>
public sealed record MillTwoWhileSharingType : Effect;

/// <summary>"Target player mills two cards. If two cards that share a color were milled this way, repeat this process."</summary>
public sealed record MillTwoWhileSharingColor(Subject Who) : Effect;

/// <summary>"Until your next turn, creatures your opponents control attack each combat if able and attack a player other than you if able."</summary>
public sealed record OpponentsCreaturesMustAttackOthers : Effect;

/// <summary>"Until your next turn, each creature attacks each combat if able and attacks a player other than you if able."</summary>
public sealed record EachCreatureMustAttackOthers : Effect;

/// <summary>"Turn that creature face up" (an effect: no cost, rule 708.8).</summary>
public sealed record TurnFaceUpFree(Subject What) : Effect;

/// <summary>"Each player puts a [filter] card from their graveyard onto the battlefield" (each chooses one; they enter at the same time).</summary>
public sealed record EachPlayerReanimates(ObjectFilter Filter) : Effect;

/// <summary>"Shards you control become copies of it until the next end step" (it: a card, wherever it is).</summary>
public sealed record ShardsBecomeCopies(Subject Of) : Effect;

/// <summary>The end of a copy effect "until the next end step": the permanent has the copiable values it had before (<see cref="Previous"/>).</summary>
public sealed record RevertCopy(Cards.CardDefinition? Previous) : Effect;

/// <summary>"Choose a player with the most life or tied for most life. [Subject] can't be blocked by creatures that player controls this turn."</summary>
public sealed record UnblockableByMostLifePlayer(Subject What) : Effect;

/// <summary>Return to the battlefield (under their owners' control) the cards exiled by this object's linked ability (rule 607).</summary>
public sealed record ReturnLinkedExiled : Effect
{
    /// <summary>"Return the exiled card to the battlefield tapped".</summary>
    public bool Tapped { get; init; }

    /// <summary>"Put the exiled card into its owner's hand" instead.</summary>
    public bool ToHand { get; init; }
}

/// <summary>The cards this ability exiled become linked to the token it created (that token's "the exiled card").</summary>
public sealed record LinkExiledToCreated : Effect;

/// <summary>"Change the text of that creature by replacing all instances of one creature type with [To]": the effect's controller chooses the type (rule 612).</summary>
public sealed record ChangeCreatureTypeText(Subject What, string To) : Effect;

/// <summary>"If you do, return each other card exiled with this artifact to its owner's graveyard": only after this effect exiled a card.</summary>
public sealed record ReturnOtherExiledWithThisToGraveyard : Effect;

/// <summary>"Look at [player]'s hand. You may put a [filter] card from it onto the battlefield under your control tapped and attacking that player.
/// Return that creature to its owner's hand at the beginning of the next end step."</summary>
public sealed record PutFromHandOfAttacking(Subject Whose, ObjectFilter Filter) : Effect;

/// <summary>"The exiled card's owner creates an X/X … token, where X is the mana value of the exiled card" (a card still exiled with this, rule 607).</summary>
public sealed record LinkedExiledOwnerCreatesToken(Cards.CardDefinition Token) : Effect;

/// <summary>"[Filter] creatures can't block this turn" (a rules effect: creatures that come later are affected too, rule 611.2c).</summary>
public sealed record CantBlockThisTurn(ObjectFilter Filter) : Effect
{
    /// <summary>"Other creatures": every one but the target.</summary>
    public bool OtherThanTarget { get; init; }

    /// <summary>"Creatures that player controls": the target creature's controller.</summary>
    public bool ControlledByTargetController { get; init; }

    /// <summary>"Creatures controlled by that player or by that planeswalker's controller": the players settled as it happens.</summary>
    public Subject? ControlledBy { get; init; }
}

/// <summary>"Target creature attacks this turn if able": in the first combat this turn in which it's able to.</summary>
public sealed record AttacksThisTurnIfAble(Subject What) : Effect;

/// <summary>"[Player] becomes the monarch" (rule 724): <paramref name="Who"/> is "you", a target player or the controller of the object a trigger was about.</summary>
public sealed record BecomeMonarch(Subject Who) : Effect;

/// <summary>"You can't become the monarch this turn".</summary>
public sealed record CantBecomeMonarchThisTurn(Subject Who) : Effect;

/// <summary>"Exile [it] until an opponent becomes the monarch": the card returns under its owner's control when an opponent of this ability's controller does.</summary>
public sealed record ExileUntilOpponentIsMonarch(Subject What) : Effect;

/// <summary>"[Player] may pay {X}. If they don't, [effects]": X is worked out as the effect happens (the player's hand size …).</summary>
public sealed record PlayerMayPay(Subject Who, Quantity Generic, IReadOnlyList<Effect> IfNot) : Effect;

/// <summary>
/// "Prevent all [combat] damage that would be dealt this turn [by target creature / by matching sources / to you]".
/// </summary>
public sealed record PreventDamageThisTurn(bool CombatOnly, Subject? DealtBy = null, ObjectFilter? Sources = null, bool ToYou = false) : Effect
{
    /// <summary>With <see cref="DealtBy"/>: "the next time [it] would deal damage this turn, prevent that damage".</summary>
    public bool NextTime { get; init; }

    /// <summary>With <see cref="Sources"/>: only those this player controls as the damage would be dealt.</summary>
    public Subject? SourcesControlledBy { get; init; }

    /// <summary>"Prevent all damage that would be dealt to [artifact creatures] this turn": judged as the damage would be dealt.</summary>
    public ObjectFilter? ToMatching { get; init; }

    /// <summary>"Prevent the next N damage that would be dealt to [it] this turn" (with <see cref="To"/>; the target may be a player).</summary>
    public Quantity? Next { get; init; }

    /// <summary>"For each 1 damage prevented this way, …" (any damage the shield prevents; the amount is that damage).</summary>
    public IReadOnlyList<Effect>? WhenPrevented { get; init; }

    /// <summary>"Until your next turn, prevent all damage that would be dealt to you".</summary>
    public bool UntilYourNextTurn { get; init; }

    /// <summary>"… and creatures you control": also damage to creatures the controller controls when it would be dealt (later ones too).</summary>
    public bool ToYourCreatures { get; init; }

    /// <summary>"… and planeswalkers you control".</summary>
    public bool ToYourPlaneswalkers { get; init; }

    /// <summary>"… and permanents you control".</summary>
    public bool ToYourPermanents { get; init; }

    /// <summary>"By creatures other than target creature": the first target's damage isn't prevented.</summary>
    public bool ExceptTarget { get; init; }

    /// <summary>"That would be dealt to players".</summary>
    public bool ToPlayersOnly { get; init; }

    /// <summary>"By sources you don't control".</summary>
    public bool SourcesNotYours { get; init; }

    /// <summary>With <see cref="WhenPrevented"/>: "If damage … is prevented this way, [effects]" happen right after that damage event, not as a trigger.</summary>
    public bool Immediately { get; init; }

    /// <summary>"Prevent all damage that would be dealt to [it] this turn": only damage to these objects (each as the object it is now).</summary>
    public Subject? To { get; init; }

    /// <summary>
    /// With <see cref="To"/>: "If damage would be dealt to that creature this turn, prevent that damage and put that many +1/+1 counters on it" (a prevention
    /// that is a replacement effect: the counters are put as the damage is prevented).
    /// </summary>
    public bool CountersInstead { get; init; }

    /// <summary>Only damage dealt by sources an opponent of the effect's controller controls ("by sources your opponents control").</summary>
    public bool SourcesOfOpponents { get; init; }

    /// <summary>"Prevent all damage a source of your choice would deal …": the source is chosen as this resolves.</summary>
    public bool FromChosenSource { get; init; }

    /// <summary>
    /// "Whenever damage from a creature is prevented this way, [effects]": a delayed triggered ability for the rest of the turn, about the creature that
    /// would have dealt the damage ("triggered").
    /// </summary>
    public IReadOnlyList<Effect>? WhenCreatureDamagePrevented { get; init; }

    /// <summary>The rules text of <see cref="WhenCreatureDamagePrevented"/>.</summary>
    public string? WhenPreventedText { get; init; }
}

/// <summary>
/// "[Creature] attacks [this planeswalker] during its controller's next turn if able": a requirement (rule 508.1d) for that
/// creature during the next turn of the player who controls it now, obeyed only by attacking this planeswalker.
/// </summary>
public sealed record AttacksSourceNextTurn(Subject What) : Effect;

/// <summary>"If a source you control would deal damage this turn to an opponent or a permanent an opponent controls, it deals triple that damage instead."</summary>
public sealed record TripleDamageThisTurn : Effect;

/// <summary>"If any source you control would deal damage to a permanent or player this turn, it deals double that damage to that permanent or player instead."</summary>
public sealed record DoubleDamageOfYourSourcesThisTurn : Effect;

/// <summary>Fateful hour: "you can't lose life this turn, you can't lose the game this turn, and your opponents can't win the game this turn".</summary>
public sealed record CantLoseThisTurn : Effect;

/// <summary>"Each player gains control of all [filter] they own."</summary>
public sealed record OwnersGainControl(ObjectFilter Filter) : Effect;

/// <summary>What players vote for (rule 701.38).</summary>
public enum VoteFor { Options, Player, Creature, Permanent, AnotherPlayer, CardInYourGraveyard }

/// <summary>
/// "Each opponent secretly chooses silence or snitch, then the choices are revealed" (not a vote): the choices are kept like votes, by option index,
/// for <see cref="AllChose"/> and <see cref="PlayerChose"/>.
/// </summary>
/// <summary>"All damage that would be dealt this turn to you and permanents you control is dealt to the chosen permanent instead (if it's still on the battlefield)."</summary>
public sealed record DamageToYouGoesTo(Subject What) : Effect;

public sealed record SecretlyChoose(Subject Who, IReadOnlyList<string> Options) : Effect;

/// <summary>
/// "Starting with you, each player votes for …" (rule 701.38); secret council votes are made secretly, then revealed. The votes
/// are kept for the effects after it (conditions and quantities about votes) and trigger "whenever players finish voting".
/// </summary>
public sealed record Vote(IReadOnlyList<string> Options, bool Secret = false, VoteFor For = VoteFor.Options, ObjectFilter? CreatureFilter = null) : Effect;

/// <summary>"Each player [who …] [does something]": the effects are carried out by each such player in turn order, as "you".</summary>
public sealed record ForEachPlayer(Subject Who, Condition? If, IReadOnlyList<Effect> Effects) : Effect;

/// <summary>"For each [thing], [do this]": the effects are carried out that many times, one after another.</summary>
public sealed record Repeat(Quantity Times, IReadOnlyList<Effect> Effects) : Effect
{
    /// <summary>"Then repeat this process": each time starts afresh (what was chosen or exiled before isn't "them" again).</summary>
    public bool Fresh { get; init; }
}

/// <summary>"[It] becomes renowned" (renown, rule 702.112).</summary>
public sealed record BecomeRenowned(Subject What) : Effect;

/// <summary>
/// "[It] becomes prepared" (<paramref name="Prepared"/>) or "becomes unprepared". Only a creature with a prepare spell can become prepared, and
/// one already prepared can't become prepared again; unpreparing makes the copy of its prepare spell in exile cease to exist.
/// </summary>
public sealed record BecomePrepared(Subject What, bool Prepared = true) : Effect;

/// <summary>
/// "Empower Jace N": put N loyalty counters on a Jace planeswalker token you control (you choose one if you control several; never a nontoken
/// Jace). If you don't control one, first create a blue Jace planeswalker token with 0 loyalty, "[−1]: Surveil 1" and "[−3]: Draw a card."
/// </summary>
public sealed record EmpowerJace(Quantity Amount) : Effect;

/// <summary>
/// "Until end of turn, you may activate loyalty abilities of [subtype] planeswalkers you control on any player's turn any time you could
/// cast an instant" (still one loyalty ability per planeswalker each turn).
/// </summary>
public sealed record LoyaltyAbilitiesAtInstantSpeed(string Subtype) : Effect;

/// <summary>"Remove up to N counters from [it]": the controller chooses how many of each kind, N at most in all.</summary>
public sealed record RemoveUpToCounters(int Max, Subject From) : Effect
{
    /// <summary>"Remove up to X counters": the most, worked out on resolution (instead of <see cref="Max"/>).</summary>
    public Quantity? MaxFrom { get; init; }

    /// <summary>Only counters of this kind ("up to three stun counters").</summary>
    public CounterKind? Kind { get; init; }

    /// <summary>"Remove X counters" (not "up to"): as many as there are, X at most; only their kinds are chosen.</summary>
    public bool Exactly { get; init; }

    /// <summary>"From among all permanents": N at most in all, not on each.</summary>
    public bool Among { get; init; }
}

/// <summary>"The next spell you cast this turn can't be countered."</summary>
public sealed record NextSpellUncounterable : Effect;

/// <summary>"The next noncreature spell you cast this turn has affinity for artifacts."</summary>
public sealed record NextNoncreatureSpellAffinity : Effect;

/// <summary>
/// "Each player sacrifices all other creatures they control. Then each player returns all creature cards from their graveyard that weren't
/// put there this way to the battlefield": <paramref name="Filter"/> is what is sacrificed and returned.
/// </summary>
public sealed record SacrificeOthersReturnTheRest(ObjectFilter Filter) : Effect;

/// <summary>"Rather than pay the mana cost of the next spell you cast this turn, you may pay life equal to that spell's mana value."</summary>
public sealed record NextSpellMayPayLife : Effect;

/// <summary>"The next spell you cast this turn of the chosen type can be cast without paying its mana cost": the source's chosen card type.</summary>
public sealed record NextSpellOfChosenTypeFree : Effect;

/// <summary>"The next red or green creature spell you cast this turn can be cast without paying its mana cost."</summary>
public sealed record NextSpellFree(ObjectFilter Filter) : Effect;

/// <summary>"The next spell of the chosen type you cast this turn can be cast as though it had flash" (the source's chosen creature type).</summary>
public sealed record NextSpellOfChosenTypeFlash : Effect;

/// <summary>"Until end of turn, each [filter] card in your graveyard gains 'Escape—[cost], Exile [N] other cards from your graveyard.'"</summary>
public sealed record GrantEscapeThisTurn(ObjectFilter Filter, Mana.ManaCost Cost, int Exile) : Effect;

/// <summary>"Spells you cast this turn that are black and/or red cost {X} less to cast, where X is ...": X is fixed as this resolves.</summary>
public sealed record SpellsCostLessThisTurn(ObjectFilter Filter, Quantity Amount, bool Next = false) : Effect
{
    /// <summary>"Until your next turn, … spells you cast cost {1} less to cast."</summary>
    public bool UntilYourNextTurn { get; init; }
}

/// <summary>"If you do, repeat this process": the resolving ability's effects happen again from the start.</summary>
public sealed record RepeatProcess : Effect;

/// <summary>"Look at the top card of target player's library. You may put that card on the bottom of that player's library."</summary>
public sealed record LookAtTopMayBottom(Subject Who) : Effect
{
    /// <summary>"Look at the top three cards of your library. You may put those cards on the bottom of your library in any order": all of them or none, ordered by the looker.</summary>
    public int Count { get; init; } = 1;

    /// <summary>"If you do, …" (e.g. return this spell to its owner's hand).</summary>
    public IReadOnlyList<Effect>? IfYouDo { get; init; }

    /// <summary>"Otherwise, …" (e.g. draw three cards).</summary>
    public IReadOnlyList<Effect>? Otherwise { get; init; }
}

/// <summary>"Exile all cards from target player's library."</summary>
public sealed record ExileLibrary(Subject Who) : Effect;

/// <summary>
/// "Remove all attacking creatures from combat and untap them. After this phase, there is an additional combat phase. Each of those
/// creatures attacks that combat if able. They can't attack you or planeswalkers you control that combat."
/// </summary>
public sealed record AttackersAttackAgainNotYou : Effect;

/// <summary>
/// "Reveal the top X cards of your library. You may cast a spell with mana value X or less from among cards revealed this way without
/// paying its mana cost. Put the rest on the bottom of your library in a random order." The filter picks what may be cast.
/// </summary>
public sealed record RevealTopCastOneFree(Quantity Count, ObjectFilter Filter) : Effect
{
    /// <summary>"With mana value less than or equal to [quantity]" (e.g. its power).</summary>
    public Quantity? MaxManaValue { get; init; }

    /// <summary>"Look at" rather than "reveal": the cards aren't shown to the other players (the one cast is seen as it's cast).</summary>
    public bool Look { get; init; }
}

/// <summary>"Return that creature to its owner's hand at end of combat" (a delayed triggered ability, rule 603.7).</summary>
public sealed record ReturnToHandAtEndOfCombat(Subject What) : Effect;

/// <summary>"Each player draws cards equal to the amount of damage dealt to [this] this turn by sources they controlled."</summary>
public sealed record EachDrawsDamageDealtToSource : Effect;

/// <summary>
/// "If that creature dies this way, its controller creates two tokens that are copies of that creature, except their power is half that
/// creature's power and their toughness is half that creature's toughness. Round up each time." (as it last existed, rule 608.2h)
/// </summary>
public sealed record CopiesOfDestroyedHalved(int Count) : Effect;

/// <summary>"That player shuffles their hand into their library."</summary>
/// <summary>
/// "You and defending player each discard a card or sacrifice a permanent": each of those players chooses one (in APNAP order, rule
/// 101.4), then all of it happens at once; the cards that reach a graveyard are this way's results.
/// </summary>
public sealed record DiscardOrSacrifice(IReadOnlyList<Subject> Who) : Effect;

/// <summary>"That spell gains sunburst": the spell (on the stack) enters with sunburst counters as if it had the keyword.</summary>
public sealed record GainSunburst(Subject What) : Effect;

/// <summary>"You control [player] during that player's next turn" (rule 722).</summary>
public sealed record ControlPlayerNextTurn(Subject Player) : Effect
{
    /// <summary>"During their next combat phase" instead of their whole next turn.</summary>
    public bool CombatPhaseOnly { get; init; }

    /// <summary>"After that turn, that player takes an extra turn."</summary>
    public bool ThenExtraTurn { get; init; }
}

/// <summary>"Switch [its] power and toughness until end of turn" (layer 7d).</summary>
public sealed record SwitchPowerToughness(Subject What) : Effect;

/// <summary>"[Players] shuffle their hand (and graveyard) into their library"; with <see cref="DrawThatMany"/>, "then draws that many cards" (each player the number of cards from their own hand).</summary>
public sealed record ShuffleHandIntoLibrary(Subject Who, bool WithGraveyard = false) : Effect
{
    public bool DrawThatMany { get; init; }
}

/// <summary>"Creature spells you cast this turn can't be countered."</summary>
public sealed record CreatureSpellsUncounterableThisTurn : Effect;

/// <summary>"The 'legend rule' doesn't apply to permanents you control this turn."</summary>
public sealed record NoLegendRuleThisTurn : Effect;

/// <summary>"Creatures [that player] controls can't attack [Jaces] you control this turn."</summary>
public sealed record CantAttackYourPlaneswalkersThisTurn(Subject Who, string Subtype) : Effect;

/// <summary>"Until that player's next turn, they gain protection from everything and their life total can't change."</summary>
public sealed record ProtectionAndLifeLockUntilTheirTurn(Subject Who) : Effect;

/// <summary>"Until end of turn, your life total can't change."</summary>
public sealed record LifeCantChangeThisTurn(Subject Who) : Effect;

/// <summary>
/// "This turn, that player can't cast spells or activate abilities and plays with their hand revealed. You may play lands and cast spells
/// from that player's hand this turn."
/// </summary>
public sealed record LockPlayerAndPlayFromTheirHandThisTurn(Subject Who) : Effect;

/// <summary>"Until end of turn, whenever you tap a Mountain for mana, add an additional {R}."</summary>
public sealed record MountainsAddExtraRedThisTurn : Effect;

/// <summary>
/// "You may reveal exactly two cards you own with different names from outside the game. An opponent chooses one of them. You put that card into
/// your hand."
/// </summary>
public sealed record RevealTwoFromOutsideOpponentChooses : Effect;

/// <summary>
/// "Reveal the cards in your library. An opponent chooses from among them a [creature card], a [land card], and a [noncreature, nonland
/// card]. You put the chosen cards into your hand": one card for each filter that any of them matches. The library isn't shuffled by this.
/// </summary>
public sealed record RevealLibraryOpponentChooses(IReadOnlyList<ObjectFilter> Filters) : Effect;

/// <summary>"You may put a card you own from outside the game into your hand."</summary>
public sealed record OutsideCardToHand : Effect
{
    /// <summary>"… on top of your library" instead of into the hand.</summary>
    public bool ToLibraryTop { get; init; }

    /// <summary>"You may reveal a card you own named X from outside the game": only matching cards, revealed; null: any card.</summary>
    public ObjectFilter? Filter { get; init; }
}

/// <summary>
/// "Each opponent exiles cards from the top of their library until they exile a nonland card": every card exiled this way is
/// exiled with the source ("a card exiled with [this]").
/// </summary>
public sealed record ExileUntilLinked(ObjectFilter Filter, Subject Who) : Effect;

/// <summary>"You may cast a card exiled with [this] without paying its mana cost": one card, chosen among the castable ones.</summary>
public sealed record CastOneExiledWithSourceFree : Effect
{
    /// <summary>"A Hero or noncreature spell from among cards exiled with [this]": only cards matching this.</summary>
    public ObjectFilter? Filter { get; init; }

    /// <summary>"If the player does [exile it], they may cast a spell from among other cards exiled with [this]": only when this effect's exile happened, and not those cards.</summary>
    public bool OtherThanExiledThisWay { get; init; }
}

/// <summary>"Until end of turn, [it] becomes the color of your choice and gains hexproof from that color": the source's chosen color.</summary>
public sealed record BecomeChosenColorWithHexproof(Subject What) : Effect;

/// <summary>
/// "Return a creature card exiled with [this] to the battlefield under your control. Return each other card exiled with [this] to its
/// owner's hand."
/// </summary>
public sealed record ReturnLinkedCreatureRestToHand : Effect;

/// <summary>"Return target creature card and all other cards with the same name as that card from your graveyard to the battlefield tapped."</summary>
public sealed record ReanimateWithSameName(Subject What, bool Tapped) : Effect
{
    /// <summary>"… from your graveyard to your hand" instead of to the battlefield.</summary>
    public bool ToHand { get; init; }
}

/// <summary>
/// "Search your library and/or outside the game for exactly four [filter] cards you own with different names, then reveal those
/// cards. An opponent chooses two of them. Put the chosen cards into your hand and shuffle the rest into your library."
/// </summary>
public sealed record SearchLibraryAndOutsideOpponentChooses(ObjectFilter Filter, int Count, int Chosen) : Effect;

/// <summary>
/// "You may reveal an artifact card you own from outside the game or choose a face-up artifact card you own in exile. Put that card
/// into your hand." (the filter picks the cards)
/// </summary>
public sealed record FromOutsideOrExileToHand(ObjectFilter Filter) : Effect
{
    /// <summary>"You may reveal a card you own from outside the game": cards in exile aren't offered.</summary>
    public bool OutsideOnly { get; init; }
}

/// <summary>"You may pay any amount of life. If you do, [effects]" ("X" in the effects is the life paid).</summary>
public sealed record PayAnyLife(IReadOnlyList<Effect> Effects) : Effect;

/// <summary>
/// "Copy those cards [exiled this way]. You may cast any number of spells with total mana value N or less from among the copies without paying
/// their mana costs" (copies not cast cease to exist).
/// </summary>
public sealed record CastCopiesOfExiledFree(int MaxTotalManaValue) : Effect
{
    /// <summary>"Copy each card exiled with this enchantment. You may cast any number of the copies": the cards linked to the source, with no mana value limit.</summary>
    public bool ExiledWithSource { get; init; }

    /// <summary>"Copy those exiled cards" (exiled to pay the ability's cost) instead.</summary>
    public bool ExiledForCost { get; init; }

    /// <summary>"You may cast up to three of the copies": at most this many.</summary>
    public int MaxCount { get; init; } = int.MaxValue;
}

/// <summary>"[Target land] gains '{T}: Add {C}{C}' until this card is cast from exile. You may cast this card for as long as it remains exiled."</summary>
public sealed record GrantManaUntilCastFromExile(Subject What, IReadOnlyList<Mana.ManaType> Types, int Amount) : Effect;

/// <summary>"Put [matching cards] you put into your graveyard this way (surveil) into your hand" (with mana value at most <see cref="MaxManaValue"/>).</summary>
public sealed record SurveilledToHand(ObjectFilter Filter, Quantity? MaxManaValue) : Effect;

/// <summary>"Exile the top card of your library. You may cast that card. If you don't, [<paramref name="IfNot"/>]" (paying its costs, while this resolves).</summary>
public sealed record ExileTopMayCast(IReadOnlyList<Effect> IfNot) : Effect;

/// <summary>"Its owner may put it on top of their library. If they do, [<paramref name="IfTop"/>]. If they didn't, they put it on the bottom."</summary>
public sealed record OwnerMayPutOnTop(Subject What, IReadOnlyList<Effect> IfTop) : Effect;

/// <summary>
/// "Transform [it]" (rule 701.27): a double-faced permanent turns over to its other face and stays the same object. Anything
/// else is unaffected (701.27c), as is a face that would be an instant or sorcery (701.27d); an ability of the permanent
/// transforms it only if it hasn't transformed since the ability was put on the stack (or a delayed one was created, 701.27f).
/// </summary>
public sealed record Transform(Subject What) : Effect;

/// <summary>"[It] gains protection from each of your opponents until end of turn".</summary>
public sealed record ProtectionFromOpponents(Subject What) : Effect
{
    /// <summary>For as long as it is that object, not until end of turn ("becomes … with protection from each of your opponents").</summary>
    public bool Permanent { get; init; }
}

/// <summary>"Look at the top card of each opponent's library and exile those cards face down" (linked to this permanent; its controller may look at them).</summary>
public sealed record ExileTopFaceDown(Subject Whose) : Effect
{
    /// <summary>"Look at the top card of your library. You may exile it face down": the player chooses after looking.</summary>
    public bool Optional { get; init; }

    /// <summary>"Exile the top card of your library face down" with no look: nobody sees the card.</summary>
    public bool Unseen { get; init; }
}

/// <summary>"Until end of turn, you may play a card exiled with [this] without paying its mana cost" (one of them).</summary>
public sealed record PlayOneExiledWithThisFree : Effect
{
    /// <summary>"Until end of turn, you may play a card exiled with [this]": paying its costs as usual.</summary>
    public bool Paying { get; init; }

    /// <summary>"You may cast a spell from among cards exiled with [this]": not play a land.</summary>
    public bool CastOnly { get; init; }
}

/// <summary>"Put those counters on [this]": the counters the object a trigger is about had as it left the battlefield.</summary>
public sealed record TakeCountersOfTriggered : Effect
{
    /// <summary>The permanent the counters go on instead of the source ("put those counters on target permanent you control").</summary>
    public Subject? Onto { get; init; }
}

/// <summary>"Move all counters from [this] onto [target]".</summary>
public sealed record MoveAllCounters(Subject From, Subject To) : Effect
{
    /// <summary>"Move all +1/+1 counters": only this kind.</summary>
    public CounterKind? Kind { get; init; }
}

/// <summary>
/// "Starting with you, each player may pay any amount of life. Repeat this process until no one pays life." Then <see cref="Each"/>
/// for each player, in turn order, as that player with X the total life they paid ("creates a 1/1 Rat for each 1 life they paid").
/// </summary>
public sealed record PayLifeRounds(IReadOnlyList<Effect> Each) : Effect;

/// <summary>"Move a +1/+1 counter from this permanent onto that creature" (rule 122.5: only as many as the first has).</summary>
public sealed record MoveCounters(int Count, CounterKind Kind, Subject From, Subject To) : Effect;

/// <summary>"You may return another permanent you control that shares a permanent type with it to its owner's hand."</summary>
public sealed record MayBounceAnotherSharingType : Effect;

/// <summary>"Copy that ability. You may choose new targets for the copy." (the ability a trigger is about, by stack object)</summary>
public sealed record CopyTriggeredAbility : Effect;

/// <summary>"You may copy that ability. You may choose new targets for the copy." (the triggered ability the trigger's creature's attack caused, while it's on the stack)</summary>
public sealed record CopyCausedAbility : Effect;

/// <summary>"Each player exiles all [filter] cards from their graveyard, then sacrifices all [filter] permanents they control, then puts all cards they exiled this way onto the battlefield."</summary>
public sealed record SwapGraveyardAndBattlefield(ObjectFilter Filter) : Effect;

/// <summary>Tempting offer (search): you search for a [filter] card onto the battlefield; each opponent may too; you search again for each who did.</summary>
public sealed record TemptingOfferSearch(ObjectFilter Filter) : Effect;

/// <summary>Parley: each player reveals the top card of their library (the count of nonland cards revealed is "nonlandRevealed").</summary>
public sealed record Parley : Effect;

/// <summary>
/// Tempting offer: you do the effects, then each opponent may do them; for each opponent who does, you do them again. Opponents
/// decide in turn order before any of them acts (rule 101.4).
/// </summary>
public sealed record TemptingOffer(string Prompt, IReadOnlyList<Effect> Effects) : Effect;

/// <summary>"For each [filter] you control, create a token that's a copy of that permanent."</summary>
public sealed record CopyEachYouControl(ObjectFilter Filter) : Effect
{
    /// <summary>Whose permanents ("each creature target player controls"); the controller's by default.</summary>
    public Subject? Of { get; init; }

    /// <summary>"Except it isn't legendary".</summary>
    public bool NotLegendary { get; init; }
}

/// <summary>"Each opponent exiles a creature with the greatest power among creatures that player controls"; then, if the condition holds, the source deals each opponent damage equal to the power of the creature they exiled.</summary>
public sealed record OpponentsExileGreatestPower(Condition? DamageIf) : Effect;

/// <summary>"Each opponent reveals the top card of their library. If any of those cards shares a card type with that spell, copy that spell … and each opponent draws a card. Otherwise, you draw a card."</summary>
public sealed record CopyIfOpponentsTopSharesType : Effect;

/// <summary>"Exile that card with N time counters on it instead of putting it into your graveyard as it resolves. Then if the exiled card doesn't have suspend, it gains suspend."</summary>
public sealed record SuspendWhenResolves(int TimeCounters) : Effect;

/// <summary>Suspend's upkeep ability: remove a time counter from this suspended card; when the last is removed, it may be played free.</summary>
public sealed record SuspendTick : Effect;

/// <summary>Suspend: "you may play it without paying its mana cost if able" (a creature spell cast this way gains haste).</summary>
public sealed record PlaySuspendedFree : Effect;

/// <summary>"Destroy all creatures with power greater than target creature's power."</summary>
public sealed record DestroyPowerAbove(Subject What) : Effect;

/// <summary>"Exile a [filter] card from your graveyard" (chosen as this happens): it is "the exiled card" for the effects after it.</summary>
public sealed record ExileChosenFromGraveyard(ObjectFilter Filter) : Effect
{
    /// <summary>"For each 1 damage prevented this way, exile a card from your graveyard": that many, or as many as there are.</summary>
    public Quantity? CountFrom { get; init; }

    /// <summary>"You may exile one or more [filter] cards from your graveyard": any number, none included.</summary>
    public bool AnyNumber { get; init; }

    /// <summary>"Then you may exile a card from a graveyard": any graveyard, and none at all may be chosen.</summary>
    public bool UpToOneFromAnyGraveyard { get; init; }

    /// <summary>"You may exile a card from your graveyard": one from your own graveyard, or none.</summary>
    public bool UpToOne { get; init; }

    /// <summary>The cards are exiled with the source ("each creature card you own exiled with it").</summary>
    public bool Linked { get; init; }

    /// <summary>"Exiles two cards from their graveyard": that many at once (all of them if fewer).</summary>
    public int Count { get; init; } = 1;

    /// <summary>"Exile a card from a graveyard": exactly one, from any graveyard (if there is one).</summary>
    public bool OneFromAnyGraveyard { get; init; }
}

/// <summary>"Return all [filter] cards from your graveyard to your hand."</summary>
public sealed record ReturnAllFromGraveyardToHand(ObjectFilter Filter) : Effect
{
    /// <summary>"… to the battlefield" instead, under the control of the effect's controller, all at once.</summary>
    public bool ToBattlefield { get; init; }

    /// <summary>"Each player returns all [filter] cards from their graveyard to their hand"; null: you.</summary>
    public Subject? Who { get; init; }
}

/// <summary>"Choose an opponent": the chosen player is "that player" for the effects after it.</summary>
public sealed record ChooseAnOpponent : Effect
{
    /// <summary>"Choose an opponent at random."</summary>
    public bool AtRandom { get; init; }

    /// <summary>"Secretly choose an opponent": the choice isn't shown to the other players (until revealed).</summary>
    public bool Secret { get; init; }
}

/// <summary>"[Chooser] chooses a [filter]": the chosen objects are "the chosen [objects]" for the effects after it.</summary>
public sealed record ChooseObjects(Subject Chooser, ObjectFilter Filter, bool Optional = false) : Effect
{
    /// <summary>"For each opponent, choose [a permanent] that player controls": one choice for each opponent, among what they control.</summary>
    public bool PerOpponent { get; init; }

    /// <summary>"For each player, choose a creature … that player controls": one choice for each player, you included.</summary>
    public bool PerPlayer { get; init; }

    /// <summary>How many each chooser chooses ("each of up to two Soldiers you control": 2 with <see cref="Optional"/>).</summary>
    public int Count { get; init; } = 1;

    /// <summary>Choose among these only ("put a stun counter on one of them": the targets).</summary>
    public Subject? Among { get; init; }

    /// <summary>"Choose an exiled card used to craft this artifact at random": the game chooses, not a player.</summary>
    public bool AtRandom { get; init; }
}

/// <summary>"Return target nonland permanent and each other nonland permanent with the same mana value as that permanent to their owners' hands."</summary>
public sealed record BounceSameManaValue(Subject What) : Effect;

/// <summary>"[Creature] attacks you this turn if able": a requirement to attack the controller of this effect (rule 508.1d).</summary>
public sealed record AttacksYouThisTurn(Subject What) : Effect;

/// <summary>
/// "[Permanents] don't untap during their controller's next untap step", or with <paramref name="Player"/> "during [that
/// player]'s next untap step" (Sleep): the effect ends once that untap step is over.
/// </summary>
public sealed record SkipNextUntap(Subject What, Subject? Player = null) : Effect;

/// <summary>"It doesn't untap during its controller's untap step for as long as you control this creature."</summary>
public sealed record DoesntUntapWhileYouControlSource(Subject What) : Effect;

/// <summary>"That permanent doesn't untap during its controller's untap step for as long as this artifact remains tapped."</summary>
public sealed record DoesntUntapWhileSourceTapped(Subject What) : Effect;

/// <summary>
/// Wild Huntmaster: "Tap all untapped [filter] you control. Each [one] tapped this way deals damage equal to its power
/// to [target creature]. That creature deals damage equal to its power divided as its controller chooses among any number of
/// those [creatures]." All of that damage is dealt at the same time.
/// </summary>
public sealed record TapAllToDamage(ObjectFilter Filter, Subject Target) : Effect;

/// <summary>"At the beginning of the next end step, [effects]" about the object of <paramref name="About"/> ("return that card").</summary>
public sealed record AtNextEndStepAbout(Subject About, IReadOnlyList<Effect> Effects) : Effect
{
    /// <summary>The delayed ability's own targets, chosen as it triggers ("target land deals 3 damage to that creature").</summary>
    public IReadOnlyList<TargetSpec> Targets { get; init; } = Array.Empty<TargetSpec>();

    public string? Text { get; init; }
}

/// <summary>"[Player] may draw up to N cards".</summary>
public sealed record DrawUpTo(int Max, Subject Who) : Effect;

/// <summary>Hideaway N (702.75): look at the top N cards, exile one face down (linked to this permanent), the rest on the bottom in a random order.</summary>
public sealed record Hideaway(int Count) : Effect;

/// <summary>"You may play the exiled card without paying its mana cost" (the card exiled with this permanent).</summary>
public sealed record PlayLinkedExiledFree : Effect;

/// <summary>Populate (701.30): create a token that's a copy of a creature token you control.</summary>
public sealed record Populate : Effect;

/// <summary>"Regenerate [it]": the next time it would be destroyed this turn, instead tap it, remove all damage from it and remove it from combat (701.19).</summary>
public sealed record Regenerate(Subject What) : Effect;

/// <summary>Miracle (702.94): "you may cast it by paying [its miracle cost]" (the card the trigger is about, still in hand).</summary>
public sealed record CastForMiracle : Effect;

/// <summary>"Gain control of target [noncreature] spell. You may choose new targets for it."</summary>
public sealed record GainControlOfSpell(Subject What) : Effect
{
    /// <summary>"You may exchange control of [this permanent] and that spell": the permanent given for it.</summary>
    public Subject? InExchangeFor { get; init; }
}

/// <summary>
/// "Gain control of target spell … Copy it, then reselect the targets at random for the spell and the copy. The new targets can't be
/// you or a permanent you control": each target is chosen at random among the legal ones (rule 115.7) other than those.
/// </summary>
public sealed record StealCopyRetargetAtRandom(Subject What) : Effect;

/// <summary>"Choose up to N of [them]": the controller picks among the subject's objects; then subject <c>chosen</c>.</summary>
public sealed record ChooseAmong(Subject Among, Quantity UpTo) : Effect
{
    /// <summary>Only those matching ("a creature card exiled with this creature").</summary>
    public ObjectFilter? Filter { get; init; }

    /// <summary>"Put a creature card …": exactly that many when there are enough (not "up to").</summary>
    public bool Required { get; init; }
}

/// <summary>Madness's trigger (rule 702.35a): the owner may cast the exiled card for its madness cost; if they don't, it goes to their graveyard.</summary>
public sealed record CastWithMadness : Effect;

/// <summary>"The exiled card's owner may cast that card without paying its mana cost" (the cards exiled with the source, as it resolves).</summary>
public sealed record OwnersMayCastLinkedFree : Effect;

/// <summary>Remembers the subject's power and toughness as it is now ("a token with power equal to that card's power" once the card has moved): it's "found".</summary>
public sealed record NoteStats(Subject What) : Effect;

/// <summary>"Put [this spell] on the bottom of its owner's library" as it resolves.</summary>
public sealed record ThisSpellToLibraryBottom : Effect;

/// <summary>"Return [this spell] to its owner's hand" as it resolves (instead of its owner's graveyard).</summary>
public sealed record ThisSpellToHand : Effect;

/// <summary>"Then exile [this spell]": the resolving spell goes to exile instead of its owner's graveyard.</summary>
public sealed record ExileThisSpell : Effect;

/// <summary>"For each creature with one or more votes, put that many stun counters on it, then tap it."</summary>
public sealed record StunVotedCreatures : Effect;

/// <summary>"The next instant or sorcery spell you cast this turn has storm" (or cascade, when <paramref name="Cascade"/>).</summary>
public sealed record NextSpellThisTurnGains(ObjectFilter Spells, bool Cascade) : Effect
{
    /// <summary>"The next [matching] spell you cast this turn has undaunted" (it costs {1} less for each opponent).</summary>
    public bool Undaunted { get; init; }

    /// <summary>"The next spell you cast this turn has improvise".</summary>
    public bool Improvise { get; init; }
}

/// <summary>"Exile each permanent with the most votes or tied for most votes."</summary>
public sealed record ExileMostVotedPermanents : Effect;

/// <summary>"For each [option] vote, the voter chooses a creature they control. You gain control of each creature chosen this way, and they gain 'This creature can't attack its owner.'"</summary>
public sealed record VotersGiveCreatures(int Option) : Effect;

/// <summary>"For each [option] vote, choose a permanent owned by the voter and gain control of it."</summary>
public sealed record GainVotersPermanents(int Option) : Effect;

/// <summary>"You can't attack that player this turn".</summary>
public sealed record CantAttackPlayerThisTurn(Subject Player) : Effect;

/// <summary>"You can't sacrifice those creatures this turn".</summary>
public sealed record CantSacrificeThisTurn(Subject What) : Effect;

/// <summary>"[Player] can't attack you this combat".</summary>
public sealed record CantAttackYouThisCombat(Subject Who) : Effect;

/// <summary>"Counter that spell or ability unless its controller pays [mana]": the stack object the trigger is about (amount).</summary>
public sealed record CounterTriggeringUnlessPays(Mana.ManaCost Mana) : Effect
{
    /// <summary>"… unless its controller discards a card."</summary>
    public ExtraCost? Extra { get; init; }
}

/// <summary>"Counter that spell or ability": the spell or ability whose targeting triggered this.</summary>
public sealed record CounterTriggering : Effect;

/// <summary>"Until end of turn, your opponents and creatures your opponents control with hexproof can be the targets of spells and abilities you control as though they didn't have hexproof."</summary>
public sealed record IgnoreHexproofThisTurn : Effect;

/// <summary>"Until end of turn, you may cast [filter] spells from your graveyard."</summary>
/// <summary>"You may cast a [filter] spell from that player's graveyard this turn": one spell, also a card put there later this turn.</summary>
public sealed record MayCastFromPlayersGraveyardThisTurn(Subject Whose, ObjectFilter Filter) : Effect
{
    /// <summary>"You may spend mana as though it were mana of any color to cast that spell."</summary>
    public bool AnyColor { get; init; }
}

public sealed record MayCastFromGraveyardThisTurn(ObjectFilter Filter) : Effect
{
    /// <summary>"By foraging in addition to paying their other costs".</summary>
    public ExtraCost? Extra { get; init; }

    /// <summary>"If you cast a spell this way, that creature enters with a finality counter on it."</summary>
    public bool Finality { get; init; }

    /// <summary>"… and is a Vampire in addition to its other types."</summary>
    public IReadOnlyList<string>? AddSubtypes { get; init; }

    /// <summary>"You may cast a [filter] spell from your graveyard this turn": one spell only.</summary>
    public bool OneSpell { get; init; }
}

/// <summary>Myriad (rule 702.116): a token copy of the source attacking each other opponent (or a planeswalker they control), exiled at end of combat.</summary>
public sealed record Myriad : Effect
{
    /// <summary>
    /// "For each other opponent, create a token that's a copy of this creature tapped and attacking that player, except it isn't
    /// legendary. Sacrifice those tokens at end of combat": no choice to skip an opponent, only the player is attacked, the copies
    /// aren't legendary and are sacrificed rather than exiled.
    /// </summary>
    public bool Mandatory { get; init; }
    public bool PlayerOnly { get; init; }
    public bool NotLegendary { get; init; }
    public bool SacrificeAtEndOfCombat { get; init; }
}

/// <summary>
/// Encore's effect (rule 702.141a): "For each opponent, create a token that's a copy of this card that attacks that opponent this
/// turn if able. They gain haste. Sacrifice them at the beginning of the next end step."
/// </summary>
public sealed record Encore : Effect;

/// <summary>Persist / undying's return (rules 702.79a, 702.93a): the card, if it's still the object that was put into the graveyard, enters with one counter of this kind.</summary>
public sealed record ReturnWithCounter(CounterKind Kind) : Effect;

/// <summary>
/// "Clash with an opponent" (rule 701.30): you and an opponent you choose each reveal the top card of your library and put it on
/// the top or bottom; you win if yours had the greater mana value. <see cref="IfWin"/> happens if you won, <see cref="Else"/> if not.
/// </summary>
/// <summary>"[Who] manifests the top card of their library" (rule 701.40a), <see cref="Count"/> times.</summary>
public sealed record Manifest(Subject Who, int Count = 1) : Effect
{
    /// <summary>"You manifest the top card of that player's library": whose library (the manifesting player's own when null).</summary>
    public Subject? FromLibraryOf { get; init; }
}

/// <summary>
/// "[Who] manifests dread" (rule 701.62a; you without <see cref="Who"/>): look at the top two cards of your library, manifest one of them and put the other into your graveyard.
/// The manifested permanent is the effect's created object ("that creature").
/// </summary>
public sealed record ManifestDread(Subject? Who = null) : Effect
{
    /// <summary>"Manifest dread X times".</summary>
    public Quantity? Times { get; init; }
}

/// <summary>
/// "Unlock a locked door of a Room you control" (no <see cref="Room"/>: chosen, not targeted), or of <see cref="Room"/> (a target);
/// with <see cref="OrLock"/>, "lock or unlock a door of target Room you control".
/// </summary>
public sealed record UnlockADoor(Subject? Room = null, bool OrLock = false) : Effect;

/// <summary>
/// "Reveal the top X cards of your library. Put any number of [filter] cards with different powers from among them into your hand. Put the
/// rest on the bottom of your library in a random order."
/// </summary>
public sealed record RevealTopTakeDifferentPowers(Quantity Count, ObjectFilter Filter) : Effect;

/// <summary>
/// "[…] if this is the first time this ability has resolved this turn. If it's the second time, […]": the effects of the case for this
/// resolution of the source's ability this turn (the first list the first time, …; none past the last).
/// </summary>
public sealed record NthResolutionThisTurn(IReadOnlyList<IReadOnlyList<Effect>> Cases) : Effect
{
    /// <summary>"Otherwise, …": the effects past the last case.</summary>
    public IReadOnlyList<Effect>? Otherwise { get; init; }
}

/// <summary>"Each creature deals [N] damage to its controller."</summary>
public sealed record EachCreatureDamagesController(int Amount) : Effect;

/// <summary>"Return [N] [filter] cards at random from your graveyard to the battlefield."</summary>
public sealed record ReanimateRandom(int Count, ObjectFilter Filter) : Effect
{
    /// <summary>"Choose a creature card at random from target opponent's graveyard. Put that card onto the battlefield under your control."</summary>
    public Subject? From { get; init; }

    /// <summary>"If it would leave the battlefield, exile it instead of putting it anywhere else."</summary>
    public bool ExileIfLeaves { get; init; }
}

/// <summary>"Return X cards at random from your graveyard to your hand" (all of them if fewer).</summary>
public sealed record ReturnRandomToHand(Quantity Count) : Effect
{
    /// <summary>"Return a [creature] card at random": only the cards matching this.</summary>
    public ObjectFilter? Filter { get; init; }
}

/// <summary>"Exile an instant or sorcery card at random from your graveyard" (linked to the source when <see cref="Linked"/>).</summary>
public sealed record ExileRandomFromYourGraveyard(int Count, ObjectFilter Filter) : Effect
{
    /// <summary>"… exiled with this enchantment": the card is linked to the source.</summary>
    public bool Linked { get; init; }
}

/// <summary>
/// "Look at the top N cards of [player]'s library, exile one of them face down, then put the rest on the bottom of that library in a
/// random order (or into their graveyard). You may cast [play] that card for as long as it remains exiled, and mana of any type can be
/// spent to cast that spell" (or "as though it were mana of any color" with <see cref="AnyColorOnly"/>).
/// </summary>
public sealed record LookAtTopExileOneFaceDown(int Count, Subject Of) : Effect
{
    public bool RestToGraveyard { get; init; }
    /// <summary>How many of them are exiled face down ("exile two of them face down").</summary>
    public int ExileCount { get; init; } = 1;
    /// <summary>"You may cast that card": not a land.</summary>
    public bool CastOnly { get; init; }
    public bool AnyColorOnly { get; init; }
    /// <summary>"You may cast it if it's a creature spell": only spells with one of these types (0: any).</summary>
    public Cards.CardType CastTypes { get; init; }
    /// <summary>Paid with mana as usual (not "as though it were mana of any type").</summary>
    public bool NormalMana { get; init; }
    /// <summary>"Put the rest on the bottom of your library in any order" (not a random order).</summary>
    public bool RestAnyOrder { get; init; }

    /// <summary>The exiled card can't be played: it is only exiled with the source ("turn the exiled card face up" comes later).</summary>
    public bool OnlyExile { get; init; }
}

/// <summary>
/// "Each opponent chooses fame or fortune. For each player who chose fame, …. For each player who chose fortune, …": the opponents
/// choose in turn order, then <paramref name="Per"/>[i] is done once for each player who chose option i (as "the chosen player").
/// </summary>
public sealed record EachOpponentChoosesOption(IReadOnlyList<string> Options, IReadOnlyList<IReadOnlyList<Effect>> Per) : Effect;

/// <summary>
/// "You may remove a hit counter from a card that player owns in exile. If you do, draw a card and create two Treasure tokens."
/// </summary>
public sealed record MayRemoveCounterFromExiled(CounterKind Kind, Subject Owner, IReadOnlyList<Effect> Then) : Effect;

/// <summary>
/// "Look at that player's hand. You may cast a spell from among those cards without paying its mana cost"; with
/// <see cref="TheyChoose"/>: "target opponent chooses X cards from their hand. Look at those cards. You may cast a spell from among them …".
/// </summary>
public sealed record CastFromPlayersHandFree(Subject Of) : Effect
{
    /// <summary>"Target opponent reveals their hand. You may cast an instant or sorcery spell from among those cards": the hand is revealed, and only these can be cast.</summary>
    public ObjectFilter? Revealed { get; init; }

    public Quantity? TheyChoose { get; init; }
}

/// <summary>"You may put any number of land cards that player owns from exile onto the battlefield under your control."</summary>
public sealed record PutOwnedExiledOntoBattlefield(ObjectFilter Filter, Subject OwnedBy) : Effect;

/// <summary>"Manifest a card from your hand" (rule 701.40a).</summary>
public sealed record ManifestFromHand : Effect
{
    /// <summary>"Manifest two cards from their hands": how many each player manifests.</summary>
    public int Count { get; init; } = 1;

    /// <summary>"Up to two target players each manifest …" (null: you).</summary>
    public Subject? Who { get; init; }
}

/// <summary>"Starting with the next opponent in turn order, each player chooses a creature you don't control. Destroy the chosen creatures."</summary>
public sealed record EachPlayerChoosesYourOpponentsCreatureToDestroy : Effect
{
    /// <summary>What is chosen instead of a creature ("an artifact or enchantment you don't control").</summary>
    public ObjectFilter? Filter { get; init; }

    /// <summary>"Starting with you": you choose first.</summary>
    public bool StartWithYou { get; init; }

    /// <summary>"Each player may choose": a player may choose nothing.</summary>
    public bool Optional { get; init; }

    /// <summary>"Exile those permanents" instead of destroying them.</summary>
    public bool Exile { get; init; }
}

/// <summary>"Look at the top three cards of your library. Put one of those cards into your hand, one on top of your library, and one on the bottom."</summary>
public sealed record HandTopBottom : Effect;

/// <summary>"Choose odd or even" as the effect resolves (the source remembers the choice).</summary>
public sealed record ChooseParityNow : Effect;

/// <summary>"Look at the top N cards of [player]'s library, then put them back in any order" (the effect's controller orders them).</summary>
public sealed record ReorderTopOf(Subject Who, int Count) : Effect;

/// <summary>"Choose a card at random in your graveyard. If it's a creature card, put it onto the battlefield. Otherwise, put it into your hand."</summary>
public sealed record RandomGraveyardCardBack : Effect;

/// <summary>"You may play that card this turn": the cards the cost exiled.</summary>
public sealed record ExiledForCostPlayableThisTurn : Effect;

/// <summary>"Choose an opponent at random. This creature attacks that player this combat if able."</summary>
public sealed record AttacksRandomOpponent : Effect;

/// <summary>
/// "You may exile any number of cards from your graveyard with four or more card types among them. If you do, put a permanent card from among
/// them onto the battlefield with a finality counter on it."
/// </summary>
public sealed record ExileGraveyardWithTypesReturnOne(int CardTypes) : Effect;

/// <summary>
/// "Choose target permanent card in your graveyard. You may sacrifice a permanent that shares a card type with the chosen card. If you do, return
/// the chosen card from your graveyard to the battlefield and it gains 'If this permanent would leave the battlefield, exile it instead …'."
/// </summary>
public sealed record SacrificeSharingTypeToReturnTarget : Effect;

/// <summary>
/// "Reveal the top card of your library. You may cast it without paying its mana cost if it's a spell with lesser mana value [than the triggering
/// spell]. If you don't cast it, put that card into your hand."
/// </summary>
public sealed record RevealTopCastIfLesser : Effect;

/// <summary>
/// "Reveal the top card of your library. You may cast that card without paying its mana cost if that spell's mana value is equal to
/// or less than [quantity]. If it's a land card, you may put it onto the battlefield tapped. If that card is still on top of your
/// library, draw a card."
/// </summary>
public sealed record RevealTopCastAtMostOrLandThenDraw(Quantity MaxManaValue) : Effect;
/// <summary>"Target opponent may cast a spell from their hand without paying its mana cost. If they do, you copy that spell. You may choose new targets for the copy. If they don't, you draw a card."</summary>
public sealed record TargetMayCastFreeYouCopyElseDraw : Effect;

/// <summary>
/// "Exile the top eight cards of your library. You may put a land card from among them onto the battlefield. Until end of turn, for each nonland
/// card type, you may cast a spell of that type from among the exiled cards without paying its mana cost."
/// </summary>
public sealed record ExileTopCastOnePerType(int Count) : Effect;

/// <summary>
/// "Exile all creatures. Each player creates a 0/0 green and blue Fractal creature token and puts a number of +1/+1 counters on it equal to the
/// total power of creatures they controlled that were exiled this way."
/// </summary>
public sealed record ExileAllCreaturesFractals(Cards.CardDefinition Token) : Effect;

/// <summary>A delayed triggered ability for the rest of the turn: "whenever a creature dies this turn" (Trigger Reflexive) or "… enters this turn" (Trigger CreatureEnters).</summary>
public sealed record WheneverCreatureDiesThisTurn(TriggeredAbility Ability) : Effect;

/// <summary>
/// A delayed triggered ability for the rest of the turn: "whenever a creature you control deals combat damage to that player
/// this turn" (Ability.Filter: the creatures it watches; Player: the player it watches, else any player).
/// </summary>
public sealed record WheneverCreatureDealsCombatDamageThisTurn(TriggeredAbility Ability, Subject? Player) : Effect;

/// <summary>"For each permanent chosen this way, its controller may exile it."</summary>
public sealed record ControllersMayExile(Subject What) : Effect;

/// <summary>"Its controller may sacrifice it. If they don't, …" (the target): <see cref="Otherwise"/> with that player as the trigger's player.</summary>
public sealed record UnlessSacrificesTarget(Subject Target, IReadOnlyList<Effect> Otherwise) : Effect;

/// <summary>"They may tap that permanent. If they don't, ...": each untapped permanent's controller chooses; the otherwise effects run for each one left untapped.</summary>
public sealed record UnlessTapsIt(Subject What, IReadOnlyList<Effect> Otherwise) : Effect;

/// <summary>
/// "That player chooses one of those creatures": the controller of the first two targets chooses one; <see cref="Effects"/> then happen with the
/// chosen one as "target" and the other as "target2" ("deals 5 damage to that creature, and the other can't block this turn").
/// </summary>
public sealed record TargetControllerChoosesOne(IReadOnlyList<Effect> Effects) : Effect;

/// <summary>"Reveal target face-down permanent. If it's a creature card, you may turn it face up."</summary>
public sealed record RevealFaceDown(Subject What) : Effect;

/// <summary>"[Who] can't gain life for the rest of the game."</summary>
public sealed record CantGainLifeForRestOfGame(Subject Who) : Effect;

public sealed record Clash(IReadOnlyList<Effect> IfWin, IReadOnlyList<Effect>? Else = null) : Effect
{
    /// <summary>"Clash with defending player" (an attack trigger): that player, not one the controller chooses.</summary>
    public bool WithDefendingPlayer { get; init; }
}

/// <summary>A permanent's promised gift, given as it enters (rule 702.174): to the opponent it was promised to.</summary>
public sealed record GivePromisedGift : Effect;

/// <summary>"Double the power and toughness of [each creature] until end of turn" (rule 701.10d-e).</summary>
public sealed record DoublePowerAndToughness(Subject What) : Effect;

/// <summary>Proliferate (rule 701.34): any number of permanents and/or players get another counter of each kind already there.</summary>
public sealed record Proliferate : Effect
{
    /// <summary>"Then choose any number of permanents you control that had a counter put on them this way. Those permanents phase out."</summary>
    public bool ThenPhaseOutChosen { get; init; }
}

/// <summary>
/// Discover N (rule 701.57): exile cards from the top of your library until a nonland card with mana value N or less; cast it without paying
/// its mana cost or put it into your hand; the rest go to the bottom in a random order.
/// </summary>
public sealed record DiscoverCards(Quantity ManaValue) : Effect
{
    /// <summary>Another player discovers ("then that player discovers X"); null: the controller.</summary>
    public Subject? Who { get; init; }

    /// <summary>Stop at any nonland card; it's castable free only with mana value N or less ("until you exile a nonland card").</summary>
    public bool AnyNonland { get; init; }

    /// <summary>The other exiled cards stay in exile.</summary>
    public bool RestStaysExiled { get; init; }

    /// <summary>"You may cast that card without paying its mana cost": a card not cast stays in exile (not put into its owner's hand).</summary>
    public bool NotCastStaysExiled { get; init; }
}

/// <summary>"Discard any number of cards" (the cards discarded this way are counted by <see cref="QuantityKind.DiscardedThisWay"/>).</summary>
public sealed record DiscardAnyNumber : Effect
{
    /// <summary>"Discard up to two cards": at most this many.</summary>
    public int? Max { get; init; }

    /// <summary>"Target player discards any number of cards": the player who discards (default: you).</summary>
    public Subject? Who { get; init; }

    /// <summary>"Discard one or more land cards": only cards matching this.</summary>
    public ObjectFilter? Filter { get; init; }
}

/// <summary>"For each creature your opponents control, create a [token]. Each of those tokens fights a different one of those creatures" (the fights deal their damage at once).</summary>
public sealed record TokensFightOpponentsCreatures(CardDefinition Token) : Effect;

/// <summary>"You may reselect which player or permanent [target attacking creature] is attacking."</summary>
public sealed record ReselectAttack(Subject What) : Effect
{
    /// <summary>"Reselect which player [it] is attacking": not a planeswalker or battle.</summary>
    public bool PlayersOnly { get; init; }
}

/// <summary>Damage to each opponent, so much for each of the given cards that is still in exile (as the same object).</summary>
public sealed record DamageForEachStillExiled(int PerCard, IReadOnlyList<(Core.CardId Card, int Version)> Cards) : Effect;

/// <summary>"[Cost]: Level N" resolving (rule 716.2a): this Class's level becomes N.</summary>
public sealed record BecomeClassLevel(int Level) : Effect;

/// <summary>"[Players] gain hexproof until end of turn."</summary>
public sealed record PlayersGainHexproof(Subject Who) : Effect
{
    /// <summary>"Until your next turn" instead of until end of turn.</summary>
    public bool UntilYourNextTurn { get; init; }

    /// <summary>"Gain shroud" instead: no spell or ability can target them, their own included.</summary>
    public bool Shroud { get; init; }
}

/// <summary>"You may cast that card for as long as it remains exiled, and mana of any type can be spent to cast it": the cards this effect exiled.</summary>
/// <summary>
/// "You may cast the exiled card without paying its mana cost if that spell's mana value is 4 or less. Put the exiled card into your hand if it
/// wasn't cast this way": for each card found (exiled) by the search before it; the cast is offered only when <see cref="If"/> holds.
/// </summary>
public sealed record CastFoundFreeElseToHand(ObjectFilter CastFilter, Condition? If) : Effect;

/// <summary>"Search your library for [a card matching the filter] and cast that card without paying its mana cost. Then shuffle."
/// The card is cast from the library while this resolves; a card that can't be cast stays there.</summary>
public sealed record SearchAndCastFree(ObjectFilter Filter) : Effect;

/// <summary>
/// "Search your library for up to N cards with different names and reveal them. [Opponent] chooses M of those cards. Put the chosen
/// cards into your graveyard and the rest into your hand. Then shuffle."
/// </summary>
public sealed record SearchDifferentNamesOpponentPicks(int Count, int Picks, Subject Chooser) : Effect
{
    /// <summary>"Search your library for exactly two cards … If you do": with fewer, none is revealed and nothing moves.</summary>
    public bool Exactly { get; init; }

    /// <summary>"Put the chosen card into your hand and the other into your graveyard."</summary>
    public bool ChosenToHand { get; init; }

    /// <summary>"Up to four land cards with different names": only matching cards can be found.</summary>
    public ObjectFilter? Filter { get; init; }
}

/// <summary>"Target creature can't block this creature this turn."</summary>
public sealed record CantBlockSourceThisTurn(Subject What) : Effect;

public sealed record CastExiledThisWay : Effect
{
    /// <summary>The cards found by a search that exiled them, rather than the cards exiled by an exile effect.</summary>
    public bool Found { get; init; }

    /// <summary>"Until end of turn, you may cast those cards without paying their mana costs" (instead of for as long as they remain exiled, with any mana).</summary>
    public bool FreeThisTurn { get; init; }

    /// <summary>"Until the end of your next turn, you may play cards exiled this way" (paying for them as usual).</summary>
    public bool PlayUntilEndOfNextTurn { get; init; }
}

/// <summary>"Target opponent exiles an enchantment they control": each of those players chooses that many of their permanents matching the filter and exiles them.</summary>
public sealed record PlayerExilesPermanents(Quantity Count, ObjectFilter Filter, Subject Who) : Effect;

/// <summary>"Put the top card of your library into your hand" (not a draw).</summary>
public sealed record TopCardToHand(Subject Who) : Effect;

/// <summary>"Target opponent exiles a card from their hand": each of those players chooses that many cards from their hand and exiles them.</summary>
public sealed record ExileFromOwnHand(Quantity Count, Subject Who) : Effect
{
    /// <summary>"Exile a card from your hand face down."</summary>
    public bool FaceDown { get; init; }

    /// <summary>"Exile a nonland card with mana value 3 or less from your hand": only matching cards can be chosen.</summary>
    public ObjectFilter? Filter { get; init; }

    /// <summary>"You may exile …": the player may choose fewer (none).</summary>
    public bool UpTo { get; init; }

    /// <summary>The cards are exiled with the source ("cards exiled with [this]").</summary>
    public bool Linked { get; init; }
}

/// <summary>"Deals damage to each player equal to the number of nonbasic lands that player controls": each player's own count.</summary>
public sealed record DamageEachPlayerByCount(ObjectFilter Filter) : Effect;

/// <summary>
/// "Reveal the top X cards of your library. For each card type, you may exile a card of that type from among them. Put the rest into
/// your graveyard. You may cast a spell from among the exiled cards without paying its mana cost if you exiled
/// <see cref="CastIfAtLeast"/> or more cards this way. Then put the rest of the exiled cards into your hand."
/// </summary>
public sealed record RevealExileOnePerType(Quantity Count, int CastIfAtLeast) : Effect;

/// <summary>
/// "Assimilate [it]": a card not on the battlefield is put onto the battlefield under your control with a +1/+1 counter; a permanent
/// comes under your control and gets a +1/+1 counter. Either way it's a Borg artifact creature and loses all other creature types.
/// </summary>
/// <summary>
/// "Each opponent reveals cards from the top of their library until they reveal a creature card. Assimilate one of the creature
/// cards revealed this way. Then each opponent puts the other cards they revealed this way on the bottom of their library in a random order."
/// </summary>
public sealed record OpponentsRevealUntilCreatureAssimilateOne : Effect;

public sealed record Assimilate(Subject What) : Effect
{
    /// <summary>"Assimilate a creature card exiled with it" / "one of the creature cards revealed this way": you choose one of them.</summary>
    public bool ChooseOne { get; init; }

    /// <summary>"If you can't, …": these happen when nothing was assimilated.</summary>
    public IReadOnlyList<Effect>? IfCant { get; init; }
}
