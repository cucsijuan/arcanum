// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using static Arcanum.Bots.Evaluation;

namespace Arcanum.Bots;

/// <summary>
/// The worth of the instants and sorceries that aren't removal, burn or plain card draw: discard and sacrifice aimed at a
/// player, cards back from a graveyard, counters, copies, creatures kept out of combat, and pumps for the whole team or for
/// one creature in a combat.
/// </summary>
public sealed partial class BotController
{
    private bool WeighsSpells => (Parts & PlanParts.Spells) != 0;

    /// <summary>What making an opponent lose a card from their hand is worth.</summary>
    private const double DiscardedCardWorth = 1.4;

    /// <summary>The creature of ours each pump was cast for (by the spell's card), for its target.</summary>
    private readonly Dictionary<CardId, CardId> _plannedHelp = new();

    /// <summary>The worth of a spell with targets of one of these kinds, or null when it's another kind of spell.</summary>
    private double? AimedScore(GameView view, AbilityDefinition spell, bool mainPhase)
    {
        if (spell.Modes is not null || spell.Targets.Count == 0) return null;
        var effects = Unwrapped(spell.Effects).ToList();
        var first = spell.Targets[0];
        double riders = effects.Sum(e => RiderValue(view, e));

        if (first.Kind == TargetKind.Player && spell.Targets.Count == 1)
        {
            // The opponent the target choice takes: the first one still playing.
            if (view.Players.FirstOrDefault(p => p.Id != _me && !p.HasLost) is not { } foe) return null;
            if (!TargetIsHarmed(spell, 0))
                return DrawsForTargetPlayer(spell) ? null
                    : riders + effects.OfType<GainLife>().Where(g => RefersToTarget(g, 0)).Sum(g => LifeWorth(view) * Amount(g.Amount));
            // Damage to the face alone is kept to finish a player.
            var aimed = effects.Where(e => RefersToTarget(e, 0)).ToList();
            if (aimed.All(e => e is DealDamage)) return null;
            return riders + aimed.Sum(e => HarmToPlayer(view, foe, e));
        }

        if (first.Kind == TargetKind.GraveyardCard && !IsReanimation(spell))
        {
            if (spell.Targets.Any(t => t.Kind != TargetKind.GraveyardCard)) return null;
            if (effects.Any(e => e is ReturnToHand r && IsTarget(r.What, 0)))
                return riders + view.Self.Graveyard.Where(c => first.Filter is not { } f || Hits(f, c)).Select(c => HandWorth(view, c))
                    .OrderByDescending(w => w).Take(spell.Targets.Count).Sum();
            return riders > 0 ? riders : null;
        }

        if (first.Kind is not (TargetKind.Creature or TargetKind.Permanent)) return null;
        var onFirst = effects.Where(e => RefersToTarget(e, 0)).ToList();

        // A copy of a creature: the best one there is to copy.
        if (effects.OfType<CreateTokenCopy>().FirstOrDefault(c => IsTarget(c.Of, 0)) is { ForItsController: false })
            return mainPhase ? riders + CopyChoices(view, first).Select(CreatureValue).DefaultIfEmpty(0).Max() : 0;

        // Kept from attacking or blocking for a turn: worth something against a creature that matters, more so with a card drawn.
        if (first.Controller != ControllerFilter.You && onFirst.Count > 0 && onFirst.All(e => e is PumpUntilEndOfTurn p && KeepsFromCombat(p)))
        {
            var held = view.Battlefield.Where(c => c.Controller != _me && (c.Types & CardType.Creature) != 0 && !Has(c, "Hexproof") && !Has(c, "Shroud"))
                .Select(CreatureValue).DefaultIfEmpty(0).Max();
            if (held <= 0 || !mainPhase) return 0;
            bool attack = onFirst.OfType<PumpUntilEndOfTurn>().Any(p => p.Keywords!.Contains(Keyword.CantAttack));
            return riders + (attack ? 0.6 + 0.15 * held : 0.3);
        }

        // +1/+1 counters stay: as many creatures of ours as it needs, each better by them. More when it does more with them.
        if (onFirst.Count > 0 && spell.Targets.All(t => t.Kind == TargetKind.Creature && t.Controller != ControllerFilter.Opponent)
            && effects.Any(e => e is AddCounters { Kind: CounterKind.PlusOnePlusOne }) && !onFirst.Any(IsHarmful) && FightPairs(spell).Count == 0)
        {
            int ours = view.Battlefield.Count(c => c.Controller == _me && (c.Types & CardType.Creature) != 0);
            if (ours < spell.Targets.Count(t => !t.Optional)) return 0;
            return riders + Enumerable.Range(0, Math.Min(ours, spell.Targets.Count))
                .Sum(i => effects.OfType<AddCounters>().Where(a => a.Kind == CounterKind.PlusOnePlusOne && RefersToTarget(a, i)).Sum(a => 2.0 * Amount(a.Count)));
        }
        return null;
    }

