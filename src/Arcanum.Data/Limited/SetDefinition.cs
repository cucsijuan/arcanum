// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;

namespace Arcanum.Data.Limited;

/// <summary>
/// Which printings a booster sheet draws from. Empty fields don't filter. The set defaults to the set the booster
/// belongs to.
/// </summary>
public sealed record SheetSpec
{
    public string? Set { get; init; }
    public string? Rarity { get; init; }

    /// <summary>Only printings found in boosters (true) or only ones that aren't (false).</summary>
    public bool? Booster { get; init; }

    /// <summary>Only basic lands (true) or only non-basic cards (false).</summary>
    public bool? Basic { get; init; }

    /// <summary>Only these card names.</summary>
    public IReadOnlyList<string>? Names { get; init; }

    /// <summary>Only these collector numbers (ranges like "1-181" are expanded when parsed).</summary>
    public IReadOnlyList<string>? Numbers { get; init; }

    /// <summary>Card names left out.</summary>
    public IReadOnlyList<string> Exclude { get; init; } = Array.Empty<string>();

    /// <summary>The sheet's cards are traditional foils (only printings made in foil).</summary>
    public bool Foil { get; init; }

    /// <summary>The sheet's cards are surge foils (a foil treatment with its own pattern; implies <see cref="Foil"/>).</summary>
    public bool Surge { get; init; }

    /// <summary>The sheet's cards are foil-etched (only printings made etched; implies <see cref="Foil"/>).</summary>
    public bool Etched { get; init; }

    /// <summary>
    /// A print run (sequential collation): the sheet's printings by collector number in the order they are printed, a card
    /// appearing as often as it does on the sheet. A slot drawing several cards from a run takes them in a row, from a random
    /// place, wrapping around at the end, as cut from the printed strip. Its printings are the sheet's only ones.
    /// </summary>
    public IReadOnlyList<string>? Run { get; init; }

    /// <summary>Pairs of card names on this sheet that a pair slot gives together ("2 cards from the same set of echoed pairs").</summary>
    public IReadOnlyList<(string First, string Second)> Pairs { get; init; } = Array.Empty<(string, string)>();
}

/// <summary>
/// A booster slot: <see cref="Count"/> cards, each from one of the sheets, chosen with the given relative weights.
/// Cards are never repeated within a booster except in wildcard slots, which can repeat what other slots gave.
/// </summary>
public sealed record SlotSpec(int Count, IReadOnlyDictionary<string, int> Sheets, bool Wildcard = false)
{
    /// <summary>Sheets of this slot whose card may repeat a card already in the booster (a traditional foil replacing a common).</summary>
    public IReadOnlyList<string> RepeatSheets { get; init; } = Array.Empty<string>();

    /// <summary>Each of the slot's <see cref="Count"/> picks is one of the sheet's <see cref="SheetSpec.Pairs"/>: both of its cards.</summary>
    public bool Pair { get; init; }

    /// <summary>How many cards the slot gives.</summary>
    public int Cards => Pair ? Count * 2 : Count;
}

/// <summary>One way a booster can be made up, and how often (relative weight).</summary>
public sealed record BoosterVariant(int Weight, IReadOnlyList<SlotSpec> Slots);

/// <param name="Slots">The booster's slots (its first variant's, when it has several).</param>
public sealed record BoosterSpec(string Name, string Description, IReadOnlyDictionary<string, SheetSpec> Sheets, IReadOnlyList<SlotSpec> Slots)
{
    public int CardCount => Slots.Sum(s => s.Cards);

    /// <summary>The booster's variants (a single one of <see cref="Slots"/> when it has none).</summary>
    public IReadOnlyList<BoosterVariant> Variants { get; init; } = Array.Empty<BoosterVariant>();

    /// <summary>A picture of this kind of booster, when it differs from the set's pack picture.</summary>
    public string? PackImage { get; init; }

    /// <summary>The sealed ends of <see cref="PackImage"/> (top, then bottom), when given with it.</summary>
    public (double Top, double Bottom)? PackImageSeals { get; init; }

