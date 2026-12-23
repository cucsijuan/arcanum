// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Runtime.Loader;
using Arcanum.Data.Modules;
using Arcanum.Data.Play;
using Arcanum.Games;
using Godot;

namespace Arcanum.Client;

/// <summary>
/// The games that content modules bring: each one's rules are a library in its module (<see cref="ModuleManifest.Code"/>),
/// loaded beside the program's own. It draws nothing: the platform's board shows what it describes (<see cref="ITableGame"/>).
/// </summary>
public static class GameCode
{
    /// <summary>The modules whose library was loaded or refused: a library can't be loaded twice.</summary>
    private static readonly HashSet<string> Tried = new();

    /// <summary>Loads the games of the modules in use that aren't loaded yet, and registers them; whether there were any.</summary>
    public static bool Load()
    {
        bool added = false;
        foreach (var (folder, manifest) in ContentLoader.ModulesInUse())
        {
            if (manifest.Code is null || !Tried.Add(manifest.Id)) continue;
            try
            {
                Load(folder, manifest);
                added = true;
            }
            catch (Exception e) // whatever is wrong with it, the other games go on
            {
                GD.PushWarning($"The game of {manifest.Name} {manifest.Version} couldn't be loaded: {e}");
            }
        }
        return added;
    }

    private static void Load(string folder, ModuleManifest manifest)
    {
        if (ContentModule.Unusable(manifest) is { } why) throw new InvalidDataException(why);
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var file = Path.GetFullPath(Path.Combine(root, manifest.Code!.File));
        if (!file.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException("The library is outside the module's folder.");
        // In the program's own context, so that the interfaces it implements are the program's. Read whole, so that the
        // file isn't held and the module can be replaced while the game runs.
        var context = AssemblyLoadContext.GetLoadContext(typeof(GameCode).Assembly)!;
        using var bytes = new MemoryStream(File.ReadAllBytes(file));
        var library = context.LoadFromStream(bytes);
        var type = library.GetTypes().Single(t => t is { IsClass: true, IsAbstract: false } && typeof(ITableGame).IsAssignableFrom(t));
        var game = (ITableGame)(type.GetProperty("Instance")?.GetValue(null) ?? Activator.CreateInstance(type)!);
        // It can't take another game's place.
        if (game.Id != manifest.Game || GameRegistry.Find(game.Id) is not null) throw new InvalidDataException($"The library's game is '{game.Id}', not '{manifest.Game}'.");
        GameRegistry.Register(game);
        GD.Print($"{game.Name}: {manifest.Name} {manifest.Version}");
    }

    /// <summary>What the player is told before installing a module that brings a program; empty for one that is only content.</summary>
    public static string Notice(ModuleManifest manifest) => manifest.Code is null ? ""
        : "\n\n" + Loc.T("This module brings a program of its own, which can do anything on this device that the game can. Install it only if you trust whoever made it.");
}
