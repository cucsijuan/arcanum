// SPDX-License-Identifier: AGPL-3.0-or-later
// Gathers the texts given to Loc.T / Loc.C / Loc.N in the code into locale/arcanum.pot, and brings every locale/<language>.po
// up to date with them: new texts come in empty, those gone from the code go out, translations stay.
//   dotnet run --project tools/ExtractTexts [-- --check]    (--check writes nothing and fails when something is out of date)
using System.Text;
using Arcanum.Data.Localization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

bool check = args.Contains("--check");
var root = Directory.GetCurrentDirectory();
while (!File.Exists(Path.Combine(root, "Arcanum.sln"))) root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("Run it inside the repository.");
var locale = Path.Combine(root, "locale");

var found = new SortedDictionary<(string Source, string Context), Found>(Comparer<(string, string)>.Create((a, b) =>
    string.CompareOrdinal(a.Item1, b.Item1) is not 0 and var c ? c : string.CompareOrdinal(a.Item2, b.Item2)));
var problems = new List<string>();
foreach (var folder in new[] { "scripts", "src" })
    foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
    {
        var name = Path.GetRelativePath(root, file).Replace('\\', '/');
        if (name.Contains("/obj/") || name.Contains("/bin/") || name.Contains("/Localization/")) continue;
        var code = File.ReadAllText(file);
        if (!code.Contains("Loc.")) continue;
        foreach (var call in CSharpSyntaxTree.ParseText(code).GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "Loc" } } member) continue;
            var given = call.ArgumentList.Arguments.Select(a => a.Expression).ToList();
            void Problem(string what) => problems.Add($"{name}:{call.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: {what}: {call}");
            switch (member.Name.Identifier.Text)
            {
                case "T" when given.Count == 1:
                    foreach (var text in Choices(given[0])) Add("", text, null);
                    break;
                case "C" when given.Count == 2 && given[0] is LiteralExpressionSyntax context:
                    foreach (var text in Choices(given[1])) Add(context.Token.ValueText, text, null);
                    break;
                case "N" when given.Count == 3:
                    Add("", given[1], given[2]);
                    break;
            }

            void Add(string context, ExpressionSyntax text, ExpressionSyntax? plural)
            {
                if (Template(text, plural is not null) is not { } source || plural is not null && Template(plural, true) is null)
                {
                    Problem("the text must be written in the call");
                    return;
                }
                if (text.DescendantNodes().OfType<InterpolationSyntax>().SelectMany(i => i.DescendantNodes()).OfType<LiteralExpressionSyntax>()
                    .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Any(char.IsLetter)
                              && !l.Ancestors().TakeWhile(a => a != text).OfType<InvocationExpressionSyntax>().Any()))
                    Problem("words inside a value aren't translated (use Loc.N or whole texts)");
                var many = plural is null ? null : Template(plural, true)!.Value.Text;
                if (!found.TryGetValue((source.Text, context), out var entry)) found[(source.Text, context)] = entry = new Found(many, source.HasValues || plural is not null);
                else if (entry.Plural != many) Problem("the same text with another plural");
                if (!entry.Files.Contains(name)) entry.Files.Add(name);
            }
        }
    }

var pot = new StringBuilder(Header(new Dictionary<string, string> { ["Content-Type"] = "text/plain; charset=UTF-8" }));
foreach (var (key, entry) in found) pot.Append(Write(key, entry, null, Array.Empty<string>()));
bool outdated = Save(Path.Combine(locale, "arcanum.pot"), pot.ToString());

foreach (var file in Directory.EnumerateFiles(locale, "*.po").Order(StringComparer.Ordinal))
{
    var entries = Catalog.Read(File.ReadAllText(file));
    var catalog = Catalog.Parse(File.ReadAllText(file));
    var old = entries.Where(e => e.Source.Length > 0).ToDictionary(e => (e.Source, e.Context ?? ""));
    int forms = catalog.Headers.GetValueOrDefault("Plural-Forms", "nplurals=2").Split("nplurals=")[1][0] - '0';
    var text = new StringBuilder(Header(catalog.Headers));
    int done = 0;
    foreach (var (key, entry) in found)
    {
        old.TryGetValue(key, out var was);
        if (was is not null && was.Plural != entry.Plural) was = null;
        if (was is { Translated: true }) done++;
        var notes = was?.Comments.Where(c => !c.StartsWith("#:") && !(c.StartsWith("#,") && !was.Fuzzy)).ToList();
        var translations = was?.Translations ?? Enumerable.Repeat("", entry.Plural is null ? 1 : forms).ToList();
        text.Append(Write(key, entry, translations, notes ?? new List<string>()));
    }
    foreach (var (key, was) in old)
        if (!found.ContainsKey(key) && was.Translated) Console.WriteLine($"{Path.GetFileName(file)}: gone from the code: {was.Source} = {string.Join(" / ", was.Translations)}");
    outdated |= Save(file, text.ToString());
    foreach (var entry in Catalog.Parse(text.ToString()).Entries)
        if (Catalog.Problem(entry) is { } problem) problems.Add($"{Path.GetFileName(file)}: {problem}");
    Console.WriteLine($"{Path.GetFileName(file)}: {done} of {found.Count} translated");
}
Console.WriteLine($"{found.Count} texts");
foreach (var problem in problems) Console.Error.WriteLine(problem);
if (check && outdated) Console.Error.WriteLine("locale/ is out of date: run tools/ExtractTexts");
return problems.Count > 0 || check && outdated ? 1 : 0;

