// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Limited;

namespace Arcanum.Data.Career;

/// <summary>Ordering from the drop shop and opening what arrives (see <see cref="CareerDrops"/>).</summary>
public static partial class CareerRules
{
    private static CareerResult Buy(CareerState state, BuyDrop buy, CareerWorld world)
    {
        var shop = world.Content.Drops;
        if (CareerDrops.DropOn(world, buy.Day) is not { } drop) throw new CareerRuleException($"{shop.Name} has no drop on {buy.Day:yyyy-MM-dd}.");
        if (drop.Product(buy.Product) is not { } product) throw new CareerRuleException($"That isn't part of the drop of {buy.Day:yyyy-MM-dd}.");
        switch (CareerDrops.Status(world, buy.Day, product, buy.Utc))
        {
            case DropStatus.Upcoming: throw new CareerRuleException($"{product.Name} isn't on sale yet.");
            case DropStatus.Restocking: throw new CareerRuleException($"{product.Name} is sold out until the next opening.");
            case DropStatus.SoldOut: throw new CareerRuleException($"{product.Name} is sold out.");
        }
        if (CareerDrops.Ordered(state, buy.Day, product.Id) >= shop.Limit)
            throw new CareerRuleException($"You can order {shop.Limit} {product.Name}{(shop.Limit == 1 ? "" : "s")} at most.");
        Pay(state, product.Price);
        int id = state.DropOrders.Count + 1;
        state.DropOrders.Add(new DropOrder { Id = id, Day = buy.Day, Drop = drop.Id, Product = product.Id, Bought = DayOf(buy.Utc) });
        state.Note(buy.Utc, $"Ordered {product.Name} from {shop.Name} for {Money(product.Price)}: it arrives tomorrow.");
        return new CareerResult(Array.Empty<PoolCard>(), -product.Price);
    }

    private static CareerResult Open(CareerState state, OpenDrop open, CareerWorld world)
    {
        var order = state.DropOrders.FirstOrDefault(o => o.Id == open.Order) ?? throw new CareerRuleException("There is no such order.");
        if (order.Opened) throw new CareerRuleException("That order is already open.");
        if (order.Bought >= state.Day) throw new CareerRuleException("That order hasn't arrived yet.");
        var product = DropProductOf(world, order);
        var cards = product.Cards.ToList();
        if (product.Bonus.Count > 0)
        {
            var random = CareerRandom.For(state.Seed, "drop", order.Id);
            int roll = random.Next(product.Bonus.Sum(b => b.Weight));
            foreach (var (card, weight) in product.Bonus)
            {
                if (roll < weight)
                {
                    cards.Add(card);
                    break;
                }
                roll -= weight;
            }
        }
        order.Opened = true;
        foreach (var card in cards) state.AddCard(card, 1);
        return new CareerResult(cards.Select(c => ToPool(world, c)).ToList(), 0);
    }

    /// <summary>The product an order is for.</summary>
    public static DropProduct DropProductOf(CareerWorld world, DropOrder order) =>
        world.Drops.Product(order.Drop, order.Product) ?? throw new CareerRuleException($"The drop shop no longer knows '{order.Product}'.");
}
