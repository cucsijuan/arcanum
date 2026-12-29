// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;
using Arcanum.Engine.Mana;

namespace Arcanum.Data.CardData;

/// <summary>A card known to the client: engine definition, support status and the imported data behind it.</summary>
/// <remarks>
/// An entry read from the card cache makes its definition the first time it is asked for (on any thread, once), so
/// startup doesn't have to make every card's.
/// </remarks>
public sealed class CardEntry : CardListing
{
    private readonly Lazy<CardDefinition> _definition;
    private readonly Lazy<CardSupport> _support;

    public CardEntry(CardDefinition definition, CardSupport support, CardRecord record)
    {
        _definition = new Lazy<CardDefinition>(definition);
        _support = new Lazy<CardSupport>(support);
        Name = definition.Name;
        Record = record;
        IsMeldResult = definition.IsMeldResult;
    }

    /// <param name="name">The definition's name (its first face's for an adventurer card).</param>
    internal CardEntry(string name, Func<CardDefinition> definition, CardSupport support, CardRecord record, bool meldResult)
    {
        IsMeldResult = meldResult;
        _definition = new Lazy<CardDefinition>(definition, LazyThreadSafetyMode.ExecutionAndPublication);
        _support = new Lazy<CardSupport>(support);
        Name = name;
        Record = record;
    }

    /// <summary>An entry whose definition and support are both made when first asked for.</summary>
    /// <param name="name">The definition's name (<see cref="CardFactory.NameOf"/>).</param>
    internal CardEntry(string name, Func<(CardDefinition Definition, CardSupport Support)> make, CardRecord record)
    {
        var made = new Lazy<(CardDefinition Definition, CardSupport Support)>(make, LazyThreadSafetyMode.ExecutionAndPublication);
        _definition = new Lazy<CardDefinition>(() => made.Value.Definition, LazyThreadSafetyMode.ExecutionAndPublication);
        _support = new Lazy<CardSupport>(() => made.Value.Support, LazyThreadSafetyMode.ExecutionAndPublication);
        Name = name;
        Record = record;
    }

    public CardDefinition Definition => _definition.Value;
    public CardSupport Support => _support.Value;
    public CardRecord Record { get; }
    public override string Name { get; }
    public override CardInfo Info => Record;
    public override bool IsSupported => Support == CardSupport.Full;

    public override IEnumerable<string> SearchNames
    {
        get
        {
            yield return Record.Name;
            if (Name != Record.Name) yield return Name;
            foreach (var face in Record.Faces) yield return face.Name;
        }
    }

    public int ManaValue => ManaCost.ManaValue;

    /// <summary>Whether it's the combined face two cards meld into (rule 712.4), known without making the definition.</summary>
    public bool IsMeldResult { get; }

    /// <summary>The definition's mana cost: a card of a single face has its record's, known without making the definition.</summary>
    public ManaCost ManaCost => IsMade || Record.Faces.Count > 0 ? Definition.ManaCost : _cost ??= CardFactory.CostOf(Record);
    private ManaCost? _cost;

    /// <summary>The definition's card types, known as <see cref="ManaCost"/> is.</summary>
    public CardType Types => IsMade || Record.Faces.Count > 0 ? Definition.Types : _types ??= TypeLine.Parse(Record.TypeLine).Types;
    private CardType? _types;

    /// <summary>
    /// Whether the card has the basic supertype. A definition takes its supertypes from the record's type lines, so a card
    /// with no such word in any of them is known not to be basic without making its definition.
    /// </summary>
    public override bool IsBasic => SaysBasic && (Definition.Supertypes & Supertype.Basic) != 0;

    /// <summary>Whether the card is a basic land (see <see cref="IsBasic"/>).</summary>
    public bool IsBasicLand => IsBasic && Definition.Is(CardType.Land);

    private bool SaysBasic => _saysBasic ??= ReadBasic();
    private bool? _saysBasic;