bool Save(string path, string text)
{
    if (File.Exists(path) && File.ReadAllText(path) == text) return false;
    if (!check) File.WriteAllText(path, text);
    return true;
}

static string Header(IReadOnlyDictionary<string, string> headers) =>
    "msgid \"\"\nmsgstr \"\"\n" + string.Concat(headers.Select(h => Catalog.Quote($"{h.Key}: {h.Value}\n") + "\n"));

static string Write((string Source, string Context) key, Found entry, IReadOnlyList<string>? translations, IReadOnlyList<string> notes)
{
    var text = new StringBuilder("\n");
    foreach (var note in notes.Where(n => !n.StartsWith("#,"))) text.Append(note).Append('\n');
    foreach (var file in entry.Files) text.Append("#: ").Append(file).Append('\n');
    var flags = new List<string>();
    if (notes.Any(n => n.StartsWith("#,"))) flags.Add("fuzzy");
    if (entry.HasValues) flags.Add("csharp-format");
    if (flags.Count > 0) text.Append("#, ").Append(string.Join(", ", flags)).Append('\n');
    if (key.Context.Length > 0) text.Append("msgctxt ").Append(Catalog.Quote(key.Context)).Append('\n');
    text.Append("msgid ").Append(Catalog.Quote(key.Source)).Append('\n');
    if (entry.Plural is { } plural)
    {
        text.Append("msgid_plural ").Append(Catalog.Quote(plural)).Append('\n');
        var forms = translations ?? new[] { "", "" };
        for (int i = 0; i < forms.Count; i++) text.Append($"msgstr[{i}] ").Append(Catalog.Quote(forms[i])).Append('\n');
    }
    else text.Append("msgstr ").Append(Catalog.Quote(translations?.FirstOrDefault() ?? "")).Append('\n');
    return text.ToString();
}

// "a ? x : y" given as the text: each of them.
static IEnumerable<ExpressionSyntax> Choices(ExpressionSyntax text) => text switch
{
    ParenthesizedExpressionSyntax p => Choices(p.Expression),
    ConditionalExpressionSyntax c => Choices(c.WhenTrue).Concat(Choices(c.WhenFalse)),
    _ => new[] { text },
};

// The key the text has at run time (see TextTemplate): plain, or with its values numbered and its braces doubled.
static (string Text, bool HasValues)? Template(ExpressionSyntax text, bool always)
{
    var parts = new List<ExpressionSyntax>();
    bool Flatten(ExpressionSyntax e)
    {
        switch (e)
        {
            case ParenthesizedExpressionSyntax p: return Flatten(p.Expression);
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression): return Flatten(b.Left) && Flatten(b.Right);
            case InterpolatedStringExpressionSyntax: parts.Add(e); return true;
            case LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression): parts.Add(e); return true;
            default: return false;
        }
    }
    if (!Flatten(text)) return null;
    bool values = parts.OfType<InterpolatedStringExpressionSyntax>().Any(i => i.Contents.OfType<InterpolationSyntax>().Any());
    // Pieces joined with + are one interpolated text for the compiler only when all of them are ($"…" + $"…").
    if (values && parts.Any(p => p is LiteralExpressionSyntax)) return null;
    var template = new StringBuilder();
    int next = 0;
    void Literal(string piece) => template.Append(values || always ? piece.Replace("{", "{{").Replace("}", "}}") : piece);
    foreach (var part in parts)
    {
        if (part is LiteralExpressionSyntax l) Literal(l.Token.ValueText);
        else
            foreach (var content in ((InterpolatedStringExpressionSyntax)part).Contents)
                if (content is InterpolatedStringTextSyntax t) Literal(t.TextToken.ValueText);
                else if (content is InterpolationSyntax hole)
                {
                    template.Append('{').Append(next++);
                    if (hole.AlignmentClause is { } alignment) template.Append(',').Append(alignment.Value);
                    if (hole.FormatClause is { } format) template.Append(':').Append(format.FormatStringToken.ValueText);
                    template.Append('}');
                }
    }
    return (template.ToString(), values);
}

sealed record Found(string? Plural, bool HasValues)
{
    public List<string> Files { get; } = new();
}
