// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots;
using Arcanum.Data.CardData;
using Arcanum.Engine;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;

namespace Arcanum.Data.Tests;

public class SetGamesTests
{
    /// <summary>
    /// Optional soak test of a real set: with ARCANUM_MODULE_PATH and ARCANUM_SMOKE_SET (a set code) set (the card data is the
    /// game's for that module version, or ARCANUM_CARD_FILE; see <see cref="RealCardData"/>), the computer plays ARCANUM_SMOKE_GAMES games (default 40) against itself with random two-color decks of the
    /// set's cards. Every game must run without an engine error; cards never cast are listed.
    /// </summary>
    [Fact]
    public async Task SetGamesPlayWithoutErrorsWhenProvided()
    {
        var dir = Environment.GetEnvironmentVariable("ARCANUM_MODULE_PATH");
        var code = Environment.GetEnvironmentVariable("ARCANUM_SMOKE_SET");
        // ARCANUM_SMOKE_CARDS: a file of card names (one per line) to play with instead of a set's cards (a reprint list's cards).
        var namesFile = Environment.GetEnvironmentVariable("ARCANUM_SMOKE_CARDS");
        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(code) && string.IsNullOrEmpty(namesFile)) return;
        var cardFile = RealCardData.Require(dir);
        int games = int.TryParse(Environment.GetEnvironmentVariable("ARCANUM_SMOKE_GAMES"), out var n) ? n : 40;
        var module = Arcanum.Data.Modules.ContentModule.Load(dir);
        using var file = File.OpenRead(cardFile);
        var db = new CardDatabase(OracleJsonl.Import(file, module.Sources.Cards.ToFilter()), module.LoadScripts());
        var set = string.IsNullOrEmpty(namesFile) ? module.LoadSets().First(s => s.Code == code) : null;
        var names = set?.Cards ?? File.ReadAllLines(namesFile!).Where(l => l.Trim().Length > 0).Select(l => l.Trim()).ToList();
        code ??= Path.GetFileNameWithoutExtension(namesFile);
        var pool = names.Select(name => set is not null ? db.TryGet(name, set.Code, null, out var d) ? d : null : db.Find(name)?.Definition).OfType<CardDefinition>()
            .Where(d => !d.Is(CardType.Land) || (d.Supertypes & Supertype.Basic) == 0).ToList();
        var basics = new Dictionary<string, CardDefinition>();
        foreach (var (color, land) in new[] { ("W", "Plains"), ("U", "Island"), ("B", "Swamp"), ("R", "Mountain"), ("G", "Forest") })
            if (db.TryGet(land, out var basic)) basics[color] = basic;

