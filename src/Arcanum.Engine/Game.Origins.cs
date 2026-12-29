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
/// Effects and rules first needed by one set's cards: sweeping hands, graveyards and permanents into libraries, casting
/// revealed cards while an effect resolves, naming a card and searching every zone for it, names that can't be cast, quantities
/// about the affected or revealed object, and mana abilities that remove any number of counters.
/// </summary>
public sealed partial class Game
{
    private async Task ApplyOriginsAsync(OriginsEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case ShuffleIntoLibraries s:
                await ShuffleIntoLibrariesAsync(s, ctx);
                break;
            case EachPutsFromHand ep:
                await EachPutsFromHandAsync(ep, ctx);
                break;
            case RevealTopCastFree rc:
                await RevealTopCastFreeAsync(rc, ctx);
                break;
            case NameThenExileFromAllZones ne:
                await NameThenExileFromAllZonesAsync(ne, ctx);
                break;
            case AtNextCombatThisTurn { About: null } unrelated: // "at the beginning of the next combat phase this turn, target creature …"
                State.AtNextCombatThisTurn.Add((new DelayedTrigger(ctx.Source.Id, unrelated.Ability, ctx.Controller, 0)
                {
                    SourceVersion = ExpectedSourceVersion(ctx), SourceTransforms = ctx.Source.TransformCount,
                    AboutBatch = unrelated.AboutAll is { } aboutAll ? CardsFor(aboutAll, ctx).Distinct().Select(c => (c.Id, c.Version)).ToList() : null,
                }, unrelated.AnyTurn ? AnyTurn : State.TurnNumber));
                break;
            case AtEndOfCombatDelayed { About: { } endOfCombatAbout } aboutEndOfCombat:
                foreach (var card in CardsFor(endOfCombatAbout, ctx).Where(c => c.Zone == Zone.Battlefield).ToList()) // a creature that left is a new object (rule 400.7)
                    State.AtEndOfCombat.Add(new DelayedTrigger(ctx.Source.Id, aboutEndOfCombat.Ability, ctx.Controller, 0)
                    {
                        SourceVersion = ExpectedSourceVersion(ctx), SourceTransforms = ctx.Source.TransformCount, AboutCard = (card.Id, card.Version),
                    });
                break;
            case AtEndOfCombatDelayed endOfCombat:
                State.AtEndOfCombat.Add(new DelayedTrigger(ctx.Source.Id, endOfCombat.Ability, ctx.Controller, 0)
                {
                    AboutBatch = endOfCombat.AboutAll is { } aboutAllEnd ? CardsFor(aboutAllEnd, ctx).Distinct().Select(c => (c.Id, c.Version)).ToList() : null,
                    OnlyOnTurn = endOfCombat.ThisTurn ? State.TurnNumber : null,
                    SourceVersion = ExpectedSourceVersion(ctx), SourceTransforms = ctx.Source.TransformCount,
                });
                break;
            case AtNextCombatThisTurn { About: { } about } next:
                foreach (var card in CardsFor(about, ctx).Where(c => c.Zone == Zone.Battlefield).ToList()) // a creature that left is a new object (rule 400.7)
                    State.AtNextCombatThisTurn.Add((new DelayedTrigger(ctx.Source.Id, next.Ability, ctx.Controller, 0)
                    {
                        SourceVersion = ExpectedSourceVersion(ctx), SourceTransforms = ctx.Source.TransformCount, AboutCard = (card.Id, card.Version),
                    }, State.TurnNumber));
                break;
            default:
                throw new NotSupportedException($"Effect {effect.GetType().Name} is not implemented.");
        }
    }

    /// <summary>The players a "each player …" effect reaches, in turn order (rule 101.4).</summary>
    private List<PlayerId> InTurnOrder(Subject who, EffectContext ctx)
    {
        var reached = PlayersFor(who, ctx).ToList();
        return State.ApnapOrder().Where(reached.Contains).ToList();
    }

    private async Task ShuffleIntoLibrariesAsync(ShuffleIntoLibraries s, EffectContext ctx)
    {
        var players = InTurnOrder(s.Who, ctx);
        // What each player puts into their library: cards from their hand and/or graveyard, permanents they own (wherever they are
        // controlled, tokens included).
        var moving = players.ToDictionary(p => p, p =>
        {
            var player = State.GetPlayer(p);
            var ids = new List<CardId>();
            if (s.Hand) ids.AddRange(player.Hand);
            if (s.Graveyard) ids.AddRange(player.Graveyard);
            if (s.Permanents) ids.AddRange(State.Battlefield.Where(b => State.GetCard(b).Owner == p
                && (s.PermanentFilter is not { } pf || Matches(pf with { Controller = ControllerFilter.Any }, State.GetCard(b), State.GetCard(b).Controller, ctx.Source, ctx.Controller))));
            ids.RemoveAll(id => _notShuffledAway.Contains((id, State.GetCard(id).Version)));
            return ids.Select(id => (Id: id, From: State.GetCard(id).Zone, State.GetCard(id).Version)).ToList();
        });
        var all = moving.Values.SelectMany(x => x).ToList();
        // One event: the choices among replacement effects are made first, then everything moves at once.
        await PlanMovesAsync(all.Select(x => x.Id), Zone.Library);
        BeginSimultaneous();
        foreach (var (id, from, version) in all)
            if (State.GetCard(id) is var card && card.Zone == from && card.Version == version) await MoveCardAsync(id, Zone.Library);
        EndSimultaneous();
        foreach (var p in players) Shuffle(State.GetPlayer(p));
        // "Then draws that many cards": as many as they shuffled into their library this way, tokens counted.
        if (s.DrawThatMany)
            foreach (var p in players)
                if (moving[p].Count > 0) await DrawAsync(p, moving[p].Count);
        if (s.RevealCreatureIfNontokenShuffled)
        {
            var found = new List<(PlayerId Player, CardId Card)>();
            foreach (var p in players.Where(p => moving[p].Any(x => !State.GetCard(x.Id).PrintedDefinition.IsToken && State.GetCard(x.Id).Zone == Zone.Library)))
            {
                var player = State.GetPlayer(p);
                var revealed = new List<CardId>();
                CardId? hit = null;
                foreach (var id in player.Library.ToList())
                {
                    revealed.Add(id);
                    if (State.GetCard(id).Definition.Types.HasFlag(CardType.Creature)) { hit = id; break; }
                }
                if (revealed.Count > 0) { RevealToAll(revealed); Emit(new CardsRevealed(p, revealed)); }
                if (hit is { } creature) found.Add((p, creature));
                var rest = revealed.Where(id => id != hit).ToList();
                Rng.Shuffle(rest);
                foreach (var id in rest) { player.Library.Remove(id); player.Library.Add(id); }
            }
            // Each player's creature enters at the same time.
            BeginEnteringTogether();
            foreach (var (p, id) in found)
                if (State.GetCard(id).Zone == Zone.Library) await MoveCardAsync(id, Zone.Battlefield, controller: p);
            EndEnteringTogether();
        }
    }

    private async Task EachPutsFromHandAsync(EachPutsFromHand ep, EffectContext ctx)
    {
        // Each player chooses in turn order, then all the chosen cards enter at the same time (rule 101.4).
        var chosen = new List<(PlayerId Player, CardId Card)>();
        foreach (var p in InTurnOrder(ep.Who, ctx))
        {
            var options = State.GetPlayer(p).Hand.Select(State.GetCard)
                .Where(c => Matches(ep.Filter with { Controller = ControllerFilter.Any }, c, p, ctx.Source, p)).ToList();
            if (options.Count == 0) continue;
            int most = ep.Max > 0 ? Math.Min(ep.Max, options.Count) : options.Count;
            var pick = await ControllerOf(p).ChooseCardsAsync(ViewFor(p), new CardChoiceRequest(ep.Max == 1 ? $"{ctx.Source.Name}: you may put one onto the battlefield"
                    : ep.Max > 1 ? $"{ctx.Source.Name}: put up to {ep.Max} onto the battlefield" : $"{ctx.Source.Name}: put any number onto the battlefield", ctx.Source.Id,
                options.Select(c => ViewBuilder.Card(State, c.Id, p)).ToList(), 0, most, CardChoicePurpose.ToBattlefield));
            Require(pick.Count <= most, $"Choose at most {most}.");
            Require(pick.Distinct().Count() == pick.Count && pick.All(id => options.Any(c => c.Id == id)), "Choose among the listed cards in your hand.");
            chosen.AddRange(pick.Select(id => (p, id)));
        }
        BeginEnteringTogether();
        foreach (var (p, id) in chosen)
            if (State.GetCard(id).Zone == Zone.Hand) await MoveCardAsync(id, Zone.Battlefield, controller: p);
        EndEnteringTogether();
    }

    private async Task RevealTopCastFreeAsync(RevealTopCastFree rc, EffectContext ctx)
    {
        var caster = State.GetPlayer(ctx.Controller);
        // Spell mastery and the like are checked as the spell resolves.
        int casts = rc.MoreCastsIf is { } more && HoldsIn(more, ctx) ? rc.MoreCasts : rc.Casts;
        if (rc.OncePerTurn && ctx.Source.DoneThisTurn.Contains(rc)) casts = 0; // only once each turn
        foreach (var p in InTurnOrder(rc.Whose, ctx))
        {
            var library = State.GetPlayer(p).Library;
            var revealed = library.Take(rc.CountFrom is { } countFrom ? Math.Max(0, Eval(countFrom, ctx)) : rc.Count).ToList();
            if (revealed.Count == 0) continue;
            var zone = Zone.Library;
            if (rc.ExileRestToBottom)
            {
                BeginSimultaneous();
                foreach (var id in revealed) await MoveCardAsync(id, Zone.Exile);
                EndSimultaneous();
                zone = Zone.Exile;
            }
            else if (rc.Look) Look(ctx.Controller, revealed);
            else Emit(new CardsRevealed(p, revealed));
            // Cast while this resolves, from among the revealed cards still in the library (rule 608.2g): timing doesn't matter,
            // everything else about casting does (targets, "can't cast" effects, additional costs).
            var backedOut = new HashSet<CardId>();
            for (int cast = 0; cast < casts;)
            {
                var castable = revealed.Select(State.GetCard)
                    .Where(c => c.Zone == zone && !backedOut.Contains(c.Id) && !c.Is(CardType.Land)
                                && Matches(rc.Filter with { Controller = ControllerFilter.Any }, c, p, ctx.Source, ctx.Controller) && CastableFreeNow(c, ctx.Controller))
                    .ToList();
                if (castable.Count == 0) break;
                int left = casts - cast;
                var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller), new CardChoiceRequest(
                    $"{ctx.Source.Name}: you may cast {(left == 1 ? "a spell" : $"up to {left} spells")} from among the revealed cards without paying {(left == 1 ? "its mana cost" : "their mana costs")}",
                    ctx.Source.Id, castable.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: true)).ToList(), 0, 1, CardChoicePurpose.ToBattlefield));
                if (pick.Count == 0) break;
                Require(pick.Count == 1 && castable.Any(c => c.Id == pick[0]), "Choose one of the revealed cards.");
                if (await CastNowWithoutPayingAsync(caster, pick[0]))
                {
                    cast++;
                    if (rc.OncePerTurn) ctx.Source.DoneThisTurn.Add(rc);
                }
                else backedOut.Add(pick[0]);
            }
            if (rc.ExileRestToBottom)
            {
                var rest = revealed.Where(id => State.GetCard(id).Zone == Zone.Exile).ToList();
                Rng.Shuffle(rest);
                foreach (var id in rest) await MoveCardAsync(id, Zone.Library, toBottom: true);
            }
            // "Then that player puts the rest into their graveyard."
            if (rc.RestToGraveyard)
            {
                var rest = revealed.Where(id => State.GetCard(id).Zone == Zone.Library).ToList();
                BeginSimultaneous();
                foreach (var id in rest) await MoveCardAsync(id, Zone.Graveyard);
                EndSimultaneous();
            }
        }
    }

    /// <summary>Whether the player could cast the card now without paying its mana cost, as part of a resolving effect.</summary>
    private bool CastableFreeNow(Card card, PlayerId caster)
    {
        bool added = _castFree.Add(card.Id);
        try { return !SpellsForbidden(caster) && CanBeCastAnyFace(card, caster); }
        finally { if (added) _castFree.Remove(card.Id); }
    }

    private async Task NameThenExileFromAllZonesAsync(NameThenExileFromAllZones ne, EffectContext ctx)
    {
        var who = ctx.Controller;
        string name;
        var moreNames = new List<string>();
        IEnumerable<PlayerId> searched;
        if (ne.FromTargetPermanent)
        {
            // The target permanent is exiled; its name (as it last existed) is searched for in its controller's zones.
            var aimed = CardsFor(ne.Whose, ctx).FirstOrDefault(c => c.Zone == Zone.Battlefield);
            if (aimed is null) return;
            name = aimed.Name;
            var controller = aimed.Controller;
            await MoveCardAsync(aimed.Id, Zone.Exile);
            if (aimed.Zone == Zone.Exile) ctx.Results.Exiled.Add(aimed.Id);
            searched = new[] { controller };
        }
        else if (ne.FromExiled)
        {
            // "Search that player's graveyard, hand, and library": the player the ability is about, for the exiled card's name.
            if (ctx.Results.Exiled.Count == 0) return;
            name = State.GetCard(ctx.Results.Exiled[^1]).Name;
            // "For each card exiled this way, search …": every name among them.
            moreNames = ctx.Results.Exiled.Select(id => State.GetCard(id).Name).Where(n => n != name).Distinct().ToList();
            searched = InTurnOrder(ne.Whose, ctx);
        }
        else if (ne.FromRevealedHand)
        {
            if (InTurnOrder(ne.Whose, ctx).Cast<PlayerId?>().FirstOrDefault() is not { } revealer) return;
            var revealedHand = State.GetPlayer(revealer).Hand.ToList();
            Emit(new HandRevealed(revealer, revealedHand, Chooser: who));
            var choosableCards = revealedHand.Where(id => Matches(ne.NameFilter with { Controller = ControllerFilter.Any }, State.GetCard(id), revealer, ctx.Source, who)).ToList();
            if (choosableCards.Count == 0) return;
            var picked = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Choose a card from {State.GetPlayer(revealer).Name}'s hand", ctx.Source.Id,
                choosableCards.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Discard));
            Require(picked.Count == 1 && choosableCards.Contains(picked[0]), "Choose among the revealed cards.");
            Emit(new ChosenFromHand(who, revealer, picked.ToList()));
            name = State.GetCard(picked[0]).Name;
            searched = new[] { revealer };
        }
        else if (ne.FromTargetSpell)
        {
            if (ctx.ChosenAt(0)?.Card is not { } spellCard) return;
            name = State.GetCard(spellCard).Name;
            searched = new[] { ControllerOrLastKnown(State.GetCard(spellCard), ctx.ChosenVersionAt(0)) };
        }
        else if (ne.FromTargetGraveyardCard)
        {
            var chosen = CardsFor(ne.Whose, ctx).FirstOrDefault(c => c.Zone == Zone.Graveyard);
            if (chosen is null) return;
            name = chosen.Name;
            searched = new[] { chosen.Owner };
            if (ne.ExileTargetFirst)
            {
                await MoveCardAsync(chosen.Id, Zone.Exile);
                if (chosen.Zone == Zone.Exile) ctx.Results.Exiled.Add(chosen.Id);
            }
        }
        else if (ne.FromOpponentsGraveyardCard)
        {
            // "Exile a card from an opponent's graveyard": chosen, not targeted; its name is the one searched for, in its owner's zones.
            var graveyardCards = State.OpponentsOf(who).SelectMany(o => State.GetPlayer(o).Graveyard).ToList();
            if (graveyardCards.Count == 0) return;
            var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                $"{ctx.Source.Name}: exile a card from an opponent's graveyard", ctx.Source.Id,
                graveyardCards.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Keep));
            Require(pick.Count == 1 && graveyardCards.Contains(pick[0]), "Choose a card in an opponent's graveyard.");
            var first = State.GetCard(pick[0]);
            name = first.Name;
            await MoveCardAsync(first.Id, Zone.Exile);
            if (first.Zone == Zone.Exile) ctx.Results.Exiled.Add(first.Id);
            Emit(new ChoiceMade(ctx.Source.Id, name));
            searched = new[] { first.Owner };
        }
        else
        {
            // "Choose a [creature] card name" (rule 201.3): any such card's name, not only those in the game.
            var names = NamesOfCardsMatching(who, ne.NameFilter);
            if (names.Count == 0) return;
            int i = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{ctx.Source.Name}: choose a card name", ctx.Source.Id, names, OptionKind.CardName));
            Require(i >= 0 && i < names.Count, "Choose one of the names.");
            name = names[i];
            Emit(new ChoiceMade(ctx.Source.Id, name));
            searched = InTurnOrder(ne.Whose, ctx);
            if (ne.DamagePerRevealed > 0)
                foreach (var shown in InTurnOrder(ne.Whose, ctx))
                {
                    var revealed = State.GetPlayer(shown).Hand.ToList();
                    Emit(new HandRevealed(shown, revealed));
                    if (revealed.Count(id => HasName(State.GetCard(id), name)) is > 0 and var named)
                        await DealDamageAsync(ctx.Source, null, shown, named * ne.DamagePerRevealed);
                }
        }
        foreach (var p in searched)
        {
            int fromHand = 0;
            var player = State.GetPlayer(p);
            // Searching a hand and a library: the searcher sees them (rule 701.19); a graveyard is public anyway.
            if (player.Hand.Count > 0) Emit(new HandLookedAt(who, p, player.Hand.ToList()));
            Look(who, player.Hand);
            bool canSearch = await BeginSearchAsync(who, player, ctx.Source.Id);
            var namesakes = player.Graveyard.Concat(player.Hand).Concat(canSearch ? SearchedCards(player) : new List<CardId>())
                .Where(id => HasName(State.GetCard(id), name) || moreNames.Any(n => HasName(State.GetCard(id), n))).ToList();
            // "All cards with the same name": the public graveyard's namesakes are all found.
            var forced = ne.All ? namesakes.Where(id => State.GetCard(id).Zone == Zone.Graveyard).ToList() : new List<CardId>();
            if (namesakes.Count > 0)
            {
                // "Any number": the searcher may leave some (rule 701.19b).
                var choosable = namesakes.Except(forced).ToList();
                var found = choosable.Count == 0 ? new List<CardId>() : (await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                    $"{ctx.Source.Name}: exile any number of the cards named {string.Join(", ", moreNames.Prepend(name))} from {player.Name}'s {(ne.All ? "hand and library" : "graveyard, hand and library")}", ctx.Source.Id,
                    choosable.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), 0, Math.Min(choosable.Count, ne.MaxCount ?? choosable.Count), CardChoicePurpose.Keep))).ToList();
                Require(found.Distinct().Count() == found.Count && found.All(choosable.Contains) && found.Count <= (ne.MaxCount ?? choosable.Count), "Choose among the cards with that name.");
                found = forced.Concat(found).ToList();
                BeginSimultaneous();
                foreach (var id in found)
                {
                    bool wasInHand = State.GetCard(id).Zone == Zone.Hand;
                    await MoveCardAsync(id, Zone.Exile);
                    if (State.GetCard(id).Zone != Zone.Exile) continue;
                    ctx.Results.Exiled.Add(id);
                    if (wasInHand) fromHand++;
                }
                EndSimultaneous();
            }
            // "That player shuffles", "then draws a card for each card exiled from their hand this way".
            Shuffle(player);
            if ((ne.FromOpponentsGraveyardCard || ne.FromTargetPermanent || ne.DrawForHandExiled) && fromHand > 0) await DrawAsync(p, fromHand);
        }
        // "You may play one of the exiled cards": one group, so playing one ends the others' permission.
        if (ne.PlayOneWhileYouControl)
        {
            int group = ++_playGroups;
            var holder = (ctx.Source.Id, ExpectedSourceVersion(ctx) ?? ctx.Source.Version);
            foreach (var id in ctx.Results.Exiled.Distinct().Where(id => State.GetCard(id).Zone == Zone.Exile).ToList())
            {
                State.GetCard(id).ExiledWith = holder;
                State.PlayableFromExile.Add(new PlayableFromExile(id, State.GetCard(id).Version, who, int.MaxValue)
                {
                    AnyManaType = true, AnyColorOnly = true, WhileControlling = holder, Group = group, MadeOnTurn = State.TurnNumber,
                });
            }
        }
    }

    /// <summary>
    /// Whether a card has this name: a split card has both its halves' names, except a Room on the battlefield, which has those of its
    /// unlocked doors (709.5c).
    /// </summary>
    private static bool HasName(Card card, string name) =>
        string.Equals(card.Name, name, StringComparison.OrdinalIgnoreCase)
        || (card.PrintedDefinition.SplitHalves?.Where((_, i) => !(card.Zone == Zone.Battlefield && card.PrintedDefinition.IsRoom) || card.IsUnlocked(i))
            .Any(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase)) ?? false);

    /// <summary>
    /// The names offered for "choose a [kind] card name": the game's card database (<see cref="GameConfig.CreatureCardNames"/> for
    /// creature cards) or, without one, the matching cards the chooser knows of (never giving away a hidden card).
    /// </summary>
    private List<string> NamesOfCardsMatching(PlayerId who, ObjectFilter filter)
    {
        bool creatures = filter.Types == CardType.Creature;
        var known = State.Cards.Values.Where(c => !c.PrintedDefinition.IsToken && !c.PrintedDefinition.IsEmblem
                                                  && (c.Owner == who || c.IsVisibleTo(who) || ViewBuilder.RevealedByEffect(State, c, who)))
            .SelectMany(c => c.PrintedDefinition.BackFace is { } back ? new[] { c.PrintedDefinition, back } : new[] { c.PrintedDefinition })
            .Where(face => ((face.Types & filter.Types) != 0 || filter.Types == 0) && (face.Types & filter.ExcludedTypes) == 0)
            .Select(face => face.Name);
        IEnumerable<string> all = creatures && filter.ExcludedTypes == 0 && Config.CreatureCardNames is { } listed ? listed
            : filter.Types == 0 && filter.ExcludedTypes == 0 && Config.CardNames is { } any ? any
            // "Choose a nonland card name": every name but those of lands.
            : filter.Types == 0 && filter.ExcludedTypes == CardType.Land && Config is { CardNames: { } listedNames, NonbasicLandNames: { } landNames }
                ? listedNames.Except(landNames, StringComparer.OrdinalIgnoreCase).Except(BasicLandCardNames, StringComparer.OrdinalIgnoreCase)
            // "Choose a nonartifact, nonland card name".
            : filter.Types == 0 && filter.ExcludedTypes == (CardType.Land | CardType.Artifact) && Config is { CardNames: { } everyName, NonbasicLandNames: { } lands, ArtifactCardNames: { } artifacts }
                ? everyName.Except(lands.Concat(artifacts).Concat(BasicLandCardNames), StringComparer.OrdinalIgnoreCase)
            : known;
        return all.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ------------------------------------------------------------------ "can't cast spells with the chosen name"

    /// <summary>
    /// Whether a static ability stops <paramref name="caster"/> casting this card (as the half or Adventure it's being cast as): "your
    /// opponents can't cast spells with the chosen name (as long as this creature is on the battlefield)" of a permanent an opponent
    /// controls that still has its abilities.
    /// </summary>
    private bool CastForbiddenByName(Card card, PlayerId caster)
    {
        // "Can't cast spells with the same mana value as that spell": a spell with {X} is checked once X is chosen.
        if (card.Definition.ManaCost.XCount == 0 && AnyManaValueForbidden())
        {
            bool Banned(int value) => ManaValueForbidden(caster, value);
            if (card.CastHalf is null && !card.AsAdventure && card.PrintedDefinition.SplitHalves is { } valueHalves
                ? valueHalves.All(h => Banned(h.ManaCost.ManaValue)) : Banned(ManaValueOf(card))) return true;
        }
        // "Noncreature spells with mana value 4 or greater can't be cast", "noncreature spells with {X} in their mana costs can't be cast".
        foreach (var p in State.Battlefield.Select(State.GetCard).Where(p => p.HasTextAbilities && p.Definition.SpellsThatCantBeCast is not null))
            if (p.Definition.SpellsThatCantBeCast!.Any(f => Matches(f, card, caster, p, p.Controller))) return true;
        var banned = State.Battlefield.Select(State.GetCard)
            .Where(p => p.ChosenName is not null && !p.LosesAbilities && !p.LosesTextAbilities
                        && (p.Definition.ChosenNameCantBeCast || p.Definition.OpponentsCantCastChosenName && State.OpponentsOf(p.Controller).Contains(caster)))
            .Select(p => p.ChosenName!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // "Until your next turn, your opponents can't cast spells with the chosen name."
        banned.UnionWith(State.NamesForbiddenUntilYourNextTurn.Where(n => n.Player == caster).Select(n => n.Name));
        // "Your opponents can't cast spells with the same name as the exiled card."
        // "Players can't cast spells with the same name as the exiled card" (every player, its controller too).
        foreach (var p in State.Battlefield.Select(State.GetCard).Where(p => !p.LosesAbilities && !p.LosesTextAbilities
                                                                              && (p.Definition.PlayersCantCastExiledName
                                                                                  || (p.Definition.OpponentsCantCastExiledName && State.OpponentsOf(p.Controller).Contains(caster)))).ToList())
            foreach (var exiled in State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith == (p.Id, p.Version)))
            {
                banned.Add(exiled.Name);
                if (exiled.PrintedDefinition.SplitHalves is { } parts) foreach (var part in parts) banned.Add(part.Name);
            }
        if (banned.Count == 0) return false;
        // A split card not yet cast as a half can still be cast as a half whose name isn't banned.
        if (card.CastHalf is null && !card.AsAdventure && card.PrintedDefinition.SplitHalves is { } halves)
            return halves.All(h => banned.Contains(h.Name));
        return banned.Contains(card.Name);
    }

    /// <summary>Whether the player can't cast spells with this mana value now.</summary>
    private bool ManaValueForbidden(PlayerId caster, int value) =>
        State.ManaValuesForbiddenUntilYourNextTurn.Any(t => t.Player == caster && t.ManaValue == value)
        // "Your opponents can't cast spells with mana value 3 or less."
        || State.Battlefield.Select(State.GetCard).Any(p => p.HasTextAbilities && (p.Definition.OpponentsCantCastManaValueAtMost is { } most && value <= most || p.Definition.OpponentsCantCastEvenManaValues && value % 2 == 0)
                                                           && State.OpponentsOf(p.Controller).Contains(caster));

    /// <summary>Whether some effect stops players casting spells of certain mana values.</summary>
    private bool AnyManaValueForbidden() => State.ManaValuesForbiddenUntilYourNextTurn.Count > 0
        || State.Battlefield.Select(State.GetCard).Any(p => p.Definition.OpponentsCantCastManaValueAtMost is not null || p.Definition.OpponentsCantCastEvenManaValues);

    /// <summary>
    /// "As this enters, each opponent reveals their hand. You choose the name of a nonland card revealed this way." With no nonland
    /// card revealed, no name is chosen.
    /// </summary>
    private async Task ChooseRevealedNonlandNameAsync(Card card, PlayerId who)
    {
        var names = new List<string>();
        foreach (var opponent in State.ApnapOrder().Where(p => State.OpponentsOf(who).Contains(p)).ToList())
        {
            var hand = State.GetPlayer(opponent).Hand.ToList();
            Emit(new CardsRevealed(opponent, hand));
            foreach (var revealed in hand.Select(State.GetCard).Where(c => !c.Is(CardType.Land)))
                names.AddRange(revealed.PrintedDefinition.SplitHalves is { } halves ? halves.Select(h => h.Name) : new[] { revealed.Name });
        }
        names = names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0) return;
        int i = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{card.Name}: choose the name of a nonland card revealed this way", card.Id, names, OptionKind.CardName));
        Require(i >= 0 && i < names.Count, "Choose one of the revealed names.");
        card.ChosenName = names[i];
        Emit(new ChoiceMade(card.Id, names[i]));
    }

    // ------------------------------------------------------------------ quantities

    private int EvalOrigins(Quantity q, EffectContext ctx) => q.Kind switch
    {
        QuantityKind.AffectedColors => ctx.AffectedCard is { } painted ? ColorsOf(painted).Count : 0,
        QuantityKind.AffectedManaValue => ctx.AffectedCard is { } affected ? ManaValueOf(affected) : 0,
        QuantityKind.AffectedAttacksThisTurn => ctx.AffectedCard?.AttacksThisTurn ?? 0,
        QuantityKind.AffectedCreatureTypes => ctx.AffectedCard is { } typed ? Math.Min(q.Value, typed.CreatureTypeCount) : 0,
        QuantityKind.FoundPower => FoundStats(ctx)?.Power ?? 0,
        QuantityKind.FoundToughness => FoundStats(ctx)?.Toughness ?? 0,
        _ => throw new NotSupportedException($"Quantity {q.Kind} is not implemented."),
    };

    /// <summary>The power and toughness the last card a reveal found had as it was revealed (rule 608.2h: as it last existed there).</summary>
    private (int Power, int Toughness)? FoundStats(EffectContext ctx) =>
        ctx.Results.Found.Count > 0 && ctx.Results.FoundStats.TryGetValue(ctx.Results.Found[^1], out var stats) ? stats
        : ctx.Results.Found.Count > 0 ? (State.GetCard(ctx.Results.Found[^1]).Power, State.GetCard(ctx.Results.Found[^1]).Toughness)
        : null;

    // ------------------------------------------------------------------ casting from a graveyard, exiled afterwards

    /// <summary>
    /// Whether a card cast from its graveyard now is cast with a permission that exiles it instead of putting it into a graveyard
    /// ("you may cast target instant or sorcery card from your graveyard this turn. If that spell would be put into your graveyard,
    /// exile it instead"). A card that may also be cast from the graveyard some other way is cast the way that doesn't exile it.
    /// </summary>
    private bool CastWithExilingPermission(Card card) =>
        card.Zone == Zone.Graveyard
        && State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version && p.ExileInstead)
        && !State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version && !p.ExileInstead)
        && !HasGraveyardCastRight(card);
}
