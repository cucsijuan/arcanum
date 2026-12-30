// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.Engine.Cards;

namespace Arcanum.Data.Formats;

/// <summary>
/// A kind of game and the rules of its decks, loaded from a content module's formats/*.json; any game's. The engine knows nothing
/// about specific formats; it only applies these generic rules.
/// </summary>
public sealed record FormatRules
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>Key into each card's legalities (null: every card is allowed).</summary>
    public string? Legality { get; init; }

    public int MinDeckSize { get; init; } = 60;
    public int? MaxDeckSize { get; init; }
    public int MaxCopies { get; init; } = 4;
    public int SideboardMax { get; init; } = 15;

    /// <summary>Cards with the Basic supertype ignore the copy limit.</summary>
    public bool BasicLandsUnlimited { get; init; } = true;

    /// <summary>
    /// Commander-style deck: a separate commander section (one legendary creature, or two with partner), deck size
    /// counts the commander, and every card must fit the commanders' color identity. Games use commander rules.
    /// </summary>
    public bool Commander { get; init; }

    /// <summary>
    /// Limited (draft, sealed): the deck is built from the player's pool plus any number of basic lands, with no limit
    /// on copies beyond what the pool holds; the rest of the pool is the sideboard.
    /// </summary>
    public bool Limited { get; init; }

    /// <summary>Starting life total for games in this format.</summary>
    public int StartingLife { get; init; } = 20;

    /// <summary>Starting life total with three or more players; null: the same as with two.</summary>
    public int? MultiplayerLife { get; init; }

    /// <summary>The life each player starts a game of <paramref name="players"/> players with.</summary>
    public int LifeFor(int players) => players > 2 ? MultiplayerLife ?? StartingLife : StartingLife;

    /// <summary>With <see cref="Commander"/>: combat damage from one commander that makes a player lose (rule 704.6c); 0: no such rule (903.12h).</summary>
    public int CommanderDamage { get; init; } = 21;

    /// <summary>With <see cref="Commander"/>: a legendary planeswalker can be the commander too (rule 903.12d).</summary>
    public bool PlaneswalkerCommanders { get; init; }

    /// <summary>With <see cref="Commander"/>: a deck whose commander has no colors in its color identity may hold basic lands of one basic land type (rule 903.12f).</summary>
    public bool ColorlessCommanderBasics { get; init; }

    /// <summary>The first mulligan is free (rule 103.5c); null: only with three or more players.</summary>
    public bool? FreeMulligan { get; init; }

    /// <summary>The fewest players a game of the format has.</summary>
    public int MinPlayers { get; init; } = 2;

    /// <summary>The most players; null: as many as the platform seats.</summary>
    public int? MaxPlayers { get; init; }

    /// <summary>The most players a table seats.</summary>
    public const int TableSeats = 4;

    /// <summary>The players a game of it takes, its game mode's when it has one.</summary>
    public int FewestPlayers => Mode?.MinPlayers ?? MinPlayers;
    public int MostPlayers => Math.Min(TableSeats, Mode?.MaxPlayers ?? MaxPlayers ?? TableSeats);

    public string Description { get; init; } = "";

    /// <summary>
    /// The whole description of the format, for what a game reads of its own (a hero's life, the equipment allowed); null
    /// for one written in code.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>The game mode these are the deck rules of (a plugin, modes/*.lua); null for a plain format.</summary>
    public GameModes.GameModeScript? Mode { get; init; }

    public static FormatRules Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var e = doc.RootElement;
        string? Str(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int? Int(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
        return new FormatRules
        {
            Id = Str("id") ?? throw new FormatException("Format needs an \"id\"."),
            Name = Str("name") ?? throw new FormatException("Format needs a \"name\"."),
            Legality = Str("legality"),
            MinDeckSize = Int("minDeckSize") ?? 60,
            MaxDeckSize = Int("maxDeckSize"),
            MaxCopies = Int("maxCopies") ?? 4,
            SideboardMax = Int("sideboardMax") ?? 15,
            BasicLandsUnlimited = !e.TryGetProperty("basicLandsUnlimited", out var b) || b.GetBoolean(),
            StartingLife = Int("startingLife") ?? 20,
            Commander = e.TryGetProperty("commander", out var c) && c.GetBoolean(),
            MultiplayerLife = Int("multiplayerLife"),
            CommanderDamage = Int("commanderDamage") ?? 21,
            PlaneswalkerCommanders = e.TryGetProperty("planeswalkerCommanders", out var pc) && pc.GetBoolean(),
            ColorlessCommanderBasics = e.TryGetProperty("colorlessCommanderBasics", out var ccb) && ccb.GetBoolean(),
            FreeMulligan = e.TryGetProperty("freeMulligan", out var fm) ? fm.GetBoolean() : null,
            Limited = e.TryGetProperty("limited", out var l) && l.GetBoolean(),
            Description = Str("description") ?? "",
            MinPlayers = Int("minPlayers") ?? 2,
            MaxPlayers = Int("maxPlayers"),
            Source = json,
        };
    }

    /// <summary>A format with no legality list: for casual decks.</summary>
    public static FormatRules Casual { get; } = new() { Id = "casual", Name = "Casual", Description = "Any cards, 60+ cards, up to 4 copies." };
}