    /// <summary>
    /// How the pack's front is made from parts of <see cref="PackImage"/> ("front"), when the booster was sold in another shape
    /// (a hanging card) and its picture can't be the front as it is.
    /// </summary>
    public PackFront? PackFront { get; init; }
}

/// <summary>A pack's front made from parts of a picture, laid in order over a color (hexadecimal).</summary>
public sealed record PackFront(string Color, IReadOnlyList<PackPart> Parts);

/// <summary>
/// A part of the picture and its place on the front, each as fractions (left, top, width, height) of the picture and of the front.
/// </summary>
/// <param name="Fade">How far in its edges fade into what's behind, as a fraction of the front's width.</param>
public sealed record PackPart((double X, double Y, double W, double H) From, (double X, double Y, double W, double H) To, double Fade)
{
    /// <summary>
    /// The corners of a face photographed at an angle (top left, top right, bottom right, bottom left, as fractions of the
    /// picture), laid on the front as seen straight on; used instead of <see cref="From"/>.
    /// </summary>
    public IReadOnlyList<(double X, double Y)>? Corners { get; init; }
}

/// <summary>
/// A scene: cards of a set whose art joins edge to edge into one picture, laid out in rows.
/// </summary>
/// <param name="Columns">Cards across the picture.</param>
/// <param name="Cells">
/// Each place in the picture, row by row from the top left: the collector numbers of the set that fill it (the same art
/// may be printed under several numbers, as a surge foil for one).
/// </param>
public sealed record SceneSpec(string Name, int Columns, IReadOnlyList<IReadOnlyList<string>> Cells)
{
    public int Rows => (Cells.Count + Columns - 1) / Columns;
}

/// <summary>
/// A card set described by a content module's sets/*.json: its cards, how its boosters are made and how many
/// boosters limited events use.
/// </summary>
public sealed record SetDefinition
{
    public required string Code { get; init; }
    public required string Name { get; init; }
    public string Released { get; init; } = "";
    public IReadOnlyList<string> Cards { get; init; } = Array.Empty<string>();
    public BoosterSpec? Booster { get; init; }

    /// <summary>
    /// The set's other boosters, as they were sold, by kind ("set", "collector"...); limited events use only
    /// <see cref="Booster"/> (the play or draft booster).
    /// </summary>
    public IReadOnlyDictionary<string, BoosterSpec> Boosters { get; init; } = new Dictionary<string, BoosterSpec>();

    /// <summary>The set's booster of a kind: <see cref="Booster"/> for null or "", otherwise one of <see cref="Boosters"/>.</summary>
    public BoosterSpec? BoosterOf(string? kind) => string.IsNullOrEmpty(kind) ? Booster : Boosters.GetValueOrDefault(kind);

    /// <summary>Boosters each player opens in a draft.</summary>
    public int BoostersPerPlayer { get; init; } = 3;

    /// <summary>
    /// The boosters each player opens in a draft of few players, who see fewer cards: up to this many players, this many
    /// boosters. Null: as many as any other table.
    /// </summary>
    public (int Players, int Boosters)? SmallTable { get; init; }

    /// <summary>Boosters each player of a table opens in a draft.</summary>
    public int DraftBoosters(int players) => SmallTable is { } small && players <= small.Players ? small.Boosters : BoostersPerPlayer;

    /// <summary>Boosters in a sealed pool.</summary>
    public int SealedBoosters { get; init; } = 6;

    /// <summary>
    /// Picture of the set's booster pack, front only, or null: an address (downloaded when a pack is opened, never
    /// bundled) or a file of the module (its whole path). It is pasted on the 3D pack: its top and bottom
    /// <see cref="PackImageSeals"/> are the sealed ends. The first of <see cref="PackImages"/>.
    /// </summary>
    public string? PackImage => PackImages.Count > 0 ? PackImages[0] : null;

    /// <summary>Every picture the set's packs come with, when they aren't all alike ("images"); all have the same sealed ends.</summary>
    public IReadOnlyList<string> PackImages { get; init; } = Array.Empty<string>();

