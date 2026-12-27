// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.RegularExpressions;

namespace Arcanum.Data.CardData;

/// <summary>
/// The classic game's own search terms: colors, types, rules text, costs and numbers (<c>c&gt;=uw</c>, <c>t:goblin</c>,
/// <c>o:"draw a card"</c>, <c>mv&lt;=3</c>, <c>is:commander</c>...).
/// </summary>
public sealed class ClassicCardSearch : ICardSearchLanguage
{
    public static ClassicCardSearch Instance { get; } = new();

    private ClassicCardSearch() { }

    /// <summary>The card behind a listing: this language searches the classic game's cards alone.</summary>
    private static CardEntry Entry(CardListing card) => (CardEntry)card;

    private static CardRecord Record(CardListing card) => Entry(card).Record;

    public IReadOnlyList<Rarity> Rarities { get; } = new Rarity[]
    {
        new("common", "c"), new("uncommon", "u", Color: "c9d3e0"), new("rare", "r", Color: "f5d98f"), new("mythic", "m", Color: "ffa66b"), new("special", "s", Ranked: false), new("bonus", "b", Ranked: false),
    };

    public IReadOnlyDictionary<string, Func<CardListing, double?>> Numbers { get; } = new Dictionary<string, Func<CardListing, double?>>
    {
        ["pow"] = c => Stat(Record(c).Power), ["power"] = c => Stat(Record(c).Power),
        ["tou"] = c => Stat(Record(c).Toughness), ["toughness"] = c => Stat(Record(c).Toughness),
        ["loy"] = c => Stat(Record(c).Loyalty), ["loyalty"] = c => Stat(Record(c).Loyalty),
        ["mv"] = c => Entry(c).ManaValue, ["cmc"] = c => Entry(c).ManaValue, ["manavalue"] = c => Entry(c).ManaValue,
    };

    public IReadOnlyDictionary<string, Func<CardListing, IComparable>> Orders { get; } = new Dictionary<string, Func<CardListing, IComparable>>
    {
        ["cmc"] = c => Entry(c).ManaValue,
        ["mv"] = c => Entry(c).ManaValue,
        ["power"] = c => int.TryParse(Record(c).Power, out int p) ? p : -1,
        ["toughness"] = c => int.TryParse(Record(c).Toughness, out int t) ? t : -1,
        ["color"] = c => Record(c).Colors is var colors && colors.Count == 0 ? 6 : colors.Count > 1 ? 5 : "WUBRG".IndexOf(char.ToUpperInvariant(colors[0][0])),
    };

    public bool LacksData(string value) => CuratedValues.Contains(value);

    private CardTerm Number(string op, string value, Func<CardListing, double?> number) => CardTerm.Number(op, value, number, Numbers);

