// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.State;

namespace Arcanum.Engine.Views;

/// <summary>
/// What a specific player is allowed to know about a card. Hidden cards only expose their id,
/// owner and zone, so a client (or a cheating remote peer) never receives hidden information.
/// </summary>
public sealed record CardView
{
    public required CardId Id { get; init; }
    public required PlayerId Owner { get; init; }
    public required PlayerId Controller { get; init; }
    public required Zone Zone { get; init; }
    public required bool IsHidden { get; init; }

    public string? Name { get; init; }
    public string? ManaCost { get; init; }
    public CardType Types { get; init; }
    public int? Power { get; init; }
    public int? Toughness { get; init; }
    public bool Tapped { get; init; }
    public int Damage { get; init; }
    public bool SummoningSick { get; init; }
    public IReadOnlyList<string> Keywords { get; init; } = Array.Empty<string>();
    /// <summary>What each of its ward abilities makes an opponent pay ("{2}", "3 life"), printed and granted (rule 702.21).</summary>
    public IReadOnlyList<string> Wards { get; init; } = Array.Empty<string>();
    /// <summary>Rules text of each of the card's abilities, indexed like <c>ActivateAbility.Index</c>.</summary>
    public IReadOnlyList<string> AbilityTexts { get; init; } = Array.Empty<string>();
    public CardId? AttachedTo { get; init; }
    /// <summary>The player an Aura is attached to ("Enchant player").</summary>
    public PlayerId? AttachedToPlayer { get; init; }
    /// <summary>
    /// For a card exiled only while a permanent stays on the battlefield ("until this leaves the battlefield"): that permanent.
    /// The board draws the card tucked under it instead of in the exile pile.
    /// </summary>
    public CardId? HeldUnder { get; init; }
    public bool IsCommander { get; init; }
    /// <summary>For a commander in the command zone: extra generic mana it costs to cast now.</summary>
    public int CommanderTax { get; init; }
    /// <summary>Printed power/toughness, to show when continuous effects or counters change them.</summary>
    public int? BasePower { get; init; }
    public int? BaseToughness { get; init; }
    public int PlusOneCounters { get; init; }
    public int MinusOneCounters { get; init; }
    /// <summary>"Attacks each combat if able."</summary>
    public bool AttacksEachCombat { get; init; }
    /// <summary>"Can't be blocked" (printed or from an effect).</summary>
    public bool Unblockable { get; init; }
    /// <summary>Players whose creatures can't block it this turn ("can't be blocked by the player with the most life").</summary>
    public IReadOnlyList<PlayerId> UnblockableBy { get; init; } = Array.Empty<PlayerId>();
    /// <summary>The player protecting it (a battle, rule 310.8): creatures attack it through that player, not through its controller.</summary>
    public PlayerId? Protector { get; init; }

    /// <summary>A planeswalker or a battle: creatures can attack it. The player they attack it through is <see cref="AttackedThrough"/>.</summary>
    public bool CanBeAttacked => (Types & (Cards.CardType.Planeswalker | Cards.CardType.Battle)) != 0 && ((Types & Cards.CardType.Battle) == 0 || Protector is not null);

    /// <summary>The defending player for a creature attacking this permanent.</summary>
    public PlayerId AttackedThrough => Protector ?? Controller;

    /// <summary>Loyalty counters (planeswalkers), defense counters (battles).</summary>
    public int Loyalty { get; init; }
    /// <summary>The loyalty (or defense) printed on a planeswalker (or battle) card (shown on its text frame when it has no picture).</summary>
    public int? PrintedLoyalty { get; init; }
    /// <summary>Lore counters (Sagas): the chapter reached so far.</summary>
    public int LoreCounters { get; init; }
    /// <summary>A Saga's last chapter, or 0 when the card isn't a Saga.</summary>
    public int FinalChapter { get; init; }
    public bool IsToken { get; init; }
    public string OracleText { get; init; } = "";
    public IReadOnlyList<string> Colors { get; init; } = Array.Empty<string>();
    /// <summary>Exact image identifier when the name is ambiguous (tokens); see <c>CardDefinition.ImageKey</c>.</summary>
    public string? ImageKey { get; init; }

