// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Players;

namespace Arcanum.Engine;

public sealed partial class Game
{
    /// <summary>
    /// What blocking costs for each blocking creature: "creatures can't block unless their controller pays {1} for each of
    /// those creatures" from every permanent whose condition holds ("as long as this creature is attacking"), added up;
    /// null when blocking is free.
    /// </summary>
    private Mana.ManaCost? BlockTax()
    {
        var total = Mana.ManaCost.Zero;
        foreach (var c in State.Battlefield.Select(State.GetCard))
            if (c.Definition.BlockTax is { } tax && c.HasTextAbilities && (c.Definition.BlockTaxIf is not { } cond || Holds(cond, c.Controller, c)))
                total = total.Plus(tax);
        return total.ManaValue > 0 ? total : null;
    }

    /// <summary>What it costs its controller for the creature to attack or to block: its own text and that of the Auras on it.</summary>
    private int AttackOrBlockCostOf(State.Card creature) =>
        (creature.HasTextAbilities ? creature.Definition.AttackOrBlockCost : 0)
        + State.Battlefield.Select(State.GetCard).Where(a => a.AttachedTo == creature.Id && a.HasTextAbilities).Sum(a => a.Definition.EnchantedAttackOrBlockCost);

    /// <summary>
    /// A block declaration with a block tax (rule 509.1c): a requirement that could only be obeyed by paying a cost is not
    /// required, and every block costs something, so no requirement has to be obeyed (blocking as a requirement says stays
    /// allowed). The request also tells the player what each blocking creature costs and how many they can pay for now.
    /// </summary>
    private BlockRequest WithBlockTax(BlockRequest request, Core.PlayerId defender)
    {
        // "This creature can't block unless you pay {2}": a cost of its own for each such creature.
        var own = request.Blockers.Select(State.GetCard).Where(c => AttackOrBlockCostOf(c) > 0).ToDictionary(c => c.Id, AttackOrBlockCostOf);
        if (own.Count > 0) request = request with { BlockerCosts = own, GenericBudget = GenericBudget(defender) };
        if (BlockTax() is not { } tax) return request;
        int affordable = 0;
        var cost = Mana.ManaCost.Zero;
        while (affordable < request.Blockers.Count && Payable(defender, cost.Plus(tax), null)) { cost = cost.Plus(tax); affordable++; }
        return request with
        {
            MustBeBlocked = Array.Empty<Core.CardId>(), MustBeBlockedBy = Array.Empty<BlockDemand>(), Lures = Array.Empty<Core.CardId>(), TaxPerBlocker = tax.ToString(), AffordableBlockers = affordable,
        };
    }

    /// <summary>
    /// Asks the defending player for blocks and has them pay the block tax for each blocking creature as the blockers are
    /// declared (rules 509.1d, 509.1h-i; mana abilities may be activated, 509.1f). A declaration whose costs aren't paid is
    /// made again; a player who keeps declaring blocks they don't pay for doesn't block.
    /// </summary>
    private async Task<IReadOnlyList<BlockDeclaration>> DeclarePaidBlocksAsync(Core.PlayerId defender, BlockRequest request)
    {
        for (int attempt = 0; ; attempt++)
        {
            // A copy point (see Copy) when blocking is free: with a block tax the attempts to pay would have to be resumed too.
            bool copyPoint = attempt == 0 && request.TaxPerBlocker is null && request.BlockerCosts.Count == 0;
            if (copyPoint) _waiting = ResumePoint.Blockers;
            IReadOnlyList<BlockDeclaration> declared;
            // The defending player still pays any cost to block (the attacking player may only choose the blocks).
            var declarer = BlockDeclarer(defender);
            try { declared = await ControllerOf(declarer).DeclareBlockersAsync(ViewFor(declarer), request); }
            finally { if (copyPoint) _waiting = ResumePoint.None; }
            Require(request.IsLegal(declared, out var reason), reason ?? "Illegal blocks.");
            // "The attacking player chooses how each creature blocks": the defending player is told what was chosen for their creatures.
            if (declarer != defender && (BlocksChosenFor(defender) is { } chosenBy ? State.GetCard(chosenBy.Source)
                    : State.Battlefield.Select(State.GetCard).FirstOrDefault(c => c.HasTextAbilities && c.Definition.AttackingPlayerChoosesBlocks)) is { } chooser)
                Emit(new Events.ChoiceMade(chooser.Id, declared.Count == 0
                    ? $"{State.GetPlayer(declarer).Name} chooses that no creature of {State.GetPlayer(defender).Name} blocks"
                    : $"{State.GetPlayer(declarer).Name} chooses the blocks: {string.Join(", ", declared.Select(b => $"{State.GetCard(b.Blocker).Name} blocks {State.GetCard(b.Attacker).Name}"))}") { Sentence = true });
            var blockers = declared.Select(b => b.Blocker).Distinct().ToList();
            var total = Mana.ManaCost.Zero;
            if (BlockTax() is { } tax) foreach (var _ in blockers) total = total.Plus(tax);
            total = total.PlusGeneric(blockers.Sum(b => request.BlockerCosts.GetValueOrDefault(b)));
            if (declared.Count == 0 || total.ManaValue == 0) return declared;
            if (Payable(defender, total, null) && await PayManaAsync(State.GetPlayer(defender), blockers[0], total, null)) return declared;
            if (attempt >= 4) return Array.Empty<BlockDeclaration>();
        }
    }
}