    public CardTerm? Keyword(string key, string op, string raw)
    {
        string value = CardTerm.Unquote(raw);
        string lower = value.ToLowerInvariant();
        switch (key)
        {
            case "c" or "color" or "colour":
                return ColorTerm(op, lower, c => ColorsOf(Record(c.Card)), identity: false);
            case "id" or "identity" or "ci" or "commander" or "cmd":
                return ColorTerm(op, lower, c => Record(c.Card).ColorIdentity.Select(x => char.ToUpperInvariant(x[0])).ToHashSet(), identity: true);

            case "t" or "type":
                return CardTerm.Text(raw, c => TypeLines(Record(c)));
            case "o" or "oracle" or "fo" or "fulloracle":
                return CardTerm.Text(raw, c => OracleTexts(Entry(c)), nameStandsFor: true);
            case "kw" or "keyword":
                return CardTerm.Is(c => Record(c.Card).Keywords.Any(k => k.Equals(value, StringComparison.OrdinalIgnoreCase)
                                                                   || k.StartsWith(value + " ", StringComparison.OrdinalIgnoreCase)));

            case "m" or "mana":
                return ManaTerm(op, value);
            case "mv" or "cmc" or "manavalue":
                if (lower is "even" or "odd") return CardTerm.Is(c => Entry(c.Card).ManaValue % 2 == (lower == "even" ? 0 : 1));
                return Number(op, value, c => Entry(c).ManaValue);
            case "devotion":
                return DevotionTerm(op, value);
            case "produces":
                return ColorTerm(op, lower, c => Record(c.Card).ProducedMana.Select(x => char.ToUpperInvariant(x[0])).ToHashSet(), identity: false, producing: true);

            case "pow" or "power":
                return Number(op, value, c => Stat(Record(c).Power ?? Record(c).Faces.FirstOrDefault(f => f.Power is not null)?.Power));
            case "tou" or "toughness":
                return Number(op, value, c => Stat(Record(c).Toughness ?? Record(c).Faces.FirstOrDefault(f => f.Toughness is not null)?.Toughness));
            case "pt" or "powtou":
                return Number(op, value, c => Stat(Record(c).Power ?? Record(c).Faces.FirstOrDefault(f => f.Power is not null)?.Power) is { } p
                                                  && Stat(Record(c).Toughness ?? Record(c).Faces.FirstOrDefault(f => f.Toughness is not null)?.Toughness) is { } t ? p + t : null);
            case "loy" or "loyalty":
                return Number(op, value, c => Stat(Record(c).Loyalty ?? Record(c).Faces.FirstOrDefault(f => f.Loyalty is not null)?.Loyalty));

            case "has":
                return lower switch
                {
                    "indicator" => CardTerm.Is(c => Record(c.Card).Faces.Any(f => f.ManaCost.Length == 0 && f.Colors.Count > 0) && Record(c.Card).Faces.Count > 1),
                    _ => throw new SearchTermException($"the game has no data for has:{lower}."),
                };
        }
        return null;
    }

    /// <summary>A power, toughness or loyalty as a number: "*" counts as 0, "1+*" as 1.</summary>
    private static int? Stat(string? text)
    {
        if (text is null) return null;
        var digits = new string(text.TakeWhile(ch => char.IsDigit(ch) || ch == '-').ToArray());
        return int.TryParse(digits, out int n) ? n : 0;
    }

    // ------------------------------------------------------------ colors

    private static readonly Dictionary<string, string> ColorNames = new()
    {
        ["white"] = "W", ["blue"] = "U", ["black"] = "B", ["red"] = "R", ["green"] = "G",
        ["azorius"] = "WU", ["dimir"] = "UB", ["rakdos"] = "BR", ["gruul"] = "RG", ["selesnya"] = "GW",
        ["orzhov"] = "WB", ["izzet"] = "UR", ["golgari"] = "BG", ["boros"] = "RW", ["simic"] = "GU",
        ["bant"] = "GWU", ["esper"] = "WUB", ["grixis"] = "UBR", ["jund"] = "BRG", ["naya"] = "RGW",
        ["abzan"] = "WBG", ["jeskai"] = "URW", ["sultai"] = "BGU", ["mardu"] = "RWB", ["temur"] = "GUR",
        ["silverquill"] = "WB", ["prismari"] = "UR", ["witherbloom"] = "BG", ["lorehold"] = "RW", ["quandrix"] = "GU",
        ["chaos"] = "UBRG", ["aggression"] = "BRGW", ["altruism"] = "RGWU", ["growth"] = "GWUB", ["artifice"] = "WUBR",
        ["rainbow"] = "WUBRG", ["fivecolor"] = "WUBRG",
    };

