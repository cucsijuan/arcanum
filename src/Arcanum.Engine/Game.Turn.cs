// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

public sealed partial class Game
{
    private bool _skipCombatDamageSteps;

    /// <summary>The combat phase being gone through is skipped ("skips their next combat phase").</summary>
    private bool _skippingCombatPhase;
    private bool _endTurnRequested;

    /// <summary>"End the combat phase": the rest of the combat phase is skipped, straight to the postcombat main phase.</summary>
    private bool _endCombatRequested;
    private int _extraCombats;

    /// <summary>For each additional combat phase still to come (in the order created), which creatures alone can attack in it (null: any).</summary>
    private readonly List<Abilities.ObjectFilter?> _extraCombatAttackers = new();

    /// <summary>The attacker restriction of the combat phase about to begin, and of the current combat phase.</summary>
    private Abilities.ObjectFilter? _nextCombatAttackers, _combatAttackers;

    /// <summary>Additional combat phases, each followed by an additional main phase, to come right after the current main phase.</summary>
    private int _extraCombatsAfterMain;

    /// <summary>Additional combat phases (without a main phase) to come right after the current main phase, each with its delayed ability, if any.</summary>
    private readonly List<DelayedTrigger?> _extraCombatsAfterMainOnly = new();

    /// <summary>"After the second main phase this turn, there's an additional combat phase followed by an additional main phase", each
    /// with its delayed ability for that combat's beginning, if any.</summary>
    private readonly List<DelayedTrigger?> _extraCombatsAfterSecondMain = new();

    /// <summary>The delayed abilities of the inserted combat phases still to begin, in the order they come.</summary>
    private readonly Queue<DelayedTrigger?> _insertedCombatTriggers = new();

    /// <summary>Additional end steps still to come after this one, and how many end steps this turn has had ("if it's the first end step of the turn").</summary>
    private int _extraEndSteps, _endStepsThisTurn, _extraUpkeeps, _upkeepsThisTurn;

    /// <summary>"You get that many additional upkeep steps after this phase": inserted once the current phase ends.</summary>
    private int _upkeepsAfterPhase;

    /// <summary>"There is an additional beginning phase after this phase" (untap, upkeep and draw steps): inserted once the current phase ends.</summary>
    private int _beginningPhasesAfterPhase;

    /// <summary>The player whose turn ran last, whose attacks become "during their last turn".</summary>
    private Core.PlayerId? _previousTurnPlayer;

    /// <summary>
    /// Whether the player about to begin a turn skips it instead: "skip your next turn" (consumed), or, for an extra turn, an opponent's
    /// "if an opponent would begin an extra turn, that player skips that turn instead" or anyone's "if a player would begin an extra turn,
    /// that player skips that turn instead". When both apply, the player chooses which (616.1).
    /// </summary>
    private async Task<bool> SkipsTurnAsync(PlayerId player, bool extra)
    {
        var p = State.GetPlayer(player);
        var denier = extra ? State.OpponentsOf(player).SelectMany(State.PermanentsControlledBy)
            .FirstOrDefault(c => c.HasTextAbilities && c.Definition.OpponentsSkipExtraTurns)
            ?? State.Battlefield.Select(State.GetCard).FirstOrDefault(c => c.HasTextAbilities && c.Definition.PlayersSkipExtraTurns) : null;
        if (p.TurnsToSkip <= 0 && denier is null) return false;
        bool useOwnSkip = p.TurnsToSkip > 0;
        if (useOwnSkip && denier is not null)
            useOwnSkip = await ControllerOf(player).ChooseOptionAsync(ViewFor(player), new OptionRequest("Skip this extra turn because of", denier.Id,
                new[] { "Your \"skip your next turn\"", denier.Name }, OptionKind.Other)) == 0;
        if (useOwnSkip) p.TurnsToSkip--;
        Emit(new TurnSkipped(player));
        return true;
    }