public enum IssueSeverity { Error, Warning }

public sealed record DeckIssue(IssueSeverity Severity, string Message, string? Card = null);

public static class DeckValidator
{
    /// <summary>Checks a deck against a format. Errors make it illegal; warnings (e.g. unsupported cards) don't.</summary>
    public static List<DeckIssue> Validate(DeckList deck, FormatRules format, CardDatabase cards)
    {
        var issues = new List<DeckIssue>();
        int main = deck.Main.Sum(e => e.Count) + (format.Commander ? deck.Commander.Sum(e => e.Count) : 0);
        if (format.Commander) ValidateCommanders(deck, format, cards, issues);
        // A companion (rule 702.139) waits outside the game: in Commander it is the one card allowed there.
        var companions = deck.Sideboard.Where(e => cards.Find(e.Name)?.Definition.Companion is not null).ToList();
        int side = deck.Sideboard.Sum(e => e.Count) - (format.Commander && companions.Sum(e => e.Count) == 1 ? 1 : 0);
        if (format.Commander && companions.Sum(e => e.Count) > 1)
            issues.Add(new(IssueSeverity.Error, "Only one companion can wait outside a Commander deck."));
        // Every card's definition, for the companions' conditions alone (without any, none has to be made).
        var startingDeck = companions.Count == 0 ? new List<CardDefinition>()
            : deck.Main.Concat(format.Commander ? deck.Commander : Enumerable.Empty<DeckEntry>())
                .SelectMany(e => Enumerable.Repeat(cards.Find(e.Name)?.Definition, e.Count)).OfType<CardDefinition>().ToList();
        // Rule 903.11a: in Commander a card from outside the game can't share a name with a card of the starting deck (the
        // commanders included), so a companion that is also a commander or in the deck stays outside: it isn't a second copy.
        var barred = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (format.Commander)
            foreach (var companion in companions.Where(e => startingDeck.Any(d => string.Equals(d.Name, e.Name, StringComparison.OrdinalIgnoreCase))))
                if (barred.Add(companion.Name))
                    issues.Add(new(IssueSeverity.Warning, $"{companion.Name} is already in your deck, so it can't also be your companion (a card from outside the game can't share a name with one in your deck).", companion.Name));
        foreach (var companion in companions.Where(e => !barred.Contains(e.Name)).Select(e => cards.Find(e.Name)!).DistinctBy(c => c.Name))
            if (!companion.Definition.Companion!.FulfilledBy(startingDeck, format.MinDeckSize))
                issues.Add(new(IssueSeverity.Warning, $"Your deck doesn't meet {companion.Name}'s companion condition, so it can't be revealed as your companion.", companion.Name));
        if (main < format.MinDeckSize) issues.Add(new(IssueSeverity.Error, $"Deck has {main} cards; {format.Name} needs at least {format.MinDeckSize}."));
        if (format.MaxDeckSize is { } max && main > max) issues.Add(new(IssueSeverity.Error, $"Deck has {main} cards; {format.Name} allows at most {max}."));
        if (side > format.SideboardMax) issues.Add(new(IssueSeverity.Error, $"Sideboard has {side} cards; at most {format.SideboardMax}."));

        foreach (var group in deck.Main.Concat(deck.Sideboard.Where(e => !barred.Contains(e.Name))).Concat(format.Commander ? deck.Commander : Enumerable.Empty<DeckEntry>())
                     .GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
        {
            var name = group.First().Name;
            int copies = group.Sum(e => e.Count);
            var entry = cards.Find(name);
            if (entry is null)
            {
                issues.Add(new(IssueSeverity.Error, $"Unknown card: {name}.", name));
                continue;
            }
            if (entry.IsMeldResult)
            {
                issues.Add(new(IssueSeverity.Error, $"{name} is the melded half of two cards, not a card a deck can have (rule 712.4).", name));
                continue;
            }
            bool basic = entry.IsBasic;
            string status = format.Legality is { } key ? entry.Record.Legalities.GetValueOrDefault(key, "not_legal") : "legal";
            if (status is "banned" or "not_legal")
                issues.Add(new(IssueSeverity.Error, $"{name} is {(status == "banned" ? "banned" : "not legal")} in {format.Name}.", name));
            else if (status == "restricted" && copies > 1)
                issues.Add(new(IssueSeverity.Error, $"{name} is restricted to one copy in {format.Name}.", name));
            else if (!(basic && format.BasicLandsUnlimited) && copies > CopyLimit(entry, format))
                issues.Add(new(IssueSeverity.Error, $"{copies} copies of {name}; at most {CopyLimit(entry, format)}.", name));

            if (entry.Support != CardSupport.Full)
                issues.Add(new(IssueSeverity.Warning, $"{name} isn't fully supported yet; some of its rules won't work.", name));
        }
        return issues;
    }

    /// <summary>
    /// A limited deck (rule 100.2b): at least the format's minimum size, made of cards from <paramref name="pool"/>
    /// (no more copies than the pool has) plus any number of basic lands.
    /// </summary>
    public static List<DeckIssue> ValidateLimited(DeckList deck, FormatRules format, IReadOnlyList<Limited.PoolCard> pool, CardDatabase cards) =>
        Play.LimitedDecks.Check(deck, format, pool, cards, c => c is CardEntry { IsBasicLand: true });

    /// <summary>
    /// A constructed deck changed between the games of a match (rule 100.4a): its main deck made only of the cards
    /// <paramref name="registered"/> holds, main deck and sideboard together (basic lands too, no more copies than
    /// registered), at least the format's minimum size, and the cards left out at most a sideboard's.
    /// </summary>
    public static List<DeckIssue> ValidateSideboarding(DeckList deck, DeckList registered, FormatRules format)
    {
        var issues = new List<DeckIssue>();
        int main = deck.Main.Sum(e => e.Count);
        if (main < format.MinDeckSize) issues.Add(new(IssueSeverity.Error, $"Deck has {main} cards; {format.Name} needs at least {format.MinDeckSize}."));
        var available = Counts(registered.Main.Concat(registered.Sideboard));
        foreach (var (name, copies) in Counts(deck.Main))
        {
            int have = available.GetValueOrDefault(name);
            if (copies > have)
                issues.Add(new(IssueSeverity.Error, have == 0 ? $"{name} isn't in your deck or sideboard." : $"{copies} copies of {name}; your deck and sideboard have {have}.", name));
        }
        int side = available.Values.Sum() - main;
        if (side > format.SideboardMax) issues.Add(new(IssueSeverity.Error, $"Sideboard has {side} cards; at most {format.SideboardMax}."));
        return issues;
    }

    /// <summary>
    /// The deck with its sideboard made of the cards of <paramref name="registered"/> (main deck and sideboard) its
    /// main deck leaves out.
    /// </summary>
    public static DeckList WithSideboardFrom(DeckList deck, DeckList registered)
    {
        var result = DeckList.Parse(deck.Export());
        result.Sideboard.Clear();
        var used = Counts(deck.Main);
        foreach (var entry in registered.Main.Concat(registered.Sideboard))
        {
            int take = Math.Min(entry.Count, used.GetValueOrDefault(entry.Name));
            used[entry.Name] = used.GetValueOrDefault(entry.Name) - take;
            if (entry.Count - take > 0) result.Sideboard.Add(entry with { Count = entry.Count - take });
        }
        return result;
    }

    private static Dictionary<string, int> Counts(IEnumerable<DeckEntry> entries) =>
        entries.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.First().Name, g => g.Sum(e => e.Count), StringComparer.OrdinalIgnoreCase);

