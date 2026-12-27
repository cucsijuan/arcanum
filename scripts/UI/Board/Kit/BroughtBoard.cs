// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>The scene a content module's game is played on: it holds the board the module makes (<see cref="GameScreen.Make"/>).</summary>
public partial class BroughtBoard : Control
{
    public const string Scene = "res://scenes/game_board/BroughtBoard.tscn";

    public override void _Ready()
    {
        var board = GameScreens.Of(App.Game).Make!();
        board.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(board);
    }
}
