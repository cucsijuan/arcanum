// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.Rules;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>Effects and rules first needed by a block of guild cards (see "Guilds" in docs/card-scripts.md).</summary>
public sealed partial class Game
{
    /// <summary>"Target … with power X or less": what can be chosen depends on the X announced.</summary>
    private static bool BoundedByX(TargetSpec target) => target.Filter?.MaxPowerFrom?.Kind == QuantityKind.X;

    /// <summary>The greatest X an ability's cost allows when X is the counters removed from its source or the permanents sacrificed.</summary>
    private int? MostXFromCost(ActivatedAbility ability, PlayerId player, Card source) =>
        ability.Cost.RemoveSelfCountersX ? source.CounterCount(ability.Cost.RemoveCounterKind)
        : ability.Cost.SacrificeX && ability.Cost.Extra?.Sacrifice is { } sacrificed ? SacrificeCandidates(player, sacrificed, source.Id).Count
        : null;

    /// <summary>The smallest X from <paramref name="least"/> on with which "power X or less" has a legal target: a smaller one can't be announced (rule 601.2c).</summary>
    private int LeastXWithTargets(int least, int most, Func<bool> hasTargets)
    {
        int before = _announcedX;
        try
        {
            for (_announcedX = least; _announcedX < most; _announcedX++) if (hasTargets()) return _announcedX;
            return most;
        }
        finally { _announcedX = before; }
    }

