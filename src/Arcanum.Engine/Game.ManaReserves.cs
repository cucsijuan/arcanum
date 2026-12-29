// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.Rules;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

/// <summary>
/// Mana sources that the rest of a cost also needs. "{1}, Sacrifice an artifact" with two artifacts that sacrifice themselves for
/// mana is payable: one gives the mana, the other is sacrificed. So the sources kept back while the mana is paid are the fewest that
/// leave the other costs payable, and among the sets of that kind, one the mana can be paid without.
/// </summary>
public sealed partial class Game
{
    /// <summary>
    /// What the other parts of a cost need after its mana is paid. <see cref="Lost"/> are the permanents that would no longer do if
    /// they gave mana, and <see cref="Enough"/> tells whether those costs can be paid with only these of them left.
    /// </summary>
    private sealed record ManaReserveNeed(IReadOnlyList<Card> Lost, Func<IReadOnlySet<CardId>, bool> Enough, Func<CardId, string> PartsOf);

    /// <summary>What may not give mana while it's paid: a source's ability, one that removes any number of counters with the number it would remove.</summary>
    private delegate bool ReserveBars(Card source, ManaOption option);

    /// <summary>The ways to leave a part of a cost payable, each as what it bars; first those that agree with what the player picked, if anything.</summary>
    private delegate IEnumerable<ReserveBars> ReserveWays(ExtraPicksKept? picks);

    /// <summary>One thing a cost asks for: any one of these permanents, a different one for each slot.</summary>
    private sealed class ReserveSlots
    {
        public readonly List<HashSet<CardId>> Slots = new();
        public readonly List<Func<Func<CardId, bool>, bool>> Others = new();

        /// <summary>Every permanent some part of the need could use.</summary>
        public readonly HashSet<CardId> Useful = new();

        private readonly List<IReadOnlySet<CardId>> _parts = new();

        /// <summary>Which parts of the need a permanent is good for: alike ones are interchangeable only when it's the same.</summary>
        public string PartsOf(CardId id) => string.Join(',', Enumerable.Range(0, _parts.Count).Where(i => _parts[i].Contains(id)));

        /// <summary>A need that isn't a number of permanents: it holds when these, as far as they're still there, are enough.</summary>
        public void AddOther(IEnumerable<CardId> useful, Func<Func<CardId, bool>, bool> enough)
        {
            var ids = useful.ToHashSet();
            Useful.UnionWith(ids);
            _parts.Add(ids);
            Others.Add(enough);
        }

        public void Add(IEnumerable<Card> candidates, int count)
        {
            var ids = candidates.Select(c => c.Id).ToHashSet();
            Useful.UnionWith(ids);
            _parts.Add(ids);
            for (int i = 0; i < count; i++) Slots.Add(ids);
        }

        /// <summary>Whether every slot gets a permanent of its own among those still there (a bipartite matching).</summary>
        public bool Filled(Func<CardId, bool> there)
        {
            var takenBy = new Dictionary<CardId, int>();
            bool Assign(int slot, HashSet<CardId> seen)
            {
                foreach (var id in Slots[slot])
                {
                    if (!there(id) || !seen.Add(id)) continue;
                    if (takenBy.TryGetValue(id, out int other) && !Assign(other, seen)) continue;
                    takenBy[id] = slot;
                    return true;
                }
                return false;
            }
            for (int i = 0; i < Slots.Count; i++)
                if (!Assign(i, new HashSet<CardId>())) return false;
            return Others.All(o => o(there));
        }
    }

    /// <summary>Whether giving mana this way makes the permanent leave the battlefield.</summary>
    private static bool LeavesForMana(Card source, ManaOption option) => source.Definition.SacrificeForMana || option.SacrificeSelf || option.ExileSelf;

