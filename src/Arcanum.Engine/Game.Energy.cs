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
        p.Energy += amount;
        Emit(new EnergyChanged(player, amount, p.Energy, source));
        Emit(new PlayerCountersPut(player, amount, player));
    }

    /// <summary>"Pay {E}{E}" (a cost, or a payment an effect asks for): removes that many energy counters. The caller checked there are enough.</summary>
    private void PayEnergy(PlayerId player, int amount, CardId? source)
    {
        var p = State.GetPlayer(player);
        Require(amount <= p.Energy, $"{p.Name} has only {p.Energy} energy.");
        if (amount <= 0) return;
        p.Energy -= amount;
        Emit(new EnergyChanged(player, -amount, p.Energy, source));
    }

    /// <summary>"{E}{E}{E}" up to six symbols, then "N {E}".</summary>
    internal static string EnergyText(int amount) => amount <= 6 ? string.Concat(Enumerable.Repeat("{E}", amount)) : $"{amount} {{E}}";
}
