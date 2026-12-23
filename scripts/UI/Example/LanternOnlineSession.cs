// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Games.Example;
using Arcanum.Net.Client;

namespace Arcanum.UI.Example;

/// <summary>A seat of the example game in a match run by a host: the host's views, events and questions, for the board.</summary>
public sealed class LanternOnlineSession : OnlineSession, ILanternTable, ILanternPlayer
{
    private TaskCompletionSource<LanternAnswer>? _waiting;
    private LanternQuestion? _question;
    private LanternView _view;

    private static LanternRemote MatchOf(GameClient client) => (LanternRemote)client.Match;

    /// <summary>Makes the session once the first view of the match arrives.</summary>
    public static void WhenReady(GameClient client, Action<IOnlineSession> ready)
    {
        var match = MatchOf(client);
        void First()
        {
            match.ViewChanged -= First;
            ready(new LanternOnlineSession(client));
        }
        match.ViewChanged += First;
    }

    private LanternOnlineSession(GameClient client) : base(client)
    {
        _view = MatchOf(client).View!;
        WireConnection();
    }

    /// <summary>What this seat sees; after a drop, what it saw last until the host sends the match again.</summary>
    public LanternView View => _view;
    public override bool IsOver => _view.Winner is not null;
    public override object? Question => _question;

    public event Action<LanternEvent>? Happened;

    protected override void Wire(GameClient client)
    {
        var match = MatchOf(client);
        match.Player = this;
        match.ViewChanged += OnView;
        match.HappenedHere += OnHappened;
    }

    protected override void Unwire(GameClient client)
    {
        var match = MatchOf(client);
        match.Player = null;
        match.ViewChanged -= OnView;
        match.HappenedHere -= OnHappened;
    }

    private void OnView()
    {
        _view = MatchOf(Client).View ?? _view;
        RaiseChanged();
    }

    private void OnHappened(LanternEvent e) => Happened?.Invoke(e);

    protected override void QuestionWithdrawn()
    {
        _question = null;
        _waiting = null;
        RaiseChanged();
    }

    async Task<LanternAnswer> ILanternPlayer.AnswerAsync(LanternQuestion question)
    {
        var waiting = _waiting = new TaskCompletionSource<LanternAnswer>();
        if (Presentation is { } presenting) await presenting(); // what happened is shown before asking
        if (_waiting == waiting)
        {
            _question = question;
            RaiseChanged();
        }
        return await waiting.Task;
    }

    public void Answer(LanternAnswer answer)
    {
        if (_question is not { } question || _waiting is not { } waiting || question.Check(answer) is not null) return;
        _question = null;
        _waiting = null;
        waiting.SetResult(answer);
    }

    public void Undo() { } // a match others play in goes on
}
