// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text.Json;
using Arcanum.Bots;
using Arcanum.Bots.Limited;
using Arcanum.Data.CardData;
using Arcanum.Data.Limited;
using Arcanum.Data.Modules;
using Arcanum.Engine;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;

namespace Arcanum.Data.Tests;

/// <summary>
/// Optional drafts between the computer players (ARCANUM_MODULE_PATH set, card data as in <see cref="RealCardData"/>): one
/// makes a set's draft ratings from their games, the other measures how much a ratings file helps them.
/// </summary>
public class BotDraftTests
{
    private const int Seats = 8;

    /// <summary>
    /// With ARCANUM_BOT_RATINGS=&lt;set&gt;: the bots draft the set ARCANUM_BOT_DRAFTS times (default 270), every pair of a
    /// table plays two games, and ARCANUM_BOT_RATINGS_OUT (default: the module's ratings/&lt;set&gt;.json) gets each card's win
    /// rate in the games it was in hand (the hand kept and the cards drawn), the same number people's statistics give. Each
    /// seat has tastes of its own, drawn at random, so that every card is played and in different company.
    /// </summary>
    [Fact]
    public async Task WriteRatingsFromBotGamesWhenProvided()
    {
        if (Setup("ARCANUM_BOT_RATINGS") is not var (module, db, code)) return;
        int drafts = Drafts(270);
        var stats = new Dictionary<string, (int Wins, int Games)>(StringComparer.Ordinal);
        int played = 0, unfinished = 0;
        var generator = new BoosterGenerator(module.LoadSets().First(s => s.Code == code), db);
        await Parallel.ForEachAsync(Enumerable.Range(0, drafts), Workers, async (n, _) =>
        {
            var random = new Random(500_000 + n);
            var tastes = Enumerable.Range(0, Seats).Select(_ => new Dictionary<string, double>()).ToList();
            DraftOption Option(int seat, PoolCard card)
            {
                if (!tastes[seat].TryGetValue(card.Name, out double liking)) tastes[seat][card.Name] = liking = random.NextDouble() * 10;
                return new DraftOption(db.Find(card.Name)!.Definition, card.Rarity, liking, 0.5);
            }
            var decks = Draft(generator, db, random, Option);
            for (int a = 0; a < Seats; a++)
                for (int b = 0; b < Seats; b++)
                {
                    if (a == b) continue;
                    var (winner, hands) = await Play(decks[a], decks[b], (ulong)(1 + n * 100 + a * 10 + b));
                    lock (stats)
                    {
                        if (winner is not { } won) { unfinished++; continue; }
                        played++;
                        for (int p = 0; p < 2; p++)
                            foreach (var name in hands[p])
                            {
                                var s = stats.GetValueOrDefault(name);
                                stats[name] = (s.Wins + (won == p ? 1 : 0), s.Games + 1);
                            }
                    }
                }
        });

        var basics = Basics.Values.ToHashSet();
        var cards = stats.Where(kv => !basics.Contains(kv.Key)).OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .ToDictionary(kv => kv.Key, kv => new Dictionary<string, object> { ["gih"] = Math.Round(kv.Value.Wins / (double)kv.Value.Games, 4), ["games"] = kv.Value.Games });
        var rates = stats.Where(kv => !basics.Contains(kv.Key) && kv.Value.Games >= DraftRatings.MinGames).Select(kv => kv.Value.Wins / (double)kv.Value.Games).ToList();
        Assert.True(rates.Count > 1, $"{played} games are too few: no card was in hand in {DraftRatings.MinGames} of them");
        double mean = rates.Average(), sd = Math.Sqrt(rates.Average(r => (r - mean) * (r - mean)));
        var output = Environment.GetEnvironmentVariable("ARCANUM_BOT_RATINGS_OUT") is { Length: > 0 } path ? path : Path.Combine(module.Directory, "ratings", Arcanum.Data.Modules.ContentModule.FileNameOf(code) + ".json");
        File.WriteAllText(output, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["credit"] = "Card grades: games between the computer players (not people's results)",
            ["set"] = code, ["format"] = "BotDraft", ["games"] = played, ["mean"] = Math.Round(mean, 4), ["sd"] = Math.Round(sd, 4), ["cards"] = cards,
        }, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{code}: {played} games ({unfinished} unfinished), {cards.Count} cards, {rates.Count} with {DraftRatings.MinGames}+ games, mean {mean:P1}, spread {sd:P1} -> {output}"));
    }

