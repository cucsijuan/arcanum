// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine.Rules;

/// <summary>Which pool mana and which sources (tapped for which type) pay a cost.</summary>
public sealed record PaymentPlan(IReadOnlyList<ManaType> FromPool, IReadOnlyList<ManaTap> Taps);

/// <summary>
/// Mana payment helpers. Floating mana is always spent first; the auto-pay solver then pays specific pips
/// with the least flexible sources and generic with whatever is left (auto-tap).
/// </summary>
public static class ManaPayment
{
    /// <summary>
    /// Which of a source's mana abilities may pay for what is being paid (restricted mana, rule 106.6). An ability that removes any
    /// number of counters is asked about with the number it would remove as its <see cref="ManaOption.Amount"/>: fewer may be fine when more aren't.
    /// </summary>
    public delegate bool OptionUsable(Card source, ManaOption option);

    /// <summary>Unrestricted mana abilities only (floating mana, unknown use).</summary>
    public static readonly OptionUsable Unrestricted = (_, option) => option.OnlyFor is null && !option.XCostsOnly;

    /// <summary>"Spend this mana only to … or pay a cost that contains {C}": what else may pay when the cost has a {C} in it.</summary>
    public static (OptionUsable?, Func<ManaUnit, bool>?) ForCost(ManaCost cost, OptionUsable? usable, Func<ManaUnit, bool>? unitUsable) =>
        !cost.Pips.Contains(ManaType.Colorless) ? (usable, unitUsable)
            : ((source, option) => (usable ?? Unrestricted)(source, option) || option.ForColorlessCosts,
               unit => (unitUsable?.Invoke(unit) ?? (unit.OnlyFor is null && !unit.XCostsOnly)) || unit.ForColorlessCosts);

    /// <summary>Mana abilities usable here that their controller can also afford (life costs, rule 119.4).</summary>
    public static OptionUsable Affordable(GameState state, OptionUsable? usable) =>
        (source, option) => (usable ?? Unrestricted)(source, option) && option.LifeCost <= state.GetPlayer(source.Controller).Life
                            && !(option.OncePerTurn && source.ManaOptionsUsedThisTurn.Contains(option))
                            && (option.LifeCost == 0 || state.GetPlayer(source.Controller).CantLoseLifeTurn != state.TurnNumber) // rule 119.8
                            && !(state.CostsCantTakeLife && option.LifeCost > 0) && !((option.SacrificeSelf || source.Definition.SacrificeForMana) && state.CostsCantSacrifice(source));

    /// <summary>Indices of the source's mana abilities usable here.</summary>
    public static List<int> UsableOptions(Card source, OptionUsable? usable) =>
        Enumerable.Range(0, source.ManaOptions.Count).Where(i => source.ManaOptions[i].Produces > 0 && UsableRemoving(source, source.ManaOptions[i], 1, usable)
            && !(source.ManaOptions[i].OncePerTurn && source.ManaOptionsUsedThisTurn.Contains(source.ManaOptions[i]))).ToList();

    private static bool UsableRemoving(Card source, ManaOption option, int counters, OptionUsable? usable) =>
        (usable ?? Unrestricted)(source, option.RemovesCounters is null ? option : option with { Amount = counters });

    /// <summary>How much one activation can add here: for an ability that removes any number of counters, the most it may remove.</summary>
    public static int UsableAmount(Card source, int option, OptionUsable? usable)
    {
        var mana = source.ManaOptions[option];
        if (mana.RemovesCounters is null) return mana.Amount;
        int most = mana.Amount;
        while (most > 0 && !UsableRemoving(source, mana, most, usable)) most--;
        return most;
    }

    /// <summary>Whether a tap is one of those a payment offers, removing no more counters than it allows.</summary>
    public static bool Offered(IEnumerable<ManaSourceOption> sources, Card source, ManaTap tap) =>
        sources.Any(s => s.Source == tap.Source && s.Option == tap.Option && s.Types.Contains(tap.Type)
            && (!s.AnyAmount || (tap.Combination?.Count ?? AmountOf(source, tap)) <= s.Amount));

