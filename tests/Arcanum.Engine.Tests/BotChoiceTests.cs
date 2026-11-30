// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots;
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

namespace Arcanum.Engine.Tests;

/// <summary>Choices the bot makes with its own judgement: the X of a creature that enters with X counters, and "you may tap or untap".</summary>
public class BotChoiceTests
{
    private static CardDefinition Scripted(CardRecord record, string script) =>
        CardFactory.Create(record, CardScriptParser.Parse(script)).Definition;

    /// <summary>{X}{X} 0/0 that enters with X counters (and makes a flyer per counter when it dies).</summary>
    private static CardDefinition Walker() => Scripted(new CardRecord
    {
        OracleId = "o-hangar-walker", Name = "Hangar Walker", Layout = "normal", TypeLine = "Artifact Creature — Construct",
        ManaCost = "{X}{X}", Power = "0", Toughness = "0",
        OracleText = "This creature enters with X +1/+1 counters on it.",
    }, """{ "entersWithCounters": "X" }""");

    /// <summary>{G}{U} 3/3 flash: "When this creature enters, you may tap or untap target creature."</summary>
    private static CardDefinition Krasis() => Scripted(new CardRecord
    {
        OracleId = "o-leaping-krasis", Name = "Leaping Krasis", Layout = "normal", TypeLine = "Creature — Fish Lizard",
        ManaCost = "{G}{U}", Power = "3", Toughness = "3", Keywords = new[] { "Flash" },
        OracleText = "Flash\nWhen this creature enters, you may tap or untap target creature.",
    }, """
       { "abilities": [ { "trigger": "enters", "targets": ["creature"], "effects": [ { "chooseEffect": [
           { "text": "Tap it", "effects": [{ "tap": "target" }] },
           { "text": "Untap it", "effects": [{ "untap": "target" }] },
           { "text": "Neither", "effects": [] } ] } ],
         "text": "When this creature enters, you may tap or untap target creature." } ] }
       """);

    /// <summary>{R} instant: "Choose one or both — 3 damage to target creature (exiled if it would die this turn); destroy target artifact token."</summary>
    private static CardDefinition AcornVolley() => Scripted(new CardRecord
    {
        OracleId = "o-acorn-volley", Name = "Acorn Volley", Layout = "normal", TypeLine = "Instant", ManaCost = "{R}",
        OracleText = "Choose one or both —\n• Acorn Volley deals 3 damage to target creature. If that creature would die this turn, exile it instead.\n• Destroy target artifact token.",
    }, """
       { "spell": { "chooseCount": 2, "upTo": true, "text": "Choose one or both —", "modes": [
           { "text": "Acorn Volley deals 3 damage to target creature. If that creature would die this turn, exile it instead.",
             "targets": ["creature"], "effects": [ { "exileIfDies": "target" }, { "damage": 3, "to": "target" } ] },
           { "text": "Destroy target artifact token.",
             "targets": [ { "kind": "artifact", "filter": { "token": true }, "text": "target artifact token" } ],
             "effects": [ { "destroy": "target" } ] } ] } }
       """);

    private static async Task<Game> RunFirstTurn(Action<Game> setup)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var deck = Decks.Of((GenericCards.Island, 20));
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, deck),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        bot.KnowDeck(deck);
        setup(game);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }
        return game;
    }

    /// <summary>
    /// The X creature waits for an X of 2 (a 1/1 now is worth less than a bigger one later) and is then cast with all the
    /// mana; with no creature of ours facing an opponent's, a 1/1 now is worth it. The bot also plays a land from its hand.
    /// </summary>
    [Theory]
    [InlineData(2, false, 0)]
    [InlineData(3, false, 2)]
    [InlineData(5, false, 3)]
    [InlineData(1, true, 1)]
    public async Task CastsAnXCreatureForABigXUnlessItNeedsABody(int lands, bool facingACreature, int counters)
    {
        CardId walker = default;
        var game = await RunFirstTurn(g =>
        {
            for (int i = 0; i < lands; i++) g.SetupPermanent(Scenario.P0, GenericCards.Island);
            if (facingACreature) g.SetupPermanent(Scenario.P1, Scenario.Creature("Bear", 2, 2));
            walker = g.SetupInHand(Scenario.P0, Walker());
        });
        var card = game.State.GetCard(walker);
        if (counters == 0) Assert.Equal(Zone.Hand, card.Zone);
        else
        {
            Assert.Equal(Zone.Battlefield, card.Zone);
            Assert.Equal(counters, card.CounterCount(CounterKind.PlusOnePlusOne));
        }
    }

    /// <summary>On its turn the bot taps the opponent's blocker; with nothing worth tapping or untapping it does neither.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TapsAnOpposingBlockerOrDoesNeither(bool opposingBlocker)
    {
        CardId ogre = default, wall = default, krasis = default;
        var game = await RunFirstTurn(g =>
        {
            g.SetupPermanent(Scenario.P0, GenericCards.Island);
            g.SetupPermanent(Scenario.P0, GenericCards.Forest);
            if (opposingBlocker)
            {
                g.SetupPermanent(Scenario.P0, Scenario.Creature("Bear", 3, 3));
                ogre = g.SetupPermanent(Scenario.P1, Scenario.Creature("Ogre Guard", 2, 4));
            }
            else wall = g.SetupPermanent(Scenario.P0, Scenario.Creature("Wall", 0, 5, Keyword.Defender));
            krasis = g.SetupInHand(Scenario.P0, Krasis());
        });
        Assert.Equal(Zone.Battlefield, game.State.GetCard(krasis).Zone);
        var tapped = game.Log.OfType<PermanentTapped>().Select(t => t.Card).ToHashSet();
        if (opposingBlocker) Assert.Contains(ogre, tapped);
        else
        {
            Assert.DoesNotContain(wall, tapped);
            Assert.DoesNotContain(krasis, tapped);
        }
    }

    /// <summary>
    /// A "one or both" removal spell (damage with "exiled if it would die"): the damage goes to the opponent's creature,
    /// never to the bot's own, and the optional second mode isn't chosen when its only target is the bot's own token.
    /// </summary>
    [Fact]
    public async Task ModalRemovalHitsTheOpponentsCreatureAndSkipsAUselessMode()
    {
        CardId mine = default, theirs = default, food = default, volley = default;
        var game = await RunFirstTurn(g =>
        {
            g.SetupPermanent(Scenario.P0, GenericCards.Mountain);
            mine = g.SetupPermanent(Scenario.P0, Scenario.Creature("Pony Herd", 2, 2));
            food = g.SetupPermanent(Scenario.P0, new CardDefinition { Name = "Snack", ManaCost = ManaCost.Zero, Types = CardType.Artifact, IsToken = true });
            theirs = g.SetupPermanent(Scenario.P1, Scenario.Creature("Cave Spider", 2, 1));
            volley = g.SetupInHand(Scenario.P0, AcornVolley());
        });
        Assert.Equal(Zone.Graveyard, game.State.GetCard(volley).Zone);
        var hit = game.Log.OfType<DamageDealt>().Where(d => !d.IsCombat).Select(d => d.TargetCard).ToList();
        Assert.DoesNotContain((CardId?)mine, hit);
        Assert.Contains((CardId?)theirs, hit);
        Assert.Equal(Zone.Exile, game.State.GetCard(theirs).Zone);
        Assert.DoesNotContain(game.Log.OfType<CreatureDied>(), d => d.Card == theirs); // exiled instead: it didn't die
        Assert.True(game.State.Cards.ContainsKey(food) && game.State.GetCard(food).Zone == Zone.Battlefield);
    }
}
