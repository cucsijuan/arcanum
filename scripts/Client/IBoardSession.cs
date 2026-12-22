// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.Views;

namespace Arcanum.Client;

/// <summary>
/// What the classic game's board plays: a game run on this device (<see cref="GameSession"/>) or a seat in a game run by a
/// host (<see cref="NetSession"/>). The board only sees views, events filtered for this screen and pending decisions.
/// </summary>
public interface IBoardSession : IMatchSession
{
    /// <summary>The seat shown at the bottom: the person in front of the screen.</summary>
    PlayerId LocalSeat { get; }

    int IMatchSession.Seat => LocalSeat.Value;

    /// <summary>
    /// The game as <paramref name="viewer"/> sees it. A seat in a hosted game only has its own view, whatever the
    /// viewer asked for.
    /// </summary>
    GameView ViewFor(PlayerId viewer);

    /// <summary>The built-in playmat <paramref name="player"/> chose for their side of the table, when this screen knows it.</summary>
    string? PlaymatOf(PlayerId player) => null;

    Decision? CurrentDecision { get; }

    object? IMatchSession.Question => CurrentDecision;

    /// <summary>Stops of the people at this screen.</summary>
    AutoPassPolicy Policy { get; }

    /// <summary>Whether this player's actions are announced on screen (they aren't playing on this screen).</summary>
    bool Announces(PlayerId player);

    /// <summary>Something happened, as the person at this screen may see it.</summary>
    event Action<EventView>? EventRaised;
}
