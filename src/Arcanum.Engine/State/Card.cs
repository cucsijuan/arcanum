// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;

namespace Arcanum.Engine.State;

/// <summary>A card object in a game: its definition plus mutable in-game status.</summary>
public sealed partial class Card
{
    public CardId Id { get; }

    /// <summary>The card as printed (for an adventurer card, the card itself rather than its Adventure).</summary>
    public CardDefinition PrintedDefinition { get; private set; }

    /// <summary>
    /// "As you create your deck, circle two of the colors below": the circled colors become part of the card, so its mana ability, its
    /// color identity and its copies have them.
    /// </summary>
    internal void CircleColors(IReadOnlyList<string> letters) => PrintedDefinition = PrintedDefinition with
    {
        CirclesTwoColors = false, ColorIdentity = letters.ToList(),
        TapForMana = letters.Select(l => Mana.ManaTypeExtensions.TryParse(l[0], out var type) ? type : throw new ArgumentException($"{l} isn't a color")).ToList(),
        OracleText = $"{PrintedDefinition.OracleText}\nCircled: {string.Join(" ", letters.Select(l => $"{{{l}}}"))}",
    };

    /// <summary>Its characteristics now: those of its Adventure while it is cast as one (rule 715.3), otherwise the printed card's.</summary>
    public CardDefinition Definition => TextChanges.Count == 0 || TurnedFaceDown ? UnchangedDefinition : TextChanged(UnchangedDefinition);

    /// <summary>Text-changing effects on it (rule 612), in timestamp order: each replaces one word (a creature type, a color word, a basic land type) with another.</summary>
    public List<Rules.TextReplacement> TextChanges { get; } = new();

    /// <summary>"Until end of turn" text changes are over.</summary>
    internal void EndTurnTextChanges()
    {
        if (TextChanges.RemoveAll(c => c.UntilEndOfTurn) > 0) _textChangedFrom = null;
    }

    private CardDefinition? _textChangedFrom;
    private CardDefinition? _textChangedResult;
    private int _textChangedCount;

    private CardDefinition TextChanged(CardDefinition unchanged)
    {
        if (ReferenceEquals(_textChangedFrom, unchanged) && _textChangedCount == TextChanges.Count && _textChangedResult is { } cached) return cached;
        var result = Rules.TextChange.Apply(unchanged, TextChanges);
        (_textChangedFrom, _textChangedResult, _textChangedCount) = (unchanged, result, TextChanges.Count);
        return result;
    }

    /// <summary>Its characteristics before text-changing effects.</summary>
    public CardDefinition UnchangedDefinition => Merged is not null ? MergedDefinition() : TurnedFaceDown ? FaceDownAs ?? FaceDownCreature : EffectCopy ?? CopiedDefinition ?? OwnDefinition;

    /// <summary>The characteristics of the card itself, with the face or form it has, apart from copy effects and other cards merged with it.</summary>
    private CardDefinition OwnDefinition => (MeldPartner is not null && PrintedDefinition.MeldResult is { } melded ? melded
        : Transformed && BackFaceDefinition is { } back ? back
        : Flipped && PrintedDefinition.FlippedFace is { } flippedFace ? flippedFace
        : AsAdventure && PrintedDefinition.Adventure is { } adventure ? adventure
        : CastHalf is { } half && PrintedDefinition.SplitHalves is { } halves ? (half == CardDefinition.FusedHalves ? PrintedDefinition.AsFused() : halves[half])
        : Zone == Zone.Battlefield && PrintedDefinition.IsRoom ? PrintedDefinition.AsRoom(UnlockedDoors)
        : Zone != Zone.Battlefield && PrintedDefinition.CreatureOffBattlefield is not null ? PrintedDefinition.AsOffBattlefield()
        : Bestowed && PrintedDefinition.Bestow is not null ? PrintedDefinition.AsBestowed()
        : Prototyped && PrintedDefinition.Prototype is not null ? PrintedDefinition.AsPrototyped()
        : Mutating && Zone is not Zone.Battlefield && PrintedDefinition.Mutate is not null ? PrintedDefinition.AsMutating()
        : ReturnedAura is not null && Zone == Zone.Battlefield ? ReturnedAura
        : LicidEnd is not null && Zone == Zone.Battlefield ? PrintedDefinition.AsLicidAura()
        : PrintedDefinition);

    /// <summary>A licid that became an Aura (until it leaves the battlefield or the effect ends): who may end the effect, and for what.</summary>
    public (PlayerId Player, Mana.ManaCost Cost)? LicidEnd { get; internal set; }

    /// <summary>
    /// A spell cast bestowed, or the Aura it became (rule 702.103b): an Aura with enchant creature, not a creature. It ceases to be bestowed if
    /// its target is illegal as it resolves (702.103e) or it becomes unattached (702.103f).
    /// </summary>
    public bool Bestowed { get; internal set; }

    /// <summary>A spell cast prototyped, or the permanent it became (rule 718.3b): it has the prototype's mana cost, color, power and toughness.</summary>
    public bool Prototyped { get; internal set; }

    /// <summary>
    /// A double-faced permanent with its back face up (rule 701.27g: a "transformed permanent"), or a modal double-faced spell cast
    /// with its back face up (712.11b). Elsewhere the card has its front face up (712.8a), and it enters the battlefield front face
    /// up unless an effect puts it there transformed (712.14), it's played as a land with its back face (712.12) or it's a spell
    /// that had its back face up on the stack (712.13).
    /// </summary>
    public bool Transformed { get; internal set; }

    /// <summary>A flip card permanent that was flipped (rule 701.20 / 710.3): it stays flipped until it leaves the battlefield.</summary>
    public bool Flipped { get; internal set; }

    /// <summary>
    /// A melded permanent (rule 712.4): the other card it is represented by. The permanent has the combined back face (its definition's
    /// <see cref="CardDefinition.MeldResult"/>); the other card is part of it and in no zone of its own until the permanent leaves.
    /// </summary>
    public Card? MeldPartner { get; internal set; }

    /// <summary>For the other card of a melded permanent: that permanent.</summary>
    public CardId? MeldedInto { get; internal set; }

    /// <summary>Times this object has transformed (rule 701.27f: an ability of it transforms it only if it hasn't since).</summary>
    public int TransformCount { get; internal set; }

    /// <summary>A double-faced card or token (rule 712.2): it can transform; a copy of one isn't (701.27c).</summary>
    public bool IsDoubleFaced => PrintedDefinition.BackFace is not null && Merged is null; // rule 731.2i

    private CardDefinition? _backFace;

    /// <summary>The back face as this object has it: a token's back face is a token too, a foil card's back is foil.</summary>
    private CardDefinition? BackFaceDefinition => PrintedDefinition.BackFace is not { } back ? null
        : _backFace ??= back with { IsToken = PrintedDefinition.IsToken, Foil = PrintedDefinition.Foil, OracleId = back.OracleId ?? PrintedDefinition.OracleId };

    /// <summary>
    /// Its mana value (rule 202.3): with its back face up, that of its front face's mana cost (712.8e), or 0 for a copy of a
    /// back face (202.3b) — a double-faced token is one (707.8a); a modal double-faced card's back face, its own. A spell's X is added where it is on the stack.
    /// </summary>
    public int ManaValue => Merged is { } merged && !TurnedFaceDown && !IsCopy ? (merged[0].Card == this ? OwnManaValue : merged[0].Card.ManaValue) : OwnManaValue;

    private int OwnManaValue => !IsCopy && MeldPartner is { } partner ? PrintedDefinition.ManaCost.ManaValue + partner.PrintedDefinition.ManaCost.ManaValue // rule 712.8g
        // A modal double-faced card's back face has its own mana cost (rule 712.8f).
        : !IsCopy && Transformed && PrintedDefinition.BackFace is not null && !PrintedDefinition.IsModalDoubleFaced
        ? (PrintedDefinition.IsToken ? 0 : PrintedDefinition.ManaCost.ManaValue)
        : Definition.ManaCost.ManaValue;

    /// <summary>
    /// The copiable values it has from a copy effect ("enter as a copy of any creature", rule 707): while on the battlefield
    /// its characteristics are those of the copied object (themselves copiable), not its own.
    /// </summary>
    internal CardDefinition? CopiedDefinition
    {
        get => _copiedDefinition;
        set
        {
            _copiedDefinition = value;
            // The copy effect applies to everything merged so far; going back to the earlier copy, to what that one applied to.
            _copyRound = value is not null && ReferenceEquals(value, _copiedBeforeEndOfTurn) ? _copyRoundBefore : LastMerge;
        }
    }

    private CardDefinition? _copiedDefinition;

    /// <summary>Its <see cref="CopiedDefinition"/> lasts until end of turn ("become a copy of any creature on the battlefield until end of turn").</summary>
    internal bool CopyEndsAtCleanup { get; set; }

    /// <summary>Its <see cref="CopiedDefinition"/> lasts until this player's next turn begins ("until your next turn, … becomes a copy of …").</summary>
    internal PlayerId? CopyEndsAtTurnOf { get; set; }

    /// <summary>Its <see cref="CopiedDefinition"/> lasts until this object leaves the battlefield ("until this Aura leaves the battlefield").</summary>
    internal (CardId Card, int Version)? CopyEndsWhenLeaves { get; set; }

    /// <summary>Its <see cref="CopiedDefinition"/> lasts until it is turned face down.</summary>
    internal bool CopyEndsWhenTurnedFaceDown { get; set; }

    /// <summary>The copiable values an earlier, lasting copy effect gave it, back in force once an "until end of turn" one ends.</summary>
    internal CardDefinition? CopiedBeforeEndOfTurn
    {
        get => _copiedBeforeEndOfTurn;
        set { _copiedBeforeEndOfTurn = value; _copyRoundBefore = _copyRound; }
    }

    private CardDefinition? _copiedBeforeEndOfTurn;

    /// <summary>
    /// The copiable values a continuous copy effect gives it ("enchanted creature is a copy of the chosen creature", layer 1, rule 613.1a):
    /// worked out again whenever continuous effects are, so it lasts as long as the effect does.
    /// </summary>
    internal CardDefinition? EffectCopy { get; set; }

    /// <summary>It is a copy of something, by entering as one or through a copy effect.</summary>
    public bool IsCopy => (CopiedDefinition is not null || EffectCopy is not null) && (Merged is null || CopyRound == LastMerge);

    /// <summary>The creature chosen as this permanent entered ("as this Aura enters, choose a creature"), card and version.</summary>
    public (CardId Card, int Version)? ChosenCreature { get; set; }

    /// <summary>A player chosen by one of its abilities or as it transformed ("the chosen player").</summary>
    public PlayerId? ChosenPlayer { get; set; }

    /// <summary>The player protecting this battle (rule 310.8): the defending player for creatures attacking it.</summary>
    public PlayerId? Protector { get; set; }

    /// <summary>The copiable values the chosen creature last had on the battlefield (kept when it leaves, rule 608.2h).</summary>
    internal CardDefinition? ChosenCreatureValues { get; set; }

    /// <summary>It entered as a copy of another object: its own printed name (shown with the copy's).</summary>
    public string? CopyOfName => IsCopy ? PrintedDefinition.Name : null;

    /// <summary>A split card being cast as (or on the stack as) one of its halves (rule 709.3).</summary>
    public int? CastHalf { get; set; }

    /// <summary>As a spell: what its behold cost chose or revealed ("the creature you chose or the card you revealed"), with its version then.</summary>
    public IReadOnlyList<(CardId Card, int Version)> Beheld { get; set; } = Array.Empty<(CardId, int)>();

    /// <summary>The turn its counted ability last resolved, and how many times it has that turn ("the first time this ability has resolved this turn").</summary>
    public (int Turn, int Count) Resolutions { get; set; } = (-1, 0);

