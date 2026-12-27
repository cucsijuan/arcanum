// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;

namespace Arcanum.Games.Cards;

/// <summary>What a search term looks at: the card, and the printing (when the search is about one copy or one printing).</summary>
/// <param name="Foil">A foil copy or not (null: not known).</param>
/// <param name="Item">What the screen searches, for its own terms (<see cref="SearchTerms"/>).</param>
public sealed record SearchedCard(CardListing Card, Printing? Printing, bool? Foil, object? Item = null)
{
    public CardInfo Info => Card.Info;
}

/// <summary>A term of a search that can't be used, and why (the message ends the warning shown to the player).</summary>
public sealed class SearchTermException(string message) : Exception(message);

/// <summary>A test a search makes on a card: one term, or terms put together.</summary>
public abstract record CardTerm
{
    public static readonly CardTerm True = Is(_ => true);
    public static readonly CardTerm False = Is(_ => false);

    public abstract bool Eval(SearchedCard c);

    /// <summary>Whether it looks at the printing: the card is then found when any of its printings passes.</summary>
    public abstract bool UsesPrinting { get; }

    public static CardTerm Is(Func<SearchedCard, bool> test, bool printing = false) => new Test(test, printing);

    /// <summary>A test on the printing; a card whose printing isn't known fails it.</summary>
    public static CardTerm IsPrinting(Func<Printing, bool> test) => new Test(c => c.Printing is { } p && test(p), true);

    public static CardTerm Not(CardTerm term) => new Negated(term);

    public static CardTerm All(IReadOnlyList<CardTerm> terms) => terms.Count == 1 ? terms[0] : new Every(terms);

    public static CardTerm Any(IReadOnlyList<CardTerm> options) => options.Count == 1 ? options[0] : new Some(options);

    // ---------------------------------------------------------------- terms games make

    /// <summary>A number compared with a value ("mv&lt;=3") or with another of the card's numbers ("pow&gt;tou"); a card without it fails.</summary>
    /// <param name="fields">The card's numbers the value may name.</param>
    public static CardTerm Number(string op, string value, Func<CardListing, double?> number,
        IReadOnlyDictionary<string, Func<CardListing, double?>>? fields = null)
    {
        string compare = op == ":" ? "=" : op;
        if (fields?.GetValueOrDefault(value.ToLowerInvariant()) is { } other)
            return Is(c => number(c.Card) is { } a && other(c.Card) is { } b && Compare(a, compare, b));
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double target))
            throw new SearchTermException($"\"{value}\" isn't a number.");
        return Is(c => number(c.Card) is { } n && Compare(n, compare, target));
    }

    /// <summary>Texts that contain the value, or match it when it is a regular expression between slashes.</summary>
    /// <param name="raw">The value as typed, quotes included.</param>
    /// <param name="nameStandsFor">"~" in the value stands for the card's name.</param>
    public static CardTerm Text(string raw, Func<CardListing, IEnumerable<string>> texts, bool nameStandsFor = false)
    {
        if (raw.Length >= 2 && raw.StartsWith('/') && raw.EndsWith('/'))
        {
            Regex regex;
            try { regex = new Regex(raw[1..^1].Replace(@"\/", "/"), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50)); }
            catch (ArgumentException e) { throw new SearchTermException($"it isn't a valid regular expression ({e.Message})."); }
            return Is(c => texts(c.Card).Any(t =>
            {
                try { return regex.IsMatch(t); }
                catch (RegexMatchTimeoutException) { return false; }
            }));
        }
        string value = Unquote(raw);
        if (!nameStandsFor || !value.Contains('~')) return Is(c => texts(c.Card).Any(t => Has(t, value)));
        // "~" stands for the card's name, or "this" and its type the way current rules text names a card.
        var pieces = value.Split('~');
        var parts = pieces.Select(Regex.Escape).ToList();
        return Is(c =>
        {
            if (!texts(c.Card).Any(t => pieces.All(piece => Has(t, piece.Trim())))) return false; // cheap check first
            string self = "(?:" + string.Join("|", c.Card.SearchNames.Select(Regex.Escape)) + @"|this(?: [\w-]+)?)";
            var regex = new Regex(string.Join(self, parts), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return texts(c.Card).Any(regex.IsMatch);
        });
    }

    public static bool Compare(double a, string op, double b) => op switch
    {
        "=" or ":" => a == b,
        "!=" => a != b,
        "<" => a < b,
        "<=" => a <= b,
        ">" => a > b,
        ">=" => a >= b,
        _ => false,
    };

    public static bool Has(string haystack, string needle) => haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);

    public static string Unquote(string text) =>
        text.Length >= 2 && text.StartsWith('"') && text.EndsWith('"') ? text[1..^1] : text.Trim('"');

    // ---------------------------------------------------------------- the tree

    private sealed record Test(Func<SearchedCard, bool> Passes, bool Printed) : CardTerm
    {
        public override bool Eval(SearchedCard c) => Passes(c);
        public override bool UsesPrinting => Printed;
    }

    private sealed record Negated(CardTerm Inner) : CardTerm
    {
        public override bool Eval(SearchedCard c) => !Inner.Eval(c);
        public override bool UsesPrinting => Inner.UsesPrinting;
    }

    private sealed record Every(IReadOnlyList<CardTerm> Terms) : CardTerm
    {
        public override bool Eval(SearchedCard c) => Terms.All(t => t.Eval(c));
        public override bool UsesPrinting => Terms.Any(t => t.UsesPrinting);
    }

    private sealed record Some(IReadOnlyList<CardTerm> Options) : CardTerm
    {
        public override bool Eval(SearchedCard c) => Options.Any(t => t.Eval(c));
        public override bool UsesPrinting => Options.Any(t => t.UsesPrinting);
    }
}
