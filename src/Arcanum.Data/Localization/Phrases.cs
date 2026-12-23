// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.RegularExpressions;

namespace Arcanum.Data.Localization;

/// <summary>Finds which text of a catalog an English one was made from ("Bought {0} for {1}" for "Bought a deck for $15.00"), and says it in its language.</summary>
internal sealed partial class Phrases
{
    private readonly List<(Regex Pattern, string Translation, Regex Places)> _patterns = new();

    [GeneratedRegex(@"\{(\w+)(?:,[^}:]*)?(?::[^}]*)?\}")]
    private static partial Regex Place();

    /// <summary>A module's values have names ({card}, {price}); its other braces are mana symbols ({2}, {R}, {T}).</summary>
    [GeneratedRegex(@"\{([a-z]\w+)\}")]
    private static partial Regex ContentPlace();

    /// <param name="content">The content module's texts: those with values in them ("Selling my {card} for {price}") are phrases too.</param>
    public Phrases(Catalog catalog, Catalog? content)
    {
        // The most specific first: the ones with the most words of their own.
        var phrases = catalog.Entries.Concat(content?.Entries ?? Array.Empty<CatalogEntry>()).Where(e => e.Context == Loc.PhraseContext).Select(e => (Entry: e, Places: Place()))
            .Concat(content?.Entries.Where(e => e.Context != Loc.PhraseContext && ContentPlace().IsMatch(e.Source)).Select(e => (Entry: e, Places: ContentPlace())) ?? Array.Empty<(CatalogEntry, Regex)>());
        foreach (var (entry, places) in phrases.Where(p => p.Entry.Translated).OrderByDescending(p => p.Places.Replace(p.Entry.Source, "").Length))
            Add(entry.Source, entry.Translations[0], places);
    }

    private void Add(string source, string translation, Regex places)
    {
        var pattern = new StringBuilder("^");
        int at = 0;
        foreach (Match value in places.Matches(source))
        {
            pattern.Append(Regex.Escape(Plain(source[at..value.Index]))).Append($"(?<v{value.Groups[1].Value}>.+?)");
            at = value.Index + value.Length;
        }
        pattern.Append(Regex.Escape(Plain(source[at..]))).Append('$');
        _patterns.Add((new Regex(pattern.ToString(), RegexOptions.CultureInvariant | RegexOptions.Singleline), translation, places));
    }

    /// <summary>The translation with its values in place; doubled braces ("{{T}}") are single ones, and never values.</summary>
    private static string Say(string translation, Regex places, MatchEvaluator value)
    {
        var said = new StringBuilder();
        int at = 0;
        foreach (Match place in places.Matches(translation))
        {
            said.Append(Plain(translation[at..place.Index])).Append(value(place));
            at = place.Index + place.Length;
        }
        return said.Append(Plain(translation[at..])).ToString();
    }

    private static string Plain(string template) => template.Replace("{{", "{").Replace("}}", "}");

    /// <summary>The text in the catalog's language, its values as they were written (themselves translated when they are phrases too); null when no text matches.</summary>
    public string? Translate(string text)
    {
        lock (_said)
        {
            if (_said.TryGetValue(text, out var known)) return known;
            if (_said.Count > 2000) _said.Clear();
            return _said[text] = Find(text, 0);
        }
    }

    private readonly Dictionary<string, string?> _said = new();

    /// <summary>A value of a phrase: a phrase itself, a word of the catalogs, or left as it is (a name, a number).</summary>
    private string Value(string text, int depth) => Loc.Word(text) ?? (depth < 3 && text.Contains(' ') ? Find(text, depth + 1) : null) ?? text;

    private string? Find(string text, int depth)
    {
        // A card's question comes after its name ("Night Vigil: Draw a card?").
        int colon = text.IndexOf(": ", StringComparison.Ordinal);
        var (name, asked) = colon > 0 ? (text[..(colon + 2)], text[(colon + 2)..]) : ("", "");
        if (asked.Length > 0 && Loc.Word(asked) is { } question) return name + question;
        foreach (var (pattern, translation, places) in _patterns)
            if (pattern.Match(text) is { Success: true } match)
                return Say(translation, places, m => Value(match.Groups["v" + m.Groups[1].Value].Value, depth));
        return asked.Length > 0 && depth < 3 && Find(asked, depth + 1) is { } rest ? name + rest : null;
    }
}