    private static void ValidateCommanders(DeckList deck, FormatRules format, CardDatabase cards, List<DeckIssue> issues)
    {
        var commanders = deck.Commander.Select(e => cards.Find(e.Name)).OfType<CardEntry>().ToList();
        int count = deck.Commander.Sum(e => e.Count);
        bool pair = count == 2 && commanders.Count == 2 && CanBeTogether(commanders[0], commanders[1]);
        if (count == 0) issues.Add(new(IssueSeverity.Error, "Choose a commander (Commander section)."));
        else if (count > 2 || (count == 2 && !pair))
            issues.Add(new(IssueSeverity.Error, "Only one commander, or two that can be together: both with partner, partners with each other, "
                                                + "both with friends forever, or a commander that chooses a Background and a Background."));

        foreach (var c in commanders)
        {
            // A card that is a creature in the command zone is a legendary creature there (rule 903.3).
            bool legendaryCreature = (c.Definition.Supertypes & Supertype.Legendary) != 0 && (c.Definition.AsOffBattlefield().Is(CardType.Creature)
                || c.Record.OracleText.Contains("isn't on the battlefield, it's a", StringComparison.OrdinalIgnoreCase));
            // A legendary Vehicle, or a legendary Spacecraft with a power/toughness box, can be a commander too (rule 903.3).
            bool legendaryVehicle = (c.Definition.Supertypes & Supertype.Legendary) != 0
                && (c.Definition.Subtypes.Contains("Vehicle") || c.Definition.Subtypes.Contains("Spacecraft") && c.Record.Power is not null);
            bool allowed = legendaryCreature || legendaryVehicle || c.Record.OracleText.Contains("can be your commander", StringComparison.OrdinalIgnoreCase)
                           || (format.PlaneswalkerCommanders && (c.Definition.Supertypes & Supertype.Legendary) != 0 && c.Definition.Is(CardType.Planeswalker))
                           || (pair && IsBackground(c)); // a Background is a commander only beside one that chooses it (rule 702.124k)
            if (!allowed)
                issues.Add(new(IssueSeverity.Error, format.PlaneswalkerCommanders
                    ? $"{c.Name} can't be a commander (it isn't a legendary creature, planeswalker, Vehicle or Spacecraft with power and toughness)."
                    : $"{c.Name} can't be a commander (it isn't a legendary creature, Vehicle or Spacecraft with power and toughness).", c.Name));
        }

        // Color identity (rule 903.4): every card's mana symbols must fit the commanders' combined identity.
        var identity = commanders.SelectMany(c => c.Record.ColorIdentity).ToHashSet();
        if (commanders.Count == 0) return;
        // "If a player's commander has no colors in its color identity, that player's deck may contain any number of basic lands of one basic land type."
        string? freeBasic = format.ColorlessCommanderBasics && identity.Count == 0
            ? deck.Main.Select(e => cards.Find(e.Name)).OfType<CardEntry>().FirstOrDefault(c => c.IsBasicLand && c.Record.ColorIdentity.Count > 0)?.Record.ColorIdentity[0] : null;
        foreach (var entry in deck.Main.Concat(deck.Sideboard)) // the sideboard holds at most the companion here
        {
            if (cards.Find(entry.Name) is not { } card) continue;
            var outside = card.Record.ColorIdentity.Where(color => !identity.Contains(color) && !(card.IsBasicLand && color == freeBasic)).ToList();
            if (outside.Count > 0)
                issues.Add(new(IssueSeverity.Error, $"{card.Name} is outside your commander's color identity ({string.Join("", outside)}).", card.Name));
            // Its color identity is the two colors circled on it, so the commander needs two or more.
            if (card.Definition.CirclesTwoColors && identity.Count < 2)
                issues.Add(new(IssueSeverity.Error, $"{card.Name} needs a commander with two or more colors.", card.Name));
        }
    }