    /// <param name="exclude">A permanent that can't be tapped for mana here (it is tapping for an ability's cost).</param>
    /// <param name="includeTaxed">Also those whose mana abilities cost extra mana (<see cref="Card.ManaAbilityTax"/>): only as an action of their own.</param>
    public static IEnumerable<Card> AvailableSources(GameState state, PlayerId player, CardId? exclude = null, OptionUsable? usable = null, bool includeTaxed = false) =>
        state.PermanentsControlledBy(player)
            .Where(c => !c.Tapped && (includeTaxed || c.ManaAbilityTax == 0) && c.Id != exclude && !c.AbilitiesCantBeActivated && !state.ActivationLockedFor(c, player) && UsableOptions(c, Affordable(state, usable)).Count > 0)
            // Creatures can't use {T} abilities while summoning sick (rule 302.6), unless they may as though they had haste.
            .Where(c => !c.IsSummoningSick || state.PermanentsControlledBy(player).Any(p => p.HasTextAbilities && p.Definition.YourCreaturesActivateAsThoughHaste));

    /// <summary>
    /// Spends floating mana on <paramref name="cost"/>: specific pips first, then generic. Restricted mana is used only
    /// where <paramref name="unitUsable"/> allows, and before ordinary mana (it's the less flexible kind).
    /// <paramref name="plainUsed"/> and <paramref name="specialUsed"/> receive what would be spent.
    /// </summary>
    public static (List<ManaType> FromPool, ManaCost Remaining) ApplyPool(ManaCost cost, ManaPool pool, Func<ManaUnit, bool>? unitUsable = null,
        List<ManaType>? plainUsed = null, List<ManaUnit>? specialUsed = null)
    {
        var plain = pool.Clone();
        // Ordinary mana is usable unless the payment takes only some kind of restricted mana ("only mana produced by creatures").
        if (unitUsable is not null && !unitUsable(ManaUnit.Ordinary)) plain = new ManaPool();
        var specials = pool.Special.Where(u => unitUsable?.Invoke(u) ?? (u.OnlyFor is null && !u.XCostsOnly)).ToList();
        var fromPool = new List<ManaType>();
        var remainingPips = new List<ManaType>();
        bool Take(ManaType type)
        {
            // Mana that can't pay generic costs goes to the symbols first.
            int i = specials.FindIndex(u => u.Type == type && u.CantPayGeneric);
            if (i < 0) i = specials.FindIndex(u => u.Type == type);
            if (i >= 0) { specialUsed?.Add(specials[i]); specials.RemoveAt(i); fromPool.Add(type); return true; }
            if (plain[type] > 0) { plain.Remove(type); plainUsed?.Add(type); fromPool.Add(type); return true; }
            return false;
        }
        foreach (var pip in cost.Pips)
            if (!Take(pip)) remainingPips.Add(pip);
        int generic = cost.Generic;
        while (generic > 0 && specials.FirstOrDefault(u => !u.CantPayGeneric) is { } unrestricted) { Take(unrestricted.Type); generic--; }
        foreach (var type in Enum.GetValues<ManaType>())
            while (generic > 0 && plain[type] > 0) { Take(type); generic--; }
        return (fromPool, new ManaCost(generic, remainingPips));
    }

    /// <summary>
    /// What is still owed after paying <paramref name="cost"/> with <paramref name="paid"/> mana, and how many of
    /// those mana were surplus (could not be applied to anything).
    /// </summary>
    public static (ManaCost Remaining, int Excess) Apply(ManaCost cost, IEnumerable<ManaType> paid, IEnumerable<ManaType>? symbolsOnly = null)
    {
        var pips = cost.Pips.ToList();
        var leftovers = new List<ManaType>();
        int excess = 0;
        // Mana that can't pay generic costs: only the symbols of its type, or nothing.
        foreach (var type in symbolsOnly ?? Enumerable.Empty<ManaType>())
        {
            int index = pips.IndexOf(type);
            if (index >= 0) pips.RemoveAt(index);
            else excess++;
        }
        foreach (var type in paid)
        {
            int index = pips.IndexOf(type);
            if (index >= 0) pips.RemoveAt(index);
            else leftovers.Add(type);
        }
        int generic = cost.Generic;
        foreach (var _ in leftovers)
        {
            if (generic > 0) generic--;
            else excess++;
        }
        return (new ManaCost(generic, pips), excess);
    }

