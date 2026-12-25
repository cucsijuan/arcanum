// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.Data.Limited;
using Arcanum.Engine.Cards;

namespace Arcanum.Data.Career;

/// <summary>What a career is played against: the module's career settings, its cards, sets and decks.</summary>
public sealed class CareerWorld
{
    private readonly Func<string, string?> _readDeck;

    // What is worked out once and kept (boosters, sheets, decks, arts): the game does it ahead on a worker thread
    // (PrepareTrading), so every use is under this lock.
    private readonly object _kept = new();
    private readonly Dictionary<string, BoosterGenerator> _generators = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DeckList> _decks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _titles = new(StringComparer.OrdinalIgnoreCase);

    public CareerContent Content { get; }

    /// <summary>The printings the online market can list, with their real-world prices (the module's; empty: the market is closed).</summary>
    public MartCatalog Mart { get; init; } = MartCatalog.Empty;

    /// <summary>The drops the drop shop sells and their days (the module's; empty: the shop is closed).</summary>
    public DropCatalog Drops { get; init; } = DropCatalog.Empty;

    /// <summary>The season's changes to the calendar and prices (see <see cref="CareerSeason"/>).</summary>
    public CareerSeason Season { get; }

    /// <summary>The game the career is of: what its cards and decks are to the career's rules.</summary>
    public ICareerGame Game { get; }
    public ICardCatalog Cards => Game.Cards;
    public IReadOnlyDictionary<string, SetDefinition> Sets { get; }

    /// <summary>The rules of the format for several players.</summary>
    public Arcanum.Data.Formats.FormatRules CommanderFormat => Game.Multiplayer;

    /// <summary>The module's formats by id.</summary>
    public IReadOnlyDictionary<string, Arcanum.Data.Formats.FormatRules> Formats { get; }

    /// <summary>
    /// The format an event's decks must be legal in: Commander for Commander events, the event's format for constructed ones (casual when it
    /// names none). Draft events have no deck rules here (the pool decides).
    /// </summary>
    public Arcanum.Data.Formats.FormatRules FormatOf(EventSpec e) =>
        e.Kind == CareerRules.Commander ? CommanderFormat
        : string.IsNullOrEmpty(e.Format) ? Game.Casual
        : Formats.TryGetValue(e.Format, out var format) ? format
        : throw new CareerRuleException($"{e.Name} is played in a format this game doesn't know ('{e.Format}').");

    /// <summary>The classic game's career.</summary>
    public CareerWorld(CareerContent content, CardDatabase cards, IEnumerable<SetDefinition> sets, Func<string, string?> readDeck,
        IEnumerable<Arcanum.Data.Formats.FormatRules>? formats = null, CareerSeason? season = null)
        : this(content, new ClassicCareer(cards, formats), sets, readDeck, formats, season) { }

