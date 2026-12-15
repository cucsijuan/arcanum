// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO.Compression;
using System.Text.Json;

namespace Arcanum.Data.Career;

/// <summary>
/// The drop shop, the computer's third website: twice a month a drop goes on sale, a group of limited products (a
/// few special printings in a box, sometimes with a bonus card drawn at random) at their original prices. Each drop
/// day opens more than once (<see cref="Openings"/>, one for each part of the world); the most wanted products
/// (<see cref="DropProduct.Hot"/>) last only the first <see cref="HotMinutes"/> of each opening, the others
/// <see cref="RegularHours"/> from the first. An order arrives by mail the next day and opens like a booster.
/// Nothing here applies before <see cref="Since"/>.
/// </summary>
public sealed record DropSpec
{
    /// <summary>The first day of the shop; null: never.</summary>
    public DateOnly? Since { get; init; }

    /// <summary>The shop's name (on its logo and in the browser).</summary>
    public string Name { get; init; } = "Drops";

    /// <summary>The line under the logo.</summary>
    public string Tagline { get; init; } = "";

    /// <summary>The intro on the shop's page (paragraphs).</summary>
    public IReadOnlyList<string> Intro { get; init; } = Array.Empty<string>();

    /// <summary>Times (UTC, "HH:mm") a drop day opens, earliest first.</summary>
    public IReadOnlyList<string> Openings { get; init; } = new[] { "18:00", "23:00" };

    /// <summary>How long the most wanted products last after each opening.</summary>
    public int HotMinutes { get; init; } = 60;

    /// <summary>How long the other products are on sale from the first opening.</summary>
    public int RegularHours { get; init; } = 24;

    /// <summary>Copies of a product one player can order in a drop.</summary>
    public int Limit { get; init; } = 1;

    /// <summary>Seconds in the queue before the products show (the page's, nothing the rules check).</summary>
    public int QueueSeconds { get; init; } = 5;

    /// <summary>The shop's logo and its pack's picture (paths in the content module, PNG).</summary>
    public string? Logo { get; init; }
    public string? Pack { get; init; }

    /// <summary>The pack picture's sealed ends, as fractions of its height (top, bottom).</summary>
    public IReadOnlyList<double> PackSeals { get; init; } = new[] { 0.07, 0.06 };

    /// <summary>The mail of an order that arrived ({product} and {shop} are filled in).</summary>
    public string MailSubject { get; init; } = "Your {product} has arrived";
    public IReadOnlyList<string> Mail { get; init; } = Array.Empty<string>();
}

/// <summary>A product of a drop: its cards (as <see cref="CardKey"/>s), a bonus card drawn by weight, its price and whether it is one of the most wanted.</summary>
public sealed record DropProduct(string Id, string Name, int Price, bool Foil, bool Hot, IReadOnlyList<CardKey> Cards, IReadOnlyList<(CardKey Card, int Weight)> Bonus)
{
    /// <summary>The drop special: a product of another drop sold with this one (its id is "special:&lt;drop id&gt;/&lt;product id&gt;").</summary>
    public bool Special { get; init; }
}

/// <summary>A drop: products sold together (its id is the day the first of them was released).</summary>
public sealed record Drop(string Id, DateOnly Released, IReadOnlyList<DropProduct> Products)
{
    public DropProduct? Product(string id) => Products.FirstOrDefault(p => p.Id == id);
}

/// <summary>The drops the shop can sell and the days they are sold (the module's career/drops.json.gz, made by its tools/drop_catalog.py).</summary>
public sealed class DropCatalog
{
    public static readonly DropCatalog Empty = new(Array.Empty<Drop>(), new Dictionary<DateOnly, string>());

    /// <summary>The prefix of a drop special's product id.</summary>
    public const string SpecialPrefix = "special:";

    public IReadOnlyList<Drop> Drops { get; }

    /// <summary>The drop sold on each drop day (by id).</summary>
    public IReadOnlyDictionary<DateOnly, string> Schedule { get; }

    /// <summary>The drop special of each drop day ("&lt;drop id&gt;/&lt;product id&gt;"): one more product, from another drop.</summary>
    public IReadOnlyDictionary<DateOnly, string> Specials { get; }

    private readonly Dictionary<string, Drop> _byId;