    /// <summary>The picture of one of several packs opened in a row: each has another one, until all have been seen.</summary>
    public string? PackImageOf(int pack) => PackImages.Count > 0 ? PackImages[(int)((uint)pack % PackImages.Count)] : null;

    /// <summary>The sealed ends of <see cref="PackImage"/> as fractions of its height: top, then bottom.</summary>
    public (double Top, double Bottom) PackImageSeals { get; init; } = (0.07, 0.06);

    /// <summary>The set's scenes (cards whose art joins into one picture), as the collection shows them.</summary>
    public IReadOnlyList<SceneSpec> Scenes { get; init; } = Array.Empty<SceneSpec>();

    /// <param name="folder">The module's folder: pack pictures that aren't addresses are files in it.</param>
    public static SetDefinition Parse(string json, string? folder = null)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var e = doc.RootElement;
        var limited = e.TryGetProperty("limited", out var l) ? l : default;
        return new SetDefinition
        {
            Code = Str(e, "code") ?? throw new FormatException("Set needs a \"code\"."),
            Name = Str(e, "name") ?? throw new FormatException("Set needs a \"name\"."),
            Released = Str(e, "released") ?? "",
            Cards = Strings(e, "cards") ?? new List<string>(),
            Booster = e.TryGetProperty("booster", out var b) ? ParseBooster(b) : null,
            Boosters = e.TryGetProperty("boosters", out var more) && more.ValueKind == JsonValueKind.Object
                ? more.EnumerateObject().ToDictionary(k => k.Name, k => ParseBooster(k.Value))
                : new Dictionary<string, BoosterSpec>(),
            BoostersPerPlayer = limited.ValueKind == JsonValueKind.Object && limited.TryGetProperty("boostersPerPlayer", out var bp) ? bp.GetInt32() : 3,
            SmallTable = limited.ValueKind == JsonValueKind.Object && limited.TryGetProperty("smallTable", out var st)
                ? (st.GetProperty("players").GetInt32(), st.GetProperty("boostersPerPlayer").GetInt32()) : null,
            SealedBoosters = limited.ValueKind == JsonValueKind.Object && limited.TryGetProperty("sealedBoosters", out var sb) ? sb.GetInt32() : 6,
            PackImages = Pictures(Pack(e), folder),
            PackImageSeals = Seals(Pack(e)) ?? (0.07, 0.06),
            Scenes = e.TryGetProperty("scenes", out var scenes) && scenes.ValueKind == JsonValueKind.Array
                ? scenes.EnumerateArray().Select(ParseScene).ToList()
                : Array.Empty<SceneSpec>(),
        };
    }

    private static SceneSpec ParseScene(JsonElement scene)
    {
        var name = Str(scene, "name") ?? throw new FormatException("A scene needs a \"name\".");
        if (!scene.TryGetProperty("cards", out var cards) || cards.ValueKind != JsonValueKind.Array || cards.GetArrayLength() == 0)
            throw new FormatException($"Scene '{name}' needs its \"cards\".");
        var cells = cards.EnumerateArray().Select(c => (IReadOnlyList<string>)(c.ValueKind == JsonValueKind.Array
            ? c.EnumerateArray().Select(n => n.GetString() ?? "").ToList()
            : new List<string> { c.GetString() ?? "" })).ToList();
        int columns = scene.TryGetProperty("columns", out var col) ? col.GetInt32() : cells.Count;
        if (columns < 1 || cells.Any(c => c.Count == 0 || c.Any(n => n.Length == 0)))
            throw new FormatException($"Scene '{name}' needs \"columns\" and a collector number in each place.");
        return new SceneSpec(name, columns, cells);
    }

    /// <summary>A pack's "images", or its only "image". A file outside the module's folder is left out.</summary>
    private static List<string> Pictures(JsonElement? pack, string? folder)
    {
        var found = new List<string>();
        if (pack is not { } p) return found;
        if (p.TryGetProperty("images", out var many) && many.ValueKind == JsonValueKind.Array)
            found.AddRange(many.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!));
        else if (Str(p, "image") is { } one) found.Add(one);
        return found.Select(i => Located(i, folder)).OfType<string>().ToList();
    }

    private static string? Located(string picture, string? folder)
    {
        if (folder is null || picture.Contains("://")) return picture;
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, picture));
        return path.StartsWith(root, StringComparison.Ordinal) ? path : null;
    }

    private static JsonElement? Pack(JsonElement set) =>
        set.TryGetProperty("pack", out var p) && p.ValueKind == JsonValueKind.Object ? p : null;

    /// <summary>The pack picture's sealed ends, if given as two numbers; each kept within 0..0.3 so the body stays.</summary>
    private static (double, double)? Seals(JsonElement? pack) =>
        pack is { } p && p.TryGetProperty("seals", out var seals) && seals.ValueKind == JsonValueKind.Array && seals.GetArrayLength() == 2
        && seals[0].ValueKind == JsonValueKind.Number && seals[1].ValueKind == JsonValueKind.Number
            ? (Math.Clamp(seals[0].GetDouble(), 0, 0.3), Math.Clamp(seals[1].GetDouble(), 0, 0.3))
            : null;

    private static BoosterSpec ParseBooster(JsonElement b)
    {
        var sheets = new Dictionary<string, SheetSpec>();
        foreach (var sheet in b.GetProperty("sheets").EnumerateObject())
        {
            var s = sheet.Value;
            sheets[sheet.Name] = new SheetSpec
            {
                Set = Str(s, "set"),
                Rarity = Str(s, "rarity"),
                Booster = s.TryGetProperty("booster", out var bo) ? bo.GetBoolean() : null,
                Basic = s.TryGetProperty("basic", out var ba) ? ba.GetBoolean() : null,
                Names = Strings(s, "names"),
                Numbers = (Strings(s, "numbers") ?? Strings(s, "run")?.Distinct(StringComparer.OrdinalIgnoreCase).ToList())?.SelectMany(ExpandRange).ToList(),
                Run = Strings(s, "run"),
                Exclude = Strings(s, "exclude") ?? new List<string>(),
                Foil = s.TryGetProperty("foil", out var fo) && fo.GetBoolean() || s.TryGetProperty("surge", out var su) && su.GetBoolean()
                       || s.TryGetProperty("etched", out var et) && et.GetBoolean(),
                Surge = s.TryGetProperty("surge", out var surge) && surge.GetBoolean(),
                Etched = s.TryGetProperty("etched", out var etched) && etched.GetBoolean(),
                Pairs = s.TryGetProperty("pairs", out var pr)
                    ? pr.EnumerateArray().Select(p => (p[0].GetString()!, p[1].GetString()!)).ToList()
                    : Array.Empty<(string, string)>(),
            };
        }
        // Several variants, each with a weight and its slots, or one list of slots.
        var variants = b.TryGetProperty("variants", out var vs)
            ? vs.EnumerateArray().Select(v => new BoosterVariant(v.TryGetProperty("weight", out var w) ? w.GetInt32() : 1, ParseSlots(v.GetProperty("slots"), sheets))).ToList()
            : new List<BoosterVariant> { new(1, ParseSlots(b.GetProperty("slots"), sheets)) };
        if (variants.Count == 0) throw new FormatException("A booster needs \"slots\" or \"variants\".");
        return new BoosterSpec(Str(b, "name") ?? "Booster", Str(b, "description") ?? "", sheets, variants[0].Slots)
        {
            Variants = variants,
            PackImage = b.TryGetProperty("pack", out var pk) && pk.ValueKind == JsonValueKind.Object ? Str(pk, "image") : null,
            PackImageSeals = b.TryGetProperty("pack", out var pack) && pack.ValueKind == JsonValueKind.Object ? Seals(pack) : null,
            PackFront = pack.ValueKind == JsonValueKind.Object && pack.TryGetProperty("front", out var front) ? ParseFront(front) : null,
        };
    }

    private static PackFront ParseFront(JsonElement front)
    {
        (double, double, double, double) Area(JsonElement part, string key)
        {
            if (!part.TryGetProperty(key, out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 4)
                throw new FormatException($"A part of a pack's front needs \"{key}\": [left, top, width, height].");
            var n = a.EnumerateArray().Select(v => v.GetDouble()).ToList();
            if (n.Any(v => v is < 0 or > 1) || n[2] == 0 || n[3] == 0) throw new FormatException($"\"{key}\" of a pack's front is in fractions, from 0 to 1.");
            return (n[0], n[1], n[2], n[3]);
        }
        static IReadOnlyList<(double X, double Y)> Corners(JsonElement list)
        {
            if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() != 4 || list.EnumerateArray().Any(c => c.ValueKind != JsonValueKind.Array || c.GetArrayLength() != 2))
                throw new FormatException("\"corners\" of a pack's front needs four points: top left, top right, bottom right, bottom left.");
            var points = list.EnumerateArray().Select(c => (X: c[0].GetDouble(), Y: c[1].GetDouble())).ToList();
            if (points.Any(c => c.X is < 0 or > 1 || c.Y is < 0 or > 1)) throw new FormatException("\"corners\" of a pack's front is in fractions, from 0 to 1.");
            return points;
        }
        var color = Str(front, "color") ?? throw new FormatException("A pack's front needs its \"color\".");
        if (color.TrimStart('#') is not { Length: 6 } hex || !hex.All(char.IsAsciiHexDigit)) throw new FormatException($"'{color}' isn't a color (six hexadecimal digits).");
        return new PackFront(color, front.GetProperty("parts").EnumerateArray()
            .Select(p => p.TryGetProperty("corners", out var c)
                ? new PackPart(default, Area(p, "to"), Fade(p)) { Corners = Corners(c) }
                : new PackPart(Area(p, "from"), Area(p, "to"), Fade(p))).ToList());

        static double Fade(JsonElement part) => part.TryGetProperty("fade", out var f) ? f.GetDouble() : 0;
    }

    private static List<SlotSpec> ParseSlots(JsonElement list, Dictionary<string, SheetSpec> sheets)
    {
        var slots = new List<SlotSpec>();
        foreach (var slot in list.EnumerateArray())
        {
            int count = slot.TryGetProperty("count", out var c) ? c.GetInt32() : 1;
            var weights = new Dictionary<string, int>();
            if (Str(slot, "sheet") is { } single) weights[single] = 1;
            if (slot.TryGetProperty("sheets", out var many))
                foreach (var w in many.EnumerateObject()) weights[w.Name] = w.Value.GetInt32();
            if (weights.Count == 0) throw new FormatException("A booster slot needs a \"sheet\" or \"sheets\".");
            foreach (var name in weights.Keys)
                if (!sheets.ContainsKey(name)) throw new FormatException($"Booster slot uses unknown sheet '{name}'.");
            slots.Add(new SlotSpec(count, weights, slot.TryGetProperty("wildcard", out var wc) && wc.GetBoolean())
            {
                RepeatSheets = slot.TryGetProperty("repeatSheets", out var rs) ? rs.EnumerateArray().Select(x => x.GetString()!).ToList() : Array.Empty<string>(),
                Pair = slot.TryGetProperty("pair", out var pa) && pa.GetBoolean(),
            });
            if (slots[^1].Pair && weights.Keys.Any(n => sheets[n].Pairs.Count == 0))
                throw new FormatException("A pair slot's sheets need \"pairs\".");
        }
        return slots;
    }

    /// <summary>A collector number, or a range of plain numbers ("1-181").</summary>
    private static IEnumerable<string> ExpandRange(string number)
    {
        var parts = number.Split('-');
        if (parts.Length == 2 && int.TryParse(parts[0], out int from) && int.TryParse(parts[1], out int to) && from <= to)
            return Enumerable.Range(from, to - from + 1).Select(n => n.ToString());
        return new[] { number };
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static List<string>? Strings(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : null;
}