    public static PaymentPlan? FindPlan(GameState state, PlayerId player, ManaCost cost, CardId? exclude = null, OptionUsable? usable = null,
        Func<ManaUnit, bool>? unitUsable = null, bool snowFirst = false, bool manyColors = false)
    {
        (usable, unitUsable) = ForCost(cost, usable, unitUsable);
        var (fromPool, rest) = ApplyPool(cost, state.GetPlayer(player).ManaPool, unitUsable);
        usable = Affordable(state, usable);
        var all = AvailableSources(state, player, exclude, usable).ToList();
        // Not enough mana whatever its types: nothing to work out.
        if (all.Sum(c => UsableOptions(c, usable).Max(i => c.ManaOptions[i].Produces)) < rest.ManaValue) return null;
        // Sources with an ability that adds several mana are decided first (skip, or each ability and type); the
        // others (one mana per activation, from any of their usable abilities) pay what is left with the pip solver.
        var multi = all.Where(c => UsableOptions(c, usable).Any(i => c.ManaOptions[i].Produces > 1 || c.ManaOptions[i].CantPayGeneric)).ToList();
        var single = all.Except(multi)
            .OrderBy(c => c.Definition.SacrificeForMana || c.ManaOptions.Any(o => o.ExileSelf || o.SacrificeSelf)) // keep one-shot sources (Treasure) for last
            .ThenBy(c => snowFirst && (c.Supertypes & Supertype.Snow) == 0) // "for each {S} spent to cast it"
            .ThenBy(c => SingleTypes(c, usable).Count)
            .ThenBy(c => c.Id.Value)
            .ToList();
        return SolveMulti(multi, 0, rest, new List<ManaTap>(), single, usable, new HashSet<(int, int, int, string)>(), manyColors) is { } taps ? new PaymentPlan(fromPool, taps) : null;
    }

    /// <summary>Every mana type a one-mana source can add here, with the ability that adds it.</summary>
    private static List<(ManaType Type, int Option)> SingleTypes(Card source, OptionUsable? usable) =>
        UsableOptions(source, usable).SelectMany(i => source.ManaOptions[i].Types.Select(t => (t, i))).GroupBy(x => x.t).Select(g => g.First()).ToList();

    /// <param name="failed">
    /// The costs already found impossible from each source on. What the remaining sources can pay doesn't depend on how the
    /// earlier ones were used, so each is worked out once: a cost out of reach (the largest X, asked for by paying one more)
    /// would otherwise try every use of every source, twice as many for each one more.
    /// </param>
    private static List<ManaTap>? SolveMulti(List<Card> multi, int index, ManaCost remaining, List<ManaTap> chosen, List<Card> single, OptionUsable? usable,
        HashSet<(int Index, int ManaValue, int Generic, string Pips)> failed, bool manyColors)
    {
        if (remaining.ManaValue == 0) return chosen.ToList();
        var key = (index, remaining.ManaValue, remaining.Generic, string.Join(',', remaining.Pips.OrderBy(p => p).Select(p => (int)p)));
        if (failed.Contains(key)) return null;
        if (index == multi.Count)
        {
            var taps = SolveSingle(single, remaining, usable, manyColors);
            if (taps is null) failed.Add(key);
            return taps is null ? null : chosen.Concat(taps).ToList();
        }
        // Prefer not to use a big source when the rest can pay (saves it for later), then try each of its abilities and types.
        if (SolveMulti(multi, index + 1, remaining, chosen, single, usable, failed, manyColors) is { } without) return without;
        var source = multi[index];
        foreach (var option in UsableOptions(source, usable))
            foreach (var tap in TapsOf(source, option, usable, remaining))
            {
                var (left, _) = source.ManaOptions[option].CantPayGeneric ? Apply(remaining, Array.Empty<ManaType>(), Produced(source, tap)) : Apply(remaining, Produced(source, tap));
                chosen.Add(tap);
                var result = SolveMulti(multi, index + 1, left, chosen, single, usable, failed, manyColors);
                chosen.RemoveAt(chosen.Count - 1);
                if (result is not null) return result;
            }
        failed.Add(key);
        return null;
    }

