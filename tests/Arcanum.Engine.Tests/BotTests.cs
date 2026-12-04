// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots;
using Arcanum.Cards;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine.Tests;

public class BotTests
{
    private static readonly CardDefinition Spark = new()
    {
        Name = "Spark", Types = CardType.Instant, ManaCost = ManaCost.Parse("{R}"),
        Spell = new SpellAbility { Targets = new[] { new TargetSpec(TargetKind.Any) }, Effects = new Effect[] { new DealDamage(3, Subject.TargetAt(0)) } },
    };
    private static readonly CardDefinition Surge = new()
    {
        Name = "Surge", Types = CardType.Instant, ManaCost = ManaCost.Parse("{G}"),
        Spell = new SpellAbility { Targets = new[] { new TargetSpec(TargetKind.Creature) }, Effects = new Effect[] { new PumpUntilEndOfTurn(3, 3, Subject.TargetAt(0)) } },
    };
    private static readonly CardDefinition Pinger = new()
    {
        Name = "Pinger", Types = CardType.Creature, ManaCost = ManaCost.Parse("{2}{R}"), Power = 1, Toughness = 1,
        Abilities = new AbilityDefinition[]
        {
            new ActivatedAbility { Cost = AbilityCost.TapOnly, Text = "{T}: 1 damage", Targets = new[] { new TargetSpec(TargetKind.Any) }, Effects = new Effect[] { new DealDamage(1, Subject.TargetAt(0)) } },
        },
    };
    private static readonly CardDefinition Flyer = Scenario.Creature("Flyer", 2, 2, Keyword.Flying) with { ManaCost = ManaCost.Parse("{1}{G}") };
    private static readonly CardDefinition Brute = Scenario.Creature("Brute", 4, 3, Keyword.Trample) with { ManaCost = ManaCost.Parse("{3}{R}") };
    private static readonly CardDefinition Tough = Scenario.Creature("Wall", 0, 5, Keyword.Defender) with { ManaCost = ManaCost.Parse("{1}{G}") };

    private static IReadOnlyList<CardDefinition> RichDeck() => BotTestsDecks.Rich();

    internal static IReadOnlyList<CardDefinition> RichDeckCards() => Decks.Of(
        (GenericCards.Forest, 9), (GenericCards.Mountain, 9),
        (GenericCards.GladeCub, 4), (GenericCards.OgreBrute, 3), (GenericCards.GreatWurm, 2), (Flyer, 3), (Brute, 2), (Tough, 1),
        (Spark, 3), (Surge, 2), (Pinger, 2));

    private static (Game Game, BotController A, BotController B) BotGame(ulong seed, IReadOnlyList<CardDefinition>? deckA = null, IReadOnlyList<CardDefinition>? deckB = null)
    {
        var a = new BotController(new PlayerId(0));
        var b = new BotController(new PlayerId(1));
        var game = new Game(new GameConfig { Seed = seed }, new[]
        {
            new PlayerSetup("Bot A", a, deckA ?? RichDeck()),
            new PlayerSetup("Bot B", b, deckB ?? RichDeck()),
        });
        Func<CardId, CardDefinition?> rules = id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null;
        a.UseCardRules(rules);
        b.UseCardRules(rules);
        return (game, a, b);
    }

    [Theory]
    [InlineData(1UL)] [InlineData(2UL)] [InlineData(3UL)] [InlineData(4UL)] [InlineData(5UL)]
    [InlineData(6UL)] [InlineData(7UL)] [InlineData(8UL)] [InlineData(9UL)] [InlineData(10UL)]
    public async Task BotVersusBotGamesFinishWithoutErrors(ulong seed)
    {
        var (game, _, _) = BotGame(seed);
        await game.RunWithTimeout(20);
        Assert.True(game.State.IsGameOver);
        Assert.Contains(game.Log, e => e is SpellCast);
        Assert.Contains(game.Log, e => e is AttackerDeclared);
    }