    /// <summary>A Room's unlocked doors (rule 709.5): bit 0 the left door, bit 1 the right one. Not a copiable value.</summary>
    public int UnlockedDoors { get; set; }

    /// <summary>Whether this Room's door (0 left, 1 right) is unlocked.</summary>
    public bool IsUnlocked(int door) => (UnlockedDoors & (1 << door)) != 0;

    /// <summary>It is being cast, or is on the stack, as its Adventure (rule 715.3).</summary>
    public bool AsAdventure { get; set; }

    /// <summary>Exiled after resolving as an Adventure: its owner may cast it (not as an Adventure) from exile (rule 715.4).</summary>
    public bool OnAdventure { get; set; }

    /// <summary>Prepared: the copy of its prepare spell waiting in exile. Lasts until it's cast, the creature is unprepared, or the creature leaves the battlefield.</summary>
    public CardId? PreparedCopy { get; set; }

    /// <summary>For the copy of a prepare spell waiting in exile: the prepared creature it belongs to.</summary>
    public CardId? PreparedSpellOf { get; set; }

    /// <summary>On the stack as the copy of a prepare spell cast from exile ("a prepared spell").</summary>
    public bool CastPrepared { get; set; }
    public PlayerId Owner { get; }
    public PlayerId Controller { get; set; }

    /// <summary>Who controls it apart from static control-changing effects (rule 613.1b); see <see cref="Controller"/>.</summary>
    public PlayerId BaseController { get; set; }

    /// <summary>For an emblem standing for a delayed ability: the object it calls "that creature" (card and version).</summary>
    public (CardId Card, int Version)? Remembered { get; set; }

    /// <summary>
    /// A token that left the battlefield, or a copy of a card or spell that left the stack or was never cast: it has ceased to
    /// exist (rules 111.7, 704.5d-e) and can't move to another zone or come back to the battlefield (rule 111.8).
    /// </summary>
    public bool CeasedToExist { get; internal set; }

    /// <summary>Players this creature dealt combat damage to this turn.</summary>
    public HashSet<PlayerId> CombatDamagedPlayers { get; } = new();

    /// <summary>It has dealt damage (any amount, to anything) since it came to the battlefield.</summary>
    /// <summary>Has dealt combat damage since it came to the battlefield.</summary>
    public bool HasDealtCombatDamage { get; set; }

    public bool HasDealtDamage { get; set; }

    /// <summary>Times it attacked this turn.</summary>
    public int AttacksThisTurn { get; set; }

    /// <summary>The latest combat (<see cref="GameState.CombatSerial"/>) it was declared as an attacker in (-1: none).</summary>
    public int AttackedCombat { get; set; } = -1;

    /// <summary>The players this creature has attacked this turn ("can't attack a player it has already attacked this turn").</summary>
    public HashSet<PlayerId> PlayersAttackedThisTurn { get; } = new();

    /// <summary>The latest combat (<see cref="GameState.CombatSerial"/>) it attacked a player in, and that player.</summary>
    public (int Combat, Core.PlayerId Player)? LastPlayerAttacked { get; set; }

    /// <summary>Modes of its abilities already chosen ("choose one that hasn't been chosen").</summary>
    public HashSet<int> ChosenModes { get; } = new();

    /// <summary>Times a mode was chosen for it as the spell it last was (kept after it leaves the stack).</summary>
    public int ModeChoices { get; set; }

    /// <summary>Activated abilities with "Activate only once" already used.</summary>
    public HashSet<int> ActivatedEver { get; } = new();

    /// <summary>How many times each power-up ability (by index) has been activated (it may be activated more than once with help).</summary>
    public Dictionary<int, int> PowerUpActivations { get; } = new();

    /// <summary>Its "triggers only once" abilities that have triggered since it last changed zones.</summary>
    public HashSet<Abilities.TriggeredAbility> TriggeredEver { get; } = new();

    /// <summary>Card name chosen as it entered.</summary>
    public string? ChosenName { get; set; }

    /// <summary>"Choose a creature card exiled with [this]": the last card chosen (its abilities are this permanent's).</summary>
    public CardId? ChosenLinkedCard { get; set; }

    /// <summary>"Odd" or "even", chosen as it entered.</summary>
    public string? ChosenParity { get; set; }

    /// <summary>The player whose effect exiled it from the top of a library ("cards you exiled that have [kind] counters on them"), while it stays there.</summary>
    public PlayerId? ExiledBy { get; set; }

    /// <summary>"Can't be blocked except by three or more creatures", from a static ability: the most any of them asks for.</summary>
    public int GrantedMinimumBlockers { get; set; }

    /// <summary>As a spell: cast from a graveyard (for "if this spell was cast from a graveyard").</summary>
    public bool CastFromGraveyard { get; set; }

    /// <summary>As a permanent: the spell it was had been cast from a graveyard.</summary>
    public bool EnteredCastFromGraveyard { get; set; }

    /// <summary>As a permanent: the spell it was had been cast from exile.</summary>
    public bool EnteredCastFromExile { get; set; }

    /// <summary>As a spell: the greatest power among creatures its controller controlled as it was cast.</summary>
    public int GreatestPowerAsCast { get; set; }

    /// <summary>Whether its definition's "as you cast this spell" condition held as it was cast.</summary>
    public bool AsCastConditionHeld { get; set; }

    /// <summary>The definition's <c>AsCastQuantity</c> as it stood when this spell was cast ("for each … you controlled as you cast this spell").</summary>
    public int AsCastQuantityValue { get; set; }

    /// <summary>As a spell: cast from exile ("if this spell was cast from exile").</summary>
    public bool CastFromExile { get; set; }

    /// <summary>This spell was cast from a library.</summary>
    public bool CastFromLibrary { get; set; }

    /// <summary>The turn this card was foretold (exiled face down from its owner's hand, rule 702.143a); -1 when it wasn't, as this object.</summary>
    public int ForetoldTurn { get; set; } = -1;

    /// <summary>The turn this card became plotted (exiled from its owner's hand with plot, rule 702.170a); -1 when it isn't, as this object.</summary>
    public int PlottedTurn { get; set; } = -1;

    /// <summary>The turn this card was discarded, as this object in the graveyard (mayhem); -1 when it wasn't.</summary>
    public int DiscardedTurn { get; set; } = -1;

    /// <summary>The turn this card was put into a graveyard from a library, as this object in the graveyard; -1 when it wasn't.</summary>
    public int FromLibraryToGraveyardTurn { get; set; } = -1;

    /// <summary>As a spell: the mana spent to cast it.</summary>
    public int ManaSpent { get; set; }

    /// <summary>As a spell, and kept as it becomes a permanent: the cards exiled with delve to cast it ("each card exiled with it").</summary>
    public List<(Core.CardId Card, int Version)> Delved { get; } = new();

    /// <summary>The creatures sacrificed to this permanent's devour as it entered, with their battlefield versions (for "the number of Goblins it devoured").</summary>
    public List<(Core.CardId Card, int Version)> Devoured { get; } = new();

    /// <summary>As a spell, and kept as it becomes a permanent: how much of the mana spent to cast it was from artifact sources.</summary>
    public int ArtifactManaSpent { get; set; }

    /// <summary>How much of the mana spent to cast it was from Treasures: as a spell, and kept as it becomes a permanent.</summary>
    public int TreasureManaSpent { get; set; }

    /// <summary>The artifact and Desert sources whose mana was spent to cast it ("using mana produced by [this]").</summary>
    public HashSet<Core.CardId> ManaSourcesSpent { get; } = new();

    /// <summary>As a spell: how much of the mana spent to cast it was from Deserts.</summary>
    public int DesertManaSpent { get; set; }

    /// <summary>The mana from snow sources spent to cast it, by type: as a spell, and kept as it becomes a permanent ("for each {S} spent to cast it").</summary>
    public IReadOnlyList<Mana.ManaType> SnowManaSpent { get; set; } = Array.Empty<Mana.ManaType>();

    /// <summary>Which spell of its caster's this turn it was as it was cast (1: the first), kept as it becomes a permanent; 0 when it wasn't cast.</summary>
    public int SpellNumberThisTurn { get; set; }

    /// <summary>A foretold card in exile: what it costs to cast it on a later turn.</summary>
    public Mana.ManaCost? ForetoldCost { get; set; }

    /// <summary>"Return it to the battlefield. It's an Aura enchantment with …": what it is while it stays on the battlefield (not copiable).</summary>
    public CardDefinition? ReturnedAura { get; internal set; }

    /// <summary>As a spell: how much of the mana spent to cast it was from Caves.</summary>
    public int CaveManaSpent { get; set; }

    /// <summary>The mana spent to cast it, by type: as a spell, and kept as it becomes a permanent ("if {W}{W} was spent to cast it").</summary>
    public IReadOnlyList<Mana.ManaType> SpentManaTypes { get; set; } = Array.Empty<Mana.ManaType>();

    /// <summary>Whether it has exalted other than from exalted counters (set as continuous effects are applied): each counter adds an instance.</summary>
    public bool ExaltedApartFromCounters { get; set; }

    /// <summary>The spell it was (version) and its mana value with X, as it last existed on the stack.</summary>
    public (int Version, int ManaValue)? LastOnStack { get; set; }

    /// <summary>The name of the spell it was as it left the stack ("a different name than that spell").</summary>
    public string? LastStackName { get; set; }

    /// <summary>What copies of it copy (rule 707.2): its characteristics without an effect that made it an Aura as it returned.</summary>
    public CardDefinition CopiableDefinition => ReturnedAura is null || Zone != Zone.Battlefield ? Definition : CopiedDefinition ?? PrintedDefinition;

    /// <summary>The X chosen when this permanent was cast (its enters abilities use it, rule 107.3m).</summary>
    public int CastX { get; set; }

    /// <summary>As a spell: mana from a Treasure was spent to cast it.</summary>
    public bool PaidWithTreasure { get; set; }

    /// <summary>This permanent was cast for its warp cost (rule 702.185a): "if that creature was cast for its warp cost".</summary>
    public bool CastForWarp { get; set; }

    /// <summary>Exiled by warp's delayed triggered ability (rule 702.185a): a "warped card" in exile. Cleared when it leaves exile.</summary>
    public bool WarpedInExile { get; set; }

    /// <summary>As a spell: its caster promised the gift.</summary>
    public bool GiftPromised { get; set; }

    /// <summary>The opponent a gift was promised to as this was cast (kept as a permanent spell enters the battlefield).</summary>
    public Core.PlayerId? GiftTo { get; set; }

    /// <summary>The named option chosen as it entered ("Khans or Dragons").</summary>
    public string? ChosenOption { get; set; }

    /// <summary>The number chosen as it entered ("as this enters, choose a number").</summary>
    public int? ChosenNumber { get; set; }

    /// <summary>"Note your life total": the last life total noted for this object.</summary>
    public int? NotedLifeTotal { get; set; }

    /// <summary>The chapter a read ahead Saga started on: chapters before it don't trigger (rule 702.155c).</summary>
    public int ReadAheadChapter { get; set; }

    /// <summary>Additional {C} its controller gets whenever this is tapped for {C} (set as continuous effects are worked out).</summary>
    internal int ExtraColorless { get; set; }

    /// <summary>Additional {R} whenever this (a Mountain) is tapped for mana ("until end of turn, whenever you tap a Mountain for mana, add an additional {R}").</summary>
    internal int ExtraRed { get; set; }

    /// <summary>Additional {G} whenever this land is tapped for mana ("whenever enchanted land is tapped for mana, its controller adds an additional {G}", "whenever you tap a Forest for mana, add an additional {G}").</summary>
    internal int ExtraGreen { get; set; }

    /// <summary>Additional {B} whenever this land (a Swamp) is tapped for mana ("whenever you tap a Swamp for mana, add an additional {B}").</summary>
    internal int ExtraBlack { get; set; }