    private static bool IsTarget(Subject s, int index) => s.Kind == SubjectKind.Target && s.Index == index;

    /// <summary>What a point of life gained is worth: more when we're about to lose.</summary>
    private double LifeWorth(GameView view) => InTrouble(view) ? 0.45 : 0.2;

    /// <summary>What the parts of a spell that need no target do for us.</summary>
    private double RiderValue(GameView view, Effect effect) => effect switch
    {
        DrawCards { Who.Kind: SubjectKind.You } d => DrawnCardWorth * Amount(d.Count),
        GainLife { Who.Kind: SubjectKind.You } g => LifeWorth(view) * Amount(g.Amount),
        CreateTokens { Controller.Kind: SubjectKind.You } t => 2 * Amount(t.Count),
        _ => 0,
    };

    /// <summary>What an effect aimed at an opponent takes from them.</summary>
    private double HarmToPlayer(GameView view, PlayerView foe, Effect effect)
    {
        double Drain(int amount) => amount >= foe.Life ? 100 : 0.3 * amount;
        switch (effect)
        {
            case Discard d: return DiscardedCardWorth * Math.Min(Amount(d.Count), foe.Hand.Count);
            case DiscardHand: return DiscardedCardWorth * foe.Hand.Count;
            case DiscardChosenByYou d: return foe.Hand.Count == 0 ? 0 : 0.4 + DiscardedCardWorth * Math.Min(d.Count, foe.Hand.Count);
            case LoseLife l: return Drain(Amount(l.Amount));
            case DealDamage d: return Drain(Amount(d.Amount));
            case Mill m: return Amount(m.Count) >= foe.LibraryCount ? 100 : 0.1 * Amount(m.Count);
            case Sacrifice s:
                // They give up what they'd miss least.
                return view.Battlefield.Where(c => c.Controller == foe.Id && Hits(s.Filter with { Controller = ControllerFilter.Any }, c))
                    .Select(PermanentValue).OrderBy(v => v).Take(Amount(s.Count)).Select(v => 1 + v).Sum();
            default: return 0;
        }
    }

    /// <summary>The creatures a spell that copies its target may copy.</summary>
    private IEnumerable<CardView> CopyChoices(GameView view, TargetSpec spec) =>
        view.Battlefield.Where(c => (c.Types & CardType.Creature) != 0
            && (c.Controller == _me ? spec.Controller != ControllerFilter.Opponent && !Has(c, "Shroud")
                : spec.Controller != ControllerFilter.You && !Has(c, "Hexproof") && !Has(c, "Shroud")));