    [Fact]
    public async Task BotUsesBurnAndAbilitiesAcrossGames()
    {
        int spells = 0, activations = 0, targetedSpells = 0;
        for (ulong seed = 1; seed <= 8; seed++)
        {
            var (game, _, _) = BotGame(seed);
            await game.RunWithTimeout(20);
            spells += game.Log.Count(e => e is SpellCast c && game.State.GetCard(c.Card).Definition.Spell is not null);
            targetedSpells += game.Log.Count(e => e is SpellCast c && game.State.GetCard(c.Card).Name is "Spark" or "Surge");
            activations += game.Log.Count(e => e is AbilityActivated);
        }
        Assert.True(targetedSpells > 0, "bot never cast a targeted instant");
        Assert.True(activations > 0, "bot never used an activated ability");
    }

    [Fact]
    public async Task BotBeatsAPassiveOpponent()
    {
        var bot = new BotController(new PlayerId(0));
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 3 }, new[]
        {
            new PlayerSetup("Bot", bot, RichDeck()),
            new PlayerSetup("Passive", passive, RichDeck()),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        await game.RunWithTimeout(20);
        Assert.Equal(new PlayerId(0), game.State.Winner);
    }

    [Fact]
    public async Task BotChumpBlocksWhenTheAttackIsLethal()
    {
        var s = new Scenario();
        var bot = new BotController(Scenario.P1);
        // Rebuild the scenario's defender as a bot: same seat, rules lookup from this game.
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0, StartingLife = 3 }, new[]
        {
            new PlayerSetup("Attacker", s.Attacker, Decks.Of((GenericCards.Forest, 20))),
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        var giant = game.SetupPermanent(Scenario.P0, Scenario.Creature("Giant", 5, 5));
        var cub = game.SetupPermanent(Scenario.P1, Scenario.Creature("Cub", 1, 1));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }

        Assert.Contains(game.Log, e => e is BlockerDeclared b && b.Blocker == cub && b.Attacker == giant);
        Assert.Equal(3, game.State.GetPlayer(Scenario.P1).Life);
    }

    [Fact]
    public async Task BotDoesNotAttackIntoABadBlock()
    {
        var bot = new BotController(Scenario.P0);
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Forest, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        var cub = game.SetupPermanent(Scenario.P0, Scenario.Creature("Cub", 2, 2));
        game.SetupPermanent(Scenario.P1, Scenario.Creature("Wall", 3, 4));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }
        Assert.DoesNotContain(game.Log, e => e is AttackerDeclared a && a.Attacker == cub);
    }

    [Fact]
    public async Task BotAimsRemovalAtTheBiggestThreatItCanKill()
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Mountain, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        game.SetupPermanent(Scenario.P0, GenericCards.Mountain);
        game.SetupInHand(Scenario.P0, Spark);
        var small = game.SetupPermanent(Scenario.P1, Scenario.Creature("Cub", 1, 1));
        var flyer = game.SetupPermanent(Scenario.P1, Scenario.Creature("Drake", 3, 3, Keyword.Flying));
        game.SetupPermanent(Scenario.P1, Scenario.Creature("Giant", 6, 6));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 3 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }

        Assert.Equal(Zone.Graveyard, game.State.GetCard(flyer).Zone); // killable and the most valuable of those
        Assert.Equal(Zone.Battlefield, game.State.GetCard(small).Zone);
    }

    private static readonly CardDefinition Raise = new()
    {
        Name = "Raise", Types = CardType.Sorcery, ManaCost = ManaCost.Parse("{2}{R}{R}"),
        Spell = new SpellAbility
        {
            Targets = new[] { new TargetSpec(TargetKind.GraveyardCard, ControllerFilter.You, new ObjectFilter(CardType.Creature)) },
            Effects = new Effect[] { new PutOntoBattlefield(Subject.TargetAt(0)) },
        },
        Flashback = ManaCost.Parse("{0}"),
        FlashbackExtra = new ExtraCost(Sacrifice: new ObjectFilter(CardType.Creature), SacrificeCount: 3),
    };

    /// <summary>
    /// A bot with a reanimation spell and a creature card in its graveyard: it casts the spell from its hand (a spell that
    /// targets a graveyard card to return it is no combat trick), and from the graveyard by flashback, sacrificing three
    /// creatures, only when what returns is worth more than those three.
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task BotReanimatesWhenWorthIt(bool fromGraveyard, bool bigTarget)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Mountain, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        if (fromGraveyard) for (int i = 0; i < 3; i++) game.SetupPermanent(Scenario.P0, Scenario.Creature("Cub", 1, 1));
        else for (int i = 0; i < 4; i++) game.SetupPermanent(Scenario.P0, GenericCards.Mountain);
        var giant = game.SetupInHand(Scenario.P0, bigTarget ? Scenario.Creature("Giant", 9, 9) : Scenario.Creature("Pup", 1, 1));
        var raise = game.SetupInHand(Scenario.P0, Raise);
        var bots = game.State.GetPlayer(Scenario.P0);
        foreach (var id in fromGraveyard ? new[] { giant, raise } : new[] { giant })
        {
            bots.Hand.Remove(id);
            bots.Graveyard.Add(id);
            game.State.GetCard(id).Zone = Zone.Graveyard;
        }
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }

        Assert.Equal(bigTarget ? Zone.Battlefield : Zone.Graveyard, game.State.GetCard(giant).Zone);
        if (fromGraveyard) Assert.Equal(bigTarget ? Zone.Exile : Zone.Graveyard, game.State.GetCard(raise).Zone);
    }

    private static readonly CardDefinition Rummage = new()
    {
        Name = "Rummage", Types = CardType.Sorcery, ManaCost = ManaCost.Parse("{R}"),
        Spell = new SpellAbility { Effects = new Effect[] { new DrawCards(2, Subject.You), new Discard(2, Subject.You) } },
    };

    [Theory]
    [InlineData(0, 2, false, false)] // an empty hand: looting draws two and throws the same two away
    [InlineData(2, 2, false, true)]  // two small cards it can't cast for a long time: dead weight, rotated
    [InlineData(2, 9, false, false)] // two key cards it waits to cast: kept, so nothing to loot away
    [InlineData(2, 9, true, true)]   // the same in trouble: only what can be cast soon counts
    public async Task BotLootsOnlyWhenItThrowsAwayLessThanItDraws(int otherCards, int power, bool inTrouble, bool casts)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0, StartingHandSize = 0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Mountain, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        game.SetupPermanent(Scenario.P0, GenericCards.Mountain);
        if (inTrouble) game.SetupPermanent(Scenario.P1, Scenario.Creature("Behemoth", 25, 25));
        var rummage = game.SetupInHand(Scenario.P0, Rummage);
        // Cards it can't cast for many turns (nine mana with one land).
        for (int i = 0; i < otherCards; i++) game.SetupInHand(Scenario.P0, Scenario.Creature("Colossus", power, power) with { ManaCost = ManaCost.Parse("{9}") });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }

        Assert.Equal(casts ? Zone.Graveyard : Zone.Hand, game.State.GetCard(rummage).Zone);
    }

    private static readonly CardDefinition Naturalist = Scenario.Creature("Naturalist", 4, 4) with
    {
        ManaCost = ManaCost.Parse("{G}"),
        Abilities = new AbilityDefinition[]
        {
            new TriggeredAbility
            {
                Trigger = TriggerEvent.EntersBattlefield, Text = "When this creature enters, you may destroy target artifact.",
                Targets = new[] { new TargetSpec(TargetKind.Artifact) },
                Effects = new Effect[] { new MayDo("Destroy target artifact?", new Effect[] { new Destroy(Subject.TargetAt(0)) }) },
            },
        },
    };

    private static readonly CardDefinition Trinket = new() { Name = "Trinket", Types = CardType.Artifact, ManaCost = ManaCost.Parse("{2}") };

    /// <summary>A "you may destroy target artifact" goes at the opponent's artifact; with only its own to target, the bot declines.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OptionalRemovalSparesTheBotsOwnPermanents(bool opponentHasOne)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Forest, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        game.SetupPermanent(Scenario.P0, GenericCards.Forest);
        game.SetupInHand(Scenario.P0, Naturalist);
        var own = game.SetupPermanent(Scenario.P0, Trinket);
        CardId? theirs = opponentHasOne ? game.SetupPermanent(Scenario.P1, Trinket) : null;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }

        Assert.Contains(game.Log, e => e is AbilityTriggered);
        Assert.Equal(Zone.Battlefield, game.State.GetCard(own).Zone);
        if (theirs is { } t) Assert.Equal(Zone.Graveyard, game.State.GetCard(t).Zone);
    }

    private static readonly CardDefinition Blast = new()
    {
        Name = "Blast", Types = CardType.Sorcery, ManaCost = ManaCost.Parse("{X}{R}"),
        Spell = new SpellAbility { Targets = new[] { new TargetSpec(TargetKind.Creature) }, Effects = new Effect[] { new DealDamage(Quantity.X, Subject.TargetAt(0)) } },
    };

    /// <summary>An X damage spell is cast only with an X that kills something: never with X = 0, and at a creature that X kills.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task XDamageSpellsWaitForAnXThatKills(int mountains)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Mountain, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        for (int i = 0; i < mountains; i++) game.SetupPermanent(Scenario.P0, GenericCards.Mountain);
        var blast = game.SetupInHand(Scenario.P0, Blast);
        var bear = game.SetupPermanent(Scenario.P1, Scenario.Creature("Bear", 2, 2));
        var giant = game.SetupPermanent(Scenario.P1, Scenario.Creature("Giant", 3, 3, Keyword.Flying));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }

        if (mountains == 1)
        {
            Assert.Equal(Zone.Hand, game.State.GetCard(blast).Zone);
            Assert.Equal(Zone.Battlefield, game.State.GetCard(bear).Zone);
        }
        else Assert.Equal(Zone.Graveyard, game.State.GetCard(giant).Zone); // X = 3 kills the more valuable flier
    }

    private static readonly CardDefinition LifeTide = new()
    {
        Name = "Life Tide", Types = CardType.Sorcery, ManaCost = ManaCost.Parse("{2}{B}"), PayXLife = true,
        Spell = new SpellAbility
        {
            Effects = new Effect[] { new PumpUntilEndOfTurn(new Quantity(0, QuantityKind.X, Multiplier: -1), new Quantity(0, QuantityKind.X, Multiplier: -1), Subject.Each(new ObjectFilter(CardType.Creature, Controller: ControllerFilter.Any))) },
        },
    };

    /// <summary>
    /// "Pay X life, all creatures get -X/-X": cast only for a lopsided sweep, with the smallest X that kills the opponent's
    /// creatures and spares the bot's own; never with life it can't spare.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PayXLifeSweepersAreCastOnlyWhenTheyFavorTheBot(bool opponentHasCreatures)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0, StartingLife = 40 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Forest, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        for (int i = 0; i < 3; i++) game.SetupPermanent(Scenario.P0, GenericCards.Swamp);
        var tide = game.SetupInHand(Scenario.P0, LifeTide);
        var ours = game.SetupPermanent(Scenario.P0, Scenario.Creature("Colossus", 6, 7));
        var theirs = opponentHasCreatures
            ? new[] { game.SetupPermanent(Scenario.P1, Scenario.Creature("Bear", 2, 2)), game.SetupPermanent(Scenario.P1, Scenario.Creature("Giant", 4, 4, Keyword.Flying)) }
            : Array.Empty<CardId>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }

        Assert.Equal(Zone.Battlefield, game.State.GetCard(ours).Zone);
        if (opponentHasCreatures)
        {
            Assert.All(theirs, c => Assert.Equal(Zone.Graveyard, game.State.GetCard(c).Zone));
            Assert.Equal(36, game.State.GetPlayer(Scenario.P0).Life); // X = 4, the least that kills both
        }
        else
        {
            Assert.Equal(Zone.Hand, game.State.GetCard(tide).Zone);
            Assert.Equal(40, game.State.GetPlayer(Scenario.P0).Life);
        }
    }

    private static readonly CardDefinition Tinkerer = Scenario.Creature("Tinkerer", 1, 4) with
    {
        Abilities = new AbilityDefinition[]
        {
            new ActivatedAbility
            {
                Cost = new AbilityCost(ManaCost.Parse("{1}")) { Extra = new ExtraCost(Sacrifice: new ObjectFilter(CardType.Artifact), SacrificeCount: 2) },
                Text = "{1}, Sacrifice two artifacts: Draw a card.", Effects = new Effect[] { new DrawCards(1, Subject.You) },
            },
        },
    };

    /// <summary>The bot draws with "sacrifice two artifacts" only when it has no spells left, giving up its cheapest artifacts.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SacrificesCheapArtifactsToDrawOnlyWhenOutOfSpells(bool spellInHand)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Forest, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        var thopter = Scenario.Creature("Thopter", 1, 1, Keyword.Flying) with { Types = CardType.Artifact | CardType.Creature, IsToken = true };
        var golem = Scenario.Creature("Golem", 4, 4) with { Types = CardType.Artifact | CardType.Creature };
        game.SetupPermanent(Scenario.P0, Tinkerer);
        var tokens = new[] { game.SetupPermanent(Scenario.P0, thopter), game.SetupPermanent(Scenario.P0, thopter) };
        var big = game.SetupPermanent(Scenario.P0, golem);
        for (int i = 0; i < 3; i++) game.SetupPermanent(Scenario.P0, GenericCards.Forest);
        if (spellInHand) game.SetupInHand(Scenario.P0, GenericCards.GreatWurm);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }

        Assert.Equal(Zone.Battlefield, game.State.GetCard(big).Zone);
        Assert.Equal(spellInHand, tokens.All(t => game.State.Cards.ContainsKey(t) && game.State.GetCard(t).Zone == Zone.Battlefield));
    }

    [Fact]
    public async Task BotOnlyAsksAboutCardsItCanSee()
    {
        var (game, a, _) = BotGame(4);
        var asked = new List<CardId>();
        a.UseCardRules(id =>
        {
            var card = game.State.GetCard(id);
            Assert.False(card.Zone == Zone.Library, "bot looked at a library card");
            Assert.False(card.Zone == Zone.Hand && card.Owner != new PlayerId(0), "bot looked at the opponent's hand");
            asked.Add(id);
            return card.Definition;
        });
        await game.RunWithTimeout(20);
        Assert.NotEmpty(asked);
    }
}

