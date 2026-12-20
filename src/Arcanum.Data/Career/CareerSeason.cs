// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;

namespace Arcanum.Data.Career;

/// <summary>
/// The season: changes to the store's calendar and prices over the career's days, published without a release (the
/// career service serves the current file; the content module has the one it shipped with). Each change applies from
/// its first day (to its last, when it has one), in the order they are listed. Days already played must never change:
/// careers are replayed from their journals with the season, so new changes only start in the future
/// (<see cref="ChangedPast"/> checks a new file against the published one). The week's featured set comes from the
/// season's <see cref="Rotation"/> (from its first Monday on; the content's list before it), unless a change features another.
/// </summary>
public sealed record CareerSeason
{
    /// <summary>The newest file layout this game understands (2: the weekly rotation).</summary>
    public const int Schema = 2;

    public static readonly CareerSeason None = new();

    /// <summary>The file layout; a newer one than <see cref="Schema"/> needs a newer game.</summary>
    public int SchemaVersion { get; init; } = Schema;

    /// <summary>Changes in the order they apply.</summary>
    public IReadOnlyList<SeasonChange> Changes { get; init; } = Array.Empty<SeasonChange>();

    /// <summary>
    /// The weekly rotations of featured sets, oldest first: each runs from its Monday until the next one starts, one set
    /// a week in its order, starting over at the end.
    /// </summary>
    public IReadOnlyList<SeasonRotation> Rotation { get; init; } = Array.Empty<SeasonRotation>();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static CareerSeason Parse(string json)
    {
        var season = JsonSerializer.Deserialize<CareerSeason>(json, Options) ?? throw new FormatException("Empty season file.");
        if (season.SchemaVersion > Schema) throw new FormatException($"The season file needs a newer game (layout {season.SchemaVersion}).");
        foreach (var change in season.Changes)
        {
            if (change.From == default) throw new FormatException("Every season change needs its first day (\"from\").");
            if (change.Until is { } until && until < change.From) throw new FormatException($"The change from {change.From:yyyy-MM-dd} ends before it starts.");
            if (change.Events.Any(e => string.IsNullOrWhiteSpace(e.Id) || string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.When)))
                throw new FormatException($"An event of the change from {change.From:yyyy-MM-dd} needs an id, a name and when it happens.");
        }
        for (int i = 0; i < season.Rotation.Count; i++)
        {
            var rotation = season.Rotation[i];
            if (rotation.From.DayOfWeek != DayOfWeek.Monday) throw new FormatException($"The rotation from {rotation.From:yyyy-MM-dd} must start on a Monday.");
            if (rotation.Sets.Count == 0 || rotation.Sets.Any(string.IsNullOrWhiteSpace)) throw new FormatException($"The rotation from {rotation.From:yyyy-MM-dd} needs its sets.");
            if (i > 0 && rotation.From <= season.Rotation[i - 1].From) throw new FormatException("The rotations must be in the order they start, each on its own Monday.");
        }
        return season;
    }

    /// <summary>The season as its file (every field written, so it reads back the same).</summary>
    /// A season without a rotation keeps the first layout, so games that don't know rotations still read it.
    public string ToJson() => JsonSerializer.Serialize(this with { SchemaVersion = Rotation.Count > 0 ? 2 : 1 }, new JsonSerializerOptions(Options)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    });

    /// <summary>What's wrong with the season for a content module's career (sets, booster kinds, decks and events it names).</summary>
    /// <param name="formats">The module's format ids (null: not checked).</param>
    public IReadOnlyList<string> Problems(CareerContent content, IReadOnlyDictionary<string, Limited.SetDefinition> sets, ICollection<string> decks,
        ICollection<string>? formats = null)
    {
        var problems = new List<string>();
        var known = content.Events.Select(e => e.Id).ToHashSet();
        bool Sold(string set) => content.Sets.Contains(set, StringComparer.OrdinalIgnoreCase) && sets.TryGetValue(set, out var s) && s.Booster is not null;
        foreach (var rotation in Rotation)
            foreach (var set in rotation.Sets.Where(s => !Sold(s)).Distinct())
                problems.Add($"rotation from {rotation.From:yyyy-MM-dd}: the store doesn't sell boosters of '{set}'.");
        // Every set that can be featured: the content's list (before the first rotation) and the rotations'.
        var featurable = content.Featured.Concat(Rotation.SelectMany(r => r.Sets)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var change in Changes)
        {
            string at = $"change from {change.From:yyyy-MM-dd}";
            if (change.Featured is { } featured && !Sold(featured)) problems.Add($"{at}: the store doesn't sell boosters of the featured set '{featured}'.");
            if (change.BoosterPrice is < 0) problems.Add($"{at}: a booster price can't be negative.");
            foreach (var (kind, price) in change.BoosterPrices)
                if (!content.BoosterPrices.ContainsKey(kind) || price < 0) problems.Add($"{at}: the store has no '{kind}' boosters to price (or the price is negative).");
            foreach (var id in change.Cancel.Where(id => !known.Contains(id))) problems.Add($"{at}: there is no event '{id}' to cancel.");
            foreach (var e in change.Events)
            {
                known.Add(e.Id);
                string where = $"{at}, event '{e.Id}'";
                bool date = DateOnly.TryParseExact(e.When, "yyyy-MM-dd", out var day);
                if (!CareerRules.ValidWhen(e.When))
                    problems.Add($"{where}: \"when\" must be \"daily\", a day of the week, a weekday of the month (\"thirdSaturday\", \"lastSunday\") or a date (2026-10-24), or several of them separated by commas.");
                if (e.Months.Any(m => m is < 1 or > 12)) problems.Add($"{where}: its months must be 1 to 12.");
                if (date && (day < change.From || change.Until is { } until && day > until)) problems.Add($"{where}: its date is outside the change's days.");
                if (e.Kind is not (CareerRules.Draft or CareerRules.Constructed or CareerRules.Commander)) problems.Add($"{where}: unknown kind '{e.Kind}'.");
                if (e.Kind == CareerRules.Draft && !e.Set.Equals("featured", StringComparison.OrdinalIgnoreCase) && !Sold(e.Set))
                    problems.Add($"{where}: the store doesn't sell boosters of '{e.Set}'.");
                if (!string.IsNullOrEmpty(e.Format))
                {
                    if (e.Kind != CareerRules.Constructed) problems.Add($"{where}: only constructed events take a format.");
                    else if (formats is not null && !formats.Contains(e.Format)) problems.Add($"{where}: the module has no format '{e.Format}'.");
                }
                if (e.Kind == CareerRules.Commander && e.Decks.Count == 0) problems.Add($"{where}: Commander events need the computer players' \"decks\".");
                foreach (var deck in e.Decks.Where(d => !decks.Contains(d))) problems.Add($"{where}: there is no deck '{deck}'.");
                // 0 rounds: Swiss rounds by attendance.
                if (e.Players < 2 || e.Rounds < 0 || e.BestOf < 1 || e.Entry < 0) problems.Add($"{where}: players, rounds, best of or entry make no sense.");
                if (e.Prizes.Count == 0) problems.Add($"{where}: it has no prizes.");
                if (content.GiftDecks.Count == 0 && e.Prizes.Concat(e.Online?.Prizes ?? Array.Empty<PrizeSpec>()).Any(p => p.GiftDeck))
                    problems.Add($"{where}: a prize gives a gift deck, but the content has no gift decks.");
                foreach (var item in e.Prizes.Concat(e.Online?.Prizes ?? Array.Empty<PrizeSpec>()).SelectMany(p => p.Sealed))
                {
                    bool own = !item.Set.Equals("featured", StringComparison.OrdinalIgnoreCase) && !item.Set.Equals("event", StringComparison.OrdinalIgnoreCase);
                    if (item.Count < 1) problems.Add($"{where}: a prize gives at least one booster of a kind.");
                    if (own && !(sets.TryGetValue(item.Set, out var set) && set.BoosterOf(string.IsNullOrEmpty(item.Kind) ? null : item.Kind) is not null))
                        problems.Add($"{where}: there are no '{item.Set}' {(item.Kind.Length > 0 ? item.Kind + " " : "")}boosters to give.");
                    // The featured set changes week to week: every set that can be featured must have that kind.
                    if (!own && item.Kind.Length > 0)
                        foreach (var code in featurable.Where(c => !(sets.TryGetValue(c, out var f) && f.BoosterOf(item.Kind) is not null)))
                            problems.Add($"{where}: '{code}' can be featured but has no {item.Kind} boosters to give.");
                }
                if (e.Online is { } online)
                {
                    if (online.Starts.Count == 0) problems.Add($"{where}: an online event needs its start times.");
                    foreach (var start in online.Starts.Where(t => !TimeOnly.TryParseExact(t, "HH:mm", out _)))
                        problems.Add($"{where}: start time '{start}' must be like 20:00 (UTC).");
                    if (online.Starts.Distinct().Count() != online.Starts.Count) problems.Add($"{where}: a start time is repeated.");
                    if (online.CheckIn is < 5 or > 240) problems.Add($"{where}: check-in must open between 5 and 240 minutes before the start.");
                    if (online.OfflineScale is < 0 or > 1) problems.Add($"{where}: the offline share of the prizes must be between 0 and 100%.");
                }
            }
        }
        return problems;
    }

    /// <summary>The store's calendar on a day: the content's events with the changes in force.</summary>
    public IReadOnlyList<EventSpec> Events(CareerContent content, DateOnly day)
    {
        var events = content.Events.ToList();
        foreach (var change in On(day))
        {
            events.RemoveAll(e => change.Cancel.Contains(e.Id, StringComparer.Ordinal));
            foreach (var added in change.Events)
            {
                int at = events.FindIndex(e => e.Id == added.Id);
                if (at >= 0) events[at] = added; else events.Add(added);
            }
        }
        return events;
    }

    /// <summary>The week's featured set (the rotation's, weeks from Monday), unless a change features another.</summary>
    public string FeaturedSet(CareerContent content, DateOnly day) =>
        On(day).LastOrDefault(c => c.Featured is { Length: > 0 })?.Featured ?? RotationSet(content, day);

    /// <summary>The set the rotation features in the week of a day: the season's rotation started by then, else the content's list.</summary>
    public string RotationSet(CareerContent content, DateOnly day) => RotationOn(day) is { } rotation
        ? rotation.Sets[(day.DayNumber - rotation.From.DayNumber) / 7 % rotation.Sets.Count]
        : content.Featured[day.DayNumber / 7 % content.Featured.Count];

    /// <summary>The season's rotation in force on a day (null: the content's list).</summary>
    public SeasonRotation? RotationOn(DateOnly day) => Rotation.LastOrDefault(r => r.From <= day);

    /// <summary>A booster kind's price on a day (null or empty: play or draft boosters).</summary>
    public int BoosterPrice(CareerContent content, string? kind, DateOnly day)
    {
        int price = string.IsNullOrEmpty(kind) ? content.BoosterPrice : content.BoosterPrices.GetValueOrDefault(kind);
        foreach (var change in On(day))
        {
            if (string.IsNullOrEmpty(kind)) price = change.BoosterPrice ?? price;
            else if (change.BoosterPrices.TryGetValue(kind, out var changed)) price = changed;
        }
        return price;
    }

    /// <summary>The drop a change puts on a day (its first day), the last such change winning; null: the schedule's.</summary>
    public string? DropOn(DateOnly day) => Changes.LastOrDefault(c => c.From == day && c.Drop is not null)?.Drop;

    /// <summary>The changes in force on a day.</summary>
    public IEnumerable<SeasonChange> On(DateOnly day) => Changes.Where(c => c.From <= day && (c.Until is not { } until || day <= until));

    /// <summary>
    /// Why <paramref name="next"/> can't replace this published season on <paramref name="today"/>: the days before
    /// tomorrow must stay as they were (null when they do).
    /// </summary>
    public string? ChangedPast(CareerSeason next, DateOnly today)
    {
        // The rotations started by today stay as they were (a new order starts on a later Monday).
        string Started(CareerSeason season) => JsonSerializer.Serialize(season.Rotation.Where(r => r.From <= today), Options);
        if (Started(this) != Started(next)) return "The rotation of the weeks already played would change; a new rotation starts on a Monday after today.";
        // Every day up to today must have the same changes in force, in the same order.
        var first = Changes.Concat(next.Changes).Select(c => c.From).DefaultIfEmpty(today).Min();
        for (var day = first; day <= today; day = day.AddDays(1))
        {
            var before = JsonSerializer.Serialize(On(day).ToList(), Options);
            var after = JsonSerializer.Serialize(next.On(day).ToList(), Options);
            if (before != after) return $"{day:yyyy-MM-dd} would change (it has already been played); changes must start tomorrow or later.";
        }
        return null;
    }
}

