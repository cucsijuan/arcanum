// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots;
using Arcanum.Bots.Simulation;
using Arcanum.Data.CardData;
using Arcanum.Data.Localization;
using Arcanum.Data.Play;
using Arcanum.Engine;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Games.Cards;
using Arcanum.Games.Online;

namespace Arcanum.Games.Classic;

/// <summary>The game Arcanum started with, played by <see cref="Game"/> (src/Arcanum.Engine), through the game contract.</summary>
public sealed class ClassicGame : IPlayableGame
{
    public const string GameId = "classic";

    public static ClassicGame Instance { get; } = new();

    private ClassicGame() { }

    public string Id => GameId;

    public string Name => Loc.T("Classic");
    public string Description => Loc.T("The game Arcanum started with: Constructed, Commander, draft, sealed and career");
    public bool Hotseat => true;

    public ICardGuide Cards => ClassicCardGuide.Instance;

    public IOnlineGame Online => Classic.Online.ClassicOnline.Instance;

    public IMatch CreateMatch(MatchSetup setup) => setup is ClassicSetup classic
        ? new ClassicMatch(this, classic)
        : throw new ArgumentException($"The {GameId} game plays a {nameof(ClassicSetup)}, not a {setup.GetType().Name}.", nameof(setup));
}

/// <summary>A seat's cards.</summary>
/// <param name="Commanders">Its commander(s), in a commander game.</param>
/// <param name="Sideboard">Its cards outside the game.</param>
public sealed record ClassicDeck(IReadOnlyList<CardDefinition> Cards, IReadOnlyList<CardDefinition>? Commanders = null,
    IReadOnlyList<CardDefinition>? Sideboard = null);

/// <summary>How the computer thinks ahead: the most time one decision may take, the games each option is played on and for how many turns.</summary>
/// <param name="Candidates">The cards it may imagine in an opponent's hidden hand and library.</param>
public sealed record ClassicSearch(TimeSpan? Budget, int Rollouts, int Horizon, CardCandidates? Candidates);

/// <summary>A match of the classic game. A person's <see cref="MatchSeat.Input"/> is an <see cref="IPlayerController"/>.</summary>
/// <param name="Decks">Each seat's cards, in seat order.</param>
public sealed record ClassicSetup(GameConfig Config, IReadOnlyList<MatchSeat> Seats, IReadOnlyList<ClassicDeck> Decks)
    : MatchSetup(Config.Seed, Seats)
{
    /// <summary>The computer keeps every opening hand (a prepared position).</summary>
    public bool ComputerAlwaysKeeps { get; init; }

    /// <summary>How the computer seats at levels that think ahead do; null: none does.</summary>
    public ClassicSearch? Search { get; init; }

    /// <summary>Run on the new game before it starts (a prepared position); run again identically when the game is rebuilt.</summary>
    public Action<Game>? Prepare { get; init; }

    /// <summary>
    /// Wraps every seat's controller, outermost (records the answers), after the computer's search has recorded them, so
    /// the computer's own copies of the game skip it.
    /// </summary>
    public Func<int, IPlayerController, IPlayerController>? WrapController { get; init; }

    /// <summary>
    /// A record of this same match's answers (every seat's, in order, as <see cref="Online.AnswerRecorder"/> keeps them),
    /// given back before anyone is asked: the match goes on from where the recorded one stopped. Null: none.
    /// </summary>
    public IReadOnlyList<Arcanum.Games.Online.RecordedAnswer>? Replay { get; init; }

    /// <summary>The picture of a token made without one of its own.</summary>
    public Func<CardDefinition, string?>? TokenPicture { get; init; }
}
