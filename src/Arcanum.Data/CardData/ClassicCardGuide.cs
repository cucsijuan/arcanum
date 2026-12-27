// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using Arcanum.Data.Decks;
using Arcanum.Data.Localization;
using Arcanum.Engine.Cards;

namespace Arcanum.Data.CardData;

/// <summary>The classic game's cards for the deck screens: colors, mana values and types; the curve, the colors and the odds of lands.</summary>
public sealed class ClassicCardGuide : ICardGuide
{
    public static ClassicCardGuide Instance { get; } = new();

    private ClassicCardGuide() { }

    public ICardSearchLanguage Search => ClassicCardSearch.Instance;

    private static CardEntry Entry(CardListing card) => (CardEntry)card;

    // ---------------------------------------------------------------- colors

    /// <summary>The five colors, then several ("M") and none ("C").</summary>
    private static IReadOnlyList<CardColor> Colors => new CardColor[]
    {
        new("W", Loc.T("White"), "e9dfb8", "e9dfb8", DarkText: true), new("U", Loc.T("Blue"), "3f7fc4", "4f8fd4"), new("B", Loc.T("Black"), "5c5260", "9a8aa6"),
        new("R", Loc.T("Red"), "c44a30", "e0694c"), new("G", Loc.T("Green"), "3a8a4f", "4fb06a"),
        new("M", Loc.T("Multicolor"), "c79a2e", "d9ad45"), new("C", Loc.T("Colorless"), "8d8e96", "9a9ba3"),
    };

    private static CardColor Color(string id) => Colors.FirstOrDefault(c => c.Id == id) ?? Colors[^1];

    private static string ColorId(CardDefinition d) => d.ColorList.Count switch { 0 => "C", 1 => d.ColorList[0].ToUpperInvariant(), _ => "M" };

    public CardColor ColorOf(CardListing card) => Color(ColorId(Entry(card).Definition));

    // ---------------------------------------------------------------- filters, orders, piles

    private const int Top = DeckStatistics.CurveTop;

    private static string ValueLabel(int value) => value == Top ? $"{Top}+" : value.ToString(CultureInfo.InvariantCulture);

    public IReadOnlyList<CardFacet> Facets
    {
        get
        {
            var colors = Colors.Where(c => c.Id != "M").Select(c => c.Id == "C"
                ? new CardOption("C", "C", c.Name, c.Name, e => Entry(e).Record.Colors.Count == 0, c, Alone: true)
                : new CardOption(c.Id, c.Id, c.Name, Loc.T($"Color {c.Name}"), e => Entry(e).Record.Colors.Contains(c.Id), c)).ToList();
            var values = Enumerable.Range(0, Top + 1).Select(v => new CardOption(v.ToString(CultureInfo.InvariantCulture), ValueLabel(v), ValueLabel(v),
                v == Top ? Loc.T("Mana value 7 or more") : Loc.T($"Mana value {v}"), e => v == Top ? Entry(e).ManaValue >= Top : Entry(e).ManaValue == v)).ToList();
            CardOption Type(string name, CardType type) => new(type.ToString(), name, name, "", type == CardType.None ? null : e => (Entry(e).Definition.Types & type) != 0);
            var types = new[]
            {
                Type(Loc.T("Any type"), CardType.None), Type(Loc.T("Creature"), CardType.Creature), Type(Loc.T("Instant"), CardType.Instant), Type(Loc.T("Sorcery"), CardType.Sorcery),
                Type(Loc.T("Artifact"), CardType.Artifact), Type(Loc.T("Enchantment"), CardType.Enchantment), Type(Loc.T("Planeswalker"), CardType.Planeswalker),
                Type(Loc.T("Land"), CardType.Land), Type(Loc.T("Battle"), CardType.Battle),
            };
            return new CardFacet[]
            {
                new("color", Loc.T("Colors"), FacetLook.Discs, colors, All: true),
                new("value", Loc.T("Mana value"), FacetLook.Toggles, values) { InShort = ValuesInShort },
                new("type", Loc.T("Type"), FacetLook.Menu, types),
            };
        }
    }

    /// <summary>"MV 2–4", "MV 1,3,7+".</summary>
    private static string ValuesInShort(IReadOnlyList<CardOption> chosen)
    {
        var values = chosen.Select(o => int.Parse(o.Id, CultureInfo.InvariantCulture)).Order().ToList();
        bool run = values.Count > 1 && values[^1] - values[0] == values.Count - 1;
        return "MV " + (run ? $"{values[0]}–{ValueLabel(values[^1])}" : string.Join(",", values.Select(ValueLabel)));
    }

