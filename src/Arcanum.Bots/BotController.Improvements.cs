// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Players;
using Arcanum.Engine.Views;
using static Arcanum.Bots.Evaluation;

namespace Arcanum.Bots;

public sealed partial class BotController
{
    /// <summary>
    /// The newer parts of the bot's play in use (all by default). Each can be turned off, so a bot playing without them
    /// (the earlier play) can be measured against one playing with them.
    /// </summary>
    public Improvements Improve { get; set; } = Improvements.All;

    private bool Improved(Improvements part) => (Improve & part) != 0;

    /// <summary>
    /// An ability with no target that only does us good and costs only mana and tapping its source: cards, tokens, +1/+1
    /// counters on its source, life for us, life or damage for each opponent, scry, surveil, proliferate. Using it with
    /// mana left over is free value. Abilities that cost nothing at all are left out (they could be used forever).
    /// </summary>
    private static bool FreeValue(ActivatedAbility ability)
    {
        var cost = ability.Cost;
        if (ability.Targets.Count > 0 || cost.Extra is not null || cost.SacrificeSelf || cost.ExileSelf || cost.ReturnSelfToHand
            || cost.RemoveCounters > 0 || cost.RemoveCountersX || cost.DiscardX || cost.PayLifeX || cost.SacrificeX || cost.ExileGraveyardX
            || cost.FromGraveyard || cost.Loyalty is not null || cost.LoyaltyX || cost.UntapSelf) return false;
        if (!cost.Tap && cost.Mana.ManaValue == 0) return false;
        var effects = Unwrapped(ability.Effects).ToList();
        return effects.Count > 0 && effects.All(e => e switch
        {
            DrawCards d => d.Who.Kind == SubjectKind.You,
            CreateTokens t => t.Controller.Kind == SubjectKind.You,
            AddCounters c => c.What.Kind == SubjectKind.Self && c.Kind is CounterKind.PlusOnePlusOne or CounterKind.Loyalty,
            GainLife g => g.Who.Kind == SubjectKind.You,
            LoseLife l => l.Who.Kind == SubjectKind.EachOpponent,
            DealDamage d => d.To.Kind == SubjectKind.EachOpponent,
            Scry or Surveil or Proliferate => true,
            _ => false,
        });
    }

    /// <summary>
    /// A creature worth more tapping for its ability than attacking: a {T} ability that makes cards, tokens or counters, or
    /// one that hurts a target (a pinger), which we have the mana to use. Vigilance does both.
    /// </summary>
    private bool TapEngine(GameView view, CardView creature)
    {
        if (Has(creature, "Vigilance") || Rules(view, creature.Id) is not { } rules) return false;
        int lands = view.Battlefield.Count(c => c.Controller == _me && (c.Types & Arcanum.Engine.Cards.CardType.Land) != 0);
        return rules.Abilities.OfType<ActivatedAbility>().Any(a => a.Cost.Tap && !Arcanum.Engine.Game.IsManaAbilityOf(a)
            && a.Cost.Mana.ManaValue <= lands
            && (FreeValue(a) || a.Targets.Count > 0 && TargetIsHarmed(a, 0) && DamageTo(a, 0) > 0 && a.Cost.Extra is null && !a.Cost.SacrificeSelf));
    }

    /// <summary>
    /// Keeps attackers home while the opponents' swing back next turn would kill us through the creatures left to block:
    /// each time the attacker whose staying home stops the most damage, until the swing back isn't lethal (or none attack).
    /// Our own attack winning the game is decided before this (the alpha strike).
    /// </summary>
    private void KeepHomeAgainstCrackback(GameView view, List<AttackDeclaration> declarations)
    {
        int life = view.Self.Life;
        var opponents = view.Players.Where(p => !p.HasLost && p.Id != _me).Select(p => p.Id).ToList();
        var mine = view.Battlefield.Where(c => c.Controller == _me && (c.Types & Arcanum.Engine.Cards.CardType.Creature) != 0 && !Has(c, "Can't block")).ToList();
        int Incoming(IEnumerable<AttackDeclaration> attack)
        {
            var away = attack.Where(d => view.FindCard(d.Attacker) is { } a && !Has(a, "Vigilance")).Select(d => d.Attacker).ToHashSet();
            var guards = mine.Where(c => !away.Contains(c.Id)).ToList();
            int worst = 0;
            foreach (var opponent in opponents)
            {
                var theirs = view.Battlefield.Where(c => c.Controller == opponent && (c.Types & Arcanum.Engine.Cards.CardType.Creature) != 0
                                                         && (c.Power ?? 0) > 0 && !Has(c, "Defender") && !Has(c, "Can't attack")).ToList();
                if (theirs.Count == 0) continue;
                var blocks = AssignBlocks(theirs, guards, life, (b, a) => CanBlock(b, a) && !Has(a, "Can't be blocked"), a => Has(a, "Menace") ? 2 : 1);
                worst = Math.Max(worst, theirs.Sum(a => Through(a, blocks[a.Id])));
            }
            return worst;
        }
        while (declarations.Count > 0 && Incoming(declarations) >= life)
        {
            var keep = declarations.MinBy(d => Incoming(declarations.Where(x => x != d)))!;
            if (Incoming(declarations.Where(x => x != keep)) >= Incoming(declarations)) break; // staying home doesn't help
            declarations.Remove(keep);
        }
    }

