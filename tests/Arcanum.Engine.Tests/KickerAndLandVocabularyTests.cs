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
using Arcanum.Engine.Views;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Vocabulary for kicker counts (a multikicked spell's kick count while it resolves, a target for each kick, a trigger that counts the
/// kicks of a spell cast, and a creature entering with counters for its kicks), for lands and mana (a trap that changes an alternative
/// cost once a green creature entered, unspent green mana as a pump, and an untap during the other players' untap steps), and for
/// prevention, targeting, reveals and equipment (a prevention that deals the prevented damage to a target, a static that stops the
/// opponents from targeting a creature, a reveal until a nonland card, and an unattach cost of a granted ability).
/// </summary>
public class KickerAndLandVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"kicker-land-vocab-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["loyalty"] = typeLine.Contains("Planeswalker") ? "2" : null,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>The first of the steps that is legal now, else pass.</summary>
    private static Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> Steps(params Func<IReadOnlyList<PlayerAction>, PlayerAction?>[] steps) => (_, legal) =>
        steps.Select(step => step(legal)).FirstOrDefault(a => a is not null) ?? PassPriority.Instance;

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    private static CardDefinition Vanilla(string name, string cost, string subtype, int power, int toughness) =>
        Make(name, $"Creature — {subtype}", cost, $"{power}/{toughness}", "", null);

    /// <summary>An instant or sorcery that gains 1 life.</summary>
    private static CardDefinition GainOne(string name, string typeLine, string cost) =>
        Make(name, typeLine, cost, null, "You gain 1 life.", """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""");

    /// <summary>Puts a card into a player's exile or graveyard before the game starts: the last one put into a graveyard is its top.</summary>
    private static CardId PutInZone(Scenario s, PlayerId owner, CardDefinition card, Zone zone)
    {
        var id = s.Game.SetupInLibrary(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Library.Remove(id);
        s.Card(id).Zone = zone;
        (zone == Zone.Exile ? player.Exile : player.Graveyard).Add(id);
        return id;
    }

    [Fact]
    public async Task AMultikickedSpellDrawsACardForEachTimeItWasKicked()
    {
        var s = new Scenario();
        var ponder = s.InHand(P0, Make("Test Ponder Kick", "Sorcery", "{U}", null, "Multikicker {1}\nDraw a card for each time this spell was kicked.",
            """{ "multikicker": "{1}", "spell": { "effects": [{ "draw": { "quantity": "timesKicked" } }], "text": "Draw a card for each time this spell was kicked." } }"""));
        s.Add(P0, GenericCards.Island);
        s.Add(P0, GenericCards.Island);
        s.Add(P0, GenericCards.Island);
        var handOnStack = -1;
        var handAfter = -1;
        var cast = false;
        s.Attacker.Number = (_, _) => 2; // kicked twice
        s.Attacker.Act = (_, legal) =>
        {
            var hand = s.Game.State.GetPlayer(P0).Hand.Count;
            if (cast)
            {
                if (s.Game.State.Stack.Count > 0 && handOnStack < 0) handOnStack = hand; // the spell is on the stack, before it resolves
                else if (s.Game.State.Stack.Count == 0 && handOnStack >= 0 && handAfter < 0) handAfter = hand; // after it resolved
                return PassPriority.Instance;
            }
            if (Cast(ponder)(legal) is not { } act) return PassPriority.Instance;
            cast = true;
            return act;
        };
        await s.RunUntilTurn(2);

        Assert.True(handOnStack >= 0);
        Assert.Equal(handOnStack + 2, handAfter); // two draws, one for each kick
    }

    [Fact]
    public async Task AKickedSpellTargetsAnotherTargetForEachKick()
    {
        var s = new Scenario();
        var volley = s.InHand(P0, Make("Test Volley Kick", "Instant", "{R}", null, "Multikicker {1}\nChoose any target, then choose another target for each time this spell was kicked. It deals 2 damage to each of them.",
            """{ "multikicker": "{1}", "spell": { "targets": [{ "kind": "any", "text": "any target" }, { "kind": "any", "countOf": "timesKicked", "text": "another target for each time this spell was kicked" }], "effects": [{ "damage": 2, "to": "eachTarget" }], "text": "Choose any target, then choose another target for each time this spell was kicked. It deals 2 damage to each of them." } }"""));
        s.Lands(P0, 2);
        var bruiser = s.Add(P1, Vanilla("Test Bruiser", "{1}", "Bruiser", 2, 2));
        s.Attacker.Number = (_, _) => 1; // kicked once: two targets
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1), Target.Of(bruiser) };
        s.Attacker.Act = Steps(Cast(volley));
        await s.RunUntilTurn(2);

        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life); // the opponent is the first target
        Assert.Equal(Zone.Graveyard, s.Card(bruiser).Zone); // the creature is the second target, and dies
    }

    [Fact]
    public async Task AMultikickerNeedingAnotherTargetPerKickOffersNoMoreKicksThanThereAreTargets()
    {
        var s = new Scenario();
        var volley = s.InHand(P0, Make("Test Volley Kick Cap", "Instant", "{R}", null, "Multikicker {1}\nChoose any target, then choose another target for each time this spell was kicked. It deals 2 damage to each of them.",
            """{ "multikicker": "{1}", "spell": { "targets": [{ "kind": "any", "text": "any target" }, { "kind": "any", "countOf": "timesKicked", "text": "another target for each time this spell was kicked" }], "effects": [{ "damage": 2, "to": "eachTarget" }], "text": "Choose any target, then choose another target for each time this spell was kicked. It deals 2 damage to each of them." } }"""));
        s.Lands(P0, 6); // mana for five kicks, but only the two players can be targeted
        var offered = -1;
        s.Attacker.Number = (_, request) => { offered = request.Max; return request.Max; };
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1), Target.Of(P0) };
        s.Attacker.Act = Steps(Cast(volley));
        await s.RunUntilTurn(2);

        Assert.Equal(1, offered);
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life);
        Assert.Empty(s.Game.FailedActions);
    }

    [Fact]
    public async Task ATriggerOnCastingAKickedSpellDealsDamageEqualToItsKicks()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Idol Burn", "Enchantment", "{0}", null, "Whenever you cast a kicked spell, this enchantment deals damage to any target equal to the number of times that spell was kicked.",
            """{ "abilities": [{ "trigger": "castSpell", "filter": { "kicked": true }, "targets": ["any"], "effects": [{ "damage": { "quantity": "triggeredTimesKicked" }, "to": "target" }], "text": "Whenever you cast a kicked spell, this enchantment deals damage to any target equal to the number of times that spell was kicked." }] }"""));
        var sprout = s.InHand(P0, Make("Test Kicked Sprout", "Creature — Test", "{1}", "1/1", "Multikicker {1}\nThis creature enters with a +1/+1 counter on it for each time it was kicked.",
            """{ "multikicker": "{1}", "entersWithCounters": "timesKicked" }"""));
        var plain = s.InHand(P0, Make("Test Kicked Sprout Two", "Creature — Test", "{1}", "1/1", "Multikicker {1}\nThis creature enters with a +1/+1 counter on it for each time it was kicked.",
            """{ "multikicker": "{1}", "entersWithCounters": "timesKicked" }"""));
        s.Lands(P0, 4);
        var kicked = false;
        var plainCast = false;
        var sproutCast = false;
        s.Attacker.Number = (_, _) => kicked ? 2 : 0; // the first cast is not kicked, the second is kicked twice
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!plainCast && Cast(plain)(legal) is { } unkicked)
            {
                plainCast = true;
                return unkicked;
            }
            if (!sproutCast && Cast(sprout)(legal) is { } kickedCast)
            {
                sproutCast = true;
                kicked = true;
                return kickedCast;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        Assert.True(plainCast);
        Assert.True(sproutCast);
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life); // only the kicked spell's trigger: two kicks, two damage
    }

    [Fact]
    public async Task AnInstantWithAnAlternativeCostOnlyCastableAfterAGreenCreatureEntered()
    {
        var s = new Scenario();
        var trap = s.InHand(P0, Make("Test Trap Draw", "Instant", "{5}{U}", null, "You may pay {U} rather than pay this spell's mana cost if an opponent had a green creature enter the battlefield this turn.\nDraw a card.",
            """{ "alternativeCost": { "cost": "{U}", "if": { "opponentHadEnter": ["creature"], "matching": { "colors": ["G"] } } }, "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        s.Add(P0, GenericCards.Island);
        s.Add(P1, GenericCards.Swamp);
        s.Add(P1, GenericCards.Forest);
        var dark = s.InHand(P1, Vanilla("Test Dark Sprout", "{B}", "Sprout", 1, 1));
        var leafy = s.InHand(P1, Vanilla("Test Leaf Sprout", "{G}", "Sprout", 1, 1));
        var seenAfterBlack = false;
        var castableAfterBlack = false;
        var castableAfterGreen = false;
        // The non-green creature in the precombat main; the green one in the postcombat main, so the caster has priority in between.
        s.Defender.Act = (_, legal) => (s.Game.State.Step == Step.PostcombatMain ? Cast(leafy)(legal) : Cast(dark)(legal)) ?? PassPriority.Instance;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.TurnNumber != 2 || s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            var board = s.Game.State.PermanentsControlledBy(P1);
            var hasDark = board.Any(c => c.Name == "Test Dark Sprout");
            var hasLeaf = board.Any(c => c.Name == "Test Leaf Sprout");
            var castable = legal.OfType<CastSpell>().Any(c => c.Card == trap);
            if (hasDark && !hasLeaf)
            {
                seenAfterBlack = true;
                castableAfterBlack |= castable; // a non-green creature entered: only the full cost, which one Island can't pay
            }
            if (hasLeaf) castableAfterGreen |= castable; // a green creature entered this turn: the {U} alternative cost
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.True(seenAfterBlack);
        Assert.False(castableAfterBlack);
        Assert.True(castableAfterGreen);
    }

    [Fact]
    public async Task APreventionOfDamageFromAChosenSourceDealsThatMuchDamageToAnyTarget()
    {
        var s = new Scenario();
        var ward = s.InHand(P0, Make("Test Ward Shield", "Instant", "{1}", null, "Prevent the next 3 damage that a source of your choice would deal to you and/or permanents you control this turn. If damage is prevented this way, it deals that much damage to any target.",
            """{ "spell": { "targets": ["any"], "effects": [{ "preventNextFromChosenSource": { "amount": 3, "andYourPermanents": true, "immediately": true, "effects": [{ "damage": "triggerAmount", "to": "target" }], "text": "If damage is prevented this way, it deals that much damage to any target." } }], "text": "Prevent the next 3 damage that a source of your choice would deal to you and/or permanents you control this turn. If damage is prevented this way, it deals that much damage to any target." } }"""));
        s.Lands(P0, 1);
        var mauler = s.Add(P1, Vanilla("Test Mauler", "{0}", "Mauler", 5, 5));
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == mauler).Select(o => o.Id).ToList(); // the attacker is the source
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        var cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (cast || s.Game.State.Step != Step.DeclareBlockers || Cast(ward)(legal) is not { } act) return PassPriority.Instance;
            cast = true;
            return act;
        };
        await s.RunUntilTurn(3);

        Assert.True(cast);
        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life); // five damage, three prevented: two taken
        Assert.Equal(17, s.Game.State.GetPlayer(P1).Life); // the prevented three dealt to the opponent
    }

    [Fact]
    public async Task AStaticUntargetableByOpponentsStopsTheOpponentsSpellsButNotYours()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Vanilla("Test Bear", "{1}", "Bear", 2, 2));
        var other = s.Add(P0, Vanilla("Test Other", "{1}", "Other", 1, 1));
        var veil = s.Add(P0, Make("Test Veil", "Enchantment — Aura", "{0}", null, "Enchanted creature can't be the target of spells or abilities your opponents control.",
            """{ "aura": "creature", "abilities": [{ "static": { "affects": "enchanted", "untargetableByOpponents": true }, "text": "Enchanted creature can't be the target of spells or abilities your opponents control." }] }"""));
        s.Card(veil).AttachedTo = bear;
        var foeSmite = s.InHand(P1, Make("Test Smite", "Instant", "{0}", null, "Destroy target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }"""));
        var ownSmite = s.InHand(P0, Make("Test Smite Two", "Instant", "{0}", null, "Destroy target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }"""));
        var foeLegal = new List<CardId>();
        var ownLegal = new List<CardId>();
        var foeCast = false;
        var ownCast = false;
        s.Defender.Targets = (_, request) =>
        {
            foeLegal.AddRange(request.LegalAt(0).Select(t => t.Card).OfType<CardId>());
            return new[] { Target.Of(other) };
        };
        s.Defender.Act = (_, legal) =>
        {
            if (s.Game.State.TurnNumber != 2 || foeCast || Cast(foeSmite)(legal) is not { } act) return PassPriority.Instance;
            foeCast = true;
            return act;
        };
        s.Attacker.Targets = (_, request) =>
        {
            ownLegal.AddRange(request.LegalAt(0).Select(t => t.Card).OfType<CardId>());
            return new[] { Target.Of(bear) };
        };
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.TurnNumber != 2 || ownCast || s.Game.State.Stack.Count == 0 || Cast(ownSmite)(legal) is not { } act) return PassPriority.Instance;
            ownCast = true;
            return act;
        };
        await s.RunUntilTurn(3);

        Assert.True(foeCast);
        Assert.True(ownCast);
        Assert.Contains(other, foeLegal); // the opponent can target the creature without the aura
        Assert.DoesNotContain(bear, foeLegal); // but not the enchanted one
        Assert.Contains(bear, ownLegal); // the controller of the aura can still target it
    }

    [Fact]
    public async Task ARevealUntilANonlandPutsAllRevealedCardsIntoHand()
    {
        var s = new Scenario();
        var sweep = s.InHand(P0, Make("Test Sweep Search", "Sorcery", "{0}", null, "Reveal cards from the top of your library until you reveal a nonland card, then put all cards revealed this way into your hand.",
            """{ "spell": { "effects": [{ "revealUntil": { "not": ["land"] }, "rest": "hand" }], "text": "Reveal cards from the top of your library until you reveal a nonland card, then put all cards revealed this way into your hand." } }"""));
        var first = s.Game.SetupInLibrary(P0, GenericCards.Mountain);
        var second = s.Game.SetupInLibrary(P0, GenericCards.Mountain);
        var nonland = s.Game.SetupInLibrary(P0, Vanilla("Test Nonland", "{0}", "Nonland", 1, 1));
        var restacked = false;
        var cast = false;
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != first && c.Id != second && c.Id != nonland).Take(count).Select(c => c.Id).ToList(); // cleanup keeps the three
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!restacked)
            {
                restacked = true;
                s.Restack(P0, first, second, nonland); // the two lands are on top of the nonland card
                return PassPriority.Instance;
            }
            if (cast || Cast(sweep)(legal) is not { } act) return PassPriority.Instance;
            cast = true;
            return act;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Hand, s.Card(first).Zone);
        Assert.Equal(Zone.Hand, s.Card(second).Zone);
        Assert.Equal(Zone.Hand, s.Card(nonland).Zone);
    }

    [Fact]
    public async Task AGrantedAbilityWithAnUnattachCostReturnsTheEquipmentToHandAndDealsDamage()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Vanilla("Test Bear", "{1}", "Bear", 2, 2));
        var hilt = s.Add(P0, Make("Test Hilt Blade", "Artifact — Equipment", "{1}", null, "Equipped creature has {T}, Unattach this Equipment: It deals 1 damage to any target. Return this Equipment to its owner's hand.\nEquip {1}",
            """{ "abilities": [{ "static": { "affects": "equipped", "pump": [0, 0], "grants": [{ "cost": "{T}, unattachGranter", "targets": ["any"], "effects": [{ "damage": 1, "to": "target" }, { "bounce": "granterPermanent" }], "text": "{T}, Unattach this Equipment: It deals 1 damage to any target. Return this Equipment to its owner's hand." }] }, "text": "Equipped creature has {T}, Unattach this Equipment: It deals 1 damage to any target. Return this Equipment to its owner's hand." }] }""", "Equip"));
        s.Card(hilt).AttachedTo = bear;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Act = Steps(Activate(bear));
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != hilt).Take(count).Select(c => c.Id).ToList(); // cleanup keeps the equipment
        await s.RunUntilTurn(2);

        Assert.Equal(19, s.Game.State.GetPlayer(P1).Life); // one damage from the granted ability
        Assert.Equal(Zone.Hand, s.Card(hilt).Zone); // the equipment unattached and returned to hand
        Assert.Equal(P0, s.Card(hilt).Controller);
    }

    [Fact]
    public async Task APumpForEachUnspentGreenManaCountsTheGreenManaInThePool()
    {
        var s = new Scenario();
        var hound = s.Add(P0, Make("Test Glow Hound", "Creature — Test", "{0}", "1/1", "This creature gets +1/+1 for each unspent green mana you have.",
            """{ "replaces": ["KeepGreenMana"], "abilities": [{ "static": { "affects": "self", "pump": [{ "quantity": "unspentGreenMana" }, { "quantity": "unspentGreenMana" }] }, "text": "This creature gets +1/+1 for each unspent green mana you have." }] }"""));
        var forestOne = s.Add(P0, GenericCards.Forest);
        var forestTwo = s.Add(P0, GenericCards.Forest);
        var tapped = new List<CardId>();
        var power = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            foreach (var forest in new[] { forestOne, forestTwo })
            {
                if (tapped.Contains(forest) || legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == forest && a.Type == ManaType.Green) is not { } tap) continue;
                tapped.Add(forest);
                return tap;
            }
            if (tapped.Count == 2 && power < 0) power = s.Card(hound).Power; // both green mana still in the pool
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(3, power); // 1 base plus one for each of the two green mana
    }

    [Fact]
    public async Task ATappedCreatureUntapsInAnOpponentsUntapStepOnlyWithFourQuestCounters()
    {
        Assert.False(await UntapsDuringOpponentsUntapStep(3)); // three quest counters: it stays tapped
        Assert.True(await UntapsDuringOpponentsUntapStep(4)); // four quest counters: it untaps
    }

    /// <summary>Whether a tapped creature of player 0 is untapped during player 1's turn, with an enchantment that has the given quest counters.</summary>
    private static async Task<bool> UntapsDuringOpponentsUntapStep(int questCounters)
    {
        var s = new Scenario();
        var idol = s.Add(P0, Make("Test Quest Idol", "Enchantment", "{0}", null, "Creatures you control untap during each other player's untap step as long as this enchantment has four or more quest counters on it.",
            """{ "untapCreaturesDuringOthersUntapStepsWhile": { "counters": 4, "kind": "quest" } }"""));
        s.Card(idol).Counters[CounterKind.Quest] = questCounters;
        var sentry = s.Add(P0, Vanilla("Test Sentry", "{0}", "Sentry", 2, 2));
        s.Card(sentry).Tapped = true;
        var checkedTurn = false;
        var tapped = true;
        s.Attacker.Act = (_, _) =>
        {
            if (!checkedTurn && s.Game.State.TurnNumber == 2 && s.Game.State.Step == Step.PrecombatMain) // after player 1's untap step
            {
                checkedTurn = true;
                tapped = s.Card(sentry).Tapped;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.True(checkedTurn);
        return !tapped;
    }
}
