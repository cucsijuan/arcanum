// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Games.Online;
using Arcanum.Games.Table;

namespace Arcanum.Games.Example;

/// <summary>
/// The game over the network: the same match, asked through the host's table. Its views and questions are plain records, so
/// one JSON codec does for everything; ids need no disguise because hidden cards are never sent (a game that shows them face
/// down uses <see cref="CardAliases"/>).
/// </summary>
public sealed class LanternOnline : IOnlineGame
{
    public static LanternOnline Instance { get; } = new();

    private LanternOnline() { }

    private sealed class JsonCodec : IGameCodec
    {
        public GameData Write<T>(T value) => new(JsonSerializer.Serialize(value));
        public T? Read<T>(GameData data) => JsonSerializer.Deserialize<T>(data.Json);
    }

    public IGameCodec Codec { get; } = new JsonCodec();

    public IHostedMatch Host(MatchSetup setup, IMatchTable table) => new Hosted(LanternGame.Of(setup), table, Codec);

    public IRemoteMatch Join() => new LanternRemote(Codec);

    private sealed class Hosted : IHostedMatch
    {
        private readonly LanternMatch _match;
        private readonly IGameCodec _codec;

        public Hosted(LanternSetup setup, IMatchTable table, IGameCodec codec)
        {
            _codec = codec;
            _match = new LanternMatch(LanternGame.Instance, setup, (seat, question) => table.AskAsync(seat, new SeatQuestion<LanternAnswer>(
                c => c.Write(question), question.Check, () => Task.FromResult(LanternComputer.Answer(_match!.ViewFor(seat), question)))));
            _match.Happened += happened => table.Happened((_, c) => c.Write(happened));
        }

        public IGameDefinition Definition => _match.Definition;
        public int PlayerCount => _match.PlayerCount;
        public MatchResult? Result => _match.Result;
        public Task RunAsync(CancellationToken ct = default) => _match.RunAsync(ct);

        public IGameCodec Connect(int seat) => _codec;
        public GameData ViewFor(int seat, IGameCodec codec) => codec.Write(_match.ViewFor(seat));
        public void Receive(int seat, GameData message, IGameCodec codec) { } // the game has no settings of its own
    }
}

/// <summary>A player's side of an online match: what their seat sees, and their answers from <see cref="Player"/>.</summary>
public sealed class LanternRemote(IGameCodec codec) : IWatchedRemote
{
    public int Seat { get; private set; } = -1;

    /// <summary>The match as this seat sees it; null until the first view arrives.</summary>
    public LanternView? View { get; private set; }

    /// <summary>Who answers: the screen.</summary>
    public ILanternPlayer? Player { get; set; }

    public event Action? ViewChanged;
    public event Action<LanternEvent>? HappenedHere;

    object? IWatchedRemote.Seen => View;

    private Action<object>? _told;

    public void Follow(Action<object>? told, Func<object, Task<IReadOnlyList<int>>>? answer)
    {
        _told = told;
        Player = answer is null ? null : new LanternTable.Answers(answer);
    }

    public void Welcome(int seat, Action<GameData> send) => Seat = seat;

    void IRemoteMatch.View(GameData view)
    {
        View = codec.Read<LanternView>(view);
        ViewChanged?.Invoke();
    }

    public void Happened(GameData happened)
    {
        if (codec.Read<LanternEvent>(happened) is not { } e) return;
        HappenedHere?.Invoke(e);
        _told?.Invoke(e);
    }

    public async Task<GameData> AnswerAsync(GameData question)
    {
        var asked = codec.Read<LanternQuestion>(question) ?? throw new JsonException("Not a question of this game.");
        return codec.Write(await (Player ?? throw new InvalidOperationException("Nobody answers for this seat.")).AnswerAsync(asked));
    }
}
