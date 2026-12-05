// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Views;
using static Arcanum.Bots.Evaluation;

namespace Arcanum.Bots;

/// <summary>
/// Spells where creatures we target fight, or deal damage equal to their power to, a creature an opponent controls: worth
/// the creature they kill, less ours that dies fighting. The fighters and the victim are planned with the score, and the
/// targets follow the plan.
/// </summary>
public sealed partial class BotController
{
    /// <summary>The planned targets of each fight spell judged (by the spell's card): target index → creature.</summary>
    private readonly Dictionary<CardId, Dictionary<int, CardId>> _plannedFight = new();

    /// <summary>The fights and "deals damage equal to its power" of a spell between two of its targets: (fighter index, victim index, fights back).</summary>
    internal static List<(int Fighter, int Victim, bool Fights)> FightPairs(AbilityDefinition spell)
    {
        var pairs = new List<(int, int, bool)>();
        foreach (var effect in Unwrapped(spell.Effects))
        {
            if (effect is Fight { First.Kind: SubjectKind.Target, Second.Kind: SubjectKind.Target } f) pairs.Add((f.First.Index, f.Second.Index, true));
            else if (effect is DealsDamageEqualToPower { Source.Kind: SubjectKind.Target, To.Kind: SubjectKind.Target } b) pairs.Add((b.Source.Index, b.To.Index, false));
        }
        return pairs;
    }

    /// <summary>
    /// The worth of a fight spell, with its targets planned: our strongest creatures (after the spell's pumps and counters on
    /// them) against the opposing creature worth most that they kill. Null when the spell isn't a fight spell of this shape;
    /// 0 when nothing worth it dies.
    /// </summary>
    private double? FightScore(GameView view, AbilityDefinition spell)
    {
        if (_judgedCard is { } judged) _plannedFight.Remove(judged);
        var pairs = FightPairs(spell);
        if (pairs.Count == 0) return null;
        int victimIndex = pairs[0].Victim;
        if (pairs.Any(p => p.Victim != victimIndex) || victimIndex >= spell.Targets.Count) return null;
        bool fightsBack = pairs.Any(p => p.Fights);

        (int Power, int Toughness) Boost(int index)
        {
            int power = 0, toughness = 0;
            foreach (var effect in Unwrapped(spell.Effects).Where(e => RefersToTarget(e, index)))
            {
                if (effect is PumpUntilEndOfTurn p) { power += p.Power.Estimate; toughness += p.Toughness.Estimate; }
                else if (effect is AddCounters { Kind: CounterKind.PlusOnePlusOne } a) { power += a.Count.Estimate; toughness += a.Count.Estimate; }
            }
            return (power, toughness);
        }

        // Each fighter target gets our strongest creature left that it may target.
        var fighters = new List<(int Index, CardView Card, int Power, int Toughness)>();
        foreach (int index in pairs.Select(p => p.Fighter).Distinct().OrderBy(i => i))
        {
            if (index >= spell.Targets.Count) return null;
            var spec = spell.Targets[index];
            if (spec.Controller == ControllerFilter.Opponent) return null;
            var (power, toughness) = Boost(index);
            var pick = view.Battlefield
                .Where(c => c.Controller == _me && (c.Types & CardType.Creature) != 0 && !Has(c, "Shroud") && Matches(c, spec.Kind)
                            && fighters.All(f => f.Card.Id != c.Id))
                .OrderByDescending(c => (c.Power ?? 0) + (Has(c, "Deathtouch") ? 10 : 0)).ThenBy(CreatureValue)
                .FirstOrDefault();
            if (pick is null)
            {
                if (spec.Optional) continue;
                return 0;
            }
            fighters.Add((index, pick, Math.Max(0, (pick.Power ?? 0) + power), toughness));
        }
        if (fighters.Count == 0) return 0;

        int damage = fighters.Sum(f => f.Power * pairs.Count(p => p.Fighter == f.Index));
        bool deathtouch = fighters.Any(f => f.Power > 0 && Has(f.Card, "Deathtouch"));
        double best = 0;
        CardView? victim = null;
        foreach (var target in LegalHarmTargets(view, spell.Targets[victimIndex]))
        {
            if (target.Card is not { } id || view.FindCard(id) is not { Power: not null } candidate) continue;
            if (!DiesFrom(candidate, damage, 0, deathtouch)) continue;
            double lost = 0;
            if (fightsBack)
            {
                int back = Math.Max(0, candidate.Power ?? 0);
                lost = fighters.Where(f => DiesFrom(f.Card, back, -f.Toughness, back > 0 && Has(candidate, "Deathtouch"))).Sum(f => CreatureValue(f.Card));
            }
            double value = 1 + CreatureValue(candidate) - lost;
            if (value > best) { best = value; victim = candidate; }
        }
        if (victim is null) return 0;
        if (_judgedCard is { } card)
        {
            var plan = fighters.ToDictionary(f => f.Index, f => f.Card.Id);
            plan[victimIndex] = victim.Id;
            _plannedFight[card] = plan;
        }
        return best;
    }

    /// <summary>Whether a spell makes a target player draw (it targets us: card draw, not a trick).</summary>
    internal static bool DrawsForTargetPlayer(AbilityDefinition spell) =>
        Unwrapped(spell.Effects).OfType<DrawCards>().Any(d => d.Who.Kind == SubjectKind.Target && d.Who.Index < spell.Targets.Count
                                                            && spell.Targets[d.Who.Index].Kind == TargetKind.Player);
}