    private static CardTerm ColorTerm(string op, string value, Func<SearchedCard, HashSet<char>> colorsOf, bool identity, bool producing = false)
    {
        if (int.TryParse(value, out int count))
            return CardTerm.Is(c => CardTerm.Compare(colorsOf(c).Count(x => x != 'C'), op == ":" ? "=" : op, count));
        if (!producing && value is "c" or "colorless")
            return CardTerm.Is(c => colorsOf(c).Count == 0);
        if (!producing && value is "m" or "multicolor" or "multicolour")
            return CardTerm.Is(c => colorsOf(c).Count >= 2);
        var wanted = ColorNames.TryGetValue(value, out var letters) ? letters : value.ToUpperInvariant();
        if (wanted.Length == 0 || wanted.Any(ch => !(producing ? "WUBRGC" : "WUBRG").Contains(ch)))
            throw new SearchTermException($"\"{value}\" isn't a color.");
        var set = wanted.ToHashSet();
        // c:uw means at least those colors; id:uw means a commander of those colors could play it.
        string effective = op == ":" ? (identity ? "<=" : ">=") : op;
        return CardTerm.Is(c =>
        {
            var have = colorsOf(c);
            return effective switch
            {
                "=" => have.SetEquals(set),
                "!=" => !have.SetEquals(set),
                ">=" => have.IsSupersetOf(set),
                ">" => have.IsProperSupersetOf(set),
                "<=" => have.IsSubsetOf(set),
                "<" => have.IsProperSubsetOf(set),
                _ => false,
            };
        });
    }

    private static HashSet<char> ColorsOf(CardRecord record)
    {
        var colors = record.Colors.Count > 0 ? record.Colors : record.Faces.SelectMany(f => f.Colors).ToList();
        return colors.Select(x => char.ToUpperInvariant(x[0])).ToHashSet();
    }

    // ------------------------------------------------------------ mana

    private static CardTerm ManaTerm(string op, string value)
    {
        var wanted = ParseCost(value, shorthand: true);
        return CardTerm.Is(c => CostsOf(Record(c.Card)).Any(cost => CompareCosts(ParseCost(cost, shorthand: false), wanted, op == ":" ? ">=" : op)));
    }

    private static CardTerm DevotionTerm(string op, string value)
    {
        var symbols = ParseCost(value, shorthand: true);
        if (symbols.Generic > 0 || symbols.Symbols.Count == 0) throw new SearchTermException("devotion needs colored mana symbols.");
        var colors = symbols.Symbols.Keys.SelectMany(s => s.Where(ch => "WUBRG".Contains(ch))).ToHashSet();
        int count = symbols.Symbols.Values.Sum();
        return CardTerm.Is(c =>
        {
            if (!IsPermanent(Record(c.Card))) return false;
            int devotion = CostsOf(Record(c.Card)).Take(1).Select(cost => ParseCost(cost, shorthand: false))
                .Sum(cost => cost.Symbols.Where(kv => kv.Key.Any(colors.Contains)).Sum(kv => kv.Value));
            return CardTerm.Compare(devotion, op == ":" ? ">=" : op, count);
        });
    }

    private sealed record Cost(int Generic, Dictionary<string, int> Symbols);

    private static Cost ParseCost(string text, bool shorthand)
    {
        int generic = 0;
        var symbols = new Dictionary<string, int>();
        void Add(string symbol)
        {
            if (int.TryParse(symbol, out int n)) generic += n;
            else symbols[symbol] = symbols.GetValueOrDefault(symbol) + 1;
        }
        int i = 0;
        while (i < text.Length)
        {
            char ch = text[i];
            if (ch == '{')
            {
                int end = text.IndexOf('}', i);
                if (end < 0) throw new SearchTermException("a \"{\" was never closed.");
                Add(text[(i + 1)..end].ToUpperInvariant());
                i = end + 1;
            }
            else if (shorthand && char.IsDigit(ch))
            {
                int start = i;
                while (i < text.Length && char.IsDigit(text[i])) i++;
                generic += int.Parse(text[start..i]);
            }
            else if (shorthand && "WUBRGCXYZS".Contains(char.ToUpperInvariant(ch)))
            {
                Add(char.ToUpperInvariant(ch).ToString());
                i++;
            }
            else if (char.IsWhiteSpace(ch) || ch == '/') i++;
            else if (shorthand) throw new SearchTermException($"\"{ch}\" isn't a mana symbol.");
            else i++;
        }
        return new Cost(generic, symbols);
    }

