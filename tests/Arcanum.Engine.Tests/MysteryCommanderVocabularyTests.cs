// SPDX-License-Identifier: AGPL-3.0-or-later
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
/// Extra vocabulary of a mystery commander set: each player putting counters and being goaded or barred from attacking,
/// goads that last while a permanent stays, reanimated creatures with restrictions that end with a counter, a player-count
/// condition, batched creature triggers, clashes with the defending player, an extra beginning phase, damage redirected to a
/// chosen creature, damage doubling and halving, a prevention that deals damage back, an enchantment that returns a creature
/// from a graveyard, a suspended card's time counters, surveil with extra cards, casting surveilled cards for life, and an
/// opponent chosen secretly to exile attacking creatures.
/// </summary>
public class MysteryCommanderVocabularyTests
{
    private static readonly PlayerId P2 = new(2);

    private static CardDefinition Scripted(CardDefinition card, string json)
    {
        var script = CardScriptParser.Parse(json);
        return script.ApplyTo(card with { Abilities = script.Abilities, Spell = script.Spell ?? card.Spell });
    }

    private static void NoAttacks(Scenario s) => s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();

    private static CardDefinition Sorcery(string name) => new()
    {
        Name = name, ManaCost = ManaCost.Parse("{1}"), Types = CardType.Sorcery,
    };

    private static CardDefinition Enchantment(string name) => new()
    {
        Name = name, ManaCost = ManaCost.Parse("{1}"), Types = CardType.Enchantment,
    };

    /// <summary>An enchantment that returns a creature card from a graveyard to the battlefield attached to it when it enters.</summary>
    private static CardDefinition Reanimator(string name) => Scripted(Enchantment(name),
        """
        { "flashExtraCost": "{0}", "sacrificeAtCleanupIfFlashed": true, "abilities": [
            { "trigger": "enters", "targets": [ { "kind": "graveyardCard", "controller": "any", "filter": { "types": [ "creature" ] } } ], "effects": [ { "becomeAuraAnimating": "target" } ] },
            { "trigger": "leaves", "effects": [ { "sacrificeAnimated": true } ] }
        ] }
        """);

