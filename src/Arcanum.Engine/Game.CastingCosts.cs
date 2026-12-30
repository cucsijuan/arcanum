// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.Rules;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

/// <summary>
/// What casting a spell costs (rule 601.2b, 601.2f-h), worked out in one place: the ways a card can be paid for, the
/// total cost of a way with what's been announced, and whether that can be paid. Both the list of legal actions and the
/// casting procedure use it, so a spell is offered exactly when it can be paid for.
/// </summary>
public sealed partial class Game
{
    /// <summary>What a spell is cast for (rule 118.9): its mana cost or one alternative cost.</summary>
    /// <summary>Airbend's cost (rule 701.65a: "for {2} rather than its mana cost").</summary>
    private static readonly ManaCost AirbendCost = ManaCost.Parse("{2}");

    private enum CastingWayKind { ManaCost, Dash, Warp, Alternative, WithoutPaying, PayLife, Overload, Blitz, Foretold, Impending, Mutate, FaceDown, Escape, Evoke, Harmonize, RuleAlternative, FreeFromExile, LifeOncePerTurn, Bestow, Sneak, FreeUpToTimeCounters, Cleave, Spectacle, Emerge, Prowl, PayEnergy, Evidence, BeamMeUp, WebSlinging, Prototype }

    /// <summary>
    /// One way to pay for casting a card: the cost it's cast for (its mana cost, or the flashback or miracle cost it's being
    /// cast with, or one alternative cost) as mana and life, before additional costs, increases and reductions.
    /// </summary>
    private sealed record CastingWay(CastingWayKind Kind, ManaCost Mana, int Life = 0)
    {
        /// <summary>Energy paid instead of the mana cost (<see cref="CastingWayKind.PayEnergy"/>).</summary>
        public int Energy { get; init; }
        /// <summary>Evidence collected instead of the mana cost (<see cref="CastingWayKind.Evidence"/>).</summary>
        public int Evidence { get; init; }
        /// <summary>"By waterbending {X} rather than paying its mana cost": the waterbend paid instead.</summary>
        public int Waterbend { get; init; }
        /// <summary>Beam me up granted by a permanent that can't be the creature returned for it.</summary>
        public CardId? BeamExcept { get; init; }
        /// <summary>"If you cast a spell this way, you may cast it as though it had flash."</summary>
        public bool AsThoughFlash { get; init; }
    }

    /// <summary>Everything announced for a spell (601.2b) that changes what casting it costs.</summary>
    private sealed record CastingChoices(CastingWay Way)
    {
        /// <summary>The chosen one of the additional costs the caster pays exactly one of.</summary>
        public CostOption? Option { get; init; }
        /// <summary>Paying extra to cast it as though it had flash.</summary>
        public bool FlashExtra { get; init; }
        public bool Kicked { get; init; }
        /// <summary>X is the mana value of the card exiled from hand for the alternative cost.</summary>
        public bool XFromExiledHandCard { get; init; }
        /// <summary>The second kicker cost (<see cref="CardDefinition.Kicker2"/>) is paid.</summary>
        public bool Kicked2 { get; init; }
        /// <summary>A kicker cost is paid, whichever it is.</summary>
        public bool IsKicked => Kicked || Kicked2 || KickCount > 0;
        /// <summary>The buyback cost is paid (rule 702.27a).</summary>
        public bool BuybackPaid { get; init; }
        /// <summary>The optional additional cost (<see cref="CardDefinition.OptionalAdditionalCost"/>) is paid.</summary>
        public bool AdditionalCostPaid { get; init; }
        public int KickCount { get; init; }
        public int ReplicateCount { get; init; }
        public int SquadCount { get; init; }
        public bool OffspringPaid { get; init; }

        /// <summary>The offspring costs paid of the offspring abilities the spell gained ("creature spells you cast gain offspring {2}").</summary>
        public IReadOnlyList<ManaCost> GrantedOffspringPaid { get; init; } = Array.Empty<ManaCost>();
        /// <summary>For each replicate ability the spell has from a permanent ("artifact spells you cast have replicate {2}{U}"): its cost and the times it was paid.</summary>
        public IReadOnlyList<(ManaCost Cost, int Times)> GrantedReplicatePaid { get; init; } = Array.Empty<(ManaCost, int)>();
        /// <summary>Permanents sacrificed for "you may sacrifice any number of …; it costs {1} less for each".</summary>
        public int SacrificeAnyCount { get; init; }
        /// <summary>Cards exiled from hand for "you may exile any number of … cards from your hand; it costs {2} less for each".</summary>
        public int ExileFromHandAnyCount { get; init; }
        public int ExileGraveyardAnyCount { get; init; }
        /// <summary>Creatures tapped for "you may tap any number of untapped creatures you control; it costs {1} less for each".</summary>
        public int TapAnyCount { get; init; }
        /// <summary>Modes chosen beyond the first, each paying the escalate cost (rule 702.120).</summary>
        public int EscalatedModes { get; init; }
        /// <summary>All modes were chosen by paying the entwine cost (rule 702.42).</summary>
        public bool Entwined { get; init; }
        /// <summary>Tiered (rule 702.183a): the additional cost of the chosen mode.</summary>
        public ManaCost? Tier { get; init; }
        /// <summary>Artifacts tapped for improvise (rule 702.126), and artifacts and creatures tapped to waterbend: kept out of the mana payment.</summary>
        public IReadOnlyCollection<CardId> Improvised { get; init; } = Array.Empty<CardId>();
        /// <summary>Creatures tapped for convoke (rule 702.51): kept out of the mana payment.</summary>
        public IReadOnlyCollection<CardId> Convoked { get; init; } = Array.Empty<CardId>();
        public IReadOnlyList<Card> Spliced { get; init; } = Array.Empty<Card>();
        /// <summary>Conspire instances paid for (rule 702.78b: each is paid and copies separately).</summary>
        public int ConspireCount { get; init; }

        /// <summary>The casualty costs paid (the N of each instance paid, rule 702.153b).</summary>
        public IReadOnlyList<int> CasualtyPaid { get; init; } = Array.Empty<int>();
        /// <summary>The creature tapped for harmonize (702.180b): the spell costs {X} less, X its power.</summary>
        public CardId? HarmonizeTapped { get; init; }
        /// <summary>The creature sacrificed for emerge (702.119a): the spell costs less by its mana value.</summary>
        public CardId? EmergeSacrificed { get; init; }
        /// <summary>The permanent sacrificed for offering (702.48a): the total cost is less by its mana cost.</summary>
        public CardId? OfferingSacrificed { get; init; }
        public int X { get; init; }
    }

    private static readonly ManaCost FiveColors = ManaCost.Parse("{W}{U}{B}{R}{G}");

    /// <summary>
    /// "Each enchantment card (each nonland card) in your graveyard has escape. The escape cost is equal to the card's mana cost plus exile
    /// three other cards from your graveyard."
    /// </summary>
    /// <summary>An escape a resolved effect gave the card until end of turn (its cost and how many other cards it exiles).</summary>
    private (ObjectFilter Filter, ManaCost Cost, int Exile, int Turn)? TurnEscapeGrant(Card card) =>
        card.Zone != Zone.Graveyard ? null
            : State.GetPlayer(card.Owner).EscapeGrantsThisTurn.Where(g => g.Turn == State.TurnNumber && Matches(g.Filter with { Controller = ControllerFilter.Any }, card, card.Owner, card, card.Owner))
                .Cast<(ObjectFilter Filter, ManaCost Cost, int Exile, int Turn)?>().LastOrDefault();

    private ManaCost? GrantedEscape(Card card) => RuleGrantedEscape(card) ?? TurnEscapeGrant(card)?.Cost;

    private ManaCost? RuleGrantedEscape(Card card) =>
        card.Zone == Zone.Graveyard && !card.Definition.NoManaCost && ((card.Is(CardType.Enchantment) && HasRule(card.Owner, ExtraRules.GraveyardEnchantmentsHaveEscape))
            || (!card.Is(CardType.Land) && HasRule(card.Owner, ExtraRules.GraveyardNonlandCardsHaveEscape))
            || (card.HasSubtype("Dinosaur") && HasRule(card.Owner, ExtraRules.GraveyardDinosaursHaveEscape))) ? card.Definition.ManaCost : null;

    /// <summary>A "once each turn" top-of-library permission already used this turn.</summary>
    private bool LibraryTopOnceUsed(Card permanent) =>
        permanent.Definition.LibraryTopPlayOncePerTurn && State.LibraryTopCastsUsed.Contains((permanent.Id, permanent.Version, State.TurnNumber));

