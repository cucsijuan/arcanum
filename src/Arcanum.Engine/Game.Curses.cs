// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

/// <summary>
/// Auras that enchant players (as they enter without being cast, and as they last existed), "creatures you control enter as a copy of this
/// creature", costs that pay an exiled card's own mana cost, and the effects in <see cref="CursesEffect"/>.
/// </summary>
public sealed partial class Game
{
    /// <summary>The player an Aura enchants, or enchanted when it left the battlefield (rule 608.2h).</summary>
    private static PlayerId? EnchantedPlayerOf(Card aura) =>
        aura.Zone == Zone.Battlefield ? aura.AttachedPlayer : aura.LastKnownInfo?.AttachedPlayer;

    /// <summary>The players an Aura with "enchant player" (or "enchant opponent") entering under <paramref name="controller"/> may enchant (rule 303.4f).</summary>
    private List<PlayerId> PlayersAuraMayEnchant(Card aura, CardDefinition definition, PlayerId controller) =>
        definition.EnchantTarget is not { Kind: TargetKind.Player } enchant ? new()
            : State.ApnapOrder().Where(p => !State.GetPlayer(p).HasLost && !State.GetPlayer(p).Protected && !PlayerProtectedFromSource(p, aura)
                && !PlayerProtectedFrom(p, controller)
                && (enchant.Controller != ControllerFilter.Opponent || State.OpponentsOf(controller).Contains(p))).ToList();

    private async Task<PlayerId> ChooseAuraPlayerAsync(Card aura, TargetSpec enchant, List<PlayerId> players, PlayerId controller)
    {
        var request = new TargetRequest(aura.Id, $"Choose what {aura.Name} enchants as it enters", new[] { enchant with { Optional = false, Text = $"what {aura.Name} enchants" } },
            new[] { (IReadOnlyList<Target>)players.Select(Target.Of).ToList() }, CanCancel: false);
        var pick = await ControllerOf(controller).ChooseTargetsAsync(ViewFor(controller), request);
        Require(pick is { Count: 1 } && pick[0].Player is { } p && players.Contains(p), "Choose one of the players it can enchant.");
        return pick![0].Player!.Value;
    }

    // ------------------------------------------------------------------ "creatures you control enter as a copy of this creature"

    /// <summary>The permanents of the player with "creatures you control enter as a copy of this creature", but those entering at the same time.</summary>
    private List<Card> MoldsForCreatures(Card entering, PlayerId controller) =>
        State.PermanentsControlledBy(controller).Where(c => c.Id != entering.Id && c.HasTextAbilities && c.Definition.YourCreaturesEnterAsCopies
                                                            && !(_enteringTogether?.Contains(c.Id) ?? false))
            // "Nontoken creatures you control enter as a copy of enchanted creature."
            .Concat(entering.PrintedDefinition.IsToken ? Array.Empty<Card>()
                : State.PermanentsControlledBy(controller).Where(c => c.Id != entering.Id && c.HasTextAbilities && c.Definition.NontokenCreaturesEnterAsEnchanted
                      && !(_enteringTogether?.Contains(c.Id) ?? false) && c.AttachedTo is not null)
                    .Select(c => State.GetCard(c.AttachedTo!.Value)).Where(c => c.Zone == Zone.Battlefield && c.IsCreature)).Distinct().ToList();

    /// <summary>The mold's copiable values (rule 707.2) for that card or token.</summary>
    private static CardDefinition CastFromMold(Card entering, Card mold) =>
        mold.Definition with { IsToken = entering.PrintedDefinition.IsToken, Foil = entering.PrintedDefinition.Foil };

