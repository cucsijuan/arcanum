// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Games;
using Arcanum.Games.Cards;
using Arcanum.Games.Online;
using Arcanum.Net.Client;
using Arcanum.Net.Host;
using Arcanum.Net.Protocol;
using Arcanum.Net.Transport;

namespace Arcanum.Net.Tests;

/// <summary>
/// The host and the client with a game that isn't the classic one: each player has the tiles 1 to 5 and secretly plays one
/// each round, the higher tile takes the round, and most rounds win.
/// </summary>
public class OtherGameTests
{
    private sealed record TileSetup(ulong Seed, IReadOnlyList<MatchSeat> Seats) : MatchSetup(Seed, Seats);
    private sealed record TileView(IReadOnlyList<int> Tiles, IReadOnlyList<int> Rounds, bool Over);
    private sealed record TileQuestion(IReadOnlyList<int> Choices);
    private sealed record TilesPlayed(IReadOnlyList<int> Tiles, int You);

    private sealed class Codec : IGameCodec
    {
        public GameData Write<T>(T value) => new(JsonSerializer.Serialize(value));
        public T? Read<T>(GameData data) => JsonSerializer.Deserialize<T>(data.Json);
    }

    private sealed class TileGame : IGameDefinition, IOnlineGame
    {
        public string Id => "tiles";
        public ICardGuide Cards => throw new NotSupportedException();
        public IOnlineGame? Online => this;
        public IMatch CreateMatch(MatchSetup setup) => throw new NotSupportedException();
        public IGameCodec Codec { get; } = new Codec();
        public IHostedMatch Host(MatchSetup setup, IMatchTable table) => new TileMatch(this, (TileSetup)setup, table);
        public IRemoteMatch Join() => new TileRemote();
    }

    private sealed class TileMatch(TileGame game, TileSetup setup, IMatchTable table) : IHostedMatch
    {
        private readonly List<int>[] _tiles = setup.Seats.Select(_ => Enumerable.Range(1, 5).ToList()).ToArray();
        private readonly bool[] _highest = new bool[setup.Seats.Count];
        public readonly int[] Rounds = new int[setup.Seats.Count];

        public IGameDefinition Definition => game;
        public int PlayerCount => setup.Seats.Count;
        public MatchResult? Result { get; private set; }

        public async Task RunAsync(CancellationToken ct = default)
        {
            while (_tiles[0].Count > 0)
            {
                var played = new int[PlayerCount];
                for (int i = 0; i < PlayerCount; i++)
                {
                    int seat = i;
                    played[i] = await table.AskAsync(seat, new SeatQuestion<int>(codec => codec.Write(new TileQuestion(_tiles[seat])),
                        t => _tiles[seat].Contains(t) ? null : "You don't have that tile.", () => Task.FromResult(_tiles[seat][0]))
                    {
                        AlreadySettled = () => (_highest[seat], _tiles[seat].Max()),
                    });
                    _tiles[i].Remove(played[i]);
                }
                if (played.Count(t => t == played.Max()) == 1) Rounds[Array.IndexOf(played, played.Max())]++;
                table.Happened((seat, codec) => codec.Write(new TilesPlayed(played, seat)));
            }
            Result = new MatchResult(Rounds.Select((r, i) => (r, i)).Where(x => x.r == Rounds.Max()).Select(x => x.i).ToList());
        }

        public IGameCodec Connect(int seat) => new Codec();
        public GameData ViewFor(int seat, IGameCodec codec) => codec.Write(new TileView(_tiles[seat], Rounds, Result is not null));
        public void Receive(int seat, GameData message, IGameCodec codec) => _highest[seat] = codec.Read<bool>(message);
    }

    private sealed class TileRemote : IRemoteMatch
    {
        private readonly Codec _codec = new();
        public int Seat = -1;
        public TileView? Seen;
        public Action<GameData>? Send;
        public readonly List<TilesPlayed> Played = new();
        public Func<IReadOnlyList<int>, int> Choose = tiles => tiles[0];
        public int Asked;

        public void Welcome(int seat, Action<GameData> send) => (Seat, Send) = (seat, send);
        public void View(GameData view) => Seen = _codec.Read<TileView>(view);
        public void Happened(GameData happened) => Played.Add(_codec.Read<TilesPlayed>(happened)!);

