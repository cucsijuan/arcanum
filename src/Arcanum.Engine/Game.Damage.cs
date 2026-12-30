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
/// Dealing damage (rule 120): one damage event can have several parts dealt at the same time (combat damage, "deals 1 damage
/// to each creature and each player", divided damage). Before it's dealt, every part goes through the replacement and prevention
/// effects that apply to it (rules 614, 615): the affected player (or the affected permanent's controller) chooses their order
/// (rule 616.1), each applies once to the event (rule 614.5), and damage redirected to another recipient meets that recipient's
/// effects too.
/// </summary>
public sealed partial class Game
{
    /// <summary>Damage a source would deal to one creature, planeswalker or player, as part of a damage event.</summary>
    private sealed record DamagePart(Card Source, Card? ToCard, PlayerId? ToPlayer, int Amount, bool Combat)
    {
        /// <summary>Replacement and prevention effects that already modified this damage (each applies once, rule 614.5).</summary>
        public IReadOnlySet<string> Applied { get; init; } = new HashSet<string>();

        /// <summary>
        /// The resolving effect's results this damage counts toward ("each creature dealt damage this way", "excess damage"),
        /// noted when it's actually dealt (inside "simultaneously" that's after the whole event is put together). Damage
        /// redirected elsewhere doesn't keep it.
        /// </summary>
        public EffectResults? Report { get; init; }

        /// <summary>Whether damage beyond lethal counts as excess damage for <see cref="Report"/>.</summary>
        public bool CountExcess { get; init; } = true;

        /// <summary>"This damage can't be prevented" (rule 615.12): prevention effects don't apply to it.</summary>
        public bool Unpreventable { get; init; }
    }

    /// <summary>One replacement or prevention effect that could modify a part of a damage event.</summary>
    private sealed record DamageModifier(string Key, string Id, string Label, Func<int, int> Apply)
    {
        /// <summary>
        /// A prevention effect that costs and causes nothing (it uses up no shield, removes no counter, and nothing happens
        /// because it prevented damage): its order among other plain ones changes neither the damage dealt nor the damage prevented.
        /// </summary>
        public bool PlainPrevention { get; init; }
    }

    /// <summary>Damage parts of the event being put together by a "simultaneously" effect.</summary>
    private List<DamagePart>? _damageBatch;

    /// <summary>Deals damage from one source to a creature, planeswalker or player (a damage event with one part).</summary>
    private Task DealDamageAsync(Card source, Card? toCard, PlayerId? toPlayer, int amount, bool combat = false) =>
        DealDamageEventAsync(new[] { new DamagePart(source, toCard, toPlayer, amount, combat) });

    /// <summary>
    /// Deals a damage event: all its parts at the same time, after replacement and prevention effects. With
    /// <paramref name="lifelink"/>, life gained through lifelink is added up there (combat damage) instead of gained at once.
    /// </summary>
    private async Task DealDamageEventAsync(IReadOnlyList<DamagePart> parts, Dictionary<PlayerId, int>? lifelink = null)
    {
        // Inside "simultaneously": the parts join the event being put together.
        if (_damageBatch is not null && lifelink is null)
        {
            _damageBatch.AddRange(parts);
            return;
        }
        _counterRemovedForDamage.Clear();
        State.PreventionShields.RemoveAll(s => s.UsedUp);
        var final = await ReplaceDamageAsync(parts.Where(p => p.Amount > 0 && StillDamageable(p)).ToList());
        bool many = final.Count > 1;
        if (many) BeginSimultaneous();
        // Life gained through lifelink is gained as the damage is dealt (rule 702.15b), after the replacement effects that
        // modify that life gain (rule 616.1), which may need choices.
        var gained = lifelink ?? new Dictionary<PlayerId, int>();
        _excessDealt.Clear();
        foreach (var part in final) ApplyDamage(part, gained);
        QueueExcess();
        // "Prevent that damage and each opponent mills that many cards": the mills the prevention asked for.
        foreach (var (miller, count) in _preventedDamageMills.ToList())
            await ApplyAsync(new Mill(new Quantity(count), Subject.EachOpponent), new EffectContext(miller.Controller, miller, Array.Empty<ChosenTarget>(), Array.Empty<bool>()));
        _preventedDamageMills.Clear();
        await ExileLibraryForDamageAsync();
        // "Instead that player mills that many cards": all of one player's at once.
        var milledInstead = _millsInsteadOfDamage.GroupBy(m => m.Player).Select(g => (Player: g.Key, Count: g.Sum(m => m.Count), g.First().By)).ToList();
        _millsInsteadOfDamage.Clear();
        foreach (var (miller, count, by) in milledInstead)
            await ApplyAsync(new Mill(new Quantity(count), Subject.TriggeredPlayer), new EffectContext(State.GetCard(by).Controller, State.GetCard(by), Array.Empty<ChosenTarget>(), Array.Empty<bool>())
                { Trigger = new TriggerInfo(Player: miller) });
        // "The source's controller draws cards equal to the damage prevented this way."
        foreach (var (drawer, count, swan) in _preventedDamageDraws.ToList())
            await ApplyAsync(new DrawCards(new Quantity(count), Subject.You), new EffectContext(drawer, State.GetCard(swan), Array.Empty<ChosenTarget>(), Array.Empty<bool>()));
        _preventedDamageDraws.Clear();
        var owed = _preventedDamageEffects.ToList();
        _preventedDamageEffects.Clear(); // their own damage is a new damage event
        foreach (var (shield, controller, effects, about, targets) in owed)
            // A target of the spell that is now a new object (it left the battlefield) or a player who left the game is no longer there.
            await ApplyAllAsync(effects, new EffectContext(controller, State.GetCard(shield), targets.ToArray(), targets.Select(t =>
                t.Target.Card is { } card ? State.GetCard(card) is var c && c.Version == t.Version && c.Zone == Zone.Battlefield
                : t.Target.Player is { } p && State.Players.Any(pl => pl.Id == p && !pl.HasLost)).ToArray()) { Trigger = about });
        // "Whenever [this] deals damage": once per damage event, with the total it dealt in it.
        foreach (var bySource in final.GroupBy(p => p.Source.Id))
        {
            var source = bySource.First().Source;
            foreach (var (delayed, _) in State.WhenDealsCombatDamageThisCombat.Where(w => w.Trigger.Ability.Trigger == TriggerEvent.DealsDamage && w.Combat == -State.TurnNumber
                         && w.Trigger.AboutCard == (source.Id, source.Version)).ToList()) // "whenever that creature deals damage this turn"
                _pendingTriggers.Add(new PendingTrigger(delayed.Source, delayed.Ability, delayed.Controller, new TriggerInfo(source.Id, source.Version, Amount: bySource.Sum(p => p.Amount)))
                    { SourceTransforms = delayed.SourceTransforms, SourceVersion = delayed.SourceVersion ?? -1 });
            Queue(source.Id, TriggerEvent.DealsDamage, source.Zone == Zone.Battlefield ? source.Controller : source.LastKnownInfo?.Controller ?? source.Controller,
                new TriggerInfo(source.Id, source.Version, Amount: bySource.Sum(p => p.Amount)));
            foreach (var aura in State.Battlefield.Select(State.GetCard).Where(c => c.AttachedTo == source.Id && c.HasSubtype("Aura")).ToList())
                Queue(aura.Id, TriggerEvent.EnchantedDealsDamage, aura.Controller, new TriggerInfo(source.Id, source.Version, Amount: bySource.Sum(p => p.Amount)));
            QueueYourSpellDealsDamage(source, bySource.Sum(p => p.Amount));
            // "Whenever this creature deals damage to one or more creatures": once for all of them.
            if (bySource.Any(p => p.ToCard is { IsCreature: true }))
                Queue(source.Id, TriggerEvent.DealsDamageToCreatures, source.Zone == Zone.Battlefield ? source.Controller : source.LastKnownInfo?.Controller ?? source.Controller,
                    new TriggerInfo(source.Id, source.Version, Amount: bySource.Where(p => p.ToCard is { IsCreature: true }).Sum(p => p.Amount)));
        }
        if (lifelink is null)
            foreach (var (player, amount) in gained)
                // Lifelink of the resolving spell itself: life gained by the lifelink of another source isn't caused by the spell.
                await GainLifeAsync(player, amount, final.Select(p => p.Source).FirstOrDefault(s => s.Id == _resolvingSpell?.Card && s.Controller == player
                    && (s.Has(Keyword.Lifelink) || SpellHasGrantedLifelink(s))));
        if (many) EndSimultaneous();
    }

    /// <summary>A creature, planeswalker or battle still on the battlefield, or a player still in the game.</summary>
    private bool StillDamageable(DamagePart part) => part.ToCard is { } card
        ? card.Zone == Zone.Battlefield && (card.IsCreature || card.Is(CardType.Planeswalker) || card.Is(CardType.Battle))
        : part.ToPlayer is { } player && !State.GetPlayer(player).HasLost;

    /// <summary>Applies replacement and prevention effects to every part of a damage event; returns the damage actually dealt.</summary>
    private async Task<List<DamagePart>> ReplaceDamageAsync(List<DamagePart> parts)
    {
        var dealt = new List<DamagePart>();
        while (parts.Count > 0)
        {
            var allocations = await AllocateRedirectionsAsync(parts);
            var redirected = new List<DamagePart>();
            for (int i = 0; i < parts.Count; i++)
            {
                var (left, moved) = await ModifyDamagePartAsync(parts[i], allocations.GetValueOrDefault(i));
                if (left is { Amount: > 0 }) dealt.Add(left);
                redirected.AddRange(moved.Where(m => m.Amount > 0 && StillDamageable(m)));
            }
            parts = redirected;
        }
        return dealt;
    }

