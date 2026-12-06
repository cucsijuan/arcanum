// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Data.Career;

/// <summary>Buying on the online singles market (see <see cref="CareerMart"/>).</summary>
public static partial class CareerRules
{
    private static CareerResult Buy(CareerState state, BuyFromMart buy, CareerWorld world)
    {
        var market = world.Content.Mart;
        if (!CareerMart.Open(world, state.Day)) throw new CareerRuleException($"{market.Name} isn't open.");
        var card = CardKey.Parse(buy.Card);
        if (card.Surge || card.Etched) throw new CareerRuleException($"{card.Name} isn't listed on {market.Name} today.");
        if (world.Mart.Find(card.Set, card.Number) is not { } printing || !printing.Name.Equals(card.Name, StringComparison.OrdinalIgnoreCase)
            || CareerMart.Listing(state, world, printing, card.Foil, state.Day) is not { } listing)
            throw new CareerRuleException($"{card.Name} isn't listed on {market.Name} today.");
        if (buy.Seller < 0 || buy.Seller >= listing.Sellers.Count) throw new CareerRuleException("That seller isn't selling it today.");
        var seller = listing.Sellers[buy.Seller];
        if (CareerMart.CopiesLeft(state, listing, seller, state.Day) <= 0) throw new CareerRuleException($"{seller.Name} has sold every copy.");
        Pay(state, seller.Price);
        var bought = listing.Card;
        state.AddCard(bought, 1);
        string key = CareerMart.BoughtKey(state.Day, bought, seller.Index);
        state.MartBought[key] = state.MartBought.GetValueOrDefault(key) + 1;
        state.Note(buy.Utc, $"Bought {bought.Name}{(bought.Foil ? " (foil)" : "")} from {seller.Name} on {market.Name} for {Money(seller.Price)}.");
        return new CareerResult(new[] { ToPool(world, bought) }, -seller.Price);
    }
}