    /// <summary>A token copy of a card: shown with that card's picture, by name.</summary>
    public bool ImageByName { get; init; }
    /// <summary>A foil copy: the client draws its foil shine.</summary>
    public bool Foil { get; init; }
    /// <summary>A surge foil copy: the client draws the surge pattern.</summary>
    public bool Surge { get; init; }
    /// <summary>A foil-etched copy: the client draws the etched shine.</summary>
    public bool Etched { get; init; }
    /// <summary>The special treatment of a foil copy ("ripple", "galaxy", "halo", ...), which the client draws; null: none.</summary>
    public string? SpecialFoil { get; init; }

    // What effects changed compared with the printed card (shown beside the card preview).
    public Supertype Supertypes { get; init; }
    public IReadOnlyList<string> Subtypes { get; init; } = Array.Empty<string>();
    public CardType PrintedTypes { get; init; }
    public IReadOnlyList<string> PrintedSubtypes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> PrintedColors { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> PrintedKeywords { get; init; } = Array.Empty<string>();
    public bool LostAllAbilities { get; init; }
    /// <summary>Rules text of abilities it gained from effects.</summary>
    public IReadOnlyList<string> GainedAbilityTexts { get; init; } = Array.Empty<string>();
    /// <summary>Counters other than +1/+1, -1/-1 and loyalty, by kind.</summary>
    public IReadOnlyDictionary<string, int> OtherCounters { get; init; } = new Dictionary<string, int>();
    public string? ChosenColor { get; init; }
    public IReadOnlyList<string> ChosenColors { get; init; } = Array.Empty<string>();
    public string? ChosenType { get; init; }

    /// <summary>An adventurer card's Adventure: its name, mana cost and rules text.</summary>
    public string? AdventureName { get; init; }
    public string? AdventureCost { get; init; }
    public string? AdventureText { get; init; }
    /// <summary>What the alternative spell is called on the card ("Adventure", "Omen").</summary>
    public string? AdventureKind { get; init; }

    /// <summary>In exile after its Adventure: its owner may cast it from there.</summary>
    public bool OnAdventure { get; init; }

    /// <summary>A preparation card's prepare spell: its name, mana cost and rules text.</summary>
    public string? PrepareName { get; init; }
    public string? PrepareCost { get; init; }

    /// <summary>Prepared: its controller may cast the copy of its prepare spell waiting in exile.</summary>
    public bool Prepared { get; init; }

    /// <summary>A Class's level on the battlefield (rule 716.3); 0 for anything else.</summary>
    public int ClassLevel { get; init; }

    /// <summary>The copy of a prepare spell waiting in exile: the prepared creature it belongs to.</summary>
    public CardId? PreparedSpellOf { get; init; }

    /// <summary>A split card's halves: names and mana costs.</summary>
    public IReadOnlyList<string>? SplitHalves { get; init; }

    /// <summary>A Room on the battlefield: whether each door (left, right) is unlocked (rule 709.5); null for anything else.</summary>
    public IReadOnlyList<bool>? DoorsUnlocked { get; init; }

    /// <summary>A double-faced permanent with its back face up (rule 701.27g).</summary>
    public bool Transformed { get; init; }

    /// <summary>A flipped flip card (rule 710): its picture is shown turned around, the bottom half upright.</summary>
    public bool Flipped { get; init; }

    /// <summary>This view shows a double-faced card's back face (its picture is the back's).</summary>
    public bool IsBackFace { get; init; }

    /// <summary>
    /// For a double-faced card: its other face as printed (players who may see a double-faced card may look at both sides,
    /// rule 712.6) — the back face while the front is up, the front while it's transformed.
    /// </summary>
    public CardView? OtherFace { get; init; }

    /// <summary>The cards and tokens a merged permanent (one that mutated) is represented by, from top to bottom; null for anything else.</summary>
    public IReadOnlyList<CardView>? Merged { get; init; }

    /// <summary>A face-down spell or permanent (rule 708): shown as a card back with its 2/2 face-down characteristics.</summary>
    public bool FaceDown { get; init; }

    /// <summary>The card a face-down spell or permanent really is, for the players who may look at it (its controller, rule 708.5).</summary>
    public CardView? FaceDownCard { get; init; }
}

public sealed record PlayerView
{
    public required PlayerId Id { get; init; }
    public required string Name { get; init; }
    public required int Life { get; init; }
    public required bool HasLost { get; init; }
    public required int LibraryCount { get; init; }

