// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;

namespace Arcanum.Engine.State;

/// <summary>The attacks of a combat; remembers whether any creature was ever declared or put onto the battlefield attacking (rule 508.8).</summary>
public sealed class AttackList : List<AttackInfo>
{
    public bool AnyEver { get; private set; }

    public new void Add(AttackInfo attack)
    {
        AnyEver = true;
        base.Add(attack);
    }
}

public sealed class AttackInfo
{
    public required CardId Attacker { get; init; }
    public required PlayerId Defender { get; init; }

    /// <summary>The planeswalker (or battle) being attacked, if it isn't the player.</summary>
    public CardId? Planeswalker { get; init; }

    /// <summary><see cref="Planeswalker"/> is a battle: <see cref="Defender"/> is its protector (rule 508.5), who isn't being attacked, nor is a planeswalker.</summary>
    public bool Battle { get; init; }

    /// <summary>Blockers in damage assignment order.</summary>
    public List<CardId> Blockers { get; } = new();

    /// <summary>Every creature that blocked it this combat, also those that have since left combat ("creatures that were blocked by that creature this combat").</summary>
    public HashSet<CardId> BlockedBy { get; } = new();

    /// <summary>Stays true even if every blocker later leaves combat (rule 509.1h).</summary>
    public bool IsBlocked { get; set; }

    /// <summary>The attacking band it is in (rule 702.22c), for the rest of combat; 0: none.</summary>
    public int Band { get; set; }
}

public sealed class CombatState
{
    public AttackList Attacks { get; } = new();

    /// <summary>
    /// Attackers that left the battlefield this combat and the creatures blocking them then (last known information:
    /// "destroy target creature blocking this creature" after sacrificing it as a cost).
    /// </summary>
    public Dictionary<CardId, List<(CardId Card, int Version)>> BlockersWhenLeft { get; } = new();

    /// <summary>Attacking creatures (objects) that "can't be blocked that combat".</summary>
    public HashSet<(CardId Card, int Version)> Unblockable { get; } = new();

    /// <summary>Every creature declared as an attacker this combat, as the object it was (it "attacked" even if it left combat since).</summary>
    public List<(CardId Card, int Version)> Declared { get; } = new();

    /// <summary>Every creature that blocked this combat, as the object it was, even if it left combat since.</summary>
    public HashSet<(CardId Card, int Version)> Blocked { get; } = new();

    /// <summary>
    /// Players attacked this combat, with the controller of a creature that attacked them (attacking a planeswalker isn't attacking
    /// its controller): melee counts "each opponent you attacked with a creature this combat" (rule 702.121a).
    /// </summary>
    public HashSet<(PlayerId Attacker, PlayerId Defender)> PlayersAttacked { get; } = new();

    public AttackInfo? FindAttack(CardId attacker) => Attacks.Find(a => a.Attacker == attacker);

    public bool IsBlocking(CardId blocker) => Attacks.Exists(a => a.Blockers.Contains(blocker));

    public void Remove(CardId card)
    {
        Attacks.RemoveAll(a => a.Attacker == card);
        foreach (var attack in Attacks) attack.Blockers.Remove(card);
        foreach (var former in BlockersWhenLeft.Values) former.RemoveAll(b => b.Card == card);
    }
}
