// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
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
/// Vocabulary for a permanent that adds to the damage of your noncombat spells this turn, a source whose noncombat damage
/// is compared with its toughness, artifact tokens that tap for double mana, a modal trigger with a number of modes chosen,
/// an Aura that takes control of a creature of lower mana value, an Equipment that exiles a creature and copies it while
/// attached, a library top card that can be plotted, a graveyard card chosen from any graveyard, and a copy of an exiled card.
/// </summary>
public class OutlawVocabularyTests
{
    private static int _next;

    /// <summary>A card from invented oracle data and a script, built through the card factory like an import.</summary>
    private static CardDefinition Scripted(string name, string typeLine, string manaCost, string script, string oracle = "", string? power = null, string? toughness = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"rules-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = manaCost,
            ["type_line"] = typeLine, ["oracle_text"] = oracle,
        };
        if (power is not null) { fields["power"] = power; fields["toughness"] = toughness; }
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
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

    /// <summary>A scenario in which the attacker never attacks; each test sets how it acts.</summary>
    private static Scenario Quiet()
    {
        var s = new Scenario();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        return s;
    }

    // ------------------------------------------------------------------ noncombat damage plus this turn

    [Fact]
    public async Task NoncombatDamagePlusThisTurnAddsToYourSpellsDamageButNotToCombat()
    {
        var battery = Scripted("Test Battery", "Artifact", "{0}", """{ "abilities": [{ "cost": "{X}, {T}", "effects": [{ "noncombatDamagePlusThisTurn": "X" }] }] }""");
        var ping = Scripted("Test Ping", "Instant", "{R}", """{ "spell": { "targets": [{ "kind": "player", "controller": "opponent" }], "effects": [{ "damage": 1, "to": "target" }] } }""");
        var s = new Scenario();
        var batteryId = s.Add(P0, battery);
        var striker = s.Add(P0, Creature("Test Striker", 2, 2));
        s.Lands(P0, 3);
        var firstPing = s.InHand(P0, ping);
        var secondPing = s.InHand(P0, ping);
        bool activated = false, passed = false, castFirst = false, castSecond = false;
        s.Attacker.Number = (_, _) => 2; // X = 2
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.TurnNumber == 1 && !activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == batteryId) is { } activate)
            {
                activated = true;
                return activate;
            }
            if (activated && !passed)
            {
                passed = true; // let the ability resolve before the spell is cast
                return PassPriority.Instance;
            }
            if (passed && !castFirst && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == firstPing) is { } first)
            {
                castFirst = true;
                return first;
            }
            if (s.Game.State.TurnNumber == 3 && !castSecond && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == secondPing) is { } second)
            {
                castSecond = true;
                return second;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == striker).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(2);
        Assert.Equal(15, s.Game.State.GetPlayer(P1).Life); // 3 from the spell (1 + 2), 2 from combat, not 2 more
        await s.RunUntilTurn(4);
        Assert.Equal(12, s.Game.State.GetPlayer(P1).Life); // next turn: the spell deals 1, combat 2
    }

    // ------------------------------------------------------------------ trigger on noncombat damage equal to toughness

    /// <summary>Casts a spell dealing <paramref name="damage"/> to an opponent's creature and returns the cards drawn by the controller.</summary>
    private static async Task<int> DrawsFromBlast(int damage)
    {
        var gauge = Scripted("Test Gauge", "Creature — Construct", "{1}",
            """{ "abilities": [{ "trigger": "yourSourceNoncombatDamageEqualToToughness", "effects": [{ "draw": 1 }] }] }""", "", "2", "3");
        var blast = Scripted("Test Blast", "Instant", "{R}",
            """{ "spell": { "targets": [{ "kind": "creature", "controller": "opponent" }], "effects": [{ "damage": DAMAGE, "to": "target" }] } }""".Replace("DAMAGE", damage.ToString()));
        var s = Quiet();
        s.Add(P0, gauge);
        s.Add(P1, Creature("Test Wall", 2, 3));
        var blastId = s.InHand(P0, blast);
        s.Lands(P0, 1);
        int? drawnBefore = null;
        s.Attacker.Act = (_, legal) =>
        {
            drawnBefore ??= s.Game.Log.Count(e => e is CardDrawn d && d.Player == P0);
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == blastId) as PlayerAction ?? PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        return s.Game.Log.Count(e => e is CardDrawn d && d.Player == P0) - (drawnBefore ?? 0);
    }

    [Fact]
    public async Task ASourceDealingNoncombatDamageEqualToItsToughnessMakesYouDraw()
    {
        Assert.Equal(1, await DrawsFromBlast(3));
    }

    [Fact]
    public async Task ASourceDealingLessNoncombatDamageThanItsToughnessDoesNotDraw()
    {
        Assert.Equal(0, await DrawsFromBlast(2));
    }

    // ------------------------------------------------------------------ artifact tokens tapped for mana add one more

    /// <summary>Casts a {R}{R} spell with only a red artifact (a token when <paramref name="token"/>) to pay for it; returns the life gained (1 if it resolved).</summary>
    private static async Task<int> LifeGainedWithGear(bool token)
    {
        var lens = Scripted("Test Lens", "Artifact", "{0}", """{ "rules": ["ArtifactTokensTappedAddOne"] }""");
        var gear = Scripted("Test Gear", "Artifact", "{0}", """{ "tapForMana": "{R}" }""");
        var doubleSpell = Scripted("Test Double", "Instant", "{R}{R}", """{ "spell": { "effects": [{ "gainLife": 1 }] } }""");
        var s = Quiet();
        s.Add(P0, lens);
        s.Add(P0, token ? gear with { IsToken = true } : gear);
        var doubleId = s.InHand(P0, doubleSpell);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == doubleId) as PlayerAction ?? PassPriority.Instance;
        await s.RunUntilTurn(2);
        return s.Game.State.GetPlayer(P0).Life - 20;
    }

    [Fact]
    public async Task AnArtifactTokenTappedForManaAddsOneMoreOfItsColor()
    {
        // the token pays {R}{R} alone, so the spell resolves
        Assert.Equal(1, await LifeGainedWithGear(token: true));
    }

    [Fact]
    public async Task ANontokenArtifactTappedForManaAddsOnlyOneOfItsColor()
    {
        // one red from the nontoken artifact can't pay {R}{R}: the spell is never cast
        Assert.Equal(0, await LifeGainedWithGear(token: false));
    }

    // ------------------------------------------------------------------ modal trigger with the modes chosen

    [Fact]
    public async Task AModalSpellOffersTheTriggerUpToTheNumberOfModesChosen()
    {
        var choir = Scripted("Test Choir", "Enchantment", "{0}", """
            { "abilities": [{ "trigger": "castSpell", "filter": { "modal": true }, "effects": [{
                "chooseEffect": [
                    { "text": "Make a relic", "effects": [{ "tokens": 1, "token": { "name": "Test Relic", "types": "Artifact", "colors": [] } }] },
                    { "text": "Make a charm", "effects": [{ "tokens": 1, "token": { "name": "Test Charm", "types": "Artifact", "colors": [] } }] },
                    { "text": "Gain 2 life", "effects": [{ "gainLife": 2 }] }
                ],
                "upTo": "triggeredModeChoices" }] }] }
            """);
        var charm = Scripted("Test Modal Charm", "Instant", "{R}", """
            { "spell": { "modes": [
                { "text": "Gain 1 life", "effects": [{ "gainLife": 1 }] },
                { "text": "Gain 2 life", "effects": [{ "gainLife": 2 }] },
                { "text": "Gain 3 life", "effects": [{ "gainLife": 3 }] }
            ], "chooseCount": 2 } }
            """);
        var s = Quiet();
        var choirId = s.Add(P0, choir);
        var charmId = s.InHand(P0, charm);
        s.Lands(P0, 1);
        var offers = new List<ModeRequest>();
        s.Attacker.Modes = (_, request) =>
        {
            if (request.Source == choirId) offers.Add(request);
            return request.Possible.Take(2).ToList();
        };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == charmId) as PlayerAction ?? PassPriority.Instance;
        await s.RunUntilTurn(2);
        Assert.Single(offers);
        Assert.Equal(3, offers[0].Possible.Count); // all three options are offered
        Assert.Equal(2, offers[0].Max); // up to the two modes chosen on the spell
    }

    [Fact]
    public async Task ANonModalSpellDoesNotTriggerTheModalAbility()
    {
        var choir = Scripted("Test Choir", "Enchantment", "{0}", """
            { "abilities": [{ "trigger": "castSpell", "filter": { "modal": true }, "effects": [{
                "chooseEffect": [
                    { "text": "Make a relic", "effects": [{ "tokens": 1, "token": { "name": "Test Relic", "types": "Artifact", "colors": [] } }] },
                    { "text": "Make a charm", "effects": [{ "tokens": 1, "token": { "name": "Test Charm", "types": "Artifact", "colors": [] } }] },
                    { "text": "Gain 2 life", "effects": [{ "gainLife": 2 }] }
                ],
                "upTo": "triggeredModeChoices" }] }] }
            """);
        var plain = Scripted("Test Plain Spell", "Instant", "{R}", """{ "spell": { "effects": [{ "gainLife": 1 }] } }""");
        var s = Quiet();
        var choirId = s.Add(P0, choir);
        var plainId = s.InHand(P0, plain);
        s.Lands(P0, 1);
        var offers = new List<ModeRequest>();
        s.Attacker.Modes = (_, request) =>
        {
            if (request.Source == choirId) offers.Add(request);
            return request.Possible.Take(request.Min).ToList();
        };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == plainId) as PlayerAction ?? PassPriority.Instance;
        await s.RunUntilTurn(2);
        Assert.Empty(offers); // no trigger for a spell without modes
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    // ------------------------------------------------------------------ Aura that takes control of a lower mana value creature

    private static CardDefinition Binding() => Scripted("Test Binding", "Enchantment — Aura", "{2}{R}", """
        { "aura": "creature", "abilities": [{ "trigger": "becomesAttached", "attachedToManaValueAtMostAttachment": true,
            "effects": [{ "gainControl": "triggered", "whileAttachmentAttached": true }] }] }
        """, "Enchant creature");

    private static CardDefinition Unbind() => Scripted("Test Unbind", "Instant", "{R}",
        """{ "spell": { "targets": [{ "kind": "enchantment", "controller": "any" }], "effects": [{ "destroy": "target" }] } }""");

    /// <summary>Casts the Aura on an opponent's creature with <paramref name="captiveCost"/>; optionally removes the Aura afterwards.</summary>
    private static async Task<(Scenario S, CardId Captive, bool ControlledWhileAttached, bool ControlledAfter)> BindCaptive(string captiveCost, bool remove)
    {
        var s = Quiet();
        s.Lands(P0, 4);
        var captive = s.Add(P1, Creature("Test Captive", 2, 2) with { ManaCost = ManaCost.Parse(captiveCost) });
        var aura = s.InHand(P0, Binding());
        var unbind = s.InHand(P0, Unbind());
        bool controlled = false, removed = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == aura) is { } cast) return cast;
            if (s.Card(captive).Controller == P0) controlled = true;
            if (remove && controlled && !removed && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == unbind) is { } destroy)
            {
                removed = true;
                return destroy;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        return (s, captive, controlled, s.Card(captive).Controller == P0);
    }

    [Fact]
    public async Task AnAuraOfManaValueThreeTakesControlOfACreatureOfManaValueTwoAndReturnsItWhenItLeaves()
    {
        var (s, captive, controlled, controlledAfter) = await BindCaptive("{1}{R}", remove: true);
        Assert.True(controlled); // the Aura's controller gained control of the creature
        Assert.False(controlledAfter); // the Aura was destroyed: control returned to the opponent
        Assert.Equal(P1, s.Card(captive).Controller);
    }

    [Fact]
    public async Task AnAuraDoesNotTakeControlOfACreatureOfHigherManaValue()
    {
        var (s, captive, controlled, controlledAfter) = await BindCaptive("{3}{R}", remove: false);
        Assert.False(controlled);
        Assert.False(controlledAfter);
        Assert.Equal(P1, s.Card(captive).Controller);
    }

    // ------------------------------------------------------------------ Equipment copies the exiled creature while attached

    [Fact]
    public async Task AnEquipmentAttachedToACreatureMakesItACopyOfTheCardItExiled()
    {
        var hilt = Scripted("Test Hilt", "Artifact — Equipment", "{2}", """
            { "abilities": [
                { "trigger": "enters", "targets": [{ "kind": "creature", "controller": "opponent" }], "effects": [{ "exileUntilLeaves": "target" }] },
                { "trigger": "becomesAttached", "onSelf": true, "effects": [{ "copyExiledWhileAttached": true }] },
                { "cost": "{1}", "equip": true, "sorcery": true, "targets": [{ "kind": "creature", "controller": "you" }], "effects": [{ "attach": "target" }] }
            ] }
            """);
        var s = Quiet();
        var brute = s.Add(P1, Creature("Test Brute", 4, 4));
        var pawn = s.Add(P0, Creature("Test Pawn", 1, 1));
        var pawnTwo = s.Add(P0, Creature("Test Pawn Two", 1, 1));
        var hiltId = s.InHand(P0, hilt);
        s.Lands(P0, 4);
        CardId? equipTarget = null;
        int equips = 0;
        string? copiedName = null;
        int copiedPower = 0;
        s.Attacker.Targets = (view, request) => equipTarget is { } target ? new[] { Target.Of(target) } : TestController.FirstAllowed(view, request);
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Card(hiltId).Zone == Zone.Hand && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == hiltId) is { } cast) return cast;
            if (s.Card(hiltId).AttachedTo == pawn)
            {
                copiedName = s.Card(pawn).Name; // the copy while attached to the first creature (once its trigger has resolved)
                copiedPower = s.Card(pawn).Power;
            }
            if (equips < 2 && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == hiltId) is { } equip)
            {
                equipTarget = equips == 0 ? pawn : pawnTwo; // then equip the other creature
                equips++;
                return equip;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.Equal("Test Brute", copiedName);
        Assert.Equal(4, copiedPower);
        Assert.Equal("Test Pawn", s.Card(pawn).Name); // unattached: the 1/1 again
        Assert.Equal(1, s.Card(pawn).Power);
        Assert.Equal("Test Brute", s.Card(pawnTwo).Name);
        Assert.Equal(4, s.Card(pawnTwo).Power);
        Assert.Equal(Zone.Exile, s.Card(brute).Zone);
    }

    // ------------------------------------------------------------------ plot from the top of the library

    [Fact]
    public async Task ANonlandCardOnTopOfTheLibraryCanBePlottedFromThere()
    {
        var scout = Scripted("Test Scout", "Enchantment", "{0}", """{ "rules": ["LibraryTopHasPlot"] }""");
        var sprout = Creature("Test Sprout", 2, 2) with { ManaCost = ManaCost.Parse("{2}{G}") };
        var s = Quiet();
        s.Add(P0, scout);
        var top = s.InHand(P0, sprout);
        s.Add(P0, GenericCards.Forest);
        s.Add(P0, GenericCards.Forest);
        s.Add(P0, GenericCards.Forest);
        s.Attacker.Keep = (_, _) =>
        {
            s.Restack(P0, top); // on top of the library before the first turn
            return true;
        };
        bool offered = false;
        var forests = s.Game.State.Battlefield.Where(id => s.Card(id).Is(CardType.Land)).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == top) is { } plot)
            {
                offered = true;
                return plot;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.True(offered);
        Assert.Equal(Zone.Exile, s.Card(top).Zone);
        Assert.Equal(1, s.Card(top).PlottedTurn);
        Assert.Equal(3, forests.Count(id => s.Card(id).Tapped)); // {2}{G} paid
    }

    [Fact]
    public async Task ALandOnTopOfTheLibraryCannotBePlotted()
    {
        var scout = Scripted("Test Scout", "Enchantment", "{0}", """{ "rules": ["LibraryTopHasPlot"] }""");
        var s = Quiet();
        s.Add(P0, scout);
        var top = s.InHand(P0, GenericCards.Forest);
        s.Attacker.Keep = (_, _) =>
        {
            s.Restack(P0, top);
            return true;
        };
        bool offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == top);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.False(offered);
        Assert.Equal(Zone.Library, s.Card(top).Zone);
    }

    // ------------------------------------------------------------------ exile a graveyard card from any graveyard, up to one

    private static CardDefinition Purge() => Scripted("Test Purge", "Sorcery", "{R}",
        """{ "spell": { "effects": [{ "exileFromGraveyardChosen": { "types": ["creature"] }, "upToOneFromAnyGraveyard": true }] } }""");

    [Fact]
    public async Task UpToOneFromAnyGraveyardCanExileACardFromAnOpponentsGraveyard()
    {
        var s = Quiet();
        var purge = s.InHand(P0, Purge());
        s.Lands(P0, 1);
        var opposing = PutInGraveyard(s, P1, Creature("Test Brute", 4, 4));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == purge) as PlayerAction ?? PassPriority.Instance;
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == opposing).Select(o => o.Id).ToList();
        await s.RunUntilTurn(2);
        Assert.Equal(Zone.Exile, s.Card(opposing).Zone);
    }

    [Fact]
    public async Task UpToOneFromAnyGraveyardCanChooseNone()
    {
        var s = Quiet();
        var purge = s.InHand(P0, Purge());
        s.Lands(P0, 1);
        var opposing = PutInGraveyard(s, P1, Creature("Test Brute", 4, 4));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == purge) as PlayerAction ?? PassPriority.Instance;
        s.Attacker.Choose = (_, _) => Array.Empty<CardId>();
        await s.RunUntilTurn(2);
        Assert.Equal(Zone.Graveyard, s.Card(opposing).Zone); // nothing was exiled
        Assert.Equal(Zone.Graveyard, s.Card(purge).Zone);
    }

    // ------------------------------------------------------------------ becomes a copy of an exiled card until end of turn

    [Fact]
    public async Task ACreatureBecomesACopyOfTheCardItExiledUntilEndOfTurn()
    {
        var mimic = Scripted("Test Mimic", "Creature — Shapeshifter", "{1}", """
            { "abilities": [{ "cost": "{1}", "effects": [
                { "exileFromGraveyardChosen": { "types": ["creature"] }, "upToOneFromAnyGraveyard": true },
                { "becomeCopy": "self", "target": "exiled", "ofExiledCard": true }
            ] }] }
            """, "", "1", "1");
        var s = Quiet();
        var mimicId = s.Add(P0, mimic);
        s.Lands(P0, 1);
        var brute = PutInGraveyard(s, P1, Creature("Test Brute", 4, 4));
        s.Attacker.Choose = (_, request) => request.Options.Select(o => o.Id).ToList();
        bool activated = false, copied = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == mimicId) is { } copy)
            {
                activated = true;
                return copy;
            }
            copied |= s.Card(mimicId).Name == "Test Brute";
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.True(copied);
        Assert.Equal(Zone.Exile, s.Card(brute).Zone);
        Assert.Equal("Test Mimic", s.Card(mimicId).Name); // the copy ended at the cleanup step
        Assert.Equal(1, s.Card(mimicId).Power);
    }
}