    public IReadOnlyList<CardSort> Sorts => new CardSort[]
    {
        new(Loc.T("Name"), ""), new(Loc.T("Mana value"), "order:mv"), new(Loc.T("Color"), "order:color"), new(Loc.T("Rarity"), "order:rarity dir:desc"),
        new(Loc.T("Price: lowest"), "order:eur"), new(Loc.T("Price: highest"), "order:eur dir:desc"),
    };

    public CardNumber Cost => new(Loc.T("Mana value"), c => Entry(c).ManaValue);

    public IReadOnlyList<CardGrouping> Groupings => new CardGrouping[]
    {
        new(Loc.T("Type"), TypeGroup),
        new(Loc.T("Mana value"), c => Apart(c) ?? (Entry(c!).ManaValue is var v && v >= Top
            ? new CardGroup($"{Top}+", $"{Loc.T("Mana value")} {Top}+", Top) : new CardGroup($"{v}", $"{Loc.T("Mana value")} {v}", v))),
        ByColor,
    };

    public CardGrouping ByColor => new(Loc.T("Color"),
        c => Apart(c) ?? (ColorOf(c!) is var color ? new CardGroup(color.Id, color.Name, Colors.ToList().FindIndex(x => x.Id == color.Id)) : null!));

    private static CardGroup TypeGroup(CardListing? card)
    {
        var id = DeckSummaries.Group(card is null ? null : Entry(card).Definition);
        return new CardGroup(id, GroupName(id), Array.IndexOf(DeckSummaries.GroupOrder, id));
    }

    /// <summary>The piles that cost and color don't split: lands, and cards not known.</summary>
    private static CardGroup? Apart(CardListing? card) =>
        card is null || Entry(card).Definition.Is(CardType.Land) ? TypeGroup(card) with { Order = card is null ? 100 : 99 } : null;

    /// <summary>A type group (<see cref="DeckSummaries.GroupOrder"/>) as the player reads it.</summary>
    public static string GroupName(string group) => group switch
    {
        "Creatures" => Loc.T("Creatures"), "Planeswalkers" => Loc.T("Planeswalkers"), "Instants" => Loc.T("Instants"), "Sorceries" => Loc.T("Sorceries"),
        "Artifacts" => Loc.T("Artifacts"), "Enchantments" => Loc.T("Enchantments"), "Battles" => Loc.T("Battles"), "Lands" => Loc.T("Lands"), "Other" => Loc.T("Other"),
        _ => group,
    };

    // ---------------------------------------------------------------- statistics

    private const int HandSize = 7;

    private static string Percent(double p) => (p * 100).ToString("0.0", CultureInfo.InvariantCulture) + " %";

    private static List<StatCard> Stats(IEnumerable<DeckLine> lines) => lines.Select(l => DeckSummaries.Stat(Entry(l.Card), l.Count)).ToList();

    public DeckGlance Glance(IReadOnlyList<DeckLine> deck)
    {
        var cards = Stats(deck);
        return new DeckGlance(DeckStatistics.Curve(cards).Select((bucket, i) =>
        {
            int n = bucket.Values.Sum();
            string tip = i == Top ? Loc.N(n, $"{n} card of mana value {i} or more", $"{n} cards of mana value {i} or more") : Loc.N(n, $"{n} card of mana value {i}", $"{n} cards of mana value {i}");
            return new ChartColumn(n.ToString(CultureInfo.InvariantCulture), new[] { new ColumnPart("e9c065", n) }, ValueLabel(i), tip);
        }).ToList(), Loc.T($"Average mana value {DeckStatistics.AverageManaValue(cards):0.00}"));
    }

    public IReadOnlyList<DeckPanel> Panels(DeckCount deck)
    {
        var played = Stats(deck.Played);
        var drawn = Stats(deck.Drawn);
        int size = drawn.Sum(c => c.Count), lands = drawn.Where(c => c.IsLand).Sum(c => c.Count);
        return new[] { Curve(played), ColorBalance(played), Types(played), OpeningHand(size, lands), LandDrops(size, lands, deck.First) };
    }