    /// <summary>
    /// The copy a creature about to enter enters as, or null. <paramref name="entering"/> is what it would enter as, any copy it chose to be
    /// included: a copy effect applies before its other "as this enters" and "enters with" abilities, which it then no longer has (rule 616.1).
    /// With several such permanents the player chooses one.
    /// </summary>
    private async Task<CardDefinition?> EnterAsYourMoldAsync(Card card, CardDefinition entering, PlayerId controller, bool faceDown)
    {
        // "The next time one or more creatures or planeswalkers enter this turn, they enter as copies of the chosen creature": every one applies; its
        // controller chooses the order, so the last applied is what it enters as (rule 616.1).
        var nextCopies = card.Bestowed || _enteringImpended == card.Id || faceDown ? new() : NextCopiesFor(entering).ToList();
        if (nextCopies.Count > 0)
        {
            var options = nextCopies.Select(n => CopiedByNext(card, n)).Concat(entering.IsCreature() ? MoldsForCreatures(card, controller).Select(m => CastFromMold(card, m)) : Array.Empty<CardDefinition>()).ToList();
            int last = options.Count == 1 ? 0 : await ControllerOf(controller).ChooseOptionAsync(ViewFor(controller), new OptionRequest(
                $"{card.Name}: several effects make it enter as a copy. Which one applies last?", card.Id, options.Select(o => o.Name).ToList(), OptionKind.Other));
            Require(last >= 0 && last < options.Count, "Choose one of them.");
            UseNextCopies(nextCopies);
            return options[last];
        }
        if (!faceDown && (!entering.IsCreature() || card.Bestowed || _enteringImpended == card.Id)) return null;
        var molds = MoldsForCreatures(card, controller);
        if (molds.Count == 0) return null;
        var chosen = molds[0];
        if (molds.Select(m => (m.Definition.Name, m.Definition.Power, m.Definition.Toughness, m.Definition.Types)).Distinct().Count() > 1)
        {
            var pick = await ControllerOf(controller).ChooseCardsAsync(ViewFor(controller), new CardChoiceRequest($"{card.Name}: choose what it enters as a copy of", card.Id,
                molds.Select(m => ViewBuilder.Card(State, m.Id, controller)).ToList(), 1, 1, CardChoicePurpose.Keep));
            Require(pick.Count == 1 && molds.Any(m => m.Id == pick[0]), "Choose one of them.");
            chosen = State.GetCard(pick[0]);
        }
        return CastFromMold(card, chosen);
    }

    // ------------------------------------------------------------------ costs

    /// <summary>The cards an ability may exile from the graveyard to pay their own mana cost; one without a mana cost can't be paid for (rule 118.6).</summary>
    private List<Card> CardsPayableForTheirCost(Card source, ActivatedAbility ability, PlayerId player) =>
        ExilableFromGraveyard(State.GetPlayer(player), ability.Cost.Extra!, source.Id).Select(State.GetCard).Where(c => !c.Definition.NoManaCost && !c.Is(CardType.Land)).ToList();

    /// <summary>The ability with that card as the one exiled: its mana cost is the mana to pay.</summary>
    private static ActivatedAbility PayingFor(ActivatedAbility ability, Card card) => ability with
    {
        Cost = ability.Cost with
        {
            PaysExiledCardsManaCost = false,
            Mana = card.Definition.ManaCost,
            Extra = ability.Cost.Extra! with { ExileFromGraveyardFilter = new ObjectFilter(Controller: ControllerFilter.Any) { OnlyCard = card.Id, OnlyCardVersion = card.Version } },
        },
    };

    // ------------------------------------------------------------------ effects

    /// <summary>The token with "the number of counters on [the permanent that creates it]" fixed to that permanent (rule 201.5a).</summary>
    private static CardDefinition NamingCreator(CardDefinition token, EffectContext ctx)
    {
        Quantity? Bind(Quantity? q) => q is { Kind: QuantityKind.CountersOnCreator, BoundTo: null } ? q with { BoundTo = (ctx.Source.Id, ctx.SourceVersion ?? ctx.Source.Version) } : q;
        return token.PowerFrom is { Kind: QuantityKind.CountersOnCreator } || token.ToughnessFrom is { Kind: QuantityKind.CountersOnCreator }
            ? token with { PowerFrom = Bind(token.PowerFrom), ToughnessFrom = Bind(token.ToughnessFrom) } : token;
    }