    private static CardId PutInGraveyard(Scenario s, PlayerId owner, CardDefinition card)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Graveyard.Add(id);
        s.Card(id).Zone = Zone.Graveyard;
        return id;
    }

    private static void PutInExile(Scenario s, PlayerId owner, CardId id)
    {
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Exile.Add(id);
        s.Card(id).Zone = Zone.Exile;
    }

    /// <summary>A table of any number of players, each with the given controller, for games that need more than two seats.</summary>
    private static Game Table(params TestController[] seats)
    {
        var lands = Decks.Of((Arcanum.Cards.GenericCards.Forest, 20));
        return new Game(new GameConfig { Seed = 1, StartingPlayer = P0 }, seats.Select((c, i) => new PlayerSetup($"P{i}", c, lands)).ToArray());
    }

    private static async Task RunUntil(Game game, int turn)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan t && t.TurnNumber == turn) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task EachPlayerMayPutCountersOnACreatureAndOnlyThoseWhoDoAreGoaded()
    {
        var s = new Scenario();
        var mine = s.Add(P0, Creature("Ally Hound", 2, 2));
        var theirs = s.Add(P1, Creature("Rival Hound", 2, 2));
        var rally = s.InHand(P0, Scripted(Sorcery("Rally Cry"),
            """{ "spell": { "effects": [ { "eachPlayerMayPutCounters": 2, "goadThem": true } ], "text": "Each player may put two +1/+1 counters on a creature they control. Goad those creatures." } }"""));
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == rally) is { } cast ? cast : PassPriority.Instance;
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        // The defender chooses nothing (the scenario default), so their creature gets nothing.
        await s.RunUntilTurn();
        Assert.Equal(2, s.Card(mine).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(0, s.Card(theirs).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Contains(s.Game.State.Goads, g => g.Card == mine && g.Goader == P0);
        Assert.DoesNotContain(s.Game.State.Goads, g => g.Card == theirs);
    }

    [Fact]
    public async Task AnOpponentWhoPutCountersCantAttackTheControllerUntilTheControllersNextTurn()
    {
        var s = new Scenario();
        var rival = s.Add(P1, Creature("Rival Hound", 2, 2));
        var rally = s.InHand(P0, Scripted(Sorcery("Rally Cry"),
            """{ "spell": { "effects": [ { "eachPlayerMayPutCounters": 1, "cantAttackYou": true } ], "text": "Each player may put a +1/+1 counter on a creature they control. Each player who did can't attack you until your next turn." } }"""));
        s.Lands(P0, 1);
        bool restrictedOnOpponentsTurn = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.TurnNumber == 2) restrictedOnOpponentsTurn |= s.Game.State.CantAttackUntilProtectedsTurn.Contains((P1, P0));
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == rally) is { } cast ? cast : PassPriority.Instance;
        };
        s.Defender.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        var offeredOn = new List<int>();
        s.Defender.Attack = (_, attackers, defenders) =>
        {
            if (attackers.Contains(rival)) offeredOn.Add(s.Game.State.TurnNumber);
            return attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        };
        await s.RunUntilTurn(5);
        Assert.True(restrictedOnOpponentsTurn);
        Assert.DoesNotContain(2, offeredOn);
        Assert.Contains(4, offeredOn);
        Assert.Empty(s.Game.State.CantAttackUntilProtectedsTurn);
    }

    [Fact]
    public async Task AGoadFromATargetedTriggerEndsWhenItsSourceLeavesTheBattlefield()
    {
        var s = new Scenario();
        var rival = s.Add(P1, Creature("Rival Hound", 2, 2));
        var totem = s.InHand(P0, Scripted(Enchantment("Herding Totem"),
            """{ "abilities": [ { "trigger": "enters", "targets": [ "creature:opponent" ], "effects": [ { "goad": "target", "whileSource": true } ], "text": "When this enters, goad target creature an opponent controls for as long as this remains on the battlefield." } ] }"""));
        var unmake = s.InHand(P0, Scripted(Sorcery("Unmake"),
            """{ "spell": { "targets": [ "enchantment:you" ], "effects": [ { "destroy": "target" } ], "text": "Destroy target enchantment you control." } }"""));
        s.Lands(P0, 2);
        int restrictionsWhileSourceStayed = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == totem) is { } cast) return cast;
            // Only once the goad is in place: destroy the totem so the goad ends with it.
            if (s.Game.State.LingeringRestrictions.Count > 0 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == unmake) is { } destroy)
            {
                restrictionsWhileSourceStayed = s.Game.State.LingeringRestrictions.Count;
                return destroy;
            }
            return PassPriority.Instance;
        };
        // A goaded creature must attack; the defender tries to stay home.
        s.Defender.Attack = (view, _, _) => view.AttackRequest!.Complete(Array.Empty<AttackDeclaration>());
        await s.RunUntilTurn(3);
        Assert.Equal(1, restrictionsWhileSourceStayed);
        Assert.Equal(Zone.Graveyard, s.Card(totem).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(rival).Zone);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AReanimatedOpponentsCreatureHasADutyCounterAndItsRestrictionsEndWithIt()
    {
        var s = new Scenario();
        var fallen = PutInGraveyard(s, P1, Creature("Fallen Knight", 2, 2));
        var recall = s.InHand(P0, Scripted(Sorcery("Recall Duty"),
            """
            { "spell": { "targets": [ { "kind": "graveyardCard", "controller": "opponent", "filter": { "types": [ "creature" ] } } ], "effects": [
                { "reanimate": "target", "ownerControl": true, "counters": 1, "counterKind": "duty" },
                { "restrict": "enteredThisWay", "goad": true, "cantAttackYou": true, "cantBlockYourCreatures": true, "whileCounter": "duty" }
              ], "text": "Return target creature card an opponent owns from their graveyard to the battlefield under its owner's control with a duty counter on it. It is goaded and can't attack you or block your creatures while it has a duty counter." } }
            """));
        var release = s.InHand(P0, Scripted(Sorcery("Release"),
            """{ "spell": { "targets": [ "creature:opponent" ], "effects": [ { "removeCounters": 1, "kind": "duty", "what": "target" } ], "text": "Remove a duty counter from target creature an opponent controls." } }"""));
        s.Lands(P0, 2);
        var offeredOn = new List<int>();
        bool recalled = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!recalled && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == recall) is { } cast)
            {
                recalled = true;
                return cast;
            }
            if (s.Game.State.TurnNumber == 3 && s.Card(fallen).CounterCount(CounterKind.Duty) > 0
                && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == release) is { } removal) return removal;
            return PassPriority.Instance;
        };
        s.Defender.Attack = (_, attackers, defenders) =>
        {
            if (attackers.Contains(fallen)) offeredOn.Add(s.Game.State.TurnNumber);
            return attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        };
        await s.RunUntilTurn(5);
        Assert.Equal(Zone.Battlefield, s.Card(fallen).Zone);
        Assert.Equal(P1, s.Card(fallen).Controller);
        Assert.Equal(0, s.Card(fallen).CounterCount(CounterKind.Duty));
        Assert.DoesNotContain(2, offeredOn);
        Assert.Contains(4, offeredOn);
    }

    [Fact]
    public async Task APlayersLostAtLeastConditionNeedsThatManyLosersAtTheTable()
    {
        async Task<int> LifeAfterTally(int losers)
        {
            var seats = Enumerable.Range(0, 4).Select(_ => new TestController()).ToArray();
            var game = Table(seats);
            var tally = game.SetupInHand(P0, Scripted(Sorcery("Tally"),
                """{ "spell": { "effects": [ { "if": { "playersLostAtLeast": 2 }, "then": [ { "gainLife": 3 } ] } ], "text": "If two or more players have lost the game, you gain 3 life." } }"""));
            game.SetupPermanent(P0, Arcanum.Cards.GenericCards.Mountain);
            for (int i = 1; i <= losers; i++) game.State.GetPlayer(new PlayerId(i)).HasLost = true;
            seats[0].Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == tally) is { } cast ? cast : PassPriority.Instance;
            await RunUntil(game, 2);
            return game.State.GetPlayer(P0).Life;
        }

        Assert.Equal(20, await LifeAfterTally(1));
        Assert.Equal(23, await LifeAfterTally(2));
    }

    [Fact]
    public async Task ABatchedCreatureTriggerFiresOnceForTheCreaturesOfOneController()
    {
        var s = new Scenario();
        s.Add(P0, Scripted(Enchantment("Tally Board"),
            """{ "abilities": [ { "trigger": "creatureCombatDamageToPlayer", "batchedPerController": true, "effects": [ { "gainLife": 1 } ], "text": "Whenever creatures you control deal combat damage to a player, you gain 1 life, once for each controller of those creatures." } ] }"""));
        s.Add(P0, Creature("Scout A", 1, 1, Keyword.Haste));
        s.Add(P0, Creature("Scout B", 1, 1, Keyword.Haste));
        // Both creatures hit the opponent in the same combat: the one batched trigger gains 1 life, not 2.
        await s.RunUntilTurn();
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AClashWithTheDefendingPlayerWinsForTheHigherManaValueAndTriggersWinningAClash()
    {
        var s = new Scenario();
        var duelist = s.Add(P0, Scripted(Creature("Brash Duelist", 2, 2, Keyword.Haste),
            """{ "abilities": [ { "trigger": "attacks", "effects": [ { "clash": true, "with": "defendingPlayer" } ], "text": "Whenever this attacks, clash with defending player." }, { "trigger": "youWinClash", "effects": [ { "gainLife": 2 } ], "text": "Whenever you win a clash, you gain 2 life." } ] }"""));
        var heavy = s.InHand(P0, Creature("Heavy Scout", 1, 1) with { ManaCost = ManaCost.Parse("{4}{R}") });
        bool restacked = false;
        s.Attacker.Act = (_, _) =>
        {
            if (!restacked)
            {
                // Nothing is drawn before this turn's clash, so the heavy card is the top card of the library.
                s.Restack(P0, heavy);
                restacked = true;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(Zone.Battlefield, s.Card(duelist).Zone);
    }

    [Fact]
    public async Task AdditionalBeginningPhaseUntapsDrawsAndTriggersUpkeepAgain()
    {
        var s = new Scenario();
        var hound = s.Add(P0, Scripted(Creature("Relentless Hound", 2, 2, Keyword.Haste),
            """{ "abilities": [ { "trigger": "postcombatMain", "effects": [ { "additionalBeginningPhase": true } ], "text": "After this main phase, there is an additional beginning phase." } ] }"""));
        var first = s.InHand(P0, Sorcery("First Card"));
        var second = s.InHand(P0, Sorcery("Second Card"));
        bool restacked = false;
        s.Attacker.Act = (_, _) =>
        {
            // The starting player skips the draw of the first turn, so the cards are stacked for the next turn's draws.
            if (!restacked && s.Game.State.TurnNumber == 2)
            {
                s.Restack(P0, first, second);
                restacked = true;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        int upkeepsOnThirdTurn = 0;
        s.Game.EventRaised += e =>
        {
            if (e is StepBegan { Step: Step.Upkeep } && s.Game.State.TurnNumber == 3) upkeepsOnThirdTurn++;
        };
        await s.RunUntilTurn(4);
        // The regular draw takes the first card, the additional draw step the second.
        Assert.Equal(Zone.Hand, s.Card(first).Zone);
        Assert.Equal(Zone.Hand, s.Card(second).Zone);
        Assert.False(s.Card(hound).Tapped);
        Assert.Equal(2, upkeepsOnThirdTurn);
    }

    [Fact]
    public async Task ThisTurnDamageToTheChosenControllerGoesToTheChosenCreatureAndNextTurnItDoesNot()
    {
        var s = new Scenario();
        NoAttacks(s);
        var bulwark = s.Add(P0, Creature("Bulwark", 1, 5));
        s.Add(P1, Creature("Raider", 2, 2));
        var shield = s.InHand(P0, Scripted(new CardDefinition { Name = "Shield Pact", ManaCost = ManaCost.Parse("{R}"), Types = CardType.Instant },
            """{ "spell": { "effects": [ { "choose": { "types": [ "creature" ], "controller": "you" } }, { "damageToYouGoesTo": "chosen" } ], "text": "Choose a creature you control. Until end of turn, damage that would be dealt to you and other permanents you control is dealt to the chosen creature instead." } }"""));
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.TurnNumber == 2 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == shield) is { } cast) return cast;
            return PassPriority.Instance;
        };
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        int? lifeAfterRedirectedTurn = null;
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        s.Game.EventRaised += e =>
        {
            if (e is TurnBegan { TurnNumber: 3 }) lifeAfterRedirectedTurn = s.Game.State.GetPlayer(P0).Life;
        };
        await s.RunUntilTurn(5);
        Assert.Equal(20, lifeAfterRedirectedTurn);
        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Battlefield, s.Card(bulwark).Zone);
    }

    [Fact]
    public async Task DamageIsDoubledForOpponentsAndTheirCreaturesAndHalvedForYou()
    {
        var s = new Scenario();
        s.Add(P0, Scripted(Enchantment("Ember Ward"),
            """{ "doublesDamageToOpponentsAndTheirPermanents": true }"""));
        s.Add(P0, Scripted(Enchantment("Halving Ward"),
            """{ "preventsHalfDamageToYou": true }"""));
        var wall = s.Add(P1, Creature("Iron Wall", 1, 3));
        s.Add(P1, Creature("Heavy Raider", 5, 5));
        var striker = s.Add(P0, Creature("Quick Striker", 2, 2, Keyword.Haste));
        var pin = s.InHand(P0, Scripted(Sorcery("Pin"),
            """{ "spell": { "targets": [ "creature:opponent" ], "effects": [ { "damage": 2, "to": "target" } ], "text": "Pin deals 2 damage to target creature an opponent controls." } }"""));
        s.Lands(P0, 1);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == pin) is { } cast ? cast : PassPriority.Instance;
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(3);
        // Pin's 2 damage to the wall is doubled to 4 and kills it; the striker's 2 combat damage to the opponent is doubled to 4.
        Assert.Equal(Zone.Graveyard, s.Card(wall).Zone);
        Assert.Equal(16, s.Game.State.GetPlayer(P1).Life);
        // The raider's 5 damage to you is not doubled, and half of it (rounded up) is prevented: 2 is dealt.
        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Battlefield, s.Card(striker).Zone);
    }

    [Fact]
    public async Task DamageToYouFromOpponentsCreaturesIsDealtBackToThemInstead()
    {
        var s = new Scenario();
        NoAttacks(s);
        var raider = s.Add(P1, Creature("Spiteful Raider", 2, 2));
        var ward = s.InHand(P0, Scripted(new CardDefinition { Name = "Ward Veil", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Instant },
            """
            { "spell": { "effects": [ { "preventDamage": "toYou", "toYourPlaneswalkers": true, "fromOthers": true, "immediately": true, "whenPrevented": [
                { "if": { "triggered": { "types": [ "creature" ] } }, "then": [ { "damage": "triggerAmount", "to": "triggered" } ], "else": [ { "damage": "triggerAmount", "to": "triggeredPlayer" } ] }
              ] } ], "text": "Prevent all damage that sources an opponent controls would deal to you. Damage prevented this way is dealt to its source instead." } }
            """));
        s.Lands(P0, 1);
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.TurnNumber == 2 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == ward) is { } cast) return cast;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Graveyard, s.Card(raider).Zone);
    }

    [Fact]
    public async Task AnEnchantmentReturnsACreatureAttachedToItAndSacrificesBothAtCleanupWhenFlashedIn()
    {
        var s = new Scenario();
        NoAttacks(s);
        var frail = PutInGraveyard(s, P1, Creature("Frail Shade", 2, 2));
        var wide = PutInGraveyard(s, P1, Creature("Wandering Shade", 2, 2));
        var bind = s.InHand(P0, Reanimator("Shade Bind"));
        var bindAgain = s.InHand(P0, Reanimator("Shade Bind Two"));
        var smite = s.InHand(P0, Scripted(new CardDefinition { Name = "Smite", ManaCost = ManaCost.Parse("{1}"), Types = CardType.Instant },
            """{ "spell": { "targets": [ "creature" ], "effects": [ { "damage": 2, "to": "target" } ], "text": "Smite deals 2 damage to target creature." } }"""));
        s.Lands(P0, 3);
        CardId wanted = default;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(wanted) };
        bool bindCast = false, checkedAttached = false, stayedAfterTurn = false, auraSubtype = false, secondCast = false, smiteCast = false;
        s.Attacker.Act = (_, legal) =>
        {
            // (a) cast in a main phase: the creature returns under the caster's control, attached, and the enchantment is an Aura.
            if (!bindCast && s.Game.State.Step == Step.PrecombatMain && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == bind) is { } main)
            {
                bindCast = true;
                wanted = frail;
                return main;
            }
            if (s.Game.State.TurnNumber != 2) return PassPriority.Instance;
            if (!checkedAttached)
            {
                checkedAttached = true;
                stayedAfterTurn = s.Card(bind).Zone == Zone.Battlefield && s.Card(frail).Zone == Zone.Battlefield
                    && s.Card(frail).Controller == P0 && s.Card(bind).AttachedTo == frail;
                auraSubtype = s.Card(bind).CurrentSubtypes.Contains("Aura");
            }
            // (b) cast at instant speed on the opponent's turn: sacrificed with its creature at that turn's cleanup.
            if (!secondCast && s.Card(wide).Zone == Zone.Graveyard && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == bindAgain) is { } flash)
            {
                secondCast = true;
                wanted = wide;
                return flash;
            }
            // (c) the creature dies: the enchantment goes to the graveyard.
            if (secondCast && !smiteCast && s.Card(wide).Zone == Zone.Battlefield && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == smite) is { } kill)
            {
                smiteCast = true;
                wanted = frail;
                return kill;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);
        Assert.True(stayedAfterTurn);
        Assert.True(auraSubtype);
        Assert.Equal(Zone.Graveyard, s.Card(bind).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(frail).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(bindAgain).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(wide).Zone);
    }

    [Fact]
    public async Task ASuspendedCardWithATimeCounterRemovedInExileTriggersItsAbility()
    {
        var s = new Scenario();
        NoAttacks(s);
        var sprite = s.InHand(P0, Scripted(new CardDefinition { Name = "Slow Sprite", ManaCost = ManaCost.Parse("{U}"), Types = CardType.Creature, Power = 1, Toughness = 1 },
            """{ "abilities": [ { "trigger": "counterRemoved", "counterKind": "time", "when": "sourceInExile", "effects": [ { "gainLife": 1 } ], "text": "Whenever a time counter is removed from this card while it's exiled, you gain 1 life." } ] }"""));
        PutInExile(s, P0, sprite);
        s.Card(sprite).Suspended = true;
        s.Card(sprite).Counters[CounterKind.Time] = 5;
        await s.RunUntilTurn(4);
        int remaining = s.Card(sprite).CounterCount(CounterKind.Time);
        Assert.True(remaining < 5);
        Assert.Equal(20 + (5 - remaining), s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ASurveilAsksForANumberAndLooksAtThatManyMoreCards()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(Enchantment("Deep Archive"), """{ "surveilExtraCards": 2 }"""));
        var peek = s.InHand(P0, Scripted(Sorcery("Peek"), """{ "spell": { "effects": [ { "surveil": 1 } ], "text": "Surveil 1." } }"""));
        s.Lands(P0, 1);
        NumberRequest? asked = null;
        int lookedAt = 0;
        s.Attacker.Number = (_, request) => { asked = request; return 2; };
        s.Attacker.Choose = (_, request) =>
        {
            if (request.Purpose == CardChoicePurpose.SurveilToGraveyard) lookedAt = request.Options.Count;
            return Array.Empty<CardId>();
        };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == peek) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.NotNull(asked);
        Assert.Equal(0, asked!.Min);
        Assert.Equal(2, asked.Max);
        // Surveil 1 plus the two more the player chose to look at.
        Assert.Equal(3, lookedAt);
    }

    [Fact]
    public async Task ASurveilledCardCanBeCastForLifeOrPlayedIfItsALandAndOtherGraveyardCardsCant()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Add(P0, Scripted(Enchantment("Grave Ledger"), """{ "playSurveilledForLife": true }"""));
        var hound = s.InHand(P0, Creature("Ghost Hound", 3, 3) with { ManaCost = ManaCost.Parse("{2}{U}") });
        var grove = s.InHand(P0, new CardDefinition { Name = "Hidden Grove", Types = CardType.Land, TapForMana = new[] { ManaType.Colorless } });
        var oldHound = PutInGraveyard(s, P0, Creature("Old Hound", 1, 1) with { ManaCost = ManaCost.Parse("{0}") });
        var peek = s.InHand(P0, Scripted(Sorcery("Peek"), """{ "spell": { "effects": [ { "surveil": 1 } ], "text": "Surveil 1." } }"""));
        var peekAgain = s.InHand(P0, Scripted(Sorcery("Peek Again"), """{ "spell": { "effects": [ { "surveil": 1 } ], "text": "Surveil 1." } }"""));
        s.Lands(P0, 2);
        s.Attacker.Choose = (_, request) => request.Purpose == CardChoicePurpose.SurveilToGraveyard
            ? request.Options.Select(c => c.Id).ToList()
            : Array.Empty<CardId>();
        bool restacked = false, houndOffered = false, oldOffered = false, groveLanded = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked)
            {
                s.Restack(P0, hound, grove);
                restacked = true;
            }
            oldOffered |= legal.OfType<CastSpell>().Any(c => c.Card == oldHound);
            if (s.Card(hound).Zone == Zone.Graveyard && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == hound) is { } lifeCast)
            {
                houndOffered = true;
                return lifeCast;
            }
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == peek) is { } first) return first;
            if (s.Card(hound).Zone == Zone.Battlefield && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == peekAgain) is { } second) return second;
            if (s.Card(grove).Zone == Zone.Graveyard && legal.Contains(new PlayLand(grove)))
            {
                groveLanded = true;
                return new PlayLand(grove);
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.True(houndOffered);
        Assert.Equal(Zone.Battlefield, s.Card(hound).Zone);
        Assert.Equal(17, s.Game.State.GetPlayer(P0).Life);
        Assert.True(groveLanded);
        Assert.Equal(Zone.Battlefield, s.Card(grove).Zone);
        Assert.False(oldOffered);
        Assert.Equal(Zone.Graveyard, s.Card(oldHound).Zone);
    }

    /// <summary>A watch enchantment: a secretly chosen opponent, and an activated ability to exile a targeted creature if its controller is that opponent, once.</summary>
    private static CardDefinition Watch() => Scripted(Enchantment("Vow Watch"),
        """
        { "abilities": [
            { "trigger": "enters", "effects": [ { "chooseOpponent": true, "secret": true }, { "rememberChosen": true } ], "text": "As this enters, secretly choose an opponent." },
            { "cost": "", "onlyOnce": true, "revealChosenPlayer": true, "targets": [ "creature" ], "effects": [
                { "if": { "target": "target", "is": { "controlledByChosenPlayer": true } }, "then": [ { "exile": "target" } ] }
            ], "text": "Reveal the chosen player. Once, exile target creature if the chosen player controls it." }
        ] }
        """);

    [Fact]
    public async Task AChosenOpponentsCreatureIsExiledByTheWatchOnlyOnce()
    {
        var seats = new[] { new TestController(), new TestController(), new TestController() };
        var game = Table(seats);
        var rival = game.SetupPermanent(P1, Creature("Rival Hound", 2, 2));
        var watch = game.SetupInHand(P0, Watch());
        game.SetupPermanent(P0, Arcanum.Cards.GenericCards.Mountain);
        var outsider = game.SetupPermanent(P2, Creature("Outsider", 2, 2));
        bool activated = false, offeredAgain = false;
        seats[0].Act = (_, legal) =>
        {
            offeredAgain |= activated && legal.OfType<ActivateAbility>().Any(a => a.Source == watch);
            if (!activated && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == watch) is { } cast) return cast;
            if (game.State.TurnNumber == 2 && !activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == watch) is { } ability)
            {
                activated = true;
                return ability;
            }
            return PassPriority.Instance;
        };
        seats[0].Targets = (_, _) => new[] { Target.Of(rival) };
        await RunUntil(game, 3);
        Assert.Equal(Zone.Exile, game.State.GetCard(rival).Zone);
        Assert.Equal(Zone.Battlefield, game.State.GetCard(outsider).Zone);
        Assert.False(offeredAgain);
    }

    [Fact]
    public async Task TheWatchDoesNotExileACreatureControlledByAnUnchosenOpponent()
    {
        var seats = new[] { new TestController(), new TestController(), new TestController() };
        var game = Table(seats);
        game.SetupPermanent(P1, Creature("Rival Hound", 2, 2));
        var outsider = game.SetupPermanent(P2, Creature("Outsider", 2, 2));
        var watch = game.SetupInHand(P0, Watch());
        game.SetupPermanent(P0, Arcanum.Cards.GenericCards.Mountain);
        bool activated = false;
        seats[0].Act = (_, legal) =>
        {
            if (!activated && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == watch) is { } cast) return cast;
            if (game.State.TurnNumber == 2 && !activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == watch) is { } ability)
            {
                activated = true;
                return ability;
            }
            return PassPriority.Instance;
        };
        seats[0].Targets = (_, _) => new[] { Target.Of(outsider) };
        await RunUntil(game, 3);
        Assert.Equal(Zone.Battlefield, game.State.GetCard(outsider).Zone);
    }
}