        var cast = new HashSet<string>();
        var errors = new List<string>();
        // ARCANUM_SMOKE_FROM: the first game to play (to replay one game of a longer run).
        int from = int.TryParse(Environment.GetEnvironmentVariable("ARCANUM_SMOKE_FROM"), out var f0) ? f0 : 0;
        // ARCANUM_SMOKE_COLORS: colors of each deck (default 2). With 3 or more, the cards of that many colors go in first.
        int deckColors = int.TryParse(Environment.GetEnvironmentVariable("ARCANUM_SMOKE_COLORS"), out var dc) ? dc : 2;
        for (int g = from; g < games; g++)
        {
            var rng = new Random(1000 + g);
            IReadOnlyList<CardDefinition> Deck()
            {
                var colors = basics.Keys.OrderBy(_ => rng.Next()).Take(deckColors).ToList();
                var spells = pool.Where(d => d.ColorList.All(colors.Contains) && (d.Adventure?.ColorList.All(colors.Contains) ?? true)).OrderBy(d => deckColors > 2 && d.ColorList.Count >= 3 ? 0 : 1).ThenBy(_ => rng.Next()).Take(23).ToList();
                var lands = Enumerable.Range(0, 17).Select(i => basics[colors[i % colors.Count]]);
                return spells.Concat(lands).ToList();
            }
            var a = new BotController(new PlayerId(0));
            var b = new BotController(new PlayerId(1));
            var game = new Game(new GameConfig { Seed = (ulong)(g + 1) }, new[] { new PlayerSetup("A", a, Deck()), new PlayerSetup("B", b, Deck()) });
            Func<CardId, CardDefinition?> rules = id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null;
            a.UseCardRules(rules);
            b.UseCardRules(rules);
            game.EventRaised += e => { if (e is SpellCast c) lock (cast) cast.Add(game.State.GetCard(c.Card).PrintedDefinition.Name); };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await game.RunAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                if (!game.State.IsGameOver)
                    Console.WriteLine($"game {g}: still running after 30 s (turn {game.State.TurnNumber}), {game.Log.Count} events; last: "
                                      + string.Join(" | ", game.Log.TakeLast(12).Select(e => e.ToString())));
            }
            catch (Exception ex)
            {
                var recent = string.Join(" | ", game.Log.TakeLast(6).Select(e => e.ToString()));
                var stack = string.Join("\n   ", (ex.StackTrace ?? "").Split('\n').Take(8).Select(l => l.Trim()));
                var onStack = string.Join(", ", game.State.Stack.OfType<Arcanum.Engine.State.SpellOnStack>().Select(sp => game.State.GetCard(sp.Card).Name));
                errors.Add($"game {g} turn {game.State.TurnNumber}: {ex.GetType().Name}: {ex.Message}\n   {stack}\n   stack: {onStack}\n   recent: {recent}");
            }
            // A legal action that came to nothing without the bot backing out of it is an engine error too.
            if (game.FailedActions.Count > 0)
                errors.Add($"game {g}: last events: " + string.Join(" | ", game.Log.TakeLast(12).Select(e => e.ToString())));
            errors.AddRange(game.FailedActions.Select(f => $"game {g}: chosen action came to nothing: {f}"));
        }
        var never = pool.Select(d => d.Name).Where(name => !cast.Contains(name) && !(db.Find(name)?.Definition.Is(CardType.Land) ?? false)).ToList();
        Console.WriteLine($"set {code}: {games} games, {errors.Count} errors, {cast.Count} different cards cast; never cast: {string.Join(", ", never)}");
        foreach (var error in errors) Console.WriteLine(error);
        Assert.Empty(errors);
    }

    /// <summary>
    /// Optional soak test of a module's commander decks: with ARCANUM_MODULE_PATH and ARCANUM_SMOKE_DECKS (a deck name prefix) set
    /// (card data as in <see cref="RealCardData"/>), the computer plays ARCANUM_SMOKE_GAMES four-player Commander games (default 20) with those decks. Every game
    /// must run without an engine error.
    /// </summary>
    [Fact]
    public async Task CommanderDeckGamesPlayWithoutErrorsWhenProvided()
    {
        var dir = Environment.GetEnvironmentVariable("ARCANUM_MODULE_PATH");
        var prefix = Environment.GetEnvironmentVariable("ARCANUM_SMOKE_DECKS");
        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(prefix)) return;
        var cardFile = RealCardData.Require(dir);
        int games = int.TryParse(Environment.GetEnvironmentVariable("ARCANUM_SMOKE_GAMES"), out var n) ? n : 20;
        var module = Arcanum.Data.Modules.ContentModule.Load(dir);
        using var file = File.OpenRead(cardFile);
        var db = new CardDatabase(OracleJsonl.Import(file, module.Sources.Cards.ToFilter()), module.LoadScripts());
        var decks = module.DeckNames().Where(d => d.StartsWith(prefix, StringComparison.Ordinal)).Select(d => Arcanum.Data.Decks.DeckList.Parse(module.ReadDeck(d))).ToList();
        Assert.NotEmpty(decks);
        List<CardDefinition> Cards(IEnumerable<Arcanum.Data.Decks.DeckEntry> entries) =>
            entries.SelectMany(e => Enumerable.Repeat(db.TryGet(e.Name, e.Set, e.Number, out var d) ? d : throw new InvalidOperationException($"Unknown card {e.Name}"), e.Count)).ToList();
        var cast = new HashSet<string>();
        var errors = new List<string>();
        int finished = 0;
        int start = int.TryParse(Environment.GetEnvironmentVariable("ARCANUM_SMOKE_START"), out var first) ? first : 0;
        for (int g = start; g < start + games; g++)
        {
            var bots = Enumerable.Range(0, 4).Select(i => new BotController(new PlayerId(i))).ToList();
            var setups = bots.Select((bot, i) =>
            {
                var deck = decks[(g + i) % decks.Count];
                return new PlayerSetup($"P{i}", bot, Cards(deck.Main), Cards(deck.Commander));
            }).ToArray();
            var game = new Game(new GameConfig { Seed = (ulong)(g + 1), StartingLife = 40, Commander = new CommanderRules() }, setups);
            Func<CardId, CardDefinition?> rules = id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null;
            foreach (var bot in bots) bot.UseCardRules(rules);
            game.EventRaised += e => { if (e is SpellCast c) lock (cast) cast.Add(game.State.GetCard(c.Card).PrintedDefinition.Name); };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try { await game.RunAsync(cts.Token); finished++; }
            catch (OperationCanceledException)
            {
                if (!game.State.IsGameOver)
                {
                    Console.WriteLine($"game {g}: still running after 90 s (turn {game.State.TurnNumber}, {game.Log.Count} events); recent: "
                                      + string.Join(" | ", game.Log.TakeLast(12).Select(e => e.ToString())));
                    if (game.State.PriorityPlayer is { } stuck)
                    {
                        var legal = game.GetLegalActions(stuck);
                        var pick = await bots[stuck.Value].ChooseActionAsync(game.ViewFor(stuck), legal);
                        string Describe(Arcanum.Engine.Players.PlayerAction a) => a switch
                        {
                            Arcanum.Engine.Players.CastSpell c => $"cast {game.State.GetCard(c.Card).Name} ({game.State.GetCard(c.Card).Zone})",
                            Arcanum.Engine.Players.ActivateAbility aa => $"activate {game.State.GetCard(aa.Source).Name} #{aa.Index}",
                            _ => a.ToString() ?? "",
                        };
                        Console.WriteLine($"   bot picks: {Describe(pick)}; legal: {string.Join(", ", legal.Select(Describe))}");
                    }
                }
            }
            catch (Exception ex)
            {
                var recent = string.Join(" | ", game.Log.TakeLast(8).Select(e => e.ToString()));
                errors.Add($"game {g} turn {game.State.TurnNumber}: {ex.GetType().Name}: {ex.Message}\n   {ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}\n   recent: {recent}");
            }
            // A legal action that came to nothing without the bot backing out of it is an engine error too.
            errors.AddRange(game.FailedActions.Select(f => $"game {g}: chosen action came to nothing: {f}"));
        }
        var all = decks.SelectMany(d => d.Main.Concat(d.Commander)).Select(e => e.Name).Distinct()
            .Where(name => !(db.Find(name)?.Definition.Is(CardType.Land) ?? false)).ToList();
        Console.WriteLine($"decks {prefix}: {games} games ({finished} finished), {errors.Count} errors, {cast.Count} different cards cast; never cast: {string.Join(", ", all.Where(c => !cast.Contains(c)))}");
        foreach (var error in errors) Console.WriteLine(error);
        Assert.Empty(errors);
    }
}