internal static class BotTestsDecks
{
    public static IReadOnlyList<CardDefinition> Rich() => BotTests.RichDeckCards();
}

public class BotStrengthTests
{
    [Fact]
    public async Task BotBeatsTheGreedyTestPlayerMostOfTheTime()
    {
        int botWins = 0, games = 20;
        for (ulong seed = 1; seed <= (ulong)games; seed++)
        {
            // Alternate seats so the starting player advantage evens out.
            bool botFirst = seed % 2 == 0;
            var bot = new BotController(new PlayerId(botFirst ? 0 : 1));
            var greedy = new TestController();
            var deck = BotTestsDecks.Rich();
            var seats = botFirst
                ? new[] { new PlayerSetup("Bot", bot, deck), new PlayerSetup("Greedy", greedy, deck) }
                : new[] { new PlayerSetup("Greedy", greedy, deck), new PlayerSetup("Bot", bot, deck) };
            var game = new Game(new GameConfig { Seed = seed }, seats);
            bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
            await game.RunWithTimeout(20);
            if (game.State.Winner == new PlayerId(botFirst ? 0 : 1)) botWins++;
        }
        Console.WriteLine($"bot won {botWins}/{games}");
        Assert.True(botWins >= games * 0.7, $"bot won only {botWins}/{games}");
    }
}

