// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using Arcanum.Data.CardData;
using Arcanum.Data.Limited;

namespace Arcanum.Data.Tests;

/// <summary>Booster definitions and opening boosters.</summary>
public class BoosterTests
{
    private static string Card(int i, string type = "Creature — Bear") =>
        $$"""{"oracle_id":"o-{{i}}","name":"Card {{i}}","layout":"normal","mana_cost":"{1}","type_line":"{{type}}","oracle_text":"","power":"1","toughness":"1"}""";

    private static string Print(int i, string rarity, bool booster = true, string set = "abc", int? number = null) =>
        $$"""{"oracle_id":"o-{{i}}","id":"p-{{set}}-{{i}}","set":"{{set}}","set_name":"Set","collector_number":"{{number ?? i}}","rarity":"{{rarity}}","released_at":"2024-01-01","booster":{{(booster ? "true" : "false")}},"lang":"en","finishes":["nonfoil"{{(i % 2 == 0 ? ",\"foil\"" : "")}}{{(i % 4 == 0 ? ",\"etched\"" : "")}}]}""";

    /// <summary>10 commons (1–10), 5 uncommons (11–15), 2 rares (16–17), 1 mythic (18), a land (19, two arts), a card outside boosters (20), a guest from another set (21).</summary>
    private static CardDatabase Database()
    {
        var cards = Enumerable.Range(1, 18).Select(i => Card(i)).Append(Card(19, "Basic Land — Forest")).Append(Card(20)).Append(Card(21));
        var prints = Enumerable.Range(1, 10).Select(i => Print(i, "common"))
            .Concat(Enumerable.Range(11, 5).Select(i => Print(i, "uncommon")))
            .Concat(new[] { Print(16, "rare"), Print(17, "rare"), Print(18, "mythic"), Print(19, "common"), Print(19, "common", number: 90), Print(20, "rare", booster: false), Print(21, "rare", set: "gst", number: 7) });
        static Stream Text(IEnumerable<string> lines) => new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
        var printings = OracleJsonl.ImportPrintings(Text(prints));
        return new CardDatabase(OracleJsonl.WithPrintings(OracleJsonl.Import(Text(cards)), printings));
    }

    private const string SetJson = """
        {
          "code": "abc", "name": "Alphabet",
          "booster": {
            "name": "Test Booster",
            "sheets": {
              "common": { "rarity": "common", "booster": true, "basic": false, "exclude": ["Card 10"] },
              "uncommon": { "rarity": "uncommon", "booster": true },
              "rare": { "rarity": "rare", "booster": true },
              "mythic": { "rarity": "mythic", "booster": true },
              "land": { "basic": true },
              "guest": { "set": "gst", "numbers": ["7"] }
            },
            "slots": [
              { "count": 5, "sheet": "common" },
              { "count": 3, "sheet": "uncommon" },
              { "count": 1, "sheets": { "rare": 7, "mythic": 1 } },
              { "count": 1, "sheet": "land" },
              { "count": 1, "sheets": { "common": 99, "guest": 1 } },
              { "count": 2, "wildcard": true, "sheets": { "common": 1, "uncommon": 1 } }
            ]
          },
          "limited": { "boostersPerPlayer": 3, "sealedBoosters": 6 },
          "cards": ["Card 1"]
        }
        """;

    [Fact]
    public void ASmallTableMayOpenMoreBoosters()
    {
        var set = SetDefinition.Parse(SetJson.Replace("\"sealedBoosters\": 6", "\"sealedBoosters\": 6, \"smallTable\": { \"players\": 4, \"boostersPerPlayer\": 5 }"));
        Assert.Equal(new[] { 5, 5, 3, 3 }, new[] { 2, 4, 5, 8 }.Select(set.DraftBoosters));
        Assert.Equal(3, SetDefinition.Parse(SetJson).DraftBoosters(2));
    }

    [Fact]
    public void SheetsFollowTheDefinition()
    {
        var gen = new BoosterGenerator(SetDefinition.Parse(SetJson), Database());
        Assert.Equal(9, gen.Sheet("common").Count); // 1–9: card 10 excluded, the land is basic
        Assert.Equal(5, gen.Sheet("uncommon").Count);
        Assert.Equal(new[] { "Card 16", "Card 17" }, gen.Sheet("rare").Select(c => c.Name)); // 20 isn't in boosters
        Assert.Equal("gst", gen.Sheet("guest").Single().Set);
        Assert.Empty(gen.EmptySheets);
        Assert.Equal(13, gen.Set.Booster!.CardCount);
    }

