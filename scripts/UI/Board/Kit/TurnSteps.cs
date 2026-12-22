// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.UI.Board;

/// <summary>A step of a game's turn, as the step bars draw it.</summary>
/// <param name="Id">The game's own number for the step.</param>
/// <param name="Short">Its name on the bar ("M1").</param>
/// <param name="Mark">Its name on the narrow column of the compact board (null: a dot between the named ones).</param>
public sealed record TurnStep(int Id, string Short, string Name, string? Mark = null);

/// <summary>Where the game stops for this player to act.</summary>
public interface ITurnStops
{
    bool HasStop(bool ownTurn, int step);
    void ToggleStop(bool ownTurn, int step);

    /// <summary>Stop every time something could be done.</summary>
    bool FullControl { get; }
    void SetFullControl(bool on);

    event Action? Changed;
}
