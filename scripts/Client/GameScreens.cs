// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games;
using Arcanum.Games.Classic;
using Arcanum.Games.Example;

namespace Arcanum.Client;

/// <summary>The screens each game brings, by the game's id: a game registers its board's scene beside its rules.</summary>
public static class GameScreens
{
    private static readonly Dictionary<string, string> Boards = new()
    {
        [ClassicGame.Instance.Id] = "res://scenes/game_board/GameBoard.tscn",
        [LanternGame.Instance.Id] = "res://scenes/example/LanternBoard.tscn",
    };

    /// <summary>Sets the scene a game is played on; its root is a <see cref="Arcanum.UI.Board.BoardScreen"/>.</summary>
    public static void Register(string gameId, string boardScene) => Boards[gameId] = boardScene;

    /// <summary>The scene <paramref name="game"/> is played on.</summary>
    public static string BoardOf(IGameDefinition game) =>
        Boards.TryGetValue(game.Id, out var scene) ? scene : throw new InvalidOperationException($"The game '{game.Id}' has no board.");

    /// <summary>Whether a scene is some game's board.</summary>
    public static bool IsBoard(string scene) => Boards.ContainsValue(scene);
}