    [Fact]
    public void BoostersHaveTheirSlotsAndNoRepeats()
    {
        var gen = new BoosterGenerator(SetDefinition.Parse(SetJson), Database());
        var random = new Random(7);
        int mythics = 0, guests = 0;
        var landArts = new HashSet<string>();
        for (int i = 0; i < 2000; i++)
        {
            var pack = gen.Open(random);
            Assert.Equal(13, pack.Count);
            var main = pack.Take(11).ToList();
            Assert.Equal(main.Count, main.Select(c => c.Name).Distinct().Count()); // no repeats outside wildcards
            Assert.Equal(3, pack.Skip(5).Take(3).Count(c => c.Rarity == "uncommon"));
            if (pack[8].Rarity == "mythic") mythics++;
            if (pack[10].Set == "gst") guests++;
            landArts.Add(pack[9].Number);
        }
        Assert.InRange(mythics, 150, 360); // 1 in 8
        Assert.InRange(guests, 5, 45); // 1 in 100
        Assert.Equal(new HashSet<string> { "19", "90" }, landArts); // both arts appear
    }

    [Fact]
    public void BoosterCardsKeepTheirPrinting()
    {
        var db = Database();
        var card = new BoosterGenerator(SetDefinition.Parse(SetJson), db).Sheet("guest").Single();
        var entry = card.ToEntry();
        Assert.Equal(("GST", "7"), (entry.Set, entry.Number));
        Assert.True(db.TryGet(entry.Name, entry.Set, entry.Number, out var def));
        Assert.Equal("p-gst-21", def.ImageKey);
    }

