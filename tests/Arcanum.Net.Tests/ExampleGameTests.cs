// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Data.Decks;
using Arcanum.Data.Limited;
using Arcanum.Data.Play;
using Arcanum.Games;
using Arcanum.Games.Example;
using Arcanum.Games.Cards;
using Arcanum.Games.Online;
using Arcanum.Games.Table;
using Arcanum.Net.Client;
using Arcanum.Net.Events;
using Arcanum.Net.Host;
using Arcanum.Net.Lobby;
using Arcanum.Net.Protocol;
using Arcanum.Net.Transport;

namespace Arcanum.Net.Tests;

/// <summary>The example game: its rules, its computer player, its cards for the deck screens and its online side.</summary>
public class ExampleGameTests
{
    private sealed class Player(Func<LanternQuestion, LanternAnswer> answer) : ILanternPlayer
    {
        public readonly List<LanternQuestion> Asked = new();
        public Task<LanternAnswer> AnswerAsync(LanternQuestion question)
        {
            Asked.Add(question);
            return Task.FromResult(answer(question));
        }
    }

    private static IReadOnlyList<LanternCard> Only(params string[] names) => Enumerable.Range(0, 30).Select(i => LanternCards.Get(names[i % names.Length])).ToList();

    private static LanternSetup Computers(ulong seed) => new(seed, new[] { new MatchSeat("One", SeatKind.Computer), new MatchSeat("Two", SeatKind.Computer) },
        new[] { LanternCards.Blaze, LanternCards.Vigil });

    /// <summary>A match in which each seat answers with its own function, and what happened in it.</summary>
    private sealed class Played
    {
        public readonly LanternMatch Match;
        public readonly List<LanternEvent> Events = new();
        public readonly Player[] Players;

        /// <param name="act">What each seat does in its turns and when it is struck; null answers nothing. Paying takes the first cards that are enough.</param>
        public Played(IReadOnlyList<LanternCard> deck, Func<LanternMatch, LanternQuestion, LanternAnswer?> act, ulong seed = 1)
        {
            LanternMatch? match = null;
            Players = Enumerable.Range(0, 2).Select(_ => new Player(q => act(match!, q) ?? (q is PayQuestion pay ? Pay(pay) : LanternAnswer.Nothing))).ToArray();
            Match = match = (LanternMatch)LanternGame.Instance.CreateMatch(new LanternSetup(seed,
                Players.Select((p, i) => new MatchSeat($"P{i}", SeatKind.Person, p)).ToList(), new[] { deck, deck }));
            Match.Happened += Events.Add;
        }

        public Played Run() { Match.RunAsync().GetAwaiter().GetResult(); return this; }
    }

    private static LanternAnswer Pay(PayQuestion pay)
    {
        var paid = new List<int>();
        foreach (var o in pay.Options)
        {
            if (pay.Check(new LanternAnswer(paid)) is null && paid.Count > 0) break;
            paid.Add(o.Card);
        }
        return new LanternAnswer(paid);
    }

    [Fact]
    public async Task ItsTableOffersEveryAnswerAndTellsEveryMatch()
    {
        for (ulong seed = 1; seed <= 20; seed++) Assert.Empty(await TableCheck.PlayAsync(LanternGame.Instance, LanternTable.Instance, Computers(seed)));
    }

    [Fact]
    public async Task TheTableCheckFindsAnAnswerThatIsntOffered()
    {
        var wrong = await TableCheck.PlayAsync(LanternGame.Instance, new Shy(), Computers(1));
        Assert.Contains(wrong, w => w.Contains("no button takes them"));
    }

