// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Arcanum.Data.Career;
using Arcanum.Data.Limited;

namespace Arcanum.Data.Tests;

/// <summary>The drop shop: its catalog, its calendar and openings, ordering, opening orders and the season's changes.</summary>
public partial class CareerTests
{
    private static readonly DateOnly DropDay = new(2026, 10, 20);
    private static readonly DateOnly NextDropDay = new(2026, 10, 24);

    /// <summary>
    /// The drop catalog in a gzipped file: a hot product (two foil printings and a bonus card drawn by weight) and a plain
    /// one (card 3 twice) on the first drop day, another drop with one product on the second.
    /// </summary>
    private static DropCatalog DropCatalogOf()
    {
        var json = JsonSerializer.Serialize(new
        {
            drops = new object[]
            {
                new
                {
                    id = "2019-12-03", released = "2019-12-03",
                    products = new object[]
                    {
                        new { id = "hot-one", name = "Hot One", price = 3999, foil = true, hot = true,
                            cards = new[] { "Card 16|ABC|16|F", "Card 18|ABC|18|F" },
                            bonus = new object[] { new object[] { "Card 1|ABC|1|F", 1 }, new object[] { "Card 2|ABC|2|F", 3 } } },
                        new { id = "plain", name = "Plain", price = 2999, foil = false, hot = false,
                            cards = new[] { "Card 3|ABC|3", "Card 3|ABC|3", "Card 4|ABC|4" }, bonus = Array.Empty<object>() },
                    },
                },
                new
                {
                    id = "2020-01-07", released = "2020-01-07",
                    products = new object[]
                    {
                        new { id = "other", name = "Other", price = 1500, foil = false, hot = false, cards = new[] { "Card 5|ABC|5" }, bonus = Array.Empty<object>() },
                    },
                },
            },
            schedule = new object[]
            {
                new { day = DropDay.ToString("yyyy-MM-dd"), drop = "2019-12-03", special = "2020-01-07/other" },
                new { day = NextDropDay.ToString("yyyy-MM-dd"), drop = "2020-01-07" },
            },
        });
        var bytes = new MemoryStream();
        using (var gzip = new GZipStream(bytes, CompressionLevel.Fastest, leaveOpen: true)) gzip.Write(Encoding.UTF8.GetBytes(json));
        bytes.Position = 0;
        return DropCatalog.Parse(bytes);
    }

    /// <summary>A career started at T0 in a world whose drop shop opens on the first drop day (the starter has cash for the drops).</summary>
    private static (CareerState State, List<CareerAction> Journal, CareerWorld World) DropCareer(string? season = null)
    {
        var json = ContentJson
            .Replace("\"challengesPerWeek\": 2", "\"challengesPerWeek\": 0")
            .Replace("\"starter\": { \"cash\": 1000,", "\"starter\": { \"cash\": 10000,")
            .Replace("\"sets\": [\"abc\"],", "\"sets\": [\"abc\"], \"drops\": { \"since\": \"" + DropDay.ToString("yyyy-MM-dd")
                + "\", \"name\": \"Drops\", \"openings\": [\"18:00\", \"23:00\"], \"hotMinutes\": 60, \"regularHours\": 24, \"limit\": 1 },");
        var world = new CareerWorld(CareerContent.Parse(json), Database(), new[] { SetDefinition.Parse(SetJson) }, name => Decks.GetValueOrDefault(name),
            season: season is null ? null : CareerSeason.Parse(season)) { Drops = DropCatalogOf() };
        var state = new CareerState();
        var journal = new List<CareerAction> { new StartCareer(T0, 42, "starter") };
        CareerRules.Apply(state, journal[0], world);
        return (state, journal, world);
    }

    private static DateTime At(DateOnly day, string time) => day.ToDateTime(TimeOnly.ParseExact(time, "HH:mm"), DateTimeKind.Utc);

