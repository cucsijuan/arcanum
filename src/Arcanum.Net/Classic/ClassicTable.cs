// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots;
using Arcanum.Engine;
using Arcanum.Engine.Cards;
using Arcanum.Games;
using Arcanum.Games.Classic;
using Arcanum.Games.Classic.Online;
using Arcanum.Net.Host;

namespace Arcanum.Net.Classic;

/// <param name="IsComputer">Played by the computer from the start (no person will connect to it).</param>
/// <param name="Token">The secret the player uses to take the seat; null makes a new one.</param>
public sealed record HostSeat(string Name, IReadOnlyList<CardDefinition> Deck, IReadOnlyList<CardDefinition>? Commanders = null, bool IsComputer = false,
    string? Token = null, IReadOnlyList<CardDefinition>? Sideboard = null);

/// <summary>
/// A classic game hosted straight from its cards, without the game's content (the tests' games): what its games share, and
/// how they are made. Lobbies and events make theirs from the game's content.
/// </summary>
public sealed record ClassicTable
{
    /// <summary>Optional pause before each visible computer action, so players can follow it.</summary>
    public Func<Task>? ComputerPace { get; init; }

    /// <summary>
    /// The computer thinks ahead on the seats it plays (<see cref="Bots.BotController.Search"/>) with these settings; null:
    /// it plays by its rules of thumb alone. The game is then recorded from the start, every seat's answers.
    /// </summary>
    public ClassicSearch? ComputerSearch { get; init; }

    /// <summary>
    /// Every card name of the content, for choices of "a card name" (rule 201.3, <see cref="GameConfig.CardNames"/>). Null:
    /// only names the chooser knows of are offered.
    /// </summary>
    public IReadOnlyList<string>? CardNames { get; init; }

    /// <summary>The nonbasic land card names among them (<see cref="GameConfig.NonbasicLandNames"/>).</summary>
    public IReadOnlyList<string>? NonbasicLandNames { get; init; }

    /// <summary>The creature card names among them (<see cref="GameConfig.CreatureCardNames"/>).</summary>
    public IReadOnlyList<string>? CreatureCardNames { get; init; }

    /// <summary>The artifact card names among them (<see cref="GameConfig.ArtifactCardNames"/>).</summary>
    public IReadOnlyList<string>? ArtifactCardNames { get; init; }

    /// <summary>The dungeon cards of the content (<see cref="GameConfig.Dungeons"/>).</summary>
    public IReadOnlyList<CardDefinition>? Dungeons { get; init; }

    /// <summary>A game's settings with this content's names; the format's come on top.</summary>
    public GameConfig Config(ulong seed) => new()
    {
        Seed = seed, CardNames = CardNames, NonbasicLandNames = NonbasicLandNames, CreatureCardNames = CreatureCardNames, ArtifactCardNames = ArtifactCardNames, Dungeons = Dungeons,
    };

    public GameHost Host(GameConfig config, IReadOnlyList<HostSeat> seats, HostOptions? options = null) =>
        new(ClassicGame.Instance,
            new ClassicSetup(config, seats.Select(s => new MatchSeat(s.Name, s.IsComputer ? SeatKind.Computer : SeatKind.Person, ComputerLevel: BotLevel.Expert)).ToList(),
                seats.Select(s => new ClassicDeck(s.Deck, s.Commanders, s.Sideboard)).ToList()) { ComputerPace = ComputerPace, Search = ComputerSearch },
            options, seats.Select(s => s.Token).ToList());
}

public static class ClassicHosting
{
    /// <summary>The engine's game of a host playing the classic game.</summary>
    public static Game ClassicGame(this GameHost host) => ((ClassicHostedMatch)host.Match).Game;
}