    public DropCatalog(IReadOnlyList<Drop> drops, IReadOnlyDictionary<DateOnly, string> schedule, IReadOnlyDictionary<DateOnly, string>? specials = null)
    {
        Drops = drops;
        Schedule = schedule;
        Specials = specials ?? new Dictionary<DateOnly, string>();
        _byId = drops.ToDictionary(d => d.Id, StringComparer.Ordinal);
    }

    public Drop? Find(string id) => _byId.GetValueOrDefault(id);

    /// <summary>
    /// A product by the id an order keeps: one of the drop's own, or a drop special ("special:&lt;drop&gt;/&lt;product&gt;", sold
    /// as the special, at its own price).
    /// </summary>
    public DropProduct? Product(string drop, string product)
    {
        if (!product.StartsWith(SpecialPrefix, StringComparison.Ordinal)) return Find(drop)?.Product(product);
        var parts = product[SpecialPrefix.Length..].Split('/', 2);
        return parts.Length == 2 && Find(parts[0])?.Product(parts[1]) is { } original
            ? original with { Id = product, Hot = false, Special = true } : null;
    }

    public static DropCatalog Parse(Stream gzipped)
    {
        using var input = new GZipStream(gzipped, CompressionMode.Decompress);
        using var doc = JsonDocument.Parse(input);
        var root = doc.RootElement;
        var drops = new List<Drop>();
        foreach (var d in root.GetProperty("drops").EnumerateArray())
        {
            var products = new List<DropProduct>();
            foreach (var p in d.GetProperty("products").EnumerateArray())
            {
                var cards = p.GetProperty("cards").EnumerateArray().Select(c => CardKey.Parse(c.GetString()!)).ToList();
                var bonus = p.TryGetProperty("bonus", out var b)
                    ? b.EnumerateArray().Select(e => (CardKey.Parse(e[0].GetString()!), e[1].GetInt32())).ToList()
                    : new List<(CardKey, int)>();
                products.Add(new DropProduct(p.GetProperty("id").GetString()!, p.GetProperty("name").GetString()!, p.GetProperty("price").GetInt32(),
                    p.GetProperty("foil").GetBoolean(), p.GetProperty("hot").GetBoolean(), cards, bonus));
            }
            drops.Add(new Drop(d.GetProperty("id").GetString()!, DateOnly.ParseExact(d.GetProperty("released").GetString()!, "yyyy-MM-dd"), products));
        }
        var schedule = new Dictionary<DateOnly, string>();
        var specials = new Dictionary<DateOnly, string>();
        foreach (var s in root.GetProperty("schedule").EnumerateArray())
        {
            var day = DateOnly.ParseExact(s.GetProperty("day").GetString()!, "yyyy-MM-dd");
            schedule[day] = s.GetProperty("drop").GetString()!;
            if (s.TryGetProperty("special", out var special) && special.GetString() is { Length: > 0 } sp) specials[day] = sp;
        }
        return new DropCatalog(drops, schedule, specials);
    }
}

/// <summary>Where a product of a drop stands at a time.</summary>
public enum DropStatus
{
    /// <summary>The drop day's first opening hasn't come yet.</summary>
    Upcoming,
    /// <summary>On sale.</summary>
    Open,
    /// <summary>A most wanted product between openings: it comes back at the next one.</summary>
    Restocking,
    /// <summary>Gone for good.</summary>
    SoldOut,
}

/// <summary>An order from the drop shop: what, from which drop (its day) and when it was bought; it arrives the day after.</summary>
public sealed class DropOrder
{
    public int Id { get; set; }
    public DateOnly Day { get; set; }
    public string Drop { get; set; } = "";
    public string Product { get; set; } = "";
    public DateOnly Bought { get; set; }
    public bool Opened { get; set; }
}

/// <summary>The drop shop's calendar and sales (see <see cref="DropSpec"/>).</summary>
public static class CareerDrops
{
    /// <summary>Whether the shop is open on a day (its first day has come and the module has drops).</summary>
    public static bool Open(CareerWorld world, DateOnly day) =>
        world.Content.Drops.Since is { } since && day >= since && world.Drops.Drops.Count > 0;