    [Fact]
    public void TheDropCatalogReadsItsProductsAndSchedule()
    {
        var catalog = DropCatalogOf();
        Assert.Equal("2019-12-03", catalog.Schedule[DropDay]);
        Assert.Equal("2020-01-07", catalog.Schedule[NextDropDay]);
        var drop = catalog.Find("2019-12-03")!;
        Assert.Equal(new DateOnly(2019, 12, 3), drop.Released);
        Assert.Equal(new[] { "hot-one", "plain" }, drop.Products.Select(p => p.Id));
        var hot = drop.Product("hot-one")!;
        Assert.Equal(("Hot One", 3999, true, true), (hot.Name, hot.Price, hot.Foil, hot.Hot));
        Assert.Equal(CardKey.Parse("Card 16|ABC|16|F"), hot.Cards[0]);
        Assert.True(hot.Cards[0].Foil);
        Assert.Equal(new[] { 1, 3 }, hot.Bonus.Select(b => b.Weight));
        Assert.Equal(CardKey.Parse("Card 2|ABC|2|F"), hot.Bonus[1].Card);
        var plain = drop.Product("plain")!;
        Assert.Equal(("Plain", 2999, false, false), (plain.Name, plain.Price, plain.Foil, plain.Hot));
        Assert.Equal(3, plain.Cards.Count);
        Assert.Empty(plain.Bonus);
    }

    [Fact]
    public void ADropIsSoldOnItsScheduledDayOnly()
    {
        var (_, _, world) = DropCareer();
        Assert.Equal("2019-12-03", CareerDrops.DropOn(world, DropDay)?.Id);
        Assert.Null(CareerDrops.DropOn(world, DropDay.AddDays(1)));
        Assert.Null(CareerDrops.DropOn(world, DropDay.AddDays(-1)));
    }

    [Fact]
    public void TheHotProductsOpenInTheirHourAndTheOthersForADay()
    {
        var (_, _, world) = DropCareer();
        var drop = CareerDrops.DropOn(world, DropDay)!;
        var hot = drop.Product("hot-one")!;
        var plain = drop.Product("plain")!;
        Assert.Equal(DropStatus.Upcoming, CareerDrops.Status(world, DropDay, hot, At(DropDay, "17:59")));
        Assert.Equal(DropStatus.Upcoming, CareerDrops.Status(world, DropDay, plain, At(DropDay, "17:59")));
        foreach (var time in new[] { "18:00", "18:59", "23:00" })
            Assert.Equal(DropStatus.Open, CareerDrops.Status(world, DropDay, hot, At(DropDay, time)));
        foreach (var time in new[] { "19:00", "22:59" })
            Assert.Equal(DropStatus.Restocking, CareerDrops.Status(world, DropDay, hot, At(DropDay, time)));
        Assert.Equal(DropStatus.SoldOut, CareerDrops.Status(world, DropDay, hot, At(DropDay.AddDays(1), "00:00")));
        Assert.Equal(DropStatus.Open, CareerDrops.Status(world, DropDay, plain, At(DropDay, "18:00")));
        Assert.Equal(DropStatus.Open, CareerDrops.Status(world, DropDay, plain, At(DropDay.AddDays(1), "17:59")));
        Assert.Equal(DropStatus.SoldOut, CareerDrops.Status(world, DropDay, plain, At(DropDay.AddDays(1), "18:00")));
    }

    [Fact]
    public void StockLeftRunsDownWhileOpenAndIsEmptyWhenSoldOut()
    {
        var (_, _, world) = DropCareer();
        var drop = CareerDrops.DropOn(world, DropDay)!;
        var hot = drop.Product("hot-one")!;
        var plain = drop.Product("plain")!;
        Assert.Equal(1, CareerDrops.StockLeft(world, DropDay, hot, At(DropDay, "17:59")));
        Assert.Equal(1, CareerDrops.StockLeft(world, DropDay, plain, At(DropDay, "17:59")));
        double last = 1;
        foreach (var time in new[] { "18:01", "18:10", "18:30", "18:59" })
        {
            double left = CareerDrops.StockLeft(world, DropDay, hot, At(DropDay, time));
            Assert.True(left > 0 && left < last, $"hot at {time}: {left}");
            last = left;
        }
        last = 1;
        foreach (var time in new[] { "18:01", "23:00", "23:30" })
        {
            double left = CareerDrops.StockLeft(world, DropDay, plain, At(DropDay, time));
            Assert.True(left > 0 && left < last, $"plain at {time}: {left}");
            last = left;
        }
        Assert.Equal(0, CareerDrops.StockLeft(world, DropDay, hot, At(DropDay.AddDays(1), "00:00")));
        Assert.Equal(0, CareerDrops.StockLeft(world, DropDay, plain, At(DropDay.AddDays(1), "18:00")));
    }