    /// <summary>
    /// Optional: with ARCANUM_MODULE_PATH set and card data found (<see cref="RealCardData"/>; ARCANUM_PRINTINGS_FILE when it has no printings),
    /// every booster set of the module (or only ARCANUM_BOOSTER_SET) opens complete boosters from the real card data.
    /// </summary>
    [Fact]
    public void ModuleBoostersOpenWhenProvided()
    {
        var dir = Environment.GetEnvironmentVariable("ARCANUM_MODULE_PATH");
        var cardFile = RealCardData.Find(dir);
        var printingsFile = Environment.GetEnvironmentVariable("ARCANUM_PRINTINGS_FILE");
        var only = Environment.GetEnvironmentVariable("ARCANUM_BOOSTER_SET");
        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(cardFile)) return;
        var module = Arcanum.Data.Modules.ContentModule.Load(dir);
        using var c = File.OpenRead(cardFile);
        var records = OracleJsonl.Import(c, module.Sources.Cards.ToFilter());
        if (!string.IsNullOrEmpty(printingsFile))
        {
            Dictionary<string, List<Printing>> printings;
            using (var p = File.OpenRead(printingsFile)) printings = OracleJsonl.ImportPrintings(p);
            records = OracleJsonl.WithPrintings(records, printings);
        }
        var db = new CardDatabase(records, module.LoadScripts());
        var errors = new List<string>();
        foreach (var set in module.LoadSets(errors).Where(s => s.Booster is not null && (string.IsNullOrEmpty(only) || s.Code == only)))
        {
            var unsupported = new HashSet<string>();
            foreach (var (kind, spec) in set.Boosters.Prepend(new KeyValuePair<string, BoosterSpec>("", set.Booster!)))
            {
                var gen = new BoosterGenerator(set, db, spec);
                Assert.Empty(gen.EmptySheets);
                foreach (var (name, _) in spec.Sheets) Console.WriteLine($"{set.Code} {kind} sheet {name}: {gen.Sheet(name).Count} cards");
                var random = new Random(1);
                for (int i = 0; i < 500; i++)
                {
                    var pack = gen.Open(random);
                    Assert.Contains(pack.Count, spec.Variants.Select(v => v.Slots.Sum(x => x.Cards))); // variants may differ in size
                    foreach (var card in pack)
                        if (db.SupportOf(card.Name) != CardSupport.Full) unsupported.Add(card.Name);
                }
            }
            Console.WriteLine($"{set.Code}: unsupported cards seen in boosters: {string.Join(", ", unsupported)}");
        }
        Assert.Empty(errors);
    }

    [Fact]
    public void APrintRunGivesItsCardsInARowFromARandomPlace()
    {
        // A strip of commons in printed order (card 3 printed twice), and a slot that cuts three cards from it.
        const string json = """
            {
              "code": "abc", "name": "Alphabet",
              "booster": {
                "name": "Test Booster",
                "sheets": {
                  "strip": { "run": ["1", "2", "3", "4", "3", "5"] },
                  "uncommon": { "rarity": "uncommon", "booster": true }
                },
                "slots": [ { "count": 3, "sheets": { "strip": 1 } }, { "count": 1, "sheet": "uncommon" } ]
              },
              "cards": ["Card 1"]
            }
            """;
        var gen = new BoosterGenerator(SetDefinition.Parse(json), Database());
        string[] run = { "1", "2", "3", "4", "3", "5" };
        var starts = new HashSet<int>();
        var random = new Random(5);
        for (int i = 0; i < 300; i++)
        {
            var cut = gen.Open(random).Take(3).Select(c => c.Number).ToArray();
            int start = Enumerable.Range(0, run.Length).Single(k => Enumerable.Range(0, 3).All(j => run[(k + j) % run.Length] == cut[j]));
            starts.Add(start);
        }
        Assert.Equal(run.Length, starts.Count); // every place on the strip, wrapping around at its end
        Assert.Equal(5, gen.Sheet("strip").Count); // the distinct printings of the run
    }

    [Fact]
    public void ASlotCannotMixAPrintRunWithOtherSheets()
    {
        const string json = """
            {
              "code": "abc", "name": "Alphabet",
              "booster": {
                "name": "Test Booster",
                "sheets": { "strip": { "run": ["1", "2"] }, "uncommon": { "rarity": "uncommon", "booster": true } },
                "slots": [ { "count": 2, "sheets": { "strip": 1, "uncommon": 1 } } ]
              },
              "cards": ["Card 1"]
            }
            """;
        Assert.Throws<InvalidOperationException>(() => new BoosterGenerator(SetDefinition.Parse(json), Database()));
    }

    [Fact]
    public void OnlyRepeatableSheetsCanRepeatACardInTheBooster()
    {
        // Eight commons, then a slot that is a common or (as a foil) any common again.
        const string json = """
            {
              "code": "abc", "name": "Alphabet",
              "booster": {
                "name": "Test Booster",
                "sheets": {
                  "common": { "rarity": "common", "booster": true, "basic": false, "exclude": ["Card 10"] },
                  "foilCommon": { "rarity": "common", "booster": true, "basic": false, "exclude": ["Card 10"] }
                },
                "slots": [
                  { "count": 8, "sheet": "common" },
                  { "count": 1, "sheets": { "common": 1, "foilCommon": 1 }, "repeatSheets": ["foilCommon"] }
                ]
              },
              "cards": ["Card 1"]
            }
            """;
        var gen = new BoosterGenerator(SetDefinition.Parse(json), Database());
        var random = new Random(3);
        bool repeated = false;
        for (int i = 0; i < 500; i++)
        {
            var pack = gen.Open(random);
            Assert.Equal(8, pack.Take(8).Select(c => c.Name).Distinct().Count());
            repeated |= pack.Take(8).Any(c => c.Name == pack[8].Name);
        }
        Assert.True(repeated); // the foil can be a card the booster already has; the commons never repeat
    }

    [Fact]
    public void FoilSheetsGiveFoilsOfPrintingsMadeInFoil()
    {
        const string json = """
            {
              "code": "abc", "name": "Alphabet",
              "booster": {
                "name": "Test", "sheets": { "common": { "rarity": "common", "basic": false }, "foil": { "rarity": "common", "basic": false, "foil": true } },
                "slots": [ { "count": 3, "sheet": "common" }, { "count": 1, "sheet": "foil" } ]
              }
            }
            """;
        var gen = new BoosterGenerator(SetDefinition.Parse(json), Database());
        Assert.All(gen.Sheet("foil"), c => Assert.Equal(0, int.Parse(c.Number) % 2)); // only the even ones are made in foil
        var pack = gen.Open(new Random(3));
        Assert.Equal(new[] { false, false, false, true }, pack.Select(c => c.Foil));
        Assert.True(pack[3].ToEntry().Foil);
    }

    [Fact]
    public void EtchedSheetsGiveFoilEtchedCopiesOfPrintingsMadeEtched()
    {
        const string json = """
            {
              "code": "abc", "name": "Alphabet",
              "booster": {
                "name": "Test", "sheets": { "common": { "rarity": "common", "basic": false }, "etched": { "rarity": "common", "basic": false, "etched": true } },
                "slots": [ { "count": 3, "sheet": "common" }, { "count": 1, "sheet": "etched" } ]
              }
            }
            """;
        var gen = new BoosterGenerator(SetDefinition.Parse(json), Database());
        Assert.NotEmpty(gen.Sheet("etched"));
        Assert.All(gen.Sheet("etched"), c => Assert.Equal(0, int.Parse(c.Number) % 4)); // only these are made etched
        var pack = gen.Open(new Random(3));
        Assert.Equal(new[] { false, false, false, true }, pack.Select(c => c.Etched));
        Assert.True(pack[3].Foil);
        var entry = pack[3].ToEntry();
        Assert.True(entry is { Foil: true, Etched: true, Surge: false });
        var key = Arcanum.Data.Career.CardKey.Of(pack[3]);
        Assert.EndsWith("|E", key.ToString());
        Assert.Equal(key, Arcanum.Data.Career.CardKey.Parse(key.ToString()));
        Assert.NotEqual(key, key with { Etched = false });
        Assert.True(Arcanum.Data.Career.CardKey.Of(key.ToEntry()) == key);
    }
}