    /// <summary>
    /// "The next N damage that a source of your choice would deal to you and/or permanents you control": when one damage event
    /// would have more of it than a shield has left, the shield's controller chooses which of it is redirected. Returns, per
    /// part, how much each shield may take from it.
    /// </summary>
    private async Task<Dictionary<int, Dictionary<int, int>>> AllocateRedirectionsAsync(List<DamagePart> parts)
    {
        var result = new Dictionary<int, Dictionary<int, int>>();
        foreach (var shield in State.RedirectShields.Where(s => s.Turn == State.TurnNumber && s.Remaining > 0).ToList())
        {
            if (!RedirectTargetValid(shield)) continue;
            var eligible = Enumerable.Range(0, parts.Count).Where(i => RedirectApplies(shield, parts[i])).ToList();
            if (eligible.Count == 0) continue;
            int total = eligible.Sum(i => parts[i].Amount);
            if (total <= shield.Remaining || eligible.Count == 1)
            {
                foreach (var i in eligible) Allocate(i, shield.Remaining);
                continue;
            }
            // More of it than the shield takes: its controller chooses which damage is redirected.
            int need = shield.Remaining;
            for (int n = 0; n < eligible.Count; n++)
            {
                var part = parts[eligible[n]];
                int later = eligible.Skip(n + 1).Sum(i => parts[i].Amount);
                int min = Math.Max(0, need - later), max = Math.Min(part.Amount, need);
                int take = min;
                if (max > min)
                {
                    take = await ControllerOf(shield.Controller).ChooseNumberAsync(ViewFor(shield.Controller), new NumberRequest(
                        $"{State.GetCard(shield.Card).Name}: how much of {part.Source.Name}'s damage to {RecipientName(part)} is redirected? ({need} left)", shield.Card, min, max));
                    Require(take >= min && take <= max, $"Choose from {min} to {max}.");
                }
                Allocate(eligible[n], take);
                need -= take;
            }

            void Allocate(int part, int amount)
            {
                if (amount <= 0) return;
                if (!result.TryGetValue(part, out var byShield)) result[part] = byShield = new();
                byShield[shield.Id] = amount;
            }
        }
        return result;
    }

    private string RecipientName(DamagePart part) => part.ToCard is { } card ? card.Name : State.GetPlayer(part.ToPlayer!.Value).Name;

    /// <summary>Whether a redirection shield applies to this damage: from its source, to its controller or a permanent they control.</summary>
    private bool RedirectApplies(RedirectShield shield, DamagePart part) =>
        part.Amount > 0 && !part.Applied.Contains($"redirect:{shield.Id}") && (shield.Protects is { } only
            ? part.ToCard is { } protectedCard && protectedCard.Id == only.Card && protectedCard.Version == only.Version
            : IsSameSource(part.Source, shield.Source, shield.SourceVersion)
        && (part.ToPlayer == shield.Controller || part.ToCard?.Controller == shield.Controller));

    /// <summary>The chosen source object: the same object, or the permanent it was if it has just left the battlefield (last known information).</summary>
    private static bool IsSameSource(Card source, CardId id, int version) =>
        source.Id == id && (source.Version == version || (source.Zone != Zone.Battlefield && source.LastKnownOf(version) is not null));

    /// <summary>Damage can be redirected only to a player still in the game or a creature or planeswalker still on the battlefield.</summary>
    private bool RedirectTargetValid(RedirectShield shield) => shield.To.Target switch
    {
        { Player: { } player } => !State.GetPlayer(player).HasLost,
        { Card: { } card } => State.GetCard(card) is { Zone: Zone.Battlefield } c && c.Version == shield.To.Version && (c.IsCreature || c.Is(CardType.Planeswalker) || c.Is(CardType.Battle)),
        _ => false,
    };

    /// <summary>
    /// Applies the replacement and prevention effects to one part of a damage event, in the order the affected player chooses
    /// (rule 616.1). Returns what is left to deal to the original recipient and the damage redirected elsewhere.
    /// </summary>
    private async Task<(DamagePart? Left, List<DamagePart> Redirected)> ModifyDamagePartAsync(DamagePart part, Dictionary<int, int>? redirectAllowance)
    {
        var redirected = new List<DamagePart>();
        int amount = part.Amount;
        if (amount <= 0) return (null, redirected);
        var applied = new HashSet<string>(part.Applied);
        var chooser = part.ToPlayer ?? part.ToCard!.Controller;
        int prevented = 0;
        var modifiers = DamageModifiers(part, redirectAllowance, redirected, applied, n => prevented += n);
        while (amount > 0 && modifiers.Count > 0)
        {
            var kinds = modifiers.Select(m => m.Key).Distinct().ToList();
            DamageModifier next;
            // The order is the affected player's choice unless it can't change anything: one kind of effect, or only
            // preventions that cost and cause nothing (the same damage is prevented and dealt whichever comes first).
            if (kinds.Count > 1 && !modifiers.All(m => m.PlainPrevention))
            {
                int pick = await ControllerOf(chooser).ChooseOptionAsync(ViewFor(chooser), new OptionRequest(
                    $"{part.Source.Name} would deal {amount} damage to {RecipientName(part)}: which effect applies next?", part.Source.Id,
                    kinds.Select(k => modifiers.First(m => m.Key == k).Label).ToList(), OptionKind.Other));
                Require(pick >= 0 && pick < kinds.Count, "Choose one of the effects.");
                next = modifiers.First(m => m.Key == kinds[pick]);
            }
            else next = modifiers.FirstOrDefault(m => m.Key == "preventAll") ?? modifiers[0];
            modifiers.Remove(next);
            applied.Add(next.Id);
            amount = next.Apply(amount);
        }
        // "Whenever damage that would be dealt to you is prevented, …" (amount: the damage prevented).
        if (prevented > 0 && part.ToPlayer is { } spared)
            foreach (var card in State.PermanentsControlledBy(spared).ToList())
                Queue(card.Id, TriggerEvent.DamageToYouPrevented, spared, new TriggerInfo(Player: spared, Amount: prevented));
        return (amount > 0 ? part with { Amount = amount, Applied = applied } : null, redirected);
    }

    /// <summary>Mills owed by "prevent that damage and each opponent mills that many cards", done once the damage event is over.</summary>
    private readonly List<(Card Controller, int Count)> _preventedDamageMills = new();

    /// <summary>Mills owed by "instead that player mills that many cards", done once the damage event is over.</summary>
    private readonly List<(PlayerId Player, int Count, CardId By)> _millsInsteadOfDamage = new();

    /// <summary>The creatures that already lost a counter to "prevent that damage and remove a +1/+1 counter" in this damage event.</summary>
    private readonly HashSet<CardId> _counterRemovedForDamage = new();

    /// <summary>Draws owed by "prevent that damage; the source's controller draws cards equal to the damage prevented", done once the damage event is over.</summary>
    private readonly List<(PlayerId Drawer, int Count, CardId Shield)> _preventedDamageDraws = new();

    /// <summary>"If damage is prevented this way, [effects]" owed by prevention shields, done once the damage event is over.</summary>
    private readonly List<(CardId Shield, PlayerId Controller, IReadOnlyList<Effect> Effects, TriggerInfo About, IReadOnlyList<ChosenTarget> Targets)> _preventedDamageEffects = new();

    /// <summary>"Damage that would be dealt by this creature can't be prevented", as it is or last was on the battlefield.</summary>
    private static bool DealsUnpreventableDamage(Card source) => source.Definition.DamageBySelfCantBePrevented && (source.Zone != Zone.Battlefield || source.HasTextAbilities);

