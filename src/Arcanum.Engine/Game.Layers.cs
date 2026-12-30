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
    /// <summary>Mana value; a spell on the stack counts the X chosen for it (rule 202.3e).</summary>
    /// <summary>The number of times a mode was chosen for this spell (rule 700.2): its modal ability on the stack, or as it was cast.</summary>
    private int ModeChoicesOf(Card spell) =>
        State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == spell.Id) is { Ability: { } narrowed }
            ? narrowed.Effects.Count(x => x is ModeEffects) : spell.ModeChoices;

    private int ManaValueOf(Card card)
    {
        int value = card.ManaValue;
        if (card.Zone == Zone.Stack && card.Definition.ManaCost.XCount > 0 && State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == card.Id) is { } spell)
            value += spell.X * card.Definition.ManaCost.XCount;
        return value;
    }

    /// <summary>
    /// Whether <paramref name="obj"/> (controlled by <paramref name="objController"/>) fits the filter, seen from the ability's side.
    /// With <paramref name="lastKnown"/>, a permanent that left the battlefield is judged as it last existed there (rule 603.10a).
    /// </summary>
    private bool Matches(ObjectFilter filter, Card obj, PlayerId objController, Card? source, PlayerId sourceController, bool lastKnown = false)
    {
        var lk = lastKnown && obj.Zone != Zone.Battlefield ? obj.LastKnownInfo : null;
        var types = lk?.Types ?? obj.Types;
        bool HasSubtype(string s) => lk?.HasSubtype(s) ?? obj.HasSubtype(s);
        bool HasKeyword(Keyword k) => lk?.Keywords.Contains(k) ?? obj.Has(k);
        int power = lk?.Power ?? obj.Power, toughness = lk?.Toughness ?? obj.Toughness;
        var colors = lk?.Colors ?? ColorsOf(obj);
        var supertypes = lk?.Supertypes ?? obj.Supertypes;
        var attachedTo = lk is null ? obj.AttachedTo : lk.AttachedTo;
        if (filter.Types != 0 && (types & filter.Types) == 0) return false;
        if ((types & filter.AllTypes) != filter.AllTypes) return false;
        if ((types & filter.ExcludedTypes) != 0) return false;
        if (filter.Subtype is { } subtype && !HasSubtype(subtype)) return false;
        if (filter.Controller == ControllerFilter.You && objController != sourceController) return false;
        if (filter.Controller == ControllerFilter.Opponent && objController == sourceController) return false;
        if (filter.Other && source is not null && obj.Id == source.Id) return false;
        if (filter.NotCard is { } notCard && obj.Id == notCard) return false;
        if (filter.OnlyCard is { } onlyCard && (obj.Id != onlyCard || filter.OnlyCardVersion is { } onlyVersion && obj.Version != onlyVersion)) return false;
        if (filter.ControlledByEnchantedPlayer && (source is null || EnchantedPlayerOf(source) != objController)) return false;
        if (filter.AttachedToEnchantedPlayer && (source is null || EnchantedPlayerOf(source) is not { } cursedOne || obj.AttachedPlayer != cursedOne)) return false;
        if (filter.AttachedToYou && obj.AttachedPlayer != sourceController) return false;
        if (filter.NotNamedLikeCursesOnEnchantedPlayer && source is not null && EnchantedPlayerOf(source) is { } cursed
            && State.Battlefield.Select(State.GetCard).Any(c => c.AttachedPlayer == cursed && c.HasSubtype("Curse") && c.Name == obj.Name)) return false;
        if (filter.SharesCreatureTypeWithHost && ((source?.Zone == Zone.Battlefield ? source.AttachedTo : source?.LastKnownInfo?.AttachedTo) is not { } sharedHost
            || obj.Id == sharedHost // "each other creature … that shares a creature type with it"
            || !SharesCreatureType(obj, State.GetCard(sharedHost)))) return false;
        if (filter.IsGranter && filter.OnlyCard is null) return false;
        if (filter.HasActivatedAbility && !obj.Abilities.Any(a => a is ActivatedAbility) && !obj.ManaOptions.Any()) return false;
        if (filter.DoubleFaced && !obj.IsDoubleFaced) return false;
        if (filter.CastWithManaFromSource && (source is null || !obj.ManaSourcesSpent.Contains(source.Id))) return false;
        if (filter.NoAbilities && !(obj.Zone == Zone.Battlefield && obj.LosesAbilities)
            && !(string.IsNullOrWhiteSpace(obj.Definition.OracleText) && (obj.Zone != Zone.Battlefield || !obj.Abilities.Any()))) return false;
        if (filter.MaxManaValueSourceX && (source is null || ManaValueOf(obj) > source.CastX)) return false;
        if (filter.EnchantedByYours && !State.Battlefield.Select(State.GetCard).Any(c => c.AttachedTo == obj.Id && c.HasSubtype("Aura") && c.Controller == sourceController)) return false;
        if (filter.MinPower is { } min && power < min) return false;
        if (filter.MaxPower is { } maxPower && power > maxPower) return false;
        if (filter.MinToughness is { } minToughness && toughness < minToughness) return false;
        if (filter.MinManaValue is { } minMv && ManaValueOf(obj) < minMv) return false;
        if (filter.MaxManaValue is { } maxMv && ManaValueOf(obj) > maxMv) return false;
        if (filter.Token is { } token && obj.IsOrWasToken != token) return false;
        if (filter.SameOwnerAsSource && obj.Owner != source?.Owner) return false;
        if (filter.Colors is { Count: > 0 } wanted && !colors.Any(wanted.Contains)) return false;
        if (filter.NotColors is { Count: > 0 } unwanted && colors.Any(unwanted.Contains)) return false;
        if (filter.Keyword is { } keyword && !HasKeyword(keyword)) return false;
        if (filter.WithoutKeyword is { } without && HasKeyword(without)) return false;
        if (filter.Tapped is { } tapped && (lk?.Tapped ?? obj.Tapped) != tapped) return false;
        if (filter.FaceDown is { } faceDown && (lk?.TurnedFaceDown ?? (obj.TurnedFaceDown || obj.Zone == Zone.Exile && obj.FaceDown)) != faceDown) return false; // a card exiled face down counts too
        if (filter.TwoOrMoreCardTypes && System.Numerics.BitOperations.PopCount((uint)(obj.Types & ~CardType.Kindred)) + (obj.Is(CardType.Kindred) ? 1 : 0) < 2) return false;
        if (filter.ManaValueParityChosen && (source?.ChosenParity is not { } mvParity || (obj.ManaValue % 2 == 0 ? "even" : "odd") != mvParity)) return false;
        if (filter.ManaValueParity is { } fixedParity && (obj.ManaValue % 2 == 0 ? "even" : "odd") != fixedParity) return false;
        if (filter.PowerParityChosen && (source?.ChosenParity is not { } powerParity || (obj.Power % 2 == 0 ? "even" : "odd") != powerParity)) return false;
        if (filter.NotNamedLikeSource && source is not null && HasName(obj, source.Name)) return false;
        if (filter.NamedLikeSource && (source is null || !HasName(obj, source.Name))) return false;
        if (filter.NotNamedLikeYourRooms)
        {
            var names = obj.PrintedDefinition.SplitHalves?.Select(h => h.Name).ToList() ?? new List<string> { obj.Name };
            if (State.PermanentsControlledBy(sourceController).Any(r => r.HasSubtype("Room") && names.Any(n => HasName(r, n)))) return false;
        }
        if (filter.NotNamedLikeYourTokens && State.PermanentsControlledBy(sourceController).Any(t => t.Definition.IsToken && t.Id != obj.Id && t.Name == obj.Name)) return false;
        if (filter.NotNamedLikeYour is { } namesakeType && State.PermanentsControlledBy(sourceController).Any(p => p.Id != obj.Id && p.HasSubtype(namesakeType) && HasName(p, obj.Name))) return false;
        if (filter.NotNamedLikeYourOtherPermanents && State.PermanentsControlledBy(sourceController).Any(p => p.Id != obj.Id && p.Name == obj.Name)) return false;
        if (filter.NotAttachedToSource && source is not null
            && (source.Zone == Zone.Battlefield || source.LastKnownInfo is null ? source.AttachedTo : source.LastKnownInfo.AttachedTo) == obj.Id) return false;
        if (filter.Supertype != 0 && (supertypes & filter.Supertype) == 0) return false;
        if (filter.ExcludedSupertype != 0 && (supertypes & filter.ExcludedSupertype) != 0) return false;
        if (filter.MaxManaValueLandCount && obj.ManaValue > State.PermanentsControlledBy(sourceController).Count(c => c.Is(CardType.Land))) return false;
        if (filter.MaxManaValueYourCounters && obj.ManaValue > State.PermanentsControlledBy(sourceController).Sum(c => c.Counters.Values.Sum())) return false;
        if (filter.ExcludedSubtype is { } excluded && HasSubtype(excluded)) return false;
        if (filter.Name is { } name && (lk?.Name ?? obj.Name) != name) return false;
        if (filter.NotName is { } notName && (lk?.Name ?? obj.Name) == notName) return false;
        if (filter.MaxManaValueSpentOnSource && (source is null || ManaValueOf(obj) > source.ManaSpent)) return false;
        if (filter.HasWarp && obj.Definition.Warp is null && !(obj.Zone == Zone.Hand && State.PermanentsControlledBy(obj.Owner).Any(p => p.HasTextAbilities
            && p.Definition.GrantsWarp is var (warpCards, _) && Matches(warpCards with { Controller = ControllerFilter.Any }, obj, obj.Owner, p, obj.Owner)))) return false;
        if (filter.CastForWarp && !obj.CastForWarp) return false;
        if (filter.MaxManaValueColorsSpentOnSource && (source is null || ManaValueOf(obj) > source.SpentManaTypes
                .Where(t => t is Mana.ManaType.White or Mana.ManaType.Blue or Mana.ManaType.Black or Mana.ManaType.Red or Mana.ManaType.Green).Distinct().Count())) return false;
        if (filter.MaxManaValueControllersGraveyard && ManaValueOf(obj) > State.GetPlayer(obj.Controller).Graveyard.Count) return false;
        if (filter.OwnedByYou && obj.Owner != sourceController) return false;
        if (filter.PutIntoZoneThisTurn && obj.ZoneChangedTurn != State.TurnNumber) return false;
        if (filter.AttackingYou && !(State.Combat?.FindAttack(obj.Id) is { Battle: false } atYou && atYou.Defender == sourceController)) return false;
        if (filter.AttackingEnchantedPlayer && (source?.AttachedPlayer is not { } cursedPlayer || State.Combat?.FindAttack(obj.Id) is not { Planeswalker: null } atThem || atThem.Defender != cursedPlayer)) return false;
        if (filter.AttackingYouDirectly && (State.Combat?.FindAttack(obj.Id) is not { } direct || direct.Defender != sourceController || direct.Planeswalker is not null)) return false;
        if (filter.CrewedSourceThisTurn && (source is null || !State.CrewedThisTurn.Any(c => c.Vehicle == source.Id && c.Crewer == obj.Id && c.Turn == State.TurnNumber))) return false;
        if (filter.SaddledSourceThisTurn && (source is null || !State.SaddledThisTurn.Any(c => c.Mount == source.Id && c.Saddler == obj.Id && c.SaddlerVersion == obj.Version && c.Turn == State.TurnNumber))) return false;
        if (filter.AttackingTriggeredDefender && !(DefendingPlayerOfTriggered() is { } thatPlayer && State.Combat?.FindAttack(obj.Id) is { Planeswalker: null } atThat && atThat.Defender == thatPlayer)) return false;
        if (filter.ControlledByDefender && !(source is not null && State.Combat?.FindAttack(source.Id) is { } byAttack && obj.Controller == byAttack.Defender)) return false;
        if (filter.SharesCreatureTypeWithSource && (source is null || !SharesCreatureType(obj, source))) return false;
        if (filter.AttackingYourOpponent && (State.Combat?.FindAttack(obj.Id) is not { } onOpponent || onOpponent.Planeswalker is not null
                                             || onOpponent.Defender == sourceController || !State.OpponentsOf(sourceController).Contains(onOpponent.Defender))) return false;
        if (filter.FromGraveyard && !(obj.Zone == Zone.Stack ? obj.CastFromGraveyard : obj.EnteredFrom == Zone.Graveyard)) return false;
        if (filter.SnowOrCouldProduceColorless && !(obj.Supertypes.HasFlag(Supertype.Snow)
                || obj.ManaOptions.Any(o => o.Produces > 0 && o.Types.Contains(Mana.ManaType.Colorless)))) return false;
        if (filter.ManaCostIs is { } manaCosts && (obj.Definition.NoManaCost || obj.Definition.Types.HasFlag(CardType.Land)
                || !manaCosts.Contains(obj.Definition.ManaCost.ToString()))) return false;
        if (filter.CouldProduceColorless && !obj.ManaOptions.Any(o => o.Produces > 0 && o.Types.Contains(Mana.ManaType.Colorless))) return false;
        if (filter.EnteredOrCastFromGraveyard && !(obj.EnteredFrom == Zone.Graveyard || obj.EnteredCastFromGraveyard)) return false;
        if (filter.EnteredFromHand && obj.EnteredFrom != Zone.Hand) return false;
        if (filter.DealtDamageThisTurnByYourSource
            && !obj.DamagedThisTurnBy.Any(d => d.Turn == State.TurnNumber && d.Version == obj.Version && d.Controller == sourceController)) return false;
        if (filter.CastWithMana && !(obj.WasCast && obj.ManaSpent > 0)) return false;
        if (filter.Modal && (obj.Zone == Zone.Stack ? ModeChoicesOf(obj) == 0 : obj.Definition.Spell?.Modes is null)) return false;
        // Its cost is worked out where it is cast from (before it moves to the stack) or on the stack.
        if (filter.CastFromGraveyardOrExile && !(obj.Zone is Zone.Graveyard or Zone.Exile || obj.Zone == Zone.Stack && (obj.CastFromGraveyard || obj.CastFromExile))) return false;
        if (filter.ManaValuePowerOrToughnessIsChosenNumber && (source?.ChosenNumber is not { } chosenNumber
            || !(ManaValueOf(obj) == chosenNumber || (obj.IsCreature && (obj.Power == chosenNumber || obj.Toughness == chosenNumber))))) return false;
        if (filter.ManaValueIsChosenNumber && (source?.ChosenNumber is not { } mvNumber || ManaValueOf(obj) != mvNumber)) return false;
        if (filter.HasAttachedSubtype is { } attachedSubtype
            && !State.Battlefield.Select(State.GetCard).Any(a => a.AttachedTo == obj.Id && a.HasSubtype(attachedSubtype))) return false;
        if (filter.EnteredOrCastFromExile && !(obj.EnteredFrom == Zone.Exile || obj.EnteredCastFromExile)) return false;
        if (filter.EnteredFromExile && obj.EnteredFrom != Zone.Exile) return false;
        if (filter.CastFromHand && !obj.CastFromHand) return false;
        if (filter.Kicked && !obj.Kicked) return false;
        if (filter.NotCastFromHand && (obj.CastFromHand || obj.Zone == Zone.Hand)) return false;
        if (filter.CastNotFromHand && (!obj.WasCast || obj.CastFromHand)) return false;
        if (filter.BasePower is { } basePower && obj.BasePower != basePower) return false;
        if (filter.BaseToughness is { } baseToughness && obj.BaseToughness != baseToughness) return false;
        if (filter.BasePowerOrToughness is { } baseStat && obj.BasePower != baseStat && obj.BaseToughness != baseStat) return false;
        if (filter.PowerAboveBase && !(obj.IsCreature && obj.Power > obj.BasePower)) return false;
        if (filter.BasePowerOrToughnessAtMost is { } baseMax && !(obj.BasePower <= baseMax || obj.BaseToughness <= baseMax)) return false;
        if (filter.ControlledByMonarch && State.Monarch != objController) return false;
        if (filter.DiscardedOrMilledThisTurn && !(obj.Zone == Zone.Graveyard && (obj.DiscardedTurn == State.TurnNumber || obj.FromLibraryToGraveyardTurn == State.TurnNumber))) return false;
        if (filter.ControllerCombatDamagedBySubtype is { } hurtBy
            && State.GetPlayer(objController).CombatDamageSourceSubtypesThisTurn.Where(s => string.Equals(s.Subtype, hurtBy, StringComparison.OrdinalIgnoreCase)).Select(s => (s.Card, s.Version)).Distinct().Count() < filter.ControllerCombatDamagedBySubtypeCount) return false;
        if (filter.MaxManaValueGraveyardCount is { } yardFilter && obj.ManaValue > State.GetPlayer(sourceController).Graveyard.Select(State.GetCard)
                .Count(c => Matches(yardFilter with { Controller = ControllerFilter.Any }, c, c.Owner, source, sourceController))) return false;
        if (filter.WasCast is { } wasCast && obj.WasCast != wasCast) return false;
        if (filter.NotPutByThis && source is not null && obj.PutOntoBattlefieldBy == source.Id) return false;
        // A spell cast from exile, a card in exile being cast (its costs are worked out there), or a permanent that entered from exile.
        if (filter.FromExile && !(obj.Zone == Zone.Stack ? obj.CastFromExile : obj.Zone == Zone.Exile || obj.EnteredFrom == Zone.Exile)) return false;
        if (filter.HasXInCost && obj.Definition.ManaCost.XCount == 0) return false;
        if (filter.PhyrexianManaInCost && obj.Definition.ManaCost.Phyrexian.Count == 0 && !obj.Definition.ManaCost.Hybrid.Any(h => h.Phyrexian)) return false;
        if (filter.ExiledWithSource && (source is null || obj.Zone != Zone.Exile || obj.ExiledWith is not { } with || with.Source != source.Id || with.Version != source.Version)) return false;
        if (filter.ManaValueIsX && obj.ManaValue != _announcedX) return false;
        if (filter.ManaValueIsTriggerAmount && ManaValueOf(obj) != _triggeredAmount) return false;
        if (filter.SameNameAsTriggered && (_triggeredSubject is not { } aboutId || State.GetCard(aboutId) is not { } aboutCard
                || !(HasName(obj, aboutCard.Name) || aboutCard.PrintedDefinition.SplitHalves is { } spellHalves && spellHalves.Any(h => HasName(obj, h.Name))))) return false;
        if (filter.IsSource && (source is null || obj.Id != source.Id)) return false;
        if (!MatchesOriginsFilters(filter, obj, power, toughness, HasKeyword, sourceController)) return false;
        if (filter.MaxPowerFrom is { } maxPowerFrom && (source is null
            || power > Eval(maxPowerFrom, new EffectContext(sourceController, source, Array.Empty<ChosenTarget>(), Array.Empty<bool>(), Math.Max(0, _announcedX))
                { Trigger = new TriggerInfo(Amount: _triggeredAmount) }))) return false;
        if (filter.MaxToughnessFrom is { } maxToughnessFrom && (source is null
            || toughness > Eval(maxToughnessFrom, new EffectContext(sourceController, source, Array.Empty<ChosenTarget>(), Array.Empty<bool>())))) return false;
        if (filter.MaxManaValueFrom is { } maxManaValueFrom && (source is null
            || ManaValueOf(obj) > Eval(maxManaValueFrom, new EffectContext(sourceController, source, Array.Empty<ChosenTarget>(), Array.Empty<bool>())))) return false;
        if (filter.ChosenName && (source?.ChosenName is not { } chosenName || (lk?.Name ?? obj.Name) != chosenName)) return false;
        if (filter.SharesCreatureTypeWithYourCreature && !State.PermanentsControlledBy(sourceController).Any(c => c.IsCreature && c.Id != obj.Id && SharesCreatureType(obj, c))) return false;
        if (filter.SharesCreatureTypeWithTriggered && !(_triggeredSubject is { } sharedWith && SharesCreatureType(obj, State.GetCard(sharedWith)))) return false;
        if (filter.Renowned && !obj.Renowned) return false;
        if (filter.PreparedSpell && !obj.CastPrepared) return false;
        if (filter.IsRemembered && (source?.Remembered is not { } remembered || remembered.Card != obj.Id || remembered.Version != obj.Version)) return false;
        if (filter.ToughnessAbovePower && obj.Toughness <= obj.Power) return false;
        if (filter.DamagedThisTurnByRemembered && !DamagedByRemembered(obj, source, lastKnown)) return false;
        if (filter.Transformed is { } transformed && !(obj.Zone == Zone.Battlefield && obj.IsDoubleFaced && obj.Transformed == transformed)) return false;
        // An Aura that left the battlefield in the same event as its creature still sees it die, attached as it last was (603.10a).
        if (filter.AttachedToSourcesHost && (source?.AttachedTo is not { } sourceHost || attachedTo != sourceHost)) return false;
        if (filter.AttachedToSource && (source is null
                || (source.Zone == Zone.Battlefield || source.LastKnownInfo is null ? source.AttachedTo : source.LastKnownInfo.AttachedTo) != obj.Id)) return false;
        if (filter.DamagedBySource && (source is null || !DamagedThisTurnBy(obj, lastKnown, (r, _) => r.Source == source.Id && r.SourceVersion == DamageSourceVersion(source)))) return false;
        if (filter.DamagedByAttached && !(source?.AttachedTo is { } wearerId && State.GetCard(wearerId) is var wearer
                && DamagedThisTurnBy(obj, lastKnown, (r, _) => r.Source == wearerId && r.SourceVersion == DamageSourceVersion(wearer)))) return false;
        if (filter.Attached is { } attached && (attachedTo is not null) != attached) return false;
        if (filter.TargetsMatching is { } targeted && !(obj.Zone == Zone.Stack && State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == obj.Id) is { } targeting
                && targeting.Targets.Any(t => t.Target.Card is { } tc && State.GetCard(tc) is { Zone: Zone.Battlefield } tcard
                                              && Matches(targeted, tcard, tcard.Controller, source, sourceController)))) return false;
        if (filter.HostOfSource && (source is null || source.AttachedTo != obj.Id)) return false;
        if (filter.AttachedToYourPermanent && !(attachedTo is { } yourHost && State.GetCard(yourHost) is { Zone: Zone.Battlefield } yh && yh.Controller == sourceController)) return false;
        if (filter.AttachedToCreature && !(attachedTo is { } host && State.GetCard(host) is { Zone: Zone.Battlefield, IsCreature: true })) return false;
        if (filter.MaxManaValueSourcePower && source is not null
            && obj.ManaValue > (source.Zone == Zone.Battlefield || source.LastKnownInfo is null ? source.Power : source.LastKnownInfo.Power)) return false;
        if (filter.LessManaValueThanSourcePower && source is not null
            && obj.ManaValue >= (source.Zone == Zone.Battlefield || source.LastKnownInfo is null ? source.Power : source.LastKnownInfo.Power)) return false;
        if (filter.ChosenColor && (source?.ChosenColor is not { } color || !colors.Contains(color))) return false;
        if (filter.NotObject is { } notObject && notObject == (obj.Id, obj.Version)) return false;
        if (filter.OfPlayer is { } ofPlayer && objController != ofPlayer) return false;
        if (filter.ChosenColors && (source is null || !source.ChosenColors.Any(colors.Contains))) return false;
        if (filter.CastFromLibrary && !(obj.Zone == Zone.Stack && obj.CastFromLibrary)) return false;
        if (filter.BlockingOrBlockedBySource && (source is null || State.Combat is not { } clash
            || !((clash.FindAttack(source.Id)?.Blockers.Contains(obj.Id) ?? false) || (clash.FindAttack(obj.Id)?.Blockers.Contains(source.Id) ?? false)))) return false;
        if (filter.ChosenType && ((source?.ChosenType ?? (source is { Zone: not Zone.Battlefield } ? source.LastKnownInfo?.ChosenType : null)) is not { } type || !HasSubtype(type))) return false;
        if (filter.ChosenCardType && !(source?.ChosenType is { } chosenCardType && Enum.TryParse<CardType>(chosenCardType, out var cardType) && (types & cardType) != 0)) return false;
        if (filter.AnyOf is { Count: > 0 } anyOf && !anyOf.Any(f => Matches(f with { Controller = ControllerFilter.Any }, obj, objController, source, sourceController, lastKnown))) return false;
        if (filter.WithCounterKind is { } counterKind && (lk is null ? obj.CounterCount(counterKind) : lk.Counters.GetValueOrDefault(counterKind)) <= 0) return false;
        if (filter.WithoutCounterKind is { } noCounterKind && (lk is null ? obj.CounterCount(noCounterKind) : lk.Counters.GetValueOrDefault(noCounterKind)) > 0) return false;
        if (filter.HasCounters is { } hasCounters && ((lk is null ? obj.CounterCount(CounterKind.PlusOnePlusOne) : lk.Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne)) > 0) != hasCounters) return false;
        if (filter.HasAnyCounters is { } anyCounters && (lk is null ? obj.Counters : lk.Counters).Values.Any(n => n > 0) != anyCounters) return false;
        if (filter.Enchanted is { } enchanted && HasAttached(obj, "Aura") != enchanted) return false;
        if (filter.EnchantedByAnotherAura && !State.Battlefield.Select(State.GetCard).Any(c => c.AttachedTo == obj.Id && c.HasSubtype("Aura") && c.Id != source?.Id)) return false;
        if (filter.Equipped is { } equipped && HasAttached(obj, "Equipment") != equipped) return false;
        if (filter.Commander is { } commander && obj.IsCommander != commander) return false;
        if (filter.InHand is { } inHand && (obj.Zone == Zone.Hand) != inHand) return false;
        if (filter.MaxToughness is { } maxToughness && toughness > maxToughness) return false;
        if (filter.MaxPowerPlusToughness is { } maxSum && power + toughness > maxSum) return false;
        if (filter.NotChosenType && source?.ChosenType is { } notType && HasSubtype(notType)) return false;
        if (filter.LeastPower && obj.IsCreature
            && State.PermanentsControlledBy(objController).Where(c => c.IsCreature).Any(c => c.Power < power)) return false;
        if (filter.LeastPowerOnBattlefield && !(obj.IsCreature && !State.Battlefield.Select(State.GetCard).Any(c => c.IsCreature && c.Power < power))) return false;
        if (filter.GreatestPowerAmongItsController && obj.IsCreature
            && State.PermanentsControlledBy(objController).Where(c => c.IsCreature).Any(c => c.Power > power)) return false;
        // A creature that just left is compared with the creatures its controller had then, those that left with it included (603.10a).
        if (filter.GreatestPowerAmongItsController && lastKnown && _lookBack is { } leftTogether
            && leftTogether.Select(State.GetCard).Any(c => c.Id != obj.Id && c.Zone != Zone.Battlefield && c.LastKnownInfo is { } before
                && before.Controller == objController && before.Types.HasFlag(CardType.Creature) && before.Power > power)) return false;
        if (filter.ManaValueIsSourcePower && (source is null || ManaValueOf(obj) != source.Power)) return false;
        if (filter.ManaValueIsSourceCounters is { } mvck && (source is null || ManaValueOf(obj) != source.CounterCount(mvck))) return false;
        if (filter.PowerGreaterThanEachOtherCreature
            && (!obj.IsCreature || State.Battlefield.Select(State.GetCard).Any(c => c.IsCreature && c.Id != obj.Id && c.Power >= power))) return false;
        // "With the greatest mana value among creatures [and planeswalkers] they control": among the permanents of the filter's types.
        if (filter.GreatestManaValueAmongItsController && (filter.Types == 0 ? CardType.Creature : filter.Types) is var among && (obj.Types & among) != 0
            && State.PermanentsControlledBy(objController).Where(c => (c.Types & among) != 0).Any(c => ManaValueOf(c) > ManaValueOf(obj))) return false;
        if (filter.DamagedThisTurn && !DamagedThisTurnBy(obj, lastKnown, (_, _) => true)) return false;
        if (filter.BlockingSource && (source is null || State.Combat is not { } fight
            || !(fight.FindAttack(source.Id) is { } blocked ? blocked.Blockers.Contains(obj.Id)
                // The attacker left the battlefield (sacrificed to pay the cost): the creatures blocking it then, still blocking.
                : source.Zone != Zone.Battlefield && fight.BlockersWhenLeft.TryGetValue(source.Id, out var former) && former.Contains((obj.Id, obj.Version))))) return false;
        if (filter.DealtCombatDamageToYou && (source is null || !obj.CombatDamagedPlayers.Contains(source.Controller))) return false;
        if (filter.MaxManaValueTriggerAmount && ManaValueOf(obj) > _triggeredAmount) return false;
        if (filter.ManaValueGreaterThan is { } mvAbove && ManaValueOf(obj) <= Eval(mvAbove, new EffectContext(sourceController, source ?? obj, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))) return false;
        if (filter.Played is { } played && obj.EnteredPlayed != played) return false;
        if (filter.CreatedWithThis && (source is null || obj.CreatedBy != (source.Id, source.Version))) return false;
        if (filter.WithLevelUp && !obj.Abilities.OfType<ActivatedAbility>().Any(a => a.Text?.StartsWith("Level up", StringComparison.Ordinal) == true)) return false;
        if (filter.MaxManaValueLifeLostThisTurn && ManaValueOf(obj) > State.GetPlayer(sourceController).LifeLostThisTurn) return false;
        if (filter.MaxManaValueLifeGainedThisTurn && ManaValueOf(obj) > State.GetPlayer(sourceController).LifeGainedThisTurn) return false;
        if (filter.MaxManaValueCountYouControl is { } counted
            && ManaValueOf(obj) > State.PermanentsControlledBy(sourceController).Count(c => Matches(counted, c, c.Controller, source, sourceController))) return false;
        if (filter.Suspected is { } suspected && (lk?.Suspected ?? obj.Suspected) != suspected) return false;
        if (filter.TurnedFaceUpThisTurn && obj.TurnedFaceUpOnTurn != State.TurnNumber) return false;
        if (filter.YouPutPlusOneCounterOnThisTurn && (obj.CounterPutTurn != State.TurnNumber || !obj.PlusOnePuttersThisTurn.Contains(sourceController))) return false;
        if (filter.YouPutCounterOnThisTurn && (obj.CounterPutTurn != State.TurnNumber || !obj.CounterPuttersThisTurn.Contains(sourceController))) return false;
        if (filter.DealtDamageThisTurn && DamageDealtThisTurnBy(obj.Id, obj.Version) <= 0) return false;
        if (filter.DealtDamageToYouThisTurn && !State.DamageLog.Any(d => d.Turn == State.TurnNumber && d.Amount > 0 && d.Source == obj.Id && d.SourceVersion == obj.Version && d.TargetPlayer == sourceController)) return false;
        if (filter.ControlledByChosenPlayer && (source?.ChosenPlayer is not { } chosenOne || objController != chosenOne)) return false;
        if (filter.HasDisguise && (obj.TurnedFaceDown || obj.PrintedDefinition.Disguise is null)) return false;
        if (filter.Goaded && !State.Goads.Any(g => g.Card == obj.Id && g.Version == obj.Version) && !State.GoadsForever.Any(g => g.Card == obj.Id && g.Version == obj.Version)
            && obj.StaticGoaders.Count == 0) return false;
        if (filter.MaxPowerTriggered && (_triggeredSubject is not { } about || power > TriggeredPowerOf(State.GetCard(about), _triggeredSubjectVersion))) return false;
        if (filter.PowerIsX && _announcedX >= 0 && power != _announcedX) return false; // before X is announced, any power can still be X
        if (filter.DamagedThisTurnByYourSpider && !DamagedThisTurnBy(obj, lastKnown, (r, d) =>
                d.Version == r.SourceVersion && d.Zone == Zone.Battlefield ? d.HasSubtype("Spider") && d.Controller == sourceController
                : d.LastKnownOf(r.SourceVersion) is { } was && was.HasSubtype("Spider") && was.Controller == sourceController)) return false;
        if (filter.DamagedThisTurnByYourPermanentOrSpell is { } damager && !DamagedThisTurnBy(obj, lastKnown, (r, d) => r.SourceController == sourceController && (r.SourceWasSpell
                || (d.Version == r.SourceVersion && d.Zone == Zone.Battlefield ? Matches(damager with { Controller = ControllerFilter.Any }, d, d.Controller, source, sourceController)
                    : d.LastKnownInfo is { } gone && gone.Version == r.SourceVersion && Matches(damager with { Controller = ControllerFilter.Any }, d, gone.Controller, source, sourceController, lastKnown: true))))) return false;
        if (filter.IsSpell && obj.Zone != Zone.Stack) return false;
        if (filter.AsAdventure && !(obj.AsAdventure && obj.Definition.Subtypes.Contains("Adventure"))) return false;
        if (filter.SnowManaOfItsColorsSpent && !obj.SnowManaSpent.Any(t => t != Mana.ManaType.Colorless && ColorsOf(obj).Any(c => Mana.ManaTypeExtensions.TryParse(c[0], out var own) && own == t))) return false;
        if (filter.HasForetell && obj.Definition.Foretell is null && !obj.GrantedAbilities.Any(a => a is ActivatedAbility { Cost.ExileFaceDown: true })) return false;
        if (filter.SharesCreatureTypeWith is { } kin && !SharesCreatureType(obj, State.GetCard(kin))) return false;
        if (filter.AttachedToThis && (source is null || attachedTo != source.Id)) return false;
        if (filter.PowerGreaterThan is { } above && power <= Eval(above, new EffectContext(sourceController, source ?? obj, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))) return false;
        if (filter.PowerLessThan is { } below && power >= Eval(below, new EffectContext(sourceController, source ?? obj, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))) return false;
        if (filter.LesserPowerThanSource && (source is null || power >= SourcePowerOrLastKnown(source))) return false;
        if (filter.ToughnessLessThanSourcePower && (source is null || toughness >= SourcePowerOrLastKnown(source))) return false;
        if (filter.SharesColorWithYourLegendaryCreature && !State.PermanentsControlledBy(sourceController)
                .Where(c => c.IsCreature && (c.Supertypes & Supertype.Legendary) != 0).Any(c => c.Colors.Intersect(colors).Any())) return false;
        if (filter.NoSharedCreatureTypeWithYours && State.PermanentsControlledBy(sourceController).Where(c => c.IsCreature)
                .Any(c => (lk?.Subtypes ?? obj.CurrentSubtypes).Any(t => c.HasSubtype(t) && IsCreatureType(t)) || (obj.HasEveryCreatureType && c.CurrentSubtypes.Any(IsCreatureType))
                          || (c.HasEveryCreatureType && (lk?.Subtypes ?? obj.CurrentSubtypes).Any(IsCreatureType)))) return false;
        if (filter.GreaterPowerThanSource && (source is null || power <= SourcePowerOrLastKnown(source))) return false;
        if (filter.GreaterToughnessThanSource && (source is null || toughness <= SourceToughnessOrLastKnown(source))) return false;
        if (filter.BlockedOrBlockedByThisTurn is { } metInCombat && !BlockedOrBlockedByThisTurn(obj, metInCombat, source, sourceController)) return false;
        if (filter.HasCycling && !HasCycling(obj)) return false;
        if (filter.HasEmbalmOrEternalize && !obj.Definition.Abilities.Concat(obj.GrantedAbilities).Any(a => a is ActivatedAbility embalms && IsEmbalmOrEternalize(embalms))) return false;
        if (filter.DiscardedThisTurn && !(obj.Zone == Zone.Graveyard && obj.DiscardedTurn == State.TurnNumber)) return false;
        if (filter.BlockedOrBlockedByLegendaryThisTurn && !State.BlocksThisTurn.Any(b =>
                (b.Blocker == obj.Id && b.BlockerVersion == obj.Version && WasLegendary(b.Attacker, b.AttackerVersion))
                || (b.Attacker == obj.Id && b.AttackerVersion == obj.Version && WasLegendary(b.Blocker, b.BlockerVersion)))) return false;
        if (filter.Historic && (types & CardType.Artifact) == 0 && (supertypes & Supertype.Legendary) == 0 && !HasSubtype("Saga")) return false;
        if (filter.HasToxic && obj.Definition.Toxic <= 0) return false;
        if (filter.HasModular && ((obj.Definition.Modular <= 0 && !obj.Definition.ModularSunburst) || !obj.HasTextAbilities)) return false;
        if (filter.FromBattlefieldThisTurn && obj.LeftBattlefieldTurn != State.TurnNumber) return false;
        if (filter.PaidWithTreasure && !obj.PaidWithTreasure) return false;
        if (filter.ChosenParity && (source?.ChosenParity is not { } parity || (ManaValueOf(obj) % 2 == 0 ? "even" : "odd") != parity)) return false;
        if (filter.SharesNameWithYourGraveyard
            && !State.GetPlayer(sourceController).Graveyard.Any(id => id != obj.Id && State.GetCard(id).Name == obj.Name)) return false;
        if (filter.SharesNameWithItsControllersGraveyard
            && !State.GetPlayer(obj.Controller).Graveyard.Any(id => id != obj.Id && State.GetCard(id).Name == obj.Name)) return false;
        if (filter.SameNameAsExiledWithSource && (source is null
            || !State.Cards.Values.Any(c => c.Zone == Zone.Exile && c.ExiledWith == (source.Id, LinkedVersion(source)) && !c.FaceDown && c.Name == obj.Name))) return false;
        if (filter.SharesCardTypeWithExiledWithSource && (source is null || !SharesCardTypeWithExiledWith(source, types))) return false;
        if (filter.SharesNameWithAPermanent && !State.Battlefield.Any(id => id != obj.Id && obj.Name.Length > 0 && HasName(State.GetCard(id), obj.Name))) return false;
        if (filter.CountersAtLeast is { } wantedCounters
            && (lk is null ? obj.CounterCount(wantedCounters.Kind) : lk.Counters.GetValueOrDefault(wantedCounters.Kind)) < wantedCounters.Count) return false;
        if (filter.SharesNameWithYourLegendary
            && !State.PermanentsControlledBy(sourceController).Any(c => (c.Supertypes & Supertype.Legendary) != 0 && c.Name == obj.Name)) return false;
        if (filter.Multicolored is { } multi && (colors.Count > 1) != multi) return false;
        if (filter.Monocolored && colors.Count != 1) return false;
        if (filter.Colorless is { } colorless && (colors.Count == 0) != colorless) return false;
        if (filter.InCombat is not null || filter.Attacking is not null || filter.Blocking is not null)
        {
            bool attacking = lk?.Attacking ?? State.Combat?.FindAttack(obj.Id) is not null;
            bool blocking = lk?.Blocking ?? State.Combat?.IsBlocking(obj.Id) == true;
            if (filter.InCombat is { } wantInCombat && (attacking || blocking) != wantInCombat) return false;
            if (filter.Attacking is { } wantAttacking && attacking != wantAttacking) return false;
            if (filter.Blocking is { } wantBlocking && blocking != wantBlocking) return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ continuous effects (rule 611, 613)

    /// <summary>
    /// Recomputes characteristics changed by continuous effects: static abilities of permanents on the battlefield,
    /// then the effects of resolved spells and abilities, layer by layer (rule 613.1). Inside a layer or sublayer the effects
    /// apply in timestamp order, except that an effect waits for those it depends on (rules 613.7 and 613.8, ApplyLayer).
    /// </summary>
    private void RecomputeContinuousEffects()
    {
        RefreshMaxSpeed();
        RecomputeContinuousEffectsOnce();
        // A control change in this pass can change whose speed counts for a "Max speed —" ability (rule 702.178a): once more with it.
        if (RefreshMaxSpeed()) RecomputeContinuousEffectsOnce();
        // Soulbond (702.95e): a pair breaks for good when either stops being a creature, leaves, or changes control; then once more without it.
        if (UnpairBroken()) RecomputeContinuousEffectsOnce();
        RefreshLocks();
    }

    private void RecomputeContinuousEffectsOnce()
    {
        RecomputeEveryCreatureType();
        // "… and permanent spells you control are enchantments in addition to their other types."
        foreach (var spell in State.Stack.OfType<SpellOnStack>().Select(s => State.GetCard(s.Card)))
            spell.GrantedTypes = spell.Definition.Types.IsPermanent() && HasRule(spell.Controller, ExtraRules.YourNonlandPermanentsAndPermanentSpellsAreEnchantments)
                ? CardType.Enchantment : 0;
        // "All cards that aren't on the battlefield, spells, and permanents are the chosen color in addition to their other colors."
        // "All cards that aren't on the battlefield, spells, and permanents are colorless": in timestamp order with those (layer 5, rule 613.7),
        // so a color added before it is gone and one added after it stays (a permanent that just entered is the newest).
        static long Stamp(Card c) => c.Timestamp == 0 ? long.MaxValue : c.Timestamp;
        var everythingSources = State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities).ToList();
        long? lastColorless = everythingSources.Where(c => c.Definition.EverythingIsColorless).Select(Stamp).Cast<long?>().Max();
        var everythingColors = everythingSources.Where(c => c.Definition.EverythingIsChosenColor && c.ChosenColor is not null && (lastColorless is null || Stamp(c) > lastColorless))
            .Select(c => c.ChosenColor!).Distinct().ToList();
        if (everythingColors.Count > 0 || lastColorless is not null || _everythingColored)
            foreach (var card in State.Cards.Values)
            {
                card.AddedColors = everythingColors.Count > 0 ? everythingColors : null;
                card.EverythingColorless = lastColorless is not null && card.Zone != Zone.Battlefield;
            }
        _everythingColored = everythingColors.Count > 0 || lastColorless is not null;
        // "Land cards you own that aren't on the battlefield are Deserts in addition to their other types."
        var desertOwners = State.Battlefield.Select(State.GetCard)
            .Where(c => c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.YourLandCardsOffBattlefieldAreDeserts) != 0).Select(c => c.Controller).ToHashSet();
        if (desertOwners.Count > 0 || _offBattlefieldDeserts)
            foreach (var card in State.Cards.Values.Where(c => c.Zone != Zone.Battlefield))
            {
                if (desertOwners.Contains(card.Owner) && card.Is(CardType.Land)) card.GrantedSubtypes.Add("Desert");
                else card.GrantedSubtypes.Remove("Desert");
            }
        _offBattlefieldDeserts = desertOwners.Count > 0;
        var battlefield = State.Battlefield.Select(State.GetCard).ToList();
        var sources = battlefield.Concat(State.Emblems.Select(State.GetCard)).ToList();
        // Cards whose static abilities work from their owner's graveyard ("as long as this card is in your graveyard").
        var graveyardSources = State.Players.Where(p => !p.HasLost).SelectMany(p => p.Graveyard).Select(State.GetCard)
            .Where(c => c.Definition.Abilities.OfType<StaticAbility>().Any(a => a.FromGraveyard)).ToList();
        // Timestamps (rule 613.7d–e): permanents that just entered (or became attached), then emblems, in order.
        foreach (var card in sources.Where(c => c.Timestamp == 0)) card.Timestamp = NewTimestamp();
        State.UntilEndOfTurn.RemoveAll(e => State.GetCard(e.Card).Version != e.Version);
        bool SourceGone(CardId id, int version) => State.GetCard(id) is var s && (s.Version != version || s.Zone != Zone.Battlefield);
        State.LastingEffects.RemoveAll(e => State.GetCard(e.Card) is var c && (c.Version != e.Version || c.Zone != Zone.Battlefield
                                                                              || (e.WhileCounter is { } kind && c.CounterCount(kind) == 0) || (e.WhileTapped && !c.Tapped))
                                            || (e.WhileExiled is { } we && State.GetCard(we.Card) is var encoded && (encoded.Version != we.Version || encoded.Zone != Zone.Exile))
                                            || (e.WhileSource is { } ws && (SourceGone(ws.Card, ws.Version) || (e.WhileSourceTapped && !State.GetCard(ws.Card).Tapped)
                                                || (e.WhileControlledBy is { } holder && State.GetCard(ws.Card).Controller != holder))));
        // "For as long as this Equipment remains attached to it": ends once either leaves or the Equipment is attached elsewhere.
        State.AttachedCopies.RemoveAll(a => SourceGone(a.Attachment, a.AttachmentVersion) || SourceGone(a.Host, a.HostVersion) || State.GetCard(a.Attachment).AttachedTo != a.Host);
        // Control effects end with their object; "for as long as you control …" ones once that stops, for good.
        State.ControlEffects.RemoveAll(e => SourceGone(e.Card, e.Version) || (e.WhileMonarch is { } monarchHolder && State.Monarch != monarchHolder)
                                            || (e.WhileCounter is { } held && State.GetCard(e.Card).CounterCount(held) == 0)
                                            || (e.WhileAttached is { } aura && (SourceGone(aura.Card, aura.Version) || State.GetCard(aura.Card).AttachedTo != e.Card))
                                            || (e.WhileSource is { } src && (SourceGone(src.Card, src.Version) || (e.WhileSourceTapped && !State.GetCard(src.Card).Tapped) || (!e.WhileSourceRemainsOnly && State.GetCard(src.Card).Controller != e.NewController))));
        var controllersBefore = battlefield.ToDictionary(c => c.Id, c => c.Controller);
        State.DamagePreventions.RemoveAll(d => SourceGone(d.Card, d.Version) || SourceGone(d.Source, d.SourceVersion));
        // Effects from resolved spells and abilities, oldest first.
        var effects = State.LastingEffects.Concat(State.UntilEndOfTurn)
            .Where(e => State.GetCard(e.Card).Zone == Zone.Battlefield).OrderBy(e => e.Timestamp).ToList();

        foreach (var card in battlefield)
        {
            // Layer 7 values from the last recomputation are gone: the earlier layers see printed power and toughness.
            card.PowerBonus = 0;
            card.ToughnessBonus = 0;
            card.BasePowerOverride = null;
            card.BaseToughnessOverride = null;
            card.Controller = card.BaseController;
            card.GrantedSubtypes.Clear();
            card.StaticLegendary = false;
            card.StaticSnow = false;
            // "Your Ring-bearer is legendary."
            card.GrantedSupertypes = State.GetPlayer(card.Controller).RingBearer is { } bearer && bearer.Card == card.Id && bearer.Version == card.Version
                ? Supertype.Legendary : 0;
            card.IsRingBearerNow = card.GrantedSupertypes != 0;
            foreach (var gains in effects.Where(e => e.AddSupertypes != 0 && e.Card == card.Id && e.Version == card.Version)) card.GrantedSupertypes |= gains.AddSupertypes;
            if (card.CounterCount(CounterKind.Shadow) > 0) card.GrantedSubtypes.Add("Wraith"); // "as long as it has a shadow counter, it's a Wraith"
            card.TypesOverride = null;
            card.EffectEveryCreatureType = false;
            card.LostCreatureTypes = false;
            card.GrantedTypes = 0;
            card.SubtypesOverride = null;
            card.ColorsOverride = null;
            card.NameOverride = null;
            card.LosesTextAbilities = false;
            card.EffectCopy = null;
        }

        IEnumerable<Card> AffectedBy(Card source, StaticAbility ability) =>
            Affected(source, ability.Affects, battlefield).Where(a =>
                ability.Filter is not { } filter || Matches(filter with { Controller = ControllerFilter.Any }, a, a.Controller, source, source.Controller));

        // Static abilities that exist and apply now, oldest source first (an ability that was lost generates no effect).
        List<(Card Source, StaticAbility Ability)> Statics(Func<StaticAbility, bool> relevant) =>
            sources.OrderBy(c => c.Timestamp)
                .SelectMany(source => source.Abilities.OfType<StaticAbility>().Where(a => !a.FromGraveyard).Where(relevant)
                    .Where(a => a.While is not { } condition || Holds(condition, source.Controller, source))
                    .Select(a => (source, a)))
                .Concat(graveyardSources.SelectMany(source => source.Definition.Abilities.OfType<StaticAbility>().Where(a => a.FromGraveyard).Where(relevant)
                    .Where(a => a.While is not { } condition || Holds(condition, source.Owner, source))
                    .Select(a => (source, a))))
                .ToList();

        // Layer 1 (rule 613.1a): "Enchanted creature is a copy of the chosen creature" gives the copiable values the chosen creature has
        // (those it last had, once it has left the battlefield), so everything below works from the copy.
        // A copy of a creature that is itself a copy takes the values that one has as a copy: it depends on the other effect (rule 613.8).
        var context = new LayerContext(battlefield, sources, graveyardSources);
        // A static ability whose effect has started to apply keeps applying to the same objects in the later layers (rule 613.6).
        var locks = new EffectLocks();
        ApplyLayer(() => StaticCandidates(context, a => a.CopiesChosenCreature).Select(candidate =>
        {
            var (source, ability, _) = candidate;
            Card? Chosen() => source.ChosenCreature is { } pick && State.GetCard(pick.Card) is { } found && found.Version == pick.Version && found.Zone == Zone.Battlefield ? found : null;
            return new LayerEffect
            {
                Key = new EffectKey(StaticEffectKind, source.Id, candidate.Occurrence, ability),
                Timestamp = source.Timestamp,
                Source = source,
                Writes = Aspect.All,
                Reads = Aspect.All,
                Exists = () => StaticExists(candidate),
                Targets = () => AffectedBy(source, ability).Where(a => a.Id != Chosen()?.Id).ToList(),
                Does = _ => Chosen()?.Definition ?? source.ChosenCreatureValues,
                Apply = targets =>
                {
                    var values = Chosen()?.Definition ?? source.ChosenCreatureValues;
                    if (!_layerTrial) source.ChosenCreatureValues = values; // remembered once the chosen creature is gone
                    if (values is null) return;
                    foreach (var affected in targets)
                    {
                        affected.EffectCopy = values with { IsToken = affected.PrintedDefinition.IsToken, Foil = affected.PrintedDefinition.Foil };
                        affected.EffectCopyTimestamp = source.Timestamp;
                    }
                },
            };
        }).Concat(State.AttachedCopies.Select((copy, i) => new LayerEffect
        {
            // "That creature becomes a copy of a creature card exiled with this Equipment": the card's copiable values, as printed.
            Key = new EffectKey(AttachedCopyEffectKind, copy.Host, i),
            Timestamp = copy.Timestamp,
            Writes = Aspect.All,
            Targets = () => battlefield.Where(c => c.Id == copy.Host && c.Version == copy.HostVersion).ToList(),
            Apply = targets =>
            {
                var values = State.GetCard(copy.Copied).PrintedDefinition;
                foreach (var affected in targets)
                {
                    affected.EffectCopy = values with { IsToken = affected.PrintedDefinition.IsToken, Foil = affected.PrintedDefinition.Foil };
                    affected.EffectCopyTimestamp = copy.Timestamp;
                }
            },
        })).ToList(), card => card.EffectCopy, (card, saved) => card.EffectCopy = (CardDefinition?)saved);

        // "Enchanted land is the chosen type" (rule 305.7) removes the abilities from the land's rules text, so it applies before any
        // effect those abilities would generate (rule 613.8a(c) dependency): an Aura making a land an Island, on a land whose ability
        // makes every land a Swamp, means that "each land is a Swamp" doesn't exist. Lands losing their text this way generate no static abilities below.
        foreach (var (source, ability) in Statics(a => a.SetChosenLandType || a.SetLandType is not null))
            if (LandTypeSetBy(source, ability) is not null && !source.LosesTextAbilities)
                foreach (var affected in AffectedBy(source, ability).Where(a => a.Is(CardType.Land) || ((ability.SetTypes ?? 0) & CardType.Land) != 0).ToList())
                    affected.LosesTextAbilities = true;
        foreach (var effect in effects.Where(e => e.SetLandType is not null))
            if (State.GetCard(effect.Card) is { Zone: Zone.Battlefield } typedLand && typedLand.Is(CardType.Land)) typedLand.LosesTextAbilities = true;

        // Which abilities are granted decides which static abilities apply at all in the layers before the ability layer, so that
        // layer is worked out first with printed characteristics, then again once types and colors are settled. Abilities it takes
        // away still count for the earlier layers (they apply before layer 6). This is across layers; inside each layer the order
        // follows rule 613.8 (ApplyLayer).
        ApplyAbilityLayer(context, effects);

        // "This creature has all activated abilities of lands your opponents control except mana abilities" (layer 6, worked out here
        // with control known).
        _borrowedLandAbilities.Clear();
        foreach (var thief in battlefield.Where(c => (c.Replaces & Replacements.AnyManaForItsAbilities) != 0))
            _borrowedLandAbilities[thief.Id] = State.OpponentsOf(thief.Controller).SelectMany(o => State.PermanentsControlledBy(o)).Where(c => c.Is(CardType.Land))
                .SelectMany(c => c.Abilities.OfType<ActivatedAbility>().Where(a => !IsManaAbilityOf(a))).ToList();

        // Layer 2: control-changing effects and static abilities ("You control enchanted permanent"), in timestamp order unless one
        // depends on another ("you control enchanted permanent" gives it to whoever controls the Aura once that is settled).
        ApplyLayer(() =>
        {
            var changes = new List<LayerEffect>();
            foreach (var candidate in StaticCandidates(context, a => a.GivesControl || a.GivesControlToMonarch, locks))
            {
                var (giver, ability, _) = candidate;
                PlayerId? To() => ability.GivesControlToMonarch ? State.Monarch : giver.Controller;
                changes.Add(StaticEffect(context, candidate, Aspect.Control,
                    card => { if (To() is { } newController && !State.GetPlayer(newController).HasLost) card.Controller = newController; },
                    does: _ => To(), readsOfSource: ability.GivesControlToMonarch ? Aspect.None : Aspect.Control, locked: locks));
            }
            for (int i = 0; i < State.ControlEffects.Count; i++)
            {
                var control = State.ControlEffects[i];
                if (State.GetCard(control.Card) is not { Zone: Zone.Battlefield } held) continue;
                var only = new[] { held };
                changes.Add(new LayerEffect
                {
                    Key = new EffectKey(ControlEffectKind, held.Id, i),
                    Timestamp = control.Timestamp,
                    Writes = Aspect.Control,
                    Targets = () => only,
                    Apply = _ => { if (!State.GetPlayer(control.NewController).HasLost) held.Controller = control.NewController; },
                });
            }
            return changes;
        }, card => card.Controller, (card, saved) => card.Controller = (PlayerId)saved!);
        // A permanent that changes control is a new arrival for its controller and leaves combat (rules 302.6, 506.4).
        foreach (var card in battlefield.Where(c => controllersBefore.TryGetValue(c.Id, out var was) && was != c.Controller))
        {
            card.ControlledSinceTurnStart = false;
            State.Combat?.Remove(card.Id);
            _controlChanged.Add((card.Id, card.Controller, controllersBefore[card.Id]));
        }

        // Names set by copy-like effects, then layer 4 (types and subtypes), then layer 5 (colors): each in timestamp order unless an
        // effect depends on another (rule 613.8). "Enchanted land is the chosen type" takes the abilities of the land's rules text
        // away here, so an effect of the same layer that such an ability would generate depends on it. An ability with parts in
        // several of these layers keeps applying to the objects it first applied to (rule 613.6).
        foreach (var card in battlefield) card.LosesTextAbilities = false;
        var typeStates = new Dictionary<CardId, TypeState>();
        TypeState TypesOf(Card card)
        {
            if (!typeStates.TryGetValue(card.Id, out var t))
                typeStates[card.Id] = t = new TypeState(card.Definition.Types, card.Definition.Subtypes.ToList(), card.Definition.ColorList, null);
            return t;
        }
        void Settle(Card card, TypeState t)
        {
            card.TypesOverride = t.Types;
            card.SubtypesOverride = t.Subtypes.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            card.ColorsOverride = ReferenceEquals(t.Colors, card.Definition.ColorList) ? null : t.Colors;
            card.NameOverride = t.Name;
            card.LosesTextAbilities = t.LandTypeSet;
            card.EffectEveryCreatureType = t.EveryCreatureType;
            card.LostCreatureTypes = t.LostCreatureTypes;
            card.StaticLegendary = t.Legendary;
            card.StaticSnow = t.Snow;
        }
        object? SaveTypes(Card card) => typeStates.TryGetValue(card.Id, out var t) ? t.Clone() : null;
        void RestoreTypes(Card card, object? saved)
        {
            if (saved is TypeState t)
            {
                typeStates[card.Id] = t;
                Settle(card, t);
                return;
            }
            typeStates.Remove(card.Id);
            card.TypesOverride = null;
            card.SubtypesOverride = null;
            card.ColorsOverride = null;
            card.NameOverride = null;
            card.LosesTextAbilities = false;
            card.EffectEveryCreatureType = false;
            card.LostCreatureTypes = false;
            card.StaticLegendary = false;
            card.StaticSnow = false;
        }
        static bool NamePart(StaticAbility a) => a.SetName is not null;
        static bool TypePart(StaticAbility a) => a.SetTypes is not null || a.SetSubtypes is not null || a.AddTypes != 0 || a.AddSubtypes is not null || a.AddChosenType
                                                 || a.SetChosenLandType || a.SetLandType is not null || a.CreatureTypesOfLastExiled || a.RemoveTypes != 0 || a.EveryCreatureType || a.LosesCreatureTypes || a.EveryLandType || a.AddLegendary || a.AddSnow || a.LosesLandTypes;
        static bool ColorPart(StaticAbility a) => a.SetColors is not null || a.AddColors is not null || a.SetChosenColor;
        var typeStatics = StaticCandidates(context, a => NamePart(a) || TypePart(a) || ColorPart(a), locks);
        LayerEffect TypeEffect(StaticSource candidate, Aspect writes, Action<TypeState> change, Func<IReadOnlyList<Card>, object?>? does = null, Aspect reads = Aspect.None) =>
            StaticEffect(context, candidate, writes, card =>
            {
                var t = TypesOf(card);
                change(t);
                Settle(card, t);
            }, does, reads, locked: locks);
        LayerEffect LastingTypeEffect(int index, Aspect writes, Action<TypeState> change)
        {
            var effect = effects[index];
            var card = State.GetCard(effect.Card);
            var only = new[] { card };
            return new LayerEffect
            {
                Key = new EffectKey(LastingEffectKind, card.Id, index),
                Timestamp = effect.Timestamp,
                Writes = writes,
                Targets = () => only,
                Apply = _ =>
                {
                    var t = TypesOf(card);
                    change(t);
                    Settle(card, t);
                },
            };
        }

        ApplyLayer(() => typeStatics.Where(c => NamePart(c.Ability)).Select(c => TypeEffect(c, Aspect.Name, t => t.Name = c.Ability.SetName))
                .Concat(effects.Select((e, i) => (e, i)).Where(x => x.e.SetName is not null).Select(x => LastingTypeEffect(x.i, Aspect.Name, t => t.Name = x.e.SetName))).ToList(),
            SaveTypes, RestoreTypes);

        ApplyLayer(() =>
        {
            var changes = new List<LayerEffect>();
            foreach (var candidate in typeStatics.Where(c => TypePart(c.Ability)))
            {
                var (source, ability, _) = candidate;
                bool setsLandType = ability.SetChosenLandType || ability.SetLandType is not null;
                changes.Add(TypeEffect(candidate, Aspect.Types | (setsLandType ? Aspect.TextAbilities : Aspect.None), t =>
                {
                    // "Enchanted land is the chosen type" / "Nonbasic lands are Mountains" (rule 305.7): its old land types go, its other subtypes stay.
                    // "Enchanted permanent is a colorless Forest land": the new card types first, then the land type; subtypes of the types
                    // it no longer has go (rule 205.3d).
                    if (ability.SetTypes is { } types)
                    {
                        t.Types = types;
                        t.Subtypes = t.Subtypes.Where(s => Card.SubtypeFits(s, types)).ToList();
                    }
                    if (ability.LosesLandTypes) t.Subtypes = t.Subtypes.Where(s => !Card.IsLandType(s)).ToList();
                    if (LandTypeSetBy(source, ability) is { } landTypes && (t.Types & CardType.Land) != 0)
                    {
                        t.Subtypes = t.Subtypes.Where(s => !Card.IsLandType(s)).Concat(landTypes).ToList();
                        t.LandTypeSet = true;
                    }
                    if (ability.EveryCreatureType) t.EveryCreatureType = true;
                    if (ability.LosesCreatureTypes) { t.Subtypes = t.Subtypes.Where(s => !Card.IsCreatureType(s)).ToList(); t.EveryCreatureType = false; t.LostCreatureTypes = true; }
                    if (ability.EveryLandType && (t.Types & CardType.Land) != 0) t.Subtypes.AddRange(LandTypes);
                    if (ability.AddLegendary) t.Legendary = true;
                    if (ability.AddSnow) t.Snow = true;
                    if (ability.SetSubtypes is { } subtypes) t.Subtypes = Card.ReplaceSubtypes(t.Subtypes, subtypes);
                    t.Types |= ability.AddTypes;
                    t.Types &= ~ability.RemoveTypes;
                    if (ability.AddSubtypes is { } add) t.Subtypes.AddRange(add);
                    if (ability.AddChosenType && source.ChosenType is { } chosen) t.Subtypes.Add(chosen);
                    // "Has the creature types of the last creature card exiled with it. It's still a Shapeshifter."
                    if (ability.CreatureTypesOfLastExiled && LastCreatureExiledWith(source) is { } imprinted)
                        t.Subtypes = Card.ReplaceSubtypes(t.Subtypes, imprinted.Definition.Subtypes.Where(Card.IsCreatureType).Append("Shapeshifter").Distinct().ToList());
                },
                // It sets the land type of a land only: whether the object is one is part of what the effect does.
                does: setsLandType ? targets => targets.Select(c => ((ability.SetTypes ?? c.TypesOverride ?? c.Definition.Types) & CardType.Land) != 0 ? 1 : 0).ToArray() : null,
                reads: setsLandType ? Aspect.Types : Aspect.None));
            }
            for (int i = 0; i < effects.Count; i++)
            {
                var effect = effects[i];
                if (effect.AddTypes == 0 && effect.AddSubtypes is null && effect.SetSubtypes is null && effect.SetTypes is null && effect.SetLandType is null && !effect.LosesLandTypes && !effect.LosesCreatureTypes && !effect.AddsEveryCreatureType) continue;
                changes.Add(LastingTypeEffect(i, Aspect.Types, t =>
                {
                    if (effect.LosesLandTypes) t.Subtypes = t.Subtypes.Where(s => !Card.IsLandType(s)).ToList();
                    if (effect.SetLandType is { } setLand && (t.Types & CardType.Land) != 0)
                    {
                        t.Subtypes = t.Subtypes.Where(s => !Card.IsLandType(s)).Append(setLand).ToList();
                        t.LandTypeSet = true;
                    }
                    if (effect.LosesCreatureTypes) { t.Subtypes = t.Subtypes.Where(s => !Card.IsCreatureType(s)).ToList(); t.EveryCreatureType = false; t.LostCreatureTypes = true; }
                    if (effect.SetTypes is { } types) t.Types = types;
                    if (effect.SetSubtypes is { } subtypes) { t.Subtypes = Card.ReplaceSubtypes(t.Subtypes, subtypes); t.EveryCreatureType = false; }
                    t.Types |= effect.AddTypes;
                    if (effect.AddSubtypes is { } add) t.Subtypes.AddRange(add);
                    if (effect.AddsEveryCreatureType) { t.EveryCreatureType = true; t.LostCreatureTypes = false; }
                }));
            }
            // Reconfigure (702.151b): an Equipment attached with reconfigure stops being a creature until it becomes unattached.
            foreach (var reconfigured in battlefield.Where(c => c.ReconfiguredTo is not null))
            {
                var only = new[] { reconfigured };
                changes.Add(new LayerEffect
                {
                    Key = new EffectKey(ReconfigureEffectKind, reconfigured.Id, 0),
                    Timestamp = reconfigured.Timestamp,
                    Source = reconfigured,
                    Writes = Aspect.Types,
                    Exists = () => reconfigured.ReconfiguredTo is { } host && reconfigured.AttachedTo == host,
                    Targets = () => only,
                    Apply = _ =>
                    {
                        var t = TypesOf(reconfigured);
                        t.Types &= ~CardType.Creature;
                        Settle(reconfigured, t);
                    },
                });
            }
            // Impending (702.176a): "as long as this permanent's impending cost was paid and it has a time counter on it, it's not a creature".
            foreach (var impended in battlefield.Where(c => c.Impended))
            {
                var only = new[] { impended };
                changes.Add(new LayerEffect
                {
                    Key = new EffectKey(ImpendingEffectKind, impended.Id, 0),
                    Timestamp = impended.Timestamp,
                    Source = impended,
                    Writes = Aspect.Types,
                    ReadsOfSource = Aspect.TextAbilities,
                    Exists = () => impended.CounterCount(CounterKind.Time) > 0 && impended.HasTextAbilities,
                    Targets = () => only,
                    Apply = _ =>
                    {
                        var t = TypesOf(impended);
                        t.Types &= ~CardType.Creature;
                        Settle(impended, t);
                    },
                });
            }
            return changes;
        }, SaveTypes, RestoreTypes);

        ApplyLayer(() =>
        {
            var changes = new List<LayerEffect>();
            foreach (var candidate in typeStatics.Where(c => ColorPart(c.Ability)))
            {
                var (source, ability, _) = candidate;
                changes.Add(TypeEffect(candidate, Aspect.Colors, t =>
                {
                    if (ability.SetChosenColor && source.ChosenColor is { } chosenColor) t.Colors = new[] { chosenColor };
                    if (ability.SetColors is { } colors) t.Colors = colors;
                    if (ability.AddColors is { } added) t.Colors = ColorOrder.Where(c => t.Colors.Contains(c) || added.Contains(c)).ToList();
                }));
            }
            for (int i = 0; i < effects.Count; i++)
            {
                var effect = effects[i];
                if (effect.SetColors is null && effect.AddColors is null) continue;
                changes.Add(LastingTypeEffect(i, Aspect.Colors, t =>
                {
                    if (effect.SetColors is { } colors) t.Colors = colors;
                    if (effect.AddColors is { } addColors) t.Colors = ColorOrder.Where(c => t.Colors.Contains(c) || addColors.Contains(c)).ToList();
                }));
            }
            return changes;
        }, SaveTypes, RestoreTypes);

        // Layer 6 again with the final types (filters such as "artifact creatures" depend on them); this is the real one, so an
        // ability whose effect starts to apply here keeps its objects in layer 7.
        ApplyAbilityLayer(context, effects, locks);
        foreach (var (thief, stolen) in _borrowedLandAbilities)
            if (State.GetCard(thief) is { Zone: Zone.Battlefield, LosesAbilities: false } holder) holder.GrantedAbilities.AddRange(stolen);

        foreach (var card in battlefield.Where(c => c.Definition.ExtraManaOptions.Any(o => o.ColorsAmongLegendaryCreatureCardsInGraveyard)))
            card.ColorsAmongGraveyardLegends = State.GetPlayer(card.Controller).Graveyard.Select(State.GetCard)
                .Where(c => c.Definition.IsCreature() && (c.Definition.Supertypes & Supertype.Legendary) != 0).SelectMany(c => c.Definition.ColorList).Distinct()
                .Select(c => Mana.ManaTypeExtensions.TryParse(c[0], out var t) ? t : (ManaType?)null).OfType<ManaType>().OrderBy(t => t).ToList();
        foreach (var card in battlefield.Where(c => c.Definition.ExtraManaOptions.Any(o => o.ColorsAmongGraveyardCards)))
            card.ColorsAmongGraveyardCards = State.GetPlayer(card.Controller).Graveyard.Select(State.GetCard).SelectMany(c => c.Definition.ColorList).Distinct()
                .Select(c => Mana.ManaTypeExtensions.TryParse(c[0], out var t) ? t : (ManaType?)null).OfType<ManaType>().OrderBy(t => t).ToList();
        foreach (var card in battlefield.Where(c => c.Definition.ExtraManaOptions.Any(o => o.ColorsAmongExiledWithThis)))
            card.ColorsAmongExiledWithThis = CardsExiledWith(card).SelectMany(c => c.Definition.ColorList).Distinct()
                .Select(c => Mana.ManaTypeExtensions.TryParse(c[0], out var t) ? t : (ManaType?)null).OfType<ManaType>().OrderBy(t => t).ToList();
        // "For each color among permanents you control" mana abilities follow the colors settled above.
        foreach (var card in battlefield.Where(c => c.Definition.ExtraManaOptions.Any(o => o.ColorsAmongYourPermanents)))
        {
            var among = card.Definition.ExtraManaOptions.First(o => o.ColorsAmongYourPermanents).ColorsAmongMatching;
            card.ColorsAmongYourPermanents = battlefield.Where(p => p.Controller == card.Controller && (among is null || Matches(among, p, card.Controller, card, card.Controller)))
                .SelectMany(p => p.Colors).Distinct()
                .Select(c => Mana.ManaTypeExtensions.TryParse(c[0], out var t) ? t : (ManaType?)null).OfType<ManaType>().OrderBy(t => t).ToList();
        }

        RecomputeManaTypes(battlefield);

        // Layer 7a: characteristic-defining abilities; 7b: effects that set base power/toughness. Each in timestamp order unless an
        // effect depends on another (rule 613.8): a value worked out from power or toughness waits for what changes those.
        // A characteristic-defining ability works in every zone (rule 604.3): a card in a hand, library, graveyard or exile, or a
        // spell, has the power and toughness it defines (counted for its owner, or for the spell's controller).
        var defining = battlefield.Concat(State.Cards.Values.Where(c => c.Zone != Zone.Battlefield
                     && (c.Definition.PowerFrom is not null || c.Definition.ToughnessFrom is not null))).ToList();
        foreach (var card in defining)
        {
            card.BasePowerOverride = null;
            card.BaseToughnessOverride = null;
        }
        static object? SaveBase(Card card) => (card.BasePowerOverride, card.BaseToughnessOverride);
        static void RestoreBase(Card card, object? saved) => (card.BasePowerOverride, card.BaseToughnessOverride) = ((int?, int?))saved!;
        static int[] Flat(IEnumerable<(int? Power, int? Toughness)> values) => values.SelectMany(v => new[] { v.Power ?? int.MinValue, v.Toughness ?? int.MinValue }).ToArray();
        ApplyLayer(() => defining.Where(c => c.Definition.PowerFrom is not null || c.Definition.ToughnessFrom is not null).Select(card =>
        {
            var only = new[] { card };
            (int? Power, int? Toughness) Values()
            {
                var cda = new EffectContext(card.Controller, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>());
                return (card.Definition.PowerFrom is { } pf ? Eval(pf, cda) : null, card.Definition.ToughnessFrom is { } tf ? Eval(tf, cda) : null);
            }
            return new LayerEffect
            {
                Key = new EffectKey(DefinedEffectKind, card.Id, 0),
                Timestamp = card.Timestamp,
                Writes = Aspect.BasePowerToughness,
                Reads = QuantityReads(card.Definition.PowerFrom) | QuantityReads(card.Definition.ToughnessFrom),
                Targets = () => only,
                Does = _ => Values(),
                Apply = _ => (card.BasePowerOverride, card.BaseToughnessOverride) = Values(),
            };
        }).ToList(), SaveBase, RestoreBase);

        ApplyLayer(() =>
        {
            var setters = new List<LayerEffect>();
            foreach (var candidate in StaticCandidates(context, a => a.SetPower is not null || a.SetToughness is not null || a.SetPowerFrom is not null || a.SetToughnessFrom is not null, locks))
            {
                var (source, ability, _) = candidate;
                // Worked out for each affected object on its own ("base power and toughness each equal to its mana value").
                (int? Power, int? Toughness) Values(Card affected)
                {
                    var own = new EffectContext(source.Controller, source, Array.Empty<ChosenTarget>(), Array.Empty<bool>()) { AffectedCard = affected };
                    return (ability.SetPower ?? (ability.SetPowerFrom is { } spf ? Eval(spf, own) : null),
                        ability.SetToughness ?? (ability.SetToughnessFrom is { } stf ? Eval(stf, own) : null));
                }
                setters.Add(StaticEffect(context, candidate, Aspect.BasePowerToughness, card =>
                {
                    var (power, toughness) = Values(card);
                    if (power is { } p) card.BasePowerOverride = p;
                    if (toughness is { } t) card.BaseToughnessOverride = t;
                },
                does: ability.SetPowerFrom is null && ability.SetToughnessFrom is null ? null : targets => Flat(targets.Select(Values)),
                reads: QuantityReads(ability.SetPowerFrom) | QuantityReads(ability.SetToughnessFrom), locked: locks));
            }
            for (int i = 0; i < effects.Count; i++)
            {
                var effect = effects[i];
                if (effect.SetPower is null && effect.SetToughness is null && effect.SetPowerFrom is null && effect.SetToughnessFrom is null) continue;
                var card = State.GetCard(effect.Card);
                var only = new[] { card };
                (int? Power, int? Toughness) Values()
                {
                    var own = new EffectContext(card.Controller, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>());
                    return (effect.SetPower ?? (effect.SetPowerFrom is { } pf ? Eval(pf, own) : null),
                        effect.SetToughness ?? (effect.SetToughnessFrom is { } tf ? Eval(tf, own) : null));
                }
                setters.Add(new LayerEffect
                {
                    Key = new EffectKey(LastingEffectKind, card.Id, i),
                    Timestamp = effect.Timestamp,
                    Writes = Aspect.BasePowerToughness,
                    Reads = QuantityReads(effect.SetPowerFrom) | QuantityReads(effect.SetToughnessFrom),
                    Targets = () => only,
                    Does = effect.SetPowerFrom is null && effect.SetToughnessFrom is null ? null : _ => Values(),
                    Apply = _ =>
                    {
                        var (power, toughness) = Values();
                        if (power is { } p) card.BasePowerOverride = p;
                        if (toughness is { } t) card.BaseToughnessOverride = t;
                    },
                });
            }
            return setters;
        }, SaveBase, RestoreBase);

        // Layer 7c: modifications; counters (7d) are counted in Card.Power. Adding up is the same in any order, but an effect that
        // looks at power or toughness (for what it applies to, or for how much it gives) waits for the ones that change what it sees.
        ApplyLayer(() =>
        {
            var changes = new List<LayerEffect>();
            foreach (var candidate in StaticCandidates(context, a => a.Power != 0 || a.Toughness != 0 || a.PowerBonus is not null || a.ToughnessBonus is not null, locks))
            {
                var (source, ability, _) = candidate;
                // Worked out for each affected object on its own ("for each other creature that shares a creature type with it"), or once.
                bool each = DependsOnAffected(ability.PowerBonus) || DependsOnAffected(ability.ToughnessBonus);
                (int Power, int Toughness) Bonus(Card? affected)
                {
                    var ctx = new EffectContext(source.Controller, source, Array.Empty<ChosenTarget>(), Array.Empty<bool>());
                    if (affected is not null) ctx = ctx with { AffectedCard = affected, AffectedPlayer = affected.Controller }; // "each card in its controller's hand"
                    return (ability.Power + (ability.PowerBonus is { } pb ? Eval(pb, ctx) : 0), ability.Toughness + (ability.ToughnessBonus is { } tb ? Eval(tb, ctx) : 0));
                }
                (int Power, int Toughness) once = default;
                changes.Add(StaticEffect(context, candidate, Aspect.PowerToughness, card =>
                {
                    var (power, toughness) = each ? Bonus(card) : once;
                    card.PowerBonus += power;
                    card.ToughnessBonus += toughness;
                },
                does: ability.PowerBonus is null && ability.ToughnessBonus is null ? null
                    : targets => each ? targets.SelectMany(c => { var (p, t) = Bonus(c); return new[] { p, t }; }).ToArray() : Bonus(null),
                reads: QuantityReads(ability.PowerBonus) | QuantityReads(ability.ToughnessBonus),
                onApply: () => { if (!each) once = Bonus(null); }, locked: locks));
            }
            for (int i = 0; i < effects.Count; i++)
            {
                var effect = effects[i];
                if (effect.Power == 0 && effect.Toughness == 0) continue;
                var card = State.GetCard(effect.Card);
                var only = new[] { card };
                changes.Add(new LayerEffect
                {
                    Key = new EffectKey(LastingEffectKind, card.Id, i),
                    Timestamp = effect.Timestamp,
                    Writes = Aspect.PowerToughness,
                    Targets = () => only,
                    Apply = _ =>
                    {
                        card.PowerBonus += effect.Power;
                        card.ToughnessBonus += effect.Toughness;
                    },
                });
            }
            // Each hone counter on an Equipment grants +1/+0 to the creature it's attached to.
            foreach (var equipment in battlefield.Where(c => c.CounterCount(CounterKind.Hone) > 0 && c.AttachedTo is not null))
            {
                if (State.GetCard(equipment.AttachedTo!.Value) is not { Zone: Zone.Battlefield } equipped) continue;
                var only = new[] { equipped };
                changes.Add(new LayerEffect
                {
                    Key = new EffectKey(HoneEffectKind, equipment.Id, 0),
                    Timestamp = equipment.Timestamp,
                    Writes = Aspect.PowerToughness,
                    Targets = () => only,
                    Apply = _ => equipped.PowerBonus += equipment.CounterCount(CounterKind.Hone),
                });
            }
            return changes;
        }, card => (card.PowerBonus, card.ToughnessBonus), (card, saved) => (card.PowerBonus, card.ToughnessBonus) = ((int, int))saved!);
        // Layer 7d: switching power and toughness (rule 613.4d); two switches undo each other.
        foreach (var card in battlefield)
            card.PowerToughnessSwitched = State.UntilEndOfTurn.Count(e => e.SwitchesPowerToughness && e.Card == card.Id && e.Version == card.Version) % 2 == 1;
        // Mana amounts worked out from characteristics ("X mana, where X is this creature's power") use the final values.
        foreach (var card in battlefield)
            card.ManaAmount = card.Definition.ManaAmountFrom is { } ma
                ? Eval(ma, new EffectContext(card.Controller, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))
                : card.Definition.ManaAmount;

        // Storied: a player controlling a permanent with it and three or more artifacts, legendaries and/or Sagas has an
        // enduring story for the rest of the game; abilities that depend on it apply at once.
        bool gained = false;
        foreach (var player in State.LivingPlayers.Where(p => !p.HasEnduringStory))
        {
            var mine = battlefield.Where(c => c.Controller == player.Id).ToList();
            if (!mine.Any(c => c.Has(Keyword.Storied))) continue;
            if (mine.Count(c => c.Is(CardType.Artifact) || (c.Supertypes & Supertype.Legendary) != 0 || c.HasSubtype("Saga")) < 3) continue;
            player.HasEnduringStory = gained = true;
            Emit(new EnduringStoryGained(player.Id));
        }
        foreach (var player in State.LivingPlayers.Where(p => !p.HasCitysBlessing))
        {
            var mine = battlefield.Where(c => c.Controller == player.Id).ToList();
            if (!mine.Any(c => c.Has(Keyword.Ascend)) || mine.Count < 10) continue;
            player.HasCitysBlessing = gained = true;
            Emit(new CitysBlessingGained(player.Id));
        }
        if (gained) RecomputeContinuousEffects();
        SettleDayNight();
        // Control changes are announced once the layers are settled (the events may recompute again).
        if (_announcingControl || _controlChanged.Count == 0) return;
        _announcingControl = true;
        try
        {
            while (_controlChanged.Count > 0)
            {
                var (id, to, from) = _controlChanged[0];
                _controlChanged.RemoveAt(0);
                Emit(new ControlChanged(id, to) { Previous = from });
            }
        }
        finally { _announcingControl = false; }
    }

    private readonly List<(CardId Card, PlayerId To, PlayerId From)> _controlChanged = new();
    private bool _announcingControl;

    /// <summary>
    /// Mana abilities whose types or availability depend on the game: the commander's color identity, what lands could
    /// produce (worked out until nothing changes, as such lands may look at each other), and conditional abilities.
    /// </summary>
    private void RecomputeManaTypes(List<Card> battlefield)
    {
        // "Whenever you tap a permanent for {C}, add an additional {C}": the extra mana of abilities that add only {C}.
        foreach (var card in battlefield)
            card.ManaMultiplier = (int)Math.Pow(3, battlefield.Count(c => c.Controller == card.Controller && c.HasTextAbilities
                && (c.Definition.TripleManaFromPermanents || (c.Definition.TripleManaFromBasicLands && card.Is(CardType.Land) && (card.Supertypes & Supertype.Basic) != 0))))
                * (int)Math.Pow(2, battlefield.Count(c => c.Controller == card.Controller && c.HasTextAbilities && c.Definition.DoubleManaFromPermanents));
        foreach (var card in battlefield)
            card.ExtraColorless = battlefield.Count(c => c.Controller == card.Controller && ((c.Replaces & Replacements.ExtraColorlessWhenTappedForColorless) != 0
                || (card.Is(CardType.Land) && (c.Replaces & Replacements.ExtraColorlessWhenLandTappedForColorless) != 0)));
        foreach (var card in battlefield)
            card.ExtraRed = card.Is(CardType.Land) && card.HasSubtype("Mountain") ? State.GetPlayer(card.Controller).ExtraRedFromMountainsThisTurn : 0;
        foreach (var card in battlefield)
            card.ExtraGreen = !card.Is(CardType.Land) ? 0
                : battlefield.Count(a => a.AttachedTo == card.Id && a.HasTextAbilities && a.Definition.EnchantedLandExtraGreen)
                  + (card.HasSubtype("Forest") ? battlefield.Count(c => c.Controller == card.Controller && c.HasTextAbilities && c.Definition.YourForestsExtraGreen) : 0)
                  + battlefield.Count(c => c.Controller == card.Controller && c.HasTextAbilities && c.Definition.YourLandsExtraGreen);
        var suns = battlefield.Where(c => c.HasTextAbilities && c.Definition.ExtraManaOfChosenColorFromLands && c.ChosenColor is { Length: > 0 }).ToList();
        foreach (var card in battlefield)
        {
            var extra = new int[6];
            if (card.Is(CardType.Land))
                foreach (var sun in suns.Where(s => s.Controller == card.Controller))
                    if (Mana.ManaTypeExtensions.TryParse(sun.ChosenColor![0], out var sunType)) extra[(int)sunType]++;
            card.ExtraIfProduces = extra;
        }
        foreach (var card in battlefield)
            card.ExtraBlack = card.Is(CardType.Land) && card.HasSubtype("Swamp")
                ? battlefield.Count(c => c.Controller == card.Controller && c.HasTextAbilities && c.Definition.YourSwampsExtraBlack) : 0;
        // "If a land is tapped for mana, it produces {B} instead of any other type and amount."
        bool landsMakeBlack = battlefield.Any(c => c.HasTextAbilities && c.Definition.LandsTappedProduceBlackInstead);
        foreach (var card in battlefield) card.ProducesBlackInstead = landsMakeBlack && card.Is(CardType.Land);
        // "If a land is tapped for two or more mana, it produces {C} instead of any other type and amount."
        bool landsDampened = battlefield.Any(c => c.HasTextAbilities && c.Definition.LandsTappedForTwoProduceColorless);
        foreach (var card in battlefield) card.ProducesColorlessIfTwoOrMore = landsDampened && card.Is(CardType.Land);
        int tappedWatchers = battlefield.Count(c => c.Tapped && c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.LandsTappedAddOneAndDamageWhileTapped) != 0);
        foreach (var card in battlefield)
            card.ExtraWhileWatchersTapped = (card.Is(CardType.Land) ? tappedWatchers : 0)
                // "Whenever you tap an artifact token for mana, add one mana of any type that artifact token produced."
                + (card.Definition.IsToken && card.Is(CardType.Artifact)
                    ? battlefield.Count(c => c.Controller == card.Controller && c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.ArtifactTokensTappedAddOne) != 0) : 0)
                // "Whenever you tap a land / a nonland permanent for mana, add one mana of any type that permanent produced."
                + battlefield.Count(c => c.Controller == card.Controller && c.HasTextAbilities
                    && (card.Is(CardType.Land) ? c.Definition.ExtraManaFromLands : c.Definition.ExtraManaFromNonlandPermanents));
        // "Activated abilities of [matching permanents] cost {N} more to activate", mana abilities included.
        foreach (var card in battlefield) card.ManaAbilityTax = 0;
        foreach (var taxer in battlefield)
            foreach (var increase in taxer.Abilities.OfType<AbilityCostIncrease>().Where(i => i.Sources is not null))
                foreach (var card in battlefield)
                    if (Matches(increase.Sources! with { Controller = ControllerFilter.Any }, card, card.Controller, taxer, taxer.Controller)
                        && (!increase.OpponentsOnly || State.OpponentsOf(taxer.Controller).Contains(card.Controller))
                        && (increase.While is not { } taxWhile || Holds(taxWhile, taxer.Controller, taxer)))
                        card.ManaAbilityTax += increase.Amount;
        foreach (var card in battlefield.Where(c => c.Definition.ExtraManaOptions.Count > 0))
        {
            card.InactiveManaOptions.Clear();
            var options = card.Definition.ExtraManaOptions;
            for (int i = 0; i < options.Count; i++)
                if (options[i].While is { } condition && !Holds(condition, card.Controller, card)) card.InactiveManaOptions.Add(i);
            if (options.Any(o => o.CommanderIdentity)) card.CommanderIdentityTypes = CommanderIdentityTypes(card.Controller);
        }
        var watchers = battlefield.Where(c => c.Definition.ExtraManaOptions.Any(o => o.ColorsOpponentsLandsCouldProduce || o.TypesYourLandsCouldProduce || o.ColorsYourBasicLandsCouldProduce)).ToList();
        if (watchers.Count == 0) return;
        foreach (var card in watchers)
        {
            card.OpponentsLandColors = Array.Empty<ManaType>();
            card.YourLandTypes = Array.Empty<ManaType>();
        }
        var lands = battlefield.Where(c => c.Is(CardType.Land)).ToList();
        for (int pass = 0; pass < 4; pass++)
        {
            var byPlayer = State.Players.ToDictionary(p => p.Id, p => lands.Where(l => l.Controller == p.Id)
                .SelectMany(l => l.ManaOptions.Where(o => o.Produces > 0).SelectMany(o => o.Types)).ToHashSet());
            var basicByPlayer = State.Players.ToDictionary(p => p.Id, p => lands.Where(l => l.Controller == p.Id && l.Supertypes.HasFlag(Supertype.Basic))
                .SelectMany(l => l.ManaOptions.Where(o => o.Produces > 0).SelectMany(o => o.Types)).Where(t => t != ManaType.Colorless).ToHashSet());
            bool changed = false;
            foreach (var card in watchers)
            {
                var opponents = State.OpponentsOf(card.Controller).SelectMany(o => byPlayer[o]).Where(t => t != ManaType.Colorless).Distinct().OrderBy(t => t).ToList();
                var yours = (card.Definition.ExtraManaOptions.Any(o => o.ColorsYourBasicLandsCouldProduce) ? basicByPlayer : byPlayer)[card.Controller].OrderBy(t => t).ToList();
                if (card.Definition.ExtraManaOptions.FirstOrDefault(o => o.OfYourLandsWithSubtype is not null)?.OfYourLandsWithSubtype is { } landType)
                    yours = lands.Where(l => l.Controller == card.Controller && l.HasSubtype(landType)).SelectMany(l => l.ManaOptions.Where(o => o.Produces > 0).SelectMany(o => o.Types))
                        .Distinct().OrderBy(t => t).ToList();
                if (!opponents.SequenceEqual(card.OpponentsLandColors) || !yours.SequenceEqual(card.YourLandTypes)) changed = true;
                card.OpponentsLandColors = opponents;
                card.YourLandTypes = yours;
            }
            if (!changed) break;
        }
    }

    /// <summary>The colors in their usual order (W, U, B, R, G).</summary>
    private static readonly string[] ColorOrder = { "W", "U", "B", "R", "G" };

    /// <summary>Characteristics worked out in layers 1, 4 and 5.</summary>
    private sealed class TypeState(CardType types, List<string> subtypes, IReadOnlyList<string> colors, string? name)
    {
        public CardType Types { get; set; } = types;
        public List<string> Subtypes { get; set; } = subtypes;
        public IReadOnlyList<string> Colors { get; set; } = colors;
        public string? Name { get; set; } = name;
        public bool EveryCreatureType { get; set; }

        /// <summary>An effect made it lose all creature types (after its changeling or every-creature-type rules, rule 613.3).</summary>
        public bool LostCreatureTypes { get; set; }

        /// <summary>It's legendary in addition to its other supertypes.</summary>
        public bool Legendary { get; set; }
        public bool Snow { get; set; }

        /// <summary>Its land subtype was set (rule 305.7).</summary>
        public bool LandTypeSet { get; set; }

        public TypeState Clone() => new(Types, Subtypes.ToList(), Colors, Name) { EveryCreatureType = EveryCreatureType, LostCreatureTypes = LostCreatureTypes, LandTypeSet = LandTypeSet, Legendary = Legendary };
    }

    /// <summary>
    /// Layer 6: granting abilities adds to what the object has; losing all abilities removes its printed abilities and everything
    /// granted by effects applied before, but not by those applied after. Timestamp order (rule 613.7), except that an effect waits
    /// for the ones it depends on (rule 613.8): a static ability that another effect of the layer removes generates no effect.
    /// </summary>
    /// <param name="locks">Null for the preliminary pass (worked out before the earlier layers, rule 613.6 doesn't apply to it).</param>
    private void ApplyAbilityLayer(LayerContext context, List<UntilEndOfTurnEffect> effects, EffectLocks? locks = null)
    {
        var battlefield = context.Battlefield;
        foreach (var card in battlefield)
        {
            card.LosesAbilities = false;
            card.LosesNonManaAbilities = false;
            card.GrantedKeywords.Clear();
            card.GrantedAbilities.Clear();
            card.GrantedManaOptions.Clear();
            card.GrantedReplaces = Replacements.None;
            card.DyingTriggerBonus = 0;
            card.GrantedWards.Clear();
            card.GrantedWardLives.Clear();
            card.LostKeywords.Clear();
            card.UnblockableBy.Clear();
            card.BlockRestrictions.Clear();
            card.BlockDemands.Clear();
            card.CantBlockMatching.Clear();
            card.CantAttackPlayers.Clear();
            card.CantBlockCreaturesOf.Clear();
            card.CantAttackOwner = false;
            card.CantAttackPlayersAndPlaneswalkers.Clear();
            card.StaticGoaders.Clear();
            card.ProtectedFromRingBearers = false;
            card.ProtectedFromPlayers.Clear();
            card.ProtectionFromTypes = 0;
            card.GrantedProtectionFromSubtypes.Clear();
            card.GrantedProtectionFromMatching.Clear();
            card.GrantedMinimumBlockers = 0;
            card.GrantedLandwalks.Clear();
            card.GrantedProtectionFromManaValueAtLeast = null;
            card.AuraColorProtections.Clear();
            card.StaticDamagePrevention = StaticDamagePrevention.None;
            card.PreventsFromEachSource = 0;
            card.AbilitiesCantBeActivated = false;
            card.StaticCantBeSacrificed = false;
            card.UntapsDuringOthersUntapSteps = false;
            card.StaticUntargetableByOpponentsOf.Clear();
        }
        foreach (var effect in effects.Where(e => e.UnblockableBy is not null)) State.GetCard(effect.Card).UnblockableBy.Add(effect.UnblockableBy!.Value);
        foreach (var effect in effects.Where(e => e.CantBeBlockedBy is not null)) State.GetCard(effect.Card).BlockRestrictions.Add(effect.CantBeBlockedBy!);
        foreach (var effect in effects.Where(e => e.ProtectionFromTypes != 0)) State.GetCard(effect.Card).ProtectionFromTypes |= effect.ProtectionFromTypes;
        // "You and creatures you control have protection from the chosen card type."
        foreach (var player in State.Players.Select(p => p.Id))
            if (PlayerProtectionFromTypes(player) is var shielded and not CardType.None)
                foreach (var creature in State.PermanentsControlledBy(player).Where(c => c.IsCreature)) creature.ProtectionFromTypes |= shielded;
        foreach (var effect in effects.Where(e => e.ProtectionFromPlayers is not null)) State.GetCard(effect.Card).ProtectedFromPlayers.UnionWith(effect.ProtectionFromPlayers!);
        foreach (var effect in effects.Where(e => e.ProtectionFromSubtypes is not null || e.ProtectionFromManaValueAtLeast is not null || e.ProtectionFromRingBearers))
        {
            var shielded = State.GetCard(effect.Card);
            if (effect.ProtectionFromSubtypes is { } subtypes) shielded.GrantedProtectionFromSubtypes.AddRange(subtypes.Except(shielded.GrantedProtectionFromSubtypes).ToList());
            if (effect.ProtectionFromManaValueAtLeast is { } least)
                shielded.GrantedProtectionFromManaValueAtLeast = Math.Min(least, shielded.GrantedProtectionFromManaValueAtLeast ?? least);
            if (effect.ProtectionFromRingBearers) shielded.ProtectedFromRingBearers = true;
        }
        foreach (var r in State.LingeringRestrictions)
        {
            if (State.GetCard(r.Card) is not { Zone: Zone.Battlefield } restricted || restricted.Version != r.Version) continue;
            if (r.WhileSource is { } ws && !(State.GetCard(ws.Card) is { Zone: Zone.Battlefield } holder && holder.Version == ws.Version
                                             && (!r.WhilePlayerControlsSource || holder.Controller == r.Player))) continue;
            if (r.WhileCounter is { } wc && restricted.CounterCount(wc) == 0) continue;
            if (r.Goad) restricted.StaticGoaders.Add(r.Player);
            if (r.CantAttack) restricted.CantAttackPlayersAndPlaneswalkers.Add(r.Player);
            if (r.CantBlockCreatures) restricted.CantBlockCreaturesOf.Add(r.Player);
        }
        // Keyword counters give their keyword (rule 122.1b).
        foreach (var card in battlefield)
        {
            card.ExaltedApartFromCounters = card.Has(Keyword.Exalted);
            foreach (var (counter, keyword) in KeywordCounters)
                if (card.CounterCount(counter) > 0) card.GrantedKeywords.Add(keyword);
            // A suspected permanent has menace and "This creature can't block" for as long as it's suspected (701.60c).
            if (card.Suspected) { card.GrantedKeywords.Add(Keyword.Menace); card.GrantedKeywords.Add(Keyword.CantBlock); }
            // "Other [subtype] creatures you control have unleash."
            if (card.IsCreature && battlefield.Any(o => o.Id != card.Id && o.Controller == card.Controller && o.HasTextAbilities
                    && o.Definition.OtherSubtypeHaveUnleash is { } unleashed && card.HasSubtype(unleashed)))
                card.GrantedKeywords.Add(Keyword.Unleash);
            // "As long as a card exiled with [this Equipment] has flying, equipped creature has flying."
            foreach (var eq in battlefield.Where(e => e.AttachedTo == card.Id && e.HasTextAbilities && e.Definition.EquippedHasKeywordsOfExiled is not null))
                foreach (var exiled in State.Cards.Values.Where(x => x.Zone == Zone.Exile && x.ExiledWith == (eq.Id, eq.Version)))
                    foreach (var passed in eq.Definition.EquippedHasKeywordsOfExiled!.Where(exiled.Has))
                        card.GrantedKeywords.Add(passed);
            // Unleash: "This permanent can't block as long as it has a +1/+1 counter on it" (702.98a).
            if (card.Has(Keyword.Unleash) && card.CounterCount(CounterKind.PlusOnePlusOne) > 0) card.GrantedKeywords.Add(Keyword.CantBlock);
        }
        bool preliminary = locks is null;
        if (preliminary) _preliminaryLosses = new();
        try
        {
            ApplyLayer(() => AbilityEffects(context, effects, locks), card => new AbilitySnapshot(card), (card, saved) => ((AbilitySnapshot)saved!).Restore(card));
        }
        finally
        {
            if (preliminary)
            {
                // Layers 2 to 5 come before layer 6 (rule 613.1): an ability that layer 6 takes away still generates its effects
                // in them, so the earlier layers see each permanent with its own abilities and every ability granted to it, lost or
                // not. Which grants exist was worked out above, with the losses they depend on (rule 613.8).
                foreach (var card in battlefield)
                {
                    if (_preliminaryLosses!.TryGetValue(card.Id, out var kept))
                    {
                        card.GrantedAbilities.InsertRange(0, kept.Abilities.Where(a => !card.GrantedAbilities.Contains(a)));
                        card.GrantedKeywords.UnionWith(kept.Keywords);
                    }
                    card.LosesAbilities = false;
                    card.LosesNonManaAbilities = false;
                    card.LostKeywords.Clear();
                }
                _preliminaryLosses = null;
            }
        }
    }

    /// <summary>During the preliminary ability pass: what each permanent had been granted when it lost all its abilities.</summary>
    private Dictionary<CardId, (List<AbilityDefinition> Abilities, HashSet<Keyword> Keywords)>? _preliminaryLosses;

    /// <summary>The effects of layer 6: static abilities that grant or remove abilities, then those of resolved spells and abilities.</summary>
    private List<LayerEffect> AbilityEffects(LayerContext context, List<UntilEndOfTurnEffect> effects, EffectLocks? locks)
    {
        var changes = new List<LayerEffect>();
        foreach (var candidate in StaticCandidates(context, a => a.LosesAllAbilities || a.LosesNonManaAbilities || a.Keywords is { Count: > 0 } || a.GrantedKeywords.Count > 0 || a.KeywordsFromExiled is not null
                                                       || a.GrantsAbilities is not null || a.GrantsMana is not null || a.GrantsWard is not null || a.GrantsWardLife > 0
                                                       || a.GrantsGraveyardAbilities is not null || a.GrantsTopOfLibraryAbilities is not null || a.GrantsYourCreaturesAbilities is not null || a.GrantsOtherPlaneswalkersLoyaltyAbilities || a.GrantsExiledCreatureAbilities || a.GrantsExiledCardAbilities is not null || a.GrantsChosenLinkedCardAbilities || a.CantAttackYou || a.CantAttackYouOrPlaneswalkers || a.CantBlockYourCreatures || a.Goads || a.ProtectionFromRingBearers || a.ProtectionFromSubtypes is not null || a.LandwalkChosenType || a.ProtectionFromChosenPlayer || a.ProtectionFromCreaturesOfChosenType || a.ProtectionFromTypes != 0 || a.ProtectionFromChosenColor || a.ProtectionFromOwnColors || a.ProtectionFromColorsAmongYourPermanents || a.ProtectionFromEachColor || a.ProtectionFromColorsOutsideCommanderIdentity
                                                       || a.LosesKeywords is not null || a.PreventsFromEachSource > 0 || a.PreventsDamage != StaticDamagePrevention.None || a.CantActivateAbilities || a.CantBeSacrificed || a.GrantsUntapDuringOthersUntapSteps || a.UntargetableByOpponents
                                                       || a.MinimumBlockers > 0 || a.ProtectionFromChosenParity || a.GrantsCantBeBlockedBy is not null || a.GrantsMustBeBlockedBy is not null || a.GrantsCantBlock is not null || a.GrantsDyingTriggerBonus || a.GrantsReplaces != Cards.Replacements.None, locks))
        {
            var (source, ability, _) = candidate;
            var writes = Aspect.Other;
            if (ability.LosesAllAbilities || ability.LosesNonManaAbilities || ability.GrantsAbilities is not null || ability.GrantsGraveyardAbilities is not null || ability.GrantsTopOfLibraryAbilities is not null || ability.GrantsYourCreaturesAbilities is not null || ability.GrantsOtherPlaneswalkersLoyaltyAbilities
                || ability.GrantsExiledCreatureAbilities || ability.GrantsExiledCardAbilities is not null || ability.GrantsChosenLinkedCardAbilities) writes |= Aspect.Abilities;
            if (ability.LosesAllAbilities || ability.LosesNonManaAbilities || ability.GrantedKeywords.Count > 0 || ability.LosesKeywords is not null || ability.KeywordsFromExiled is not null
                || ability.LandwalkChosenType) writes |= Aspect.Keywords;
            if (ability.LosesAllAbilities || ability.LosesNonManaAbilities || ability.GrantedKeywords.Contains(Keyword.Changeling) || ability.LosesKeywords?.Contains(Keyword.Changeling) == true) writes |= Aspect.Changeling;
            // "Has all activated abilities of [filter] creatures you control that don't have the same name as this creature": the creatures
            // it takes them from now (one that lost its abilities gives none).
            List<Card> Lenders(Card card) => ability.GrantsYourCreaturesAbilities is not { } fromYours ? new List<Card>()
                : ability.AbilitiesOfAllLands ? State.Battlefield.Select(State.GetCard).Where(c => c.Id != card.Id && c.Is(CardType.Land) && !c.TurnedFaceDown && !c.LosesAbilities).ToList()
                : (ability.AbilitiesOfEachOtherCreature ? State.Battlefield.Select(State.GetCard) : State.PermanentsControlledBy(source.Controller)).Where(c => c.Id != card.Id && c.IsCreature && !c.TurnedFaceDown
                    && (ability.AbilitiesOfEachOtherCreature || !HasName(c, card.Name))
                    && !c.LosesAbilities && Matches(fromYours with { Controller = ControllerFilter.Any }, c, c.Controller, source, source.Controller)).ToList();
            changes.Add(StaticEffect(context, candidate, writes, card =>
            {
                if (ability.LosesAllAbilities) LoseAllAbilities(card);
                if (ability.LosesNonManaAbilities) LoseAllAbilities(card, exceptMana: true);
                card.GrantedKeywords.UnionWith(ability.GrantedKeywords);
                card.LostKeywords.ExceptWith(ability.GrantedKeywords); // a later grant gives back a keyword lost earlier (timestamps, rule 613.7)
                if (ability.KeywordsFromExiled is { } fromExiled)
                {
                    var lenders = ability.KeywordsFromGraveyards ? State.Players.SelectMany(p => p.Graveyard).Select(State.GetCard).Where(c => c.IsCreature).ToList() : CardsExiledWith(source).ToList();
                    var had = lenders.SelectMany(c => OwnKeywords(c.PrintedDefinition))
                        .Where(k => fromExiled.Contains(k) || ability.KeywordsFromExiledLandwalk && k.ToString().EndsWith("walk", StringComparison.Ordinal) || ability.KeywordsFromExiledProtection && (k.ToString().StartsWith("Protection") || !ability.KeywordsFromGraveyards && k.ToString().StartsWith("Hexproof")))
                        .ToList();
                    card.GrantedKeywords.UnionWith(had);
                    card.LostKeywords.ExceptWith(had);
                    // Protections that aren't a keyword of their own ("protection from Demons").
                    if (ability.KeywordsFromExiledProtection)
                        foreach (var lender in lenders)
                        {
                            foreach (var own in OwnStatics(lender.PrintedDefinition)) GrantProtections(card, own, card);
                            card.GrantedProtectionFromSubtypes.AddRange(lender.PrintedDefinition.ProtectionFromSubtypes.Except(card.GrantedProtectionFromSubtypes).ToList());
                            if (lender.PrintedDefinition.ProtectionFromManaValueAtLeast is { } least)
                                card.GrantedProtectionFromManaValueAtLeast = Math.Min(least, card.GrantedProtectionFromManaValueAtLeast ?? int.MaxValue);
                        }
                }
                if (ability.LosesKeywords is { } loses) { card.LostKeywords.UnionWith(loses); card.GrantedKeywords.ExceptWith(loses); }
                card.StaticDamagePrevention |= ability.PreventsDamage;
                card.PreventsFromEachSource += ability.PreventsFromEachSource;
                if (ability.CantActivateAbilities) card.AbilitiesCantBeActivated = true;
                if (ability.CantBeSacrificed) card.StaticCantBeSacrificed = true;
                if (ability.GrantsUntapDuringOthersUntapSteps) card.UntapsDuringOthersUntapSteps = true;
                if (ability.UntargetableByOpponents) card.StaticUntargetableByOpponentsOf.Add(source.Controller);
                if (ability.GrantsAbilities is { } granted) card.GrantedAbilities.AddRange(granted.Select(g => g with { GrantedBy = source.Id }));
                if (ability.GrantsMana is { } mana) card.GrantedManaOptions.Add(new ManaOption(mana, ability.GrantsManaAmount, ability.GrantsManaOnlyFor) { LifeCost = ability.GrantsManaLifeCost, SacrificeSelf = ability.GrantsManaSacrifice, AbilitiesToo = ability.GrantsManaAbilitiesToo, ForClassLevels = ability.GrantsManaForClassLevels });
                if (ability.GrantsDyingTriggerBonus) card.DyingTriggerBonus++;
                card.GrantedReplaces |= ability.GrantsReplaces;
                if (ability.GrantsWard is { } ward) card.GrantedWards.Add(ward);
                if (ability.GrantsWardLife > 0) card.GrantedWardLives.Add(ability.GrantsWardLife);
                if (ability.GrantsCantBeBlockedBy is { } unblockable) card.BlockRestrictions.Add(unblockable);
                if (ability.GrantsMustBeBlockedBy is { } demanded && !card.BlockDemands.Contains(demanded)) card.BlockDemands.Add(demanded);
                card.GrantedMinimumBlockers = Math.Max(card.GrantedMinimumBlockers, ability.MinimumBlockers);
                if (ability.ProtectionFromChosenParity && source.ChosenParity is { } parity)
                    card.GrantedProtectionFromMatching.Add(new ObjectFilter(Controller: ControllerFilter.Any) { ManaValueParity = parity });
                if (ability.GrantsCantBlock is { } cantBlock) card.CantBlockMatching.Add(cantBlock);
                if (ability.CantAttackYou) card.CantAttackPlayers.Add(source.Controller);
                if (ability.CantBlockYourCreatures) card.CantBlockCreaturesOf.Add(source.Controller);
                if (ability.CantAttackYouOrPlaneswalkers) card.CantAttackPlayersAndPlaneswalkers.Add(source.Controller);
                if (ability.Goads) card.StaticGoaders.Add(source.Controller);
                if (ability.ProtectionFromRingBearers) card.ProtectedFromRingBearers = true;
                if (ability.ProtectionFromChosenPlayer && source.ChosenPlayer is { } protectedFrom) card.ProtectedFromPlayers.Add(protectedFrom);
                if (ability.LandwalkChosenType && source.ChosenType is { } walkType && !card.GrantedLandwalks.Contains(walkType)) card.GrantedLandwalks.Add(walkType);
                GrantProtections(card, ability, source);
                // "As long as the top card of your library is an artifact or creature card, this has all activated abilities of that card."
                if (ability.GrantsTopOfLibraryAbilities is { } fromTop && State.GetPlayer(source.Controller).Library is [var topId, ..] && State.GetCard(topId) is var topCard
                    && Matches(fromTop with { Controller = ControllerFilter.Any }, topCard, topCard.Owner, source, source.Controller))
                {
                    card.GrantedAbilities.AddRange(topCard.Definition.Abilities.OfType<ActivatedAbility>().Where(a => !a.Cost.FromGraveyard && !a.Cost.FromHand)
                        .Select(a => a with { GrantedBy = source.Id }));
                    card.GrantedManaOptions.AddRange(topCard.PrintedManaOptions());
                }
                // "Has all activated abilities of all [filter] cards in your graveyard."
                if (ability.GrantsGraveyardAbilities is { } fromGraveyard)
                {
                    // "… of all creature cards in all graveyards" (mana abilities too).
                    var lenders = (ability.GraveyardAbilitiesFromAllGraveyards ? State.Players.SelectMany(p => p.Graveyard) : State.GetPlayer(source.Controller).Graveyard)
                        .Select(State.GetCard).Where(c => Matches(fromGraveyard with { Controller = ControllerFilter.Any }, c, c.Owner, source, source.Controller)).ToList();
                    card.GrantedAbilities.AddRange(lenders.SelectMany(c => c.Definition.Abilities.OfType<ActivatedAbility>().Where(a => !a.Cost.FromGraveyard && !a.Cost.FromHand))
                        .Select(a => a with { GrantedBy = source.Id }));
                    if (ability.GraveyardAbilitiesFromAllGraveyards) card.GrantedManaOptions.AddRange(lenders.SelectMany(c => c.PrintedManaOptions()));
                }
                // "Has all activated abilities of creatures you control that don't have the same name as this creature" (as printed, mana abilities too).
                if (ability.GrantsYourCreaturesAbilities is not null)
                {
                    var others = Lenders(card);
                    card.GrantedAbilities.AddRange(others.SelectMany(c => c.Definition.Abilities.OfType<ActivatedAbility>().Where(a => !a.Cost.FromGraveyard && !a.Cost.FromHand))
                        .Select(a => a with { GrantedBy = source.Id }));
                    card.GrantedManaOptions.AddRange(others.SelectMany(c => c.PrintedManaOptions()));
                }
                // "Has all loyalty abilities of all other planeswalkers on the battlefield" (as printed: the other planeswalkers' own).
                if (ability.GrantsOtherPlaneswalkersLoyaltyAbilities)
                    card.GrantedAbilities.AddRange(State.Battlefield.Select(State.GetCard)
                        .Where(c => c.Id != card.Id && c.Is(CardType.Planeswalker) && !c.TurnedFaceDown && !c.LosesAbilities)
                        .SelectMany(c => c.Definition.Abilities.OfType<ActivatedAbility>().Where(a => a.Cost.Loyalty is not null || a.Cost.LoyaltyX))
                        .Select(a => a with { GrantedBy = source.Id }));
                if (ability.GrantsExiledCreatureAbilities)
                    card.GrantedAbilities.AddRange(State.Cards.Values
                        .Where(c => c.Zone == Zone.Exile && c.ExiledWith is { } w && w.Source == source.Id && w.Version == source.Version && c.Definition.IsCreature())
                        .SelectMany(c => c.Definition.Abilities.OfType<ActivatedAbility>().Where(a => !a.Cost.FromGraveyard && !a.Cost.FromHand))
                        .Select(a => a with { GrantedBy = source.Id }));
                // "Koh has all activated and triggered abilities of the last chosen card" (while it's still exiled with Koh).
                if (ability.GrantsChosenLinkedCardAbilities && source.ChosenLinkedCard is { } chosenId && State.GetCard(chosenId) is var chosenCard
                    && chosenCard.Zone == Zone.Exile && chosenCard.ExiledWith is { } cw && cw.Source == source.Id && cw.Version == source.Version)
                {
                    card.GrantedAbilities.AddRange(chosenCard.Definition.Abilities.OfType<ActivatedAbility>().Where(a => !a.Cost.FromGraveyard && !a.Cost.FromHand)
                        .Select(a => a with { GrantedBy = source.Id }));
                    card.GrantedAbilities.AddRange(chosenCard.Definition.Abilities.OfType<TriggeredAbility>().Where(a => !a.FromGraveyard && !a.FromCommandZone)
                        .Select(a => a with { GrantedBy = source.Id }));
                    card.GrantedManaOptions.AddRange(chosenCard.PrintedManaOptions());
                }
                if (ability.GrantsExiledCardAbilities is { } exiledFilter)
                {
                    var linked = State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is { } w && w.Source == source.Id && w.Version == source.Version
                                                               && Matches(exiledFilter with { Controller = ControllerFilter.Any }, c, c.Owner, source, source.Controller)).ToList();
                    card.GrantedAbilities.AddRange(linked.SelectMany(c => c.Definition.Abilities.OfType<ActivatedAbility>().Where(a => !a.Cost.FromGraveyard && !a.Cost.FromHand))
                        .Select(a => a with { GrantedBy = source.Id, OncePerTurn = a.OncePerTurn || ability.GrantsOncePerTurn }));
                    card.GrantedManaOptions.AddRange(linked.SelectMany(c => c.PrintedManaOptions()).Select(o => ability.GrantsOncePerTurn ? o with { OncePerTurn = true } : o));
                }
            },
            does: ability.GrantsYourCreaturesAbilities is null ? null : targets => targets.SelectMany(t => Lenders(t).Select(c => c.Id.Value).Append(-1)).ToArray(),
            reads: ability.GrantsYourCreaturesAbilities is null && !ability.GrantsOtherPlaneswalkersLoyaltyAbilities ? Aspect.None : Aspect.All,
            spawns: ability.GrantsAbilities?.Any(g => g is StaticAbility) == true, locked: locks));
        }
        for (int i = 0; i < effects.Count; i++)
        {
            var effect = effects[i];
            if (!effect.LosesAbilities && effect.Keywords.Count == 0 && effect.Abilities is null && effect.LoseKeywords is null && !effect.CantAttackOwner
                && effect.CantAttackPlayerAndPlaneswalkers is null && effect.GrantsMana is null && effect.GrantsManaOptions is null && !effect.CantActivateAbilities && effect.GrantsReplaces == Replacements.None && effect.GrantsWard is null) continue;
            var card = State.GetCard(effect.Card);
            var only = new[] { card };
            var writes = Aspect.Other;
            if (effect.LosesAbilities || effect.Abilities is not null) writes |= Aspect.Abilities;
            if (effect.LosesAbilities || effect.Keywords.Count > 0 || effect.LoseKeywords is not null) writes |= Aspect.Keywords;
            if (effect.LosesAbilities || effect.Keywords.Contains(Keyword.Changeling) || effect.LoseKeywords?.Contains(Keyword.Changeling) == true) writes |= Aspect.Changeling;
            changes.Add(new LayerEffect
            {
                Key = new EffectKey(LastingEffectKind, card.Id, i),
                Timestamp = effect.Timestamp,
                Writes = writes,
                Spawns = effect.Abilities?.Any(a => a is StaticAbility) == true,
                Targets = () => only,
                Apply = _ =>
                {
                    if (effect.LosesAbilities) LoseAllAbilities(card);
                    if (effect.GrantsMana is { } mana) card.GrantedManaOptions.Add(new ManaOption(mana, effect.GrantsManaAmount));
                    if (effect.GrantsManaOptions is { } options) card.GrantedManaOptions.AddRange(options);
                    card.GrantedReplaces |= effect.GrantsReplaces;
                    card.GrantedKeywords.UnionWith(effect.Keywords);
                    card.LostKeywords.ExceptWith(effect.Keywords);
                    if (effect.LoseKeywords is { } lost) { card.LostKeywords.UnionWith(lost); card.GrantedKeywords.ExceptWith(lost); }
                    if (effect.Abilities is { } abilities) card.GrantedAbilities.AddRange(abilities);
                    if (effect.GrantsWard is { } ward) card.GrantedWards.Add(ward);
                    if (effect.CantAttackOwner) card.CantAttackOwner = true;
                    if (effect.CantActivateAbilities) card.AbilitiesCantBeActivated = true;
                    if (effect.CantAttackPlayerAndPlaneswalkers is { } barred) card.CantAttackPlayersAndPlaneswalkers.Add(barred);
                },
            });
        }
        return changes;
    }

    /// <summary>What layer 6 has written on a permanent, to take a trial application back.</summary>
    private sealed class AbilitySnapshot(Card card)
    {
        private readonly bool _losesAbilities = card.LosesAbilities, _losesNonManaAbilities = card.LosesNonManaAbilities, _cantAttackOwner = card.CantAttackOwner, _fromRingBearers = card.ProtectedFromRingBearers,
            _cantActivate = card.AbilitiesCantBeActivated, _cantBeSacrificed = card.StaticCantBeSacrificed, _untapsDuringOthers = card.UntapsDuringOthersUntapSteps;
        private readonly PlayerId[] _untargetableByOpponentsOf = card.StaticUntargetableByOpponentsOf.ToArray();
        private readonly int _dyingTriggerBonus = card.DyingTriggerBonus;
        private readonly CardType _protectionFromTypes = card.ProtectionFromTypes;
        private readonly ObjectFilter[] _protectionFromMatching = card.GrantedProtectionFromMatching.ToArray();
        private readonly string[] _protectionFromSubtypes = card.GrantedProtectionFromSubtypes.ToArray(), _landwalks = card.GrantedLandwalks.ToArray();
        private readonly int? _protectionFromManaValue = card.GrantedProtectionFromManaValueAtLeast;
        private readonly StaticDamagePrevention _prevention = card.StaticDamagePrevention;
        private readonly int _minimumBlockers = card.GrantedMinimumBlockers;
        private readonly Keyword[] _keywords = card.GrantedKeywords.ToArray(), _lostKeywords = card.LostKeywords.ToArray();
        private readonly AbilityDefinition[] _abilities = card.GrantedAbilities.ToArray();
        private readonly ManaOption[] _manaOptions = card.GrantedManaOptions.ToArray();
        private readonly ManaCost[] _wards = card.GrantedWards.ToArray();
        private readonly int[] _wardLives = card.GrantedWardLives.ToArray();
        private readonly ObjectFilter[] _blockRestrictions = card.BlockRestrictions.ToArray(), _blockDemands = card.BlockDemands.ToArray(), _cantBlockMatching = card.CantBlockMatching.ToArray();
        private readonly PlayerId[] _cantAttack = card.CantAttackPlayers.ToArray(), _cantBlockCreaturesOf = card.CantBlockCreaturesOf.ToArray(), _cantAttackOrPlaneswalkers = card.CantAttackPlayersAndPlaneswalkers.ToArray(),
            _goaders = card.StaticGoaders.ToArray();
        private readonly (string Color, CardId Aura)[] _colorProtections = card.AuraColorProtections.ToArray();

        public void Restore(Card card)
        {
            card.LosesAbilities = _losesAbilities;
            card.LosesNonManaAbilities = _losesNonManaAbilities;
            card.CantAttackOwner = _cantAttackOwner;
            card.ProtectedFromRingBearers = _fromRingBearers;
            card.AbilitiesCantBeActivated = _cantActivate;
            card.StaticCantBeSacrificed = _cantBeSacrificed;
            card.UntapsDuringOthersUntapSteps = _untapsDuringOthers;
            Put(card.StaticUntargetableByOpponentsOf, _untargetableByOpponentsOf);
            card.DyingTriggerBonus = _dyingTriggerBonus;
            card.ProtectionFromTypes = _protectionFromTypes;
            Put(card.GrantedProtectionFromSubtypes, _protectionFromSubtypes);
            Put(card.GrantedProtectionFromMatching, _protectionFromMatching);
            Put(card.GrantedLandwalks, _landwalks);
            card.GrantedProtectionFromManaValueAtLeast = _protectionFromManaValue;
            card.StaticDamagePrevention = _prevention;
            card.GrantedMinimumBlockers = _minimumBlockers;
            Put(card.GrantedKeywords, _keywords);
            Put(card.LostKeywords, _lostKeywords);
            Put(card.GrantedAbilities, _abilities);
            Put(card.GrantedManaOptions, _manaOptions);
            Put(card.GrantedWards, _wards);
            Put(card.GrantedWardLives, _wardLives);
            Put(card.BlockRestrictions, _blockRestrictions);
            Put(card.BlockDemands, _blockDemands);
            Put(card.CantBlockMatching, _cantBlockMatching);
            Put(card.CantAttackPlayers, _cantAttack);
            Put(card.CantBlockCreaturesOf, _cantBlockCreaturesOf);
            Put(card.CantAttackPlayersAndPlaneswalkers, _cantAttackOrPlaneswalkers);
            Put(card.StaticGoaders, _goaders);
            Put(card.AuraColorProtections, _colorProtections);
        }

        private static void Put<T>(ICollection<T> into, T[] values)
        {
            into.Clear();
            foreach (var value in values) into.Add(value);
        }
    }

    /// <summary>The protections a static ability gives an object that aren't a keyword of their own ("protection from Demons", "from each color").</summary>
    private void GrantProtections(Card card, StaticAbility ability, Card source)
    {
        if (ability.ProtectionFromSubtypes is { } protSubtypes) card.GrantedProtectionFromSubtypes.AddRange(protSubtypes.Except(card.GrantedProtectionFromSubtypes).ToList());
        card.ProtectionFromTypes |= ability.ProtectionFromTypes;
        if (ability.ProtectionFromCreaturesOfChosenType && source.ChosenType is { } feared)
            card.GrantedProtectionFromMatching.Add(new ObjectFilter(CardType.Creature, Subtype: feared));
        if (ability.ProtectionFromChosenColor && source.ChosenColor is { } chosenColor) card.AuraColorProtections.Add((chosenColor, source.Id));
        if (ability.ProtectionFromOwnColors)
            foreach (var ownColor in card.Colors) card.AuraColorProtections.Add((ownColor, source.Id));
        if (ability.ProtectionFromEachColor)
            foreach (var letter in ColorLetters) card.AuraColorProtections.Add((letter, source.Id));
        if (ability.ProtectionFromColorsAmongYourPermanents)
            foreach (var color in State.PermanentsControlledBy(source.Controller).SelectMany(p => p.Colors).Distinct().ToList())
                card.AuraColorProtections.Add((color, source.Id));
        if (ability.ProtectionFromColorsOutsideCommanderIdentity)
        {
            var identity = CommanderIdentityTypes(source.Controller);
            foreach (var letter in ColorLetters)
                if (Mana.ManaTypeExtensions.TryParse(letter[0], out var type) && !identity.Contains(type)) card.AuraColorProtections.Add((letter, source.Id));
        }
    }

    /// <summary>The keywords a card has by itself, those written as a static ability of its own included ("protection from black").</summary>
    private static IEnumerable<Keyword> OwnKeywords(CardDefinition card) =>
        card.KeywordAbilities.Concat(OwnStatics(card).SelectMany(a => a.GrantedKeywords));

    private static IEnumerable<StaticAbility> OwnStatics(CardDefinition card) =>
        card.Abilities.OfType<StaticAbility>().Where(a => a.Affects.Scope == AffectedScope.Self && a.While is null);

    private void LoseAllAbilities(Card card, bool exceptMana = false)
    {
        // Granted before the loss: kept for the layers before 6 when this is the preliminary pass (ApplyAbilityLayer).
        if (_preliminaryLosses is { } kept && !_layerTrial)
        {
            if (!kept.TryGetValue(card.Id, out var grants)) kept[card.Id] = grants = (new List<AbilityDefinition>(), new HashSet<Keyword>());
            grants.Abilities.AddRange(card.GrantedAbilities);
            grants.Keywords.UnionWith(card.GrantedKeywords);
        }
        if (exceptMana) card.LosesNonManaAbilities = true;
        else card.LosesAbilities = true;
        card.DyingTriggerBonus = 0;
        card.CantAttackOwner = false;
        card.GrantedWards.Clear();
        card.GrantedWardLives.Clear();
        card.GrantedKeywords.Clear();
        card.GrantedLandwalks.Clear();
        card.GrantedAbilities.RemoveAll(a => !exceptMana || !IsManaAbilityDefinition(a));
        if (!exceptMana) card.GrantedManaOptions.Clear();
    }

    private IEnumerable<Card> Affected(Card source, AffectedFilter filter, IReadOnlyList<Card> battlefield)
    {
        IEnumerable<Card> candidates = filter.Scope switch
        {
            AffectedScope.Self => new[] { source },
            AffectedScope.YourCreatures => battlefield.Where(c => c.IsCreature && c.Controller == source.Controller),
            AffectedScope.OpponentsCreatures => battlefield.Where(c => c.IsCreature && c.Controller != source.Controller),
            AffectedScope.AllCreatures => battlefield.Where(c => c.IsCreature),
            AffectedScope.Enchanted or AffectedScope.Equipped when source.AttachedTo is { } host
                => battlefield.Where(c => c.Id == host),
            AffectedScope.YourPermanents => battlefield.Where(c => c.Controller == source.Controller),
            AffectedScope.AllPermanents => battlefield,
            AffectedScope.OpponentsPermanents => battlefield.Where(c => State.OpponentsOf(source.Controller).Contains(c.Controller)),
            AffectedScope.SelfAndPaired when source.PairedWith is { } pair => battlefield.Where(c => c.Id == source.Id || c.Id == pair.Card && c.Version == pair.Version),
            _ => Array.Empty<Card>(),
        };
        if (filter.Other) candidates = candidates.Where(c => c.Id != source.Id);
        if (filter.Subtype is { } subtype) candidates = candidates.Where(c => c.HasSubtype(subtype));
        return candidates;
    }

    /// <summary>The basic land types a "[lands] are [type]" ability sets (rule 305.7): its fixed ones, or the one chosen as its source entered.</summary>
    private static IReadOnlyList<string>? LandTypeSetBy(Card source, StaticAbility ability) =>
        ability.SetLandType ?? (ability.SetChosenLandType && source.ChosenType is { } chosen ? new[] { chosen } : null);
}