    /// <summary>Life the modes chosen earlier this turn will still cost (triggers chosen together, before any resolves).</summary>
    private (int Turn, int Life, int Loss) _pendingLoss;

    /// <summary>The life a mode makes its controller lose for sure ("you lose 2 life").</summary>
    private static int ModeLifeCost(Mode mode) =>
        Unwrapped(mode.Effects).OfType<LoseLife>().Where(l => l.Who.Kind == SubjectKind.You && l.Amount.Kind == QuantityKind.Fixed).Sum(l => l.Amount.Value);

    /// <summary>
    /// The best <paramref name="count"/> modes of <paramref name="ranked"/> that leave us a safe life total, counting the life
    /// that modes chosen earlier this turn (not resolved yet) will cost: an optional mode that would bring us below that is
    /// skipped, and the modes we must choose are the cheapest in life when the best would.
    /// </summary>
    private List<int> LifeSafeModes(GameView view, List<int> ranked, int count, int min, Func<int, int> cost)
    {
        int life = view.Self.Life;
        int pending = _pendingLoss.Turn == view.TurnNumber && _pendingLoss.Life == life ? _pendingLoss.Loss : 0;
        // Keep enough life not to die to the table's next swings: a quarter of the starting total, at least 5.
        int floor = Math.Max(5, view.Players.Max(p => p.Life) / 4);
        int spent = pending;
        var chosen = new List<int>();
        foreach (int i in ranked)
        {
            if (chosen.Count >= count) break;
            if (cost(i) > 0 && life - spent - cost(i) < floor) continue;
            chosen.Add(i);
            spent += cost(i);
        }
        foreach (int i in ranked.Where(i => !chosen.Contains(i)).OrderBy(cost))
        {
            if (chosen.Count >= min) break;
            chosen.Add(i);
            spent += cost(i);
        }
        _pendingLoss = (view.TurnNumber, life, spent);
        return chosen.OrderBy(i => i).ToList();
    }

    private static readonly HashSet<TriggerEvent> TargetedSelf = new()
    {
        TriggerEvent.BecomesTargetOfOpponent, TriggerEvent.BecomesTargetOfOpponentSpell, TriggerEvent.BecomesTargetOfSpell, TriggerEvent.BecomesTarget,
    };

    private static readonly HashSet<TriggerEvent> TargetedAny = new() { TriggerEvent.PermanentBecomesTargetOfOpponent, TriggerEvent.PermanentBecomesTargetOfAny };

    /// <summary>
    /// The damage or life loss aiming at <paramref name="target"/> costs us: its controller's triggers on "becomes the target"
    /// that hurt the player who targeted ("deals 3 damage to that player").
    /// </summary>
    private int TargetingPunishment(GameView view, CardView target)
    {
        if (target.Controller == _me) return 0;
        int total = 0;
        foreach (var source in view.Battlefield.Where(c => c.Controller == target.Controller))
        {
            if (Rules(view, source.Id) is not { } rules) continue;
            foreach (var t in rules.Abilities.OfType<TriggeredAbility>())
            {
                bool applies = TargetedSelf.Contains(t.Trigger) ? source.Id == target.Id
                    : TargetedAny.Contains(t.Trigger) && (t.Filter is not { } f
                        || ((f.Types == 0 || (target.Types & f.Types) != 0) && (f.Subtype is null || target.Subtypes.Contains(f.Subtype))));
                if (!applies) continue;
                foreach (var e in Unwrapped(t.Effects))
                    total += e switch
                    {
                        DealDamage { Amount.Kind: QuantityKind.Fixed } d when d.To.Kind == SubjectKind.TriggeredPlayer => d.Amount.Value,
                        LoseLife { Amount.Kind: QuantityKind.Fixed } l when l.Who.Kind == SubjectKind.TriggeredPlayer => l.Amount.Value,
                        _ => 0,
                    };
            }
        }
        return total;
    }