        public Task<GameData> AnswerAsync(GameData question)
        {
            Asked++;
            return Task.FromResult(_codec.Write(Choose(_codec.Read<TileQuestion>(question)!.Choices)));
        }
    }

    private static readonly TileGame Tiles = new();

    private sealed class Table
    {
        public readonly InMemoryListener Listener = new();
        public readonly GameHost Host;
        public readonly List<(GameClient Client, TileRemote Match)> Players = new();
        public readonly FakeClock Clock = new();

        public Table(HostOptions? options = null, bool computer = false)
        {
            var seats = new[] { new MatchSeat("One", SeatKind.Person), new MatchSeat("Two", computer ? SeatKind.Computer : SeatKind.Person) };
            Host = new GameHost(Tiles, new TileSetup(1, seats), (options ?? new HostOptions()) with { Clock = Clock.Func });
            Host.AddListener(Listener);
        }

        public (GameClient Client, TileRemote Match) Join(int seat, string game = "tiles")
        {
            var match = new TileRemote();
            var client = new GameClient(Listener.Connect(), new ClientIdentity(game, $"P{seat}", Host.TokenOf(seat), "", ""), match, Clock.Func);
            Players.Add((client, match));
            return (client, match);
        }

        public void Steps(int count = 100)
        {
            for (int i = 0; i < count; i++)
            {
                Host.Poll();
                foreach (var (client, _) in Players) client.Poll();
            }
        }
    }

    [Fact]
    public void AnotherGameIsPlayedOverTheNetwork()
    {
        var table = new Table();
        var one = table.Join(0).Match;
        var (client, two) = table.Join(1);
        bool cheated = false;
        var refused = new List<string>();
        client.AnswerRefused += refused.Add;
        // Seat 1 first tries a tile that doesn't exist, then plays the next higher one than seat 0 whenever it can.
        two.Choose = tiles => cheated ? tiles.FirstOrDefault(t => t > 5 - tiles.Count + 1, tiles[0]) : (cheated = true) ? 99 : 0;
        table.Host.Start();
        table.Steps();
        Assert.Equal(new[] { "You don't have that tile." }, refused);
        Assert.Equal((0, 1), (one.Seat, two.Seat));
        Assert.True(one.Seen!.Over && two.Seen!.Over);
        Assert.Equal(new[] { 1 }, table.Host.Match.Result!.Winners);
        Assert.Equal(new[] { 1, 4 }, two.Seen.Rounds);
        Assert.Equal(5, one.Played.Count);
        Assert.All(two.Played, p => Assert.Equal(1, p.You)); // each seat gets its own
    }

    [Fact]
    public void ItsRecordResumesItsMessagesArriveAndTheComputerPlays()
    {
        var table = new Table(computer: true);
        var (_, person) = table.Join(0);
        table.Steps(5);
        person.Send!(new Codec().Write(true)); // "always my highest tile": nothing is asked any more
        table.Steps(5);
        table.Host.Start();
        table.Steps();
        Assert.Equal(0, person.Asked);
        Assert.Equal(new[] { 5, 1 }, person.Played[0].Tiles);
        Assert.Equal(10, table.Host.Answers.Count);

        // Saved in the middle and resumed (as text, the way a save keeps it).
        var saved = JsonSerializer.Deserialize<List<RecordedAnswer>>(JsonSerializer.Serialize(table.Host.Answers.Take(4)));
        var resumed = new Table(new HostOptions { Replay = saved }, computer: true);
        var (_, back) = resumed.Join(0);
        back.Choose = t => t.Max();
        resumed.Host.Start();
        resumed.Steps();
        Assert.Equal(3, back.Asked);
        Assert.Equal(table.Host.Answers, resumed.Host.Answers);
    }

    [Fact]
    public void PlayersOfADifferentGameAreRefused()
    {
        var table = new Table();
        var (client, _) = table.Join(0, game: "classic");
        table.Steps(5);
        Assert.Contains("different game", client.RejectedReason);
        Assert.False(client.IsConnected);
    }
}