    [Fact]
    public void TheDropSpecialIsSoldWithTheDayDropForADayAndOpensAsItsOwnProduct()
    {
        var (state, journal, world) = DropCareer();
        var drop = CareerDrops.DropOn(world, DropDay)!;
        var special = Assert.Single(drop.Products, p => p.Special);
        Assert.Equal(("special:2020-01-07/other", "Other", 1500, false), (special.Id, special.Name, special.Price, special.Hot));
        Assert.Equal(DropStatus.Open, CareerDrops.Status(world, DropDay, special, At(DropDay, "20:00"))); // not a most wanted one
        Assert.DoesNotContain(CareerDrops.DropOn(world, NextDropDay)!.Products, p => p.Special); // that day has none
        int cash = state.Cash;
        Do(state, journal, world, new BuyDrop(At(DropDay, "20:00"), DropDay, special.Id));
        Assert.Equal(cash - 1500, state.Cash);
        Do(state, journal, world, new OpenDrop(At(DropDay.AddDays(1), "10:00"), 1));
        Assert.Equal(1, state.Owned(CardKey.Parse("Card 5|ABC|5")));
    }

    [Fact]
    public void BuyingAProductTakesItsPriceAndOneCopyPerDrop()
    {
        var (state, journal, world) = DropCareer();
        int cash = state.Cash;
        Do(state, journal, world, new BuyDrop(At(DropDay, "18:10"), DropDay, "hot-one"));
        Assert.Equal(cash - 3999, state.Cash);
        var order = Assert.Single(state.DropOrders);
        Assert.Equal((DropDay, DropDay, "hot-one"), (order.Day, order.Bought, order.Product));
        int orders = state.DropOrders.Count;
        var refused = Assert.Throws<CareerRuleException>(() => Do(state, journal, world, new BuyDrop(At(DropDay, "18:20"), DropDay, "hot-one")));
        Assert.Contains("at most", refused.Message);
        Assert.Equal(cash - 3999, state.Cash);
        Assert.Equal(orders, state.DropOrders.Count);
    }

    [Fact]
    public void BuyingIsRefusedBeforeSaleWhileRestockingForUnknownProductsAndOnDaysWithoutADrop()
    {
        var (state, journal, world) = DropCareer();
        var upcoming = Assert.Throws<CareerRuleException>(() => Do(state, journal, world, new BuyDrop(At(DropDay, "17:00"), DropDay, "hot-one")));
        Assert.Contains("isn't on sale yet", upcoming.Message);
        Assert.Throws<CareerRuleException>(() => Do(state, journal, world, new BuyDrop(At(DropDay, "17:30"), DropDay, "nothing")));
        var restocking = Assert.Throws<CareerRuleException>(() => Do(state, journal, world, new BuyDrop(At(DropDay, "19:30"), DropDay, "hot-one")));
        Assert.Contains("until the next opening", restocking.Message);
        Assert.Throws<CareerRuleException>(() => Do(state, journal, world, new BuyDrop(At(DropDay.AddDays(1), "12:00"), DropDay.AddDays(1), "hot-one")));
        Assert.Empty(state.DropOrders);
    }

    [Fact]
    public void APlainProductOrderedAfterMidnightIsStillOnSaleAndDatedToItsDrop()
    {
        var (state, journal, world) = DropCareer();
        int cash = state.Cash;
        Do(state, journal, world, new BuyDrop(At(DropDay.AddDays(1), "10:00"), DropDay, "plain"));
        Assert.Equal(cash - 2999, state.Cash);
        var order = Assert.Single(state.DropOrders);
        Assert.Equal(DropDay, order.Day);
        Assert.Equal(DropDay.AddDays(1), order.Bought);
    }