    /// <summary>
    /// The needs of these extra costs: permanents to tap, and permanents (or counters on them) that must still be there. Other
    /// parts of the cost already tap those in <paramref name="tapped"/> and sacrifice those in <paramref name="sacrificed"/>.
    /// </summary>
    private List<ReserveWays> ManaReserveNeeds(PlayerId player, CardId source, IEnumerable<ExtraCost> extras, IReadOnlySet<CardId> tapped, IReadOnlySet<CardId> sacrificed, Action<ReserveSlots, ReserveSlots>? more = null)
    {
        var tap = new ReserveSlots();
        var stay = new ReserveSlots();
        var needs = new List<ReserveWays>();
        foreach (var unresolved in extras)
        {
            var extra = ResolvedExtra(player, unresolved, source)!;
            if (extra.Forage && ForageWays(player, extra, source) is [true]) extra = Foraging(extra, true);
            if (extra.TapCreatures is { } tapFilter) tap.Add(TapCandidates(player, tapFilter, source).Where(c => !tapped.Contains(c.Id)), extra.TapCount);
            if (extra.CrewPower > 0)
            {
                var crew = TapCandidates(player, new ObjectFilter(CardType.Creature, Other: true), source).Where(c => CanTapToCrew(extra, c) && !tapped.Contains(c.Id)).ToList();
                tap.AddOther(crew.Select(c => c.Id), there => crew.Where(c => there(c.Id)).Sum(c => Math.Max(0, TappingPower(extra, c))) >= extra.CrewPower);
            }
            if (extra.Sacrifice is { } sacrifice)
            {
                var candidates = SacrificeCandidates(player, sacrifice, source).Where(c => !sacrificed.Contains(c.Id)).ToList();
                if (extra.SacrificeEachOf is { } each)
                    foreach (var filter in each)
                        stay.Add(candidates.Where(c => Matches(filter with { Controller = ControllerFilter.Any }, c, player, State.GetCard(source), player)), 1);
                else stay.Add(candidates, extra.SacrificeCount);
                if (extra.SacrificeDifferentNames)
                    stay.AddOther(candidates.Select(c => c.Id), there => candidates.Where(c => there(c.Id)).Select(c => c.Name).Distinct().Count() >= extra.SacrificeCount);
            }
            if (extra.ReturnToHand is { } returned) stay.Add(ReturnCandidates(player, returned, source, extra.ReturnToHandExcept, extra.ReturnToHandBeam), extra.ReturnToHandCount);
            if (extra is { ExileYouControl: { } exiledAny, ExileYouControlEachOf: { } exiledEach })
                foreach (var filter in exiledEach)
                    stay.Add(ExilablePermanents(player, exiledAny, source).Where(c => Matches(filter with { Controller = ControllerFilter.Any }, c, player, State.GetCard(source), player)), 1);
            else if (extra.ExileYouControl is { } exiled) stay.Add(ExilablePermanents(player, exiled, source), extra.ExileYouControlCount);
            if (extra.Blight > 0) stay.AddOther(BlightCandidates(player).Select(c => c.Id), there => BlightCandidates(player).Any(c => there(c.Id)));
            if (extra.Behold is not null || extra.BeholdChooseType)
            {
                var beheld = BeholdCandidates(player, extra.Behold ?? new ObjectFilter(CardType.Creature), source, extra.BeholdWarpedExile);
                stay.AddOther(beheld.Select(c => c.Id), there => extra.BeholdChooseType
                    ? beheld.Where(c => there(c.Id)).SelectMany(c => CreatureTypeOptions(player).Where(c.HasSubtype)).GroupBy(t => t).Any(g => g.Count() >= extra.BeholdCount)
                    : beheld.Count(c => there(c.Id)) >= extra.BeholdCount);
            }
            if (extra.RemoveCountersFromYourCreatures > 0)
            {
                AddCounterNeed(needs, CounterHolders(player, extra, source), c => RemovableCounters(c, extra), extra.RemoveCountersFromYourCreatures,
                    kind => extra.RemoveCountersKind is { } only ? kind == only : extra.RemoveCounterKinds is not { } among || among.Contains(kind),
                    extra.RemoveCountersFromOne, extra.RemoveCountersFromDifferent);
            }
        }
        more?.Invoke(tap, stay);
        void Need(ReserveSlots slots, Func<Card, ManaOption, bool> bars, bool tapping)
        {
            if (slots.Slots.Count == 0 && slots.Others.Count == 0) return;
            var lost = State.PermanentsControlledBy(player).Where(c => !c.Tapped && slots.Useful.Contains(c.Id) && c.ManaOptions.Any(o => bars(c, o))).ToList();
            var ids = lost.Select(c => c.Id).ToHashSet();
            if (lost.Count == 0) return;
            var need = new ManaReserveNeed(lost, kept => slots.Filled(id => !ids.Contains(id) || kept.Contains(id)), slots.PartsOf);
            needs.Add(picks => ReserveSets(need, picks is null ? new HashSet<CardId>() : tapping ? picks.Tapped : picks.Kept)
                .Select(kept => (ReserveBars)((s, o) => kept.Contains(s.Id) && bars(s, o))));
        }
        Need(tap, (_, _) => true, tapping: true);
        Need(stay, LeavesForMana, tapping: false);
        return needs;
    }