    /// <summary>The replacement and prevention effects that apply to this part of a damage event.</summary>
    private List<DamageModifier> DamageModifiers(DamagePart part, Dictionary<int, int>? redirectAllowance, List<DamagePart> redirected,
        HashSet<string> applied, Action<int> notePrevented)
    {
        var list = new List<DamageModifier>();
        void Add(DamageModifier m)
        {
            if (!part.Applied.Contains(m.Id)) list.Add(m);
        }
        var source = part.Source;
        bool preventable = State.DamageCantBePreventedTurn != State.TurnNumber && !part.Unpreventable // "damage can't be prevented (this turn)"
                           && !DealsUnpreventableDamage(source)
                           && !State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && (c.Definition.DamageCantBePrevented || (part.Combat && c.Definition.CombatDamageCantBePrevented)
                               || (part.Combat && source.IsCreature && source.Controller == c.Controller && (c.Definition.ExtraRules & ExtraRules.YourCreaturesCombatDamageUnpreventable) != 0)));
        if (preventable)
        {
            // "Prevent all damage" shields that are used up or make something happen are each a choice of their own. The
            // options are listed with the one that keeps the most first (a computer player takes the first): a shield of
            // the affected player that does something for them, then prevention that costs nothing, then the other shields.
            var costly = State.PreventionShields.Where(s => s.ActiveOn(State.TurnNumber) && !s.CountersInstead && (part.Combat || !s.CombatOnly)
                                                            && HasCostOrEffect(s, source) && ShieldPrevents(s, source, part.ToCard, part.ToPlayer)).ToList();
            var affected = part.ToPlayer ?? part.ToCard!.Controller;
            bool Rewarding(PreventionShield s) => s.Controller == affected && (s.WhenPrevented is not null || s.WhenCreatureDamagePrevented is not null);
            foreach (var shield in costly.Where(Rewarding)) Add(ShieldModifier(shield, source, notePrevented));
            if (PreventsAll(source, part.ToCard, part.ToPlayer, part.Combat) is { } reason)
                Add(new DamageModifier("preventAll", $"preventAll:{RecipientKey(part)}", $"Prevent all of it ({reason})", n =>
                {
                    notePrevented(n);
                    return 0;
                }) { PlainPrevention = true });
            foreach (var shield in costly.Where(s => !Rewarding(s))) Add(ShieldModifier(shield, source, notePrevented));
            // "If damage would be dealt to that creature this turn, prevent that damage and put that many +1/+1 counters on it."
            foreach (var shield in State.PreventionShields.Where(s => s.CountersInstead && s.ActiveOn(State.TurnNumber) && (part.Combat || !s.CombatOnly)))
                if (part.ToCard is { } counted && ShieldPrevents(shield, source, part.ToCard, part.ToPlayer))
                    Add(new DamageModifier("preventCounters", $"preventCounters:{shield.Id}", $"Prevent it and put that many +1/+1 counters on {counted.Name}", n =>
                    {
                        notePrevented(n);
                        if (counted.Zone == Zone.Battlefield) PutCounters(counted, CounterKind.PlusOnePlusOne, n, shield.Controller);
                        return 0;
                    }));
            // "If damage would be dealt to another creature you control, prevent that damage. Put a +1/+1 counter on that creature
            // for each 1 damage prevented this way."
            if (part.ToCard is { IsCreature: true } guarded && guarded.Zone == Zone.Battlefield)
                foreach (var keeper in State.PermanentsControlledBy(guarded.Controller).Where(c => c.Id != guarded.Id && c.HasTextAbilities && c.Definition.PreventsDamageToYourOtherCreaturesForCounters))
                    Add(new DamageModifier("preventCounters", $"preventCountersStatic:{keeper.Id}", $"Prevent it and put that many +1/+1 counters on {guarded.Name} ({keeper.Name})", n =>
                    {
                        notePrevented(n);
                        if (guarded.Zone == Zone.Battlefield) PutCounters(guarded, CounterKind.PlusOnePlusOne, n, keeper.Controller);
                        return 0;
                    }));
            // "If a source would deal damage to you, prevent that damage and put an incarnation counter on this enchantment."
            if (part.ToPlayer is { } shieldedYou)
                foreach (var cat in State.PermanentsControlledBy(shieldedYou).Where(c => c.HasTextAbilities && c.Definition.PreventDamageToYouAddCounter is not null).ToList())
                    Add(new DamageModifier("preventCounterOnSource", $"preventCounterOnSource:{cat.Id}", $"Prevent it and put a counter on {cat.Name}", n =>
                    {
                        notePrevented(n);
                        if (cat.Zone == Zone.Battlefield) PutCounters(cat, cat.Definition.PreventDamageToYouAddCounter!.Value, 1, cat.Controller);
                        return 0;
                    }));
            // "If equipped creature would be dealt damage, prevent that damage and put that many +1/+1 counters on it."
            if (part.ToCard is { IsCreature: true } equippedOne && equippedOne.Zone == Zone.Battlefield)
                foreach (var habit in State.Battlefield.Select(State.GetCard).Where(c => c.AttachedTo == equippedOne.Id && c.HasSubtype("Equipment") && c.HasTextAbilities && c.Definition.PreventsDamageToEquippedForCounters).ToList())
                    Add(new DamageModifier("preventCounters", $"preventCountersEquipped:{habit.Id}", $"Prevent it and put that many +1/+1 counters on {equippedOne.Name} ({habit.Name})", n =>
                    {
                        notePrevented(n);
                        if (equippedOne.Zone == Zone.Battlefield) PutCounters(equippedOne, CounterKind.PlusOnePlusOne, n, habit.Controller);
                        return 0;
                    }));
            // "If damage would be dealt to this creature, prevent that damage and put that many +1/+1 counters on it."
            if (part.ToCard is { IsCreature: true } selfCounted && selfCounted.Zone == Zone.Battlefield && selfCounted.HasTextAbilities
                && (selfCounted.Definition.PreventsDamageToSelfForCounters
                    || (selfCounted.Definition.PreventsDamageToSelfForCountersWhile is { } selfCountedWhile && Holds(selfCountedWhile, selfCounted.Controller, selfCounted))))
                Add(new DamageModifier("preventCounters", $"preventCountersSelf:{selfCounted.Id}", $"Prevent it and put that many +1/+1 counters on {selfCounted.Name}", n =>
                {
                    notePrevented(n);
                    if (selfCounted.Zone == Zone.Battlefield) PutCounters(selfCounted, CounterKind.PlusOnePlusOne, n, selfCounted.Controller);
                    return 0;
                }));
            // "If noncombat damage would be dealt to this creature, prevent that damage. Put a +1/+1 counter on this creature for each 1 damage prevented this way."
            if (!part.Combat && part.ToCard is { IsCreature: true, Zone: Zone.Battlefield, HasTextAbilities: true } fireproof && fireproof.Definition.Apex is { PreventsNoncombatDamageToSelfForCounters: true })
                Add(new DamageModifier("preventCounters", $"preventNoncombatCountersSelf:{fireproof.Id}", $"Prevent it and put that many +1/+1 counters on {fireproof.Name}", n =>
                {
                    notePrevented(n);
                    if (fireproof.Zone == Zone.Battlefield) PutCounters(fireproof, CounterKind.PlusOnePlusOne, n, fireproof.Controller);
                    return 0;
                }));
            // "If damage would be dealt to this creature while it has a +1/+1 counter on it, prevent that damage and remove that many +1/+1 counters
            // from it. When one or more counters are removed from this creature this way, …"
            if (part.ToCard is { Zone: Zone.Battlefield, HasTextAbilities: true } molten && molten.Definition.PreventsDamageToSelfRemovingCounters is { } whenRemoved
                && molten.CounterCount(CounterKind.PlusOnePlusOne) > 0)
                Add(new DamageModifier("preventRemoving", $"preventRemoving:{molten.Id}", $"Prevent it and remove that many +1/+1 counters from {molten.Name}", n =>
                {
                    int before = molten.CounterCount(CounterKind.PlusOnePlusOne);
                    if (molten.Zone != Zone.Battlefield || before == 0) return n;
                    notePrevented(n);
                    RemoveCountersFrom(molten, CounterKind.PlusOnePlusOne, n);
                    int removed = before - molten.CounterCount(CounterKind.PlusOnePlusOne);
                    if (removed > 0) AddPending(molten.Id, whenRemoved, molten.Controller, new TriggerInfo(molten.Id, molten.Version, molten.Controller, removed));
                    return 0;
                }));
            if (part.ToCard is { IsCreature: true } shrinking && shrinking.Zone == Zone.Battlefield && shrinking.HasTextAbilities
                && (shrinking.Definition.ExtraRules & ExtraRules.PreventsDamageToSelfForMinusCounters) != 0)
                Add(new DamageModifier("preventMinusCounters", $"preventMinusCountersSelf:{shrinking.Id}", $"Prevent it and put that many -1/-1 counters on {shrinking.Name}", n =>
                {
                    notePrevented(n);
                    if (shrinking.Zone == Zone.Battlefield) PutCounters(shrinking, CounterKind.MinusOneMinusOne, n, shrinking.Controller);
                    return 0;
                }));
            // "If a source you control would deal damage to an opponent, prevent that damage and each opponent mills that many cards."
            if (part.ToPlayer is { } milled && State.OpponentsOf(SourceController(source)).Contains(milled))
                foreach (var skinner in State.PermanentsControlledBy(SourceController(source)).Where(c => c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.YourDamageToOpponentsMillsInstead) != 0))
                    Add(new DamageModifier("preventMill", $"preventMill:{skinner.Id}", $"Prevent it; each opponent mills that many cards ({skinner.Name})", n =>
                    {
                        notePrevented(n);
                        _preventedDamageMills.Add((skinner, n));
                        return 0;
                    }));
            // "If a source would deal damage to this creature, prevent that damage. The source's controller draws cards equal to the damage prevented this way."
            if (part.ToCard is { } swan && swan.Zone == Zone.Battlefield && swan.HasTextAbilities && swan.Definition.PreventsDamageToSelfSourceControllerDraws)
                Add(new DamageModifier("preventDraw", $"preventDraw:{swan.Id}", $"Prevent it; {State.GetPlayer(SourceController(source)).Name} draws that many cards ({swan.Name})", n =>
                {
                    notePrevented(n);
                    if (n > 0) _preventedDamageDraws.Add((SourceController(source), n, swan.Id));
                    return 0;
                }));
            // "If a source an opponent controls would deal damage to you, prevent 1 of that damage."
            if (part.ToPlayer is { } player && State.OpponentsOf(player).Contains(SourceController(source)))
                foreach (var seraph in State.PermanentsControlledBy(player).Where(c => (c.Replaces & Replacements.PreventOneDamageFromOpponentsSources) != 0))
                    Add(new DamageModifier("prevent1", $"prevent1:{seraph.Id}", $"Prevent 1 of it ({seraph.Name})", n => { notePrevented(Math.Min(1, n)); return n - 1; }) { PlainPrevention = true });
            // "If a source would deal damage to you or a permanent you control, prevent half that damage, rounded up."
            foreach (var halver in State.PermanentsControlledBy(part.ToPlayer ?? part.ToCard!.Controller).Where(c => c.HasTextAbilities && c.Definition.PreventsHalfDamageToYou))
                Add(new DamageModifier("preventHalf", $"preventHalf:{halver.Id}", $"Prevent half of it, rounded up ({halver.Name})", n =>
                {
                    int prevented = (n + 1) / 2;
                    notePrevented(prevented);
                    return n - prevented;
                }) { PlainPrevention = true });
            // A shield counter (rule 122.1c): "If damage would be dealt to this permanent, prevent that damage and remove a shield counter from it."
            if (part.ToCard is { } shielded && shielded.CounterCount(CounterKind.Shield) > 0)
                Add(new DamageModifier("shield", $"shield:{shielded.Id}", $"Prevent it and remove a shield counter ({shielded.Name})", n =>
                {
                    if (shielded.CounterCount(CounterKind.Shield) <= 0) return n;
                    notePrevented(n);
                    RemoveCountersFrom(shielded, CounterKind.Shield, 1);
                    return 0;
                }));
            // "If damage would be dealt to this creature, prevent that damage and remove that many +1/+1 counters from it."
            if (part.ToCard is { } hydra && (hydra.Replaces & Replacements.PreventDamageRemoveCounters) != 0)
                Add(new DamageModifier("removeCounters", $"removeCounters:{hydra.Id}", $"Prevent it and remove that many +1/+1 counters ({hydra.Name})", n =>
                {
                    notePrevented(n);
                    RemoveCountersFrom(hydra, CounterKind.PlusOnePlusOne, n);
                    return 0;
                }));
        }
        // "If combat damage would be dealt to this creature, prevent that damage and exile that many cards from the top of your library": damage
        // that can't be prevented is dealt, and the cards are still exiled (rule 615.12).
        if (part is { Combat: true, ToCard: { Zone: Zone.Battlefield, HasTextAbilities: true } surgeon } && surgeon.Definition.CombatDamageToSelfExilesLibrary)
            Add(new DamageModifier("exileLibrary", $"exileLibrary:{surgeon.Id}", $"Prevent it and exile that many cards from the top of your library ({surgeon.Name})", n =>
            {
                if (n > 0) _damageExilesLibrary.Add((surgeon.Controller, n));
                if (!preventable) return n;
                notePrevented(n);
                return 0;
            }));
        // "If this creature would be dealt damage, prevent that damage and remove a +1/+1 counter from it": one counter however many sources
        // deal it damage at once; damage that can't be prevented is dealt, and the counter is still removed (rule 615.12).
        if (part.ToCard is { Zone: Zone.Battlefield, HasTextAbilities: true } horde && horde.Definition.PreventsDamageToSelfRemovingCounter)
            Add(new DamageModifier("removeOneCounter", $"removeOneCounter:{horde.Id}", $"Prevent it and remove a +1/+1 counter ({horde.Name})", n =>
            {
                if (_counterRemovedForDamage.Add(horde.Id)) RemoveCountersFrom(horde, CounterKind.PlusOnePlusOne, 1);
                if (!preventable) return n;
                notePrevented(n);
                return 0;
            }));
        // "… while it has a +1/+1 counter on it, prevent that damage and remove a +1/+1 counter": still so for the rest of the damage dealt to it at once.
        if (part.ToCard is { Zone: Zone.Battlefield, HasTextAbilities: true } sworn && sworn.Definition.PreventsDamageToSelfWhileCountered
            && (sworn.CounterCount(CounterKind.PlusOnePlusOne) > 0 || _counterRemovedForDamage.Contains(sworn.Id)))
            Add(new DamageModifier("removeOneCounter", $"removeOneCounter:{sworn.Id}", $"Prevent it and remove a +1/+1 counter ({sworn.Name})", n =>
            {
                if (_counterRemovedForDamage.Add(sworn.Id)) RemoveCountersFrom(sworn, CounterKind.PlusOnePlusOne, 1);
                if (!preventable) return n;
                notePrevented(n);
                return 0;
            }));
        // "… while it has a +1/+1 counter on it, prevent that damage and remove that many +1/+1 counters": still so for the rest of the damage dealt at once.
        if (part.ToCard is { Zone: Zone.Battlefield, HasTextAbilities: true } hollow && hollow.Definition.Precincts is { PreventsDamageRemovingThatManyCounters: true }
            && (hollow.CounterCount(CounterKind.PlusOnePlusOne) > 0 || _counterRemovedForDamage.Contains(hollow.Id)))
            Add(new DamageModifier("removeThatManyCounters", $"removeThatManyCounters:{hollow.Id}", $"Prevent it and remove that many +1/+1 counters ({hollow.Name})", n =>
            {
                _counterRemovedForDamage.Add(hollow.Id);
                if (Math.Min(n, hollow.CounterCount(CounterKind.PlusOnePlusOne)) is > 0 and var removed) RemoveCountersFrom(hollow, CounterKind.PlusOnePlusOne, removed);
                if (!preventable) return n;
                notePrevented(n);
                return 0;
            }));
        // "If a Zombie you control would deal combat damage to a player, instead that player mills that many cards" (not prevention).
        if (part is { Combat: true, ToPlayer: { } millingPlayer } && source.Zone == Zone.Battlefield)
            foreach (var alchemist in State.PermanentsControlledBy(source.Controller).Where(c => c.HasTextAbilities && c.Definition.CombatDamageToPlayersMillsInstead is { } mills
                         && Matches(mills, source, source.Controller, c, c.Controller)).ToList())
                Add(new DamageModifier("millInstead", $"millInstead:{alchemist.Id}", $"{State.GetPlayer(millingPlayer).Name} mills that many cards instead ({alchemist.Name})", n =>
                {
                    _millsInsteadOfDamage.Add((millingPlayer, n, alchemist.Id));
                    return 0;
                }));
        // "If this would deal combat damage to a player, instead put that many +1/+1 counters on it and that player mills that many cards."
        if (part is { Combat: true, ToPlayer: { } drained } && source is { Zone: Zone.Battlefield, HasTextAbilities: true } && source.Definition.Precincts is { CombatDamageToPlayersCountersAndMill: true })
            Add(new DamageModifier("countersAndMill", $"countersAndMill:{source.Id}", $"Put that many +1/+1 counters on {source.Name}; {State.GetPlayer(drained).Name} mills that many cards instead", n =>
            {
                PutCounters(source, CounterKind.PlusOnePlusOne, n, source.Controller);
                _millsInsteadOfDamage.Add((drained, n, source.Id));
                return 0;
            }));
        // "Is dealt to any target instead" (redirection, rule 614.9).
        foreach (var (shieldId, allowance) in redirectAllowance ?? new Dictionary<int, int>())
        {
            var shield = State.RedirectShields.First(s => s.Id == shieldId);
            var to = shield.To.Target;
            string toName = to.Card is { } tc ? State.GetCard(tc).Name : State.GetPlayer(to.Player!.Value).Name;
            Add(new DamageModifier($"redirect:{shield.Id}", $"redirect:{shield.Id}", $"Deal {Math.Min(allowance, shield.Remaining)} of it to {toName} instead ({State.GetCard(shield.Card).Name})", n =>
            {
                if (!RedirectTargetValid(shield)) return n;
                int moved = Math.Min(Math.Min(allowance, shield.Remaining), n);
                if (moved <= 0) return n;
                shield.Remaining -= moved;
                var newCard = to.Card is { } id ? State.GetCard(id) : null;
                redirected.Add(new DamagePart(part.Source, newCard, to.Player, moved, part.Combat) { Applied = new HashSet<string>(applied) { $"redirect:{shield.Id}" }, Unpreventable = part.Unpreventable });
                return n - moved;
            }));
        }
        // "All damage that would be dealt to it this turn is dealt to target creature instead."
        if (part.ToCard is { Zone: Zone.Battlefield } spared)
            foreach (var (_, _, toId, toVersion) in State.DamageMovedThisTurn.Where(r => r.From == spared.Id && r.FromVersion == spared.Version).Distinct().ToList())
                if (State.GetCard(toId) is { Zone: Zone.Battlefield, IsCreature: true } takes && takes.Version == toVersion && takes.Id != spared.Id)
                    Add(new DamageModifier($"moved:{toId}", $"moved:{spared.Id}:{toId}:{toVersion}", $"Deal it to {takes.Name} instead", n =>
                    {
                        if (takes.Zone != Zone.Battlefield || takes.Version != toVersion || !takes.IsCreature) return n;
                        redirected.Add(new DamagePart(part.Source, takes, null, n, part.Combat) { Applied = new HashSet<string>(applied) { $"moved:{spared.Id}:{toId}:{toVersion}" }, Unpreventable = part.Unpreventable });
                        return 0;
                    }));
        // "All damage that would be dealt to you and other permanents you control is dealt to this creature instead."
        var victim = part.ToPlayer ?? part.ToCard!.Controller;
        // "Until end of turn, all damage that would be dealt to you and creatures you control is dealt to the chosen creature instead."
        if (part.ToPlayer is not null || part.ToCard is { IsCreature: true })
            foreach (var (_, chosenId, chosenVersion, _) in State.RedirectToChosenThisTurn.Where(r => r.Controller == victim && r.Turn == State.TurnNumber).ToList())
                if (State.GetCard(chosenId) is { Zone: Zone.Battlefield } chosenOne && chosenOne.Version == chosenVersion && chosenOne.Id != part.ToCard?.Id)
                    Add(new DamageModifier($"chosenSponge:{chosenId}", $"chosenSponge:{chosenId}:{chosenVersion}", $"Deal it to {chosenOne.Name} instead", n =>
                    {
                        if (chosenOne.Zone != Zone.Battlefield || chosenOne.Version != chosenVersion) return n;
                        redirected.Add(new DamagePart(part.Source, chosenOne, null, n, part.Combat) { Applied = new HashSet<string>(applied) { $"chosenSponge:{chosenId}:{chosenVersion}" }, Unpreventable = part.Unpreventable });
                        return 0;
                    }));
        // "Until your next turn, all damage that would be dealt to creatures you control is dealt to that creature instead."
        if (part.ToCard is { IsCreature: true })
            foreach (var (_, chosenId, chosenVersion) in State.RedirectCreaturesUntilYourNextTurn.Where(r => r.Controller == victim).Distinct().ToList())
                if (State.GetCard(chosenId) is { Zone: Zone.Battlefield } shelter && shelter.Version == chosenVersion && shelter.Id != part.ToCard.Id && (shelter.IsCreature || shelter.Is(CardType.Planeswalker)))
                    Add(new DamageModifier($"creatureSponge:{chosenId}", $"creatureSponge:{chosenId}:{chosenVersion}", $"Deal it to {shelter.Name} instead", n =>
                    {
                        if (shelter.Zone != Zone.Battlefield || shelter.Version != chosenVersion) return n;
                        redirected.Add(new DamagePart(part.Source, shelter, null, n, part.Combat) { Applied = new HashSet<string>(applied) { $"creatureSponge:{chosenId}:{chosenVersion}" }, Unpreventable = part.Unpreventable });
                        return 0;
                    }));
        foreach (var sponge in State.PermanentsControlledBy(victim).Where(c => c.IsCreature && (c.Replaces & Replacements.RedirectYourDamageToSelf) != 0 && c.Id != part.ToCard?.Id))
            Add(new DamageModifier($"sponge:{sponge.Id}", $"sponge:{sponge.Id}", $"Deal it to {sponge.Name} instead", n =>
            {
                if (sponge.Zone != Zone.Battlefield || !sponge.IsCreature) return n;
                redirected.Add(new DamagePart(part.Source, sponge, null, n, part.Combat) { Applied = new HashSet<string>(applied) { $"sponge:{sponge.Id}" }, Unpreventable = part.Unpreventable });
                return 0;
            }));
        // An Aura you control: "All damage that would be dealt to you is dealt to enchanted creature instead."
        if (part.ToPlayer is { } auraVictim)
            foreach (var aura in State.PermanentsControlledBy(auraVictim).Where(c => c.HasTextAbilities && c.Definition.RedirectsYourDamageToEnchanted && c.AttachedTo is not null).ToList())
                if (State.GetCard(aura.AttachedTo!.Value) is { Zone: Zone.Battlefield, IsCreature: true } enchantedOne)
                    Add(new DamageModifier($"auraSponge:{aura.Id}", $"auraSponge:{aura.Id}", $"Deal it to {enchantedOne.Name} instead ({aura.Name})", n =>
                    {
                        if (enchantedOne.Zone != Zone.Battlefield || !enchantedOne.IsCreature || aura.AttachedTo != enchantedOne.Id) return n;
                        redirected.Add(new DamagePart(part.Source, enchantedOne, null, n, part.Combat) { Applied = new HashSet<string>(applied) { $"auraSponge:{aura.Id}" }, Unpreventable = part.Unpreventable });
                        return 0;
                    }));
        // "All damage that would be dealt this turn to you and permanents you control is dealt to the chosen permanent instead."
        foreach (var (owner, spongeId, spongeVersion, _) in State.DamageSpongesThisTurn.Where(s => s.Turn == State.TurnNumber && s.Controller == victim && s.Card != part.ToCard?.Id).ToList())
            Add(new DamageModifier($"chosenSponge:{spongeId}", $"chosenSponge:{spongeId}", $"Deal it to {State.GetCard(spongeId).Name} instead", n =>
            {
                if (State.GetCard(spongeId) is not { Zone: Zone.Battlefield } chosen || chosen.Version != spongeVersion) return n;
                redirected.Add(new DamagePart(part.Source, chosen, null, n, part.Combat) { Applied = new HashSet<string>(applied) { $"chosenSponge:{spongeId}" }, Unpreventable = part.Unpreventable });
                return 0;
            }));
        // "All damage that would be dealt to you is dealt to enchanted creature instead."
        if (part.ToPlayer is { } you)
            foreach (var aura in State.PermanentsControlledBy(you).Where(c => c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.RedirectYourDamageToEnchanted) != 0
                         && c.AttachedTo is { } host && State.GetCard(host) is { Zone: Zone.Battlefield, IsCreature: true }))
                Add(new DamageModifier($"pariah:{aura.Id}", $"pariah:{aura.Id}", $"Deal it to {State.GetCard(aura.AttachedTo!.Value).Name} instead", n =>
                {
                    if (aura.Zone != Zone.Battlefield || aura.AttachedTo is not { } hostId || State.GetCard(hostId) is not { Zone: Zone.Battlefield, IsCreature: true } host) return n;
                    redirected.Add(new DamagePart(part.Source, host, null, n, part.Combat) { Applied = new HashSet<string>(applied) { $"pariah:{aura.Id}" }, Unpreventable = part.Unpreventable });
                    return 0;
                }));
        // "If a source would deal damage to another Dinosaur you control, prevent all but 1 of that damage."
        if (preventable && part.ToCard is { Zone: Zone.Battlefield } guardedCard)
            foreach (var temple in State.PermanentsControlledBy(guardedCard.Controller).Where(c => c.Id != guardedCard.Id && c.HasTextAbilities
                         && c.Definition.PreventAllButOneToYourOthers is { } guarded && Matches(guarded, guardedCard, guardedCard.Controller, c, c.Controller)).ToList())
                Add(new DamageModifier($"allButOne:{temple.Id}", $"allButOne:{temple.Id}", $"Prevent all but 1 of it ({temple.Name})", n =>
                {
                    if (n <= 1) return n;
                    notePrevented(n - 1);
                    return 1;
                }) { PlainPrevention = true });
        // "If a source would deal damage to equipped creature, prevent X of that damage, where X is the number of creatures you control."
        if (preventable && part.ToCard is { Zone: Zone.Battlefield } wearer)
            foreach (var shield in State.Battlefield.Select(State.GetCard).Where(c => c.AttachedTo == wearer.Id && c.HasTextAbilities && c.Definition.PreventsFromEachSourceToEquipped is not null).ToList())
            {
                int less = Math.Max(0, Eval(shield.Definition.PreventsFromEachSourceToEquipped!, new EffectContext(shield.Controller, shield, Array.Empty<ChosenTarget>(), Array.Empty<bool>())));
                if (less > 0)
                    Add(new DamageModifier($"prevent{less}", $"preventEquipped:{shield.Id.Value}", $"Prevent {less} of it ({shield.Name})", n =>
                    {
                        notePrevented(Math.Min(less, n));
                        return Math.Max(0, n - less);
                    }) { PlainPrevention = true });
            }
        // "If a source would deal damage to you or a Hero you control, prevent all but 1 of that damage." (also an emblem's: "… to you or
        // a planeswalker you control …")
        if (preventable && (part.ToPlayer ?? (part.ToCard is { Zone: Zone.Battlefield } toCard ? toCard.Controller : null)) is { } shieldedPlayer)
            foreach (var shield in PermanentsAndEmblemsOf(shieldedPlayer).Where(c => (c.HasTextAbilities || c.Definition.IsEmblem) && c.Definition.PreventAllButOneToYouAnd is { } kept
                         && (part.ToPlayer is not null || Matches(kept with { Controller = ControllerFilter.Any }, part.ToCard!, part.ToCard!.Controller, c, c.Controller))).ToList())
                Add(new DamageModifier($"allButOneYou:{shield.Id}", $"allButOneYou:{shield.Id}", $"Prevent all but 1 of it ({shield.Name})", n =>
                {
                    if (n <= 1) return n;
                    notePrevented(n - 1);
                    return 1;
                }) { PlainPrevention = true });
        // "If a source you control would deal noncombat damage to a creature an opponent controls, put that many -1/-1 counters on that
        // creature instead." (A replacement, not prevention: it applies to damage that can't be prevented too.)
        if (!part.Combat && part.ToCard is { IsCreature: true, Zone: Zone.Battlefield } withered)
            foreach (var mage in State.PermanentsControlledBy(SourceController(source)).Where(c => c.HasTextAbilities && c.Definition.NoncombatDamageToOpponentsCreaturesAsMinusCounters
                         && State.OpponentsOf(c.Controller).Contains(withered.Controller)).ToList())
                Add(new DamageModifier("minusCountersInstead", $"minusCountersInstead:{mage.Id}", $"Put that many -1/-1 counters on {withered.Name} instead ({mage.Name})", n =>
                {
                    if (withered.Zone == Zone.Battlefield) PutCounters(withered, CounterKind.MinusOneMinusOne, n, mage.Controller);
                    return 0;
                }));
        // "Prevent N of that damage" to you, and "that much damage plus N" (each instance once, rule 614.5).
        foreach (var extra in DamageToYouReductionsFor(part, preventable, notePrevented).Concat(DamageBonusesFor(part))) Add(extra);
        // Replacement effects that double or triple it.
        foreach (var (id, label, factor) in DamageMultipliers(source, part.ToCard, part.ToPlayer, part.Combat))
            Add(new DamageModifier($"x{factor}", id, label, n => n * factor));
        // "If a red source you control would deal an amount of noncombat damage less than [this]'s power to an opponent, that source deals
        // damage equal to [its] power instead."
        if (!part.Combat && part.ToPlayer is { } hitPlayer && source.Colors.Contains("R"))
        {
            var sourceController = SourceController(source);
            if (State.OpponentsOf(sourceController).Contains(hitPlayer))
                foreach (var god in State.PermanentsControlledBy(sourceController).Where(c => c.HasTextAbilities && c.Definition.RedNoncombatDamageAtLeastPower).ToList())
                    Add(new DamageModifier("atLeastPower", $"atLeastPower:{god.Id}", $"Damage equal to {god.Name}'s power",
                        n => n > 0 && n < god.Power ? god.Power : n));
        }
        return list;
    }

    private static string RecipientKey(DamagePart part) => part.ToCard is { } c ? $"c{c.Id.Value}" : $"p{part.ToPlayer!.Value.Value}";

    /// <summary>The controller of a damage source (as it last existed on the battlefield if it just left).</summary>
    private PlayerId SourceController(Card source) =>
        source.Zone is not (Zone.Battlefield or Zone.Stack) && source.ZoneChangedTurn == State.TurnNumber && source.LastKnownInfo is { } lki ? lki.Controller : source.Controller;

    /// <summary>
    /// Whether preventing damage from <paramref name="source"/> with this shield costs or causes something: it is used up
    /// ("the next time"), or something happens because damage was prevented this way.
    /// </summary>
    private bool HasCostOrEffect(PreventionShield shield, Card source) =>
        shield.NextTimeOnly || shield.Remaining is not null || shield.WhenPrevented is not null || (shield.WhenCreatureDamagePrevented is not null && shield.SourceCard is not null && WasCreature(source));

    /// <summary>A "prevent all damage" shield that is used up or makes something happen, as a choice of its own (rule 616.1).</summary>
    private DamageModifier ShieldModifier(PreventionShield shield, Card source, Action<int> notePrevented)
    {
        string from = shield.SourceCard is { } id ? State.GetCard(id).Name : "a prevention effect";
        string label = shield.Remaining is { } left ? $"Prevent {left} of it ({from})"
            : shield.NextTimeOnly ? $"Prevent all of it ({from}, which is used up)" : $"Prevent all of it ({from})";
        return new DamageModifier($"preventShield:{shield.Id}", $"preventShield:{shield.Id}", label, n =>
        {
            if (!State.PreventionShields.Contains(shield)) return n; // used up by another part of this event
            // "Prevent the next N damage": it prevents up to what is left of it, then is used up (rule 615.7).
            if (shield.Remaining is { } remaining)
            {
                int prevented = Math.Min(n, remaining);
                shield.Remaining = remaining - prevented;
                if (shield.Remaining <= 0) State.PreventionShields.Remove(shield);
                notePrevented(prevented);
                if (prevented > 0 && shield is { WhenPreventedImmediately: true, WhenPrevented: { } owedEffect, SourceCard: { } owedCard })
                    _preventedDamageEffects.Add((owedCard, shield.Controller, owedEffect.Effects, new TriggerInfo(source.Id, source.Version, SourceController(source), prevented), shield.Targets));
                else if (prevented > 0 && shield.WhenPrevented is { } owedReflexive && shield.SourceCard is { } owedReflexiveCard)
                    AddPending(owedReflexiveCard, owedReflexive, shield.Controller, new TriggerInfo(source.Id, source.Version, SourceController(source), prevented));
                return n - prevented;
            }
            notePrevented(n);
            // "Whenever damage from a creature is prevented this way, …"
            if (shield.WhenCreatureDamagePrevented is { } whenPrevented && shield.SourceCard is { } shieldCard && WasCreature(source))
                AddPending(shieldCard, whenPrevented, shield.Controller, new TriggerInfo(source.Id, source.Version, shield.Controller));
            if (shield is { WhenPreventedImmediately: true, WhenPrevented: { } immediate, SourceCard: { } immediateCard })
                _preventedDamageEffects.Add((immediateCard, shield.Controller, immediate.Effects, new TriggerInfo(source.Id, source.Version, SourceController(source), n), shield.Targets));
            else if (shield.WhenPrevented is { } reflexive && shield.SourceCard is { } reflexiveCard)
                AddPending(reflexiveCard, reflexive, shield.Controller, new TriggerInfo(source.Id, source.Version, SourceController(source), n));
            if (shield.WholeEvent) shield.UsedUp = true;
            else if (shield.NextTimeOnly) State.PreventionShields.Remove(shield);
            return 0;
        });
    }

    /// <summary>
    /// A prevention effect that prevents all of this damage and costs and causes nothing, described for players; null if
    /// none applies (rule 615). Shields that are used up or make something happen are <see cref="ShieldModifier"/>s.
    /// </summary>
    private string? PreventsAll(Card source, Card? targetCard, PlayerId? targetPlayer, bool combat)
    {
        foreach (var shield in State.PreventionShields.Where(s => s.ActiveOn(State.TurnNumber) && !s.CountersInstead && (combat || !s.CombatOnly)))
            if (!HasCostOrEffect(shield, source) && ShieldPrevents(shield, source, targetCard, targetPlayer)) return "a prevention effect";
        if (State.DamagePreventions.Any(d => d.Card == source.Id && d.Version == source.Version)) return "its damage is prevented";
        if ((source.StaticDamagePrevention & StaticDamagePrevention.DealtBy) != 0) return "a static ability"; // "all damage that would be dealt by enchanted creature"
        if (targetPlayer is { } protectedPlayer && State.GetPlayer(protectedPlayer).Protected) return "protection"; // protection from everything
        if (targetPlayer is { } shieldedPlayer && PlayerProtectedFrom(shieldedPlayer, SourceController(source))) return "protection from opponents";
        if (targetPlayer is { } typeShielded && PlayerProtectedFromSource(typeShielded, source)) return "protection"; // 702.16e
        if (targetCard is not null && ProtectedFrom(targetCard, source)) return "protection"; // 702.16e
        if (targetCard is not null && (targetCard.StaticDamagePrevention & (combat ? StaticDamagePrevention.Combat : StaticDamagePrevention.Noncombat)) != 0)
            return "a static ability";
        if (SpellDamagePreventedBy(source, targetCard, targetPlayer) is { } slayer) return slayer.Name;
        if (combat)
        {
            if ((source.StaticDamagePrevention & StaticDamagePrevention.CombatDealtBy) != 0) return "a static ability";
            if ((source.Replaces & Replacements.PreventCombatDamageToAndBySelf) != 0) return source.Name;
            if (targetCard is { HasTextAbilities: true } shieldedOne && shieldedOne.Definition.PreventsCombatDamageToSelfFrom is { } fromThese
                && Matches(fromThese with { Controller = ControllerFilter.Any }, source, SourceController(source), shieldedOne, shieldedOne.Controller)) return shieldedOne.Name;
            if (targetCard is not null && ((targetCard.Replaces & Replacements.PreventCombatDamageToAndBySelf) != 0
                                           || State.CombatDamagePrevented.Contains((targetCard.Id, targetCard.Version)))) return targetCard.Name;
            // "Prevent all combat damage that would be dealt to attacking creatures you control."
            if (targetCard is { IsCreature: true } attacker && State.Combat?.FindAttack(attacker.Id) is not null
                && State.PermanentsControlledBy(attacker.Controller).FirstOrDefault(c => c.HasTextAbilities && c.Definition.PreventCombatDamageToYourAttackers) is { } gate)
                return gate.Name;
        }
        else if (targetCard is not null && targetCard.IsCreature
                 && State.PermanentsControlledBy(targetCard.Controller).FirstOrDefault(c => c.Id != targetCard.Id && (c.Replaces & Replacements.PreventNoncombatDamageToYourOtherCreatures) != 0) is { } guard)
            return guard.Name;
        // "Prevent all noncombat damage that would be dealt to you and other permanents you control."
        if (!combat && (targetCard?.Controller ?? targetPlayer) is { } guarded
            && State.PermanentsControlledBy(guarded).FirstOrDefault(c => c.Id != targetCard?.Id && c.HasTextAbilities && c.Definition.PreventsNoncombatDamageToYouAndOtherPermanents) is { } warden)
            return warden.Name;
        // "During your turn, prevent all damage that would be dealt to [this]."
        if (targetCard is not null && (targetCard.Replaces & Replacements.PreventDamageToSelfDuringYourTurn) != 0 && State.ActivePlayer == targetCard.Controller)
            return targetCard.Name;
        return null;
    }

    /// <summary>
    /// A "prevent all damage this turn" shield: each qualifier it has must hold (dealt by that creature, by a matching source,
    /// to that player or to creatures that player controls); a shield with none prevents all (combat) damage.
    /// </summary>
    private bool ShieldPrevents(PreventionShield shield, Card source, Card? targetCard, PlayerId? targetPlayer)
    {
        if (shield.DealtBy is { } by && !(by.Card == source.Id && by.Version == source.Version)) return false;
        if (shield.SourceOpponentsOf is { } opponentsOf && !State.OpponentsOf(opponentsOf).Contains(SourceController(source))) return false;
        if (shield.ToObject is { } to && !(targetCard is not null && targetCard.Id == to.Card && targetCard.Version == to.Version)) return false;
        if (shield.SourceFilter is { } f && !Matches(f with { Controller = ControllerFilter.Any }, source, source.Controller, null, shield.FilterController)) return false;
        if (shield.ExceptSource is { } spared && spared.Card == source.Id && spared.Version == source.Version) return false;
        if (shield.SourceControlledBy is { } onlyBy && SourceController(source) != onlyBy) return false;
        if (shield.SourceNotControlledBy is { } notBy && SourceController(source) == notBy) return false;
        if (shield.ToPlayersOnly && targetPlayer is null) return false;
        if (shield.ToMatching is { } struck && !(targetCard is { Zone: Zone.Battlefield } && Matches(struck, targetCard, targetCard.Controller, null, shield.FilterController))) return false;
        if (shield.ToPlayer is not null || shield.ToCreaturesOf is not null || shield.ToPlaneswalkersOf is not null || shield.ToPermanentsOf is not null)
        {
            if (shield.ToPermanentsOf is { } permanentsOf && targetCard is { Zone: Zone.Battlefield } && targetCard.Controller == permanentsOf) return true;
            bool toPlayer = shield.ToPlayer is { } shielded && targetPlayer == shielded;
            bool toCreature = shield.ToCreaturesOf is { } owner && targetCard is { IsCreature: true } && targetCard.Controller == owner;
            bool toPlaneswalker = shield.ToPlaneswalkersOf is { } pwOwner && targetCard is not null && targetCard.Is(CardType.Planeswalker) && targetCard.Controller == pwOwner;
            if (!toPlayer && !toCreature && !toPlaneswalker) return false;
        }
        return true;
    }

    /// <summary>Effects that double or triple damage (one entry per instance): an id, a label and the factor (rule 614).</summary>
    private List<(string Id, string Label, int Factor)> DamageMultipliers(Card source, Card? targetCard, PlayerId? targetPlayer, bool combat = false)
    {
        var result = new List<(string, string, int)>();
        var victim = targetPlayer ?? targetCard!.Controller;
        // A source that just left the battlefield (sacrificed to pay for its ability) is used as it last existed there.
        var lki = source.Zone is not (Zone.Battlefield or Zone.Stack) && source.ZoneChangedTurn == State.TurnNumber ? source.LastKnownInfo : null;
        var controller = lki?.Controller ?? source.Controller;
        bool creature = lki is not null ? (lki.Types & CardType.Creature) != 0 : source.IsCreature && source.Zone == Zone.Battlefield;
        if (victim != controller)
            foreach (var c in State.PermanentsControlledBy(controller).Where(c => (c.Replaces & Replacements.DoubleDamageToOpponents) != 0))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        if (creature)
            foreach (var c in State.PermanentsControlledBy(controller).Where(c => (c.Replaces & Replacements.DoubleCreatureDamage) != 0))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        if (victim != controller)
        {
            int i = 0;
            foreach (var _ in State.DamageTripled.Where(t => t.Player == controller && t.Turn == State.TurnNumber))
                result.Add(($"triple:{controller.Value}:{i++}", "Triple it", 3));
        }
        {
            int i = 0;
            foreach (var _ in State.DamageDoubled.Where(t => t.Player == controller && t.Turn == State.TurnNumber))
                result.Add(($"doubleTurn:{controller.Value}:{i++}", "Double it", 2));
        }
        // "If a source you control would deal damage to a permanent or player, it deals triple that damage … instead."
        foreach (var c in State.PermanentsControlledBy(controller).Where(c => c.HasTextAbilities && c.Definition.TriplesDamageOfYourSources))
            result.Add(($"triple:{c.Id}", $"Triple it ({c.Name})", 3));
        if (source.Zone == Zone.Stack && (source.Is(CardType.Instant) || source.Is(CardType.Sorcery)) && source.Colors.Contains("R"))
            foreach (var c in State.PermanentsControlledBy(controller).Where(c => c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.DoublesDamageOfYourRedInstantsAndSorceries) != 0))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        foreach (var c in State.PermanentsControlledBy(controller).Where(c => c.HasTextAbilities && c.Definition.DoublesDamageOfYourSources))
            result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        foreach (var c in State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities && c.Definition.DoublesAllDamage))
            result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        // "If a source would deal damage to the chosen player or a permanent they control, it deals double that damage instead."
        foreach (var c in State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities && c.Definition.DoublesDamageToChosenPlayer && c.ChosenPlayer == victim))
            result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        // "If a source would deal damage to you, it deals double that damage to you instead"; "… to this creature, …".
        if (targetPlayer is { } doubledPlayer)
            foreach (var c in State.PermanentsControlledBy(doubledPlayer).Where(c => c.HasTextAbilities && c.Definition.DoublesDamageToYou))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        if (targetCard is { Zone: Zone.Battlefield, HasTextAbilities: true } && targetCard.Definition.DoublesDamageToSelf)
            result.Add(($"double:{targetCard.Id}", $"Double it ({targetCard.Name})", 2));
        // "If a source would deal damage to enchanted player, it deals double that damage to that player instead."
        if (targetPlayer is { } bled)
            foreach (var c in State.Battlefield.Select(State.GetCard).Where(c => c.AttachedPlayer == bled && c.HasTextAbilities && c.Definition.DoublesDamageToEnchantedPlayer))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        // "If equipped creature would deal combat damage, it deals double that damage instead. If another creature would deal combat damage to
        // equipped creature, it deals double that damage to equipped creature instead."
        if (combat && creature && source.Zone == Zone.Battlefield)
            foreach (var c in State.Battlefield.Select(State.GetCard).Where(c => c.AttachedTo is not null && c.HasSubtype("Equipment") && c.HasTextAbilities
                         && (c.Definition.DoublesEquippedCombatDamage && c.AttachedTo == source.Id
                             || c.Definition.DoublesCombatDamageToEquipped && targetCard is not null && c.AttachedTo == targetCard.Id && source.Id != targetCard.Id)))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        // "Double all damage [this creature] would deal."
        if (source.Zone == Zone.Battlefield && source.HasTextAbilities && source.Definition.DoublesOwnDamage)
            result.Add(($"double:{source.Id}", $"Double it ({source.Name})", 2));
        // "If this creature would deal combat damage to a player, it deals double that damage to that player instead."
        if (combat && targetPlayer is not null && source.Zone == Zone.Battlefield && source.HasTextAbilities && source.Definition.DoublesOwnCombatDamageToPlayers)
            result.Add(($"double:{source.Id}", $"Double it ({source.Name})", 2));
        // "Double all damage equipped creature would deal."
        if (creature && source.Zone == Zone.Battlefield)
            foreach (var c in State.Battlefield.Select(State.GetCard).Where(c => c.AttachedTo == source.Id && c.HasSubtype("Equipment") && c.HasTextAbilities && c.Definition.DoublesEquippedDamage))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        // "Double all damage that creatures you control with counters on them would deal."
        bool withCounters = lki is not null ? lki.Counters.Values.Any(n => n > 0) : source.Counters.Values.Any(n => n > 0);
        if (creature && withCounters)
            foreach (var c in State.PermanentsControlledBy(controller).Where(c => c.HasTextAbilities && c.Definition.DoublesDamageOfYourCreaturesWithCounters))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        // "If a creature you control that entered this turn would deal damage, it deals twice that much damage instead."
        if (creature && source.Zone == Zone.Battlefield && State.Players.Any(p => p.EnteredThisTurn.Contains((source.Id, source.Version))))
            foreach (var c in State.PermanentsControlledBy(controller).Where(c => c.HasTextAbilities && c.Definition.DoublesDamageOfCreaturesEnteredThisTurn))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        // "If a Wizard you control would deal damage to a permanent or player, it deals double that damage instead."
        bool wizard = lki is not null ? lki.HasSubtype("Wizard") : source.HasSubtype("Wizard") && source.Zone == Zone.Battlefield;
        if (wizard)
            foreach (var c in State.PermanentsControlledBy(controller).Where(c => (c.Replaces & Replacements.DoubleWizardDamage) != 0))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        // "If a [filter] source you control would deal damage to a permanent or player, it deals double that damage instead."
        foreach (var c in State.PermanentsControlledBy(controller).Where(c => c.HasTextAbilities && c.Definition.DoublesDamageOf is not null))
            if (Matches(c.Definition.DoublesDamageOf! with { Controller = ControllerFilter.Any }, source, controller, c, c.Controller, lastKnown: lki is not null))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        // "Double all damage that sources you control of the chosen type would deal."
        foreach (var c in State.PermanentsControlledBy(controller).Where(c => c.HasTextAbilities && c.Definition.DoublesDamageOfChosenType && c.ChosenType is not null))
            if (lki?.HasSubtype(c.ChosenType!) ?? source.HasSubtype(c.ChosenType!))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        // "Delirium — If a source you control would deal noncombat damage to a permanent or player while there are four or more card types
        // among cards in your graveyard, it deals double that damage instead."
        if (!combat)
            foreach (var c in State.PermanentsControlledBy(controller).Where(c => c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.YourNoncombatDamageDoubledWithDelirium) != 0
                         && Holds(new CardTypesInGraveyard(4), controller, c)))
                result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        // "If a source would deal damage to an opponent [or a permanent an opponent controls], it deals double that damage instead" (any source).
        foreach (var c in State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities && c.Definition.DoublesDamageToOpponents
                     && State.OpponentsOf(c.Controller).Contains(victim) && (targetPlayer is not null || c.Definition.DoublesDamageToOpponentsPermanents)))
            result.Add(($"double:{c.Id}", $"Double it ({c.Name})", 2));
        // "Until your next turn, if a source would deal damage to that player or a permanent that player controls, it deals double that damage instead."
        int s = 0;
        foreach (var stagger in State.DamageDoubledAgainst.Where(d => d.Victim == victim))
            result.Add(($"stagger:{victim.Value}:{s++}", $"Double it ({State.GetCard(stagger.Source).Name})", 2));
        return result;
    }

    /// <summary>"Instant and sorcery spells you control have lifelink": a resolving instant or sorcery spell whose controller controls such a permanent.</summary>
    private bool SpellHasGrantedLifelink(Card source) =>
        source.Zone == Zone.Stack && (source.SpellKeywords.Contains(Keyword.Lifelink) || (source.Is(CardType.Instant) || source.Is(CardType.Sorcery))
        && State.PermanentsControlledBy(source.Controller).Any(p => p.HasTextAbilities && p.Definition.YourInstantSorcerySpellsHaveLifelink)
        || State.PermanentsControlledBy(source.Controller).Any(p => p.HasTextAbilities && p.Definition.YourSpellsHaveLifelink is { } lifelinkSpells
                                                                   && Matches(lifelinkSpells, source, source.Controller, p, p.Controller)));

    /// <summary>Deathtouch of a damage source, also one a spell gained on the stack.</summary>
    private bool HasDeathtouch(Card source) => source.Has(Keyword.Deathtouch) || (source.Zone == Zone.Stack && (source.SpellKeywords.Contains(Keyword.Deathtouch)
        || (source.Is(CardType.Instant) || source.Is(CardType.Sorcery)) && HasPrecinctRule(source.Controller, r => r.YourInstantSorcerySpellsHaveDeathtouch)));

    /// <summary>Deals one part of a damage event (after replacement effects): rules 120.3 and 120.4.</summary>
    private void ApplyDamage(DamagePart part, Dictionary<PlayerId, int> lifelink)
    {
        var source = part.Source;
        int amount = part.Amount;
        if (amount <= 0 || !StillDamageable(part)) return;
        source.HasDealtDamage = true;
        if (part.Report is { } dealtReport) dealtReport.DamageDealt += amount;
        if (part.Combat) source.HasDealtCombatDamage = true;
        void Lifelink()
        {
            if (!source.Has(Keyword.Lifelink) && !SpellHasGrantedLifelink(source)) return;
            lifelink[source.Controller] = lifelink.GetValueOrDefault(source.Controller) + amount;
        }
        if (part.ToPlayer is { } player)
        {
            part.Report?.DamagedPlayers.Add(player);
            Emit(new DamageDealt(source.Id, null, player, amount, part.Combat));
            // Infect: the damage gives the player poison counters instead of making them lose life (rule 120.3b); "as long as you have
            // 0 or less life, all damage is dealt to you as though its source had infect".
            if (source.Has(Keyword.Infect) || (State.GetPlayer(player).Life <= 0
                    && State.PermanentsControlledBy(player).Any(c => c.HasTextAbilities && c.Definition.DamageToYouAsInfectAtZeroLife)))
            {
                if (!PoisonBanned(player))
                {
                    int poison = PlayerCounters(source.Controller, amount, player, poison: true);
                    State.GetPlayer(player).Poison += poison;
                    if (poison > 0) Emit(new PlayerCountersPut(player, poison, source.Controller));
                }
            }
            else ChangeLife(player, -LifeLostToDamage(player, amount));
            if (part.Combat) RecordCommanderDamage(source, player, amount);
            if (part.Combat && source.Definition.Toxic > 0 && !PoisonBanned(player)) // rule 702.164c
            {
                int toxic = PlayerCounters(source.Controller, source.Definition.Toxic, player, poison: true);
                State.GetPlayer(player).Poison += toxic;
                if (toxic > 0) Emit(new PlayerCountersPut(player, toxic, source.Controller));
            }
            Lifelink();
            return;
        }
        var target = part.ToCard!;
        // Damage to a planeswalker removes that many loyalty counters (rule 120.3c); a planeswalker that is also a creature
        // has the damage marked on it too (rule 120.3e).
        int loyaltyBefore = target.CounterCount(CounterKind.Loyalty);
        if (target.Is(CardType.Planeswalker))
            target.Counters[CounterKind.Loyalty] = Math.Max(0, target.CounterCount(CounterKind.Loyalty) - amount);
        // Damage to a battle removes that many defense counters (rule 120.3h).
        if (target.Is(CardType.Battle))
        {
            int defense = target.CounterCount(CounterKind.Defense);
            RemoveCountersFrom(target, CounterKind.Defense, amount);
            if (amount > defense && !target.IsCreature)
            {
                NoteExcess(target, amount - defense, part.Combat);
                if (part.Report is { } battleReport && part.CountExcess) battleReport.ExcessDamage += amount - defense;
            }
        }
        if (!target.IsCreature)
        {
            part.Report?.Damaged.Add(target.Id);
            if (target.Is(CardType.Planeswalker) && amount > loyaltyBefore) // more than its loyalty (rule 120.4a)
            {
                NoteExcess(target, amount - loyaltyBefore, part.Combat);
                if (part.Report is { } walkerReport && part.CountExcess) walkerReport.ExcessDamage += amount - loyaltyBefore;
            }
            Emit(new DamageDealt(source.Id, target.Id, null, amount, part.Combat));
            Lifelink();
            return;
        }
        // "Instead that damage is dealt, but all other damage already dealt to him is healed" (a replacement, rule 614.1a).
        if (target.HasTextAbilities && target.Definition.DamageHealsOtherDamage)
        {
            target.Damage = 0;
            target.DamagedByDeathtouch = false;
        }
        // Lethal damage is 1 from a deathtouch source (rule 702.2c).
        int lethalBefore = target.DamagedByDeathtouch ? 0 : Math.Max(0, LethalThreshold(target) - target.Damage);
        if (HasDeathtouch(source) && lethalBefore > 0) lethalBefore = 1;
        if (target.Is(CardType.Planeswalker)) lethalBefore = Math.Min(lethalBefore, loyaltyBefore); // a planeswalker creature: whichever is less (rule 120.4a)
        // Wither and infect: the damage is -1/-1 counters the source's controller puts on the creature instead of marked damage (rule 120.3d).
        // "All damage is dealt as though its source had wither."
        bool wither = source.Has(Keyword.Wither) || source.Has(Keyword.Infect) || State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.AllDamageWither);
        if (wither) PutCounters(target, CounterKind.MinusOneMinusOne, amount, source.Controller);
        else target.Damage += amount;
        if (HasDeathtouch(source)) target.DamagedByDeathtouch = true;
        if (amount > lethalBefore) // the excess damage it was dealt this turn (rule 120.4a)
            target.ExcessDamageThisTurn = (State.TurnNumber, target.Version, (target.ExcessDamageThisTurn.Turn == State.TurnNumber && target.ExcessDamageThisTurn.Version == target.Version
                ? target.ExcessDamageThisTurn.Amount : 0) + amount - lethalBefore);
        NoteExcess(target, amount - lethalBefore, part.Combat);
        if (part.Report is { } report)
        {
            report.Damaged.Add(target.Id);
            if (part.CountExcess) report.ExcessDamage += Math.Max(0, amount - lethalBefore); // rule 120.4a
        }
        Emit(new DamageDealt(source.Id, target.Id, null, amount, part.Combat));
        Queue(target.Id, TriggerEvent.DealtDamage, target.Controller, new TriggerInfo(target.Id, target.Version, source.Controller, amount)); // once for each source (the player: its controller)
        foreach (var attached in State.Battlefield.Select(State.GetCard).Where(c => c.AttachedTo == target.Id).ToList())
            Queue(attached.Id, TriggerEvent.AttachedDealtDamage, attached.Controller, new TriggerInfo(target.Id, target.Version, Amount: amount));
        if (part.Combat) Queue(target.Id, TriggerEvent.DealtCombatDamage, target.Controller, new TriggerInfo(target.Id, target.Version, source.Controller, amount));
        if (!part.Combat)
        {
            Queue(target.Id, TriggerEvent.DealtNoncombatDamage, target.Controller, new TriggerInfo(target.Id, target.Version, Amount: amount));
        }
        Lifelink();
    }

    /// <summary>
    /// Removes counters from a permanent; each one removed triggers "whenever a [kind] counter is removed from this" once
    /// (so removing three triggers it three times).
    /// </summary>
    private void RemoveCountersFrom(Card card, CounterKind kind, int count)
    {
        // "Stun counters can't be removed from permanents your opponents control."
        if (kind == CounterKind.Stun && card.Zone == Zone.Battlefield && State.OpponentsOf(card.Controller).Any(p => HasRule(p, ExtraRules.OpponentsStunCountersStay))) return;
        int removed = Math.Min(count, card.CounterCount(kind));
        if (removed <= 0) return;
        card.Counters[kind] = card.CounterCount(kind) - removed;
        Emit(new CountersRemoved(card.Id, kind, removed));
        // Vanishing (702.63a): "When the last time counter is removed from this permanent, sacrifice it."
        if (kind == CounterKind.Time && card.CounterCount(kind) == 0 && card.Zone == Zone.Battlefield && card.HasTextAbilities && card.Definition.HasVanishing)
            _pendingTriggers.Add(new PendingTrigger(card.Id, VanishingSacrifice, card.Controller) { SourceVersion = card.Version });
        // A Siege with no defense counters left is defeated (310.11b).
        if (kind == CounterKind.Defense && card.CounterCount(kind) == 0 && card.Zone == Zone.Battlefield && card.HasTextAbilities && card.HasSubtype("Siege"))
            _pendingTriggers.Add(new PendingTrigger(card.Id, SiegeDefeated, card.Controller) { SourceVersion = card.Version });
        // Suspend (702.62b): "When the last time counter is removed from this card, if it's exiled, you may play it", however it's removed.
        if (kind == CounterKind.Time && card.CounterCount(kind) == 0 && card.Zone == Zone.Exile && card.Suspended)
            _pendingTriggers.Add(new PendingTrigger(card.Id, SuspendPlay, card.Owner));
    }

    /// <summary>
    /// "The next N damage that a source of your choice would deal to you and/or permanents you control this turn is dealt to
    /// [the target] instead": the source is chosen as the effect happens (rule 609.7a: a permanent, a spell on the stack, or an
    /// object referred to by an object on the stack).
    /// </summary>
    private async Task CreateRedirectShieldAsync(RedirectNextDamage effect, EffectContext ctx)
    {
        if (ctx.TargetAt(effect.To.Index) is null) return;
        if (effect.From is { } from)
        {
            foreach (var spared in CardsFor(from, ctx).Where(c => c.Zone == Zone.Battlefield).ToList())
                State.RedirectShields.Add(new RedirectShield(State.NextRedirectShieldId++, ctx.Controller, ctx.Source.Id, spared.Id, spared.Version, ctx.Targets[ctx.TargetOffset + effect.To.Index], State.TurnNumber)
                {
                    Remaining = Eval(effect.Amount, ctx), Protects = (spared.Id, spared.Version),
                });
            return;
        }
        var candidates = State.Battlefield
            .Concat(State.Stack.Select(s => s.SourceCard))
            .Concat(State.Stack.SelectMany(s => s.Targets.Select(t => t.Target.Card).OfType<CardId>()))
            .Distinct().Select(State.GetCard).ToList();
        if (candidates.Count == 0) return;
        var options = candidates.Select(c => ViewBuilder.Card(State, c.Id, ctx.Controller, reveal: c.Zone is Zone.Battlefield or Zone.Stack)).ToList();
        var pick = await ControllerOf(ctx.Controller).ChooseCardsAsync(ViewFor(ctx.Controller),
            new CardChoiceRequest($"{ctx.Source.Name}: choose a source of damage", ctx.Source.Id, options, 1, 1, CardChoicePurpose.DamageSource));
        Require(pick.Count == 1 && candidates.Any(c => c.Id == pick[0]), "Choose one of the sources.");
        var source = State.GetCard(pick[0]);
        Emit(new ChoiceMade(ctx.Source.Id, source.Name));
        var chosen = ctx.Targets[ctx.TargetOffset + effect.To.Index];
        State.RedirectShields.Add(new RedirectShield(State.NextRedirectShieldId++, ctx.Controller, ctx.Source.Id, source.Id, source.Version, chosen, State.TurnNumber)
        {
            Remaining = Eval(effect.Amount, ctx),
        });
    }

    // ------------------------------------------------------------------ dividing damage or counters (rule 601.2d)

    /// <summary>
    /// What the ability divides among its targets ("5 damage divided as you choose", "distribute three +1/+1 counters"): the
    /// amount and the range of target indices it's divided among; null if it divides nothing.
    /// </summary>
    /// <summary>The triggered ability whose targets are being chosen, while they are (its amount can size a division).</summary>
    private TriggerInfo? _choosingTrigger;

    private (int Total, int From, int To)? DividedAmong(AbilityDefinition? ability, int targetCount, PlayerId player, CardId source, TriggerInfo? trigger = null)
    {
        if (ability is null) return null;
        // "X damage divided …, where X is … as you cast this spell": worked out as the division is announced.
        var ctx = new EffectContext(player, State.GetCard(source), Array.Empty<ChosenTarget>(), Array.Empty<bool>(), Math.Max(0, _announcedX)) { Trigger = trigger ?? _choosingTrigger };
        int? TotalOf(IEnumerable<Effect> effects) => effects.Select(e => e switch
        {
            DealDamageDivided dd => dd.TotalFrom is { } from ? Math.Max(0, Eval(from, ctx)) : dd.Total,
            DistributeCounters dc => dc.TotalFrom is { } countersFrom ? Math.Max(0, Eval(countersFrom, ctx)) : dc.Total,
            _ => (int?)null,
        }).FirstOrDefault(t => t is not null);
        int trailing = ability.Effects.OfType<DealDamageDivided>().Select(d => d.TrailingTargets).FirstOrDefault();
        int leading = ability.Effects.OfType<DistributeCounters>().Select(d => d.LeadingTargets).FirstOrDefault();
        if (TotalOf(ability.Effects.Where(e => e is not ModeEffects)) is { } total) return (total, leading, Math.Max(0, targetCount - trailing));
        var modes = ability.Effects.OfType<ModeEffects>().ToList();
        for (int i = 0; i < modes.Count; i++)
            if (TotalOf(EffectTree.All(new SpellAbility { Effects = modes[i].Effects })) is { } modeTotal)
                return (modeTotal, modes[i].TargetOffset, i + 1 < modes.Count ? modes[i + 1].TargetOffset : targetCount);
        return null;
    }

    /// <summary>The most targets a dividing ability can have: each target gets at least 1 (rule 601.2d).</summary>
    private int? MaxTargetsForDivision(AbilityDefinition? ability, PlayerId player, CardId source) =>
        ability?.Effects.OfType<DealDamageDivided>().Any(d => d.TrailingTargets > 0) == true ? null // fixed target slots cap it
        : DividedAmong(ability, 1000, player, source) is { } d ? d.Total + d.From : null;

    /// <summary>
    /// The division of damage or counters among the chosen targets, announced as the spell is cast or the ability is put on the
    /// stack (rules 601.2d, 602.2b, 603.3d): at least 1 to each. Null when the ability divides nothing.
    /// </summary>
    private async Task<IReadOnlyList<int>?> ChooseDivisionAsync(PlayerId player, AbilityDefinition? ability, CardId source, IReadOnlyList<ChosenTarget> targets, TriggerInfo? trigger = null)
    {
        if (DividedAmong(ability, targets.Count, player, source, trigger) is not var (total, from, to)) return null;
        var division = new int[targets.Count];
        var chosen = Enumerable.Range(from, Math.Max(0, Math.Min(to, targets.Count) - from)).Where(i => !targets[i].Target.IsNone).ToList();
        int remaining = total;
        for (int n = 0; n < chosen.Count; n++)
        {
            int index = chosen[n], left = chosen.Count - n - 1;
            int amount = remaining;
            if (left > 0)
            {
                var target = targets[index].Target;
                var name = target.Card is { } c ? State.GetCard(c).Name : target.Player is { } p ? State.GetPlayer(p).Name : "it";
                amount = await ControllerOf(player).ChooseNumberAsync(ViewFor(player),
                    new NumberRequest($"{State.GetCard(source).Name}: how much to {name}? ({remaining} left to divide)", source, 1, remaining - left));
                Require(amount >= 1 && amount <= remaining - left, "Each target gets at least 1.");
            }
            division[index] = amount;
            remaining -= amount;
        }
        return division;
    }

    /// <summary>
    /// The announced division, by target index relative to the effect's targets. Without one (a spell or ability put on the
    /// stack some other way), it's divided now among the targets still legal.
    /// </summary>
    private async Task<List<(int Index, int Amount)>> DivisionAtResolutionAsync(EffectContext ctx, int total, string what, int trailing = 0)
    {
        int count = Math.Max(0, ctx.Targets.Count - ctx.TargetOffset - trailing);
        if (ctx.Division is { } division)
            return Enumerable.Range(0, count).Select(i => (i, ctx.TargetOffset + i < division.Count ? division[ctx.TargetOffset + i] : 0)).ToList();
        var legal = Enumerable.Range(0, count).Where(i => ctx.TargetAt(i) is not null).ToList();
        var result = new List<(int, int)>();
        int remaining = total;
        for (int n = 0; n < legal.Count && remaining > 0; n++)
        {
            int left = legal.Count - n - 1;
            int max = Math.Max(1, remaining - left);
            int amount = left == 0 ? remaining : await ControllerOf(ctx.Controller).ChooseNumberAsync(ViewFor(ctx.Controller),
                new NumberRequest($"{what}: how much to target {legal[n] + 1}? ({remaining} left)", ctx.Source.Id, 1, max));
            Require(amount >= 1 && amount <= max, "Each target gets at least 1.");
            result.Add((legal[n], amount));
            remaining -= amount;
        }
        return result;
    }
}