    private async Task ApplyGuildsAsync(GuildsEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case RevealTopMayPut put:
                foreach (var player in InTurnOrder(put.Who, ctx)) await RevealTopMayPutAsync(player, put, ctx);
                break;
            case EnteredFightEachOther:
            {
                var fighters = ctx.Results.Entered.Distinct().Select(State.GetCard).Where(c => c.Zone == Zone.Battlefield && c.IsCreature).ToList();
                if (fighters.Count == 2) await FightAsync(fighters[0], fighters[1], ctx);
                break;
            }
            case ExiledWithThisToHand back:
            {
                var link = (ctx.Source.Id, LinkedVersion(ctx.Source));
                var exiled = State.Cards.Values.Where(c => c.Zone == Zone.Exile && (c.ExiledWith == link || ctx.Source.Delved.Contains((c.Id, c.Version))) // the cards exiled to delve it too
                    && Matches(back.Filter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller)).ToList();
                if (exiled.Count == 0) break;
                // Once a player may look at the cards, they may go on doing so to choose one (rule 406.3).
                bool seen = exiled.All(c => ViewBuilder.SeenBy(State, c, ctx.Controller) || !c.FaceDown);
                if (back.UpTo is { } upTo)
                {
                    int most = Math.Min(exiled.Count, Math.Max(0, Eval(upTo, ctx)));
                    if (most == 0) break;
                    var picks = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: return up to {most} to their owners' hands", ctx.Source.Id,
                        exiled.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: seen)).ToList(), 0, most, CardChoicePurpose.ToHand));
                    Require(picks.Count <= most && picks.Distinct().Count() == picks.Count && picks.All(id => exiled.Any(c => c.Id == id)), $"Choose up to {most} of the exiled cards.");
                    BeginSimultaneous();
                    foreach (var id in picks) await MoveCardAsync(id, Zone.Hand);
                    EndSimultaneous();
                    break;
                }
                var pick = exiled.Count == 1 ? new[] { exiled[0].Id } : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    $"{ctx.Source.Name}: choose an exiled card to return to its owner's hand", ctx.Source.Id,
                    exiled.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: seen)).ToList(), 1, 1, CardChoicePurpose.ToHand));
                Require(pick.Count == 1 && exiled.Any(c => c.Id == pick[0]), "Choose one of the exiled cards.");
                await MoveCardAsync(pick[0], Zone.Hand);
                break;
            }
            case YourCreaturesEnterWithCountersThisTurn enter:
                State.CreaturesEnterWithCountersThisTurn.Add((ctx.Controller, Math.Max(0, Eval(enter.Count, ctx)), State.TurnNumber));
                break;
            case ForEachTarget each:
                for (int i = 0; ctx.TargetOffset + i < ctx.Targets.Count; i++)
                    if (ctx.TargetAt(i) is not null) await ApplyAllAsync(each.Effects, ctx with { TargetOffset = ctx.TargetOffset + i });
                break;
            case RevealTopLoseLifeToHand reveal:
            {
                var shown = new List<(PlayerId Player, CardId Card)>();
                foreach (var player in InTurnOrder(reveal.Who, ctx))
                    if (State.GetPlayer(player).Library is { Count: > 0 } library)
                    {
                        shown.Add((player, library[0]));
                        Emit(new CardsRevealed(player, new[] { library[0] }));
                    }
                foreach (var (player, card) in shown)
                    if (ManaValueOf(State.GetCard(card)) is > 0 and var loss) ChangeLife(player, -loss);
                BeginSimultaneous();
                foreach (var (_, card) in shown)
                    if (State.GetCard(card).Zone == Zone.Library) await MoveCardAsync(card, Zone.Hand);
                EndSimultaneous();
                break;
            }
            case ShuffleSelfAndTargetsIntoLibraries:
            {
                var moving = new List<Card>();
                if (ctx.Source.Zone != Zone.Library && IsSourceObject(ctx)) moving.Add(ctx.Source);
                for (int i = 0; ctx.TargetOffset + i < ctx.Targets.Count; i++)
                    if (ctx.TargetAt(i)?.Card is { } aimed && moving.All(c => c.Id != aimed)) moving.Add(State.GetCard(aimed));
                var owners = moving.Select(c => c.Owner).Distinct().ToList();
                BeginSimultaneous();
                foreach (var card in moving) await MoveCardAsync(card.Id, Zone.Library);
                EndSimultaneous();
                foreach (var owner in State.ApnapOrder().Where(owners.Contains).ToList()) Shuffle(State.GetPlayer(owner));
                break;
            }
            case SearchRevealRandomToHand search:
                await SearchRevealRandomToHandAsync(search, ctx);
                break;
            case SacrificeOneOfEach each:
            {
                // Everyone chooses in turn order, then all the chosen permanents are sacrificed at the same time.
                var doomed = new List<CardId>();
                foreach (var player in InTurnOrder(each.Who, ctx)) doomed.AddRange(await ChooseOneOfEachAsync(player, each.Each, ctx.Source));
                BeginSimultaneous();
                foreach (var id in doomed)
                {
                    await SacrificePermanentAsync(id);
                    ctx.Results.Sacrificed.Add(id);
                }
                EndSimultaneous();
                break;
            }
            case ExileForSharedTypeCastFree:
                await ExileForSharedTypeCastFreeAsync(ctx);
                break;
            case EvolveSource:
            {
                var self = ctx.Source;
                int before = self.CounterCount(CounterKind.PlusOnePlusOne);
                await ApplyAllAsync(new Effect[] { new AddCounters(1, Subject.Self) }, ctx);
                // It "evolved" when its evolve ability put one or more counters on it (rule 702.100b).
                if (SourceOnBattlefield(ctx) && self.CounterCount(CounterKind.PlusOnePlusOne) > before) Queue(self.Id, TriggerEvent.ThisEvolves, self.Controller);
                break;
            }
            case ChangeColorOrLandTypeText change:
                foreach (var card in CardsFor(change.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList()) await ChangeColorOrLandTypeTextAsync(card, ctx);
                break;
            case CantAttackThisCombat cantAttack:
                foreach (var card in CardsFor(cantAttack.What, ctx).Where(c => c.Zone == Zone.Battlefield)) State.CreaturesCantAttackThisCombat.Add((card.Id, card.Version, State.CombatSerial));
                break;
            case BlocksThisCombat blocks:
                foreach (var card in CardsFor(blocks.What, ctx).Where(c => c.Zone == Zone.Battlefield)) State.BlocksThisCombat.Add((card.Id, card.Version, State.CombatSerial));
                break;
            default:
                throw new NotSupportedException($"Effect {effect.GetType().Name} is not implemented.");
        }
    }

    private async Task RevealTopMayPutAsync(PlayerId who, RevealTopMayPut put, EffectContext ctx)
    {
        var top = State.GetPlayer(who).Library.Take(Math.Max(0, Eval(put.Count, ctx))).ToList();
        if (top.Count == 0) return;
        Emit(new CardsRevealed(who, top));
        var options = top.Where(id => Matches(put.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), who, ctx.Source, ctx.Controller)).ToList();
        IReadOnlyList<CardId> pick = Array.Empty<CardId>();
        if (options.Count > 0)
        {
            pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"{ctx.Source.Name}: you may put one of these onto the battlefield", ctx.Source.Id,
                options.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
            Require(pick.Count <= 1 && pick.All(options.Contains), "Choose one of the revealed cards.");
        }
        foreach (var id in pick)
        {
            await MoveCardAsync(id, Zone.Battlefield, controller: who);
            if (State.GetCard(id).Zone == Zone.Battlefield) ctx.Results.Entered.Add(id);
        }
        BeginSimultaneous();
        foreach (var id in top.Where(id => State.GetCard(id).Zone == Zone.Library).ToList()) await MoveCardAsync(id, Zone.Graveyard);
        EndSimultaneous();
    }

    private async Task SearchRevealRandomToHandAsync(SearchRevealRandomToHand search, EffectContext ctx)
    {
        var who = ctx.Controller;
        var player = State.GetPlayer(who);
        if (await BeginSearchAsync(who, player, ctx.Source.Id))
        {
            var options = SearchedCards(player).Where(id => Matches(search.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), who, ctx.Source, who)).ToList();
            if (options.Count > 0)
            {
                // The cards have a stated quality, so fewer may be found (rule 701.23b).
                int most = Math.Min(search.Count, options.Count);
                var found = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                    $"Search your library: choose up to {search.Count} cards to reveal; with {search.Count} different names, one of them at random goes to your hand", ctx.Source.Id,
                    options.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), 0, most, CardChoicePurpose.ToHand));
                Require(found.Count <= most && found.Distinct().Count() == found.Count && found.All(options.Contains), "Choose among the matching cards.");
                if (found.Count > 0) Emit(new CardsRevealed(who, found.ToList()));
                if (found.Count == search.Count && found.Select(id => State.GetCard(id).Name).Distinct().Count() == search.Count)
                    await MoveCardAsync(found[Rng.Next(found.Count)], Zone.Hand);
            }
        }
        Shuffle(player);
    }

    /// <summary>
    /// The permanents a player sacrifices for "an artifact, a creature, …": one for each filter in order, never one that would leave fewer of
    /// the other kinds than could be sacrificed (a permanent counts for one kind only).
    /// </summary>
    private async Task<IReadOnlyList<CardId>> ChooseOneOfEachAsync(PlayerId who, IReadOnlyList<ObjectFilter> kinds, Card source)
    {
        var candidates = kinds.Select(f => State.PermanentsControlledBy(who)
            .Where(c => Matches(f with { Controller = ControllerFilter.Any }, c, who, source, who) && CanBeSacrificedBy(c, who)).Select(c => c.Id).ToList()).ToList();
        var chosen = new List<CardId>();
        // How many kinds from this one on can still get a permanent of their own.
        int Most(int from, IReadOnlyCollection<CardId> taken)
        {
            var takenBy = new Dictionary<CardId, int>();
            bool Assign(int kind, HashSet<CardId> seen)
            {
                foreach (var id in candidates[kind].Where(id => !taken.Contains(id)))
                {
                    if (!seen.Add(id)) continue;
                    if (takenBy.TryGetValue(id, out int other) && !Assign(other, seen)) continue;
                    takenBy[id] = kind;
                    return true;
                }
                return false;
            }
            return Enumerable.Range(from, kinds.Count - from).Count(k => Assign(k, new HashSet<CardId>()));
        }
        for (int kind = 0; kind < kinds.Count; kind++)
        {
            int most = Most(kind, chosen);
            var options = candidates[kind].Where(id => !chosen.Contains(id) && 1 + Most(kind + 1, chosen.Append(id).ToList()) == most).ToList();
            if (options.Count == 0) continue;
            if (options.Count == 1) { chosen.Add(options[0]); continue; }
            var noun = SacrificeNoun(kinds[kind], 1);
            var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Sacrifice {noun}", source.Id,
                options.Select(id => ViewBuilder.Card(State, id, who)).ToList(), 1, 1, CardChoicePurpose.Sacrifice));
            Require(pick.Count == 1 && options.Contains(pick[0]), "Sacrifice one of the listed permanents.");
            chosen.Add(pick[0]);
        }
        return chosen;
    }

    private async Task ExileForSharedTypeCastFreeAsync(EffectContext ctx)
    {
        if (ctx.Trigger is not { Subject: { } spellId, Player: { } caster } about) return;
        var spell = State.GetCard(spellId);
        bool there = spell.Zone == Zone.Stack && spell.Version == about.SubjectVersion;
        // Its card types, as it last was on the stack if it left it (another such permanent exiled it).
        var types = there ? spell.Types : spell.LastKnownInfo is { } last && last.Version == about.SubjectVersion ? last.Types : spell.Definition.Types;
        var link = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
        if (there)
        {
            State.Stack.RemoveAll(s => s is SpellOnStack onStack && onStack.Card == spellId);
            await MoveCardAsync(spellId, Zone.Exile);
            if (spell.Zone == Zone.Exile) spell.ExiledWith = link;
        }
        var player = State.GetPlayer(caster);
        CardId? hit = null;
        while (hit is null && player.Library.Count > 0)
        {
            var top = State.GetCard(player.Library[0]);
            await MoveCardAsync(top.Id, Zone.Exile);
            if (top.Zone != Zone.Exile) continue;
            top.ExiledWith = link;
            if ((top.Types & types) != 0) hit = top.Id;
        }
        if (hit is { } found && CastableFreeNow(State.GetCard(found), caster)
            && await ControllerOf(caster).ChooseYesNoAsync(ViewFor(caster), new YesNoRequest($"Cast {State.GetCard(found).Name} without paying its mana cost?", found)))
            await CastNowWithoutPayingAsync(player, found);
        var rest = State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith == link).Select(c => c.Id).ToList();
        Rng.Shuffle(rest);
        BeginSimultaneous();
        foreach (var id in rest) await MoveCardAsync(id, Zone.Library, toBottom: true);
        EndSimultaneous();
        PlacedInUnseenOrder(rest, null);
    }

    /// <summary>One color word or basic land type in the card's text is replaced with another until end of turn (rule 612).</summary>
    private async Task ChangeColorOrLandTypeTextAsync(Card card, EffectContext ctx)
    {
        var groups = new[] { ColorNames, new[] { "Plains", "Island", "Swamp", "Mountain", "Forest" } };
        // Any word may be chosen; one its text doesn't mention changes nothing, so those mentioned are offered.
        var words = groups.SelectMany(g => g.Where(w => TextChange.Mentions(card.Definition, w, g.First(o => o != w)))).ToList();
        if (words.Count == 0) return;
        int from = words.Count == 1 ? 0 : await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
            $"{ctx.Source.Name}: choose the word to replace in the text of {card.Name}", ctx.Source.Id, words, OptionKind.Other));
        Require(from >= 0 && from < words.Count, "Choose one of the words.");
        var others = groups.First(g => g.Contains(words[from])).Where(w => w != words[from]).ToList();
        int to = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
            $"{ctx.Source.Name}: choose the word that replaces {words[from]}", ctx.Source.Id, others, OptionKind.Other));
        Require(to >= 0 && to < others.Count, "Choose one of the words.");
        card.TextChanges.Add(new TextReplacement(words[from], others[to], UntilEndOfTurn: true));
        Emit(new ChoiceMade(ctx.Source.Id, $"{words[from]} → {others[to]}"));
        RecomputeContinuousEffects();
    }

    /// <summary>"Whenever an ability of equipped creature is activated, if it isn't a mana ability": whoever activated it, while it is still equipped.</summary>
    private void QueueEquippedAbilityActivated(Card source, PlayerId activator, int stackId)
    {
        if (source.Zone != Zone.Battlefield) return;
        foreach (var equipment in State.Battlefield.Select(State.GetCard).Where(c => c.AttachedTo == source.Id).ToList())
            Queue(equipment.Id, TriggerEvent.EquippedAbilityActivated, equipment.Controller, new TriggerInfo(source.Id, source.Version, activator, stackId));
    }

    /// <summary>"Whenever an instant or sorcery spell you control deals damage": once for the damage it deals at one time.</summary>
    private void QueueYourSpellDealsDamage(Card spell, int amount)
    {
        if (spell.Zone != Zone.Stack) return;
        foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller == spell.Controller).ToList())
            foreach (var ability in abilities.Where(a => a.Trigger == TriggerEvent.YourSpellDealsDamage).ToList())
                if (Matches((ability.Filter ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any }, spell, spell.Controller, observer, observer.Controller))
                    AddPending(observer.Id, ability, observer.Controller, new TriggerInfo(spell.Id, spell.Version, spell.Controller, amount));
    }

    /// <summary>"Whenever a creature deals combat damage to [this]": about that creature, for the permanent's own ability and one an effect gave "until your next turn".</summary>
    private void QueueCombatDamageToThis(Card damaged, Card creature, int amount)
    {
        if (!creature.IsCreature && !WasCreature(creature)) return;
        var info = new TriggerInfo(creature.Id, creature.Version, creature.Controller, amount);
        Queue(damaged.Id, TriggerEvent.CreatureDealsCombatDamageToThis, damaged.Controller, info);
        foreach (var later in State.UntilYourNextTurnTriggers.Where(d => d.Ability.Trigger == TriggerEvent.CreatureDealsCombatDamageToThis && d.Source == damaged.Id
                     && d.Ability.OnlyForVersion == damaged.Version).ToList())
            AddPending(later.Source, later.Ability, later.Controller, info);
    }

    /// <summary>The spells on the stack a player may exile for "exile an instant or sorcery spell you control" (not the one being paid for).</summary>
    private List<CardId> ExilableSpells(PlayerId player, ObjectFilter filter, CardId source) =>
        State.Stack.OfType<SpellOnStack>().Where(s => s.Controller == player && s.Card != source
            && Matches(filter with { Controller = ControllerFilter.Any }, State.GetCard(s.Card), player, State.GetCard(source), player)).Select(s => s.Card).ToList();

    /// <summary>The cards in hand that could be discarded with this one for "discard two cards with the same name", it included.</summary>
    private List<CardId> SameNameInHand(PlayerId player, ExtraCost extra, CardId source, CardId with) =>
        State.GetPlayer(player).Hand.Where(id => id != source && DiscardableFor(extra, id, player, source) && HasName(State.GetCard(id), State.GetCard(with).Name)).ToList();

    /// <summary>"Each creature card in your graveyard has scavenge. The scavenge cost is equal to its mana cost" (rule 702.97a; an X in it is 0).</summary>
    private void GrantScavenge(Player player)
    {
        foreach (var granter in State.PermanentsControlledBy(player.Id).Where(c => c.HasTextAbilities && c.Definition.GraveyardCardsHaveScavenge is not null).ToList())
            foreach (var card in player.Graveyard.Select(State.GetCard)
                         .Where(c => Matches(granter.Definition.GraveyardCardsHaveScavenge! with { Controller = ControllerFilter.Any }, c, player.Id, granter, player.Id)).ToList())
            {
                if (card.Definition.NoManaCost) continue; // an unpayable cost (rule 118.6)
                var printed = card.Definition.ManaCost;
                var cost = printed.WithoutX();
                card.GrantedAbilities.Add(new ActivatedAbility
                {
                    Cost = new AbilityCost(cost, false, true) { FromGraveyard = true },
                    SorcerySpeed = true,
                    Targets = new[] { new TargetSpec(TargetKind.Creature, ControllerFilter.Any) },
                    Effects = new Effect[] { new AddCounters(new Quantity(0, QuantityKind.SourceCardPower), Subject.TargetAt(0)) },
                    GrantedBy = granter.Id,
                    Text = $"Scavenge {cost}",
                });
            }
    }
}
