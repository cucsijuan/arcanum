// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.Views;

namespace Arcanum.Engine.Players;

/// <summary>Why a player is choosing cards, so a computer player can judge which to pick.</summary>
public enum CardChoicePurpose
{
    /// <summary>Scry: the chosen cards go to the bottom of the library.</summary>
    ScryToBottom,
    /// <summary>Surveil: the chosen cards go to the graveyard.</summary>
    SurveilToGraveyard,
    /// <summary>The chosen cards are discarded.</summary>
    Discard,
    /// <summary>The chosen cards are put into the chooser's hand (search, return from graveyard...).</summary>
    ToHand,
    /// <summary>The chosen cards are put onto the battlefield.</summary>
    ToBattlefield,
    /// <summary>The chosen permanents are sacrificed.</summary>
    Sacrifice,
    /// <summary>Choose the next card in an order (e.g. which card goes on top of the library next).</summary>
    Order,
    /// <summary>The chosen permanents stay; the others go to the graveyard (legend rule).</summary>
    Keep,
    /// <summary>Choose a source of damage ("a source of your choice").</summary>
    DamageSource,
    /// <summary>The chosen creature gets <see cref="CardChoiceRequest.Amount"/> -1/-1 counters (blight).</summary>
    Weaken,
    /// <summary>The chooser pays <see cref="CardChoiceRequest.Amount"/> life for each chosen permanent, and sacrifices the others.</summary>
    PayLife,
}

/// <summary>
/// Choose between <see cref="Min"/> and <see cref="Max"/> of <see cref="Options"/>. The options are shown to the
/// chooser even when they come from a hidden zone (the top of their library, for example).
/// </summary>
public sealed record CardChoiceRequest(
    string Prompt, CardId? Source, IReadOnlyList<CardView> Options, int Min, int Max, CardChoicePurpose Purpose)
{
    /// <summary>
    /// The player may back out of what they're doing instead (a cost chosen before anything is paid): an empty answer
    /// when <see cref="Min"/> is above zero cancels the spell or ability.
    /// </summary>
    public bool CanCancel { get; init; }

    /// <summary>How many counters a <see cref="CardChoicePurpose.Weaken"/> choice puts on.</summary>
    public int Amount { get; init; }

    /// <summary>The chosen cards' total mana value must be at least this (collect evidence); 0 when there is no such rule.</summary>
    public int MinTotalManaValue { get; init; }

    /// <summary>The chosen creatures' total power must be at least this (crew, teamwork); 0 when there is no such rule.</summary>
    public int MinTotalPower { get; init; }
}