    /// <summary>
    /// With ARCANUM_RATINGS_CHECK=&lt;set&gt;: in ARCANUM_BOT_DRAFTS drafts (default 48), half the seats draft and build with the
    /// ratings file ARCANUM_RATINGS_A (default: the module's own for the set) and half with ARCANUM_RATINGS_B (default:
    /// none, only their own judgment); every deck of one kind plays every deck of the other twice. Prints the first kind's
    /// share of the wins. Its drafts aren't those <see cref="WriteRatingsFromBotGamesWhenProvided"/> learns from.
    /// </summary>
    [Fact]
    public async Task RatingsAgainstNoRatingsWhenProvided()
    {
        if (Setup("ARCANUM_RATINGS_CHECK") is not var (module, db, code)) return;
        DraftRatings? From(string variable) => Environment.GetEnvironmentVariable(variable) is { Length: > 0 } file ? DraftRatings.Parse(File.ReadAllText(file)) : null;
        var ratingsA = From("ARCANUM_RATINGS_A") ?? module.LoadDraftRatings(code);
        var ratingsB = From("ARCANUM_RATINGS_B");
        Assert.NotNull(ratingsA);
        int wins = 0, losses = 0, unfinished = 0, drafts = Drafts(48);
        var shares = new List<double>();
        var generator = new BoosterGenerator(module.LoadSets().First(s => s.Code == code), db);
        await Parallel.ForEachAsync(Enumerable.Range(0, drafts), Workers, async (n, _) =>
        {
            bool IsA(int seat) => (seat + n) % 2 == 0;
            var decks = Draft(generator, db, new Random(91_000 + n), (seat, card) =>
            {
                var definition = db.Find(card.Name)!.Definition;
                return (IsA(seat) ? ratingsA : ratingsB)?.Score(card.Name) is var (score, confidence) ? new(definition, card.Rarity, score, confidence) : new(definition, card.Rarity);
            });
            int won = 0, lost = 0, none = 0;
            for (int a = 0; a < Seats; a++)
                for (int b = 0; b < Seats; b++)
                {
                    if (!IsA(a) || IsA(b)) continue;
                    foreach (bool first in new[] { true, false })
                    {
                        ulong seed = (ulong)(1 + n * 1000 + a * 100 + b * 10 + (first ? 1 : 0));
                        var (winner, _) = first ? await Play(decks[a], decks[b], seed) : await Play(decks[b], decks[a], seed);
                        if (winner is null) none++;
                        else if (winner == (first ? 0 : 1)) won++;
                        else lost++;
                    }
                }
            lock (shares) { wins += won; losses += lost; unfinished += none; shares.Add(won / (double)Math.Max(1, won + lost)); }
        });
        // The games of a draft aren't independent: the error comes from how much the drafts differ.
        double mean = shares.Average(), error = Math.Sqrt(shares.Sum(s => (s - mean) * (s - mean)) / Math.Max(1, shares.Count - 1) / shares.Count);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{code}: {wins} wins, {losses} losses, {unfinished} unfinished in {drafts} drafts: {wins / (double)(wins + losses):P1} ± {2 * error:P1} (95%)"));
    }

    private static readonly Dictionary<ManaType, string> Basics = new()
    {
        [ManaType.White] = "Plains", [ManaType.Blue] = "Island", [ManaType.Black] = "Swamp", [ManaType.Red] = "Mountain", [ManaType.Green] = "Forest",
    };

