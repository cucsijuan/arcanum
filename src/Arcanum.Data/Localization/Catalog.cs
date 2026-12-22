// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Arcanum.Data.Localization;

/// <summary>A text of a catalog: its context (null: none), its English source and plural, and its translations (one, or one per plural form).</summary>
public sealed record CatalogEntry(string? Context, string Source, string? Plural, IReadOnlyList<string> Translations)
{
    /// <summary>The comment lines before the entry ("#: file", "#, fuzzy", a note), kept as they are.</summary>
    public IReadOnlyList<string> Comments { get; init; } = Array.Empty<string>();

    /// <summary>Marked by the translation tools as a guess from a similar text: not shown until somebody looks at it.</summary>
    public bool Fuzzy => Comments.Any(c => c.StartsWith("#,") && c.Contains("fuzzy"));

    public bool Translated => !Fuzzy && Translations.Count > 0 && Translations.All(t => t.Length > 0);
}

/// <summary>The texts of a language, read from a gettext file (.po). The English text in the code is the key.</summary>
public sealed class Catalog
{
    private readonly Dictionary<(string?, string), CatalogEntry> _entries = new();
    private readonly Func<long, int> _pluralForm;

    public string Language { get; }
    public IReadOnlyDictionary<string, string> Headers { get; }
    public IReadOnlyCollection<CatalogEntry> Entries => _entries.Values;

    /// <summary>The language's own name ("Español"), from the header X-Language-Name.</summary>
    public string Name => Headers.GetValueOrDefault("X-Language-Name", Language);

    /// <summary>Complete enough to be offered to players (header X-Offered: yes); otherwise only for testing.</summary>
    public bool Offered => Headers.GetValueOrDefault("X-Offered") == "yes";

    private Catalog(IEnumerable<CatalogEntry> entries)
    {
        var headers = new Dictionary<string, string>();
        foreach (var entry in entries)
        {
            if (entry.Source.Length == 0 && entry.Context is null)
            {
                foreach (var line in entry.Translations.FirstOrDefault("").Split('\n'))
                    if (line.IndexOf(':') is > 0 and var colon) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
            else if (!_entries.TryAdd((entry.Context, entry.Source), entry)) throw new FormatException($"Twice in the catalog: \"{entry.Source}\"");
        }
        Headers = headers;
        Language = headers.GetValueOrDefault("Language", "");
        _pluralForm = PluralForms(Language);
    }

    public string? Find(string? context, string source) =>
        _entries.TryGetValue((context, source), out var entry) && entry.Translated ? entry.Translations[0] : null;

    public string? FindPlural(string? context, string source, long count)
    {
        if (!_entries.TryGetValue((context, source), out var entry) || !entry.Translated) return null;
        return entry.Translations[Math.Min(_pluralForm(count), entry.Translations.Count - 1)];
    }

    /// <summary>Which plural form a number takes, by language (the rules the .po header Plural-Forms states for each).</summary>
    private static Func<long, int> PluralForms(string language) => language.Split('_', '-')[0] switch
    {
        "ja" or "ko" or "zh" => _ => 0,
        "fr" => n => n > 1 ? 1 : 0,
        "pl" => n => n == 1 ? 0 : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? 1 : 2,
        "ru" or "uk" => n => n % 10 == 1 && n % 100 != 11 ? 0 : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? 1 : 2,
        _ => n => n == 1 ? 0 : 1,
    };

    public static Catalog Parse(string text) => new(Read(text));

    /// <summary>The entries of a .po file in order, the header (an empty source) included; obsolete ones (#~) are left out.</summary>
    public static List<CatalogEntry> Read(string text)
    {
        var entries = new List<CatalogEntry>();
        var comments = new List<string>();
        string? context = null, source = null, plural = null;
        var translations = new List<StringBuilder>();
        StringBuilder? current = null;
        Action? close = null;

        void Finish()
        {
            close?.Invoke();
            close = null;
            current = null;
            if (source is not null)
                entries.Add(new CatalogEntry(context, source, plural, translations.Select(t => t.ToString()).ToList()) { Comments = comments.ToList() });
            if (source is not null) comments.Clear();
            (context, source, plural) = (null, null, null);
            translations.Clear();
        }
        void Begin(string rest, Action<string> set)
        {
            close?.Invoke();
            var value = current = new StringBuilder(Unquote(rest));
            close = () => set(value.ToString());
        }

        int number = 0;
        foreach (var raw in text.Split('\n'))
        {
            number++;
            var line = raw.Trim();
            if (line.Length == 0) { Finish(); continue; }
            if (line[0] == '#')
            {
                if (source is not null || current is not null) Finish();
                if (!line.StartsWith("#~")) comments.Add(line);
            }
            else if (line[0] == '"') (current ?? throw new FormatException($"Line {number}: text outside an entry")).Append(Unquote(line));
            else if (line.StartsWith("msgctxt ")) { Finish(); Begin(line[8..], v => context = v); }
            else if (line.StartsWith("msgid_plural ")) Begin(line[13..], v => plural = v);
            else if (line.StartsWith("msgid "))
            {
                close?.Invoke();
                close = null;
                if (source is not null) Finish();
                Begin(line[6..], v => source = v);
            }
            else if (line.StartsWith("msgstr"))
            {
                close?.Invoke();
                close = null;
                translations.Add(current = new StringBuilder(Unquote(line[(line.IndexOf(' ') + 1)..])));
            }
            else throw new FormatException($"Line {number}: {line}");
        }
        Finish();
        return entries;
    }

    private static string Unquote(string quoted)
    {
        quoted = quoted.Trim();
        if (quoted.Length < 2 || quoted[0] != '"' || quoted[^1] != '"') throw new FormatException($"Not a quoted text: {quoted}");
        var text = new StringBuilder(quoted.Length);
        for (int i = 1; i < quoted.Length - 1; i++)
            text.Append(quoted[i] != '\\' ? quoted[i] : quoted[++i] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', var c => c });
        return text.ToString();
    }

    public static string Quote(string text) =>
        "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\t", "\\t").Replace("\r", "\\r") + "\"";

    /// <summary>What is wrong with a translation's values (a number the source doesn't have, a brace left open), or null.</summary>
    public static string? Problem(CatalogEntry entry)
    {
        if (!entry.Translated || !entry.Comments.Any(c => c.StartsWith("#,") && c.Contains("csharp-format"))) return null;
        var most = entry.Plural ?? entry.Source;
        int values = Enumerable.Range(0, 32).LastOrDefault(i => most.Contains($"{{{i}"), -1) + 1;
        foreach (var translation in entry.Translations)
        {
            try { _ = string.Format(CultureInfo.InvariantCulture, translation, Enumerable.Repeat((object)new Anything(), values).ToArray()); }
            catch (FormatException) { return $"\"{translation}\" doesn't fit \"{most}\""; }
        }
        return null;
    }

    /// <summary>A value that takes any format (numbers' and dates').</summary>
    private sealed class Anything : IFormattable
    {
        public string ToString(string? format, IFormatProvider? provider) => "";
    }
}
