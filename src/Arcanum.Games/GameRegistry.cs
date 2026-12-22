// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games;

/// <summary>The games this build of Arcanum can play.</summary>
public static class GameRegistry
{
    private static readonly List<IGameDefinition> Registered = new();

    /// <summary>The games added so far, in the order they were added.</summary>
    public static IReadOnlyList<IGameDefinition> All
    {
        get { lock (Registered) return Registered.ToList(); }
    }

    /// <summary>Adds a game; a game with the same id is replaced.</summary>
    public static void Register(IGameDefinition game)
    {
        lock (Registered)
        {
            Registered.RemoveAll(g => g.Id == game.Id);
            Registered.Add(game);
        }
    }

    /// <summary>The game with this id, or null when this build doesn't have it.</summary>
    public static IGameDefinition? Find(string id)
    {
        lock (Registered) return Registered.FirstOrDefault(g => g.Id == id);
    }
}
