// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Arcanum.Data.Career;
using Arcanum.Data.Limited;

namespace Arcanum.Data.Tests;

/// <summary>The online singles market: what is listed, its sellers and prices, and buying there.</summary>
public partial class CareerTests
{
    /// <summary>
    /// The test set's printings in a gzipped catalog: commons at 2 euro cents, a rare at 10 euros (foil 25), the mythic at
    /// 40 cents (cheaper than the store asks), card 2 also as a special art (number 2a), the basic land; set "abc" new.
    /// </summary>
    private static MartCatalog MartCatalogOf(string era = "new", object? standard = null, object? boosters = null)
    {
        var rows = new List<object?[]>();
        for (int i = 1; i <= 10; i++) rows.Add(new object?[] { $"Card {i}", "abc", $"{i}", "c", 3, 2, 30 });
        for (int i = 11; i <= 15; i++) rows.Add(new object?[] { $"Card {i}", "abc", $"{i}", "u", 1, 10, null });
        rows.Add(new object?[] { "Card 16", "abc", "16", "r", 3, 1000, 2500 });
        rows.Add(new object?[] { "Card 17", "abc", "17", "r", 2, null, 800 });
        rows.Add(new object?[] { "Card 18", "abc", "18", "m", 1, 40, null });
        rows.Add(new object?[] { "Card 19", "abc", "19", "c", 1, 5, null });
        rows.Add(new object?[] { "Card 2", "abc", "2a", "c", 7, 50, 300 });
        var json = JsonSerializer.Serialize(new { midSince = "2003-07-28", newSince = "2023-09-08", eras = new Dictionary<string, string> { ["abc"] = era, ["DEF"] = "new" },
            standard = standard ?? Array.Empty<object>(), boosters = boosters ?? new Dictionary<string, Dictionary<string, int>>(), printings = rows });
        var bytes = new MemoryStream();
        using (var gzip = new GZipStream(bytes, CompressionLevel.Fastest, leaveOpen: true)) gzip.Write(Encoding.UTF8.GetBytes(json));
        bytes.Position = 0;
        return MartCatalog.Parse(bytes);
    }

    private static (CareerState State, List<CareerAction> Journal, CareerWorld World) MartCareer(string mart = "\"mart\": { \"since\": \"2026-10-12\", \"nicknames\": [\"Nick\", \"Pat\"] },", string era = "new")
    {
        var world = new CareerWorld(CareerContent.Parse(ContentJson.Replace("\"challengesPerWeek\": 2", "\"challengesPerWeek\": 0")
                .Replace("\"sets\": [\"abc\"],", "\"sets\": [\"abc\"], \"visitors\": [\"Zed\"], \"market\": { \"since\": \"2026-10-12\" }, " + mart)),
            Database(), new[] { SetDefinition.Parse(SetJson) }, name => Decks.GetValueOrDefault(name)) { Mart = MartCatalogOf(era) };
        var state = new CareerState();
        var journal = new List<CareerAction> { new StartCareer(T0, 42, "starter") };
        CareerRules.Apply(state, journal[0], world);
        return (state, journal, world);
    }

    [Fact]
    public void TheMartCatalogReadsItsPrintings()
    {
        var catalog = MartCatalogOf();
        Assert.Equal(20, catalog.Printings.Count);
        var rare = catalog.Find("ABC", "16")!;
        Assert.Equal(("rare", 1000, 2500, "new", false), (rare.Rarity, rare.Eur, rare.EurFoil, rare.Era, rare.Special));
        var foilOnly = catalog.Find("abc", "17")!;
        Assert.Null(foilOnly.Eur);
        Assert.Equal(800, foilOnly.EurFoil);
        Assert.True(catalog.Find("ABC", "2a")!.Special);
        Assert.Null(catalog.Find("ABC", "11")!.EurFoil);
    }

