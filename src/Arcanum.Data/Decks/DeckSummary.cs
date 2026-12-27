// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.RegularExpressions;
using Arcanum.Data.CardData;
using Arcanum.Data.Formats;
using Arcanum.Engine.Cards;

namespace Arcanum.Data.Decks;

/// <summary>
/// What the deck picker shows of a deck: its kind, its set (a ready-made deck's product set, else the one
/// set its cards come from; null when they mix sets), its
/// colors, size, price, the card(s) whose art stands for it and the formats it is legal in (by format id).
/// </summary>
public sealed record DeckSummary(
    string Kind,
    string? Set,
    IReadOnlyList<string> Colors,
    int Cards,
    double? Price,
    IReadOnlyList<string> Covers,
    IReadOnlyList<string> LegalFormats);

/// <summary>Builds <see cref="DeckSummary"/> values.</summary>
public static partial class DeckSummaries
{
    /// <summary>The kind of a deck of the player's own.</summary>
    public const string Yours = "Yours";

    /// <summary>
    /// Describes a deck. <paramref name="fileName"/> (a ready-made deck's file name, without extension) gives its kind
    /// when it has no commander: words such as "starter", "welcome" or "theme" in it, or a set code and two or three color
    /// letters ("abc-rg") for a set's archetype deck; null for a deck of the player's.
    /// </summary>
    public static DeckSummary Describe(DeckList deck, string? fileName, CardDatabase cards, IEnumerable<FormatRules> formats)
    {
        var lines = deck.Commander.Concat(deck.Main).ToList();
        var known = lines.Select(e => (Line: e, Card: cards.Find(e.Name))).Where(x => x.Card is not null).ToList();

        // Colors: the commanders' color identity, else the colors of the spells.
        var colors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (deck.Commander.Count > 0)
            foreach (var c in deck.Commander.Select(e => cards.Find(e.Name)).OfType<CardEntry>()) colors.UnionWith(c.Record.ColorIdentity);
        else
            foreach (var (_, card) in known.Where(x => !x.Card!.Definition.Is(CardType.Land))) colors.UnionWith(card!.Definition.ColorList);
        var ordered = DeckStatistics.ColorOrder.Where(colors.Contains).ToList();

        // The set: a ready-made deck's product set (its file name starts with the code of a set its cards are printed
        // from, as a commander deck of reprints is), else every card naming the same printing set (basic lands without
        // one don't count).
        var sets = lines.Where(e => e.Set is not null).Select(e => e.Set!.ToLowerInvariant()).Distinct().ToList();
        var prefix = fileName?.Split('-', '_', ' ')[0].ToLowerInvariant();
        string? set = prefix is not null && sets.Contains(prefix) ? prefix
            : sets.Count == 1 && lines.All(e => e.Set is not null || cards.Find(e.Name)?.IsBasic == true) ? sets[0] : null;

        double total = 0;
        bool anyPrice = false;
        foreach (var (line, card) in known)
            if (CardFilter.CheapestPrice(card!, euros: true) is { } price) { total += price * line.Count; anyPrice = true; }

        return new DeckSummary(
            KindOf(deck, fileName, formats),
            set,
            ordered,
            deck.Commander.Sum(e => e.Count) + deck.Main.Sum(e => e.Count),
            anyPrice ? Math.Round(total, 2) : null,
            Covers(deck, cards),
            formats.Where(f => DeckValidator.Validate(deck, f, cards).All(i => i.Severity != IssueSeverity.Error)).Select(f => f.Id).ToList());
    }

    /// <summary>The cards whose art stands for the deck: its chosen cover, else its commanders, else its most expensive spell.</summary>
    public static IReadOnlyList<string> Covers(DeckList deck, CardDatabase cards)
    {
        if (deck.Cover is { } cover && cards.Find(cover) is { } chosen) return new[] { chosen.Name };
        if (deck.Commander.Count > 0) return deck.Commander.Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToList();
        var spells = deck.Main.Select(e => cards.Find(e.Name)).OfType<CardEntry>().Where(c => !c.Definition.Is(CardType.Land)).ToList();
        var pick = spells.OrderByDescending(c => CardFilter.CheapestPrice(c, euros: true) ?? -1).FirstOrDefault()
                   ?? deck.Main.Select(e => cards.Find(e.Name)).OfType<CardEntry>().FirstOrDefault();
        return pick is null ? Array.Empty<string>() : new[] { pick.Name };
    }

