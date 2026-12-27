// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Vocabulary and printed keyword lines found missing by a check of every card against its text.
/// </summary>
public class CardAuditVocabularyTests
{
    private static int _next;

    /// <summary>A card from invented oracle data and a script, built through the card factory like an import; it must be fully supported.</summary>
    private static CardDefinition Make(string name, string typeLine, string manaCost, string script, string oracle = "", string? power = null, string? toughness = null, params string[] keywords)
    {
        var (definition, support, notes) = Build(name, typeLine, manaCost, script, oracle, power, toughness, keywords);
        Assert.True(support == CardSupport.Full, string.Join("; ", notes));
        return definition;
    }

    /// <summary>The same card built without asserting its support, with the factory's notes on what is missing.</summary>
    private static (CardDefinition Definition, CardSupport Support, IReadOnlyList<string> Notes) Build(string name, string typeLine, string manaCost, string script,
        string oracle, string? power, string? toughness, string[] keywords)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"audit-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = manaCost,
            ["type_line"] = typeLine, ["oracle_text"] = oracle, ["keywords"] = keywords,
            ["colors"] = new[] { "W", "U", "B", "R", "G" }.Where(c => manaCost.Contains(c)).ToArray(),
        };
        if (power is not null) { fields["power"] = power; fields["toughness"] = toughness; }
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        return (definition, support, CardFactory.Explain(record, parsed));
    }

    /// <summary>Player 0 casts whatever it can, the last copy of each spell in hand; never attacks.</summary>
    private static Scenario Casting()
    {
        var s = new Scenario();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().Cast<PlayerAction>().LastOrDefault() ?? PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        return s;
    }

    [Fact]
    public async Task HasAnyCountersFilterGivesFlyingToCreaturesWithAnyCounter()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Banner", "Enchantment", "{1}", """{ "abilities": [{ "static": { "affects": "creatures:you", "filter": { "hasAnyCounters": true }, "keywords": ["Flying"] }, "text": "Creatures you control with counters on them have flying." }] }""", "Creatures you control with counters on them have flying."));
        var charged = s.Add(P0, Creature("Test Courier", 1, 1));
        s.Card(charged).Counters[CounterKind.Charge] = 1;
        var grown = s.Add(P0, Creature("Test Sapling", 1, 1));
        s.Card(grown).Counters[CounterKind.PlusOnePlusOne] = 1;
        var bare = s.Add(P0, Creature("Test Bear", 2, 2));
        await s.RunUntilTurn();
        Assert.True(s.Card(charged).Has(Keyword.Flying));
        Assert.True(s.Card(grown).Has(Keyword.Flying));
        Assert.False(s.Card(bare).Has(Keyword.Flying));
    }

    [Fact]
    public async Task AddedColorsAreAddedToTheCreatureColors()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Dye", "Enchantment", "{B}", """{ "abilities": [{ "static": { "affects": "creatures:you", "addColors": ["B"] }, "text": "Creatures you control are black in addition to their other colors." }] }""", "Creatures you control are black in addition to their other colors."));
        var green = s.Add(P0, Make("Test Sprout", "Creature — Plant", "{1}{G}", "{}", "", "1", "1"));
        await s.RunUntilTurn();
        Assert.Contains("G", s.Card(green).Colors);
        Assert.Contains("B", s.Card(green).Colors);
    }

    [Fact]
    public async Task CantBlockThisTurnWithControlledByTargetCoversOnlyThatPlayersCreatures()
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Add(P1, Creature("Test Wall", 0, 4));
        s.Add(P0, Creature("Test Guard", 1, 4));
        s.InHand(P0, Make("Test Silence", "Sorcery", "{R}", """{ "spell": { "targets": ["opponent"], "effects": [{ "cantBlockThisTurn": { "types": ["creature"] }, "controlledBy": "target" }] } }"""));
        // The state is read once the spell has resolved, while the rule still applies this turn.
        List<(ObjectFilter Filter, PlayerId Controller, int Turn)>? seen = null;
        var act = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            seen ??= s.Game.State.CantBlockThisTurn.Count > 0 ? s.Game.State.CantBlockThisTurn.ToList() : null;
            return act(view, legal);
        };
        await s.RunUntilTurn();
        Assert.NotNull(seen);
        var rule = Assert.Single(seen!);
        Assert.Equal(P1, rule.Filter.OfPlayer);
        Assert.Equal(CardType.Creature, rule.Filter.Types);
    }

    [Fact]
    public async Task ScryWithTargetOpponentMakesThatOpponentScryNotYou()
    {
        var s = Casting();
        s.Lands(P0, 1);
        bool attackerScried = false, defenderScried = false;
        s.Attacker.Choose = (_, request) => { if (request.Purpose == CardChoicePurpose.ScryToBottom) attackerScried = true; return Array.Empty<CardId>(); };
        s.Defender.Choose = (_, request) => { if (request.Purpose == CardChoicePurpose.ScryToBottom) defenderScried = true; return Array.Empty<CardId>(); };
        s.InHand(P0, Make("Test Oracle", "Sorcery", "{R}", """{ "spell": { "targets": ["opponent"], "effects": [{ "scry": 1, "who": "target" }] } }"""));
        await s.RunUntilTurn();
        Assert.True(defenderScried);
        Assert.False(attackerScried);
    }

    [Fact]
    public async Task RemoveUpToCountersWithExactlyRemovesExactlyThatMany()
    {
        var s = Casting();
        s.Lands(P0, 1);
        var bear = s.Add(P1, Creature("Test Bear", 2, 2));
        s.Card(bear).Counters[CounterKind.PlusOnePlusOne] = 3;
        // Asked for a number, the controller would pick the fewest: the exact count has to come from the rules, not the choice.
        s.Attacker.Number = (_, request) => request.Min;
        s.InHand(P0, Make("Test Thinning", "Sorcery", "{R}", """{ "spell": { "targets": ["creature"], "effects": [{ "removeUpToCounters": 2, "exactly": true, "from": "target" }] } }"""));
        await s.RunUntilTurn();
        Assert.Equal(1, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task BlinkWithCountersReturnsTheCreatureWithThoseCounters()
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Add(P0, Creature("Test Bear", 2, 2));
        s.InHand(P0, Make("Test Return", "Sorcery", "{R}", """{ "spell": { "targets": ["creature:you"], "effects": [{ "blink": "target", "counters": 1 }] } }"""));
        await s.RunUntilTurn();
        var returned = s.Game.State.Battlefield.Select(s.Card).Single(c => c.Name == "Test Bear");
        Assert.Equal(1, returned.CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AttacksPlayerUntilEndOfYourNextTurnMakesTheCreatureAttackThatPlayerOnTheOpponentsTurn()
    {
        var s = Casting();
        s.Lands(P0, 1);
        var forced = s.Add(P1, Creature("Test Brute", 2, 2));
        s.Add(P1, Creature("Test Scout", 1, 1)); // not forced: it stays home
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == forced) };
        s.InHand(P0, Make("Test Compel", "Sorcery", "{R}", """{ "spell": { "targets": ["creature"], "effects": [{ "attacksPlayerUntilEndOfYourNextTurn": "target", "player": "you" }] } }"""));
        var refused = await Record.ExceptionAsync(async () =>
        {
            s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>(); // staying home with it isn't legal
            await s.RunUntilTurn(3);
        });
        Assert.Contains("must attack", refused?.Message);
    }

    [Fact]
    public void PrintedNinjutsuLineGetsTheNinjutsuAbilityWithoutAScript()
    {
        var definition = Make("Test Lurker", "Creature — Ninja", "{2}{U}", "{}", "Ninjutsu {1}{U}", "2", "2", "Ninjutsu");
        Assert.Contains(definition.Abilities.OfType<ActivatedAbility>(), a => a.Cost.Ninjutsu);
    }

    [Fact]
    public void PrintedFirebendingLineGetsTheAttackTriggerWithoutAScript()
    {
        var definition = Make("Test Blaze", "Creature — Human", "{R}", "{}", "Firebending 2", "2", "2", "Firebending");
        Assert.Contains(definition.Abilities.OfType<TriggeredAbility>(), a => a.Trigger == TriggerEvent.Attacks && a.Text.StartsWith("Firebending 2", StringComparison.Ordinal));
    }

    [Fact]
    public void WardWithAPaymentCommaReadsBothParts()
    {
        var definition = Make("Test Guard", "Creature — Wall", "{1}", "{}", "Ward—{2}, Pay 2 life.", "1", "3", "Ward");
        Assert.Equal(ManaCost.Parse("{2}"), definition.WardMana);
        Assert.Equal(2, definition.WardLife);
    }

    [Fact]
    public void HexproofFromEachColorGivesAllFiveColors()
    {
        var definition = Make("Test Cloak", "Creature — Spirit", "{1}", "{}", "Hexproof from each color", "1", "1", "Hexproof from");
        Assert.Equal(new[] { "W", "U", "B", "R", "G" }, definition.HexproofFromColors);
    }

    [Fact]
    public void EquipCommanderOnlyTargetsACommander()
    {
        var definition = Make("Test Blade", "Artifact — Equipment", "{1}", "{}", "Equip commander {3}");
        var equip = definition.Abilities.OfType<ActivatedAbility>().Single(a => a.IsEquip);
        Assert.True(equip.Targets.Single().Filter is { Commander: true });
    }

    [Fact]
    public void AuraWithoutItsAuraKeyIsNotFullySupportedAndWithOneIsFullySupported()
    {
        var (_, missing, notes) = Build("Test Veil", "Enchantment — Aura", "{1}", """{ "abilities": [{ "static": { "affects": "enchanted", "pump": [1, 1] }, "text": "Enchanted creature gets +1/+1." }] }""", "Enchanted creature gets +1/+1.", null, null, Array.Empty<string>());
        Assert.Equal(CardSupport.Unsupported, missing);
        Assert.Contains(notes, n => n.Contains("what it enchants", StringComparison.Ordinal));
        var (_, withAura, _) = Build("Test Veil", "Enchantment — Aura", "{1}", """{ "aura": "creature", "abilities": [{ "static": { "affects": "enchanted", "pump": [1, 1] }, "text": "Enchanted creature gets +1/+1." }] }""", "Enchanted creature gets +1/+1.", null, null, Array.Empty<string>());
        Assert.Equal(CardSupport.Full, withAura);
    }

    [Fact]
    public async Task PermanentsSacrificedAtTheSameTimeSeeEachOther()
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Add(P0, Make("Test Watcher", "Creature — Goblin", "{1}", """{ "abilities": [{ "trigger": "playerSacrifices", "filter": { "controller": "any" }, "effects": [{ "gainLife": 1 }], "text": "Whenever a player sacrifices a permanent, you gain 1 life." }] }""", "Whenever a player sacrifices a permanent, you gain 1 life.", "1", "1"));
        s.Add(P1, Creature("Test Hostage", 1, 1));
        s.InHand(P0, Make("Test Edict", "Sorcery", "{1}", """{ "spell": { "effects": [{ "sacrifice": 1, "filter": { "types": ["creature"] }, "who": "everyone" }] } }"""));
        int life = Life(s);
        await s.RunUntilTurn();
        Assert.Equal(life + 2, Life(s));
    }

    [Fact]
    public async Task CreaturesLeavingAtTheSameTimeSeeEachOther()
    {
        var s = Casting();
        s.Lands(P0, 1);
        var mourner = Make("Test Mourner", "Creature — Spirit", "{1}", """{ "abilities": [{ "trigger": "creatureLeaves", "filter": { "types": ["creature"], "other": true }, "effects": [{ "gainLife": 1 }], "text": "Whenever another creature leaves the battlefield, you gain 1 life." }] }""", "Whenever another creature leaves the battlefield, you gain 1 life.", "1", "1");
        s.Add(P0, mourner);
        s.Add(P0, mourner);
        s.InHand(P0, Make("Test Sweep", "Sorcery", "{1}", """{ "spell": { "effects": [{ "bounceAll": { "types": ["creature"] } }] } }"""));
        int life = Life(s);
        await s.RunUntilTurn();
        Assert.Equal(life + 2, Life(s));
    }

    [Fact]
    public async Task PermanentEntersFilterWithSubtypeTriggersForANoncreatureGoblin()
    {
        var s = Casting();
        s.Lands(P0, 2);
        s.Add(P0, Make("Test Herald", "Creature — Goblin", "{1}", """{ "abilities": [{ "trigger": "permanentEnters", "filter": { "subtype": "Goblin", "controller": "you" }, "effects": [{ "gainLife": 1 }], "text": "Whenever a Goblin you control enters, you gain 1 life." }] }""", "Whenever a Goblin you control enters, you gain 1 life.", "1", "1"));
        s.InHand(P0, Make("Test Seal", "Kindred Enchantment — Goblin", "{1}", "{}"));
        int life = Life(s);
        await s.RunUntilTurn();
        Assert.Equal(life + 1, Life(s));
    }

    [Fact]
    public async Task CardsInHandCycleForTheCostAPermanentGivesThem()
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Add(P0, Make("Test Reform", "Enchantment", "{1}{R}", """{ "handCardsHaveCycling": { "filter": { "types": ["land"] }, "cost": "{R}" } }""", "Each land card in your hand has cycling {R}."));
        var land = s.InHand(P0, Make("Test Hall", "Land", "", "{}"));
        var bear = s.InHand(P0, Creature("Test Bear", 9, 9));
        var offered = new HashSet<CardId>();
        s.Attacker.Act = (_, legal) =>
        {
            var cycle = legal.OfType<ActivateAbility>().Where(a => a.Source == land || a.Source == bear).ToList();
            offered.UnionWith(cycle.Select(a => a.Source));
            return (PlayerAction?)cycle.FirstOrDefault() ?? PassPriority.Instance;
        };
        int library = s.Game.State.GetPlayer(P0).Library.Count;
        await s.RunUntilTurn();
        Assert.Equal(new[] { land }, offered);
        Assert.Equal(Zone.Graveyard, s.Card(land).Zone);
        Assert.True(s.Game.State.GetPlayer(P0).Library.Count < library);
    }

    [Fact]
    public async Task TypecyclingGivenToEveryHandWorksForTheOpponentsPermanentToo()
    {
        var s = Casting();
        s.Lands(P0, 3);
        s.Add(P1, Make("Test Caller", "Creature — Goblin", "{2}{R}", """{ "handCardsHaveCycling": { "filter": { "subtype": "Goblin" }, "cost": "{3}", "type": "Goblin", "eachPlayer": true } }""", "Each Goblin card in each player's hand has goblincycling {3}.", "2", "2"));
        var goblin = s.InHand(P0, Make("Test Runner", "Creature — Goblin", "{9}", "{}", "", "1", "1"));
        s.Attacker.Act = (_, legal) => (PlayerAction?)legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == goblin) ?? PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, s.Card(goblin).Zone);
    }

    [Theory]
    [InlineData("Each land card in your hand has cycling {R}.", "Cycling")]
    [InlineData("Proliferate.", "Proliferate")]
    [InlineData("Populate. (Create a token that's a copy of a creature token you control.)", "Populate")]
    public void ASentenceIsNotAKeywordTheCardHas(string oracle, string keyword)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"audit-vocabulary-{_next++}", ["name"] = "Test Lesson", ["layout"] = "normal", ["mana_cost"] = "{1}{R}",
            ["type_line"] = "Enchantment", ["oracle_text"] = oracle, ["keywords"] = new[] { keyword }, ["colors"] = new[] { "R" },
        };
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        Assert.Equal(CardSupport.Unsupported, CardFactory.Create(record, null).Support);
    }

    private static int Life(Scenario s) => s.Game.State.GetPlayer(P0).Life;
}