    private static ParallelOptions Workers => new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };

    private static int Drafts(int standard) => int.TryParse(Environment.GetEnvironmentVariable("ARCANUM_BOT_DRAFTS"), out var n) ? n : standard;

    private static (ContentModule Module, CardDatabase Cards, string Set)? Setup(string variable)
    {
        var dir = Environment.GetEnvironmentVariable("ARCANUM_MODULE_PATH");
        var code = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(code)) return null;
        var module = ContentModule.Load(dir);
        using var file = File.OpenRead(RealCardData.Require(dir));
        return (module, new CardDatabase(OracleJsonl.Import(file, module.Sources.Cards.ToFilter()), module.LoadScripts()), code);
    }

    /// <summary>A whole draft and the deck each seat builds from it.</summary>
    private static List<List<CardDefinition>> Draft(BoosterGenerator generator, CardDatabase db, Random random, Func<int, PoolCard, DraftOption> option)
    {
        DraftSession draft;
        lock (generator) draft = new DraftSession(generator, Seats, 3, random);
        while (!draft.IsComplete)
            for (int seat = 0; seat < Seats && !draft.IsComplete; seat++)
            {
                int s = seat;
                if (draft.HasPicked(s)) continue; // an empty booster
                int pick = DraftPicker.Pick(draft.PackFor(s).Select(c => option(s, c)).ToList(), draft.Picks[s].Select(c => option(s, c)).ToList(), random);
                lock (generator) draft.Pick(s, pick);
            }
        return Enumerable.Range(0, Seats).Select(seat =>
        {
            var pool = draft.Picks[seat].Select(c => option(seat, c)).ToList();
            var choice = LimitedDeckBuilder.Build(pool);
            return choice.PoolCards.Select(i => pool[i].Card)
                .Concat(choice.BasicLands.SelectMany(kv => Enumerable.Repeat(db.Find(Basics[kv.Key])!.Definition, kv.Value))).ToList();
        }).ToList();
    }

    /// <summary>One game, the first deck on the play: the winning seat (null: no winner in time) and the cards each player had in hand.</summary>
    private static async Task<(int? Winner, List<string>[] Hands)> Play(List<CardDefinition> first, List<CardDefinition> second, ulong seed)
    {
        var bots = new[] { new BotController(new PlayerId(0)), new BotController(new PlayerId(1)) };
        var game = new Game(new GameConfig { Seed = seed, StartingPlayer = new PlayerId(0) }, new[] { new PlayerSetup("A", bots[0], first), new PlayerSetup("B", bots[1], second) });
        foreach (var bot in bots) bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        bots[0].KnowDeck(first);
        bots[1].KnowDeck(second);
        var hands = new[] { new List<string>(), new List<string>() };
        bool started = false;
        game.EventRaised += e =>
        {
            if (e is TurnBegan && !started)
            {
                started = true; // the mulligans are over: these are the hands kept
                foreach (var player in game.State.Players) hands[player.Id.Value].AddRange(player.Hand.Select(id => game.State.GetCard(id).Name));
            }
            else if (e is CardDrawn drawn && started) hands[drawn.Player.Value].Add(game.State.GetCard(drawn.Card).Name);
        };
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        // A game stuck in a loop that never asks anyone anything doesn't see the limit: leave it (it is reported) and go on.
        var running = Task.Run(() => game.RunAsync(limit.Token)); // on its own thread, so a loop can't hold up the watch below
        if (await Task.WhenAny(running, Task.Delay(TimeSpan.FromSeconds(120))) != running)
        {
            Console.WriteLine($"game {seed} stuck on turn {game.State.TurnNumber}, {game.State.Step}; stack: {string.Join(", ", game.State.Stack.Select(i => i.ToString()))}");
            return (null, hands);
        }
        try { await running; }
        catch (OperationCanceledException) { return (null, hands); }
        catch (Exception e) // one broken game shouldn't lose an hour of them, but it must be seen
        {
            Console.WriteLine($"game {seed} failed on turn {game.State.TurnNumber}: {e}");
            return (null, hands);
        }
        return (game.State.Winner?.Value, hands);
    }
}
