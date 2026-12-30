// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>
/// Keywords, keyword actions and rules first needed by the heroes set's commander decks (see "Heroes commander decks" in
/// docs/card-scripts.md).
/// </summary>
public sealed partial class Game
{
    /// <summary>
    /// Evolve (rule 702.100a): "Whenever a creature you control enters, if that creature's power is greater than this creature's
    /// power and/or that creature's toughness is greater than this creature's toughness, put a +1/+1 counter on this creature."
    /// </summary>
    private static readonly TriggeredAbility EvolveTrigger = new()
    {
        Trigger = TriggerEvent.CreatureEnters,
        Condition = new Evolves(),
        Effects = new Effect[] { new EvolveSource() },
        Text = "Evolve: put a +1/+1 counter on this creature.",
    };

    /// <summary>Evolve triggers of the creatures already under the entering creature's controller's control (and those entering with it).</summary>
    private void QueueEvolve(Card entering)
    {
        foreach (var evolver in State.PermanentsControlledBy(entering.Controller).Where(c => c.Id != entering.Id && c.IsCreature && c.Has(Keyword.Evolve)).ToList())
            AddPending(evolver.Id, EvolveTrigger, evolver.Controller, new TriggerInfo(entering.Id, entering.Version, entering.Controller));
    }

    /// <summary>Soulbond (rule 702.95a): "When this creature enters, if you control both this creature and another creature and both are unpaired, you may pair this creature with another unpaired creature you control …".</summary>
    private static readonly TriggeredAbility SoulbondSelfTrigger = new()
    {
        Trigger = TriggerEvent.EntersBattlefield,
        Condition = new SoulbondCanPair(),
        Effects = new Effect[] { new SoulbondPair(ThisEntered: true) },
        Text = "Soulbond: you may pair this creature with another unpaired creature you control.",
    };

    /// <summary>Soulbond (rule 702.95a): "Whenever another creature enters under your control, if you control both it and this creature and both are unpaired, you may pair that creature with this creature …".</summary>
    private static readonly TriggeredAbility SoulbondOtherTrigger = new()
    {
        Trigger = TriggerEvent.CreatureEnters,
        Condition = new SoulbondCanPair(),
        Effects = new Effect[] { new SoulbondPair(ThisEntered: false) },
        Text = "Soulbond: you may pair that creature with this creature.",
    };

    /// <summary>Haunt (rule 702.55a): "When this creature dies [this spell card is put into a graveyard after resolving], exile it haunting target creature."</summary>
    private static readonly TriggeredAbility HauntTrigger = new()
    {
        Trigger = TriggerEvent.PutIntoGraveyard,
        Targets = new[] { new TargetSpec(TargetKind.Creature, ControllerFilter.Any, new ObjectFilter(CardType.Creature, Controller: ControllerFilter.Any)) },
        Effects = new Effect[] { new ExileHaunting(Subject.TargetAt(0)) },
        Text = "Haunt: exile it haunting target creature.",
    };

    /// <summary>The haunt trigger of a card just put into its graveyard (a creature that died with haunt, or a resolved haunt spell).</summary>
    private void QueueHaunt(Card card, PlayerId controller) =>
        _pendingTriggers.Add(new PendingTrigger(card.Id, HauntTrigger, controller) { SourceVersion = card.Version });

    /// <summary>"When the creature it haunts dies": the abilities of the exiled cards haunting the creature that died (their owners control them).</summary>
    private void QueueHauntedDies(CardId died, int version)
    {
        foreach (var haunter in State.Players.SelectMany(p => p.Exile).Select(State.GetCard).Where(c => c.Haunting is { } h && h.Card == died && h.Version == version).ToList())
            foreach (var ability in haunter.Abilities.OfType<TriggeredAbility>().Where(a => a.Trigger == TriggerEvent.HauntedCreatureDies))
                _pendingTriggers.Add(new PendingTrigger(haunter.Id, ability, haunter.Owner) { SourceVersion = haunter.Version });
    }

    /// <summary>Soulbond triggers for a creature entering: its own, and those of the unpaired soulbond creatures its controller already controls.</summary>
    private void QueueSoulbond(Card entering)
    {
        if (entering.Has(Keyword.Soulbond)) AddPending(entering.Id, SoulbondSelfTrigger, entering.Controller);
        foreach (var bonder in State.PermanentsControlledBy(entering.Controller).Where(c => c.Id != entering.Id && c.IsCreature && c.Has(Keyword.Soulbond)).ToList())
            AddPending(bonder.Id, SoulbondOtherTrigger, bonder.Controller, new TriggerInfo(entering.Id, entering.Version, entering.Controller));
    }

    /// <summary>Whether a creature is paired with a creature that's still its partner (702.95e is applied by <see cref="UnpairBroken"/>).</summary>
    private bool Unpaired(Card c) => c.PairedWith is null;

    /// <summary>
    /// The creatures the soulbond ability's source may pair with now: for its own entering, the other unpaired creatures you control; for
    /// another creature entering, that creature. None unless the source is an unpaired creature on the battlefield you control.
    /// </summary>
    private List<Card> SoulbondPartners(EffectContext ctx)
    {
        var source = ctx.Source;
        if (source.Zone != Zone.Battlefield || source.Version != (ctx.SourceVersion ?? source.Version) || !source.IsCreature
            || source.Controller != ctx.Controller || !Unpaired(source)) return new List<Card>();
        if (ctx.Trigger?.Subject is { } id)
        {
            var other = State.GetCard(id);
            return other.Zone == Zone.Battlefield && other.Version == ctx.Trigger.SubjectVersion && other.IsCreature && other.Controller == ctx.Controller && Unpaired(other)
                ? new List<Card> { other } : new List<Card>();
        }
        return State.PermanentsControlledBy(ctx.Controller).Where(c => c.Id != source.Id && c.IsCreature && Unpaired(c)).ToList();
    }

