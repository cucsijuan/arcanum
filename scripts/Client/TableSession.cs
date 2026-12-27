// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games;
using Arcanum.Games.Table;
using Arcanum.Net.Client;

namespace Arcanum.Client;

/// <summary>What the platform's board (<see cref="UI.Board.TableBoard"/>) needs of a match, played here or run by a host.</summary>
public interface ITableSession : IMatchSession
{
    /// <summary>The match as this seat sees it, of the game's own kind.</summary>
    object View { get; }

    event Action<object>? Happened;

    /// <summary>Answers the pending question; an answer it doesn't take is ignored.</summary>
    /// <param name="settles">What the player settles with it for the questions to come (<see cref="TableButton.Settles"/>).</param>
    void Answer(IReadOnlyList<int> answer, int? settles = null);

    void Undo();
}

/// <summary>
/// A match on this device: it waits for the person's answers and keeps them, so a decision is taken back by playing the
/// match again from its seed up to there. The match runs on the main thread; it only waits, never blocks.
/// </summary>
public sealed class TableSession : ITableSession
{
    private readonly IGameDefinition _game;
    private readonly ITable _table;
    private readonly Arcanum.Games.MatchSetup _setup;
    private readonly List<IReadOnlyList<int>> _answers = new();

    /// <summary>The question of each answer, and whether the person gave it.</summary>
    private readonly List<(object Question, bool Own)> _asked = new();
    private int _replayed;
    private int? _settled;
    private bool _left;
    private IWatchedMatch _match = null!;
    private TaskCompletionSource<IReadOnlyList<int>>? _waiting;

    /// <param name="setup">The match; its first person is the one at this screen, whose answers come from the board.</param>
    public TableSession(IGameDefinition game, ITable table, Arcanum.Games.MatchSetup setup)
    {
        (_game, _table) = (game, table);
        Seat = setup.Seats.TakeWhile(s => s.Kind != SeatKind.Person).Count();
        var input = table.Input(AnswerAsync);
        _setup = setup with { Seats = setup.Seats.Select((s, i) => i == Seat ? s with { Input = input } : s).ToList() };
    }

    public int PlayerCount => _setup.Seats.Count;
    public int Seat { get; }
    public object? Question { get; private set; }
    public bool RevealAll => false;
    public bool FollowsOthers => true;
    public bool IsReplaying { get; private set; }
    public Func<Task>? Presentation { get; set; }

    public event Action? Changed;
    public event Action<Exception>? Failed;
    public event Action<object>? Happened;

    public object View => _match.Seen(Seat);

    public void Start() => _ = PlayAsync(again: false);

    /// <summary>Plays the match from the seed; the answers already given are given again at once.</summary>
    /// <param name="again">What comes before the next question was seen already: it isn't shown.</param>
    private async Task PlayAsync(bool again)
    {
        _waiting = null;
        Question = null;
        _replayed = 0;
        IsReplaying = again;
        IWatchedMatch match = null!;
        try
        {
            match = _match = (IWatchedMatch)_game.CreateMatch(_setup with
            {
                ComputerPace = async () =>
                {
                    if (IsReplaying) return;
                    Changed?.Invoke();
                    await PresentAsync();
                    // A match taken back or left stops here for good: nobody waits for it any more.
                    if (_left || _match != match) await new TaskCompletionSource().Task;
                },
            });
            match.Watch(e => { if (_match == match) Happened?.Invoke(e); });
            await match.RunAsync();
            await PresentAsync();
            if (_match == match && !_left) Changed?.Invoke();
        }
        catch (Exception e)
        {
            Failed?.Invoke(e);
        }
    }

    private Task PresentAsync() => Presentation?.Invoke() ?? Task.CompletedTask;

    private async Task<IReadOnlyList<int>> AnswerAsync(object question)
    {
        if (_replayed < _answers.Count) return _answers[_replayed++];
        IsReplaying = false;
        var match = _match;
        await PresentAsync();
        if (_left || _match != match) return await new TaskCompletionSource<IReadOnlyList<int>>().Task;
        if (_table.Settled(View, question, _settled) is { } only) return Keep(question, only, own: false);
        var waiting = _waiting = new TaskCompletionSource<IReadOnlyList<int>>();
        Question = question;
        Changed?.Invoke();
        return await waiting.Task;
    }

