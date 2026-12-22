// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Client;

/// <summary>
/// What every game's board plays, whatever its rules: a match run on this device or a seat in one run by a host. Each game
/// extends it with its own views, events and questions (<see cref="IBoardSession"/> is the classic game's).
/// </summary>
public interface IMatchSession
{
    int PlayerCount { get; }

    /// <summary>The seat shown at the bottom: the person in front of the screen.</summary>
    int Seat { get; }

    /// <summary>The question waiting for this screen's answer, of the game's own kind; null while there is none.</summary>
    object? Question { get; }

    /// <summary>Show every hidden card (deck-test / hotseat mode).</summary>
    bool RevealAll { get; }

    /// <summary>Some players act without a question on this screen, so the board follows events to redraw.</summary>
    bool FollowsOthers { get; }

    /// <summary>Rebuilding an earlier position (undo): events aren't animated.</summary>
    bool IsReplaying { get; }

    bool CanUndo { get; }

    /// <summary>Waits until the board has finished presenting recent events (set by the board).</summary>
    Func<Task>? Presentation { get; set; }

    /// <summary>The board should redraw: a question is pending, the view changed or the match ended.</summary>
    event Action? Changed;

    event Action<Exception>? Failed;

    void Start();

    /// <summary>Called every frame (network sessions handle their messages here).</summary>
    void Poll();

    /// <summary>The screen is closing: leave the match.</summary>
    void Leave();
}