    private async Task SoulbondPairAsync(SoulbondPair pair, EffectContext ctx)
    {
        var partners = SoulbondPartners(ctx);
        if (partners.Count == 0) return;
        Card? chosen;
        if (pair.ThisEntered)
        {
            var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                $"{ctx.Source.Name}: you may pair it with another unpaired creature you control", ctx.Source.Id,
                partners.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 0, 1, CardChoicePurpose.Keep));
            Require(pick.Count <= 1 && pick.All(id => partners.Any(c => c.Id == id)), "Choose one of the listed creatures.");
            chosen = pick.Count == 1 ? State.GetCard(pick[0]) : null;
        }
        else
        {
            var other = partners[0];
            chosen = await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Pair {other.Name} with {ctx.Source.Name}?", ctx.Source.Id)) ? other : null;
        }
        if (chosen is null) return;
        ctx.Source.PairedWith = (chosen.Id, chosen.Version, ctx.Controller);
        chosen.PairedWith = (ctx.Source.Id, ctx.Source.Version, ctx.Controller);
        Emit(new ChoiceMade(ctx.Source.Id, $"{ctx.Source.Name} is paired with {chosen.Name}") { Sentence = true });
    }

    /// <summary>
    /// Soulbond (702.95e): a paired creature becomes unpaired when it or its partner leaves the battlefield, stops being a creature, or comes
    /// under another player's control. Whether any pair broke.
    /// </summary>
    private bool UnpairBroken()
    {
        bool any = false;
        foreach (var card in State.Cards.Values)
        {
            if (card.PairedWith is not { } pair) continue;
            var partner = State.GetCard(pair.Card);
            bool holds = card.Zone == Zone.Battlefield && card.IsCreature && card.Controller == pair.Controller
                && partner.Zone == Zone.Battlefield && partner.Version == pair.Version && partner.IsCreature && partner.Controller == pair.Controller
                && partner.PairedWith is { } back && back.Card == card.Id && back.Version == card.Version;
            if (holds) continue;
            card.PairedWith = null;
            if (partner.PairedWith is { } theirs && theirs.Card == card.Id) partner.PairedWith = null;
            any = true;
        }
        return any;
    }

    private bool EvolvesHolds(EffectContext ctx)
    {
        if (ctx.Trigger is not { Subject: { } id } about) return false;
        var entered = State.GetCard(id);
        int version = ctx.SourceVersion ?? ctx.Source.Version;
        return TriggeredPowerOf(entered, about.SubjectVersion) > TriggeredPowerOf(ctx.Source, version)
            || TriggeredToughnessOf(entered, about.SubjectVersion) > TriggeredToughnessOf(ctx.Source, version);
    }

    /// <summary>Improvise (702.126): printed on the spell, or given to it by a permanent its caster controls ("nonartifact spells you cast have improvise").</summary>
    private bool HasImprovise(Card card, PlayerId caster) =>
        card.Definition.Improvise
        || State.NextSpellImprovise.Any(g => g.Player == caster && g.Turn == State.TurnNumber && Matches(g.Spells with { Controller = ControllerFilter.Any }, card, caster, card, caster))
        || State.PermanentsControlledBy(caster).Any(p => p.HasTextAbilities && p.Abilities.OfType<SpellsHaveImprovise>().Any(g =>
            Matches(g.Spells with { Controller = ControllerFilter.Any }, card, caster, p, caster)));

    /// <summary>"At the beginning of the end step, sacrifice this creature." (granted to a creature cast with a free-cast effect).</summary>
    private static readonly TriggeredAbility SacrificeThisCreatureAtEndStep = new()
    {
        Trigger = TriggerEvent.EachEndStep,
        Effects = new Effect[] { new SacrificeIt(Subject.Self) },
        Text = "At the beginning of the end step, sacrifice this creature.",
    };

    private async Task ApplyHeroesCommanderAsync(HeroesCommanderEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case SoulbondPair pair:
                await SoulbondPairAsync(pair, ctx);
                break;
            case ExileHaunting haunt:
            {
                // Only the card that went to the graveyard as the ability triggered (a new object otherwise, rule 400.7).
                if (ctx.Source.Zone != Zone.Graveyard || ctx.SourceVersion is not { } dead || dead != ctx.Source.Version) break;
                var haunted = CardsFor(haunt.Target, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield && c.IsCreature);
                if (haunted is null) break;
                await MoveCardAsync(ctx.Source.Id, Zone.Exile);
                if (ctx.Source.Zone != Zone.Exile) break;
                ctx.Source.Haunting = (haunted.Id, haunted.Version);
                Emit(new ChoiceMade(ctx.Source.Id, $"{ctx.Source.Name} haunts {haunted.Name}") { Sentence = true });
                break;
            }
            case Adapt adapt:
                foreach (var card in CardsFor(adapt.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    if (State.AdaptsAsWithoutCounters.Remove((card.Id, card.Version, State.TurnNumber)) || card.CounterCount(CounterKind.PlusOnePlusOne) == 0) PutCounters(card, CounterKind.PlusOnePlusOne, Eval(adapt.Count, ctx), ctx.Controller);
                break;
            case Bolster bolster:
            {
                // 701.39a-b: the count is known first; then the controller chooses among their creatures tied for the least toughness.
                int bolsterN = Eval(bolster.Count, ctx);
                var who = ctx.Controller;
                var creatures = State.PermanentsControlledBy(who).Where(c => c.IsCreature).ToList();
                if (creatures.Count == 0) break;
                int least = creatures.Min(c => c.Toughness);
                var tied = creatures.Where(c => c.Toughness == least).ToList();
                var chosen = tied[0];
                if (tied.Count > 1)
                {
                    var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                        $"Bolster {bolsterN}: choose a creature with the least toughness among creatures you control", ctx.Source.Id,
                        tied.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 1, 1, CardChoicePurpose.Keep));
                    Require(pick.Count == 1 && tied.Any(c => c.Id == pick[0]), "Choose one of the listed creatures.");
                    chosen = tied.First(c => c.Id == pick[0]);
                }
                Emit(new ChoiceMade(chosen.Id, $"{ctx.Source.Name}: bolster {bolsterN} on {chosen.Name}") { Sentence = true });
                if (bolsterN > 0) PutCounters(chosen, CounterKind.PlusOnePlusOne, bolsterN, who);
                break;
            }
            case Monstrosity monstrosity:
                foreach (var card in CardsFor(monstrosity.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                {
                    if (card.Monstrous) continue;
                    int monstrousX = Eval(monstrosity.Count, ctx);
                    PutCounters(card, CounterKind.PlusOnePlusOne, monstrousX, ctx.Controller);
                    card.Monstrous = true;
                    Emit(new ChoiceMade(card.Id, "became monstrous"));
                    // "When it becomes monstrous, … X …": X is the monstrosity's X (rule 701.37c), as the trigger amount.
                    Queue(card.Id, TriggerEvent.BecomesMonstrous, card.Controller, new TriggerInfo(card.Id, card.Version, card.Controller, monstrousX));
                }
                break;
            case Explore explore:
                foreach (var (card, controller) in StillActing(explore.What, ctx))
                    await ExploreAsync(card, controller, ctx);
                break;
            case Connive connive:
            {
                // 701.50e: in turn order, each player has the permanents they control connive one at a time, in the order they choose.
                var conniving = StillActing(connive.What, ctx);
                int conniveN = connive.Count is { } cn ? Math.Max(0, Eval(cn, ctx)) : 1;
                foreach (var player in State.ApnapOrder())
                {
                    var theirs = conniving.Where(x => x.Controller == player).Select(x => x.Card).ToList();
                    while (theirs.Count > 0)
                    {
                        var next = theirs[0];
                        if (theirs.Count > 1)
                        {
                            var picked = await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest(
                                $"{ctx.Source.Name}: choose the next creature to connive", ctx.Source.Id,
                                theirs.Select(c => ViewBuilder.Card(State, c.Id, player)).ToList(), 1, 1, CardChoicePurpose.Order));
                            Require(picked.Count == 1 && theirs.Any(c => c.Id == picked[0]), "Choose one of the listed creatures.");
                            next = theirs.First(c => c.Id == picked[0]);
                        }
                        theirs.Remove(next);
                        await ConniveAsync(next, player, ctx, conniveN);
                    }
                }
                break;
            }
            case SacrificeAllBut sab:
            {
                var doomed = new List<Card>();
                var kept = new List<Card>();
                foreach (var player in State.ApnapOrder().Where(PlayersFor(sab.Who, ctx).ToList().Contains).ToList())
                {
                    var theirs = State.PermanentsControlledBy(player)
                        .Where(c => Matches(sab.Filter with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                    if (theirs.Count == 0) continue;
                    int most = Math.Min(sab.Keep, theirs.Count);
                    int least = sab.Exactly ? most : 0;
                    var keep = most == 0 ? Array.Empty<CardId>() : await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest(
                        sab.Exactly ? $"{ctx.Source.Name}: choose {most} to keep; you sacrifice the rest" : $"{ctx.Source.Name}: choose up to {sab.Keep} to keep; you sacrifice the rest", ctx.Source.Id,
                        theirs.Select(c => ViewBuilder.Card(State, c.Id, player)).ToList(), least, most, CardChoicePurpose.Keep));
                    Require(keep.Count >= least && keep.Count <= most && keep.Distinct().Count() == keep.Count && keep.All(id => theirs.Any(c => c.Id == id)), "Choose permanents you control.");
                    doomed.AddRange(theirs.Where(c => !keep.Contains(c.Id)));
                    kept.AddRange(theirs.Where(c => keep.Contains(c.Id)));
                }
                if (sab.PutCounter is { } keptCounter)
                {
                    long stamp = NewTimestamp();
                    foreach (var card in kept.Where(c => c.Zone == Zone.Battlefield))
                    {
                        PutCounters(card, keptCounter, 1, ctx.Controller);
                        if (sab.KeptCantAttackYouWhileCounter)
                            State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, Array.Empty<Keyword>())
                                { CantAttackPlayerAndPlaneswalkers = ctx.Controller, WhileCounter = keptCounter, Timestamp = stamp });
                    }
                    RecomputeContinuousEffects();
                }
                BeginSimultaneous();
                foreach (var card in doomed.Where(c => c.Zone == Zone.Battlefield))
                {
                    ctx.Results.Sacrificed.Add(card.Id);
                    await SacrificePermanentAsync(card.Id);
                }
                EndSimultaneous();
                break;
            }
            case OpponentSplitsExiled:
            {
                var exiled = ctx.Results.ExiledForCost.Select(State.GetCard).Where(c => c.Zone == Zone.Exile).ToList();
                if (exiled.Count == 0) break;
                var opponent = await ChooseOpponentAsync(ctx.Controller, ctx.Source, $"{ctx.Source.Name}: choose an opponent to choose one of the exiled cards");
                if (opponent is not { } chooser) break;
                var picked = await ControllerOf(chooser).ChooseCardsAsync(ViewFor(chooser), new CardChoiceRequest(
                    $"{ctx.Source.Name}: choose the card that goes to the bottom of {State.GetPlayer(ctx.Controller).Name}'s library (the other returns to the battlefield)",
                    ctx.Source.Id, exiled.Select(c => ViewBuilder.Card(State, c.Id, chooser)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(picked.Count == 1 && exiled.Any(c => c.Id == picked[0]), "Choose one of the exiled cards.");
                Emit(new ChoiceMade(picked[0], $"chosen by {State.GetPlayer(chooser).Name}: to the bottom of the library"));
                await MoveCardAsync(picked[0], Zone.Library, toBottom: true);
                BeginEnteringTogether();
                foreach (var other in exiled.Where(c => c.Id != picked[0]))
                {
                    await MoveCardAsync(other.Id, Zone.Battlefield, controller: ctx.Controller, tapped: true);
                    if (other.Zone == Zone.Battlefield) ctx.Results.Entered.Add(other.Id);
                }
                EndEnteringTogether();
                break;
            }
            case DistributeSourceCounters dsc:
            {
                var source = ctx.Source;
                while (SourceOnBattlefield(ctx) && source.CounterCount(dsc.Kind) > 0)
                {
                    var others = State.Battlefield.Select(State.GetCard).Where(c => c.IsCreature && c.Id != source.Id).ToList();
                    if (others.Count == 0) break;
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{source.Name}: choose a creature to move {CounterName(dsc.Kind)} counters onto (or none to stop)", source.Id,
                        others.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 0, 1, CardChoicePurpose.Keep));
                    if (pick.Count == 0) break;
                    Require(pick.Count == 1 && others.Any(c => c.Id == pick[0]), "Choose one of the creatures.");
                    int n = await ControllerOf(ctx.Controller).ChooseNumberAsync(ViewFor(ctx.Controller), new NumberRequest(
                        $"Move how many {CounterName(dsc.Kind)} counters onto {State.GetCard(pick[0]).Name}?", source.Id, 1, source.CounterCount(dsc.Kind)));
                    Require(n >= 1 && n <= source.CounterCount(dsc.Kind), "Choose how many counters to move.");
                    RemoveCountersFrom(source, dsc.Kind, n);
                    PutCounters(State.GetCard(pick[0]), dsc.Kind, n, ctx.Controller);
                    await ResolvePendingCountersAsync();
                }
                break;
            }
            case AttackTaxUntilYourNextTurn tax:
                State.AttackTaxesUntilNextTurn.Add((ctx.Controller, tax.Tax, tax.PlaneswalkersToo));
                Emit(new ChoiceMade(ctx.Source.Id, $"until {State.GetPlayer(ctx.Controller).Name}'s next turn, attacking them costs {tax.Tax} for each creature"));
                break;
            case WhenDealtDamageThisTurn wdd:
                foreach (var card in CardsFor(wdd.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    State.WhenDealtDamageThisTurn.Add((card.Id, card.Version, State.TurnNumber, ctx.Source.Id, ctx.Controller,
                        new TriggeredAbility { Trigger = TriggerEvent.Reflexive, Effects = wdd.Effects, Text = wdd.Text }));
                break;
            case WhenDiesThisTurn wd:
                foreach (var card in CardsFor(wd.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    State.WhenDiesThisTurn.Add((card.Id, card.Version, wd.Lasting ? -1 : State.TurnNumber, ctx.Source.Id, ctx.Controller,
                        new TriggeredAbility { Trigger = TriggerEvent.Dies, Targets = wd.Targets, Effects = wd.Effects, Text = wd.Text }, wd.UnderYourControl, wd.OrExiled));
                break;
            case DistributeCountersAmong dca:
            {
                int left = Math.Max(0, Eval(dca.Count, ctx));
                var amongControllers = dca.ControlledBy is { } amongBy ? PlayersFor(amongBy, ctx).ToHashSet() : null;
                var among = State.Battlefield.Select(State.GetCard).Where(c => Matches(dca.Among, c, ctx.Controller, ctx.Source, ctx.Controller)
                    && (amongControllers is null || amongControllers.Contains(c.Controller))).ToList();
                var given = new Dictionary<CardId, int>();
                while (left > 0 && among.Count > 0)
                {
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: distribute {left} {CounterName(dca.Kind)} counter{(left == 1 ? "" : "s")}: choose a permanent", ctx.Source.Id,
                        among.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), 1, 1, CardChoicePurpose.Keep));
                    Require(pick.Count == 1 && among.Any(c => c.Id == pick[0]), "Choose one of the permanents.");
                    int n = among.Count == 1 ? left : await ControllerOf(ctx.Controller).ChooseNumberAsync(ViewFor(ctx.Controller), new NumberRequest(
                        $"Put how many {CounterName(dca.Kind)} counters on {State.GetCard(pick[0]).Name}?", ctx.Source.Id, 1, left));
                    Require(n >= 1 && n <= left, "Choose how many counters.");
                    given[pick[0]] = given.GetValueOrDefault(pick[0]) + n;
                    left -= n;
                }
                foreach (var (id, n) in given)
                {
                    PutCounters(State.GetCard(id), dca.Kind, n, ctx.Controller);
                    Emit(new ChoiceMade(ctx.Source.Id, $"puts {n} {CounterName(dca.Kind)} counter{(n == 1 ? "" : "s")} on {State.GetCard(id).Name}"));
                }
                await ResolvePendingCountersAsync();
                break;
            }
            case Firebend fb:
                Firebend(ctx.Controller, ctx.Source.Id, Math.Max(0, Eval(fb.Count, ctx)));
                break;
            case Earthbend eb:
            {
                var lands = CardsFor(eb.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList();
                if (lands.Count == 0) break;
                int bendCount = Math.Max(0, Eval(eb.Count, ctx));
                var bent = ctx with { Targets = lands.Select(l => new ChosenTarget(Target.Of(l.Id), l.Version)).ToList() };
                foreach (var land in lands) Emit(new ChoiceMade(ctx.Source.Id, $"earthbends {land.Name} ({bendCount})"));
                await ApplyAllAsync(new Effect[]
                {
                    new Become(Subject.TargetAt(0), 0, 0, CardType.Creature, Keywords: new[] { Keyword.Haste }, Permanent: true),
                    new AddCounters(bendCount, Subject.TargetAt(0)),
                    new WhenDiesThisTurn(Subject.TargetAt(0), new Effect[] { new PutOntoBattlefield(Subject.Triggered, true, false) }, "When it dies or is exiled, return it to the battlefield tapped")
                        { Lasting = true, OrExiled = true },
                }, bent);
                Bend(ctx.Controller, Bending.Earth);
                break;
            }
            case PutExiledWithThis pew:
            {
                var exiled = (pew.AnyNumberExiledThisWay ? ctx.Results.Exiled.Distinct().Select(State.GetCard).Where(c => c.Zone == Zone.Exile)
                        : State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is { } w && w.Source == ctx.Source.Id && w.Version == (ctx.SourceVersion ?? ctx.Source.Version)))
                    .Where(c => Matches(pew.Filter with { Controller = ControllerFilter.Any, ManaValueIsX = false }, c, c.Owner, ctx.Source, ctx.Controller)
                        && (!pew.Filter.ManaValueIsX || ManaValueOf(c) == ctx.X)).ToList(); // "with mana value X"
                if (exiled.Count == 0) break;
                int least = pew.Required ? 1 : 0, most = pew.AnyNumberExiledThisWay ? exiled.Count : 1;
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    pew.AnyNumberExiledThisWay ? $"{ctx.Source.Name}: you may put any number of these onto the battlefield"
                        : pew.Required ? $"{ctx.Source.Name}: put one of these onto the battlefield" : $"{ctx.Source.Name}: you may put one of these onto the battlefield", ctx.Source.Id,
                    exiled.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), least, most, CardChoicePurpose.ToBattlefield));
                Require(pick.Count >= least && pick.Count <= most && pick.Distinct().Count() == pick.Count && pick.All(id => exiled.Any(c => c.Id == id)), "Choose one of the exiled cards.");
                if (pick.Count == 0) break;
                BeginSimultaneous();
                foreach (var put in pick)
                {
                    await MoveCardAsync(put, Zone.Battlefield, controller: ctx.Controller, withCounters: pew.CounterKinds.Select(k => (k, 1)).ToList());
                    if (State.GetCard(put) is not { Zone: Zone.Battlefield } entered) continue;
                    ctx.Results.Entered.Add(put);
                    if (pew.AddSubtypes.Count > 0)
                        State.LastingEffects.Add(new UntilEndOfTurnEffect(put, entered.Version, 0, 0, Array.Empty<Keyword>()) { AddSubtypes = pew.AddSubtypes, Timestamp = NewTimestamp() });
                }
                EndSimultaneous();
                break;
            }
            case ExileWithSameNameTokens ex:
            {
                var first = CardsFor(ex.What, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield);
                if (first is null) break;
                var all = State.PermanentsControlledBy(first.Controller).Where(c => c.Id == first.Id || (c.Definition.IsToken && c.Name == first.Name)).ToList();
                BeginSimultaneous();
                foreach (var card in all)
                {
                    await MoveCardAsync(card.Id, Zone.Exile);
                    if (card.Zone == Zone.Exile) ctx.Results.Exiled.Add(card.Id);
                }
                EndSimultaneous();
                break;
            }
            case ChooseOneOf one:
            {
                var among = CardsFor(one.Among, ctx).Distinct()
                    .Where(c => one.Filter is not { } only || c.Zone == Zone.Battlefield && Matches(only, c, c.Controller, ctx.Source, ctx.Controller)).ToList();
                ctx.Results.Found.Clear();
                if (among.Count == 0) break;
                var pick = among.Count == 1 ? new[] { among[0].Id } : await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    $"{ctx.Source.Name}: choose one of them", ctx.Source.Id, among.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(pick.Count == 1 && among.Any(c => c.Id == pick[0]), "Choose one of them.");
                ctx.Results.Found.Add(pick[0]);
                break;
            }
            case OpponentsChooseFromYourGraveyard ocg:
            {
                var chosen = new List<CardId>();
                foreach (var opponent in State.ApnapOrder().Where(State.OpponentsOf(ctx.Controller).Contains).ToList())
                {
                    var options = State.GetPlayer(ctx.Controller).Graveyard.Where(id => !chosen.Contains(id))
                        .Where(id => Matches(ocg.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), ctx.Controller, ctx.Source, ctx.Controller)).ToList();
                    if (options.Count == 0) break;
                    var pick = await ControllerOf(opponent).ChooseCardsAsync(ViewFor(opponent), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose a card in {State.GetPlayer(ctx.Controller).Name}'s graveyard (it returns to the battlefield under their control)", ctx.Source.Id,
                        options.Select(id => ViewBuilder.Card(State, id, opponent)).ToList(), 1, 1, CardChoicePurpose.Keep));
                    Require(pick.Count == 1 && options.Contains(pick[0]), "Choose one of the listed cards.");
                    chosen.Add(pick[0]);
                    Emit(new ChoiceMade(pick[0], $"chosen by {State.GetPlayer(opponent).Name}"));
                }
                BeginEnteringTogether();
                foreach (var id in chosen.Where(id => State.GetCard(id).Zone == Zone.Graveyard))
                {
                    await MoveCardAsync(id, Zone.Battlefield, controller: ctx.Controller);
                    if (State.GetCard(id).Zone == Zone.Battlefield) ctx.Results.Entered.Add(id);
                }
                EndEnteringTogether();
                break;
            }
            case ExileRandomFromOpponentsGraveyards:
                foreach (var opponent in State.ApnapOrder().Where(State.OpponentsOf(ctx.Controller).Contains).ToList())
                {
                    var graveyard = State.GetPlayer(opponent).Graveyard;
                    if (graveyard.Count == 0) continue;
                    var random = graveyard[Rng.Next(graveyard.Count)];
                    await MoveCardAsync(random, Zone.Exile);
                    if (State.GetCard(random).Zone == Zone.Exile) ctx.Results.Exiled.Add(random);
                }
                break;
            case CastExiledFreeAnyNumber cef:
            {
                var cast = new List<(Card Card, PlayerId Owner, int ManaValue)>();
                int maxValue = cef.MaxManaValue is { } maxQuantity ? Eval(maxQuantity, ctx) : int.MaxValue; // worked out once, as the effect begins
                int? totalLeft = cef.TotalManaValueAtMost is { } totalQuantity ? Eval(totalQuantity, ctx) : null;
                while (cef.MaxCount == 0 || cast.Count < cef.MaxCount)
                {
                    var castable = (cef.Among is { } among ? CardsFor(among, ctx).ToList() : ctx.Results.Exiled.Select(State.GetCard).ToList()).Where(c => c.Zone == Zone.Exile && !c.Is(CardType.Land) && cast.All(x => x.Card != c) && ManaValueOf(c) <= Math.Min(maxValue, totalLeft - cast.Sum(x => x.ManaValue) ?? int.MaxValue)
                        && (cef.Filter is not { } castFilter || Matches(castFilter with { Controller = ControllerFilter.Any }, c, ctx.Controller, ctx.Source, ctx.Controller))
                        && HasLegalTargets(CastingTargets(c.Definition), ctx.Controller, c.Id)).ToList();
                    if (castable.Count == 0) break;
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: you may cast one of these without paying its mana cost (or none to stop)", ctx.Source.Id,
                        castable.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.Keep));
                    if (pick.Count == 0) break;
                    Require(castable.Any(c => c.Id == pick[0]), "Choose one of the exiled cards.");
                    var card = State.GetCard(pick[0]);
                    int value = ManaValueOf(card);
                    if (await CastNowWithoutPayingAsync(State.GetPlayer(ctx.Controller), card.Id)) cast.Add((card, card.Owner, value));
                    else break;
                }
                if (cef.RestToGraveyard || cef.RestToHand)
                {
                    var rest = ctx.Results.Exiled.Distinct().Where(id => State.GetCard(id).Zone == Zone.Exile && cast.All(x => x.Card.Id != id)).ToList();
                    BeginSimultaneous();
                    foreach (var id in rest) await MoveCardAsync(id, cef.RestToHand ? Zone.Hand : Zone.Graveyard);
                    EndSimultaneous();
                }
                else if (cef.RestToBottomRandom)
                {
                    var rest = ctx.Results.Exiled.Distinct().Where(id => State.GetCard(id).Zone == Zone.Exile && cast.All(x => x.Card.Id != id)).ToList();
                    Rng.Shuffle(rest); // "on the bottom of your library in a random order"
                    foreach (var id in rest) await MoveCardAsync(id, Zone.Library, toBottom: true);
                    PlacedInUnseenOrder(rest, null);
                }
                // "Then each player who owns a spell you cast this way loses life equal to its mana value."
                if (cef.OwnersLoseLife)
                    foreach (var (_, owner, manaValue) in cast)
                        await ApplyAsync(new LoseLife(manaValue, new Subject(SubjectKind.FixedPlayer) { Player = owner }), ctx);
                break;
            }
            case CastReboundedFree:
            {
                // The card rebound exiled, still that object (rule 400.7), may be cast without paying its mana cost.
                var card = ctx.Source;
                if (card.Zone != Zone.Exile || ctx.Trigger?.Subject != card.Id || ctx.Trigger.SubjectVersion != card.Version) break;
                var owner = State.GetPlayer(card.Owner);
                if (!HasLegalTargets(CastingTargets(card.Definition), owner.Id, card.Id)
                    || !await ControllerOf(owner.Id).ChooseYesNoAsync(ViewFor(owner.Id), new YesNoRequest($"Rebound: cast {card.Name} without paying its mana cost?", card.Id))) break;
                await CastNowWithoutPayingAsync(owner, card.Id);
                break;
            }
            case ExileOneFromEachGraveyard eachGraveyard:
            {
                var picked = new List<CardId>();
                var only = eachGraveyard.Whose is { } whoseSubject ? PlayersFor(whoseSubject, ctx).ToHashSet() : null;
                foreach (var whose in State.ApnapOrder().Where(p => only is null || only.Contains(p)).ToList())
                {
                    var options = State.GetPlayer(whose).Graveyard.Select(State.GetCard)
                        .Where(c => Matches(eachGraveyard.Filter with { Controller = ControllerFilter.Any }, c, whose, ctx.Source, ctx.Controller)).ToList();
                    if (options.Count == 0) continue;
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: exile one from {State.GetPlayer(whose).Name}'s graveyard", ctx.Source.Id,
                        options.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller)).ToList(), eachGraveyard.UpTo ? 0 : 1, 1, CardChoicePurpose.Keep));
                    Require(pick.Count <= 1 && (eachGraveyard.UpTo || pick.Count == 1) && pick.All(id => options.Any(c => c.Id == id)), "Choose one of the listed cards.");
                    picked.AddRange(pick);
                }
                BeginSimultaneous();
                foreach (var id in picked)
                {
                    await MoveCardAsync(id, Zone.Exile);
                    var card = State.GetCard(id);
                    if (card.Zone != Zone.Exile) continue;
                    card.ExiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                    ctx.Results.Exiled.Add(id);
                    if (eachGraveyard.WaterbendCast)
                        State.PlayableFromExile.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, int.MaxValue)
                        {
                            AltCost = new Mana.ManaCost(card.ManaValue, Array.Empty<Mana.ManaType>()), AltWaterbend = true, CastOnly = true, While = new YourTurn(),
                            WhileControlling = (ctx.Source.Id, ExpectedSourceVersion(ctx) ?? ctx.Source.Version), MadeOnTurn = State.TurnNumber,
                        });
                }
                EndSimultaneous();
                break;
            }
            case UnlessDealtDamage undamaged:
            {
                int amount = Math.Max(0, Eval(undamaged.Amount, ctx));
                foreach (var player in PlayersFor(undamaged.Who, ctx).ToList())
                {
                    if (await ControllerOf(player).ChooseYesNoAsync(ViewFor(player),
                            new YesNoRequest($"Have {ctx.Source.Name} deal {amount} damage to you? (If you don't, the effect happens.)", ctx.Source.Id)))
                        await DealDamageAsync(ctx.Source, null, player, amount);
                    else
                        await ApplyAllAsync(undamaged.Otherwise, ctx with { Trigger = (ctx.Trigger ?? new TriggerInfo()) with { Player = player } });
                }
                break;
            }
            case PlayerExilesLinked exiles:
            {
                foreach (var who in PlayersFor(exiles.Who, ctx).ToList())
                {
                    var options = (exiles.FromGraveyard ? State.GetPlayer(who).Graveyard.Select(State.GetCard) : State.PermanentsControlledBy(who))
                        .Where(c => Matches(exiles.Filter with { Controller = ControllerFilter.Any }, c, who, ctx.Source, ctx.Controller)).ToList();
                    if (options.Count == 0) continue;
                    var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                        $"{ctx.Source.Name}: exile a card " + (exiles.FromGraveyard ? "from your graveyard" : "you control"), ctx.Source.Id,
                        options.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 1, 1, CardChoicePurpose.Sacrifice));
                    Require(pick.Count == 1 && options.Any(c => c.Id == pick[0]), "Choose one of the listed cards.");
                    await MoveCardAsync(pick[0], Zone.Exile);
                    var card = State.GetCard(pick[0]);
                    if (card.Zone != Zone.Exile) continue;
                    card.ExiledWith = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version);
                    ctx.Results.Exiled.Add(card.Id);
                    if (exiles.CastYourTurnFlashAnyMana)
                        State.PlayableFromExile.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, int.MaxValue)
                        {
                            CastOnly = true, While = new YourTurn(), AnyManaType = true, AsThoughFlash = true,
                            WhileControlling = (ctx.Source.Id, ExpectedSourceVersion(ctx) ?? ctx.Source.Version), MadeOnTurn = State.TurnNumber,
                        });
                }
                break;
            }
            case WarpStrike warp:
                foreach (var card in CardsFor(warp.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                {
                    await MoveCardAsync(card.Id, Zone.Exile);
                    if (card.Zone != Zone.Exile) continue; // a token ceased to exist
                    State.AtNextDeclareAttackers.Add((new DelayedTrigger(card.Id, WarpStrikeReturn, card.Owner, 0) { AboutCard = (card.Id, card.Version) }, card.Owner));
                }
                break;
            case ExileReturnAttackingNextTurn away:
                foreach (var card in CardsFor(away.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                {
                    await MoveCardAsync(card.Id, Zone.Exile);
                    if (card.Zone != Zone.Exile) continue; // a token ceased to exist
                    State.AtNextDeclareAttackers.Add((new DelayedTrigger(card.Id, ReturnAttacking, ctx.Controller, 0)
                        { AboutCard = (card.Id, card.Version), NextTurnAfter = State.TurnNumber }, ctx.Controller));
                }
                break;
            case ReturnTappedAttacking:
            {
                // Still the card that was exiled (rule 400.7).
                var card = ctx.Source;
                if (card.Zone != Zone.Exile || ctx.Trigger?.Subject != card.Id || ctx.Trigger.SubjectVersion != card.Version) break;
                await MoveCardAsync(card.Id, Zone.Battlefield, controller: ctx.Controller, tapped: true);
                if (card.Zone == Zone.Battlefield && card.IsCreature && State.Combat is { } joined) joined.Attacks.Add(await AttackFor(card, ctx)); // rule 508.4
                break;
            }
            case ReturnTappedAttackingUnblockable:
            {
                // Still the card that was exiled (rule 400.7).
                var card = ctx.Source;
                if (card.Zone != Zone.Exile || ctx.Trigger?.Subject != card.Id || ctx.Trigger.SubjectVersion != card.Version) break;
                await MoveCardAsync(card.Id, Zone.Battlefield, controller: card.Owner, tapped: true);
                if (card.Zone != Zone.Battlefield || !card.IsCreature || State.Combat is not { } combat) break;
                combat.Attacks.Add(await AttackFor(card, ctx));
                combat.Unblockable.Add((card.Id, card.Version));
                break;
            }
            case AdventureFromGraveyardUntilYourNextTurn adventure:
                // "It": the card that died, still that object in the graveyard (rule 400.7).
                foreach (var card in (adventure.What.Kind == SubjectKind.Self ? (SourceIn(ctx, Zone.Graveyard) ? new[] { ctx.Source } : Array.Empty<Card>()) : CardsFor(adventure.What, ctx))
                             .Where(c => c.Zone == Zone.Graveyard && c.Owner == ctx.Controller).ToList())
                    State.PlayableFromGraveyard.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, int.MaxValue)
                    {
                        AdventureOnly = true, UntilEndOfNextTurnOf = ctx.Controller, MadeOnTurn = State.TurnNumber,
                    });
                break;
            case PlayExiledWithThisThisTurn playExiled:
                State.ExiledWithPlayRights.Add(new ExiledWithPlayRight(ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version, ctx.Controller, State.TurnNumber, playExiled.CostLess) { Filter = playExiled.Filter, OneSpell = playExiled.OneSpell, CastOnly = playExiled.CastOnly, AnyColor = playExiled.AnyColor });
                break;
            case ToughnessAboveAssignsThisTurn:
                State.GetPlayer(ctx.Controller).ToughnessAboveAssignsTurn = State.TurnNumber;
                break;
            case VillainousChoice villainous:
                foreach (var facing in PlayersFor(villainous.Who, ctx).Distinct().ToList())
                {
                    if (State.GetPlayer(facing).HasLost) continue;
                    var labels = new List<string> { villainous.First.Text, villainous.Second.Text };
                    int pick = await ControllerOf(facing).ChooseOptionAsync(ViewFor(facing), new OptionRequest(
                        $"{ctx.Source.Name}: you face a villainous choice", ctx.Source.Id, labels, OptionKind.Other));
                    Require(pick is 0 or 1, "Choose one of the two options.");
                    var picked = pick == 0 ? villainous.First : villainous.Second;
                    Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(facing).Name} chooses: {picked.Text}"));
                    await ApplyAllAsync(picked.Effects, ctx with { Trigger = (ctx.Trigger ?? new TriggerInfo()) with { Player = facing } });
                }
                break;
            case CastExiledThisTurnAnyMana castable:
                foreach (var card in CardsFor(castable.What, ctx).Where(c => c.Zone == Zone.Exile).ToList())
                    State.PlayableFromExile.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, State.TurnNumber) { CastOnly = true, AnyManaType = true });
                break;
            case KeepNFromLibraryAndGraveyard keep:
            {
                var player = State.GetPlayer(ctx.Controller);
                // A player who can't search libraries searches only the graveyard.
                bool canSearch = await BeginSearchAsync(ctx.Controller, player, ctx.Source.Id);
                var pool = (canSearch ? SearchedCards(player) : new List<CardId>()).Concat(player.Graveyard).ToList();
                int n = Math.Min(keep.Count, pool.Count);
                // A search for cards with no stated quality finds as many as there are (rule 701.23b).
                var chosen = n == 0 ? new List<CardId>() : (await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    $"{ctx.Source.Name}: choose {n} cards from your library and graveyard to keep", ctx.Source.Id,
                    pool.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), n, n, CardChoicePurpose.Keep))).ToList();
                Require(chosen.Count == n && chosen.Distinct().Count() == n && chosen.All(pool.Contains), $"Choose {n} cards.");
                BeginSimultaneous();
                foreach (var id in pool.Where(id => !chosen.Contains(id)).ToList()) await MoveCardAsync(id, Zone.Exile);
                EndSimultaneous();
                foreach (var id in chosen.Where(id => State.GetCard(id).Zone == Zone.Graveyard).ToList()) await MoveCardAsync(id, Zone.Library);
                var kept = chosen.Where(id => State.GetCard(id).Zone == Zone.Library).ToList();
                foreach (var id in kept) player.Library.Remove(id);
                var ordered = await OrderAsync(ctx.Controller, kept, "Choose the card to put on top next", ctx.Source);
                player.Library.InsertRange(0, ordered);
                PlacedInUnseenOrder(ordered, ctx.Controller);
                break;
            }
            case ExileWithTimeCountersSuspended suspend:
                // A card already exiled by this ability ("exile cards until you exile a nonland card. Put two time counters on that card") stays there.
                // A token is still exiled; it ceases to exist there (rule 111.7), so it gets no counters.
                foreach (var card in CardsFor(suspend.What, ctx).ToList())
                {
                    if (card.Zone != Zone.Exile) await MoveCardAsync(card.Id, Zone.Exile);
                    if (card.Zone != Zone.Exile || card.Definition.IsToken) continue;
                    card.Counters[CounterKind.Time] = card.CounterCount(CounterKind.Time) + suspend.TimeCounters;
                    card.Suspended = true; // "if it doesn't have suspend, it gains suspend"
                    ctx.Results.Exiled.Add(card.Id);
                    Emit(new ChoiceMade(card.Id, $"{card.Name} was exiled with {suspend.TimeCounters} time counters"));
                }
                break;
            case CantAttackYouDuringTheirNextTurn ban:
                foreach (var player in PlayersFor(ban.Who, ctx).Where(p => p != ctx.Controller).Distinct().ToList())
                    State.CantAttackDuringNextTurn.Add((player, ctx.Controller, State.TurnNumber));
                break;
            case KeywordCountersFromTarget adapt:
            {
                if (CardsFor(adapt.From, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield) is not { } model || !SourceOnBattlefield(ctx)) break;
                var pairs = new (Keyword Keyword, CounterKind Kind)[]
                {
                    (Keyword.Haste, CounterKind.Haste), (Keyword.Flying, CounterKind.Flying), (Keyword.FirstStrike, CounterKind.FirstStrike),
                    (Keyword.DoubleStrike, CounterKind.DoubleStrike), (Keyword.Deathtouch, CounterKind.Deathtouch), (Keyword.Indestructible, CounterKind.Indestructible),
                    (Keyword.Lifelink, CounterKind.Lifelink), (Keyword.Menace, CounterKind.Menace), (Keyword.Reach, CounterKind.Reach),
                    (Keyword.Trample, CounterKind.Trample), (Keyword.Vigilance, CounterKind.Vigilance),
                };
                // Each check is made as it comes: a counter put for one keyword can't change the answer for another.
                var missing = pairs.Where(p => model.Has(p.Keyword) && !ctx.Source.Has(p.Keyword)).ToList();
                BeginSimultaneous();
                foreach (var (_, kind) in missing) PutCounters(ctx.Source, kind, 1, ctx.Controller);
                EndSimultaneous();
                break;
            }
            case Harness harness:
                foreach (var card in CardsFor(harness.What, ctx).Where(c => c.Zone == Zone.Battlefield && !c.Harnessed).ToList())
                {
                    card.Harnessed = true;
                    Emit(new ChoiceMade(card.Id, $"{card.Name} is harnessed"));
                }
                break;
            case RevealTopOneToBattlefieldOneToHand split:
            {
                var player = State.GetPlayer(ctx.Controller);
                var revealed = player.Library.Take(split.Count).ToList();
                if (revealed.Count == 0) break;
                Emit(new CardsRevealed(ctx.Controller, revealed));
                bool Fits(CardId id) => Matches(split.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), ctx.Controller, ctx.Source, ctx.Controller);
                var toField = revealed.Where(Fits).ToList();
                if (toField.Count > 0)
                {
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: you may put one of these onto the battlefield", ctx.Source.Id,
                        toField.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
                    Require(pick.Count <= 1 && pick.All(toField.Contains), "Choose at most one of those cards.");
                    if (pick.Count == 1)
                    {
                        await MoveCardAsync(pick[0], Zone.Battlefield, controller: ctx.Controller,
                            withCounters: split.EnterCounter is { } kind ? new[] { (kind, 1) } : null);
                        revealed.Remove(pick[0]);
                    }
                }
                var toHand = revealed.Where(id => State.GetCard(id).Zone == Zone.Library && Fits(id)).ToList();
                if (toHand.Count > 0)
                {
                    var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        $"{ctx.Source.Name}: you may put one of these into your hand", ctx.Source.Id,
                        toHand.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToHand));
                    Require(pick.Count <= 1 && pick.All(toHand.Contains), "Choose at most one of those cards.");
                    if (pick.Count == 1)
                    {
                        await MoveCardAsync(pick[0], Zone.Hand);
                        revealed.Remove(pick[0]);
                    }
                }
                BeginSimultaneous();
                foreach (var id in revealed.Where(id => State.GetCard(id).Zone == Zone.Library).ToList()) await MoveCardAsync(id, Zone.Graveyard);
                EndSimultaneous();
                break;
            }
            case ExileFromRevealedHandOrCreatureUntilLeaves handOrCreature:
            {
                var revealers = PlayersFor(handOrCreature.Whose, ctx).ToList();
                if (revealers.Count == 0 || State.GetPlayer(revealers[0]).HasLost) break;
                var whose = revealers[0];
                var hand = State.GetPlayer(whose).Hand.ToList();
                Emit(new CardsRevealed(whose, hand));
                if (!SourceOnBattlefield(ctx)) break; // it would return at once
                var options = hand.Where(id => Matches(handOrCreature.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), whose, ctx.Source, ctx.Controller))
                    .Concat(CardsFor(handOrCreature.Creature, ctx).Where(c => c.Zone == Zone.Battlefield).Select(c => c.Id)).Distinct().ToList();
                if (options.Count == 0) break;
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    $"{ctx.Source.Name}: you may exile one of these until {ctx.Source.Name} leaves the battlefield", ctx.Source.Id,
                    options.Select(id => ViewBuilder.Card(State, id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.Keep));
                Require(pick.Count <= 1 && pick.All(options.Contains), "Choose at most one of those cards.");
                if (pick.Count == 0) break;
                var chosen = State.GetCard(pick[0]);
                bool fromHand = chosen.Zone == Zone.Hand;
                await MoveCardAsync(chosen.Id, Zone.Exile);
                if (chosen.Zone == Zone.Exile)
                {
                    chosen.ExiledWith = (ctx.Source.Id, ctx.Source.Version);
                    ctx.Results.Exiled.Add(chosen.Id);
                    foreach (var found in FoundWith(chosen, chosen.Version)) State.LinkedExiles.Add(new LinkedExile(ctx.Source.Id, ctx.Source.Version, found.Id, found.Version) { ToHand = fromHand });
                }
                break;
            }
            case AttachSelfToPlayer attachTo:
            {
                if (!SourceOnBattlefield(ctx) || ctx.Source.AttachedPlayer is null) break;
                var hosts = PlayersFor(attachTo.Who, ctx).Where(p => !State.GetPlayer(p).HasLost).ToList();
                if (hosts.Count == 0) break;
                var newHost = hosts[0];
                var enchant = ctx.Source.Definition.EnchantTarget;
                bool legal = newHost != ctx.Source.AttachedPlayer
                    && (enchant?.Controller is not ControllerFilter.Opponent || State.OpponentsOf(ctx.Source.Controller).Contains(newHost))
                    && (enchant?.Controller is not ControllerFilter.You || newHost == ctx.Source.Controller);
                if (!legal) break;
                ctx.Source.AttachedPlayer = newHost;
                ctx.Source.Timestamp = 0; // a new timestamp as it becomes attached (rule 613.7e)
                Emit(new ChoiceMade(ctx.Source.Id, $"now enchanting {State.GetPlayer(newHost).Name}"));
                break;
            }
            case RedirectYourDamageToThisTurn redirectTo:
                foreach (var chosen in CardsFor(redirectTo.What, ctx).Where(c => c.Zone == Zone.Battlefield).Take(1).ToList())
                    State.RedirectToChosenThisTurn.Add((ctx.Controller, chosen.Id, chosen.Version, State.TurnNumber));
                break;
            case AnotherCounterOfEachKind another:
            {
                BeginSimultaneous();
                foreach (var card in CardsFor(another.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                    foreach (var kind in card.Counters.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList())
                        PutCounters(card, kind, 1, ctx.Controller);
                EndSimultaneous();
                foreach (var player in PlayersFor(another.What, ctx).Distinct().ToList()) GiveAnotherOfEachKind(player, ctx.Controller, ctx.Source.Id);
                break;
            }
            case RemoveACounter removeOne:
            {
                foreach (var card in CardsFor(removeOne.What, ctx).Where(c => c.Zone == Zone.Battlefield).Distinct().ToList())
                {
                    var kinds = card.Counters.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList();
                    if (kinds.Count == 0) continue;
                    int i = kinds.Count == 1 ? 0 : await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                        $"{ctx.Source.Name}: remove which counter from {card.Name}?", ctx.Source.Id, kinds.Select(k => CounterName(k)).ToList(), OptionKind.Other));
                    Require(i >= 0 && i < kinds.Count, "Choose one of the counters.");
                    Emit(new ChoiceMade(ctx.Source.Id, $"removed a {CounterName(kinds[i])} counter from {card.Name}"));
                    RemoveCountersFrom(card, kinds[i], 1);
                    ctx.Results.CountersRemoved++;
                }
                foreach (var player in PlayersFor(removeOne.What, ctx).Distinct().Select(State.GetPlayer).ToList())
                {
                    var kinds = PlayerCounterKinds(player);
                    if (kinds.Count == 0) continue;
                    int i = kinds.Count == 1 ? 0 : await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest(
                        $"{ctx.Source.Name}: remove which counter from {player.Name}?", ctx.Source.Id, kinds, OptionKind.Other));
                    Require(i >= 0 && i < kinds.Count, "Choose one of the counters.");
                    Emit(new ChoiceMade(ctx.Source.Id, $"removed a {kinds[i]} counter from {player.Name}"));
                    switch (kinds[i])
                    {
                        case "poison": player.Poison--; break;
                        case "experience": player.Experience--; break;
                        default: player.Energy--; player.EnergyPaidOrLostThisTurn++; break;
                    }
                    ctx.Results.CountersRemoved++;
                }
                break;
            }
            case BecomeCopy becomeCopy:
            {
                Card? target;
                if (becomeCopy.MayChooseAmong is { } among)
                {
                    var choices = CardsFor(becomeCopy.Target, ctx).Distinct()
                        .Where(c => Matches(among with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller, lastKnown: c.Zone != Zone.Battlefield)).ToList();
                    if (choices.Count == 0) break;
                    var picked = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                        becomeCopy.MustChoose ? $"{ctx.Source.Name}: choose the card it becomes a copy of" : $"{ctx.Source.Name}: you may have it become a copy of one of these cards until end of turn", ctx.Source.Id,
                        choices.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), becomeCopy.MustChoose ? 1 : 0, 1, CardChoicePurpose.Keep));
                    if (picked.Count == 0) break;
                    Require(picked.Count == 1 && choices.Any(c => c.Id == picked[0]), "Choose one of the cards.");
                    target = State.GetCard(picked[0]);
                }
                else if (becomeCopy.OfChosenExiledCard) target = ctx.Source.ChosenLinkedCard is { } linkedId && State.GetCard(linkedId) is { Zone: Zone.Exile } linkedCard ? linkedCard : null;
                else target = CardsFor(becomeCopy.Target, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield || c.Zone == Zone.Stack || (becomeCopy.OfGraveyardCard && c.Zone == Zone.Graveyard) || (becomeCopy.OfLibraryCard && c.Zone == Zone.Library) || (becomeCopy.OfExiledCard && c.Zone == Zone.Exile));
                // "That creature becomes a copy of this creature", which has left since: as it last existed on the battlefield (rule 608.2h).
                CardDefinition? sourceWas = null;
                if (target is null && becomeCopy.Target.Kind == SubjectKind.Self && ctx.Source.LastKnownOf(ctx.SourceVersion ?? ctx.Source.Version - 1) is { CopiableValues: { } wasValues })
                    (target, sourceWas) = (ctx.Source, wasValues);
                // "Return target creature to its owner's hand. … become copies of that creature": as it last existed on the battlefield.
                if (target is null && becomeCopy.Target.Kind == SubjectKind.Target && ctx.ChosenAt(becomeCopy.Target.Index)?.Card is { } leftId
                    && State.GetCard(leftId).LastKnownOf(ctx.ChosenVersionAt(becomeCopy.Target.Index) ?? 0) is { CopiableValues: { } leftValues })
                    (target, sourceWas) = (State.GetCard(leftId), leftValues);
                // "Becomes a copy of that creature", about what an Aura was attached to, with the Aura gone: the creature as it is, or last was (rule 608.2h).
                if (target is null && becomeCopy.Target.Kind == SubjectKind.Attached && ctx.Source.LastKnownOf(ctx.SourceVersion ?? ctx.Source.Version - 1) is { AttachedTo: { } hostId })
                    (target, sourceWas) = (State.GetCard(hostId), State.GetCard(hostId).Zone == Zone.Battlefield ? null : State.GetCard(hostId).LastKnownInfo?.CopiableValues);
                if (target is null) break;
                // "Until this leaves the battlefield" with the source already gone: the effect does nothing (rule 610.3c).
                if (becomeCopy.UntilSourceLeaves && !SourceOnBattlefield(ctx)) break;
                // A creature exiled just before: its copiable values as it last existed on the battlefield (rule 707.2).
                var copiable = sourceWas ?? (target.Zone == Zone.Exile && becomeCopy.OfExiledCard && target.LastKnownInfo?.CopiableValues is { } lastValues && target.LastKnownInfo.Version == target.Version - 1
                    ? lastValues : target.CopiableDefinition);
                copiable = copiable with
                {
                    Name = becomeCopy.ExceptName ?? copiable.Name,
                    Colors = becomeCopy.AddColors is { } moreColors ? copiable.ColorList.Concat(moreColors).Distinct().ToList() : copiable.Colors,
                    Supertypes = becomeCopy.AddLegendary ? copiable.Supertypes | Supertype.Legendary
                        : becomeCopy.NotLegendary ? copiable.Supertypes & ~Supertype.Legendary : copiable.Supertypes,
                    Subtypes = becomeCopy.SetSubtypes is { } setSub ? setSub.ToList()
                        : becomeCopy.AddSubtypes is { } addSub ? copiable.Subtypes.Concat(addSub.Where(s => !copiable.Subtypes.Contains(s))).ToList() : copiable.Subtypes,
                    Types = (becomeCopy.SetTypes ?? copiable.Types) | becomeCopy.AddTypes,
                    Power = becomeCopy.SetPower ?? copiable.Power,
                    Toughness = becomeCopy.SetToughness ?? copiable.Toughness,
                    Keywords = copiable.Keywords.Concat(becomeCopy.Keywords.Where(k => !copiable.Keywords.Contains(k))).ToList(),
                    Abilities = becomeCopy.KeepThisAbility && ctx.Ability is { } self ? copiable.Abilities.Append(self).ToList() : copiable.Abilities,
                };
                foreach (var card in CardsFor(becomeCopy.What, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                {
                    var forThis = becomeCopy.KeepPrintedAbilities ? copiable with { Abilities = copiable.Abilities.Concat(card.PrintedDefinition.Abilities).ToList() } : copiable;
                    // A lasting copy effect with a later timestamp overrides an "until end of turn" one for good (rule 613.7).
                    if (becomeCopy.Lasting) card.CopiedBeforeEndOfTurn = null;
                    else if (!card.CopyEndsAtCleanup && card.CopyEndsAtTurnOf is null && card.CopyEndsWhenLeaves is null) card.CopiedBeforeEndOfTurn = card.CopiedDefinition;
                    card.CopiedDefinition = forThis;
                    card.CopyEndsAtCleanup = !becomeCopy.Lasting && !becomeCopy.UntilYourNextTurn && !becomeCopy.UntilSourceLeaves;
                    card.CopyEndsAtTurnOf = becomeCopy.UntilYourNextTurn ? ctx.Controller : null;
                    card.CopyEndsWhenLeaves = becomeCopy.UntilSourceLeaves ? (ctx.Source.Id, ctx.Source.Version) : null;
                }
                break;
            }
            default:
                throw new InvalidOperationException($"Unknown effect {effect.GetType().Name}");
        }
    }

    /// <summary>
    /// The permanents an effect tells to do something that they still do after leaving the battlefield (explore, connive), with the
    /// player who does it: their controller, or the one they last had (rules 701.44c, 701.50c).
    /// </summary>
    private List<(Card Card, PlayerId Controller)> StillActing(Subject what, EffectContext ctx)
    {
        var acting = CardsFor(what, ctx).Select(c => (c, c.Zone == Zone.Battlefield ? c.Controller : c.LastKnownInfo?.Controller ?? c.Owner)).ToList();
        // "It explores" about a creature that has left since its ability triggered: still the object it was.
        if (acting.Count == 0 && what.Kind == SubjectKind.Triggered && ctx.Trigger is { Subject: { } id } about && State.GetCard(id) is var gone
            && gone.Version != about.SubjectVersion && gone.LastKnownOf(about.SubjectVersion) is { } was)
            acting.Add((gone, was.Controller));
        return acting;
    }

    /// <summary>The exploring permanent still being the object that was told to explore, on the battlefield (it gets the counter).</summary>
    private static bool StillThere(Card card, PlayerId controller) => card.Zone == Zone.Battlefield && card.Controller == controller;

    private async Task ExploreAsync(Card explorer, PlayerId controller, EffectContext ctx)
    {
        // Each such permanent replaces each explore with two (rule 616: the new explores can be replaced by the others).
        int doublers = explorer.IsCreature ? State.PermanentsControlledBy(controller).Count(c => c.HasTextAbilities && c.Definition.YourCreaturesExploreTwice) : 0;
        for (int i = 0; i < 1 << Math.Min(doublers, 6); i++) await ExploreOnceAsync(explorer, controller, ctx);
    }

    private async Task ExploreOnceAsync(Card explorer, PlayerId controller, EffectContext ctx)
    {
        // "If a creature you control would explore, instead you scry 1, then that creature explores" (each such permanent once).
        foreach (var _ in State.PermanentsControlledBy(controller).Where(c => c.HasTextAbilities && c.Definition.ScryBeforeExplore && explorer.IsCreature).ToList())
            await ApplyAsync(new Scry(1), ctx with { Controller = controller });
        bool? land = await ExploreActionAsync(explorer, controller);
        // "Whenever a creature you control explores [a land / nonland card]" (rule 701.44b: it explores even if it left or no card was revealed).
        foreach (var (observer, abilities) in Observers().ToList())
            foreach (var watching in abilities.Where(a => (a.Trigger == TriggerEvent.CreatureExplores
                             || (a.Trigger == TriggerEvent.CreatureExploresLand && land == true) || (a.Trigger == TriggerEvent.CreatureExploresNonland && land == false))
                         && Matches(a.Filter ?? ObjectFilter.Anything, explorer, controller, observer, observer.Controller)))
                AddPending(observer.Id, watching, observer.Controller, new TriggerInfo(explorer.Id, explorer.Version, controller));
    }

    private async Task<bool?> ExploreActionAsync(Card explorer, PlayerId controller)
    {
        int version = explorer.Version;
        var player = State.GetPlayer(controller);
        Card? top = player.Library.Count > 0 ? State.GetCard(player.Library[0]) : null;
        if (top is not null) Emit(new CardsRevealed(controller, new[] { top.Id }));
        if (top is not null && top.Is(CardType.Land))
        {
            await MoveCardAsync(top.Id, Zone.Hand);
            Emit(new ChoiceMade(explorer.Id, $"explored: {top.Name} into the hand"));
            return true;
        }
        if (explorer.Version == version && StillThere(explorer, controller)) PutCounters(explorer, CounterKind.PlusOnePlusOne, 1, controller);
        Emit(new ChoiceMade(explorer.Id, top is null ? "explored: no card revealed" : $"explored: revealed {top.Name}"));
        if (top is not null && top.Zone == Zone.Library
            && await ControllerOf(controller).ChooseYesNoAsync(ViewFor(controller), new YesNoRequest($"Explore: put {top.Name} into your graveyard?", top.Id)))
            await MoveCardAsync(top.Id, Zone.Graveyard);
        return top is null ? null : false;
    }

    private async Task ConniveAsync(Card conniver, PlayerId controller, EffectContext ctx, int n = 1)
    {
        int version = conniver.Version;
        // "If a creature you control would connive, instead you draw a card, then that creature connives" (each such permanent once).
        int extra = State.PermanentsControlledBy(controller).Count(c => c.HasTextAbilities && c.Definition.DrawBeforeConnive && conniver.IsCreature);
        if (extra > 0) await DrawAsync(controller, extra);
        // Connive N (701.50e): draw N, discard N, then a +1/+1 counter for each nonland card discarded this way.
        if (n > 0) await DrawAsync(controller, n);
        var discarded = n > 0 ? await DiscardAsync(controller, n, controller) : Array.Empty<CardId>();
        int nonland = discarded.Count(id => !State.GetCard(id).Is(CardType.Land));
        if (nonland > 0 && conniver.Version == version && StillThere(conniver, controller)) PutCounters(conniver, CounterKind.PlusOnePlusOne, nonland, controller);
        Emit(new ChoiceMade(conniver.Id, "connived"));
        // "Whenever a creature you control connives" (rule 701.50c: it connives even if it left the battlefield).
        foreach (var (observer, abilities) in Observers().ToList())
            foreach (var watching in abilities.Where(a => a.Trigger == TriggerEvent.CreatureConnives
                         && Matches(a.Filter ?? ObjectFilter.Anything, conniver, controller, observer, observer.Controller, lastKnown: conniver.Version != version || conniver.Zone != Zone.Battlefield)))
                AddPending(observer.Id, watching, observer.Controller, new TriggerInfo(conniver.Id, version, controller));
    }

    // ------------------------------------------------------------------ convoke (702.51)

    /// <summary>Untapped creatures the caster controls that can be tapped for convoke, those without mana abilities first.</summary>
    private List<Card> ConvokeCandidates(Card spell, PlayerId caster) =>
        State.PermanentsControlledBy(caster).Where(c => c.IsCreature && !c.Tapped && c.Id != spell.Id).OrderBy(c => c.ManaOptions.Count > 0 ? 1 : 0).ToList();

    /// <summary>
    /// What tapping <paramref name="creatures"/> for convoke pays of <paramref name="cost"/> (702.51a): each creature pays for one colored
    /// symbol of one of its colors (a Phyrexian or hybrid one too) or for {1}. Colored symbols are paid first (as many as the creatures'
    /// colors allow, a maximum matching), then generic mana. Returns the rest of the cost and the creatures that paid for something;
    /// creatures that can pay for nothing more are left out.
    /// </summary>
    private static (ManaCost Remaining, List<Card> Used) ConvokePays(ManaCost cost, IReadOnlyList<Card> creatures)
    {
        // Colored symbols: (list 0 = Phyrexian, 1 = plain, 2 = hybrid; index; colors that pay it). Phyrexian first (saves life), hybrid last.
        var units = new List<(int List, int Index, string[] Colors)>();
        for (int i = 0; i < cost.Phyrexian.Count; i++)
            if (cost.Phyrexian[i] != ManaType.Colorless) units.Add((0, i, new[] { cost.Phyrexian[i].ToSymbol().ToString() }));
        for (int i = 0; i < cost.Pips.Count; i++)
            if (cost.Pips[i] != ManaType.Colorless) units.Add((1, i, new[] { cost.Pips[i].ToSymbol().ToString() }));
        for (int i = 0; i < cost.Hybrid.Count; i++)
            units.Add((2, i, new[] { cost.Hybrid[i].First, cost.Hybrid[i].Second }.Where(t => t != ManaType.Colorless).Select(t => t.ToSymbol().ToString()).ToArray()));
        // A {2/W}: a creature of its color pays it (its colored half).
        for (int i = 0; i < cost.MonoHybrid.Count; i++)
            if (cost.MonoHybrid[i] != ManaType.Colorless) units.Add((3, i, new[] { cost.MonoHybrid[i].ToSymbol().ToString() }));
        var owner = Enumerable.Repeat(-1, units.Count).ToArray();
        var paysUnit = Enumerable.Repeat(-1, creatures.Count).ToArray();
        bool Augment(int creature, bool[] seen)
        {
            for (int u = 0; u < units.Count; u++)
            {
                if (seen[u] || !units[u].Colors.Intersect(creatures[creature].Colors).Any()) continue;
                seen[u] = true;
                if (owner[u] < 0 || Augment(owner[u], seen))
                {
                    owner[u] = creature;
                    paysUnit[creature] = u;
                    return true;
                }
            }
            return false;
        }
        for (int c = 0; c < creatures.Count; c++) Augment(c, new bool[units.Count]);
        var used = new List<Card>();
        int generic = cost.Generic;
        for (int c = 0; c < creatures.Count; c++)
        {
            if (paysUnit[c] >= 0) used.Add(creatures[c]);
            else if (generic > 0) { generic--; used.Add(creatures[c]); }
        }
        bool Paid(int list, int index) => units.Select((x, u) => (x, u)).Any(p => p.x.List == list && p.x.Index == index && owner[p.u] >= 0);
        var rest = new ManaCost(generic,
            cost.Pips.Where((_, i) => !Paid(1, i)).ToList(),
            cost.Hybrid.Where((_, i) => !Paid(2, i)).ToList(), cost.XCount)
        {
            Phyrexian = cost.Phyrexian.Where((_, i) => !Paid(0, i)).ToList(),
            MonoHybrid = cost.MonoHybrid.Where((_, i) => !Paid(3, i)).ToList(),
            PendingGenericReduction = cost.PendingGenericReduction,
        };
        // Keep the creatures in the order given (their colored symbol first is irrelevant to the player).
        return (rest, creatures.Where(used.Contains).ToList());
    }

    /// <summary>
    /// Whether the cost can be paid with convoke helping (702.51): every creature without a mana ability is tapped if it pays for
    /// something; creatures with mana abilities are added one at a time when the rest still can't be paid.
    /// </summary>
    private bool CanPayWithConvoke(Card card, PlayerId caster, CastingChoices c, ManaCost total)
    {
        if (CanPayCastingMana(card, caster, c, total)) return true;
        var candidates = ConvokeCandidates(card, caster);
        int free = candidates.Count(x => x.ManaOptions.Count == 0);
        for (int n = free; n <= candidates.Count; n++)
        {
            var (rest, used) = ConvokePays(total, candidates.Take(n).ToList());
            if (CanPayCastingMana(card, caster, c with { Convoked = used.Select(u => u.Id).ToList() }, rest)) return true;
        }
        return false;
    }

    /// <summary>
    /// Convoke while paying (702.51a): the player chooses creatures to tap, each paying for a colored symbol of its color or {1}. A choice
    /// that taps a creature paying for nothing, or that leaves the rest unpayable, is asked again (after a few tries, the engine's own
    /// choice is used). Returns the rest of the cost; the tapped creatures are remembered on the spell (702.51c).
    /// </summary>
    private async Task<(ManaCost Remaining, CastingChoices Choices)> ConvokeAsync(PlayerId player, Card card, CastingChoices choices, ManaCost cost)
    {
        var candidates = ConvokeCandidates(card, player).Where(c => ConvokePays(cost, new[] { c }).Used.Count == 1).ToList();
        if (candidates.Count == 0) return (cost, choices);
        int most = Math.Min(cost.ManaValue, candidates.Count);
        bool needed = !CanPayCastingMana(card, player, choices, cost);
        List<Card> picked;
        for (int attempt = 0; ; attempt++)
        {
            var ids = await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest(
                attempt == 0 ? $"Convoke: tap up to {most} creatures (each pays for {{1}} or one mana of its color)" : $"Convoke: that doesn't pay for the spell; choose again (up to {most})",
                card.Id, candidates.Select(c => ViewBuilder.Card(State, c.Id, player)).ToList(), 0, most, CardChoicePurpose.Sacrifice));
            Require(ids.Count <= most && ids.Distinct().Count() == ids.Count && ids.All(id => candidates.Any(c => c.Id == id)), "Choose untapped creatures you control.");
            picked = ids.Select(State.GetCard).ToList();
            var (rest, used) = ConvokePays(cost, picked);
            if (used.Count == picked.Count && CanPayCastingMana(card, player, choices with { Convoked = ids.ToList() }, rest)) break;
            if (attempt >= 2)
            {
                // The engine's own choice: the creatures without mana abilities, then the others as needed.
                picked = new();
                if (needed)
                    for (int n = candidates.Count(c => c.ManaOptions.Count == 0); n <= candidates.Count; n++)
                    {
                        var (r, u) = ConvokePays(cost, candidates.Take(n).ToList());
                        if (!CanPayCastingMana(card, player, choices with { Convoked = u.Select(x => x.Id).ToList() }, r)) continue;
                        picked = u;
                        break;
                    }
                break;
            }
        }
        if (picked.Count == 0) return (cost, choices);
        var paid = ConvokePays(cost, picked);
        // Tapped by the caller once the rest of the cost is paid.
        foreach (var creature in paid.Used) card.Convokers.Add((creature.Id, creature.Version));
        Emit(new ChoiceMade(card.Id, $"convoked with {string.Join(", ", paid.Used.Select(c => c.Name))}"));
        return (paid.Remaining, choices with { Convoked = paid.Used.Select(c => c.Id).ToList() });
    }

    // ------------------------------------------------------------------ rebound (702.88)

    private static readonly TriggeredAbility WarpStrikeReturn = new()
    {
        Trigger = TriggerEvent.NextDeclareAttackers,
        Effects = new Effect[] { new ReturnTappedAttackingUnblockable() },
        Text = "Warp-strike: return it to the battlefield tapped and attacking. It can't be blocked this combat.",
    };

    private static readonly TriggeredAbility ReturnAttacking = new()
    {
        Trigger = TriggerEvent.NextDeclareAttackers,
        Effects = new Effect[] { new ReturnTappedAttacking() },
        Text = "Return it to the battlefield under your control tapped and attacking.",
    };

    private static readonly TriggeredAbility ReboundUpkeep = new()
    {
        Trigger = TriggerEvent.YourUpkeep,
        Effects = new Effect[] { new CastReboundedFree() },
        Text = "Rebound: you may cast this card from exile without paying its mana cost.",
    };

    /// <summary>
    /// Rebound (702.88a), as a spell cast from its controller's hand resolves: it is exiled instead of going to the graveyard, and at the
    /// beginning of that player's next upkeep they may cast it from exile without paying its mana cost. False when it doesn't apply.
    /// </summary>
    private async Task<bool> ReboundAsync(Card spell)
    {
        if (!spell.CastFromHand || !HasRebound(spell)) return false;
        var caster = spell.Controller;
        await MoveCardAsync(spell.Id, Zone.Exile);
        if (spell.Zone == Zone.Exile)
        {
            State.AtNextUpkeep.Add(new DelayedTrigger(spell.Id, ReboundUpkeep, caster, 0) { OnlyAtUpkeepOf = caster, AboutCard = (spell.Id, spell.Version) });
            Emit(new ChoiceMade(spell.Id, "rebound: exiled until its caster's next upkeep"));
        }
        Emit(new SpellResolved(spell.Id));
        return true;
    }

    // ------------------------------------------------------------------ blitz (702.152)

    private static readonly TriggeredAbility BlitzDraw = new()
    {
        Trigger = TriggerEvent.Dies,
        Effects = new Effect[] { new DrawCards(1, Subject.You) },
        Text = "Blitz: this was put into a graveyard from the battlefield — draw a card.",
    };

    /// <summary>"You may cast this card from your graveyard using its blitz ability."</summary>
    /// <summary>"You may cast this card from your graveyard using its warp ability."</summary>
    private static bool WarpFromGraveyard(Card card) =>
        card.Zone == Zone.Graveyard && card.Definition.WarpFromGraveyard && card.Definition.Warp is not null && !card.Is(CardType.Land);

    /// <summary>The card's own ability lets it be cast from its owner's graveyard (blitz or warp "from your graveyard").</summary>
    private static bool OwnGraveyardCastAbility(Card card) => BlitzFromGraveyard(card) || WarpFromGraveyard(card) || BestowFromGraveyard(card) || MutateFromGraveyard(card);

    /// <summary>"You may cast this card from your graveyard using its bestow ability."</summary>
    private static bool BestowFromGraveyard(Card card) =>
        card.Zone == Zone.Graveyard && card.Definition.BestowFromGraveyard && card.PrintedDefinition.Bestow is not null;

    private static bool BlitzFromGraveyard(Card card) =>
        card.Zone == Zone.Graveyard && card.Definition.BlitzFromGraveyard && card.Definition.Blitz is not null && !card.Is(CardType.Land);

    /// <summary>Another rule lets the card be cast from its owner's graveyard (paying its mana cost or another cost).</summary>
    private bool GraveyardCastByOtherPermission(Card card) =>
        State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version) || HasGraveyardCastRight(card) || HadesPermission(card.Owner) || GraveyardFilterPermission(card)
        || Has(card.Owner, Replacements.PermanentsFromGraveyard) || card.Definition.GraveyardCastCost is not null
        || (card.Definition.GraveyardCastIf is { } castIf && Holds(castIf, card.Owner, card)) || CastWithGraveyardArtifactsPermission(card);

    private static string EscapeCostText(Card card)
    {
        var text = card.Definition.Escape?.ToString() ?? "";
        if (card.Definition.EscapeExtra is { ExileFromGraveyard: > 0 } extra) text += $", exile {extra.ExileFromGraveyard} other cards from your graveyard";
        else if (card.Definition.EscapeExtra is { ExileCardTypes: > 0 } typesExtra) text += $", exile other cards from your graveyard with {typesExtra.ExileCardTypes} or more card types among them";
        return text;
    }

    private static string BlitzCostText(Card card)
    {
        var text = card.Definition.Blitz?.ToString() ?? "";
        if (card.Definition.BlitzExtra is { Discard: > 0 } extra) text += extra.Discard == 1 ? ", discard a card" : $", discard {extra.Discard} cards";
        return text;
    }

    /// <summary>
    /// A permanent whose blitz cost was paid (702.152a): as long as it is that object it has haste and "when this is put into a graveyard
    /// from the battlefield, draw a card"; it is sacrificed at the beginning of the next end step.
    /// </summary>
    private void Blitzed(Card card, PlayerId controller)
    {
        card.Blitzed = true;
        State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, new[] { Keyword.Haste }) { Timestamp = NewTimestamp() });
        State.AtNextEndStepEffects.Add((card.Id, controller, card.Id, card.Version, new Effect[] { new SacrificeIt(Subject.Triggered) }, null, null));
        Emit(new ChoiceMade(card.Id, "blitzed: haste, draws a card when it dies, sacrificed at the next end step"));
    }

    // ------------------------------------------------------------------ foretell (702.143)

    /// <summary>A card its owner foretold on an earlier turn, still that object in exile: it can be cast for its foretell cost.</summary>
    private bool Foretold(Card card) =>
        card.Zone == Zone.Exile && card.ForetoldTurn >= 0 && card.ForetoldTurn < State.TurnNumber && card.ForetoldCost is not null && !card.Is(CardType.Land);

    /// <summary>A card with mayhem its owner discarded this turn, still that object in the graveyard.</summary>
    private bool MayhemCastable(Card card) =>
        card.Zone == Zone.Graveyard && MayhemCost(card) is not null && card.DiscardedTurn == State.TurnNumber && !card.Is(CardType.Land);

    /// <summary>A land with mayhem its owner discarded this turn, still that object in the graveyard: its owner may play it.</summary>
    private bool LandMayhemPlayable(Card card) =>
        card.Zone == Zone.Graveyard && card.Definition.LandMayhem && card.DiscardedTurn == State.TurnNumber && card.Is(CardType.Land);

    /// <summary>
    /// A graveyard card's mayhem cost: its own, or its mana cost when its owner controls a permanent saying "each nonland card in your
    /// graveyard has mayhem. The mayhem cost is equal to its mana cost".
    /// </summary>
    private ManaCost? MayhemCost(Card card) =>
        card.Definition.Mayhem
        ?? (card.Zone == Zone.Graveyard && !card.Is(CardType.Land)
            && State.PermanentsControlledBy(card.Owner).Any(p => p.HasTextAbilities && p.Definition.GraveyardNonlandHaveMayhem) ? card.Definition.ManaCost : null);

    /// <summary>A card its owner plotted on an earlier turn, still that object in exile: it can be cast without paying its mana cost as a sorcery.</summary>
    private bool Plotted(Card card) =>
        card.Zone == Zone.Exile && card.PlottedTurn >= 0 && card.PlottedTurn < State.TurnNumber && !card.Is(CardType.Land);

    /// <summary>Plotting (702.170a, a special action): the card goes from its owner's hand into exile face up and becomes plotted.</summary>
    private async Task PlotAsync(PlayerId player, Card card)
    {
        await MoveCardAsync(card.Id, Zone.Exile);
        if (card.Zone != Zone.Exile) return;
        card.PlottedTurn = State.TurnNumber;
        Emit(new ChoiceMade(card.Id, $"{State.GetPlayer(player).Name} plotted {card.Name}"));
        Emit(new BecamePlotted(card.Id));
    }

    /// <summary>Foretelling (702.143a, a special action): the card goes from its owner's hand into exile face down; only its owner may look at it.</summary>
    private async Task ForetellAsync(PlayerId player, Card card)
    {
        var cost = ForetellCostOf(card, player);
        State.GetPlayer(player).ForetoldACardTurn = State.TurnNumber;
        await MoveCardAsync(card.Id, Zone.Exile, faceDown: true);
        if (card.Zone != Zone.Exile) return;
        card.KnownTo.Add(card.Owner);
        card.ForetoldTurn = State.TurnNumber;
        card.ForetoldCost = cost;
        Emit(new ChoiceMade(card.Id, $"{State.GetPlayer(player).Name} foretold a card"));
        foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller == player).ToList())
            foreach (var watching in abilities.Where(a => a.Trigger == TriggerEvent.YouForetell))
                AddPending(observer.Id, watching, player, new TriggerInfo(card.Id, card.Version, player));
    }

    /// <summary>"Whenever one or more creatures an opponent controls attack you and aren't blocked", after blockers are declared (rule 509.4).</summary>
    private void QueueUnblockedByOpponent(CombatState combat)
    {
        var unblocked = combat.Attacks.Where(a => a.Planeswalker is null && !a.IsBlocked)
            .Select(a => (a.Defender, Attacker: State.GetCard(a.Attacker).Controller)).Distinct().ToList();
        foreach (var (defender, attacker) in unblocked)
            foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller == defender))
                foreach (var ability in abilities.Where(a => a.Trigger == TriggerEvent.AttackedUnblockedByOpponent))
                    AddPending(observer.Id, ability, observer.Controller, new TriggerInfo(Player: attacker));
        // "Whenever a Rogue you control attacks and isn't blocked."
        foreach (var free in combat.Attacks.Where(a => !a.IsBlocked).Select(a => State.GetCard(a.Attacker)).Where(c => c.Zone == Zone.Battlefield).ToList())
            QueueObservers(TriggerEvent.CreatureAttacksUnblocked, free, free.Controller);
        // "Whenever this creature attacks a player and isn't blocked."
        foreach (var attack in combat.Attacks.Where(a => a.Planeswalker is null && !a.IsBlocked).ToList())
            Queue(attack.Attacker, TriggerEvent.AttacksPlayerUnblocked, State.GetCard(attack.Attacker).Controller, new TriggerInfo(Player: attack.Defender));
    }

    private int EvalHeroesCommander(Quantity q, EffectContext ctx) => q.Kind switch
    {
        QuantityKind.Difference => Eval(q.Parts![0], ctx) - Eval(q.Parts![1], ctx),
        QuantityKind.AbsoluteDifference => Math.Abs(Eval(q.Parts![0], ctx) - Eval(q.Parts![1], ctx)),
        QuantityKind.Per => q.Value > 0 ? Math.Max(0, Eval(q.Parts![0], ctx)) / q.Value : 0,
        QuantityKind.CardTypesAmongPermanentsAndGraveyard => new[] { CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Instant, CardType.Kindred, CardType.Land, CardType.Planeswalker, CardType.Sorcery }
            .Count(t => State.PermanentsControlledBy(ctx.Controller).Any(c => c.Is(t)) || State.GetPlayer(ctx.Controller).Graveyard.Any(id => State.GetCard(id).Definition.Is(t))),
        QuantityKind.CardTypesInAllGraveyards => new[] { CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Instant, CardType.Kindred, CardType.Land, CardType.Planeswalker, CardType.Sorcery }
            .Count(t => State.Players.Any(p => p.Graveyard.Any(id => State.GetCard(id).Definition.Is(t)))),
        QuantityKind.CardTypesInOpponentsGraveyards => new[] { CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Instant, CardType.Kindred, CardType.Land, CardType.Planeswalker, CardType.Sorcery }
            .Count(t => State.OpponentsOf(ctx.Controller).Any(p => State.GetPlayer(p).Graveyard.Any(id => State.GetCard(id).Definition.Is(t)))),
        QuantityKind.CardTypesInYourGraveyard => new[] { CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Instant, CardType.Kindred, CardType.Land, CardType.Planeswalker, CardType.Sorcery }
            .Count(t => State.GetPlayer(ctx.Controller).Graveyard.Any(id => State.GetCard(id).Definition.Is(t))),
        QuantityKind.PermanentTypesInYourGraveyard => new[] { CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Land, CardType.Planeswalker }
            .Count(t => State.GetPlayer(ctx.Controller).Graveyard.Any(id => State.GetCard(id).Definition.Is(t))),
        QuantityKind.CardTypesYouSacrificedThisTurn => new[] { CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Kindred, CardType.Land, CardType.Planeswalker }
            .Count(t => State.GetPlayer(ctx.Controller).SacrificedThisTurn.Select(State.GetCard).Any(c => ((c.LastKnownInfo?.Types ?? c.Definition.Types) & t) != 0)),
        QuantityKind.YourPermanentsOpponentsControl => State.Battlefield.Select(State.GetCard).Count(c => c.Owner == ctx.Controller && State.OpponentsOf(ctx.Controller).Contains(c.Controller)),
        QuantityKind.ColorsAmongYourPermanents => State.PermanentsControlledBy(ctx.Controller)
            .Where(c => q.Filter is null || Matches(q.Filter with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller)).SelectMany(c => c.Colors).Distinct().Count(),
        QuantityKind.CounterKindsOnSource => ctx.Source.Counters.Count(kv => kv.Value > 0),
        QuantityKind.ExiledManaValue => ctx.Results.Exiled.Select(State.GetCard).Sum(ManaValueOf),
        QuantityKind.PlayersWhoLostLifeThisTurn => State.Players.Count(p => p.LifeLostThisTurn > 0),
        QuantityKind.OpponentsWhoLostLifeThisTurn => State.OpponentsOf(ctx.Controller).Count(o => State.GetPlayer(o).LifeLostThisTurn > 0),
        QuantityKind.GreatestPowerAsCast => ctx.Source.GreatestPowerAsCast,
        QuantityKind.EnteredThisTurnCount => State.GetPlayer(ctx.Controller).EnteredThisTurn.Select(e => (Card: State.GetCard(e.Card), e.Version))
            .Count(e => e.Card.Version == e.Version && e.Card.Zone == Zone.Battlefield
                        && Matches((q.Filter ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any }, e.Card, e.Card.Controller, ctx.Source, ctx.Controller)),
        QuantityKind.EnteredThisTurnEver => State.GetPlayer(ctx.Controller).EnteredThisTurn.Select(e => (Card: State.GetCard(e.Card), e.Version))
            .Count(e => e.Card.Version == e.Version && e.Card.Zone == Zone.Battlefield
                ? Matches((q.Filter ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any }, e.Card, e.Card.Controller, ctx.Source, ctx.Controller)
                : e.Card.Version != e.Version && e.Card.LastKnownInfo is not null
                  && Matches((q.Filter ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any }, e.Card, e.Card.LastKnownInfo.Controller, ctx.Source, ctx.Controller, lastKnown: true)),
        QuantityKind.OpponentsControlling => State.OpponentsOf(ctx.Controller).Count(o => State.PermanentsControlledBy(o)
            .Any(c => Matches((q.Filter ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any }, c, o, ctx.Source, ctx.Controller))),
        QuantityKind.SacrificedManaValue => ctx.Results.Sacrificed.Select(State.GetCard).Sum(c => c.LastKnownInfo?.ManaValue ?? ManaValueOf(c)),
        QuantityKind.SourceDamageToTriggeredPlayerThisTurn => ctx.Trigger?.Player is { } damagedPlayer
            ? State.GetPlayer(damagedPlayer).DamageBySourceThisTurn.GetValueOrDefault((ctx.Source.Id, ctx.Source.Version)) : 0,
        QuantityKind.DamageToOpponentsThisTurn => State.OpponentsOf(ctx.Controller).Sum(o => State.GetPlayer(o).DamageTakenThisTurn),
        QuantityKind.TriggeredPlusOneCounters => TriggeredCounters(ctx).GetValueOrDefault(CounterKind.PlusOnePlusOne),
        QuantityKind.TriggeredCounterCount => ctx.Trigger is { Subject: { } about } info
            ? (State.GetCard(about) is var c && c.Version == info.SubjectVersion && c.Zone == Zone.Battlefield ? c.Counters.Values.Sum()
                : (c.LastKnownOf(info.SubjectVersion) ?? c.LastKnownInfo)?.Counters.Values.Sum() ?? 0) : 0,
        QuantityKind.OpponentsCombatDamagedBySourceOrDragon => State.OpponentsOf(ctx.Controller).Select(State.GetPlayer)
            .Count(p => p.CombatDamagedByDragonThisTurn || p.CombatDamageSourcesThisTurn.Contains((ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version))),
        _ => throw new InvalidOperationException($"Unknown quantity {q.Kind}"),
    };

    /// <summary>"As long as this Equipment is attached to a creature, your opponents can't cast spells during your turn."</summary>
    private bool ForbiddenDuringEquippersTurn(PlayerId player) =>
        State.Battlefield.Select(State.GetCard).Any(p => p.Definition.OpponentsCantCastDuringYourTurnWhileAttached && p.HasTextAbilities
            && p.AttachedTo is { } host && State.GetCard(host) is { Zone: Zone.Battlefield, IsCreature: true }
            && State.ActivePlayer == p.Controller && State.OpponentsOf(p.Controller).Contains(player));

    // ------------------------------------------------------------------ "once during each of your turns, you may cast … from your graveyard"

    /// <summary>The permanents whose unused once-per-turn permission lets <paramref name="caster"/> cast this graveyard card now.</summary>
    private List<Card> OncePerTurnGraveyardPermissions(Card card, PlayerId caster)
    {
        if (card.Zone is not (Zone.Graveyard or Zone.Outside) || card.Owner != caster || State.ActivePlayer != caster) return new();
        return State.PermanentsControlledBy(caster).Where(p => p.HasTextAbilities && p.Definition.GraveyardCastOncePerTurn is { } permission
                && (card.Zone == Zone.Graveyard || permission.FromOutside)
                && (!card.Is(CardType.Land) || permission.Lands)
                && !State.GraveyardCastsUsed.Contains((p.Id, p.Version, State.TurnNumber))
                && (permission.While is not { } holds || Holds(holds, caster, p))
                && Matches(permission.Filter with { Controller = ControllerFilter.Any }, card, caster, p, caster)
                && (!permission.NotFromBattlefieldThisTurn || (card.ZoneChangedTurn == State.TurnNumber && card.EnteredFrom != Zone.Battlefield)))
            .ToList();
    }

    /// <summary>
    /// Casting a card from the graveyard that only a once-per-turn permission allows: the permission it uses (the player chooses when more than
    /// one applies with different riders). Null when the card is cast some other way.
    /// </summary>
    private async Task<Card?> ChooseOncePerTurnGraveyardPermissionAsync(PlayerId caster, Card card)
    {
        if (card.Zone == Zone.Outside) return OncePerTurnGraveyardPermissions(card, caster).FirstOrDefault(); // nothing else casts from outside the game
        if (card.Zone != Zone.Graveyard || card.Definition.Flashback is not null || IsFlashbackCast(card) || GraveyardCastByOtherPermission(card)) return null;
        var permissions = OncePerTurnGraveyardPermissions(card, caster);
        if (permissions.Count == 0) return null;
        var distinct = permissions.GroupBy(p => p.Definition.GraveyardCastOncePerTurn!.EntersTapped).Select(g => g.First()).ToList();
        if (distinct.Count == 1) return distinct[0];
        int pick = await ControllerOf(caster).ChooseOptionAsync(ViewFor(caster), new OptionRequest($"Cast {card.Name} from your graveyard with which permission?", card.Id,
            distinct.Select(p => p.Definition.GraveyardCastOncePerTurn!.EntersTapped ? $"{p.Name} (it enters tapped)" : p.Name).ToList(), OptionKind.Other));
        Require(pick >= 0 && pick < distinct.Count, "Choose one of the permissions.");
        return distinct[pick];
    }

    private bool TurnHappenedHolds(TurnHappened th, EffectContext ctx) => th.Event switch
    {
        TurnEvent.PlusOneCounterPutOnYourPermanent => State.GetPlayer(ctx.Controller).PlusOneCounterPutOnPermanentThisTurn,
        TurnEvent.YouPutCounterOnCreature => State.GetPlayer(ctx.Controller).PutCounterOnCreatureThisTurn,
        TurnEvent.CounterPutOnSource => ctx.Source.Zone == Zone.Battlefield && ctx.Source.CounterPutTurn == State.TurnNumber,
        TurnEvent.YouPutCounterOnSource => ctx.Source.Zone == Zone.Battlefield && ctx.Source.CounterPutTurn == State.TurnNumber && ctx.Source.CounterPuttersThisTurn.Contains(ctx.Controller),
        TurnEvent.CardLeftYourGraveyard => State.GetPlayer(ctx.Controller).CardsLeftGraveyardThisTurn >= Math.Max(1, th.AtLeast),
        TurnEvent.YouLostLife => State.GetPlayer(ctx.AffectedPlayer ?? ctx.Controller).LifeLostThisTurn >= th.AtLeast,
        TurnEvent.PlayerLostLife => State.Players.Any(p => p.LifeLostThisTurn >= th.AtLeast),
        TurnEvent.YouDescended => State.GetPlayer(ctx.Controller).DescendedThisTurn,
        TurnEvent.YouBentAllFour => State.GetPlayer(ctx.Controller).BentThisTurn == Bending.All,
        _ => false,
    };

    private static readonly string[] PartyRoles = { "Cleric", "Rogue", "Warrior", "Wizard" };

    /// <summary>
    /// The number of creatures in a player's party (rule 700.8): up to one each of Cleric, Rogue, Warrior and Wizard, each creature filling one
    /// role (the largest such assignment; a changeling can fill any).
    /// </summary>
    private int PartySize(PlayerId player)
    {
        var creatures = State.PermanentsControlledBy(player).Where(c => c.IsCreature).ToList();
        var holder = new int[PartyRoles.Length];
        Array.Fill(holder, -1);
        bool Fill(int creature, bool[] seen)
        {
            for (int r = 0; r < PartyRoles.Length; r++)
            {
                if (seen[r] || !(creatures[creature].HasSubtype(PartyRoles[r]) || creatures[creature].HasEveryCreatureType)) continue;
                seen[r] = true;
                if (holder[r] < 0 || Fill(holder[r], seen)) { holder[r] = creature; return true; }
            }
            return false;
        }
        int size = 0;
        for (int c = 0; c < creatures.Count && size < PartyRoles.Length; c++)
            if (Fill(c, new bool[PartyRoles.Length])) size++;
        return size;
    }

    /// <summary>Training (702.149a): "Whenever this creature attacks with another creature with greater power, put a +1/+1 counter on this creature."</summary>
    private static readonly TriggeredAbility TrainingTrigger = new()
    {
        Trigger = TriggerEvent.Attacks,
        Effects = new Effect[] { new Train() },
        Text = "Training: put a +1/+1 counter on this creature.",
    };

    /// <summary>Modified (rule 700.9): it has one or more counters, is equipped, or is enchanted by an Aura its controller controls.</summary>
    /// A permanent that has just left the battlefield is looked at as it last existed there (rule 603.10a): its counters then,
    /// and what was still attached to it (state-based actions haven't unattached them yet).
    private bool IsModified(Card card)
    {
        bool left = card.Zone != Zone.Battlefield && card.LastKnownInfo is { } lki && lki.Version == card.Version - 1;
        var counters = left ? card.LastKnownInfo!.Counters : card.Counters;
        var controller = left ? card.LastKnownInfo!.Controller : card.Controller;
        return counters.Values.Any(v => v > 0)
            || State.Battlefield.Select(State.GetCard).Any(a => a.AttachedTo == card.Id
                && (a.HasSubtype("Equipment") || (a.HasSubtype("Aura") && a.Controller == controller)));
    }

    /// <summary>"As this enters, remove all counters from any number of [filter]. It enters with twice that many +1/+1 counters" (after it entered, like devour).</summary>
    private async Task EnterRemovingCountersAsync(Card card, ObjectFilter filter, PlayerId who)
    {
        var holders = State.Battlefield.Select(State.GetCard)
            .Where(c => c.Id != card.Id && c.Counters.Values.Any(v => v > 0) && Matches(filter with { Controller = ControllerFilter.Any }, c, c.Controller, card, who)).ToList();
        if (holders.Count == 0) return;
        var picked = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"{card.Name}: remove all counters from any number of these", card.Id,
            holders.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, holders.Count, CardChoicePurpose.Keep));
        Require(picked.Distinct().Count() == picked.Count && picked.All(id => holders.Any(c => c.Id == id)), "Choose among the listed permanents.");
        int removed = 0;
        foreach (var holder in picked.Select(State.GetCard))
            foreach (var (kind, n) in holder.Counters.Where(kv => kv.Value > 0).ToList())
            {
                RemoveCountersFrom(holder, kind, n);
                removed += n;
            }
        if (removed > 0) PutCounters(card, CounterKind.PlusOnePlusOne, 2 * removed, who);
        await ResolvePendingCountersAsync();
    }
}
