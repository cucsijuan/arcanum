// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Views;

/// <summary>
/// The rules text of an ability split into what makes it happen (its trigger condition, its cost) and what it does, so a
/// player answering it reads the effect it will have rather than the whole line.
/// </summary>
/// <param name="Condition">"Whenever a creature dies", "{2}, {T}", or null when the text has no such part.</param>
/// <param name="Effect">What the ability does, starting with a capital letter ("Each opponent loses 1 life.").</param>
public sealed record AbilityTextParts(string? Condition, string Effect)
{
    /// <summary>The condition is a trigger (or a Saga chapter), not a cost.</summary>
    public bool Triggered => Condition is { } c && (c.StartsWith("Copy: ", StringComparison.Ordinal) ? c[6..] : c) is var d
        && (IsTrigger(d) || d.StartsWith("Chapter ", StringComparison.Ordinal) || d.Contains(" \u2014 When", StringComparison.Ordinal) || d.Contains(" \u2014 At ", StringComparison.Ordinal));

    public static AbilityTextParts Of(string text)
    {
        text = text.Trim();
        string prefix = "";
        // A copy of an ability keeps saying so.
        if (text.StartsWith("Copy: ", StringComparison.Ordinal))
        {
            prefix = "Copy: ";
            text = text[6..];
        }
        var body = text;
        // A Saga chapter: "II — Draw a card." (rule 714.2b), "I, II — …".
        int chapterDash = body.IndexOf(" \u2014 ", StringComparison.Ordinal);
        if (chapterDash > 0 && body[..chapterDash].All(ch => ch is 'I' or 'V' or 'X' or ',' or ' ') && chapterDash + 3 < body.Length)
            return new(prefix + "Chapter " + body[..chapterDash], Capitalize(body[(chapterDash + 3)..].Trim()));
        // A keyword with its reminder text: "Renown 2 (When this creature deals combat damage …, put …)".
        int paren = body.IndexOf(" (", StringComparison.Ordinal);
        if (paren > 0 && body.EndsWith(')') && !body[..paren].Contains('.') && !body[..paren].Contains(':')
            && Of(body[(paren + 2)..^1]) is { Condition: { } reminderCondition } reminder)
            return new($"{prefix}{body[..paren]} \u2014 {reminderCondition}", reminder.Effect);
        // An ability word ("Landfall — Whenever …") only names the ability.
        int dash = body.IndexOf(" — ", StringComparison.Ordinal);
        if (dash > 0 && dash <= 30 && !body[..dash].Contains('{') && !body[..dash].Contains(',') && !body[..dash].Contains('.'))
        {
            var after = body[(dash + 3)..];
            if (IsTrigger(after) || TopLevelIndex(after, ':') > 0) body = after;
        }
        if (IsTrigger(body))
        {
            int comma = TopLevelIndex(body, ',');
            if (comma > 0 && comma + 2 < body.Length)
            {
                // An intervening "if" clause belongs to the condition: "When this enters, if you control a Forest, draw a card."
                int end = comma;
                var rest = body[(comma + 1)..].TrimStart();
                if (rest.StartsWith("if ", StringComparison.Ordinal) && TopLevelIndex(rest, ',') is var ifComma and > 0)
                    end = comma + 1 + (body.Length - comma - 1 - rest.Length) + ifComma;
                return new(prefix + body[..end].Trim(), Capitalize(body[(end + 1)..].Trim()));
            }
        }
        else if (TopLevelIndex(body, ':') is var colon and > 0 && colon + 2 < body.Length && !body[..colon].Contains('.'))
            return new(prefix + body[..colon].Trim(), Capitalize(body[(colon + 1)..].Trim()));
        return new(null, prefix + text);
    }

    private static bool IsTrigger(string s) =>
        s.StartsWith("When ", StringComparison.Ordinal) || s.StartsWith("Whenever ", StringComparison.Ordinal) || s.StartsWith("At ", StringComparison.Ordinal);

    /// <summary>The first <paramref name="c"/> outside quotes and parentheses, or -1.</summary>
    private static int TopLevelIndex(string s, char c)
    {
        int depth = 0;
        bool quoted = false;
        for (int i = 0; i < s.Length; i++)
        {
            switch (s[i])
            {
                case '"': quoted = !quoted; break;
                case '(': depth++; break;
                case ')': depth = Math.Max(0, depth - 1); break;
                case '\n': return -1; // only the first line can hold the condition or cost
                default:
                    if (s[i] == c && depth == 0 && !quoted) return i;
                    break;
            }
        }
        return -1;
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