    /// <summary>The type groups a deck is shown in, in their order.</summary>
    public static readonly string[] GroupOrder = { "Creatures", "Planeswalkers", "Instants", "Sorceries", "Artifacts", "Enchantments", "Battles", "Lands", "Other", "Unknown" };

    /// <summary>The type group a card is shown in (a land creature with the lands, an artifact creature with the creatures).</summary>
    public static string Group(CardDefinition? d) => d switch
    {
        null => "Unknown",
        _ when d.Is(CardType.Land) => "Lands",
        _ when d.Is(CardType.Creature) => "Creatures",
        _ when d.Is(CardType.Planeswalker) => "Planeswalkers",
        _ when d.Is(CardType.Instant) => "Instants",
        _ when d.Is(CardType.Sorcery) => "Sorceries",
        _ when d.Is(CardType.Artifact) => "Artifacts",
        _ when d.Is(CardType.Enchantment) => "Enchantments",
        _ when d.Is(CardType.Battle) => "Battles",
        _ => "Other",
    };

    /// <summary>
    /// The deck lines as the statistics see them (cards the pool doesn't know are left out): the colored symbols of the
    /// front face's cost (a hybrid or Phyrexian symbol counts for each of its colors) and the colors of mana a land makes.
    /// </summary>
    public static List<StatCard> StatCards(IEnumerable<DeckEntry> lines, CardDatabase cards)
    {
        var result = new List<StatCard>();
        foreach (var line in lines)
            if (cards.Find(line.Name) is { } card) result.Add(Stat(card, line.Count));
        return result;
    }

    /// <summary>Copies of a card as the statistics see them (<see cref="StatCards"/>).</summary>
    public static StatCard Stat(CardEntry card, int count)
    {
        var d = card.Definition;
        var pips = new Dictionary<string, int>();
        var cost = card.Record.ManaCost is { Length: > 0 } own ? own : card.Record.Faces.FirstOrDefault()?.ManaCost ?? "";
        int split = cost.IndexOf(" // ", StringComparison.Ordinal);
        if (split >= 0) cost = cost[..split];
        foreach (Match symbol in Symbol().Matches(cost))
        foreach (var color in DeckStatistics.ColorOrder.Where(c => symbol.Groups[1].Value.Contains(c, StringComparison.OrdinalIgnoreCase)).Distinct())
            pips[color] = pips.GetValueOrDefault(color) + 1;
        bool land = d.Is(CardType.Land);
        var produces = land ? card.Record.ProducedMana.Select(m => m.ToUpperInvariant()).ToList() : new List<string>();
        return new StatCard(count, card.ManaValue, land, d.ColorList.Select(c => c.ToUpperInvariant()).ToList(), pips, produces, Group(d));
    }

    [GeneratedRegex(@"\{([^}]*)\}")]
    private static partial Regex Symbol();

    private static string KindOf(DeckList deck, string? fileName, IEnumerable<FormatRules> formats)
    {
        if (fileName is null) return Yours;
        if (deck.Commander.Count > 0)
        {
            // The game's own commander format, or another one whose decks are of this size (shown by its name).
            int size = deck.Commander.Sum(e => e.Count) + deck.Main.Sum(e => e.Count);
            var led = formats.Where(f => f.Commander && f.Mode is null).ToList();
            int fits = led.FindIndex(f => f.MinDeckSize <= size && size <= (f.MaxDeckSize ?? int.MaxValue));
            return fits > 0 ? led[fits].Name : "Commander";
        }
        var words = fileName.ToLowerInvariant().Split('-', '_', ' ');
        if (words.Contains("starter")) return "Starter";
        if (words.Contains("welcome")) return "Welcome";
        if (words.Contains("theme")) return "Theme";
        if (words.Contains("jumpstart")) return "Jumpstart";
        if (words.Contains("battle")) return "Battle Pack";
        return Archetype().IsMatch(fileName) ? "Archetype" : "Constructed";
    }

    [GeneratedRegex("^[a-z0-9]+-[wubrg]{2,3}$", RegexOptions.IgnoreCase)]
    private static partial Regex Archetype();
}
