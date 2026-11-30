// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>Card rules of a set's commander decks: taxed targeting, cards played from exile, milled cards, linked exile, mana of any color, tapping, monarchs and text changes.</summary>
public class CaveCommanderTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"lost-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = "",
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1],
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static List<CardId> Mountains(Scenario s, int n)
    {
        var ids = new List<CardId>();
        for (int i = 0; i < n; i++) ids.Add(s.Add(P0, GenericCards.Mountain));
        return ids;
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

    private const string TollGateScript = """{ "abilities": [{ "targetingCostIncrease": { "filter": { "types": ["creature"], "subtype": "Merfolk", "controller": "you" }, "amount": 2, "spells": true }, "text": "Spells your opponents cast that target a Merfolk you control cost {2} more to cast." }] }""";

    private const string TollGateAbilitiesScript = """{ "abilities": [{ "targetingCostIncrease": { "filter": { "types": ["creature"], "subtype": "Merfolk", "controller": "you" }, "amount": 2, "abilities": true }, "text": "Abilities your opponents activate that target a Merfolk you control cost {2} more to activate." }] }""";

    [Fact]
    public async Task ASpellTargetingYourMerfolkCostsTwoMoreSoOneMountainCannotCastIt()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P1, Make("Toll Gate", "Artifact", TollGateScript));
        var merfolk = s.Add(P1, Make("Tide Warden", "Creature — Merfolk", "{}", "", "2/2"));
        var bolt = s.InHand(P0, Make("Pin Bolt", "Instant", """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }] } }""", "{R}"));
        bool tried = false, merfolkAllowed = false;
        s.Attacker.Targets = (_, req) =>
        {
            merfolkAllowed |= req.IsAllowed(0, Target.Of(merfolk), new List<Target>());
            return merfolkAllowed ? new[] { Target.Of(merfolk) } : null;
        };
        s.Attacker.Act = (_, legal) =>
        {
            if (!tried && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == bolt) is { } cast) { tried = true; return cast; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(tried);
        Assert.False(merfolkAllowed);
        Assert.Equal(Zone.Hand, s.Card(bolt).Zone);
        Assert.Equal(0, s.Card(merfolk).Damage);
    }

    [Fact]
    public async Task ASpellTargetingYourMerfolkCanBeCastWithThreeMountainsAndTapsThemAll()
    {
        var s = new Scenario();
        var mountains = Mountains(s, 3);
        s.Add(P1, Make("Toll Gate", "Artifact", TollGateScript));
        var merfolk = s.Add(P1, Make("Tide Warden", "Creature — Merfolk", "{}", "", "2/2"));
        var bolt = s.InHand(P0, Make("Pin Bolt", "Instant", """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }] } }""", "{R}"));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(merfolk) };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == bolt) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(bolt).Zone);
        Assert.All(mountains, id => Assert.True(s.Card(id).Tapped));
    }

    [Fact]
    public async Task AnAbilityTargetingYourMerfolkCostsTwoMoreForItsActivation()
    {
        var pylon = Make("Ember Pylon", "Artifact", """{ "abilities": [{ "cost": "{R}, {T}", "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }] }] }""");
        foreach (int mountainCount in new[] { 1, 3 })
        {
            var s = new Scenario();
            var mountains = Mountains(s, mountainCount);
            s.Add(P1, Make("Toll Gate", "Artifact", TollGateAbilitiesScript));
            var merfolk = s.Add(P1, Make("Tide Warden", "Creature — Merfolk", "{}", "", "2/2"));
            var source = s.Add(P0, pylon);
            bool tried = false, merfolkAllowed = false;
            s.Attacker.Targets = (_, req) =>
            {
                merfolkAllowed |= req.IsAllowed(0, Target.Of(merfolk), new List<Target>());
                return merfolkAllowed ? new[] { Target.Of(merfolk) } : null;
            };
            s.Attacker.Act = (_, legal) =>
            {
                if (!tried && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source) is { } use) { tried = true; return use; }
                return PassPriority.Instance;
            };
            await s.RunUntilTurn();

            Assert.Equal(mountainCount == 3, merfolkAllowed);
            Assert.Equal(mountainCount == 3, s.Card(source).Tapped);
            if (mountainCount == 3) Assert.All(mountains, id => Assert.True(s.Card(id).Tapped));
        }
    }

    [Fact]
    public async Task ACreatureExiledWithASourceCanBeCastFromExileWithAnyColorMana()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var vault = s.Add(P0, Make("Exile Vault", "Artifact", """
            { "abilities": [
              { "cost": "{T}", "targets": [{ "kind": "graveyardCard", "controller": "any" }], "effects": [{ "exile": "target", "linked": true }] },
              { "cost": "{0}", "effects": [{ "playExiledWithThisThisTurn": true, "castOnly": true, "anyColorMana": true }] }
            ] }
            """));
        var blue = PutInGraveyard(s, P0, Make("Tide Scout", "Creature — Merfolk", "{}", "{U}", "2/2"));
        bool exiled = false, played = false, cast = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(blue) };
        s.Attacker.Act = (_, legal) =>
        {
            if (!exiled && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == vault && a.Index == 0) is { } exile) { exiled = true; return exile; }
            if (exiled && !played && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == vault && a.Index == 1) is { } play) { played = true; return play; }
            if (played && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == blue) is { } castBlue) { cast = true; return castBlue; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(cast);
        Assert.Equal(Zone.Battlefield, s.Card(blue).Zone);
    }

    [Fact]
    public async Task ALandExiledWithASourceCanNotBePlayedFromExile()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var vault = s.Add(P0, Make("Exile Vault", "Artifact", """
            { "abilities": [
              { "cost": "{T}", "targets": [{ "kind": "graveyardCard", "controller": "any" }], "effects": [{ "exile": "target", "linked": true }] },
              { "cost": "{0}", "effects": [{ "playExiledWithThisThisTurn": true, "castOnly": true, "anyColorMana": true }] }
            ] }
            """));
        var forest = PutInGraveyard(s, P0, GenericCards.Forest);
        bool exiled = false, played = false, offeredLand = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(forest) };
        s.Attacker.Act = (_, legal) =>
        {
            offeredLand |= legal.OfType<PlayLand>().Any(p => p.Card == forest);
            if (!exiled && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == vault && a.Index == 0) is { } exile) { exiled = true; return exile; }
            if (exiled && !played && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == vault && a.Index == 1) is { } grant) { played = true; return grant; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(played);
        Assert.Equal(Zone.Exile, s.Card(forest).Zone);
        Assert.False(offeredLand);
    }

    [Fact]
    public async Task ACardMilledThisTurnIsATargetOfTheReturnAbilityAndACardPutInTheGraveyardDirectlyIsNot()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, Make("Recall Dock", "Artifact", """
            { "abilities": [{ "cost": "{T}", "targets": [{ "kind": "graveyardCard", "controller": "any", "filter": { "discardedOrMilledThisTurn": true } }], "effects": [{ "bounce": "target" }] }] }
            """));
        var placed = PutInGraveyard(s, P0, Make("Old Scout", "Creature — Scout", "{}", "", "1/1"));
        var mill = s.InHand(P0, Make("Quiet Mill", "Sorcery", """{ "spell": { "effects": [{ "mill": 2, "who": "you" }] } }""", "{R}"));
        var dock = s.Game.State.Cards.Values.Single(c => c.Name == "Recall Dock").Id;
        bool milled = false, activated = false;
        var offered = new List<CardId>();
        s.Attacker.Targets = (view, request) =>
        {
            offered.AddRange(request.LegalAt(0).Where(t => t.Card is not null).Select(t => t.Card!.Value));
            return TestController.FirstAllowed(view, request);
        };
        s.Attacker.Act = (_, legal) =>
        {
            if (!milled && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == mill) is { } cast) { milled = true; return cast; }
            if (milled && !activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == dock) is { } use) { activated = true; return use; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        var milledCards = s.Game.State.GetPlayer(P0).Graveyard.Where(id => id != placed && id != mill).ToList();
        Assert.Equal(2, milledCards.Count);
        Assert.True(milledCards.All(id => offered.Contains(id)));
        Assert.DoesNotContain(placed, offered);
    }

    [Fact]
    public async Task WhenCreaturesDieExileTheNewOneAndReturnTheOthersExiledWithThisToTheirGraveyard()
    {
        var s = new Scenario();
        Mountains(s, 2);
        s.Add(P0, Make("Grave Jail", "Artifact", """
            { "abilities": [{ "trigger": "creatureDies", "filter": { "types": ["creature"], "controller": "any", "token": false },
              "effects": [{ "may": "Exile it?", "effects": [{ "exile": "triggered", "linked": true }, { "returnOtherExiledWithThisToGraveyard": true }] }] }] }
            """));
        var first = s.Add(P1, Scenario.Creature("Cave Bear", 2, 2));
        var second = s.Add(P1, Scenario.Creature("Cave Wolf", 2, 2));
        var smite = Make("Smite", "Instant", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""", "{R}");
        var smiteA = s.InHand(P0, smite);
        var smiteB = s.InHand(P0, smite);
        var targets = new Queue<CardId>(new[] { first, second });
        int casts = 0;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(targets.Dequeue()) };
        s.Attacker.Act = (_, legal) =>
        {
            // the second spell waits until the first creature has been exiled by its trigger
            if (casts == 0 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == smiteA) is { } castA) { casts = 1; return castA; }
            if (casts == 1 && s.Card(first).Zone == Zone.Exile && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == smiteB) is { } castB) { casts = 2; return castB; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        var p1 = s.Game.State.GetPlayer(P1);
        Assert.Equal(Zone.Graveyard, s.Card(first).Zone);
        Assert.Contains(first, p1.Graveyard);
        Assert.Equal(Zone.Exile, s.Card(second).Zone);
        Assert.Equal(new[] { second }, p1.Exile);
    }

    [Fact]
    public async Task CardsOfAnyColorCanPayForASpellWhileYouControlTheArtifact()
    {
        foreach (bool withArtifact in new[] { false, true })
        {
            var s = new Scenario();
            Mountains(s, 2);
            if (withArtifact) s.Add(P0, Make("Prism Gate", "Artifact", """{ "rules": ["SpendManaAsAnyColor"] }"""));
            var adept = s.InHand(P0, Make("Tide Adept", "Creature — Merfolk", "{}", "{U}{U}", "2/2"));
            s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == adept) is { } cast ? cast : PassPriority.Instance;
            await s.RunUntilTurn();

            Assert.Equal(withArtifact ? Zone.Battlefield : Zone.Hand, s.Card(adept).Zone);
        }
    }

    [Fact]
    public async Task ADealtDamageTriggerTriggersTwiceForYourCreatureWhileTheRuleIsInPlay()
    {
        foreach (bool withRule in new[] { false, true })
        {
            var s = new Scenario();
            Mountains(s, 1);
            if (withRule) s.Add(P0, Make("Echo Chamber", "Artifact", """{ "rules": ["ExtraTriggersFromYourCreaturesDamaged"] }"""));
            var kin = s.Add(P0, Make("Stone Kin", "Creature — Golem", """{ "abilities": [{ "trigger": "dealtDamage", "effects": [{ "gainLife": 1 }] }] }""", "", "3/3"));
            var pinprick = s.InHand(P0, Make("Pinprick", "Instant", """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }] } }""", "{R}"));
            s.Attacker.Targets = (_, _) => new[] { Target.Of(kin) };
            s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == pinprick) is { } cast ? cast : PassPriority.Instance;
            int life = s.Game.State.GetPlayer(P0).Life;
            await s.RunUntilTurn();

            Assert.Equal(life + (withRule ? 2 : 1), s.Game.State.GetPlayer(P0).Life);
        }
    }

    [Fact]
    public async Task AnAbilityThatTargetsTwoOfYourCreaturesCostsLessAndTheyFight()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Forest);
        var engine = s.Add(P0, Make("Thorn Engine", "Artifact", """
            { "abilities": [{ "cost": "{2}{G}, {T}", "costReductionIfTargetsTwoOfYours": true, "costReductionAmount": 2, "targetRule": "allDifferent",
              "targets": ["creature:you", { "kind": "creature", "controller": "any", "text": "another target creature" }],
              "effects": [{ "fight": "target", "with": "target2" }], "text": "{2}{G}, {T}: Your creature fights another target creature. (Costs {2} less when it targets two of yours.)" }] }
            """));
        var bear = s.Add(P0, Scenario.Creature("Cave Bear", 3, 3));
        var wolf = s.Add(P0, Scenario.Creature("Cave Wolf", 2, 2));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear), Target.Of(wolf) };
        s.Attacker.Act = (_, legal) => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == engine) is { } use ? use : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(wolf).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
    }

    private static CardDefinition Merfolk(string name) => Make(name, "Creature — Merfolk", "{}", "", "1/1");

    [Fact]
    public async Task TapThreeMerfolkIncludingTheSourceToDraw()
    {
        var s = new Scenario();
        var lord = s.Add(P0, Make("Tide Lord", "Creature — Merfolk", """
            { "abilities": [{ "cost": "tapPermanents:3:Merfolk", "effects": [{ "draw": 1 }], "text": "Tap three untapped Merfolk you control: draw a card." }] }
            """, "", "1/1"));
        var kinA = s.Add(P0, Merfolk("Tide Kin"));
        var kinB = s.Add(P0, Merfolk("Tide Kin"));
        int library = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (library < 0) library = s.Game.State.GetPlayer(P0).Library.Count;
            return legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == lord) is { } use ? use : PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(s.Card(lord).Tapped);
        Assert.True(s.Card(kinA).Tapped);
        Assert.True(s.Card(kinB).Tapped);
        Assert.Equal(library - 1, s.Game.State.GetPlayer(P0).Library.Count); // drew a card (the hand is back to seven after cleanup)
    }

    [Fact]
    public async Task RemovingACounterAsACostTakesItFromAnotherPermanentOnly()
    {
        var s = new Scenario();
        var lens = s.Add(P0, Make("Counter Lens", "Artifact", """{ "abilities": [{ "cost": "{T}, removeCounterFrom:other", "effects": [{ "gainLife": 1 }] }] }"""));
        var battery = s.Add(P0, Make("Old Battery", "Artifact", "{}"));
        s.Card(lens).Counters[CounterKind.PlusOnePlusOne] = 1;
        s.Card(battery).Counters[CounterKind.PlusOnePlusOne] = 2;
        s.Attacker.Choose = (_, req) => req.Options.Where(o => o.Id == battery).Select(o => o.Id).ToList();
        s.Attacker.Act = (_, legal) => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == lens) is { } use ? use : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(1, s.Card(battery).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(1, s.Card(lens).CounterCount(CounterKind.PlusOnePlusOne));
    }

    private const string LedgerScript = """
        { "abilities": [{ "trigger": "opponentGainsLife",
            "when": { "all": ["triggeredPlayerIsActive", { "triggeredPlayerControls": { "types": ["artifact"], "name": "Tidal Ledger" } }] },
            "effects": [{ "gainLife": "triggerAmount" }], "text": "Whenever an opponent gains life during their turn, you gain that much life." }] }
        """;

    /// <summary>The life player 0 gains while player 1 gains 3 life in the given player's turn.</summary>
    private static async Task<int> LifeGainedByOwnerWhenOpponentGainsInTurnOf(PlayerId active, int untilTurn)
    {
        var s = new Scenario();
        s.Add(P0, Make("Tidal Ledger", "Artifact", LedgerScript));
        s.Add(P1, Make("Tidal Ledger", "Artifact", "{}"));
        s.Lands(P1, 1);
        var gift = s.InHand(P1, Make("Tidal Gift", "Instant", """{ "spell": { "effects": [{ "gainLife": 3 }] } }""", "{R}"));
        bool cast = false;
        s.Defender.Act = (_, legal) =>
        {
            if (!cast && s.Game.State.ActivePlayer == active && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == gift) is { } play) { cast = true; return play; }
            return PassPriority.Instance;
        };
        int life = s.Game.State.GetPlayer(P0).Life;
        await s.RunUntilTurn(untilTurn);
        Assert.True(cast);
        return s.Game.State.GetPlayer(P0).Life - life;
    }

    [Fact]
    public async Task AnOpponentsLifeGainDuringTheirTurnGainsYouTheSameLife()
    {
        Assert.Equal(3, await LifeGainedByOwnerWhenOpponentGainsInTurnOf(P1, untilTurn: 3));
    }

    [Fact]
    public async Task AnOpponentsLifeGainDuringYourTurnGainsYouNothing()
    {
        Assert.Equal(0, await LifeGainedByOwnerWhenOpponentGainsInTurnOf(P0, untilTurn: 2));
    }

    [Fact]
    public async Task AnAbilityXIsTheManaValueOfTheExiledArtifactsAndLimitsTheReturnedCard()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Plains);
        Mountains(s, 2);
        var kiln = s.Add(P0, Make("Relic Kiln", "Artifact", """
            { "abilities": [{ "cost": "{2}{W}, {T}", "exileYouControl": { "types": ["artifact"] }, "xFromExiledManaValue": true, "sorcery": true,
              "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["artifact"] } }],
              "effects": [{ "reanimate": "target" }], "text": "Exile any number of other artifacts you control, then return an artifact card with mana value X or less from your graveyard." }] }
            """));
        var cog = s.Add(P0, Make("Brass Cog", "Artifact", "{}", "{1}"));
        var gear = s.Add(P0, Make("Iron Gear", "Artifact", "{}", "{2}"));
        var three = PutInGraveyard(s, P0, Make("Three Drum", "Artifact", "{}", "{3}"));
        var four = PutInGraveyard(s, P0, Make("Four Anvil", "Artifact", "{}", "{4}"));
        var picked = new List<CardId>();
        s.Attacker.Choose = (_, req) =>
        {
            var next = req.Options.FirstOrDefault(o => (o.Id == cog || o.Id == gear) && !picked.Contains(o.Id));
            if (next is null) return Array.Empty<CardId>();
            picked.Add(next.Id);
            return new[] { next.Id };
        };
        var legalTargets = new List<CardId>();
        s.Attacker.Targets = (_, req) =>
        {
            legalTargets.AddRange(req.LegalAt(0).Where(t => t.Card is not null).Select(t => t.Card!.Value));
            return new[] { Target.Of(three) };
        };
        s.Attacker.Act = (_, legal) => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == kiln) is { } use ? use : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(three).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(four).Zone);
        Assert.DoesNotContain(four, legalTargets);
        Assert.Equal(Zone.Exile, s.Card(cog).Zone);
        Assert.Equal(Zone.Exile, s.Card(gear).Zone);
    }

    [Fact]
    public async Task AChangedCreatureTypeTextMakesItAVampireUntilItLeavesTheBattlefield()
    {
        var s = new Scenario();
        Mountains(s, 2);
        var lord = s.Add(P1, Make("Merfolk Lord", "Creature — Merfolk", """
            { "abilities": [{ "static": { "affects": "creatures:you", "other": true, "filter": { "subtype": "Merfolk" }, "pump": [1, 1] }, "text": "Other Merfolk you control get +1/+1." }] }
            """, "{R}", "2/2"));
        var swap = s.InHand(P0, Make("Mind Swap", "Sorcery", """
            { "spell": { "targets": ["creature"], "effects": [{ "gainControl": "target" }, { "changeCreatureTypeText": "target", "to": "Vampire" }] } }
            """, "{R}"));
        var bounce = s.InHand(P0, Make("Quiet Return", "Sorcery", """{ "spell": { "targets": ["creature"], "effects": [{ "bounce": "target" }] } }""", "{R}"));
        var fang = s.Add(P0, Scenario.Creature("Old Fang", 2, 2) with { Subtypes = new[] { "Vampire" } });
        var walker = s.Add(P0, Make("Tide Walker", "Creature — Merfolk", "{}", "", "2/2"));
        s.Lands(P1, 1);
        s.Defender.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == lord) is { } recast ? recast : PassPriority.Instance;
        s.Attacker.Option = (_, req) => req.Options.ToList().IndexOf("Merfolk");
        s.Attacker.Targets = (_, _) => new[] { Target.Of(lord) };
        bool swapped = false, bounced = false;
        string name = "";
        bool vampire = false, merfolkAfterSwap = true;
        int fangPower = 0, walkerPower = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (!swapped && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == swap) is { } first) { swapped = true; return first; }
            if (swapped && !bounced && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == bounce) is { } second)
            {
                bounced = true;
                name = s.Card(lord).Name;
                vampire = s.Card(lord).HasSubtype("Vampire");
                merfolkAfterSwap = s.Card(lord).HasSubtype("Merfolk");
                fangPower = s.Card(fang).Power;
                walkerPower = s.Card(walker).Power;
                return second;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.True(vampire);
        Assert.False(merfolkAfterSwap);
        Assert.Equal("Merfolk Lord", name);
        Assert.Equal(3, fangPower); // +1/+1 to the other Vampire you control
        Assert.Equal(2, walkerPower); // not to a Merfolk you control
        Assert.Equal(Zone.Battlefield, s.Card(lord).Zone);
        Assert.Equal(P1, s.Card(lord).Controller);
        Assert.True(s.Card(lord).HasSubtype("Merfolk"));
        Assert.False(s.Card(lord).HasSubtype("Vampire"));
        Assert.Empty(s.Card(lord).TextChanges);
    }

    [Fact]
    public async Task ACreatureThatEntersAttackingFromTheOpponentsHandReturnsAtTheEndStep()
    {
        var s = new Scenario();
        var captain = s.Add(P0, Make("Raid Captain", "Creature — Human Soldier", """
            { "abilities": [{ "trigger": "attacks", "effects": [{ "putFromHandOfAttacking": "defendingPlayer", "filter": { "types": ["creature"] } }] }] }
            """, "", "2/2"));
        var wolf = s.InHand(P1, Scenario.Creature("Lurking Cub", 3, 3));
        s.Attacker.Choose = (_, req) => req.Options.Take(1).Select(o => o.Id).ToList();
        bool sawTapped = false, sawAttacking = false;
        s.Attacker.Act = (_, _) =>
        {
            if (s.Card(wolf).Zone == Zone.Battlefield)
            {
                sawTapped |= s.Card(wolf).Tapped;
                sawAttacking |= s.Game.State.Combat?.Attacks.Any(a => a.Attacker == wolf) == true;
                Assert.Equal(P0, s.Card(wolf).Controller);
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(sawTapped);
        Assert.True(sawAttacking);
        Assert.Equal(Zone.Hand, s.Card(wolf).Zone);
        Assert.Contains(wolf, s.Game.State.GetPlayer(P1).Hand);
    }

    /// <summary>Player 1 casts a spell at player 0's creature or at its own; player 0's artifact may counter the spell it targets.</summary>
    private static async Task<(Zone Charm, Zone Cub, Zone Bear)> SpellAgainst(bool yourCreature)
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Island);
        var charm = s.Add(P0, Make("Ward Charm", "Artifact", """
            { "abilities": [{ "cost": "{U}, sacrifice", "targets": [{ "kind": "spellOrAbility", "targetsYouOrYourCreature": true }], "effects": [{ "counter": "target" }], "text": "{U}, Sacrifice this artifact: Counter target spell or ability that targets you or a creature you control." }] }
            """));
        var cub = s.Add(P0, Scenario.Creature("Cub", 1, 1));
        var bear = s.Add(P1, Scenario.Creature("Bear", 1, 1));
        var jolt = s.InHand(P1, Make("Wild Jolt", "Instant", """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }] } }""", "{R}"));
        s.Lands(P1, 1);
        var victim = yourCreature ? cub : bear;
        s.Defender.Targets = (_, _) => new[] { Target.Of(victim) };
        s.Defender.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == jolt) is { } cast ? cast : PassPriority.Instance;
        s.Attacker.Act = (_, legal) => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == charm) is { } use ? use : PassPriority.Instance;
        await s.RunUntilTurn();
        return (s.Card(charm).Zone, s.Card(cub).Zone, s.Card(bear).Zone);
    }

    [Fact]
    public async Task ASpellOrAbilityTargetingYourCreatureCanBeCounteredButNotOneTargetingAnOpponentsCreature()
    {
        var mine = await SpellAgainst(yourCreature: true);
        Assert.Equal(Zone.Graveyard, mine.Charm); // sacrificed to counter the spell aimed at your creature
        Assert.Equal(Zone.Battlefield, mine.Cub);

        var theirs = await SpellAgainst(yourCreature: false);
        Assert.Equal(Zone.Battlefield, theirs.Charm);
        Assert.Equal(Zone.Graveyard, theirs.Bear); // the spell resolved
    }

    [Fact]
    public async Task AControlledByMonarchFilterAppliesOnlyToTheMonarchsCreatures()
    {
        foreach (var monarch in new[] { P0, P1 })
        {
            var s = new Scenario();
            s.Add(P0, Make("Crown Tracker", "Artifact", """{ "abilities": [{ "static": { "affects": "creatures", "filter": { "controlledByMonarch": true }, "pump": [1, 1] }, "text": "Creatures the monarch controls get +1/+1." }] }"""));
            var mine = s.Add(P0, Scenario.Creature("Mine", 2, 2));
            var theirs = s.Add(P1, Scenario.Creature("Theirs", 2, 2));
            s.Game.State.Monarch = monarch;
            s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>(); // combat damage to the monarch would move the crown
            await s.RunUntilTurn();

            Assert.Equal((monarch, monarch == P0 ? 3 : 2, monarch == P1 ? 3 : 2), (s.Game.State.Monarch!.Value, s.Card(mine).Power, s.Card(theirs).Power));
        }
    }

    [Fact]
    public async Task ADamageDealtToTheOpponentByYourSourceTriggersTheArtifact()
    {
        var s = new Scenario();
        Mountains(s, 1);
        s.Add(P0, Make("Ember Ward", "Enchantment", """{ "abilities": [{ "trigger": "yourSourcesDealDamageToOpponents", "effects": [{ "gainLife": 1 }], "text": "Whenever a source you control deals damage to an opponent, you gain 1 life." }] }"""));
        var ping = s.InHand(P0, Make("Scorch Ping", "Instant", """{ "spell": { "effects": [{ "damage": 2, "to": "opponents" }] } }""", "{R}"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == ping) is { } cast ? cast : PassPriority.Instance;
        int life = s.Game.State.GetPlayer(P0).Life, opponent = s.Game.State.GetPlayer(P1).Life;
        await s.RunUntilTurn();

        Assert.Equal(life + 1, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(opponent - 2, s.Game.State.GetPlayer(P1).Life);
    }

    /// <summary>Whether the victim is still tapped at player 1's untap step, with the anchor's lock in place or after the anchor is destroyed.</summary>
    private static async Task<bool> VictimTappedAfterUntap(bool anchorDestroyed)
    {
        var s = new Scenario();
        Mountains(s, 2);
        var anchor = s.Add(P0, Make("Iron Anchor", "Artifact", """
            { "abilities": [{ "cost": "{1}", "targets": ["creature"], "effects": [{ "tap": "target" }, { "doesntUntapWhileYouControlSource": "target" }], "text": "Tap target creature. It doesn't untap while you control this artifact." }] }
            """));
        var victim = s.Add(P1, Scenario.Creature("Victim", 2, 2));
        var snap = s.InHand(P0, Make("Snap Off", "Instant", """{ "spell": { "targets": ["artifact:you"], "effects": [{ "destroy": "target" }] } }""", "{R}"));
        bool used = false;
        s.Attacker.Targets = (_, req) => new[] { req.LegalAt(0).Any(t => t.Card == victim) ? Target.Of(victim) : Target.Of(anchor) };
        s.Attacker.Act = (_, legal) =>
        {
            if (!used && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == anchor) is { } use) { used = true; return use; }
            if (anchorDestroyed && used && s.Card(victim).Tapped && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == snap) is { } cast) return cast;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);
        return s.Card(victim).Tapped;
    }

    [Fact]
    public async Task ACreatureTappedWithDoesntUntapStaysTappedUntilTheSourceLeaves()
    {
        Assert.True(await VictimTappedAfterUntap(anchorDestroyed: false));
        Assert.False(await VictimTappedAfterUntap(anchorDestroyed: true));
    }

    [Fact]
    public async Task AnUnlessTapsItEffectLetsTheControllerTapTheCreatureInsteadOfTheOtherwiseEffect()
    {
        var s = new Scenario();
        Mountains(s, 1);
        var bear = s.Add(P1, Scenario.Creature("Bear", 2, 2));
        var hold = s.InHand(P0, Make("Hold Still", "Sorcery", """{ "spell": { "targets": ["creature"], "effects": [{ "unlessTapsIt": "target", "otherwise": [{ "destroy": "target" }] }] } }""", "{R}"));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        bool tappedAfter = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Card(hold).Zone == Zone.Graveyard) tappedAfter = s.Card(bear).Tapped;
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == hold) is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone); // its controller tapped it (the default answer is yes)
        Assert.True(tappedAfter);
    }
}
