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
/// Vocabulary for quests, traps and the cards around them: trap alternative costs offered only while an opponent had a creature
/// enter, gained life, drew three cards, put three cards into a graveyard, or while three creatures attack; a counter for each shuffle
/// of an opponent's library; a token for a counterspell of the trap's controller; a creature that must block another this turn; a
/// spell that casts any number of instants from the graveyard for free; a damage prevention shield for a creature and for a player that
/// lasts for the next three damage; a creature that goes to the bottom of its owner's library when it dies; a color chosen on entry that
/// the opponents can't cast; a kicker that makes the spell's player target and conditional damage; a creature that can't be targeted by
/// the opponents this turn; a counter for each damage dealt to an opponent by a source you control; a counter for combat damage dealt to
/// a blocking creature; double damage from your sources this turn; a trigger for a cast instant that shares a name with a card in your
/// graveyard; a token with the stats of the creature destroyed (not when indestructible); a defender that puts itself and the creature it
/// blocks on top of their libraries; a skipped turn; an extra turn paid with an eon counter; a draw replacement while a quest has six
/// counters; and a land that becomes a creature with an upkeep trigger while it has a blaze counter.
/// </summary>
public class QuestAndTrapVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"quest-trap-vocab-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    /// <summary>An instant that gains 1 life, with a trap alternative cost for <paramref name="condition"/>: the cost is {0} while it holds.</summary>
    private static CardDefinition Trap(string condition) => Make("Test Snare", "Instant", "{3}{U}", null, "Invented test text.",
        $$"""{ "alternativeCost": { "cost": "{0}", "if": {{condition}} }, "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""");

    /// <summary>
    /// Player 0 passes at each priority it has and records whether the trap is offered then, and whether its condition holds then.
    /// </summary>
    private static List<(bool Offered, bool Holds)> WatchTrap(Scenario s, CardId trap, Func<bool> holds)
    {
        var seen = new List<(bool Offered, bool Holds)>();
        s.Attacker.Act = (_, legal) =>
        {
            seen.Add((legal.OfType<CastSpell>().Any(c => c.Card == trap), holds()));
            return PassPriority.Instance;
        };
        return seen;
    }

    [Fact]
    public async Task ATrapWithAnOpponentHadEnterConditionIsOfferedOnlyAfterTwoCreaturesEnterUnderTheOpponent()
    {
        var s = new Scenario();
        var trap = s.InHand(P0, Trap("""{ "opponentHadEnter": ["creature"], "count": 2 }"""));
        var hound = s.InHand(P1, Vanilla("Test Hound", "{0}", "Hound", 1, 1));
        var wolf = s.InHand(P1, Vanilla("Test Wolf", "{0}", "Wolf", 1, 1));
        var seen = WatchTrap(s, trap, () => s.Game.State.GetPlayer(P1).EnteredThisTurn.Count(e => s.Card(e.Card).Types.HasFlag(CardType.Creature)) >= 2);
        s.Defender.Act = Steps(Cast(hound), Cast(wolf));
        await s.RunUntilTurn(3);

        Assert.Contains(seen, r => r.Holds);
        Assert.Contains(seen, r => !r.Holds);
        Assert.Contains(seen, r => r.Offered);
        Assert.All(seen, r => Assert.Equal(r.Holds, r.Offered));
    }

    [Fact]
    public async Task ATrapWithAnOpponentGainedLifeConditionIsOfferedOnlyAfterTheOpponentGainsLife()
    {
        var s = new Scenario();
        var trap = s.InHand(P0, Trap("\"opponentGainedLifeThisTurn\""));
        s.Lands(P1, 1);
        var tonic = s.InHand(P1, Make("Test Tonic", "Instant", "{R}", null, "You gain 2 life.",
            """{ "spell": { "effects": [{ "gainLife": 2 }], "text": "You gain 2 life." } }"""));
        var seen = WatchTrap(s, trap, () => s.Game.State.GetPlayer(P1).LifeGainsThisTurn > 0);
        s.Defender.Act = Steps(Cast(tonic));
        await s.RunUntilTurn(3);

        Assert.Contains(seen, r => r.Holds);
        Assert.Contains(seen, r => !r.Holds);
        Assert.Contains(seen, r => r.Offered);
        Assert.All(seen, r => Assert.Equal(r.Holds, r.Offered));
    }

    [Fact]
    public async Task ATrapWithAnOpponentDrewConditionIsOfferedOnlyAfterTheOpponentDrawsThreeCards()
    {
        var s = new Scenario();
        var trap = s.InHand(P0, Trap("""{ "opponentDrew": 3 }"""));
        var scout = s.InHand(P1, Make("Test Scout", "Instant", "{0}", null, "Draw three cards.",
            """{ "spell": { "effects": [{ "draw": 3 }], "text": "Draw three cards." } }"""));
        var seen = WatchTrap(s, trap, () => s.Game.State.GetPlayer(P1).CardsDrawnThisTurn >= 3);
        s.Defender.Act = Steps(Cast(scout));
        await s.RunUntilTurn(3);

        Assert.Contains(seen, r => r.Holds);
        Assert.Contains(seen, r => !r.Holds);
        Assert.Contains(seen, r => r.Offered);
        Assert.All(seen, r => Assert.Equal(r.Holds, r.Offered));
    }

    [Fact]
    public async Task ATrapWithAnOpponentCardsToGraveyardConditionIsOfferedOnlyAfterThreeCardsGoToTheOpponentsGraveyard()
    {
        var s = new Scenario();
        var trap = s.InHand(P0, Trap("""{ "opponentCardsToGraveyard": 3 }"""));
        var mill = s.InHand(P1, Make("Test Mill", "Instant", "{0}", null, "Mill three cards.",
            """{ "spell": { "effects": [{ "mill": 3, "who": "you" }], "text": "Mill three cards." } }"""));
        var seen = WatchTrap(s, trap, () => s.Game.State.GetPlayer(P1).CardsPutIntoGraveyardThisTurn >= 3);
        s.Defender.Act = Steps(Cast(mill));
        await s.RunUntilTurn(3);

        Assert.Contains(seen, r => r.Holds);
        Assert.Contains(seen, r => !r.Holds);
        Assert.Contains(seen, r => r.Offered);
        Assert.All(seen, r => Assert.Equal(r.Holds, r.Offered));
    }

    [Fact]
    public async Task ATrapWithACreaturesAttackingConditionIsOfferedOnlyWhileThreeCreaturesAttack()
    {
        var s = new Scenario();
        var trap = s.InHand(P0, Trap("""{ "creaturesAttacking": 3 }"""));
        s.Add(P0, Creature("Test Raider", 1, 1));
        s.Add(P0, Creature("Test Pillager", 1, 1));
        s.Add(P0, Creature("Test Marauder", 1, 1));
        var seen = WatchTrap(s, trap, () => (s.Game.State.Combat?.Attacks.Count ?? 0) >= 3);
        await s.RunUntilTurn();

        Assert.Contains(seen, r => r.Holds);
        Assert.Contains(seen, r => !r.Holds);
        Assert.Contains(seen, r => r.Offered);
        Assert.All(seen, r => Assert.Equal(r.Holds, r.Offered));
    }

    [Theory]
    // The watch is already in play when the test starts, so the opponent's opening shuffle counts once as well: the search adds one
    // for the opponent's shuffle, and the controller's own shuffle adds nothing.
    [InlineData(true, 2)] // the opponent searches (shuffles): its opening shuffle and its search
    [InlineData(false, 1)] // the controller searches (shuffles its own library): its opponent's opening shuffle only
    public async Task AShuffleOfAnOpponentsLibraryPutsACounterOnTheWatcherButAShuffleByItsControllerDoesNot(bool opponentShuffles, int counters)
    {
        var s = new Scenario();
        var watch = s.Add(P0, Make("Shuffle Watch", "Enchantment", "{0}", null, "Whenever an opponent shuffles their library, put a +1/+1 counter on this enchantment.",
            """{ "abilities": [{ "trigger": "opponentShufflesLibrary", "effects": [{ "counters": 1, "what": "self" }], "text": "Whenever an opponent shuffles their library, put a +1/+1 counter on this enchantment." }] }"""));
        var seek = s.InHand(opponentShuffles ? P1 : P0, Make("Test Seek", "Instant", "{0}", null, "Search your library for a card and put it into your hand.",
            """{ "spell": { "effects": [{ "search": {}, "to": "hand" }], "text": "Search your library for a card and put it into your hand." } }"""));
        (opponentShuffles ? s.Defender : s.Attacker).Act = Steps(Cast(seek));
        await s.RunUntilTurn(3);

        Assert.Equal(counters, s.Card(watch).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task ACounterspellOfTheTrapsControllerMakesTheTokenOfYourSpellOrAbilityCountersSpellTrigger()
    {
        var s = new Scenario();
        s.Add(P0, Make("Test Bell", "Enchantment", "{0}", null, "Whenever you counter a spell with a spell or ability you control, create a 1/1 white Spirit creature token.",
            """{ "abilities": [{ "trigger": "yourSpellOrAbilityCountersSpell", "effects": [{ "tokens": 1, "token": { "name": "Spirit", "types": "Creature — Spirit", "power": 1, "toughness": 1, "colors": ["W"] } }], "text": "Whenever you counter a spell with a spell or ability you control, create a 1/1 white Spirit creature token." }] }"""));
        var counter = s.InHand(P0, Make("Test Rebuke", "Instant", "{0}", null, "Counter target spell.",
            """{ "spell": { "targets": ["spell"], "effects": [{ "counter": "target" }], "text": "Counter target spell." } }"""));
        var note = s.InHand(P1, Make("Test Note", "Instant", "{0}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Defender.Act = Steps(Cast(note));
        s.Attacker.Act = (_, legal) => s.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == note)
            ? Cast(counter)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, s.Card(note).Zone);
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(1, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Spirit"));
    }

    [Fact]
    public async Task ACreatureMadeToBlockThisCombatIfAbleIsRequiredToBlockTheAttackerAndAWithoutBlockIsIllegal()
    {
        var s = new Scenario();
        var charger = s.Add(P0, Make("Test Charger", "Creature — Test", "{0}", "2/2", "Invented test text.",
            """{ "abilities": [{ "cost": "{0}", "targets": [{ "kind": "creature", "controller": "opponent" }], "effects": [{ "blocksThisCombatIfAble": "target", "thisTurn": true }], "text": "Target creature an opponent controls blocks this creature this turn if able." }] }"""));
        var guard = s.Add(P1, Vanilla("Test Guard", "{0}", "Guard", 1, 3));
        var activated = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (activated || Activate(charger)(legal) is not { } act) return PassPriority.Instance;
            activated = true;
            return act;
        };
        s.Defender.Block = (_, blockers, attackers) => attackers.Select(a => new BlockDeclaration(blockers[0], a)).ToList();
        await s.RunUntilTurn();

        var request = s.Defender.LastBlockRequest!;
        Assert.Contains(request.MustBlockPairs, p => p.Blocker == guard && p.Attacker == charger);
        Assert.False(request.IsLegal(Array.Empty<BlockDeclaration>(), out _));
        Assert.Contains(s.Game.Log, e => e is BlockerDeclared b && b.Blocker == guard && b.Attacker == charger);
    }

    [Fact]
    public async Task AnyNumberCastFromGraveyardFreeLetsThePlayerCastEveryInstantThere()
    {
        var s = new Scenario();
        var sorcery = s.InHand(P0, Make("Test Recall", "Sorcery", "{0}", null, "You may cast any number of instant cards from your graveyard without paying their mana costs.",
            """{ "spell": { "effects": [{ "castFromGraveyardFree": { "types": ["instant"] }, "anyNumber": true }], "text": "You may cast any number of instant cards from your graveyard without paying their mana costs." } }"""));
        var first = PutInZone(s, P0, Make("Test Pulse One", "Instant", "{0}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""), Zone.Graveyard);
        var second = PutInZone(s, P0, Make("Test Pulse Two", "Instant", "{0}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""), Zone.Graveyard);
        var picked = new List<CardId>();
        s.Attacker.Choose = (_, request) =>
        {
            var next = request.Options.FirstOrDefault(o => !picked.Contains(o.Id));
            if (next is null) return Array.Empty<CardId>();
            picked.Add(next.Id);
            return new[] { next.Id }; // one more instant each time the choice comes back
        };
        s.Attacker.Act = Steps(Cast(sorcery));
        await s.RunUntilTurn();

        Assert.Equal(new[] { first, second }, picked);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life); // both instants resolved
    }

    [Fact]
    public async Task AnyNumberCastFromGraveyardFreeDoesNotOfferAgainACastThatFailed()
    {
        var s = new Scenario();
        var sorcery = s.InHand(P0, Make("Test Recall", "Sorcery", "{0}", null, "You may cast any number of instant cards from your graveyard without paying their mana costs.",
            """{ "spell": { "effects": [{ "castFromGraveyardFree": { "types": ["instant"] }, "anyNumber": true }], "text": "You may cast any number of instant cards from your graveyard without paying their mana costs." } }"""));
        // No creature to sacrifice: this one can't be cast, and its card stays in the graveyard.
        var costly = PutInZone(s, P0, Make("Test Offering", "Instant", "{0}", null, "As an additional cost to cast this spell, sacrifice a creature. You gain 3 life.",
            """{ "additionalCost": { "sacrifice": { "types": ["creature"] } }, "spell": { "effects": [{ "gainLife": 3 }], "text": "You gain 3 life." } }"""), Zone.Graveyard);
        var pulse = PutInZone(s, P0, Make("Test Pulse", "Instant", "{0}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""), Zone.Graveyard);
        var offered = new List<List<CardId>>();
        s.Attacker.Choose = (_, request) =>
        {
            offered.Add(request.Options.Select(o => o.Id).ToList());
            return request.Options.Count == 0 ? Array.Empty<CardId>() : new[] { request.Options[0].Id }; // always the first one offered
        };
        s.Attacker.Act = Steps(Cast(sorcery));
        await s.RunUntilTurn();

        Assert.Equal(new[] { costly, pulse }, offered[0]);
        Assert.Equal(new[] { pulse }, offered[1]);
        Assert.Equal(2, offered.Count);
        Assert.Equal(Zone.Graveyard, s.Card(costly).Zone);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task APreventionShieldForACreatureTakesOnlyTheDamageLeftAfterTheNextThree()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Creature("Test Brute", 5, 5));
        var shield = s.InHand(P0, Make("Test Ward", "Instant", "{0}", null, "Prevent the next 3 damage that would be dealt to target creature this turn.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "preventDamage": true, "to": "target", "next": 3 }], "text": "Prevent the next 3 damage that would be dealt to target creature this turn." } }"""));
        var sear = s.InHand(P1, Make("Test Sear", "Instant", "{0}", null, "This spell deals 5 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 5, "to": "target" }], "text": "This spell deals 5 damage to target creature." } }"""));
        var dealt = new List<int>();
        s.Game.EventRaised += e => { if (e is DamageDealt d && d.TargetCard == bear) dealt.Add(d.Amount); };
        s.Attacker.Act = Steps(Cast(shield));
        s.Defender.Act = (_, legal) => s.Game.State.Stack.Count > 0 ? PassPriority.Instance : Cast(sear)(legal) ?? PassPriority.Instance; // after the shield resolves
        await s.RunUntilTurn();

        Assert.Equal(2, dealt.Sum());
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
    }

    [Fact]
    public async Task APreventionShieldForAPlayerIsUsedUpAfterThreeDamage()
    {
        var s = new Scenario();
        var shield = s.InHand(P0, Make("Test Ward Two", "Instant", "{0}", null, "Prevent the next 3 damage that would be dealt to target player this turn.",
            """{ "spell": { "targets": ["player"], "effects": [{ "preventDamage": true, "to": "target", "next": 3 }], "text": "Prevent the next 3 damage that would be dealt to target player this turn." } }"""));
        var first = s.InHand(P1, Make("Test Jab Two", "Instant", "{0}", null, "This spell deals 2 damage to target player.",
            """{ "spell": { "targets": ["player"], "effects": [{ "damage": 2, "to": "target" }], "text": "This spell deals 2 damage to target player." } }"""));
        var second = s.InHand(P1, Make("Test Jab Three", "Instant", "{0}", null, "This spell deals 2 damage to target player.",
            """{ "spell": { "targets": ["player"], "effects": [{ "damage": 2, "to": "target" }], "text": "This spell deals 2 damage to target player." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P0) };
        s.Defender.Targets = (_, _) => new[] { Target.Of(P0) };
        s.Attacker.Act = Steps(Cast(shield));
        s.Defender.Act = (_, legal) => s.Game.State.Stack.Count > 0 ? PassPriority.Instance
            : Cast(first)(legal) ?? Cast(second)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(19, s.Game.State.GetPlayer(P0).Life); // 4 damage, 3 prevented
    }

    [Fact]
    public async Task ACreatureWithLibraryBottomInsteadOfDyingGoesToTheBottomOfItsOwnersLibrary()
    {
        var s = new Scenario();
        var dweller = s.Add(P0, Make("Test Dweller", "Creature — Test", "{1}", "2/2", "If this creature would die, put it on the bottom of its owner's library instead.",
            """{ "libraryBottomInsteadOfDying": true, "abilities": [] }"""));
        var kill = s.InHand(P1, Make("Test Doom", "Instant", "{0}", null, "Destroy target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }"""));
        s.Defender.Act = Steps(Cast(kill));
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Library, s.Card(dweller).Zone);
        Assert.Equal(dweller, s.Game.State.GetPlayer(P0).Library.Last());
    }

    [Fact]
    public async Task AColorChosenOnEntryCannotBeCastByTheOpponentsButTheControllerCanStillCastIt()
    {
        var s = new Scenario();
        var gate = s.InHand(P0, Make("Crimson Gate", "Enchantment", "{0}", null, "As this enters, choose a color. Your opponents can't cast spells of the chosen color.",
            """{ "chooseOnEnter": "color", "opponentsCantCastChosenColor": true }"""));
        var ownRed = s.InHand(P0, Make("Test Flare", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Lands(P0, 1);
        var red = s.InHand(P1, Make("Test Flare Two", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var green = s.InHand(P1, Make("Test Bloom", "Instant", "{G}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Add(P1, GenericCards.Mountain);
        s.Add(P1, GenericCards.Forest);
        s.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Red");
        var ownRedCastable = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (Cast(gate)(legal) is { } cast) return cast;
            if (s.Card(gate).Zone == Zone.Battlefield) ownRedCastable |= Cast(ownRed)(legal) is not null;
            return PassPriority.Instance;
        };
        var redSeen = new List<bool>();
        var greenSeen = new List<bool>();
        s.Defender.Act = (_, legal) =>
        {
            if (s.Card(gate).Zone == Zone.Battlefield)
            {
                redSeen.Add(legal.OfType<CastSpell>().Any(c => c.Card == red));
                greenSeen.Add(legal.OfType<CastSpell>().Any(c => c.Card == green));
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.NotEmpty(redSeen);
        Assert.All(redSeen, seen => Assert.False(seen));
        Assert.Contains(greenSeen, seen => seen);
        Assert.True(ownRedCastable);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AKickerMakesTheSpellTargetAPlayerAndDealsDamageOnlyWhenKicked(bool kicked)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var spell = s.InHand(P0, Make("Test Flare Kick", "Sorcery", "{0}", null, "Kicker {R}\nIf this spell was kicked, it deals 5 damage to target player.",
            """{ "kicker": "{R}", "spell": { "targets": [{ "kind": "player", "onlyIfKicked": true, "text": "target player" }], "effects": [{ "if": "kicked", "then": [{ "damage": 5, "to": "target" }] }], "text": "If this spell was kicked, it deals 5 damage to target player." } }"""));
        var asked = false;
        s.Attacker.YesNo = (_, _) => kicked;
        s.Attacker.Targets = (_, _) => { asked = true; return new[] { Target.Of(P1) }; };
        s.Attacker.Act = Steps(Cast(spell));
        await s.RunUntilTurn();

        Assert.Equal(kicked, asked);
        Assert.Equal(kicked ? 15 : 20, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AnUntargetableByOpponentsCreatureCannotBeTargetedByTheOpponentsThisTurnOnly()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        s.Lands(P1, 1);
        var mine = s.Add(P0, Creature("Test Brute", 4, 4));
        var theirs = s.Add(P1, Creature("Test Guard", 4, 4));
        var veil = s.InHand(P0, Make("Test Veil", "Instant", "{1}", null, "Target creature you control can't be targeted by your opponents this turn.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "untargetableByOpponents": "target" }], "text": "Target creature you control can't be targeted by your opponents this turn." } }"""));
        var jolt = s.InHand(P0, Make("Test Jolt", "Instant", "{1}", null, "This spell deals 1 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }], "text": "This spell deals 1 damage to target creature." } }"""));
        var firstJab = s.InHand(P1, Make("Test Jab", "Instant", "{0}", null, "This spell deals 1 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }], "text": "This spell deals 1 damage to target creature." } }"""));
        var secondJab = s.InHand(P1, Make("Test Jab Two", "Instant", "{0}", null, "This spell deals 1 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }], "text": "This spell deals 1 damage to target creature." } }"""));
        var ownLegal = new List<bool>();
        var theirLegal = new List<(int Turn, bool Legal)>();
        s.Attacker.Targets = (_, request) => { ownLegal.Add(request.LegalAt(0).Contains(Target.Of(mine))); return new[] { Target.Of(mine) }; };
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            return Cast(veil)(legal) ?? Cast(jolt)(legal) ?? PassPriority.Instance;
        };
        s.Defender.Targets = (_, request) =>
        {
            theirLegal.Add((s.Game.State.TurnNumber, request.LegalAt(0).Contains(Target.Of(mine))));
            return new[] { Target.Of(theirs) };
        };
        s.Defender.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            return (s.Game.State.TurnNumber == 1 ? Cast(firstJab)(legal) : Cast(secondJab)(legal)) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.All(ownLegal, legal => Assert.True(legal)); // the caster's own spells can still target it
        Assert.Contains((1, false), theirLegal); // the opponent's spell this turn cannot
        Assert.Contains((2, true), theirLegal); // next turn it can
    }

    [Theory]
    [InlineData(1, 1)] // one creature of yours dealt damage to an opponent: one trigger
    [InlineData(2, 2)] // two sources of yours dealt damage to the opponent: two triggers
    public async Task AYourSourceDealsDamageToOpponentTriggerFiresOncePerSourceThatHitsTheOpponent(int attackers, int counters)
    {
        var s = new Scenario();
        var tally = s.Add(P0, Make("Hit Tally", "Enchantment", "{0}", null, "Whenever a source you control deals damage to an opponent, put a +1/+1 counter on this enchantment.",
            """{ "abilities": [{ "trigger": "yourSourceDealsDamageToOpponent", "effects": [{ "counters": 1, "what": "self" }], "text": "Whenever a source you control deals damage to an opponent, put a +1/+1 counter on this enchantment." }] }"""));
        for (int i = 0; i < attackers; i++) s.Add(P0, Creature($"Test Raider {i}", 1, 1));
        await s.RunUntilTurn();

        Assert.Equal(counters, s.Card(tally).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(true, 1)] // your creature dealt combat damage to a blocking creature: one counter
    [InlineData(false, 0)] // your creature dealt combat damage only to a player: no counter
    public async Task ACreatureCombatDamageToACreatureTriggerFiresOnlyForABlockingCreature(bool blocked, int counters)
    {
        var s = new Scenario();
        var tally = s.Add(P0, Make("Duel Tally", "Enchantment", "{0}", null, "Whenever a creature you control deals combat damage to a creature, put a +1/+1 counter on this enchantment.",
            """{ "abilities": [{ "trigger": "creatureCombatDamageToCreature", "filter": { "types": ["creature"], "controller": "you" }, "effects": [{ "counters": 1, "what": "self" }], "text": "Whenever a creature you control deals combat damage to a creature, put a +1/+1 counter on this enchantment." }] }"""));
        s.Add(P0, Creature("Test Duelist", 2, 2));
        s.Add(P1, Creature("Test Wall", 0, 4));
        if (blocked) s.Defender.Block = (_, blockers, attackers) => attackers.Select(a => new BlockDeclaration(blockers[0], a)).ToList();
        await s.RunUntilTurn();

        Assert.Equal(counters, s.Card(tally).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task ADoubleDamageOfYourSourcesThisTurnDoublesYourDamageOnlyUntilTheNextTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var doubler = s.InHand(P0, Make("Test Surge Note", "Instant", "{0}", null, "Until end of turn, if a source you control would deal damage, it deals double that damage instead.",
            """{ "spell": { "effects": [{ "doubleDamageOfYourSources": true }], "text": "Until end of turn, if a source you control would deal damage, it deals double that damage instead." } }"""));
        var first = s.InHand(P0, Make("Test Ember", "Instant", "{1}", null, "This spell deals 2 damage to target player.",
            """{ "spell": { "targets": ["player"], "effects": [{ "damage": 2, "to": "target" }], "text": "This spell deals 2 damage to target player." } }"""));
        var second = s.InHand(P0, Make("Test Ember Two", "Instant", "{1}", null, "This spell deals 2 damage to target player.",
            """{ "spell": { "targets": ["player"], "effects": [{ "damage": 2, "to": "target" }], "text": "This spell deals 2 damage to target player." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            return Cast(doubler)(legal) ?? (s.Game.State.TurnNumber == 1 ? Cast(first)(legal) : Cast(second)(legal)) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn(4);

        Assert.Equal(14, s.Game.State.GetPlayer(P1).Life); // turn 1: 2 doubled to 4; turn 3: back to 2
    }

    [Fact]
    public async Task ACastTriggerWithSharesNameWithYourGraveyardFiresOnlyForAnInstantThatSharesAName()
    {
        var s = new Scenario();
        s.Add(P0, Make("Echo Watch", "Enchantment", "{0}", null, "Whenever you cast an instant that shares a name with a card in your graveyard, you gain 1 life.",
            """{ "abilities": [{ "trigger": "castSpell", "filter": { "types": ["instant"], "sharesNameWithYourGraveyard": true }, "effects": [{ "gainLife": 1 }], "text": "Whenever you cast an instant that shares a name with a card in your graveyard, you gain 1 life." }] }"""));
        PutInZone(s, P0, Make("Test Echo", "Instant", "{0}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""), Zone.Graveyard);
        var other = s.InHand(P0, Make("Test Other", "Instant", "{0}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        var echo = s.InHand(P0, Make("Test Echo", "Instant", "{0}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            return Cast(other)(legal) ?? Cast(echo)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // the matching instant's trigger only
    }

    [Theory]
    [InlineData(false, 1, 3)] // destroyed: one token with the destroyed creature's 3/4
    [InlineData(true, 0, 0)] // indestructible: it survives, so no token
    public async Task ADestroyedCreatureLeavesATokenWithItsStatsUnlessItSurvives(bool indestructible, int tokens, int power)
    {
        var s = new Scenario();
        var target = s.Add(P1, indestructible ? Creature("Test Bulwark", 3, 4, Keyword.Indestructible) : Creature("Test Brute", 3, 4));
        var smite = s.InHand(P0, Make("Test Smite", "Instant", "{0}", null, "Destroy target creature. Create a token with the destroyed creature's power and toughness.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }, { "tokenWithDestroyedStats": { "name": "Vampire", "types": "Creature — Vampire", "colors": ["B"], "power": 0, "toughness": 0 } }], "text": "Destroy target creature. Create a token with the destroyed creature's power and toughness." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(target) };
        s.Attacker.Act = Steps(Cast(smite));
        await s.RunUntilTurn();

        var vampires = s.Game.State.PermanentsControlledBy(P0).Where(c => c.Name == "Vampire").ToList();
        Assert.Equal(tokens, vampires.Count);
        if (tokens > 0) Assert.Equal(power, vampires[0].Power);
        if (tokens > 0) Assert.Equal(4, vampires[0].Toughness);
    }

    [Fact]
    public async Task ADefenderThatBlocksPutsItselfAndTheBlockedCreatureOnTopOfTheirLibrariesWhenActivated()
    {
        var s = new Scenario();
        var charger = s.Add(P0, Creature("Test Charger", 2, 2));
        var wall = s.Add(P1, Make("Test Wall Lurker", "Creature — Wall", "{0}", "0/4", "{T}: Put this creature and the creature it's blocking on top of their owners' libraries, then shuffle.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "selfAndBlockedOnTopThenShuffle": true }], "text": "{T}: Put this creature and the creature it's blocking on top of their owners' libraries, then shuffle." }] }"""));
        var before = new Dictionary<PlayerId, int>();
        var activated = false;
        s.Defender.Block = (_, _, attackers) => attackers.Select(a => new BlockDeclaration(wall, a)).ToList();
        s.Defender.Act = (view, legal) =>
        {
            if (activated || view.Step != Step.DeclareBlockers || Activate(wall)(legal) is not { } act) return PassPriority.Instance;
            activated = true;
            before[P0] = s.Game.State.GetPlayer(P0).Library.Count;
            before[P1] = s.Game.State.GetPlayer(P1).Library.Count;
            return act;
        };
        await s.RunUntilTurn(4); // the wall has been under its controller's control since turn 2, so its {T} ability works on turn 3

        Assert.True(activated);
        Assert.Equal(Zone.Library, s.Card(wall).Zone);
        Assert.Equal(Zone.Library, s.Card(charger).Zone);
        Assert.Equal(before[P0] + 1, s.Game.State.GetPlayer(P0).Library.Count);
        Assert.Equal(before[P1] + 1, s.Game.State.GetPlayer(P1).Library.Count);
    }

    [Fact]
    public async Task ASkipNextTurnMakesTheOtherPlayerTakeTheFollowingTurn()
    {
        var s = new Scenario();
        var lull = s.InHand(P0, Make("Test Lull", "Sorcery", "{0}", null, "Skip your next turn.",
            """{ "spell": { "effects": [{ "skipNextTurn": "you" }], "text": "Skip your next turn." } }"""));
        var turns = new List<PlayerId>();
        s.Game.EventRaised += e => { if (e is TurnBegan t) turns.Add(t.ActivePlayer); };
        s.Attacker.Act = Steps(Cast(lull));
        await s.RunUntilTurn(4);

        Assert.Equal(new[] { P0, P1, P1, P0 }, turns); // turn 3 is skipped for player 0, so player 1 takes it
    }

    [Fact]
    public async Task AnExtraTurnPaidWithAnEonCounterReturnsTheCardToHand()
    {
        var s = new Scenario();
        var relic = s.Add(P0, Make("Test Relic", "Artifact", "{0}", null, "{T}, Remove an eon counter from this artifact, Return this artifact to its owner's hand: Take an extra turn after this one.",
            """{ "abilities": [{ "cost": "{T}, removeCounters:1:eon, returnToHand", "effects": [{ "extraTurn": true }], "text": "{T}, Remove an eon counter from this artifact, Return this artifact to its owner's hand: Take an extra turn after this one." }] }"""));
        s.Card(relic).Counters[CounterKind.Eon] = 1;
        var turns = new List<PlayerId>();
        s.Game.EventRaised += e => { if (e is TurnBegan t) turns.Add(t.ActivePlayer); };
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != relic).TakeLast(count).Select(c => c.Id).ToList(); // the relic is back in hand
        s.Attacker.Act = (_, legal) => Activate(relic)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(new[] { P0, P0, P1 }, turns); // the extra turn follows the turn it was taken in
        Assert.Equal(Zone.Hand, s.Card(relic).Zone);
        Assert.Equal(0, s.Card(relic).CounterCount(CounterKind.Eon));
    }

    [Theory]
    [InlineData(5, false)] // fewer than six quest counters: a normal draw, no replacement offered
    [InlineData(6, true)] // six quest counters: the replacement is offered
    public async Task ADrawReplacementWhileAQuestHasSixCountersIsOfferedOnlyAtSix(int quests, bool offered)
    {
        var s = new Scenario();
        s.Add(P0, Make("Quest Atlas", "Enchantment", "{0}", null, "If you would draw a card while this enchantment has six or more quest counters on it, you may search your library for a card and put it into your hand instead.",
            """{ "drawInstead": { "effects": [{ "search": {}, "to": "hand" }], "optional": true, "while": { "counters": 6, "kind": "quest" }, "text": "If you would draw a card while this enchantment has six or more quest counters on it, you may search your library for a card and put it into your hand instead." }, "abilities": [] }"""));
        var add = s.InHand(P0, Make("Quest Note", "Sorcery", "{0}", null, "Put quest counters on target enchantment.",
            $$"""{ "spell": { "targets": [{ "kind": "permanent", "filter": { "types": ["enchantment"] }, "text": "target enchantment" }], "effects": [{ "counters": {{quests}}, "kind": "quest", "what": "target" }], "text": "Put quest counters on target enchantment." } }"""));
        var draw = s.InHand(P0, Make("Test Draw", "Instant", "{0}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        var prompts = new List<string>();
        var drawing = false; // only the replacement offers for the draw count (the opening hands are not draws)
        s.Attacker.YesNo = (_, request) => { if (drawing) prompts.Add(request.Prompt); return true; };
        int libraryBefore = -1;
        s.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList(); // the search takes the first card it finds
        s.Attacker.Targets = (_, _) => new[] { Target.Of(s.Game.State.Battlefield.Single(id => s.Card(id).Name == "Quest Atlas")) };
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (Cast(add)(legal) is { } put) return put;
            if (s.Card(add).Zone == Zone.Hand || Cast(draw)(legal) is not { } action) return PassPriority.Instance; // the sorcery is cast in a main phase first
            drawing = true;
            libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
            return action;
        };
        await s.RunUntilTurn();

        Assert.Equal(offered, prompts.Count > 0);
        Assert.Equal(libraryBefore - 1, s.Game.State.GetPlayer(P0).Library.Count); // one card leaves the library, normal draw or search
    }

    [Fact]
    public async Task ABecomeWithABlazeCounterGivesALandAnUpkeepDamageUntilTheCounterIsRemoved()
    {
        var s = new Scenario();
        var land = s.Add(P0, GenericCards.Forest);
        var kindle = s.InHand(P0, Make("Test Kindle", "Sorcery", "{0}", null, "Put a blaze counter on target land. That land becomes a creature with an upkeep trigger while it has a blaze counter.",
            """{ "spell": { "targets": [{ "kind": "permanent", "filter": { "types": ["land"] }, "text": "target land" }], "effects": [{ "counters": 1, "kind": "blaze", "what": "target" }, { "become": "target", "whileCounter": "blaze", "abilities": [{ "trigger": "upkeep", "effects": [{ "damage": 1, "to": "you" }], "text": "At the beginning of your upkeep, this land deals 1 damage to you." }] }], "text": "Put a blaze counter on target land. That land becomes a creature with an upkeep trigger while it has a blaze counter." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(land) };
        s.Attacker.Act = Steps(Cast(kindle));
        s.Game.EventRaised += e => { if (e is LifeChanged { Player: var p } && p == P0) s.Card(land).Counters.Remove(CounterKind.Blaze); };
        await s.RunUntilTurn(6);

        Assert.Equal(19, s.Game.State.GetPlayer(P0).Life); // one upkeep damage at turn 3 only, none at turn 5
    }
}
