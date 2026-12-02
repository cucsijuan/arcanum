// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Waterbend {N} (pay {N}, tapping artifacts and creatures to help, each paying for {1}) as an activation cost, an additional cost
/// to cast, "waterbend {X}" and "unless you waterbend"; firebending N (red mana that lasts until end of combat); "whenever you
/// waterbend, earthbend, firebend, or airbend" and "if you've done all four this turn". The cards are invented.
/// </summary>
public class BendingTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"bending-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = "",
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        return CardFactory.Create(record, CardScriptParser.Parse(script)).Definition;
    }

    private static CardDefinition Relic(string name) => new() { Name = name, ManaCost = ManaCost.Parse("{0}"), Types = CardType.Artifact };

    private static void Play(Scenario s, Func<IReadOnlyList<PlayerAction>, PlayerAction?> step)
    {
        bool done = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!done && step(legal) is { } a) { done = true; return a; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
    }

    /// <summary>Taps every helper offered for a waterbend cost (the most allowed).</summary>
    private static void TapAllHelpers(Scenario s) =>
        s.Attacker.Choose = (_, request) => request.Prompt.StartsWith("Waterbend") ? request.Options.Take(request.Max).Select(o => o.Id).ToList()
            : request.Options.Take(request.Min).Select(o => o.Id).ToList();

    [Fact]
    public async Task AWaterbendActivationIsPaidByTappingArtifactsAndCreaturesEvenSummoningSickOnes()
    {
        var s = new Scenario();
        var spring = s.Add(P0, Make("Tide Spring", "Enchantment", """{ "abilities": [{ "cost": "{3}", "waterbend": true, "effects": [{ "gainLife": 3 }] }] }""", "{U}"));
        var pup = s.Add(P0, Creature("Pup", 1, 1));
        s.Game.EventRaised += e => { if (e is StepBegan { Step: Step.PrecombatMain }) s.Card(pup).ControlledSinceTurnStart = false; }; // summoning sick
        var relic = s.Add(P0, Relic("Brass Relic"));
        s.Lands(P0, 1);
        var bends = new List<Bent>();
        s.Game.EventRaised += e => { if (e is Bent b) bends.Add(b); };
        TapAllHelpers(s);
        Play(s, legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == spring));
        await s.RunUntilTurn();
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
        Assert.True(s.Card(pup).Tapped);
        Assert.True(s.Card(relic).Tapped);
        Assert.Single(bends, b => b.Player == P0 && b.Kind == Bending.Water);
    }

    [Fact]
    public async Task AWaterbendActivationCantBeActivatedWithoutEnoughHelpersAndMana()
    {
        var s = new Scenario();
        var spring = s.Add(P0, Make("Tide Spring", "Enchantment", """{ "abilities": [{ "cost": "{3}", "waterbend": true, "effects": [{ "gainLife": 3 }] }] }""", "{U}"));
        s.Add(P0, Creature("Pup", 1, 1));
        s.Lands(P0, 1);
        bool offered = false;
        s.Attacker.Act = (_, legal) => { offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == spring); return PassPriority.Instance; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.False(offered);
    }

    [Fact]
    public async Task AWaterbendCostWithTapDoesntLetTheSourceHelp()
    {
        var s = new Scenario();
        var adept = s.Add(P0, Make("River Adept", "Creature — Human", """{ "abilities": [{ "cost": "{1}, {T}", "waterbend": true, "effects": [{ "gainLife": 2 }] }] }""", "{U}", "1/1"));
        bool offered = false;
        s.Attacker.Act = (_, legal) => { offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == adept); return PassPriority.Instance; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.False(offered); // {T} taps it, so only another artifact or creature (or mana) could pay the {1}

        var s2 = new Scenario();
        var adept2 = s2.Add(P0, Make("River Adept", "Creature — Human", """{ "abilities": [{ "cost": "{1}, {T}", "waterbend": true, "effects": [{ "gainLife": 2 }] }] }""", "{U}", "1/1"));
        var relic = s2.Add(P0, Relic("Brass Relic"));
        TapAllHelpers(s2);
        Play(s2, legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == adept2));
        await s2.RunUntilTurn();
        Assert.Equal(22, s2.Game.State.GetPlayer(P0).Life);
        Assert.True(s2.Card(relic).Tapped);
    }

    [Fact]
    public async Task WaterbendAsAnAdditionalCostRaisesTheCostAndHelpersPayForIt()
    {
        var s = new Scenario();
        var wave = Make("Rising Wave", "Sorcery", """{ "additionalCost": { "waterbend": 2 }, "spell": { "effects": [{ "gainLife": 4 }] } }""", "{R}");
        s.InHand(P0, wave);
        s.Lands(P0, 1);
        var a = s.Add(P0, Relic("Brass Relic"));
        var b = s.Add(P0, Relic("Iron Relic"));
        var bends = new List<Bent>();
        s.Game.EventRaised += e => { if (e is Bent bent) bends.Add(bent); };
        TapAllHelpers(s);
        Play(s, legal => legal.OfType<CastSpell>().FirstOrDefault(c => s.Card(c.Card).Name == "Rising Wave"));
        await s.RunUntilTurn();
        Assert.Equal(24, s.Game.State.GetPlayer(P0).Life);
        Assert.True(s.Card(a).Tapped && s.Card(b).Tapped);
        Assert.Single(bends);
    }

    [Fact]
    public async Task AWaterbendAdditionalCostOnlyHelpersCantPayTheSpellsOwnManaCost()
    {
        var s = new Scenario();
        var wave = Make("Rising Wave", "Sorcery", """{ "additionalCost": { "waterbend": 1 }, "spell": { "effects": [{ "gainLife": 4 }] } }""", "{2}");
        s.InHand(P0, wave);
        s.Add(P0, Relic("Brass Relic"));
        s.Add(P0, Relic("Iron Relic"));
        s.Add(P0, Relic("Tin Relic"));
        s.Lands(P0, 1);
        bool offered = false;
        s.Attacker.Act = (_, legal) => { offered |= legal.OfType<CastSpell>().Any(c => s.Card(c.Card).Name == "Rising Wave"); return PassPriority.Instance; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();
        Assert.False(offered); // {2} + waterbend {1}: one relic helps, the land pays one, the other {1} is missing
    }

    [Fact]
    public async Task WaterbendXAsksForXAndHelpersPay()
    {
        var s = new Scenario();
        var tide = Make("Tide of Years", "Sorcery", """{ "additionalCost": { "waterbend": "X" }, "spell": { "effects": [{ "gainLife": "X" }] } }""", "{R}");
        s.InHand(P0, tide);
        s.Lands(P0, 1);
        s.Add(P0, Relic("Brass Relic"));
        s.Add(P0, Creature("Pup", 1, 1));
        int offeredMax = -1;
        s.Attacker.Number = (_, request) => { offeredMax = request.Max; return request.Max; };
        TapAllHelpers(s);
        Play(s, legal => legal.OfType<CastSpell>().FirstOrDefault(c => s.Card(c.Card).Name == "Tide of Years"));
        await s.RunUntilTurn();
        Assert.Equal(2, offeredMax);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task UnlessYouWaterbendIsAMayPayWithHelpers()
    {
        var s = new Scenario();
        var lesson = Make("Pool Lesson", "Sorcery", """
            { "spell": { "effects": [{ "gainLife": 1 }, { "mayPay": "Waterbend {2}?", "cost": { "waterbend": 2 }, "effects": [], "else": [{ "loseLife": 5 }] }] } }
            """, "{R}");
        s.InHand(P0, lesson);
        s.Lands(P0, 1);
        var a = s.Add(P0, Relic("Brass Relic"));
        var b = s.Add(P0, Creature("Pup", 1, 1));
        TapAllHelpers(s);
        Play(s, legal => legal.OfType<CastSpell>().FirstOrDefault(c => s.Card(c.Card).Name == "Pool Lesson"));
        await s.RunUntilTurn();
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
        Assert.True(s.Card(a).Tapped && s.Card(b).Tapped);
    }

    [Fact]
    public async Task FirebendingAddsRedManaThatLastsUntilEndOfCombat()
    {
        var s = new Scenario();
        var sage = s.Add(P0, Make("Ember Sage", "Creature — Human", """{ "abilities": [{ "trigger": "attacks", "effects": [{ "firebend": 2 }] }] }""", "{1}{R}", "2/2", "Firebending"));
        int redAtBlockers = -1, redAfterCombat = -1;
        var bent = Bending.None;
        s.Game.EventRaised += e =>
        {
            if (e is StepBegan { Step: Step.DeclareBlockers }) redAtBlockers = s.Game.State.GetPlayer(P0).ManaPool[ManaType.Red];
            if (e is StepBegan { Step: Step.PostcombatMain }) (redAfterCombat, bent) = (s.Game.State.GetPlayer(P0).ManaPool[ManaType.Red], s.Game.State.GetPlayer(P0).BentThisTurn);
        };
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Attacker.Attack = (_, _, defenders) => new[] { new AttackDeclaration(sage, defenders[0]) };
        s.Defender.Block = (_, _, _) => Array.Empty<BlockDeclaration>();
        await s.RunUntilTurn();
        Assert.Equal(2, redAtBlockers);
        Assert.Equal(0, redAfterCombat);
        Assert.Equal(Bending.Fire, bent);
    }

    [Fact]
    public async Task WheneverYouBendTriggersAndAllFourIsCheckedForTheTurn()
    {
        var s = new Scenario();
        var watcher = s.Add(P0, Make("Four Winds Monk", "Creature — Human", """
            { "abilities": [{ "trigger": "youBend", "effects": [{ "gainLife": 1 }, { "if": "bentAllFour", "then": [{ "gainLife": 10 }] }] }] }
            """, "{2}", "1/1"));
        var sage = s.Add(P0, Make("Ember Sage", "Creature — Human", """{ "abilities": [{ "trigger": "attacks", "effects": [{ "firebend": 1 }] }] }""", "{1}{R}", "2/2", "Firebending"));
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Attacker.Attack = (_, _, defenders) => new[] { new AttackDeclaration(sage, defenders[0]) };
        s.Defender.Block = (_, _, _) => Array.Empty<BlockDeclaration>();
        s.Card(watcher).Tapped = true;
        await s.RunUntilTurn();
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // one firebend: 1 life, not all four
    }
}
