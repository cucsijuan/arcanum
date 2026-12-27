// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.UI.Board;

/// <summary>The classic game's turn on the step bars, and its stops.</summary>
public static class ClassicTurn
{
    public static IReadOnlyList<TurnStep> Steps => new TurnStep[]
    {
        new((int)Step.Upkeep, Loc.C("step, short", "UPK"), Loc.T("Upkeep")),
        new((int)Step.Draw, Loc.C("step, short", "DRW"), Loc.T("Draw")),
        new((int)Step.PrecombatMain, Loc.C("step, short", "M1"), Loc.T("Main 1"), Loc.C("step", "Main")),
        new((int)Step.BeginCombat, Loc.C("step, short", "BC"), Loc.T("Beginning of combat")),
        new((int)Step.DeclareAttackers, Loc.C("step, short", "ATK"), Loc.T("Declare attackers"), Loc.C("step", "Combat")),
        new((int)Step.DeclareBlockers, Loc.C("step, short", "BLK"), Loc.T("Declare blockers")),
        new((int)Step.CombatDamage, Loc.C("step, short", "DMG"), Loc.T("Combat damage")),
        new((int)Step.EndCombat, Loc.C("step, short", "EC"), Loc.T("End of combat")),
        new((int)Step.PostcombatMain, Loc.C("step, short", "M2"), Loc.T("Main 2"), Loc.C("step", "Main")),
        new((int)Step.End, Loc.C("step, short", "END"), Loc.T("End step"), Loc.C("step", "End")),
    };

    /// <summary>When a stop happens, and how to act before combat damage.</summary>
    public static string StopHint => Loc.T(
        "A stop gives you priority after that step's action happens (e.g. at BLK, once blockers are declared)." +
        "\nCombat damage is dealt as soon as DMG begins, so tricks before damage go at BLK." +
        "\nWhen your creatures are in combat, the game also stops at BLK if you can play something.");
}

/// <summary>The stops of the classic game (its <see cref="AutoPassPolicy"/>) as the step bars show them.</summary>
public sealed class ClassicStops(AutoPassPolicy policy) : ITurnStops
{
    public bool HasStop(bool ownTurn, int step) => policy.HasStop(ownTurn, (Step)step);
    public void ToggleStop(bool ownTurn, int step) => policy.ToggleStop(ownTurn, (Step)step);
    public bool FullControl => policy.FullControl;
    public void SetFullControl(bool on) => policy.SetFullControl(on);

    public event Action? Changed
    {
        add => policy.Changed += value;
        remove => policy.Changed -= value;
    }
}