    /// <summary>The worth of an effect without a target that <see cref="SpellScore"/> doesn't know otherwise.</summary>
    private double UntargetedValue(GameView view, Effect effect)
    {
        if (!WeighsSpells) return effect is PumpUntilEndOfTurn { What.Kind: SubjectKind.Each } ? 0.5 : 0.2;
        switch (effect)
        {
            case PumpUntilEndOfTurn { What: { Kind: SubjectKind.Each, Filter: { } team } } pump: return TeamPumpValue(view, pump, team);
            case LookAtTopTake { TakeTo: Zone.Hand or Zone.Battlefield, Of: null } look: return 1.2 * look.Take;
            case ReturnFromGraveyard { To: Zone.Hand or Zone.Battlefield } back:
                return Math.Min(back.Count, view.Self.Graveyard.Count(c => back.Filter is not { } f || Hits(f with { Controller = ControllerFilter.Any }, c)))
                       * (back.To == Zone.Battlefield ? 4 : DrawnCardWorth);
            case Discard { Who.Kind: SubjectKind.EachOpponent }:
            case DiscardHand { Who.Kind: SubjectKind.EachOpponent }:
            case Sacrifice { Who.Kind: SubjectKind.EachOpponent }:
            case LoseLife { Who.Kind: SubjectKind.EachOpponent }:
                return view.Players.Where(p => p.Id != _me && !p.HasLost).Sum(p => HarmToPlayer(view, p, effect));
            case ExileIt { What: { Kind: SubjectKind.Each, Filter: { } exiled } }: return EachValue(view, exiled);
            case Populate:
                return view.Battlefield.Where(c => c.Controller == _me && c.IsToken && (c.Types & CardType.Creature) != 0).Select(CreatureValue).DefaultIfEmpty(0).Max();
            default: return 0.2;
        }
    }

    /// <summary>
    /// What pumping our whole team is worth: everything when the attack with it finishes a player, and otherwise only what
    /// clearly more damage gets through. Before combat on our own turn; nothing at any other time.
    /// </summary>
    private double TeamPumpValue(GameView view, PumpUntilEndOfTurn pump, ObjectFilter team)
    {
        if (team.Controller == ControllerFilter.Opponent || IsHarmful(pump)) return 0.2;
        return AttackGain(view, c => Hits(team, c) ? Pumped(c, pump) : c) is var gain && gain >= 5 ? Math.Min(gain * 0.4, 100) : gain >= 100 ? 100 : 0;
    }

    /// <summary>A pump on one of our creatures before combat (a sorcery can't wait for the blocks): the creature with which the attack finishes a player.</summary>
    private CardId? FinishingPump(GameView view, PumpUntilEndOfTurn pump) =>
        view.Battlefield.Where(c => c.Controller == _me && CanAttackNow(c))
            .Where(c => AttackGain(view, other => other.Id == c.Id ? Pumped(other, pump) : other) >= 100)
            .Select(c => (CardId?)c.Id).FirstOrDefault();

    private static bool CanAttackNow(CardView c) =>
        (c.Types & CardType.Creature) != 0 && !c.Tapped && (!c.SummoningSick || Has(c, "Haste")) && !Has(c, "Defender") && !Has(c, "Can't attack");

    /// <summary>How much more damage our attack does with a change to our creatures (with the opponent's best blocks); 1000 when only then it finishes them.</summary>
    private double AttackGain(GameView view, Func<CardView, CardView> change)
    {
        if (view.ActivePlayer != _me || view.Step != Step.PrecombatMain) return 0;
        var ours = view.Battlefield.Where(c => c.Controller == _me && CanAttackNow(c)).ToList();
        if (ours.Count == 0) return 0;
        double best = 0;
        foreach (var foe in view.Players.Where(p => p.Id != _me && !p.HasLost))
        {
            var blockers = view.Battlefield.Where(c => c.Controller == foe.Id && (c.Types & CardType.Creature) != 0 && !c.Tapped && !Has(c, "Can't block")).ToList();
            int Damage(List<CardView> attackers)
            {
                var blocks = AssignBlocks(attackers, blockers, foe.Life, (b, a) => CanBlock(b, a) && !Has(a, "Can't be blocked"), a => Has(a, "Menace") ? 2 : 1);
                return attackers.Sum(a => Through(a, blocks[a.Id]) * (Has(a, "Double strike") ? 2 : 1));
            }
            int before = Damage(ours), after = Damage(ours.Select(change).ToList());
            if (before >= foe.Life) return 0; // it wins without help
            best = Math.Max(best, after >= foe.Life ? 1000 : after - before);
        }
        return best;
    }

