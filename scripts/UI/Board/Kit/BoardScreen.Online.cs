// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Net.Protocol;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// A match run by a host, on any game's board: who plays each seat (someone dropped, the computer took over), the
/// connection lost and back, what the host says, and the time left to answer.
/// </summary>
public abstract partial class BoardScreen
{
    /// <summary>The match is run by a host: no new game or undo here; null for one run by this screen.</summary>
    protected IOnlineSession? Hosted { get; private set; }

    private readonly Dictionary<int, (SeatState State, DateTime? Deadline)> _seatStates = new();
    private readonly VBoxContainer _seatPanel = new();
    private readonly Label _connectionLost = BoardStyle.MakeLabel(Loc.T("Connection to the host lost — reconnecting…"), 18, BoardStyle.Attacking);
    private ulong _nextSeatTick;

    /// <summary>A player's name, for what is said about their seat.</summary>
    protected virtual string SeatName(int seat) => "";

    /// <summary>Shows beside a player's name that the computer plays for them, or that they dropped; null: they play.</summary>
    protected virtual void ShowSeatNote(int seat, string? note) { }

    /// <summary>Follows a hosted match; call it before the session starts, and <see cref="ShowSeats"/> once the board shows it.</summary>
    protected void FollowHost(IOnlineSession online)
    {
        Hosted = online;
        if (_newGameItem is not null) _newGameItem.Visible = false;
        online.SeatChanged += OnSeatChanged;
        online.Notice += text => Menu.MenuKit.Toast(this, text);
        online.ConnectionChanged += connected => _connectionLost.Visible = !connected;

        _connectionLost.Visible = false;
        _connectionLost.AnchorLeft = 0.5f; _connectionLost.AnchorRight = 0.5f;
        _connectionLost.GrowHorizontal = GrowDirection.Both;
        _connectionLost.OffsetTop = 14;
        _connectionLost.ZIndex = BoardStyle.Z.Menu - 1;
        AddChild(_connectionLost);
        _seatPanel.AnchorLeft = 0.5f; _seatPanel.AnchorRight = 0.5f;
        _seatPanel.GrowHorizontal = GrowDirection.Both;
        _seatPanel.OffsetTop = 44;
        _seatPanel.ZIndex = BoardStyle.Z.Menu - 1;
        AddChild(_seatPanel);
    }

    protected void ShowSeats()
    {
        if (Hosted is not null) foreach (var status in Hosted.Seats.Values) OnSeatChanged(status);
    }

    private void OnSeatChanged(SeatStatus status)
    {
        DateTime? deadline = status is { State: SeatState.Disconnected, SecondsLeft: >= 0 } ? DateTime.UtcNow.AddSeconds(status.SecondsLeft) : null;
        _seatStates[status.Seat] = (status.State, deadline);
        UpdateSeatNotes();
    }

    /// <summary>Shows who plays each seat beside its name, and lets the host give a dropped player's seat to the computer.</summary>
    private void UpdateSeatNotes()
    {
        if (Hosted is null || !IsInsideTree()) return;
        foreach (var child in _seatPanel.GetChildren()) child.QueueFree();
        foreach (var (seat, (state, deadline)) in _seatStates)
        {
            ShowSeatNote(seat, state switch
            {
                SeatState.Computer => "\U0001F916 " + Loc.C("seat", "computer"),
                SeatState.Disconnected when deadline is { } d => Loc.T($"disconnected · computer in {Math.Max(0, (int)(d - DateTime.UtcNow).TotalSeconds) / 60}:{Math.Max(0, (int)(d - DateTime.UtcNow).TotalSeconds) % 60:00}"),
                SeatState.Disconnected => Loc.C("seat", "disconnected"),
                _ => null,
            });
            if (state != SeatState.Disconnected || !App.Instance.Online.IsHostingGame) continue;
            var button = BoardStyle.MakeButton(Loc.T($"\U0001F916 Let the computer play for {SeatName(seat)} now"), 14);
            int target = seat;
            button.Pressed += () => App.Instance.Online.ReplaceWithComputer(target);
            _seatPanel.AddChild(button);
        }
        Refresh();
    }

    /// <summary>Counts down the time to answer and that of the dropped players; call it every frame.</summary>
    protected void TickSeats()
    {
        if (Hosted is null) return;
        int left = Hosted.DecisionSecondsLeft;
        _decisionTimer.Visible = left >= 0;
        if (left >= 0) _decisionTimer.Text = $"⏱ {left / 60}:{left % 60:00}";
        ShowPanelTabTime(left);
        if (Time.GetTicksMsec() < _nextSeatTick || !_seatStates.Values.Any(s => s.Deadline is not null)) return;
        _nextSeatTick = Time.GetTicksMsec() + 1000;
        UpdateSeatNotes();
    }
}