    private static bool CompareCosts(Cost have, Cost want, string op)
    {
        bool Covers(Cost a, Cost b) => a.Generic >= b.Generic && b.Symbols.All(kv => a.Symbols.GetValueOrDefault(kv.Key) >= kv.Value);
        bool same = Covers(have, want) && Covers(want, have);
        return op switch
        {
            "=" => same,
            "!=" => !same,
            ">=" => Covers(have, want),
            ">" => Covers(have, want) && !same,
            "<=" => Covers(want, have),
            "<" => Covers(want, have) && !same,
            _ => false,
        };
    }

    private static IEnumerable<string> CostsOf(CardRecord record) =>
        record.Faces.Count > 0 && record.ManaCost.Length == 0 ? record.Faces.Select(f => f.ManaCost) : new[] { record.ManaCost };

    // ------------------------------------------------------------ is:

    private static readonly string[] PartyTypes = { "Cleric", "Rogue", "Warrior", "Wizard" };
    private static readonly string[] OutlawTypes = { "Assassin", "Mercenary", "Pirate", "Rogue", "Warlock" };

    /// <summary>The values the source decides by tagging cards, known only from a module's search tags.</summary>
    private static readonly HashSet<string> CuratedValues = new()
    {
        "dual", "shockland", "fetchland", "checkland", "fastland", "slowland", "painland", "filterland", "gainland", "scryland",
        "surveilland", "bounceland", "karoo", "canopyland", "canland", "horizonland", "bikeland", "cycleland", "bicycleland",
        "tangoland", "battleland", "shadowland", "snarl", "storageland", "triland", "tricycleland", "trikeland", "triome",
        "pathway", "bondland", "crowdland", "spikey", "etb", "meldpart", "meldresult", "class", "prepare", "augment", "host",
        "contentwarning", "duelcommander", "oathbreaker", "paupercommander", "atypical", "default", "spotlight", "scryfallpreview",
    };