    private async Task RunTurnAsync()
    {
        if (_resume == ResumePoint.None) BeginTurn();
        for (; _stepIndex < _turnOrder.Count; _stepIndex++)
        {
            var step = _turnOrder[_stepIndex];
            if (State.IsGameOver) return;
            // A copied game resumes in the step it was copied in: what came before it in this step already happened.
            bool resuming = _resume != ResumePoint.None;
            if (!resuming)
            {
                if (_endTurnRequested && step != Step.Cleanup) continue; // "end the turn": straight to cleanup
                if (_endCombatRequested)
                {
                    if (step == Step.EndCombat) EndStep(Step.EndCombat); // the combat phase ends: combat control and combat mana end with it
                    if (step is Step.BeginCombat or Step.DeclareAttackers or Step.DeclareBlockers or Step.CombatDamage or Step.EndCombat) continue;
                    _endCombatRequested = false;
                }
                // An additional combat phase repeats the combat steps (rule 506.1).
                if (step == Step.PostcombatMain && _extraCombats > 0 && _turnOrder[_stepIndex - 1] == Step.EndCombat)
                {
                    _extraCombats--;
                    // The most recently created additional combat phase comes first (rule 500.8).
                    if (_extraCombatAttackers.Count > 0)
                    {
                        _nextCombatAttackers = _extraCombatAttackers[^1];
                        _extraCombatAttackers.RemoveAt(_extraCombatAttackers.Count - 1);
                    }
                    _skipCombatDamageSteps = false;
                    _stepIndex = _turnOrder.IndexOf(Step.BeginCombat) - 1;
                    continue;
                }
                // "Skips their next combat phase": the whole phase doesn't happen, once for each such effect (rule 614.10).
                if (step == Step.BeginCombat)
                {
                    _skippingCombatPhase = State.GetPlayer(State.ActivePlayer).CombatPhasesToSkip > 0 && State.GetPlayer(State.ActivePlayer).SkipCombatsTurn != State.TurnNumber;
                    if (_skippingCombatPhase) State.GetPlayer(State.ActivePlayer).CombatPhasesToSkip--;
                }
                if (_skippingCombatPhase && step is (Step.BeginCombat or Step.DeclareAttackers or Step.DeclareBlockers or Step.CombatDamage or Step.EndCombat)) continue;
                // "Skips all combat phases of their next turn."
                if (step is Step.BeginCombat or Step.DeclareAttackers or Step.DeclareBlockers or Step.CombatDamage or Step.EndCombat
                    && State.GetPlayer(State.ActivePlayer).SkipCombatsTurn == State.TurnNumber) continue;
                if (step == Step.BeginCombat) { _combatAttackers = _nextCombatAttackers; _nextCombatAttackers = null; }
                if (step == Step.Draw && _skipDraw) continue;
                // "Skips their next untap step" (rule 614.10): the step doesn't happen at all.
                if (step == Step.Untap && State.GetPlayer(State.ActivePlayer).UntapStepsToSkip > 0)
                {
                    State.GetPlayer(State.ActivePlayer).UntapStepsToSkip--;
                    Emit(new UntapStepSkipped(State.ActivePlayer));
                    continue;
                }
                // "Skip your draw step."
                if (step == Step.Draw && State.PermanentsControlledBy(State.ActivePlayer).Any(c => c.HasTextAbilities && c.Definition.SkipYourDrawStep)) continue;
                // 508.8: skipped when no creature was declared as an attacker or put onto the battlefield attacking.
                if (_skipCombatDamageSteps && step is Step.DeclareBlockers or Step.CombatDamage && State.Combat?.Attacks.AnyEver != true) continue;
                if (step == Step.CombatDamage && CombatHasFirstStrike())
                {
                    // First or double strike: an extra combat damage step before the regular one (rule 510.4).
                    _damagePass = DamagePass.FirstStrike;
                    await RunStepAsync(step);
                    if (State.IsGameOver) return;
                    _damagePass = DamagePass.Only;
                    if (_endCombatRequested || _endTurnRequested) continue;
                    _damagePass = DamagePass.Regular;
                    await RunStepAsync(step);
                    _damagePass = DamagePass.Only;
                    continue;
                }
                if (step == Step.End) _endStepsThisTurn++;
                if (step == Step.Upkeep) _upkeepsThisTurn++;
            }
            await RunStepAsync(step);
            // "An additional combat phase after this phase followed by an additional main phase": inserted after this main phase.
            if (step.IsMain() && _extraCombatsAfterMain > 0 && !_endTurnRequested)
            {
                var combat = StepExtensions.TurnOrder.SkipWhile(s => s != Step.BeginCombat).TakeWhile(s => s != Step.PostcombatMain).ToList();
                for (; _extraCombatsAfterMain > 0; _extraCombatsAfterMain--)
                    _turnOrder.InsertRange(_stepIndex + 1, combat.Append(Step.PostcombatMain));
                _skipCombatDamageSteps = false;
            }
            // "After the second main phase this turn, there's an additional combat phase followed by an additional main phase."
            if (step.IsMain() && MainPhasesThisTurn == 2 && _extraCombatsAfterSecondMain.Count > 0 && !_endTurnRequested)
            {
                var combat = StepExtensions.TurnOrder.SkipWhile(s => s != Step.BeginCombat).TakeWhile(s => s != Step.PostcombatMain).Append(Step.PostcombatMain).ToList();
                foreach (var _ in _extraCombatsAfterSecondMain) _turnOrder.InsertRange(_stepIndex + 1, combat);
                foreach (var delayed in _extraCombatsAfterSecondMain) _insertedCombatTriggers.Enqueue(delayed);
                _extraCombatsAfterSecondMain.Clear();
                _skipCombatDamageSteps = false;
            }
            // "There's an additional combat phase after this phase": combat phases only, the first one made first.
            if (step.IsMain() && _extraCombatsAfterMainOnly.Count > 0 && !_endTurnRequested)
            {
                var combat = StepExtensions.TurnOrder.SkipWhile(s => s != Step.BeginCombat).TakeWhile(s => s != Step.PostcombatMain).ToList();
                foreach (var _ in _extraCombatsAfterMainOnly) _turnOrder.InsertRange(_stepIndex + 1, combat);
                foreach (var delayed in _extraCombatsAfterMainOnly) _insertedCombatTriggers.Enqueue(delayed);
                _extraCombatsAfterMainOnly.Clear();
                _skipCombatDamageSteps = false;
            }
            // "You get that many additional upkeep steps after this phase" (rule 500.8).
            if (_upkeepsAfterPhase > 0 && !_endTurnRequested
                && (_stepIndex + 1 >= _turnOrder.Count || _turnOrder[_stepIndex + 1].GetPhase() != step.GetPhase()))
            {
                _turnOrder.InsertRange(_stepIndex + 1, Enumerable.Repeat(Step.Upkeep, _upkeepsAfterPhase));
                _upkeepsAfterPhase = 0;
            }
            if (_beginningPhasesAfterPhase > 0 && !_endTurnRequested
                && (_stepIndex + 1 >= _turnOrder.Count || _turnOrder[_stepIndex + 1].GetPhase() != step.GetPhase()))
            {
                for (; _beginningPhasesAfterPhase > 0; _beginningPhasesAfterPhase--)
                    _turnOrder.InsertRange(_stepIndex + 1, new[] { Step.Untap, Step.Upkeep, Step.Draw });
            }
            // "There is an additional end step after this step" (rule 500.8).
            if (step == Step.End && _extraEndSteps > 0 && !_endTurnRequested)
            {
                _extraEndSteps--;
                _stepIndex--;
            }
            // "An additional upkeep step after this step" (rule 500.8).
            if (step == Step.Upkeep && _extraUpkeeps > 0 && !_endTurnRequested)
            {
                _extraUpkeeps--;
                _stepIndex--;
            }
        }
    }

