// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.Rules;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>
/// The four bending keyword actions. Waterbend {N}: pay {N}; while paying it, the player may tap untapped artifacts
/// and creatures they control, each paying for {1} (summoning sickness doesn't matter: it isn't a {T} cost). Firebending N:
/// "Whenever this creature attacks, add N {R}. This mana lasts until end of combat." Earthbend and airbend are effects
/// (<see cref="Earthbend"/>, <see cref="ExileIt.Airbend"/>). Each one done is a <see cref="Bent"/> event for "whenever you
/// waterbend, earthbend, firebend, or airbend", and the kinds done this turn are kept on the player.
/// </summary>
public sealed partial class Game
{
    /// <summary>The player bent: noted for the turn and announced.</summary>
    private void Bend(PlayerId player, Bending kind)
    {
        State.GetPlayer(player).BentThisTurn |= kind;
        Emit(new Bent(player, kind));
    }

    /// <summary>Firebending N: N {R} that lasts until end of combat.</summary>
    private void Firebend(PlayerId player, CardId source, int amount)
    {
        var pool = State.GetPlayer(player).ManaPool;
        for (int i = 0; i < amount; i++)
        {
            pool.AddUntilEndOfCombat(ManaType.Red);
            Emit(new ManaAdded(player, ManaType.Red, source));
        }
        Bend(player, Bending.Fire);
    }

    /// <summary>Untapped artifacts and creatures the player controls that can help pay a waterbend cost, those that make no mana first.</summary>
    private List<Card> WaterbendCandidates(PlayerId player, CardId? exclude) =>
        State.PermanentsControlledBy(player).Where(c => (c.IsArtifact || c.IsCreature) && !c.Tapped && c.Id != exclude)
            .OrderBy(c => c.ManaOptions.Count > 0 ? 1 : 0).ToList();

    private static ManaPayment.OptionUsable Without(ManaPayment.OptionUsable? usable, IReadOnlySet<CardId> kept) =>
        kept.Count == 0 && usable is not null ? usable
        : usable is null ? (s, _) => !kept.Contains(s.Id) : (s, o) => !kept.Contains(s.Id) && usable(s, o);

    private bool PayableWithout(PlayerId player, ManaCost cost, CardId? exclude, ManaPayment.OptionUsable? usable, Func<ManaUnit, bool>? unitUsable, IReadOnlySet<CardId> kept) =>
        LifeAffordable(player, cost).Any(m => m.Variants().Any(v => ManaPayment.FindPlan(State, player, v, exclude, Without(usable, kept), unitUsable) is not null));

    /// <summary>The fewest helpers (of <paramref name="helpers"/>, in order) that leave the rest payable; -1 if none does.</summary>
    private int LeastWaterbendHelpers(PlayerId player, ManaCost cost, int most, List<Card> helpers, CardId? exclude, ManaPayment.OptionUsable? usable, Func<ManaUnit, bool>? unitUsable)
    {
        for (int n = 0; n <= most; n++)
            if (PayableWithout(player, cost.MinusGeneric(n), exclude, usable, unitUsable, helpers.Take(n).Select(c => c.Id).ToHashSet())) return n;
        return -1;
    }

    /// <summary>Whether a mana cost of which up to <paramref name="waterbend"/> generic mana is a waterbend cost can be paid.</summary>
    private bool WaterbendPayable(PlayerId player, ManaCost cost, int waterbend, CardId? exclude, ManaPayment.OptionUsable? usable = null, Func<ManaUnit, bool>? unitUsable = null)
    {
        var helpers = WaterbendCandidates(player, exclude);
        return LeastWaterbendHelpers(player, cost, Math.Min(Math.Min(waterbend, cost.Generic), helpers.Count), helpers, exclude, usable, unitUsable) >= 0;
    }

    /// <summary>
    /// The artifacts and creatures a player taps to help pay a waterbend cost (chosen, not yet tapped): up to <paramref name="waterbend"/>
    /// of the cost's generic mana. Null if the player backs out.
    /// </summary>
    private async Task<IReadOnlyList<CardId>?> ChooseWaterbendHelpersAsync(PlayerId player, CardId source, ManaCost cost, int waterbend, CardId? exclude,
        ManaPayment.OptionUsable? usable, Func<ManaUnit, bool>? unitUsable)
    {
        var helpers = WaterbendCandidates(player, exclude);
        int most = Math.Min(Math.Min(waterbend, cost.Generic), helpers.Count);
        int least = LeastWaterbendHelpers(player, cost, most, helpers, exclude, usable, unitUsable);
        if (least < 0) return null;
        if (most == 0) return Array.Empty<CardId>();
        // Helpers the rest of the cost still needs for mana can't all be tapped: the player chooses again (after a few tries, the
        // fewest that leave the rest payable are tapped, those that make no mana first).
        for (int attempt = 0; ; attempt++)
        {
            var picked = await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest(
                attempt == 0 ? $"Waterbend {{{waterbend}}}: tap up to {most} untapped artifacts and creatures you control (each pays for {{1}})"
                    : $"Waterbend: those permanents are needed for mana; choose again (up to {most})", source,
                helpers.Select(c => ViewBuilder.Card(State, c.Id, player)).ToList(), least, most, CardChoicePurpose.Sacrifice));
            Require(picked.Count >= least && picked.Count <= most && picked.Distinct().Count() == picked.Count && picked.All(id => helpers.Any(c => c.Id == id)),
                "Choose untapped artifacts and creatures you control.");
            if (PayableWithout(player, cost.MinusGeneric(picked.Count), exclude, usable, unitUsable, picked.ToHashSet())) return picked;
            if (attempt >= 2) return helpers.Take(least).Select(c => c.Id).ToList();
        }
    }

    /// <summary>
    /// Pays a mana cost of which up to <paramref name="waterbend"/> generic mana is a waterbend cost: the helpers are chosen, the rest
    /// is paid with mana, then the helpers are tapped and the player has waterbent. Null if the player backs out.
    /// </summary>
    private async Task<ManaPaid?> PayWaterbendAsync(Player player, CardId source, ManaCost cost, int waterbend, CardId? exclude,
        ManaPayment.OptionUsable? usable = null, Func<ManaUnit, bool>? unitUsable = null)
    {
        if (await ChooseWaterbendHelpersAsync(player.Id, source, cost, waterbend, exclude, usable, unitUsable) is not { } picked) return null;
        var kept = picked.ToHashSet();
        var paid = await PayManaTapsAsync(player, source, cost.MinusGeneric(picked.Count), exclude, Without(usable, kept), unitUsable);
        if (paid is null) return null;
        foreach (var id in picked) Tap(State.GetCard(id));
        Bend(player.Id, Bending.Water);
        return paid;
    }
}