    /// <summary>
    /// Counters a cost removes after its mana is paid: enough have to be left on the permanents that hold them. A holder that may leave
    /// the battlefield for mana, or give its counters for it, keeps only as many as the cost takes from it and may still give the others.
    /// </summary>
    private static void AddCounterNeed(List<ReserveWays> needs, IReadOnlyList<Card> holders, Func<Card, int> count, int needed, Func<CounterKind, bool> counts,
        bool fromOne = false, bool fromDifferent = false)
    {
        bool Bars(Card c, ManaOption o, int left) => LeavesForMana(c, o) || (o.RemovesCounters is { } kind && counts(kind) && count(c) - o.Amount < left);
        var held = holders.Where(c => count(c) > 0).ToList();
        var lossy = held.Where(c => c.Zone == Zone.Battlefield && !c.Tapped && c.ManaOptions.Any(o => LeavesForMana(c, o) || (o.RemovesCounters is { } kind && counts(kind))))
            .OrderBy(c => c.ManaOptions.SelectMany(o => o.Types).Distinct().Count()).ToList();
        if (lossy.Count == 0) return;
        var safe = held.Except(lossy).Select(count).ToList();
        if (fromOne ? safe.Any(n => n >= needed) : (fromDifferent ? safe.Count : safe.Sum()) >= needed) return;

        needs.Add(picks =>
        {
            // Alike holders are interchangeable: the first of them never keeps fewer than the next.
            var groups = lossy.GroupBy(c => (c.Definition, c.Name, c.Power, c.IsSummoningSick, Counters: string.Join(',', c.Counters.Where(k => k.Value > 0).OrderBy(k => k.Key).Select(k => $"{k.Key}{k.Value}")),
                Picked: picks is not null && (picks.Tapped.Contains(c.Id) || picks.Kept.Contains(c.Id)), Mana: ManaLook(c))).Select(g => g.ToList()).ToList();
            IEnumerable<Dictionary<CardId, int>> Leaving(int group, int index, int rest, int most, Dictionary<CardId, int> left)
            {
                if (rest == 0) { yield return left; yield break; }
                if (group == groups.Count) yield break;
                if (index < groups[group].Count)
                {
                    var holder = groups[group][index];
                    for (int n = Math.Min(rest, Math.Min(most, fromDifferent ? 1 : count(holder))); n > 0; n--)
                        foreach (var way in Leaving(group, index + 1, rest - n, n, new Dictionary<CardId, int>(left) { [holder.Id] = n })) yield return way;
                }
                foreach (var way in Leaving(group + 1, 0, rest, int.MaxValue, left)) yield return way;
            }
            var ways = fromOne ? groups.Where(g => count(g[0]) >= needed).Select(g => new Dictionary<CardId, int> { [g[0].Id] = needed })
                : Leaving(0, 0, needed - (fromDifferent ? safe.Count : safe.Sum()), int.MaxValue, new Dictionary<CardId, int>());
            return ways.Select(left => (ReserveBars)((c, o) => left.TryGetValue(c.Id, out int n) && Bars(c, o, n)));
        });
    }

    private static string ManaLook(Card c) => string.Join('/', c.ManaOptions.Select(o => $"{string.Join(',', o.Types)}x{o.Produces}{o.OnlyFor is not null}{o.LifeCost}"));