    /// <summary>The start of a turn: the turn number, what ends as it begins ("this turn", "until your next turn"), its steps.</summary>
    private void BeginTurn()
    {
        // "On your next turn": that turn is over without the step happening (its combat phase was skipped).
        if (_previousTurnPlayer is { } finished)
            State.AtNextDeclareAttackers.RemoveAll(d => d.Trigger.NextTurnAfter is { } made && d.Whose == finished && State.TurnNumber > made);
        State.TurnNumber++;
        var active = State.GetPlayer(State.ActivePlayer);
        if (_previousTurnPlayer is { } previous)
        {
            var last = State.GetPlayer(previous).PlayersAttackedDuringLastTurn;
            last.Clear();
            last.UnionWith(State.GetPlayer(previous).PlayersAttackedThisTurn);
        }
        _previousTurnPlayer = State.ActivePlayer;
        // "You control that player during their next turn": the latest such effect applies to this turn (rule 722.1); a player
        // can control themselves (722.6), and a controller who has left the game controls no one.
        State.ActivePlayerControlledBy = null;
        var controls = State.PendingPlayerControl.Where(c => c.Controlled == State.ActivePlayer).ToList();
        State.PendingPlayerControl.RemoveAll(c => c.Controlled == State.ActivePlayer);
        State.ExtraTurns.AddRange(State.ExtraTurnAfterNextTurn.Where(p => p == State.ActivePlayer));
        State.ExtraTurnAfterNextTurn.RemoveAll(p => p == State.ActivePlayer);
        if (controls.Count > 0 && controls.MaxBy(c => c.Timestamp) is var latest && latest.Controller != State.ActivePlayer && !State.GetPlayer(latest.Controller).HasLost)
        {
            State.ActivePlayerControlledBy = latest.Controller;
            Emit(new PlayerControlled(State.ActivePlayer, latest.Controller));
        }
        State.GetPlayer(State.ActivePlayer).CantCastSpellsUntilNextTurn = false;
        State.OpponentSpellTaxesUntilYourNextTurn.RemoveAll(t => t.Owner == State.ActivePlayer);
        State.ManaValuesForbiddenUntilYourNextTurn.RemoveAll(t => t.Owner == State.ActivePlayer);
        State.RedirectCreaturesUntilYourNextTurn.RemoveAll(t => t.Controller == State.ActivePlayer);
        State.NextDrawShields.Clear(); // "this turn" only
        State.NoncreatureForbiddenUntilYourNextTurn.RemoveAll(t => t.Owner == State.ActivePlayer);
        State.GetPlayer(State.ActivePlayer).HexproofUntilNextTurn = false;
        State.CantAttackUntilProtectedsTurn.RemoveAll(r => r.Protected == State.ActivePlayer);
        // "Until your next turn": those emblems of the player whose turn begins end now.
        foreach (var emblem in State.EmblemsUntilOwnersNextTurn.Where(e => State.GetCard(e).Owner == State.ActivePlayer).ToList())
        {
            State.EmblemsUntilOwnersNextTurn.Remove(emblem);
            State.Emblems.Remove(emblem);
            State.GetCard(emblem).Zone = Zone.Exile; // gone (an emblem is no card)
        }
        active.LandsPlayedThisTurn = 0;
        State.CreaturesDiedThisTurn = 0;
        State.NonlandPermanentLeftThisTurn = false;
        State.SpellWarpedThisTurn = false;
        State.CreatureDeathsThisTurn.Clear();
        State.NontokenCreaturesDiedThisTurn = 0;
        State.PermanentsSacrificedThisTurn = 0;
        State.CardsPutIntoExileThisTurn = 0;
        State.PermanentsPutIntoGraveyardThisTurn = 0;
        State.ArtifactsPutIntoGraveyardThisTurn = 0;
        State.BlocksThisTurn.Clear();
        State.CombatsThisTurn = 0;
        State.SpellsCastThisTurnCount = 0;
        State.PreventionShields.RemoveAll(p => p.Turn < State.TurnNumber && (p.UntilTurnOf is not { } until || until == State.ActivePlayer));
        State.DamageTripled.RemoveAll(p => p.Turn < State.TurnNumber);
        State.CantAttackThisCombat.Clear();
        State.AttackPlayerRequirements.Clear();
        BeginTurnForAttackRequirements(active.Id);
        State.CantSacrificeThisTurn.Clear();
        foreach (var player in State.Players)
        {
            player.CreaturesDiedThisTurn = 0;
            player.OwnedCreaturesDiedThisTurn = 0;
            player.NontokenCreaturesDiedThisTurn = 0;
            player.TokensCreatedThisTurn = 0;
            player.CardsToGraveyardFromHandOrLibraryThisTurn = 0;
            player.PlayersAttackedThisTurn.Clear();
            player.PlayersOrPlaneswalkersAttackedThisTurn.Clear();
            player.AttackedWithCommanderThisTurn = false;
            player.SacrificedThisTurn.Clear();
            player.PermanentLeftThisTurn = false;
            player.EnteredThisTurn.Clear();
            player.CreaturesEnteredLastTurn.Clear();
            player.CreaturesEnteredLastTurn.AddRange(player.CreaturesEnteredThisTurn);
            player.CreaturesEnteredThisTurn.Clear();
            player.NoncombatDamageTakenLastTurn = player.DamageTakenThisTurn - player.CombatDamageTakenThisTurn;
            player.ScriedOrSurveilledThisTurn = false;
            player.SurveilledThisTurn = 0;
            player.InvestigatedThisTurn = 0;
            player.MilledThisTurn = 0;
            player.NextSpellUncounterableThisTurn = false;
            player.NextNoncreatureSpellAffinityThisTurn = 0;
            player.NextSpellMayPayLifeThisTurn = false;
            player.NextSpellOfSubtypeFlashThisTurn.Clear();
            player.NextCreatureSpellFlashThisTurn = false;
            player.NextCreatureSpellUncounterableThisTurn = false;
            player.NextSpellFlashThisTurn.Clear();
            player.NextSpellOfTypeFreeThisTurn.Clear();
            player.NextSpellFreeThisTurn.Clear();
            player.SpellCostReductionsThisTurn.RemoveAll(r => !r.UntilYourNextTurn || player.Id == State.ActivePlayer);
            player.CreatureSpellsUncounterableThisTurn = false;
            player.TreasureSpellsThisTurn = 0;
            player.NoLegendRuleThisTurn = false;
            player.ExtraRedFromMountainsThisTurn = 0;
            player.CreatedTokenThisTurn = false;
            player.CardsDiscardedThisTurn = 0;
            player.DilemmasThisTurn = 0;
            player.DamageTakenThisTurn = 0;
            player.DamageBySourceThisTurn.Clear();
            player.CombatDamageTakenThisTurn = 0;
            player.CombatDamagedByLegendaryThisTurn = false;
            player.CombatDamageSourcesThisTurn.Clear();
            player.CombatDamagedByDragonThisTurn = false;
            player.CombatDamageSourceSubtypesThisTurn.Clear();
            player.ProwlTypesThisTurn.Clear();
            player.ProwlEveryTypeThisTurn = false;
            player.CardLeftGraveyardThisTurn = false;
            player.CardsLeftGraveyardThisTurn = 0;
            player.CardsPutIntoGraveyardThisTurn = 0;
            player.CreatureCardsPutIntoGraveyardThisTurn = 0;
            player.EnchantmentPutIntoGraveyardFromBattlefieldThisTurn = false;
            player.CreatureSpellCounteredByOpponentThisTurn = false;
            player.NoncreaturePermanentDestroyedByOpponentThisTurn = false;
            player.DescendedThisTurn = false;
            player.TimesDescendedThisTurn = 0;
            player.CreaturesExiledThisTurn = 0;
            player.CreaturesLeftThisTurn = 0;
            player.RedNoncombatDamageThisTurn = 0;
            player.PutCounterOnCreatureThisTurn = false;
            player.PlusOneCounterPutOnPermanentThisTurn = false;
            player.AttackedThisTurn = false;
            player.ActivatedLoyaltyThisTurn = false;
            player.InstantLoyaltySubtypes.Clear();
            player.LifeGainedThisTurn = 0;
            player.BentThisTurn = Bending.None;
            player.ManaSpentOnSpellsThisTurn = 0;
            player.LifeLostLastTurn = player.LifeLostThisTurn;
            player.LifeLostThisTurn = 0;
            player.EnergyPaidOrLostThisTurn = 0;
            player.CardsDrawnThisTurn = 0;
            player.DrawnThisTurn.Clear();
            player.LifeGainsThisTurn = 0;
            player.PlusOneCountersPutOnYourCreaturesThisTurn = 0;
            player.KickedSpellsCastThisTurn = 0;
            player.SpellsCastLastTurn = player.SpellsCastThisTurn.Count;
            player.SpellsCastThisTurn.Clear();
            player.NoncreatureSpellsCastThisTurn = 0;
            player.SpellsCastFromHandThisTurn = 0;
            player.PlayedOrCastNotFromHandThisTurn = false;
            player.CrimesThisTurn = 0;
            player.SpellManaValuesThisTurn.Clear();
            player.SpellTypesThisTurn.Clear();
            player.SpellColorsThisTurn.Clear();
            player.ModifiedCreatureDiedThisTurn = false;
            State.WhenNextCast.RemoveAll(w => w.Turn < State.TurnNumber); // "this turn" is over
            State.WheneverCastThisTurn.RemoveAll(w => w.Turn < State.TurnNumber);
            State.WhenYourCreatureDealsCombatDamageThisTurn.RemoveAll(w => w.Turn < State.TurnNumber);
            State.WhenAttacksThisTurn.RemoveAll(w => w.Turn < State.TurnNumber);
            player.ExtraLandsThisTurn = 0;
            player.AttackersThisTurn = 0;
            player.EquipsThisTurn = 0;
            player.PowerUpsThisTurn = 0;
            player.OwnCreatureAbilityActivationsThisTurn = 0;
            player.ArtifactAbilityActivationsThisTurn = 0;
            player.DrewInDrawStep = false;
            player.GraveyardTypesUsedThisTurn = 0;
        }
        foreach (var permanent in State.PermanentsControlledBy(active.Id)) permanent.ControlledSinceTurnStart = true;
        State.LastTurnOf[active.Id] = State.TurnNumber;
        active.TurnsTaken++;
        State.Goads.RemoveAll(g => g.Goader == active.Id); // "until your next turn"
        State.OpponentsCreaturesMustAttackOthers.RemoveAll(p => p == active.Id);
        State.EachCreatureMustAttackOthers.RemoveAll(p => p == active.Id);
        State.LastingEffects.RemoveAll(e => e.UntilTurnOf == active.Id);
        State.AttackTaxesUntilNextTurn.RemoveAll(t => t.Protected == active.Id);
        State.CastOnlyFromHand.RemoveAll(r => r.Until == active.Id);
        State.NoPlaysFromHandUntil.RemoveAll(u => u == active.Id);
        State.PlayableFromExile.RemoveAll(p => p.UntilTurnOf == active.Id);
        active.Protected = false; // "protection from everything until your next turn"
        active.LifeCantChange = false; // "their life total can't change" until their next turn
        if (active.SkipCombatsNextTurn) { active.SkipCombatsNextTurn = false; active.SkipCombatsTurn = State.TurnNumber; }
        foreach (var card in State.Cards.Values)
        {
            card.ActivatedThisTurn.Clear();
            card.ManaOptionsUsedThisTurn.Clear();
            card.ActivationsThisTurn.Clear();
            card.TriggeredThisTurn.Clear();
            card.TriggerCountsThisTurn.Clear();
            card.TriggeredGroupsThisTurn.Clear();
            card.DoneThisTurn.Clear();
            card.LoyaltyActivatedThisTurn = false;
            card.ExtraLoyaltyActivationsThisTurn = 0;
            card.ResolvedThisTurn.Clear();
            card.CombatDamagedPlayers.Clear();
            card.AttacksThisTurn = 0;
            card.PlayersAttackedThisTurn.Clear();
        }
        State.PlayableFromGraveyard.RemoveAll(p => p.UntilTurn < State.TurnNumber
                                                   || (p.UntilEndOfNextTurnOf is { } owner && State.LastTurnOf.TryGetValue(owner, out var ownerLast) && ownerLast > p.MadeOnTurn
                                                       && ownerLast != State.TurnNumber));
        State.PlayersGraveyardCastRights.RemoveAll(r => r.Turn < State.TurnNumber);
        State.FlashbackGranted.RemoveAll(p => p.UntilTurn < State.TurnNumber);
        State.EmbalmGranted.RemoveAll(g => g.Turn < State.TurnNumber);
        State.JumpStartGranted.RemoveAll(g => g.Turn < State.TurnNumber);
        State.ExiledWithPlayRights.RemoveAll(r => r.Turn < State.TurnNumber);
        State.PlayableFromExile.RemoveAll(p => p.UntilTurn < State.TurnNumber
                                               || (p.UntilEndOfNextTurnOf is { } who && State.LastTurnOf.TryGetValue(who, out var last) && last > p.MadeOnTurn
                                                   // that player's next turn has ended (not the one starting now)
                                                   && last != State.TurnNumber));
        State.DamageDoubledAgainst.RemoveAll(d => d.Until == active.Id); // "until your next turn"
        // "Until your next turn, … becomes a copy of …" ends now.
        foreach (var permanent in State.Battlefield.Select(State.GetCard).Where(c => c.CopyEndsAtTurnOf == active.Id))
        {
            permanent.CopiedDefinition = permanent.CopiedBeforeEndOfTurn;
            permanent.CopiedBeforeEndOfTurn = null;
            permanent.CopyEndsAtTurnOf = null;
        }
        State.UntilYourNextTurnTriggers.RemoveAll(d => d.Controller == active.Id);
        State.WhenDealsCombatDamageThisCombat.RemoveAll(w => w.Combat == UntilYourNextTurnCombat && w.Trigger.Controller == active.Id);
        active.NoMaximumHandSizeUntilNextTurn = false;
        Emit(new TurnBegan(State.TurnNumber, active.Id));

        _skipCombatDamageSteps = false;
        _endTurnRequested = false;
        _endCombatRequested = false;
        _extraCombats = 0;
        _extraCombatAttackers.Clear();
        _nextCombatAttackers = _combatAttackers = null;
        _extraCombatsAfterMain = 0;
        _extraCombatsAfterMainOnly.Clear();
        _extraCombatsAfterSecondMain.Clear();
        _insertedCombatTriggers.Clear();
        _extraEndSteps = 0;
        _endStepsThisTurn = 0;
        _extraUpkeeps = 0;
        _upkeepsAfterPhase = 0;
        _beginningPhasesAfterPhase = 0;
        _upkeepsThisTurn = 0;
        _turnOrder = StepExtensions.TurnOrder.ToList();
        _stepIndex = 0;
    }

