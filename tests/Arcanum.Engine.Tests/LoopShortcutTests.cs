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
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>A loop a player can keep going is repeated as many times as they say, unless somebody responds (rule 732.2).</summary>
public class LoopShortcutTests
{
    private static ActivatedAbility Free(string text, params Effect[] effects) => new()
    {
        Cost = new AbilityCost(ManaCost.Parse("{0}")), Text = text, Effects = effects,
    };

    private static CardDefinition Engine(params AbilityDefinition[] abilities) => new() { Name = "Tireless Engine", Types = CardType.Artifact, Abilities = abilities };

    private static CardDefinition Drainer => Engine(Free("{0}: Each opponent loses 1 life.", new LoseLife(1, Subject.EachOpponent)));

    /// <summary>Player 0 does this until the loop is offered, then repeats it <paramref name="times"/> times and passes.</summary>
    private static (Scenario Scenario, List<RepeatLoop> Offers) Playing(int times, params CardDefinition[] permanents)
    {
        var s = new Scenario();
        var offers = new List<RepeatLoop>();
        bool done = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Number = (_, request) => request.CanCancel ? times : request.Max;
        s.Defender.Act = (_, _) => PassPriority.Instance;
        s.Defender.YesNo = (_, _) => false;
        s.Attacker.Act = (view, legal) =>
        {
            if (done || view.ActivePlayer != P0 || view.Step != Step.PrecombatMain) return PassPriority.Instance;
            if (legal.OfType<RepeatLoop>().FirstOrDefault() is { } loop)
            {
                offers.Add(loop);
                done = true;
                return loop;
            }
            return view.Stack.Count > 0 ? PassPriority.Instance : legal.OfType<ActivateAbility>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        };
        foreach (var permanent in permanents) s.Add(P0, permanent);
        return (s, offers);
    }

    [Fact]
    public async Task ALoopIsRepeatedAsManyTimesAsItsPlayerSays()
    {
        var (s, offers) = Playing(12, Drainer);
        await s.RunUntilTurn();
        Assert.Single(offers);
        Assert.Equal(20 - 2 - 12, s.Game.State.GetPlayer(P1).Life); // gone through twice by hand, then the shortcut
        Assert.Contains(s.Game.Log, e => e is LoopProposed { Times: 12 } p && p.Player == P0);
        Assert.Contains(s.Game.Log, e => e is LoopEnded { Times: 12 });
        Assert.Equal(14, s.Game.Log.Count(e => e is AbilityResolved)); // each one really happened
    }

    [Fact]
    public async Task ItsPlayerIsToldHowManyTimesWinTheGame()
    {
        var (s, _) = Playing(0, Drainer);
        int? suggested = null;
        s.Attacker.Number = (_, request) => (suggested = request.Suggested) ?? 1;
        await s.RunUntilTurn();
        Assert.Equal(18, suggested);
        Assert.Equal(P0, s.Game.State.Winner);
    }

    [Fact]
    public async Task AnAbilityOfEachNewObjectContinuesTheLoop()
    {
        // Each token makes the next one, sacrificing itself: the source and the cost are a new object each time.
        var token = Creature("Seedling", 1, 1) with { IsToken = true };
        CardDefinition grown = token;
        for (int i = 0; i < 60; i++)
            grown = token with
            {
                Abilities = new AbilityDefinition[]
                {
                    new ActivatedAbility { Cost = new AbilityCost(ManaCost.Parse("{0}"), SacrificeSelf: true), Text = "Sacrifice this: Create a Seedling. You gain 1 life.",
                        Effects = new Effect[] { new CreateTokens(grown, 1, Subject.You), new GainLife(1, Subject.You) } },
                },
            };
        var (s, offers) = Playing(30, grown);
        await s.RunUntilTurn();
        Assert.Single(offers);
        Assert.Equal(20 + 2 + 30, s.Game.State.GetPlayer(P0).Life);
        Assert.Single(s.Game.State.PermanentsControlledBy(P0));
    }

