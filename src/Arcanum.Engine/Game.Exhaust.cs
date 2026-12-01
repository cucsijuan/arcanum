// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

/// <summary>
/// Exhaust (rule 702.177): "Exhaust — [cost]: [effect]" means "[cost]: [effect]. Activate each exhaust ability only once." Triggers on
/// activating one, the "as though they haven't been activated" permission and "copy the next one" live here.
/// </summary>
public sealed partial class Game
{
    /// <summary>"Copy it." for "when you next activate an exhaust ability that isn't a mana ability this turn" (the ability is the trigger's stack object).</summary>
    private static readonly TriggeredAbility CopyNextExhaust = new()
    {
        Trigger = TriggerEvent.YouActivateExhaust,
        Effects = new Effect[] { new CopyTriggeredAbility() },
        Text = "When you next activate an exhaust ability that isn't a mana ability this turn, copy it. You may choose new targets for the copy.",
    };

    /// <summary>
    /// A player activated an exhaust ability: "whenever you activate an exhaust ability" triggers, and a waiting "when you next activate an
    /// exhaust ability that isn't a mana ability this turn, copy it" (<paramref name="stackId"/> null for a mana ability, which doesn't use the stack).
    /// </summary>
    private void NoteExhaustActivated(PlayerId playerId, Card source, int? stackId)
    {
        var player = State.GetPlayer(playerId);
        player.ExhaustActivatedTurn = State.TurnNumber;
        var info = new TriggerInfo(source.Id, source.Version, playerId, stackId ?? 0);
        foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller == playerId))
            foreach (var watching in abilities.Where(a => a.Trigger == TriggerEvent.YouActivateExhaust))
                AddPending(observer.Id, watching, observer.Controller, info);
        if (stackId is not null && player.CopyNextExhaust is { } next && next.Turn == State.TurnNumber)
        {
            player.CopyNextExhaust = null;
            _pendingTriggers.Add(new PendingTrigger(next.Source, CopyNextExhaust, playerId, info));
        }
    }

    /// <summary>
    /// "During your turn, as long as you haven't activated an exhaust ability this turn, you may activate exhaust abilities as though they
    /// haven't been activated."
    /// </summary>
    private bool ExhaustMayBeActivatedAgain(PlayerId player) =>
        State.ActivePlayer == player && State.GetPlayer(player).ExhaustActivatedTurn != State.TurnNumber
        && State.PermanentsControlledBy(player).Any(p => p.HasTextAbilities && p.Definition.ExhaustAsThoughNotActivated);
}