    [Fact]
    public void TheMartIsClosedBeforeItsFirstDayOrWithoutACatalog()
    {
        var (state, _, world) = MartCareer("");
        Assert.False(CareerMart.Open(world, state.Day));
        Assert.Empty(CareerMart.Listed(state, world, state.Day));
        Assert.Throws<CareerRuleException>(() => CareerRules.Apply(state, new BuyFromMart(T0.AddMinutes(1), "Card 1|ABC|1", 0), world));
        var (state2, _, world2) = MartCareer();
        var empty = new CareerWorld(world2.Content, world2.Cards, world2.Sets.Values, name => Decks.GetValueOrDefault(name));
        Assert.False(CareerMart.Open(empty, state2.Day));
        Assert.True(CareerMart.Open(world2, state2.Day));
    }

    [Fact]
    public void MartPricesStartAtTheBasePlusTheRealPriceAndNeverUnderTheStoreOrForum()
    {
        var (state, _, world) = MartCareer();
        for (int d = 0; d < 60; d++)
        {
            var day = state.Day.AddDays(d);
            foreach (var printing in world.Mart.Printings)
                foreach (bool foil in new[] { false, true })
                {
                    if (!CareerMart.Sellable(world, printing, foil)) continue;
                    int basePrice = CareerMart.BasePrice(state, world, printing, foil, day);
                    Assert.True(basePrice >= 200, $"{printing.Key} {foil}");
                    Assert.True(basePrice >= 1.25 * CareerMart.ElsewhereMost(state, world, printing.Card(foil), day), $"{printing.Key} {foil} on {day}");
                    if (CareerMart.Listing(state, world, printing, foil, day) is not { } listing) continue;
                    Assert.InRange(listing.Sellers.Count, 1, 4);
                    Assert.Equal(listing.Sellers.Count, listing.Sellers.Select(s => s.Name).Distinct().Count());
                    Assert.InRange(listing.Sellers[0].Price, basePrice, (int)Math.Round(basePrice * 1.05));
                    for (int i = 1; i < listing.Sellers.Count; i++)
                        Assert.InRange(listing.Sellers[i].Price, listing.Sellers[i - 1].Price, (int)Math.Round(basePrice * 3.0));
                    Assert.All(listing.Sellers, s => Assert.InRange(s.Copies, 1, 4));
                }
        }
        // 10 euros: $2 + 2 x 10 = $22; the cheap mythic is held up by what the store asks for it.
        var rare = world.Mart.Find("ABC", "16")!;
        Assert.Equal(2200, CareerMart.BasePrice(state, world, rare, false, state.Day));
        Assert.Equal(200 + 5000, CareerMart.BasePrice(state, world, rare, true, state.Day));
        var mythic = world.Mart.Find("ABC", "18")!;
        Assert.True(CareerMart.BasePrice(state, world, mythic, false, state.Day) > 200 + 80);
    }

    [Fact]
    public void AFoilCostsMoreOnlyForRaresMythicsAndSpecialArts()
    {
        var (state, _, world) = MartCareer();
        var common = world.Mart.Find("ABC", "3")!;
        Assert.Equal(CareerMart.BasePrice(state, world, common, false, state.Day), CareerMart.BasePrice(state, world, common, true, state.Day));
        var special = world.Mart.Find("ABC", "2a")!;
        Assert.Equal(200 + 600, CareerMart.BasePrice(state, world, special, true, state.Day));
        Assert.Equal(200 + 100, CareerMart.BasePrice(state, world, special, false, state.Day));
    }

    [Fact]
    public void TheMartListsBasicLandsAndUnsoldFinishesNever()
    {
        var (state, _, world) = MartCareer();
        for (int d = 0; d < 30; d++)
        {
            var listed = CareerMart.Listed(state, world, state.Day.AddDays(d)).ToList();
            Assert.DoesNotContain(listed, l => l.Printing.Name == "Card 19");
            Assert.DoesNotContain(listed, l => l.Printing.Number == "17" && !l.Foil);
            Assert.DoesNotContain(listed, l => l.Printing.Number == "11" && l.Foil);
        }
    }

