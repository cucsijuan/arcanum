// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;

namespace Arcanum.Engine;

/// <summary>Energy counters (rule 122.1b; the {E} symbol, 107.14): a kind of counter players get and pay.</summary>
public sealed partial class Game
{
    /// <summary>"You get {E}{E}": the player gets that many energy counters.</summary>
    private void GiveEnergy(PlayerId player, int amount, CardId? source)
    {
        var p = State.GetPlayer(player);
        if (amount <= 0 || p.HasLost) return;
        if (CountersBannedOn(null, player)) return;
        amount = EnergyGained(player, amount, player);
        if (amount == 0) return;
        p.Energy += amount;
        Emit(new EnergyChanged(player, amount, p.Energy, source));
        Emit(new PlayerCountersPut(player, amount, player));
    }

    /// <summary>
    /// How much energy a player gets after what replaces getting it, one at a time (the player would choose the order: plus one before doubling is
    /// the larger total).
    /// </summary>
    private int EnergyGained(PlayerId player, int amount, PlayerId placedBy)
    {
        // "If you would get one or more {E}, you get that many plus one {E} instead" (each such permanent adds one).
        amount += State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Definition.ExtraEnergy);
        // "If you would get one or more {E}, you get twice that many {E} instead", after the plus one of any kind of counter.
        int doublings = State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Definition.DoubleEnergy);
        amount += State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Definition.YourPlayerCountersPlusOne);
        return (amount << doublings << CountersYouPutDoublings(placedBy)) >> CounterHalvings(placedBy);
    }

    /// <summary>"Pay {E}{E}" (a cost, or a payment an effect asks for): removes that many energy counters. The caller checked there are enough.</summary>
    private void PayEnergy(PlayerId player, int amount, CardId? source)
    {
        var p = State.GetPlayer(player);
        Require(amount <= p.Energy, $"{p.Name} has only {p.Energy} energy.");
        if (amount <= 0) return;
        p.Energy -= amount;
        p.EnergyPaidOrLostThisTurn += amount;
        Emit(new EnergyChanged(player, -amount, p.Energy, source));
    }

    /// <summary>"{E}{E}{E}" up to six symbols, then "N {E}".</summary>
    internal static string EnergyText(int amount) => amount <= 6 ? string.Concat(Enumerable.Repeat("{E}", amount)) : $"{amount} {{E}}";
}
