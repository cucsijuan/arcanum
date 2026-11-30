// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using static Arcanum.Bots.Evaluation;

namespace Arcanum.Bots;

/// <summary>Choices that need their own judgement: X for creatures that enter with X counters, and "you may tap or untap".</summary>
public sealed partial class BotController
{
    /// <summary>
    /// The smallest X worth casting a creature that enters with X +1/+1 counters for. With X 0 it dies, and every point of X
    /// is worth more later (more counters, and for some more tokens when it dies), so it waits until it gets at least 4 mana's
    /// worth of X (at least 2), unless we need a body now: no creature of ours, and an opponent's creature that can hit us.
    /// </summary>
    private int SmallestXWorthIt(GameView view, string cost)
    {
        bool needBody = !view.Battlefield.Any(c => c.Controller == _me && (c.Types & CardType.Creature) != 0)
                        && view.Battlefield.Any(c => c.Controller != _me && (c.Types & CardType.Creature) != 0 && (c.Power ?? 0) > 0);
        if (needBody) return 1;
        int xs = XCount(cost), fixedMana = ManaValue(cost) - xs; // ManaValue counts each {X} as 1
        return Math.Max(2, (4 - fixedMana + xs - 1) / Math.Max(1, xs));
    }

    private static int XCount(string cost)
    {
        int xs = 0;
        for (int i = cost.IndexOf("{X}", StringComparison.Ordinal); i >= 0; i = cost.IndexOf("{X}", i + 3, StringComparison.Ordinal)) xs++;
        return xs;
    }

    /// <summary>
    /// "You may tap or untap target creature": the choice (tap it, untap it, or neither) aimed at target
    /// <paramref name="index"/>, if the ability has one.
    /// </summary>
    private static ChooseOneEffect? TapOrUntap(AbilityDefinition ability, int index) =>
        Unwrapped(ability.Effects).OfType<ChooseOneEffect>().FirstOrDefault(c =>
            c.Choices.All(ch => ch.Effects.All(e => e is TapIt or UntapIt))
            && c.Choices.Any(ch => ch.Effects.Any(e => e is TapIt { What: { Kind: SubjectKind.Target } w } && w.Index == index)));

    /// <summary>
    /// What tapping this creature does for us: an opponent's creature tapped on our turn before blocks is a blocker fewer
    /// (when we have something attacking or able to), and on their turn before attacks an attacker fewer. 0 otherwise.
    /// </summary>
    private double TapValue(GameView view, CardView c)
    {
        if (c.Controller == _me || c.Tapped || (c.Types & CardType.Creature) == 0) return 0;
        if (view.ActivePlayer == _me)
        {
            if (view.Step > Step.DeclareAttackers) return 0;
            bool attackers = view.Step == Step.DeclareAttackers
                             || view.Battlefield.Any(a => a.Controller == _me && (a.Types & CardType.Creature) != 0 && !a.Tapped && (a.Power ?? 0) > 0);
            return attackers ? CreatureValue(c) : 0;
        }
        return view.Step < Step.DeclareAttackers && (c.Power ?? 0) > 0 ? CreatureValue(c) : 0;
    }

    /// <summary>
    /// What untapping this creature does for us: one of ours with a {T} ability gets to use it again; on our turn before
    /// attacks it can attack, on theirs before blocks it can block.
    /// </summary>
    private double UntapValue(GameView view, CardView c)
    {
        if (c.Controller != _me || !c.Tapped) return 0;
        double value = Rules(view, c.Id)?.Abilities.OfType<ActivatedAbility>().Any(a => a.Cost.Tap) == true ? 2 : 0;
        bool inTime = view.ActivePlayer == _me ? view.Step < Step.DeclareAttackers : view.Step < Step.DeclareBlockers;
        if (inTime && (c.Types & CardType.Creature) != 0) value = Math.Max(value, 0.5 * CreatureValue(c));
        return value;
    }

    /// <summary>Below this, tapping or untapping isn't worth it, and the bot chooses neither.</summary>
    private const double TapOrUntapWorth = 0.5;

    private double TapOrUntapValue(GameView view, Target t) =>
        t.Card is { } id && view.FindCard(id) is { Zone: Zone.Battlefield } c ? Math.Max(TapValue(view, c), UntapValue(view, c)) : 0;

    /// <summary>
    /// The target of a "tap or untap" choice: the creature tapping or untapping helps most; with none worth it, an opponent's
    /// (the choice is then neither).
    /// </summary>
    private Target TapOrUntapTarget(GameView view, IReadOnlyList<Target> real) =>
        real.OrderByDescending(t => TapOrUntapValue(view, t)).ThenBy(t => Ours(view, t) ? 1 : 0).First();

    /// <summary>
    /// The choice of a resolving "you may tap or untap target creature", from the target it was given: tap an opponent's
    /// creature or untap one of ours when that does something, else neither. Null: not such a choice.
    /// </summary>
    private int? TapOrUntapChoice(GameView view, OptionRequest request)
    {
        if (request.Source is not { } source || !_lastTargets.TryGetValue(source, out var last)) return null;
        for (int i = 0; i < last.Targets.Count; i++)
        {
            if (TapOrUntap(last.Ability, i) is not { } choose || choose.Choices.Count != request.Options.Count) continue;
            if (!choose.Choices.Select(c => c.Text).SequenceEqual(request.Options)) continue;
            int tap = IndexOf(choose, e => e is TapIt), untap = IndexOf(choose, e => e is UntapIt);
            int neither = choose.Choices.ToList().FindIndex(c => c.Effects.Count == 0);
            var target = last.Targets[i].Card is { } id ? view.FindCard(id) : null;
            double tapValue = target is null ? 0 : TapValue(view, target), untapValue = target is null ? 0 : UntapValue(view, target);
            if (tap >= 0 && tapValue >= TapOrUntapWorth && tapValue >= untapValue) return tap;
            if (untap >= 0 && untapValue >= TapOrUntapWorth) return untap;
            if (neither >= 0) return neither;
        }
        return null;
    }

    private static int IndexOf(ChooseOneEffect choose, Func<Effect, bool> does) =>
        choose.Choices.ToList().FindIndex(c => c.Effects.Count > 0 && c.Effects.All(does));
}