    private bool ReadBasic()
    {
        const string basic = nameof(Supertype.Basic);
        if (Record.TypeLine.Contains(basic, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var face in Record.Faces)
            if (face.TypeLine.Contains(basic, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Whether the definition has been made already.</summary>
    internal bool IsMade => _definition.IsValueCreated;
}

/// <summary>What to look for in <see cref="CardDatabase.Search"/>. Empty fields don't filter.</summary>
public sealed record CardQuery
{
    /// <summary>A search in the card search language (<see cref="CardSearch"/>): loose words search names.</summary>
    public string Text { get; init; } = "";

    /// <summary>Color letters (W, U, B, R, G); a card matches if it has all of them (other colors too are fine).</summary>
    public IReadOnlySet<string> Colors { get; init; } = new HashSet<string>();

    /// <summary>Only colorless cards (when no <see cref="Colors"/> are given; a card can't be colorless and colored).</summary>
    public bool Colorless { get; init; }

    /// <summary>Card types; a card matches if it has any of them.</summary>
    public CardType Types { get; init; }

    /// <summary>What a card must pass besides (the filters a game describes, <see cref="CardFacet.Test"/>).</summary>
    public IReadOnlyList<Func<CardListing, bool>> Tests { get; init; } = Array.Empty<Func<CardListing, bool>>();

    public int? ManaValueMin { get; init; }
    public int? ManaValueMax { get; init; }
    public bool SupportedOnly { get; init; }

    /// <summary>Legality key of a format; only cards legal (or restricted) there match.</summary>
    public string? LegalIn { get; init; }

    /// <summary>Set code; only cards printed in that set match.</summary>
    public string? Set { get; init; }
}

/// <summary>All cards known to the client, looked up by name. Built from a module's imported card data.</summary>
public sealed class CardDatabase : ICardDatabase, ICardCatalog
{
    private readonly Dictionary<string, CardEntry> _byName;
    private readonly List<CardEntry> _sorted;
    private readonly Dictionary<string, List<CardRecord>> _tokensByName;

    /// <param name="scripts">Card scripts by oracle id (from the content module).</param>
    /// <param name="progress">Called now and then with the records gone through and their total.</param>
    public CardDatabase(IEnumerable<CardRecord> records, IReadOnlyDictionary<string, Scripts.CardScript>? scripts = null,
        Action<int, int>? progress = null)
    {
        _byName = new Dictionary<string, CardEntry>(StringComparer.OrdinalIgnoreCase);
        _tokensByName = new Dictionary<string, List<CardRecord>>(StringComparer.OrdinalIgnoreCase);
        var all = records as IReadOnlyList<CardRecord> ?? records.ToList();
        int done = 0;
        foreach (var record in all)
        {
            if (++done % 500 == 0) progress?.Invoke(done, all.Count);
            if (record.IsToken)
            {
                if (!_tokensByName.TryGetValue(record.Name, out var tokens)) _tokensByName[record.Name] = tokens = new List<CardRecord>();
                tokens.Add(record);
                continue;
            }
            if (_byName.ContainsKey(record.Name)) continue;
            var (definition, support) = CardFactory.Create(record, scripts?.GetValueOrDefault(record.OracleId));
            _byName[record.Name] = new CardEntry(definition, support, record);
        }
        progress?.Invoke(all.Count, all.Count);
        // Meld pairs (rule 712.4): a card that melds knows the combined back face, which isn't a card of its own.
        foreach (var record in all.Where(r => r.Layout == "meld" && scripts?.GetValueOrDefault(r.OracleId)?.MeldInto is not null).ToList())
        {
            var script = scripts![record.OracleId];
            if (!_byName.TryGetValue(record.Name, out var melder) || !_byName.TryGetValue(script.MeldInto!, out var result)) continue;
            var back = result.Definition with { IsMeldResult = true };
            _byName[result.Record.Name] = new CardEntry(back, result.Support, result.Record);
            _byName[record.Name] = new CardEntry(melder.Definition with { MeldResult = back }, melder.Support, melder.Record);
        }
        // A card with several faces whose name is its first face's (an adventurer card) is also found by that name.
        foreach (var entry in _byName.Values.Where(e => e.Name != e.Record.Name).ToList())
            _byName.TryAdd(entry.Name, entry);
        // A card that creates copies of named cards knows them.
        foreach (var (key, entry) in _byName.Where(kv => kv.Value.Definition.NamedCardChoices is not null).ToList())
        {
            var (linked, support) = LinkNamedCards(entry.Definition, entry.Support, _byName);
            _byName[key] = new CardEntry(linked, support, entry.Record);
        }
        // A melded permanent's combined face is found by name (to show it) but isn't a card to list, search, collect or build with.
        _sorted = _byName.Values.Distinct().Where(e => !e.Definition.IsMeldResult).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        Sets = _sorted.SelectMany(e => e.Record.Printings)
            .GroupBy(p => p.Set, StringComparer.OrdinalIgnoreCase)
            .Select(g => new SetInfo(g.Key, g.First().SetName, g.Min(p => p.Released) ?? "", g.First().SetType, g.Count()))
            .OrderByDescending(s => s.Released, StringComparer.Ordinal).ThenBy(s => s.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// "Create a copy of the card with the chosen name": the definitions of the named cards, linked into the card that names them. It is
    /// fully supported only if they all are.
    /// </summary>
    internal static (CardDefinition Definition, CardSupport Support) LinkNamedCards(CardDefinition definition, CardSupport support,
        IReadOnlyDictionary<string, CardEntry> byName)
    {
        if (definition.NamedCardChoices is not { } names) return (definition, support);
        var found = names.Select(n => byName.TryGetValue(n, out var e) && e.Support == CardSupport.Full ? e.Definition : null).ToList();
        return (definition with { NamedCards = found.OfType<CardDefinition>().ToList() },
            found.All(d => d is not null) ? support : CardSupport.Unsupported);
    }

    /// <summary>
    /// A database whose cards are made when first asked for, each with its definition and support (a search over all of
    /// them, or <see cref="MakeDefinitionsAsync"/>, makes the rest): the same cards, lookups and order as
    /// <see cref="CardDatabase(IEnumerable{CardRecord}, IReadOnlyDictionary{string, Scripts.CardScript}?, Action{int, int}?)"/>
    /// builds, ready at once. Only the cards that meld are made now (their combined face is found from them).
    /// </summary>
    /// <param name="scriptFor">A card's script by oracle id (safe to call from any thread).</param>
    public static CardDatabase MadeOnDemand(IReadOnlyList<CardRecord> records, Func<string, Scripts.CardScript?> scriptFor)
    {
        var byName = new Dictionary<string, CardEntry>(StringComparer.OrdinalIgnoreCase);
        var tokensByName = new Dictionary<string, List<CardRecord>>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in records)
        {
            if (record.IsToken)
            {
                if (!tokensByName.TryGetValue(record.Name, out var tokens)) tokensByName[record.Name] = tokens = new List<CardRecord>();
                tokens.Add(record);
                continue;
            }
            if (byName.ContainsKey(record.Name)) continue;
            byName[record.Name] = new CardEntry(CardFactory.NameOf(record),
                () => CardFactory.Create(record, scriptFor(record.OracleId)) is var (made, support) ? LinkNamedCards(made, support, byName) : default, record);
        }
        // Meld pairs (rule 712.4), as the constructor above makes them.
        var meldResults = new HashSet<CardEntry>(ReferenceEqualityComparer.Instance);
        foreach (var record in records.Where(r => r.Layout == "meld").ToList())
        {
            if (scriptFor(record.OracleId)?.MeldInto is not { } into) continue;
            if (!byName.TryGetValue(record.Name, out var melder) || !byName.TryGetValue(into, out var result)) continue;
            var back = result.Definition with { IsMeldResult = true };
            var resultEntry = new CardEntry(back, result.Support, result.Record);
            byName[result.Record.Name] = resultEntry;
            meldResults.Add(resultEntry);
            byName[record.Name] = new CardEntry(melder.Definition with { MeldResult = back }, melder.Support, melder.Record);
        }
        foreach (var entry in byName.Values.Where(e => e.Name != e.Record.Name).ToList())
            byName.TryAdd(entry.Name, entry);
        var sorted = byName.Values.Distinct().Where(e => !meldResults.Contains(e)).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var sets = sorted.SelectMany(e => e.Record.Printings)
            .GroupBy(p => p.Set, StringComparer.OrdinalIgnoreCase)
            .Select(g => new SetInfo(g.Key, g.First().SetName, g.Min(p => p.Released) ?? "", g.First().SetType, g.Count()))
            .OrderByDescending(s => s.Released, StringComparer.Ordinal).ThenBy(s => s.Name, StringComparer.Ordinal)
            .ToList();
        return new CardDatabase(byName, sorted, tokensByName, sets, null, null);
    }

    /// <summary>A database put back together from <see cref="CardCache"/>, whose entries make their definitions when first asked.</summary>
    internal CardDatabase(Dictionary<string, CardEntry> byName, List<CardEntry> sorted, Dictionary<string, List<CardRecord>> tokensByName,
        IReadOnlyList<SetInfo> sets, IReadOnlyList<string>? nonbasicLandNames, IReadOnlyList<string>? creatureCardNames)
    {
        _byName = byName;
        _sorted = sorted;
        _tokensByName = tokensByName;
        Sets = sets;
        _nonbasicLandNames = nonbasicLandNames;
        _creatureCardNames = creatureCardNames;
    }

    // What CardCache writes: the lookups exactly as built, so reading them back needs no definition.
    internal IReadOnlyDictionary<string, CardEntry> ByName => _byName;
    internal IReadOnlyList<CardEntry> Sorted => _sorted;
    internal IReadOnlyDictionary<string, List<CardRecord>> TokensByName => _tokensByName;

    /// <summary>
    /// Makes every card's definition ahead of need, in the background, so a later search over all cards doesn't wait
    /// for them. Entries made already are skipped; the work stops early when <paramref name="cancel"/> fires.
    /// </summary>
    /// <remarks>
    /// It uses at most half the processors, so the game around it stays responsive: on a device with few of them
    /// (a handheld console), one thread of the lowest priority does it.
    /// </remarks>
    public Task MakeDefinitionsAsync(CancellationToken cancel = default) => MakeDefinitionsAsync(Environment.ProcessorCount / 2, null, cancel);

    /// <summary>
    /// Makes every card's definition not made yet on <paramref name="workers"/> threads (one: a single thread of the
    /// lowest priority), reporting how many of them are done out of how many.
    /// </summary>
    public Task MakeDefinitionsAsync(int workers, Action<int, int>? progress, CancellationToken cancel = default)
    {
        var entries = _byName.Values.Distinct().Where(e => !e.IsMade).ToList();
        int done = 0;
        void Made()
        {
            int now = Interlocked.Increment(ref done);
            if (now % 200 == 0 || now == entries.Count) progress?.Invoke(now, entries.Count);
        }
        if (workers > 1)
            return Task.Run(() =>
            {
                var options = new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = workers };
                try { Parallel.ForEach(entries, options, entry => { _ = entry.Definition; _ = entry.Support; Made(); }); }
                catch (OperationCanceledException) { }
            }, CancellationToken.None);
        var finished = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            try
            {
                foreach (var entry in entries)
                {
                    if (cancel.IsCancellationRequested) break;
                    _ = entry.Definition;
                    _ = entry.Support;
                    Made();
                }
                finished.SetResult();
            }
            catch (Exception e) { finished.SetException(e); } // as the pool's version: the task faults, the game goes on
        }) { IsBackground = true, Name = "Card definitions" };
        try { thread.Priority = ThreadPriority.Lowest; }
        catch (Exception e) when (e is PlatformNotSupportedException or ThreadStateException) { }
        thread.Start();
        return finished.Task;
    }

    /// <summary>Every set any known card was printed in, newest first.</summary>
    public IReadOnlyList<SetInfo> Sets { get; }

    public SetInfo? FindSet(string code) => Sets.FirstOrDefault(s => s.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    /// <summary>Each printing in a set with its card, in collector number order.</summary>
    public IReadOnlyList<(CardEntry Card, Printing Printing)> PrintingsIn(string set)
    {
        // Every card's printings are gone through once, the first time any set is asked for (looking through every card
        // for each set takes seconds on a slow device), and a set's are put in order the first time that set is.
        lock (_printingsLock)
        {
            if (_printingsBySet is null)
            {
                _printingsBySet = new Dictionary<string, SetPrintings>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in _sorted)
                    foreach (var printing in entry.Record.Printings)
                    {
                        if (!_printingsBySet.TryGetValue(printing.Set, out var found)) _printingsBySet[printing.Set] = found = new SetPrintings();
                        found.List.Add((entry, printing));
                    }
            }
            if (!_printingsBySet.TryGetValue(set, out var printings)) return Array.Empty<(CardEntry, Printing)>();
            if (!printings.InOrder)
            {
                var keys = printings.List.Select((x, i) => (Number: x.Printing.CollectorNumber, Index: i)).ToArray();
                Array.Sort(keys, (a, b) => OracleJsonl.CompareNumbers(a.Number, b.Number) is var c && c != 0 ? c : a.Index.CompareTo(b.Index));
                printings.List = keys.Select(k => printings.List[k.Index]).ToList();
                printings.InOrder = true;
            }
            return printings.List;
        }
    }

    IEnumerable<CardListing> ICardCatalog.Cards => _sorted;
    CardListing? ICardCatalog.Find(string name) => Find(name);
    IEnumerable<(CardListing Card, Printing Printing)> ICardCatalog.PrintingsOf(string set) => PrintingsIn(set).Select(x => ((CardListing)x.Card, x.Printing));

    private sealed class SetPrintings
    {
        public List<(CardEntry Card, Printing Printing)> List = new();
        public bool InOrder;
    }

    private readonly object _printingsLock = new();
    private Dictionary<string, SetPrintings>? _printingsBySet;

    private readonly Dictionary<string, CardDefinition> _byPrinting = new();

    /// <summary>
    /// The card's definition as printed in a set (its picture and tokens). Without a set, or when the card was never
    /// printed there, the card's default definition.
    /// </summary>
    /// <param name="foil">A foil copy: granted when the printing (or, without one, the default printing) exists in foil.</param>
    public bool TryGet(string name, string? set, string? collectorNumber, out CardDefinition definition) =>
        TryGet(name, set, collectorNumber, foil: false, out definition);

    /// <inheritdoc cref="TryGet(string, string?, string?, out CardDefinition)"/>
    public bool TryGet(string name, string? set, string? collectorNumber, bool foil, out CardDefinition definition)
    {
        if (!_byName.TryGetValue(name, out var entry)) { definition = null!; return false; }
        var printing = set is null ? null : entry.Record.FindPrinting(set, collectorNumber);
        foil &= (printing ?? entry.Record.DefaultPrinting)?.Foil == true;
        foil |= printing?.FoilOnly == true; // a printing made only in foil is always a foil
        if (printing is null && !foil) { definition = entry.Definition; return true; }
        string key = (printing?.Id ?? "default:" + entry.Record.OracleId) + (foil ? "|foil" : "");
        lock (_byPrinting)
        {
            if (!_byPrinting.TryGetValue(key, out definition!))
            {
                definition = printing is null ? entry.Definition : CardFactory.ForPrinting(entry.Definition, printing, Picture(entry.Record, printing));
                if (foil) definition = definition with { Foil = true, SpecialFoil = printing?.SpecialFoil };
                _byPrinting[key] = definition;
            }
        }
        return true;
    }

    /// <summary>
    /// The printing whose picture shows a printing: for one made only in foil, a printing of the same artwork and layout that isn't
    /// (the same set's first), so the foil is drawn by the game on the plain picture (unless the treatment has inks of its own); otherwise the printing itself.
    /// </summary>
    private static Printing Picture(CardRecord record, Printing printing)
    {
        if (!printing.FoilOnly || printing.Illustration is null || SpecialFoils.HasOwnInk(printing.SpecialFoil)) return printing;
        return record.Printings.Where(p => !p.FoilOnly && p.Illustration == printing.Illustration && SameLayout(p, printing))
            .OrderBy(p => p.Set == printing.Set ? 0 : 1).FirstOrDefault() ?? printing;
    }

    /// <summary>Frame effects and promo kinds that change what is printed on the card, not only how it shines.</summary>
    private static readonly HashSet<string> LayoutMarks = new()
    {
        "showcase", "extendedart", "shatteredglass", "fullart", "scroll", "poster", "concept", "vault", "magnified", "portrait",
        "upsidedown", "sourcematerial", "moonlitland", "imagine", "dossier",
    };

    /// <summary>Whether two printings of an artwork look the same: border, frame and layout.</summary>
    private static bool SameLayout(Printing a, Printing b) =>
        a.Border == b.Border && a.Frame == b.Frame && a.FullArt == b.FullArt && a.Textless == b.Textless
        && a.FrameEffects.Concat(a.PromoTypes).Where(LayoutMarks.Contains).ToHashSet()
            .SetEquals(b.FrameEffects.Concat(b.PromoTypes).Where(LayoutMarks.Contains));

    /// <summary>The special treatment of this printing's foils (see <see cref="SpecialFoils"/>), or null.</summary>
    public string? SpecialFoil(string name, string? set, string? collectorNumber) =>
        set is not null && _byName.TryGetValue(name, out var entry) ? entry.Record.FindPrinting(set, collectorNumber)?.SpecialFoil : null;

    /// <summary>Whether the card can be a foil copy in this printing (or, without a set, in its default printing).</summary>
    public bool CanBeFoil(string name, string? set, string? collectorNumber) =>
        _byName.TryGetValue(name, out var entry)
        && ((set is null ? null : entry.Record.FindPrinting(set, collectorNumber)) ?? entry.Record.DefaultPrinting)?.Foil == true;

    public int Count => _sorted.Count;

    private IReadOnlyList<string>? _names;

    /// <summary>Every card name, in alphabetical order (what a player may choose for "choose a card name").</summary>
    /// <remarks>A double-faced card (transforming or modal) offers either face's name, not both together (rule 712.19).</remarks>
    public IReadOnlyList<string> Names => _names ??= _sorted
        .SelectMany(e => e.Record.Layout is "transform" or "modal_dfc" && e.Record.Faces.Count == 2 ? e.Record.Faces.Select(f => f.Name) : new[] { e.Record.Name })
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    private IReadOnlyList<string>? _nonbasicLandNames;

    /// <summary>The names of nonbasic land cards (faces), for "choose a nonbasic land card name".</summary>
    public IReadOnlyList<string> NonbasicLandNames => _nonbasicLandNames ??= _sorted
        .SelectMany(e => e.Definition.BackFace is { } back ? new[] { e.Definition, back } : new[] { e.Definition })
        .Where(f => f.Is(CardType.Land) && (f.Supertypes & Supertype.Basic) == 0)
        .Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    private IReadOnlyList<string>? _creatureCardNames;

    /// <summary>The names of creature cards (faces), for "choose a creature card name".</summary>
    public IReadOnlyList<string> CreatureCardNames => _creatureCardNames ??= _sorted
        .SelectMany(e => e.Definition.BackFace is { } back ? new[] { e.Definition, back } : new[] { e.Definition })
        .Where(f => f.Is(CardType.Creature))
        .Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The dungeon cards players may venture into, from the module (<see cref="Modules.ContentModule.LoadDungeons"/>).</summary>
    public IReadOnlyList<CardDefinition> Dungeons { get; set; } = Array.Empty<CardDefinition>();

    private IReadOnlyList<string>? _artifactCardNames;

    /// <summary>The names of artifact cards (faces), left out of "choose a nonartifact, nonland card name". Read from the type lines: no definition is made.</summary>
    public IReadOnlyList<string> ArtifactCardNames => _artifactCardNames ??= _sorted
        .SelectMany(e => e.Record.Faces.Count > 0 ? e.Record.Faces.Select(f => (f.Name, f.TypeLine)) : new[] { (e.Record.Name, e.Record.TypeLine) })
        .Where(f => f.TypeLine.Split('—')[0].Contains("Artifact", StringComparison.Ordinal))
        .Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    public bool TryGet(string name, out CardDefinition definition)
    {
        if (_byName.TryGetValue(name, out var entry)) { definition = entry.Definition; return true; }
        definition = null!;
        return false;
    }

    public CardEntry? Find(string name) => _byName.GetValueOrDefault(name);

    public CardSupport SupportOf(string name) => _byName.TryGetValue(name, out var e) ? e.Support : CardSupport.Unsupported;

    public IEnumerable<CardDefinition> All => _sorted.Select(e => e.Definition);

    /// <summary>Every card's record, in the order of <see cref="All"/>, without making its definition.</summary>
    public IEnumerable<CardRecord> Records => _sorted.Select(e => e.Record);

    /// <summary>The module's curated search tags (null: none, so the values they decide aren't known).</summary>
    public SearchTags? SearchTags
    {
        get => _searchTags;
        set { _searchTags = value; _vocabulary = null; }
    }

    private SearchTags? _searchTags;
    private SearchVocabulary? _vocabulary;

    /// <summary>The tags and the promo kinds the printings have, for <c>is:</c> values.</summary>
    private SearchVocabulary Vocabulary => _vocabulary ??= new SearchVocabulary(_searchTags,
        _sorted.SelectMany(e => e.Record.Printings).SelectMany(p => p.PromoTypes).ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Makes ahead the lists read off every card the first time they're asked for (a game's card names, a search's
    /// words), for a worker thread: on slow devices the screen asking first would wait.
    /// </summary>
    public void PrepareLists()
    {
        _ = Names;
        _ = Vocabulary;
    }

    /// <summary>Reads a search in the card search language, with this database's sets for release dates.</summary>
    public CardFilter Filter(string text, SearchTerms? extra = null) => CardSearch.Parse(text, ClassicCardSearch.Instance, FindSet, extra, Vocabulary);

    public IEnumerable<CardEntry> Search(CardQuery query)
    {
        var filter = Filter(query.Text);
        return filter.Sort(Find(query, filter));
    }

    private IEnumerable<CardEntry> Find(CardQuery query, CardFilter filter)
    {
        foreach (var entry in _sorted)
        {
            var r = entry.Record;
            if (query.SupportedOnly && entry.Support != CardSupport.Full) continue;
            if (query.Types != CardType.None && (entry.Definition.Types & query.Types) == 0) continue;
            if (query.ManaValueMin is { } min && entry.ManaValue < min) continue;
            if (query.ManaValueMax is { } max && entry.ManaValue > max) continue;
            if (query.Colors.Count > 0 || query.Colorless)
            {
                bool colorMatch = query.Colors.Count > 0 ? query.Colors.All(r.Colors.Contains) : r.Colors.Count == 0;
                if (!colorMatch) continue;
            }
            if (query.LegalIn is { } format && !(r.Legalities.TryGetValue(format, out var status) && status is "legal" or "restricted")) continue;
            if (query.Set is { } set && r.FindPrinting(set) is null) continue;
            if (query.Tests.Any(test => !test(entry))) continue;
            if (!filter.Matches(entry)) continue;
            yield return entry;
        }
    }


    // ---------------------------------------------------------------- token pictures

    /// <summary>
    /// Every picture a token can be shown with: the printings of the tokens of its name with its power, toughness,
    /// colors and keyword abilities (or, when none matches, of the token printing it already shows), oldest first.
    /// </summary>
    public IReadOnlyList<TokenArt> TokenArts(CardDefinition token)
    {
        if (!_tokensByName.TryGetValue(token.Name, out var named)) return Array.Empty<TokenArt>();
        var colors = token.ColorList.OrderBy(c => c).ToList();
        bool Same(CardRecord r) => r.Power == token.Power?.ToString() && r.Toughness == token.Toughness?.ToString()
                                   && r.Colors.OrderBy(c => c).SequenceEqual(colors)
                                   && Engine.Cards.Keywords.ParseAll(r.Keywords).SetEquals(token.KeywordAbilities);
        var matching = named.Where(Same).ToList();
        if (matching.Count == 0) matching = named.Where(r => r.DefaultPrintingId == token.ImageKey || r.Printings.Any(p => p.Id == token.ImageKey)).ToList();
        return matching
            .SelectMany(r => r.Printings.Count > 0
                ? r.Printings.Select(p => new TokenArt(p.Id, p.SetName, p.Released))
                : r.DefaultPrintingId is { } id ? new[] { new TokenArt(id, "", "") } : Array.Empty<TokenArt>())
            .DistinctBy(a => a.Id)
            .OrderBy(a => a.Released, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The tokens <paramref name="card"/> creates (any face, any ability), one per kind.</summary>
    public static IReadOnlyList<CardDefinition> TokensMadeBy(CardDefinition card)
    {
        var abilities = new List<Engine.Abilities.AbilityDefinition>();
        foreach (var face in new[] { card, card.Adventure, card.BackFace })
        {
            if (face is null) continue;
            if (face.Spell is { } spell) abilities.Add(spell);
            abilities.AddRange(face.Abilities);
        }
        return abilities.SelectMany(Engine.Abilities.EffectTree.All)
            .Select(e => e switch
            {
                Engine.Abilities.CreateTokens create => create.Token,
                Engine.Abilities.Amass amass => amass.Token,
                Engine.Abilities.Recruit recruit => recruit.Token,
                Engine.Abilities.Incubate incubate => incubate.Token,
                _ => null,
            })
            .OfType<CardDefinition>()
            .DistinctBy(TokenKind)
            .ToList();
    }

    /// <summary>What tells tokens apart for their pictures: "Name|power/toughness|colors" ("Human Soldier|1/1|W").</summary>
    public static string TokenKind(CardDefinition token) =>
        $"{token.Name}|{(token.Power is { } p ? $"{p}/{token.Toughness}" : "")}|{string.Concat(token.ColorList.OrderBy(c => c))}";

    /// <summary>The card with each token it creates shown by the picture <paramref name="pick"/> gives for its kind (null keeps the picture).</summary>
    public static CardDefinition WithTokenArt(CardDefinition card, Func<CardDefinition, string?> pick)
    {
        CardDefinition Pictured(CardDefinition token) => pick(token) is { } id ? token with { ImageKey = id } : token;
        Engine.Abilities.Effect Map(Engine.Abilities.Effect effect) => effect switch
        {
            Engine.Abilities.CreateTokens create => create with { Token = Pictured(create.Token) },
            Engine.Abilities.Amass amass => amass with { Token = Pictured(amass.Token) },
            Engine.Abilities.Recruit recruit => recruit with { Token = Pictured(recruit.Token) },
            _ => effect,
        };
        T? Ability<T>(T? ability) where T : Engine.Abilities.AbilityDefinition =>
            ability is null ? null : (T)Engine.Abilities.EffectTree.Map(ability, Map);
        return card with
        {
            Spell = Ability(card.Spell),
            Abilities = card.Abilities.Select(a => Ability(a)!).ToList(),
            Adventure = card.Adventure is { } adventure ? WithTokenArt(adventure, pick) : null,
            BackFace = card.BackFace is { } back ? WithTokenArt(back, pick) : null,
        };
    }
}

/// <summary>One picture of a token: the printing's id (its image key), its set and when it came out.</summary>
public sealed record TokenArt(string Id, string SetName, string Released);
