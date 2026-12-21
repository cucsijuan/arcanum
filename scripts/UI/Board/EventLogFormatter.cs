// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.UI.Board;

/// <summary>Human-readable lines for the game log. Returns null for events too noisy to show.</summary>
public static class EventLogFormatter
{
    /// <param name="ev">The event with the cards it mentions, as this screen may see them.</param>
    /// <param name="link">Makes a card's name shown to this screen into a link (the log's names show the card when pointed at).</param>
    public static string? Format(EventView ev, Func<PlayerId, string> playerName, bool revealAll, Func<CardView, string, string>? link = null)
    {
        string P(PlayerId id) => playerName(id);
        string C(CardId id) => link is not null && ev.Card(id) is { IsHidden: false } card ? link(card, ev.Name(id)) : ev.Name(id);
        string L(CardView card) => link is not null ? link(card, card.Name) : card.Name;
        bool IsCreature(CardId id) => ev.Card(id) is { } c && (c.Types & Arcanum.Engine.Cards.CardType.Creature) != 0;

        return ev.Event switch
        {
            GameStarted s => $"{P(s.StartingPlayer)} goes first.",
            GameRestarted r => $"{P(r.By)} restarts the game.",
            MulliganTaken m => $"{P(m.Player)} mulligans ({m.Count}).",
            HandKept k => $"{P(k.Player)} keeps {k.HandSize} cards.",
            TurnBegan t => $"— Turn {t.TurnNumber}: {P(t.ActivePlayer)} —",
            CardDrawn d => revealAll ? $"{P(d.Player)} draws {C(d.Card)}." : $"{P(d.Player)} draws a card.",
            LandPlayed l => $"{P(l.Player)} plays {C(l.Card)}.",
            SpellCast c => $"{P(c.Player)} casts {C(c.Card)}.",
            SpellResolved r => $"{C(r.Card)} resolves.",
            AttackerDeclared a => $"{C(a.Attacker)} attacks {P(a.Defender)}.",
            BlockerDeclared b => $"{C(b.Blocker)} blocks {C(b.Attacker)}.",
            DamageDealt { TargetPlayer: { } p } d => $"{C(d.Source)} deals {d.Amount} to {P(p)}.",
            DamageDealt { TargetCard: { } c } d => $"{C(d.Source)} deals {d.Amount} to {C(c)}.",
            CreatureDied d => $"{C(d.Card)} dies.",
            CardMoved { From: Zone.Battlefield, To: Zone.Exile } x => $"{C(x.Card)} is exiled.",
            AbilityActivated a => $"{P(a.Player)} activates {C(a.Source)}: {a.Text}",
            AbilityTriggered t => $"{C(t.Source)} triggers: {t.Text}",
            FizzledOnResolution f => $"{C(f.Source)} does nothing (no legal targets).",
            TriggerRemovedNoTargets r => $"{C(r.Source)} triggers but has no legal targets: {r.Text}",
            SpellCountered c => $"{C(c.Card)} is countered.",
            TokenCreated t => $"{P(t.Controller)} creates a {C(t.Card)} token.",
            TurnedFaceUp f => $"{P(f.Player)} turns {C(f.Card)} face up.",
            ClassLevelChanged lv => $"{C(lv.Card)} becomes level {lv.Level}.",
            Foraged fg => $"{P(fg.Player)} forages.",
            Bent bt => $"{P(bt.Player)} {bt.Kind switch { Arcanum.Engine.State.Bending.Water => "waterbends", Arcanum.Engine.State.Bending.Earth => "earthbends", Arcanum.Engine.State.Bending.Fire => "firebends", _ => "airbends" }}.",
            CompanionRevealed cr => $"{P(cr.Player)} reveals {C(cr.Card)} as their companion.",
            CompanionPutIntoHand ch => $"{P(ch.Player)} pays {{3}} and puts their companion {C(ch.Card)} into their hand.",
            Manifested mf => $"{P(mf.Player)} manifests a card (a face-down 2/2 creature).",
            Cloaked ck => $"{P(ck.Player)} cloaks a card (a face-down 2/2 creature with ward {{2}}).",
            Suspected su => su.No ? $"{C(su.Card)} is no longer suspected." : $"{P(su.By)} suspects {C(su.Card)}: it has menace and can't block.",
            ManifestedDread md => $"{P(md.Player)} manifests dread{(md.ToGraveyard.Count > 0 ? $", putting {string.Join(", ", md.ToGraveyard.Select(C))} into their graveyard" : "")}.",
            DoorUnlocked du => $"{P(du.Player)} unlocks {du.DoorName}{(du.Fully ? " (the Room is fully unlocked)" : "")}.",
            DoorLocked dl => $"{P(dl.Player)} locks {dl.DoorName}.",
            Clashed cl => $"{P(cl.Player)} clashes with {P(cl.Opponent)}: {(cl.PlayerCard is { } mine ? C(mine) : "no card")} against {(cl.OpponentCard is { } theirs ? C(theirs) : "no card")}; {(cl.Winner is { } w ? $"{P(w)} wins" : "nobody wins")}.",
            Blighted bl => $"{P(bl.Player)} blights {bl.Count}, putting {(bl.Count == 1 ? "a -1/-1 counter" : $"{bl.Count} -1/-1 counters")} on {C(bl.Card)}.",
            PermanentDestroyed d when !IsCreature(d.Card) => $"{C(d.Card)} is destroyed.",
            LifeChanged { NewLife: var now, OldLife: var before } l when now > before => $"{P(l.Player)} gains {now - before} life.",
            PermanentSacrificed sac when !IsCreature(sac.Card) => $"{C(sac.Card)} is sacrificed.",
            ControlChanged cc => $"{P(cc.NewController)} gains control of {C(cc.Card)}.",
            ChoiceMade { Sentence: true } cm => $"{cm.Choice}.",
            ChoiceMade cm => $"{C(cm.Card)}: {cm.Choice} chosen.",
            CoinsFlipped cf => $"{P(cf.Player)} flips {cf.Count} coins for {C(cf.Source)}: {cf.Heads} heads.",
            TurnSkipped ts => $"{P(ts.Player)} skips a turn.",
            UntapStepSkipped us => $"{P(us.Player)} skips their untap step.",
            PlayerControlled pc => $"{P(pc.Controller)} controls {P(pc.Controlled)} during this turn.",
            PreparedChanged pc => $"{C(pc.Card)} {(pc.Prepared ? "becomes prepared" : "is no longer prepared")}.",
            EnduringStoryGained es => $"{P(es.Player)} has an enduring story.",
            CitysBlessingGained cb => $"{P(cb.Player)} gets the city's blessing.",
            MonarchChanged mc => $"{P(mc.Player)} becomes the monarch.",
            SpeedChanged { OldSpeed: 0 } sc => $"{P(sc.Player)} starts their engines: speed 1.",
            SpeedChanged { NewSpeed: 4 } sc => $"{P(sc.Player)} reaches max speed!",
            SpeedChanged { Source: { } slower } sc => $"{C(slower)} reduces {P(sc.Player)}'s speed to {sc.NewSpeed}.",
            SpeedChanged sc => $"{P(sc.Player)}'s speed {(sc.NewSpeed > sc.OldSpeed ? "increases" : "decreases")} to {sc.NewSpeed}.",
            EnergyChanged { Amount: > 0 } en => $"{P(en.Player)} gets {en.Amount} energy{(en.Source is { } from ? $" from {C(from)}" : "")} ({en.Total}).",
            EnergyChanged en => $"{P(en.Player)} pays {-en.Amount} energy{(en.Source is { } from ? $" for {C(from)}" : "")} ({en.Total} left).",
            RingTempted rt => $"The Ring tempts {P(rt.Player)} ({rt.Level}){(rt.Bearer is { } bearer ? $": {C(bearer)} is the Ring-bearer" : "")}.",
            PermanentTransformed tf when ev.Card(tf.Card) is { IsHidden: false, OtherFace: { } before } now => $"{L(before)} transforms into {L(now)}.",
            PermanentTransformed tf => $"{C(tf.Card)} transforms.",
            PermanentFlipped fl => $"{fl.FromName} flips into {C(fl.Card)}.",
            PhasedOut po => $"{C(po.Card)} phases out.",
            PhasedIn pi => $"{C(pi.Card)} phases in.",
            CardsRevealed cr => $"{P(cr.Player)} reveals {string.Join(", ", cr.Cards.Select(C))}.",
            HandRevealed { Chooser: { } chooser } hr => $"{P(hr.Player)} reveals their hand; {P(chooser)} chooses from it.",
            HandRevealed hr => $"{P(hr.Player)} reveals their hand.",
            HandLookedAt hl => $"{P(hl.Looker)} looks at {P(hl.Player)}'s hand.",
            ChosenFromHand ch => $"{P(ch.Chooser)} chooses {string.Join(", ", ch.Cards.Select(C))} from {P(ch.Player)}'s hand.",
            CardDiscarded d => $"{P(d.Player)} discards {C(d.Card)}.",
            LookedAtTop { Scry: true } l => $"{P(l.Player)} scries {l.Looked} ({l.Moved} to the bottom).",
            LookedAtTop l => $"{P(l.Player)} surveils {l.Looked} ({l.Moved} to the graveyard).",
            PlayerLost l => $"{P(l.Player)} loses ({l.Reason}).",
            GameEnded { Winner: { } w } => $"{P(w)} wins the game!",
            GameEnded => "The game is a draw.",
            ModeAnnounced m => $"{m.Mode}: {m.Text}",
            TimeCalled t => $"Time! The round is over: this turn and {t.AdditionalTurns} more turns, then the game is a draw.",
            _ => null,
        };
    }

    public static string StepName(Step step) => step switch
    {
        Step.Untap => "Untap",
        Step.Upkeep => "Upkeep",
        Step.Draw => "Draw",
        Step.PrecombatMain => "Main 1",
        Step.BeginCombat => "Beginning of Combat",
        Step.DeclareAttackers => "Declare Attackers Step",
        Step.DeclareBlockers => "Declare Blockers Step",
        Step.CombatDamage => "Combat Damage",
        Step.EndCombat => "End of Combat",
        Step.PostcombatMain => "Main 2",
        Step.End => "End Step",
        _ => "Cleanup",
    };
}