    /// <summary>The top card of the library when the viewer knows it, or may look at it ("You may look at the top card of your library any time").</summary>
    public CardView? LibraryTop { get; init; }

    /// <summary>The cards of the library the viewer knows (looked at or revealed, and not shuffled away since), by place.</summary>
    public IReadOnlyList<LibraryCardView> KnownLibrary { get; init; } = Array.Empty<LibraryCardView>();
    public required IReadOnlyList<CardView> Hand { get; init; }
    public required IReadOnlyList<CardView> Graveyard { get; init; }
    public required IReadOnlyList<CardView> Exile { get; init; }
    public required IReadOnlyList<CardView> Command { get; init; }

    /// <summary>The cards the player owns outside the game (their sideboard), shown only to that player.</summary>
    public IReadOnlyList<CardView> Outside { get; init; } = Array.Empty<CardView>();
    public required int ManaPoolTotal { get; init; }

    /// <summary>Combat damage taken from each commander (commander games).</summary>
    public IReadOnlyDictionary<CardId, int> CommanderDamage { get; init; } = new Dictionary<CardId, int>();

    /// <summary>Has an enduring story (storied) for the rest of the game.</summary>
    public bool EnduringStory { get; init; }

    /// <summary>Has the city's blessing (ascend).</summary>
    public bool CitysBlessing { get; init; }

    /// <summary>Times the Ring has tempted this player, and their Ring-bearer.</summary>
    public int RingLevel { get; init; }
    public CardId? RingBearer { get; init; }

    /// <summary>Has protection from everything until their next turn.</summary>
    public bool Protected { get; init; }

    /// <summary>Poison counters.</summary>
    public int Poison { get; init; }

    /// <summary>Experience counters.</summary>
    public int Experience { get; init; }

    /// <summary>Energy counters.</summary>
    public int Energy { get; init; }

    /// <summary>Speed (0: none; 4 is max speed).</summary>
    public int Speed { get; init; }

    /// <summary>Has no maximum hand size for the rest of the game.</summary>
    public bool NoMaximumHandSize { get; init; }

    /// <summary>The dungeon the player is in, with the room their venture marker is on.</summary>
    public DungeonView? Dungeon { get; init; }

    /// <summary>The names of the dungeons the player has completed, one for each time.</summary>
    public IReadOnlyList<string> CompletedDungeons { get; init; } = Array.Empty<string>();

    /// <summary>Emblems the player owns: name and rules text.</summary>
    public IReadOnlyList<EmblemView> Emblems { get; init; } = Array.Empty<EmblemView>();

    /// <summary>Floating mana by type (only types with a non-zero amount).</summary>
    public required IReadOnlyDictionary<Mana.ManaType, int> ManaPool { get; init; }
}

/// <summary>A library card the viewer knows, <paramref name="Position"/> cards from the top (0 is the top card).</summary>
public sealed record LibraryCardView(int Position, CardView Card);

/// <summary>A dungeon in the command zone (rule 309): its picture, its rooms and the one the venture marker is on.</summary>
public sealed record DungeonView(string Name, string? ImageKey, IReadOnlyList<DungeonRoomView> Rooms, int Room);

/// <summary>A room of a dungeon: name, what it does, and the rooms it leads to.</summary>
public sealed record DungeonRoomView(string Name, string Text, IReadOnlyList<int> LeadsTo);

/// <summary>An emblem in the command zone (rule 114).</summary>
public sealed record EmblemView(string Name, string Text, bool UntilEndOfTurn);

/// <param name="Card">The spell, or the source of the ability.</param>
/// <param name="AbilityText">Rules text of the ability, or null for a spell.</param>
public sealed record StackItemView(CardView Card, PlayerId Controller, string? AbilityText, IReadOnlyList<Abilities.Target> Targets, int Id = 0)
{
    /// <summary>The players it does something to, when every effect tells them for sure (<see cref="StackEffects"/>); null otherwise.</summary>
    public IReadOnlyList<PlayerId>? Affects { get; init; }
}

/// <summary>"Creatures can't attack [Defender] unless their controller pays [CostPerCreature] for each": and how many the viewer can pay for now.</summary>
public sealed record AttackTaxView(PlayerId Defender, string CostPerCreature, int Affordable);

/// <summary>What attacking <paramref name="Defender"/> costs one creature on top of <see cref="AttackTaxView"/> ("unless its controller pays {X}, where X is the number of counters on it").</summary>
public sealed record AttackerTaxView(CardId Attacker, PlayerId Defender, int Generic);

/// <summary>A creature that can't attack a given player ("can't attack you", "can't attack you this combat").</summary>
public sealed record AttackRestrictionView(CardId Attacker, PlayerId Defender);

public sealed record AttackView(CardId Attacker, PlayerId Defender, IReadOnlyList<CardId> Blockers, bool IsBlocked, CardId? Planeswalker = null);

/// <summary>Snapshot of the game from one player's perspective.</summary>
public sealed record GameView
{
    public required PlayerId Viewer { get; init; }
    public required int TurnNumber { get; init; }
    public required PlayerId ActivePlayer { get; init; }
    public required PlayerId? PriorityPlayer { get; init; }
    public required Step Step { get; init; }
    public required IReadOnlyList<PlayerView> Players { get; init; }
    public required IReadOnlyList<CardView> Battlefield { get; init; }
    public required IReadOnlyList<StackItemView> Stack { get; init; }

