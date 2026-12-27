// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO.Compression;
using System.Text.Json;

namespace Arcanum.Data.Career;

/// <summary>
/// The online singles market, the computer's second website: other players sell single cards of every set there, at
/// prices from what a copy sells for in the real world (frozen in the module's <see cref="MartCatalog"/>), always dearer
/// than the store and the forum. Each day some printings are listed, by rarity and by how old their set is, each by
/// one to four sellers: the cheapest near the base price, the others up to <see cref="Most"/> times it. Nothing here
/// applies before <see cref="Since"/>, so older careers replay as they were.
/// </summary>
public sealed record MartSpec
{
    /// <summary>The first day the market is open; null: never.</summary>
    public DateOnly? Since { get; init; }

    /// <summary>The site's name (on its logo and in the browser).</summary>
    public string Name { get; init; } = "CardMart";

    /// <summary>The base price of a copy (cents): <see cref="Base"/> plus <see cref="PerEuro"/> cents for each euro cent it sells for.</summary>
    public int Base { get; init; } = 200;
    public double PerEuro { get; init; } = 2;

    /// <summary>A copy never costs less than this many times the most the store or the forum asks for it.</summary>
    public double Floor { get; init; } = 1.25;

    /// <summary>Chance a printing is listed on a day, by rarity.</summary>
    public IReadOnlyDictionary<string, double> Listed { get; init; } = new Dictionary<string, double>
    {
        ["common"] = 0.9, ["uncommon"] = 0.75, ["rare"] = 0.55, ["mythic"] = 0.25, ["special"] = 0.3, ["bonus"] = 0.3,
    };

    /// <summary>The listing chance times this by the era of the printing's set ("new", "mid", "old").</summary>
    public IReadOnlyDictionary<string, double> Eras { get; init; } = new Dictionary<string, double>
    {
        ["new"] = 1, ["mid"] = 0.6, ["old"] = 0.3,
    };

    /// <summary>The listing chance of a special art (a card's other printing in its set) times this.</summary>
    public double SpecialFactor { get; init; } = 0.6;

    /// <summary>The listing chance of the foil copies of a printing that also comes non-foil, times this.</summary>
    public double FoilFactor { get; init; } = 0.3;

    /// <summary>How many sellers a listing has, by era: weights of 1, 2, 3, 4… sellers.</summary>
    public IReadOnlyDictionary<string, int[]> Sellers { get; init; } = new Dictionary<string, int[]>
    {
        ["new"] = new[] { 25, 30, 25, 20 }, ["mid"] = new[] { 40, 30, 20, 10 }, ["old"] = new[] { 55, 30, 10, 5 },
    };

    /// <summary>How many copies a seller has: weights of 1, 2, 3, 4… copies.</summary>
    public int[] Copies { get; init; } = { 50, 25, 15, 10 };

    /// <summary>The cheapest seller asks the base price plus up to this share; the others stray this much either way too.</summary>
    public double Noise { get; init; } = 0.05;

    /// <summary>The dearest a seller asks, times the base price.</summary>
    public double Most { get; init; } = 3;

