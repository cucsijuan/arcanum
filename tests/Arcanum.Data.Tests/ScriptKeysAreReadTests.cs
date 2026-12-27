using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Arcanum.Data.Scripts;

namespace Arcanum.Data.Tests;

/// <summary>
/// Every key of every card script means something to the loader. A key it doesn't read (a misspelt one, or one that belongs to another
/// effect) would leave the card playing without that part of its text, and nothing else would say so. Each key is taken out in turn: the
/// script must read differently without it, or with another value in its place.
/// </summary>
public class ScriptKeysAreReadTests
{
    [Fact]
    public void AKeyTheLoaderDoesNotReadIsFound()
    {
        const string good = """{ "abilities": [{ "trigger": "enters", "effects": [{ "draw": 2 }], "text": "When this enters, draw two cards." }] }""";
        Assert.Empty(IgnoredKeys(good));
        const string bad = """{ "abilities": [{ "trigger": "enters", "effects": [{ "draw": 2, "whom": "opponents" }], "text": "Text" }] }""";
        Assert.Equal(new[] { "/abilities[]/effects[]/whom" }, IgnoredKeys(bad));
    }

    [Fact]
    public async Task ModuleScriptsHaveNoIgnoredKeysWhenProvided()
    {
        var dir = Environment.GetEnvironmentVariable("ARCANUM_MODULE_PATH");
        if (string.IsNullOrEmpty(dir)) return;
        var ignored = new ConcurrentBag<string>();
        var files = new ConcurrentQueue<string>(Directory.GetFiles(Path.Combine(dir, "scripts"), "*.json"));
        // Threads of its own: on the pool's, this long work would leave the other tests' waits and timers without any for seconds.
        await Task.WhenAll(Enumerable.Range(0, Math.Max(1, Environment.ProcessorCount / 2)).Select(_ => Task.Factory.StartNew(() =>
        {
            while (files.TryDequeue(out var file))
                foreach (var path in IgnoredKeys(File.ReadAllText(file))) ignored.Add($"{Path.GetFileName(file)} {path}");
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));
        Assert.True(ignored.IsEmpty, "Keys the loader doesn't read:\n" + string.Join("\n", ignored.Order().Take(40)));
    }

    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private static List<string> IgnoredKeys(string script)
    {
        var root = JsonNode.Parse(script, null, Lenient)!;
        string whole = Reading(root);
        var ignored = new List<string>();
        void Walk(JsonNode? node, string path)
        {
            if (node is JsonArray list)
            {
                for (int i = 0; i < list.Count; i++) Walk(list[i], path + "[]");
                return;
            }
            if (node is not JsonObject o) return;
            foreach (var key in o.Select(p => p.Key).ToList())
            {
                if (path == "" && key is "text" or "name" or "generated") continue; // labels of the file itself
                var value = o[key];
                var all = o.ToList();
                void Put(JsonNode? other, bool without = false)
                {
                    o.Clear();
                    foreach (var (name, v) in all)
                        if (name != key) o[name] = v;
                        else if (!without) o[name] = other;
                }
                Put(null, without: true);
                bool same = Reading(root) == whole;
                // The same without it: perhaps it says the default, so another value has to change something.
                foreach (var other in same ? OtherValues(value) : Array.Empty<string>())
                {
                    Put(JsonNode.Parse(other));
                    if (Reading(root) == whole) continue;
                    same = false;
                    break;
                }
                Put(value);
                if (same) ignored.Add($"{path}/{key}");
                else Walk(value, $"{path}/{key}");
            }
        }
        Walk(root, "");
        return ignored;
    }

    private static string[] OtherValues(JsonNode? value) => value switch
    {
        JsonValue v when v.TryGetValue<bool>(out var b) => new[] { b ? "false" : "true" },
        JsonValue v when v.TryGetValue<int>(out var i) => new[] { (i + 7).ToString(), "\"x\"" },
        JsonValue => new[] { "\"zzq\"", "\"you\"", "\"opponent\"", "\"self\"", "\"target\"", "7" },
        JsonArray => new[] { "[1,1]", "12345", "[\"zzq\"]", "[]" },
        _ => new[] { "12345", "\"zzq\"", "{}" },
    };

    /// <summary>What the loader makes of a script, as text; a script it rejects reads as the error.</summary>
    private static string Reading(JsonNode root)
    {
        object? parsed;
        try { parsed = CardScriptParser.Parse(root.ToJsonString()); }
        catch (Exception e) { return "error " + e.GetType().Name; }
        var text = new StringBuilder();
        Write(parsed, text, 0);
        return text.ToString();
    }

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Properties = new();

    private static void Write(object? o, StringBuilder text, int depth)
    {
        if (o is null || depth > 40) { text.Append('-'); return; }
        var type = o.GetType();
        if (o is string or Delegate || type.IsPrimitive || type.IsEnum || type.Namespace?.StartsWith("Arcanum") != true && o is not IEnumerable && !type.Name.StartsWith("ValueTuple"))
        {
            text.Append(o is Delegate ? "function" : o).Append(';');
            return;
        }
        if (o is IEnumerable items)
        {
            text.Append('[');
            foreach (var item in items) Write(item, text, depth + 1);
            text.Append(']');
            return;
        }
        text.Append(type.Name).Append('{');
        if (type.Name.StartsWith("ValueTuple"))
            foreach (var field in type.GetFields()) Write(field.GetValue(o), text, depth + 1);
        else if (type.Name.StartsWith("KeyValuePair") || type.Namespace?.StartsWith("Arcanum") == true)
            foreach (var property in Properties.GetOrAdd(type, t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                         .Where(p => p.GetIndexParameters().Length == 0 && p.SetMethod is not null).ToArray()))
            {
                text.Append(property.Name).Append(':');
                Write(property.GetValue(o), text, depth + 1);
            }
        text.Append('}');
    }
}
