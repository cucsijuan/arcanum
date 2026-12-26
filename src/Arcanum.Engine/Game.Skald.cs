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
/// Boast (rule 702.142), foretell given by permanents (702.143), {S} spent to cast spells, excess damage, counters halved for opponents,
/// permanents entering as copies of a chosen creature, and the effects in <see cref="SkaldEffect"/>.
/// </summary>
public sealed partial class Game
{
    // ------------------------------------------------------------------ boast (702.142)

    /// <summary>
    /// "Activate only if this creature attacked this turn and only once each turn" (twice, on its controller's turn, with "creatures you control
    /// can boast twice during each of your turns rather than once").
    /// </summary>
    private bool MayBoast(PlayerId player, Card source, int index) =>
        source.AttacksThisTurn > 0
        && source.ActivationsThisTurn.GetValueOrDefault(index) < (State.ActivePlayer == player
            && State.PermanentsControlledBy(player).Any(c => c.HasTextAbilities && c.Definition.YourCreaturesBoastTwice) ? 2 : 1);

    /// <summary>"Whenever you activate a boast ability."</summary>
    private void NoteBoast(PlayerId player, Card source)
    {
        foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller == player).ToList())
            foreach (var watching in abilities.Where(a => a.Trigger == TriggerEvent.YouActivateBoast))
                AddPending(observer.Id, watching, player, new TriggerInfo(source.Id, source.Version, player));
    }

    // ------------------------------------------------------------------ foretell (702.143)

    /// <summary>
    /// A card's foretell cost as it is foretold: its own, or its mana cost reduced by {N} from "each nonland card in your hand without foretell has
    /// foretell" (null for a card without a mana cost, which can then never be cast that way).
    /// </summary>
    private ManaCost? ForetellCostOf(Card card, PlayerId player) =>
        card.Definition.Foretell ?? (card.Definition.NoManaCost ? null
            : card.Definition.ManaCost.MinusGeneric(ForetellGranters(player).Select(g => g.Definition.HandCardsHaveForetell).DefaultIfEmpty(0).Max()));

    private List<Card> ForetellGranters(PlayerId player) =>
        State.PermanentsControlledBy(player).Where(c => c.HasTextAbilities && c.Definition.HandCardsHaveForetell > 0).ToList();

    /// <summary>"Foretelling cards from your hand … can be done on any player's turn."</summary>
    private bool ForetellsOnAnyTurn(PlayerId player) => State.PermanentsControlledBy(player).Any(c => c.HasTextAbilities && c.Definition.ForetellOnAnyTurn);

    /// <summary>"Each nonland card in your hand without foretell has foretell": the special action for each of them, worked out as the player's actions are listed.</summary>
    private void GrantHandForetell(Player player)
    {
        foreach (var card in player.Hand.Select(State.GetCard))
            card.GrantedAbilities.RemoveAll(a => a.GrantedBy is not null && a is ActivatedAbility { Cost.ExileFaceDown: true });
        if (ForetellGranters(player.Id) is not [var granter, ..]) return;
        foreach (var card in player.Hand.Select(State.GetCard).Where(c => !c.Is(CardType.Land) && c.Definition.Foretell is null).ToList())
            card.GrantedAbilities.Add(new ActivatedAbility
            {
                Cost = new AbilityCost(ManaCost.Parse("{2}")) { FromHand = true, ExileFaceDown = true },
                SpecialAction = true,
                ActivationCondition = new YourTurn(),
                Effects = Array.Empty<Effect>(),
                GrantedBy = granter.Id,
                Text = $"Foretell {ForetellCostOf(card, player.Id)?.ToString() ?? "(it has no mana cost)"}: pay {{2}} and exile this card from your hand face down.",
            });
    }

    // ------------------------------------------------------------------ cards in exile

    /// <summary>
    /// "You may cast spells from among cards in exile your opponents own with [kind] counters on them": the card can be cast through such a permanent
    /// of the player's.
    /// </summary>
    private bool OpponentsExiledCastable(Card card, PlayerId player) =>
        card.Zone == Zone.Exile && !card.Is(CardType.Land) && State.OpponentsOf(player).Contains(card.Owner)
        && State.PermanentsControlledBy(player).Any(c => c.HasTextAbilities && c.Definition.CastOpponentsExiledWithCounterSnow is { } kind && card.CounterCount(kind) > 0);

    /// <summary>
    /// The ways to pay a mana cost when "you may spend mana from snow sources as though it were mana of any color": each choice of colored symbols
    /// paid with mana from snow sources ({S} here), fewest first.
    /// </summary>
    private static IEnumerable<ManaCost> SnowForColors(ManaCost cost)
    {
        var colored = cost.Pips.Where(p => p != ManaType.Colorless).ToList();
        var seen = new HashSet<string>();
        for (int snow = 0; snow <= colored.Count; snow++)
            for (int mask = 0; mask < 1 << colored.Count; mask++)
            {
                if (System.Numerics.BitOperations.PopCount((uint)mask) != snow) continue;
                var kept = colored.Where((_, i) => (mask & 1 << i) == 0).ToList();
                if (!seen.Add(string.Concat(kept.OrderBy(p => p)))) continue;
                yield return snow == 0 ? cost : new ManaCost(cost.Generic + snow, kept.Concat(cost.Pips.Where(p => p == ManaType.Colorless)).ToList(), cost.Hybrid, cost.XCount)
                    { Phyrexian = cost.Phyrexian, MonoHybrid = cost.MonoHybrid, PendingGenericReduction = cost.PendingGenericReduction, Snow = cost.Snow + snow, ColorlessPaysColored = cost.ColorlessPaysColored };
            }
    }

    /// <summary>The abilities exiled cards gained as they were exiled, for as long as they stay that object there.</summary>
    private IEnumerable<(Card Card, IEnumerable<TriggeredAbility> Abilities)> ExiledObservers() =>
        State.ExiledCardAbilities.Where(a => State.GetCard(a.Card) is { Zone: Zone.Exile } c && c.Version == a.Version)
            .Select(a => (State.GetCard(a.Card), (IEnumerable<TriggeredAbility>)new[] { a.Ability }));

    /// <summary>
    /// "As this enters, you get an emblem with 'You may play cards exiled with [this], and you may spend mana as though it were mana of any color to
    /// cast those spells'": it keeps working once that permanent is gone, for the cards exiled with that object.
    /// </summary>
    private void GivePlayExiledEmblem(PlayerId owner, Card source, string name, string text, int sourceVersion)
    {
        var id = new CardId(State.Cards.Keys.Max(k => k.Value) + 1);
        State.Cards.Add(id, new Card(id, new CardDefinition { Name = name, IsEmblem = true, IsToken = true, ImageKey = source.PrintedDefinition.ImageKey, OracleText = text }, owner) { Zone = Zone.Command });
        State.Emblems.Add(id);
        State.ExiledWithPlayRights.Add(new ExiledWithPlayRight(source.Id, sourceVersion, owner, int.MaxValue, 0) { AnyColor = true });
        Emit(new EmblemCreated(id, owner));
    }

    /// <summary>Whether mana from snow sources matters to this payment ("for each {S} spent to cast this spell"): such sources are then suggested first.</summary>
    private bool CountsSnowMana(Player player, Card spell) =>
        spell.Zone is Zone.Stack or Zone.Hand or Zone.Exile or Zone.Graveyard or Zone.Library or Zone.Command
        && (spell.Definition.OracleText.Contains("{S} spent", StringComparison.Ordinal) || spell.Definition.OracleText.Contains("{S} was spent", StringComparison.Ordinal)
            || spell.Is(CardType.Creature) && State.PermanentsControlledBy(player.Id).Any(c => c.HasTextAbilities && c.Abilities.OfType<TriggeredAbility>().Any(a => a.Filter?.SnowManaOfItsColorsSpent == true)));

    // ------------------------------------------------------------------ counters

    /// <summary>"If an opponent would put one or more counters on a permanent or player, they put half that many instead, rounded down": how many such effects apply.</summary>
    private int CounterHalvings(PlayerId placedBy) =>
        State.OpponentsOf(placedBy).Sum(o => State.PermanentsControlledBy(o).Count(c => c.HasTextAbilities && c.Definition.HalvesCountersOpponentsPut));

    /// <summary>
    /// The counters a player gets after "twice that many" and "half that many" effects on the counters <paramref name="placedBy"/> puts. Where both
    /// apply, the player getting them would choose the order: the smaller result for poison, the larger one for the rest.
    /// </summary>
    private int PlayerCounters(PlayerId placedBy, int count, PlayerId receiver, bool poison = false)
    {
        if (count <= 0) return 0;
        int doublings = CountersYouPutDoublings(placedBy), halvings = CounterHalvings(placedBy);
        // "If you would get one or more counters, you get that many plus one of each of those kinds of counters instead."
        int plusOnes = State.PermanentsControlledBy(receiver).Count(c => c.HasTextAbilities && c.Definition.YourPlayerCountersPlusOne);
        if (!poison) return ((count + plusOnes) << doublings) >> halvings;
        count >>= halvings;
        return count == 0 ? 0 : (count << doublings) + plusOnes;
    }

    // ------------------------------------------------------------------ excess damage (120.4a)

    /// <summary>The excess damage permanents were dealt in the damage event being applied: all of it, and the noncombat part.</summary>
    private readonly Dictionary<(CardId Card, int Version), (int Any, int Noncombat)> _excessDealt = new();

    private void NoteExcess(Card target, int excess, bool combat)
    {
        if (excess <= 0) return;
        var before = _excessDealt.GetValueOrDefault((target.Id, target.Version));
        _excessDealt[(target.Id, target.Version)] = (before.Any + excess, before.Noncombat + (combat ? 0 : excess));
    }

    /// <summary>"Whenever a [filter] is dealt excess [noncombat] damage": once for each permanent of the damage event.</summary>
    private void QueueExcess()
    {
        foreach (var ((id, version), (any, noncombat)) in _excessDealt.ToList())
        {
            var target = State.GetCard(id);
            QueueObservers(TriggerEvent.ExcessDamage, target, target.Controller, new TriggerInfo(id, version, target.Controller, any));
            if (noncombat > 0) QueueObservers(TriggerEvent.ExcessNoncombatDamage, target, target.Controller, new TriggerInfo(id, version, target.Controller, noncombat));
        }
        _excessDealt.Clear();
    }

    // ------------------------------------------------------------------ entering as copies of the chosen creature

    /// <summary>"The next time one or more creatures or planeswalkers enter this turn, they enter as copies": the waiting effects used by what is entering now.</summary>
    private readonly List<(CardId Card, int Version, int Turn, int Id)> _nextCopiesUsed = new();

    private IEnumerable<(CardId Card, int Version, int Turn, int Id)> NextCopiesFor(CardDefinition entering) =>
        (entering.Types & (CardType.Creature | CardType.Planeswalker)) == 0 ? Array.Empty<(CardId, int, int, int)>()
            : State.NextEnteringAreCopies.Where(n => n.Turn == State.TurnNumber).ToList();

    /// <summary>The chosen creature's copiable values, as it last existed on the battlefield once it's gone (rule 707.2).</summary>
    private CardDefinition CopiedByNext(Card entering, (CardId Card, int Version, int Turn, int Id) next)
    {
        var model = State.GetCard(next.Card);
        var values = model.Version == next.Version ? model.CopiableDefinition : model.LastKnownOf(next.Version)?.CopiableValues ?? model.Definition;
        return values with { IsToken = entering.PrintedDefinition.IsToken, Foil = entering.PrintedDefinition.Foil };
    }

    /// <summary>Those effects are used up once everything entering at the same time has entered.</summary>
    private void UseNextCopies(IEnumerable<(CardId Card, int Version, int Turn, int Id)> used)
    {
        if (_enteringTogether is null) foreach (var next in used.ToList()) State.NextEnteringAreCopies.Remove(next);
        else _nextCopiesUsed.AddRange(used.Where(u => !_nextCopiesUsed.Contains(u)));
    }

    /// <summary>What a card put onto the battlefield as an Aura is there ("It's an Aura enchantment with …").</summary>
    private (CardId Card, CardDefinition Aura)? _enteringAsAura;

    // ------------------------------------------------------------------ effects

    private async Task ApplySkaldAsync(SkaldEffect effect, EffectContext ctx)
    {
        var you = ctx.Controller;
        switch (effect)
        {
            case RedirectYourCreaturesDamageTo redirect:
                foreach (var chosen in CardsFor(redirect.What, ctx).Where(c => c.Zone == Zone.Battlefield).Take(1).ToList())
                    State.RedirectCreaturesUntilYourNextTurn.Add((you, chosen.Id, chosen.Version));
                break;
            case NextEnteringAreCopiesOf next:
                foreach (var chosen in CardsFor(next.What, ctx).Take(1).ToList())
                {
                    State.NextEnteringAreCopies.Add((chosen.Id, chosen.Version, State.TurnNumber, State.NextEnteringAreCopies.Select(n => n.Id).DefaultIfEmpty(0).Max() + 1));
                    Emit(new ChoiceMade(ctx.Source.Id, $"the next creatures or planeswalkers to enter this turn enter as copies of {chosen.Name}"));
                }
                break;
            case ExileSelfGaining gaining:
            {
                if (!SourceOnBattlefield(ctx)) break;
                await MoveCardAsync(ctx.Source.Id, Zone.Exile);
                if (ctx.Source.Zone == Zone.Exile && !ctx.Source.Definition.IsToken)
                    State.ExiledCardAbilities.Add((ctx.Source.Id, ctx.Source.Version, gaining.Ability));
                break;
            }
            case CounterOnExiledSelfOrReturn voyage:
            {
                var card = ctx.Source;
                if (card.Zone != Zone.Exile || card.Version != (ctx.SourceVersion ?? card.Version)) break; // it left exile since: a new object
                if (await ControllerOf(you).ChooseYesNoAsync(ViewFor(you), new YesNoRequest(voyage.Question, card.Id)))
                {
                    if (CountersAfterReplacements(card, voyage.Kind, 1, you) is { } put) PlaceCounters(card, voyage.Kind, put, you);
                    break;
                }
                int count = card.CounterCount(voyage.Kind);
                await MoveCardAsync(card.Id, Zone.Battlefield, controller: you,
                    withCounters: count > 0 ? new List<(CounterKind, int)> { (CounterKind.PlusOnePlusOne, count) } : null);
                if (count > 0) await ApplyAsync(new DrawCards(new Quantity(count), Subject.You), ctx);
                break;
            }
            case ExileAnyNumberUntilLeaves any:
            {
                if (!SourceOnBattlefield(ctx)) break;
                var options = State.PermanentsControlledBy(you).Where(c => Matches(any.Filter, c, c.Controller, ctx.Source, you)).ToList();
                if (options.Count == 0) break;
                var picked = await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest($"{ctx.Source.Name}: you may exile any number of these until it leaves the battlefield",
                    ctx.Source.Id, options.Select(c => ViewBuilder.Card(State, c.Id, you)).ToList(), 0, options.Count, CardChoicePurpose.Sacrifice));
                Require(picked.Distinct().Count() == picked.Count && picked.All(id => options.Any(c => c.Id == id)), "Choose among the listed permanents.");
                ctx.Results.Chosen.Clear();
                ctx.Results.Chosen.AddRange(picked);
                if (picked.Count > 0) await ApplyAsync(new ExileUntilSourceLeaves(new Subject(SubjectKind.Chosen)), ctx);
                break;
            }
            case EachOpponentRevealsExileUntilLeaves reveals:
            {
                bool there = SourceOnBattlefield(ctx);
                var picks = new List<CardId>();
                foreach (var opponent in State.ApnapOrder().Where(State.OpponentsOf(you).Contains).ToList())
                {
                    var hand = State.GetPlayer(opponent).Hand.ToList();
                    Emit(new HandRevealed(opponent, hand, Chooser: you));
                    var options = hand.Where(id => Matches(reveals.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), opponent, ctx.Source, you)).ToList();
                    if (options.Count == 0 || !there) continue; // with its source gone nothing is exiled (rule 610.3c)
                    var pick = await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest($"{ctx.Source.Name}: choose a card to exile from {State.GetPlayer(opponent).Name}'s hand",
                        ctx.Source.Id, options.Select(id => ViewBuilder.Card(State, id, you, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Discard));
                    Require(pick.Count == 1 && options.Contains(pick[0]), "Choose one of the cards.");
                    picks.Add(pick[0]);
                }
                BeginSimultaneous();
                foreach (var id in picks)
                {
                    await MoveCardAsync(id, Zone.Exile);
                    var exiled = State.GetCard(id);
                    if (exiled.Zone != Zone.Exile) continue;
                    exiled.ExiledWith = (ctx.Source.Id, ctx.Source.Version);
                    ctx.Results.Exiled.Add(id);
                    State.LinkedExiles.Add(new LinkedExile(ctx.Source.Id, ctx.Source.Version, id, exiled.Version) { ToHand = true });
                }
                EndSimultaneous();
                break;
            }
            case CopyChosenWithDifferentNames copies:
            {
                var chosen = new List<CardId>();
                while (true)
                {
                    var left = State.PermanentsControlledBy(you).Where(c => !chosen.Contains(c.Id) && Matches(copies.Filter, c, c.Controller, ctx.Source, you)
                        && chosen.All(id => State.GetCard(id).Name != c.Name)).ToList();
                    if (left.Count == 0) break;
                    var pick = await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest($"{ctx.Source.Name}: choose a token to copy ({chosen.Count} chosen so far, or none to stop)",
                        ctx.Source.Id, left.Select(c => ViewBuilder.Card(State, c.Id, you)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
                    Require(pick.Count <= 1 && pick.All(id => left.Any(c => c.Id == id)), "Choose one of them, or none.");
                    if (pick.Count == 0) break;
                    chosen.Add(pick[0]);
                }
                BeginEnteringTogether();
                foreach (var original in chosen.Select(State.GetCard).ToList())
                {
                    var (copied, backFaceUp) = CopiableForToken(original);
                    ctx.Results.Created.AddRange((await CreateTokenEventAsync(you, copied with { IsToken = true }, 1, false, ctx.Source, backFaceUp)).Originals);
                }
                EndEnteringTogether();
                break;
            }
            case AddManaOfTwoColors two:
            {
                var colors = new[] { ManaType.White, ManaType.Blue, ManaType.Black, ManaType.Red, ManaType.Green };
                var picked = new List<ManaType>();
                for (int n = 0; n < 2; n++)
                {
                    var left = colors.Where(c => !picked.Contains(c)).ToList();
                    int i = await ControllerOf(you).ChooseOptionAsync(ViewFor(you), new OptionRequest(
                        n == 0 ? $"{ctx.Source.Name}: add {two.Each} mana of which color?" : $"{ctx.Source.Name}: and {two.Each} mana of which other color?", ctx.Source.Id,
                        left.Select(c => c.ToString()).ToList(), OptionKind.Color));
                    Require(i >= 0 && i < left.Count, "Choose one of the colors.");
                    picked.Add(left[i]);
                }
                foreach (var type in picked.SelectMany(p => Enumerable.Repeat(p, two.Each)))
                {
                    State.GetPlayer(you).ManaPool.AddSpecial(new ManaUnit(type, ctx.Source.Id, two.OnlyFor, false, ManaRider.None) { Snow = (ctx.Source.Supertypes & Supertype.Snow) != 0 });
                    Emit(new ManaAdded(you, type, ctx.Source.Id));
                }
                ManaPoolChanged();
                break;
            }
            case ShuffleChosenFromEachGraveyard shuffled:
            {
                var perOwner = new List<(PlayerId Owner, IReadOnlyList<CardId> Cards)>();
                foreach (var owner in State.ApnapOrder().ToList())
                {
                    var graveyard = State.GetPlayer(owner).Graveyard.ToList();
                    int n = Math.Min(shuffled.Count, graveyard.Count);
                    if (n == 0) continue;
                    var pick = n == graveyard.Count ? graveyard : await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest(
                        $"{ctx.Source.Name}: choose {n} cards in {State.GetPlayer(owner).Name}'s graveyard to shuffle into their library", ctx.Source.Id,
                        graveyard.Select(id => ViewBuilder.Card(State, id, you, reveal: true)).ToList(), n, n, CardChoicePurpose.Keep));
                    Require(pick.Count == n && pick.Distinct().Count() == n && pick.All(graveyard.Contains), $"Choose {n} of the cards.");
                    perOwner.Add((owner, pick));
                }
                BeginSimultaneous();
                foreach (var id in perOwner.SelectMany(p => p.Cards)) await MoveCardAsync(id, Zone.Library);
                EndSimultaneous();
                foreach (var (owner, _) in perOwner) Shuffle(State.GetPlayer(owner));
                break;
            }
            case LookAtTopMayGraveyard look:
                foreach (var owner in PlayersFor(look.Who, ctx).ToList())
                {
                    var library = State.GetPlayer(owner).Library;
                    if (library.Count == 0) continue;
                    var top = library[0];
                    Look(you, new[] { top });
                    Emit(new LookedAtTop(you, 1, 0, Scry: false));
                    if (await ControllerOf(you).ChooseYesNoAsync(ViewFor(you), new YesNoRequest($"Put {State.GetCard(top).Name} into {State.GetPlayer(owner).Name}'s graveyard?", top)))
                        await MoveCardAsync(top, Zone.Graveyard);
                }
                break;
            case ExileDyingPermanentsAndReturn:
                State.DyingPermanentsReturn.Add((you, State.TurnNumber));
                break;
            case ForetellFromHand foretelling:
            {
                var hand = State.GetPlayer(you).Hand.ToList();
                if (hand.Count == 0) break;
                var pick = hand.Count == 1 ? hand : await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest($"{ctx.Source.Name}: exile a card from your hand face down (it becomes foretold)",
                    ctx.Source.Id, hand.Select(id => ViewBuilder.Card(State, id, you)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(pick.Count == 1 && hand.Contains(pick[0]), "Choose a card from your hand.");
                var card = State.GetCard(pick[0]);
                var cost = card.Definition.NoManaCost ? null : card.Definition.ManaCost.MinusGeneric(foretelling.Reduction);
                await MoveCardAsync(card.Id, Zone.Exile, faceDown: true);
                if (card.Zone != Zone.Exile) break;
                card.KnownTo.Add(card.Owner);
                card.ForetoldTurn = State.TurnNumber;
                card.ForetoldCost = cost;
                Emit(new ChoiceMade(ctx.Source.Id, $"{State.GetPlayer(you).Name} exiled a card face down; it became foretold"));
                break;
            }
            case DrawUpToLargestHand:
            {
                int most = State.LivingPlayers.Max(p => p.Hand.Count);
                foreach (var (player, missing) in State.ApnapOrder().Select(p => (p, most - State.GetPlayer(p).Hand.Count)).Where(p => p.Item2 > 0).ToList())
                    await ApplyAsync(new DrawCards(new Quantity(missing), new Subject(SubjectKind.FixedPlayer) { Player = player }), ctx);
                break;
            }
            case ChooseACardType:
            {
                var types = new[] { CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Instant, CardType.Kindred, CardType.Land, CardType.Planeswalker, CardType.Sorcery };
                int i = await ControllerOf(you).ChooseOptionAsync(ViewFor(you), new OptionRequest($"{ctx.Source.Name}: choose a card type", ctx.Source.Id, types.Select(t => t.ToString()).ToList(), OptionKind.Other));
                Require(i >= 0 && i < types.Length, "Choose a card type.");
                ctx.Source.ChosenType = types[i].ToString();
                Emit(new ChoiceMade(ctx.Source.Id, types[i].ToString()));
                break;
            }
            case EquipmentOntoCreated:
                foreach (var host in ctx.Results.Created.Select(State.GetCard).Where(h => h.Zone == Zone.Battlefield).ToList())
                {
                    var options = State.PermanentsControlledBy(you).Where(c => c.HasSubtype("Equipment") && c.AttachedTo != host.Id && host.IsCreature && MayBeAttachedTo(c, host) && !ProtectedFrom(host, c)).ToList();
                    if (options.Count == 0) continue;
                    var pick = await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest($"You may attach an Equipment you control to {host.Name}", ctx.Source.Id,
                        options.Select(c => ViewBuilder.Card(State, c.Id, you)).ToList(), 0, 1, CardChoicePurpose.Keep));
                    Require(pick.Count <= 1 && pick.All(id => options.Any(c => c.Id == id)), "Choose one of the Equipment.");
                    if (pick.Count == 0) continue;
                    var equipment = State.GetCard(pick[0]);
                    BecomeAttached(equipment, host.Id);
                    await ChooseCopiedOnAttachAsync(equipment);
                }
                break;
            case MillThenCastDifferentNamed trickery:
            {
                var spell = ctx.TargetAt(0)?.Card is { } spellId ? State.GetCard(spellId) : null;
                string name = spell is null ? "" : spell.Zone == Zone.Stack ? spell.Name : spell.LastStackName ?? spell.Name;
                int count = Rng.Next(trickery.UpTo) + 1;
                Emit(new ChoiceMade(ctx.Source.Id, $"{count} chosen at random"));
                foreach (var who in PlayersFor(trickery.Who, ctx).ToList())
                {
                    await ApplyAsync(new Mill(new Quantity(count), new Subject(SubjectKind.FixedPlayer) { Player = who }), ctx);
                    var player = State.GetPlayer(who);
                    var exiled = new List<CardId>();
                    CardId? hit = null;
                    while (player.Library.Count > 0 && hit is null)
                    {
                        var top = player.Library[0];
                        await MoveCardAsync(top, Zone.Exile);
                        exiled.Add(top);
                        if (State.GetCard(top) is { Zone: Zone.Exile } card && !card.Is(CardType.Land) && card.Name != name) hit = top;
                    }
                    if (hit is { } found && CastableFreeNow(State.GetCard(found), who)
                        && await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"Cast {State.GetCard(found).Name} without paying its mana cost?", found)))
                        await CastNowWithoutPayingAsync(player, found);
                    var rest = exiled.Where(id => State.GetCard(id).Zone == Zone.Exile).ToList();
                    Rng.Shuffle(rest);
                    foreach (var id in rest) await MoveCardAsync(id, Zone.Library, toBottom: true);
                    PlacedInUnseenOrder(rest, null);
                }
                break;
            }
            case CastFreeFromHandGraveyardOrExile free:
            {
                var player = State.GetPlayer(you);
                var options = player.Hand.Concat(player.Graveyard).Concat(player.Exile.Where(id => State.GetCard(id) is var c && (!c.FaceDown || c.IsVisibleTo(you)))).Select(State.GetCard)
                    .Where(c => !c.Is(CardType.Land) && Matches(free.Filter with { Controller = ControllerFilter.Any }, c, you, ctx.Source, you) && CastableFreeNow(c, you)).ToList();
                if (options.Count == 0) break;
                var pick = await ControllerOf(you).ChooseCardsAsync(ViewFor(you), new CardChoiceRequest($"{ctx.Source.Name}: you may cast one of these without paying its mana cost", ctx.Source.Id,
                    options.Select(c => ViewBuilder.Card(State, c.Id, you, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
                Require(pick.Count <= 1 && pick.All(id => options.Any(c => c.Id == id)), "Choose one of the listed cards.");
                if (pick.Count == 1) await CastNowWithoutPayingAsync(player, pick[0]);
                break;
            }
            case ReturnSelfAsAura aura:
            {
                var card = ctx.Source;
                // The card in the graveyard it was put into as it died, not a later object (rule 400.7).
                if (card.Zone != Zone.Graveyard || card.PrintedDefinition.IsToken || !IsSourceObject(ctx)) break;
                var enchantment = card.Definition with
                {
                    Types = CardType.Enchantment, Subtypes = new[] { "Aura" }, EnchantTarget = aura.Enchant, Power = null, Toughness = null,
                    Abilities = card.Definition.Abilities.Concat(aura.Abilities).ToList(),
                    OracleText = $"Enchant {aura.Enchant.Text}\n{string.Join("\n", card.Definition.Abilities.Concat(aura.Abilities).Select(a => a.Text).Where(t => t.Length > 0))}",
                };
                _enteringAsAura = (card.Id, enchantment);
                try { await MoveCardAsync(card.Id, Zone.Battlefield, controller: you); }
                finally { _enteringAsAura = null; }
                break;
            }
            default:
                throw new InvalidOperationException($"Unhandled effect {effect.GetType().Name}.");
        }
    }
}
