// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using Arcanum.Data.Localization;
using Arcanum.Games.Cards;

namespace Arcanum.Games.Example;

/// <summary>A card as the deck screens list it. Every card of this game is played in full.</summary>
public sealed class LanternListing(LanternCard card) : CardListing
{
    public LanternCard Card => card;

    public override string Name => card.Name;
    public override CardInfo Info => card;
    public override bool IsSupported => true;

    public static IReadOnlyList<LanternListing> All { get; } = LanternCards.All.Select(c => new LanternListing(c)).ToList();
}

/// <summary>The words of this game in a card search: <c>t:strike cost&lt;=2 fuel&gt;1 o:draw</c>.</summary>
public sealed class LanternSearch : ICardSearchLanguage
{
    public static LanternSearch Instance { get; } = new();

    private LanternSearch() { }

    private static LanternCard Of(CardListing card) => ((LanternListing)card).Card;

    public CardTerm? Keyword(string key, string op, string raw) => key switch
    {
        "t" or "type" => CardTerm.Text(raw, c => new[] { Of(c).Kind.ToString() }),
        "o" or "text" => CardTerm.Text(raw, c => new[] { Of(c).Text }),
        _ when Numbers.TryGetValue(key, out var number) => CardTerm.Number(op, raw, number, Numbers),
        _ => null,
    };

    public CardTerm? Is(string value) => null;

    public string Help => Loc.T("  t:keeper  kind · o:\"draw a card\"  rules text · cost<=2 power>=4 guard>=3 fuel=2");

    public bool LacksData(string value) => false;

    public IReadOnlyDictionary<string, Func<CardListing, double?>> Numbers { get; } = new Dictionary<string, Func<CardListing, double?>>
    {
        ["cost"] = c => Of(c).Cost,
        ["power"] = c => Of(c).Kind == LanternKind.Charm ? null : Of(c).Power,
        ["guard"] = c => Of(c).Guard,
        ["fuel"] = c => Of(c).Fuel,
    };

    public IReadOnlyDictionary<string, Func<CardListing, IComparable>> Orders { get; } = new Dictionary<string, Func<CardListing, IComparable>>
    {
        ["cost"] = c => Of(c).Cost,
        ["power"] = c => Of(c).Power,
    };

    public IReadOnlyList<Rarity> Rarities { get; } = Array.Empty<Rarity>();
}

/// <summary>What the deck screens can filter, sort, pile and count of this game's cards.</summary>
public sealed class LanternGuide : ICardGuide
{
    public static LanternGuide Instance { get; } = new();

    private LanternGuide() { }

    private const int TopCost = 4;

    private static LanternCard Of(CardListing card) => ((LanternListing)card).Card;

    public ICardSearchLanguage Search => LanternSearch.Instance;

    /// <summary>The kinds, in their order, each with the color of its cards.</summary>
    private static IReadOnlyList<CardColor> Kinds => new CardColor[]
    {
        new("Strike", Loc.T("Strikes"), "b4482f", "e0694c"), new("Charm", Loc.T("Charms"), "3f6fa8", "4f8fd4"), new("Keeper", Loc.T("Keepers"), "b98a2c", "d9ad45", DarkText: true),
    };

    public CardColor ColorOf(CardListing card) => ColorOf(Of(card));

    public static CardColor ColorOf(LanternCard card) => Kinds[(int)card.Kind];

    public IReadOnlyList<CardFacet> Facets => new CardFacet[]
    {
        new("kind", Loc.T("Type"), FacetLook.Discs, Kinds.Select(k => new CardOption(k.Id, k.Name[..1], k.Name, k.Name, c => Of(c).Kind.ToString() == k.Id, k)).ToList()),
        new("cost", Loc.T("Cost"), FacetLook.Toggles, Enumerable.Range(0, TopCost + 1).Select(n => new CardOption($"{n}", $"{n}", $"{n}", Loc.T($"Cost {n}"), c => Of(c).Cost == n)).ToList()),
    };

    public IReadOnlyList<CardSort> Sorts => new CardSort[] { new(Loc.T("Name"), ""), new(Loc.T("Cost"), "order:cost"), new(Loc.T("Power"), "order:power dir:desc") };

    public CardNumber Cost => new(Loc.T("Cost"), c => Of(c).Cost);

    public IReadOnlyList<CardGrouping> Groupings => new CardGrouping[]
    {
        new(Loc.T("Type"), c => c is null ? Unknown : new CardGroup(ColorOf(c).Id, ColorOf(c).Name, (int)Of(c).Kind)),
        new(Loc.T("Cost"), c => c is null ? Unknown : new CardGroup($"{Of(c).Cost}", Loc.T($"Cost {Of(c).Cost}"), Of(c).Cost)),
    };

    private static CardGroup Unknown => new("Other", Loc.T("Other"), 100);

    private static IReadOnlyList<ChartColumn> Curve(IReadOnlyList<DeckLine> deck) => Enumerable.Range(0, TopCost + 1).Select(cost =>
    {
        var there = deck.Where(l => Of(l.Card).Cost == cost).ToList();
        int n = there.Sum(l => l.Count);
        return new ChartColumn($"{n}", Kinds.Select((k, i) => new ColumnPart(k.Chart, there.Where(l => (int)Of(l.Card).Kind == i).Sum(l => l.Count))).Where(p => p.Amount > 0).ToList(),
            $"{cost}", Loc.N(n, $"{n} card of cost {cost}", $"{n} cards of cost {cost}"));
    }).ToList();

    private static string Average(IReadOnlyList<DeckLine> deck, Func<LanternCard, int> number) =>
        (deck.Sum(l => l.Count) is > 0 and var n ? deck.Sum(l => l.Count * number(Of(l.Card))) / (double)n : 0).ToString("0.0", CultureInfo.InvariantCulture);

    public DeckGlance Glance(IReadOnlyList<DeckLine> deck) => new(Curve(deck), Loc.T($"Average cost {Average(deck, c => c.Cost)}"));

    public IReadOnlyList<DeckPanel> Panels(DeckCount deck) => new DeckPanel[]
    {
        new ColumnsPanel(Loc.T("Costs"), Curve(deck.Played)) { Note = Loc.T($"Average cost {Average(deck.Played, c => c.Cost)}"), Legend = Kinds },
        new BarsPanel(Loc.T("Average per card"), new[]
        {
            new BarRow("fuel", Loc.T("Fuel"), Average(deck.Played, c => c.Fuel), double.Parse(Average(deck.Played, c => c.Fuel), CultureInfo.InvariantCulture)),
            new BarRow("guard", Loc.T("Guard"), Average(deck.Played, c => c.Guard), double.Parse(Average(deck.Played, c => c.Guard), CultureInfo.InvariantCulture)),
        }) { Full = 3 },
    };
}
