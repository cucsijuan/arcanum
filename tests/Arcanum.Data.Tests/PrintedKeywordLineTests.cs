// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Cards;

namespace Arcanum.Data.Tests;

/// <summary>
/// Keywords read from the card's own keyword line: the script doesn't have to repeat them, and a card whose keyword still needs the script
/// isn't supported without it. The cards are invented.
/// </summary>
public class PrintedKeywordLineTests
{
    private static (CardDefinition Definition, CardSupport Support) Make(string line, string keyword, string script = """{"spell": {"effects": [{"draw": 1}], "text": "Draw a card."}}""", string type = "Sorcery")
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"printed-line-{keyword}-{type}", ["name"] = "Plain Notice", ["layout"] = "normal", ["mana_cost"] = "{4}{U}", ["type_line"] = type,
            ["oracle_text"] = $"{line} (Reminder.)\nDraw a card.", ["keywords"] = new[] { keyword }, ["colors"] = new[] { "U" },
            ["power"] = type.StartsWith("Creature") ? "2" : null, ["toughness"] = type.StartsWith("Creature") ? "2" : null,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        return CardFactory.Create(record, CardScriptParser.Parse(script));
    }

    [Theory]
    [InlineData("Storm")]
    [InlineData("Delve")]
    [InlineData("Improvise")]
    [InlineData("Undaunted")]
    [InlineData("Conspire")]
    public void AKeywordWithoutACostIsReadFromItsLine(string keyword)
    {
        var (definition, support) = Make(keyword, keyword);

        Assert.Equal(CardSupport.Full, support);
        Assert.Equal(true, typeof(CardDefinition).GetProperty(keyword)!.GetValue(definition));
        // "Spells you cast have delve" isn't the keyword line.
        Assert.Equal(false, typeof(CardDefinition).GetProperty(keyword)!.GetValue(Make($"Spells you cast have {keyword.ToLowerInvariant()}", keyword).Definition));
    }

    [Theory]
    [InlineData("Dash", "Dash {1}{R}", "{1}{R}")]
    [InlineData("Miracle", "Miracle {X}{B}{B}", "{X}{B}{B}")]
    [InlineData("Madness", "Madness {1}{B}{B}", "{1}{B}{B}")]
    [InlineData("Replicate", "Replicate {2}", "{2}")]
    [InlineData("Spectacle", "Spectacle {R}", "{R}")]
    [InlineData("Overload", "Overload {4}{R}{R}{R}", "{4}{R}{R}{R}")]
    [InlineData("Emerge", "Emerge {5}{C}{U}", "{5}{C}{U}")]
    [InlineData("Splice", "Splice onto Arcane {1}{U}", "{1}{U}")]
    [InlineData("Splice", "Splice onto instant or sorcery {2}{U}", "{2}{U}")]
    [InlineData("Escalate", "Escalate {1}", "{1}")]
    public void AKeywordWithAManaCostIsReadFromItsLine(string keyword, string line, string cost)
    {
        var (definition, support) = Make(line, keyword);

        Assert.Equal(CardSupport.Full, support);
        Assert.Equal(cost, typeof(CardDefinition).GetProperty(keyword)!.GetValue(definition)!.ToString());
    }

    [Fact]
    public void DevourIsReadFromItsLine() =>
        Assert.Equal(2, Make("Devour 2", "Devour", "{}", "Creature — Beast").Definition.Devour);

    [Fact]
    public void RetraceAndAfflictNeedTheScript()
    {
        Assert.Equal(CardSupport.Unsupported, Make("Retrace", "Retrace").Support);
        Assert.Equal(CardSupport.Full, Make("Retrace", "Retrace",
            """{"graveyardCastCost": {"discard": 1, "discardFilter": {"types": ["land"]}}, "spell": {"effects": [{"draw": 1}], "text": "Draw a card."}}""").Support);
        Assert.Equal(CardSupport.Unsupported, Make("Afflict 3", "Afflict", "{}", "Creature — Beast").Support);
    }
}