    private async Task RunStepAsync(Step step)
    {
        // A copied game resumes at the priority it was copied at (the step's start and turn-based actions already happened),
        // or asks for attackers or blockers again (the step's start already happened; what follows the declaration doesn't have).
        bool resuming = _resume == ResumePoint.Priority;
        bool givesPriority = true;
        if (_resume is ResumePoint.Attackers or ResumePoint.Blockers)
        {
            bool attackers = _resume == ResumePoint.Attackers;
            _resume = ResumePoint.None;
            if (attackers) await DeclareAttackersAsync();
            else await DeclareBlockersAsync(resume: true);
            await ModeStepAsync(step);
        }
        else if (!resuming) givesPriority = await BeginStepAsync(step);
        if (resuming || (givesPriority && !State.IsGameOver)) await RunPriorityAsync();
        EndStep(step);
    }

    /// <summary>The step's start and its turn-based actions; false for a step in which no player gets priority.</summary>
    private async Task<bool> BeginStepAsync(Step step)
    {
        State.Step = step;
        Emit(new StepBegan(step, State.ActivePlayer));

        bool givesPriority = true;
        switch (step)
        {
            case Step.Untap:
                // Phased-out permanents of the active player phase in first (rule 502.1), unless "permanents can't phase in".
                bool phasingInBarred = State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.PermanentsCantPhaseIn);
                foreach (var phased in State.PhasedOut.Where(p => p.Controller == State.ActivePlayer && !phasingInBarred
                             && !State.PhasedOutUntilLeaves.Any(u => u.Card == p.Card)).ToList())
                {
                    State.PhasedOut.Remove(phased);
                    if (State.GetCard(phased.Card).Zone != Zone.Battlefield) continue;
                    State.Battlefield.Add(phased.Card);
                    Emit(new PhasedIn(phased.Card));
                }
                RecomputeContinuousEffects();
                // An exerted permanent doesn't untap during its controller's next untap step (701.39a); nor do permanents
                // that "don't untap during [its controller's / that player's] next untap step". Those effects end with it.
                var exerted = State.PermanentsControlledBy(State.ActivePlayer).Where(c => c.SkipsNextUntap).ToList();
                foreach (var permanent in exerted) permanent.SkipsNextUntap = false;
                State.SkipNextUntap.RemoveAll(s => State.GetCard(s.Card) is not { Zone: Zone.Battlefield } c || c.Version != s.Version);
                foreach (var skip in State.SkipNextUntap.Where(s => s.Player == State.ActivePlayer || (s.Player is null && State.GetCard(s.Card).Controller == State.ActivePlayer)).ToList())
                {
                    if (State.GetCard(skip.Card).Controller == State.ActivePlayer) exerted.Add(State.GetCard(skip.Card));
                    State.SkipNextUntap.Remove(skip);
                }
                // "Untap all permanents you control during each other player's untap step": not its controller's own untap step, so
                // "doesn't untap during its controller's untap step" doesn't stop it; a stun counter still replaces the untap (122.1d).
                // "Untap each creature you control during each other player's untap step": creatures only.
                // "Untap all artifacts you control during each other player's untap step": artifacts only.
                foreach (var other in State.ApnapOrder().Where(p => p != State.ActivePlayer).ToList())
                {
                    bool all = State.PermanentsControlledBy(other).Any(c => c.HasTextAbilities && c.Definition.UntapDuringOthersUntapSteps);
                    bool creatures = HasRule(other, Cards.ExtraRules.UntapYourCreaturesDuringOthersUntap)
                        || State.PermanentsControlledBy(other).Any(c => c.HasTextAbilities && c.Definition.UntapCreaturesDuringOthersUntapStepsWhile is { } untapWhile && Holds(untapWhile, other, c));
                    bool artifacts = State.PermanentsControlledBy(other).Any(c => c.HasTextAbilities && c.Definition.UntapArtifactsDuringOthersUntapSteps);
                    // "Untap each creature you control with a +1/+1 counter on it during each other player's untap step."
                    var matching = State.PermanentsControlledBy(other).Where(c => c.HasTextAbilities && c.Definition.UntapMatchingDuringOthersUntapSteps is not null)
                        .Select(c => (Source: c, Filter: c.Definition.UntapMatchingDuringOthersUntapSteps!)).ToList();
                    if (all || creatures || artifacts || matching.Count > 0)
                        foreach (var permanent in State.PermanentsControlledBy(other).Where(c => c.Tapped && !c.Has(Cards.Keyword.CantBecomeUntapped)
                                     && (all || (creatures && c.IsCreature) || (artifacts && c.IsArtifact)
                                         || matching.Any(m => Matches(m.Filter, c, c.Controller, m.Source, other)))).ToList())
                        {
                            if (permanent.CounterCount(Abilities.CounterKind.Stun) > 0) RemoveCountersFrom(permanent, Abilities.CounterKind.Stun, 1);
                            else Untap(permanent);
                        }
                }
                // "Untap this artifact during each other player's untap step."
                foreach (var self in State.Battlefield.Select(State.GetCard).Where(c => c.Controller != State.ActivePlayer && c.Tapped
                             && (c.HasTextAbilities && c.Definition.UntapSelfDuringOthersUntapSteps || c.UntapsDuringOthersUntapSteps) && !c.Has(Cards.Keyword.CantBecomeUntapped)).ToList())
                {
                    if (self.CounterCount(Abilities.CounterKind.Stun) > 0) RemoveCountersFrom(self, Abilities.CounterKind.Stun, 1);
                    else Untap(self);
                }
                // "Creatures don't untap during their controllers' untap steps" (a permanent on the battlefield says so).
                bool creaturesStayTapped = State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.CreaturesDontUntap);
                State.DoesntUntapWhileControlled.RemoveAll(l => State.GetCard(l.Card) is not { Zone: Zone.Battlefield } held || held.Version != l.Version
                    || State.GetCard(l.Source) is not { Zone: Zone.Battlefield } src || src.Version != l.SourceVersion || src.Controller != l.Controller);
                State.DoesntUntapWhileSourceTapped.RemoveAll(l => State.GetCard(l.Card) is not { Zone: Zone.Battlefield } held || held.Version != l.Version
                    || State.GetCard(l.Source) is not { Zone: Zone.Battlefield, Tapped: true } src || src.Version != l.SourceVersion);
                var lockedTapped = State.DoesntUntapWhileControlled.Select(l => l.Card).Concat(State.DoesntUntapWhileSourceTapped.Select(l => l.Card)).ToHashSet();
                int untappedThisStep = 0;
                var untapping = State.PermanentsControlledBy(State.ActivePlayer).Where(c => c.Tapped && !(c.Definition.DoesntUntap && c.HasTextAbilities) && !c.Has(Cards.Keyword.DoesntUntap)
                             && !(creaturesStayTapped && c.IsCreature) && !exerted.Contains(c) && !lockedTapped.Contains(c.Id)).ToList();
                // "Players can't untap more than one nonbasic land during their untap steps": the player chooses which one (rule 502.3).
                if (State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.UntapAtMostOneNonbasicLand)
                    && untapping.Where(c => c.Is(Cards.CardType.Land) && (c.Supertypes & Cards.Supertype.Basic) == 0).ToList() is { Count: > 1 } nonbasics)
                {
                    var keep = await ControllerOf(State.ActivePlayer).ChooseCardsAsync(ViewFor(State.ActivePlayer), new CardChoiceRequest(
                        "Choose the nonbasic land to untap", nonbasics[0].Id, nonbasics.Select(c => Views.ViewBuilder.Card(State, c.Id, State.ActivePlayer)).ToList(), 1, 1, CardChoicePurpose.Keep));
                    Require(keep.Count == 1 && nonbasics.Any(c => c.Id == keep[0]), "Choose one of the nonbasic lands.");
                    untapping.RemoveAll(c => nonbasics.Contains(c) && c.Id != keep[0]);
                }
                // "Players can't untap more than one creature during their untap steps."
                if (State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.UntapAtMostOneCreature)
                    && untapping.Where(c => c.IsCreature).ToList() is { Count: > 1 } oneCreature)
                {
                    var keep = await ControllerOf(State.ActivePlayer).ChooseCardsAsync(ViewFor(State.ActivePlayer), new CardChoiceRequest(
                        "Choose the creature to untap", oneCreature[0].Id, oneCreature.Select(c => Views.ViewBuilder.Card(State, c.Id, State.ActivePlayer)).ToList(), 1, 1, CardChoicePurpose.Keep));
                    Require(keep.Count == 1 && oneCreature.Any(c => c.Id == keep[0]), "Choose one of the oneCreature.");
                    untapping.RemoveAll(c => oneCreature.Contains(c) && c.Id != keep[0]);
                }
                foreach (var permanent in untapping)
                {
                    // A stun counter is removed instead of untapping (rule 122.1d).
                    if (permanent.CounterCount(Abilities.CounterKind.Stun) > 0)
                    {
                        RemoveCountersFrom(permanent, Abilities.CounterKind.Stun, 1);
                        continue;
                    }
                    // "You may choose not to untap this creature during your untap step."
                    if (permanent.HasTextAbilities && permanent.Definition.MayNotUntap
                        && !await ControllerOf(State.ActivePlayer).ChooseYesNoAsync(ViewFor(State.ActivePlayer), new YesNoRequest($"Untap {permanent.Name}?", permanent.Id)))
                        continue;
                    if (permanent.Has(Cards.Keyword.UntapsByRemovingCounter))
                    {
                        // "Remove a +1/+1 counter from it instead. If you do, untap it. (Otherwise, it doesn't untap.)"
                        if (permanent.CounterCount(Abilities.CounterKind.PlusOnePlusOne) == 0) continue;
                        RemoveCountersFrom(permanent, Abilities.CounterKind.PlusOnePlusOne, 1);
                    }
                    Untap(permanent);
                    if (!permanent.Tapped) untappedThisStep++;
                }
                if (untappedThisStep > 0)
                    foreach (var watcher in State.PermanentsControlledBy(State.ActivePlayer).ToList())
                        Queue(watcher.Id, Abilities.TriggerEvent.YouUntapDuringUntapStep, State.ActivePlayer, new TriggerInfo(Player: State.ActivePlayer, Amount: untappedThisStep));
                givesPriority = false; // rule 502.4
                break;
            case Step.Draw:
                await DrawAsync(State.ActivePlayer);
                break;
            case Step.PrecombatMain:
                // As the precombat main phase begins, its player puts a lore counter on each of their Sagas (714.3b).
                foreach (var saga in State.PermanentsControlledBy(State.ActivePlayer).Where(c => c.Definition.FinalChapter > 0).ToList())
                    PutCounters(saga, Abilities.CounterKind.Lore, 1, State.ActivePlayer);
                break;
            case Step.BeginCombat:
                // "You control target opponent during their next combat phase": from the start of that phase to its end (the latest such effect).
                if (State.PendingCombatControl.Where(c => c.Controlled == State.ActivePlayer).ToList() is { Count: > 0 } combatControls)
                {
                    State.PendingCombatControl.RemoveAll(c => c.Controlled == State.ActivePlayer);
                    var latestCombat = combatControls.MaxBy(c => c.Timestamp);
                    if (latestCombat.Controller != State.ActivePlayer && !State.GetPlayer(latestCombat.Controller).HasLost)
                    {
                        State.CombatControl = (State.ActivePlayerControlledBy, true);
                        State.ActivePlayerControlledBy = latestCombat.Controller;
                        Emit(new PlayerControlled(State.ActivePlayer, latestCombat.Controller));
                    }
                }
                State.Combat = new CombatState();
                State.CombatsThisTurn++;
                State.CombatSerial++;
                State.GetPlayer(State.ActivePlayer).PreviousCombat = State.GetPlayer(State.ActivePlayer).LatestCombat;
                State.GetPlayer(State.ActivePlayer).LatestCombat = State.CombatSerial;
                break;
            case Step.DeclareAttackers:
                await DeclareAttackersAsync();
                break;
            case Step.DeclareBlockers:
                State.NextCombatRules.Clear(); // they were for the attack just declared ("that combat")
                await DeclareBlockersAsync();
                break;
            case Step.CombatDamage:
                await DealCombatDamageAsync();
                break;
            case Step.EndCombat:
                // "Sacrifice it at end of combat" (the Ring's third ability).
                foreach (var (card, version) in State.SacrificeAtEndOfCombat.ToList())
                    if (State.GetCard(card) is { Zone: Zone.Battlefield } doomed && doomed.Version == version) await SacrificePermanentAsync(card);
                State.SacrificeAtEndOfCombat.Clear();
                foreach (var (card, version) in State.ExileAtEndOfCombat.ToList())
                    if (State.GetCard(card) is { Zone: Zone.Battlefield } gone && gone.Version == version) await MoveCardAsync(card, Zone.Exile);
                State.ExileAtEndOfCombat.Clear();
                State.WhenDealsCombatDamageThisCombat.RemoveAll(w => w.Combat != -State.TurnNumber && w.Combat != UntilYourNextTurnCombat); // "this combat" is over ("this turn" stays)
                break;
            case Step.Cleanup:
                // Normally no player gets priority in the cleanup step (514.3). If state-based actions apply or abilities
                // trigger during it, they're handled and players get priority; then another cleanup step follows (514.3a).
                await ModeStepAsync(step);
                // "… sacrifices it at the beginning of the next cleanup step" (a delayed triggered ability).
                foreach (var (doomedId, doomedVersion) in State.SacrificeAtNextCleanup.ToList())
                    if (State.GetCard(doomedId) is { Zone: Zone.Battlefield } doomed && doomed.Version == doomedVersion)
                        _pendingTriggers.Add(new PendingTrigger(doomedId, SacrificeAtCleanup, doomed.Controller));
                State.SacrificeAtNextCleanup.Clear();
                for (int rounds = 0; rounds < 20 && !State.IsGameOver; rounds++)
                {
                    await CleanupAsync();
                    await DeliverModeEventsAsync();
                    await ModeCheckAsync();
                    bool anything = _pendingTriggers.Count > 0 || await ApplyStateBasedActionsOnceAsync();
                    if (!anything) break;
                    await RunPriorityAsync();
                    foreach (var player in State.Players) player.ManaPool.Clear(endOfTurn: false);
                }
                givesPriority = false;
                break;
        }

        if (step != Step.Cleanup) await ModeStepAsync(step);
        return givesPriority;
    }

    /// <summary>The step's end: combat is over after the end of combat step, and mana empties from the pools (rule 500.4).</summary>
    private void EndStep(Step step)
    {
        if (step == Step.EndCombat) State.Combat = null;
        if (step == Step.EndCombat && State.CombatControl.Active)
        {
            State.ActivePlayerControlledBy = State.CombatControl.Before;
            State.CombatControl = (null, false);
        }
        foreach (var player in State.Players) // rule 500.4
        {
            var kept = new List<Mana.ManaType>();
            if (Has(player.Id, Cards.Replacements.KeepGreenMana)) kept.Add(Mana.ManaType.Green);
            if (Has(player.Id, Cards.Replacements.KeepRedMana)) kept.Add(Mana.ManaType.Red);
            else if (player.KeepRedManaTurn == State.TurnNumber && step != Step.Cleanup) kept.Add(Mana.ManaType.Red); // ends as the cleanup step begins (rule 514.2)
            // "If you would lose unspent mana, that mana becomes colorless instead."
            // "If you would lose unspent mana, that mana becomes colorless (red) instead": nothing empties, it all becomes that type.
            if (State.PermanentsControlledBy(player.Id).Where(c => c.HasTextAbilities).FirstOrDefault(c => c.Definition.UnspentManaBecomesColorless || c.Definition.UnspentManaBecomesRed) is { } keeper)
            {
                if (step == Step.Cleanup) player.ManaPool.Clear(endOfTurn: true, keep: new[] { Mana.ManaType.White, Mana.ManaType.Blue, Mana.ManaType.Black, Mana.ManaType.Red, Mana.ManaType.Green, Mana.ManaType.Colorless });
                player.ManaPool.MakeAll(keeper.Definition.UnspentManaBecomesColorless ? Mana.ManaType.Colorless : Mana.ManaType.Red);
                continue;
            }
            player.ManaPool.Clear(endOfTurn: step == Step.Cleanup, keep: kept.Count > 0 ? kept : null, endOfCombat: step == Step.EndCombat);
        }
        ManaPoolChanged();
    }

    /// <summary>The number of card types among cards in the player's graveyard.</summary>
    private int CardTypesIn(Core.PlayerId player) =>
        new[] { Cards.CardType.Artifact, Cards.CardType.Battle, Cards.CardType.Creature, Cards.CardType.Enchantment, Cards.CardType.Instant, Cards.CardType.Kindred,
                Cards.CardType.Land, Cards.CardType.Planeswalker, Cards.CardType.Sorcery }
            .Count(t => State.GetPlayer(player).Graveyard.Any(id => State.GetCard(id).Definition.Is(t)));

    private async Task CleanupAsync()
    {
        var active = State.GetPlayer(State.ActivePlayer);
        // "Your maximum hand size is five" (the smallest such limit; no maximum hand size wins, rule 402.2).
        int maxHand = State.PermanentsControlledBy(active.Id).Where(c => c.HasTextAbilities && c.Definition.YourMaximumHandSize is not null)
            .Select(c => c.Definition.YourMaximumHandSize!.Value)
            // "Delirium — … each opponent's maximum hand size is equal to seven minus the number of those card types."
            .Concat(State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities && State.OpponentsOf(c.Controller).Contains(active.Id)
                        && (c.Definition.ExtraRules & Cards.ExtraRules.OpponentsHandSizeSevenMinusCardTypes) != 0 && CardTypesIn(c.Controller) >= 4)
                .Select(c => 7 - CardTypesIn(c.Controller)))
            .DefaultIfEmpty(Config.MaxHandSize).Min();
        // "Each opponent's maximum hand size is reduced by seven": applied with the "is N" effects in timestamp order (a later
        // "your maximum hand size is N" sets it again); a maximum below zero is zero.
        var reducers = State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities && c.Definition.OpponentsMaximumHandSizeReduction > 0
            && State.OpponentsOf(c.Controller).Contains(active.Id)).ToList();
        if (reducers.Count > 0)
        {
            var setters = State.PermanentsControlledBy(active.Id).Where(c => c.HasTextAbilities && c.Definition.YourMaximumHandSize is not null).ToList();
            var latestSet = setters.OrderBy(c => c.Timestamp).LastOrDefault();
            int reduction = reducers.Where(r => latestSet is null || r.Timestamp > latestSet.Timestamp).Sum(r => r.Definition.OpponentsMaximumHandSizeReduction);
            maxHand = Math.Max(0, maxHand - reduction);
        }
        int excess = Has(active.Id, Cards.Replacements.NoMaximumHandSize) || active.NoMaximumHandSize || active.NoMaximumHandSizeUntilNextTurn
            || State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.PlayersHaveNoMaximumHandSize) ? 0 : active.Hand.Count - maxHand;
        if (excess > 0)
        {
            var chosen = await ControllerOf(active.Id).ChooseDiscardAsync(ViewFor(active.Id), excess);
            Require(chosen.Count == excess && chosen.Distinct().Count() == excess && chosen.All(active.Hand.Contains),
                $"Must discard exactly {excess} distinct cards from hand.");
            foreach (var card in chosen) await DiscardCardAsync(active.Id, card, null); // discarding to hand size is discarding (514.1)
        }
        // Damage wears off and "until end of turn" effects end at the same time (rule 514.2); so does being saddled (702.171b).
        State.Saddled.Clear();
        foreach (var lifeLocked in State.Players) lifeLocked.LifeCantChangeThisTurn = false;
        State.SaddledThisTurn.RemoveAll(s => s.Turn != State.TurnNumber);
        State.CombatDamageThisTurnTriggers.Clear();
        State.NoncombatDamageBonusThisTurn.Clear();
        foreach (var permanent in State.Battlefield.Select(State.GetCard))
        {
            if ((permanent.Replaces & Cards.Replacements.DamageNotRemovedInCleanup) == 0) permanent.Damage = 0;
            permanent.RegenerationShields = 0; // "the next time it would be destroyed this turn"
        }
        State.UntilEndOfTurn.Clear();
        State.RedirectToChosenThisTurn.Clear();
        State.DamageMovedThisTurn.Clear();
        State.NextEnteringAreCopies.Clear();
        State.DyingPermanentsReturn.Clear();
        State.AttackPlayerUntilEndOfNextTurn.RemoveAll(r => r.Until == State.ActivePlayer && State.TurnNumber > r.MadeOnTurn);
        State.CantAttackDuringNextTurn.RemoveAll(r => r.Attacker == State.ActivePlayer && State.TurnNumber > r.Made);
        if (State.LastingEffects.RemoveAll(e => e.UntilEndOfNextTurnOf == State.ActivePlayer && State.TurnNumber > e.MadeOnTurn) > 0) RecomputeContinuousEffects();
        // "Become a copy of … until end of turn" as it entered.
        foreach (var permanent in State.Battlefield.Select(State.GetCard).Where(c => c.CopyEndsAtCleanup))
        {
            permanent.CopiedDefinition = permanent.CopiedBeforeEndOfTurn;
            permanent.CopiedBeforeEndOfTurn = null;
            permanent.CopyEndsAtCleanup = false;
        }
        // "Until end of turn" and "until the end of your next turn" control effects end now.
        State.ControlEffects.RemoveAll(c => c.UntilEndOfTurn
                                            || (c.UntilEndOfNextTurnOf is { } who && who == State.ActivePlayer && State.TurnNumber > c.MadeOnTurn));
        State.ExileIfDies.Clear();
        State.OpponentsCreaturesExileIfDie.Clear();
        State.CombatDamagePrevented.Clear();
        State.NoCombatDamageThisCombat.Clear();
        State.CantBlockThisCombat.Clear();
        State.CreaturesCantAttackThisCombat.Clear();
        State.BlocksThisCombat.Clear();
        State.CreaturesEnterWithCountersThisTurn.Clear();
        foreach (var permanent in State.Battlefield.Select(State.GetCard)) permanent.EndTurnTextChanges();
        foreach (var emblem in State.EmblemsUntilEndOfTurn)
        {
            State.Emblems.Remove(emblem);
            State.GetCard(emblem).Zone = Zone.Exile; // gone (an emblem is no card)
        }
        State.EmblemsUntilEndOfTurn.Clear();
        State.SpellsForbiddenUntilEndOfNextTurn.RemoveAll(f => f.Until == State.ActivePlayer && State.TurnNumber > f.MadeOnTurn);
        State.AdaptsAsWithoutCounters.Clear();
        foreach (var lasting in State.EmblemsUntilEndOfOwnersNextTurn.Where(e => State.GetCard(e.Emblem).Owner == State.ActivePlayer && State.TurnNumber > e.MadeOnTurn).ToList())
        {
            State.EmblemsUntilEndOfOwnersNextTurn.Remove(lasting);
            State.Emblems.Remove(lasting.Emblem);
            State.GetCard(lasting.Emblem).Zone = Zone.Exile;
        }
        RecomputeContinuousEffects();
    }
}
