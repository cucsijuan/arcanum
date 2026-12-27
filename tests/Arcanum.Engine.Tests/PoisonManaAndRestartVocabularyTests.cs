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
/// Vocabulary for poison counters (a static that stops a creature attacking a player without poison, an effect that stops a player
/// getting poison, a counter on a spell whose controller has poison), for hand size, life totals and targets (a static that lowers the
/// opponents' hand size, an exchange of life totals, a change of a target that can't be refused), for libraries and exile (a search
/// that exiles a card face down, a search that puts cards into a graveyard, a look at the top cards of a library and the order of the
/// rest, a free cast of the top card, a card exiled from a hand), for mana (a mana source that adds an extra mana of a chosen color, a
/// life or color symbol that a trigger counts, creature-only mana, a tap that skips an untap step, and the lands that enter tapped),
/// for opening-hand reveals, and for combat, counters and game restarts.
/// </summary>
public class PoisonManaAndRestartVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"poison-mana-restart-vocab-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Play(CardId card) => legal => legal.OfType<PlayLand>().FirstOrDefault(a => a.Card == card);

    private static CardDefinition Vanilla(string name, string cost, string subtype, int power, int toughness) =>
        Make(name, $"Creature — {subtype}", cost, $"{power}/{toughness}", "", null);

    /// <summary>An instant or sorcery that gains 1 life.</summary>
    private static CardDefinition GainOne(string name, string typeLine, string cost) =>
        Make(name, typeLine, cost, null, "You gain 1 life.", """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""");

    [Fact]
    public async Task ACardExiledByAnEnchantmentCantBeCastUnderItsNameByAnyPlayer()
    {
        var s = new Scenario();
        var seal = s.InHand(P0, Make("Test Name Seal", "Enchantment", "{0}", null, "When this enchantment enters, exile target nonland permanent. Players can't cast spells with the same name as the exiled card.",
            """{ "playersCantCastExiledName": true, "abilities": [{ "trigger": "enters", "targets": [{ "kind": "permanent", "controller": "any", "filter": { "not": ["land"] }, "text": "target nonland permanent" }], "effects": [{ "exile": "target", "linked": true }], "text": "When this enchantment enters, exile target nonland permanent." }, { "static": { "affects": "self", "pump": [0, 0] }, "text": "Players can't cast spells with the same name as the exiled card." }] }"""));
        var grizzly = s.Add(P1, Vanilla("Test Grizzly", "{1}", "Bear", 2, 2));
        var heldByOpponent = s.InHand(P1, Vanilla("Test Grizzly", "{1}", "Bear", 2, 2));
        var ownCopy = s.InHand(P0, Vanilla("Test Grizzly", "{1}", "Bear", 2, 2));
        s.Lands(P0, 1);
        var opponentCastable = false;
        var checkedOpponent = false;
        var ownCastable = false;
        var checkedOwn = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(grizzly) };
        s.Attacker.Act = (view, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (s.Card(grizzly).Zone == Zone.Exile)
            {
                checkedOwn = true;
                ownCastable |= legal.OfType<CastSpell>().Any(c => c.Card == ownCopy);
                return PassPriority.Instance;
            }
            return Steps(Cast(seal))(view, legal);
        };
        s.Defender.Act = (_, legal) =>
        {
            if (s.Game.State.TurnNumber != 2 || s.Game.State.Stack.Count > 0 || s.Game.State.Step != Step.PrecombatMain) return PassPriority.Instance;
            checkedOpponent = true;
            opponentCastable |= legal.OfType<CastSpell>().Any(c => c.Card == heldByOpponent);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Exile, s.Card(grizzly).Zone);
        Assert.True(checkedOwn);
        Assert.False(ownCastable);
        Assert.True(checkedOpponent);
        Assert.False(opponentCastable);
    }

    /// <summary>Whether the attacking creature attacks when the defending player has the given number of poison counters, and the defender's life after the turn.</summary>
    private static async Task<int> DefenderLifeAfterGatedAttack(int poison)
    {
        var s = new Scenario();
        s.Game.State.GetPlayer(P1).Poison = poison;
        s.Add(P0, Make("Test Gated Bear", "Creature — Bear", "{0}", "2/2", "This creature can't attack unless defending player has poison counters.",
            """{ "cantAttackUnlessDefenderPoisoned": true }"""));
        await s.RunUntilTurn(2);
        return s.Game.State.GetPlayer(P1).Life;
    }

    [Fact]
    public async Task ACreatureCantAttackAPlayerWithNoPoisonCounters()
    {
        Assert.Equal(20, await DefenderLifeAfterGatedAttack(0)); // no poison: no attack, no damage
    }

    [Fact]
    public async Task ACreatureAttacksAPlayerWithAPoisonCounter()
    {
        Assert.Equal(18, await DefenderLifeAfterGatedAttack(1)); // one poison counter: the attack goes through
    }

    [Fact]
    public async Task APlayerWhoCantGetPoisonCountersIsNotPoisonedByInfectDamage()
    {
        var s = new Scenario();
        s.Add(P1, Make("Test Ward Mite", "Creature — Mite", "{0}", "1/1", "You can't get poison counters.", """{ "youCantGetPoisonCounters": true }"""));
        s.Add(P0, Make("Test Infect Bear", "Creature — Bear", "{0}", "2/2", "Infect", null, "Infect"));
        await s.RunUntilTurn(2);

        Assert.Equal(0, s.Game.State.GetPlayer(P1).Poison); // infect damage gives poison counters, which this player can't get
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life); // and no life is lost to infect damage
    }

    [Fact]
    public async Task AnOpponentDiscardsDownToTheReducedHandSize()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Hand Limiter", "Enchantment", "{0}", null, "Your opponents' maximum hand size is reduced by seven.",
            """{ "opponentsMaximumHandSizeReduction": 7 }"""));
        var card = Vanilla("Test Held Bear", "{1}", "Bear", 1, 1);
        s.InHand(P1, card);
        s.InHand(P1, card);
        s.InHand(P1, card);
        await s.RunUntilTurn(3);

        Assert.Empty(s.Game.State.GetPlayer(P1).Hand); // a maximum of zero cards at the end of their turn
    }

    [Fact]
    public async Task ATwoTargetPlayersExchangeLifeTotals()
    {
        var s = new Scenario();
        var scale = s.Add(P0, Make("Test Life Scale", "Artifact", "{0}", null, "{T}: Two target players exchange life totals.",
            """{ "abilities": [{ "cost": "{T}", "targets": ["player", "player"], "targetRule": "allDifferent", "effects": [{ "exchangeLifeTotals": "target", "with": "target2" }], "text": "{T}: Two target players exchange life totals." }] }"""));
        s.Game.State.GetPlayer(P0).Life = 20;
        s.Game.State.GetPlayer(P1).Life = 5;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P0), Target.Of(P1) };
        s.Attacker.Act = Steps(Activate(scale));
        await s.RunUntilTurn(2);

        Assert.Equal(5, s.Game.State.GetPlayer(P0).Life); // the totals swapped
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AMustChangeTargetOfAnotherSpellMovesItToTheAbilitysSourceWithoutAnOptionToRefuse()
    {
        var s = new Scenario();
        var sentinel = s.Add(P1, Make("Test Sentinel", "Creature — Sentinel", "{0}", "2/2", "{0}: Redirect a spell or ability to this creature.",
            """{ "abilities": [{ "cost": "{0}", "targets": [{ "kind": "spellOrAbility", "text": "target spell or ability" }], "effects": [{ "changeTarget": "target", "to": "self", "must": true }], "text": "{0}: Redirect a spell or ability to this creature." }] }"""));
        var other = s.Add(P1, Vanilla("Test Bystander", "{0}", "Bystander", 2, 2));
        var bolt = s.InHand(P0, Make("Test Bolt Two", "Sorcery", "{0}", null, "Test Bolt Two deals 2 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 2, "to": "target" }], "text": "Test Bolt Two deals 2 damage to target creature." } }"""));
        var offered = new List<string>();
        var redirected = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(other) };
        s.Attacker.Act = Steps(Cast(bolt));
        s.Defender.Targets = (_, request) => new[] { request.LegalAt(0).First() }; // the only spell on the stack
        s.Defender.Option = (_, request) => { offered.AddRange(request.Options); return 0; };
        s.Defender.Act = (_, legal) =>
        {
            if (redirected || s.Game.State.Stack.Count == 0 || Activate(sentinel)(legal) is not { } act) return PassPriority.Instance;
            redirected = true;
            return act;
        };
        await s.RunUntilTurn(2);

        Assert.True(redirected);
        Assert.DoesNotContain("Don't change a target", offered); // a must: refusing is not offered
        Assert.Equal(Zone.Graveyard, s.Card(sentinel).Zone); // the two damage went to the creature that made the change
        Assert.Equal(Zone.Battlefield, s.Card(other).Zone);
    }

    [Fact]
    public async Task ACardSearchedForAndExiledFaceDownCanBeCastLater()
    {
        var s = new Scenario();
        var search = s.InHand(P0, Make("Test Hidden Search", "Sorcery", "{0}", null, "Search target opponent's library for a card, exile it face down. For as long as it remains exiled, you may play it.",
            """{ "spell": { "targets": ["opponent"], "effects": [{ "searchLibraryTakeOnto": {}, "whose": "target", "exileFaceDownPlayable": true }], "text": "Search target opponent's library for a card, exile it face down. For as long as it remains exiled, you may play it." } }"""));
        var hidden = s.Game.SetupInLibrary(P1, Vanilla("Test Hidden Bear", "{0}", "Bear", 1, 1));
        var playable = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == hidden).Select(c => c.Id).ToList();
        var stacked = false;
        s.Attacker.Act = (view, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P1, hidden); } // not in the opponent's opening hand
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (s.Game.State.TurnNumber == 3)
            {
                playable |= legal.OfType<CastSpell>().Any(c => c.Card == hidden);
                return PassPriority.Instance;
            }
            return Steps(Cast(search))(view, legal);
        };
        await s.RunUntilTurn(4);

        Assert.Equal(Zone.Exile, s.Card(hidden).Zone);
        Assert.True(s.Card(hidden).FaceDown);
        Assert.True(playable); // the controller can cast it on a later turn
    }

    [Fact]
    public async Task AUpToThreeSearchedCreatureCardsGoToTheOpponentsGraveyard()
    {
        var s = new Scenario();
        var search = s.InHand(P0, Make("Test Grave Search", "Sorcery", "{0}", null, "Search target opponent's library for up to three creature cards and put them into that player's graveyard.",
            """{ "spell": { "targets": ["opponent"], "effects": [{ "searchLibraryTakeOnto": { "types": ["creature"] }, "whose": "target", "count": 3, "to": "graveyard" }], "text": "Search target opponent's library for up to three creature cards and put them into that player's graveyard." } }"""));
        var bear = Vanilla("Test Buried Bear", "{0}", "Bear", 1, 1);
        var bears = new[] { s.Game.SetupInLibrary(P1, bear), s.Game.SetupInLibrary(P1, bear), s.Game.SetupInLibrary(P1, bear) };
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Choose = (_, request) => request.Options.Where(c => bears.Contains(c.Id)).Take(request.Max).Select(c => c.Id).ToList();
        var stacked = false;
        s.Attacker.Act = (view, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P1, bears); } // none in the opponent's opening hand
            return Steps(Cast(search))(view, legal);
        };
        await s.RunUntilTurn(2);

        Assert.Equal(3, s.Game.State.GetPlayer(P1).Graveyard.Count);
        Assert.All(bears, id => Assert.Equal(Zone.Graveyard, s.Card(id).Zone));
    }

    [Fact]
    public async Task ALookAtTopCardsOfAnotherPlayerExilesOneAndKeepsTheRestOnTop()
    {
        var s = new Scenario();
        var peek = s.InHand(P0, Make("Test Peek Exile", "Sorcery", "{0}", null, "Look at the top two cards of target opponent's library. Exile one of them. Put the other back on top in any order.",
            """{ "spell": { "targets": ["opponent"], "effects": [{ "lookAtTop": 2, "of": "target", "to": "exile", "take": 1, "rest": "top", "restAnyOrder": true }], "text": "Look at the top two cards of target opponent's library. Exile one of them. Put the other back on top in any order." } }"""));
        var first = s.Game.SetupInLibrary(P1, Vanilla("Test Top One", "{0}", "Bear", 1, 1));
        var second = s.Game.SetupInLibrary(P1, Vanilla("Test Top Two", "{0}", "Bear", 1, 1));
        var restacked = false;
        var attackerLibrary = -1;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        s.Defender.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        s.Attacker.Act = (view, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!restacked)
            {
                restacked = true;
                attackerLibrary = s.Game.State.GetPlayer(P0).Library.Count;
                s.Restack(P1, first, second); // the two cards are the top of the opponent's library
                return PassPriority.Instance;
            }
            return Steps(Cast(peek))(view, legal);
        };
        await s.RunUntilTurn(2);

        var exiled = s.Game.State.GetPlayer(P1).Exile.Where(id => id == first || id == second).ToList();
        Assert.Single(exiled); // one of the two is exiled
        var kept = exiled[0] == first ? second : first;
        Assert.Equal(kept, s.Game.State.GetPlayer(P1).Library[0]); // the other is still on top
        Assert.Equal(attackerLibrary, s.Game.State.GetPlayer(P0).Library.Count); // the caster's library is unchanged
    }

    [Fact]
    public async Task ARestOfTheLookedAtCardsGoToTheBottomInAnyOrderWhichIsAsked()
    {
        var s = new Scenario();
        var peek = s.InHand(P0, Make("Test Sort Peek", "Sorcery", "{0}", null, "Look at the top three cards of your library. Take one. Put the rest on the bottom in any order.",
            """{ "spell": { "effects": [{ "lookAtTop": 3, "take": 1, "required": true, "rest": "bottomAnyOrder" }], "text": "Look at the top three cards of your library. Take one. Put the rest on the bottom in any order." } }"""));
        var cards = new[]
        {
            s.Game.SetupInLibrary(P0, Vanilla("Test Peek One", "{0}", "Bear", 1, 1)),
            s.Game.SetupInLibrary(P0, Vanilla("Test Peek Two", "{0}", "Bear", 1, 1)),
            s.Game.SetupInLibrary(P0, Vanilla("Test Peek Three", "{0}", "Bear", 1, 1)),
        };
        var restacked = false;
        var orderRequests = 0;
        s.Attacker.Choose = (_, request) =>
        {
            if (request.Purpose == CardChoicePurpose.Order) orderRequests++;
            return request.Options.Take(1).Select(c => c.Id).ToList();
        };
        s.Attacker.Act = (view, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!restacked)
            {
                restacked = true;
                s.Restack(P0, cards);
                return PassPriority.Instance;
            }
            return Steps(Cast(peek))(view, legal);
        };
        await s.RunUntilTurn(2);

        var library = s.Game.State.GetPlayer(P0).Library;
        var bottom = library.TakeLast(2).ToList();
        Assert.True(orderRequests > 0); // the player is asked to order the rest
        Assert.All(bottom, id => Assert.Contains(id, cards));
        Assert.Single(cards.Where(id => !bottom.Contains(id))); // the one taken is not at the bottom
    }

    [Fact]
    public async Task ARemoveUpToXCountersAndPumpByWhatWasRemoved()
    {
        var s = new Scenario();
        var wisp = s.Add(P0, Make("Test Counter Wisp", "Creature — Wisp", "{0}", "1/1", "{X}, Remove up to X +1/+1 counters from this creature: This creature gets +2/+0 until end of turn for each counter removed this way.",
            """{ "abilities": [{ "cost": "{X}", "targets": ["permanent"], "effects": [{ "removeUpToCounters": "X", "from": "target" }, { "pump": ["countersRemovedThisWay", 0], "what": "self" }], "text": "{X}, Remove up to X +1/+1 counters from this creature: This creature gets +2/+0 until end of turn for each counter removed this way." }] }"""));
        s.Card(wisp).Counters[CounterKind.PlusOnePlusOne] = 3;
        s.Lands(P0, 2);
        var activated = false;
        var power = -1;
        var toughness = -1;
        var counters = -1;
        s.Attacker.Number = (_, _) => 2; // X is 2
        s.Attacker.Targets = (_, _) => new[] { Target.Of(wisp) };
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!activated && Activate(wisp)(legal) is { } act)
            {
                activated = true;
                return act;
            }
            if (activated && power < 0)
            {
                power = s.Card(wisp).Power;
                toughness = s.Card(wisp).Toughness;
                counters = s.Card(wisp).Counters[CounterKind.PlusOnePlusOne];
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        Assert.Equal(1, counters); // two of the three counters removed
        Assert.Equal(2, toughness); // one counter left on a 1/1
        Assert.Equal(4, power); // 2 from the counter, plus 2 from the removed counters
    }

    [Fact]
    public async Task AnArtifactCreaturesDamageToAProtectedCreatureIsPrevented()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Vanilla("Test Shield Bear", "{0}", "Bear", 2, 2));
        var golem = s.Add(P1, Make("Test Iron Golem", "Artifact Creature — Golem", "{0}", "3/3", "", null));
        var shield = s.InHand(P0, Make("Test Artifact Ward", "Instant", "{0}", null, "Target creature you control gains protection from artifacts until end of turn.",
            """{ "spell": { "targets": [{ "kind": "creature", "controller": "you", "text": "target creature you control" }], "effects": [{ "pump": [0, 0], "what": "target", "protectionFromTypes": ["artifact"] }], "text": "Target creature you control gains protection from artifacts until end of turn." } }"""));
        var cast = false;
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Attacker.Block = (_, blockers, attackers) => blockers.Take(1).Select(b => new BlockDeclaration(b, attackers[0])).ToList();
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Act = (_, legal) =>
        {
            if (cast || s.Game.State.TurnNumber != 2 || s.Game.State.Step != Step.DeclareBlockers || Cast(shield)(legal) is not { } act) return PassPriority.Instance;
            cast = true;
            return act;
        };
        await s.RunUntilTurn(3);

        Assert.True(cast);
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone); // the golem's three damage is prevented
        Assert.Equal(Zone.Battlefield, s.Card(golem).Zone);
    }

    [Fact]
    public async Task ACreatureCountsTheCreaturesPutIntoYourGraveyardFromTheBattlefieldThisTurn()
    {
        var s = new Scenario();
        var first = s.Add(P0, Vanilla("Test Fodder One", "{0}", "Fodder", 1, 1));
        var second = s.Add(P0, Vanilla("Test Fodder Two", "{0}", "Fodder", 1, 1));
        var smiteOne = s.InHand(P0, Make("Test Smite One", "Instant", "{0}", null, "Destroy target creature.", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }"""));
        var smiteTwo = s.InHand(P0, Make("Test Smite Two", "Instant", "{0}", null, "Destroy target creature.", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }"""));
        var beastCall = s.InHand(P0, Make("Test Beast Call", "Sorcery", "{0}", null, "Create a 3/3 green Beast creature token for each creature you control that was put into your graveyard from the battlefield this turn.",
            """{ "spell": { "effects": [{ "tokens": "creaturesPutIntoYourGraveyardFromBattlefieldThisTurn", "token": { "name": "Beast", "types": "Creature — Beast", "power": 3, "toughness": 3, "colors": ["G"], "keywords": [] } }], "text": "Create a 3/3 green Beast creature token for each creature you control that was put into your graveyard from the battlefield this turn." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(s.Card(first).Zone == Zone.Battlefield ? first : second) };
        s.Attacker.Act = (view, legal) =>
            s.Game.State.Stack.Count > 0 ? PassPriority.Instance : Steps(Cast(smiteOne), Cast(smiteTwo), Cast(beastCall))(view, legal);
        await s.RunUntilTurn(2);

        Assert.Equal(2, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Beast")); // one token for each creature that died
    }

    /// <summary>The opponent's life after a spell of theirs is countered or resolves, when they have the given number of poison counters.</summary>
    private static async Task<int> OpponentLifeAfterCounterCheck(int poison)
    {
        var s = new Scenario();
        s.Game.State.GetPlayer(P1).Poison = poison;
        var counter = s.InHand(P0, Make("Test Poison Counter", "Instant", "{0}", null, "Counter target spell if its controller has a poison counter.",
            """{ "spell": { "targets": ["spell"], "effects": [{ "if": { "atLeast": { "poisonCounters": "targetController" }, "value": 1 }, "then": [{ "counter": "target" }] }], "text": "Counter target spell if its controller has a poison counter." } }"""));
        var tonic = s.InHand(P1, GainOne("Test Poison Tonic", "Sorcery", "{0}"));
        var countered = false;
        s.Defender.Act = Steps(Cast(tonic));
        s.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First() }; // the only spell on the stack
        s.Attacker.Act = (view, legal) =>
        {
            if (s.Game.State.TurnNumber != 2 || s.Game.State.Stack.Count == 0 || countered) return PassPriority.Instance;
            if (Cast(counter)(legal) is not { } act) return PassPriority.Instance;
            countered = true;
            return act;
        };
        await s.RunUntilTurn(3);

        Assert.True(countered);
        return s.Game.State.GetPlayer(P1).Life;
    }

    [Fact]
    public async Task ACounterOnlyCountersASpellWhoseControllerHasPoison()
    {
        Assert.Equal(20, await OpponentLifeAfterCounterCheck(1)); // countered: the tonic never gained life
        Assert.Equal(21, await OpponentLifeAfterCounterCheck(0)); // not countered: the tonic resolved
    }

    [Fact]
    public async Task APermanentsEnterTappedThisTurnOnlyForThatTurn()
    {
        var s = new Scenario();
        var draft = s.InHand(P0, Make("Test Cold Draft", "Sorcery", "{0}", null, "Permanents enter the battlefield tapped this turn. Draw a card.",
            """{ "spell": { "effects": [{ "permanentsEnterTappedThisTurn": true }, { "draw": 1 }], "text": "Permanents enter the battlefield tapped this turn. Draw a card." } }"""));
        var sprout = s.InHand(P0, Vanilla("Test Cold Sprout", "{0}", "Sprout", 1, 1));
        var firstLand = s.InHand(P0, GenericCards.Forest);
        var secondLand = s.InHand(P0, GenericCards.Forest);
        var turnOneSeen = false;
        var landEnteredTapped = false;
        var sproutEnteredTapped = false;
        var turnThreeSeen = false;
        var secondLandTapped = false;
        s.Attacker.Act = (view, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (s.Game.State.TurnNumber == 1 && !turnOneSeen && s.Card(firstLand).Zone == Zone.Battlefield && s.Card(sprout).Zone == Zone.Battlefield)
            {
                turnOneSeen = true;
                landEnteredTapped = s.Card(firstLand).Tapped;
                sproutEnteredTapped = s.Card(sprout).Tapped;
            }
            if (s.Game.State.TurnNumber == 3)
            {
                if (!turnThreeSeen && s.Card(secondLand).Zone == Zone.Battlefield)
                {
                    turnThreeSeen = true;
                    secondLandTapped = s.Card(secondLand).Tapped;
                }
                return Play(secondLand)(legal) ?? PassPriority.Instance;
            }
            return Steps(Cast(draft), Cast(sprout), Play(firstLand))(view, legal);
        };
        await s.RunUntilTurn(4);

        Assert.True(turnOneSeen);
        Assert.True(landEnteredTapped); // the land played this turn
        Assert.True(sproutEnteredTapped); // the creature cast this turn
        Assert.True(turnThreeSeen);
        Assert.False(secondLandTapped); // a later turn: a land enters untapped
    }

    [Fact]
    public async Task ATappedLandOfAnOpponentStaysTappedThroughItsNextUntapStep()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Tap Watcher", "Enchantment", "{0}", null, "Whenever an opponent taps a land for mana, that land doesn't untap during its controller's next untap step.",
            """{ "abilities": [{ "trigger": "opponentTapsLandForMana", "effects": [{ "skipNextUntap": "triggered" }], "text": "Whenever an opponent taps a land for mana, that land doesn't untap during its controller's next untap step." }] }"""));
        var forest = s.Add(P1, GenericCards.Forest);
        var tapped = false;
        var checkedTurnFour = false;
        var stillTapped = false;
        s.Defender.Act = (_, legal) =>
        {
            if (s.Game.State.TurnNumber == 2 && !tapped && legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == forest && a.Type == ManaType.Green) is { } tap)
            {
                tapped = true;
                return tap;
            }
            if (s.Game.State.TurnNumber == 4 && s.Game.State.Step == Step.PrecombatMain && !checkedTurnFour) // after the opponent's untap step
            {
                checkedTurnFour = true;
                stillTapped = s.Card(forest).Tapped;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(5);

        Assert.True(tapped);
        Assert.True(checkedTurnFour);
        Assert.True(stillTapped);
    }

    [Fact]
    public async Task AChosenColorAddsAnExtraManaOfThatColorFromEachLand()
    {
        var s = new Scenario();
        var lens = s.InHand(P0, Make("Test Verdant Lens", "Enchantment", "{0}", null, "As this enters, choose a color. Whenever you tap a land for mana, add one additional mana of the chosen color.",
            """{ "chooseOnEnter": "color", "extraManaOfChosenColorFromLands": true }"""));
        s.Add(P0, GenericCards.Forest);
        var pair = s.InHand(P0, GainOne("Test Green Pair", "Sorcery", "{G}{G}"));
        s.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Green");
        s.Attacker.Act = Steps(Cast(lens), Cast(pair));
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Graveyard, s.Card(pair).Zone); // one Forest paid {G}{G}
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ATriggerCountingALifeOrColorSymbolFiresOnlyForSpellsThatHaveOne()
    {
        var s = new Scenario();
        var watch = s.InHand(P0, Make("Test Phyrexian Watch", "Enchantment", "{0}", null, "Whenever you cast a spell with a Phyrexian mana symbol in its cost, this enchantment deals 2 damage to any target.",
            """{ "abilities": [{ "trigger": "castSpell", "filter": { "phyrexianManaInCost": true }, "targets": ["any"], "effects": [{ "damage": { "manaValue": "triggered" }, "to": "target" }], "text": "Whenever you cast a spell with a Phyrexian mana symbol in its cost, this enchantment deals 2 damage to any target." }] }"""));
        var hybrid = s.InHand(P0, GainOne("Test Phyrexian Tonic", "Sorcery", "{1}{R/P}"));
        var plain = s.InHand(P0, GainOne("Test Plain Tonic", "Sorcery", "{1}{R}"));
        s.Lands(P0, 4);
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Act = (view, legal) => s.Game.State.Stack.Count > 0 ? PassPriority.Instance : Steps(Cast(watch), Cast(hybrid), Cast(plain))(view, legal);
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Graveyard, s.Card(hybrid).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(plain).Zone);
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life); // only the spell with the symbol: two damage
    }

    [Fact]
    public async Task ACreatureOnlySpellCantBePaidWithLandsButCanBePaidWithCreatureMana()
    {
        var s = new Scenario();
        var engine = s.InHand(P0, Make("Test Creature Engine", "Artifact Creature — Construct", "{2}", "2/2", "Spend only mana produced by creatures to cast this spell.",
            """{ "spendOnlyCreatureManaToCast": true }"""));
        s.Add(P0, GenericCards.Island);
        s.Add(P0, GenericCards.Island);
        var castableWithLands = false;
        s.Attacker.Act = (_, legal) =>
        {
            castableWithLands |= legal.OfType<CastSpell>().Any(c => c.Card == engine);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);

        Assert.False(castableWithLands);
    }

    [Fact]
    public async Task ACreatureOnlySpellIsCastWithTwoManaCreatures()
    {
        var s = new Scenario();
        var engine = s.InHand(P0, Make("Test Creature Engine Two", "Artifact Creature — Construct", "{2}", "2/2", "Spend only mana produced by creatures to cast this spell.",
            """{ "spendOnlyCreatureManaToCast": true }"""));
        s.Add(P0, Make("Test Mana Elf", "Creature — Elf", "{0}", "1/1", "{T}: Add {G}.", """{ "abilities": [{ "cost": "{T}", "effects": [{ "addMana": "{G}" }], "text": "{T}: Add {G}." }] }"""));
        s.Add(P0, Make("Test Mana Elf Two", "Creature — Elf", "{0}", "1/1", "{T}: Add {G}.", """{ "abilities": [{ "cost": "{T}", "effects": [{ "addMana": "{G}" }], "text": "{T}: Add {G}." }] }"""));
        s.Attacker.Act = Steps(Cast(engine));
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(engine).Zone);
    }

    [Fact]
    public async Task AnOpeningHandRevealOnEachUpkeepMakesTheOpponentLoseLife()
    {
        var s = new Scenario();
        s.InHand(P1, Make("Test Upkeep Ward", "Creature — Test", "{0}", "1/1", "You may reveal this card from your opening hand. If you do, each upkeep, each opponent loses 3 life and you gain life equal to the life lost this way.",
            """{ "openingHandReveal": { "trigger": "eachUpkeep", "effects": [{ "loseLife": 3, "who": "opponents" }, { "gainLife": "lifeLostThisWay" }], "text": "Invented test text." }, "abilities": [] }"""));
        s.Attacker.YesNo = (_, _) => true;
        s.Defender.YesNo = (_, _) => true;
        await s.RunUntilTurn(2); // stops before the second player's upkeep

        Assert.Equal(17, s.Game.State.GetPlayer(P0).Life); // the first upkeep of the game
        Assert.Equal(23, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AnOpeningHandRevealAddsManaInTheFirstPrecombatMain()
    {
        var s = new Scenario();
        s.InHand(P1, Make("Test Dawn Ward", "Creature — Test", "{0}", "1/1", "You may reveal this card from your opening hand. If you do, at the beginning of your first precombat main phase, add {G}.",
            """{ "openingHandReveal": { "trigger": "precombatMain", "effects": [{ "addMana": "{G}" }], "text": "Invented test text." }, "abilities": [] }"""));
        var sprout = s.InHand(P1, Vanilla("Test Green Sprout", "{G}", "Sprout", 1, 1));
        s.Defender.YesNo = (_, _) => true;
        s.Defender.Act = Steps(Cast(sprout));
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Battlefield, s.Card(sprout).Zone); // cast with the {G} alone: no lands
    }

    [Fact]
    public async Task AnOpponentsFirstSpellIsCounteredUnlessItsControllerPays()
    {
        var s = new Scenario();
        s.InHand(P1, Make("Test Ward Taxer", "Creature — Test", "{0}", "1/1", "You may reveal this card from your opening hand. If you do, counter the first spell your opponent casts this game unless that player pays {1}.",
            """{ "openingHandReveal": { "trigger": "opponentCastsFirstSpellOfGame", "effects": [{ "counter": "triggered", "unlessPays": "{1}" }], "text": "Invented test text." }, "abilities": [] }"""));
        s.Defender.YesNo = (_, _) => true;
        var first = s.InHand(P0, GainOne("Test Early Tonic", "Sorcery", "{0}"));
        var second = s.InHand(P0, GainOne("Test Late Tonic", "Sorcery", "{0}"));
        var land = s.InHand(P0, GenericCards.Mountain);
        s.Attacker.Act = (view, legal) => s.Game.State.Stack.Count > 0 ? PassPriority.Instance : Steps(Cast(first), Play(land), Cast(second))(view, legal);
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Graveyard, s.Card(first).Zone); // countered: no mana to pay the tax
        Assert.Equal(Zone.Graveyard, s.Card(second).Zone); // the second spell is not affected
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // only the second resolved
    }

    [Fact]
    public async Task ACreatureThatDiesInCombatDealsDamageToTheCreatureItBlockedThisCombat()
    {
        var s = new Scenario();
        var charger = s.Add(P0, Vanilla("Test Charger", "{0}", "Charger", 3, 3));
        var wall = s.Add(P1, Make("Test Spite Wall", "Creature — Wall", "{1}", "0/1", "When this creature dies in combat, it deals 6 damage to the creature it blocked this combat.",
            """{ "abilities": [{ "trigger": "dies", "when": "duringCombat", "effects": [{ "damage": 6, "to": "blockedBySelfThisCombat" }], "text": "When this creature dies in combat, it deals 6 damage to the creature it blocked this combat." }] }"""));
        s.Defender.Block = (_, blockers, attackers) => new[] { new BlockDeclaration(wall, charger) };
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Graveyard, s.Card(charger).Zone);
    }

    [Fact]
    public async Task AnAuraDamagesTheOwnerOfTheCreatureItControlsAtTheControllersUpkeep()
    {
        var s = new Scenario();
        var bear = s.Add(P1, Vanilla("Test Stolen Bear", "{1}", "Bear", 2, 2));
        var aura = s.Add(P0, Make("Test Control Aura", "Enchantment — Aura", "{1}", null, "Enchant creature. You control enchanted creature. At the beginning of your upkeep, this Aura deals 1 damage to enchanted creature's owner.",
            """{ "aura": "creature", "abilities": [{ "static": { "affects": "enchanted", "givesControl": true }, "text": "You control enchanted creature." }, { "trigger": "upkeep", "effects": [{ "damage": 1, "to": "attachedOwner", "from": "attached" }], "text": "At the beginning of your upkeep, this Aura deals 1 damage to enchanted creature's owner." }] }"""));
        s.Card(aura).AttachedTo = bear;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>(); // the stolen creature stays home
        await s.RunUntilTurn(2);

        Assert.Equal(19, s.Game.State.GetPlayer(P1).Life); // the owner, not the controller, takes the damage
    }

    /// <summary>The opponent's life after a land of the same name as the exiled one is played, for the given land.</summary>
    private static async Task<int> OpponentLifeAfterPlayingLand(CardDefinition land)
    {
        var s = new Scenario();
        var mountain = s.Add(P1, GenericCards.Mountain);
        var trap = s.InHand(P0, Make("Test Name Trap", "Enchantment", "{0}", null, "When this enters, exile target land. Whenever an opponent plays a land with the same name as the exiled card, this deals 2 damage to that player.",
            """{ "abilities": [{ "trigger": "enters", "targets": [{ "kind": "land", "controller": "any", "text": "target land" }], "effects": [{ "exile": "target", "linked": true }], "text": "When this enters, exile target land." }, { "trigger": "permanentEnters", "filter": { "types": ["land"], "controller": "opponent", "sameNameAsExiledWithSource": true }, "effects": [{ "damage": 2, "to": "triggeredController" }], "text": "Whenever an opponent plays a land with the same name as the exiled card, this deals 2 damage to that player." }] }"""));
        var played = s.InHand(P1, land);
        s.Attacker.Targets = (_, _) => new[] { Target.Of(mountain) };
        s.Attacker.Act = Steps(Cast(trap));
        s.Defender.Act = (_, legal) => Play(played)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(3);

        return s.Game.State.GetPlayer(P1).Life;
    }

    [Fact]
    public async Task APlayerWhoPlaysALandWithTheExiledNameTakesDamage()
    {
        Assert.Equal(18, await OpponentLifeAfterPlayingLand(GenericCards.Mountain));
    }

    [Fact]
    public async Task APlayerWhoPlaysALandWithADifferentNameTakesNoDamage()
    {
        Assert.Equal(20, await OpponentLifeAfterPlayingLand(GenericCards.Forest));
    }

    /// <summary>The life of the player and whether the card ends up in which zone, when the top card of their library is exiled at the start of their draw step.</summary>
    private static async Task<(Zone Zone, int Life)> TopCardAfterDrawStepSnare(CardDefinition top)
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Draw Snare", "Enchantment", "{0}", null, "At the beginning of each player's draw step, that player exiles the top card of their library. If it's a land, put it onto the battlefield. Otherwise, that player casts it without paying its mana cost if able.",
            """{ "playersCantDraw": true, "abilities": [{ "trigger": "eachDrawStep", "effects": [{ "exileTopLandOrCastFree": "triggeredPlayer" }], "text": "At the beginning of each player's draw step, that player exiles the top card of their library. If it's a land, put it onto the battlefield. Otherwise, that player casts it without paying its mana cost if able." }] }"""));
        var card = s.Game.SetupInLibrary(P1, top);
        var restacked = false;
        s.Attacker.Act = (_, _) =>
        {
            if (!restacked)
            {
                restacked = true;
                s.Restack(P1, card); // on top of the opponent's library
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        return (s.Card(card).Zone, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task ALandExiledFromTheTopOnDrawStepEntersTheBattlefield()
    {
        var (zone, _) = await TopCardAfterDrawStepSnare(GenericCards.Forest);

        Assert.Equal(Zone.Battlefield, zone);
    }

    [Fact]
    public async Task ANonlandExiledFromTheTopOnDrawStepIsCastForFree()
    {
        var (zone, life) = await TopCardAfterDrawStepSnare(GainOne("Test Free Tonic", "Sorcery", "{0}"));

        Assert.Equal(Zone.Graveyard, zone); // cast for free, and resolved
        Assert.Equal(21, life);
    }

    [Fact]
    public async Task ACardExiledFromAHandIsLinkedToTheSourceThatExiledIt()
    {
        var s = new Scenario();
        var relic = s.Add(P0, Make("Test Hand Relic", "Artifact", "{0}", null, "{0}: Target player exiles a card from their hand.",
            """{ "abilities": [{ "cost": "{0}", "targets": ["player"], "effects": [{ "exileFromOwnHand": 1, "who": "target", "linked": true }], "text": "{0}: Target player exiles a card from their hand." }] }"""));
        var held = s.InHand(P1, Vanilla("Test Held Bear", "{0}", "Bear", 1, 1));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        var activated = false;
        s.Attacker.Act = (view, legal) =>
        {
            if (activated || s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            activated = true;
            return Steps(Activate(relic))(view, legal);
        };
        s.Defender.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Exile, s.Card(held).Zone);
        Assert.Equal(relic, s.Card(held).ExiledWith?.Source); // linked to the artifact that exiled it
    }

    [Fact]
    public async Task ARestartedGameStartsOverAndKeepsTheCreatureExiledWithTheArtifact()
    {
        var s = new Scenario();
        var bear = s.Add(P1, Vanilla("Test Banished Bear", "{1}", "Bear", 2, 2));
        var relic = s.Add(P0, Make("Test Restart Relic", "Artifact", "{0}", null, "{T}: Exile target permanent. Linked. {0}: Restart the game, keeping the cards exiled with this artifact.",
            """{ "abilities": [{ "cost": "{T}", "targets": ["permanent"], "effects": [{ "exile": "target", "linked": true }], "text": "{T}: Exile target permanent." }, { "cost": "{0}", "effects": [{ "restartGame": true, "keepExiledWithSource": { "notSubtype": "Aura" } }], "text": "{0}: Restart the game, keeping the cards exiled with this artifact." }] }"""));
        var restarted = false;
        s.Game.EventRaised += e => { if (e is GameRestarted) restarted = true; };
        var exiled = false;
        var restartUsed = false;
        var seenAfterRestart = false;
        var turnAfter = -1;
        var handP0 = -1;
        var handP1 = -1;
        var lifeP0 = -1;
        var lifeP1 = -1;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            ActivateAbility? Ability(int index) => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == relic && a.Index == index);
            if (restarted)
            {
                if (!seenAfterRestart)
                {
                    seenAfterRestart = true;
                    turnAfter = s.Game.State.TurnNumber;
                    handP0 = s.Game.State.GetPlayer(P0).Hand.Count;
                    handP1 = s.Game.State.GetPlayer(P1).Hand.Count;
                    lifeP0 = s.Game.State.GetPlayer(P0).Life;
                    lifeP1 = s.Game.State.GetPlayer(P1).Life;
                }
                return PassPriority.Instance;
            }
            if (!exiled && Ability(0) is { } exile)
            {
                exiled = true;
                return exile;
            }
            if (exiled && !restartUsed && s.Game.State.TurnNumber == 3 && Ability(1) is { } restart)
            {
                restartUsed = true;
                return restart;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(4);

        Assert.True(restarted); // a GameRestarted event
        Assert.True(seenAfterRestart);
        Assert.Equal(1, turnAfter); // the turn count starts over
        Assert.Equal(20, lifeP0);
        Assert.Equal(20, lifeP1);
        Assert.Equal(7, handP0); // each player has an opening hand of seven
        Assert.Equal(7, handP1);
        Assert.NotEqual(Zone.Battlefield, s.Card(relic).Zone); // the artifact went back to its owner's library or hand
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone); // the creature exiled with the artifact is kept
        Assert.Equal(P0, s.Card(bear).Controller);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnXSpellWithPhyrexianManaReturnsTheCreatureWithManaValueX(bool blackMana)
    {
        var s = new Scenario();
        var lunge = s.InHand(P0, Make("Test Grave Lunge", "Sorcery", "{X}{B/P}", null, "Return target creature card with mana value X from your graveyard to the battlefield.",
            """{ "spell": { "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["creature"], "manaValueIsX": true }, "text": "target creature card with mana value X from your graveyard" }], "effects": [{ "reanimate": "target" }], "text": "Return target creature card with mana value X from your graveyard to the battlefield." } }"""));
        var id = s.InHand(P0, Vanilla("Test Old Bear", "{1}{G}", "Bear", 2, 2));
        var player = s.Game.State.GetPlayer(P0);
        player.Hand.Remove(id);
        player.Graveyard.Add(id);
        s.Card(id).Zone = Zone.Graveyard;
        if (blackMana) for (int i = 0; i < 3; i++) s.Add(P0, GenericCards.Swamp);
        else s.Lands(P0, 2);
        s.Attacker.Number = (_, request) => 2; // the bear's mana value
        s.Attacker.Act = Steps(Cast(lunge));
        await s.RunUntilTurn(2);

        Assert.Equal(Zone.Battlefield, s.Card(id).Zone);
    }
}
