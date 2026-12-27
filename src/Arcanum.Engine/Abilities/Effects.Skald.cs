// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects around foretelling, exile and permanents that enter as something else, applied in <c>Game.Skald.cs</c>.</summary>
public abstract record SkaldEffect : Effect;

/// <summary>"You may cast a [filter] spell from your hand, from your graveyard, or from among cards you own in exile without paying its mana cost."</summary>
public sealed record CastFreeFromHandGraveyardOrExile(ObjectFilter Filter) : SkaldEffect;

/// <summary>"Until your next turn, all damage that would be dealt to creatures you control is dealt to that creature instead."</summary>
public sealed record RedirectYourCreaturesDamageTo(Subject What) : SkaldEffect;

/// <summary>"Exile this. If you do, it gains '[ability]'": the ability works while the card stays that object in exile.</summary>
public sealed record ExileSelfGaining(TriggeredAbility Ability) : SkaldEffect;

/// <summary>"You may put a [kind] counter on it (in exile). If you don't, return it to the battlefield with X +1/+1 counters on it and draw X
/// cards, where X is the number of [kind] counters on it."</summary>
public sealed record CounterOnExiledSelfOrReturn(string Question, CounterKind Kind) : SkaldEffect;

/// <summary>"Choose 1, 2, or 3 at random. [Player] mills that many cards, then exiles cards from the top of their library until they exile a
/// nonland card with a different name than that spell. They may cast that card without paying its mana cost. Then they put the exiled cards on the
/// bottom of their library in a random order" (the spell is the first target).</summary>
public sealed record MillThenCastDifferentNamed(Subject Who, int UpTo) : SkaldEffect;

/// <summary>"You may exile any number of [filter] you control until this leaves the battlefield."</summary>
public sealed record ExileAnyNumberUntilLeaves(ObjectFilter Filter) : SkaldEffect;

/// <summary>"Choose any number of [filter] with different names. For each of them, create a token that's a copy of it."</summary>
public sealed record CopyChosenWithDifferentNames(ObjectFilter Filter) : SkaldEffect;

/// <summary>"Each opponent reveals their hand. For each opponent, exile a [filter] card they revealed this way until this leaves the battlefield."</summary>
public sealed record EachOpponentRevealsExileUntilLeaves(ObjectFilter Filter) : SkaldEffect;

/// <summary>"Add two mana of any one color and two mana of any other color. Spend this mana only to cast [filter] spells."</summary>
public sealed record AddManaOfTwoColors(int Each, ObjectFilter? OnlyFor) : SkaldEffect;

/// <summary>"Choose three cards in each graveyard. Their owners shuffle those cards into their libraries."</summary>
public sealed record ShuffleChosenFromEachGraveyard(int Count) : SkaldEffect;

/// <summary>"The next time one or more creatures or planeswalkers enter this turn, they enter as copies of the chosen creature."</summary>
public sealed record NextEnteringAreCopiesOf(Subject What) : SkaldEffect;

/// <summary>"Return it to the battlefield. It's an Aura enchantment with enchant [spec] and '[abilities]'" (it keeps its own abilities).</summary>
public sealed record ReturnSelfAsAura(TargetSpec Enchant, IReadOnlyList<AbilityDefinition> Abilities) : SkaldEffect;

/// <summary>"Look at the top card of [player]'s library. You may put that card into their graveyard."</summary>
public sealed record LookAtTopMayGraveyard(Subject Who) : SkaldEffect;

/// <summary>"For each of those tokens, you may attach an Equipment you control to it."</summary>
public sealed record EquipmentOntoCreated : SkaldEffect;

/// <summary>"Choose a card type": kept as the source's chosen type (filter "chosenCardType").</summary>
public sealed record ChooseACardType : SkaldEffect;

/// <summary>"If a permanent you control would be put into a graveyard from the battlefield this turn, exile it instead. Return it to the battlefield under
/// its owner's control at the beginning of the next end step."</summary>
public sealed record ExileDyingPermanentsAndReturn : SkaldEffect;

/// <summary>"Exile a card from your hand face down. It becomes foretold. Its foretell cost is its mana cost reduced by {N}."</summary>
public sealed record ForetellFromHand(int Reduction) : SkaldEffect;

/// <summary>"Each player with fewer cards in hand than the player with the most cards in hand draws cards equal to the difference."</summary>
public sealed record DrawUpToLargestHand : SkaldEffect;
