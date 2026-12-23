// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games;
using Arcanum.Games.Classic;
using Arcanum.Games.Example;
using Arcanum.Net.Client;
using Arcanum.UI.Board;
using Arcanum.UI.Example;
using Godot;

namespace Arcanum.Client;

/// <summary>What a game brings to this client beside its rules.</summary>
/// <param name="Board">The scene it is played on; its root is a <see cref="BoardScreen"/>.</param>
/// <param name="Joined">
/// Makes the session of a seat in a match run by a host, once the match's first view arrives (it is given to the action);
/// null for a game that isn't played online.
/// </param>
/// <param name="Face">
/// A card as the deck screens draw it, in the printing asked for (set and collector number; null: the usual one), foil when asked and made so.
/// </param>
public sealed record GameScreen(string Board, Action<GameClient, Action<IOnlineSession>>? Joined, Func<CardListing, string?, string?, bool, CardFace> Face)
{
    /// <summary>The illustration's place in a card's picture (left, top, width, height, as parts of it): what stands for a deck in the lists.</summary>
    public Rect2 Art { get; init; } = new(0.08f, 0.11f, 0.84f, 0.44f);

    /// <summary>Makes the board when <see cref="Board"/> is <see cref="BroughtBoard.Scene"/>: a module has no scenes of its own.</summary>
    public Func<BoardScreen>? Make { get; init; }
}

/// <summary>
/// A game whose rules and screens come in a content module next to this checkout: its client folder is compiled into this
/// program (Arcanum.csproj), and each class like this in it is found and registered at the start.
/// </summary>
public interface IBroughtGame
{
    Arcanum.Data.Play.IPlayableGame Game { get; }
    GameScreen Screen { get; }
}

/// <summary>The screens each game brings, by the game's id: a game registers them beside its rules.</summary>
public static class GameScreens
{
    private static readonly Dictionary<string, GameScreen> Screens = new()
    {
        [ClassicGame.Instance.Id] = new("res://scenes/game_board/GameBoard.tscn", NetSession.WhenReady, ClassicFaces.Listed),
        [LanternGame.Instance.Id] = new("res://scenes/example/LanternBoard.tscn", LanternOnlineSession.WhenReady, (card, _, _, _) => LanternFaces.Of(new CardSeen(-1, card.Name))),
    };

    /// <summary>Registers the games that content modules bring, with their screens.</summary>
    public static void RegisterBrought()
    {
        foreach (var type in typeof(GameScreens).Assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IBroughtGame).IsAssignableFrom(t)))
        {
            var brought = (IBroughtGame)Activator.CreateInstance(type)!;
            GameRegistry.Register(brought.Game);
            Register(brought.Game.Id, brought.Screen);
        }
    }

    public static void Register(string gameId, GameScreen screen) => Screens[gameId] = screen;

    public static GameScreen Of(IGameDefinition game) =>
        Screens.TryGetValue(game.Id, out var screen) ? screen : throw new InvalidOperationException($"The game '{game.Id}' has no screens.");

    /// <summary>The scene <paramref name="game"/> is played on.</summary>
    public static string BoardOf(IGameDefinition game) => Of(game).Board;

    /// <summary>Whether a scene is some game's board.</summary>
    public static bool IsBoard(string scene) => Screens.Values.Any(s => s.Board == scene);
}
