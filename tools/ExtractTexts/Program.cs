// SPDX-License-Identifier: AGPL-3.0-or-later
// Gathers the texts given to Loc.T / Loc.C / Loc.N in the code into locale/arcanum.pot, and brings every locale/<language>.po
// up to date with them: new texts come in empty, those gone from the code go out, translations stay.
//   dotnet run --project tools/ExtractTexts [-- --check]    (--check writes nothing and fails when something is out of date,
//                                                            or when a language offered to players has texts left to translate)
//   … -- --module ../arcanum-classic [--check]              the same with a content module's texts and its own locale/
using System.Text.Json;
using System.Text;
using System.Text.RegularExpressions;
using Arcanum.Data.Localization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

bool check = args.Contains("--check");
var root = Directory.GetCurrentDirectory();
while (!File.Exists(Path.Combine(root, "Arcanum.sln"))) root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("Run it inside the repository.");
var module = Array.IndexOf(args, "--module") is >= 0 and var at && at + 1 < args.Length ? Path.GetFullPath(args[at + 1]) : null;
var locale = Path.Combine(module ?? root, "locale");

var found = new SortedDictionary<(string Source, string Context), Found>(Comparer<(string, string)>.Create((a, b) =>
    string.CompareOrdinal(a.Item1, b.Item1) is not 0 and var c ? c : string.CompareOrdinal(a.Item2, b.Item2)));
var problems = new List<string>();
if (module is not null) ModuleTexts(module);
// (a module that brings a game has code of its own)
var source = module ?? root;
foreach (var folder in (module is null ? new[] { "scripts", "src" } : new[] { "client", "src" }).Where(f => Directory.Exists(Path.Combine(source, f))))
    foreach (var file in Directory.EnumerateFiles(Path.Combine(source, folder), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
    {
        var name = Path.GetRelativePath(source, file).Replace('\\', '/');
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
                bool Words(ExpressionSyntax part) => part.DescendantNodes().OfType<InterpolationSyntax>().Where(i => i.Parent == part || part is not InterpolatedStringExpressionSyntax)
                    .SelectMany(i => i.Expression.DescendantNodesAndSelf())
                    .Any(n => (n is LiteralExpressionSyntax l && l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Any(char.IsLetter)
                               || n is InterpolatedStringTextSyntax t && t.TextToken.ValueText.Any(char.IsLetter))
                              && !n.Ancestors().TakeWhile(a => a != text).OfType<InvocationExpressionSyntax>().Any());
                if (Words(text) || plural is not null && Words(plural)) Problem("words inside a value aren't translated (use Loc.N or whole texts)");
                var many = plural is null ? null : Template(plural, true)!.Value.Text;
                if (!found.TryGetValue((source.Text, context), out var entry)) found[(source.Text, context)] = entry = new Found(many, source.HasValues || plural is not null);
                else if (entry.Plural != many) Problem("the same text with another plural");
                if (!entry.Files.Contains(name)) entry.Files.Add(name);
            }
        }
    }