    [Fact]
    public async Task TheTableCheckLooksAtTheLanes()
    {
        TableLane lane = new() { Name = "Pier", Sides = new[] { Array.Empty<TableCard>(), Array.Empty<TableCard>() } };
        Assert.Empty(await TableCheck.PlayAsync(LanternGame.Instance, new Laned(lane, new TableLaneChoice { Lane = 0 }), Computers(1)));
        Assert.Contains(await TableCheck.PlayAsync(LanternGame.Instance, new Laned(lane, new TableLaneChoice { Lane = 1 }), Computers(1)), w => w.Contains("there is no lane 1"));
        Assert.Contains(await TableCheck.PlayAsync(LanternGame.Instance, new Laned(lane, new TableLaneChoice { Answer = new[] { -5 } }), Computers(1)), w => w.Contains("'lane 0' isn't an answer"));
        Assert.Contains(await TableCheck.PlayAsync(LanternGame.Instance, new Laned(lane with { Sides = new[] { Array.Empty<TableCard>() } }), Computers(1)), w => w.Contains("1 sides for 2 players"));
    }

    /// <summary>A table with a lane, which its turns let be chosen for ending them.</summary>
    private sealed class Laned(TableLane lane, TableLaneChoice? choice = null) : ITable
    {
        private static ITable Whole => LanternTable.Instance;
        public TableView Describe(TableMoment moment)
        {
            var view = Whole.Describe(moment) with { Lanes = new[] { lane }, Middle = Array.Empty<TableGroup>() };
            return view.Ask is { } ask && choice is not null && (choice.Answer.Count > 0 || Whole.Takes(moment.Question!, choice.Answer)) ? view with { Ask = ask with { Lanes = new[] { choice } } } : view;
        }
        public TableNews? Tell(object happened, object view, int seat) => Whole.Tell(happened, view, seat);
        public bool Takes(object question, IReadOnlyList<int> answer) => Whole.Takes(question, answer);
        public object Input(Func<object, Task<IReadOnlyList<int>>> answer) => Whole.Input(answer);
        public IReadOnlyList<int> Computer(object view, object question) => Whole.Computer(view, question);
        public TableCard Listed(CardListing card, string? set, string? number) => Whole.Listed(card, set, number);
    }

    /// <summary>A table that forgets the buttons of its questions.</summary>
    private sealed class Shy : ITable
    {
        private static ITable Whole => LanternTable.Instance;
        public TableView Describe(TableMoment moment) => Whole.Describe(moment) is var view && view.Ask is { } ask ? view with { Ask = ask with { Buttons = Array.Empty<TableButton>() } } : view;
        public TableNews? Tell(object happened, object view, int seat) => Whole.Tell(happened, view, seat);
        public bool Takes(object question, IReadOnlyList<int> answer) => Whole.Takes(question, answer);
        public object Input(Func<object, Task<IReadOnlyList<int>>> answer) => Whole.Input(answer);
        public IReadOnlyList<int> Computer(object view, object question) => Whole.Computer(view, question);
        public TableCard Listed(CardListing card, string? set, string? number) => Whole.Listed(card, set, number);
    }

    // ---------------------------------------------------------------- rules

    [Fact]
    public void TheOneWhoWaitsHasAHandAndTheHandIsFilledEachTurn()
    {
        var table = new Played(Only("Tossed Cinder"), (_, _) => null).Run();
        Assert.Equal(new[] { LanternEventKind.Drew, LanternEventKind.TurnBegan, LanternEventKind.Drew, LanternEventKind.TurnBegan, LanternEventKind.Drew }, table.Events.Take(5).Select(e => e.Kind));
        // The second player starts their first turn with five already: one more at least.
        Assert.Equal(new[] { 5, 4, 1 }, table.Events.Where(e => e.Kind == LanternEventKind.Drew).Take(3).Select(e => e.Amount));
    }

    [Fact]
    public void AMatchInWhichNobodyActsEndsByReshuffling()
    {
        var table = new Played(Only("Tossed Cinder"), (_, _) => null).Run();
        Assert.Single(table.Match.Result!.Winners);
        var costs = table.Events.Where(e => e.Kind == LanternEventKind.Reshuffled && e.Seat != table.Match.Result.Winners[0]).Select(e => e.Amount).ToList();
        Assert.Equal(Enumerable.Range(1, costs.Count), costs);
        Assert.True(costs.Sum() >= LanternMatch.StartingLight);
    }