    [Fact]
    public async Task ARoundOfSeveralActionsIsRepeatedWhole()
    {
        // Mana from one ability pays for the other, which untaps the first.
        var (s, offers) = Playing(0);
        var battery = new CardDefinition { Name = "Humming Battery", Types = CardType.Artifact, Abilities = new AbilityDefinition[]
        {
            new ActivatedAbility { Cost = new AbilityCost(ManaCost.Parse("{0}"), Tap: true), Text = "{T}: You gain 2 life.", Effects = new Effect[] { new GainLife(2, Subject.You) } },
        } };
        var id = s.Add(P0, battery);
        s.Add(P0, Engine(new ActivatedAbility { Cost = new AbilityCost(ManaCost.Parse("{0}")), Text = "{0}: Untap target artifact.",
            Targets = new[] { new TargetSpec(TargetKind.Artifact) }, Effects = new Effect[] { new UntapIt(Subject.TargetAt(0)) } }));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(id) };
        bool done = false;
        s.Attacker.Number = (_, _) => 25;
        s.Attacker.Act = (view, legal) =>
        {
            if (done || view.ActivePlayer != P0 || view.Step != Step.PrecombatMain || view.Stack.Count > 0) return PassPriority.Instance;
            if (legal.OfType<RepeatLoop>().FirstOrDefault() is { } loop) { done = true; offers.Add(loop); return loop; }
            bool tapped = view.FindCard(id)!.Tapped;
            return legal.OfType<ActivateAbility>().First(a => a.Source == id != tapped);
        };
        await s.RunUntilTurn();
        Assert.Single(offers);
        Assert.Equal(20 + 4 + 50, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ALoopThatUsesSomethingUpIsntOffered()
    {
        var (s, offers) = Playing(5, Engine(new ActivatedAbility { Cost = new AbilityCost(ManaCost.Parse("{0}")) { Extra = new ExtraCost(PayLife: 1) }, Text = "Pay 1 life: Each opponent loses 1 life.",
            Effects = new Effect[] { new LoseLife(1, Subject.EachOpponent) } }));
        int left = 6;
        var act = s.Attacker.Act;
        s.Attacker.Act = (view, legal) => view.Stack.Count == 0 && view.Step == Step.PrecombatMain && left-- <= 0 ? PassPriority.Instance : act(view, legal);
        await s.RunUntilTurn();
        Assert.Empty(offers);
        Assert.Equal(14, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AYouMayThatKeepsTriggeringIsRepeatedToo()
    {
        var s = new Scenario();
        int asked = 0, offered = 0;
        bool stop = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.YesNo = (_, _) => { asked++; return !stop; };
        s.Attacker.Number = (_, _) => 100;
        s.Defender.YesNo = (_, _) => false;
        s.Defender.Act = (_, _) => PassPriority.Instance;
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<RepeatLoop>().FirstOrDefault() is { } loop && offered++ == 0) { Assert.True(loop.Passing); stop = true; return loop; }
            return legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        };
        s.Lands(P0, 1);
        s.Add(P0, new CardDefinition { Name = "Choice", Types = CardType.Enchantment, Abilities = new AbilityDefinition[]
        {
            new TriggeredAbility { Trigger = TriggerEvent.YouGainLife, Text = "Choice", Effects = new Effect[] { new MayDo("Gain 1 life?", new Effect[] { new GainLife(1, Subject.You) }) } },
        } });
        s.InHand(P0, new CardDefinition { Name = "Mend", ManaCost = ManaCost.Parse("{R}"), Types = CardType.Sorcery, Spell = new SpellAbility { Effects = new Effect[] { new GainLife(1, Subject.You) } } });
        await s.RunUntilTurn();
        Assert.True(offered > 0);
        Assert.Equal(20 + asked - 1 + 1 + 100, s.Game.State.GetPlayer(P0).Life);
    }

    /// <summary>The defender holds an instant that destroys an artifact, and wants to respond after some rounds.</summary>
    private static async Task<(Scenario Scenario, int Asked)> Responding(int after, bool uses)
    {
        var (s, _) = Playing(10, Drainer);
        s.Lands(P1, 1);
        s.InHand(P1, new CardDefinition { Name = "Break", ManaCost = ManaCost.Parse("{R}"), Types = CardType.Instant, Spell = new SpellAbility
        {
            Targets = new[] { new TargetSpec(TargetKind.Artifact) }, Effects = new Effect[] { new Destroy(Subject.TargetAt(0)) },
        } });
        bool responding = false;
        int asked = 0;
        s.Defender.YesNo = (_, _) => responding = true;
        s.Defender.Number = (_, request) => { Assert.Equal(9, request.Max); return after; };
        s.Defender.Act = (_, legal) =>
        {
            if (!responding) return PassPriority.Instance;
            asked++;
            return uses ? legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance : PassPriority.Instance;
        };
        await s.RunUntilTurn();
        return (s, asked);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public async Task AnotherPlayerCanRespondInTheRoundTheyName(int after)
    {
        var (s, _) = await Responding(after, uses: true);
        Assert.Contains(s.Game.Log, e => e is LoopAnswered a && a.After == after && a.Player == P1);
        Assert.Contains(s.Game.Log, e => e is LoopEnded l && l.Times == after);
        // Two rounds by hand, the ones let happen, and the one responded to (its ability is already on the stack and still resolves).
        Assert.Equal(20 - 2 - after - 1, s.Game.State.GetPlayer(P1).Life);
        Assert.DoesNotContain(s.Game.State.PermanentsControlledBy(P0), c => c.Name == "Tireless Engine");
    }

    [Fact]
    public async Task TheLoopGoesOnWhenThePlayerWhoWantedToRespondOnlyPasses()
    {
        var (s, _) = await Responding(3, uses: false);
        Assert.Contains(s.Game.Log, e => e is LoopEnded { Times: 10 });
        Assert.DoesNotContain(s.Game.Log, e => e is LoopAnswered);
        Assert.Equal(20 - 2 - 10, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task TheComputerGoesInfiniteAndWins()
    {
        var bot = new BotController(P0) { AlwaysKeep = true };
        var other = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>(), YesNo = (_, _) => false };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Mountain, 20))), new PlayerSetup("Other", other, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        game.SetupPermanent(P0, Drainer);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await game.RunAsync(cts.Token);
        Assert.Equal(P0, game.State.Winner);
        Assert.Equal(1, game.State.TurnNumber);
        Assert.Contains(game.Log, e => e is LoopProposed { Times: 18 });
    }
}