    /// <summary>
    /// The smallest sets of sources to keep back for one need, starting from <paramref name="chosen"/> (what the player picked for the
    /// cost). Sources that are alike are tried once.
    /// </summary>
    private static IEnumerable<HashSet<CardId>> ReserveSets(ManaReserveNeed need, IReadOnlySet<CardId> chosen)
    {
        var start = need.Lost.Where(c => chosen.Contains(c.Id)).Select(c => c.Id).ToHashSet();
        if (need.Enough(start)) { yield return start; yield break; }
        var rest = need.Lost.Where(c => !start.Contains(c.Id)).ToList();
        var all = need.Lost.Select(c => c.Id).ToHashSet();
        if (!need.Enough(all)) yield break;
        var groups = rest.GroupBy(c => (c.Definition, c.Name, c.Power, c.Counters.Values.Sum(), c.IsSummoningSick, Parts: need.PartsOf(c.Id), Mana: ManaLook(c)))
            .Select(g => g.ToList()).OrderBy(g => g[0].ManaOptions.SelectMany(o => o.Types).Distinct().Count()).ToList();
        var found = new List<HashSet<CardId>>();
        IEnumerable<HashSet<CardId>> Of(int group, int size, HashSet<CardId> kept)
        {
            if (size == 0) { yield return kept; yield break; }
            if (group == groups.Count) yield break;
            for (int n = Math.Min(size, groups[group].Count); n >= 0; n--)
                foreach (var set in Of(group + 1, size - n, kept.Concat(groups[group].Take(n).Select(c => c.Id)).ToHashSet())) yield return set;
        }
        for (int size = 1; size <= rest.Count; size++)
        {
            // Once every set of a size is enough or holds a smaller one that is, every bigger set holds one of them.
            bool open = false;
            foreach (var set in Of(0, size, start))
            {
                if (found.Any(f => f.IsSubsetOf(set))) continue;
                if (!need.Enough(set)) { open = true; continue; }
                found.Add(set);
                yield return set;
            }
            if (!open) yield break;
        }
    }

    /// <summary>
    /// The mana sources usable while the other parts of a cost stay payable: with the cards already picked for them kept back when the
    /// mana can be paid without those, otherwise with the first of the smallest sets that works. Null if the mana can't be paid so.
    /// </summary>
    private static ManaPayment.OptionUsable? KeepingBack(IReadOnlyList<ReserveWays> needs, ManaPayment.OptionUsable usable, Func<ManaPayment.OptionUsable, bool> payable, ExtraPicksKept? picks)
    {
        if (!payable(usable)) return null;
        if (needs.Count == 0) return usable;
        IEnumerable<ManaPayment.OptionUsable> Ways(int index, ManaPayment.OptionUsable current, ExtraPicksKept? agreeing)
        {
            if (index == needs.Count) { yield return current; yield break; }
            foreach (var bars in needs[index](agreeing))
                foreach (var way in Ways(index + 1, (s, o) => !bars(s, o) && current(s, o), agreeing))
                    yield return way;
        }
        return (picks is null ? null : Ways(0, usable, picks).FirstOrDefault(w => payable(w))) ?? Ways(0, usable, null).FirstOrDefault(w => payable(w));
    }

    /// <summary>The permanents a player already picked for the other parts of a cost: those to tap, and those to sacrifice, exile, return, ….</summary>
    private sealed record ExtraPicksKept(IReadOnlySet<CardId> Tapped, IReadOnlySet<CardId> Kept)
    {
        public static ExtraPicksKept Of(params ExtraPicks[] picks)
        {
            var chosen = picks.SelectMany(p => p.Chosen).ToList();
            return new(chosen.Where(c => c.Key == ExtraChoice.Tap).SelectMany(c => c.Value).ToHashSet(), chosen.Where(c => c.Key != ExtraChoice.Tap).SelectMany(c => c.Value).ToHashSet());
        }
    }