    /// <summary>Sellers' names besides the regulars and visitors.</summary>
    public IReadOnlyList<string> Nicknames { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Chance a sealed booster of a store set out of the rotating format is listed on a day, by kind ("booster": the play
    /// or draft booster; "set", "collector"...), times its set's era (see <see cref="CareerContent.StandardBoostersSince"/>).
    /// </summary>
    public IReadOnlyDictionary<string, double> BoosterListed { get; init; } = new Dictionary<string, double>
    {
        ["booster"] = 0.6, ["set"] = 0.4, ["collector"] = 0.25, ["jumpstart"] = 0.4, ["premium"] = 0.25,
    };

    /// <summary>Where a seller says their boosters came from (one each).</summary>
    public IReadOnlyList<string> BoosterStories { get; init; } = Array.Empty<string>();
}

/// <summary>A printing the market can list: its card, rarity, set era and real-world prices (euro cents, null: that finish isn't sold).</summary>
public sealed record MartPrinting(string Name, string Set, string Number, string Rarity, bool Special, int? Eur, int? EurFoil, string Era)
{
    /// <summary>"SET|number".</summary>
    public string Key => $"{Set}|{Number}";

    public CardKey Card(bool foil) => new(Name, Set, Number, foil);
}

/// <summary>The printings the market can list (the module's career/mart.json.gz, made by its tools/mart_prices.py).</summary>
public sealed class MartCatalog
{
    public static readonly MartCatalog Empty = new(Array.Empty<MartPrinting>());

    private readonly Dictionary<string, MartPrinting> _byKey;

    public IReadOnlyList<MartPrinting> Printings { get; }

    /// <summary>The rotating format's sets (upper-case codes), each list from the day it was first seen; the first also covers the days before it.</summary>
    public IReadOnlyList<(DateOnly Since, IReadOnlySet<string> Sets)> Standard { get; init; } = Array.Empty<(DateOnly, IReadOnlySet<string>)>();

    /// <summary>Real-world prices of sealed boosters (euro cents) by set code (upper case) and kind ("" for the play or draft booster).</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Boosters { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, int>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Set eras by code ("new", "mid", "old").</summary>
    public IReadOnlyDictionary<string, string> Eras { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public MartCatalog(IReadOnlyList<MartPrinting> printings)
    {
        Printings = printings;
        _byKey = new Dictionary<string, MartPrinting>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in printings) _byKey.TryAdd(p.Key, p);
    }

    public MartPrinting? Find(string set, string number) => _byKey.GetValueOrDefault($"{set}|{number}");

    /// <summary>Whether the catalog knows the rotating format's sets.</summary>
    public bool KnowsStandard => Standard.Count > 0;

    /// <summary>Whether a set is in the rotating format on a day.</summary>
    public bool InStandard(string set, DateOnly day)
    {
        if (Standard.Count == 0) return false;
        var sets = Standard[0].Sets;
        foreach (var (since, list) in Standard)
            if (since <= day) sets = list;
        return sets.Contains(set.ToUpperInvariant());
    }

    /// <summary>A sealed booster's real-world price (euro cents), null when unknown.</summary>
    public int? BoosterEur(string set, string? kind) =>
        Boosters.TryGetValue(set, out var kinds) && kinds.TryGetValue(kind ?? "", out var cents) ? cents : null;

    public string EraOf(string set) => Eras.GetValueOrDefault(set, "old");

    private static readonly Dictionary<string, string> Rarities = new()
    {
        ["c"] = "common", ["u"] = "uncommon", ["r"] = "rare", ["m"] = "mythic", ["s"] = "special", ["b"] = "bonus",
    };

    /// <summary>Reads a gzipped catalog.</summary>
    public static MartCatalog Parse(Stream gzipped)
    {
        using var gzip = new GZipStream(gzipped, CompressionMode.Decompress);
        using var doc = JsonDocument.Parse(gzip);
        var root = doc.RootElement;
        var eras = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var era in root.GetProperty("eras").EnumerateObject()) eras[era.Name] = era.Value.GetString() ?? "old";
        var printings = new List<MartPrinting>();
        foreach (var row in root.GetProperty("printings").EnumerateArray())
        {
            string set = row[1].GetString()!.ToUpperInvariant();
            int flags = row[4].GetInt32();
            int? Cents(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetInt32() : null;
            int? eur = (flags & 1) != 0 ? Cents(row[5]) : null, foil = (flags & 2) != 0 ? Cents(row[6]) : null;
            if (eur is null && foil is null) continue;
            printings.Add(new MartPrinting(row[0].GetString()!, set, row[2].GetString()!, Rarities.GetValueOrDefault(row[3].GetString() ?? "c", "common"),
                (flags & 4) != 0, eur, foil, eras.GetValueOrDefault(set, "old")));
        }
        var standard = new List<(DateOnly, IReadOnlySet<string>)>();
        if (root.TryGetProperty("standard", out var history))
            foreach (var entry in history.EnumerateArray())
                standard.Add((DateOnly.Parse(entry.GetProperty("since").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
                    entry.GetProperty("sets").EnumerateArray().Select(s => s.GetString()!.ToUpperInvariant()).ToHashSet()));
        standard.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        var boosters = new Dictionary<string, IReadOnlyDictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("boosters", out var sealedPrices))
            foreach (var set in sealedPrices.EnumerateObject())
                boosters[set.Name] = set.Value.EnumerateObject().ToDictionary(k => k.Name, k => k.Value.GetInt32());
        return new MartCatalog(printings) { Standard = standard, Boosters = boosters, Eras = eras };
    }
}

/// <summary>One seller of a listing: their asking price (cents) and how many copies they have (before the player bought any).</summary>
public sealed record MartSeller(int Index, string Name, int Price, int Copies)
{
    /// <summary>Where a seller of a sealed booster says it came from (null for cards).</summary>
    public string? Story { get; init; }
}

/// <summary>A sealed booster listed on a day (set code lower case, kind null for the play or draft booster) with its sellers.</summary>
public sealed record MartBoosterListing(string Set, string? Kind, string Era, int BasePrice, IReadOnlyList<MartSeller> Sellers)
{
    /// <summary>The unopened boosters' key (<see cref="CareerRules.SealedKey"/>).</summary>
    public string Key => CareerRules.SealedKey(Set, Kind);
}

/// <summary>A printing listed on a day, foil or not, with its sellers (cheapest first) and the base price they start from.</summary>
public sealed record MartListing(MartPrinting Printing, bool Foil, int BasePrice, IReadOnlyList<MartSeller> Sellers)
{
    public CardKey Card => Printing.Card(Foil);
}

public static class CareerMart
{
    /// <summary>Whether the market is open on a day.</summary>
    public static bool Open(CareerWorld world, DateOnly day) =>
        world.Content.Mart.Since is { } since && day >= since && world.Mart.Printings.Count > 0;

    /// <summary>Whether a printing (foil or not) can be listed at all: a card the game plays fully, not a basic land, in that finish.</summary>
    public static bool Sellable(CareerWorld world, MartPrinting printing, bool foil) =>
        (foil ? printing.EurFoil : printing.Eur) is not null
        && world.Cards.Find(printing.Name) is { IsSupported: true } && !world.IsBasicLand(printing.Name);

    /// <summary>Whether a printing is listed on a day, foil or not (cheap: no prices worked out).</summary>
    public static bool IsListed(CareerState state, CareerWorld world, MartPrinting printing, bool foil, DateOnly day)
    {
        if (!Open(world, day) || !Sellable(world, printing, foil)) return false;
        return Roll(state, printing, foil, day).NextDouble() < Chance(world.Content.Mart, printing, foil);
    }

    /// <summary>Every printing listed on a day, foil or not, in the catalog's order (sets, then collector numbers).</summary>
    public static IEnumerable<(MartPrinting Printing, bool Foil)> Listed(CareerState state, CareerWorld world, DateOnly day)
    {
        if (!Open(world, day)) yield break;
        foreach (var printing in world.Mart.Printings)
            foreach (bool foil in new[] { false, true })
                if (IsListed(state, world, printing, foil, day)) yield return (printing, foil);
    }

    /// <summary>A listing on a day with its sellers, or null when the printing isn't listed that day.</summary>
    public static MartListing? Listing(CareerState state, CareerWorld world, MartPrinting printing, bool foil, DateOnly day)
    {
        if (!Open(world, day) || !Sellable(world, printing, foil)) return null;
        var spec = world.Content.Mart;
        var random = Roll(state, printing, foil, day);
        if (random.NextDouble() >= Chance(spec, printing, foil)) return null;

        int basePrice = BasePrice(state, world, printing, foil, day);
        return new MartListing(printing, foil, basePrice, Sellers(world, random, printing.Era, basePrice, stories: false));
    }

    /// <summary>
    /// A listing's sellers: how many by era, the cheapest near the base price and the others up to <see cref="MartSpec.Most"/>
    /// times it, each with a name, copies and (for boosters) where theirs came from.
    /// </summary>
    private static List<MartSeller> Sellers(CareerWorld world, Random random, string era, int basePrice, bool stories)
    {
        var spec = world.Content.Mart;
        int sellers = 1 + Weighted(random, spec.Sellers.GetValueOrDefault(era) ?? new[] { 1 });
        var names = SellerNames(world);
        var prices = new List<int>();
        int cheapest = (int)Math.Round(basePrice * (1 + random.NextDouble() * spec.Noise));
        int dearest = (int)Math.Round(basePrice * spec.Most);
        prices.Add(cheapest);
        for (int i = 1; i < sellers; i++)
        {
            double over = random.NextDouble() * (spec.Most - 1);
            double noise = 1 + (random.NextDouble() * 2 - 1) * spec.Noise;
            prices.Add(Math.Clamp((int)Math.Round(basePrice * (1 + over) * noise), cheapest, Math.Max(cheapest, dearest)));
        }
        prices.Sort();
        var list = new List<MartSeller>();
        var tales = spec.BoosterStories.ToList();
        foreach (int price in prices)
        {
            string name = names.Count == 0 ? "A player" : names[random.Next(names.Count)];
            if (names.Count > 0) names.Remove(name);
            var seller = new MartSeller(list.Count, name, price, 1 + Weighted(random, spec.Copies));
            if (stories && tales.Count > 0)
            {
                string story = tales[random.Next(tales.Count)];
                if (tales.Count > 1) tales.Remove(story);
                seller = seller with { Story = story };
            }
            list.Add(seller);
        }
        return list;
    }

    // ---------------------------------------------------------------- sealed boosters

    /// <summary>
    /// Whether the store sells only the rotating format's boosters (and the week's set) on a day: from the content's
    /// <see cref="CareerContent.StandardBoostersSince"/>, once the catalog knows the format's sets. The market lists the others.
    /// </summary>
    public static bool StandardBoostersOnly(CareerWorld world, DateOnly day) =>
        world.Content.StandardBoostersSince is { } since && day >= since && world.Mart.KnowsStandard;

    /// <summary>
    /// A sealed booster's base price: its real-world price scaled as the store's price of that kind is to the middle
    /// real-world price of the store's boosters of that kind in the rotating format that day (the play or draft booster's
    /// scale when fewer than three such sets have one), never under the store's price of that kind. Without a real-world
    /// price, the store's price.
    /// </summary>
    public static int BoosterBasePrice(CareerWorld world, string set, string? kind, DateOnly day)
    {
        int store = world.BoosterPrice(kind, day);
        if (world.Mart.BoosterEur(set, kind) is not { } eur) return store;
        var (reference, storeReference) = BoosterScale(world, kind, day);
        if (reference <= 0) return store;
        return Math.Max(store, (int)Math.Round(eur * (double)storeReference / reference));
    }

    /// <summary>The middle real-world price (euro cents) of a kind among the store's sets in the rotating format, and the store's price it stands for.</summary>
    private static (double Reference, int Store) BoosterScale(CareerWorld world, string? kind, DateOnly day)
    {
        var prices = ReferencePrices(world, kind, day);
        if (prices.Count < 3 && !string.IsNullOrEmpty(kind)) return BoosterScale(world, null, day);
        return (Median(prices), world.BoosterPrice(kind, day));
    }

    private static List<int> ReferencePrices(CareerWorld world, string? kind, DateOnly day) =>
        world.Content.Sets.Where(s => world.SellsBoosters(s) && world.Mart.InStandard(s, day)
                                      && (string.IsNullOrEmpty(kind) || world.Sets[s].Boosters.ContainsKey(kind)))
            .Select(s => world.Mart.BoosterEur(s, kind)).OfType<int>().ToList();

    private static double Median(List<int> values)
    {
        if (values.Count == 0) return 0;
        values.Sort();
        int mid = values.Count / 2;
        return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2.0;
    }

    /// <summary>The sealed boosters the market can list on a day: every kind the store prices of its sets out of the rotating format, with a real-world price.</summary>
    public static IEnumerable<(string Set, string? Kind)> SellableBoosters(CareerWorld world, DateOnly day)
    {
        if (!Open(world, day) || !StandardBoostersOnly(world, day)) yield break;
        foreach (var set in world.Content.Sets)
        {
            if (!world.SellsBoosters(set) || world.Mart.InStandard(set, day)) continue;
            foreach (var kind in new string?[] { null }.Concat(world.Sets[set].Boosters.Keys.Where(world.Content.BoosterPrices.ContainsKey)))
                if (world.Mart.BoosterEur(set, kind) is not null) yield return (set.ToLowerInvariant(), kind);
        }
    }

    /// <summary>Every sealed booster listed on a day, with its sellers, in the store's set order.</summary>
    public static IEnumerable<MartBoosterListing> BoosterListings(CareerState state, CareerWorld world, DateOnly day) =>
        SellableBoosters(world, day).Select(b => BoosterListing(state, world, b.Set, b.Kind, day)).OfType<MartBoosterListing>();

    /// <summary>A sealed booster's listing on a day, or null when it isn't listed that day.</summary>
    public static MartBoosterListing? BoosterListing(CareerState state, CareerWorld world, string set, string? kind, DateOnly day)
    {
        if (!SellableBoosters(world, day).Contains((set.ToLowerInvariant(), string.IsNullOrEmpty(kind) ? null : kind))) return null;
        kind = string.IsNullOrEmpty(kind) ? null : kind;
        var spec = world.Content.Mart;
        string era = world.Mart.EraOf(set);
        long hash = 17;
        foreach (char c in CareerRules.SealedKey(set, kind).ToUpperInvariant()) hash = hash * 31 + c;
        var random = CareerRandom.For(state.Seed, "martbooster", day.DayNumber, hash);
        double chance = spec.BoosterListed.GetValueOrDefault(kind ?? "booster", 0) * spec.Eras.GetValueOrDefault(era, 1);
        if (random.NextDouble() >= chance) return null;
        int basePrice = BoosterBasePrice(world, set, kind, day);
        return new MartBoosterListing(set.ToLowerInvariant(), kind, era, basePrice, Sellers(world, random, era, basePrice, stories: true));
    }

    /// <summary>Boosters a seller still has today (after what the player bought).</summary>
    public static int CopiesLeft(CareerState state, MartBoosterListing listing, MartSeller seller, DateOnly day) =>
        Math.Max(0, seller.Copies - state.MartBought.GetValueOrDefault(BoughtKey(day, listing, seller.Index)));

    internal static string BoughtKey(DateOnly day, MartBoosterListing listing, int seller) => $"{day.DayNumber}:booster:{listing.Key}:{seller}";

    /// <summary>
    /// What a copy costs before the sellers' own markups: <see cref="MartSpec.Base"/> plus <see cref="MartSpec.PerEuro"/>
    /// times its real-world price (a foil sells at its foil price only when it is a rare, a mythic or a special art), and
    /// never less than <see cref="MartSpec.Floor"/> times the most the store or the forum asks for it that day.
    /// </summary>
    public static int BasePrice(CareerState state, CareerWorld world, MartPrinting printing, bool foil, DateOnly day)
    {
        var spec = world.Content.Mart;
        bool dearFoil = printing.Special || printing.Rarity is "rare" or "mythic" or "special" or "bonus";
        int euro = (foil ? dearFoil ? printing.EurFoil ?? printing.Eur : printing.Eur ?? printing.EurFoil : printing.Eur) ?? 0;
        int price = spec.Base + (int)Math.Round(euro * spec.PerEuro);
        return Math.Max(price, (int)Math.Ceiling(spec.Floor * ElsewhereMost(state, world, printing.Card(foil), day)));
    }

    /// <summary>The most the store's case or a forum listing can ask for a copy on a day.</summary>
    public static int ElsewhereMost(CareerState state, CareerWorld world, CardKey card, DateOnly day)
    {
        var market = world.Content.Market;
        string rarity = CareerRules.RarityOf(world, card);
        int store = (int)Math.Round(CareerMarket.Price(state, world, card, day) * (1 + market.Markup.GetValueOrDefault(rarity, 0.3)));
        if (world.ArtOf(card) != CardArt.Usual) store = Math.Max(store, (int)Math.Round(CareerMarket.UsualPrice(state, world, card, day) * market.StoreSpecialMin));
        return Math.Max(store, CareerRules.SaleCap(state, world, card, day));
    }

    /// <summary>Copies a seller still has today (after what the player bought).</summary>
    public static int CopiesLeft(CareerState state, MartListing listing, MartSeller seller, DateOnly day) =>
        Math.Max(0, seller.Copies - state.MartBought.GetValueOrDefault(BoughtKey(day, listing.Card, seller.Index)));

    internal static string BoughtKey(DateOnly day, CardKey card, int seller) => $"{day.DayNumber}:{card}:{seller}";

    private static double Chance(MartSpec spec, MartPrinting printing, bool foil)
    {
        double chance = spec.Listed.GetValueOrDefault(printing.Rarity, 0.5) * spec.Eras.GetValueOrDefault(printing.Era, 1);
        if (printing.Special) chance *= spec.SpecialFactor;
        if (foil && printing.Eur is not null) chance *= spec.FoilFactor;
        return chance;
    }

    private static CareerRandom Roll(CareerState state, MartPrinting printing, bool foil, DateOnly day)
    {
        long hash = 17;
        foreach (char c in printing.Key.ToUpperInvariant()) hash = hash * 31 + c;
        return CareerRandom.For(state.Seed, "mart", day.DayNumber, hash, foil ? 1 : 0);
    }

    private static int Weighted(Random random, int[] weights)
    {
        int total = weights.Where(w => w > 0).Sum();
        if (total <= 0) return 0;
        int pick = random.Next(total);
        for (int i = 0; i < weights.Length; i++)
            if (weights[i] > 0 && (pick -= weights[i]) < 0) return i;
        return 0;
    }

    private static List<string> SellerNames(CareerWorld world) =>
        world.Content.Mart.Nicknames.Concat(world.Content.Opponents.Select(o => o.Name)).Concat(world.Content.Visitors)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
