// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Example;

/// <summary>A card that can be seen, by name: everything else about it is in <see cref="LanternCards"/>.</summary>
/// <param name="Id">
/// Tells it from the other copies during the match. The ids are dealt at random, so they say nothing about the decks; a card
/// nobody else may see is never sent at all, only how many there are.
/// </param>
public sealed record CardSeen(int Id, string Name);

/// <param name="Tired">It can't strike (again) this turn.</param>
public sealed record KeeperSeen(CardSeen Card, bool Tired);

/// <param name="Hand">Its cards, or null when this viewer may not see them.</param>
/// <param name="Discard">The last one is on top.</param>
public sealed record PlayerSeen(string Name, int Light, int HandCount, IReadOnlyList<CardSeen>? Hand, int DeckCount,
    IReadOnlyList<CardSeen> Discard, IReadOnlyList<KeeperSeen> Keepers);

/// <summary>A strike waiting for the opponent's guard.</summary>
public sealed record StrikeSeen(CardSeen Card, int Seat, int Power);

/// <summary>The match as one seat may see it: all a board needs, and all another device is sent.</summary>
/// <param name="Turn">1 is the first player's first turn.</param>
/// <param name="Winner">Null while it is being played.</param>
public sealed record LanternView(int Turn, int Active, IReadOnlyList<PlayerSeen> Players, StrikeSeen? Strike, int? Winner);

public enum LanternEventKind
{
    TurnBegan,

    /// <summary><see cref="LanternEvent.Amount"/> cards drawn.</summary>
    Drew,

    /// <summary>The discard pile became the deck; <see cref="LanternEvent.Amount"/> light was lost.</summary>
    Reshuffled,

    /// <summary><see cref="LanternEvent.Card"/> was played, paid with <see cref="LanternEvent.Others"/>.</summary>
    Played,

    /// <summary>A keeper strikes.</summary>
    KeeperStruck,

    /// <summary>The seat guards with <see cref="LanternEvent.Others"/>.</summary>
    Guarded,

    /// <summary>The seat lost <see cref="LanternEvent.Amount"/> light to <see cref="LanternEvent.Card"/>.</summary>
    LostLight,

    GainedLight,

    /// <summary>The seat discarded <see cref="LanternEvent.Others"/> at random.</summary>
    Snuffed,

    /// <summary>The seat won.</summary>
    Won,
}

/// <summary>Something that happened. Nothing in it is hidden from anyone, so every seat is told the same.</summary>
public sealed record LanternEvent(LanternEventKind Kind, int Seat, CardSeen? Card = null, int Amount = 0, IReadOnlyList<CardSeen>? Others = null);