    [Fact]
    public void AStrikeIsPaidWithOtherCardsAndTakesLightAway()
    {
        bool struck = false;
        var table = new Played(Only("Flask of Lamp Oil"), (_, q) => q is TurnQuestion turn && !struck ? (struck = true) ? LanternAnswer.Of(turn.Playable[0]) : null : null).Run();
        var played = table.Events.First(e => e.Kind == LanternEventKind.Played);
        Assert.Single(played.Others!); // cost 2, and each one is worth 2
        var lost = table.Events.First(e => e.Kind == LanternEventKind.LostLight);
        Assert.Equal((1 - played.Seat, 5), (lost.Seat, lost.Amount));
    }

    [Fact]
    public void GuardingStopsPowerAndAStrikeStoppedInFullDoesNothingElse()
    {
        // Wicklash: power 3, guard 2, draws a card when it hits.
        int strikes = 0;
        var table = new Played(Only("Wicklash"), (_, q) => q switch
        {
            TurnQuestion turn when strikes < 2 && turn.Playable.Count > 0 => ++strikes > 0 ? LanternAnswer.Of(turn.Playable[0]) : null,
            GuardQuestion guard => new LanternAnswer(guard.Options.Take(strikes == 1 ? 1 : 2).Select(o => o.Card).ToList()),
            _ => null,
        }).Run();
        var after = table.Events.SkipWhile(e => e.Kind != LanternEventKind.Played).ToList();
        Assert.Equal(new[] { LanternEventKind.Played, LanternEventKind.Guarded, LanternEventKind.LostLight, LanternEventKind.Drew, LanternEventKind.Played, LanternEventKind.Guarded, LanternEventKind.TurnBegan },
            after.Take(7).Select(e => e.Kind));
        Assert.Equal(1, after[2].Amount);
        Assert.Equal(2, after[5].Others!.Count);
    }

    [Fact]
    public void AKeeperStrikesOnceATurnFromTheNextOneAndThreeFit()
    {
        var table = new Played(Only("Candlewick Child"), (match, q) => q is TurnQuestion turn ? turn.Ready.Concat(turn.Playable).Cast<int?>().FirstOrDefault() is { } id ? LanternAnswer.Of(id) : null : null).Run();
        foreach (var turn in table.Players.SelectMany(p => p.Asked).OfType<TurnQuestion>()) Assert.True(turn.Ready.Count <= LanternMatch.MaxKeepers);
        var turns = new List<List<LanternEvent>>();
        foreach (var e in table.Events)
        {
            if (e.Kind == LanternEventKind.TurnBegan) turns.Add(new());
            if (turns.Count > 0) turns[^1].Add(e);
        }
        foreach (var turn in turns)
        {
            var struck = turn.Where(e => e.Kind == LanternEventKind.KeeperStruck).Select(e => e.Card!.Id).ToList();
            Assert.Equal(struck.Distinct().Count(), struck.Count);
            Assert.Empty(struck.Intersect(turn.Where(e => e.Kind == LanternEventKind.Played).Select(e => e.Card!.Id)));
        }
        Assert.Contains(turns, t => t.Count(e => e.Kind == LanternEventKind.KeeperStruck) == 3);
        Assert.All(table.Match.ViewFor(0).Players, p => Assert.True(p.Keepers.Count <= 3));
    }

