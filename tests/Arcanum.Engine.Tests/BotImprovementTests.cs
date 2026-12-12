// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots;
using Arcanum.Bots.Simulation;
using Arcanum.Cards;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine.Tests;

/// <summary>The newer parts of the bot's play (<see cref="Improvements"/>), each against the play without it.</summary>
public class BotImprovementTests
{
    private static readonly CardDefinition Imp = Scenario.Creature("Ember Imp", 1, 1) with { Subtypes = new[] { "Goblin" } };

    /// <summary>"{T}: Create a 1/1 Goblin token": a creature worth more for its ability than for its attack.</summary>
    private static readonly CardDefinition WarrenChief = Scenario.Creature("Warren Chief", 3, 3) with
    {
        Abilities = new AbilityDefinition[]
        {
            new ActivatedAbility { Cost = AbilityCost.TapOnly, Text = "{T}: Create a 1/1 Goblin token.", Effects = new Effect[] { new CreateTokens(Imp with { IsToken = true }, 1, Subject.You) } },
        },
    };

    /// <summary>
    /// With the improvement the creature stays home and makes its token after combat; without it, it attacks and its ability
    /// goes unused that turn.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACreatureWithATokenAbilityStaysHomeToUseIt(bool improved)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true, Improve = improved ? Improvements.All : Improvements.None };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Mountain, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        game.SetupPermanent(Scenario.P0, WarrenChief);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }

        int tokens = game.State.Battlefield.Select(game.State.GetCard).Count(c => c.Definition.IsToken && c.Controller == Scenario.P0);
        if (improved)
        {
            Assert.Equal(20, game.State.GetPlayer(Scenario.P1).Life);
            Assert.Equal(1, tokens);
        }
        else
        {
            Assert.Equal(17, game.State.GetPlayer(Scenario.P1).Life);
            Assert.Equal(0, tokens);
        }
    }

    /// <summary>The search's first answer aims the action at the target it was given, when the game offers that target.</summary>
    [Fact]
    public async Task TheFirstAnswerAimsAtItsTarget()
    {
        var source = new CardId(5);
        var wanted = Target.Of(new CardId(7));
        var other = Target.Of(new CardId(8));
        var fallback = new TestController { Targets = (_, r) => new[] { other } };
        var answer = FirstAnswer.Action(PassPriority.Instance, source, wanted, fallback);
        var request = new TargetRequest(source, "Shock", new[] { new TargetSpec(TargetKind.Creature) }, new IReadOnlyList<Target>[] { new[] { other, wanted } }, false);
        var game = new Game(new GameConfig { Seed = 1 }, new[]
        {
            new PlayerSetup("A", fallback, Decks.Of((GenericCards.Forest, 20))),
            new PlayerSetup("B", fallback, Decks.Of((GenericCards.Forest, 20))),
        });
        var view = game.ViewFor(Scenario.P0);
        Assert.Equal(new[] { wanted }, await answer.ChooseTargetsAsync(view, request));
        // Only once: a later request is the other controller's.
        Assert.Equal(new[] { other }, await answer.ChooseTargetsAsync(view, request));
    }

    private static readonly CardDefinition Bear = Scenario.Creature("Moss Bear", 2, 2);

    /// <summary>
    /// At 2 life against a 2/2, attacking with our only 2/2 leaves nothing to block the swing back: with the improvement the
    /// bot keeps it home; without it, it attacks (the trade looks fair).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task KeepsABlockerHomeWhenTheSwingBackWouldKill(bool improved)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true, Improve = improved ? Improvements.All : Improvements.None };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Mountain, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        game.SetupPermanent(Scenario.P0, Bear);
        game.SetupPermanent(Scenario.P1, Bear);
        game.State.GetPlayer(Scenario.P0).Life = 2;
        bool attacked = false;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e =>
        {
            if (e is Events.AttackerDeclared) attacked = true;
            if (e is Events.TurnBegan { TurnNumber: 2 }) cts.Cancel();
        };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }

        Assert.Equal(!improved, attacked);
    }

    /// <summary>A land that, as it enters, returns a land its controller controls to the hand (here, itself).</summary>
    private static readonly CardDefinition BounceLand = GenericCards.Mountain with
    {
        Name = "Returning Shoal",
        Abilities = new AbilityDefinition[]
        {
            new TriggeredAbility { Trigger = TriggerEvent.EntersBattlefield, Text = "When this land enters, return a land you control to its owner's hand.", Effects = new Effect[] { new ReturnToHand(Subject.Self) } },
        },
    };

    /// <summary>
    /// With only lands that bounce a land in the deck and none on the battlefield, the improved bot doesn't play one (it would
    /// only return itself); without the improvement it plays it and the land comes back to the hand.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DoesntPlayABounceLandAsItsOnlyLand(bool improved)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true, Improve = improved ? Improvements.All : Improvements.None };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((BounceLand, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        bool played = false;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e =>
        {
            if (e is Events.LandPlayed) played = true;
            if (e is Events.TurnBegan { TurnNumber: 2 }) cts.Cancel();
        };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }

        Assert.Equal(!improved, played);
    }

    private static (Game Game, BotController Bot) Table(bool improved)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true, Improve = improved ? Improvements.All : Improvements.None };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Mountain, 20))),
            new PlayerSetup("Other", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        return (game, bot);
    }

    /// <summary>"Choose any number" at each upkeep, every mode paid for with life.</summary>
    private static readonly CardDefinition Bazaar = new()
    {
        Name = "Shady Bazaar", Types = CardType.Enchantment, ManaCost = ManaCost.Parse("{2}{B}"),
        Abilities = new AbilityDefinition[]
        {
            new TriggeredAbility
            {
                Trigger = TriggerEvent.YourUpkeep, Text = "At the beginning of your upkeep, choose any number.",
                Modes = new[]
                {
                    new Mode("Draw two cards. You lose 3 life.", Array.Empty<TargetSpec>(), new Effect[] { new DrawCards(2, Subject.You), new LoseLife(new Quantity(3), Subject.You) }),
                    new Mode("Create two 3/3 tokens. You lose 3 life.", Array.Empty<TargetSpec>(), new Effect[] { new CreateTokens(Bear with { IsToken = true }, 2, Subject.You), new LoseLife(new Quantity(3), Subject.You) }),
                },
            },
        },
    };

    /// <summary>
    /// Two of the triggers are put on the stack together at 12 life: with the improvement the second one's modes count the
    /// life the first one's will cost and the bot stops at a safe total; without it both take every mode (12 life: dead).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ModesPaidWithLifeCountWhatIsAlreadyOwed(bool improved)
    {
        var (game, bot) = Table(improved);
        var source = game.SetupPermanent(Scenario.P0, Bazaar);
        game.State.GetPlayer(Scenario.P0).Life = 12;
        var request = new ModeRequest(source, "Choose any number.", new[] { "Draw", "Tokens" }, new[] { 0, 1 }, 0, 2, false);
        var first = await bot.ChooseModesAsync(game.ViewFor(Scenario.P0), request);
        var second = await bot.ChooseModesAsync(game.ViewFor(Scenario.P0), request);
        int lost = 3 * (first!.Count + second!.Count);
        if (improved) Assert.True(12 - lost >= 5, $"loses {lost}");
        else Assert.True(lost >= 12, $"loses {lost}");
    }

    private static readonly CardDefinition Wyrm = Scenario.Creature("Storm Wyrm", 4, 4, Keyword.Flying) with { Subtypes = new[] { "Dragon" } };

    /// <summary>"Whenever a Dragon you control becomes the target of a spell or ability an opponent controls, deal 3 damage to that player."</summary>
    private static readonly CardDefinition Warden = Scenario.Creature("Wyrm Warden", 2, 2) with
    {
        Abilities = new AbilityDefinition[]
        {
            new TriggeredAbility
            {
                Trigger = TriggerEvent.PermanentBecomesTargetOfOpponent, Filter = new ObjectFilter(CardType.Creature, Subtype: "Dragon"),
                Text = "Whenever a Dragon you control becomes the target of a spell or ability an opponent controls, this creature deals 3 damage to that player.",
                Effects = new Effect[] { new DealDamage(3, Subject.TriggeredPlayer) },
            },
        },
    };

    private static readonly CardDefinition Spark = new()
    {
        Name = "Spark", ManaCost = ManaCost.Parse("{R}"), Types = CardType.Instant,
        Spell = new SpellAbility { Targets = new[] { new TargetSpec(TargetKind.Creature) }, Effects = new Effect[] { new DealDamage(4, Subject.TargetAt(0)) } },
    };

    /// <summary>
    /// At 4 life, aiming at a Dragon whose controller deals 3 to whoever targets it would leave the bot at 1: with the
    /// improvement it calls the spell off; without it it aims at the Dragon.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DoesntTargetWhatWouldPunishItTooHard(bool improved)
    {
        var (game, bot) = Table(improved);
        var dragon = game.SetupPermanent(Scenario.P1, Wyrm);
        game.SetupPermanent(Scenario.P1, Warden);
        var spark = game.SetupInHand(Scenario.P0, Spark);
        game.State.GetPlayer(Scenario.P0).Life = 4;
        var request = new TargetRequest(spark, "Spark", new[] { new TargetSpec(TargetKind.Creature) }, new IReadOnlyList<Target>[] { new[] { Target.Of(dragon) } }, true);
        var chosen = await bot.ChooseTargetsAsync(game.ViewFor(Scenario.P0), request);
        if (improved) Assert.Null(chosen);
        else Assert.Equal(new[] { Target.Of(dragon) }, chosen);
    }
}