public class BotDefenseTests
{
    private static async Task<Game> RunBotTurn(params CardDefinition[] botCreatures)
    {
        var bot = new BotController(Scenario.P0);
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Forest, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        foreach (var c in botCreatures) game.SetupPermanent(Scenario.P0, c);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }
        return game;
    }

    [Fact]
    public async Task ZeroPowerCreaturesNeverAttack()
    {
        var game = await RunBotTurn(Scenario.Creature("Wall", 0, 8));
        Assert.DoesNotContain(game.Log, e => e is AttackerDeclared);
    }

    [Fact]
    public async Task WallLikeCreaturesStayHomeButAttackersGo()
    {
        var game = await RunBotTurn(Scenario.Creature("Turtle", 1, 6), Scenario.Creature("Raider", 3, 2));
        var attackers = game.Log.OfType<AttackerDeclared>().Select(a => game.State.GetCard(a.Attacker).Name).ToList();
        Assert.Equal(new[] { "Raider" }, attackers);
    }
}

public class BotMultiplayerTests
{
    private static Game ThreePlayers(BotController bot, out PlayerId weak, out PlayerId strong)
    {
        weak = new PlayerId(1);
        strong = new PlayerId(2);
        TestController Passive() => new() { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0, StartingLife = 40 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Forest, 30))),
            new PlayerSetup("Weak", Passive(), Decks.Of((GenericCards.Forest, 30))),
            new PlayerSetup("Strong", Passive(), Decks.Of((GenericCards.Forest, 30))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        return game;
    }

    private static async Task RunTurn(Game game)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task AttacksTheBiggestThreatInsteadOfTheWeakestPlayer()
    {
        var bot = new BotController(Scenario.P0);
        var game = ThreePlayers(bot, out var weak, out var strong);
        game.SetupPermanent(Scenario.P0, Scenario.Creature("Drake", 3, 3, Keyword.Flying));
        // The strong player has a big ground board (no flyers, so the drake attacks safely); the weak one has nothing.
        for (int i = 0; i < 3; i++) game.SetupPermanent(strong, Scenario.Creature("Giant", 5, 5));
        game.State.GetPlayer(weak).Life = 12;
        await RunTurn(game);

        var attack = Assert.Single(game.Log.OfType<AttackerDeclared>());
        Assert.Equal(strong, attack.Defender);
    }

    [Fact]
    public async Task StillFinishesOffAPlayerItCanKill()
    {
        var bot = new BotController(Scenario.P0);
        var game = ThreePlayers(bot, out var weak, out var strong);
        game.SetupPermanent(Scenario.P0, Scenario.Creature("Drake", 3, 3, Keyword.Flying));
        for (int i = 0; i < 3; i++) game.SetupPermanent(strong, Scenario.Creature("Giant", 5, 5));
        game.State.GetPlayer(weak).Life = 3;
        await RunTurn(game);

        Assert.Equal(weak, Assert.Single(game.Log.OfType<AttackerDeclared>()).Defender);
        Assert.True(game.State.GetPlayer(weak).HasLost);
    }

    [Fact]
    public async Task KeepsABlockerHomeWhenSomeoneCouldHitHard()
    {
        var bot = new BotController(Scenario.P0);
        var game = ThreePlayers(bot, out _, out var strong);
        var drake = game.SetupPermanent(Scenario.P0, Scenario.Creature("Drake", 3, 3, Keyword.Flying));
        var guard = game.SetupPermanent(Scenario.P0, Scenario.Creature("Guard", 3, 4, Keyword.Flying));
        // Five 3/2 attackers threaten 15 damage; the 3/4 guard blocks them well, so it stays home.
        for (int i = 0; i < 5; i++) game.SetupPermanent(strong, Scenario.Creature("Raider", 3, 2));
        await RunTurn(game);

        var attackers = game.Log.OfType<AttackerDeclared>().Select(a => a.Attacker).ToList();
        Assert.DoesNotContain(guard, attackers);
        Assert.Contains(drake, attackers);
    }

    [Fact]
    public void AurasAreJudgedByEverythingTheyDoToTheEnchantedCreature()
    {
        CardDefinition Aura(params AbilityDefinition[] abilities) => new()
        {
            Name = "Test Aura", Types = CardType.Enchantment, Subtypes = new[] { "Aura" },
            EnchantTarget = new TargetSpec(TargetKind.Creature), Abilities = abilities,
        };
        var enchanted = new AffectedFilter(AffectedScope.Enchanted);
        // Loses its abilities and doesn't untap, with no change to power and toughness: meant for an opponent's creature.
        Assert.True(Evaluation.AuraIsHarmful(Aura(new StaticAbility(enchanted, Keywords: new[] { Keyword.DoesntUntap }) { LosesAllAbilities = true })));
        // Tapped and stripped of counters as the Aura enters.
        Assert.True(Evaluation.AuraIsHarmful(Aura(new TriggeredAbility { Trigger = TriggerEvent.EntersBattlefield,
            Effects = new Effect[] { new TapIt(Subject.Attached), new RemoveAllCounters(Subject.Attached) } })));
        Assert.True(Evaluation.AuraIsHarmful(Aura(new StaticAbility(enchanted, -2, -2))));
        Assert.True(Evaluation.AuraIsHarmful(Aura(new StaticAbility(enchanted, Keywords: new[] { Keyword.CantAttack, Keyword.CantBlock }))));
        // Bonuses, even with a drawback, are for the caster's own creature.
        Assert.False(Evaluation.AuraIsHarmful(Aura(new StaticAbility(enchanted, 2, 2))));
        Assert.False(Evaluation.AuraIsHarmful(Aura(new StaticAbility(enchanted, 3, 0, new[] { Keyword.CantBlock }))));
    }
}

