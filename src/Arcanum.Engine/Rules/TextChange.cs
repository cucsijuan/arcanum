using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Arcanum.Engine.Cards;

namespace Arcanum.Engine.Rules;

/// <summary>One text change: every instance of a word replaced with another; for good, or until end of turn.</summary>
public sealed record TextReplacement(string From, string To, bool UntilEndOfTurn = false);

/// <summary>
/// Text-changing effects (rule 612): "change the text of that creature by replacing all instances of one creature type with
/// another". Every word naming that creature type in the object's characteristics and abilities (its subtypes, the filters and
/// tokens of its abilities, its rules text) is replaced; its name is not (rule 612.2a). "One color word with another or one basic land type
/// with another" works the same way: color words also stand in filters and tokens as letters ("W") and in keywords ("protection from white");
/// a basic land type also stands in landwalk and landcycling, and gives the land its mana ability (rule 305.6). The object's own colors and
/// mana symbols aren't text.
/// </summary>
public static class TextChange
{
    /// <summary>The definition with each change applied in order, or the same definition when none applies.</summary>
    public static CardDefinition Apply(CardDefinition definition, IReadOnlyList<TextReplacement> changes)
    {
        var result = definition;
        foreach (var (from, to, _) in changes)
        {
            var name = definition.Name;
            var memo = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
            bool color = Letters.ContainsKey(from), land = LandMana.ContainsKey(from);
            Func<string, string, string, string> replace = color ? ReplaceColor : land ? ReplaceLandType : ReplaceWord;
            string Words(string s) => s.Length == 0 ? s
                : color && s == Letters[from] ? Letters[to]
                // A card named with the word itself (a basic land, a token): the word in its subtypes and text is still that word.
                : name == from ? replace(s, from, to)
                : string.Join(name, s.Split(name).Select(part => replace(part, from, to)));
            // Keywords such as "protection from white" or "islandwalk" given by an ability.
            Keyword Keywords(Keyword k) => (color || land) && k.ToString() is var text && text.Contains(from, StringComparison.Ordinal)
                && Enum.TryParse<Keyword>(text.Replace(from, to), out var other) ? other : k;
            var changed = (CardDefinition)Rewrite(result, new Rewriter(Words, Keywords, color || land), memo, isRoot: true);
            if (land && !ReferenceEquals(changed, result) && result.Is(CardType.Land) && result.Subtypes.Contains(from))
            {
                // The mana ability the land type gave goes with it.
                var (lost, gained) = (LandMana[from], LandMana[to]);
                changed = changed with { TapForMana = result.TapForMana.Select(m => m == lost ? gained : m).Distinct().ToList(), Subtypes = changed.Subtypes.Distinct().ToList() };
            }
            result = changed;
        }
        return result;
    }

    /// <summary>Whether replacing this word would change anything in the definition's text.</summary>
    public static bool Mentions(CardDefinition definition, string word, string other) =>
        !ReferenceEquals(Apply(definition, new[] { new TextReplacement(word, other) }), definition);

    private static readonly Dictionary<string, string> Letters = new() { ["White"] = "W", ["Blue"] = "U", ["Black"] = "B", ["Red"] = "R", ["Green"] = "G" };

    private static readonly Dictionary<string, Mana.ManaType> LandMana = new()
    {
        ["Plains"] = Mana.ManaType.White, ["Island"] = Mana.ManaType.Blue, ["Swamp"] = Mana.ManaType.Black, ["Mountain"] = Mana.ManaType.Red, ["Forest"] = Mana.ManaType.Green,
    };

    /// <summary>How a value is rewritten: its strings, its keywords, and whether names are left alone (a color word or land type that is part of a card's name).</summary>
    private sealed record Rewriter(Func<string, string> Words, Func<Keyword, Keyword> Keywords, bool KeepsNames);

    /// <summary>"White", "nonwhite", "protection from white": the case of the word stays.</summary>
    private static string ReplaceColor(string s, string from, string to) =>
        !s.Contains(from, StringComparison.OrdinalIgnoreCase) || s.StartsWith("http", StringComparison.Ordinal) ? s
            : Regex.Replace(s, $@"\b(non-?)?({from})\b", m => m.Groups[1].Value + (char.IsUpper(m.Groups[2].Value[0]) ? to : to.ToLowerInvariant()), RegexOptions.IgnoreCase);

    /// <summary>"Island", "Islands", "islandwalk", "Islandcycling".</summary>
    private static string ReplaceLandType(string s, string from, string to) =>
        !s.Contains(from, StringComparison.OrdinalIgnoreCase) || s.StartsWith("http", StringComparison.Ordinal) ? s
            : Regex.Replace(Regex.Replace(s, $@"\b{from}(s?)\b", m => to + (to == "Plains" ? "" : m.Groups[1].Value)),
                $@"\b({from})(walk|cycling|home)\b", m => (char.IsUpper(m.Value[0]) ? to : to.ToLowerInvariant()) + m.Groups[2].Value.ToLowerInvariant(), RegexOptions.IgnoreCase);