    [Fact]
    public void OlderSetsAreListedLessOftenAndBySellersFewer()
    {
        (int Listed, int Sellers) Count(string era)
        {
            var (state, _, world) = MartCareer(era: era);
            int listed = 0, sellers = 0;
            for (int d = 0; d < 200; d++)
            {
                var day = state.Day.AddDays(d);
                foreach (var (printing, foil) in CareerMart.Listed(state, world, day))
                {
                    listed++;
                    sellers += CareerMart.Listing(state, world, printing, foil, day)!.Sellers.Count;
                }
            }
            return (listed, sellers);
        }
        var (fresh, old) = (Count("new"), Count("old"));
        Assert.True(old.Listed < fresh.Listed * 0.5, $"{old.Listed} vs {fresh.Listed}");
        Assert.True((double)old.Sellers / old.Listed < (double)fresh.Sellers / fresh.Listed);
    }

    [Fact]
    public void BuyingOnTheMartTakesTheSellersPriceAndTheirCopies()
    {
        var (state, journal, world) = MartCareer();
        state.Cash = 1_000_000;
        var (printing, foil) = CareerMart.Listed(state, world, state.Day).First();
        var listing = CareerMart.Listing(state, world, printing, foil, state.Day)!;
        var seller = listing.Sellers[^1];
        var card = listing.Card.ToString();
        int owned = state.Owned(listing.Card);
        for (int i = 0; i < seller.Copies; i++)
        {
            int cash = state.Cash;
            Do(state, journal, world, new BuyFromMart(T0.AddMinutes(1 + i), card, seller.Index));
            Assert.Equal(cash - seller.Price, state.Cash);
        }
        Assert.Equal(owned + seller.Copies, state.Owned(listing.Card));
        Assert.Equal(0, CareerMart.CopiesLeft(state, listing, seller, state.Day));
        Assert.Throws<CareerRuleException>(() => CareerRules.Apply(state, new BuyFromMart(T0.AddMinutes(30), card, seller.Index), world));
        Assert.Throws<CareerRuleException>(() => CareerRules.Apply(state, new BuyFromMart(T0.AddMinutes(30), card, listing.Sellers.Count), world));

        // Not listed today, or not enough cash: refused, nothing changes.
        var unlisted = world.Mart.Printings.SelectMany(p => new[] { (p, false), (p, true) })
            .First(x => CareerMart.Sellable(world, x.Item1, x.Item2) && !CareerMart.IsListed(state, world, x.Item1, x.Item2, state.Day));
        Assert.Throws<CareerRuleException>(() => CareerRules.Apply(state, new BuyFromMart(T0.AddMinutes(31), unlisted.Item1.Card(unlisted.Item2).ToString(), 0), world));
        state.Cash = 0;
        Assert.Throws<CareerRuleException>(() => CareerRules.Apply(state, new BuyFromMart(T0.AddMinutes(32), card, listing.Sellers[0].Index), world));

        // The journal replays to the same career (what the service checks).
        var replayed = CareerRules.Replay(journal, world);
        Assert.Equal(state.Owned(listing.Card), replayed.Owned(listing.Card));
        Assert.Equal(state.MartBought, replayed.MartBought);
    }

    [Fact]
    public void TheMartsListingsAreTheSameForTheSameCareerAndDay()
    {
        var (state, _, world) = MartCareer();
        var day = state.Day.AddDays(3);
        var first = CareerMart.Listed(state, world, day).Select(l => CareerMart.Listing(state, world, l.Printing, l.Foil, day)!).ToList();
        var again = CareerMart.Listed(state, world, day).Select(l => CareerMart.Listing(state, world, l.Printing, l.Foil, day)!).ToList();
        Assert.NotEmpty(first);
        Assert.Equal(first.Select(l => (l.Card, string.Join(",", l.Sellers))), again.Select(l => (l.Card, string.Join(",", l.Sellers))));
        var next = CareerMart.Listed(state, world, day.AddDays(1)).Select(l => l.Printing.Key + l.Foil).ToList();
        Assert.NotEqual(first.Select(l => l.Printing.Key + l.Foil), next);
    }

    // ---------------------------------------------------------------- sealed boosters