    /// <summary>
    /// By mana type: one more mana of that type whenever this land's ability adds mana of it, for each permanent its controller controls
    /// saying so for its chosen color ("whenever a land's ability causes you to add one or more mana of the chosen color, add an additional
    /// one mana of that color").
    /// </summary>
    internal int[] ExtraIfProduces { get; set; } = new int[6];

    /// <summary>
    /// One more mana of a type it produced whenever this land is tapped for mana, for each tapped permanent saying so ("whenever a player taps
    /// a land for mana, if this creature is tapped, that player adds one mana of any type that land produced"), and whenever this artifact
    /// token is tapped for mana, for each permanent its controller controls saying so ("whenever you tap an artifact token for mana, add one
    /// mana of any type that artifact token produced").
    /// </summary>
    internal int ExtraWhileWatchersTapped { get; set; }

    /// <summary>"If you tap a permanent for mana, it produces three times as much of that mana instead": 3 to the power of such effects.</summary>
    internal int ManaMultiplier { get; set; } = 1;

    /// <summary>Exiled face down: only the players in <see cref="KnownTo"/> may look at it (rule 406.3).</summary>
    public bool FaceDown { get; set; }

    /// <summary>
    /// A face-down spell or permanent (cast face down with morph, rule 708): it's a 2/2 creature with no name, text, types besides creature,
    /// or mana cost (708.2), and only its controller (and players in <see cref="KnownTo"/>) may look at it (708.5).
    /// </summary>
    public bool TurnedFaceDown
    {
        get => _turnedFaceDown;
        set
        {
            _turnedFaceDown = value;
            // Turned over, every card of a merged permanent is (rule 731.2f).
            if (Merged is { } merged) Merged = merged.Select(m => m with { FaceDown = value }).ToList();
        }
    }

    private bool _turnedFaceDown;

    /// <summary>Put onto the battlefield face down by a manifest (rule 701.40a): a creature card can be turned face up for its mana cost.</summary>
    public bool Manifested { get; set; }

    /// <summary>Put onto the battlefield face down by cloaking (rule 701.58a): a 2/2 with ward {2}; a creature card can be turned face up for its mana cost (701.58b).</summary>
    public bool Cloaked { get; set; }

    /// <summary>The turn it was last turned face up on the battlefield (0: not since it got there).</summary>
    public int TurnedFaceUpOnTurn { get; set; }

    /// <summary>The X paid to turn it face up (a disguise cost with {X}).</summary>
    public int TurnedFaceUpX { get; set; }

    /// <summary>Suspected (rule 701.60c): it has menace and "This creature can't block" for as long as it's suspected; it stops being suspected when it leaves the battlefield.</summary>
    public bool Suspected { get; set; }

    /// <summary>The characteristics of a face-down spell or permanent (rule 708.2a).</summary>
    /// <summary>A face-down permanent with other characteristics than a 2/2 creature ("face down … It's a Forest land").</summary>
    internal CardDefinition? FaceDownAs { get; set; }

    public static readonly CardDefinition FaceDownCreature = new() { Name = "Face-down creature", Types = CardType.Creature, Power = 2, Toughness = 2 };

    /// <summary>A face-down spell cast with disguise, or a cloaked permanent: a 2/2 creature with ward {2} (rules 702.168a, 701.58a).</summary>
    public static readonly CardDefinition FaceDownWardCreature = new() { Name = "Face-down creature", Types = CardType.Creature, Power = 2, Toughness = 2, WardMana = Mana.ManaCost.Parse("{2}") };

    /// <summary>
    /// Players who know this card although where it is hides it from them: in a hand (besides its owner), in a library,
    /// or exiled face down. A player learns it by looking at it or when it's revealed, and keeps knowing it as it moves
    /// from where they could see it, until its place is lost to them: its library is shuffled, or it's put among other
    /// cards in an order they don't see (rule 401.4).
    /// </summary>
    public HashSet<PlayerId> KnownTo { get; } = new();

    /// <summary>Whether <paramref name="viewer"/> may see this card's face where it is now.</summary>
    public bool IsVisibleTo(PlayerId viewer) => Zone switch
    {
        Zone.Hand => Owner == viewer || KnownTo.Contains(viewer),
        Zone.Library => KnownTo.Contains(viewer),
        _ when TurnedFaceDown => Controller == viewer || KnownTo.Contains(viewer),
        _ => !FaceDown || KnownTo.Contains(viewer),
    };

    /// <summary>As a spell: it can't be countered (mana with that rider was spent on it).</summary>
    public bool Uncounterable { get; set; }

    /// <summary>Turn the modes of its "once each turn" modal ability were last chosen.</summary>
    public int ModesTurn { get; set; } = -1;

    /// <summary>Turn number when it last left the battlefield (for "put there from the battlefield this turn").</summary>
    public int LeftBattlefieldTurn { get; set; } = -1;

    /// <summary>Ward costs granted by other permanents (recomputed with continuous effects).</summary>
    internal List<Mana.ManaCost> GrantedWards { get; } = new();
    /// <summary>Wards that cost life, granted by static abilities.</summary>
    internal List<int> GrantedWardLives { get; } = new();

    /// <summary>Gains haste until end of turn as it enters (mana rider).</summary>
    public bool HasteOnEnter { get; set; }
    public Zone Zone { get; set; }

    public bool Tapped { get; set; }

    /// <summary>The turn it last became tapped, and how many times it became tapped that turn ("for the first time each turn").</summary>
    public int TapTurn { get; set; } = -1;
    public int TapsThisTurn { get; set; }
    public int Damage { get; set; }

    /// <summary>Excess damage this object was dealt (rule 120.4a): the turn, its version then, and the total that turn.</summary>
    public (int Turn, int Version, int Amount) ExcessDamageThisTurn { get; set; }

    /// <summary>
    /// True once the controller has controlled this permanent continuously since their most recent
    /// turn began. Creatures without it are "summoning sick" (rule 302.6).
    /// </summary>
    public bool ControlledSinceTurnStart { get; set; }

    /// <summary>The controllers of the sources that dealt this permanent damage, by turn and object version ("a creature dealt damage this turn by a source you controlled").</summary>
    public List<(int Turn, int Version, PlayerId Controller)> DamagedThisTurnBy { get; } = new();

    /// <summary>Dealt damage by a source with deathtouch since the last state-based action check (rule 704.5h).</summary>
    public bool DamagedByDeathtouch { get; set; }

    /// <summary>
    /// Incremented every time the card changes zones: after that it is a new object (rule 400.7), so targets and
    /// effects that referred to the old one no longer apply.
    /// </summary>
    public int Version { get; internal set; }

    public Dictionary<CounterKind, int> Counters { get; } = new();

    /// <summary>This card is its owner's commander (the designation follows it across zones, rule 903.3).</summary>
    public bool IsCommander
    {
        get => IsCommanderCard || Merged is { } merged && merged.Any(m => m.Card.IsCommanderCard); // rule 903.3: a merged permanent with one is a commander
        init => IsCommanderCard = value;
    }

    /// <summary>The card itself is a commander (<see cref="IsCommander"/>: or the permanent it is part of has one).</summary>
    public bool IsCommanderCard { get; private init; }

    /// <summary>The permanent this Aura or Equipment is attached to (rule 701.3).</summary>
    public CardId? AttachedTo { get; set; }

    /// <summary>The player this Aura is attached to ("Enchant player", rule 303.4).</summary>
    public PlayerId? AttachedPlayer { get; set; }

    // Continuous-effect modifications, recomputed by the engine (layer 7c and keyword grants in layer 6).
    internal int PowerBonus { get; set; }
    internal int ToughnessBonus { get; set; }
    internal HashSet<Keyword> GrantedKeywords { get; } = new();
    internal HashSet<Keyword> LostKeywords { get; } = new();

    /// <summary>Damage static abilities prevent to it ("prevent all noncombat damage that would be dealt to equipped creature").</summary>
    public StaticDamagePrevention StaticDamagePrevention { get; internal set; }

    /// <summary>"If a source would deal damage to you or a creature you control, prevent N of that damage": how much its static abilities prevent now.</summary>
    public int PreventsFromEachSource { get; internal set; }

    /// <summary>"Its activated abilities can't be activated" applies to it (mana abilities too).</summary>
    public bool AbilitiesCantBeActivated { get; internal set; }

    /// <summary>
    /// "Activated abilities of [this] cost {N} more to activate", for its "{T}: Add …" abilities: that mana is paid as the ability is
    /// activated, so they can't be tapped as part of another payment.
    /// </summary>
    public int ManaAbilityTax { get; internal set; }

    /// <summary>Times each of its activated abilities (by index) was activated this turn.</summary>
    public Dictionary<int, int> ActivationsThisTurn { get; } = new();

    /// <summary>Supertypes given by effects ("your Ring-bearer is legendary").</summary>
    internal Supertype GrantedSupertypes { get; set; }

    /// <summary>Players whose creatures can't block it this turn ("can't be blocked by creatures that player controls").</summary>
    internal HashSet<Core.PlayerId> UnblockableBy { get; } = new();

    /// <summary>Blockers matching one of these can't block it ("can't be blocked by creatures with power 2 or less"), from effects.</summary>
    internal List<Abilities.ObjectFilter> BlockRestrictions { get; } = new();

    /// <summary>What must block it if able ("must be blocked by a Horror if able").</summary>
    internal List<Abilities.ObjectFilter> BlockDemands { get; } = new();

    /// <summary>Attackers matching one of these it can't block ("can't block Detectives"), from static abilities.</summary>
    internal List<Abilities.ObjectFilter> CantBlockMatching { get; } = new();

    /// <summary>Keywords this spell gained on the stack ("that spell gains deathtouch and lifelink").</summary>
    public HashSet<Keyword> SpellKeywords { get; } = new();

    /// <summary>Players it can't attack ("can't attack you"), from static abilities.</summary>
    internal HashSet<Core.PlayerId> CantAttackPlayers { get; } = new();

    /// <summary>Players whose creatures it can't block ("can't block creatures you control"), from static abilities.</summary>
    internal HashSet<Core.PlayerId> CantBlockCreaturesOf { get; } = new();

    /// <summary>Players it has protection from (rule 702.16j), and "protection from Ring-bearers".</summary>
    internal HashSet<Core.PlayerId> ProtectedFromPlayers { get; } = new();
    internal bool ProtectedFromRingBearers { get; set; }

    /// <summary>"Enchanted creature has protection from the chosen color. This effect doesn't remove this Aura": each color and the Aura that gives it.</summary>
    internal List<(string Color, CardId Aura)> AuraColorProtections { get; } = new();

    /// <summary>
    /// An Aura that returned the card it enchanted from a graveyard ("enchant creature put onto the battlefield with this Aura"): this Aura's
    /// version then, and the creature (card, version).
    /// </summary>
    public (int AuraVersion, CardId Creature, int CreatureVersion)? Animated { get; set; }

    /// <summary>An enchantment that became an Aura with an enchant ability of its own ("it becomes an Aura with enchant creature"): its version then and that ability.</summary>
    public (int Version, Abilities.TargetSpec Enchant)? BecameAura { get; set; }

    /// <summary>A token copy of a card that wasn't on the battlefield (an exiled card): that card and its version then ("return the exiled card").</summary>
    public (CardId Card, int Version)? CopiedFromCard { get; set; }

    /// <summary>It is its controller's Ring-bearer (kept current by the engine).</summary>
    internal bool IsRingBearerNow { get; set; }

    /// <summary>Players goading it through static abilities ("enchanted creature is goaded").</summary>
    internal HashSet<Core.PlayerId> StaticGoaders { get; } = new();

    /// <summary>It has "This creature can't attack its owner".</summary>
    internal bool CantAttackOwner { get; set; }

