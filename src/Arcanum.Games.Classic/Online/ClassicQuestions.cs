// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Serialization;
using Arcanum.Engine.Abilities;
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
/// <param name="Sets">
/// Where rules between the targets leave some combinations out: every set of targets that can be chosen together, each target as
/// its place in <see cref="TargetRequest.Legal"/>. Null: no such rules, or too many sets to send (the host still checks the answer).
/// </param>
public sealed record TargetsQuestion(TargetRequest Request, IReadOnlyList<IReadOnlyList<int>>? Sets = null) : Question
{
    private const int MostSets = 2000, MostChecks = 20000;

    /// <summary>The sets to send for <paramref name="request"/> (see <see cref="Sets"/>).</summary>
    public static IReadOnlyList<IReadOnlyList<int>>? SetsOf(TargetRequest request)
    {
        int count = request.Specs.Count;
        if (request.Allowed is null || count < 2 || request.LastIsAnyNumber || request.MaxCount is not null || request.Legal.Count != count) return null;
        var sets = new List<IReadOnlyList<int>>();
        var places = new List<int>();
        var chosen = new List<Target>();
        int checks = 0;
        bool Search(int index)
        {
            if (index == count)
            {
                sets.Add(places.ToList());
                return sets.Count <= MostSets;
            }
            for (int i = 0; i < request.Legal[index].Count; i++)
            {
                if (++checks > MostChecks) return false;
                var candidate = request.Legal[index][i];
                if (!request.IsAllowed(index, candidate, chosen)) continue;
                places.Add(i);
                chosen.Add(candidate);
                bool goOn = Search(index + 1);
                places.RemoveAt(index);
                chosen.RemoveAt(index);
                if (!goOn) return false;
            }
            return true;
        }
        return Search(0) ? sets : null;
    }

    /// <summary>The request with the rules between its targets, as far as they were sent: only what leads to a whole set may be chosen.</summary>
    public TargetRequest WithRules() => Sets is not { } sets ? Request : Request with
    {
        Allowed = (index, candidate, before) => sets.Any(set => Request.Legal[index][set[index]] == candidate
            && Enumerable.Range(0, Math.Min(index, before.Count)).All(i => Request.Legal[i][set[i]] == before[i])),
    };
}
public sealed record AttackQuestion(IReadOnlyList<CardId> PossibleAttackers, IReadOnlyList<PlayerId> Defenders) : Question;
public sealed record BlockQuestion(BlockRequest Request) : Question;
public sealed record DamageQuestion(DamageAssignmentRequest Request) : Question;
public sealed record YesNoQuestion(YesNoRequest Request) : Question;
public sealed record DiscardQuestion(int Count) : Question;
public sealed record CardsQuestion(CardChoiceRequest Request) : Question;
public sealed record ModesQuestion(ModeRequest Request) : Question;
public sealed record NumberQuestion(NumberRequest Request) : Question;
public sealed record OptionQuestion(OptionRequest Request) : Question;