    /// <summary>
    /// Two store sets: "def" in the rotating format (its booster 4.50 euros; the store asks $4.00), "abc" out of it (9 euros,
    /// mid era); the store sells only the format's boosters from 2026-10-14; the featured set alternates week by week.
    /// </summary>
    private static (CareerState State, List<CareerAction> Journal, CareerWorld World) BoosterMartCareer(string since = "\"standardBoostersSince\": \"2026-10-14\",")
    {
        var standard = new object[]
        {
            new { since = "2026-01-01", sets = new[] { "ABC", "DEF" } },
            new { since = "2026-10-01", sets = new[] { "DEF" } },
        };
        var boosters = new Dictionary<string, Dictionary<string, int>> { ["ABC"] = new() { [""] = 900 }, ["DEF"] = new() { [""] = 450 } };
        var content = CareerContent.Parse(ContentJson.Replace("\"challengesPerWeek\": 2", "\"challengesPerWeek\": 0")
            .Replace("\"sets\": [\"abc\"],", "\"sets\": [\"abc\", \"def\"], " + since
                + " \"shipments\": [{ \"title\": \"Found in the basement\", \"text\": \"A case of {set}.\" }],"
                + " \"mart\": { \"since\": \"2026-10-12\", \"nicknames\": [\"Nick\", \"Pat\", \"Lou\"], \"boosterListed\": { \"booster\": 1 },"
                + " \"boosterStories\": [\"From the attic.\", \"Estate sale.\", \"Closing store.\"] },")
            .Replace("\"featured\": [\"abc\"],", "\"featured\": [\"abc\", \"def\"],"));
        var sets = new[] { SetDefinition.Parse(SetJson), SetDefinition.Parse(SetJson.Replace("\"abc\"", "\"def\"").Replace("Alphabet", "Defined")) };
        var world = new CareerWorld(content, Database(), sets, name => Decks.GetValueOrDefault(name))
        {
            Mart = MartCatalogOf("mid", standard, boosters),
        };
        var state = new CareerState();
        var journal = new List<CareerAction> { new StartCareer(T0, 42, "starter") };
        CareerRules.Apply(state, journal[0], world);
        return (state, journal, world);
    }

    [Fact]
    public void TheMartCatalogKeepsTheRotatingFormatsHistoryAndBoosterPrices()
    {
        var (_, _, world) = BoosterMartCareer();
        Assert.True(world.Mart.KnowsStandard);
        Assert.True(world.Mart.InStandard("abc", new DateOnly(2026, 9, 30)));
        Assert.False(world.Mart.InStandard("abc", new DateOnly(2026, 10, 1)));
        Assert.True(world.Mart.InStandard("def", new DateOnly(2026, 10, 1)));
        // The first list also covers the days before it.
        Assert.True(world.Mart.InStandard("abc", new DateOnly(2025, 1, 1)));
        Assert.Equal(900, world.Mart.BoosterEur("abc", null));
        Assert.Null(world.Mart.BoosterEur("abc", "collector"));
        Assert.False(MartCatalogOf().KnowsStandard);
    }

    [Fact]
    public void TheStoreSellsTheRotatingFormatsBoostersAndTheWeeksShipment()
    {
        var (state, _, world) = BoosterMartCareer();
        // Before the switch day the store sells every set's boosters, at the usual price.
        var before = new DateOnly(2026, 10, 13);
        Assert.Equal(new string?[] { null }, world.BoosterKinds("abc", before));
        Assert.Equal(world.BoosterPrice(null, before), world.StoreBoosterPrice("abc", null, before));
        Assert.Empty(CareerMart.SellableBoosters(world, before));

        bool shipment = false, gone = false;
        for (int d = 2; d < 16; d++)
        {
            var day = T0.AddDays(d);
            var today = CareerRules.DayOf(day);
            Assert.NotEmpty(world.BoosterKinds("def", today));
            Assert.Equal(world.BoosterPrice(null, today), world.StoreBoosterPrice("def", null, today));
            if (world.FeaturedSet(today) == "abc")
            {
                // The week's set, out of the format: on the rack at its market base (9 euros scaled as 4.50 euros is to the store's $4.00).
                shipment = true;
                Assert.True(world.IsShipment("abc", today));
                Assert.Equal(800, world.StoreBoosterPrice("abc", null, today));
                state.Cash = 10_000;
                CareerRules.Apply(state, new BuyBooster(day, "abc", null), world);
                Assert.Equal(10_000 - 800, state.Cash);
            }
            else
            {
                gone = true;
                Assert.Empty(world.BoosterKinds("abc", today));
                Assert.Throws<CareerRuleException>(() => CareerRules.Apply(state, new BuyBooster(day, "abc", null), world));
            }
        }
        Assert.True(shipment && gone);

        // Without the switch day nothing changes.
        var (_, _, always) = BoosterMartCareer(since: "");
        Assert.NotEmpty(always.BoosterKinds("abc", new DateOnly(2026, 12, 1)));
        Assert.Empty(CareerMart.SellableBoosters(always, new DateOnly(2026, 12, 1)));
    }

