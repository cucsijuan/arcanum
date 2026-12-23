// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Games;
using Arcanum.Games.Example;

namespace Arcanum.UI.Example;

/// <summary>What the example game's board needs of a match, played here or run by a host.</summary>
public interface ILanternTable : IMatchSession
{
    /// <summary>The match as this seat sees it.</summary>
    LanternView View { get; }

    event Action<LanternEvent>? Happened;

    /// <summary>Answers the pending question; an answer it doesn't take is ignored.</summary>
    void Answer(LanternAnswer answer);

    void Undo();
}

/// <summary>
/// A match of the example game against the computer, for its board: it waits for the person's answers and keeps them, so a
/// decision is taken back by playing the match again from its seed up to there. The match runs on the main thread; it only
/// waits, never blocks.
/// </summary>
public sealed class LanternSession : ILanternTable, ILanternPlayer
{
    private readonly LanternSetup _setup;
    private readonly List<LanternAnswer> _answers = new();
    /// <summary>How many of <see cref="_answers"/> the match being rebuilt still has to be given; negative: none.</summary>
    private int _replayed;
    private bool _left;
    private LanternMatch _match = null!;
    private TaskCompletionSource<LanternAnswer>? _waiting;
    /// <summary>The questions answered, to know how far taking back goes.</summary>
    private readonly List<LanternQuestion> _asked = new();

    /// <param name="setup">The match; its first person is the one at this screen, whose answers come from the board.</param>
    public LanternSession(LanternSetup setup)
    {
        Seat = setup.Seats.TakeWhile(s => s.Kind != SeatKind.Person).Count();
        _setup = setup with { Seats = setup.Seats.Select((s, i) => i == Seat ? s with { Input = this } : s).ToList() };
    }

    public int PlayerCount => 2;
    public int Seat { get; }
    public object? Question { get; private set; }
    public bool RevealAll => false;
    public bool FollowsOthers => true;
    public bool IsReplaying { get; private set; }
    public Func<Task>? Presentation { get; set; }

    public event Action? Changed;
    public event Action<Exception>? Failed;
    public event Action<LanternEvent>? Happened;

    public LanternView View => _match.ViewFor(Seat);

    public void Start() => _ = PlayAsync();

    /// <summary>Plays a new match from the seed; the answers already given are given again at once.</summary>
    private async Task PlayAsync()
    {
        _waiting = null;
        Question = null;
        _asked.Clear();
        _replayed = 0;
        IsReplaying = _answers.Count > 0;
        LanternMatch match = null!;
        // A match taken back or left stops here for good: nobody waits for it any more.
        Task Current(Task task) => _left || _match != match ? new TaskCompletionSource().Task : task;
        match = _match = (LanternMatch)LanternGame.Instance.CreateMatch(_setup with
        {
            ComputerPace = async () =>
            {
                if (IsReplaying) return;
                Changed?.Invoke();
                await PresentAsync();
                await Current(Task.CompletedTask);
            },
        });
        match.Happened += e => { if (_match == match) Happened?.Invoke(e); };
        try
        {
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

    async Task<LanternAnswer> ILanternPlayer.AnswerAsync(LanternQuestion question)
    {
        _asked.Add(question);
        if (_replayed < _answers.Count) return _answers[_replayed++];
        IsReplaying = false;
        var match = _match;
        await PresentAsync();
        if (_left || _match != match) return await new TaskCompletionSource<LanternAnswer>().Task;
        var waiting = _waiting = new TaskCompletionSource<LanternAnswer>();
        Question = question;
        Changed?.Invoke();
        return await waiting.Task;
    }

    /// <summary>Answers the pending question; an answer it doesn't take is ignored.</summary>
    public void Answer(LanternAnswer answer)
    {
        if (Question is not LanternQuestion question || _waiting is not { } waiting || question.Check(answer) is not null) return;
        Question = null;
        _waiting = null;
        _answers.Add(answer);
        _replayed = _answers.Count;
        waiting.SetResult(answer);
    }

    public bool CanUndo => Question is not null && _answers.Count > 0;

    /// <summary>Takes back the last card played, strike, guard or end of turn, with its payment.</summary>
    public void Undo()
    {
        if (!CanUndo) return;
        int keep = _answers.Count - 1;
        while (keep > 0 && _asked[keep] is PayQuestion) keep--;
        _answers.RemoveRange(keep, _answers.Count - keep);
        _ = PlayAsync();
    }

    public void Poll() { }

    public void Leave() => _left = true;
}
