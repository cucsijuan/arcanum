// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.Views;

namespace Arcanum.Bots;

/// <summary>
/// How well a computer player plays, from 1 (a newcomer) to 5 (the strongest the bot plays). The top levels think
/// ahead (the stronger one for longer); the others play by their rules of thumb, the lower ones with less of their deck's
/// plan and with the slips people make: a creature kept home or sent into a bad block, a good block missed, removal held
/// or aimed at the wrong creature, a counterspell or a trick forgotten, a card played before the better one. Every slip
/// is a legal play, drawn from the game's seed so a replayed game plays out the same.
/// </summary>
public static class BotLevel
{
    public const int Newcomer = 1, Casual = 2, Solid = 3, Strong = 4, Expert = 5;
    public const int Min = Newcomer, Max = Expert;

    public static int Clamp(int level) => Math.Clamp(level, Min, Max);

    /// <summary>Whether a bot of this level thinks ahead (when the device allows it).</summary>
    public static bool Searches(int level) => level >= Strong;

    /// <summary>The share of the device's thinking time a level that thinks ahead takes.</summary>
    public static double SearchShare(int level) => level >= Expert ? 1 : 0.5;

    /// <summary>The chance of a slip at each decision where one can happen.</summary>
    public static double SlipChance(int level) => Clamp(level) switch { Newcomer => 0.55, Casual => 0.3, Solid => 0.08, _ => 0 };

    /// <summary>The parts of its deck's plan a level plays by.</summary>
    public static PlanParts Parts(int level) => Clamp(level) switch
    {
        Newcomer => PlanParts.None,
        Casual => PlanParts.Casting | PlanParts.Style,
        _ => PlanParts.All,
    };
}

public sealed partial class BotController
{
    private int _level = BotLevel.Expert;
    private Random _slips = new(0);

    /// <summary>
    /// How well this bot plays (<see cref="BotLevel"/>; the strongest by default). Sets the plan parts it uses; whether it
    /// thinks ahead is the caller's (<see cref="Search"/>, see <see cref="BotLevel.Searches"/>).
    /// </summary>
    public int Level
    {
        get => _level;
        set
        {
            _level = BotLevel.Clamp(value);
            Parts = BotLevel.Parts(_level);
            UsePlan = Parts != PlanParts.None;
        }
    }

    /// <summary>Seeds the bot's slips (the game's seed), so the same game makes the same slips.</summary>
    public void SeedSlips(ulong seed) => _slips = new Random(unchecked((int)(seed ^ (seed >> 32)) * 31 + _me.Value));

    /// <summary>Whether the bot slips at this decision.</summary>
    private bool Slips() => BotLevel.SlipChance(_level) is var chance and > 0 && _slips.NextDouble() < chance;

    private T SlipPick<T>(IReadOnlyList<T> options) => options[_slips.Next(options.Count)];

    /// <summary>A newcomer keeps a hand most people would send back: anything with a land or two and a spell.</summary>
    private bool SloppyKeep(GameView view)
    {
        if (_level > BotLevel.Newcomer) return false;
        int lands = view.Self.Hand.Count(c => (c.Types & CardType.Land) != 0);
        return lands >= 1 && lands < view.Self.Hand.Count;
    }

    /// <summary>
    /// A main-phase slip: another permanent spell cast before the one the bot would cast (the order matters less than the
    /// mana it leaves; only permanents: a spell with targets might have nothing worth aiming at), or for the two lowest
    /// levels, nothing cast for now.
    /// </summary>
    private PlayerAction SlipSpell(GameView view, IReadOnlyList<PlayerAction> legal, CastSpell planned)
    {
        if (!Slips()) return planned;
        var others = legal.OfType<CastSpell>()
            .Where(c => c != planned && SpellRules(view, c) is { Spell: null } rules && rules.Types.IsPermanent() && rules.EnchantTarget is null
                        && !(rules.EntersWithXCounters && CastCost(view, c) is { } cost && cost.Contains("{X}") && AffordableX(view, cost) == 0))
            .ToList();
        // A newcomer (half the time) or a casual player (a quarter) may also hold the card for later: the rest of this main phase goes by.
        if (_level <= BotLevel.Casual && (others.Count == 0 || _slips.Next(_level == BotLevel.Newcomer ? 2 : 4) == 0)) return PassPriority.Instance;
        return others.Count > 0 ? SlipPick(others) : planned;
    }

    /// <summary>
    /// An attack slip: a creature that would attack stays home, or (the two lowest levels, half the time) one the bot
    /// would keep home attacks anyway. An all-out attack (the lethal swing) isn't slipped.
    /// </summary>
    private IReadOnlyList<AttackDeclaration> SlipAttacks(GameView view, IReadOnlyList<CardId> possible, IReadOnlyList<PlayerId> defenders,
        IReadOnlyList<AttackDeclaration> planned)
    {
        if (defenders.Count == 0 || !Slips()) return planned;
        var attacking = planned.Select(d => d.Attacker).ToHashSet();
        var able = possible.Select(view.FindCard).OfType<CardView>().Where(c => (c.Power ?? 0) > 0).ToList();
        if (able.Count > 0 && able.All(c => attacking.Contains(c.Id))) return planned;
        var result = planned.ToList();
        var home = able.Where(c => !attacking.Contains(c.Id) && !c.AttacksEachCombat && view.MayAttack(c.Id, defenders[0])).ToList();
        bool reckless = _level <= BotLevel.Casual && home.Count > 0 && view.AttackTaxes.Count == 0 && view.AttackerTaxes.Count == 0
                        && (result.Count == 0 || _slips.Next(2) == 0);
        if (reckless) result.Add(new AttackDeclaration(SlipPick(home).Id, defenders[0]));
        else
        {
            var optional = result.Where(d => view.FindCard(d.Attacker) is { AttacksEachCombat: false }).ToList();
            if (optional.Count == 0) return planned;
            result.Remove(SlipPick(optional));
        }
        if (view.AttackRequest is { } rules && !rules.IsLegal(result, out _)) result = rules.Complete(result).ToList();
        return result;
    }

    /// <summary>A block slip: one blocker the bot would use doesn't block, unless the attack would then be lethal.</summary>
    private List<BlockDeclaration> SlipBlocks(GameView view, BlockRequest request, List<BlockDeclaration> planned)
    {
        if (planned.Count == 0 || !Slips()) return planned;
        var blocker = SlipPick(planned.Select(b => b.Blocker).Distinct().ToList());
        var result = planned.Where(b => b.Blocker != blocker).ToList();
        var blocked = result.Select(b => b.Attacker).ToHashSet();
        int through = request.Attackers.Where(a => !blocked.Contains(a)).Sum(a => view.FindCard(a)?.Power ?? 0);
        if (through >= view.Self.Life) return planned;
        if (!request.IsLegal(result, out _)) result = request.Complete(result).ToList();
        return result;
    }
}
