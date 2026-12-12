// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using Arcanum.Bots;
using Arcanum.Bots.Positions;
using Arcanum.Data.CardData;
using Arcanum.Engine;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;

namespace Arcanum.Data.Tests;

public class EvaluatorTrainingData
{
    /// <summary>
    /// Optional: positions to fit the position evaluator's weights to. With ARCANUM_MODULE_PATH, ARCANUM_TRAIN (a deck name
    /// prefix, "all" for every 60-card deck) and ARCANUM_TRAIN_OUT (a file) set, bots play the decks against each other
    /// (each pair ARCANUM_MATCHUP_GAMES times in both seat orders) and every position at the start of a turn is written as
    /// one line: game, turn, whether player 0 won, then player 0's features minus player 1's (<see cref="PositionEvaluator.FeatureNames"/>).
    /// </summary>
    [Fact]
    public async Task WritesPositionsWhenProvided()
    {
        var dir = Environment.GetEnvironmentVariable("ARCANUM_MODULE_PATH");
        var prefix = Environment.GetEnvironmentVariable("ARCANUM_TRAIN");
        var output = Environment.GetEnvironmentVariable("ARCANUM_TRAIN_OUT");
        if (string.IsNullOrEmpty(dir) || prefix is null || string.IsNullOrEmpty(output)) return;
        if (prefix == "all") prefix = "";
        int games = int.TryParse(Environment.GetEnvironmentVariable("ARCANUM_MATCHUP_GAMES"), out var n) ? n : 1;
        var cardFile = RealCardData.Require(dir);
        var module = Arcanum.Data.Modules.ContentModule.Load(dir);
        using var file = File.OpenRead(cardFile);
        var db = new CardDatabase(OracleJsonl.Import(file, module.Sources.Cards.ToFilter()), module.LoadScripts());
        List<CardDefinition>? Cards(IEnumerable<Arcanum.Data.Decks.DeckEntry> entries)
        {
            var list = new List<CardDefinition>();
            foreach (var e in entries)
            {
                if (!db.TryGet(e.Name, e.Set, e.Number, out var d)) return null;
                list.AddRange(Enumerable.Repeat(d, e.Count));
            }
            return list;
        }
        var decks = module.DeckNames().Where(d => d.StartsWith(prefix, StringComparison.Ordinal))
            .Select(d => (Name: d, List: Arcanum.Data.Decks.DeckList.Parse(module.ReadDeck(d))))
            .Where(d => d.List.Commander.Count == 0)
            .Select(d => (d.Name, Cards: Cards(d.List.Main)))
            .Where(d => d.Cards is { Count: >= 40 })
            .Select(d => (d.Name, Cards: (IReadOnlyList<CardDefinition>)d.Cards!))
            .ToList();
        Assert.True(decks.Count >= 2, "need two decks");
        // Each deck meets the next three in a ring.
        var pairs = new List<(int A, int B)>();
        for (int i = 0; i < decks.Count; i++)
            for (int k = 1; k <= Math.Min(3, decks.Count - 1); k++)
                pairs.Add((i, (i + k) % decks.Count));

        var evaluator = new PositionEvaluator(new PositionWeights());
        var gate = new object();
        using var writer = new StreamWriter(output);
        writer.WriteLine("game,turn,won," + string.Join(",", PositionEvaluator.FeatureNames));
        var sem = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount - 1));
        int gameId = 0;
        var tasks = new List<Task>();
        foreach (var (a, b) in pairs)
            for (int g = 0; g < games; g++)
                foreach (bool aFirst in new[] { true, false })
                {
                    ulong seed = (ulong)(7 + g * 7919 + a * 104729 + b * 1299709);
                    int id = Interlocked.Increment(ref gameId);
                    var (first, second) = aFirst ? (decks[a], decks[b]) : (decks[b], decks[a]);
                    tasks.Add(Task.Run(async () =>
                    {
                        await sem.WaitAsync();
                        try
                        {
                            var bots = new[] { new BotController(new PlayerId(0)), new BotController(new PlayerId(1)) };
                            var game = new Game(new GameConfig { Seed = seed }, new[]
                            {
                                new PlayerSetup("A", bots[0], first.Cards), new PlayerSetup("B", bots[1], second.Cards),
                            });
                            Func<CardId, CardDefinition?> rules = id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null;
                            bots[0].UseCardRules(rules);
                            bots[1].UseCardRules(rules);
                            bots[0].KnowDeck(first.Cards);
                            bots[1].KnowDeck(second.Cards);
                            var rows = new List<(int Turn, double[] Diff)>();
                            game.EventRaised += e =>
                            {
                                if (e is not Arcanum.Engine.Events.TurnBegan { TurnNumber: >= 2 } t) return;
                                var state = game.State;
                                var living = state.LivingPlayers.ToList();
                                if (living.Count < 2) return;
                                var boards = living.ToDictionary(p => p.Id, p => Board.Of(state, p.Id));
                                var f0 = evaluator.Features(state, state.GetPlayer(new PlayerId(0)), living, boards);
                                var f1 = evaluator.Features(state, state.GetPlayer(new PlayerId(1)), living, boards);
                                rows.Add((t.TurnNumber, f0.Zip(f1, (x, y) => x - y).ToArray()));
                            };
                            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                            try { await game.RunAsync(cts.Token); }
                            catch (Exception) { }
                            if (game.State.Winner is not { } winner) return;
                            int won = winner.Value == 0 ? 1 : 0;
                            lock (gate)
                                foreach (var (turn, diff) in rows)
                                    writer.WriteLine($"{id},{turn},{won}," + string.Join(",", diff.Select(x => x.ToString("0.####", CultureInfo.InvariantCulture))));
                        }
                        finally { sem.Release(); }
                    }));
                }
        await Task.WhenAll(tasks);
    }

    /// <summary>
    /// The same for four-player Commander: with ARCANUM_MODULE_PATH, ARCANUM_TRAIN_COMMANDER (a deck name prefix, "all" for
    /// every commander deck) and ARCANUM_TRAIN_OUT set, ARCANUM_MATCHUP_GAMES tables (default 20) of four random commander
    /// decks are played, and at the start of each turn every living player's position is written: whether that player
    /// won, then their features minus those of the strongest opponent (as the evaluator compares them).
    /// </summary>
    [Fact]
    public async Task WritesCommanderPositionsWhenProvided()
    {
        var dir = Environment.GetEnvironmentVariable("ARCANUM_MODULE_PATH");
        var prefix = Environment.GetEnvironmentVariable("ARCANUM_TRAIN_COMMANDER");
        var output = Environment.GetEnvironmentVariable("ARCANUM_TRAIN_OUT");
        if (string.IsNullOrEmpty(dir) || prefix is null || string.IsNullOrEmpty(output)) return;
        if (prefix == "all") prefix = "";
        int tables = int.TryParse(Environment.GetEnvironmentVariable("ARCANUM_MATCHUP_GAMES"), out var n) ? n : 20;
        var cardFile = RealCardData.Require(dir);
        var module = Arcanum.Data.Modules.ContentModule.Load(dir);
        using var file = File.OpenRead(cardFile);
        var db = new CardDatabase(OracleJsonl.Import(file, module.Sources.Cards.ToFilter()), module.LoadScripts());
        List<CardDefinition>? Cards(IEnumerable<Arcanum.Data.Decks.DeckEntry> entries)
        {
            var list = new List<CardDefinition>();
            foreach (var e in entries)
            {
                if (!db.TryGet(e.Name, e.Set, e.Number, out var d)) return null;
                list.AddRange(Enumerable.Repeat(d, e.Count));
            }
            return list;
        }
        var decks = module.DeckNames().Where(d => d.StartsWith(prefix, StringComparison.Ordinal))
            .Select(d => Arcanum.Data.Decks.DeckList.Parse(module.ReadDeck(d)))
            .Where(d => d.Commander.Count > 0)
            .Select(d => (Main: Cards(d.Main), Commander: Cards(d.Commander)))
            .Where(d => d.Main is not null && d.Commander is not null)
            .Select(d => (Main: (IReadOnlyList<CardDefinition>)d.Main!, Commander: (IReadOnlyList<CardDefinition>)d.Commander!))
            .ToList();
        Assert.True(decks.Count >= 4, "need four commander decks");

        var evaluator = new PositionEvaluator(new PositionWeights());
        var gate = new object();
        using var writer = new StreamWriter(output);
        writer.WriteLine("game,turn,won," + string.Join(",", PositionEvaluator.FeatureNames));
        var sem = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount - 1));
        var tasks = new List<Task>();
        for (int t = 0; t < tables; t++)
        {
            int id = t + 1;
            var rng = new Random(900 + t);
            var table = Enumerable.Range(0, decks.Count).OrderBy(_ => rng.Next()).Take(4).Select(i => decks[i]).ToList();
            ulong seed = (ulong)(53 + t * 7919);
            tasks.Add(Task.Run(async () =>
            {
                await sem.WaitAsync();
                try
                {
                    var bots = Enumerable.Range(0, 4).Select(i => new BotController(new PlayerId(i))).ToList();
                    var setups = bots.Select((bot, i) => new PlayerSetup($"P{i}", bot, table[i].Main, table[i].Commander)).ToArray();
                    var game = new Game(new GameConfig { Seed = seed, StartingLife = 40, Commander = new CommanderRules() }, setups);
                    Func<CardId, CardDefinition?> rules = cid => game.State.Cards.TryGetValue(cid, out var c) ? c.Definition : null;
                    for (int i = 0; i < 4; i++) { bots[i].UseCardRules(rules); bots[i].KnowDeck(table[i].Main, table[i].Commander); }
                    var rows = new List<(int Turn, int Player, double[] Diff)>();
                    game.EventRaised += e =>
                    {
                        if (e is not Arcanum.Engine.Events.TurnBegan { TurnNumber: >= 2 } turn) return;
                        var state = game.State;
                        var living = state.LivingPlayers.ToList();
                        if (living.Count < 2) return;
                        var boards = living.ToDictionary(p => p.Id, p => Board.Of(state, p.Id));
                        var features = living.ToDictionary(p => p.Id, p => evaluator.Features(state, p, living, boards));
                        var strength = living.ToDictionary(p => p.Id, p => evaluator.Strength(state, p, living, boards));
                        foreach (var p in living)
                        {
                            var rival = living.Where(o => o.Id != p.Id).MaxBy(o => strength[o.Id])!;
                            rows.Add((turn.TurnNumber, p.Id.Value, features[p.Id].Zip(features[rival.Id], (x, y) => x - y).ToArray()));
                        }
                    };
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(150));
                    try { await game.RunAsync(cts.Token); }
                    catch (Exception) { }
                    if (game.State.Winner is not { } winner) return;
                    lock (gate)
                        foreach (var (turnNumber, player, diff) in rows)
                            writer.WriteLine($"{id},{turnNumber},{(winner.Value == player ? 1 : 0)}," + string.Join(",", diff.Select(x => x.ToString("0.####", CultureInfo.InvariantCulture))));
                }
                finally { sem.Release(); }
            }));
        }
        await Task.WhenAll(tasks);
    }
}