    /// <summary>A static ability of another permanent says it can't be sacrificed (recomputed with continuous effects).</summary>
    internal bool StaticCantBeSacrificed { get; set; }

    /// <summary>An effect gives it "Untap this during each other player's untap step" (recomputed with continuous effects).</summary>
    internal bool UntapsDuringOthersUntapSteps { get; set; }

    /// <summary>Players whose opponents can't target this permanent, from static abilities ("your opponents control"; recomputed with continuous effects).</summary>
    internal List<Core.PlayerId> StaticUntargetableByOpponentsOf { get; } = new();

    /// <summary>Players this creature can't attack, nor planeswalkers they control.</summary>
    internal HashSet<Core.PlayerId> CantAttackPlayersAndPlaneswalkers { get; } = new();

    /// <summary>Its supertypes now.</summary>
    public Supertype Supertypes => (Definition.NotLegendaryIfToken && (Definition.IsToken || PrintedDefinition.IsToken) ? Definition.Supertypes & ~Supertype.Legendary : Definition.Supertypes)
                                   | GrantedSupertypes | (StaticLegendary ? Supertype.Legendary : 0) | (StaticSnow ? Supertype.Snow : 0);

    /// <summary>A static ability makes it legendary ("is a legendary Soldier in addition to its other types"), set with its other type changes (layer 4).</summary>
    internal bool StaticLegendary { get; set; }
    internal bool StaticSnow { get; set; }
    internal HashSet<string> GrantedSubtypes { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Base power/toughness from a characteristic-defining ability (rule 604.3).</summary>
    internal int? BasePowerOverride { get; set; }
    internal int? BaseToughnessOverride { get; set; }

    // Layers 4–6, recomputed: type, subtype, color and name changes, granted or lost abilities, granted mana.
    internal CardType? TypesOverride { get; set; }
    internal CardType GrantedTypes { get; set; }
    internal IReadOnlyList<string>? SubtypesOverride { get; set; }
    internal IReadOnlyList<string>? ColorsOverride { get; set; }
    internal string? NameOverride { get; set; }
    internal bool LosesAbilities { get; set; }

    /// <summary>
    /// An effect set its land subtype (rule 305.7): it loses the abilities from its rules text (and its old land types' mana
    /// abilities) and has the mana ability of each basic land type it has now. Abilities granted by effects stay.
    /// </summary>
    internal bool LosesTextAbilities { get; set; }

    /// <summary>An effect made it lose all abilities except mana abilities: those of its rules text that aren't mana abilities don't count.</summary>
    internal bool LosesNonManaAbilities { get; set; }

    /// <summary>
    /// It entered under an effect that takes away the abilities of its rules text (a land whose type is set, "lands lose all abilities"), so
    /// the ones that change how it enters ("enters tapped", "as this land enters, choose …") didn't apply (rule 614.12).
    /// </summary>
    internal bool EnteredWithoutItsRules { get; set; }

    /// <summary>
    /// It has the abilities of its rules text: no effect made it lose all its abilities, nor the abilities from its rules text
    /// (a land whose subtype an effect set, rule 305.7). Static rules of the card itself apply only then.
    /// </summary>
    /// <remarks>A Class below the level section its card-wide rules are printed in doesn't have them yet (rule 716.2c).</remarks>
    public bool HasTextAbilities => !LosesAbilities && !LosesTextAbilities && !LosesNonManaAbilities && (Definition.CardRulesClassLevel <= 1 || ClassLevel >= Definition.CardRulesClassLevel);

    /// <summary>The replacement and prevention effects of its rules text it has now: none once it lost those abilities.</summary>
    public Replacements Replaces => HasTextAbilities ? Definition.Replaces | GrantedReplaces : GrantedReplaces;

    /// <summary>Rule-changing effects it gained from an effect ("he gains 'You may play lands from your graveyard'", layer 6).</summary>
    internal Replacements GrantedReplaces { get; set; }
    internal List<AbilityDefinition> GrantedAbilities { get; } = new();
    internal List<ManaOption> GrantedManaOptions { get; } = new();

    /// <summary>How many times it has "if a creature dying causes a triggered ability of this creature or an emblem you own to trigger, …".</summary>
    internal int DyingTriggerBonus { get; set; }

    /// <summary>
    /// Its timestamp as a permanent (rule 613.7d–e): given as it enters the battlefield and again when it becomes
    /// attached to something; 0 until the engine assigns one.
    /// </summary>
    public long Timestamp { get; internal set; }

    /// <summary>"Permanents you control gain hexproof from blue and from black until end of turn": the colors, and the turn.</summary>
    public (int Turn, IReadOnlyList<string> Colors) HexproofFromColorsThisTurn { get; set; } = (-1, Array.Empty<string>());

    /// <summary>"It can't be the target of spells or abilities your opponents control this turn": the player whose opponents can't, and the turn.</summary>
    public List<(Core.PlayerId Player, int Turn)> UntargetableByOpponentsOf { get; } = new();

    /// <summary>When it last came under its current controller's control (it entered, or its control changed): for echo (rule 702.30a).</summary>
    public long ControlStamp { get; set; }

    /// <summary>Its impending cost was paid as it was cast (rule 702.176a).</summary>
    public bool Impended { get; set; }

    /// <summary>The creature this Equipment was attached to with reconfigure: while it stays attached to it, it isn't a creature (rule 702.151b).</summary>
    public CardId? ReconfiguredTo { get; set; }

    /// <summary>Its offspring cost was paid as it was cast (rule 702.175a).</summary>
    public bool OffspringPaid { get; set; }

    /// <summary>"Creatures you control are every creature type", also as a spell and a card outside the battlefield (layer 4).</summary>
    internal bool EveryCreatureType { get; set; }

    /// <summary>An effect gave it all creature types ("gains all creature types until end of turn", layer 4).</summary>
    internal bool EffectEveryCreatureType { get; set; }

    /// <summary>An effect made it lose all creature types ("loses all creature types until end of turn", layer 4): changeling no longer gives them.</summary>
    internal bool LostCreatureTypes { get; set; }

    /// <summary>"Creatures you control are the chosen type in addition to their other types", also as a spell and a card outside the battlefield.</summary>
    internal IReadOnlyCollection<string> ChosenCreatureTypes { get; set; } = Array.Empty<string>();

    /// <summary>The source whose "put onto the battlefield" effect put this permanent there ("if it wasn't put onto the battlefield with this ability").</summary>
    public CardId? PutOntoBattlefieldBy { get; set; }

    /// <summary>What the card was like the last time it was on the battlefield (rule 608.2h, last known information).</summary>
    public LastKnown? LastKnownInfo { get; internal set; }

    /// <summary>The permanent (object version) this was attached to until that permanent left the battlefield ("an Equipment that was attached to it").</summary>
    public (CardId Card, int Version)? FormerHost { get; internal set; }

    /// <summary>Last known information of each object (version) this card was on the battlefield, by version.</summary>
    private readonly Dictionary<int, LastKnown> _lastKnownByVersion = new();

    /// <summary>
    /// How the object <paramref name="version"/> of this card last existed on the battlefield, if it was a permanent that left it
    /// (rule 608.2h): kept for each object, so a card that came back and left again still has the earlier object's.
    /// </summary>
    public LastKnown? LastKnownOf(int version) => _lastKnownByVersion.GetValueOrDefault(version);

    /// <summary>The object (id, version) whose effect created this token, for "tokens created with this creature".</summary>
    public (CardId Source, int Version)? CreatedBy { get; set; }

    /// <summary>The permanent (id, version) that exiled this card "with it" (for "the exiled card").</summary>
    public (CardId Source, int Version)? ExiledWith
    {
        get => _exiledWith;
        set
        {
            _exiledWith = value;
            ExiledWithOrder = value is null ? 0 : ++s_exiledWithOrder;
            // The cards that left the battlefield as one permanent with it were exiled with the same thing.
            if (value is not null && LeftWith is { } left && left.Version == Version)
                foreach (var (part, version) in left.Others)
                    if (part.Version == version && part.Zone == Zone.Exile) part.ExiledWith = value;
        }
    }

    private (CardId Source, int Version)? _exiledWith;
    private static long s_exiledWithOrder;

    /// <summary>When it was exiled with its <see cref="ExiledWith"/> permanent, for "the last card exiled with it" (larger is later).</summary>
    public long ExiledWithOrder { get; private set; }

    /// <summary>It entered the battlefield by being played as a land (rule 305.1), not put there by an effect.</summary>
    public bool EnteredPlayed { get; set; }

    /// <summary>The zone it came from the last time it changed zones ("a permanent that entered from a graveyard").</summary>
    public Zone EnteredFrom { get; set; }

    /// <summary>Turn number when it last changed zones.</summary>
    public int ZoneChangedTurn { get; set; }

    /// <summary>The permanent (and its version) whose exploit sacrificed this creature, if any.</summary>
    public (CardId Card, int Version)? ExploitedBy { get; set; }

    /// <summary>Was attacking when it last left the battlefield.</summary>
    public bool WasAttacking { get; set; }

    /// <summary>It was blocking when it last left the battlefield.</summary>
    public bool WasBlocking { get; set; }

    /// <summary>Resolutions of each of its abilities this turn (for "if this is the second time this ability has resolved").</summary>
    public Dictionary<AbilityDefinition, int> ResolvedThisTurn { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Was cast (from any zone) — for "if you cast it".</summary>
    public bool WasCast { get; set; }

    /// <summary>Was cast from its owner's hand (for "if you cast it from your hand").</summary>
    public bool CastFromHand { get; set; }

    /// <summary>It was the first spell its caster cast this game ("if this spell is the first spell you've cast this game").</summary>
    public bool FirstSpellOfGame { get; set; }

    /// <summary>As a spell: it gained rebound ("it gains rebound").</summary>
    public bool GainedRebound { get; set; }

    public Card(CardId id, CardDefinition definition, PlayerId owner)
    {
        Id = id;
        PrintedDefinition = definition;
        Owner = owner;
        Controller = owner;
        BaseController = owner;
        Zone = Zone.Library;
    }

    public string Name => NameOverride ?? Definition.Name;

    // Characteristics are read through these so continuous effects (layers) apply everywhere.
    public CardType Types => (TypesOverride ?? Definition.Types) | GrantedTypes;

    /// <summary>Its abilities now: printed ones (unless it lost them) plus granted ones. Indices match <c>ActivateAbility.Index</c>.</summary>
    public IReadOnlyList<AbilityDefinition> Abilities =>
        ExileGrantedAbilities.Count > 0 && Zone == Zone.Exile && ExileGrantedAbilities.Any(g => g.Version == Version)
            ? AtClassLevel(Definition.Abilities).Concat(ExileGrantedAbilities.Where(g => g.Version == Version).Select(g => g.Ability)).ToList()
        : LosesAbilities || LosesTextAbilities ? GrantedAbilities
        : LosesNonManaAbilities ? AtClassLevel(Definition.Abilities).Where(Game.IsManaAbilityDefinition).Concat(GrantedAbilities).ToList()
        : GrantedAbilities.Count == 0 ? AtClassLevel(Definition.Abilities)
        : AtClassLevel(Definition.Abilities).Concat(GrantedAbilities).ToList();

    /// <summary>
    /// Abilities an effect gave this card in exile ("that nonland card gains …"), with the object version they belong to: they last while it
    /// remains that object in exile.
    /// </summary>
    internal List<(int Version, AbilityDefinition Ability)> ExileGrantedAbilities { get; } = new();

    /// <summary>
    /// Whether the player whose speed counts for its "Max speed —" abilities has max speed (rule 702.178a): set by the game
    /// (<c>RefreshMaxSpeed</c>) for cards with such abilities.
    /// </summary>
    public bool HasMaxSpeed { get; set; }

    /// <summary>Its class level (rule 716.3): 1 as it enters the battlefield, raised by its level abilities; 0 elsewhere.</summary>
    public int ClassLevel { get; set; }

    /// <summary>Without the level sections above its class level (rule 716.2c).</summary>
    private IReadOnlyList<AbilityDefinition> AtClassLevel(IReadOnlyList<AbilityDefinition> abilities)
    {
        bool above = false;
        foreach (var a in abilities) if ((a.ClassLevel > 1 && a.ClassLevel > ClassLevel) || (a.MaxSpeed && !HasMaxSpeed)) { above = true; break; }
        return above ? abilities.Where(a => (a.ClassLevel <= 1 || a.ClassLevel <= ClassLevel) && (!a.MaxSpeed || HasMaxSpeed)).ToList() : abilities;
    }

    /// <summary>Colors now (W, U, B, R, G).</summary>
    public IReadOnlyList<string> Colors => AddedColors is { Count: > 0 } added
        ? (EverythingColorless ? Array.Empty<string>() : ColorsOverride ?? Definition.ColorList).Concat(added).Distinct().ToList()
        : EverythingColorless ? Array.Empty<string>() : ColorsOverride ?? Definition.ColorList;

    /// <summary>A land whose mana abilities produce {B} instead of any other type and amount (kept current by the engine).</summary>
    internal bool ProducesBlackInstead { get; set; }

    /// <summary>A land whose mana abilities produce one {C} instead when they would produce two or more mana (kept current by the engine).</summary>
    internal bool ProducesColorlessIfTwoOrMore { get; set; }

    /// <summary>A card off the battlefield (or a spell) made colorless by "all cards that aren't on the battlefield, spells, … are colorless".</summary>
    internal bool EverythingColorless { get; set; }

    /// <summary>Colors every object has in addition to its own, wherever it is ("all cards, spells and permanents are the chosen color too").</summary>
    internal IReadOnlyList<string>? AddedColors { get; set; }
    /// <summary>Base power and toughness (rule 208.3: after characteristic-setting effects, before modifications and counters).</summary>
    public int BasePower => BasePowerOverride ?? Definition.Power ?? 0;
    public int BaseToughness => BaseToughnessOverride ?? Definition.Toughness ?? 0;

    public int Power => PowerToughnessSwitched ? UnswitchedToughness : UnswitchedPower;
    public int Toughness => PowerToughnessSwitched ? UnswitchedPower : UnswitchedToughness;

    private int UnswitchedPower => (BasePowerOverride ?? Definition.Power ?? 0) + PowerBonus + CounterCount(CounterKind.PlusOnePlusOne) - CounterCount(CounterKind.MinusOneMinusOne);
    private int UnswitchedToughness => (BaseToughnessOverride ?? Definition.Toughness ?? 0) + ToughnessBonus + CounterCount(CounterKind.PlusOnePlusOne) - CounterCount(CounterKind.MinusOneMinusOne) - CounterCount(CounterKind.MinusZeroMinusOne);

    /// <summary>Its power and toughness are switched (layer 7d, after every other change, rule 613.4d): an odd number of switch effects.</summary>
    public bool PowerToughnessSwitched { get; set; }

    public int CounterCount(CounterKind kind) => Counters.GetValueOrDefault(kind);

    public bool Is(CardType type) => (Types & type) != 0;

    public bool IsCreature => Is(CardType.Creature);
    public bool IsArtifact => Is(CardType.Artifact);

    /// <summary>Has this subtype (changelings have every creature type).</summary>
    public bool HasSubtype(string subtype) =>
        ((SubtypesOverride ?? Definition.Subtypes).Contains(subtype, StringComparer.OrdinalIgnoreCase) || GrantedSubtypes.Contains(subtype)
         || (((Has(Keyword.Changeling) && !LostCreatureTypes) || (((EveryCreatureType && !LostCreatureTypes) || EffectEveryCreatureType) && IsCreature)) && !NonCreatureSubtypes.Contains(subtype))
         || (IsCreature && ChosenCreatureTypes.Contains(subtype, StringComparer.OrdinalIgnoreCase)))
        && (TypesOverride is null || SubtypeFitsTypes(subtype));

    /// <summary>
    /// An object can't have a subtype that doesn't correspond to one of its card types (rule 205.3d): a permanent an
    /// effect turns into a land keeps its land types but loses its creature types.
    /// </summary>
    private bool SubtypeFitsTypes(string subtype) =>
        LandTypes.Contains(subtype) ? Is(CardType.Land)
        : ArtifactTypes.Contains(subtype) ? Is(CardType.Artifact)
        : EnchantmentTypes.Contains(subtype) ? Is(CardType.Enchantment)
        : SpellTypes.Contains(subtype) ? Is(CardType.Instant) || Is(CardType.Sorcery)
        : subtype.Equals("Siege", StringComparison.OrdinalIgnoreCase) ? Is(CardType.Battle)
        : PlaneswalkerTypes.Contains(subtype) ? Is(CardType.Planeswalker)
        : Is(CardType.Creature) || Is(CardType.Kindred);

    private static readonly HashSet<string> LandTypes = new(StringComparer.OrdinalIgnoreCase)
        { "Plains", "Island", "Swamp", "Mountain", "Forest", "Desert", "Gate", "Lair", "Locus", "Mine", "Power-Plant", "Tower", "Urza's", "Cave", "Sphere", "Town", "Planet" };

    /// <summary>Every land type that isn't a basic one (rule 205.3i).</summary>
    public static IReadOnlyList<string> NonbasicLandTypes { get; } = LandTypes.Except(new[] { "Plains", "Island", "Swamp", "Mountain", "Forest" }).OrderBy(t => t, StringComparer.Ordinal).ToList();

    private static readonly HashSet<string> ArtifactTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Equipment", "Vehicle", "Treasure", "Food", "Clue", "Blood", "Gold", "Fortification", "Contraption", "Attraction", "Powerstone", "Map",
        "Incubator", "Book", "Junk", "Spacecraft", "Bobblehead", "Lander",
    };

    private static readonly HashSet<string> EnchantmentTypes = new(StringComparer.OrdinalIgnoreCase)
        { "Aura", "Saga", "Shrine", "Curse", "Cartouche", "Class", "Room", "Rune", "Background", "Case", "Role", "Shard" };

    private static readonly HashSet<string> SpellTypes = new(StringComparer.OrdinalIgnoreCase) { "Adventure", "Arcane", "Lesson", "Trap", "Omen" };

    /// <summary>Planeswalker types (rule 205.3j), kept apart from creature types: an animated planeswalker that becomes a Frog keeps its planeswalker type.</summary>
    private static readonly HashSet<string> PlaneswalkerTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ajani", "Aminatou", "Angrath", "Arlinn", "Ashiok", "Bahamut", "Basri", "Bolas", "Calix", "Chandra", "Comet", "Dack", "Dakkon",
        "Daretti", "Davriel", "Dihada", "Domri", "Dovin", "Ellywick", "Elminster", "Elspeth", "Estrid", "Freyalise", "Garruk", "Gideon",
        "Grist", "Guff", "Huatli", "Jace", "Jared", "Jaya", "Jeska", "Kaito", "Karn", "Kasmina", "Kaya", "Kiora", "Koth", "Liliana",
        "Lolth", "Lukka", "Minsc", "Mordenkainen", "Nahiri", "Narset", "Niko", "Nissa", "Nixilis", "Oko", "Quintorius", "Ral", "Rowan",
        "Saheeli", "Samut", "Sarkhan", "Serra", "Sivitri", "Sorin", "Szat", "Tamiyo", "Tasha", "Teferi", "Teyo", "Tezzeret", "Tibalt",
        "Tyvar", "Ugin", "Urza", "Venser", "Vivien", "Vraska", "Vronos", "Will", "Windgrace", "Wrenn", "Xenagos", "Yanggu", "Yanling", "Zariel",
    };

