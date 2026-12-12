// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots.Positions;
using Arcanum.Cards;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine.Tests;

/// <summary>How the bot scores a position it reaches when it plays a decision out.</summary>
public class PositionEvaluatorTests
{
    private static readonly CardDefinition Bear = Scenario.Creature("Moss Bear", 2, 2);
    private static readonly CardDefinition Hawk = Scenario.Creature("Cliff Hawk", 2, 2, Keyword.Flying);
    private static readonly CardDefinition Brute = Scenario.Creature("Hill Brute", 4, 4);

    private static Game NewGame()
    {
        var passive = new TestController();
        return new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("A", passive, Decks.Of((GenericCards.Forest, 20))),
            new PlayerSetup("B", passive, Decks.Of((GenericCards.Forest, 20))),
        });
    }

    private static double Score(Game game) => new PositionEvaluator(new PositionWeights()).Score(game.State, Scenario.P0);

    [Fact]
    public void EmptyBoardsAreEven()
    {
        Assert.Equal(0.5, Score(NewGame()), 6);
    }

    [Fact]
    public void AWinnerScoresOneAndALoserZero()
    {
        var game = NewGame();
        game.State.GetPlayer(Scenario.P1).HasLost = true;
        Assert.Equal(1, Score(game));
        game.State.GetPlayer(Scenario.P1).HasLost = false;
        game.State.GetPlayer(Scenario.P0).HasLost = true;
        Assert.Equal(0, Score(game));
    }

    /// <summary>+1/+1 counters count: the creature's current power and toughness are scored, not its printed ones.</summary>
    [Fact]
    public void CountersOnACreatureCount()
    {
        var game = NewGame();
        var mine = game.SetupPermanent(Scenario.P0, Bear);
        game.SetupPermanent(Scenario.P1, Bear);
        double even = Score(game);
        game.State.GetCard(mine).Counters[CounterKind.PlusOnePlusOne] = 2;
        Assert.True(Score(game) > even);
    }

    /// <summary>A flier the opponent can't block makes the race ours; a ground creature they can block does not.</summary>
    [Fact]
    public void AFlierPastTheirBlockersIsWorthMore()
    {
        var withFlier = NewGame();
        withFlier.SetupPermanent(Scenario.P0, Hawk);
        withFlier.SetupPermanent(Scenario.P1, Bear);
        var withGround = NewGame();
        withGround.SetupPermanent(Scenario.P0, Bear);
        withGround.SetupPermanent(Scenario.P1, Bear);
        Assert.True(Score(withFlier) > Score(withGround));
    }

    /// <summary>Dead on the opponent's next attack is a bad position however much else we have.</summary>
    [Fact]
    public void BeingDeadOnTheirNextAttackIsBad()
    {
        var game = NewGame();
        game.State.ActivePlayer = Scenario.P1;
        game.State.GetPlayer(Scenario.P0).Life = 3;
        game.SetupPermanent(Scenario.P1, Brute);
        for (int i = 0; i < 3; i++) game.SetupInHand(Scenario.P0, Bear);
        double dead = Score(game);
        Assert.True(dead < 0.1);

        // The same with a creature to block the attacker: no longer dead on board, though still behind at 3 life.
        game.SetupPermanent(Scenario.P0, Bear);
        Assert.True(Score(game) > 2 * dead);
    }

    /// <summary>The player's own commander on the battlefield is worth more than the same creature that isn't one.</summary>
    [Fact]
    public void TheCommanderOnTheBattlefieldIsWorthMore()
    {
        var evaluator = new PositionEvaluator(new PositionWeights());
        var game = NewGame();
        var plain = game.State.GetCard(game.SetupPermanent(Scenario.P0, Bear));
        var commander = new Card(new CardId(999), Bear, Scenario.P0) { IsCommander = true, Zone = Zone.Battlefield };
        Assert.True(evaluator.PermanentValue(commander) > evaluator.PermanentValue(plain));
    }

    /// <summary>The embedded weights file holds the same values as the defaults in code.</summary>
    [Fact]
    public void EmbeddedWeightsMatchTheDefaults()
    {
        using var stream = typeof(PositionWeights).Assembly.GetManifestResourceStream("Arcanum.Bots.Positions.position-weights.json");
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream!);
        Assert.Equal(new PositionWeights(), PositionWeights.Parse(reader.ReadToEnd()));
    }
}