    /// <summary>The spell or ability being cast, activated, put on the stack or resolving (what the choice asked now is for), or null.</summary>
    public StackItemView? Acting { get; init; }
    public required IReadOnlyList<AttackView> Attacks { get; init; }
    public required bool IsGameOver { get; init; }

    /// <summary>Attack taxes the viewer would have to pay, by defending player.</summary>
    public IReadOnlyList<AttackTaxView> AttackTaxes { get; init; } = Array.Empty<AttackTaxView>();

    /// <summary>Attack costs of single creatures (<see cref="AttackerTaxView"/>), and the generic mana the viewer can pay now (up to 30).</summary>
    public IReadOnlyList<AttackerTaxView> AttackerTaxes { get; init; } = Array.Empty<AttackerTaxView>();
    public int AttackTaxBudget { get; init; }

    /// <summary>Players the viewer's creatures can't attack, by creature.</summary>
    public IReadOnlyList<AttackRestrictionView> AttackRestrictions { get; init; } = Array.Empty<AttackRestrictionView>();

    /// <summary>While the viewer declares attackers: who may attack whom, and the restrictions and requirements to obey.</summary>
    public Players.AttackRequest? AttackRequest { get; init; }

    /// <summary>The player controlling the active player during this turn (rule 722), or null.</summary>
    public PlayerId? ActivePlayerControlledBy { get; init; }

    /// <summary>While the viewer controls the active player (rule 722): the game as that player sees it, for their decisions.</summary>
    public GameView? ControlledView { get; init; }

    /// <summary>The monarch (rule 724), if there is one.</summary>
    public PlayerId? Monarch { get; init; }

    /// <summary>Whether it's day (true) or night (false); null: neither (rule 731).</summary>
    public bool? IsDay { get; init; }

    /// <summary>The turn in progress when the round's time was called (a tournament round's end-of-match procedure), or null.</summary>
    public int? TimeCalledAt { get; init; }

    /// <summary>Whether the creature may attack that player, as far as restrictions go.</summary>
    public bool MayAttack(CardId attacker, PlayerId defender) => !AttackRestrictions.Any(r => r.Attacker == attacker && r.Defender == defender);
    public required PlayerId? Winner { get; init; }

    public PlayerView Self => Players[Viewer.Value];

    public CardView? FindCard(CardId id) =>
        Battlefield.FirstOrDefault(c => c.Id == id)
        ?? Players.SelectMany(p => p.Hand.Concat(p.Graveyard).Concat(p.Exile).Concat(p.Command).Concat(p.Outside))
            .FirstOrDefault(c => c.Id == id)
        ?? Players.Select(p => p.LibraryTop).FirstOrDefault(c => c?.Id == id)
        ?? Stack.Select(s => s.Card).FirstOrDefault(c => c.Id == id);
}
