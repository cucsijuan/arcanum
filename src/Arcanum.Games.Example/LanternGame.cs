// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Localization;
using Arcanum.Data.Modules;
using Arcanum.Data.Play;
using Arcanum.Games.Cards;
using Arcanum.Games.Online;

namespace Arcanum.Games.Example;

/// <summary>
/// Lantern Duel, a small original game that shows how a game is made for Arcanum (docs/making-a-game.md). Two keepers of
/// lanterns try to put each other's light out. Cards in hand do three jobs: they are played, they pay for other cards
/// (their fuel) and they guard against strikes. The rules are in <see cref="LanternMatch"/>.
/// </summary>
public sealed class LanternGame : IContentGame
{
    public const string GameId = "example";

    public static LanternGame Instance { get; } = new();

    private LanternGame() { }

    public string Id => GameId;

    public string Name => "Lantern Duel";
    public string Description => Loc.T("The example game: two keepers of lanterns, 20 cards");
    public bool NeedsModule => false;
    public bool Hotseat => false;
    public IGameContent Load(ContentModule? module, Action<string>? progress = null) => new LanternContent();

    public ICardGuide Cards => LanternGuide.Instance;

    public IOnlineGame Online => LanternOnline.Instance;

    public IMatch CreateMatch(MatchSetup setup) => new LanternMatch(this, Of(setup));

    /// <summary>The setup as this game's own kind.</summary>
    internal static LanternSetup Of(MatchSetup setup) => setup as LanternSetup
        ?? throw new ArgumentException($"The {GameId} game plays a {nameof(LanternSetup)}, not a {setup.GetType().Name}.", nameof(setup));
}

/// <summary>A match of Lantern Duel. A person's <see cref="MatchSeat.Input"/> is an <see cref="ILanternPlayer"/>.</summary>
/// <param name="Decks">Each seat's cards, in seat order.</param>
public sealed record LanternSetup(ulong Seed, IReadOnlyList<MatchSeat> Seats, IReadOnlyList<IReadOnlyList<LanternCard>> Decks) : MatchSetup(Seed, Seats)
{
    /// <summary>Awaited before each computer decision, so a screen can show what happened first; null: no wait.</summary>
    public Func<Task>? ComputerPace { get; init; }
}

/// <summary>Where a person's answers come from: the screen, a recording, a test.</summary>
public interface ILanternPlayer
{
    Task<LanternAnswer> AnswerAsync(LanternQuestion question);
}