    /// <summary>The once-per-turn permission a cast from the top of the library uses: null when another permission lets the card be cast from there.</summary>
    private Card? OnlyOncePerTurnLibraryTopPermission(Card card, PlayerId caster)
    {
        var holders = State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.LibraryTopPlay is { } plays && !LibraryTopOnceUsed(p)
            && (p.Definition.LibraryTopPlayIf is not { } playIf || Holds(playIf, caster, p)) && Matches(plays with { Controller = ControllerFilter.Any }, card, caster, p, caster)).ToList();
        bool otherPermission = holders.Any(h => !h.Definition.LibraryTopPlayOncePerTurn) || LibraryTopPermissions(caster).Any() || State.GetPlayer(caster).PlayFromLibraryTopTurn == State.TurnNumber
            || ((Has(caster, Replacements.CreaturesFromLibraryTop) || Has(caster, Replacements.CastCreaturesFromLibraryTop)) && card.Is(CardType.Creature));
        return otherPermission ? null : holders.FirstOrDefault(h => h.Definition.LibraryTopPlayOncePerTurn);
    }

    /// <summary>The permanent whose "cast spells from the top of your library by [cost]" is the only permission letting the card be cast from there.</summary>
    private Card? LibraryTopCostHolder(Card card, PlayerId caster)
    {
        if (State.GetPlayer(caster).Library.FirstOrDefault() != card.Id) return null;
        var holders = State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.LibraryTopPlay is { } plays && !LibraryTopOnceUsed(p)
            && (p.Definition.LibraryTopPlayIf is not { } playIf || Holds(playIf, caster, p)) && Matches(plays with { Controller = ControllerFilter.Any }, card, caster, p, caster)).ToList();
        bool otherPermission = holders.Any(h => h.Definition.LibraryTopExtraCost is null) || LibraryTopPermissions(caster).Any() || State.GetPlayer(caster).PlayFromLibraryTopTurn == State.TurnNumber
            || ((Has(caster, Replacements.CreaturesFromLibraryTop) || Has(caster, Replacements.CastCreaturesFromLibraryTop)) && card.Is(CardType.Creature));
        return otherPermission ? null : holders.FirstOrDefault(h => h.Definition.LibraryTopExtraCost is not null);
    }

    /// <summary>The permanents whose "once each turn, pay {0} for a spell you cast from exile" was used, by turn.</summary>
    private readonly HashSet<(CardId Source, int Version, int Turn)> _freeFromExileUsed = new();

    /// <summary>A permanent of the caster's that still lets them pay {0} for a spell cast from exile this turn.</summary>
    private Card? FreeFromExileSource(PlayerId caster) =>
        State.PermanentsControlledBy(caster).FirstOrDefault(c => c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.FreeFromExileOncePerTurn) != 0
            && !_freeFromExileUsed.Contains((c.Id, c.Version, State.TurnNumber)));

    /// <summary>A permanent of the caster's that still lets them pay {0} for this spell this turn (its mana value is at most its time counters).</summary>
    private Card? FreeUpToTimeCountersSource(Card card, PlayerId caster) =>
        State.PermanentsControlledBy(caster).FirstOrDefault(c => c.HasTextAbilities && c.Definition.FreeUpToTimeCountersOncePerTurn
            && !_freeFromExileUsed.Contains((c.Id, c.Version, State.TurnNumber)) && card.ManaValue <= c.CounterCount(CounterKind.Time));

    /// <summary>A permanent of the caster's that still lets them cast this card by paying life equal to its mana value this turn.</summary>
    private Card? LifeOncePerTurnSource(Card card, PlayerId caster) =>
        State.ActivePlayer != caster ? null
        : State.PermanentsControlledBy(caster).FirstOrDefault(c => c.HasTextAbilities && !_freeFromExileUsed.Contains((c.Id, c.Version, State.TurnNumber))
            && (((c.Definition.ExtraRules & ExtraRules.LifeCastFromHandOncePerTurn) != 0 && card.Zone == Zone.Hand)
                || ((c.Definition.ExtraRules & ExtraRules.LifeCastEnchantmentOncePerTurn) != 0 && card.Is(CardType.Enchantment))));

    /// <summary>
    /// "Once during each of your turns, cast a spell from your hand or the top of your library without paying its mana cost" (or "an instant
    /// or sorcery spell from your hand"): a permanent still offering it for this card.
    /// </summary>
    private Card? FreeFromHandOrTopSource(Card card, PlayerId caster) =>
        State.ActivePlayer == caster && (card.Zone == Zone.Hand || State.GetPlayer(caster).Library.FirstOrDefault() == card.Id)
            ? State.PermanentsControlledBy(caster).FirstOrDefault(c => c.HasTextAbilities && OffersFreeCast(c, card.Zone == Zone.Hand, card)
                && !_freeFromExileUsed.Contains((c.Id, c.Version, State.TurnNumber)))
            : null;

    /// <summary>Whether the permanent's once-per-turn free cast covers this card cast from the hand (or the top of the library).</summary>
    private static bool OffersFreeCast(Card permanent, bool fromHand, Card card) =>
        (permanent.Definition.ExtraRules & ExtraRules.FreeFromHandOrTopOncePerTurn) != 0
        || (fromHand && (permanent.Definition.ExtraRules & ExtraRules.FreeInstantOrSorceryFromHandOncePerTurn) != 0 && (card.Is(CardType.Instant) || card.Is(CardType.Sorcery)))
        || (fromHand && (permanent.Definition.ExtraRules & ExtraRules.FreeNoncreatureOrRobotFromHandOncePerTurn) != 0 && (!card.Is(CardType.Creature) || card.HasSubtype("Robot")));

    /// <summary>The ways the card can be cast for right now (118.9), whether or not they can be paid.</summary>
    private List<CastingWay> CastingWays(Card card, PlayerId caster)
    {
        var ways = CastingWaysCore(card, caster);
        var beams = BeamMeUpWays(card, caster);
        if (beams.Count == 0) return ways;
        // Beam me up is a permission of its own: from the graveyard the plain mana cost needs another one.
        bool otherPermission = GraveyardCastByOtherPermission(card) || OncePerTurnGraveyardPermissions(card, caster).Count > 0
            || card.Definition.Flashback is not null || HasGrantedFlashback(card) || MayhemCastable(card);
        return (otherPermission ? ways : ways.Where(w => w.Kind is not (CastingWayKind.ManaCost or CastingWayKind.Prototype)).ToList()).Concat(beams).ToList();
    }

    private List<CastingWay> CastingWaysCore(Card card, PlayerId caster)
    {
        // A land card with morph or disguise can be cast only face down (rule 702.37c, 702.168a); a land is never cast otherwise.
        if (card.Is(CardType.Land) && !card.TurnedFaceDown)
            return card.Zone == Zone.Hand && card.PrintedDefinition.TurnFaceUpCost is not null ? new() { new(CastingWayKind.FaceDown, FaceDownCastCost) } : new();
        if ((card.Zone == Zone.Exile && State.PlayableFromExile.Any(p => p.Card == card.Id && p.Version == card.Version && p.WithoutPaying)) || _castFree.Contains(card.Id)
            || card.Zone == Zone.Exile && StaticExiledWithPermission(card, caster) is { Definition.CastExiledWithThisFree: true })
            return new() { new(CastingWayKind.WithoutPaying, ManaCost.Zero) };
        // Disturb (rule 702.146a): cast from the graveyard with its back face up, for its disturb cost.
        if (card.Zone == Zone.Graveyard && card.Definition.Disturb is { } disturb) return new() { new(CastingWayKind.ManaCost, disturb) };
        if (PaysLife(card)) return new() { new(CastingWayKind.PayLife, ManaCost.Zero, card.ManaValue) };
        // "You may cast spells from the top of your library. If you cast a spell this way, pay life equal to its mana value": the only way
        // through that permission; another permission to cast it from there lets it be paid for normally.
        if (card.Zone == Zone.Library && LibraryTopLifePermission(card, caster))
        {
            var life = new List<CastingWay> { new(CastingWayKind.PayLife, ManaCost.Zero, card.ManaValue) };
            if ((LibraryTopPermissions(caster).Any() || LibraryTopManaPermission(card, caster)) && !card.Definition.NoManaCost) life.Add(new(CastingWayKind.ManaCost, card.Definition.ManaCost));
            return life;
        }
        if (_miracleCost.TryGetValue(card.Id, out var miracle)) return new() { new(CastingWayKind.ManaCost, miracle) };
        // "You may spend mana from snow sources as though it were mana of any color to cast those spells."
        if (OpponentsExiledCastable(card, caster) && !PlayableExile(caster).Contains(card.Id))
            return card.Definition.NoManaCost ? new() : SnowForColors(card.Definition.ManaCost).Select(m => new CastingWay(CastingWayKind.ManaCost, m)).ToList();
        // A foretold card: cast on a later turn for its foretell cost (702.143a), unless something else lets it be cast from exile.
        if (Foretold(card) && !PlayableExile(caster).Contains(card.Id)) return new() { new(CastingWayKind.Foretold, card.ForetoldCost!) };
        // Airbend: "its owner may cast it for {2} rather than its mana cost"; another permission to cast it from exile lets it be paid for normally too.
        if (card.Zone == Zone.Exile && ExilePermissions(caster).Where(p => p.Card == card.Id).ToList() is { Count: > 0 } exilePermissions
            && exilePermissions.Where(p => p.AltCost is not null).Select(p => (Cost: p.AltCost!, p.AltWaterbend)).Distinct().ToList() is { Count: > 0 } altCosts)
        {
            // A waterbend alternative cost: no mana cost, the waterbend {X} paid as an additional cost would be (artifacts and creatures help).
            var airbent = altCosts.Select(a => a.AltWaterbend ? new CastingWay(CastingWayKind.RuleAlternative, ManaCost.Zero) { Waterbend = a.Cost.ManaValue }
                : new CastingWay(CastingWayKind.RuleAlternative, a.Cost)).ToList();
            if ((exilePermissions.Any(p => p.AltCost is null) || StaticExiledWithPermission(card, caster) is not null
                 || card.ExiledWith is not null && ExiledWithPlayRightFor(card, caster) is not null) && !card.Definition.NoManaCost)
                airbent.Insert(0, new(CastingWayKind.ManaCost, card.Definition.ManaCost));
            return airbent;
        }
        // A plotted card: cast on a later turn without paying its mana cost (702.170d).
        if (Plotted(card) && !PlayableExile(caster).Contains(card.Id)) return new() { new(CastingWayKind.WithoutPaying, ManaCost.Zero) };
        // Mayhem: cast from the graveyard for its mayhem cost the turn it was discarded.
        if (MayhemCastable(card) && card.Definition.Flashback is null && !State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version))
            return new() { new(CastingWayKind.ManaCost, MayhemCost(card)!) };
        if (card.Zone == Zone.Graveyard && card.Definition.Flashback is { } flashback && !State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version))
        {
            if (card.Definition.FlashbackReduction is { } reduction)
                flashback = flashback.MinusGeneric(Math.Max(0, Eval(reduction, new EffectContext(caster, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))));
            return new() { new(CastingWayKind.ManaCost, flashback) };
        }
        // Flashback a permanent gives with its own cost ("each Lesson card in your graveyard has flashback {1}"): that cost, or the mana cost
        // when another grant (or the card's own permission) uses it.
        if (card.Zone == Zone.Graveyard && !State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version)
            && FlashbackGrantsFor(card).ToList() is { Count: > 0 } grants && grants.All(g => g.Cost is not null)
            && !State.FlashbackGranted.Any(p => p.Card == card.Id && p.Version == card.Version)
            && !((card.Is(CardType.Instant) || card.Is(CardType.Sorcery))
                 && State.PermanentsControlledBy(card.Owner).Any(p => p.HasTextAbilities && p.Definition.GraveyardInstantsAndSorceriesHaveFlashback)))
            return grants.Select(g => g.Cost!).Distinct().Select(c => new CastingWay(CastingWayKind.ManaCost, c)).ToList();
        // Flashback granted with its own cost ("gains flashback {0} until end of turn"): that cost, not the card's mana cost.
        if (card.Zone == Zone.Graveyard && !State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version)
            && State.FlashbackGranted.LastOrDefault(p => p.Card == card.Id && p.Version == card.Version && p.AltCost is not null) is { AltCost: { } grantedCost })
            return new() { new(CastingWayKind.ManaCost, grantedCost) };
        var sneaks = SneakCosts(card, caster);
        // "You may cast creature spells from your graveyard using their sneak abilities": only that way, unless something else allows it.
        if (card.Zone == Zone.Graveyard && sneaks.Count > 0 && !GraveyardCastByOtherPermission(card) && OncePerTurnGraveyardPermissions(card, caster).Count == 0
            && !OwnGraveyardCastAbility(card) && HarmonizeCost(card) is null && (card.Definition.Escape ?? GrantedEscape(card)) is null)
            return sneaks.Select(m => new CastingWay(CastingWayKind.Sneak, m)).ToList();
        // A card with no mana cost can't be cast by paying it (118.6); only the other ways below, if any.
        var ways = card.Definition.NoManaCost ? new List<CastingWay>() : new List<CastingWay> { new(CastingWayKind.ManaCost, card.Definition.ManaCost) };
        ways.AddRange(sneaks.Select(m => new CastingWay(CastingWayKind.Sneak, m)));
        if (card.Zone == Zone.Hand && card.Definition.Dash is { } dash) ways.Add(new(CastingWayKind.Dash, dash)); // 702.109a
        if (card.Definition.Warp is { } warp && (card.Zone == Zone.Hand || WarpFromGraveyard(card)))
        {
            // 702.185a; "you may cast this card from your graveyard using its warp ability": only that way, unless something else allows it.
            var warpWay = new CastingWay(CastingWayKind.Warp, warp, card.Definition.WarpLife);
            if (card.Zone == Zone.Graveyard && !GraveyardCastByOtherPermission(card) && OncePerTurnGraveyardPermissions(card, caster).Count == 0)
                return new() { warpWay };
            ways.Add(warpWay);
        }
        // Warp given to cards in the hand by a permanent ("artifact cards … in your hand have warp {2}{R}"): one more warp cost each.
        if (card.Zone == Zone.Hand)
            foreach (var granter in State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.GrantsWarp is not null).ToList())
                if (granter.Definition.GrantsWarp is var (warpCards, grantedWarp) && Matches(warpCards with { Controller = ControllerFilter.Any }, card, caster, granter, caster)
                    && !ways.Any(w => w.Kind == CastingWayKind.Warp && w.Mana.Equals(grantedWarp)))
                    ways.Add(new(CastingWayKind.Warp, grantedWarp));
        if (card.Definition.Evoke is { } evoke) ways.Add(new(CastingWayKind.Evoke, evoke)); // an alternative cost (702.74a)
        if (card.Definition.WebSlinging is { } web) ways.Add(new(CastingWayKind.WebSlinging, web)); // an alternative cost
        // Web-slinging given to the spells a player casts by a permanent: one more web-slinging cost each (a spell's characteristics as it would be cast).
        foreach (var granter in State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.GrantsWebSlinging is not null).ToList())
            if (granter.Definition.GrantsWebSlinging is var (webSpells, grantedWeb) && Matches(webSpells with { Controller = ControllerFilter.Any }, card, caster, granter, caster)
                && !ways.Any(w => w.Kind == CastingWayKind.WebSlinging && w.Mana.Equals(grantedWeb)))
                ways.Add(new(CastingWayKind.WebSlinging, grantedWeb));
        // "Gain evoke {N} as you cast them": one more evoke cost per permanent granting it.
        if (card.Zone == Zone.Hand && card.Types.IsPermanent())
            foreach (var granted in GrantedEvokeCosts(card, caster).Where(g => !ways.Any(w => w.Kind == CastingWayKind.Evoke && w.Mana.Equals(g))))
                ways.Add(new(CastingWayKind.Evoke, granted));
        // "You may cast this card from your graveyard using its bestow ability": only bestowed, unless something else allows it.
        if (BestowFromGraveyard(card) && !GraveyardCastByOtherPermission(card) && OncePerTurnGraveyardPermissions(card, caster).Count == 0)
            return new() { new(CastingWayKind.Bestow, card.PrintedDefinition.Bestow!) };
        if (MutateFromGraveyard(card) && !GraveyardCastByOtherPermission(card) && OncePerTurnGraveyardPermissions(card, caster).Count == 0)
            return new() { new(CastingWayKind.Mutate, card.PrintedDefinition.Mutate!) };
        if (card.Definition.Blitz is { } blitz && (card.Zone == Zone.Hand || BlitzFromGraveyard(card)))
        {
            // 702.152a; "you may cast this card from your graveyard using its blitz ability": only that way, unless something else allows it.
            if (card.Zone == Zone.Graveyard && !GraveyardCastByOtherPermission(card) && OncePerTurnGraveyardPermissions(card, caster).Count == 0)
                return new() { new(CastingWayKind.Blitz, blitz) };
            ways.Add(new(CastingWayKind.Blitz, blitz));
        }
        if (card.Zone == Zone.Graveyard && HarmonizeCost(card) is { } harmonize)
        {
            // 702.180a: from the graveyard only with harmonize, unless something else lets it be cast from there.
            if (!GraveyardCastByOtherPermission(card) && OncePerTurnGraveyardPermissions(card, caster).Count == 0 && !OwnGraveyardCastAbility(card))
                return new() { new(CastingWayKind.Harmonize, harmonize) };
            ways.Add(new(CastingWayKind.Harmonize, harmonize));
        }
        if (card.Zone == Zone.Graveyard && (card.Definition.Escape ?? GrantedEscape(card)) is { } escape)
        {
            // 702.138a: from the graveyard only with escape, unless something else lets it be cast from there.
            if (!GraveyardCastByOtherPermission(card) && OncePerTurnGraveyardPermissions(card, caster).Count == 0 && !OwnGraveyardCastAbility(card))
                return new() { new(CastingWayKind.Escape, escape) };
            ways.Add(new(CastingWayKind.Escape, escape));
        }
        if (card.Zone == Zone.Graveyard && GraveyardAlternative(card, caster) is { } fromGraveyard)
        {
            // Only that way from the graveyard, unless something else lets it be cast from there.
            if (!GraveyardCastByOtherPermission(card) && OncePerTurnGraveyardPermissions(card, caster).Count == 0 && !OwnGraveyardCastAbility(card))
                return new() { new(CastingWayKind.Alternative, fromGraveyard) };
            ways.Add(new(CastingWayKind.Alternative, fromGraveyard));
        }
        if (card.Definition.Emerge is { } emerge) ways.Add(new(CastingWayKind.Emerge, emerge)); // an alternative cost (702.119a)
        // "Each creature spell you cast has emerge. The emerge cost is equal to its mana cost."
        if (card.Is(CardType.Creature) && !card.Definition.NoManaCost && card.Definition.Emerge != card.Definition.ManaCost
            && State.PermanentsControlledBy(caster).Any(p => p.HasTextAbilities && p.Definition.CreatureSpellsHaveEmerge))
            ways.Add(new(CastingWayKind.Emerge, card.Definition.ManaCost));
        // "Dinosaur spells you cast have prowl {2}{R}" (702.76a): castable for it if the caster dealt combat damage to a player this turn
        // with a creature that had one of the spell's creature types.
        if (card.Definition.Prowl is { } ownProwl && Prowls(card, caster)) ways.Add(new(CastingWayKind.Prowl, ownProwl));
        if (Prowls(card, caster))
            foreach (var granter in State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.ProwlGrantedTo is not null).ToList())
                if (Matches(granter.Definition.ProwlGrantedTo! with { Controller = ControllerFilter.Any }, card, caster, granter, caster)
                    && !ways.Any(w => w.Kind == CastingWayKind.Prowl && w.Mana.Equals(granter.Definition.GrantedProwlCost)))
                    ways.Add(new(CastingWayKind.Prowl, granter.Definition.GrantedProwlCost!));
        if (card.Definition.Overload is { } overload) ways.Add(new(CastingWayKind.Overload, overload)); // 702.96a
        if (card.Definition.Cleave is { } cleave) ways.Add(new(CastingWayKind.Cleave, cleave)); // 702.148a
        // Spectacle (702.137a): "you may cast this spell for its spectacle cost rather than its mana cost if an opponent lost life this turn."
        if (card.Definition.Spectacle is { } spectacle && State.OpponentsOf(caster).Any(o => State.GetPlayer(o).LifeLostThisTurn > 0))
            ways.Add(new(CastingWayKind.Spectacle, spectacle));
        if (card.Definition.Impending is { } impending) ways.Add(new(CastingWayKind.Impending, impending)); // 702.176a
        if (card.PrintedDefinition.Bestow is { } bestow && !card.TurnedFaceDown) ways.Add(new(CastingWayKind.Bestow, bestow)); // 702.103a
        if (card.PrintedDefinition.Mutate is { } mutate && !card.TurnedFaceDown) ways.Add(new(CastingWayKind.Mutate, mutate)); // 702.140a
        if (card.PrintedDefinition.Prototype is { } prototype && !card.TurnedFaceDown) ways.Add(new(CastingWayKind.Prototype, prototype.Cost)); // 702.160a
        if (card.Zone == Zone.Hand && card.PrintedDefinition.TurnFaceUpCost is not null) ways.Add(new(CastingWayKind.FaceDown, FaceDownCastCost)); // 702.37c, 702.168a
        if (card.Definition.AlternativeCost is { } alt && (alt.If is null || Holds(alt.If, caster, card))) ways.Add(new(CastingWayKind.Alternative, alt.Cost) { AsThoughFlash = alt.AsThoughFlash });
        // "You may pay eight {E} rather than pay the mana cost for permanent spells you cast": one way per amount (the cheapest is enough).
        if (card.Types.IsPermanent() && !card.Definition.NoManaCost
            && State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.PermanentSpellsForEnergy > 0)
                .Select(p => p.Definition.PermanentSpellsForEnergy).DefaultIfEmpty(0).Min() is > 0 and var energyCost)
            ways.Add(new(CastingWayKind.PayEnergy, ManaCost.Zero) { Energy = energyCost });
        // "You may cast creature spells with mana value 3 or less by paying {E} rather than paying their mana costs" (and as though they had flash).
        if (!card.Definition.NoManaCost)
            foreach (var grant in SpellsForEnergyGrants(card, caster).Distinct())
                ways.Add(new(CastingWayKind.PayEnergy, ManaCost.Zero) { Energy = grant.Energy, AsThoughFlash = grant.AsThoughFlash });
        // "You may collect evidence 10 rather than pay the mana cost for spells you cast": the smallest amount is enough.
        if (!card.Definition.NoManaCost
            && State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.SpellsForEvidence > 0)
                .Select(p => p.Definition.SpellsForEvidence).DefaultIfEmpty(0).Min() is > 0 and var evidence)
            ways.Add(new(CastingWayKind.Evidence, ManaCost.Zero) { Evidence = evidence });
        // "You may pay {W}{U}{B}{R}{G} rather than pay the mana cost for spells you cast."
        if (!card.Definition.NoManaCost)
            foreach (var cost in State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.SpellsAlternativeCost is { } offer
                         && Matches(offer.Spells with { Controller = ControllerFilter.Any }, card, caster, p, caster)).Select(p => p.Definition.SpellsAlternativeCost!.Value.Cost).Distinct())
                ways.Add(new(CastingWayKind.RuleAlternative, cost)); // "you may pay {1} rather than pay the mana cost for Rune spells you cast"
        if (HasRule(caster, ExtraRules.YourSpellsForFiveColors)) ways.Add(new(CastingWayKind.RuleAlternative, FiveColors));
        // "Once each turn, you may pay {0} rather than pay the mana cost for a spell you cast from exile."
        if (card.Zone == Zone.Exile && FreeFromExileSource(caster) is not null) ways.Add(new(CastingWayKind.FreeFromExile, ManaCost.Zero));
        if (FreeFromHandOrTopSource(card, caster) is not null) ways.Add(new(CastingWayKind.FreeFromExile, ManaCost.Zero));
        // "Once each turn, you may pay {0} rather than pay the mana cost for a spell you cast with mana value X or less, where X is the number
        // of time counters on this enchantment."
        if (FreeUpToTimeCountersSource(card, caster) is not null) ways.Add(new(CastingWayKind.FreeUpToTimeCounters, ManaCost.Zero));
        // "Once during each of your turns, you may cast a spell from your hand / an enchantment spell by paying life equal to its mana value."
        if (LifeOncePerTurnSource(card, caster) is not null) ways.Add(new(CastingWayKind.LifeOncePerTurn, ManaCost.Zero, card.ManaValue));
        // "Rather than pay the mana cost of the next spell you cast this turn, you may pay life equal to that spell's mana value."
        if (State.GetPlayer(caster).NextSpellMayPayLifeThisTurn && !card.Definition.NoManaCost) ways.Add(new(CastingWayKind.PayLife, ManaCost.Zero, card.ManaValue));
        if (card.Zone == Zone.Hand && (Has(caster, Replacements.CastFromHandFree) || State.GetPlayer(caster).CastFromHandFreeTurn == State.TurnNumber)) ways.Add(new(CastingWayKind.WithoutPaying, ManaCost.Zero));
        // "The next spell you cast this turn of the chosen type can be cast without paying its mana cost."
        else if (State.GetPlayer(caster).NextSpellOfTypeFreeThisTurn.Any(card.Is)) ways.Add(new(CastingWayKind.WithoutPaying, ManaCost.Zero));
        else if (State.GetPlayer(caster).NextSpellFreeThisTurn.Any(f => Matches(f with { Controller = ControllerFilter.Any }, card, caster, null, caster)))
            ways.Add(new(CastingWayKind.WithoutPaying, ManaCost.Zero));
        // "The first spell each player casts during each of their turns may be cast without paying its mana cost" (any player's permanent).
        else if (caster == State.ActivePlayer && State.GetPlayer(caster).SpellsCastThisTurn.Count == 0
                 && State.Battlefield.Select(State.GetCard).Any(p => p.HasTextAbilities && p.Definition.FirstSpellEachTurnFree))
            ways.Add(new(CastingWayKind.WithoutPaying, ManaCost.Zero));
        // "You may cast Dragon spells without paying their mana costs": wherever the card can be cast from.
        else if (State.PermanentsControlledBy(caster).Any(p => p.HasTextAbilities && p.Definition.CastSpellsFree is { } free
                     && Matches(free with { Controller = ControllerFilter.Any }, card, caster, p, caster)))
            ways.Add(new(CastingWayKind.WithoutPaying, ManaCost.Zero));
        // "Spells with mana value less than or equal to the number of creatures you control from your hand without paying their mana costs."
        else if (card.Zone == Zone.Hand && State.PermanentsControlledBy(caster).Any(p => p.HasTextAbilities && p.Definition.CastFromHandFreeUpTo is { } upTo
                     && ManaValueOf(card) <= Eval(upTo, new EffectContext(caster, p, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))))
            ways.Add(new(CastingWayKind.WithoutPaying, ManaCost.Zero));
        return ways;
    }

    /// <summary>
    /// The total cost (rule 601.2f): the way's cost with X (zero when not paying the mana cost, 107.3b), plus commander tax
    /// (903.8), additional mana costs and increases, minus reductions, which reduce generic mana only, X included. Before
    /// targets are chosen (<paramref name="targets"/> null), a reduction for what the spell targets assumes the best legal target.
    /// </summary>
    private ManaCost TotalCastingCost(Card card, PlayerId caster, CastingChoices c, IReadOnlyList<ChosenTarget>? targets)
    {
        var total = TotalBeforeMinimum(card, caster, c, targets);
        // "Each spell that would cost less than three mana to cast costs three mana to cast": after every increase and reduction.
        int least = State.Battlefield.Select(State.GetCard).Where(p => !p.Tapped && p.HasTextAbilities).Select(p => p.Definition.SpellsCostAtLeastWhileUntapped).DefaultIfEmpty(0).Max();
        return least == 0 ? total : total.AtLeast(least);
    }

    private ManaCost TotalBeforeMinimum(Card card, PlayerId caster, CastingChoices c, IReadOnlyList<ChosenTarget>? targets)
    {
        // Cast face down, increases and reductions see the face-down spell ("face-down creature spells you cast cost {1} less", 708.4),
        // also when the cost is worked out before the way is chosen.
        if (c.Way.Kind != CastingWayKind.FaceDown || card.TurnedFaceDown) return TotalCastingCostAsItIs(card, caster, c, targets);
        var faceDownAs = card.FaceDownAs;
        card.TurnedFaceDown = true;
        if (card.PrintedDefinition.Morph is null && card.PrintedDefinition.Disguise is not null) card.FaceDownAs = Card.FaceDownWardCreature;
        try { return TotalCastingCostAsItIs(card, caster, c, targets); }
        finally { card.TurnedFaceDown = false; card.FaceDownAs = faceDownAs; }
    }

    private ManaCost TotalCastingCostAsItIs(Card card, PlayerId caster, CastingChoices c, IReadOnlyList<ChosenTarget>? targets)
    {
        var cost = c.Way.Mana.WithX(c.X);
        if (card.Zone == Zone.Command && Config.Commander is { } rules)
            cost = cost.PlusGeneric(rules.TaxPerCast * State.GetPlayer(card.Owner).CommanderCasts.GetValueOrDefault(card.Id));
        if (c.FlashExtra && card.Definition.FlashExtraCost is { } flash) cost = cost.Plus(flash);
        // "You may cast this creature from your graveyard if you pay {1} more to cast it for each other creature card in your graveyard."
        if (card.Zone == Zone.Graveyard && card.Definition.GraveyardCastMoreFor is { } graveyardMore)
            cost = cost.PlusGeneric(Math.Max(0, Eval(graveyardMore, new EffectContext(caster, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))));
        // "Costs {2} more to cast if it targets a Dragon": only once targets are chosen (before that, the cheaper case is possible).
        if (card.Definition.CostIncreaseIfTargetsFilter is { } dearer && targets is not null
            && targets.Any(t => t.Target.Card is { } tc && State.GetCard(tc) is var tcard && Matches(dearer with { Controller = ControllerFilter.Any }, tcard, tcard.Controller, card, caster)))
            cost = cost.PlusGeneric(card.Definition.CostIncreaseIfTargets);
        cost = cost.PlusGeneric(TargetingTax(caster, targets, spells: true));
        // "Spells your opponents cast cost {1} more to cast for each target" (each target counts, the same object twice too).
        int perTargetMore = State.Battlefield.Select(State.GetCard).Count(p => p.HasTextAbilities && p.Definition.OpponentSpellsCostMorePerTarget && State.OpponentsOf(p.Controller).Contains(caster));
        if (perTargetMore > 0 && targets is not null) cost = cost.PlusGeneric(perTargetMore * targets.Count(t => !t.Target.IsNone));
        if (c.Option?.Mana is { } optionMana) cost = cost.Plus(optionMana);
        // Waterbend {N} as an additional cost: {N} more (artifacts and creatures tapped while paying pay for some of it).
        // "Reveal a Dinosaur card from your hand or pay {1}" with none to reveal: only the mana is left.
        foreach (var extra in NonManaCastingCosts(card, c).Where(e => e.RevealFromHandOrPay is not null && RevealableInsteadOfPaying(card, caster, e).Count == 0))
            cost = cost.PlusGeneric(extra.RevealOrPay);
        if (NonManaCastingCosts(card, c).Sum(e => e.Waterbend) is var waterbend and > 0) cost = cost.PlusGeneric(waterbend);
        if (c.Kicked && card.Definition.Kicker is { } kicker) cost = cost.Plus(kicker.WithX(c.X)); // "Kicker {X}"
        if (c.Kicked2 && card.Definition.Kicker2 is { } kicker2) cost = cost.Plus(kicker2);
        if (c.BuybackPaid && card.Definition.Buyback is { } buyback) cost = cost.Plus(buyback);
        for (int i = 0; i < c.KickCount; i++) cost = cost.Plus(card.Definition.Multikicker!);
        if (card.Definition.Replicate is { } replicateMana) for (int i = 0; i < c.ReplicateCount; i++) cost = cost.Plus(replicateMana);
        for (int i = 0; i < c.SquadCount; i++) cost = cost.Plus(card.Definition.Squad!);
        if (c.OffspringPaid && card.Definition.Offspring is { } offspring) cost = cost.Plus(offspring);
        foreach (var granted in c.GrantedOffspringPaid) cost = cost.Plus(granted);
        foreach (var (replicateCost, times) in c.GrantedReplicatePaid)
            for (int i = 0; i < times; i++) cost = cost.Plus(replicateCost.WithX(c.X));
        if (card.Definition.Escalate is { } escalate)
            for (int i = 0; i < c.EscalatedModes; i++) cost = cost.Plus(escalate);
        if (c.Entwined && card.Definition.Entwine is { } entwine) cost = cost.Plus(entwine);
        if (c.Tier is { } tier) cost = cost.Plus(tier);
        foreach (var other in c.Spliced) cost = cost.Plus(other.Definition.Splice!);
        foreach (var taxer in State.Battlefield.Select(State.GetCard))
            foreach (var increase in taxer.Abilities.OfType<SpellCostIncrease>())
                // "Spells your opponents cast cost {1} more": only an opponent of the taxer's controller pays it.
                if (Matches(increase.Spells with { Controller = ControllerFilter.Any }, card, caster, taxer, taxer.Controller)
                    && !(increase.ExceptOnCastersTurn && State.ActivePlayer == caster)
                    && !(increase.EnchantedPlayerOnly && taxer.AttachedPlayer != caster)
                    && (increase.While is not { } taxWhile || Holds(taxWhile, taxer.Controller, taxer))
                    && (increase.Spells.Controller != ControllerFilter.Opponent || State.OpponentsOf(taxer.Controller).Contains(caster)))
                    // The spell being cast is counted once its casting is done (Game.Priority), so these are the other ones.
                    cost = cost.PlusGeneric(increase.PerOtherSpellThisTurn ? increase.Amount * State.GetPlayer(caster).SpellsCastThisTurn.Count : increase.Amount);
        foreach (var (taxOwner, taxed, taxAmount) in State.OpponentSpellTaxesUntilYourNextTurn)
            if (State.OpponentsOf(taxOwner).Contains(caster) && Matches(taxed with { Controller = ControllerFilter.Any }, card, caster, null, taxOwner))
                cost = cost.PlusGeneric(taxAmount);
        // "Each spell cast this way costs {1} more": a card only that kind of permission lets its caster play.
        if (card.Zone == Zone.Exile && State.PlayableFromExile.Where(p => p.Card == card.Id && p.Version == card.Version && p.Player == caster).ToList() is { Count: > 0 } exilePerms
            && exilePerms.Min(p => p.CostMore) is > 0 and var exileTax && ExiledWithPlayRightFor(card, caster) is null) cost = cost.PlusGeneric(exileTax);
        // "Costs {1} more for each target beyond the first": before targets are chosen, as if it had one.
        if (card.Definition.ExtraTargetCost > 0 && targets is not null)
            cost = cost.PlusGeneric(card.Definition.ExtraTargetCost * Math.Max(0, targets.Count(t => !t.Target.IsNone) - 1));
        if (card.Definition.ExtraTargetCostMana is { } strive && targets is not null)
            for (int extra = targets.Count(t => !t.Target.IsNone) - 1; extra > 0; extra--) cost = cost.Plus(strive);
        // Offering (702.48a): the total cost is reduced by the sacrificed permanent's mana cost, colored symbols included.
        if (c.OfferingSacrificed is { } offered) cost = cost.MinusManaCost(State.GetCard(offered).Definition.ManaCost);
        int genericBefore = cost.Generic;
        int harmonized = c.HarmonizeTapped is { } tapped ? Math.Max(0, State.GetCard(tapped).Power) : 0;
        harmonized += c.EmergeSacrificed is { } emerged ? ManaValueOf(State.GetCard(emerged)) : 0; // emerge: less by its mana value (702.119a)
        int ifPaid = card.Definition.SelfCostReduction is { IfAdditionalCostPaid: true } paidReduction && c.AdditionalCostPaid ? paidReduction.Amount : 0;
        // "Dash costs you pay cost {2} less": each such permanent the caster controls, when the spell is cast for its dash cost.
        if (c.Way.Kind == CastingWayKind.Dash)
            ifPaid += State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities).Sum(p => p.Definition.DashCostsLess);
        // "Spells you cast cost {1} less to cast for each target": before targets are chosen, its required targets.
        int perTargetLess = State.PermanentsControlledBy(caster).Count(p => p.HasTextAbilities && p.Definition.YourSpellsCostLessPerTarget);
        if (perTargetLess > 0)
            perTargetLess *= targets is not null ? targets.Count(t => !t.Target.IsNone) : CastingTargets(card.Definition)?.Targets.Count(spec => !IsUpTo(spec)) ?? 0;
        cost = MinusColoredReductions(cost.MinusGeneric(CostReductionFor(card, caster, targets) + perTargetLess + ifPaid + (card.Definition.SacrificeAnyNoReduction ? 0 : c.SacrificeAnyCount * card.Definition.SacrificeAnyReductionEach) + c.ExileFromHandAnyCount * card.Definition.ExileFromHandAnyReductionEach + c.ExileGraveyardAnyCount * (card.Definition.CastExileGraveyardAny?.ReducesEach ?? 0) + (card.Definition.TapAnyNoReduction ? 0 : c.TapAnyCount) + harmonized), card, caster, targets);
        // "Spend only black mana on X": the X part of the generic mana (what reductions left of it) is paid with that type only.
        if (card.Definition.XManaType is { } xType && c.X > 0 && c.Way.Mana.XCount > 0)
        {
            int xPart = c.X * c.Way.Mana.XCount;
            int reduced = genericBefore - cost.Generic;
            int xLeft = Math.Max(0, xPart - Math.Max(0, reduced - (genericBefore - xPart)));
            cost = new ManaCost(cost.Generic - xLeft, cost.Pips.Concat(Enumerable.Repeat(xType, xLeft)).ToList(), cost.Hybrid)
            { Phyrexian = cost.Phyrexian, MonoHybrid = cost.MonoHybrid, PendingGenericReduction = cost.PendingGenericReduction };
        }
        // "You may spend mana as though it were mana of any color to cast those spells": colored symbols take any mana, {C} still colorless.
        if ((card.Zone == Zone.Exile && ExiledWithPlayRightFor(card, caster) is { AnyColor: true })
            || (card.Zone == Zone.Exile && StaticExiledWithPermission(card, caster) is { Definition.CastExiledWithThisAnyColor: true })
            || PlayableFromAnothersLibraryTop(card, caster) // "… the top card of their library, and mana as though it were mana of any color"
            || State.PermanentsControlledBy(caster).Any(p => p.HasTextAbilities && p.Definition.AnyColorForSpells is { } anyColorFor
                && Matches(anyColorFor with { Controller = ControllerFilter.Any }, card, caster, p, caster))) // "… to cast Case spells"
        {
            int colorlessPips = cost.Pips.Count(p => p == ManaType.Colorless);
            return new ManaCost(Math.Max(0, cost.ManaValue - colorlessPips - cost.Phyrexian.Count - cost.MonoHybrid.Count - cost.PendingGenericReduction), Enumerable.Repeat(ManaType.Colorless, colorlessPips).ToList()) { Phyrexian = cost.Phyrexian };
        }
        // "Mana of any type can be spent" to pay it.
        bool anyType = (card.Is(CardType.Creature) && Has(caster, Replacements.CreaturesFromLibraryTop))
                       || (card.Zone == Zone.Exile && card.CounterCount(CounterKind.Stash) > 0 && Has(caster, Replacements.PlayStashedCards))
                       || (card.Zone == Zone.Exile && State.PlayableFromExile.Any(p => p.Card == card.Id && p.Version == card.Version && p.AnyManaType))
                       || (card.Zone == Zone.Graveyard && State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version && p.AnyManaType))
                       || ExiledCastableWith(card, caster) is not null
                       || PlaysCardsYouExiledWithCounter(card, caster) is not null
                       || (card.Zone == Zone.Exile && StaticExiledWithPermission(card, caster) is { Definition.CastExiledWithThisAnyMana: true });
        // "As though it were mana of any color": the colored symbols take any mana, a {C} still takes colorless mana.
        if (anyType && card.Zone == Zone.Exile && !(card.Is(CardType.Creature) && Has(caster, Replacements.CreaturesFromLibraryTop))
            && State.PlayableFromExile.Where(p => p.Card == card.Id && p.Version == card.Version && p.AnyManaType).ToList() is { Count: > 0 } perms && perms.All(p => p.AnyColorOnly)
            && !(card.CounterCount(CounterKind.Stash) > 0 && Has(caster, Replacements.PlayStashedCards)) && ExiledCastableWith(card, caster) is null)
        {
            int colorless = cost.Pips.Count(p => p == ManaType.Colorless);
            return new ManaCost(Math.Max(0, cost.ManaValue - colorless - cost.Phyrexian.Count - cost.MonoHybrid.Count - cost.PendingGenericReduction), Enumerable.Repeat(ManaType.Colorless, colorless).ToList()) { Phyrexian = cost.Phyrexian };
        }
        if (card.Zone == Zone.Graveyard && State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version && p.AnyManaType && p.AnyColorOnly)
            || PlaysCardsYouExiledWithCounter(card, caster) is not null)
        {
            int colorless = cost.Pips.Count(p => p == ManaType.Colorless);
            return new ManaCost(Math.Max(0, cost.ManaValue - colorless - cost.Phyrexian.Count - cost.MonoHybrid.Count - cost.PendingGenericReduction), Enumerable.Repeat(ManaType.Colorless, colorless).ToList()) { Phyrexian = cost.Phyrexian };
        }
        // With mana of any type, a {2/W} is best paid as one mana of its color (any mana does).
        if (anyType) return new ManaCost(Math.Max(0, cost.ManaValue - cost.Phyrexian.Count - cost.MonoHybrid.Count - cost.PendingGenericReduction), Array.Empty<ManaType>()) { Phyrexian = cost.Phyrexian };
        // "You may spend colorless mana as though it were mana of any color to cast that spell": each colored symbol may take {C} too.
        if (card.Zone == Zone.Exile && State.PlayableFromExile.Any(p => p.Card == card.Id && p.Version == card.Version && p.ColorlessAsAnyColor))
            cost = cost with { ColorlessPaysColored = true };
        return BlackLifeRule(caster, cost);
    }

    /// <summary>"[As long as …,] you may cast this card from your graveyard by paying [cost] rather than paying its mana cost."</summary>
    private ManaCost? GraveyardAlternative(Card card, PlayerId caster) =>
        card.Definition.GraveyardAlternativeCost is { } cost && (card.Definition.GraveyardAlternativeCostIf is not { } only || Holds(only, caster, card)) ? cost : null;

    /// <summary>
    /// Flashback a card in a graveyard has from an effect (its cost is its mana cost): "target card gains flashback until end of turn",
    /// or "each instant and sorcery card in your graveyard has flashback" from a permanent its owner controls.
    /// </summary>
    private bool HasGrantedFlashback(Card card) =>
        card.Zone == Zone.Graveyard
        && (State.FlashbackGranted.Any(p => p.Card == card.Id && p.Version == card.Version)
            || ((card.Is(CardType.Instant) || card.Is(CardType.Sorcery))
                && State.PermanentsControlledBy(card.Owner).Any(p => p.HasTextAbilities && p.Definition.GraveyardInstantsAndSorceriesHaveFlashback))
            || FlashbackGrantsFor(card).Any());

    /// <summary>The flashback a permanent its owner controls gives this graveyard card ("during your turn, each Lesson card in your graveyard has flashback {1}").</summary>
    private IEnumerable<GraveyardFlashbackGrant> FlashbackGrantsFor(Card card) =>
        card.Zone != Zone.Graveyard
            ? Enumerable.Empty<GraveyardFlashbackGrant>()
            : State.PermanentsControlledBy(card.Owner).Where(p => p.HasTextAbilities)
                .SelectMany(p => p.Definition.GraveyardFlashbackGrants.Where(g => (!g.YourTurnOnly || State.ActivePlayer == card.Owner)
                    && Matches(g.Filter with { Controller = ControllerFilter.Any }, card, card.Owner, p, p.Controller)))
                .ToList();

    /// <summary>Cast with flashback (from the graveyard, exiled when it leaves the stack, 702.34a).</summary>
    private bool IsFlashbackCast(Card card) =>
        (card.Zone == Zone.Graveyard
         && (card.Definition.Flashback is not null || HasGrantedFlashback(card))
         && !State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version))
        || IsJumpStartCast(card); // exiled as it leaves the stack too (702.133a)

    /// <summary>The non-mana costs the announcements commit to (601.2b): additional costs and those of casting from the graveyard.</summary>
    private List<ExtraCost> NonManaCastingCosts(Card card, CastingChoices c)
    {
        var costs = new List<ExtraCost?> { card.Definition.AdditionalCost, c.Option?.Extra, c.Kicked ? card.Definition.KickerExtra : null, c.FlashExtra && !(c.AdditionalCostPaid && card.Definition.FlashExtraCostExtra is { Teamwork: true }) ? card.Definition.FlashExtraCostExtra : null,
            c.AdditionalCostPaid ? card.Definition.OptionalAdditionalCost : null, c.BuybackPaid ? card.Definition.BuybackExtra : null };
        if (card.Zone == Zone.Graveyard) costs.Add(GraveyardCost(card));
        foreach (var spliced in c.Spliced) costs.Add(spliced.Definition.SpliceExtraCost); // "Splice onto Arcane—Sacrifice two Mountains"
        // Cast with "… by removing three counters from among creatures you control in addition to paying their other costs" (no other permission).
        if (card.Zone == Zone.Exile && StaticExiledWithPermission(card, card.Owner) is { } holder && ExiledWithPlayRightFor(card, card.Owner) is null
            && !State.PlayableFromExile.Any(p => p.Card == card.Id && p.Version == card.Version && p.Player == card.Owner))
            costs.Add(holder.Definition.CastExiledWithThisExtra);
        if (c.Way.Kind == CastingWayKind.Alternative)
            costs.Add(c.XFromExiledHandCard && card.Definition.AlternativeCost?.Extra is { ExileFromHand: { } withX } setsX
                ? setsX with { ExileFromHand = withX with { MinManaValue = c.X, MaxManaValue = c.X } } : card.Definition.AlternativeCost?.Extra);
        if (c.Way.Energy > 0) costs.Add(new ExtraCost { Energy = c.Way.Energy });
        if (c.Way.Kind == CastingWayKind.Bestow && card.PrintedDefinition.BestowExtra is { } bestowExtra) costs.Add(bestowExtra); // "Bestow—{R}, Collect evidence 6"
        if (c.ReplicateCount > 0 && card.Definition.ReplicateEnergy > 0) costs.Add(new ExtraCost { Energy = c.ReplicateCount * card.Definition.ReplicateEnergy }); // "Replicate—Pay {E}{E}{E}"
        if (c.Way.Evidence > 0) costs.Add(new ExtraCost { CollectEvidence = c.Way.Evidence });
        if (c.Way.Waterbend > 0) costs.Add(new ExtraCost { Waterbend = c.Way.Waterbend });
        // Beam me up: "if you also return a creature you control to its owner's hand".
        if (c.Way.Kind == CastingWayKind.BeamMeUp) costs.Add(new ExtraCost { ReturnToHand = new ObjectFilter(CardType.Creature), ReturnToHandExcept = c.Way.BeamExcept, ReturnToHandBeam = true });
        // Web-slinging: "if you also return a tapped creature you control to its owner's hand".
        if (c.Way.Kind == CastingWayKind.WebSlinging) costs.Add(new ExtraCost { ReturnToHand = new ObjectFilter(CardType.Creature, Tapped: true) });
        // Cast from the top of the library through a permission with an additional cost (and no other permission for it).
        if (card.Zone == Zone.Library && !State.PlayFromLibraryTopOf.Any(p => p.Owner == card.Owner && p.Turn == State.TurnNumber) && LibraryTopCostHolder(card, card.Owner) is { } pit) costs.Add(pit.Definition.LibraryTopExtraCost);
        if (c.Way.Kind == CastingWayKind.WithoutPaying && _castFreeExtra.TryGetValue(card.Id, out var freeExtra)) costs.Add(freeExtra);
        // Casualty N: "sacrifice a creature with power N or greater", once for each instance paid.
        foreach (int n in c.CasualtyPaid) costs.Add(new ExtraCost(Sacrifice: new ObjectFilter(CardType.Creature, MinPower: n)));
        if (c.SacrificeAnyCount > 0 && card.Definition.CastSacrificeAny is { } sacrificeAny) costs.Add(new ExtraCost(Sacrifice: sacrificeAny, SacrificeCount: c.SacrificeAnyCount));
        if (c.TapAnyCount > 0 && card.Definition.CastTapAny is { } tapAny) costs.Add(new ExtraCost { TapCreatures = tapAny, TapCount = c.TapAnyCount });
        if (card.CastForMadness && card.Definition.MadnessExtra is { } madnessExtra && _miracleCost.TryGetValue(card.Id, out var madnessCost) && madnessCost.Equals(card.Definition.Madness))
            costs.Add(madnessExtra);
        if (c.ExileGraveyardAnyCount > 0 && card.Definition.CastExileGraveyardAny is { } buriedAny)
            costs.Add(new ExtraCost { ExileFromGraveyard = c.ExileGraveyardAnyCount, ExileFromGraveyardFilter = buriedAny.Filter, ExileLinked = true });
        if (c.ExileFromHandAnyCount > 0 && card.Definition.CastExileFromHandAny is { } exileAny) costs.Add(new ExtraCost { ExileFromHand = exileAny, ExileFromHandCount = c.ExileFromHandAnyCount });
        if (c.Way.Kind == CastingWayKind.Blitz) costs.Add(card.Definition.BlitzExtra);
        if (c.Way.Kind == CastingWayKind.Evoke && card.Definition.Evoke is { } ownEvoke && ownEvoke.Equals(c.Way.Mana)) costs.Add(card.Definition.EvokeExtra); // not a granted evoke
        // A granted escape costs "plus exile three other cards from your graveyard".
        if (c.Way.Kind == CastingWayKind.Escape) costs.Add(card.Definition.Escape is not null ? card.Definition.EscapeExtra
            : RuleGrantedEscape(card) is null && TurnEscapeGrant(card) is { } turnEscape ? new ExtraCost { ExileFromGraveyard = turnEscape.Exile } : new ExtraCost { ExileFromGraveyard = 3 });
        // A non-mana escalate cost, once for each mode beyond the first (702.120a).
        if (card.Definition.EscalateExtra is { } escalate && c.EscalatedModes > 0)
            costs.Add(escalate with
            {
                Discard = escalate.Discard * c.EscalatedModes, SacrificeCount = escalate.SacrificeCount * c.EscalatedModes,
                PayLife = escalate.PayLife * c.EscalatedModes, TapCount = escalate.TapCount * c.EscalatedModes,
            });
        if (IsFlashbackCast(card))
        {
            costs.Add(card.Definition.FlashbackExtra);
            if (card.Definition.FlashbackExilesX && c.X > 0) costs.Add(new ExtraCost { ExileFromGraveyard = c.X });
        }
        // "Blight X": X is announced by now (601.2b), so the cost is that many counters.
        return costs.OfType<ExtraCost>().Select(e => e.BlightX ? e with { BlightX = false, Blight = c.X } : e)
            .Select(e => e.WaterbendX ? e with { WaterbendX = false, Waterbend = c.X } : e)
            .Select(e => e.ExileGraveyardX ? e with { ExileGraveyardX = false, ExileFromGraveyard = c.X } : e)
            .Select(e => e.RemoveCountersX ? e with { RemoveCountersX = false, RemoveCountersFromYourCreatures = c.X } : e)
            .Select(e => e.DiscardX ? e with { DiscardX = false, Discard = c.X } : e).ToList();
    }

    /// <summary>The cards a player may reveal to pay a "reveal a [filter] card from your hand or pay {N}" cost.</summary>
    private List<CardId> RevealableInsteadOfPaying(Card card, PlayerId caster, ExtraCost cost) =>
        State.GetPlayer(caster).Hand.Where(id => id != card.Id && Matches(cost.RevealFromHandOrPay! with { Controller = ControllerFilter.Any }, State.GetCard(id), caster, card, caster)).ToList();

    /// <summary>
    /// Whether the caster can pay everything the announcements commit to (601.2g-h): the total mana cost (delve exiling
    /// cards from the graveyard for generic mana), life, conspire and every non-mana cost.
    /// </summary>
    private bool CanPayCastingCost(Card card, PlayerId caster, CastingChoices c, ManaCost total, int targetingLife = 0)
    {
        var player = State.GetPlayer(caster);
        var extras = NonManaCastingCosts(card, c);
        if (!extras.All(e => CanPayExtra(caster, e, card.Id))) return false;
        int life = c.Way.Life + extras.Sum(e => e.PayLife) + (card.Definition.PayXLife ? c.X : 0) + targetingLife;
        if (life > 0 && (life > player.Life || player.CantLoseLifeNow(State.TurnNumber) || State.CostsCantTakeLife)) return false; // rule 119.4, 119.8
        int graveyard = player.Graveyard.Count(id => id != card.Id) - extras.Sum(e => e.ExileFromGraveyard);
        if (graveyard < 0) return false;
        if (c.ConspireCount > 0 && ConspireCandidates(card, caster).Count < 2 * c.ConspireCount) return false;
        if (HasDelve(card, caster)) total = total.MinusGeneric(graveyard); // 702.66a
        // Waterbend: up to that much of the generic mana is paid by tapping artifacts and creatures, those that make no mana first.
        if (extras.Sum(e => e.Waterbend) is var waterbend and > 0 && total.Generic > 0)
        {
            var helpers = WaterbendCandidates(caster, card.Id);
            for (int n = 0; n <= Math.Min(Math.Min(waterbend, total.Generic), helpers.Count); n++)
                if (CanPayCastingMana(card, caster, c with { Improvised = c.Improvised.Concat(helpers.Take(n).Select(h => h.Id)).ToList() }, total.MinusGeneric(n))) return true;
            return false;
        }
        if (HasConvoke(card, caster) && total.ManaValue > 0) return CanPayWithConvoke(card, caster, c, total);
        if (HasImprovise(card, caster) && total.Generic > 0)
        {
            // 702.126a: each artifact tapped this way pays for {1}; try the artifacts that don't make mana first.
            var artifacts = ImproviseCandidates(card, caster);
            for (int n = 0; n <= Math.Min(total.Generic, artifacts.Count); n++)
                if (CanPayCastingMana(card, caster, c with { Improvised = artifacts.Take(n).Select(a => a.Id).ToList() }, total.MinusGeneric(n))) return true;
            return false;
        }
        return CanPayCastingMana(card, caster, c, total);
    }

    /// <summary>Untapped artifacts the caster controls that can be tapped for improvise, those without mana abilities first.</summary>
    private List<Card> ImproviseCandidates(Card card, PlayerId caster) =>
        State.PermanentsControlledBy(caster).Where(a => a.Is(CardType.Artifact) && !a.Tapped && a.Id != card.Id)
            .OrderBy(a => a.ManaOptions.Count > 0 ? 1 : 0).ToList();

    private bool CanPayCastingMana(Card card, PlayerId caster, CastingChoices c, ManaCost mana) =>
        (mana.Snow == 0 || SnowSourcesFor(caster, card.Id) >= mana.Snow) && !(card.Definition.CantSpendManaToCast && (mana.ManaValue > 0 || mana.XCount > 0))
        && SpellManaUsable(card, caster, c, mana) is not null;

    /// <summary>
    /// The mana costs a player could pay this cost with: each way of paying its Phyrexian symbols with life they can pay (rules 107.4f, 119.4).
    /// </summary>
    private IEnumerable<ManaCost> LifeAffordable(PlayerId player, ManaCost cost) =>
        AnyColorRule(player, cost).LifeOptions().Where(o => o.Life == 0 || (o.Life <= State.GetPlayer(player).Life && State.GetPlayer(player).CantLoseLifeTurn != State.TurnNumber && !State.CostsCantTakeLife)).Select(o => o.Mana);

    /// <summary>"You may spend mana as though it were mana of any color" (the payer's permanents, or "players may …" on any permanent): colored symbols become generic, {C} stays.</summary>
    private ManaCost AnyColorRule(PlayerId payer, ManaCost cost)
    {
        if (cost.Pips.All(p => p == ManaType.Colorless) && cost.Hybrid.Count == 0 && cost.MonoHybrid.Count == 0) return cost;
        if (RuleInstances(payer, ExtraRules.SpendManaAsAnyColor) == 0
            && !State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.PlayersSpendManaAsAnyColor)) return cost;
        var colorless = cost.Pips.Where(p => p == ManaType.Colorless).ToList();
        // A Phyrexian hybrid symbol keeps its 2-life option: as a Phyrexian symbol paid with any type of mana here.
        var lifeHybrid = cost.Hybrid.Where(h => h.Phyrexian).ToList();
        return new ManaCost(cost.Generic + cost.Pips.Count - colorless.Count + cost.Hybrid.Count - lifeHybrid.Count + cost.MonoHybrid.Count, colorless, lifeHybrid, cost.XCount)
            { Phyrexian = cost.Phyrexian, PendingGenericReduction = cost.PendingGenericReduction };
    }

    private ManaCost BlackLifeRule(PlayerId payer, ManaCost cost) =>
        State.PermanentsControlledBy(payer).Any(c => c.HasTextAbilities && c.Definition.PayLifeForBlackMana) ? cost.PhyrexianFor(ManaType.Black) : cost;

    /// <summary>Whether the announcements can be paid for, with the targets chosen (or, before that, the best legal ones).</summary>
    private bool CanPayToCast(Card card, PlayerId caster, CastingChoices c, IReadOnlyList<ChosenTarget>? targets = null)
    {
        // Costs less for a kicked spell, and mana only for kicked spells, see it kicked as these choices would make it.
        bool kickedBefore = card.Kicked;
        card.Kicked = c.IsKicked;
        try { return CanPayCastingCost(card, caster, c, TotalCastingCost(card, caster, c, targets), TargetingLifeTax(caster, targets)); }
        finally { card.Kicked = kickedBefore; }
    }

    /// <summary>
    /// "Spells your opponents cast that target this creature cost an additional 3 life to cast": the life a spell with these
    /// targets costs its caster on top (each such permanent targeted counts once).
    /// </summary>
    private int TargetingTax(PlayerId caster, IReadOnlyList<ChosenTarget>? targets, bool spells)
    {
        if (targets is null) return 0;
        var targeted = targets.Select(t => t.Target.Card).OfType<CardId>().Distinct().Select(State.GetCard).Where(t => t.Zone == Zone.Battlefield).ToList();
        var targetedPlayers = targets.Select(t => t.Target.Player).OfType<PlayerId>().Distinct().ToList();
        if (targeted.Count == 0 && targetedPlayers.Count == 0) return 0;
        int total = 0;
        foreach (var taxer in State.Battlefield.Select(State.GetCard))
            foreach (var tax in taxer.Abilities.OfType<TargetingCostIncrease>())
                if ((spells ? tax.Spells : tax.Abilities) && State.OpponentsOf(taxer.Controller).Contains(caster)
                    && (targeted.Any(t => Matches(tax.Targeted, t, t.Controller, taxer, taxer.Controller)) || (tax.OrYou && targetedPlayers.Contains(taxer.Controller)))
                    && (tax.While is not { } taxWhile || Holds(taxWhile, taxer.Controller, taxer)))
                    total += tax.Amount;
        return total;
    }

    private bool AnyTargetingTax() => State.Battlefield.Any(id => State.GetCard(id).Abilities.OfType<TargetingCostIncrease>().Any());

    private int TargetingLifeTax(PlayerId caster, IReadOnlyList<ChosenTarget>? targets) =>
        targets is null ? 0 : targets.Select(t => t.Target.Card).OfType<CardId>().Distinct().Select(State.GetCard)
            .Where(t => t.Zone == Zone.Battlefield && t.HasTextAbilities && t.Definition.OpponentSpellsTargetingThisCostLife > 0 && State.OpponentsOf(t.Controller).Contains(caster))
            .Sum(t => t.Definition.OpponentSpellsTargetingThisCostLife);

    /// <summary>
    /// The ways the caster could pay for casting the card now with nothing optional announced and X = 0: one for each way
    /// and choice of additional cost that can be paid. The card can be cast only if there is one (601.2h).
    /// </summary>
    private List<CastingChoices> PayableCastingWays(Card card, PlayerId caster, bool flashExtra)
    {
        var options = card.Definition.AdditionalCostOptions is { Count: > 0 } listed ? listed.Select(o => (CostOption?)o).ToList() : new List<CostOption?> { null };
        // Cast face down, it's a spell with no additional costs of its own, paid for as the face-down spell it is (702.37c, 708.2).
        return CastingWays(card, caster)
            .SelectMany(way => way.Kind == CastingWayKind.FaceDown
                ? new[] { new CastingChoices(way) { FlashExtra = flashExtra } }
                : options.Select(o => new CastingChoices(way) { Option = o, FlashExtra = flashExtra, Tier = CheapestTier(card, caster) }))
            .Select(c => c.Way.Kind == CastingWayKind.Harmonize && !CanPayToCast(card, caster, c) && HarmonizeTaps(card, caster, c) is [var tap, ..]
                ? c with { HarmonizeTapped = tap } : c)
            .Select(c => c.Way.Kind == CastingWayKind.Emerge && EmergeSacrifices(card, caster, c) is [var sacrificed, ..] ? c with { EmergeSacrificed = sacrificed } : c)
            // Offering (702.48a): each way also with a permanent sacrificed for it, when one can be.
            .SelectMany(c => card.Definition.Offering is null || c.Way.Kind == CastingWayKind.FaceDown ? new[] { c }
                : OfferingSacrifices(card, caster, c) is [var offered, ..] ? new[] { c, c with { OfferingSacrificed = offered } } : new[] { c })
            .Where(c => c.Way.Kind == CastingWayKind.Emerge && c.EmergeSacrificed is null ? false
                : c.Way.Kind == CastingWayKind.FaceDown ? AsFaceDown(card, () => CanPayToCast(card, caster, c))
                : c.Way.Kind == CastingWayKind.Bestow ? CanBeBestowed(card, caster, c)
                : c.Way.Kind == CastingWayKind.Mutate ? CanMutate(card, caster, c)
                : CanPayToCast(card, caster, c) || SacrificeAnyCounts(card, caster, c).Count > 0 || ExileFromHandAnyCounts(card, caster, c).Count > 0 || ExileGraveyardAnyCounts(card, caster, c).Count > 0 || TapAnyCounts(card, caster, c).Count > 0).ToList();
    }

    /// <summary>
    /// Cast bestowed, it's an Aura spell with enchant creature (702.103b): it needs a creature to target (601.2c), isn't a creature spell for
    /// "can't cast noncreature spells", and is paid for as the spell it is.
    /// </summary>
    private bool CanBeBestowed(Card card, PlayerId caster, CastingChoices c)
    {
        bool before = card.Bestowed;
        card.Bestowed = true;
        try
        {
            return !NoncreatureForbidden(card, caster) && HasLegalTargets(CastingTargets(card.Definition), caster, card.Id)
                && (CanPayToCast(card, caster, c) || SacrificeAnyCounts(card, caster, c).Count > 0 || ExileFromHandAnyCounts(card, caster, c).Count > 0 || ExileGraveyardAnyCounts(card, caster, c).Count > 0 || TapAnyCounts(card, caster, c).Count > 0);
        }
        finally { card.Bestowed = before; }
    }

    /// <summary>Permanents the caster could sacrifice for offering (702.48a) with the spell still paid for, greatest mana value first.</summary>
    private List<CardId> OfferingSacrifices(Card card, PlayerId caster, CastingChoices c) =>
        card.Definition.Offering is not { } offering ? new List<CardId>()
        : State.PermanentsControlledBy(caster).Where(p => p.Id != card.Id && Matches(offering with { Controller = ControllerFilter.Any }, p, caster, card, caster) && CanBeSacrificedForCost(p, caster))
            .OrderByDescending(ManaValueOf).Where(p => CanPayToCast(card, caster, c with { OfferingSacrificed = p.Id })).Select(p => p.Id).ToList();

    /// <summary>Creatures the caster could sacrifice for emerge (702.119a) with the spell still paid for, greatest mana value first.</summary>
    private List<CardId> EmergeSacrifices(Card card, PlayerId caster, CastingChoices c) =>
        State.PermanentsControlledBy(caster).Where(p => (card.Definition.EmergeFromArtifact ? p.Is(CardType.Artifact) : p.IsCreature) && p.Id != card.Id && CanBeSacrificedForCost(p, caster)).OrderByDescending(ManaValueOf)
            .Where(p => CanPayToCast(card, caster, c with { EmergeSacrificed = p.Id })).Select(p => p.Id).ToList();

    /// <summary>
    /// Prowl's condition (702.76a): the caster dealt combat damage to a player this turn with a creature that had, as it dealt it, any of
    /// the spell's creature types.
    /// </summary>
    private bool Prowls(Card card, PlayerId caster)
    {
        var dealt = State.GetPlayer(caster);
        if (dealt.ProwlTypesThisTurn.Count == 0) return false;
        bool every = card.HasEveryCreatureType;
        var types = card.CurrentSubtypes.Where(IsCreatureType).ToList();
        if (!every && types.Count == 0) return false;
        return dealt.ProwlEveryTypeThisTurn || every || types.Any(t => dealt.ProwlTypesThisTurn.Contains(t));
    }

    /// <summary>Untapped creatures the caster controls that could be tapped for harmonize (702.180b) with the spell still paid for, most powerful first.</summary>
    private List<CardId> HarmonizeTaps(Card card, PlayerId caster, CastingChoices c) =>
        State.PermanentsControlledBy(caster).Where(p => p.IsCreature && !p.Tapped).OrderByDescending(p => p.Power)
            .Where(p => CanPayToCast(card, caster, c with { HarmonizeTapped = p.Id })).Select(p => p.Id).ToList();

    /// <summary>The numbers of permanents the caster could sacrifice for "you may sacrifice any number of …" and still pay for the spell.</summary>
    private List<int> TapAnyCounts(Card card, PlayerId caster, CastingChoices c)
    {
        if (card.Definition.CastTapAny is not { } filter) return new();
        int most = TapCandidates(caster, filter, card.Id).Count;
        return Enumerable.Range(0, most + 1).Where(n => CanPayToCast(card, caster, c with { TapAnyCount = n })).ToList();
    }

    private List<int> ExileGraveyardAnyCounts(Card card, PlayerId caster, CastingChoices c)
    {
        if (card.Definition.CastExileGraveyardAny is not { } any) return new();
        int most = ExilableFromGraveyard(State.GetPlayer(caster), new ExtraCost { ExileFromGraveyard = 1, ExileFromGraveyardFilter = any.Filter }, card.Id).Count();
        return Enumerable.Range(0, most + 1).Where(n => CanPayToCast(card, caster, c with { ExileGraveyardAnyCount = n })).ToList();
    }

    private List<int> ExileFromHandAnyCounts(Card card, PlayerId caster, CastingChoices c)
    {
        if (card.Definition.CastExileFromHandAny is not { } filter) return new();
        int most = ExilableFromHand(caster, new ExtraCost { ExileFromHand = filter }, card.Id).Count;
        return Enumerable.Range(0, most + 1).Where(n => CanPayToCast(card, caster, c with { ExileFromHandAnyCount = n })).ToList();
    }

    private List<int> SacrificeAnyCounts(Card card, PlayerId caster, CastingChoices c)
    {
        if (card.Definition.CastSacrificeAny is not { } filter) return new();
        int most = SacrificeCandidates(caster, filter, card.Id).Count;
        return Enumerable.Range(0, most + 1).Where(n => CanPayToCast(card, caster, c with { SacrificeAnyCount = n })).ToList();
    }

    /// <summary>
    /// A tiered spell (702.183) is cast with one mode and its cost: for "can it be cast at all", the cheapest mode that could be chosen, one
    /// with legal targets for its requirements (601.2c). Paying for a cheaper mode that has none doesn't make the spell castable.
    /// </summary>
    private ManaCost? CheapestTier(Card card, PlayerId caster)
    {
        if (CastingTargets(card.Definition)?.Modes is not { } modes || !modes.Any(m => m.Cost is not null)) return null;
        var choosable = modes.Where(m => m.Targets.All(spec => IsUpTo(spec) || LegalTargets(spec, caster, card.Id).Any())).ToList();
        return (choosable.Count > 0 ? choosable : modes).Select(m => m.Cost ?? ManaCost.Zero).MinBy(m => m.ManaValue);
    }

    /// <summary>
    /// The sneak costs the card can be cast for now: during the declare blockers step, while the caster controls an unblocked attacker
    /// to return, its own sneak cost from the hand, and from the graveyard its own and the granted ones while a permanent of the caster's
    /// lets its creature cards be cast from there using their sneak abilities.
    /// </summary>
    private List<ManaCost> SneakCosts(Card card, PlayerId caster)
    {
        var costs = new List<ManaCost>();
        if (State.Step != Step.DeclareBlockers || card.Owner != caster || card.Zone is not (Zone.Hand or Zone.Graveyard) || UnblockedAttackers(caster).Count == 0) return costs;
        if (card.Zone == Zone.Hand)
        {
            if (card.Definition.Sneak is { } own) costs.Add(own);
            return costs;
        }
        var granted = State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.GraveyardSneak is var (cards, _)
            && Matches(cards with { Controller = ControllerFilter.Any }, card, caster, p, caster)).Select(p => p.Definition.GraveyardSneak!.Value.Cost).ToList();
        if (granted.Count == 0) return costs;
        if (card.Definition.Sneak is { } printed) costs.Add(printed);
        foreach (var cost in granted)
            if (!costs.Contains(cost)) costs.Add(cost);
        return costs;
    }

    /// <summary>
    /// The ways the caster could pay for casting the card with priority now: when its timing doesn't allow it, only by paying extra for flash
    /// or with sneak, whose casts ignore the card's timing (they happen during the declare blockers step).
    /// </summary>
    private List<CastingChoices> PayableNow(Card card, PlayerId caster, bool timing)
    {
        if (timing) return PayableCastingWays(card, caster, flashExtra: false);
        var payable = card.Definition.FlashExtraCost is not null || card.Definition.FlashExtraCostExtra is not null
            ? PayableCastingWays(card, caster, flashExtra: true).Where(c => c.Way.Kind != CastingWayKind.Sneak).ToList()
            : new List<CastingChoices>();
        if (SneakCosts(card, caster).Count > 0) payable.AddRange(PayableCastingWays(card, caster, flashExtra: false).Where(c => c.Way.Kind == CastingWayKind.Sneak));
        payable.AddRange(PayableCastingWays(card, caster, flashExtra: false).Where(c => c.Way.AsThoughFlash));
        // Offering: any time its caster could cast an instant, by sacrificing a permanent for it (702.48a).
        if (card.Definition.Offering is not null) payable.AddRange(PayableCastingWays(card, caster, flashExtra: false).Where(c => c.OfferingSacrificed is not null));
        return payable;
    }

    /// <summary>The permanents' "you may cast [these] spells by paying {E} rather than paying their mana costs" that apply to this card.</summary>
    private IEnumerable<SpellsForEnergyGrant> SpellsForEnergyGrants(Card card, PlayerId caster) =>
        State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.SpellsForEnergy is not null)
            .Select(p => (Permanent: p, Grant: p.Definition.SpellsForEnergy!))
            .Where(g => Matches(g.Grant.Filter with { Controller = ControllerFilter.Any }, card, caster, g.Permanent, caster)).Select(g => g.Grant);

    /// <summary>Whether the card may be cast now without paying extra for flash: an instant, flash, or a permission to cast it as though it had flash.</summary>
    private bool TimingAllows(Card card, PlayerId caster, bool sorcerySpeed) =>
        // A plotted card is cast only as a sorcery, even an instant or a card with flash (702.170d).
        (!Plotted(card) || PlayableExile(caster).Contains(card.Id) || sorcerySpeed) &&
        (sorcerySpeed || !State.OpponentsOf(caster).Any(o => State.PermanentsControlledBy(o).Any(c => c.HasTextAbilities && c.Definition.OpponentsCastAtSorcerySpeed))) &&
        TimingAllowsIgnoringRestrictions(card, caster, sorcerySpeed);

    private bool TimingAllowsIgnoringRestrictions(Card card, PlayerId caster, bool sorcerySpeed) =>
        TimingAllowsExceptFlashByTargets(card, caster, sorcerySpeed) || FlashByTargetsPossible(card, caster);

    /// <summary>
    /// "You may cast this spell as though it had flash if it targets a [filter]": some legal target of its single target requirement matches the filter,
    /// so it can be cast now (its target must then be one that does, see <see cref="NeedsFlashFromTargets"/>).
    /// </summary>
    private bool FlashByTargetsPossible(Card card, PlayerId caster) =>
        card.Definition.FlashIfTargets is { } wanted && CastingTargets(card.Definition) is { Targets.Count: 1 } ability
        && LegalTargets(ability.Targets[0], caster, card.Id).Any(t => FlashTargetMatches(wanted, t, card, caster));

    private bool FlashTargetMatches(ObjectFilter wanted, Abilities.Target t, Card card, PlayerId caster) =>
        t.Card is { } id && State.GetCard(id) is { Zone: Zone.Battlefield } target && Matches(wanted with { Controller = ControllerFilter.Any }, target, target.Controller, card, caster)
        && (wanted.Controller != ControllerFilter.You || target.Controller == caster);

    /// <summary>Casting the spell now is allowed only because of "as though it had flash if it targets …": its target has to be one that matches.</summary>
    private bool NeedsFlashFromTargets(Card card, PlayerId caster, bool sorcerySpeed) =>
        card.Definition.FlashIfTargets is not null && !TimingAllowsExceptFlashByTargets(card, caster, sorcerySpeed);

    private bool TimingAllowsExceptFlashByTargets(Card card, PlayerId caster, bool sorcerySpeed) =>
        card.Is(CardType.Instant) || card.Definition.KeywordAbilities.Contains(Keyword.Flash) || sorcerySpeed
        || Has(caster, Replacements.YourSpellsHaveFlash)
        // "You may cast noncreature spells from the top of your library. If you cast a spell this way, you may cast it as though it had flash."
        || (card.Zone == Zone.Library && State.GetPlayer(caster).Library.FirstOrDefault() == card.Id
            && State.PermanentsControlledBy(caster).Any(p => p.HasTextAbilities && p.Definition.LibraryTopPlayAsThoughFlash && p.Definition.LibraryTopPlay is { } plays
                && !LibraryTopOnceUsed(p) && (p.Definition.LibraryTopPlayIf is not { } playIf || Holds(playIf, caster, p))
                && Matches(plays with { Controller = ControllerFilter.Any }, card, caster, p, caster)))
        || (card.Definition.FlashIf is { } flashIf && Holds(flashIf, caster, card))
        || GrantedFlash(card, caster);

    /// <summary>A legendary instant or sorcery needs a legendary creature or planeswalker (rule 205.4d).</summary>
    private bool LegendarySpellAllowed(Card card, PlayerId caster) =>
        (card.Definition.Supertypes & Supertype.Legendary) == 0 || !(card.Is(CardType.Instant) || card.Is(CardType.Sorcery))
        || State.PermanentsControlledBy(caster).Any(c => (c.Supertypes & Supertype.Legendary) != 0 && (c.IsCreature || c.Is(CardType.Planeswalker)));

    /// <summary>Whether the card can be cast now, timing aside: its legality, a legal target for each requirement and a way to pay.</summary>
    private bool CanBeCast(Card card, PlayerId caster, bool flashExtra) => CanBeCastWith(card, caster, PayableCastingWays(card, caster, flashExtra));

    private bool CanBeCastWith(Card card, PlayerId caster, List<CastingChoices> payable) =>
        LegendarySpellAllowed(card, caster) && !CastForbiddenByName(card, caster) && !CastForbiddenThisEarly(card, caster) && !NoncreatureForbidden(card, caster)
        && payable.Any(w => WithLargestX(card, caster, w.Way, () => w.Way.Kind == CastingWayKind.Overload ? HasLegalTargets(card.Definition.Overloaded, caster, card.Id)
            : w.Way.Kind == CastingWayKind.Cleave && card.Definition.Cleaved is { } cleaved ? HasLegalTargets(cleaved, caster, card.Id)
            : HasLegalTargets(CastingTargets(card.Definition), caster, card.Id)));

    /// <summary>
    /// Before X is announced (rule 601.2b comes before targets, 601.2c), "with mana value X or less" targets are checked with the largest X the
    /// caster could pay for this way: those requirements only get wider as X grows.
    /// </summary>
    private bool WithLargestX(Card card, PlayerId caster, CastingWay way, Func<bool> check)
    {
        if (_announcedX >= 0 || way.Mana.XCount == 0) return check();
        int most = MaxAffordableX(caster, way.Mana, card.Id);
        // "Target artifact with mana value X": an exact match, so any X it could pay for may be the one that has a target.
        bool exact = CastingTargets(card.Definition)?.Targets.Any(t => t.Filter is { ManaValueIsX: true } or { PowerIsX: true }) == true;
        if (ReducedByExactXTarget(card)) return Enumerable.Range(card.Definition.MinX, 100).Any(x => PayableWithExactX(card, caster, new CastingChoices(way) { X = x }));
        try
        {
            for (_announcedX = exact ? card.Definition.MinX : most; _announcedX <= most; _announcedX++)
                if (check()) return true;
            return false;
        }
        finally { _announcedX = -1; }
    }

    /// <summary>"Costs {3} less to cast if it targets a [filter]" on a spell whose one target has mana value X: the X announced decides whether some target reduces it.</summary>
    private bool ReducedByExactXTarget(Card card) =>
        card.Definition.SelfCostReduction?.IfTargets is not null && CastingTargets(card.Definition) is { Targets: [{ Filter: { ManaValueIsX: true } }] };

    /// <summary>Whether, with the X of these choices, there is a legal target the spell can be paid for with.</summary>
    private bool PayableWithExactX(Card card, PlayerId caster, CastingChoices choices)
    {
        int before = _announcedX;
        _announcedX = choices.X;
        try
        {
            return LegalTargets(CastingTargets(card.Definition)!.Targets[0], caster, card.Id)
                .Any(t => CanPayToCast(card, caster, choices, new[] { new ChosenTarget(t, VersionOf(t)) }));
        }
        finally { _announcedX = before; }
    }

    /// <summary>"Your opponents can't cast noncreature spells this turn."</summary>
    private bool NoncreatureForbidden(Card card, PlayerId caster) =>
        !card.Is(CardType.Creature) && State.NoncreatureSpellsForbiddenFor.Contains((caster, State.TurnNumber))
        || !card.Is(CardType.Creature) && State.NoncreatureForbiddenUntilYourNextTurn.Any(t => t.Restricted == caster)
        // An emblem with "Your opponents can't cast noncreature spells."
        || !card.Is(CardType.Creature) && State.Emblems.Select(State.GetCard).Any(em => em.Definition.OpponentsCantCastNoncreatureSpells && State.OpponentsOf(em.Controller).Contains(caster))
        // "Can't cast spells from anywhere other than their hands."
        || card.Zone != Zone.Hand && State.CastOnlyFromHand.Any(r => r.Restricted == caster)
        || card.Zone != Zone.Hand && State.OpponentsOf(caster).Any(o => State.PermanentsControlledBy(o).Any(c => c.HasTextAbilities && c.Definition.OpponentsCastOnlyFromHand))
        // "Each player who has cast a nonartifact spell this turn can't cast additional nonartifact spells" (spells cast earlier this turn count).
        || !card.Is(CardType.Artifact) && State.GetPlayer(caster).SpellTypesThisTurn.Any(t => (t & CardType.Artifact) == 0)
           && State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.OneNonartifactSpellEachTurn)
        // "Players can't cast spells from graveyards or libraries."
        || card.Zone is Zone.Graveyard or Zone.Library && State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.PlayersCantCastFromGraveyardsOrLibraries)
        // "Players can't cast spells from graveyards."
        || card.Zone == Zone.Graveyard && State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.PlayersCantCastFromGraveyards)
        // "[They] can't cast instant or sorcery spells during that player's next turn."
        || State.CantCastDuringNextTurn.Any(b => b.Player == caster && State.ActivePlayer == caster && State.TurnNumber > b.MadeOnTurn && Matches(b.Spells, card, caster, null, caster))
        // "Your opponents can't cast spells of the chosen color."
        || State.OpponentsOf(caster).Any(o => State.PermanentsControlledBy(o).Any(c => c.HasTextAbilities && c.Definition.OpponentsCantCastChosenColor
                                                                                       && c.ChosenColor is { } banned && ColorsOf(card).Contains(banned)))
        // "Players can't play cards from their hand" (until a player's next turn).
        || card.Zone == Zone.Hand && State.NoPlaysFromHandUntil.Count > 0
        || CastForbiddenByPrecincts(card, caster)
        || CastForbiddenByApex(card, caster)
        // "You can't cast permanent spells."
        || (card.Is(CardType.Creature) || card.Is(CardType.Artifact) || card.Is(CardType.Enchantment) || card.Is(CardType.Planeswalker) || card.Is(CardType.Battle))
           && HasRule(caster, Cards.ExtraRules.YouCantCastPermanentSpells)
        // "Each player can't cast more than one noncreature spell each turn."
        || !card.Is(CardType.Creature) && State.GetPlayer(caster).NoncreatureSpellsCastThisTurn > 0
           && State.Players.Any(p => HasRule(p.Id, Cards.ExtraRules.EachPlayerOneNoncreatureSpellPerTurn))
        || SpellLimitReached(caster)
        || State.SpellsForbiddenUntilEndOfNextTurn.Any(f => Matches(f.Spells with { Controller = ControllerFilter.Any }, card, caster, null, caster))
        // "Each player can't cast more than one spell each turn."
        || State.GetPlayer(caster).SpellsCastThisTurn.Count > 0 && State.Players.Any(p => HasRule(p.Id, Cards.ExtraRules.EachPlayerOneSpellPerTurn))
        || State.GetPlayer(caster).SpellsCastThisTurn.Count > 0 && HasRule(caster, Cards.ExtraRules.YouOneSpellPerTurn)
        // "Enchanted player can't cast more than one spell each turn."
        || State.GetPlayer(caster).SpellsCastThisTurn.Count > 0
           && State.Battlefield.Select(State.GetCard).Any(c => c.AttachedPlayer == caster && c.HasTextAbilities && c.Definition.EnchantedPlayerOneSpellPerTurn)
        // "Noncreature spells with mana value equal to the chosen number can't be cast" (X counts as 0 until announced).
        || (card.CastHalf is null && !card.AsAdventure && card.PrintedDefinition.SplitHalves is { } prelateHalves
            ? prelateHalves.All(h => ManaValueForbidden(card, h.ManaCost.ManaValue, h.Types))
            : ManaValueForbidden(card, card.Definition.ManaCost.ManaValue));

    /// <summary>
    /// Whether a noncreature spell with this mana value can't be cast because of "noncreature spells with mana value equal to the
    /// chosen number can't be cast"; checked again once X is announced (601.2b), with X counted.
    /// </summary>
    private bool ManaValueForbidden(Card card, int manaValue, CardType? types = null) =>
        ((types ?? card.Definition.Types) & CardType.Creature) == 0 && State.Battlefield.Select(State.GetCard).Any(p => p.HasTextAbilities && p.Definition.NoncreatureSpellsWithChosenManaValueCantBeCast
            && p.ChosenNumber == manaValue);

    /// <summary>"You can't cast this spell during your first, second, or third turns of the game."</summary>
    /// <summary>The permanent letting <paramref name="caster"/> cast this card exiled with it ("as long as …, you may cast the exiled card"), if any.</summary>
    private Card? ExiledCastableWith(Card card, PlayerId caster) =>
        card.Zone == Zone.Exile && card.ExiledWith is { } with && State.GetCard(with.Source) is { Zone: Zone.Battlefield } holder && holder.Version == with.Version
        && holder.Controller == caster && holder.HasTextAbilities && holder.Definition.CastExiledWithThisIf is { } castIf && Holds(castIf, caster, holder) ? holder : null;

    private bool CastForbiddenThisEarly(Card card, PlayerId caster) =>
        card.Definition.CastOnlyIf is { } castIf && !Holds(castIf, caster, card) ||
        card.Definition.CantCastDuringFirstTurns > 0 && State.ActivePlayer == caster
        && State.GetPlayer(caster).TurnsTaken <= card.Definition.CantCastDuringFirstTurns;

    /// <summary>A card's harmonize cost: printed, or its mana cost while it "gains harmonize until end of turn".</summary>
    private ManaCost? HarmonizeCost(Card card) =>
        card.Definition.Harmonize
        ?? (State.HarmonizeGranted.Any(g => g.Card == card.Id && g.Version == card.Version && g.Turn == State.TurnNumber) ? card.Definition.ManaCost : null);

    /// <summary>Delve (702.66): printed, or given by a permanent the caster controls ("spells you cast have delve").</summary>
    private bool HasDelve(Card spell, PlayerId caster) =>
        spell.Definition.Delve || State.PermanentsControlledBy(caster).Any(p => p.HasTextAbilities && p.Definition.YourSpellsHaveDelve);

    /// <summary>Convoke (702.51): printed, or given by a permanent the caster controls ("creature spells you cast have convoke").</summary>
    private bool HasConvoke(Card spell, PlayerId caster) =>
        spell.Definition.Convoke || State.PermanentsControlledBy(caster).Any(p => p.HasTextAbilities && p.Definition.SpellsHaveConvoke is { } f
            && Matches(f with { Controller = ControllerFilter.Any }, spell, caster, p, caster));

    /// <summary>Conspire instances (702.78b): printed, plus one from each permanent the caster controls that gives the spell conspire.</summary>
    /// <summary>The casualty instances the spell has as it's cast: its own and those its caster's permanents give it (each with its N).</summary>
    private List<int> CasualtyInstances(Card spell, PlayerId caster)
    {
        var instances = new List<int>();
        if (spell.Definition.Casualty > 0) instances.Add(spell.Definition.Casualty);
        foreach (var p in State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.SpellsHaveCasualty is not null))
            if (Matches(p.Definition.SpellsHaveCasualty! with { Controller = ControllerFilter.Any }, spell, caster, p, caster)) instances.Add(p.Definition.SpellsHaveCasualtyN);
        return instances;
    }

    private int ConspireInstances(Card spell, PlayerId caster) =>
        (spell.Definition.Conspire ? 1 : 0) + State.PermanentsControlledBy(caster).Count(p => p.HasTextAbilities && p.Definition.SpellsHaveConspire is { } f
            && Matches(f with { Controller = ControllerFilter.Any }, spell, caster, p, caster));

    /// <summary>Untapped creatures the caster controls that share a color with the spell (conspire, 702.78a).</summary>
    private List<Card> ConspireCandidates(Card card, PlayerId caster) =>
        State.PermanentsControlledBy(caster).Where(c => c.IsCreature && !c.Tapped && c.Colors.Any(card.Colors.Contains)).ToList();

    /// <summary>Which way to cast the card for (601.2b, 118.9), among those that can be paid.</summary>
    private async Task<CastingWay> ChooseCastingWayAsync(PlayerId player, Card card, IReadOnlyList<CastingWay> ways)
    {
        if (ways.Count == 1) return ways[0];
        if (ways.Count == 2 && ways[0].Kind == CastingWayKind.ManaCost)
        {
            var question = ways[1].Kind switch
            {
                CastingWayKind.Dash => $"Cast {card.Name} for its dash cost {ways[1].Mana}?",
                CastingWayKind.Warp => $"Cast {card.Name} for its warp cost {ways[1].Mana}{(ways[1].Life > 0 ? $" and {ways[1].Life} life" : "")} (exiled at the next end step, castable from exile on a later turn)?",
                CastingWayKind.Blitz => $"Cast {card.Name} for its blitz cost {BlitzCostText(card)}?",
                CastingWayKind.Evoke => $"Cast {card.Name} for its evoke cost {EvokeCostText(card, ways[1].Mana)} (it's sacrificed when it enters)?",
                CastingWayKind.Overload => $"Cast {card.Name} for its overload cost {ways[1].Mana}?",
                CastingWayKind.Spectacle => $"Cast {card.Name} for its spectacle cost {ways[1].Mana}?",
                CastingWayKind.Cleave when card.Definition.CleaveIsAwaken => $"Cast {card.Name} for its awaken cost {ways[1].Mana}?",
                CastingWayKind.Cleave => $"Cast {card.Name} for its cleave cost {ways[1].Mana} (without the words in square brackets)?",
                CastingWayKind.Impending => $"Cast {card.Name} for its impending cost {ways[1].Mana}?",
                CastingWayKind.Bestow => $"Cast {card.Name} bestowed (as an Aura) for {ways[1].Mana}?",
                CastingWayKind.Mutate => $"Cast {card.Name} for its mutate cost {ways[1].Mana}?",
                CastingWayKind.Escape => $"Cast {card.Name} for its escape cost {EscapeCostText(card)}?",
                CastingWayKind.Harmonize => $"Cast {card.Name} for its harmonize cost {ways[1].Mana}?",
                CastingWayKind.BeamMeUp => $"Cast {card.Name} for its beam me up cost {ways[1].Mana} (returning a creature you control to its owner's hand; then it's exiled)?",
                CastingWayKind.Emerge => $"Cast {card.Name} for its emerge cost {ways[1].Mana} (sacrificing a creature; it costs less by that creature's mana value)?",
                CastingWayKind.Prowl => $"Cast {card.Name} for its prowl cost {ways[1].Mana}?",
                CastingWayKind.WebSlinging => $"Cast {card.Name} for its web-slinging cost {ways[1].Mana} (returning a tapped creature you control to its owner's hand)?",
                CastingWayKind.Sneak => $"Cast {card.Name} for its sneak cost {ways[1].Mana} (returning an unblocked attacker you control to its owner's hand)?",
                CastingWayKind.FaceDown => $"Cast {card.Name} face down as a 2/2 creature for {ways[1].Mana}?",
                CastingWayKind.PayEnergy => $"Cast {card.Name} by paying {ways[1].Energy} energy rather than its mana cost?",
                CastingWayKind.Prototype => $"Cast {card.Name} prototyped for {ways[1].Mana} ({card.PrintedDefinition.Prototype!.Power}/{card.PrintedDefinition.Prototype.Toughness})?",
                CastingWayKind.Evidence => $"Cast {card.Name} by collecting evidence {ways[1].Evidence} rather than paying its mana cost?",
                CastingWayKind.WithoutPaying => card.Definition.ManaCost.XCount > 0 ? $"Cast {card.Name} without paying its mana cost (X = 0)?" : $"Cast {card.Name} without paying its mana cost?",
                _ when ways[1].Waterbend > 0 => $"Cast {card.Name} by waterbending {{{ways[1].Waterbend}}} rather than paying its mana cost?",
                _ => $"Pay {ways[1].Mana} instead of the mana cost?",
            };
            return await ControllerOf(player).ChooseYesNoAsync(ViewFor(player), new YesNoRequest(question, card.Id)) ? ways[1] : ways[0];
        }
        var labels = ways.Select(w => w.Kind switch
        {
            CastingWayKind.ManaCost => $"Pay its mana cost {w.Mana}",
            CastingWayKind.Dash => $"Dash {w.Mana}",
            CastingWayKind.Warp => w.Life > 0 ? $"Warp {w.Mana}, pay {w.Life} life" : $"Warp {w.Mana}",
            CastingWayKind.Blitz => $"Blitz {BlitzCostText(card)}",
            CastingWayKind.Evoke => $"Evoke {EvokeCostText(card, w.Mana)}",
            CastingWayKind.Foretold => $"Foretell cost {w.Mana}",
            CastingWayKind.Overload => $"Overload {w.Mana}",
            CastingWayKind.Cleave when card.Definition.CleaveIsAwaken => $"Awaken {w.Mana}",
            CastingWayKind.Cleave => $"Cleave {w.Mana}",
            CastingWayKind.Spectacle => $"Spectacle {w.Mana}",
            CastingWayKind.Impending => $"Impending {w.Mana}",
            CastingWayKind.Bestow => $"Bestow {w.Mana}",
            CastingWayKind.Mutate => $"Mutate {w.Mana}",
            CastingWayKind.Escape => $"Escape {EscapeCostText(card)}",
            CastingWayKind.Harmonize => $"Harmonize {w.Mana}",
            CastingWayKind.BeamMeUp => $"Beam me up {w.Mana}, return a creature",
            CastingWayKind.Emerge => $"Emerge {w.Mana}, sacrifice a creature",
            CastingWayKind.Prowl => $"Prowl {w.Mana}",
            CastingWayKind.Sneak => $"Sneak {w.Mana}, return an unblocked attacker",
            CastingWayKind.WebSlinging => $"Web-slinging {w.Mana}, return a tapped creature",
            CastingWayKind.FaceDown => $"Face down for {w.Mana}",
            CastingWayKind.WithoutPaying => "Without paying its mana cost",
            CastingWayKind.PayEnergy => $"Pay {w.Energy} energy",
            CastingWayKind.Prototype => $"Prototype {w.Mana}",
            CastingWayKind.Evidence => $"Collect evidence {w.Evidence}",
            _ when w.Waterbend > 0 => $"Waterbend {{{w.Waterbend}}}",
            _ => $"Pay {w.Mana} instead of the mana cost",
        }).ToList();
        int pick = await ControllerOf(player).ChooseOptionAsync(ViewFor(player), new OptionRequest($"{card.Name}: choose how to pay for it", card.Id, labels, OptionKind.Other));
        Require(pick >= 0 && pick < ways.Count, "Choose one of the ways to pay.");
        return ways[pick];
    }

    /// <summary>How many times to pay a cost that may be paid any number of times (as many as can be paid, at most).</summary>
    private async Task<int> ChooseTimesAsync(PlayerId player, Card card, Func<int, CastingChoices> paying, ManaCost each, string what, Func<int, bool>? targetable = null)
    {
        int max = 0;
        while (max < 30 && CanPayToCast(card, player, paying(max + 1))) max++;
        // A count that needs more different targets than there are can't be cast (601.2c), so it isn't offered.
        while (max > 0 && targetable is not null && !targetable(max)) max--;
        if (max == 0) return 0;
        int n = await ControllerOf(player).ChooseNumberAsync(ViewFor(player), new NumberRequest($"{card.Name}: pay its {what} cost {each} how many times?", card.Id, 0, max));
        Require(n >= 0 && n <= max, $"Choose between 0 and {max}.");
        return n;
    }
}