    private static readonly string[] NumberWords = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten" };

    /// <summary>
    /// How many copies a deck may have: the format's limit, unless the card says "A deck can have any number of cards
    /// named …" or "A deck can have up to nine cards named …" (Commander included).
    /// </summary>
    private static int CopyLimit(CardEntry entry, FormatRules format)
    {
        var text = entry.Record.OracleText;
        if (text.Contains("A deck can have any number of cards named", StringComparison.Ordinal)) return int.MaxValue;
        if (!text.Contains("A deck can have up to ", StringComparison.Ordinal)) return format.MaxCopies;
        var m = System.Text.RegularExpressions.Regex.Match(text, @"A deck can have up to (\w+) cards named");
        if (m.Success && Array.IndexOf(NumberWords, m.Groups[1].Value.ToLowerInvariant()) is var n and > 0)
            return n; // in singleton formats too (the card's rule overrides the deck's, rule 100.2a)
        return format.MaxCopies;
    }

    /// <summary>Whether two cards can be commanders together (rules 702.124 and 702.124h–k).</summary>
    public static bool CanBeTogether(CardEntry a, CardEntry b)
    {
        var la = Lines(a);
        var lb = Lines(b);
        bool Has(List<string> lines, string text) => lines.Any(l => l.Equals(text, StringComparison.OrdinalIgnoreCase));
        string? PartnerWith(List<string> lines) => lines.FirstOrDefault(l => l.StartsWith("Partner with ", StringComparison.OrdinalIgnoreCase))?[13..];
        string? PartnerVariant(List<string> lines) => lines.FirstOrDefault(l => l.StartsWith("Partner\u2014", StringComparison.Ordinal))?[8..];
        if (Has(la, "Partner") && Has(lb, "Partner")) return true;
        if (PartnerWith(la) is { } wa && PartnerWith(lb) is { } wb)
            return wa.Equals(b.Name, StringComparison.OrdinalIgnoreCase) && wb.Equals(a.Name, StringComparison.OrdinalIgnoreCase);
        if (PartnerVariant(la) is { } va && PartnerVariant(lb) is { } vb) return va.Equals(vb, StringComparison.OrdinalIgnoreCase);
        if (Has(la, "Friends forever") && Has(lb, "Friends forever")) return true;
        if (Has(la, "Choose a Background") && IsBackground(b) || Has(lb, "Choose a Background") && IsBackground(a)) return true;
        if (Has(la, "Doctor's companion") && IsDoctor(b) || Has(lb, "Doctor's companion") && IsDoctor(a)) return true;
        return false;
    }

    /// <summary>The card's rules text lines without reminder text.</summary>
    private static List<string> Lines(CardEntry c) =>
        System.Text.RegularExpressions.Regex.Replace(c.Record.OracleText, @"\s*\([^)]*\)", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    private static bool IsBackground(CardEntry c) =>
        (c.Definition.Supertypes & Supertype.Legendary) != 0 && c.Definition.Is(CardType.Enchantment) && c.Definition.Subtypes.Contains("Background");

    /// <summary>A legendary Time Lord Doctor creature with no other creature types (rule 702.124m).</summary>
    private static bool IsDoctor(CardEntry c) =>
        (c.Definition.Supertypes & Supertype.Legendary) != 0 && c.Definition.Is(CardType.Creature)
        && c.Record.TypeLine.Split('\u2014') is { Length: 2 } parts && parts[1].Trim() == "Time Lord Doctor";
}