    /// <param name="readDeck">A module deck's text by name, or null when there is no such deck.</param>
    /// <param name="formats">The module's formats (the events name them).</param>
    /// <param name="season">The season's changes (none: the content's calendar and prices as they are).</param>
    public CareerWorld(CareerContent content, ICareerGame game, IEnumerable<SetDefinition> sets, Func<string, string?> readDeck,
        IEnumerable<Arcanum.Data.Formats.FormatRules>? formats = null, CareerSeason? season = null)
    {
        Season = season ?? CareerSeason.None;
        Formats = (formats ?? Array.Empty<Arcanum.Data.Formats.FormatRules>()).GroupBy(f => f.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        Content = content;
        Game = game;
        Sets = sets.ToDictionary(s => s.Code, StringComparer.OrdinalIgnoreCase);
        _readDeck = readDeck;
    }

    /// <summary>Opens a set's boosters of a kind (null: its play or draft booster; "set", "collector"...).</summary>
    public BoosterGenerator Generator(string set, string? kind = null)
    {
        var key = CareerRules.SealedKey(set, kind);
        lock (_kept)
        {
            if (_generators.TryGetValue(key, out var generator)) return generator;
            if (!Sets.TryGetValue(set, out var definition) || definition.BoosterOf(kind) is not { } spec)
                throw new CareerRuleException($"There are no {kind} boosters of '{set}'.");
            return _generators[key] = new BoosterGenerator(definition, Cards, spec);
        }
    }

    /// <summary>
    /// The kinds of boosters the store sells of a set on a day: null (its play or draft booster) first, then its others
    /// with a price. From <see cref="CareerContent.StandardBoostersSince"/>, only for sets in the rotating format and the
    /// week's featured set.
    /// </summary>
    public IReadOnlyList<string?> BoosterKinds(string set, DateOnly day) =>
        !StoreSellsBoosters(set, day) ? Array.Empty<string?>()
            : new string?[] { null }.Concat(Sets[set].Boosters.Keys.Where(Content.BoosterPrices.ContainsKey)).ToList();

    /// <summary>Whether the store's booster rack has a set's boosters on a day (see <see cref="BoosterKinds"/>).</summary>
    public bool StoreSellsBoosters(string set, DateOnly day) =>
        SellsBoosters(set) && (!CareerMart.StandardBoostersOnly(this, day) || Mart.InStandard(set, day) || IsShipment(set, day));

    /// <summary>Whether a set is on the rack only this week: the featured set, out of the rotating format.</summary>
    public bool IsShipment(string set, DateOnly day) =>
        CareerMart.StandardBoostersOnly(this, day) && !Mart.InStandard(set, day) && FeaturedSet(day).Equals(set, StringComparison.OrdinalIgnoreCase);

    /// <summary>A booster kind's price on a day (the season may change it).</summary>
    public int BoosterPrice(string? kind, DateOnly day) => Season.BoosterPrice(Content, kind, day);

    /// <summary>What the store asks for a set's booster of a kind on a day: its usual price, or a shipment's market base price (<see cref="CareerMart.BoosterBasePrice"/>).</summary>
    public int StoreBoosterPrice(string set, string? kind, DateOnly day) =>
        IsShipment(set, day) ? CareerMart.BoosterBasePrice(this, set, kind, day) : BoosterPrice(kind, day);

    /// <summary>The store's calendar on a day: the content's events with the season's changes in force.</summary>
    public IReadOnlyList<EventSpec> Events(DateOnly day) => Season.Events(Content, day);

    /// <summary>An event of the calendar on a day, by id.</summary>
    public EventSpec? Event(string id, DateOnly day) => Events(day).FirstOrDefault(e => e.Id == id);

    /// <summary>The season's news on a day.</summary>
    public IEnumerable<string> News(DateOnly day) => Season.On(day).Select(c => c.News).OfType<string>();

    /// <summary>"Foundations Play Booster" or "Foundations Collector Booster" for an unopened boosters key.</summary>
    public string BoosterName(string key) =>
        CareerRules.ParseSealed(key) is var (set, kind) && Sets.TryGetValue(set, out var definition) && definition.BoosterOf(kind) is { } spec
            ? $"{definition.Name} {spec.Name}" : SetName(key);

    public string SetName(string set) => Sets.TryGetValue(set, out var s) ? s.Name : set.ToUpperInvariant();

    /// <summary>
    /// A real product's name from its deck file's header line ("# Night Vigil — the set's preconstructed Commander deck (official
    /// decklist)." → "Night Vigil (Commander deck)"), or null for a deck that isn't an official list.
    /// </summary>
    public string? OfficialDeckTitle(string name)
    {
        lock (_kept)
        {
            if (_titles.TryGetValue(name, out var known)) return known;
            return _titles[name] = ParseOfficialTitle(_readDeck(name));
        }
    }

    internal static string? ParseOfficialTitle(string? text)
    {
        var line = text?.Split('\n', 2)[0].Trim();
        if (line is null || !line.StartsWith('#') || !line.Contains("official", StringComparison.OrdinalIgnoreCase)) return null;
        var body = line.TrimStart('#').Trim();
        var cuts = new[] { body.IndexOf(" — ", StringComparison.Ordinal), body.IndexOf(": ", StringComparison.Ordinal) }.Where(i => i > 0).ToList();
        if (cuts.Count == 0) return null;
        var (title, rest) = (body[..cuts.Min()].Trim(), body[cuts.Min()..]);
        // "Arcane Aerialists: Foundations Starter Deck, a skies deck (…)": the product line follows the colon.
        if (rest.StartsWith(": ", StringComparison.Ordinal))
        {
            var line2 = rest[2..];
            int end = new[] { line2.IndexOf(','), line2.IndexOf(" (", StringComparison.Ordinal) }.Where(i => i > 0).DefaultIfEmpty(line2.Length).Min();
            return $"{title} ({line2[..end].Trim()})";
        }
        var kind = rest.Contains("Commander deck", StringComparison.OrdinalIgnoreCase) ? "Commander deck"
            : rest.Contains("Starter Kit", StringComparison.OrdinalIgnoreCase) ? "Starter Kit deck"
            : rest.Contains("Starter Deck", StringComparison.OrdinalIgnoreCase) ? "Starter Deck"
            : rest.Contains("theme deck", StringComparison.OrdinalIgnoreCase) || rest.Contains("themed deck", StringComparison.OrdinalIgnoreCase) ? "theme deck"
            : rest.Contains("Intro Pack", StringComparison.OrdinalIgnoreCase) ? "Intro Pack"
            : rest.Contains("Booster Battle Pack", StringComparison.OrdinalIgnoreCase) ? "Booster Battle Pack deck"
            : rest.Contains("Clash Pack", StringComparison.OrdinalIgnoreCase) ? "Clash Pack deck"
            : rest.Contains("Planeswalker Deck", StringComparison.OrdinalIgnoreCase) ? "Planeswalker Deck"
            : rest.Contains("sample deck", StringComparison.OrdinalIgnoreCase) ? "Sample Deck"
            : rest.Contains("Welcome Deck", StringComparison.OrdinalIgnoreCase) ? "Welcome Deck"
            : null;
        return kind is null ? title : $"{title} ({kind})";
    }

    /// <summary>The content has a deck by this name (a deck recorded by an older content version may be gone).</summary>
    public bool HasDeck(string name)
    {
        lock (_kept) if (_decks.ContainsKey(name)) return true;
        return _readDeck(name) is not null;
    }

    public DeckList Deck(string name)
    {
        lock (_kept)
        {
            if (_decks.TryGetValue(name, out var deck)) return deck;
            var text = _readDeck(name) ?? throw new CareerRuleException($"There is no deck '{name}'.");
            return _decks[name] = DeckList.Parse(text);
        }
    }

    /// <summary>The set featured in the week of <paramref name="day"/> (weeks start on Monday), unless the season features another.</summary>
    public string FeaturedSet(DateOnly day) => Season.FeaturedSet(Content, day);

    /// <summary>The store sells boosters of this set.</summary>
    public bool SellsBoosters(string set) =>
        Content.Sets.Contains(set, StringComparer.OrdinalIgnoreCase) && Sets.TryGetValue(set, out var s) && s.Booster is not null;

    public PreconSpec? Precon(string deck) => Content.Precons.FirstOrDefault(p => p.Deck.Equals(deck, StringComparison.OrdinalIgnoreCase));

    public int PreconPrice(PreconSpec precon) => precon.Price > 0 ? precon.Price : Content.PreconPrice;

    public bool IsBasicLand(string name) => Cards.Find(name) is { } card && Game.IsFree(card);

    /// <summary>A card's value in cents, from its printing's rarity (a card without a known printing counts as its rarest one); a foil is worth more.</summary>
    public int Value(CardKey card)
    {
        if (card.Surge) return (int)(Value(card with { Foil = false, Surge = false }) * Content.SurgeMultiplier);
        if (card.Etched) return (int)(Value(card with { Foil = false, Etched = false }) * Content.EtchedMultiplier);
        if (card.Foil && Cards.Find(card.Name)?.Info.FindPrinting(card.Set, card.Number)?.SpecialFoil is not null) return (int)(Value(card with { Foil = false }) * Content.SpecialFoilMultiplier);
        if (card.Foil) return (int)(Value(card with { Foil = false }) * Content.FoilMultiplier);
        if (IsBasicLand(card.Name)) return 0;
        var printings = Cards.Find(card.Name)?.Info.Printings ?? (IReadOnlyList<Printing>)Array.Empty<Printing>();
        var printing = printings.FirstOrDefault(p => p.Set.Equals(card.Set, StringComparison.OrdinalIgnoreCase) && p.CollectorNumber == card.Number);
        var rarities = printing is not null ? new[] { printing.Rarity } : printings.Select(p => p.Rarity).ToArray();
        return rarities.Length == 0 ? Content.Values.GetValueOrDefault("common") : rarities.Max(r => Content.Values.GetValueOrDefault(r.ToLowerInvariant()));
    }

    private readonly Dictionary<string, List<(PoolCard Card, int Value)>> _printings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A set's booster cards that work fully in games (one printing each, basic lands left out), with their values.</summary>
    public IReadOnlyList<(PoolCard Card, int Value)> Playable(string set)
    {
        lock (_kept)
        {
            if (_printings.TryGetValue(set, out var list)) return list;
            list = Cards.PrintingsOf(set)
                .Where(x => x.Printing.Booster && x.Card.IsSupported && !IsBasicLand(x.Card.Name))
                .GroupBy(x => x.Card.Name)
                .Select(g => PoolCard.Of(g.First().Card, g.First().Printing))
                .Select(c => (c, Value(CardKey.Of(c))))
                .ToList();
            return _printings[set] = list;
        }
    }

    // ---------------------------------------------------------------- printings' art

    private readonly Dictionary<string, Dictionary<string, string>> _baseNumbers = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _inPlayBoosters;
    private readonly Dictionary<string, List<SingleCandidate>> _singles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A printing's art: a card's first printing in a set is its usual one; its others there are special arts (borderless,
    /// showcase, extended art…), found in play boosters or only in collector boosters (and other products).
    /// </summary>
    public CardArt ArtOf(CardKey card)
    {
        if (card.Set.Length == 0 || card.Number.Length == 0) return CardArt.Usual;
        Dictionary<string, string>? bases;
        lock (_kept)
            if (!_baseNumbers.TryGetValue(card.Set, out bases))
            {
                _baseNumbers[card.Set] = bases = new(StringComparer.OrdinalIgnoreCase);
                foreach (var (entry, printing) in Cards.PrintingsOf(card.Set)) bases.TryAdd(entry.Name, printing.CollectorNumber);
            }
        if (!bases.TryGetValue(card.Name, out var number) || number == card.Number) return CardArt.Usual;
        return InPlayBoosters.Contains($"{card.Set.ToLowerInvariant()}|{card.Number}") ? CardArt.SpecialPlay : CardArt.SpecialCollector;
    }

    /// <summary>Every printing a set's play boosters can hold ("set|number").</summary>
    private HashSet<string> InPlayBoosters
    {
        get
        {
            lock (_kept)
                return _inPlayBoosters ??= Sets.Values.Where(s => s.Booster is not null)
                    .SelectMany(s => s.Booster!.Sheets.Keys.SelectMany(sheet => Generator(s.Code).Sheet(sheet)))
                    .Select(c => $"{c.Set.ToLowerInvariant()}|{c.Number}").ToHashSet();
        }
    }

    /// <summary>The cards of a set's boosters (every kind) a single can be, with their art; basic lands and cards that don't work fully left out.</summary>
    public IReadOnlyList<SingleCandidate> Singles(string set)
    {
        lock (_kept)
        {
            if (!_singles.TryGetValue(set, out var list)) _singles[set] = list = MakeSingles(set);
            return list;
        }
    }

    private List<SingleCandidate> MakeSingles(string set)
    {
        var list = new List<SingleCandidate>();
        if (Sets.TryGetValue(set, out var definition))
        {
            var seen = new HashSet<string>();
            foreach (var kind in new string?[] { null }.Concat(definition.Boosters.Keys))
            {
                if (definition.BoosterOf(kind) is not { } spec) continue;
                foreach (var sheet in spec.Sheets.Keys)
                    foreach (var card in Generator(set, kind).Sheet(sheet))
                        if (seen.Add($"{card.Set.ToLowerInvariant()}|{card.Number}") && !IsBasicLand(card.Name) && Cards.Find(card.Name) is { IsSupported: true })
                            list.Add(new SingleCandidate(card with { Foil = false, Surge = false, Etched = false }, ArtOf(CardKey.Of(card with { Foil = false, Surge = false, Etched = false }))));
            }
        }
        return list;
    }

    /// <summary>
    /// Works out ahead what the store's case, the forum and the collection's prices need of every set (the sets' printings
    /// in order, their boosters' cards and their arts), for a worker thread: seconds on slow devices. Safe while the
    /// world is in use.
    /// </summary>
    public void PrepareTrading(CancellationToken cancel = default)
    {
        foreach (var set in Sets.Values)
        {
            if (cancel.IsCancellationRequested) return;
            _ = Cards.PrintingsOf(set.Code).FirstOrDefault(); // puts them in order
            if (set.Booster is not null) Generator(set.Code);
        }
        _ = InPlayBoosters;
        foreach (var set in Content.Sets.Where(SellsBoosters))
        {
            if (cancel.IsCancellationRequested) return;
            Singles(set);
            Playable(set);
        }
    }

    /// <summary>The weeks' tournament winners worked out so far (see <see cref="CareerMarket.Meta"/>).</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<(ulong Seed, int Week, int CareerWeek), IReadOnlyList<MetaWin>> MetaCache { get; } = new();
    internal System.Collections.Concurrent.ConcurrentDictionary<(ulong Seed, int Week, int CareerWeek), HashSet<string>> MetaNamesCache { get; } = new();
}

/// <summary>A printing's art: the card's usual one, or a special art found in play boosters or only in collector boosters.</summary>
public enum CardArt { Usual, SpecialPlay, SpecialCollector }

/// <summary>A card a single can be (a printing, not foil yet) and its art.</summary>
public sealed record SingleCandidate(PoolCard Card, CardArt Art);

/// <summary>An action the career's rules don't allow (not enough cash, no such booster...); the message is for the player.</summary>
public sealed class CareerRuleException(string message) : Exception(message);