    /// <summary>The mana sources that can pay <paramref name="cost"/> for an ability with the rest of its cost still payable; null when none can.</summary>
    private ManaPayment.OptionUsable? AbilityManaUsable(Card source, ActivatedAbility ability, PlayerId player, ManaCost cost, ExtraPicksKept? picks = null)
    {
        var exclude = ability.Cost.Tap ? source.Id : (CardId?)null;
        var usable = UsableFor(source, isAbility: true, ability.IsEquip, ability.Cost.Mana?.XCount > 0, ability.PowerUp, ability.Cost.ExileFaceDown, GainsClassLevel(ability));
        var units = UnitUsableFor(source, isAbility: true, ability.IsEquip, ability.Cost.Mana?.XCount > 0, ability.PowerUp, ability.Cost.ExileFaceDown, GainsClassLevel(ability));
        var extra = TapsOthers(ability.Cost, ability.Cost.Extra);
        var needs = ManaReserveNeeds(player, source.Id, extra is null ? Array.Empty<ExtraCost>() : new[] { extra }, new HashSet<CardId>(), new HashSet<CardId>(), (tap, stay) =>
        {
            // The source, or what gives it the ability, leaves or loses counters as part of the cost: it can't be gone by then.
            var own = ability.Cost;
            if (source.Zone == Zone.Battlefield && (own.SacrificeSelf || own.ExileSelf || own.ReturnSelfToHand || own.SelfToLibraryBottom)) stay.AddOther(new[] { source.Id }, there => there(source.Id));
            if (ability.GrantedBy is not { } granter) return;
            if (own.SacrificeGranter || own.ExileGranter || own.UnattachGranter) stay.AddOther(new[] { granter }, there => there(granter));
            if (own.TapGranter) tap.AddOther(new[] { granter }, there => there(granter));
        });
        // Counters the cost takes from the source itself ("{1}, Remove a charge counter from this").
        if (ability.Cost.RemoveCounters > 0 && source.Zone == Zone.Battlefield)
            AddCounterNeed(needs, new[] { source }, c => c.CounterCount(ability.Cost.RemoveCounterKind), ability.Cost.RemoveCounters, kind => kind == ability.Cost.RemoveCounterKind);
        return KeepingBack(needs, usable, u => ability.Waterbend ? WaterbendPayable(player, cost, cost.Generic, exclude, u, units)
            : LifeAffordable(player, cost).Any(m => m.Variants().Any(v => ManaPayment.FindPlan(State, player, v, exclude, u, units) is not null)), picks);
    }

    /// <summary>The mana sources that can pay <paramref name="cost"/> for a spell with its other costs still payable; null when none can.</summary>
    private ManaPayment.OptionUsable? SpellManaUsable(Card card, PlayerId caster, CastingChoices c, ManaCost cost, int waterbend = 0, ExtraPicksKept? picks = null)
    {
        bool costHasX = card.Definition.ManaCost.XCount > 0;
        var usable = UsableFor(card, isAbility: false, costHasX: costHasX);
        var units = UnitUsableFor(card, isAbility: false, costHasX: costHasX);
        // Permanents another part of the cost taps or sacrifices give no mana.
        var tapped = c.Improvised.Concat(c.Convoked).ToHashSet();
        if (c.HarmonizeTapped is { } harmonizer) tapped.Add(harmonizer);
        var sacrificed = new[] { c.EmergeSacrificed, c.OfferingSacrificed }.OfType<CardId>().ToHashSet();
        ManaPayment.OptionUsable unspent = tapped.Count + sacrificed.Count == 0 ? usable : (s, o) => !tapped.Contains(s.Id) && !sacrificed.Contains(s.Id) && usable(s, o);
        var needs = ManaReserveNeeds(caster, card.Id, NonManaCastingCosts(card, c), tapped, sacrificed, (tap, _) =>
        {
            if (c.ConspireCount > 0) tap.Add(ConspireCandidates(card, caster).Where(x => !tapped.Contains(x.Id)), 2 * c.ConspireCount);
        });
        return KeepingBack(needs, unspent, u => waterbend > 0 ? WaterbendPayable(caster, cost, waterbend, card.Id, u, units)
            : LifeAffordable(caster, cost).Any(m => m.Variants().Any(v => ManaPayment.FindPlan(State, caster, v, usable: u, unitUsable: units) is not null)), picks);
    }
}
