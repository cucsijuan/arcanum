using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Arcanum.Engine.Cards;

namespace Arcanum.Engine.Rules;

/// <summary>
/// Text-changing effects (rule 612): "change the text of that creature by replacing all instances of one creature type with
/// another". Every word naming that creature type in the object's characteristics and abilities (its subtypes, the filters and
/// tokens of its abilities, its rules text) is replaced; its name is not (rule 612.2a).
/// </summary>
public static class TextChange
{
    /// <summary>The definition with each change applied in order, or the same definition when none applies.</summary>
    public static CardDefinition Apply(CardDefinition definition, IReadOnlyList<(string From, string To)> changes)
    {
        var result = definition;
        foreach (var (from, to) in changes)
        {
            var name = definition.Name;
            var memo = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
            string Words(string s) => s.Length == 0 ? s : string.Join(name, s.Split(name).Select(part => ReplaceWord(part, from, to)));
            var changed = (CardDefinition)Rewrite(result, Words, memo, isRoot: true);
            result = changed;
        }
        return result;
    }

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

    private static object Rewrite(object value, Func<string, string> words, Dictionary<object, object> memo, bool isRoot = false)
    {
        switch (value)
        {
            case string s:
                return words(s);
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