    /// <summary>How many creature types it has now (every one, for a changeling: more than any cap).</summary>
    public int CreatureTypeCount =>
        !(IsCreature || Is(CardType.Kindred)) ? 0
        : HasEveryCreatureType ? int.MaxValue
        : CurrentCreatureTypes.Count;

    /// <summary>Whether it has every creature type now (changeling, or an effect saying so).</summary>
    public bool HasEveryCreatureType => ((Has(Keyword.Changeling) || EveryCreatureType) && !LostCreatureTypes) || EffectEveryCreatureType;

    /// <summary>Its creature types now, listed (without the every-creature-type of changeling).</summary>
    public IReadOnlyList<string> CurrentCreatureTypes =>
        CurrentSubtypes.Where(t => !LandTypes.Contains(t) && !ArtifactTypes.Contains(t) && !EnchantmentTypes.Contains(t) && !SpellTypes.Contains(t)
                                   && !PlaneswalkerTypes.Contains(t) && !t.Equals("Siege", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Its subtypes now, after effects that change them (without the every-creature-type of changeling).</summary>
    public IReadOnlyList<string> CurrentSubtypes =>
        (SubtypesOverride ?? Definition.Subtypes).Concat(GrantedSubtypes).Concat(IsCreature ? ChosenCreatureTypes : Array.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase)
        .Where(t => TypesOverride is null || SubtypeFitsTypes(t)).ToList();

    /// <summary>Abilities it has from effects (not printed).</summary>
    public IReadOnlyList<AbilityDefinition> GainedAbilities =>
        ExileGrantedAbilities.Count > 0 && Zone == Zone.Exile
            ? ExileGrantedAbilities.Where(g => g.Version == Version).Select(g => g.Ability).Concat(GrantedAbilities).ToList()
            : GrantedAbilities;

    /// <summary>Whether an effect made it lose its printed abilities.</summary>
    public bool LostAllAbilities => LosesAbilities;

    /// <summary>Whether a subtype is a land type.</summary>
    internal static bool IsLandType(string subtype) => LandTypes.Contains(subtype);

    /// <summary>Which set of subtypes (rule 205.3) a subtype belongs to: land, artifact, enchantment, spell, battle, planeswalker or creature types.</summary>
    private static int SubtypeSet(string subtype) =>
        LandTypes.Contains(subtype) ? 1 : ArtifactTypes.Contains(subtype) ? 2 : EnchantmentTypes.Contains(subtype) ? 3 : SpellTypes.Contains(subtype) ? 4
        : subtype.Equals("Siege", StringComparison.OrdinalIgnoreCase) ? 5 : PlaneswalkerTypes.Contains(subtype) ? 6 : 0;

    /// <summary>
    /// An effect that sets subtypes ("becomes a blue Frog") replaces only the existing subtypes of the same sets as the new ones
    /// (rule 205.1a): a land creature that becomes a Frog is still a Forest.
    /// </summary>
    internal static List<string> ReplaceSubtypes(IEnumerable<string> current, IReadOnlyList<string> set)
    {
        if (set.Count == 0) return new List<string>(); // "loses all subtypes"
        var replaced = set.Select(SubtypeSet).ToHashSet();
        return current.Where(s => !replaced.Contains(SubtypeSet(s))).Concat(set).ToList();
    }

    /// <summary>
    /// Whether a subtype corresponds to one of these card types (rule 205.3d): an effect that sets an object's card types takes away
    /// the subtypes of the types it no longer has ("is a colorless Forest land" leaves no creature types).
    /// </summary>
    internal static bool SubtypeFits(string subtype, CardType types) =>
        LandTypes.Contains(subtype) ? (types & CardType.Land) != 0
        : ArtifactTypes.Contains(subtype) ? (types & CardType.Artifact) != 0
        : EnchantmentTypes.Contains(subtype) ? (types & CardType.Enchantment) != 0
        : SpellTypes.Contains(subtype) ? (types & (CardType.Instant | CardType.Sorcery)) != 0
        : PlaneswalkerTypes.Contains(subtype) ? (types & CardType.Planeswalker) != 0
        : string.Equals(subtype, "Siege", StringComparison.OrdinalIgnoreCase) ? (types & CardType.Battle) != 0
        : (types & (CardType.Creature | CardType.Kindred)) != 0;

    /// <summary>Whether a subtype is a creature type (not a land, artifact, enchantment, spell, battle or planeswalker type).</summary>
    internal static bool IsCreatureType(string subtype) => !NonCreatureSubtypes.Contains(subtype);

    /// <summary>Subtypes that aren't creature types (changeling grants only creature types, rule 702.73a).</summary>
    private static readonly HashSet<string> NonCreatureSubtypes =
        new(LandTypes.Concat(ArtifactTypes).Concat(EnchantmentTypes).Concat(SpellTypes).Concat(PlaneswalkerTypes).Append("Siege"), StringComparer.OrdinalIgnoreCase);

    /// <summary>Color chosen as it entered ("As this enters, choose a color"): W, U, B, R or G.</summary>
    public string? ChosenColor { get; set; }

    /// <summary>The two colors chosen as it entered ("As this enters, choose two colors").</summary>
    public IReadOnlyList<string> ChosenColors { get; set; } = Array.Empty<string>();

    /// <summary>Creature type chosen as it entered.</summary>
    public string? ChosenType { get; set; }

    /// <summary>Names chosen by this object's "choose a card name that hasn't been chosen" ability.</summary>
    public List<string> NamesChosen { get; } = new();

    /// <summary>The creature type was chosen secretly: only its controller sees it until it's revealed.</summary>
    public bool ChosenTypeSecret { get; set; }

    /// <summary>A mana ability as this permanent has it: colors worked out from its controller's permanents and the like.</summary>
    private ManaOption Resolve(ManaOption o)
    {
        var resolved = o.ColorsAmongYourPermanents ? o with { Types = ColorsAmongYourPermanents }
            : o.ColorsAmongGraveyardCards ? o with { Types = ColorsAmongGraveyardCards }
            : o.ColorsAmongLegendaryCreatureCardsInGraveyard ? o with { Types = ColorsAmongGraveyardLegends }
            : o.ColorsAmongExiledWithThis ? o with { Types = ColorsAmongExiledWithThis }
            : o.CommanderIdentity ? o with { Types = CommanderIdentityTypes }
            : o.ColorsOpponentsLandsCouldProduce ? o with { Types = OpponentsLandColors }
            : o.TypesYourLandsCouldProduce || o.ColorsYourBasicLandsCouldProduce ? o with { Types = YourLandTypes }
            : o.ChosenColorMana ? o with { Types = ChosenColor is { } chosen && Mana.ManaTypeExtensions.TryParse(chosen[0], out var chosenType) ? new[] { chosenType } : Array.Empty<Mana.ManaType>() }
            : o;
        // "Remove any number of [kind] counters: add one mana for each": at most as many as it has now.
        if (resolved.RemovesCounters is { } kind) resolved = resolved with { Amount = CounterCount(kind) };
        return resolved;
    }

    /// <summary>
    /// The mana abilities printed on this card (unresolved), for an effect that gives them to another object ("have all activated
    /// abilities of all land cards exiled with this"): a color chosen as it entered doesn't exist for a card that isn't on the battlefield.
    /// </summary>
    public IEnumerable<ManaOption> PrintedManaOptions()
    {
        var types = Definition.ManaFromChosenColor ? Array.Empty<Mana.ManaType>() : Definition.TapForMana;
        if (types.Count > 0 && ManaAmount > 0) yield return new ManaOption(types, ManaAmount, Definition.ManaOnlyFor, Definition.ManaOnlyForAbilitiesToo) { XCostsOnly = Definition.ManaOnlyForXCosts, AnyAbility = Definition.ManaOnlyForAnyAbility };
        foreach (var o in Definition.ExtraManaOptions) yield return o;
        if (Definition.Types.HasFlag(CardType.Land))
            foreach (var (landType, mana) in BasicLandMana)
                if (Definition.Subtypes.Contains(landType, StringComparer.OrdinalIgnoreCase) && !types.Contains(mana))
                    yield return new ManaOption(new[] { mana });
    }

    /// <summary>Its mana abilities now: printed ones (unless lost), with the chosen color, plus granted ones.</summary>
    public IReadOnlyList<ManaOption> ManaOptions
    {
        get
        {
            var options = new List<ManaOption>();
            if (LosesTextAbilities && !LosesAbilities)
            {
                // Its land types were set: only the intrinsic mana abilities of the basic land types it has now (rule 305.7).
                foreach (var (landType, mana) in BasicLandMana)
                    if (HasSubtype(landType)) options.Add(new ManaOption(new[] { mana }));
            }
            else if (!LosesAbilities)
            {
                var types = Definition.ManaFromChosenColor && ChosenColor is { } color && Mana.ManaTypeExtensions.TryParse(color[0], out var type)
                    ? new[] { type }
                    : Definition.ManaAlsoChosenColor && ChosenColor is { } also && Mana.ManaTypeExtensions.TryParse(also[0], out var alsoType)
                        ? Definition.TapForMana.Append(alsoType).Distinct().ToList()
                    : Definition.TapForMana;
                if (types.Count > 0 && ManaAmount > 0) options.Add(new ManaOption(types, ManaAmount, Definition.ManaOnlyFor, Definition.ManaOnlyForAbilitiesToo) { XCostsOnly = Definition.ManaOnlyForXCosts, AnyAbility = Definition.ManaOnlyForAnyAbility });
                options.AddRange(Definition.ExtraManaOptions.Select((o, i) =>
                {
                    var resolved = Resolve(o);
                    // An ability that can't add mana now keeps its place (abilities are numbered) but adds none.
                    return resolved.Types.Count == 0 || InactiveManaOptions.Contains(i) ? resolved with { Amount = 0, OneOfEach = false } : resolved;
                }));
                // A land with a basic land type has that type's mana ability (rule 305.6), also when an effect gives it the type.
                if (Is(CardType.Land))
                    foreach (var (landType, mana) in BasicLandMana)
                        if (HasSubtype(landType) && !Definition.Subtypes.Contains(landType, StringComparer.OrdinalIgnoreCase) && !types.Contains(mana))
                            options.Add(new ManaOption(new[] { mana }));
            }
            // Granted ones read "this" as this permanent too ("have all activated abilities of all land cards exiled with this").
            options.AddRange(GrantedManaOptions.Select(o => Resolve(o) is var r && r.Types.Count == 0 ? r with { Amount = 0, OneOfEach = false } : r));
            // "If a land is tapped for mana, it produces {B} instead of any other type and amount" (a replacement of what its mana abilities
            // produce; their costs and spending restrictions stay). Applied before the mana doublers, the order its controller would pick, and
            // before the additional mana of triggered mana abilities, which it doesn't replace.
            if (ProducesBlackInstead)
                for (int i = 0; i < options.Count; i++)
                    if (options[i].Produces > 0)
                        options[i] = options[i] with
                        {
                            Types = new[] { Mana.ManaType.Black }, Amount = 1, Times = 1, OneOfEach = false, Combination = false, ChosenColorMana = false,
                            ColorsAmongYourPermanents = false, ColorsAmongMatching = null, ColorsAmongLegendaryCreatureCardsInGraveyard = false, ColorsAmongGraveyardCards = false,
                            ColorsAmongExiledWithThis = false, CommanderIdentity = false, ColorsOpponentsLandsCouldProduce = false,
                            TypesYourLandsCouldProduce = false, ColorsYourBasicLandsCouldProduce = false,
                        };
            // "If a land is tapped for two or more mana, it produces {C} instead of any other type and amount": before the mana doublers,
            // the order its controller would pick (one mana doubled stays two).
            if (ProducesColorlessIfTwoOrMore)
                for (int i = 0; i < options.Count; i++)
                    if (options[i].Produces >= 2)
                        options[i] = options[i] with
                        {
                            Types = new[] { Mana.ManaType.Colorless }, Amount = 1, Times = 1, OneOfEach = false, Combination = false, ChosenColorMana = false,
                            ColorsAmongYourPermanents = false, ColorsAmongMatching = null, ColorsAmongLegendaryCreatureCardsInGraveyard = false, ColorsAmongGraveyardCards = false,
                            ColorsAmongExiledWithThis = false, CommanderIdentity = false, ColorsOpponentsLandsCouldProduce = false,
                            TypesYourLandsCouldProduce = false, ColorsYourBasicLandsCouldProduce = false,
                        };
            if (ManaMultiplier > 1)
                for (int i = 0; i < options.Count; i++)
                    options[i] = options[i].OneOfEach || options[i].Combination ? options[i] with { Times = options[i].Times * ManaMultiplier }
                        : options[i].RemovesCounters is not null ? options[i] : options[i] with { Amount = options[i].Amount * ManaMultiplier };
            // A triggered mana ability adding an additional {C} whenever it's tapped for {C} (rule 605.1b), part of the same activation here.
            if (ExtraColorless > 0)
                for (int i = 0; i < options.Count; i++)
                    if (options[i].Produces > 0 && options[i].Types.Count == 1 && options[i].Types[0] == Mana.ManaType.Colorless && !options[i].Combination)
                        options[i] = options[i] with { Amount = options[i].Amount + ExtraColorless };
            // The additional {R} for a Mountain whose ability adds only {R} is part of the same activation here; others get it as they are tapped.
            if (ExtraRed > 0)
                for (int i = 0; i < options.Count; i++)
                    if (options[i].Produces > 0 && options[i].Types.Count == 1 && options[i].Types[0] == Mana.ManaType.Red && !options[i].Combination)
                        options[i] = options[i] with { Amount = options[i].Amount + ExtraRed };
            if (ExtraGreen > 0)
                for (int i = 0; i < options.Count; i++)
                    if (options[i].Produces > 0 && options[i].Types.Count == 1 && options[i].Types[0] == Mana.ManaType.Green && !options[i].Combination)
                        options[i] = options[i] with { Amount = options[i].Amount + ExtraGreen };
            if (ExtraBlack > 0)
                for (int i = 0; i < options.Count; i++)
                    if (options[i].Produces > 0 && options[i].Types.Count == 1 && options[i].Types[0] == Mana.ManaType.Black && !options[i].Combination)
                        options[i] = options[i] with { Amount = options[i].Amount + ExtraBlack };
            // "An additional one mana of the chosen color" for an ability adding only that color: part of the same activation.
            if (ExtraIfProduces.Any(n => n > 0))
                for (int i = 0; i < options.Count; i++)
                    if (options[i].Produces > 0 && options[i].Types.Count == 1 && !options[i].Combination && ExtraIfProduces[(int)options[i].Types[0]] is var more and > 0)
                        options[i] = options[i] with { Amount = options[i].Amount + more };
            // Of a single type, the additional mana can only be that type: part of the same activation here; others get it as they are tapped.
            if (ExtraWhileWatchersTapped > 0)
                for (int i = 0; i < options.Count; i++)
                    if (options[i].Produces > 0 && options[i].Types.Count == 1 && !options[i].Combination)
                        options[i] = options[i] with { Amount = options[i].Amount + ExtraWhileWatchersTapped };
            // A plain ability adding one mana of another type: the additional {R}/{G}/{B} it gets as it's tapped is part of what
            // it produces, so paying a cost with it can count on that mana (Game.Priority adds it then only for other abilities).
            if (ExtraRed + ExtraGreen + ExtraBlack > 0)
                for (int i = 0; i < options.Count; i++)
                {
                    var o = options[i];
                    if (o is not { Produces: 1, Amount: 1, Times: 1, Combination: false, OneOfEach: false, OnlyFor: null, Rider: ManaRider.None, RemovesCounters: null,
                                   EquipOnly: false, AbilitiesOnly: false, AnyAbility: false, ForUnlock: false, ForFaceUp: false, CantPayGeneric: false,
                                   XCostsOnly: false, ChosenColorMana: false, ColorsAmongYourPermanents: false, ColorsAmongMatching: null,
                                   ColorsAmongLegendaryCreatureCardsInGraveyard: false, ColorsAmongGraveyardCards: false, CommanderIdentity: false, ColorsOpponentsLandsCouldProduce: false,
                                   TypesYourLandsCouldProduce: false, ColorsYourBasicLandsCouldProduce: false, WhenNextCast: null } || o.Types.Count != 1) continue;
                    var types = new List<Mana.ManaType> { o.Types[0] };
                    if (o.Types[0] != Mana.ManaType.Red) types.AddRange(Enumerable.Repeat(Mana.ManaType.Red, ExtraRed));
                    if (o.Types[0] != Mana.ManaType.Green) types.AddRange(Enumerable.Repeat(Mana.ManaType.Green, ExtraGreen));
                    if (o.Types[0] != Mana.ManaType.Black) types.AddRange(Enumerable.Repeat(Mana.ManaType.Black, ExtraBlack));
                    if (types.Count > 1) options[i] = o with { Types = types, OneOfEach = true, ExtrasIncluded = true };
                }
            return options;
        }
    }

    private static readonly (string Type, Mana.ManaType Mana)[] BasicLandMana =
    {
        ("Plains", Mana.ManaType.White), ("Island", Mana.ManaType.Blue), ("Swamp", Mana.ManaType.Black), ("Mountain", Mana.ManaType.Red), ("Forest", Mana.ManaType.Green),
    };

    /// <summary>Colors in its controller's commander's color identity, as mana types (kept current by the engine).</summary>
    internal IReadOnlyList<Mana.ManaType> CommanderIdentityTypes { get; set; } = Array.Empty<Mana.ManaType>();

    /// <summary>Colors lands its controller's opponents could produce / types lands its controller could produce.</summary>
    internal IReadOnlyList<Mana.ManaType> OpponentsLandColors { get; set; } = Array.Empty<Mana.ManaType>();
    internal IReadOnlyList<Mana.ManaType> YourLandTypes { get; set; } = Array.Empty<Mana.ManaType>();

    /// <summary>Indices of its extra mana abilities whose condition doesn't hold now.</summary>
    internal HashSet<int> InactiveManaOptions { get; } = new();

    /// <summary>Colors among permanents its controller controls, as mana types (kept current by the engine).</summary>
    internal IReadOnlyList<Mana.ManaType> ColorsAmongYourPermanents { get; set; } = Array.Empty<Mana.ManaType>();

    /// <summary>Colors among legendary creature cards in its controller's graveyard (worked out with continuous effects).</summary>
    internal IReadOnlyList<Mana.ManaType> ColorsAmongGraveyardLegends { get; set; } = Array.Empty<Mana.ManaType>();

    /// <summary>The colors of the cards in its controller's graveyard, for mana abilities that say so.</summary>
    internal IReadOnlyList<Mana.ManaType> ColorsAmongGraveyardCards { get; set; } = Array.Empty<Mana.ManaType>();

    /// <summary>The colors of the cards exiled with it, for a "mana of any of the exiled card's colors" ability (worked out with the layers).</summary>
    internal IReadOnlyList<Mana.ManaType> ColorsAmongExiledWithThis { get; set; } = Array.Empty<Mana.ManaType>();

    /// <summary>Creature types noted for this permanent ("a creature type that hasn't been noted for this Saga").</summary>
    public List<string> NotedTypes { get; } = new();

    /// <summary>Card types it has protection from (layer 6, from effects).</summary>
    public CardType ProtectionFromTypes { get; set; }

    /// <summary>Protection from creature types and from mana value N or greater that effects gave it (layer 6), besides its own.</summary>
    public List<string> GrantedProtectionFromSubtypes { get; } = new();

    /// <summary>"Protection from creatures of the chosen type" and the like: what the sources must match.</summary>
    public List<Abilities.ObjectFilter> GrantedProtectionFromMatching { get; } = new();

    /// <summary>Which spell of the turn it was as it was last cast, counting every player's.</summary>
    public int SpellNumberOfTurn { get; set; }

    /// <summary>Landwalk of these land types that effects gave it (layer 6), such as "landwalk of the chosen type".</summary>
    public List<string> GrantedLandwalks { get; } = new();
    public int? GrantedProtectionFromManaValueAtLeast { get; set; }

    /// <summary>Optional actions limited to once each turn that were done this turn ("Do this only once each turn").</summary>
    public HashSet<Abilities.Effect> DoneThisTurn { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Types of mana its first mana ability can add.</summary>
    public IReadOnlyList<Mana.ManaType> ManaTypes => ManaOptions.FirstOrDefault()?.Types ?? Array.Empty<Mana.ManaType>();

    /// <summary>Mana its printed mana ability adds per activation (recomputed for "Add {G} for each Elf you control").</summary>
    public int ManaAmount { get; internal set; } = 1;

    /// <summary>Cast with its kicker cost paid (kept as the spell becomes a permanent, rule 702.33).</summary>
    public bool Kicked { get; set; }

    /// <summary>Cast with its optional additional cost paid ("if this spell's additional cost was paid").</summary>
    public bool AdditionalCostPaid { get; set; }

    /// <summary>As a spell: cast for its foretell cost ("if this spell was foretold").</summary>
    public bool CastForetold { get; set; }

    /// <summary>Suspended (rule 702.62): in exile with time counters and suspend.</summary>
    public bool Suspended { get; set; }

    /// <summary>As a spell: cast by its controller during their own main phase (addendum).</summary>
    public bool CastDuringMainPhase { get; set; }

    /// <summary>Renowned (rule 702.112b): stays until it leaves the battlefield.</summary>
    public bool Renowned { get; set; }

    /// <summary>Monstrous (rule 701.37b): stays until it leaves the battlefield.</summary>
    public bool Monstrous { get; set; }

    /// <summary>The turn a counter was last put on it, as this object (-1: never).</summary>
    public int CounterPutTurn { get; set; } = -1;

    /// <summary>The players who put counters on it during <see cref="CounterPutTurn"/>.</summary>
    public HashSet<PlayerId> CounterPuttersThisTurn { get; } = new();

    /// <summary>Players who put +1/+1 counters on it this turn (as of <see cref="CounterPutTurn"/>).</summary>
    public HashSet<PlayerId> PlusOnePuttersThisTurn { get; } = new();

    /// <summary>How many counter-placing events put counters on it during <see cref="CounterPutTurn"/>.</summary>
    public int CounterEventsThisTurn { get; set; }

    /// <summary>How many placements of each kind of counter it got during <see cref="CounterPutTurn"/> ("charge counters … for the first time each turn").</summary>
    public Dictionary<CounterKind, int> CounterKindEventsThisTurn { get; } = new();

    /// <summary>Its blitz cost was paid (rule 702.152a): as a permanent, until it leaves the battlefield.</summary>
    public bool Blitzed { get; set; }

    /// <summary>A Case that became solved (rule 719.3): its "Solved —" abilities work, until it leaves the battlefield.</summary>
    public bool Solved { get; set; }

    /// <summary>Its evoke cost was paid (rule 702.74a): as a permanent, until it leaves the battlefield.</summary>
    public bool Evoked { get; set; }

    /// <summary>It was cast with escape (rule 702.138): as a permanent, "it escaped" until it leaves the battlefield.</summary>
    public bool Escaped { get; set; }

    /// <summary>Its prowl cost was paid (rule 702.76): as a permanent, until it leaves the battlefield.</summary>
    public bool Prowled { get; set; }

    /// <summary>Its spectacle cost was paid (rule 702.137), on the stack and as the permanent it becomes.</summary>
    public bool SpectaclePaid { get; set; }

    /// <summary>Instances of riot it gained as a spell, as the permanent it became.</summary>
    public int GainedRiot { get; set; }

    /// <summary>It was cast from its player's library: as the permanent it became.</summary>
    public bool EnteredCastFromLibrary { get; set; }

    /// <summary>The combat (turn, and which one of it) during which it was put into the graveyard; null when that wasn't during combat.</summary>
    public (int Turn, int Combat)? GraveyardCombat { get; set; }

    /// <summary>Which kicker costs were paid for it (1 the first, 2 the second, 3 both), on the stack and as a permanent.</summary>
    public int KickedWith { get; set; }

    /// <summary>Its sneak cost was paid: as a spell, and as the permanent it became, until it leaves the battlefield.</summary>
    public bool Sneaked { get; set; }

    /// <summary>Cast as though it had flash at a time a sorcery couldn't have been cast (as a spell, and as the permanent it became).</summary>
    public bool CastAtInstantSpeed { get; set; }

    /// <summary>Cast using web-slinging (rule 702.188a): as a spell, and as the permanent it became, until it leaves the battlefield.</summary>
    public bool WebSlung { get; set; }

    /// <summary>As a spell: cast for its mayhem cost ("if this spell's mayhem cost was paid").</summary>
    public bool CastWithMayhem { get; set; }

    /// <summary>Cast for its own alternative cost (<see cref="Cards.CardDefinition.AlternativeCost"/>), for "if the {1}{B} cost was paid".</summary>
    public bool CastWithAlternativeCost { get; set; }

    /// <summary>The spell was cast by paying its madness cost ("if this spell's madness cost was paid", rule 702.35).</summary>
    public bool CastForMadness { get; set; }

    /// <summary>Which of its additional cost alternatives was paid to cast it (index into the definition's options; null: none).</summary>
    public int? AdditionalCostOptionPaid { get; set; }

    /// <summary>"If you revealed a Dragon card or controlled a Dragon as you cast this spell" (<see cref="CardDefinition.MayRevealFromHand"/>): it did.</summary>
    public bool RevealedOrControlledAsCast { get; set; }

    /// <summary>Tribute (rule 702.104a): an opponent put the tribute counters on it as it entered.</summary>
    public bool TributePaid { get; set; }

    /// <summary>As a spell: the creatures tapped to pay for it with convoke (rule 702.51c), as the objects they were.</summary>
    public List<(CardId Card, int Version)> Convokers { get; set; } = new();

    /// <summary>Exerted: the turn it was exerted (rule 701.39).</summary>
    public int ExertedTurn { get; set; } = -1;

    /// <summary>Regeneration shields on it this turn (rule 701.19).</summary>
    public int RegenerationShields { get; set; }

    /// <summary>The turn in which "it can't be regenerated this turn" applies.</summary>
    public int CantRegenerateTurn { get; set; } = -1;

    /// <summary>Times its multikicker / squad cost was paid as it was cast (kept as the spell becomes a permanent).</summary>
    public int TimesKicked { get; set; }
    public int SquadPaid { get; set; }

    /// <summary>Indices of "activate only once each turn" abilities already activated this turn.</summary>
    public HashSet<int> ActivatedThisTurn { get; } = new();

    /// <summary>Its once-each-turn mana abilities used this turn (<see cref="Cards.ManaOption.OncePerTurn"/>).</summary>
    public HashSet<Cards.ManaOption> ManaOptionsUsedThisTurn { get; } = new();

    /// <summary>A loyalty ability of this planeswalker was activated this turn (one per turn, rule 606.3).</summary>
    public bool LoyaltyActivatedThisTurn { get; set; }

    /// <summary>Soulbond (rule 702.95): the creature this one is paired with (its version) and the player who controlled both then.</summary>
    public (CardId Card, int Version, PlayerId Controller)? PairedWith { get; set; }

    /// <summary>Haunt (rule 702.55b): the creature (and its version) this exiled card haunts.</summary>
    public (CardId Card, int Version)? Haunting { get; set; }

    /// <summary>"You may activate one of its loyalty abilities once this turn as though none of its loyalty abilities have been activated this turn": how many such activations are left.</summary>
    public int ExtraLoyaltyActivationsThisTurn { get; set; }

    /// <summary>"Triggers only once each turn" abilities that already triggered this turn.</summary>
    public HashSet<AbilityDefinition> TriggeredThisTurn { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>How many times each limited ability (by its text) triggered this turn ("triggers only twice each turn").</summary>
    public Dictionary<string, int> TriggerCountsThisTurn { get; } = new();

    /// <summary>Groups of triggers sharing "this ability triggers only once each turn" that triggered this turn.</summary>
    public HashSet<string> TriggeredGroupsThisTurn { get; } = new();

    /// <summary>It has been harnessed: its infinity (∞) abilities function.</summary>
    public bool Harnessed { get; set; }

    /// <summary>The turn its "the first time you would draw a card each turn" replacement last saw that draw.</summary>
    public int FirstDrawSeenTurn { get; set; }

    public bool Has(Keyword keyword) => !LostKeywords.Contains(keyword) && ((!LosesAbilities && !LosesTextAbilities && !LosesNonManaAbilities && Definition.KeywordAbilities.Contains(keyword)) || GrantedKeywords.Contains(keyword));

    /// <summary>A creature that can't attack or use {T} abilities yet (rule 302.6); haste removes the restriction.</summary>
    public bool IsSummoningSick => IsCreature && !ControlledSinceTurnStart && !Has(Keyword.Haste);

    /// <summary>Clears per-object status when the card changes zones (rule 400.7: it becomes a new object).</summary>
    internal void ResetStatus()
    {
        SpellKeywords.Clear();
        PairedWith = null;
        Haunting = null;
        if (Zone == Zone.Battlefield)
        {
            var subtypes = (SubtypesOverride ?? Definition.Subtypes).Concat(GrantedSubtypes).Where(t => TypesOverride is null || SubtypeFitsTypes(t)).ToList();
            LastKnownInfo = new LastKnown(Power, Toughness, Controller, new Dictionary<CounterKind, int>(Counters), subtypes, Abilities.ToList(), Types)
            {
                Name = Name,
                ChosenType = ChosenType,
                ChosenPlayer = ChosenPlayer,
                Colors = Colors.ToList(),
                Keywords = Enum.GetValues<Keyword>().Where(Has).ToHashSet(),
                Tapped = Tapped,
                Attacking = WasAttacking,
                Blocking = WasBlocking,
                Supertypes = Supertypes,
                AttachedTo = AttachedTo,
                AttachedPlayer = AttachedPlayer,
                Version = Version,
                ManaValue = ManaValue,
                // Its copiable values (rule 707.2): a double-faced card's whole card, with the face that was up.
                CopiableValues = !IsCopy && IsDoubleFaced ? PrintedDefinition : CopiableDefinition,
                CopiableBackFaceUp = !IsCopy && IsDoubleFaced && Transformed,
                Renowned = Renowned,
                Suspected = Suspected,
                TimesMutated = TimesMutated,
                TurnedFaceDown = TurnedFaceDown,
                Blitzed = Blitzed,
                Evoked = Evoked,
                OffspringPaid = OffspringPaid,
                HasTextAbilities = HasTextAbilities,
            };
            _lastKnownByVersion[Version] = LastKnownInfo;
        }
        Tapped = false;
        Damage = 0;
        DamagedByDeathtouch = false;
        ControlledSinceTurnStart = false;
        Counters.Clear();
        AttachedPlayer = null;
        AttachedTo = null;
        PowerBonus = 0;
        PowerToughnessSwitched = false;
        ToughnessBonus = 0;
        GrantedKeywords.Clear();
        LostKeywords.Clear();
        GrantedSubtypes.Clear();
        GrantedAbilities.Clear();
        Timestamp = 0;
        HexproofFromColorsThisTurn = (-1, Array.Empty<string>());
        UntargetableByOpponentsOf.Clear();
        Impended = false;
        TypesOverride = null;
        GrantedTypes = 0;
        SubtypesOverride = null;
        ColorsOverride = null;
        NameOverride = null;
        LosesAbilities = false;
        LosesTextAbilities = false;
        LosesNonManaAbilities = false;
        EnteredWithoutItsRules = false;
        CopiedDefinition = null;
        CopyEndsAtCleanup = false;
        CopyEndsAtTurnOf = null;
        CopyEndsWhenTurnedFaceDown = false;
        CopyEndsWhenLeaves = null;
        CopiedBeforeEndOfTurn = null;
        EffectCopy = null;
        ChosenCreature = null;
        ChosenPlayer = null;
        Protector = null;
        ChosenCreatureValues = null;
        Transformed = false; // it leaves the battlefield and is front face up again (712.8a)
        Flipped = false; // a flip card is unflipped anywhere but the battlefield (710.2)
        TransformCount = 0;
        GrantedManaOptions.Clear();
        GrantedReplaces = Replacements.None;
        CastFromHand = false;
        FirstSpellOfGame = false;
        WasCast = false;
        BasePowerOverride = null;
        BaseToughnessOverride = null;
        Kicked = false;
        AdditionalCostPaid = false;
        CastForetold = false;
        Sneaked = false;
        WebSlung = false;
        CastWithMayhem = false;
        CastAtInstantSpeed = false;
        CastWithAlternativeCost = false;
        CastForMadness = false;
        AdditionalCostOptionPaid = null;
        RevealedOrControlledAsCast = false;
        TributePaid = false;
        TimesKicked = 0;
        SquadPaid = 0;
        Renowned = false;
        Monstrous = false;
        Blitzed = false;
        Solved = false;
        OffspringPaid = false;
        ClassLevel = 0;
        CounterPutTurn = -1;
        TapTurn = -1;
        TapsThisTurn = 0;
        Suspended = false;
        ExertedTurn = -1;
        RegenerationShields = 0;
        CantRegenerateTurn = -1;
        ChosenColor = null;
        ChosenColors = Array.Empty<string>();
        ChosenType = null;
        NamesChosen.Clear();
        ChosenTypeSecret = false;
        ActivatedThisTurn.Clear();
        ActivationsThisTurn.Clear();
        StaticDamagePrevention = StaticDamagePrevention.None;
        AbilitiesCantBeActivated = false;
        ManaAbilityTax = 0;
        TriggeredThisTurn.Clear();
        TriggerCountsThisTurn.Clear();
        TriggeredGroupsThisTurn.Clear();
        FirstDrawSeenTurn = 0;
        Harnessed = false;
        LoyaltyActivatedThisTurn = false;
        ExtraLoyaltyActivationsThisTurn = 0;
        ChosenModes.Clear();
        ActivatedEver.Clear();
        PowerUpActivations.Clear();
        TriggeredEver.Clear();
        ChosenName = null;
        ChosenLinkedCard = null;
        AttacksThisTurn = 0;
        AttackedCombat = -1;
        PlayersAttackedThisTurn.Clear();
        HasDealtDamage = false;
        HasDealtCombatDamage = false;
        AsAdventure = false;
        CastHalf = null;
        UnlockedDoors = 0;
        Resolutions = (-1, 0);
        OnAdventure = false;
        GainedRebound = false;
        PreparedCopy = null;
        PreparedSpellOf = null;
        CastPrepared = false;
        ChosenParity = null;
        ChosenNumber = null;
        CastFromGraveyard = false;
        CastFromExile = false;
        CastFromLibrary = false;
        ForetoldTurn = -1;
        ForetoldCost = null;
        PlottedTurn = -1;
        DiscardedTurn = -1;
        FromLibraryToGraveyardTurn = -1;
        TextChanges.Clear();
        _textChangedFrom = null;
        ManaSpent = 0;
        Delved.Clear();
        Devoured.Clear();
        ArtifactManaSpent = 0;
        TreasureManaSpent = 0;
        ManaSourcesSpent.Clear();
        DesertManaSpent = 0;
        SnowManaSpent = Array.Empty<Mana.ManaType>();
        SpellNumberThisTurn = 0;
        ReturnedAura = null;
        CaveManaSpent = 0;
        SpentManaTypes = Array.Empty<Mana.ManaType>();
        Prototyped = false;
        Bestowed = false;
        ClearMerge();
        LicidEnd = null;
        FormerHost = null;
        PaidWithTreasure = false;
        CastForWarp = false;
        WarpedInExile = false;
        GiftPromised = false;
        GiftTo = null;
        ChosenOption = null;
        ReadAheadChapter = 0;
        FaceDown = false;
        TurnedFaceDown = false;
        FaceDownAs = null;
        Manifested = false;
        Cloaked = false;
        TurnedFaceUpOnTurn = 0;
        Suspected = false;
        KnownTo.Clear();
        Uncounterable = false;
        GrantedWards.Clear();
        GrantedWardLives.Clear();
        Version++;
        Controller = Owner;
        BaseController = Owner;
    }

    public override string ToString() => $"{Name} {Id}";
}

/// <summary>Last known information about a permanent that left the battlefield (rule 608.2h): how it last existed there.</summary>
public sealed record LastKnown(int Power, int Toughness, Core.PlayerId Controller, IReadOnlyDictionary<CounterKind, int> Counters,
    IReadOnlyList<string> Subtypes, IReadOnlyList<AbilityDefinition> Abilities, CardType Types)
{
    /// <summary>The object (version) this describes.</summary>
    public int Version { get; init; }

    /// <summary>The player chosen for it ("that player" in an ability that triggers as it leaves).</summary>
    public Core.PlayerId? ChosenPlayer { get; init; }

    public int ManaValue { get; init; }

    public string Name { get; init; } = "";
    public IReadOnlyList<string> Colors { get; init; } = Array.Empty<string>();
    public IReadOnlySet<Keyword> Keywords { get; init; } = new HashSet<Keyword>();
    public bool Tapped { get; init; }
    /// <summary>It was suspected as it left the battlefield (rule 701.60).</summary>
    public bool Suspected { get; init; }

    /// <summary>It was face down as it left the battlefield ("whenever a face-down creature you control dies").</summary>
    public bool TurnedFaceDown { get; init; }

    /// <summary>The creature type chosen for it ("sacrifice this, reveal the creature type you chose").</summary>
    public string? ChosenType { get; init; }
    public bool Attacking { get; init; }
    public bool Blocking { get; init; }

    /// <summary>How many times it had mutated.</summary>
    public int TimesMutated { get; init; }

    /// <summary>It was renowned (rule 702.112b).</summary>
    public bool Renowned { get; init; }

    /// <summary>Its blitz cost had been paid (rule 702.152a).</summary>
    public bool Blitzed { get; init; }

    /// <summary>Its evoke cost had been paid (rule 702.74a).</summary>
    public bool Evoked { get; init; }

    /// <summary>Its offspring cost had been paid (rule 702.175a).</summary>
    public bool OffspringPaid { get; init; }

    /// <summary>It had the abilities of its rules text (it hadn't lost them, <see cref="Card.HasTextAbilities"/>).</summary>
    public bool HasTextAbilities { get; init; } = true;
    public Supertype Supertypes { get; init; }
    public Core.CardId? AttachedTo { get; init; }

    /// <summary>The player it enchanted (an Aura on a player).</summary>
    public Core.PlayerId? AttachedPlayer { get; init; }

    /// <summary>Its copiable values as it last existed on the battlefield ("create a token that's a copy of that creature", rule 707.4).</summary>
    public CardDefinition? CopiableValues { get; init; }
    public bool CopiableBackFaceUp { get; init; }

    /// <summary>Had this subtype (changelings had every creature type).</summary>
    public bool HasSubtype(string subtype) =>
        Subtypes.Contains(subtype, StringComparer.OrdinalIgnoreCase) || (Keywords.Contains(Keyword.Changeling) && Card.IsCreatureType(subtype));
}
