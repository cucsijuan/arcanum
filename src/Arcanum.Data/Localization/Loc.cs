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

    private static Catalog? _catalog;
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
        if (catalog is null) return;
        try { _culture = CultureInfo.GetCultureInfo(catalog.Language.Replace('_', '-')); }
        catch (CultureNotFoundException) { } // (a device without the languages' data)
    }

    public static string T(string text) => Shown(_catalog?.Find(null, text) ?? text);
    public static string T(TextTemplate text) => Format(_catalog?.Find(null, text.Template), text);

    /// <summary>A text whose translation depends on where it is ("Play" a game, "Play" a card): <paramref name="context"/> tells them apart.</summary>
    public static string C(string context, string text) => Shown(_catalog?.Find(context, text) ?? text);
    public static string C(string context, TextTemplate text) => Format(_catalog?.Find(context, text.Template), text);

    /// <summary>A text that changes with a number. Both start with the same values in the same order.</summary>
    public static string N(long count, TextTemplate one, TextTemplate many) =>
        _catalog?.FindPlural(null, one.Template, count) is { } translation ? Format(translation, many, count == 1 ? one : many) : Format(null, count == 1 ? one : many);

    private static string Format(string? translation, TextTemplate text, TextTemplate? english = null)
    {
        english ??= text;
        if (translation is null) return Shown(string.Format(Culture, english.Template, english.Values));
        try { return Shown(string.Format(Culture, translation, text.Values)); }
        catch (FormatException) { return string.Format(Culture, english.Template, english.Values); } // a broken translation never breaks a screen
    }

    private static string Shown(string text) => _test ? $"[[{text}]]" : text;
}
