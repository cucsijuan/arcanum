// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arcanum.Data.Tests;

public class GenericRepositoryTests
{
    /// <summary>
    /// The board kit (<c>scripts/UI/Board/Kit</c>) is for every game's board: it names nothing of one game's rules.
    /// </summary>
    [Fact]
    public void TheBoardKitKnowsNoGame()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Arcanum.csproj"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var pattern = new Regex(@"\bArcanum\.(Engine|Bots|Games\.Classic)\b|\b(IBoardSession|GameSession|NetSession|GameBoard|Classic[A-Z]\w+)\b");
        var files = Directory.GetFiles(Path.Combine(root!, "scripts", "UI", "Board", "Kit"), "*.cs");
        Assert.NotEmpty(files);
        var found = files.SelectMany(file => File.ReadLines(file).Select((line, i) => (file, line, i)))
            .Where(l => pattern.IsMatch(l.line)).Select(l => $"{Path.GetFileName(l.file)}:{l.i + 1} {l.line.Trim()}").ToList();
        Assert.True(found.Count == 0, "The board kit uses one game's code:\n" + string.Join("\n", found));
    }

    /// <summary>
    /// Optional guard with ARCANUM_MODULE_PATH: the repository is generic, so no full card name of the content module
    /// (two words or more) appears in the C# sources, scripts, tests or docs.
    /// </summary>
    [Fact]
    public void NoModuleCardNameAppearsInTheRepository()
    {
        var dir = Environment.GetEnvironmentVariable("ARCANUM_MODULE_PATH");
        if (string.IsNullOrEmpty(dir)) return;
        var scripts = Path.Combine(dir, "scripts");
        if (!Directory.Exists(scripts)) return;
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Arcanum.csproj"))) root = Path.GetDirectoryName(root);
        if (root is null) return;

        var names = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(scripts, "*.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); // scripts allow both
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("name", out var n) && n.GetString() is { } name && name.Contains(' '))
                names.Add(name);
        }
        if (names.Count == 0) return;
        // Looked up by first word: one expression with every name takes minutes over the whole repository.
        var byFirstWord = names.OrderByDescending(n => n.Length).ToLookup(n => Regex.Match(n, @"\w+").Value);
        static bool Word(string text, int i) => i >= 0 && i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_');
        string? NameIn(string line)
        {
            foreach (Match word in Regex.Matches(line, @"\w+"))
                foreach (var name in byFirstWord[word.Value])
                {
                    int start = word.Index - name.IndexOf(word.Value, StringComparison.Ordinal), end = start + name.Length;
                    if (start >= 0 && string.CompareOrdinal(line, start, name, 0, name.Length) == 0
                        && Word(line, start - 1) != Word(line, start) && Word(line, end - 1) != Word(line, end)) return name;
                }
            return null;
        }

        var self = Path.GetFullPath(Path.Combine(root, "tests", "Arcanum.Data.Tests", "GenericRepositoryTests.cs"));
        var sep = Path.DirectorySeparatorChar;
        var found = new List<string>();
        var files = new[] { "src", "scripts", "tests" }.SelectMany(top => Directory.EnumerateFiles(Path.Combine(root, top), "*.cs", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs"), "*.md", SearchOption.AllDirectories))
            .Concat(Directory.Exists(Path.Combine(root, "modes")) ? Directory.EnumerateFiles(Path.Combine(root, "modes"), "*.lua") : Array.Empty<string>());
        foreach (var file in files)
        {
            if (Path.GetFullPath(file) == self || file.Contains($"{sep}bin{sep}") || file.Contains($"{sep}obj{sep}")) continue;
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
                if (NameIn(lines[i]) is { } name) found.Add($"{Path.GetRelativePath(root, file)}:{i + 1} {name}");
        }
        Assert.True(found.Count == 0, "Module card names in the repository:\n" + string.Join("\n", found.Take(30)));
    }
}