    /// <summary>Targets whose punishment, added to what the targets already chosen cost, would leave us too low are dropped.</summary>
    private List<Target> AffordableTargets(GameView view, List<Target> real, List<Target> chosen)
    {
        int Cost(Target t) => t.Card is { } c && view.FindCard(c) is { Zone: Arcanum.Engine.State.Zone.Battlefield } card ? TargetingPunishment(view, card) : 0;
        int spent = chosen.Sum(Cost);
        int floor = Math.Max(5, view.Players.Max(p => p.Life) / 4);
        return real.Where(t => Cost(t) == 0 || view.Self.Life - spent - Cost(t) >= floor).ToList();
    }

    /// <summary>A land whose entering returns a land its controller controls to the hand ("bounce lands").</summary>
    private bool BouncesALand(GameView view, PlayLand land) =>
        Rules(view, land.Card) is { } rules
        && rules.Abilities.OfType<TriggeredAbility>().Any(t => t.Trigger == TriggerEvent.EntersBattlefield && Unwrapped(t.Effects).Any(e => e is ReturnToHand));

    /// <summary>
    /// A spell that hits every creature (or permanent) of a kind, ours included: destroy, exile or damage each one, or
    /// "each creature gets -N/-N".
    /// </summary>
    private static bool IsSweeper(AbilityDefinition spell) => Unwrapped(spell.Effects).Any(e => e switch
    {
        Destroy { What.Kind: SubjectKind.Each } => true,
        ExileIt { What.Kind: SubjectKind.Each } => true,
        DealDamage { To.Kind: SubjectKind.Each } => true,
        PumpUntilEndOfTurn { What.Kind: SubjectKind.Each } p => IsHarmful(p),
        _ => false,
    });

    /// <summary>
    /// When a sweeper worth casting is among this turn's spells and the mana pays for it and the chosen permanent spell
    /// both, the sweeper goes first: a creature (or our commander) cast before it would die to it.
    /// </summary>
    private CastSpell SweeperBefore(GameView view, List<(CastSpell Cast, double Score, int Cost)> scored, CastSpell chosen)
    {
        if (SpellRules(view, chosen) is not { } rules || rules.Spell is { } chosenSpell && IsSweeper(chosenSpell) || !rules.Types.IsPermanent()) return chosen;
        int chosenCost = scored.FirstOrDefault(s => s.Cast == chosen).Cost;
        int mana = AvailableMana(view);
        var sweeper = scored.Where(s => s.Cast != chosen && s.Cost + chosenCost <= mana && SpellRules(view, s.Cast)?.Spell is { } spell && IsSweeper(spell))
            .OrderByDescending(s => s.Score).FirstOrDefault();
        return sweeper.Cast ?? chosen;
    }

    /// <summary>
    /// What makes an opponent's permanent a real threat beyond its body: their commander (the deck is built around it), and
    /// abilities that keep giving value (triggered and activated ones other than mana abilities).
    /// </summary>
    private double ThreatBonus(GameView view, CardView c)
    {
        if (!Improved(Improvements.Threats)) return 0;
        double bonus = c.IsCommander ? 4 : 0;
        if (Rules(view, c.Id) is { } rules && c.AbilityTexts.Count > 0)
            bonus += rules.Abilities.Count(a => a is TriggeredAbility || a is ActivatedAbility act && !Arcanum.Engine.Game.IsManaAbilityOf(act)) * 1.0;
        return bonus;
    }
}

/// <summary>The newer parts of a bot's play, each one measured against the play without it.</summary>
[Flags]
public enum Improvements
{
    None = 0,
    /// <summary>Creatures with a useful {T} ability stay home to use it instead of attacking (unless the attack wins).</summary>
    TapEngines = 1,
    /// <summary>Leftover mana goes into abilities that only do good: tokens, cards, counters, drain, scry.</summary>
    MoreActivations = 2,
    /// <summary>Removal aims at what matters: an opponent's commander and permanents with abilities that keep giving value.</summary>
    Threats = 4,
    /// <summary>Thinking ahead also tries the opponents' most valuable permanents as the target of a planned removal spell or ability.</summary>
    SearchTargets = 8,
    /// <summary>Attackers stay home when the opponents' swing back would otherwise be lethal.</summary>
    Crackback = 16,
    /// <summary>An Equipment waits until there's a creature to carry it.</summary>
    EquipmentNeedsCreature = 32,
    /// <summary>A sweeper cast in the same turn as a creature goes first, so it doesn't kill what we just cast.</summary>
    SweeperFirst = 64,
    /// <summary>A land that returns a land to the hand isn't played while it is our only land (it would bounce itself forever).</summary>
    BounceLands = 128,
    /// <summary>Optional modes that make us lose life are skipped when they would leave us too low (counting modes chosen before).</summary>
    LifeSafeModes = 256,
    /// <summary>Opposing permanents that hurt whoever targets them are left alone when that would leave us too low.</summary>
    PunishingTargets = 512,
    All = ~0,
}
