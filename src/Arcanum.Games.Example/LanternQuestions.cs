// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Serialization;

namespace Arcanum.Games.Example;

/// <summary>
/// A decision a player has to make, with everything needed to show it and to check its answer: it travels as it is to a
/// player on another device. The reasons an answer is refused are in English; the screens translate them (Loc.Said).
/// </summary>
/// <param name="Seat">Who decides.</param>
[JsonDerivedType(typeof(TurnQuestion), "turn")]
[JsonDerivedType(typeof(PayQuestion), "pay")]
[JsonDerivedType(typeof(GuardQuestion), "guard")]
public abstract record LanternQuestion(int Seat)
{
    /// <summary>Why this answer can't be given, or null when it can. Answers may come from another device: anything can arrive.</summary>
    public abstract string? Check(LanternAnswer answer);

    /// <summary>The cards named are among <paramref name="offered"/>, each once.</summary>
    protected static string? CheckCards(LanternAnswer answer, IEnumerable<int> offered)
    {
        if (answer.Cards is null || answer.Cards.Distinct().Count() != answer.Cards.Count) return "That isn't an answer to the question.";
        return answer.Cards.Except(offered).Any() ? "That card can't be chosen now." : null;
    }
}

/// <summary>The cards chosen; none is an answer too (see each question).</summary>
public sealed record LanternAnswer(IReadOnlyList<int> Cards)
{
    public static readonly LanternAnswer Nothing = new(Array.Empty<int>());

    public static LanternAnswer Of(params int[] cards) => new(cards);
}

/// <summary>A card of the hand and what it is worth for the question (its fuel, its guard).</summary>
public sealed record LanternOption(int Card, int Worth);

/// <summary>"Your turn": a card to play or a keeper to strike with; nothing ends the turn.</summary>
public sealed record TurnQuestion(int Seat, IReadOnlyList<int> Playable, IReadOnlyList<int> Ready) : LanternQuestion(Seat)
{
    public override string? Check(LanternAnswer answer) => CheckCards(answer, Playable.Concat(Ready))
        ?? (answer.Cards.Count > 1 ? "Choose one card at a time." : null);
}

/// <summary>Which cards pay for <paramref name="Card"/>; nothing takes it back to the hand.</summary>
public sealed record PayQuestion(int Seat, int Card, int Cost, IReadOnlyList<LanternOption> Options) : LanternQuestion(Seat)
{
    public override string? Check(LanternAnswer answer)
    {
        if (CheckCards(answer, Options.Select(o => o.Card)) is { } wrong) return wrong;
        if (answer.Cards.Count == 0) return null;
        var paid = Options.Where(o => answer.Cards.Contains(o.Card)).ToList();
        int fuel = paid.Sum(o => o.Worth);
        if (fuel < Cost) return "That isn't enough fuel.";
        return paid.Any(o => fuel - o.Worth >= Cost) ? "Fewer of those cards are enough." : null;
    }
}

/// <summary>Which cards guard against a strike; nothing lets it through.</summary>
/// <param name="Striker">The strike or the keeper.</param>
public sealed record GuardQuestion(int Seat, int Striker, int Power, IReadOnlyList<LanternOption> Options) : LanternQuestion(Seat)
{
    public override string? Check(LanternAnswer answer) => CheckCards(answer, Options.Select(o => o.Card));
}