/// <summary>A change to the store from a day on.</summary>
/// <param name="From">The first day it applies (UTC).</param>
/// <param name="Until">The last day it applies (null: from then on).</param>
public sealed record SeasonChange(DateOnly From, DateOnly? Until = null)
{
    /// <summary>Events added to the calendar, or replacing the event with the same id.</summary>
    public IReadOnlyList<EventSpec> Events { get; init; } = Array.Empty<EventSpec>();

    /// <summary>Ids of events taken off the calendar.</summary>
    public IReadOnlyList<string> Cancel { get; init; } = Array.Empty<string>();

    /// <summary>The featured set instead of the weekly rotation.</summary>
    public string? Featured { get; init; }

    /// <summary>The price of play or draft boosters, in cents.</summary>
    public int? BoosterPrice { get; init; }

    /// <summary>Prices of the other booster kinds the store sells ("set", "collector"), in cents.</summary>
    public IReadOnlyDictionary<string, int> BoosterPrices { get; init; } = new Dictionary<string, int>();

    /// <summary>A line for the store's news while it applies.</summary>
    public string? News { get; init; }

    /// <summary>The drop shop's drop on the change's first day (a drop's id) instead of the schedule's; "" for no drop that day.</summary>
    public string? Drop { get; init; }
}

/// <summary>A weekly rotation of featured sets.</summary>
/// <param name="From">The Monday its first set is featured (UTC).</param>
/// <param name="Sets">The sets, one a week in this order, starting over at the end (a set may come more than once).</param>
public sealed record SeasonRotation(DateOnly From, IReadOnlyList<string> Sets)
{
    // Compared by its sets, not the list instance (the published season is checked against a new one).
    public bool Equals(SeasonRotation? other) => other is not null && From == other.From && Sets.SequenceEqual(other.Sets);
    public override int GetHashCode() => HashCode.Combine(From, Sets.Count);
}