    /// <summary>The different ways one activation of the ability can be made: each type, each combination that matters for what is left to pay, or all types at once.</summary>
    private static IEnumerable<ManaTap> TapsOf(Card source, int option, OptionUsable? usable, ManaCost remaining)
    {
        var mana = source.ManaOptions[option];
        // "Remove X counters: add X mana in any combination of colors": each number of counters, fewest first, and each combination of that many.
        if (mana is { Combination: true, RemovesCounters: not null })
            return Enumerable.Range(1, UsableAmount(source, option, usable)).SelectMany(n => (mana with { Amount = n }).CombinationsFor(remaining).Select(c => new ManaTap(source.Id, c[0], option, c) { Amount = n }));
        if (mana.Combination) return mana.CombinationsFor(remaining).Select(c => new ManaTap(source.Id, c[0], option, c));
        // "Remove any number of counters: add one mana for each": each number of counters, fewest first.
        if (mana.RemovesCounters is not null)
            return mana.Types.Distinct().SelectMany(t => Enumerable.Range(1, UsableAmount(source, option, usable)).Select(n => new ManaTap(source.Id, t, option) { Amount = n }));
        return (mana.OneOfEach ? mana.Types.Take(1) : mana.Types.Distinct()).Select(t => new ManaTap(source.Id, t, option));
    }

    private static List<ManaTap>? SolveSingle(List<Card> sources, ManaCost rest, OptionUsable? usable, bool manyColors)
    {
        var types = sources.Select(s => SingleTypes(s, usable)).ToList();
        var used = new bool[sources.Count];
        var taps = new List<ManaTap>();
        // Equal symbols next to each other, so each is given a later source than the one before (see AssignPips).
        if (!AssignPips(rest.Pips.OrderBy(p => p).ToList(), 0, sources, types, used, taps)) return null;

        int generic = rest.Generic;
        // "For each color of mana spent to cast it": the generic part first with colors not spent yet.
        var spent = taps.Select(t => t.Type).ToHashSet();
        for (int i = 0; manyColors && i < sources.Count && generic > 0; i++)
        {
            int fresh = used[i] ? -1 : types[i].FindIndex(t => t.Type != ManaType.Colorless && !spent.Contains(t.Type));
            if (fresh < 0) continue;
            used[i] = true;
            spent.Add(types[i][fresh].Type);
            taps.Add(new ManaTap(sources[i].Id, types[i][fresh].Type, types[i][fresh].Option));
            generic--;
        }
        for (int i = 0; i < sources.Count && generic > 0; i++)
        {
            if (used[i]) continue;
            used[i] = true;
            taps.Add(new ManaTap(sources[i].Id, types[i][0].Type, types[i][0].Option));
            generic--;
        }
        return generic > 0 ? null : taps;
    }

    /// <summary>Every mana a set of taps adds (abilities that add several mana count each one).</summary>
    public static IEnumerable<ManaType> Produced(GameState state, IEnumerable<ManaTap> taps) =>
        taps.SelectMany(t => Produced(state.GetCard(t.Source), t));