    private IReadOnlyList<int> Keep(object question, IReadOnlyList<int> answer, bool own)
    {
        _answers.Add(answer);
        _asked.Add((question, own));
        _replayed = _answers.Count;
        return answer;
    }

    public void Answer(IReadOnlyList<int> answer, int? settles = null)
    {
        if (Question is not { } question || _waiting is not { } waiting || !_table.Takes(question, answer)) return;
        if (settles is not null) _settled = settles;
        Question = null;
        _waiting = null;
        waiting.SetResult(Keep(question, answer, own: true));
    }

    public bool CanUndo => Question is not null && _asked.Any(a => a.Own);

    /// <summary>Takes back the last decision; what was only a part of it goes back with it.</summary>
    public void Undo()
    {
        if (!CanUndo) return;
        int keep = _answers.Count - 1;
        while (keep > 0 && (!_asked[keep].Own || _table.IsPart(_asked[keep].Question))) keep--;
        _answers.RemoveRange(keep, _answers.Count - keep);
        _asked.RemoveRange(keep, _asked.Count - keep);
        _settled = null;
        _ = PlayAsync(again: true);
    }

    public void Poll() { }

    public void Leave() => _left = true;
}

/// <summary>A seat in a match run by a host: the host's views, events and questions, for the platform's board.</summary>
public sealed class TableOnlineSession : OnlineSession, ITableSession
{
    private readonly ITable _table;
    private TaskCompletionSource<IReadOnlyList<int>>? _waiting;
    private object? _question;
    private object _view;
    private int? _settled;

    private static IWatchedRemote MatchOf(GameClient client) => (IWatchedRemote)client.Match;

    /// <summary>Makes the session once the first view of the match arrives.</summary>
    public static void WhenReady(ITable table, GameClient client, Action<IOnlineSession> ready) =>
        FirstViewOf(client, () => ready(new TableOnlineSession(table, client)));

    private static void FirstViewOf(GameClient client, Action then)
    {
        var match = MatchOf(client);
        void First()
        {
            match.ViewChanged -= First;
            then();
        }
        match.ViewChanged += First;
    }

    protected override void OnFirstView(GameClient client, Action then) => FirstViewOf(client, then);

    private TableOnlineSession(ITable table, GameClient client) : base(client)
    {
        _table = table;
        _view = MatchOf(client).Seen!;
        WireConnection();
    }

    /// <summary>What this seat sees; after a drop, what it saw last until the host sends the match again.</summary>
    public object View => _view;
    public override bool IsOver => _over;
    private bool _over;
    public override object? Question => _question;

    public event Action<object>? Happened;

    protected override void Wire(GameClient client)
    {
        var match = MatchOf(client);
        match.Follow(e => Happened?.Invoke(e), AnswerAsync);
        match.ViewChanged += OnView;
        See(match);
    }

    protected override void Unwire(GameClient client)
    {
        var match = MatchOf(client);
        match.Follow(null, null);
        match.ViewChanged -= OnView;
    }

    private void OnView()
    {
        See(MatchOf(Client));
        RaiseChanged();
    }

    private void See(IWatchedRemote match)
    {
        _view = match.Seen ?? _view;
        _over = _table.Describe(new TableMoment(_view, null, Seat, Array.Empty<int>())).Winners is not null;
    }

    protected override void QuestionWithdrawn()
    {
        _question = null;
        _waiting = null;
        RaiseChanged();
    }

    private async Task<IReadOnlyList<int>> AnswerAsync(object question)
    {
        var waiting = _waiting = new TaskCompletionSource<IReadOnlyList<int>>();
        if (Presentation is { } presenting) await presenting(); // what happened is shown before asking
        if (_waiting != waiting) return await waiting.Task;
        if (_table.Settled(_view, question, _settled) is { } only)
        {
            _waiting = null;
            return only;
        }
        _question = question;
        RaiseChanged();
        return await waiting.Task;
    }

    public void Answer(IReadOnlyList<int> answer, int? settles = null)
    {
        if (_question is not { } question || _waiting is not { } waiting || !_table.Takes(question, answer)) return;
        if (settles is not null) _settled = settles;
        _question = null;
        _waiting = null;
        waiting.SetResult(answer);
    }

    public void Undo() { } // a match others play in goes on
}
