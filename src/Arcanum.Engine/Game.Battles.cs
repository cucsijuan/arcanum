using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

/// <summary>Battles (rule 310) and cards cast transformed: a defeated Siege, disturb (rule 702.146).</summary>
public sealed partial class Game
{
    /// <summary>The card an effect is having its controller cast transformed now ("exile it, then you may cast it transformed").</summary>
    private CardId? _castTransformed;

    /// <summary>
    /// The card can be cast with its back face up: a modal double-faced card (rule 712.11b), one with disturb in its owner's graveyard,
    /// or one an effect says is cast transformed.
    /// </summary>
    private bool CastableBackFace(Card card) =>
        card.PrintedDefinition.IsModalDoubleFaced
        || card.PrintedDefinition.BackFace is { } back && (_castTransformed == card.Id || card.Zone == Zone.Graveyard && back.Disturb is not null);

    /// <summary>The players who can protect a battle: its controller's opponents for a Siege (rule 310.11a), else any player (310.8a).</summary>
    private List<PlayerId> PossibleProtectors(Card battle) =>
        battle.HasSubtype("Siege") ? State.OpponentsOf(battle.Controller).ToList() : State.LivingPlayers.Select(p => p.Id).ToList();

    private bool ValidProtector(Card battle) => battle.Protector is { } protector && PossibleProtectors(battle).Contains(protector);

    /// <summary>Its controller chooses the player who protects the battle, not one who does already. False when nobody can.</summary>
    private async Task<bool> ChooseProtectorAsync(Card battle)
    {
        var players = PossibleProtectors(battle);
        if (players.Count == 0) return false;
        int pick = players.Count == 1 ? 0 : await ControllerOf(battle.Controller).ChooseOptionAsync(ViewFor(battle.Controller), new OptionRequest(
            $"{battle.Name}: choose the player who protects it", battle.Id, players.Select(p => State.GetPlayer(p).Name).ToList(), OptionKind.Other));
        Require(pick >= 0 && pick < players.Count, "Choose one of the players.");
        battle.Protector = players[pick];
        Emit(new Events.ChoiceMade(battle.Id, State.GetPlayer(players[pick]).Name));
        return true;
    }

    /// <summary>A defeated Siege: exiled, then its controller may cast it transformed without paying its mana cost (rule 310.11b).</summary>
    private async Task DefeatSiegeAsync(EffectContext ctx)
    {
        var siege = ctx.Source;
        if (siege.Zone != Zone.Battlefield) return;
        await MoveCardAsync(siege.Id, Zone.Exile);
        if (siege.Zone != Zone.Exile || siege.CeasedToExist || siege.PrintedDefinition.BackFace is not { } back) return;
        var outer = _castTransformed;
        _castTransformed = siege.Id;
        try
        {
            siege.Transformed = true; // looked at with the face it would be cast with
            bool can = !HasNoWayToCast(siege, ctx.Controller);
            siege.Transformed = false;
            if (can && await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Cast {back.Name} without paying its mana cost?", siege.Id)))
                await CastNowWithoutPayingAsync(State.GetPlayer(ctx.Controller), siege.Id);
        }
        finally { _castTransformed = outer; }
    }

    private bool HasNoWayToCast(Card card, PlayerId caster)
    {
        bool added = _castFree.Add(card.Id);
        try { return card.Is(CardType.Land) || !CanBeCast(card, caster, flashExtra: false); }
        finally { if (added) _castFree.Remove(card.Id); }
    }
}