    /// <summary>What is still owed after these taps, the mana of abilities that can't pay generic costs kept to the symbols.</summary>
    public static (ManaCost Remaining, int Excess) ApplyTaps(GameState state, ManaCost cost, IEnumerable<ManaTap> taps)
    {
        bool Restricted(ManaTap t) => state.GetCard(t.Source) is var c && t.Option < c.ManaOptions.Count && c.ManaOptions[t.Option].CantPayGeneric;
        var list = taps.ToList();
        return Apply(cost, Produced(state, list.Where(t => !Restricted(t))), Produced(state, list.Where(Restricted)));
    }

    /// <summary>The mana one activation adds: one of each type for "one mana of each color" abilities.</summary>
    public static IEnumerable<ManaType> Produced(Card source, ManaTap tap) =>
        tap.Option < source.ManaOptions.Count && source.ManaOptions[tap.Option].OneOfEach
            ? Enumerable.Repeat(source.ManaOptions[tap.Option].Types, source.ManaOptions[tap.Option].Times).SelectMany(t => t)
            : tap.Option < source.ManaOptions.Count && source.ManaOptions[tap.Option].Combination && tap.Combination is { } combination
                ? Enumerable.Repeat(combination, source.ManaOptions[tap.Option].Times).SelectMany(t => t)
                : Enumerable.Repeat(tap.Type, AmountOf(source, tap));

    /// <summary>The mana one activation adds: for an ability that removes any number of counters, as many as the tap removes.</summary>
    public static int AmountOf(Card source, ManaTap tap) =>
        tap.Option < source.ManaOptions.Count && source.ManaOptions[tap.Option].RemovesCounters is not null && tap.Amount is { } chosen
            ? Math.Min(chosen, source.ManaOptions[tap.Option].Amount)
            : AmountOf(source, tap.Option);

    /// <summary>Whether the tap's chosen mana is something the ability can add.</summary>
    public static bool IsValid(Card source, ManaTap tap)
    {
        if (tap.Option >= source.ManaOptions.Count) return false;
        var mana = source.ManaOptions[tap.Option];
        if (tap.Amount is { } removed && (mana.RemovesCounters is null || removed < 0 || removed > mana.Amount)) return false;
        if (!mana.Combination) return tap.Combination is null && mana.Types.Contains(tap.Type);
        if (mana.RemovesCounters is not null)
            return (tap.Combination is null && tap.Amount == 0) || tap.Combination is { } some && some.Count >= 1 && some.Count <= mana.Amount && (tap.Amount is not { } n || n == some.Count) && some.All(mana.Types.Contains);
        return tap.Combination is { } c && c.Count == mana.Amount && c.All(mana.Types.Contains);
    }

    public static int AmountOf(Card source, int option) => option < source.ManaOptions.Count ? source.ManaOptions[option].Produces : 1;

    /// <summary>
    /// Gives each colored symbol (sorted, so equal ones are together) a source of its own. Sources that add the same mana are
    /// interchangeable, and so are equal symbols: only one of each is tried, or a cost that can't be paid (two red symbols,
    /// one red source and many forests) would try every order of the forests before giving up.
    /// </summary>
    private static bool AssignPips(IReadOnlyList<ManaType> pips, int index, List<Card> sources, List<List<(ManaType Type, int Option)>> types, bool[] used, List<ManaTap> taps,
        int from = 0)
    {
        if (index == pips.Count) return true;
        var pip = pips[index];
        var tried = new List<List<(ManaType Type, int Option)>>();
        for (int i = from; i < sources.Count; i++)
        {
            if (used[i] || types[i].FindIndex(t => t.Type == pip) is var at && at < 0) continue;
            if (tried.Any(t => t.SequenceEqual(types[i]))) continue;
            tried.Add(types[i]);
            used[i] = true;
            taps.Add(new ManaTap(sources[i].Id, pip, types[i][at].Option));
            int next = index + 1 < pips.Count && pips[index + 1] == pip ? i + 1 : 0;
            if (AssignPips(pips, index + 1, sources, types, used, taps, next)) return true;
            taps.RemoveAt(taps.Count - 1);
            used[i] = false;
        }
        return false;
    }
}
