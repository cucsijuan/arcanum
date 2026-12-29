// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Moons.cs</c>, first needed by a block about the day, the night and a wedding (see "Moons" in docs/card-scripts.md).</summary>
public abstract record MoonsEffect : Effect;

/// <summary>"It becomes night" (<paramref name="Day"/> false), "it becomes day" (true), or the other of the two, night if it's neither (null).</summary>
public sealed record BecomeDayNight(bool? Day) : MoonsEffect;

/// <summary>"Attach it to a player" for an Aura that a permanent has just transformed into.</summary>
public sealed record AttachToChosenPlayer : MoonsEffect;

/// <summary>"If it's night."</summary>
public sealed record ItIsNight : Condition;

/// <summary>"If it's day."</summary>
public sealed record ItIsDay : Condition;

/// <summary>"If a player is dealt damage this way."</summary>
public sealed record PlayerDamagedThisWay : Condition;

/// <summary>
/// "Choose any number of creatures with different powers", or with <see cref="Every"/> "for each different power among creatures on the
/// battlefield, choose a creature with that power": they are the chosen permanents of what follows.
/// </summary>
public sealed record ChooseWithDifferentPowers(ObjectFilter Filter) : MoonsEffect
{
    /// <summary>One for every power there is, not any number of them.</summary>
    public bool Every { get; init; }
}

/// <summary>
/// "For each player, choose a [filter] card in that player's graveyard"; with <see cref="Owner"/> each of those players chooses one from their
/// own graveyard instead ("target opponent puts a creature card of their choice from their graveyard …"). They are the chosen cards of what follows.
/// </summary>
public sealed record ChooseFromGraveyards(ObjectFilter Filter) : MoonsEffect
{
    public Subject? Owner { get; init; }
}

/// <summary>"Note your life total."</summary>
public sealed record NoteLifeTotal : MoonsEffect;

/// <summary>"You may exile (up to N) [filter] cards from among the cards milled this way."</summary>
public sealed record ExileFromMilled(ObjectFilter Filter, int Count) : MoonsEffect;

/// <summary>"You may attach a Curse attached to you to one of your opponents. If you do, …"</summary>
public sealed record MoveCurseToOpponent(IReadOnlyList<Effect> Then) : MoonsEffect;

/// <summary>"Return any number of [filter] cards with total power N or less from your graveyard to the battlefield."</summary>
public sealed record ReturnWithTotalPower(ObjectFilter Filter, Quantity AtMost) : MoonsEffect;

/// <summary>"Choose an opponent who controls more lands than you": the difference is the amount noted for what follows (0 if there is none).</summary>
public sealed record ChooseOpponentWithMoreLands : MoonsEffect;

/// <summary>"Each player votes for a [filter] card in your graveyard. Return each card with the most votes or tied for most votes to your hand."</summary>
public sealed record VoteToReturnFromGraveyard(ObjectFilter Filter) : MoonsEffect;

/// <summary>What the triggered ability of training does: a +1/+1 counter on the source, which trains (rule 702.149c).</summary>
public sealed record Train : MoonsEffect;

/// <summary>"Your maximum hand size is reduced by N for the rest of the game."</summary>
public sealed record ReduceMaximumHandSize(int By) : MoonsEffect;

/// <summary>"Until your next turn, you may cast creature spells as though they had flash, and each creature you control enters with N additional +1/+1 counters on it."</summary>
public sealed record CreaturesUntilNextTurn(int Counters) : MoonsEffect;

/// <summary>"[They] gain hexproof from that color until end of turn": the color chosen just before ("choose a color").</summary>
public sealed record HexproofFromChosenColor(Subject What) : MoonsEffect;