    [Fact]
    public void CharmsDoWhatTheySay()
    {
        var used = new HashSet<string>();
        var seen = new Dictionary<string, (List<LanternEvent> Events, int OpponentHand)>();
        List<LanternEvent>? now = null;
        var names = LanternCards.All.Where(c => c.Kind == LanternKind.Charm).Select(c => c.Name).ToArray();
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var table = new Played(Only(names), (match, q) =>
            {
                if (q is not TurnQuestion turn) return null;
                now = null;
                var hand = match.ViewFor(q.Seat).Players[q.Seat].Hand!;
                return hand.FirstOrDefault(c => turn.Playable.Contains(c.Id) && !used.Contains(c.Name)) is { } card ? LanternAnswer.Of(card.Id) : null;
            }, seed);
            table.Match.Happened += e =>
            {
                if (e.Kind == LanternEventKind.Played) { used.Add(e.Card!.Name); seen[e.Card.Name] = (now = new(), table.Match.ViewFor(0).Players[1 - e.Seat].HandCount); }
                else now?.Add(e);
            };
            table.Run();
        }
        Assert.Equal(names.Order(), seen.Keys.Order());
        foreach (var (name, (events, hand)) in seen)
        {
            var effect = LanternCards.Get(name).Effect;
            int Sum(LanternEventKind kind) => events.TakeWhile(e => e.Kind != LanternEventKind.TurnBegan).Where(e => e.Kind == kind).Sum(e => e.Amount);
            Assert.Equal(effect.Draw, Sum(LanternEventKind.Drew));
            Assert.Equal(effect.Light, Sum(LanternEventKind.GainedLight));
            Assert.Equal(effect.Burn, Sum(LanternEventKind.LostLight));
            Assert.Equal(Math.Min(effect.Snuff, hand), events.Where(e => e.Kind == LanternEventKind.Snuffed).Sum(e => e.Others!.Count));
        }
    }

    [Fact]
    public void NoCardIsLostOrMade()
    {
        var match = (LanternMatch)LanternGame.Instance.CreateMatch(Computers(5));
        match.Happened += e =>
        {
            if (e.Kind != LanternEventKind.TurnBegan) return;
            Assert.All(match.ViewFor(0, revealAll: true).Players, p => Assert.Equal(30, p.Hand!.Count + p.DeckCount + p.Discard.Count + p.Keepers.Count));
        };
        match.RunAsync().GetAwaiter().GetResult();
    }

    [Fact]
    public void AnswersThatBreakTheRulesAreRefused()
    {
        var pay = new PayQuestion(0, 1, 3, new[] { new LanternOption(2, 2), new LanternOption(3, 1), new LanternOption(4, 3) });
        Assert.Null(pay.Check(LanternAnswer.Nothing));
        Assert.Null(pay.Check(LanternAnswer.Of(2, 3)));
        Assert.Null(pay.Check(LanternAnswer.Of(4)));
        Assert.NotNull(pay.Check(LanternAnswer.Of(2)));       // not enough
        Assert.NotNull(pay.Check(LanternAnswer.Of(4, 3)));    // too many
        Assert.NotNull(pay.Check(LanternAnswer.Of(2, 2)));    // the same one twice
        Assert.NotNull(pay.Check(LanternAnswer.Of(9)));       // not offered
        Assert.NotNull(pay.Check(new LanternAnswer(null!)));
        var turn = new TurnQuestion(0, new[] { 1, 2 }, new[] { 3 });
        Assert.Null(turn.Check(LanternAnswer.Of(3)));
        Assert.NotNull(turn.Check(LanternAnswer.Of(1, 3)));
        Assert.NotNull(new GuardQuestion(0, 1, 3, pay.Options).Check(LanternAnswer.Of(1)));
    }

    // ---------------------------------------------------------------- computer

    [Fact]
    public void ComputersPlayWholeMatchesTheSameWayFromTheSameSeed()
    {
        var wins = new int[2];
        var kinds = new HashSet<LanternEventKind>();
        for (ulong seed = 0; seed < 100; seed++)
        {
            string Play()
            {
                var match = (LanternMatch)LanternGame.Instance.CreateMatch(Computers(seed));
                var events = new List<LanternEvent>();
                match.Happened += events.Add;
                match.RunAsync().GetAwaiter().GetResult();
                kinds.UnionWith(events.Select(e => e.Kind));
                Assert.InRange(match.ViewFor(0).Turn, 2, 60);
                wins[match.Result!.Winners[0]]++;
                return JsonSerializer.Serialize(events);
            }
            Assert.Equal(Play(), Play());
        }
        Assert.All(wins, w => Assert.InRange(w, 50, 150)); // of 200: neither deck is hopeless
        Assert.Equal(Enum.GetValues<LanternEventKind>().Except(new[] { LanternEventKind.Reshuffled }).Order(), kinds.Order()); // everything a match shows came up (a deck lasts longer)
    }

    // ---------------------------------------------------------------- cards

    [Fact]
    public void ItsCardsAreSearchedPiledAndCounted()
    {
        var guide = LanternGame.Instance.Cards;
        IEnumerable<string> Find(string text)
        {
            var filter = CardSearch.Parse(text, guide.Search);
            Assert.Empty(filter.Warnings);
            return filter.Sort(LanternListing.All.Where(filter.Matches)).Select(c => c.Name);
        }
        Assert.Equal(new[] { "Lamppost Hound", "Stained Glass Owl", "Candlewick Child" }, Find("t:keeper cost<3 order:cost dir:desc").OrderBy(n => n == "Candlewick Child"));
        Assert.Equal(new[] { "Trimmed Wick" }, Find("o:draw fuel=2 -t:strike"));
        Assert.Equal(new[] { "Dropped Chandelier", "Flask of Lamp Oil", "Midnight Bonfire" }, Find("power>4").Order());
        Assert.NotEmpty(CardSearch.Parse("cost<many", guide.Search).Warnings);
        var deck = LanternCards.Blaze.GroupBy(c => c.Name).Select(g => new DeckLine(LanternListing.All.First(l => l.Name == g.Key), g.Count())).ToList();
        Assert.Equal(30, guide.Glance(deck).Columns.Sum(c => c.Parts.Sum(p => p.Amount)));
        Assert.Equal(2, guide.Panels(new DeckCount(deck, deck, true)).Count);
        Assert.All(deck, l => Assert.All(guide.Groupings, g => Assert.NotEqual("Other", g.GroupOf(l.Card).Id)));
        Assert.All(new[] { LanternCards.Blaze, LanternCards.Vigil }, d => Assert.Equal(30, d.Count));
        Assert.All(LanternCards.All, c => Assert.Contains(LanternCards.Blaze.Concat(LanternCards.Vigil), d => d.Name == c.Name));
    }

    // ---------------------------------------------------------------- online

    private sealed class Online
    {
        public readonly InMemoryListener Listener = new();
        public readonly GameHost Host;
        public readonly FakeClock Clock = new();
        public readonly List<GameClient> Clients = new();

        public Online(bool computer = false, HostOptions? options = null)
        {
            var seats = new[] { new MatchSeat("One", SeatKind.Person), new MatchSeat("Two", computer ? SeatKind.Computer : SeatKind.Person) };
            Host = new GameHost(LanternGame.Instance, new LanternSetup(7, seats, new[] { LanternCards.Blaze, LanternCards.Vigil }), (options ?? new HostOptions()) with { Clock = Clock.Func });
            Host.AddListener(Listener);
        }

        public (LanternRemote Match, Player Player) Join(int seat)
        {
            var match = (LanternRemote)LanternGame.Instance.Online.Join();
            var player = new Player(q => LanternComputer.Answer(match.View!, q));
            match.Player = player;
            Clients.Add(new GameClient(Listener.Connect(), new ClientIdentity(LanternGame.GameId, $"P{seat}", Host.TokenOf(seat), "", ""), match, Clock.Func));
            return (match, player);
        }

        public void Steps(int count = 2000)
        {
            for (int i = 0; i < count; i++)
            {
                Host.Poll();
                foreach (var client in Clients.ToList()) client.Poll();
            }
        }
    }

    [Fact]
    public void ItIsPlayedOnlineAndHandsStayHidden()
    {
        var table = new Online();
        var (one, _) = table.Join(0);
        var (two, _) = table.Join(1);
        int views = 0;
        foreach (var remote in new[] { one, two })
            remote.ViewChanged += () =>
            {
                views++;
                Assert.NotNull(remote.View!.Players[remote.Seat].Hand);
                Assert.Null(remote.View.Players[1 - remote.Seat].Hand);
            };
        table.Host.Start();
        table.Steps();
        Assert.True(views > 20);
        Assert.NotNull(table.Host.Match.Result);
        Assert.Equal(table.Host.Match.Result!.Winners[0], one.View!.Winner);
        Assert.Equal(one.View.Winner, two.View!.Winner);
    }

    [Fact]
    public void AnOnlineMatchResumesFromItsRecordAndTheComputerCanTakeASeat()
    {
        var table = new Online(computer: true);
        table.Join(0);
        table.Host.Start();
        table.Steps();
        Assert.NotNull(table.Host.Match.Result);
        var saved = JsonSerializer.Deserialize<List<RecordedAnswer>>(JsonSerializer.Serialize(table.Host.Answers.Take(table.Host.Answers.Count / 2)))!;
        var resumed = new Online(computer: true, new HostOptions { Replay = saved });
        var (_, back) = resumed.Join(0);
        resumed.Host.Start();
        resumed.Steps();
        Assert.Equal(table.Host.Answers, resumed.Host.Answers);
        Assert.Equal(table.Host.Match.Result!.Winners, resumed.Host.Match.Result!.Winners);
        Assert.True(back.Asked.Count < table.Host.Answers.Count(a => a.Seat == 0));
    }

    // ---------------------------------------------------------------- what the platform's screens ask of it

    [Fact]
    public void ItsContentHasReadyDecksAndChecksOthers()
    {
        var content = LanternGame.Instance.Load(null);
        var duel = Assert.Single(content.Formats);
        Assert.Equal(2, content.ReadyDecks.Count);
        foreach (var ready in content.ReadyDecks)
        {
            var deck = DeckList.Parse(ready.Text);
            Assert.True(content.IsLegal(deck, duel));
            Assert.Equal(new[] { duel.Id }, content.Describe(deck, ready.Id).LegalFormats);
            Assert.Null(content.Problem(ready.Text, duel));
        }
        var card = content.Cards.Cards.First().Name;
        Assert.NotNull(content.Problem($"29 {card}", duel)); // too few, too many copies
        Assert.NotNull(content.Problem("30 Nothing Like It", duel));
        Assert.Equal((2, 2), (duel.FewestPlayers, duel.MostPlayers));
    }

    [Fact]
    public void ARoomOfItStartsItsMatchFromTheDeckLists()
    {
        var content = LanternGame.Instance.Load(null);
        var duel = content.Formats[0];
        var clock = new FakeClock();
        var lobby = new LobbyHost(new LobbySettings(duel.Name, false, 2, "1", "c") { Game = LanternGame.GameId }, list => content.Problem(list, duel), clock.Func);
        var listener = new InMemoryListener();
        lobby.AddListener(listener);
        var host = new LobbyClient(listener.Connect(), new ClientIdentity(LanternGame.GameId, "Host", lobby.HostToken, "1", "c"), clock.Func);
        void Step(int times, params Action[] more)
        {
            for (int i = 0; i < times; i++)
            {
                clock.Advance(TimeSpan.FromMilliseconds(50));
                foreach (var poll in more) poll();
            }
        }
        host.SubmitDeck("Short", "3 " + content.Cards.Cards.First().Name);
        lobby.SetComputer(1, "Computer", "Vigil", content.ReadyDecks[1].Text);
        Step(5, lobby.Poll, host.Poll);
        Assert.NotNull(lobby.StartProblem);
        host.SubmitDeck("Blaze", content.ReadyDecks[0].Text);
        Step(5, lobby.Poll, host.Poll);
        Assert.Null(lobby.StartProblem);

        var game = lobby.Start(new HostOptions { Clock = clock.Func }, LanternGame.Instance,
            (seats, lists) => content.Setup(new MatchOrder(duel, 7, seats, lists.Select(DeckList.Parse).ToList())));
        Step(3, lobby.Poll, host.Poll);
        var match = (LanternRemote)LanternGame.Instance.Online.Join();
        match.Player = new Player(q => LanternComputer.Answer(match.View!, q));
        var client = host.JoinGame(match);
        Step(2000, game.Poll, client.Poll);
        Assert.NotNull(game.Match.Result);
        Assert.Equal("Computer", match.View!.Players[1].Name);
    }

    [Fact]
    public void ADraftOfItRunsToTheEnd()
    {
        var content = LanternGame.Instance.Load(null);
        var limited = content.Limited!;
        var cube = limited.Cubes[0];
        var cards = CubeBoosters.CardsFrom(DeckList.Parse(cube.Cards), content.Cards);
        Assert.True(cards.Count >= 8 * cube.SealedBoosters * cube.BoosterSize); // enough for a full table's sealed event
        var clock = new FakeClock();
        var listener = new InMemoryListener();
        var ev = new EventHost(new LimitedEvent
        {
            Mode = LimitedMode.Draft, Source = "cube:game:shelf", CubeCards = cards, CubeBoosterSize = cube.BoosterSize, BoostersPerPlayer = cube.Boosters, RoundsTotal = 2, BestOf = 3, Seed = 5,
            Seats = Enumerable.Range(0, 4).Select(i => new EventSeat { Name = $"Player {i}", IsHuman = i == 0 }).ToList(),
        }, new[] { "me", null, null, null }, new EventRules
        {
            Boosters = _ => new CubeBoosters(cube.Name, cards, cube.BoosterSize, new Random(5)),
            Pick = (pack, picks, random, skill) => limited.Pick(pack, picks, random, skill, null),
            AutoBuild = pool => limited.Build(pool, null, 1, null),
            CheckDeck = (deck, pool) => limited.Check(deck, pool).FirstOrDefault()?.Message,
            Strength = limited.Strength,
            Game = LanternGame.Instance,
            Match = (seed, seats, decks) => content.Setup(new MatchOrder(limited.Format, seed, seats, decks)),
        }, new EventOptions { Clock = clock.Func, Games = new HostOptions { Version = "1", Content = "c" } });
        ev.AddListener(listener);
        ClientIdentity Identity(string token) => new(LanternGame.GameId, "Player 0", token, "1", "c");
        var me = new EventClient(listener.Connect(), Identity("me"), greet: true, clock.Func);
        ev.Start();
        GameClient? game = null;
        string? gameToken = null;
        int picks = 0, games = 0;
        for (int step = 0; step < 100_000 && ev.Event.Stage != EventStage.Finished; step++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(250));
            ev.Poll();
            me.Poll();
            game?.Poll();
            if (me.Event is not { } info) continue;
            if (info.Draft is { Picked: false, Pack.Count: > 0 } draft && picks <= draft.Round * cube.BoosterSize + draft.Pick)
            {
                me.Pick(limited.Pick(draft.Pack, draft.Picks, new Random(1), 1, null));
                picks++;
            }
            if (info is { Stage: EventStage.Building, Ready: false, Deck: null } && info.Pool.Count > 0)
            {
                me.SubmitDeck("mine", limited.Build(info.Pool, null, 1, null).Export());
                me.Ready();
            }
            if (info.GameToken is { } token && token != gameToken)
            {
                gameToken = token;
                games++;
                var match = (LanternRemote)LanternGame.Instance.Online.Join();
                match.Player = new Player(q => LanternComputer.Answer(match.View!, q));
                game = new GameClient(listener.Connect(), Identity(token), match, clock.Func);
            }
            if (info is { Stage: EventStage.Playing, GameToken: null, Ready: false, SecondsLeft: >= 0 }) me.Ready();
        }
        Assert.Equal(EventStage.Finished, ev.Event.Stage);
        Assert.Equal(30, picks);
        Assert.True(games >= 4); // two rounds, the best of three
        Assert.Equal(25, ev.Event.Seats[0].Deck!.Main.Sum(e => e.Count));
        Assert.All(ev.Event.Seats, seat => Assert.Empty(limited.Check(seat.Deck!, seat.Pool)));
        var stolen = DeckList.Parse(content.ReadyDecks[0].Text);
        Assert.Contains(limited.Check(stolen, ev.Event.Seats[0].Pool), i => i.Message.Contains("pool"));
    }
}
