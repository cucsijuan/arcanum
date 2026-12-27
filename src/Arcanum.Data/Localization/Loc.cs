// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;

namespace Arcanum.Data.Localization;

/// <summary>
/// The texts shown to the player, in their language. The English text stays in the code and is the key: Loc.T("Settings"),
/// Loc.T($"Pack {n} of {total}"), Loc.N(n, $"{n} card", $"{n} cards"). A text without a translation shows in English.
/// tools/ExtractTexts gathers them into locale/arcanum.pot, so they must be written in the call, not in a variable.
/// Names (players, decks, cards) and text for logs aren't translated.
/// </summary>
public static class Loc
{
    /// <summary>A made-up language for testing: every text that goes through here shows [[like this]], so what is left out stands out.</summary>
    public const string Test = "test";

    /// <summary>The context the texts for <see cref="Said"/> have in the catalogs.</summary>
    internal const string PhraseContext = "phrase";

    /// <summary>The translation of an English word or text of the phrases or of the module; null without one.</summary>
    internal static string? Word(string text) => _catalog?.Find(PhraseContext, text) ?? _content?.Find(PhraseContext, text) ?? _content?.Find(null, text);

    private static Catalog? _catalog, _content;
    private static Lazy<Phrases>? _phrases;
    private static bool _test;
    private static CultureInfo? _culture;

    /// <summary>The language shown ("en" without a catalog).</summary>
    public static string Language => _test ? Test : _catalog?.Language ?? "en";

    /// <summary>How numbers and dates are written: the language's way, or this device's in English.</summary>
    public static CultureInfo Culture => _culture ?? CultureInfo.CurrentCulture;

    /// <summary>Shows the texts of <paramref name="catalog"/> from now on (null: English). What is on screen isn't redrawn.</summary>
    public static void Use(Catalog? catalog, bool test = false)
    {
        (_catalog, _test, _culture) = (catalog, test, null);
        FindPhrases();
        if (catalog is null) return;
        try { _culture = CultureInfo.GetCultureInfo(catalog.Language.Replace('_', '-')); }
        catch (CultureNotFoundException) { } // (a device without the languages' data)
    }

    /// <summary>The texts of the content module in the same language (its locale/&lt;language&gt;.po; null: none).</summary>
    public static void UseContent(Catalog? catalog)
    {
        _content = catalog;
        FindPhrases();
    }

    private static void FindPhrases()
    {
        var (catalog, content) = (_catalog, _content);
        _phrases = catalog is null ? null : new Lazy<Phrases>(() => new Phrases(catalog, content));
    }

    /// <summary>A text of the content module (an event's name, a regular's message): the module brings its translations.</summary>
    public static string Content(string text) => text.Length == 0 ? text : Shown(_content?.Find(null, text) ?? text);

    /// <summary>
    /// A text kept or received in English ("Won 2 boosters": the career's news, which the career service compares; another
    /// player's device): it is matched with the English texts of the catalog, values and all, and shown in the player's
    /// language. The English text shows when none matches. tools/ExtractTexts finds those texts in src/.
    /// </summary>
    public static string Said(string text) => text.Length == 0 ? text : Shown(Word(text) ?? _phrases?.Value.Translate(text) ?? text);

    /// <summary>A text's translation: the game's own, or else the module's (a game that comes in a module has its texts there).</summary>
    private static string? Find(string? context, string text) => _catalog?.Find(context, text) ?? _content?.Find(context, text);

    public static string T(string text) => Shown(Find(null, text) ?? text);
    public static string T(TextTemplate text) => Format(Find(null, text.Template), text);

    /// <summary>A text whose translation depends on where it is ("Play" a game, "Play" a card): <paramref name="context"/> tells them apart.</summary>
    public static string C(string context, string text) => Shown(Find(context, text) ?? text);
    public static string C(string context, TextTemplate text) => Format(Find(context, text.Template), text);

    /// <summary>A text that changes with a number. Both start with the same values in the same order.</summary>
    public static string N(long count, TextTemplate one, TextTemplate many) =>
        (_catalog?.FindPlural(null, one.Template, count) ?? _content?.FindPlural(null, one.Template, count)) is { } translation ? Format(translation, many, count == 1 ? one : many) : Format(null, count == 1 ? one : many);

    private static string Format(string? translation, TextTemplate text, TextTemplate? english = null)
    {
        english ??= text;
        if (translation is null) return Shown(string.Format(Culture, english.Template, english.Values));
        try { return Shown(string.Format(Culture, translation, text.Values)); }
        catch (FormatException) { return string.Format(Culture, english.Template, english.Values); } // a broken translation never breaks a screen
    }

    private static string Shown(string text) => _test ? $"[[{text}]]" : text;
}
