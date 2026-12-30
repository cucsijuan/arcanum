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
            GameStarted s => Loc.T($"{P(s.StartingPlayer)} goes first."),
            GameRestarted r => Loc.T($"{P(r.By)} restarts the game."),
            MulliganTaken m => Loc.T($"{P(m.Player)} mulligans ({m.Count})."),
            HandKept k => Loc.T($"{P(k.Player)} keeps {k.HandSize} cards."),
            TurnBegan t => Loc.T($"— Turn {t.TurnNumber}: {P(t.ActivePlayer)} —"),
            CardDrawn d => revealAll ? Loc.T($"{P(d.Player)} draws {C(d.Card)}.") : Loc.T($"{P(d.Player)} draws a card."),
            LandPlayed l => Loc.T($"{P(l.Player)} plays {C(l.Card)}."),
            SpellCast c => Loc.T($"{P(c.Player)} casts {C(c.Card)}."),
            SpellResolved r => Loc.T($"{C(r.Card)} resolves."),
            AttackerDeclared a => Loc.T($"{C(a.Attacker)} attacks {P(a.Defender)}."),
            BlockerDeclared b => Loc.T($"{C(b.Blocker)} blocks {C(b.Attacker)}."),
            DamageDealt { TargetPlayer: { } p } d => Loc.T($"{C(d.Source)} deals {d.Amount} to {P(p)}."),
            DamageDealt { TargetCard: { } c } d => Loc.T($"{C(d.Source)} deals {d.Amount} to {C(c)}."),
            CreatureDied d => Loc.T($"{C(d.Card)} dies."),
            CardMoved { From: Zone.Battlefield, To: Zone.Exile } x => Loc.T($"{C(x.Card)} is exiled."),
            AbilityActivated a => Loc.T($"{P(a.Player)} activates {C(a.Source)}: {a.Text}"),
            AbilityTriggered t => Loc.T($"{C(t.Source)} triggers: {t.Text}"),
            FizzledOnResolution f => Loc.T($"{C(f.Source)} does nothing (no legal targets)."),
            TriggerRemovedNoTargets r => Loc.T($"{C(r.Source)} triggers but has no legal targets: {r.Text}"),
            SpellCountered c => Loc.T($"{C(c.Card)} is countered."),
            TokenCreated t => Loc.T($"{P(t.Controller)} creates a {C(t.Card)} token."),
            TurnedFaceUp f => Loc.T($"{P(f.Player)} turns {C(f.Card)} face up."),
            ClassLevelChanged lv => Loc.T($"{C(lv.Card)} becomes level {lv.Level}."),
            Foraged fg => Loc.T($"{P(fg.Player)} forages."),
            Bent bt => $"{P(bt.Player)} {bt.Kind switch { Arcanum.Engine.State.Bending.Water => "waterbends", Arcanum.Engine.State.Bending.Earth => "earthbends", Arcanum.Engine.State.Bending.Fire => "firebends", _ => "airbends" }}.",
            CompanionRevealed cr => Loc.T($"{P(cr.Player)} reveals {C(cr.Card)} as their companion."),
            CompanionPutIntoHand ch => Loc.T($"{P(ch.Player)} pays {{3}} and puts their companion {C(ch.Card)} into their hand."),
            Manifested mf => Loc.T($"{P(mf.Player)} manifests a card (a face-down 2/2 creature)."),
            Cloaked ck => Loc.T($"{P(ck.Player)} cloaks a card (a face-down 2/2 creature with ward {{2}})."),
            Suspected su => su.No ? Loc.T($"{C(su.Card)} is no longer suspected.") : Loc.T($"{P(su.By)} suspects {C(su.Card)}: it has menace and can't block."),
            ManifestedDread md => md.ToGraveyard.Count > 0 ? Loc.T($"{P(md.Player)} manifests dread, putting {string.Join(", ", md.ToGraveyard.Select(C))} into their graveyard.") : Loc.T($"{P(md.Player)} manifests dread."),
            DoorUnlocked du => du.Fully ? Loc.T($"{P(du.Player)} unlocks {du.DoorName} (the Room is fully unlocked).") : Loc.T($"{P(du.Player)} unlocks {du.DoorName}."),
            DoorLocked dl => Loc.T($"{P(dl.Player)} locks {dl.DoorName}."),
            Clashed cl => Loc.T($"{P(cl.Player)} clashes with {P(cl.Opponent)}: {(cl.PlayerCard is { } mine ? C(mine) : Loc.T("no card"))} against {(cl.OpponentCard is { } theirs ? C(theirs) : Loc.T("no card"))}.") + " " + (cl.Winner is { } w ? Loc.T($"{P(w)} wins the clash.") : Loc.T("Nobody wins the clash.")),
            Blighted bl => Loc.N(bl.Count, $"{P(bl.Player)} blights {bl.Count}, putting {bl.Count} -1/-1 counter on {C(bl.Card)}.", $"{P(bl.Player)} blights {bl.Count}, putting {bl.Count} -1/-1 counters on {C(bl.Card)}."),
            PermanentDestroyed d when !IsCreature(d.Card) => Loc.T($"{C(d.Card)} is destroyed."),
            LifeChanged { NewLife: var now, OldLife: var before } l when now > before => Loc.T($"{P(l.Player)} gains {now - before} life."),
            PermanentSacrificed sac when !IsCreature(sac.Card) => Loc.T($"{C(sac.Card)} is sacrificed."),
            ControlChanged cc => Loc.T($"{P(cc.NewController)} gains control of {C(cc.Card)}."),
            LoopProposed lp => Loc.T($"{P(lp.Player)} goes infinite with {C(lp.Source)}: {lp.Times} times."),
            LoopAnswered la => la.After == 0 ? Loc.T($"{P(la.Player)} responds to the first repetition.") : Loc.N(la.After, $"{P(la.Player)} responds after {la.After} time.", $"{P(la.Player)} responds after {la.After} times."),
            LoopEnded le => Loc.N(le.Times, $"{C(le.Source)}: the loop was repeated {le.Times} time.", $"{C(le.Source)}: the loop was repeated {le.Times} times."),
            ChoiceMade { Sentence: true } cm => $"{Loc.Said(cm.Choice)}.",
            ChoiceMade cm => Loc.T($"{C(cm.Card)}: {Loc.Said(cm.Choice)} chosen."),
            DiceRolled dr => Dice(P(dr.Player), dr) + $" ({C(dr.Source)}).",
            VenturedIntoDungeon vd => Loc.T($"{P(vd.Player)} ventures into {vd.DungeonName}: {vd.Room}."),
            DungeonCompleted dc => Loc.T($"{P(dc.Player)} completes {dc.DungeonName}."),
            CoinsFlipped cf => Loc.T($"{P(cf.Player)} flips {cf.Count} coins for {C(cf.Source)}: {cf.Heads} heads."),
            TurnSkipped ts => Loc.T($"{P(ts.Player)} skips a turn."),
            UntapStepSkipped us => Loc.T($"{P(us.Player)} skips their untap step."),
            PlayerControlled pc => Loc.T($"{P(pc.Controller)} controls {P(pc.Controlled)} during this turn."),
            PreparedChanged pc => pc.Prepared ? Loc.T($"{C(pc.Card)} becomes prepared.") : Loc.T($"{C(pc.Card)} is no longer prepared."),
            EnduringStoryGained es => Loc.T($"{P(es.Player)} has an enduring story."),
            CitysBlessingGained cb => Loc.T($"{P(cb.Player)} gets the city's blessing."),
            DayNightChanged dn => dn.Day ? Loc.T("It becomes day.") : Loc.T("It becomes night."),
            MonarchChanged mc => Loc.T($"{P(mc.Player)} becomes the monarch."),
            SpeedChanged { OldSpeed: 0 } sc => Loc.T($"{P(sc.Player)} starts their engines: speed 1."),
            SpeedChanged { NewSpeed: 4 } sc => Loc.T($"{P(sc.Player)} reaches max speed!"),
            SpeedChanged { Source: { } slower } sc => Loc.T($"{C(slower)} reduces {P(sc.Player)}'s speed to {sc.NewSpeed}."),
            SpeedChanged sc => sc.NewSpeed > sc.OldSpeed ? Loc.T($"{P(sc.Player)}'s speed increases to {sc.NewSpeed}.") : Loc.T($"{P(sc.Player)}'s speed decreases to {sc.NewSpeed}."),
            EnergyChanged { Amount: > 0 } en => en.Source is { } from ? Loc.T($"{P(en.Player)} gets {en.Amount} energy from {C(from)} ({en.Total}).") : Loc.T($"{P(en.Player)} gets {en.Amount} energy ({en.Total})."),
            EnergyChanged en => en.Source is { } from ? Loc.T($"{P(en.Player)} pays {-en.Amount} energy for {C(from)} ({en.Total} left).") : Loc.T($"{P(en.Player)} pays {-en.Amount} energy ({en.Total} left)."),
            RingTempted rt => rt.Bearer is { } bearer ? Loc.T($"The Ring tempts {P(rt.Player)} ({rt.Level}): {C(bearer)} is the Ring-bearer.") : Loc.T($"The Ring tempts {P(rt.Player)} ({rt.Level})."),
            PermanentTransformed tf when ev.Card(tf.Card) is { IsHidden: false, OtherFace: { } before } now => Loc.T($"{L(before)} transforms into {L(now)}."),
            PermanentTransformed tf => Loc.T($"{C(tf.Card)} transforms."),
            PermanentFlipped fl => Loc.T($"{fl.FromName} flips into {C(fl.Card)}."),
            CreatureMutated { OnTop: true } mu => Loc.T($"{C(mu.With)} mutates onto {mu.Before}: it goes on top."),
            CreatureMutated mu => Loc.T($"{C(mu.With)} mutates onto {mu.Before}: it goes under it."),
            MergedPartMoved { To: Zone.Graveyard } mp => Loc.T($"{C(mp.Card)}, merged with it, goes to the graveyard too."),
            MergedPartMoved { To: Zone.Hand } mp => Loc.T($"{C(mp.Card)}, merged with it, returns to {P(mp.Owner)}'s hand too."),
            MergedPartMoved { To: Zone.Library } mp => Loc.T($"{C(mp.Card)}, merged with it, goes to {P(mp.Owner)}'s library too."),
            MergedPartMoved { To: Zone.Command } mp => Loc.T($"{C(mp.Card)}, merged with it, goes to the command zone."),
            MergedPartMoved mp => Loc.T($"{C(mp.Card)}, merged with it, is exiled too."),
            PhasedOut po => Loc.T($"{C(po.Card)} phases out."),
            PhasedIn pi => Loc.T($"{C(pi.Card)} phases in."),
            CardsRevealed cr => Loc.T($"{P(cr.Player)} reveals {string.Join(", ", cr.Cards.Select(C))}."),
            HandRevealed { Chooser: { } chooser } hr => Loc.T($"{P(hr.Player)} reveals their hand; {P(chooser)} chooses from it."),
            HandRevealed hr => Loc.T($"{P(hr.Player)} reveals their hand."),
            HandLookedAt hl => Loc.T($"{P(hl.Looker)} looks at {P(hl.Player)}'s hand."),
            LibraryTopLookedAt lt => Loc.T($"{P(lt.Looker)} looks at the top card of {P(lt.Player)}'s library."),
            ChosenFromHand ch => Loc.T($"{P(ch.Chooser)} chooses {string.Join(", ", ch.Cards.Select(C))} from {P(ch.Player)}'s hand."),
            CardDiscarded d => Loc.T($"{P(d.Player)} discards {C(d.Card)}."),
            LookedAtTop { Scry: true } l => Loc.T($"{P(l.Player)} scries {l.Looked} ({l.Moved} to the bottom)."),
            LookedAtTop l => Loc.T($"{P(l.Player)} surveils {l.Looked} ({l.Moved} to the graveyard)."),
            PlayerLost l => Loc.T($"{P(l.Player)} loses ({Loc.Said(l.Reason)})."),
            GameEnded { Winner: { } w } => Loc.T($"{P(w)} wins the game!"),
            GameEnded => Loc.T("The game is a draw."),
            ModeAnnounced m => $"{Loc.Said(m.Mode)}: {Loc.Said(m.Text)}",
            TimeCalled t => Loc.T($"Time! The round is over: this turn and {t.AdditionalTurns} more turns, then the game is a draw."),
            _ => null,
        };
    }

    public static string StepName(Step step) => step switch
    {
        Step.Untap => Loc.T("Untap"),
        Step.Upkeep => Loc.T("Upkeep"),
        Step.Draw => Loc.T("Draw"),
        Step.PrecombatMain => Loc.T("Main 1"),
        Step.BeginCombat => Loc.T("Beginning of Combat"),
        Step.DeclareAttackers => Loc.T("Declare Attackers Step"),
        Step.DeclareBlockers => Loc.T("Declare Blockers Step"),
        Step.CombatDamage => Loc.T("Combat Damage"),
        Step.EndCombat => Loc.T("End of Combat"),
        Step.PostcombatMain => Loc.T("Main 2"),
        Step.End => Loc.T("End Step"),
        _ => Loc.T("Cleanup"),
    };

    /// <summary>"Ana rolls a d20: 14 + 3 = 17", with the rolls that were ignored.</summary>
    public static string Dice(string player, DiceRolled roll)
    {
        string results = string.Join(", ", roll.Results);
        if (roll.Added != 0) results += $" {(roll.Added > 0 ? "+" : "−")} {Math.Abs(roll.Added)} = {roll.Total}";
        string text = roll.Results.Count == 1 ? Loc.T($"{player} rolls a d{roll.Sides}: {results}") : Loc.T($"{player} rolls {roll.Results.Count} d{roll.Sides}: {results}");
        return roll.Ignored.Count == 0 ? text : text + " " + Loc.T($"(ignored: {string.Join(", ", roll.Ignored)})");
    }
}
