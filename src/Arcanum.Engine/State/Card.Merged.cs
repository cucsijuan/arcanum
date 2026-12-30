// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;

namespace Arcanum.Engine.State;

/// <summary>
/// One of the cards or tokens that represent a merged permanent (rule 731.2). <paramref name="Round"/> counts the merges: 0 for the permanent's
/// own card, then 1, 2… as others merge with it; <paramref name="Timestamp"/> is that of the merge.
/// </summary>
public sealed record MergedPart(Card Card, int Round, long Timestamp)
{
    /// <summary>This card is face down (the permanent is face down when its topmost one is, rule 731.2e).</summary>
    public bool FaceDown { get; init; }
}

public sealed partial class Card
{
    /// <summary>
    /// The cards and tokens that represent a merged permanent, from top to bottom, this one included (rule 731.2); null for any other object.
    /// The others are in no zone of their own (their <see cref="MergedInto"/> is this permanent) until it leaves the battlefield.
    /// </summary>
    public IReadOnlyList<MergedPart>? Merged { get; private set; }

    /// <summary>For a card that is part of a merged permanent of another card: that permanent.</summary>
    public CardId? MergedInto { get; internal set; }

    /// <summary>How many times it has mutated.</summary>
    public int TimesMutated { get; internal set; }

    /// <summary>A mutating creature spell (rule 702.140a): it merges with its target as it resolves.</summary>
    public bool Mutating { get; internal set; }

    /// <summary>The other cards that left the battlefield as one permanent with this one, by object: an effect that finds it finds them all
    /// (rule 731.3c). <c>Version</c> is what this card became as it left; it stays known after the card moves again.</summary>
    public (int Version, IReadOnlyList<(Card Card, int Version)> Others)? LeftWith { get; internal set; }

    /// <summary>For a card that left the battlefield as part of a merged permanent: whether that permanent was a token (its topmost part was, rule 731.2d).</summary>
    public bool? LeftAsToken { get; internal set; }

    /// <summary>It is a token, or the permanent it last was on the battlefield was one.</summary>
    public bool IsOrWasToken => LeftAsToken ?? Definition.IsToken;

    /// <summary>The last merge (0: none), and the one up to which a copy effect applies: merging later than it works on top of the copied values (rule 731.2a).</summary>
    private int LastMerge => Merged is { } merged ? merged.Max(m => m.Round) : 0;
    private int _copyRound;
    private int _copyRoundBefore;
    internal long EffectCopyTimestamp { get; set; }

    private int CopyRound => EffectCopy is null ? _copyRound
        : Merged is { } merged ? merged.Where(m => m.Round == 0 || m.Timestamp <= EffectCopyTimestamp).Max(m => m.Round) : 0;

    private IReadOnlyList<(CardDefinition Definition, int Age)>? _mergedFrom;
    private CardDefinition? _mergedResult;

    /// <summary>The characteristics of a merged permanent: its topmost card's, with the abilities of every one (rules 702.140e, 731.2a).</summary>
    private CardDefinition MergedDefinition()
    {
        var copy = EffectCopy ?? CopiedDefinition;
        int copied = copy is null ? -1 : CopyRound;
        var parts = new List<(CardDefinition Definition, int Age)>();
        bool copyListed = false;
        foreach (var part in Merged!)
        {
            if (part.Round <= copied && copyListed) continue; // the copied values stand for everything merged by then
            var definition = part.FaceDown ? part.Card.FaceDownAs ?? FaceDownCreature
                : part.Round <= copied ? copy!
                : part.Card == this ? OwnDefinition : part.Card.OwnDefinition;
            copyListed |= part.Round <= copied;
            parts.Add((definition, part.Round <= copied ? 0 : part.Round));
        }
        if (_mergedResult is not null && _mergedFrom is { } from && from.Count == parts.Count && !from.Where((p, i) => !ReferenceEquals(p.Definition, parts[i].Definition) || p.Age != parts[i].Age).Any())
            return _mergedResult;
        var result = CardDefinition.Merge(parts);
        // A copy effect doesn't make it a token or a card: its topmost part decides (rule 731.2d).
        bool token = Merged[0].Card.PrintedDefinition.IsToken;
        if (result.IsToken != token) result = result with { IsToken = token };
        (_mergedFrom, _mergedResult) = (parts, result);
        return result;
    }

    /// <summary>Another card or token becomes part of this permanent (rule 731.2), on top of it or under it.</summary>
    internal void MergeWith(Card other, bool onTop, long timestamp)
    {
        int abilities = UnchangedDefinition.Abilities.Count;
        var parts = (Merged ?? new[] { new MergedPart(this, 0, 0) { FaceDown = TurnedFaceDown } }).ToList();
        var part = new MergedPart(other, LastMerge + 1, timestamp);
        if (onTop) parts.Insert(0, part);
        else parts.Add(part);
        Merged = parts;
        // Face up or down as its topmost part is; with a face-up card put on it, it hasn't "been turned face up" (rule 731.2e).
        _turnedFaceDown = parts[0].FaceDown;
        // Abilities it had gained come after its own: what is remembered of them by place moves with them.
        int added = UnchangedDefinition.Abilities.Count - abilities;
        if (added != 0)
        {
            Shift(ActivatedThisTurn, abilities, added);
            Shift(ActivatedEver, abilities, added);
            foreach (var (index, times) in ActivationsThisTurn.Where(a => a.Key >= abilities).OrderByDescending(a => a.Key * Math.Sign(added)).ToList())
            {
                ActivationsThisTurn.Remove(index);
                ActivationsThisTurn[index + added] = times;
            }
        }

        static void Shift(HashSet<int> indices, int from, int by)
        {
            var moved = indices.Where(i => i >= from).ToList();
            indices.ExceptWith(moved);
            indices.UnionWith(moved.Select(i => i + by));
        }
    }

    private void ClearMerge()
    {
        Merged = null;
        MergedInto = null;
        TimesMutated = 0;
        Mutating = false;
        LeftAsToken = null;
        _mergedFrom = null;
        _mergedResult = null;
        _copyRound = 0;
        _copyRoundBefore = 0;
    }
}