    [Fact]
    public void AnOrderOpensTheDayAfterItIsBoughtWithAllItsCardsAndOneBonusCard()
    {
        var (state, journal, world) = DropCareer();
        Do(state, journal, world, new BuyDrop(At(DropDay, "18:10"), DropDay, "hot-one"));
        Do(state, journal, world, new BuyDrop(At(DropDay, "18:30"), DropDay, "plain"));
        var notYet = Assert.Throws<CareerRuleException>(() => Do(state, journal, world, new OpenDrop(At(DropDay, "18:40"), 1)));
        Assert.Contains("hasn't arrived", notYet.Message);

        var bonuses = new[] { "Card 1|ABC|1|F", "Card 2|ABC|2|F" }.Select(CardKey.Parse).ToList();
        int size = state.CollectionSize;
        int bonusesBefore = bonuses.Sum(c => state.Owned(c));
        int foilsBefore = state.Owned(CardKey.Parse("Card 16|ABC|16|F")) + state.Owned(CardKey.Parse("Card 18|ABC|18|F"));
        var hot = Do(state, journal, world, new OpenDrop(At(DropDay.AddDays(1), "10:00"), 1));
        Assert.Equal(3, hot.Cards.Count);
        Assert.Equal(size + 3, state.CollectionSize);
        Assert.Equal(bonusesBefore + 1, bonuses.Sum(c => state.Owned(c)));
        Assert.Equal(foilsBefore + 2, state.Owned(CardKey.Parse("Card 16|ABC|16|F")) + state.Owned(CardKey.Parse("Card 18|ABC|18|F")));

        int threes = state.Owned(CardKey.Parse("Card 3|ABC|3"));
        size = state.CollectionSize;
        var plain = Do(state, journal, world, new OpenDrop(At(DropDay.AddDays(1), "10:05"), 2));
        Assert.Equal(3, plain.Cards.Count);
        Assert.Equal(threes + 2, state.Owned(CardKey.Parse("Card 3|ABC|3")));
        Assert.Equal(size + 3, state.CollectionSize);
        Assert.All(state.DropOrders, o => Assert.True(o.Opened));

        var again = Assert.Throws<CareerRuleException>(() => Do(state, journal, world, new OpenDrop(At(DropDay.AddDays(1), "10:10"), 1)));
        Assert.Contains("already open", again.Message);
    }

    [Fact]
    public void TheBonusCardIsTheSameWhenTheJournalIsReplayed()
    {
        var (state, journal, world) = DropCareer();
        Do(state, journal, world, new BuyDrop(At(DropDay, "18:10"), DropDay, "hot-one"));
        Do(state, journal, world, new OpenDrop(At(DropDay.AddDays(1), "10:00"), 1));
        var replayed = CareerRules.Replay(journal, world);
        Assert.Equal(state.Collection, replayed.Collection);
        Assert.Equal(state.CollectionSize, replayed.CollectionSize);
    }

    [Fact]
    public void ASeasonChangeMovesADropToAnotherDayOrCancelsIt()
    {
        var (_, _, moved) = DropCareer($$"""{ "schemaVersion": 1, "changes": [ { "from": "{{DropDay:yyyy-MM-dd}}", "drop": "2020-01-07" } ] }""");
        Assert.Equal("2020-01-07", CareerDrops.DropOn(moved, DropDay)?.Id);
        Assert.Equal("other", CareerDrops.DropOn(moved, DropDay)!.Products[0].Id);
        var (_, _, cancelled) = DropCareer($$"""{ "schemaVersion": 1, "changes": [ { "from": "{{DropDay:yyyy-MM-dd}}", "drop": "" } ] }""");
        Assert.Null(CareerDrops.DropOn(cancelled, DropDay));
    }

    [Fact]
    public void CurrentIsTheDropOnSaleOrTheNextOne()
    {
        var (_, _, world) = DropCareer();
        var onSale = CareerDrops.Current(world, At(DropDay, "12:00"));
        Assert.NotNull(onSale);
        Assert.Equal((DropDay, "2019-12-03"), (onSale.Value.Day, onSale.Value.Drop.Id));
        var next = CareerDrops.Current(world, At(DropDay.AddDays(1), "20:00"));
        Assert.NotNull(next);
        Assert.Equal((NextDropDay, "2020-01-07"), (next.Value.Day, next.Value.Drop.Id));
    }
}
