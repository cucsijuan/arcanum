// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using Arcanum.Engine.Mana;

namespace Arcanum.Engine;

public sealed partial class Game
{
    /// <summary>The cards in exile that this object (as it is now) exiled, rule 607.2a; for a crafted permanent, the cards used to craft it.</summary>
    private IEnumerable<Card> CardsExiledWith(Card source) =>
        State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith == (source.Id, LinkedVersion(source)));

    /// <summary>Works out a quantity as the effect happens.</summary>
    /// <summary>"The greatest number of creatures you control that have a creature type in common" (a changeling has them all).</summary>
    private int YourCreaturesSharingACreatureType(PlayerId player)
    {
        var creatures = State.PermanentsControlledBy(player).Where(c => c.IsCreature).ToList();
        int every = creatures.Count(c => c.HasEveryCreatureType);
        var typed = creatures.Where(c => !c.HasEveryCreatureType).SelectMany(c => c.CurrentCreatureTypes.Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase).Select(g => g.Count()).DefaultIfEmpty(0).Max();
        return every + typed;
    }

    private int Eval(Quantity q, EffectContext ctx)
    {
        Card? TargetCard() => ctx.ChosenAt(q.Index)?.Card is { } id ? State.GetCard(id) : null;
        // A target that left the battlefield during resolution ("its toughness" after it was moved) is used as it
        // last existed there (rule 608.2h).
        LastKnown? TargetLastKnown() => TargetCard() is { } t && ctx.ChosenVersionAt(q.Index) is { } v && v != t.Version
                                        && t.Zone != Zone.Battlefield ? t.LastKnownOf(v) : null;
        int value = q.Kind switch
        {
            QuantityKind.Fixed => q.Value,
            QuantityKind.X => ctx.X,
            QuantityKind.PermanentCount when q.ControlledByTriggeredPlayer => ctx.Trigger?.Player is { } who
                ? State.PermanentsControlledBy(who).Count(c => Matches((q.Filter ?? ObjectFilter.YourCreatures) with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller))
                : 0,
            // "Each player's life total becomes the number of creatures they control": the player being affected.
            QuantityKind.PermanentCount when q.OfAffectedPlayer => ctx.AffectedPlayer is { } affected
                ? State.PermanentsControlledBy(affected).Count(c => Matches((q.Filter ?? ObjectFilter.YourCreatures) with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller))
                : 0,
            QuantityKind.PermanentCount when q.ControlledByDefendingPlayer => PlayersFor(new Subject(SubjectKind.DefendingPlayer), ctx).Take(1)
                .Sum(defending => State.PermanentsControlledBy(defending).Count(c => Matches((q.Filter ?? ObjectFilter.YourCreatures) with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller))),
            QuantityKind.PermanentCount when q.ControlledByAttachedController => ctx.Source.AttachedTo is { } host
                ? State.PermanentsControlledBy(State.GetCard(host).Controller).Count(c => Matches((q.Filter ?? ObjectFilter.YourCreatures) with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller))
                : 0,
            QuantityKind.PermanentCount when q.ControlledByEachTarget => ctx.Targets.Where((t, i) => i < ctx.TargetLegal.Length && ctx.TargetLegal[i]).Select(t => t.Target.Player).OfType<PlayerId>().Distinct()
                .Sum(owner => State.PermanentsControlledBy(owner).Count(c => Matches((q.Filter ?? ObjectFilter.YourCreatures) with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller))),
            QuantityKind.PermanentCount when q.ControlledByTarget =>
                // The target player, or the controller of the target ("more creatures than that spell's controller").
                (ctx.TargetAt(q.Index)?.Player ?? (ctx.ChosenAt(q.Index)?.Card is { } aimed ? ControllerOrLastKnown(State.GetCard(aimed), ctx.ChosenVersionAt(q.Index)) : (PlayerId?)null)) is { } owner
                ? State.PermanentsControlledBy(owner).Count(c => Matches((q.Filter ?? ObjectFilter.YourCreatures) with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller))
                : 0,
            QuantityKind.YourUnlockedDoors => UnlockedDoorsOf(ctx.Controller).Doors,
            QuantityKind.YourUnlockedDoorNames => UnlockedDoorsOf(ctx.Controller).Names,
            QuantityKind.ColorsSpentToCast => ctx.Source.SpentManaTypes.Where(t => t is Mana.ManaType.White or Mana.ManaType.Blue or Mana.ManaType.Black or Mana.ManaType.Red or Mana.ManaType.Green).Distinct().Count(),
            QuantityKind.ChosenPlayerHandSize => (ctx.Source.ChosenPlayer ?? ctx.Results.ChosenPlayer) is { } handOfChosen && !State.GetPlayer(handOfChosen).HasLost
                ? State.GetPlayer(handOfChosen).Hand.Count : 0,
            QuantityKind.ChosenPlayerExtraCardsInHand => ctx.Results.ChosenPlayer is { } chosenOne
                ? Math.Max(0, State.GetPlayer(chosenOne).Hand.Count - State.GetPlayer(ctx.Controller).Hand.Count) : 0,
            QuantityKind.GreatestPowerInYourGraveyard => State.GetPlayer(ctx.Controller).Graveyard.Select(State.GetCard)
                .Where(c => Matches(q.Filter! with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller)).Select(c => c.Definition.Power ?? 0).DefaultIfEmpty(0).Max(),
            QuantityKind.GreatestPowerInAllGraveyards => State.Players.SelectMany(p => p.Graveyard).Select(State.GetCard)
                .Where(c => Matches(q.Filter! with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller)).Select(c => Math.Max(0, c.Power)).DefaultIfEmpty(0).Max(),
            QuantityKind.GreatestPowerAmong => State.Battlefield.Select(State.GetCard)
                .Where(c => Matches(q.Filter!, c, c.Controller, ctx.Source, ctx.Controller)).Select(c => c.Power).DefaultIfEmpty(0).Max(),
            QuantityKind.PermanentCount => State.Battlefield.Select(State.GetCard)
                .Count(c => Matches(q.Filter ?? ObjectFilter.YourCreatures, c, c.Controller, ctx.Source, ctx.Controller)),
            QuantityKind.DiscardedThisWay => ctx.Results.Discarded.Where(id => q.OfPlayers is not { } byWhom || PlayersFor(byWhom, ctx).Contains(State.GetCard(id).Owner)).Count(id => q.Filter is null
                || Matches(q.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), State.GetCard(id).Owner, ctx.Source, ctx.Controller)),
            QuantityKind.GraveyardsWithAtLeast => State.LivingPlayers.Count(p => p.Graveyard.Count >= q.Value),
            QuantityKind.ManaSpent => ctx.Trigger?.SpellManaSpent ?? (ctx.Trigger?.Subject is { } spent ? State.GetCard(spent).ManaSpent : 0),
            QuantityKind.ReturnedThisWay => ctx.Results.Returned.Count,
            QuantityKind.EnteredThisWay => ctx.Results.Entered.Count,
            QuantityKind.DesertManaSpentOnSource => ctx.Source.DesertManaSpent,
            QuantityKind.TreasureManaSpentOnSource => ctx.TreasureManaSpentToActivate ?? ctx.Source.TreasureManaSpent,
            QuantityKind.SnowManaSpent => ctx.Source.SnowManaSpent.Count,
            QuantityKind.ForetoldInExile => State.GetPlayer(ctx.Controller).Exile.Count(id => State.GetCard(id).ForetoldTurn >= 0),
            QuantityKind.DistinctManaValuesInYourGraveyard => State.GetPlayer(ctx.Controller).Graveyard.Select(State.GetCard)
                .Where(c => q.Filter is null || Matches(q.Filter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller))
                .Select(c => c.ManaValue).Distinct().Count(),
            QuantityKind.GreatestDiscardedByAPlayerThisWay => ctx.Results.Discarded.GroupBy(id => State.GetCard(id).Owner).Select(g => g.Count()).DefaultIfEmpty(0).Max(),
            QuantityKind.EvidenceX => ctx.Results.EvidenceX,
            QuantityKind.CreatureCardsPutIntoGraveyardsThisTurn => State.Players.Sum(p => p.CreatureCardsPutIntoGraveyardThisTurn),
            QuantityKind.YourSourcesThatDealtDamageThisTurn => State.DamageLog.Where(d => d.Turn == State.TurnNumber && d.Amount > 0 && d.SourceController == ctx.Controller)
                .Select(d => (d.Source, d.SourceVersion)).Distinct().Count(),
            QuantityKind.OpponentsWhoDrewTwoThisTurn => State.OpponentsOf(ctx.Controller).Count(o => State.GetPlayer(o).CardsDrawnThisTurn >= 2),
            QuantityKind.OpponentsWithHandAtLeast => State.OpponentsOf(ctx.Controller).Count(o => State.GetPlayer(o).Hand.Count >= q.Index),
            QuantityKind.OpponentsWithTwoLandsEnteredThisTurn => State.OpponentsOf(ctx.Controller).Count(o => State.GetPlayer(o).EnteredThisTurn
                .Count(e => State.GetCard(e.Card) is var land && (land.Version == e.Version ? land.Is(CardType.Land) : land.LastKnownInfo is { } lk && lk.Version == e.Version && lk.Types.HasFlag(CardType.Land))) >= 2),
            QuantityKind.OpponentsBelowHalfStartingLife => State.OpponentsOf(ctx.Controller).Count(o => State.GetPlayer(o).Life * 2 < Config.StartingLife),
            QuantityKind.TargetsTotalManaValue => ctx.Targets.Where((t, i) => i < ctx.TargetLegal.Length && ctx.TargetLegal[i]).Select(t => t.Target.Card).OfType<CardId>().Sum(id => ManaValueOf(State.GetCard(id))),
            QuantityKind.TappedPower => ctx.Results.TappedPower,
            QuantityKind.YourSacrificedToughness => ctx.Results.Sacrificed.Select(State.GetCard).Where(c => (c.LastKnownInfo?.Controller ?? c.Owner) == ctx.Controller).Sum(c => c.LastKnownInfo?.Toughness ?? c.Toughness),
            QuantityKind.TargetsTotalPower => ctx.Targets.Where((t, i) => i < ctx.TargetLegal.Length && ctx.TargetLegal[i]).Select(t => t.Target.Card).OfType<CardId>()
                .Distinct().Select(State.GetCard).Where(c => c.Zone == Zone.Battlefield && c.IsCreature).Sum(c => Math.Max(0, c.Power)),
            QuantityKind.ColorPairsAmongYourPermanents => State.PermanentsControlledBy(ctx.Controller).Select(p => p.Colors.Distinct().OrderBy(c => c).ToList())
                .Where(c => c.Count == 2).Select(c => c[0] + c[1]).Distinct().Count(),
            QuantityKind.GreatestManaValueDiscardedThisWay => ctx.Results.Discarded.Select(id => State.GetCard(id).ManaValue).DefaultIfEmpty(0).Max(),
            QuantityKind.AttachedPower => ctx.Source.Zone == Zone.Battlefield && ctx.Source.AttachedTo is { } host ? State.GetCard(host).Power : 0,
            QuantityKind.PartySize => PartySize(ctx.Controller),
            QuantityKind.AllHandSizes => State.LivingPlayers.Sum(p => p.Hand.Count),
            QuantityKind.Either => Eval(q.Parts![HoldsIn(q.When!, ctx) ? 0 : 1], ctx),
            QuantityKind.ConvokedCount => ctx.Source.Convokers.Count,
            QuantityKind.ManaSpentToCastSource => ctx.Source.ManaSpent,
            QuantityKind.HighestOpponentLifeTotal => State.OpponentsOf(ctx.Controller).Select(o => State.GetPlayer(o).Life).DefaultIfEmpty(0).Max(),
            QuantityKind.TappedForCostCount => ctx.Results.TappedForCost.Count,
            QuantityKind.HighestLifeTotal => State.LivingPlayers.Select(p => p.Life).DefaultIfEmpty(0).Max(),
            QuantityKind.PlusOneCountersPutOnYourCreaturesThisTurn => State.GetPlayer(ctx.Controller).PlusOneCountersPutOnYourCreaturesThisTurn,
            QuantityKind.GreatestPower => State.PermanentsControlledBy(ctx.Controller).Where(c => c.IsCreature).Select(c => c.Power).DefaultIfEmpty(0).Max(),
            QuantityKind.AttackersOfAffectedPlayer => State.Combat?.Attacks.Count(a => a.Defender == (ctx.AffectedPlayer ?? ctx.Controller) && a.Planeswalker is null) ?? 0,
            QuantityKind.TriggeredSpellTargets => ctx.Trigger?.Subject is { } aimingSpell
                ? State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == aimingSpell)?.Targets.Count(t => !t.Target.IsNone) ?? 0 : 0,
            QuantityKind.TriggeredSpellPermanentOrPlayerTargets => ctx.Trigger?.Subject is { } aimer
                ? State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == aimer)?.Targets
                    .Count(t => t.Target.Player is not null || (t.Target.Card is { } tc && State.GetCard(tc).Zone == Zone.Battlefield)) ?? 0 : 0,
            QuantityKind.GreatestOtherToughness => State.PermanentsControlledBy(ctx.Controller).Where(c => c.IsCreature && c.Id != ctx.Source.Id).Select(c => c.Toughness).DefaultIfEmpty(0).Max(),
            QuantityKind.ExperienceCounters => State.GetPlayer(ctx.Controller).Experience,
            QuantityKind.EnergyCounters => State.GetPlayer(ctx.Controller).Energy,
            QuantityKind.Speed => State.GetPlayer(ctx.Controller).Speed,
            QuantityKind.DestroyedToughness => ctx.Results.DestroyedCards.Sum(id => State.GetCard(id).LastKnownInfo?.Toughness ?? 0),
            QuantityKind.TotalToughness => State.PermanentsControlledBy(ctx.Controller).Where(c => c.IsCreature).Sum(c => c.Toughness),
            QuantityKind.LifeLostThisTurn => State.GetPlayer(ctx.Controller).LifeLostThisTurn,
            QuantityKind.CountersOnSource => ctx.Source.Counters.Values.Sum(),
            QuantityKind.TokensCreatedThisTurn => State.GetPlayer(ctx.Controller).TokensCreatedThisTurn,
            QuantityKind.NontokenCreaturesDiedThisTurn => State.NontokenCreaturesDiedThisTurn,
            QuantityKind.CommanderCasts => State.GetPlayer(ctx.Controller).CommanderCasts.Values.Sum(),
            QuantityKind.TriggeredPlayerAttackersAtYou => State.Combat is { } atYou && ctx.Trigger?.Player is { } attackingPlayer
                ? atYou.Attacks.Count(x => !x.Battle && x.Defender == ctx.Controller && State.GetCard(x.Attacker).Controller == attackingPlayer) : 0,
            QuantityKind.YourAurasOnTriggeredAtDeath => ctx.Trigger is { Subject: { } deadOne } deadInfo
                && State.AurasAtDeath.TryGetValue((deadOne, deadInfo.SubjectVersion), out var auraHolders) ? auraHolders.Count(h => h == ctx.Controller) : 0,
            QuantityKind.TriggeredCommanderCasts => ctx.Trigger?.Subject is { } commanderCard ? State.GetPlayer(State.GetCard(commanderCard).Owner).CommanderCasts.GetValueOrDefault(commanderCard) : 0,
            QuantityKind.TargetCommanderCasts => ctx.ChosenAt(0)?.Player is { } castingPlayer ? State.GetPlayer(castingPlayer).CommanderCasts.Values.Sum() : 0,
            QuantityKind.CounterKindsAmongYourCreatures => State.PermanentsControlledBy(ctx.Controller).Where(c => c.IsCreature)
                .SelectMany(c => c.Counters.Where(kv => kv.Value > 0).Select(kv => kv.Key)).Distinct().Count(),
            QuantityKind.CardsToGraveyardFromHandOrLibraryThisTurn => State.GetPlayer(ctx.Controller).CardsToGraveyardFromHandOrLibraryThisTurn,
            QuantityKind.AffectedHalfLifeRoundedUp => (Math.Max(0, State.GetPlayer(ctx.AffectedPlayer ?? ctx.Controller).Life) + 1) / 2,
            QuantityKind.CardsInAllGraveyards => State.Players.Sum(p => p.Graveyard.Count),
            QuantityKind.GreatestToughness => State.PermanentsControlledBy(ctx.Controller).Where(c => c.IsCreature).Select(c => c.Toughness).DefaultIfEmpty(0).Max(),
            QuantityKind.GreatestAmongOpponents => State.OpponentsOf(ctx.Controller).Select(o => State.PermanentsControlledBy(o)
                .Count(c => Matches((q.Filter ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller))).DefaultIfEmpty(0).Max(),
            QuantityKind.CountersAmong => State.Battlefield.Select(State.GetCard)
                .Where(c => (q.OfPlayers is not { } countersOf || PlayersFor(countersOf, ctx).Contains(c.Controller))
                            && Matches(q.Filter ?? ObjectFilter.Anything, c, c.Controller, ctx.Source, ctx.Controller))
                .Sum(c => q.AnyCounterKind ? c.Counters.Values.Sum() : c.CounterCount(q.Counter)),
            QuantityKind.ManaValueOfOtherSpellsThisTurn => State.GetPlayer(ctx.Controller).SpellsCastThisTurn.Where(id => id != ctx.Source.Id).Sum(id => State.GetCard(id).ManaValue),
            QuantityKind.MilledManaValue => ctx.Results.Milled.Sum(id => State.GetCard(id).ManaValue),
            QuantityKind.TappedThisWay => ctx.Results.Tapped,
            QuantityKind.NonlandRevealedThisWay => ctx.Results.NonlandRevealed,
            QuantityKind.GreatestManaValueRevealedThisWay => ctx.Results.GreatestManaValueRevealed,
            QuantityKind.RingLevel => State.GetPlayer(ctx.Controller).RingLevel,
            QuantityKind.AttachedThisWay => ctx.Results.Attached,
            QuantityKind.SourceToughness => ctx.Source.Zone == Zone.Battlefield || ctx.Source.LastKnownInfo is null ? ctx.Source.Toughness : ctx.Source.LastKnownInfo.Toughness,
            QuantityKind.GraveyardCount => (q.OfEveryone ? State.Players.Select(p => p.Id)
                    : q.OfOpponents ? State.OpponentsOf(ctx.Controller)
                    : q.OfSourceController ? PlayersFor(new Subject(SubjectKind.SourceController), ctx)
                    : q.OfPlayers is { } ofPlayers ? PlayersFor(ofPlayers, ctx)
                    : new[] { q.OfAffectedPlayer && ctx.AffectedPlayer is { } affected ? affected
                        : q.ControlledByTarget && ctx.TargetAt(q.Index)?.Player is { } graveOwner ? graveOwner
                        // "that graveyard": the one a target card was in (its owner's).
                        : q.ControlledByTarget && ctx.ChosenAt(q.Index)?.Card is { } graveCard ? State.GetCard(graveCard).Owner : ctx.Controller })
                .SelectMany(p => State.GetPlayer(p).Graveyard).Select(State.GetCard)
                .Count(c => q.Filter is null || Matches(q.Filter with { Controller = ControllerFilter.Any }, c, ctx.Controller, ctx.Source, ctx.Controller)),
            QuantityKind.SourceCardPower => ctx.Source.Power,
            QuantityKind.SourcePower => ctx.Source.Zone == Zone.Battlefield || ctx.Source.LastKnownInfo is null ? ctx.Source.Power : ctx.Source.LastKnownInfo.Power,
            QuantityKind.TargetPower => TargetLastKnown()?.Power ?? TargetCard()?.Power ?? 0,
            QuantityKind.TargetAllCounters => TargetLastKnown()?.Counters.Values.Sum() ?? TargetCard()?.Counters.Values.Sum() ?? 0,
            QuantityKind.TargetColors => TargetLastKnown()?.Colors.Count ?? (TargetCard() is { } colored ? ColorsOf(colored).Count : 0),
            QuantityKind.TargetToughness => TargetLastKnown()?.Toughness ?? TargetCard()?.Toughness ?? 0,
            // As the chosen object last existed (rule 608.2h): a spell that left the stack keeps its X.
            QuantityKind.TargetManaValue => TargetCard() is { } tmv
                ? ctx.ChosenVersionAt(q.Index) is { } chosenVersion && chosenVersion != tmv.Version
                    ? TargetLastKnown()?.ManaValue ?? (tmv.LastOnStack is { } stack && stack.Version == chosenVersion ? stack.ManaValue : ManaValueOf(tmv))
                    : ManaValueOf(tmv)
                : 0,
            QuantityKind.LifeGainedThisTurn => State.GetPlayer(ctx.Controller).LifeGainedThisTurn,
            QuantityKind.YourLife => State.GetPlayer(ctx.Controller).Life,
            QuantityKind.HandSize => State.GetPlayer(ctx.Controller).Hand.Count,
            QuantityKind.DefendingPlayerHandSize => PlayersFor(new Subject(SubjectKind.DefendingPlayer), ctx).Select(p => State.GetPlayer(p).Hand.Count).FirstOrDefault(),
            QuantityKind.VotesFor => VotesFor(ctx, q.Value),
            QuantityKind.TimesKicked => ctx.Source.TimesKicked,
            QuantityKind.UnspentGreenMana => State.GetPlayer(ctx.Controller).ManaPool.AllOf(Mana.ManaType.Green),
            QuantityKind.TriggeredTimesKicked => ctx.Trigger?.Subject is { } kickedSpell && State.GetCard(kickedSpell) is var kickedCard
                ? kickedCard.Definition.Multikicker is not null ? kickedCard.TimesKicked : (kickedCard.KickedWith & 1) + (kickedCard.KickedWith >> 1 & 1) : 0,
            QuantityKind.AttackingPower => State.Combat?.Attacks.Select(a => State.GetCard(a.Attacker))
                .Where(c => c.Controller == ctx.Controller && (q.Filter is null || Matches(q.Filter, c, c.Controller, ctx.Source, ctx.Controller))).Sum(c => c.Power) ?? 0,
            QuantityKind.OpponentCount => State.OpponentsOf(ctx.Controller).Count(),
            QuantityKind.OpponentsAttackedThisTurn => State.GetPlayer(ctx.Controller).PlayersAttackedThisTurn.Count(p => State.OpponentsOf(ctx.Controller).Contains(p)),
            QuantityKind.ExiledForCostPower => ctx.Results.ExiledForCost.Select(State.GetCard).Sum(c => c.Power),
            QuantityKind.ExiledForCostManaValue => ctx.Results.ExiledForCost.Select(State.GetCard).Sum(ManaValueOf),
            QuantityKind.RevealedForCostManaValue => ctx.Results.RevealedForCostManaValue,
            QuantityKind.OtherRolled => ctx.Results.OtherRolled,
            QuantityKind.DungeonsCompleted => State.GetPlayer(ctx.Controller).CompletedDungeons.Distinct().Count(),
            QuantityKind.RevealedForCostPower => ctx.Results.RevealedForCostPower,
            QuantityKind.LowestLifeTotal => State.LivingPlayers.Min(p => p.Life),
            QuantityKind.TargetCounters => ctx.ChosenAt(q.Index)?.Card is { } countedOn && State.GetCard(countedOn) is { Zone: Zone.Battlefield } counted ? counted.CounterCount(q.Counter) : 0,
            QuantityKind.CardsInAllHands => State.LivingPlayers.Sum(p => p.Hand.Count),
            QuantityKind.YourCreaturesSharingACreatureType => YourCreaturesSharingACreatureType(ctx.Controller),
            QuantityKind.EquipmentAttachedToAffected => (ctx.AffectedCard ?? ctx.Source) is { } equipped
                ? State.Battlefield.Select(State.GetCard).Count(c => c.AttachedTo == equipped.Id && c.HasSubtype("Equipment")) : 0,
            QuantityKind.OtherCreaturesSharingTypeWithAffected => ctx.AffectedCard is { } affectedCard
                ? State.Battlefield.Select(State.GetCard).Count(c => c.IsCreature && c.Id != affectedCard.Id && SharesCreatureType(c, affectedCard)) : 0,
            QuantityKind.OtherCreaturesYouControlNamedLikeAffected => ctx.AffectedCard is { FaceDown: false } namedLike && !string.IsNullOrEmpty(namedLike.Name)
                ? State.PermanentsControlledBy(namedLike.Controller).Count(c => c.IsCreature && !c.FaceDown && c.Id != namedLike.Id && c.Name == namedLike.Name) : 0,
            QuantityKind.CardsPutIntoGraveyardThisTurn => State.GetPlayer(ctx.AffectedPlayer ?? ctx.Controller).CardsPutIntoGraveyardThisTurn,
            QuantityKind.CreatureCardsPutIntoGraveyardThisTurn => State.GetPlayer(ctx.AffectedPlayer ?? ctx.Controller).CreatureCardsPutIntoGraveyardThisTurn,
            QuantityKind.ArtifactsPutIntoGraveyardThisTurn => State.ArtifactsPutIntoGraveyardThisTurn,
            QuantityKind.HalfLibrary => State.GetPlayer(ctx.AffectedPlayer ?? ctx.Controller).Library.Count / 2,
            QuantityKind.HalfLibraryUp => (State.GetPlayer(ctx.AffectedPlayer ?? ctx.Controller).Library.Count + 1) / 2,
            QuantityKind.DamageTakenThisTurn => ctx.ChosenAt(q.Index)?.Player is { } hurt ? State.GetPlayer(hurt).DamageTakenThisTurn : 0,
            QuantityKind.TargetPlayersGreatestPower => ctx.TargetAt(q.Index)?.Player is { } owner
                ? State.PermanentsControlledBy(owner).Where(c => c.IsCreature).Select(c => c.Power).DefaultIfEmpty(0).Max() : 0,
            QuantityKind.LastExiledCreaturePower => LastCreatureExiledWith(ctx.Source)?.Power ?? 0,
            QuantityKind.LastExiledCreatureToughness => LastCreatureExiledWith(ctx.Source)?.Toughness ?? 0,
            QuantityKind.DiscoverShortfall => ctx.Results.Discovered is { } discovered ? Math.Max(0, ctx.Results.DiscoverTarget - discovered.ManaValue) : 0,
            QuantityKind.TriggeredPlayerAttackers => ctx.Trigger?.Player is { } attackingPlayer && State.Combat is { } attackCombat
                ? attackCombat.Attacks.Count(a => State.GetCard(a.Attacker).Controller == attackingPlayer) : 0,
            QuantityKind.OpponentsAttackedThisCombat => State.Combat is { } meleeCombat
                ? meleeCombat.PlayersAttacked.Count(p => p.Attacker == ctx.Controller && p.Defender != ctx.Controller) : 0,
            QuantityKind.PutIntoLibraryThisWay => ctx.Results.PutIntoLibrary.Count,
            QuantityKind.CountersPutThisWay => ctx.Results.CountersPutOn.GroupBy(p => (p.Card, p.Kind))
                .Sum(g => State.GetCard(g.Key.Card) is { Zone: Zone.Battlefield } on ? Math.Max(0, on.CounterCount(g.Key.Kind) - g.First().Before) : 0),
            QuantityKind.GreatestCommanderManaValueYouControl => State.PermanentsControlledBy(ctx.Controller).Where(c => c.IsCommander)
                .Select(c => c.ManaValue).DefaultIfEmpty(0).Max(),
            QuantityKind.GreatestCommanderManaValueAnywhere => State.Cards.Values.Where(c => c.IsCommander && c.MergedInto is null && c.Owner == ctx.Controller)
                .Select(c => c.ManaValue).DefaultIfEmpty(0).Max(),
            QuantityKind.TimesMutated => SourceOnBattlefield(ctx) ? ctx.Source.TimesMutated : ctx.Source.LastKnownInfo?.TimesMutated ?? 0,
            QuantityKind.GreatestCommanderManaValue => State.Cards.Values.Where(c => c.IsCommander && c.MergedInto is null && c.Owner == ctx.Controller && c.Zone is Zone.Battlefield or Zone.Command)
                .Select(c => c.ManaValue).DefaultIfEmpty(0).Max(),
            QuantityKind.OtherAttackersSharingTypeWithTriggered => ctx.Trigger?.Subject is { } attackerId && State.GetCard(attackerId) is var trig && State.Combat is { } fight
                ? fight.Attacks.Select(a => State.GetCard(a.Attacker)).Count(o => o.Id != trig.Id && o.CurrentSubtypes.Where(Card.IsCreatureType).Any(trig.HasSubtype)
                    || (o.Id != trig.Id && (o.HasEveryCreatureType && trig.CurrentSubtypes.Any(Card.IsCreatureType) || trig.HasEveryCreatureType && o.CurrentSubtypes.Any(Card.IsCreatureType))))
                : 0,
            QuantityKind.SquadPaid => ctx.Source.SquadPaid,
            QuantityKind.OffspringPaid => (ResolvingSourceGone(ctx.Source) is { } offspringGone ? offspringGone.OffspringPaid : ctx.Source.OffspringPaid) ? 1 : 0,
            QuantityKind.VotesReceived => VotesIn(ctx).Count(v => v.Choice == $"p{(ctx.AffectedPlayer ?? ctx.Controller).Value}"),
            QuantityKind.OpponentsVotedOtherwise => OpponentsByVote(ctx, agreeing: false).Count(),
            QuantityKind.AffectedHandSize => State.GetPlayer(ctx.AffectedPlayer ?? ctx.Controller).Hand.Count,
            QuantityKind.AffectedCardsDrawnThisTurn => State.GetPlayer(ctx.AffectedPlayer ?? ctx.Controller).CardsDrawnThisTurn,
            QuantityKind.OpponentsCreaturesExiledThisTurn => State.OpponentsOf(ctx.Controller).Sum(o => State.GetPlayer(o).CreaturesExiledThisTurn),
            QuantityKind.YourCreaturesDiedThisTurn => State.GetPlayer(ctx.Controller).CreaturesDiedThisTurn,
            QuantityKind.DamageDealtToSelfThisTurn => DamageDealtThisTurnTo(ctx.Source),
            QuantityKind.CreaturesAttackedThisTurn => State.AttackersThisTurn.Count(a => a.Turn == State.TurnNumber),
            QuantityKind.OwnedInExile => State.Cards.Values.Count(c => c.Zone == Zone.Exile && c.Owner == (q.OfPlayers is { } ofWhom ? PlayersFor(ofWhom, ctx).Cast<PlayerId?>().FirstOrDefault() : ctx.Controller)
                && (q.Filter is null || Matches(q.Filter with { Controller = ControllerFilter.Any }, c, ctx.Controller, ctx.Source, ctx.Controller))),
            QuantityKind.CardTypesExiledWithSource => Enum.GetValues<CardType>().Count(t => State.Cards.Values.Any(c => c.Zone == Zone.Exile
                && c.ExiledWith == (ctx.Source.Id, LinkedVersion(ctx.Source)) && (c.Definition.Types & t) != 0)),
            QuantityKind.DifferentlyNamedTokens => State.PermanentsControlledBy(ctx.Controller).Where(c => c.Definition.IsToken).Select(c => c.Name).Distinct(StringComparer.Ordinal).Count(),
            QuantityKind.CardsExiledWithSource => State.Cards.Values.Count(c => c.Zone == Zone.Exile && c.ExiledWith == (ctx.Source.Id, LinkedVersion(ctx.Source))
                && (q.Filter is not { } exiledFilter || Matches(exiledFilter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller))),
            QuantityKind.ToughnessExiledWithSource => CardsExiledWith(ctx.Source).Sum(c => c.Definition.Toughness ?? 0),
            QuantityKind.PowerExiledWithSource => CardsExiledWith(ctx.Source).Sum(c => c.Definition.Power ?? 0),
            QuantityKind.ManaValueExiledWithSource => CardsExiledWith(ctx.Source).Sum(ManaValueOf),
            QuantityKind.ColorsExiledWithSource => CardsExiledWith(ctx.Source).SelectMany(c => c.Definition.ColorList).Distinct().Count(),
            QuantityKind.TriggeredPlayerHandSize =>ctx.Trigger?.Player is { } handOf ? State.GetPlayer(handOf).Hand.Count : 0,
            QuantityKind.OpponentsWithHandAtMost => State.OpponentsOf(ctx.Controller).Count(o => State.GetPlayer(o).Hand.Count <= q.Value),
            QuantityKind.PoisonCountersOf => q.OfPlayers is { } poisoned ? PlayersFor(poisoned, ctx).Distinct().Sum(p => State.GetPlayer(p).Poison) : 0,
            QuantityKind.CreaturesPutIntoYourGraveyardFromBattlefieldThisTurn => State.GetPlayer(ctx.Controller).OwnedCreaturesDiedThisTurn,
            QuantityKind.GreatestOpponentPoison => State.OpponentsOf(ctx.Controller).Select(o => State.GetPlayer(o).Poison).DefaultIfEmpty(0).Max(),
            QuantityKind.AffectedLifeLostThisTurn => State.GetPlayer(ctx.AffectedPlayer ?? ctx.Controller).LifeLostThisTurn,
            QuantityKind.TriggerAmount => ctx.Trigger?.Amount ?? 0,
            QuantityKind.TriggeredPlayers => ctx.Trigger?.Players?.Count ?? 0,
            QuantityKind.SacrificedToughness => ctx.Results.Sacrificed.Sum(id => State.GetCard(id).LastKnownInfo?.Toughness ?? State.GetCard(id).Toughness),
            QuantityKind.TimesDescendedThisTurn => State.GetPlayer(ctx.Controller).TimesDescendedThisTurn,
            QuantityKind.SurveilKeptOnTop => ctx.Results.SurveilKeptOnTop,
            QuantityKind.SacrificedPower => ctx.Results.Sacrificed.Sum(id => State.GetCard(id).LastKnownInfo?.Power ?? State.GetCard(id).Power),
            // A negative power counts as 0 (rule 107.1b).
            QuantityKind.TappedForCostPower => Math.Max(0, ctx.Results.TappedForCost.Sum(t => State.GetCard(t.Card) is var c && c.Version == t.Version && c.Zone == Zone.Battlefield
                ? StationValue(c.Power * StationMultiplier(c), c.Toughness, ctx.Controller)
                : c.LastKnownInfo is { } lki && lki.Version == t.Version ? StationValue(lki.Power * StationMultiplier(c), lki.Toughness, ctx.Controller) : 0)),
            QuantityKind.LifeLostThisWay => ctx.Results.LifeLost,
            QuantityKind.MilledThisWay => ctx.Results.Milled.Count(id => q.Filter is null
                || Matches(q.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), State.GetCard(id).Owner, ctx.Source, ctx.Controller)),
            QuantityKind.DestroyedThisWay => ctx.Results.Destroyed,
            QuantityKind.CardsCycledThisTurn => State.GetPlayer(ctx.Controller).CyclesThisTurn(State.TurnNumber),
            QuantityKind.AffectedDestroyedThisWay => ctx.Results.DestroyedControllers.Count(p => p == (ctx.AffectedPlayer ?? ctx.Controller)),
            QuantityKind.NonartifactCreaturesDestroyedThisWay => ctx.Results.DestroyedCards.Select(State.GetCard)
                .Count(c => (c.LastKnownInfo?.Types ?? c.Types) is var types && types.HasFlag(Cards.CardType.Creature) && !types.HasFlag(Cards.CardType.Artifact)),
            QuantityKind.ManaValueOwnedInExile => State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.Owner == ctx.Controller).Sum(ManaValueOf),
            QuantityKind.OpponentsWhosePermanentsReturned => ctx.Results.ReturnedFromControllers.Count(p => State.OpponentsOf(ctx.Controller).Contains(p)),
            QuantityKind.DestroyedMatching => ctx.Results.DestroyedCards.Select(State.GetCard)
                .Count(c => Matches(q.Filter!, c, c.LastKnownInfo?.Controller ?? c.Owner, ctx.Source, ctx.Controller, lastKnown: true)),
            QuantityKind.DamagedThisWay => ctx.Results.Damaged.Distinct().Count(),
            QuantityKind.GreatestPowerPutIntoGraveyardThisWay => ctx.Results.PutIntoGraveyard.Select(State.GetCard)
                .Where(c => c.Zone == Zone.Graveyard && (q.Filter is not { } gpFilter || Matches(gpFilter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller)))
                .Select(c => c.Power).DefaultIfEmpty(0).Max(),
            QuantityKind.CoinFlipsWon => ctx.Results.CoinFlipsWon,
            QuantityKind.CoinFlipsLost => ctx.Results.CoinFlipsLost,
            QuantityKind.ChosenNumber => ctx.Results.ChosenNumber,
            QuantityKind.PhasedOutThisWay => ctx.Results.PhasedOut,
            QuantityKind.PutIntoGraveyardThisWay => q.Filter is { } putFilter
                ? ctx.Results.PutIntoGraveyard.Select(State.GetCard).Count(c => Matches(putFilter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller))
                : ctx.Results.PutIntoGraveyard.Count,
            QuantityKind.StartingLife => Config.StartingLife,
            QuantityKind.OpponentsOwnedInExile => State.Cards.Values.Count(c => c.Zone == Zone.Exile && State.OpponentsOf(ctx.Controller).Contains(c.Owner)),
            QuantityKind.HalfStartingLifeRoundedUp => (Config.StartingLife + 1) / 2,
            QuantityKind.SourceManaValue => ManaValueOf(ctx.Source),
            QuantityKind.ExcessDamage => ctx.Results.ExcessDamage,
            QuantityKind.DamageDealtThisWay => ctx.Results.DamageDealt,
            QuantityKind.ExiledThisWay => ctx.Results.Exiled.Count(id => q.Filter is null
                || Matches(q.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), State.GetCard(id).Owner, ctx.Source, ctx.Controller)),
            QuantityKind.DistinctPowers => State.PermanentsControlledBy(ctx.Controller)
                .Where(c => c.IsCreature && (q.Filter is null || Matches(q.Filter, c, c.Controller, ctx.Source, ctx.Controller)))
                .Select(c => c.Power).Distinct().Count(),
            QuantityKind.DistinctManaValues => State.PermanentsControlledBy(ctx.Controller)
                .Where(c => q.Filter is null || Matches(q.Filter, c, c.Controller, ctx.Source, ctx.Controller))
                .Select(c => c.ManaValue).Distinct().Count(),
            QuantityKind.DistinctManaValuesOf => CardsFor(q.OfObjects!, ctx).Where(c => !c.FaceDown).Select(c => c.ManaValue).Distinct().Count(),
            QuantityKind.NotedLifeTotal or QuantityKind.GreatestSacrificedPower or QuantityKind.YourNontokenPermanentsReturned or QuantityKind.CombatKeywordsAmong
                or QuantityKind.GreatestCountOfAPlayer or QuantityKind.OpponentsControllingEntered or QuantityKind.CountersOnAffected => EvalMoons(q, ctx),
            QuantityKind.TotalPowerOf => CardsFor(q.OfObjects!, ctx).Sum(c => c.Power),
            QuantityKind.AffectedControls => State.PermanentsControlledBy(ctx.AffectedPlayer ?? ctx.Controller)
                .Count(c => Matches((q.Filter ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any }, c, c.Controller, ctx.Source, ctx.Controller)),
            QuantityKind.TotalManaValueOf => CardsFor(q.OfObjects!, ctx).Sum(ManaValueOf),
            QuantityKind.NotedAmount => ctx.Results.NotedAmount,
            QuantityKind.FoundThisWay => ctx.Results.Found.Count,
            QuantityKind.GreatestManaValue => State.PermanentsControlledBy(ctx.Controller)
                .Where(c => q.Filter is null || Matches(q.Filter, c, c.Controller, ctx.Source, ctx.Controller))
                .Select(c => c.ManaValue).DefaultIfEmpty(0).Max(),
            QuantityKind.AllSpellsCastThisTurn => State.SpellsCastThisTurnCount,
            QuantityKind.OtherSpellsCastThisTurn => Math.Max(0, State.SpellsCastThisTurnCount - (ctx.Source.WasCast ? 1 : 0)),
            QuantityKind.LibrarySize => State.GetPlayer(ctx.Controller).Library.Count,
            QuantityKind.DevouredCreatures => ctx.Source.Devoured.Select(d => (Card: State.GetCard(d.Card), d.Version))
                .Count(d => d.Card.LastKnownInfo?.Version == d.Version
                    && (q.Filter is not { } devouredFilter || Matches(devouredFilter with { Controller = ControllerFilter.Any }, d.Card, d.Card.LastKnownInfo!.Controller, ctx.Source, ctx.Controller, lastKnown: true))),
            QuantityKind.DelvedCards => ctx.Source.Delved.Select(d => State.GetCard(d.Card)).Where((c, i) => c.Version == ctx.Source.Delved[i].Version).Count(c => c.Zone == Zone.Exile
                && (q.Filter is not { } delvedFilter || Matches(delvedFilter with { Controller = ControllerFilter.Any }, c, c.Owner, ctx.Source, ctx.Controller))),
            QuantityKind.SpellsCastThisTurn => State.GetPlayer(ctx.Controller).SpellsCastThisTurn.Select(State.GetCard)
                .Count(c => q.Filter is null || Matches(q.Filter with { Controller = ControllerFilter.Any }, c, ctx.Controller, ctx.Source, ctx.Controller)),
            QuantityKind.GreatestManaValueSpellsCast => State.GetPlayer(ctx.Controller) is var caster
                ? caster.SpellsCastThisTurn.Select((id, i) => (Card: State.GetCard(id), Value: caster.SpellManaValuesThisTurn[i]))
                    .Where(s => q.Filter is null || Matches(q.Filter with { Controller = ControllerFilter.Any }, s.Card, ctx.Controller, ctx.Source, ctx.Controller))
                    .Select(s => s.Value).DefaultIfEmpty(0).Max() : 0,
            QuantityKind.SpellsCastBeforeTriggered => SpellsCastBefore(ctx)
                .Count(c => q.Filter is null || Matches(q.Filter with { Controller = ControllerFilter.Any }, c, ctx.Controller, ctx.Source, ctx.Controller)),
            QuantityKind.TriggeredColors => ctx.Trigger?.Subject is { } colored ? ColorsOf(State.GetCard(colored)).Count : 0,
            QuantityKind.SourceCounters => SourceCounterCount(ctx, q.Counter),
            QuantityKind.SourceCountersAll => SourceCounterCount(ctx, null),
            QuantityKind.TargetsOnBattlefield => CardsFor(new Subject(SubjectKind.EachTarget), ctx).Count(c => c.Zone == Zone.Battlefield),
            QuantityKind.DestroyedManaValue => ctx.Results.DestroyedCards.Select(State.GetCard).Sum(c => c.LastKnownInfo?.ManaValue ?? c.ManaValue),
            QuantityKind.CardTypesAmongPermanents => System.Numerics.BitOperations.PopCount((uint)State.Battlefield.Select(State.GetCard)
                .Where(c => Matches(q.Filter!, c, c.Controller, ctx.Source, ctx.Controller)).Aggregate(CardType.None, (all, c) => all | c.Types)),
            QuantityKind.CardTypesAmongBatch => new[] { CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Instant, CardType.Kindred, CardType.Land, CardType.Planeswalker, CardType.Sorcery }
                .Count(t => (ctx.Trigger?.Batch ?? new List<(CardId, int)>()).Select(b => State.GetCard(b.Card)).Concat(ctx.Trigger?.Subject is { } one && ctx.Trigger.Batch is null ? new[] { State.GetCard(one) } : Array.Empty<Card>())
                    .Any(c => c.Definition.Is(t))),
            QuantityKind.CreatedThisWay => ctx.Results.Created.Count,
            QuantityKind.GreatestManaValueMilledThisWay => ctx.Results.Milled.Select(id => ManaValueOf(State.GetCard(id))).DefaultIfEmpty(0).Max(),
            QuantityKind.RevealedUntilThisWay => ctx.Results.RevealedCount,
            QuantityKind.CountersOnCreator => q.BoundTo is { } creator && State.GetCard(creator.Card) is { Zone: Zone.Battlefield } maker && maker.Version == creator.Version
                ? maker.CounterCount(q.Counter) : 0,
            QuantityKind.PlayersWhoLostTheGame => State.Players.Count(p => p.HasLost),
            QuantityKind.AsCastQuantity => ctx.Source.AsCastQuantityValue,
            QuantityKind.TimesThisResolvedThisTurn => ctx.Ability is { } resolvingAbility ? ctx.Source.ResolvedThisTurn.GetValueOrDefault(resolvingAbility) : 0,
            QuantityKind.ChosenTotalPower => ctx.Results.Chosen.Select(State.GetCard).Where(c => c.Zone == Zone.Battlefield).Sum(c => c.Power),
            QuantityKind.ChosenTotalToughness => ctx.Results.Chosen.Select(State.GetCard).Where(c => c.Zone == Zone.Battlefield).Sum(c => c.Toughness),
            QuantityKind.YourNontokenCreaturesDiedThisTurn => State.GetPlayer(ctx.Controller).NontokenCreaturesDiedThisTurn,
            QuantityKind.TriggeredExcessDamageThisTurn => ctx.Trigger?.Subject is { } excessId && State.GetCard(excessId) is { } excessCard
                && excessCard.ExcessDamageThisTurn.Turn == State.TurnNumber && excessCard.ExcessDamageThisTurn.Version == (ctx.Trigger.SubjectVersion) ? excessCard.ExcessDamageThisTurn.Amount : 0,
            // A face-down exiled card has no mana cost, so mana value 0 (rule 708.2).
            QuantityKind.GreatestManaValueInExile => State.Players.SelectMany(p => p.Exile).Select(State.GetCard).Select(c => c.FaceDown ? 0 : ManaValueOf(c)).DefaultIfEmpty(0).Max(),
            QuantityKind.EnergyPaidOrLostThisTurn => State.GetPlayer(ctx.Controller).EnergyPaidOrLostThisTurn,
            QuantityKind.OpponentsLifeLostThisTurn => State.OpponentsOf(ctx.Controller).Sum(o => State.GetPlayer(o).LifeLostThisTurn),
            QuantityKind.GreatestOpponentLifeLostThisTurn => State.OpponentsOf(ctx.Controller).Select(o => State.GetPlayer(o).LifeLostThisTurn).DefaultIfEmpty(0).Max(),
            QuantityKind.SourceSpellX => State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == ctx.Source.Id)?.X ?? ctx.Trigger?.SpellX ?? 0,
            QuantityKind.BeheldPower => ctx.Source.Beheld.Count > 0 ? BeheldPower(State.GetCard(ctx.Source.Beheld[0].Card), ctx.Source.Beheld[0].Version) : 0,
            QuantityKind.OpponentsGraveyardCount => State.OpponentsOf(ctx.Controller).Sum(o => State.GetPlayer(o).Graveyard.Count),
            QuantityKind.GreatestOtherPower => State.PermanentsControlledBy(ctx.Controller).Where(c => c.IsCreature && c.Id != ctx.Source.Id)
                .Select(c => c.Power).DefaultIfEmpty(0).Max(),
            QuantityKind.TriggeredPower => ctx.Trigger is { Subject: { } t } about ? TriggeredPowerOf(State.GetCard(t), about.SubjectVersion) : 0,
            QuantityKind.TriggeredPowerToughnessDifference => Math.Abs(Eval(new Quantity(0, QuantityKind.TriggeredPower), ctx) - Eval(new Quantity(0, QuantityKind.TriggeredToughness), ctx)),
            QuantityKind.ChosenPowerDifference => ctx.Results.Chosen.Count == 2 ? Math.Abs(State.GetCard(ctx.Results.Chosen[0]).Power - State.GetCard(ctx.Results.Chosen[1]).Power) : 0,
            QuantityKind.TriggeredToughness => ctx.Trigger is { Subject: { } tt } aboutT ? TriggeredToughnessOf(State.GetCard(tt), aboutT.SubjectVersion) : 0,
            QuantityKind.RingBearerPower => RingBearerOf(ctx.Controller) is { } bearer ? bearer.Power : 0,
            QuantityKind.Sum => q.Parts?.Sum(part => Eval(part, ctx)) ?? 0,
            QuantityKind.BatchCount => ctx.Trigger?.Batch?.Count ?? 0, // "that many": also those that have left since
            QuantityKind.BatchTotalPower => ctx.Trigger?.Batch?.Sum(b => State.GetCard(b.Card) is var bc && bc.Zone != Zone.Battlefield && bc.LastKnownInfo is { } bl ? bl.Power : bc.Power) ?? 0,
            QuantityKind.RedNoncombatDamageThisTurn => State.GetPlayer(ctx.Controller).RedNoncombatDamageThisTurn,
            QuantityKind.MaxOf => q.Parts?.Select(part => Eval(part, ctx)).DefaultIfEmpty(0).Max() ?? 0,
            QuantityKind.CreaturesLeftYourControlThisTurn => State.GetPlayer(ctx.Controller).CreaturesLeftThisTurn,
            QuantityKind.CaveManaSpentOnSource => ctx.Source.CaveManaSpent,
            QuantityKind.TargetLoyalty or QuantityKind.DistinctPowersAmongYourCreatures or QuantityKind.GreatestManaValueInYourGraveyard
                or QuantityKind.TargetPlayerMilledThisTurn or QuantityKind.DrawnThisWay or QuantityKind.Domain or QuantityKind.DiscardedThisTurn or QuantityKind.PlayersWhoDiscardedThisTurn or QuantityKind.DilemmasThisTurn or QuantityKind.CreatureTypesAmongNonBorg
                or QuantityKind.PlaneswalkerTypesAmongYours or QuantityKind.OpponentsWhoDiscardedFewer or QuantityKind.ColorsAmongYourMatching or QuantityKind.CreatureTypesAmongYours
                or QuantityKind.UnspentMana => EvalFracture(q, ctx),
            QuantityKind.CardsYouDrewThisTurn or QuantityKind.TriggeredSpellX or QuantityKind.ManaSpentOnSource or QuantityKind.ManaSpentOnTarget
                or QuantityKind.TwoToThe or QuantityKind.AffectedHalfLifeRoundedDown or QuantityKind.AffectedThirdLifeRoundedUp or QuantityKind.AffectedHalfHandRoundedDown
                or QuantityKind.AffectedHalfPermanentsRoundedDown or QuantityKind.TriggeredSpellColorsSpent or QuantityKind.TargetHandSize
                or QuantityKind.DifferentlyNamedYouControl or QuantityKind.PermanentsPutIntoGraveyardThisTurn
                or QuantityKind.YourNontokenCreaturesDestroyedThisWay or QuantityKind.AffectedHalfHandRoundedUp
                or QuantityKind.AffectedHalfCreaturesRoundedUp or QuantityKind.TriggeredPlayerNoncreatureSpellsThisTurn
                or QuantityKind.TriggeredManaValue or QuantityKind.TriggeredBlueSymbols or QuantityKind.CrewersOfSourceThisTurn or QuantityKind.TargetPlayersNotDiscarding or QuantityKind.TriggeredSpellModeChoices => EvalAcademy(q, ctx),
            QuantityKind.Difference or QuantityKind.AbsoluteDifference or QuantityKind.Per or QuantityKind.CardTypesInAllGraveyards or QuantityKind.CardTypesAmongPermanentsAndGraveyard or QuantityKind.CardTypesInOpponentsGraveyards or QuantityKind.CardTypesInYourGraveyard or QuantityKind.PermanentTypesInYourGraveyard or QuantityKind.CardTypesYouSacrificedThisTurn or QuantityKind.ColorsAmongYourPermanents or QuantityKind.YourPermanentsOpponentsControl or QuantityKind.CounterKindsOnSource or QuantityKind.ExiledManaValue
                or QuantityKind.PlayersWhoLostLifeThisTurn or QuantityKind.OpponentsWhoLostLifeThisTurn or QuantityKind.OpponentsCombatDamagedBySourceOrDragon or QuantityKind.GreatestPowerAsCast or QuantityKind.TriggeredCounterCount or QuantityKind.SacrificedManaValue
                or QuantityKind.EnteredThisTurnCount or QuantityKind.EnteredThisTurnEver or QuantityKind.OpponentsControlling or QuantityKind.TriggeredPlusOneCounters
                or QuantityKind.DamageToOpponentsThisTurn or QuantityKind.SourceDamageToTriggeredPlayerThisTurn
                => EvalHeroesCommander(q, ctx),
            QuantityKind.TriggeredChosenColors => ctx.Trigger is { Subject: { } coloredId } coloredAbout && State.GetCard(coloredId) is var colored
                ? (colored.Version != coloredAbout.SubjectVersion && colored.LastKnownInfo is { } coloredLast && coloredLast.Version == coloredAbout.SubjectVersion ? coloredLast.Colors : ColorsOf(colored))
                    .Distinct().Count(ctx.Source.ChosenColors.Contains) : 0,
            QuantityKind.CreaturesBlockedBySource => State.Combat?.Attacks.Count(a => a.Blockers.Contains(ctx.Source.Id)) ?? 0,
            QuantityKind.HalfRoundedUp => (Math.Max(0, Eval(q.Parts![0], ctx)) + 1) / 2, // rule 107.1a
            QuantityKind.HalfRoundedDown => Math.Max(0, Eval(q.Parts![0], ctx)) / 2,
            QuantityKind.DividedRoundedDown => Math.Max(0, Eval(q.Parts![0], ctx)) / q.Index,
            QuantityKind.Devotion => DevotionTo(ctx.Controller, q.Filter?.Colors ?? Array.Empty<string>()),
            QuantityKind.PlayersWhoDrewThisWay => ctx.Results.PlayersWhoDrew.Count(p => q.Filter?.Controller != ControllerFilter.Opponent || p != ctx.Controller),
            QuantityKind.OpponentsWithFewer => State.OpponentsOf(ctx.Controller).Count(o => OpponentMeasure(q.Measure!, o) < OpponentMeasure(q.Measure!, ctx.Controller)),
            QuantityKind.OpponentsWithMore => State.OpponentsOf(ctx.Controller).Count(o => OpponentMeasure(q.Measure!, o) > OpponentMeasure(q.Measure!, ctx.Controller)),
            QuantityKind.AffectedColors or QuantityKind.AffectedManaValue or QuantityKind.AffectedAttacksThisTurn or QuantityKind.AffectedCreatureTypes or QuantityKind.FoundPower or QuantityKind.FoundToughness => EvalOrigins(q, ctx),
            QuantityKind.ManaValueSum or QuantityKind.ColorsAmongYourPermanentsAndSpellsThisTurn or QuantityKind.BlockersOfTriggered or QuantityKind.UnattachedForCostManaValue or QuantityKind.DiscardedPower or QuantityKind.ControlGainedThisWay or QuantityKind.FoundManaValue or QuantityKind.DiscardedManaValue or QuantityKind.FoundMatching
                or QuantityKind.CardTypesAmongDiscarded or QuantityKind.CardTypesAmongSpellsCastThisTurn or QuantityKind.CreaturesDiedThisTurn or QuantityKind.CountersRemovedThisWay or QuantityKind.TimesYouCycledThisName
                or QuantityKind.SpellsAndAbilitiesCounteredThisWay or QuantityKind.Rolled or QuantityKind.OtherRolled or QuantityKind.OpponentsDealtCombatDamage => EvalHeroes(q, ctx),
            QuantityKind.PermanentsSacrificedThisTurn => State.PermanentsSacrificedThisTurn,
            QuantityKind.YouSacrificedThisTurn => q.Filter is { } sacrificedKind
                ? State.GetPlayer(ctx.Controller).SacrificedThisTurn.Select(State.GetCard).Count(c => Matches(sacrificedKind, c, c.Owner, ctx.Source, ctx.Controller))
                : State.GetPlayer(ctx.Controller).SacrificedThisTurn.Count,
            QuantityKind.SacrificedThisWay => ctx.Results.Sacrificed.Count,
            QuantityKind.AmassedPower => ctx.Results.Amassed is { } army ? PowerOrLastKnown(State.GetCard(army)) : 0,
            QuantityKind.AttackingCount => State.Combat?.Attacks.Select(a => State.GetCard(a.Attacker))
                .Count(c => q.Filter is null || Matches(q.Filter, c, c.Controller, ctx.Source, ctx.Controller)) ?? 0,
            _ => throw new NotSupportedException($"Quantity {q.Kind} is not implemented."),
        };
        return value * q.Multiplier + q.Offset;
    }

    private int OpponentMeasure(string what, PlayerId player) => what switch
    {
        "life" => State.GetPlayer(player).Life,
        "creatures" => State.PermanentsControlledBy(player).Count(c => c.IsCreature),
        "lands" => State.PermanentsControlledBy(player).Count(c => c.Is(CardType.Land)),
        "cards" => State.GetPlayer(player).Hand.Count,
        _ => throw new NotSupportedException($"Unknown comparison '{what}'."),
    };

    /// <summary>Quantities that need a resolving spell's targets or results (checked only while it resolves).</summary>
    /// <summary>A quantity worked out for each object a static ability affects.</summary>
    private static bool DependsOnAffected(Quantity? q) =>
        q is not null && (q.Kind is QuantityKind.CountersOnAffected or QuantityKind.AffectedDestroyedThisWay or QuantityKind.AffectedColors or QuantityKind.AffectedHandSize or QuantityKind.OtherCreaturesSharingTypeWithAffected or QuantityKind.OtherCreaturesYouControlNamedLikeAffected or QuantityKind.EquipmentAttachedToAffected or QuantityKind.AffectedAttacksThisTurn or QuantityKind.AffectedCreatureTypes or QuantityKind.AffectedManaValue || (q.Parts?.Any(DependsOnAffected) ?? false));

    private static bool DependsOnTargets(Quantity q) => q.Kind is QuantityKind.TargetPower or QuantityKind.TargetToughness or QuantityKind.TargetManaValue or QuantityKind.TargetColors
        or QuantityKind.X or QuantityKind.TriggerAmount or QuantityKind.TriggeredPower or QuantityKind.TriggeredToughness or QuantityKind.SacrificedPower or QuantityKind.SacrificedToughness or QuantityKind.TappedForCostPower or QuantityKind.TappedForCostCount
        or QuantityKind.LifeLostThisWay or QuantityKind.MilledThisWay or QuantityKind.DestroyedThisWay or QuantityKind.AffectedDestroyedThisWay or QuantityKind.ExcessDamage or QuantityKind.ExiledThisWay
        or QuantityKind.DiscardedThisWay or QuantityKind.ReturnedThisWay or QuantityKind.EnteredThisWay or QuantityKind.GreatestDiscardedByAPlayerThisWay or QuantityKind.GreatestManaValueDiscardedThisWay or QuantityKind.EvidenceX or QuantityKind.TargetsTotalPower or QuantityKind.TargetsTotalManaValue or QuantityKind.TappedPower or QuantityKind.YourSacrificedToughness or QuantityKind.MilledManaValue or QuantityKind.TappedThisWay or QuantityKind.ManaSpent
        || q.ControlledByTarget || q.ControlledByEachTarget || q.ControlledByTriggeredPlayer;

    /// <summary>The amount a pending trigger is about, while its targets are chosen and checked ("with equal or lesser mana value than that spell").</summary>
    private int _triggeredAmount;

    /// <summary>
    /// What a creature tapped for a station cost counts: its power, or its toughness when that is greater and its controller controls a
    /// permanent saying "each creature you control with toughness greater than its power stations permanents using its toughness".
    /// </summary>
    /// <summary>"Stations Spacecraft as though its power were tripled".</summary>
    private static int StationMultiplier(Card c) => !c.LostAllAbilities && c.Definition.CrewsAndStationsTripled ? 3 : 1;

    private int StationValue(int power, int toughness, PlayerId controller) =>
        toughness > power && State.PermanentsControlledBy(controller).Any(p => p.HasTextAbilities && p.Definition.StationsWithToughness) ? toughness : power;

}