// The texts src/ makes in English and the screens show with Loc.Said (the engine's questions, the career's news and refusals):
// every text with words in these files, but the ones that are card text, internal errors or compared with others. A text with
// alternatives inside ("card{(n == 1 ? "" : "s")}") is listed once for each.
// In a module's game, those are its questions (*Questions.cs) and what it says of decks (*DeckRules.cs).
foreach (var file in module is not null ? (Directory.Exists(Path.Combine(module, "src")) ? Directory.EnumerateFiles(Path.Combine(module, "src"), "*.cs", SearchOption.AllDirectories) : Array.Empty<string>())
             .Where(f => f.EndsWith("Questions.cs") || f.EndsWith("DeckRules.cs")).Order(StringComparer.Ordinal) : new[] { "Arcanum.Engine" }.SelectMany(f => Directory.EnumerateFiles(Path.Combine(root, "src", f), "*.cs", SearchOption.AllDirectories))
             .Concat(new[]
             {
                 "Arcanum.Data/Career/CareerRules.cs", "Arcanum.Data/Career/CareerRules.Drops.cs", "Arcanum.Data/Career/CareerRules.Mart.cs",
                 "Arcanum.Data/Career/CareerRules.Trade.cs", "Arcanum.Data/Career/CareerChecker.cs", "Arcanum.Data/Formats/FormatRules.cs", "Arcanum.Data/Play/IGameContent.cs", "Arcanum.Data/Play/ILimitedGame.cs", "Arcanum.Data/CardData/ClassicCardSearch.cs",
                 "Arcanum.Games/Cards/CardSearch.cs", "Arcanum.Games/Cards/CardTerm.cs",
                 "Arcanum.Games.Classic/Online/ClassicSeat.cs", "Arcanum.Games.Example/LanternQuestions.cs", "Arcanum.Net/Host/GameHost.cs", "Arcanum.Net/Host/Seat.cs", "Arcanum.Net/Protocol/Greeting.cs", "Arcanum.Net/Lobby/LobbyHost.cs", "Arcanum.Net/Events/EventHost.cs", "scripts/Client/OnlineService.cs", "scripts/Client/OnlineService.Events.cs",
             }.Select(f => Path.Combine(root, f.StartsWith("scripts") ? "" : "src", f)))
             .Order(StringComparer.Ordinal))
{
    var name = Path.GetRelativePath(source, file).Replace('\\', '/');
    if (name.Contains("/obj/") || name.Contains("/bin/") || name.EndsWith(".g.cs")) continue;
    if (!File.Exists(file)) { problems.Add($"{name}: listed in ExtractTexts, but gone"); continue; }
    foreach (var text in CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot().DescendantNodes().OfType<ExpressionSyntax>())
    {
        if (!IsText(text) || text.Parent is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } sum && IsText(sum) || text.Ancestors().Any(a => a is InterpolationSyntax) || !Shown(text)) continue;
        foreach (var phrase in Phrases(text).Distinct())
        {
            var words = Regex.Replace(phrase, @"\{\d+[^}]*\}", "");
            if (phrase.StartsWith("Action {0}") || phrase.Contains("(?:") || phrase.Contains(@"(\w") || !Regex.IsMatch(words, "[A-Za-z]{3,}") || !Regex.IsMatch(words, "[a-z]{2,}") || !(phrase.Trim().Contains(' ') || Asked(text))) continue;
            if (!found.TryGetValue((phrase, "phrase"), out var entry)) found[(phrase, "phrase")] = entry = new Found(null, phrase.Contains("{0"));
            if (!entry.Files.Contains(name)) entry.Files.Add(name);
        }
    }
}