    /// <summary>A creature as it would be with a pump on it.</summary>
    private CardView Pumped(CardView c, PumpUntilEndOfTurn pump) => c with
    {
        Power = (c.Power ?? 0) + Amount(pump.Power), Toughness = (c.Toughness ?? 0) + Amount(pump.Toughness),
        Keywords = pump.Keywords is { Count: > 0 } more ? c.Keywords.Concat(more.Select(Keywords.DisplayName)).Distinct().ToList() : c.Keywords,
    };

    /// <summary>
    /// Our creature that a pump on it is worth a card for once blocks are known: it survives, or kills what it faces, when
    /// it wouldn't otherwise; or it's unblocked and the damage finishes the player.
    /// </summary>
    private CardView? PumpToWin(GameView view, PumpUntilEndOfTurn pump)
    {
        CardView? best = null;
        double bestGain = 1.5; // worth about a card
        void Consider(CardView c, double gain)
        {
            if (!Has(c, "Shroud") && gain > bestGain) { bestGain = gain; best = c; }
        }
        foreach (var attack in view.Attacks)
        {
            if (view.FindCard(attack.Attacker) is not { } attacker) continue;
            var blockers = attack.Blockers.Select(view.FindCard).OfType<CardView>().ToList();
            // What one side of this combat is worth to us: theirs that die, less ours that die.
            double Outcome(CardView a, IReadOnlyList<CardView> by)
            {
                double attackerLost = Kills(a, by) ? CreatureValue(attacker) : 0;
                double blockersLost = MostLost(a, by);
                return a.Controller == _me ? blockersLost - attackerLost : attackerLost - blockersLost;
            }
            if (attacker.Controller == _me)
            {
                if (attack.IsBlocked && blockers.Count > 0) Consider(attacker, Outcome(Pumped(attacker, pump), blockers) - Outcome(attacker, blockers));
                else if (!attack.IsBlocked && attack.Planeswalker is null)
                {
                    int unblocked = view.Attacks.Where(a => a.Defender == attack.Defender && a.Planeswalker is null && !a.IsBlocked)
                        .Select(a => view.FindCard(a.Attacker)).OfType<CardView>().Sum(Hit);
                    int life = view.Players[attack.Defender.Value].Life;
                    if (unblocked < life && unblocked - Hit(attacker) + Hit(Pumped(attacker, pump)) >= life) Consider(attacker, 100);
                }
            }
            else
            {
                double before = blockers.Count > 0 ? Outcome(attacker, blockers) : 0;
                foreach (var blocker in blockers.Where(b => b.Controller == _me))
                    Consider(blocker, Outcome(attacker, blockers.Select(b => b.Id == blocker.Id ? Pumped(b, pump) : b).ToList()) - before);
            }
        }
        return best;

        static int Hit(CardView c) => Math.Max(0, c.Power ?? 0) * (Has(c, "Double strike") ? 2 : 1);
    }

    /// <summary>Whether a "counter it unless its controller pays" spell counters: they haven't got the mana left to pay.</summary>
    private static bool CountersUnpaid(GameView view, AbilityDefinition spell, StackItemView top) =>
        spell.Effects.Any(e => e is PlayerMayPay { Generic: { IsFixed: true } tax, IfNot: var then } && then.Any(x => x is CounterSpell)
            && view.Battlefield.Count(c => c.Controller == top.Controller && !c.Tapped && c.AbilityTexts.Concat(LandText(c)).Any(t => t.Contains("Add ", StringComparison.Ordinal))) < tax.Value);

    private static IEnumerable<string> LandText(CardView c) => (c.Types & CardType.Land) != 0 ? new[] { "Add " } : Array.Empty<string>();
}