    private static DeckPanel Curve(List<StatCard> cards)
    {
        var curve = DeckStatistics.Curve(cards);
        var colors = Colors;
        return new ColumnsPanel(Loc.T("Mana curve"), curve.Select((bucket, v) =>
        {
            int n = bucket.Values.Sum();
            var there = colors.Where(c => bucket.GetValueOrDefault(c.Id) > 0).ToList(); // stacked by color, the first color on top
            string tip = (v == Top ? Loc.T($"Mana value {v} or more") : Loc.T($"Mana value {v}")) + ": " +
                         (n == 0 ? Loc.T("none") : string.Join(", ", there.Select(c => $"{bucket[c.Id]} {c.Name.ToLowerInvariant()}")));
            return new ChartColumn(n.ToString(CultureInfo.InvariantCulture), there.Select(c => new ColumnPart(c.Chart, bucket[c.Id])).ToList(), ValueLabel(v), tip);
        }).ToList())
        {
            Note = Loc.T($"Average {DeckStatistics.AverageManaValue(cards):0.00} · without lands"),
            Legend = colors.Where(c => curve.Any(b => b.ContainsKey(c.Id))).ToList(),
        };
    }

    private static DeckPanel ColorBalance(List<StatCard> cards)
    {
        var demand = DeckStatistics.ColorDemand(cards);
        var sources = DeckStatistics.ColorSources(cards);
        return new PairsPanel(Loc.T("Colors: what they ask for vs. what your lands make"),
            Colors.Where(c => demand.ContainsKey(c.Id) || sources.ContainsKey(c.Id)).Select(c =>
            {
                int asks = demand.GetValueOrDefault(c.Id), makes = sources.GetValueOrDefault(c.Id);
                return new AmountPair(c.Name, Loc.N(asks, $"{asks} symbol", $"{asks} symbols") + " · " + Loc.N(makes, $"{makes} source", $"{makes} sources"), c.Chart, asks, makes);
            }).ToList())
        {
            Footnote = Loc.T("Top bar: the cards' costs. Below: the lands that make that color."),
            Empty = Loc.T("No colored mana symbols or colored lands yet."),
        };
    }

    private static DeckPanel Types(List<StatCard> cards)
    {
        var types = DeckStatistics.Types(cards);
        return new BarsPanel(Loc.T("Types"), DeckSummaries.GroupOrder.Where(types.ContainsKey)
            .Select(g => new BarRow(g, GroupName(g), types[g].ToString(CultureInfo.InvariantCulture), types[g])).ToList()) { Empty = Loc.T("The deck is empty.") };
    }

    private static DeckPanel OpeningHand(int size, int lands)
    {
        const int hand = HandSize;
        var title = Loc.T("Lands in the opening hand");
        if (size < hand) return new ColumnsPanel(title, Array.Empty<ChartColumn>()) { Empty = Loc.T($"The main deck needs at least {hand} cards.") };
        double keepable = Enumerable.Range(2, 4).Sum(k => DeckStatistics.Exactly(size, lands, hand, k));
        return new ColumnsPanel(title, Enumerable.Range(0, hand + 1).Select(k =>
        {
            double odds = DeckStatistics.Exactly(size, lands, hand, k);
            return new ChartColumn((odds * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%",
                new[] { new ColumnPart(k is >= 2 and <= 5 ? "f5d98f" : k == 1 ? "5b5468" : "4a4357", odds) }, k.ToString(CultureInfo.InvariantCulture),
                Loc.N(k, $"Exactly {k} land in the opening hand: {Percent(odds)}", $"Exactly {k} lands in the opening hand: {Percent(odds)}"));
        }).ToList())
        {
            Note = Loc.T($"{Percent(keepable)} with 2–5"), NoteStands = true, Traces = true,
            Footnote = Loc.N(lands, $"{hand} cards of {size}, with {lands} land", $"{hand} cards of {size}, with {lands} lands"),
        };
    }

    private static DeckPanel LandDrops(int size, int lands, bool first) =>
        new BarsPanel(Loc.T("Land chances by turn"), size == 0 ? Array.Empty<BarRow>() : Enumerable.Range(1, 5).Select(turn =>
        {
            double p = DeckStatistics.LandDrops(size, lands, turn, first);
            return new BarRow(turn.ToString(CultureInfo.InvariantCulture), Loc.N(turn, $"{turn} land by turn {turn}", $"{turn} lands by turn {turn}"), Percent(p), p);
        }).ToList()) { Full = 1, AsksWhoIsFirst = true, Chances = true };
}