    public CardTerm? Is(string value) => value switch
    {
        "split" => Layout("split"),
        "flip" => Layout("flip"),
        "transform" or "tdfc" => Layout("transform"),
        "meld" => Layout("meld"),
        "leveler" => Layout("leveler"),
        "mdfc" => Layout("modal_dfc"),
        "dfc" or "doublesided" => Layout("transform", "modal_dfc", "meld", "reversible_card"),
        "adventure" => Layout("adventure"),
        "saga" => CardTerm.Is(c => Subtypes(Record(c.Card)).Contains("Saga")),
        "spell" => CardTerm.Is(c => !FrontType(Record(c.Card)).Contains("Land")),
        "permanent" => CardTerm.Is(c => IsPermanent(Record(c.Card))),
        "historic" => CardTerm.Is(c => FrontType(Record(c.Card)) is var t && (t.Contains("Legendary") || t.Contains("Artifact") || Subtypes(Record(c.Card)).Contains("Saga"))),
        "party" => CardTerm.Is(c => FrontType(Record(c.Card)).Contains("Creature") && Subtypes(Record(c.Card)).Any(PartyTypes.Contains)),
        "outlaw" => CardTerm.Is(c => FrontType(Record(c.Card)).Contains("Creature") && Subtypes(Record(c.Card)).Any(OutlawTypes.Contains)),
        "modal" => CardTerm.Is(c => OracleTexts(Entry(c.Card)).Any(t => t.Contains('•'))),
        "vanilla" => CardTerm.Is(c => FrontType(Record(c.Card)).Contains("Creature") && OracleTexts(Entry(c.Card)).All(t => t.Trim().Length == 0)),
        "frenchvanilla" => CardTerm.Is(c => FrontType(Record(c.Card)).Contains("Creature") && IsFrenchVanilla(Record(c.Card))),
        "bear" => CardTerm.Is(c => FrontType(Record(c.Card)).Contains("Creature") && Entry(c.Card).ManaValue == 2 && Stat(Record(c.Card).Power) == 2 && Stat(Record(c.Card).Toughness) == 2),
        "manland" or "creatureland" => CardTerm.Is(c => FrontType(Record(c.Card)).Contains("Land") && OracleTexts(Entry(c.Card)).Any(t => Regex.IsMatch(t, @"becomes? an? .*creature", RegexOptions.IgnoreCase))),
        "hybrid" => CardTerm.Is(c => CostsOf(Record(c.Card)).Any(cost => Regex.IsMatch(cost, @"\{[^}P]*/[^}P]*\}"))),
        "phyrexian" => CardTerm.Is(c => CostsOf(Record(c.Card)).Any(cost => Regex.IsMatch(cost, @"\{[^}]*P\}"))),
        "commander" => CardTerm.Is(c => (FrontType(Record(c.Card)) is var t && t.Contains("Legendary") && t.Contains("Creature"))
                                   || (FrontType(Record(c.Card)).Contains("Legendary") && OracleTexts(Entry(c.Card)).Any(o => CardTerm.Has(o, "isn't on the battlefield, it's a")))
                                   || OracleTexts(Entry(c.Card)).Any(o => CardTerm.Has(o, "can be your commander"))),
        "brawler" => CardTerm.Is(c => FrontType(Record(c.Card)) is var t && t.Contains("Legendary") && (t.Contains("Creature") || t.Contains("Planeswalker"))),
        "companion" => CardTerm.Is(c => OracleTexts(Entry(c.Card)).Any(o => o.Contains("Companion —"))),
        "partner" => CardTerm.Is(c => Record(c.Card).Keywords.Any(k => k.StartsWith("Partner", StringComparison.OrdinalIgnoreCase) || k.Equals("Friends forever", StringComparison.OrdinalIgnoreCase))
                                 || OracleTexts(Entry(c.Card)).Any(o => CardTerm.Has(o, "Choose a Background"))),
        "reserved" => CardTerm.Is(c => Record(c.Card).Reserved),
        "gamechanger" => CardTerm.Is(c => Record(c.Card).GameChanger),
        "alchemy" or "rebalanced" or "oversized" => CardTerm.False, // digital-only and oversized printings aren't kept
        "old" => CardTerm.Is(c => c.Printing is { Frame: "1993" or "1997" }, printing: true),
        "new" => CardTerm.Is(c => c.Printing is { Frame: not ("1993" or "1997" or "") }, printing: true),
        _ => null,
    };

    private static CardTerm Layout(params string[] layouts) => CardTerm.Is(c => layouts.Contains(Record(c.Card).Layout));

    private static bool IsFrenchVanilla(CardRecord record)
    {
        var lines = OracleTextsOf(record).SelectMany(t => t.Split('\n')).Select(l => Regex.Replace(l, @"\s*\(.*?\)", "").Trim()).Where(l => l.Length > 0).ToList();
        return lines.Count > 0 && lines.All(line => line.Split(", ").All(part =>
            record.Keywords.Any(k => part.StartsWith(k, StringComparison.OrdinalIgnoreCase))));
    }

    private static IEnumerable<string> TypeLines(CardRecord record) =>
        new[] { record.TypeLine }.Concat(record.Faces.Select(f => f.TypeLine)).Where(t => t.Length > 0);

    private static IEnumerable<string> OracleTexts(CardEntry entry) => OracleTextsOf(entry.Record);

    private static IEnumerable<string> OracleTextsOf(CardRecord record) =>
        record.Faces.Count > 0 ? record.Faces.Select(f => f.OracleText).Append(record.OracleText) : new[] { record.OracleText };

    private static string FrontType(CardRecord record) => record.Faces.Count > 0 ? record.Faces[0].TypeLine : record.TypeLine;

    private static HashSet<string> Subtypes(CardRecord record) =>
        TypeLines(record).SelectMany(t => t.Split('—').Skip(1)).SelectMany(s => s.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static bool IsPermanent(CardRecord record) =>
        FrontType(record) is var t && new[] { "Artifact", "Creature", "Enchantment", "Land", "Planeswalker", "Battle" }.Any(t.Contains);
}