// A module's texts, shown with Loc.Content and Loc.Said: what its career says, its formats, booster kinds and draft grades, and
// the questions its card scripts ask, with what they may be answered (targets, choices). Card text (abilities, tokens, modes) stays in English, and so do names of people and products.
void ModuleTexts(string folder)
{
    var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    var asked = new HashSet<string> { "may", "mayPay", "mayPayX", "opponentChooses", "temptingOffer", "label", "unattachFromYourCreature", "anyOpponentMay" };
    var files = new[] { "career/career.json", "career/season.json" }.Select(f => Path.Combine(folder, f)).Where(File.Exists)
        .Concat(new[] { "formats", "ratings", "sets", "scripts" }.Select(d => Path.Combine(folder, d)).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.json").Order(StringComparer.Ordinal)));
    foreach (var file in files)
    {
        var name = Path.GetRelativePath(folder, file).Replace('\\', '/');
        using var json = JsonDocument.Parse(File.ReadAllText(file), options);
        Walk(json.RootElement, "");

        void Walk(JsonElement e, string path)
        {
            if (e.ValueKind == JsonValueKind.Object)
            {
                bool question = e.TryGetProperty("may", out var may) && may.ValueKind == JsonValueKind.Array;
                foreach (var p in e.EnumerateObject()) Walk(p.Value, question && p.Name == "text" ? $"{path}/may" : $"{path}/{p.Name}");
            }
            else if (e.ValueKind == JsonValueKind.Array) foreach (var x in e.EnumerateArray()) Walk(x, path + "/-");
            else if (e.ValueKind == JsonValueKind.String && e.GetString() is { } text && text.Any(char.IsLetter) && IsShown(path))
            {
                if (!found.TryGetValue((text, ""), out var entry)) found[(text, "")] = entry = new Found(null, false);
                // (one place is enough: a question can be in hundreds of scripts)
                if (entry.Files.Count == 0) entry.Files.Add(name);
            }
        }
        bool IsShown(string path) => name.Split('/')[0] switch
        {
            "career" => Regex.IsMatch(path, @"^/(shipments/-/(title|text)|starter/pitches/[^/]+/(text|style)|mail/(?!service|owner).*|tour/-/text|market/(listingTitles|listingBodies|accepts|counters|declines|buyerOffers)/-"
                + @"|forum/(?!name).*|ante/(greetings|askStake|accepts|farewells|declines)/-|tiers/-/name|challenges/-/text|events/-/(name|description)|drops/(tagline|intro/-|mailSubject|mail/-)|mart/boosterStories/-|opponents/-/style"
                + @"|changes/-/(news|events/-/(name|description)))$"),
            "formats" => path is "/name" or "/description",
            "ratings" => path == "/credit",
            "sets" => Regex.IsMatch(path, "^/(booster|boosters/[^/]+)/description$"),
            // (a brought game's scripts: a question is the "text" beside what may be done, an optional cost is asked by its name)
            "scripts" when Regex.IsMatch(path, "/(optionalCosts|insteadOfCost)/-/name$") => true,
            "scripts" => asked.Contains(path[(path.LastIndexOf('/') + 1)..]) || Regex.IsMatch(path, "/(targets/-|aura|chooseEffect/-|options/-|drawInstead)/text$"),
            _ => false,
        };
    }
}

static bool IsText(ExpressionSyntax e) => e is InterpolatedStringExpressionSyntax || e is LiteralExpressionSyntax l && l.IsKind(SyntaxKind.StringLiteralExpression)
    || e is BinaryExpressionSyntax b && b.IsKind(SyntaxKind.AddExpression) && (IsText(b.Left) || IsText(b.Right));

// What a text is given to: a question's own options are texts even with one word.
static bool Asked(ExpressionSyntax text) => text.Ancestors().OfType<BaseObjectCreationExpressionSyntax>().FirstOrDefault() is ObjectCreationExpressionSyntax { Type: var type }
    && type.ToString().Split('.').Last() is "OptionRequest" or "ModeRequest" or "ChoiceMade" or "Events.ChoiceMade";

static bool Shown(ExpressionSyntax text)
{
    foreach (var a in text.Ancestors())
        switch (a)
        {
            case ThrowStatementSyntax { Expression: ObjectCreationExpressionSyntax { Type: var thrown } }: return thrown.ToString() == "CareerRuleException";
            case ThrowExpressionSyntax { Expression: ObjectCreationExpressionSyntax { Type: var thrown } }: return thrown.ToString() == "CareerRuleException";
            case AttributeSyntax or ConstantPatternSyntax or CaseSwitchLabelSyntax or BracketedArgumentListSyntax or ThrowStatementSyntax or ThrowExpressionSyntax: return false;
            case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.EqualsExpression or (int)SyntaxKind.NotEqualsExpression }: return false;
            // Card text: abilities, tokens and keywords; and texts of the statuses already marked with Loc.
            case AssignmentExpressionSyntax { Left: var set } when set.ToString() is "Text" or "OracleText" or "Name" or "GroupLabel": return false;
            case InvocationExpressionSyntax call:
                var called = call.Expression is MemberAccessExpressionSyntax m ? m.Name.Identifier.Text : call.Expression.ToString();
                if (called is "Require" or "Contains" or "StartsWith" or "EndsWith" or "Equals" or "Replace" or "Split" or "IndexOf" or "Has" or "Print" or "PushWarning" or "Parse" or "Join" or "nameof"
                    || call.Expression.ToString().StartsWith("Loc.") || call.Expression.ToString().StartsWith("GD.") || call.Expression.ToString().StartsWith("Regex.")) return false;
                break;
            case MethodDeclarationSyntax method: return method.Identifier.Text is not ("DisplayName" or "ToString" or "Require" or "Has");
        }
    return true;
}

