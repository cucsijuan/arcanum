// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>"Each opponent who cast a spell this turn can't attack with creatures."</summary>
    public bool OpponentsWhoCastCantAttack { get; init; }

    /// <summary>"Each opponent who attacked with a creature this turn can't cast spells."</summary>
    public bool OpponentsWhoAttackedCantCast { get; init; }

    /// <summary>"As long as you have N or more life, damage that would reduce your life total to less than N reduces it to N instead" (0: no such rule).</summary>
    public int DamageCantReduceYourLifeBelow { get; init; }

    /// <summary>"You can't play lands."</summary>
    public bool YouCantPlayLands { get; init; }

    /// <summary>With protection an Aura gives: "This effect doesn't remove Auras" (any Aura already attached to the creature stays).</summary>
    public bool ProtectionDoesntRemoveAuras { get; init; }

    /// <summary>"If a source would deal damage to equipped creature, prevent X of that damage, where X is …"</summary>
    public Abilities.Quantity? PreventsFromEachSourceToEquipped { get; init; }

    /// <summary>"Any time you could mulligan and this card is in your hand, you may exile all the cards from your hand, then draw that many cards."</summary>
    public bool ExileHandInsteadOfMulligan { get; init; }

    /// <summary>"You have protection from the chosen card name."</summary>
    public bool YouHaveProtectionFromChosenName { get; init; }

    /// <summary>"If a nontoken creature would enter and it wasn't cast, exile it instead."</summary>
    public bool UncastNontokenCreaturesExiled { get; init; }

    /// <summary>"Noncreature spells with mana value 4 or greater can't be cast": the spells nobody can cast.</summary>
    public IReadOnlyList<Abilities.ObjectFilter>? SpellsThatCantBeCast { get; init; }

    /// <summary>Printed defense (battles): it enters with that many defense counters (rule 310.4b).</summary>
    public int? Defense { get; init; }

    /// <summary>
    /// On the back face of a card with disturb: "you may cast this card from your graveyard transformed for its disturb cost" (rule 702.146).
    /// It's cast with this face up.
    /// </summary>
    public Mana.ManaCost? Disturb { get; init; }

    /// <summary>"If this would be put into a graveyard from anywhere, exile it instead."</summary>
    public bool ThisExiledInsteadOfGraveyard { get; init; }

    /// <summary>"As long as this artifact is untapped, each spell that would cost less than three mana to cast costs three mana to cast" (0: no such rule).</summary>
    public int SpellsCostAtLeastWhileUntapped { get; init; }
}
