// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// "Spells you cast cost {W}{U}{B}{R}{G} less (this can reduce generic costs)"; "during your turn, each Lesson card in your graveyard has
/// flashback {1}" and instants and sorceries with flashback for their mana cost; "target opponent exiles a nontoken creature they control"
/// with "during your turn you may cast cards exiled with this as though they had flash, spending mana of any type"; "whenever a permanent
/// you control enters from exile". The cards are invented.
/// </summary>
public class ElementalVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"elemental-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = "",
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = Array.Empty<string>(),
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        return CardFactory.Create(record, CardScriptParser.Parse(script)).Definition;
    }

    private static CardId PutInGraveyard(Scenario s, PlayerId owner, CardDefinition card)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Graveyard.Add(id);
        s.Card(id).Zone = Zone.Graveyard;
        return id;
    }

    private static void CastOnce(Scenario s, CardId id)
    {
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == id) is { } a) { cast = true; return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
    }

    private const string FiveColorDiscount = """
        { "abilities": [{ "spellCost": { "spells": {}, "amount": 1, "colors": "{W}{U}{B}{R}{G}", "reducesGeneric": REDUCES }, "text": "Spells you cast cost {W}{U}{B}{R}{G} less to cast." }] }
        """;

    [Theory]
    [InlineData(true, 25)]
    [InlineData(false, 20)]
    public async Task AFiveColorReductionThatCanReduceGenericPaysTheRestOfAGenericCost(bool reducesGeneric, int life)
    {
        var s = new Scenario();
        s.Add(P0, Make("Prism of Elements", "Enchantment", FiveColorDiscount.Replace("REDUCES", reducesGeneric ? "true" : "false"), "{5}"));
        var rite = s.InHand(P0, Make("Warm Rite", "Sorcery", """{ "spell": { "effects": [{ "gainLife": 5 }] } }""", "{3}{R}"));
        CastOnce(s, rite); // no lands: {R} goes, and the four other colors take {3} only when they can reduce generic costs
        await s.RunUntilTurn();
        Assert.Equal(life, s.Game.State.GetPlayer(P0).Life);
    }

    private const string Lotus = """
        { "graveyardFlashback": [{ "filter": { "types": ["instant", "sorcery"], "notSubtype": "Lesson" }, "yourTurn": true },
                                 { "filter": { "subtype": "Lesson" }, "cost": "{1}", "yourTurn": true }] }
        """;

    [Fact]
    public async Task ALessonInYourGraveyardHasFlashbackForOneDuringYourTurn()
    {
        var s = new Scenario();
        s.Add(P0, Make("Tea Master", "Creature — Human", Lotus, "{3}", "2/2"));
        var lesson = PutInGraveyard(s, P0, Make("Long Lesson", "Sorcery — Lesson", """{ "spell": { "effects": [{ "gainLife": 5 }] } }""", "{4}{R}"));
        s.Lands(P0, 1);
        CastOnce(s, lesson);
        await s.RunUntilTurn();
        Assert.Equal(25, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Exile, s.Card(lesson).Zone); // flashback exiles it
    }

    [Theory]
    [InlineData(1, 20)]
    [InlineData(3, 25)]
    public async Task ANonLessonSorceryHasFlashbackForItsManaCost(int lands, int life)
    {
        var s = new Scenario();
        s.Add(P0, Make("Tea Master", "Creature — Human", Lotus, "{3}", "2/2"));
        var rite = PutInGraveyard(s, P0, Make("Warm Rite", "Sorcery", """{ "spell": { "effects": [{ "gainLife": 5 }] } }""", "{2}{R}"));
        s.Lands(P0, lands);
        CastOnce(s, rite);
        await s.RunUntilTurn();
        Assert.Equal(life, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task TheGrantedFlashbackOnlyWorksDuringYourTurn()
    {
        var s = new Scenario();
        s.Add(P1, Make("Tea Master", "Creature — Human", Lotus, "{3}", "2/2"));
        var lesson = PutInGraveyard(s, P1, Make("Quick Lesson", "Instant — Lesson", """{ "spell": { "effects": [{ "gainLife": 5 }] } }""", "{R}"));
        s.Lands(P1, 1);
        bool offered = false;
        s.Defender.Act = (_, legal) => { offered |= legal.OfType<CastSpell>().Any(c => c.Card == lesson); return PassPriority.Instance; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.False(offered); // player 1 gets priority only during player 0's turn here
    }

    [Fact]
    public async Task AnOpponentExilesACreatureYouMayThenCastAsThoughItHadFlashWithAnyMana()
    {
        var s = new Scenario();
        var usurper = s.Add(P0, Make("Usurper", "Enchantment", """
            { "abilities": [{ "cost": "{0}", "targets": ["opponent"], "effects": [{ "playerExilesLinked": { "types": ["creature"], "token": false }, "who": "target", "castYourTurnFlashAnyMana": true }] }] }
            """, "{2}"));
        var bear = s.Add(P1, Make("Grove Bear", "Creature — Bear", "{}", "{1}{G}", "2/2"));
        s.Lands(P0, 2); // Mountains: red mana pays the {G}
        bool activated = false, cast = false, castOnStack = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == usurper) is { } act) { activated = true; return act; }
            // During combat, with the stack empty: as though it had flash.
            if (activated && !cast && s.Game.State.Step == Step.BeginCombat && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == bear) is { } c)
            {
                cast = true;
                return c;
            }
            castOnStack |= cast && s.Game.State.Stack.Count > 0;
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(cast);
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
        Assert.Equal(P0, s.Card(bear).Controller);
    }

    [Fact]
    public async Task AWhenEntersFromExileTriggerSeesABlink()
    {
        var s = new Scenario();
        s.Add(P0, Make("Exile Watcher", "Enchantment", """
            { "abilities": [{ "trigger": "permanentEnters", "filter": { "controller": "you", "enteredFromExile": true }, "effects": [{ "gainLife": 1 }] }] }
            """, "{2}"));
        s.Add(P0, Make("Pup", "Creature — Dog", "{}", "{1}", "1/1"));
        s.Add(P0, Make("Blinker", "Enchantment", """
            { "abilities": [{ "cost": "{0}", "targets": ["creature:you"], "effects": [{ "blink": "target" }] }] }
            """, "{2}"));
        bool blinked = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!blinked && legal.OfType<ActivateAbility>().FirstOrDefault(a => s.Card(a.Source).Name == "Blinker") is { } act) { blinked = true; return act; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.True(blinked);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }
}
