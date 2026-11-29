// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Data.Tests;

public class ModuleCareerTests
{
    /// <summary>
    /// Optional check of a module's career: with ARCANUM_MODULE_PATH set, its career.json reads, and every deck its
    /// starter, regulars, events and precons name is one of the module's decks; regulars have distinct ids and levels 1 to
    /// 5, and each event's field has five level weights and three power weights.
    /// </summary>
    [Fact]
    public void TheModulesCareerReadsAndNamesItsOwnDecksWhenProvided()
    {
        var dir = Environment.GetEnvironmentVariable("ARCANUM_MODULE_PATH");
        if (string.IsNullOrEmpty(dir)) return;
        var module = Arcanum.Data.Modules.ContentModule.Load(dir);
        var errors = new List<string>();
        var content = module.LoadCareer(errors);
        Assert.Empty(errors);
        if (content is null) return;
        var decks = module.DeckNames().ToHashSet();
        var named = content.Starter.Decks
            .Concat(content.Opponents.SelectMany(o => o.Decks))
            .Concat(content.Events.SelectMany(e => e.Decks))
            .Concat(content.Precons.SelectMany(p => p.AllDecks));
        Assert.Empty(named.Where(d => !decks.Contains(d)).Distinct());
        Assert.All(content.Opponents, o => Assert.InRange(o.Level, 1, 5));
        Assert.Equal(content.Opponents.Count, content.Opponents.Select(o => o.Id).Distinct().Count());
        foreach (var e in content.Events.Where(e => e.Field is not null))
        {
            Assert.Equal(5, e.Field!.Levels.Count);
            Assert.Equal(3, e.Field.Powers.Count);
        }
    }
}
