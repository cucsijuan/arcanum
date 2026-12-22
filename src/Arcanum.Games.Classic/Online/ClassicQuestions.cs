// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Serialization;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Games.Classic.Online;

/// <summary>
/// A player's priority stops (their only message of the game's own), so the host passes priority for them without asking
/// over the network each time.
/// </summary>
public sealed record Stops(IReadOnlyList<Step> OwnTurn, IReadOnlyList<Step> OpponentTurn, bool FullControl, int? PassingTurn, int? ResolvingTurn = null);

/// <summary>A question to a player: one kind for each decision of <see cref="IPlayerController"/>.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$q")]
[JsonDerivedType(typeof(KeepHandQuestion), "keep")]
[JsonDerivedType(typeof(BottomQuestion), "bottom")]
[JsonDerivedType(typeof(ActionQuestion), "action")]
[JsonDerivedType(typeof(ManaQuestion), "mana")]
[JsonDerivedType(typeof(TargetsQuestion), "targets")]
[JsonDerivedType(typeof(AttackQuestion), "attack")]
[JsonDerivedType(typeof(BlockQuestion), "block")]
[JsonDerivedType(typeof(DamageQuestion), "damage")]
[JsonDerivedType(typeof(YesNoQuestion), "yesno")]
[JsonDerivedType(typeof(DiscardQuestion), "discard")]
[JsonDerivedType(typeof(CardsQuestion), "cards")]
[JsonDerivedType(typeof(ModesQuestion), "modes")]
[JsonDerivedType(typeof(NumberQuestion), "number")]
[JsonDerivedType(typeof(OptionQuestion), "option")]
public abstract record Question
{
    /// <summary>The player this decision is for when it isn't the seat's own: one it controls this turn (rule 722.4).</summary>
    public PlayerId? For { get; init; }
}

public sealed record KeepHandQuestion(int MulligansTaken) : Question;
public sealed record BottomQuestion(int Count) : Question;
public sealed record ActionQuestion(IReadOnlyList<PlayerAction> Legal) : Question;
public sealed record ManaQuestion(ManaPaymentRequest Request) : Question;
public sealed record TargetsQuestion(TargetRequest Request) : Question;
public sealed record AttackQuestion(IReadOnlyList<CardId> PossibleAttackers, IReadOnlyList<PlayerId> Defenders) : Question;
public sealed record BlockQuestion(BlockRequest Request) : Question;
public sealed record DamageQuestion(DamageAssignmentRequest Request) : Question;
public sealed record YesNoQuestion(YesNoRequest Request) : Question;
public sealed record DiscardQuestion(int Count) : Question;
public sealed record CardsQuestion(CardChoiceRequest Request) : Question;
public sealed record ModesQuestion(ModeRequest Request) : Question;
public sealed record NumberQuestion(NumberRequest Request) : Question;
public sealed record OptionQuestion(OptionRequest Request) : Question;
