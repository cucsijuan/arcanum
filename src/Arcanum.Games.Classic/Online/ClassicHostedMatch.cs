// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots.Simulation;
using Arcanum.Engine;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Views;
using Arcanum.Games.Online;

namespace Arcanum.Games.Classic.Online;

/// <summary>The classic game over the network: <see cref="ClassicHostedMatch"/> on the host, <see cref="ClassicRemote"/> on each player's device.</summary>
public sealed class ClassicOnline : IOnlineGame
{
    internal static ClassicOnline Instance { get; } = new();

    public IGameCodec Codec { get; } = new ClassicCodec();

    public IHostedMatch Host(MatchSetup setup, IMatchTable table) => setup is ClassicSetup classic
        ? new ClassicHostedMatch(classic, table)
        : throw new ArgumentException($"The {ClassicGame.GameId} game plays a {nameof(ClassicSetup)}, not a {setup.GetType().Name}.", nameof(setup));

    public IRemoteMatch Join() => new ClassicRemote();
}

/// <summary>
/// A match of the classic game run by a host: the engine's <see cref="Engine.Game"/>, every seat asking through the host's
/// table. Each player receives their own view and the events filtered for them, with card ids of their own.
/// </summary>
public sealed class ClassicHostedMatch : IHostedMatch
{
    private readonly IMatchTable _table;
    private readonly List<ClassicSeat> _seats;

    internal ClassicSetup Setup { get; }

    public int? TimeCalledAt => Game.TimeCalledAt;
    public void CallTime(int? turn = null) => Game.CallTime(turn);

    /// <summary>The record of the game the computer's search plays on from (with <see cref="ClassicSetup.Search"/>).</summary>
    internal GameRecording? Recording { get; }

    internal ClassicHostedMatch(ClassicSetup setup, IMatchTable table)
    {
        if (setup.Decks.Count != setup.Seats.Count)
            throw new ArgumentException($"{setup.Seats.Count} seats but {setup.Decks.Count} decks.", nameof(setup));
        Setup = setup;
        _table = table;
        _seats = setup.Seats.Select((s, i) => new ClassicSeat(this, table, i, s.ComputerLevel)).ToList();
        IReadOnlyList<PlayerSetup> setups = setup.Seats.Select((s, i) =>
            new PlayerSetup(s.Name, setup.WrapController?.Invoke(i, _seats[i]) ?? _seats[i], setup.Decks[i].Cards, setup.Decks[i].Commanders, setup.Decks[i].Sideboard)).ToList();
        if (setup.Search is { } search)
        {
            // The computer's search rebuilds or copies this game: every seat's answers are recorded from the start.
            (Recording, var recorded) = GameRecording.Record(setup.Config, setups, setup.Prepare, search.Candidates);
            setups = recorded;
        }
        Game = new Game(setup.Config, setups) { TokenPicture = setup.TokenPicture, Breathe = async () => await Task.Yield() };
        if (Recording is not null) Recording.Live = () => Game;
        foreach (var seat in _seats) seat.Play(Game);
        Game.EventRaised += OnEvent;
        Game.KnowledgeLost += ForgetHiddenLibraryCards;
        setup.Prepare?.Invoke(Game);
    }

    public IGameDefinition Definition => ClassicGame.Instance;

    /// <summary>The engine's game, all of it: only for the host.</summary>
    public Game Game { get; }

    public int PlayerCount => Game.State.Players.Count;

    public Task RunAsync(CancellationToken ct = default) => Game.RunAsync(ct);

    public MatchResult? Result => ClassicMatch.ResultOf(Game);

    public IGameCodec Connect(int seat) => _seats[seat].Connect();

    public GameData ViewFor(int seat, IGameCodec codec) => codec.Write(Game.ViewFor(_seats[seat].Id));

    public void Receive(int seat, GameData message, IGameCodec codec)
    {
        if (codec.Read<Stops>(message) is { OwnTurn: not null, OpponentTurn: not null } stops) _seats[seat].ApplyStops(stops);
    }

    private bool _inLoop;

    private void OnEvent(GameEvent e)
    {
        int tax = Game.Config.Commander?.TaxPerCast ?? 0;
        // The rounds of a loop's shortcut aren't told one by one (the board doesn't show them): the view tells what came of them.
        if (e is LoopEnded or GameEnded or StepBegan) _inLoop = false;
        bool told = !_inLoop || e is PlayerLost or LoopAnswered;
        if (e is LoopProposed) _inLoop = true;
        if (told) _table.Happened((seat, codec) => codec.Write(EventViews.Build(Game.State, e, new PlayerId(seat), revealAll: false, tax)));
        ForgetHiddenLibraryCards();
    }

    /// <summary>
    /// A card in a library keeps its id only for the players who know it there (see <see cref="Engine.State.Card.KnownTo"/>):
    /// for everyone else it becomes a new, unknown object, so no one can follow a card into a library, through a shuffle,
    /// or through an order they didn't see.
    /// </summary>
    private void ForgetHiddenLibraryCards()
    {
        foreach (var player in Game.State.Players)
            foreach (var id in player.Library)
            {
                var card = Game.State.GetCard(id);
                foreach (var seat in _seats)
                    if (!card.IsVisibleTo(seat.Id)) seat.Aliases.Forget(id.Value);
            }
    }
}