    /// <summary>The creature types the text of this definition mentions (its subtypes and any word of its abilities), among <paramref name="known"/>.</summary>
    public static IReadOnlyList<string> CreatureTypesMentioned(CardDefinition definition, IEnumerable<string> known)
    {
        var strings = new List<string>();
        Collect(definition, strings, new HashSet<object>(ReferenceEqualityComparer.Instance), isRoot: true, definition.Name);
        return known.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(t => strings.Any(s => Regex.IsMatch(s, $@"\b{Regex.Escape(t)}s?\b"))).ToList();
    }

    private static string ReplaceWord(string s, string from, string to) =>
        s.Contains(from, StringComparison.Ordinal) ? Regex.Replace(s, $@"\b{Regex.Escape(from)}(s?)\b", m => to + m.Groups[1].Value) : s;

    private static bool IsRecord(Type type) => type.GetMethod("<Clone>$") is not null;

    private static object Rewrite(object value, Rewriter words, Dictionary<object, object> memo, bool isRoot = false)
    {
        switch (value)
        {
            case string s:
                return words.Words(s);
            case Keyword k:
                return words.Keywords(k) is var other && other == k ? value : other;
            case null:
                return null!;
        }
        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || value is decimal) return value;
        if (memo.TryGetValue(value, out var done)) return done;
        memo[value] = value; // cycles: the original until it is rewritten
        if (value is Array array)
        {
            var copy = Array.CreateInstance(type.GetElementType()!, array.Length);
            bool any = false;
            for (int i = 0; i < array.Length; i++)
            {
                var item = array.GetValue(i);
                var rewritten = item is null ? null : Rewrite(item, words, memo);
                any |= !ReferenceEquals(item, rewritten) && !Equals(item, rewritten);
                copy.SetValue(rewritten, i);
            }
            return memo[value] = any ? copy : value;
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>) && value is IList list)
        {
            var copy = (IList)Activator.CreateInstance(type)!;
            bool any = false;
            foreach (var item in list)
            {
                var rewritten = item is null ? null : Rewrite(item, words, memo);
                any |= !ReferenceEquals(item, rewritten) && !Equals(item, rewritten);
                copy.Add(rewritten);
            }
            return memo[value] = any ? copy : value;
        }
        if (type.IsValueType && type.IsGenericType && type.FullName!.StartsWith("System.ValueTuple", StringComparison.Ordinal))
        {
            var fields = type.GetFields();
            var boxed = value;
            bool any = false;
            foreach (var field in fields)
            {
                var item = field.GetValue(boxed);
                if (item is null) continue;
                var rewritten = Rewrite(item, words, memo);
                if (ReferenceEquals(item, rewritten) || Equals(item, rewritten)) continue;
                field.SetValue(boxed, rewritten);
                any = true;
            }
            return memo[value] = any ? boxed : value;
        }
        if (!IsRecord(type)) return value;
        object? clone = null;
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (property.GetIndexParameters().Length > 0 || property.SetMethod is null || property.GetMethod is null) continue;
            if (property.Name == "EqualityContract") continue;
            if (isRoot && property.Name == "Name") continue; // its name doesn't change (612.2a)
            if (words.KeepsNames && property.Name is "Name" or "SetName") continue; // nor a word that is part of a card's name
            // A card's own colors aren't text; a token's are ("create a white Soldier").
            if (words.KeepsNames && value is CardDefinition { IsToken: false } && property.Name is "Colors" or "ColorIdentity") continue;
            var item = property.GetValue(value);
            if (item is null) continue;
            var rewritten = Rewrite(item, words, memo);
            if (ReferenceEquals(item, rewritten) || (item is string && Equals(item, rewritten))) continue;
            clone ??= type.GetMethod("<Clone>$")!.Invoke(value, null)!;
            property.SetValue(clone, rewritten);
        }
        return memo[value] = clone ?? value;
    }

    private static void Collect(object? value, List<string> strings, HashSet<object> seen, bool isRoot, string name)
    {
        switch (value)
        {
            case null:
                return;
            case string s:
                strings.Add(s.Replace(name, " "));
                return;
        }
        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || value is decimal || !seen.Add(value)) return;
        if (value is IEnumerable sequence && value is not IDictionary)
        {
            foreach (var item in sequence) Collect(item, strings, seen, false, name);
            return;
        }
        if (type.IsValueType && type.IsGenericType && type.FullName!.StartsWith("System.ValueTuple", StringComparison.Ordinal))
        {
            foreach (var field in type.GetFields()) Collect(field.GetValue(value), strings, seen, false, name);
            return;
        }
        if (!IsRecord(type)) return;
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (property.GetIndexParameters().Length > 0 || property.SetMethod is null || property.GetMethod is null || property.Name == "EqualityContract") continue;
            if (isRoot && property.Name == "Name") continue;
            Collect(property.GetValue(value), strings, seen, false, name);
        }
    }
}
