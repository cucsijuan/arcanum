// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

/// <summary>
/// Speed (rule 702.179): a number a player has from the first time they control a permanent with "Start your engines!", 1 to 4.
/// Max speed (702.178) abilities exist only while it is 4.
/// </summary>
public sealed partial class Game
{
    /// <summary>
    /// The inherent triggered ability of a player with speed (rule 702.179d): "Whenever one or more opponents lose life during your turn,
    /// if your speed is less than 4, your speed increases by 1. This ability triggers only once each turn."
    /// </summary>
    private static readonly TriggeredAbility SpeedIncrease = new()
    {
        Trigger = TriggerEvent.OpponentLosesLife,
        Condition = new SpeedBelowMax(),
        Effects = new Effect[] { new IncreaseSpeed() },
        Text = "Whenever one or more opponents lose life during your turn, if your speed is less than 4, your speed increases by 1. This ability triggers only once each turn.",
    };

    /// <summary>
    /// The object shown as the source of a player's inherent speed ability. It has no source (rule 702.179d); this object only names it
    /// on the stack and in the log, and is controlled by that player.
    /// </summary>
    private CardId SpeedSource(PlayerId player)
    {
        var p = State.GetPlayer(player);
        if (p.SpeedDesignation is not { } id)
        {
            id = new CardId(State.Cards.Keys.Max(k => k.Value) + 1);
            State.Cards.Add(id, new Card(id, new CardDefinition
            {
                Name = "Speed", IsEmblem = true, IsToken = true, OracleText = SpeedIncrease.Text,
            }, player) { Zone = Zone.Command });
            p.SpeedDesignation = id;
        }
        return id;
    }

    /// <summary>
    /// 704.5z: a player who controls a permanent with start your engines! and has no speed gets speed 1. Returns whether any did.
    /// </summary>
    private bool StartEngines()
    {
        bool any = false;
        foreach (var player in State.LivingPlayers.Where(p => p.Speed == 0).ToList())
            if (State.PermanentsControlledBy(player.Id).Any(c => c.Has(Keyword.StartYourEngines)))
            {
                SetSpeed(player.Id, 1, null);
                any = true;
            }
        return any;
    }

    /// <summary>The inherent speed ability triggers: a player lost life during the active player's turn and is their opponent.</summary>
    private void QueueSpeedIncrease(PlayerId loser)
    {
        var active = State.GetPlayer(State.ActivePlayer);
        if (active.Speed is <= 0 or >= 4 || active.HasLost || !State.OpponentsOf(active.Id).Contains(loser)) return;
        if (active.SpeedTriggeredTurn == State.TurnNumber) return; // "This ability triggers only once each turn."
        active.SpeedTriggeredTurn = State.TurnNumber;
        _pendingTriggers.Add(new PendingTrigger(SpeedSource(active.Id), SpeedIncrease, active.Id, new TriggerInfo(Player: loser)));
    }

    /// <summary>"Your speed increases by 1" (rule 702.179c: it can't increase past 4; a player with no speed doesn't get speed this way).</summary>
    private void IncreaseSpeedOf(PlayerId player)
    {
        var p = State.GetPlayer(player);
        if (p.Speed is <= 0 or >= 4) return;
        SetSpeed(player, p.Speed + 1, null);
    }

    /// <summary>"If that player's speed is greater than each other player's speed, reduce it by 1" (not below 1).</summary>
    private void ReduceSpeedIfFastestOf(PlayerId player, CardId source)
    {
        var p = State.GetPlayer(player);
        if (p.Speed <= 1 || State.Players.Where(o => o.Id != player && !o.HasLost).Any(o => o.Speed >= p.Speed)) return;
        SetSpeed(player, p.Speed - 1, source);
    }

    private void SetSpeed(PlayerId player, int speed, CardId? source)
    {
        var p = State.GetPlayer(player);
        if (p.Speed == speed) return;
        int old = p.Speed;
        p.Speed = speed;
        Emit(new SpeedChanged(player, old, speed, source));
        RefreshMaxSpeed();
    }

    /// <summary>
    /// Sets <see cref="Card.HasMaxSpeed"/> on each card with a "Max speed —" ability: the player whose speed counts is its controller on
    /// the battlefield or the stack, its owner elsewhere (rule 702.178a). Returns whether any changed.
    /// </summary>
    private bool RefreshMaxSpeed()
    {
        if (!State.Players.Any(p => p.Speed >= 4) && !_anyMaxSpeedFlag) return false;
        bool changed = false, any = false;
        foreach (var card in State.Cards.Values)
        {
            if (!card.Definition.Abilities.Any(a => a.MaxSpeed)) continue;
            var who = card.Zone is Zone.Battlefield or Zone.Stack ? card.Controller : card.Owner;
            bool max = State.GetPlayer(who).Speed >= 4;
            if (card.HasMaxSpeed != max) { card.HasMaxSpeed = max; changed = true; }
            any |= max;
        }
        _anyMaxSpeedFlag = any;
        return changed;
    }

    /// <summary>Whether some card's <see cref="Card.HasMaxSpeed"/> may be set (so a drop from max speed clears it).</summary>
    private bool _anyMaxSpeedFlag;
}