public class BotSpellJudgmentTests
{
    private static readonly CardDefinition Wither = new()
    {
        Name = "Withering Hex", Types = CardType.Instant, ManaCost = ManaCost.Parse("{B}"),
        Spell = new SpellAbility { Targets = new[] { new TargetSpec(TargetKind.Creature) }, Effects = new Effect[] { new PumpUntilEndOfTurn(-2, -2, Subject.TargetAt(0)) } },
    };

    private static (Game Game, BotController Bot) BotDefending(TestController attacker, IReadOnlyList<CardDefinition>? attackerDeck = null)
    {
        var bot = new BotController(Scenario.P1) { AlwaysKeep = true };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Opponent", attacker, attackerDeck ?? Decks.Of((GenericCards.Forest, 20))),
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        return (game, bot);
    }

    private static async Task RunTurns(Game game, int untilTurn)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan t && t.TurnNumber == untilTurn) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }
    }

    /// <summary>A "gets -2/-2" spell outside combat goes only at a creature it kills; one it can't kill is left alone.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ShrinkSpellsAreCastOnlyToKill(int toughness)
    {
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var (game, _) = BotDefending(passive);
        game.SetupPermanent(Scenario.P1, GenericCards.Swamp);
        var wither = game.SetupInHand(Scenario.P1, Wither);
        var bird = game.SetupPermanent(Scenario.P0, Scenario.Creature("Bird", 1, toughness, Keyword.Flying));
        await RunTurns(game, 2);

        Assert.Equal(toughness <= 2 ? Zone.Graveyard : Zone.Battlefield, game.State.GetCard(bird).Zone);
        Assert.Equal(toughness <= 2 ? Zone.Graveyard : Zone.Hand, game.State.GetCard(wither).Zone);
    }

    /// <summary>In combat, a "gets -2/-2" makes an attacker small enough for the bot's blocker to kill.</summary>
    [Fact]
    public async Task ShrinkSpellsWinABlock()
    {
        var attacker = new TestController { Act = (_, _) => PassPriority.Instance };
        var (game, _) = BotDefending(attacker);
        game.SetupPermanent(Scenario.P1, GenericCards.Swamp);
        var wither = game.SetupInHand(Scenario.P1, Wither);
        var ogre = game.SetupPermanent(Scenario.P0, Scenario.Creature("Ogre", 4, 4));
        var guard = game.SetupPermanent(Scenario.P1, Scenario.Creature("Guard", 2, 5));
        await RunTurns(game, 2);

        Assert.Contains(game.Log, e => e is BlockerDeclared b && b.Blocker == guard && b.Attacker == ogre);
        Assert.Equal(Zone.Graveyard, game.State.GetCard(wither).Zone);
        Assert.Equal(Zone.Graveyard, game.State.GetCard(ogre).Zone);
        Assert.Equal(Zone.Battlefield, game.State.GetCard(guard).Zone);
    }

    private static readonly CardDefinition LastStand = new()
    {
        Name = "Oath of Refusal", Types = CardType.Instant, ManaCost = ManaCost.Parse("{U}"),
        AdditionalCostOptions = new[]
        {
            new CostOption(null, new ExtraCost(Sacrifice: new ObjectFilter(CardType.Creature, Supertype: Supertype.Legendary))),
            new CostOption(ManaCost.Parse("{2}"), null),
        },
        Spell = new SpellAbility { Targets = new[] { new TargetSpec(TargetKind.Spell) }, Effects = new Effect[] { new CounterSpell(Subject.TargetAt(0)) } },
    };

    private static readonly CardDefinition Zap = new()
    {
        Name = "Ember Jolt", Types = CardType.Instant, ManaCost = ManaCost.Parse("{R}"),
        Spell = new SpellAbility { Targets = new[] { new TargetSpec(TargetKind.Creature) }, Effects = new Effect[] { new DealDamage(3, Subject.TargetAt(0)) } },
    };

    /// <summary>
    /// "Sacrifice a legendary creature or pay {2}": with the mana the bot counters the removal aimed at its legend; without
    /// it, sacrificing that legend to save it is pointless, so the bot lets the removal resolve.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task CounterspellsDoNotSacrificeWhatTheySave(int islands)
    {
        var caster = new TestController
        {
            Act = (view, legal) => view.Stack.Count == 0 && legal.OfType<CastSpell>().FirstOrDefault() is { } cast ? cast : PassPriority.Instance,
            Attack = (_, _, _) => Array.Empty<AttackDeclaration>(),
        };
        var (game, _) = BotDefending(caster);
        game.SetupPermanent(Scenario.P0, GenericCards.Mountain);
        var zap = game.SetupInHand(Scenario.P0, Zap);
        for (int i = 0; i < islands; i++) game.SetupPermanent(Scenario.P1, GenericCards.Island);
        var stand = game.SetupInHand(Scenario.P1, LastStand);
        var hero = game.SetupPermanent(Scenario.P1, Scenario.Creature("Hero", 3, 3) with { Supertypes = Supertype.Legendary });
        await RunTurns(game, 2);

        Assert.Equal(Zone.Graveyard, game.State.GetCard(zap).Zone);
        Assert.Equal(islands >= 3 ? Zone.Battlefield : Zone.Graveyard, game.State.GetCard(hero).Zone);
        Assert.Equal(islands >= 3 ? Zone.Graveyard : Zone.Hand, game.State.GetCard(stand).Zone);
    }

    private static readonly CardDefinition Trader = Scenario.Creature("Tide Bargainer", 2, 2) with
    {
        ManaCost = ManaCost.Parse("{G}"),
        Abilities = new AbilityDefinition[]
        {
            new TriggeredAbility
            {
                Trigger = TriggerEvent.EntersBattlefield, Text = "When this creature enters, you may sacrifice another artifact. If you do, surveil 2.",
                Effects = new Effect[] { new MayPay("Sacrifice another artifact to surveil 2?", null, new ExtraCost(Sacrifice: new ObjectFilter(CardType.Artifact, Other: true)), new Effect[] { new Surveil(2) }) },
            },
        },
    };

    /// <summary>Sacrificing a permanent just to surveil is done only with no spells left in hand.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SacrificesToSurveilOnlyWhenOutOfSpells(bool spellInHand)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Forest, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        game.SetupPermanent(Scenario.P0, GenericCards.Forest);
        game.SetupInHand(Scenario.P0, Trader);
        var trinket = game.SetupPermanent(Scenario.P0, new CardDefinition { Name = "Trinket", Types = CardType.Artifact, ManaCost = ManaCost.Parse("{1}") });
        if (spellInHand) game.SetupInHand(Scenario.P0, GenericCards.GreatWurm);
        await RunTurns(game, 2);

        Assert.Contains(game.Log, e => e is AbilityTriggered);
        Assert.Equal(spellInHand ? Zone.Battlefield : Zone.Graveyard, game.State.GetCard(trinket).Zone);
    }
}