    [Fact]
    public void TheMartListsOlderBoostersWithTheirSellersStories()
    {
        var (state, _, world) = BoosterMartCareer();
        var day = new DateOnly(2026, 10, 20);
        Assert.Equal(new[] { ("abc", (string?)null) }, CareerMart.SellableBoosters(world, day));
        int listed = 0;
        for (int d = 0; d < 60; d++)
        {
            var on = day.AddDays(d);
            if (CareerMart.BoosterListing(state, world, "abc", null, on) is not { } listing) continue;
            listed++;
            Assert.Equal(800, listing.BasePrice);
            Assert.InRange(listing.Sellers[0].Price, 800, 840);
            Assert.All(listing.Sellers, s => Assert.Contains(s.Story, world.Content.Mart.BoosterStories));
            Assert.Equal(Math.Min(listing.Sellers.Count, 3), listing.Sellers.Select(s => s.Story).Distinct().Count()); // each their own while they last
            Assert.Equal(listing, CareerMart.BoosterListing(state, world, "abc", null, on) with { Sellers = listing.Sellers });
            Assert.Equal(listing.Sellers, CareerMart.BoosterListing(state, world, "abc", null, on)!.Sellers);
        }
        // Chance 1 times the mid era's 0.6.
        Assert.InRange(listed, 20, 52);
        Assert.Null(CareerMart.BoosterListing(state, world, "def", null, day));
    }

    [Fact]
    public void BuyingABoosterOnTheMartAddsItSealedAndReplays()
    {
        var (state, journal, world) = BoosterMartCareer();
        var day = Enumerable.Range(2, 30).Select(d => T0.AddDays(d))
            .First(d => CareerMart.BoosterListing(state, world, "abc", null, CareerRules.DayOf(d)) is not null);
        var listing = CareerMart.BoosterListing(state, world, "abc", null, CareerRules.DayOf(day))!;
        var seller = listing.Sellers[0];
        int cash = state.Cash, sealedBefore = state.Sealed.GetValueOrDefault("abc");
        for (int i = 0; i < seller.Copies; i++)
            Do(state, journal, world, new BuyMartBooster(day.AddMinutes(i), "abc", null, seller.Index));
        Assert.Equal(cash - seller.Price * seller.Copies, state.Cash);
        Assert.Equal(sealedBefore + seller.Copies, state.Sealed["abc"]);
        Assert.Equal(0, CareerMart.CopiesLeft(state, listing, seller, CareerRules.DayOf(day)));
        Assert.Throws<CareerRuleException>(() => CareerRules.Apply(state, new BuyMartBooster(day.AddMinutes(30), "abc", null, seller.Index), world));
        Assert.Throws<CareerRuleException>(() => CareerRules.Apply(state, new BuyMartBooster(day.AddMinutes(30), "def", null, 0), world));
        Assert.Throws<CareerRuleException>(() => CareerRules.Apply(state, new BuyMartBooster(day.AddMinutes(30), "abc", null, listing.Sellers.Count), world));

        var replayed = CareerRules.Replay(journal, world);
        Assert.Equal(state.Sealed, replayed.Sealed);
        Assert.Equal(state.Cash, replayed.Cash);
        Assert.Equal(state.MartBought, replayed.MartBought);
        // The action survives the journal's JSON.
        var json = JsonSerializer.Serialize<CareerAction>(journal[^1]);
        Assert.Equal(journal[^1], JsonSerializer.Deserialize<CareerAction>(json));
    }
}
