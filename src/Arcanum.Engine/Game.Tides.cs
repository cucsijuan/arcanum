// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

/// <summary>Effects and rules first needed by a block of awakened lands and colorless creatures (see "Tides" in docs/card-scripts.md).</summary>
public sealed partial class Game
{
    /// <summary>"Instead exile that card and create a token": what a replacement does besides moving the card, as soon as the move is done.</summary>
    private async Task<bool> FinishReplacementsAsync()
    {
        if (!_pendingTriggers.Any(t => t.Ability.PartOfReplacement)) return false;
        var now = _pendingTriggers.Where(t => t.Ability.PartOfReplacement).ToList();
        _pendingTriggers.RemoveAll(t => t.Ability.PartOfReplacement);
        foreach (var part in now)
            await ApplyAllAsync(part.Ability.Effects, new EffectContext(part.Controller, State.GetCard(part.Source), Array.Empty<ChosenTarget>(), Array.Empty<bool>())
                { Ability = part.Ability, Trigger = part.Info });
        return true;
    }

    private Task ApplyTidesAsync(TidesEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case OwnerCantCastSameName named:
                foreach (var card in CardsFor(named.What, ctx).Where(c => !c.FaceDown).ToList())
                {
                    State.NamesForbiddenUntilYourNextTurn.Add((ctx.Controller, card.Owner, card.Name));
                    Emit(new ChoiceMade(ctx.Source.Id, card.Name));
                }
                break;
            case RevealYourHand:
                Emit(new CardsRevealed(ctx.Controller, State.GetPlayer(ctx.Controller).Hand.ToList()));
                break;
        }
        return Task.CompletedTask;
    }

    /// <summary>A card with this name in the player's exile, hand and graveyard, and on the battlefield (under any player's control).</summary>
    private bool OwnsNamedInEachZone(PlayerId player, string name) =>
        new[] { Zone.Exile, Zone.Hand, Zone.Graveyard, Zone.Battlefield }.All(zone =>
            State.Cards.Values.Any(c => c.Zone == zone && c.Owner == player && !c.FaceDown && !c.Definition.IsToken && c.Name == name));

    /// <summary>"As this enters, you may …. If you do, it enters with N +1/+1 counters on it."</summary>
    private async Task EnterMayPayAsync(Card card, PlayerId who, EntersMayPay offer)
    {
        if (!CanPayExtra(who, offer.Cost, card.Id)) return;
        if (!await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"{card.Name}: {offer.Question}", card.Id))) return;
        await PayEffectCostAsync(who, offer.Cost, card.Id);
        PutCounters(card, CounterKind.PlusOnePlusOne, offer.Counters, who);
    }

    /// <summary>"For each color of mana spent to cast it" (converge, sunburst): the suggested payment spends as many colors as it can.</summary>
    private static bool CountsColorsSpent(Card spell) =>
        spell.Zone is Zone.Stack or Zone.Hand or Zone.Exile or Zone.Graveyard or Zone.Library or Zone.Command
        && (spell.Definition.Sunburst > 0 || spell.Definition.ModularSunburst || spell.Definition.OracleText.Contains("color of mana spent", StringComparison.Ordinal)
            || spell.Definition.OracleText.Contains("colors of mana spent", StringComparison.Ordinal));

    /// <summary>The mana values X among the cards that may be discarded for this cost with which the ability has a legal target.</summary>
    private List<int> DiscardableManaValues(ActivatedAbility ability, PlayerId player, Card source)
    {
        int before = _announcedX;
        try
        {
            var values = new List<int>();
            foreach (int value in State.GetPlayer(player).Hand.Where(id => ability.Cost.Extra is not { } extra || DiscardableFor(extra, id, player, source.Id))
                         .Select(id => ManaValueOf(State.GetCard(id))).Distinct().OrderBy(v => v))
            {
                _announcedX = value;
                if (HasLegalTargets(ability, player, source.Id)) values.Add(value);
            }
            return values;
        }
        finally { _announcedX = before; }
    }

    private static ExtraCost DiscardingManaValue(ExtraCost extra, int value) =>
        extra with { DiscardFilter = (extra.DiscardFilter ?? ObjectFilter.Anything) with { MinManaValue = value, MaxManaValue = value } };
}
