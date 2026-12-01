// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Vocabulary of a racing set and its commander decks: granted embalm, embalmed copies, blocks if able, exiling as it enters,
/// mana for a target player, searching by exact mana value, each player choosing what to destroy, extra combats with an untap
/// at each one, "attacked this combat", base power set from another creature, and a copy that's an artifact too.
/// </summary>
public class DriftVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string script, string cost = "", string? pt = null, string text = "", params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"drift-vocab-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static CardId InGraveyard(Scenario s, PlayerId owner, CardDefinition card)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        s.Card(id).Zone = Zone.Graveyard;
        player.Graveyard.Add(id);
        return id;
    }

    private static Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> ActivateEach(params CardId[] sources) => (_, legal) =>
        sources.Select(src => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == src)).FirstOrDefault(a => a is not null) is { } act
            ? act : PassPriority.Instance;

    private static IEnumerable<Card> Tokens(Scenario s, string name) =>
        s.Game.State.Battlefield.Select(s.Game.State.GetCard).Where(c => c.Name == name && c.PrintedDefinition.IsToken);

    [Fact]
    public async Task GrantedEmbalmMakesAWhiteZombieCopyWithNoManaCost()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var wraps = s.Add(P0, Make("Shroud Wraps", "Artifact", """
            { "abilities": [{ "cost": "{T}", "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["creature"] } }],
                "effects": [{ "grantEmbalm": "target" }], "text": "{T}: Target creature card in your graveyard gains embalm until end of turn." }] }
            """, "{2}{B}{B}"));
        var bear = InGraveyard(s, P0, Scenario.Creature("Grave Bear", 2, 2));
        s.Attacker.Act = ActivateEach(wraps, bear);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(bear).Zone);
        var token = Assert.Single(Tokens(s, "Grave Bear"));
        Assert.Equal(new[] { "W" }, token.Definition.Colors);
        Assert.Contains("Zombie", token.Definition.Subtypes);
        Assert.Equal(0, token.Definition.ManaCost.ManaValue);
    }

    [Fact]
    public async Task AnEmbalmedShapeshifterEntersAsAWhiteZombieCopy()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P1, Scenario.Creature("Hill Giant", 3, 3) with { Colors = new[] { "R" } });
        var vizier = InGraveyard(s, P0, Make("Face Vizier", "Creature — Shapeshifter Cleric", """
            { "entersAsCopy": { "types": ["creature"], "controller": "any" }, "entersAsCopyIfEmbalmed": true }
            """, "{2}{U}{U}", "0/0",
            "You may have this creature enter as a copy of any creature on the battlefield, except if this creature was embalmed, the token has no mana cost, it's white, and it's a Zombie in addition to its other types.\nEmbalm {1}"));
        s.Attacker.Act = ActivateEach(vizier);
        s.Attacker.Choose = (_, request) => request.Options.Take(Math.Max(1, request.Min)).Select(c => c.Id).ToList();
        await s.RunUntilTurn();

        var token = Assert.Single(Tokens(s, "Hill Giant"));
        Assert.Equal(new[] { "W" }, token.Definition.Colors);
        Assert.Contains("Zombie", token.Definition.Subtypes);
        Assert.Equal(0, token.Definition.ManaCost.ManaValue);
    }

    [Fact]
    public async Task ACreatureThatBlocksIfAbleBlocks()
    {
        var s = new Scenario();
        s.Add(P0, Scenario.Creature("Raider", 2, 2));
        var guard = s.Add(P1, Scenario.Creature("Drafted Guard", 1, 1, Keyword.BlocksEachCombat));
        s.Defender.Block = (_, _, _) => s.Defender.LastBlockRequest!.Complete(Array.Empty<BlockDeclaration>());
        var blocks = new List<CardId>();
        s.Game.EventRaised += e => { if (e is BlockerDeclared b) blocks.Add(b.Blocker); };
        await s.RunUntilTurn();
        Assert.Contains(guard, s.Defender.LastBlockRequest!.MustBlock);
        Assert.False(s.Defender.LastBlockRequest.IsLegal(Array.Empty<BlockDeclaration>(), out _));
        Assert.Contains(guard, blocks);
    }

    [Fact]
    public async Task ExilingCardsAsItEntersGivesCountersAndLinksThem()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var first = InGraveyard(s, P0, Scenario.Creature("Old Bones", 1, 1));
        var second = InGraveyard(s, P0, Scenario.Creature("Older Bones", 2, 2));
        var ooze = s.InHand(P0, Make("Revered Ooze", "Legendary Creature — Ooze", """
            { "asEntersExileFromGraveyard": { "filter": { "types": ["creature"] }, "countersEach": 3 } }
            """, "{X}{1}", "0/0",
            "As this creature enters, exile up to X creature cards from your graveyard. It enters with three +1/+1 counters on it for each creature card exiled this way."));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == ooze) is { } cast ? cast : PassPriority.Instance;
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(ooze).Zone);
        Assert.Equal(6, s.Card(ooze).CounterCount(Abilities.CounterKind.PlusOnePlusOne));
        Assert.All(new[] { first, second }, id =>
        {
            Assert.Equal(Zone.Exile, s.Card(id).Zone);
            Assert.Equal(ooze, s.Card(id).ExiledWith?.Source);
            Assert.Equal(s.Card(ooze).Version, s.Card(id).ExiledWith?.Version);
        });
    }

    [Fact]
    public async Task AnImprintedCardGivesManaOfOnlyItsColors()
    {
        var s = new Scenario();
        var mox = s.InHand(P0, Make("Polished Mox", "Artifact", """
            { "extraMana": [{ "types": "any", "colorsAmongExiledWithThis": true }], "abilities": [
                { "trigger": "enters", "effects": [{ "exileFromHand": 1, "upTo": true, "linked": true, "filter": { "not": ["artifact", "land"] } }],
                  "text": "Imprint — When this artifact enters, you may exile a nonartifact, nonland card from your hand." }] }
            """, "{0}", text: "Imprint — When this artifact enters, you may exile a nonartifact, nonland card from your hand.\n{T}: Add one mana of any of the exiled card's colors."));
        var goblin = s.InHand(P0, Scenario.Creature("Red Goblin", 1, 1) with { Colors = new[] { "R" } });
        // A red artifact spell can't be imprinted; the mox's red mana pays for it.
        var construct = s.InHand(P0, Scenario.Creature("Red Construct", 1, 1) with { Colors = new[] { "R" }, Types = CardType.Artifact | CardType.Creature, ManaCost = ManaCost.Parse("{R}") });
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == mox) is { } cast ? cast
            : legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == construct) is { } second ? second : PassPriority.Instance;
        var offered = new List<CardId>();
        s.Attacker.Choose = (_, request) => { offered.AddRange(request.Options.Select(c => c.Id)); return request.Options.Take(request.Max).Select(c => c.Id).ToList(); };
        var added = new List<ManaType>();
        s.Game.EventRaised += e => { if (e is ManaAdded { Source: { } manaSource } m && manaSource == mox) added.Add(m.Type); };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(goblin).Zone);
        Assert.Equal(mox, s.Card(goblin).ExiledWith?.Source);
        Assert.Equal(new[] { ManaType.Red }, added);
        Assert.Equal(Zone.Battlefield, s.Card(construct).Zone);
        Assert.DoesNotContain(construct, offered);
    }

    [Fact]
    public async Task SacrificedArtifactsGiveTheTargetPlayerManaOfOneColor()
    {
        var s = new Scenario();
        var lotus = s.Add(P0, Make("Glowing Lotus", "Artifact", """
            { "abilities": [{ "cost": "{T}, sacrificeAny:artifact*X", "minX": 1, "targets": ["player"],
                "effects": [{ "addManaOneColor": { "quantity": "X", "times": 3 }, "who": "target" }],
                "text": "{T}, Sacrifice one or more artifacts: Choose a color. Target player adds three mana of the chosen color for each artifact sacrificed this way." }] }
            """, "{6}"));
        s.Attacker.Act = ActivateEach(lotus);
        s.Attacker.Number = (_, request) => request.Min;
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Player == P1) };
        var added = new List<PlayerId>();
        s.Game.EventRaised += e => { if (e is ManaAdded { Source: { } manaSource } m && s.Game.State.GetCard(manaSource).Name == "Glowing Lotus") added.Add(m.Player); };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(lotus).Zone);
        Assert.Equal(new[] { P1, P1, P1 }, added);
    }

    [Fact]
    public async Task ASearchCanAskForOneMoreThanTheSacrificedManaValue()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var bay = s.Add(P0, Make("Refit Bay", "Artifact", """
            { "abilities": [{ "cost": "{2}, {T}, sacrifice:artifact", "sorcery": true,
                "effects": [{ "search": { "types": ["artifact"] }, "to": "battlefield", "manaValueIs": { "quantity": "sacrificedManaValue", "offset": 1 } }],
                "text": "{2}, {T}, Sacrifice another artifact: Search your library for an artifact card with mana value equal to 1 plus the sacrificed artifact's mana value, put that card onto the battlefield, then shuffle. Activate only as a sorcery." }] }
            """, "{2}{U}"));
        CardDefinition Trinket(string name, string cost) => new() { Name = name, Types = CardType.Artifact, ManaCost = Mana.ManaCost.Parse(cost) };
        s.Add(P0, Trinket("One Trinket", "{1}"));
        var two = s.Game.SetupInLibrary(P0, Trinket("Two Trinket", "{2}"));
        var three = s.Game.SetupInLibrary(P0, Trinket("Three Trinket", "{3}"));
        bool restacked = false;
        s.Attacker.Act = (view, legal) =>
        {
            if (!restacked) { s.Restack(P0, two, three); restacked = true; }
            return ActivateEach(bay)(view, legal);
        };
        s.Attacker.Choose = (_, request) => request.Options.Take(Math.Max(1, request.Min)).Select(c => c.Id).ToList();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(two).Zone);
        Assert.Equal(Zone.Library, s.Card(three).Zone);
    }

    [Fact]
    public async Task EachPlayerStartingWithYouMayChooseAPermanentToDestroy()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        var relic = s.Add(P1, new CardDefinition { Name = "Old Relic", Types = CardType.Artifact, ManaCost = Mana.ManaCost.Parse("{1}") });
        var mine = s.Add(P0, new CardDefinition { Name = "My Relic", Types = CardType.Artifact, ManaCost = Mana.ManaCost.Parse("{1}") });
        var druid = s.InHand(P0, Make("Cleansing Druid", "Creature — Human Druid", """
            { "abilities": [{ "trigger": "enters", "effects": [{ "eachPlayerChoosesToDestroy": { "anyOf": [{ "types": ["artifact"] }, { "types": ["enchantment"] }] },
                "startWithYou": true, "may": true }], "text": "When this creature enters, starting with you, each player may choose an artifact or enchantment you don't control. Destroy each permanent chosen this way." }] }
            """, "{4}", "2/3"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == druid) is { } cast ? cast : PassPriority.Instance;
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(relic).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(mine).Zone);
    }

    [Fact]
    public async Task TwoExtraCombatsUntapTheCreaturesThatAttacked()
    {
        var s = new Scenario();
        s.Lands(P0, 6);
        s.Add(P0, Scenario.Creature("Racer", 2, 2));
        var throttle = s.InHand(P0, Make("Open Throttle", "Sorcery", """
            { "spell": { "effects": [{ "additionalCombatAfterThisMain": true }, { "additionalCombatAfterThisMain": true },
                { "atBeginningOfEachCombatThisTurn": [{ "untap": { "each": { "types": ["creature"], "controller": "any", "attackedThisTurn": true } } }],
                  "text": "At the beginning of each combat this turn, untap all creatures that attacked this turn." }],
              "text": "After this main phase, there are two additional combat phases.\nAt the beginning of each combat this turn, untap all creatures that attacked this turn." } }
            """, "{4}{R}{R}"));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == throttle) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();

        // Two extra combats after the first main phase, then the turn's own combat: three attacks of 2.
        Assert.Equal(14, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AnAttackTriggerCanAskWhatAttackedThisCombat()
    {
        var s = new Scenario();
        s.Add(P0, Make("Fish Captain", "Creature — Fish Pirate", """
            { "abilities": [{ "trigger": "youAttack",
                "if": { "all": [{ "atLeast": { "count": { "subtype": "Pirate", "controller": "you", "attackedThisCombat": true } }, "value": 1 },
                                { "atLeast": { "count": { "subtype": "Vehicle", "controller": "you", "attackedThisCombat": true } }, "value": 1 }] },
                "effects": [{ "draw": 3 }, { "discard": 2 }], "text": "Whenever you attack, if a Pirate and a Vehicle attacked this combat, draw three cards, then discard two cards." }] }
            """, "{1}{U}{R}", "3/3"));
        s.Add(P0, new CardDefinition { Name = "Racing Cart", Types = CardType.Artifact | CardType.Creature, Subtypes = new[] { "Vehicle" }, Power = 3, Toughness = 3, ManaCost = Mana.ManaCost.Parse("{3}") });
        int drawn = 0;
        s.Game.EventRaised += e => { if (e is CardDrawn d && d.Player == P0 && s.Game.State.TurnNumber > 0) drawn++; };
        await s.RunUntilTurn();
        Assert.Equal(3, drawn);

        var t = new Scenario();
        t.Add(P0, Make("Fish Captain", "Creature — Fish Pirate", """
            { "abilities": [{ "trigger": "youAttack",
                "if": { "all": [{ "atLeast": { "count": { "subtype": "Pirate", "controller": "you", "attackedThisCombat": true } }, "value": 1 },
                                { "atLeast": { "count": { "subtype": "Vehicle", "controller": "you", "attackedThisCombat": true } }, "value": 1 }] },
                "effects": [{ "draw": 3 }, { "discard": 2 }], "text": "Whenever you attack, if a Pirate and a Vehicle attacked this combat, draw three cards, then discard two cards." }] }
            """, "{1}{U}{R}", "3/3"));
        int alone = 0;
        t.Game.EventRaised += e => { if (e is CardDrawn d && d.Player == P0 && t.Game.State.TurnNumber > 0) alone++; };
        await t.RunUntilTurn();
        Assert.Equal(0, alone);
    }

    [Fact]
    public async Task OtherCreaturesBaseSizeBecomesThisCreaturesPower()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var racer = s.Add(P0, Make("Masked Racer", "Legendary Creature — Human Rogue", """
            { "abilities": [{ "cost": "{X}", "effects": [{ "counters": "X", "what": "self" },
                { "may": "Set the others' base size?", "effects": [{ "become": { "each": { "types": ["creature"], "controller": "you", "other": true } },
                  "powerFrom": { "power": "self" }, "toughnessFrom": { "power": "self" } }] }],
                "text": "Exhaust — {X}: Put X +1/+1 counters on this creature. Then you may have the base power and toughness of each other creature you control become equal to its power until end of turn." }] }
            """, "{G}{U}", "2/3"));
        var buddy = s.Add(P0, Scenario.Creature("Pit Crew", 1, 1));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = ActivateEach(racer);
        int buddyPower = 0;
        s.Game.EventRaised += e => { if (e is StepBegan { Step: Step.End }) buddyPower = s.Card(buddy).Power; };
        await s.RunUntilTurn();

        Assert.Equal(4, s.Card(racer).Power);
        Assert.Equal(4, buddyPower);
        Assert.Equal(1, s.Card(buddy).Power); // until end of turn
    }

    [Fact]
    public async Task ACopyCanBeAnArtifactInAdditionToItsTypesUntilEndOfTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var gizmo = s.Add(P0, new CardDefinition { Name = "Gizmo", Types = CardType.Artifact, ManaCost = Mana.ManaCost.Parse("{1}") });
        s.Add(P0, Scenario.Creature("Model Bear", 2, 2));
        var spell = s.InHand(P0, Make("Remodel", "Sorcery", """
            { "spell": { "targetRule": "allDifferent",
                "targets": [{ "kind": "artifact", "controller": "you" }, { "kind": "permanent", "controller": "you", "filter": { "types": ["creature"] } }],
                "effects": [{ "becomeCopy": "target", "target": "target2", "addTypes": ["artifact"] }],
                "text": "Target artifact you control becomes a copy of another target creature you control until end of turn, except it's an artifact in addition to its other types." } }
            """, "{1}"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } cast ? cast : PassPriority.Instance;
        (string Name, bool Artifact, bool Creature)? during = null;
        s.Game.EventRaised += e => { if (e is StepBegan { Step: Step.End }) during = (s.Card(gizmo).Name, s.Card(gizmo).IsArtifact, s.Card(gizmo).IsCreature); };
        await s.RunUntilTurn();

        Assert.Equal(("Model Bear", true, true), during);
        Assert.Equal("Gizmo", s.Card(gizmo).Name);
    }
}