    private async Task ApplyCursesAsync(CursesEffect effect, EffectContext ctx)
    {
        switch (effect)
        {
            case ShuffleSelfRevealNamed named:
            {
                if (!SourceOnBattlefield(ctx)) break; // it can't be shuffled in, so nothing is revealed
                var card = ctx.Source;
                var owner = State.GetPlayer(card.Owner);
                bool token = card.PrintedDefinition.IsToken;
                await MoveCardAsync(card.Id, Zone.Library);
                if (!token && card.Zone != Zone.Library) break; // it went elsewhere instead
                Shuffle(owner);
                var revealed = new List<CardId>();
                CardId? found = null;
                foreach (var id in owner.Library.ToList())
                {
                    revealed.Add(id);
                    if (!string.Equals(State.GetCard(id).Name, named.Name, StringComparison.OrdinalIgnoreCase)) continue;
                    found = id;
                    break;
                }
                if (revealed.Count == 0) break;
                RevealToAll(revealed);
                Emit(new CardsRevealed(owner.Id, revealed.ToList()));
                BeginSimultaneous();
                if (found is { } hit)
                {
                    await MoveCardAsync(hit, Zone.Battlefield, controller: owner.Id);
                    ctx.Results.Found.Add(hit);
                }
                foreach (var id in revealed.Where(id => id != found)) await MoveCardAsync(id, Zone.Graveyard);
                EndSimultaneous();
                break;
            }
            case GainActivatedAbilitiesOf gains:
            {
                if (!SourceOnBattlefield(ctx)) break;
                foreach (var card in CardsFor(gains.Of, ctx).Take(1).ToList())
                {
                    var abilities = card.Definition.Abilities.OfType<ActivatedAbility>().Where(a => !a.Cost.FromGraveyard && !a.Cost.FromHand).ToList();
                    State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(ctx.Source.Id, ctx.Source.Version, 0, 0, Array.Empty<Keyword>())
                        { Abilities = abilities, GrantsManaOptions = card.PrintedManaOptions().ToList(), Timestamp = NewTimestamp() });
                }
                break;
            }
            case MayCastThisTurnWhenYouDo may:
                foreach (var card in CardsFor(may.What, ctx).Where(c => c.Zone == Zone.Graveyard).ToList())
                {
                    State.PlayableFromGraveyard.Add(new PlayableFromExile(card.Id, card.Version, ctx.Controller, State.TurnNumber));
                    // "It" as a spell is the next version of that card (rule 400.7 keeps track of it onto the stack).
                    State.WhenNextCast.Add((new DelayedTrigger(ctx.Source.Id, may.WhenCast, ctx.Controller, 0) { SourceVersion = ctx.SourceVersion ?? ctx.Source.Version },
                        new ObjectFilter(Controller: ControllerFilter.Any) { OnlyCard = card.Id, OnlyCardVersion = card.Version + 1 }, State.TurnNumber));
                }
                break;
            case DamagePlayerOrTheirPlaneswalker hit:
                foreach (var player in PlayersFor(hit.Who, ctx).ToList())
                {
                    int amount = Eval(hit.Amount, ctx);
                    if (amount <= 0) continue;
                    var walkers = State.PermanentsControlledBy(player).Where(c => c.Is(CardType.Planeswalker)).ToList();
                    int pick = 0;
                    if (walkers.Count > 0)
                    {
                        var labels = walkers.Select(w => w.Name).Prepend(State.GetPlayer(player).Name).ToList();
                        pick = await ControllerOf(ctx.Controller).ChooseOptionAsync(ViewFor(ctx.Controller), new OptionRequest($"{ctx.Source.Name}: choose what it deals {amount} damage to", ctx.Source.Id, labels, OptionKind.Other));
                        Require(pick >= 0 && pick < labels.Count, "Choose the player or one of the planeswalkers.");
                    }
                    await DealDamageEventAsync(new[] { new DamagePart(ctx.Source, pick == 0 ? null : walkers[pick - 1], pick == 0 ? player : null, amount, false) { Report = ctx.Results } });
                }
                break;
            case WardYourSpellsAndCreaturesFromSpells ward:
                State.WardedFromSpells.RemoveAll(w => w.Turn != State.TurnNumber);
                State.WardedFromSpells.Add((ctx.Controller, State.TurnNumber, ward.Spells));
                break;
            case YouGainProtectionFromChosenColor:
                if (ctx.Source.ChosenColor is { } color)
                {
                    var you = State.GetPlayer(ctx.Controller);
                    you.ProtectedFromColorsThisTurn = (State.TurnNumber, you.ProtectedFromColorsThisTurn.Turn == State.TurnNumber
                        ? you.ProtectedFromColorsThisTurn.Colors.Union(new[] { color }).ToList() : new List<string> { color });
                }
                break;
            default:
                throw new InvalidOperationException($"Unknown effect {effect.GetType().Name}.");
        }
    }

    /// <summary>Destroys the permanents at the same time (regeneration, indestructible and other replacements apply to each).</summary>
    private async Task DestroyTogetherAsync(IReadOnlyList<Card> doomed, EffectContext ctx)
    {
        BeginSimultaneous();
        foreach (var card in doomed.Where(c => !c.Has(Keyword.Indestructible)))
        {
            if (await SurvivesDestructionAsync(card)) continue;
            bool creature = card.IsCreature;
            await MoveCardAsync(card.Id, Zone.Graveyard);
            ctx.Results.Destroyed++;
            if (card.Zone == Zone.Graveyard) ctx.Results.DestroyedCards.Add(card.Id);
            Emit(new PermanentDestroyed(card.Id, ctx.Controller));
            if (creature && card.Zone == Zone.Graveyard) Emit(new CreatureDied(card.Id));
        }
        EndSimultaneous();
    }
}
