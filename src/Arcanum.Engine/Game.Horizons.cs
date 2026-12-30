// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>
/// Effects about the whole stack (copying everything a player controls there, exiling and countering the rest), choices of a color per player
/// and of a land type, mana that copies what it's spent on, and playing cards put into any graveyard from a library this turn.
/// </summary>
public sealed partial class Game
{
    private async Task ApplyHorizonsAsync(HorizonsEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case ExileOtherSpellsCounterAbilities:
            {
                var spells = State.Stack.OfType<SpellOnStack>().Where(s => s.Card != ctx.Source.Id).ToList();
                var abilities = State.Stack.OfType<AbilityOnStack>().ToList();
                BeginSimultaneous();
                foreach (var spell in spells)
                {
                    State.Stack.Remove(spell);
                    await MoveCardAsync(spell.Card, Zone.Exile);
                    if (State.Cards.TryGetValue(spell.Card, out var gone) && gone.Zone == Zone.Exile) ctx.Results.Exiled.Add(spell.Card);
                }
                EndSimultaneous();
                if (!AbilityCanBeCountered()) break;
                foreach (var ability in abilities)
                {
                    if (!State.Stack.Remove(ability)) continue;
                    ctx.Results.AbilitiesCountered++;
                    Emit(new AbilityCountered(ability.SourceCard));
                }
                break;
            }
            case EachPlayerChoosesColorExileOthers:
            {
                // Announced one at a time in turn order: later players know the earlier choices (rule 101.4).
                var chosen = new Dictionary<PlayerId, string>();
                foreach (var player in State.ApnapOrder().ToList())
                {
                    int pick = await ControllerOf(player).ChooseOptionAsync(ViewFor(player), new OptionRequest(
                        $"{ctx.Source.Name}: choose a color (your colorless permanents and those of only that color aren't exiled)", ctx.Source.Id, ColorNames, OptionKind.Color));
                    Require(pick >= 0 && pick < ColorNames.Length, "Choose one of the colors.");
                    chosen[player] = ColorLetters[pick];
                    Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(player).Name}: {ColorNames[pick]}"));
                }
                var exiled = State.Battlefield.Select(State.GetCard)
                    .Where(c => c.Colors.Count > 1 || (c.Colors.Count == 1 && chosen.GetValueOrDefault(c.Controller) != c.Colors[0])).Select(c => c.Id).ToList();
                BeginSimultaneous();
                foreach (var id in exiled)
                {
                    await MoveCardAsync(id, Zone.Exile);
                    if (State.Cards.TryGetValue(id, out var gone) && gone.Zone == Zone.Exile) ctx.Results.Exiled.Add(id);
                }
                EndSimultaneous();
                break;
            }
            case TemptingCopies tempting:
            {
                if (CardsFor(tempting.What, ctx).FirstOrDefault() is not { Zone: Zone.Stack } tempted
                    || State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == tempted.Id) is not { } original || tempted.Definition.CantBeCopied) break;
                var you = ctx.Controller;
                int copied = 0;
                // Each opponent decides, chooses targets and puts their copy on the stack before the next one decides.
                foreach (var opponent in State.ApnapOrder().Where(p => State.OpponentsOf(you).Contains(p)).ToList())
                {
                    if (!await ControllerOf(opponent).ChooseYesNoAsync(ViewFor(opponent), new YesNoRequest(
                            $"{ctx.Source.Name}: copy {tempted.Name}? ({State.GetPlayer(you).Name} copies it an additional time if you do)", ctx.Source.Id))) continue;
                    copied++;
                    await CopySpellAsync(original, opponent);
                    await CopySpellAdditionalTimesAsync(original, opponent);
                }
                for (int i = 0; i <= copied; i++) await CopySpellAsync(original, you);
                await CopySpellAdditionalTimesAsync(original, you);
                break;
            }
            case CopyForAnotherOpponentsPermanent:
            {
                if (ctx.Trigger is not { } about || SpellOfTrigger(about) is not { } spell) break;
                var options = AnotherOpponentsTargets(spell, ctx.Controller);
                if (options.Count == 0 || State.GetCard(spell.Card).Definition.CantBeCopied) break;
                var picked = options.Count == 1 ? new[] { options[0].Id } : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    $"{ctx.Source.Name}: choose the permanent the copy of {State.GetCard(spell.Card).Name} targets", ctx.Source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(picked.Count == 1 && options.Any(c => c.Id == picked[0]), "Choose one of the listed permanents.");
                var aimed = new ChosenTarget(Target.Of(picked[0]), State.GetCard(picked[0]).Version);
                await CopySpellAsync(spell, ctx.Controller, fixedTargets: spell.Targets.Select(t => t.Target.IsNone ? t : aimed).ToList());
                await CopySpellAdditionalTimesAsync(spell, ctx.Controller);
                break;
            }
            case CopyAllYouControlOnStack:
            {
                var spells = State.Stack.OfType<SpellOnStack>().Where(s => s.Controller == ctx.Controller && !State.GetCard(s.Card).Definition.CantBeCopied).ToList();
                var abilities = State.Stack.OfType<AbilityOnStack>().Where(a => a.Controller == ctx.Controller && !a.Ability.CantBeCopied).ToList();
                foreach (var spell in await OrderForStackAsync(spells, s => State.GetCard(s.Card).Name, ctx))
                {
                    await CopySpellAsync(spell, ctx.Controller);
                    await CopySpellAdditionalTimesAsync(spell, ctx.Controller);
                }
                foreach (var ability in await OrderForStackAsync(abilities, a => $"{State.GetCard(a.Source).Name}: {a.Ability.Text}", ctx))
                    await CopyAbilityAsync(ability, ctx.Controller, ctx.Source.Id);
                break;
            }
            case CopyRememberedAbility:
                // Copied even if it has left the stack, as it last existed there (rule 707.10, 608.2h).
                if (ctx.Trigger?.AbilityObject is { Ability.CantBeCopied: false } remembered)
                    await CopyAbilityAsync(State.Stack.OfType<AbilityOnStack>().FirstOrDefault(a => a.Id == remembered.Id && remembered.Id != 0) ?? remembered, ctx.Controller, ctx.Source.Id);
                break;
            case ChooseNonbasicLandType:
            {
                var types = LandTypes.Except(BasicLandTypes).ToList();
                int pick = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller),
                    new OptionRequest($"{ctx.Source.Name}: choose a nonbasic land type", ctx.Source.Id, types, OptionKind.CreatureType));
                Require(pick >= 0 && pick < types.Count, "Choose one of the nonbasic land types.");
                ctx.Source.ChosenType = types[pick];
                Emit(new ChoiceMade(ctx.Source.Id, types[pick]));
                break;
            }
            default:
                throw new NotSupportedException($"Effect {effect.GetType().Name} is not implemented.");
        }
    }

    // ------------------------------------------------------------------ copies on the stack

    /// <summary>The order several copies made at once go on the stack: their controller's choice, the first one at the bottom (rule 405.3).</summary>
    private async Task<List<T>> OrderForStackAsync<T>(List<T> items, Func<T, string> label, EffectContext ctx)
    {
        var left = items.ToList();
        var ordered = new List<T>();
        while (left.Count > 1 && left.Select(label).Distinct().Count() > 1)
        {
            int next = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                $"{ctx.Source.Name}: choose the next copy to put on the stack (the last one resolves first)", ctx.Source.Id, left.Select(label).ToList(), OptionKind.Other));
            Require(next >= 0 && next < left.Count, "Choose one of the listed objects.");
            ordered.Add(left[next]);
            left.RemoveAt(next);
        }
        ordered.AddRange(left);
        return ordered;
    }

    /// <summary>Puts a copy of an activated or triggered ability on the stack; its controller may choose new targets (rule 707.10).</summary>
    private async Task CopyAbilityAsync(AbilityOnStack original, PlayerId controller, CardId asking)
    {
        var targets = original.Targets;
        if (original.Ability.Targets.Count > 0 && await ControllerOf(controller).ChooseYesNoAsync(ViewFor(controller),
                new YesNoRequest($"Choose new targets for the copy of {original.Ability.Text}?", asking)))
            targets = await ChooseTargetsAsync(controller, original.Ability, original.Source, original.Ability.Text, canCancel: true, exactCount: original.Targets.Count) ?? original.Targets;
        PushStack(original with { Controller = controller, Targets = targets, Id = 0 });
        Emit(new AbilityTriggered(controller, original.Source, $"Copy: {original.Ability.Text}"));
    }

    /// <summary>"When you spend this mana to … activate an ability, copy that ability": one trigger for each such mana spent on it.</summary>
    private void QueueCopyForManaSpent(ManaPaid? paid, AbilityOnStack activated)
    {
        if (paid is null) return;
        foreach (var unit in paid.SpecialSpent.Where(u => u.Rider == ManaRider.CopySpellOrAbility))
            _pendingTriggers.Add(new PendingTrigger(unit.Source, CopyThatAbility, activated.Controller, new TriggerInfo(activated.Source, 0, activated.Controller) { AbilityObject = activated }));
    }

    private static readonly TriggeredAbility CopyThatAbility = new()
    {
        Trigger = TriggerEvent.YouCastSpell,
        Effects = new Effect[] { new CopyRememberedAbility() },
        Text = "Copy that ability. You may choose new targets for the copy.",
    };

    // ------------------------------------------------------------------ "another opponent controls a permanent that spell could target"

    /// <summary>The spell a trigger is about, on the stack or as it last existed there.</summary>
    private SpellOnStack? SpellOfTrigger(TriggerInfo info) =>
        info.Subject is not { } id ? null
        : State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == id && State.GetCard(id).Version == info.SubjectVersion)
          ?? _spellsOnStack.GetValueOrDefault((id, info.SubjectVersion));

    /// <summary>
    /// The nonland permanents the spell could target that opponents of <paramref name="you"/> other than the controller of the single permanent
    /// it targets control.
    /// </summary>
    private List<Card> AnotherOpponentsTargets(SpellOnStack spell, PlayerId you)
    {
        if (spell.Targets.FirstOrDefault(t => !t.Target.IsNone).Target.Card is not { } targeted) return new();
        var target = State.GetCard(targeted);
        var targetsController = target.Zone == Zone.Battlefield ? target.Controller : target.LastKnownInfo?.Controller ?? target.Owner;
        if ((spell.Ability ?? CastingTargets(State.GetCard(spell.Card).Definition)) is not { Targets.Count: > 0 } ability) return new();
        var requirements = ability.Targets.Where((_, i) => i >= spell.Targets.Count || !spell.Targets[i].Target.IsNone).ToList();
        var legal = requirements.SelectMany(r => LegalTargets(r, spell.Controller, spell.Card)).Select(t => t.Card).OfType<CardId>().ToHashSet();
        var others = State.OpponentsOf(you).Where(p => p != targetsController).ToHashSet();
        return State.Battlefield.Select(State.GetCard).Where(c => others.Contains(c.Controller) && !c.Is(CardType.Land) && legal.Contains(c.Id)).ToList();
    }

    // ------------------------------------------------------------------ "play a land and cast a spell from among cards … put there from libraries this turn"

    /// <summary>Set while looking at what could be played without those permissions (a flashback card may be cast either way).</summary>
    private bool _ignoreMilledPermissions;

    /// <summary>Whether this permission's land or spell play is still unused this turn.</summary>
    private bool MilledPlayLeft((CardId Card, int Version) holder, bool land) => !State.MilledPlaysUsed.Contains((holder.Card, holder.Version, State.TurnNumber, land));

    /// <summary>
    /// "During each of your turns, you may play a land and cast a spell from among cards in graveyards that were put there from libraries this
    /// turn": the graveyard permissions it gives the active player right now, for cards in every graveyard.
    /// </summary>
    private void SyncMilledPermissions()
    {
        State.PlayableFromGraveyard.RemoveAll(p => p.MilledHolder is not null);
        State.MilledPlaysUsed.RemoveWhere(u => u.Turn != State.TurnNumber);
        if (_ignoreMilledPermissions) return;
        var player = State.ActivePlayer;
        foreach (var holder in State.PermanentsControlledBy(player).Where(c => c.HasTextAbilities && c.Definition.PlaysMilledCards).ToList())
        {
            var key = (holder.Id, holder.Version);
            bool land = MilledPlayLeft(key, true), spell = MilledPlayLeft(key, false);
            if (!land && !spell) continue;
            foreach (var card in State.Players.SelectMany(p => p.Graveyard).Select(State.GetCard).Where(c => c.FromLibraryToGraveyardTurn == State.TurnNumber))
                if ((land && HasFace(card, isLand: true)) || (spell && HasFace(card, isLand: false)))
                    State.PlayableFromGraveyard.Add(new PlayableFromExile(card.Id, card.Version, player, State.TurnNumber) { MilledHolder = key });
        }
    }

    private static bool HasFace(Card card, bool isLand) =>
        card.PrintedDefinition.Is(CardType.Land) == isLand
        || (card.PrintedDefinition.IsModalDoubleFaced && card.PrintedDefinition.BackFace is { } back && back.Is(CardType.Land) == isLand);

    /// <summary>A permission of that kind covers the face of the card being looked at.</summary>
    private bool MilledPermissionFits(PlayableFromExile permission, Card card) =>
        permission.MilledHolder is not { } holder || MilledPlayLeft(holder, card.Is(CardType.Land));

    public IReadOnlyList<PlayerAction> GetLegalActions(PlayerId playerId)
    {
        SyncMilledPermissions();
        var actions = LegalActionsCore(playerId);
        // A card that can be played some other way too (flashback, another permission) can be played either way.
        if (!State.PlayableFromGraveyard.Any(p => p.MilledHolder is not null && p.Player == playerId)) return actions;
        return actions.Concat(WithoutMilledPermissions(() => LegalActionsCore(playerId))).Distinct().ToList();
    }

    private T WithoutMilledPermissions<T>(Func<T> look)
    {
        _ignoreMilledPermissions = true;
        try { SyncMilledPermissions(); return look(); }
        finally { _ignoreMilledPermissions = false; SyncMilledPermissions(); }
    }

    /// <summary>Performs an action, using up the once-a-turn permission it goes through, if any.</summary>
    /// <returns>False if the action was cancelled and nothing happened.</returns>
    private async Task<bool> PerformAsync(PlayerId playerId, PlayerAction action)
    {
        SyncMilledPermissions();
        CardId? played = action switch { PlayLand land => land.Card, CastSpell cast => cast.Card, _ => null };
        bool isLand = action is PlayLand;
        if (played is not { } id || State.PlayableFromGraveyard.FirstOrDefault(p => p.Card == id && p.Version == State.GetCard(id).Version && p.Player == playerId
                && p.MilledHolder is { } h && MilledPlayLeft(h, isLand)) is not { MilledHolder: { } holder })
        {
            // Only some other way: a card whose other face this permission covers isn't cast through it.
            _ignoreMilledPermissions = played is not null;
            try { SyncMilledPermissions(); return await PerformCoreAsync(playerId, action); }
            finally { _ignoreMilledPermissions = false; }
        }
        bool through = LegalActionsCore(playerId).Contains(action);
        if (through && WithoutMilledPermissions(() => LegalActionsCore(playerId).Contains(action)))
            through = await ControllerOf(playerId).ChooseYesNoAsync(ViewFor(playerId), new YesNoRequest(
                $"{(isLand ? "Play" : "Cast")} {State.GetCard(id).Name} with {State.GetCard(holder.Card).Name}'s permission (one {(isLand ? "land" : "spell")} each turn)?", id));
        _ignoreMilledPermissions = !through;
        try
        {
            SyncMilledPermissions();
            if (!await PerformCoreAsync(playerId, action)) return false;
            if (through) State.MilledPlaysUsed.Add((holder.Card, holder.Version, State.TurnNumber, isLand));
            return true;
        }
        finally { _ignoreMilledPermissions = false; }
    }
}
