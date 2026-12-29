// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects applied in <c>Game.Almanac.cs</c>.</summary>
public abstract record AlmanacEffect : Effect;

/// <summary>"Each player chooses a card name. Then each player reveals the top card of their library. If the card a player revealed has the name they
/// chose, that player puts it into their hand. If it doesn't, that player puts it on the bottom of their library."</summary>
public sealed record EachNamesThenRevealsTop(Subject Who) : AlmanacEffect;

/// <summary>"That player reveals a card at random from their hand. If it's a land card, the player puts it onto the battlefield. Otherwise, the player
/// casts it without paying its mana cost if able."</summary>
public sealed record RevealRandomPutLandOrCastFree(Subject Who) : AlmanacEffect;

/// <summary>"For each nonland permanent, choose a player at random. Then each player gains control of each permanent for which they were chosen. Untap those permanents."</summary>
public sealed record ScrambleControl(ObjectFilter Filter) : AlmanacEffect;

/// <summary>"[Player] skips their next combat phase."</summary>
public sealed record SkipNextCombatPhase(Subject Who) : AlmanacEffect;

/// <summary>"[It] can't be regenerated this turn."</summary>
public sealed record CantBeRegeneratedThisTurn(Subject What) : AlmanacEffect;

/// <summary>"For each [permanent] you control, you may search your library for a [card] with the same name as that [permanent]. Put those cards onto the
/// battlefield, then shuffle."</summary>
public sealed record SearchNamesakesOfYours(ObjectFilter Yours, ObjectFilter Card) : AlmanacEffect;

/// <summary>"You choose which creatures block this combat and how those creatures block."</summary>
public sealed record YouChooseBlocksThisCombat : AlmanacEffect
{
    /// <summary>"… which creatures block this turn": every combat of the turn.</summary>
    public bool ThisTurn { get; init; }
}

/// <summary>"Search your library for an Island card, a Swamp card, and a Mountain card. Put those cards into your hand, then shuffle": up to one card for each filter.</summary>
public sealed record SearchOneOfEach(IReadOnlyList<ObjectFilter> Filters, State.Zone To, bool Reveal) : AlmanacEffect;

/// <summary>"The next [sorcery] spell you cast this turn can be cast as though it had flash."</summary>
public sealed record NextSpellFlash(ObjectFilter Spells) : AlmanacEffect;

/// <summary>"Choose an [instant or sorcery] card exiled this way and copy it N times. You may cast the copies without paying their mana costs."</summary>
public sealed record CopyOneExiledThisWay(ObjectFilter Filter, int Times) : AlmanacEffect;

/// <summary>"Choose a card in your hand. That player guesses whether the card's mana value is greater than N. If the player guessed wrong, you may cast the card
/// without paying its mana cost."</summary>
public sealed record GuessHandCardManaValue(Subject Guesser, int GreaterThan) : AlmanacEffect;

/// <summary>"Choose a card name. Reveal cards from the top of your library until you reveal a card with that name, then put that card into your hand. Exile all other
/// cards revealed this way, and you lose 1 life for each of the exiled cards."</summary>
public sealed record NameThenRevealUntil : AlmanacEffect;

/// <summary>"For each [creature], its controller sacrifices it unless they pay X life."</summary>
public sealed record SacrificeEachUnlessPaysLife(ObjectFilter Filter, Quantity Life) : AlmanacEffect;

/// <summary>A defeated Siege (rule 310.11b): exile it, then its controller may cast it transformed without paying its mana cost.</summary>
public sealed record DefeatSiege : AlmanacEffect;

/// <summary>"Target spell can't be countered."</summary>
public sealed record MakeUncounterable(Subject What) : AlmanacEffect;

/// <summary>"Choose a land of each basic land type, then destroy those lands": one land may be chosen for more than one type.</summary>
public sealed record DestroyLandOfEachBasicType : AlmanacEffect;