// The templates a text can come out as.
static IEnumerable<string> Phrases(ExpressionSyntax text)
{
    // Each piece: its alternatives; null for a value.
    List<List<string?>> Pieces(ExpressionSyntax e) => e switch
    {
        ParenthesizedExpressionSyntax p => Pieces(p.Expression),
        LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression) => new() { new() { Escape(l.Token.ValueText) } },
        BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression) && IsText(b) => Pieces(b.Left).Concat(Pieces(b.Right)).ToList(),
        InterpolatedStringExpressionSyntax i => i.Contents.SelectMany(c => c is InterpolatedStringTextSyntax t ? new() { new() { Escape(t.TextToken.ValueText.Replace("{{", "{").Replace("}}", "}")) } } : Pieces(((InterpolationSyntax)c).Expression)).ToList(),
        ConditionalExpressionSyntax c when Texts(c) => new() { Whole(c.WhenTrue).Concat(Whole(c.WhenFalse)).Distinct().ToList() },
        _ => new() { new() { null } },
    };
    bool Texts(ExpressionSyntax e) => e switch { ParenthesizedExpressionSyntax p => Texts(p.Expression), ConditionalExpressionSyntax c => Texts(c.WhenTrue) || Texts(c.WhenFalse), _ => IsText(e) };
    List<string?> Whole(ExpressionSyntax e) => Pieces(e) is { Count: 1 } one ? one[0] : Combine(Pieces(e)).Select(x => (string?)x).ToList();
    static string Escape(string t) => t.Replace("{", "{{").Replace("}", "}}");
    const string value = "\u0001"; // a value's place, numbered at the end
    static IEnumerable<string> Combine(List<List<string?>> pieces)
    {
        IEnumerable<string> made = new[] { "" };
        foreach (var piece in pieces) made = made.SelectMany(m => piece.Select(p => m + (p ?? value))).Take(64).ToList();
        return made;
    }
    foreach (var made in Combine(Pieces(text)))
    {
        int n = 0;
        yield return Regex.Replace(made, value, _ => "{" + n++ + "}");
    }
}

// What the game's own catalog says already isn't asked of a module's (Loc looks there first).
if (module is not null)
    foreach (var known in Catalog.Read(File.ReadAllText(Path.Combine(root, "locale", "arcanum.pot"))))
        if (found.TryGetValue((known.Source, known.Context ?? ""), out var same) && same.Files.All(f => f.EndsWith(".cs"))) found.Remove((known.Source, known.Context ?? ""));

var pot = new StringBuilder(Header(new Dictionary<string, string> { ["Content-Type"] = "text/plain; charset=UTF-8" }));
foreach (var (key, entry) in found) pot.Append(Write(key, entry, null, Array.Empty<string>()));
bool outdated = Save(Path.Combine(locale, module is null ? "arcanum.pot" : "module.pot"), pot.ToString());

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
    if (check && catalog.Offered && done < found.Count) problems.Add($"{Path.GetFileName(file)}: {found.Count - done} texts left to translate, and players are offered this language");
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
                if (content is InterpolatedStringTextSyntax t) Literal(t.TextToken.ValueText.Replace("{{", "{").Replace("}}", "}")); // (the parser leaves its braces doubled)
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