    /// <summary>The drop sold on a day, or null when the day isn't a drop day: the season's choice, else the catalog's schedule.</summary>
    public static Drop? DropOn(CareerWorld world, DateOnly day)
    {
        if (!Open(world, day)) return null;
        string? id = world.Season.DropOn(day) is { } chosen ? chosen : world.Drops.Schedule.GetValueOrDefault(day);
        if (string.IsNullOrEmpty(id) || world.Drops.Find(id) is not { } drop) return null;
        // The day's drop special comes last (not when it is one of the drop's own products).
        return world.Drops.Specials.GetValueOrDefault(day) is { } special && !special.StartsWith(drop.Id + "/", StringComparison.Ordinal)
               && world.Drops.Product(drop.Id, DropCatalog.SpecialPrefix + special) is { } extra
            ? drop with { Products = drop.Products.Append(extra).ToList() }
            : drop;
    }

    /// <summary>The times a drop day opens (UTC).</summary>
    public static IReadOnlyList<DateTime> Openings(CareerWorld world, DateOnly day) =>
        world.Content.Drops.Openings.Select(t => day.ToDateTime(TimeOnly.ParseExact(t, "HH:mm"), DateTimeKind.Utc)).OrderBy(t => t).ToList();

    /// <summary>When a drop day's sale ends (its other products' last moment).</summary>
    public static DateTime Closes(CareerWorld world, DateOnly day) => Openings(world, day)[0].AddHours(world.Content.Drops.RegularHours);

    /// <summary>
    /// The drop on sale at a time (its day: a drop's sale runs past midnight), else the next one to come within a
    /// year (null: none scheduled).
    /// </summary>
    public static (DateOnly Day, Drop Drop)? Current(CareerWorld world, DateTime utc)
    {
        var today = CareerRules.DayOf(utc);
        for (var day = today.AddDays(-(world.Content.Drops.RegularHours / 24 + 1)); day <= today.AddDays(366); day = day.AddDays(1))
            if (DropOn(world, day) is { } drop && (day > today || Closes(world, day) > utc)) return (day, drop);
        return null;
    }

    /// <summary>Where a product of the drop of <paramref name="day"/> stands at a time.</summary>
    public static DropStatus Status(CareerWorld world, DateOnly day, DropProduct product, DateTime utc)
    {
        var openings = Openings(world, day);
        if (utc < openings[0]) return DropStatus.Upcoming;
        if (utc >= Closes(world, day)) return DropStatus.SoldOut;
        if (!product.Hot) return DropStatus.Open;
        var hot = TimeSpan.FromMinutes(world.Content.Drops.HotMinutes);
        if (openings.Any(o => utc >= o && utc < o + hot)) return DropStatus.Open;
        return openings.Any(o => o > utc) ? DropStatus.Restocking : DropStatus.SoldOut;
    }

    /// <summary>
    /// How much of a product's stock is left at a time, from 1 to 0 (what the page shows): a most wanted product
    /// sells out over its hour (most of it in the first minutes), the others over their hours.
    /// </summary>
    public static double StockLeft(CareerWorld world, DateOnly day, DropProduct product, DateTime utc)
    {
        if (Status(world, day, product, utc) != DropStatus.Open) return Status(world, day, product, utc) == DropStatus.Upcoming ? 1 : 0;
        var openings = Openings(world, day);
        double done;
        if (product.Hot)
        {
            var since = openings.Last(o => o <= utc);
            done = (utc - since).TotalMinutes / world.Content.Drops.HotMinutes;
        }
        else done = (utc - openings[0]).TotalHours / world.Content.Drops.RegularHours;
        return Math.Clamp(1 - Math.Sqrt(Math.Clamp(done, 0, 1)), 0, 1);
    }

    /// <summary>Copies of a product of a drop day the player ordered.</summary>
    public static int Ordered(CareerState state, DateOnly day, string product) =>
        state.DropOrders.Count(o => o.Day == day && o.Product == product);

    /// <summary>Orders that have arrived (the day after they were bought) and aren't opened yet.</summary>
    public static IEnumerable<DropOrder> Arrived(CareerState state, DateOnly today) =>
        state.DropOrders.Where(o => !o.Opened && o.Bought < today);

    /// <summary>Orders on their way.</summary>
    public static IEnumerable<DropOrder> OnTheWay(CareerState state, DateOnly today) =>
        state.DropOrders.Where(o => !o.Opened && o.Bought >= today);
}
