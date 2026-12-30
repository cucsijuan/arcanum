// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

public sealed partial class Game
{
    /// <summary>Which combat damage step is running when first or double strike splits it in two (rule 510.4).</summary>
    private enum DamagePass { Only, FirstStrike, Regular }

    private DamagePass _damagePass = DamagePass.Only;

    /// <summary>Creatures that had first or double strike when the first-strike damage step began.</summary>
    private readonly HashSet<CardId> _firstStrikers = new();

    private async Task DeclareAttackersAsync()
    {
        var combat = State.Combat ??= new CombatState();
        var active = State.ActivePlayer;
        var defenders = State.OpponentsOf(active).ToList();
        var possible = State.PermanentsControlledBy(active)
            // "Can't attack you" leaves that player's planeswalkers attackable.
            .Where(c => CanAttack(c) && defenders.Any(d => !AttackForbiddenWithPlaneswalkers(c, d)
                                                          && (!AttackForbidden(c, d) || State.PermanentsControlledBy(d).Any(p => p.Is(CardType.Planeswalker)))
                                                          || !BattleAttackForbidden(c, d) && BattlesProtectedBy(d).Any()))
            .Select(c => c.Id)
            .ToList();

        if (possible.Count > 0 && defenders.Count > 0)
        {
            var request = AttackRequestFor(active, possible, defenders);
            _attackRequest = request;
            IReadOnlyList<AttackDeclaration> declared;
            _waiting = ResumePoint.Attackers; // a copy point (see Copy)
            var chosenBy = AttackersChosenFor(active);
            try
            {
                declared = chosenBy is { } by ? await AttackersChosenByAsync(by.Chooser, by.Source, active, request)
                    : await ControllerOf(active).DeclareAttackersAsync(ViewFor(active), possible, defenders);
            }
            finally { _attackRequest = null; _waiting = ResumePoint.None; }
            Require(declared.Select(d => d.Attacker).Distinct().Count() == declared.Count, "A creature can attack only once.");
            Require(declared.All(d => possible.Contains(d.Attacker) && defenders.Contains(d.Defender)), "Illegal attacker or defender.");
            Require(declared.All(d => d.Planeswalker is not { } pw
                                      || State.GetCard(pw) is { Zone: Zone.Battlefield } w && (w.Is(CardType.Planeswalker) && w.Controller == d.Defender && CanBeAttacked(w)
                                          || w.Is(CardType.Battle) && w.Protector == d.Defender)),
                "A planeswalker can only be attacked through its controller, a battle through its protector.");
            // Restrictions are never broken and requirements are obeyed as far as possible (508.1c-d): a declaration that
            // doesn't is illegal, like an illegal block (the request's Complete makes one legal, keeping as much of it as
            // possible).
            Require(request.IsLegal(declared, out var reason), reason ?? "Illegal attack.");

            // "Creatures can't attack you unless their controller pays {1} for each of those creatures" (rule 508.1g–h): the
            // costs are paid as attackers are declared; a declaration whose costs aren't paid is illegal and is made again.
            var total = Mana.ManaCost.Zero;
            foreach (var d in declared)
                if (AttackTax(d.Defender, d.Planeswalker, d.Attacker) is { } tax) total = total.Plus(tax);
            var returning = await ChooseAttackReturnsAsync(active, declared);
            if (returning is null || total.ManaValue > 0
                && !(Payable(active, total, null) && await PayManaAsync(State.GetPlayer(active), declared[0].Attacker, total, null)))
            {
                // Creatures another player chose to attack: the cost isn't paid, so they don't attack (the choice isn't made again).
                if (chosenBy is null && ++_attackRetries < 5)
                {
                    await DeclareAttackersAsync();
                    return;
                }
                // A controller that keeps declaring attacks it won't pay for gets no taxed attacks.
                declared = declared.Where(d => AttackTax(d.Defender, d.Planeswalker, d.Attacker) is null && AttackReturnOf(State.GetCard(d.Attacker)) is null).ToList();
                var untaxed = request.WithoutTaxedDefenders((a, d) => AttackTax(d, null, a) is not null);
                if (!untaxed.IsLegal(declared, out _)) declared = untaxed.Complete(declared).Where(d => AttackReturnOf(State.GetCard(d.Attacker)) is null).ToList();
                returning = Array.Empty<CardId>();
            }
            _attackRetries = 0;
            foreach (var id in returning) await MoveCardAsync(id, Zone.Hand);
            declared = declared.Where(d => !returning.Contains(d.Attacker)).ToList(); // a creature returned to pay for an attack doesn't attack

            // Every attacker is declared before any "whenever … attacks" ability looks at the attack ("attacks alone", rule 506.5).
            foreach (var d in declared)
                combat.Attacks.Add(new AttackInfo { Attacker = d.Attacker, Defender = d.Defender, Planeswalker = d.Planeswalker, Battle = IsBattleAttack(d.Defender, d.Planeswalker) });
            await DeclareBandsAsync(active, combat);
            foreach (var d in declared)
            {
                var attacker = State.GetCard(d.Attacker);
                combat.Declared.Add((attacker.Id, attacker.Version));
                State.AttacksThisTurnIfAble.RemoveAll(r => r.Card == attacker.Id); // it attacked: the requirement is met
                if (d.Planeswalker is null) combat.PlayersAttacked.Add((attacker.Controller, d.Defender));
                if (d.Planeswalker is null) attacker.LastPlayerAttacked = (State.CombatSerial, d.Defender);
                if (attacker.IsCommander) State.GetPlayer(attacker.Controller).AttackedWithCommanderThisTurn = true;
                if (!attacker.Has(Keyword.Vigilance))
                {
                    _declaringAttackers = true;
                    try { Tap(attacker); }
                    finally { _declaringAttackers = false; }
                }
                Emit(new AttackerDeclared(d.Attacker, d.Defender));
                // The Ring, level 2: "Whenever your Ring-bearer attacks, draw a card, then discard a card."
                if (IsRingBearer(attacker, 2)) _pendingTriggers.Add(new PendingTrigger(attacker.Id, RingLoot, active));
            }
            // Exert (701.39): "you may exert this creature as it attacks".
            foreach (var d in declared)
            {
                var attacker = State.GetCard(d.Attacker);
                if (!attacker.Definition.Exert || !attacker.HasTextAbilities || (attacker.Definition.ExertIf is { } exertIf && !Holds(exertIf, active, attacker))) continue;
                if (!await ControllerOf(active).ChooseYesNoAsync(ViewFor(active), new YesNoRequest($"Exert {attacker.Name}? (It won't untap during your next untap step.)", attacker.Id))) continue;
                foreach (var ability in TriggerAbilitiesOf(attacker).Where(a => a.Trigger == Abilities.TriggerEvent.Exerted && a.Filter is null))
                    AddPending(attacker.Id, ability, active, new TriggerInfo(attacker.Id, attacker.Version, active)); // "When you do, …"
                Exert(attacker, active);
            }
            var activePlayer = State.GetPlayer(active);
            activePlayer.AttackersThisTurn = Math.Max(activePlayer.AttackersThisTurn, declared.Count);
            if (declared.Count > 0) Emit(new AttacksDeclared(active, declared.Count));
        }

        _skipCombatDamageSteps = combat.Attacks.Count == 0; // rule 508.8
    }

    private int _attackRetries;

    /// <summary>
    /// A creature put onto the battlefield blocking an attacking creature (rule 509.4): it never "blocked", but the attacker becomes blocked
    /// by it (509.3c-d). Nothing if that creature isn't attacking its controller, or a planeswalker or battle of theirs, any more.
    /// </summary>
    private void EnterBlocking(Card blocker, CardId attackerId)
    {
        if (State.Combat?.FindAttack(attackerId) is not { } attack || attack.Defender != blocker.Controller || !blocker.IsCreature) return;
        var attacker = State.GetCard(attackerId);
        bool newly = !attack.IsBlocked;
        attack.Blockers.Add(blocker.Id);
        attack.BlockedBy.Add(blocker.Id);
        attack.IsBlocked = true;
        State.BlocksThisTurn.Add((blocker.Id, blocker.Version, attackerId, attacker.Version));
        State.Combat.Blocked.Add((blocker.Id, blocker.Version));
        var about = new TriggerInfo(blocker.Id, blocker.Version, blocker.Controller);
        Queue(attackerId, Abilities.TriggerEvent.BlocksOrBecomesBlockedByCreature, attacker.Controller, about);
        Queue(attackerId, Abilities.TriggerEvent.BecomesBlockedByCreature, attacker.Controller, about);
        var equipped = State.Battlefield.Select(State.GetCard).Where(e => e.AttachedTo == attackerId).ToList();
        foreach (var equipment in equipped)
        {
            Queue(equipment.Id, Abilities.TriggerEvent.EquippedBlocksOrBecomesBlocked, equipment.Controller, about);
            Queue(equipment.Id, Abilities.TriggerEvent.EquippedBecomesBlockedByCreature, equipment.Controller, about);
        }
        if (!newly) return;
        Queue(attackerId, Abilities.TriggerEvent.BecomesBlocked, attacker.Controller);
        Queue(attackerId, Abilities.TriggerEvent.BlocksOrBecomesBlocked, attacker.Controller);
        QueueCreatureBecameBlocked(attacker);
        foreach (var equipment in equipped)
            Queue(equipment.Id, Abilities.TriggerEvent.EquippedBecomesBlocked, equipment.Controller, new TriggerInfo(attackerId, attacker.Version, attacker.Controller));
    }

    /// <summary>What a creature's own text says must be returned to its owner's hand for it to attack.</summary>
    private static Abilities.ObjectFilter? AttackReturnOf(Card creature) => creature.HasTextAbilities ? creature.Definition.AttackCostReturn : null;

    private IEnumerable<Card> AttackReturnOptions(Card creature, Abilities.ObjectFilter filter) =>
        State.PermanentsControlledBy(creature.Controller).Where(p => Matches(filter, p, p.Controller, creature, creature.Controller));

    /// <summary>
    /// "Can't attack unless you return an enchantment you control to its owner's hand": the permanents chosen to pay for the declared
    /// attackers that say so, a different one for each; null when a cost isn't paid (the attack is declared again).
    /// </summary>
    private async Task<IReadOnlyList<CardId>?> ChooseAttackReturnsAsync(PlayerId active, IReadOnlyList<AttackDeclaration> declared)
    {
        var chosen = new List<CardId>();
        foreach (var d in declared)
        {
            var attacker = State.GetCard(d.Attacker);
            if (AttackReturnOf(attacker) is not { } filter) continue;
            var options = AttackReturnOptions(attacker, filter).Where(p => !chosen.Contains(p.Id)).ToList();
            if (options.Count == 0) return null;
            var pick = await ControllerOf(active).ChooseCardsAsync(ViewFor(active), new CardChoiceRequest(
                $"{attacker.Name}: return one of these to its owner's hand to attack", attacker.Id,
                options.Select(p => ViewBuilder.Card(State, p.Id, active)).ToList(), 1, 1, CardChoicePurpose.Sacrifice) { CanCancel = true });
            Require(pick.Count <= 1 && pick.All(id => options.Any(p => p.Id == id)), "Choose one of those permanents.");
            if (pick.Count == 0) return null;
            chosen.Add(pick[0]);
        }
        return chosen;
    }

    /// <summary>"All creatures block each combat if able."</summary>
    private bool AllCreaturesBlock() => State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.AllCreaturesBlockIfAble);

    /// <summary>"The attacking player chooses how each creature blocks each combat": who declares the blocks of a defending player's creatures.</summary>
    private PlayerId BlockDeclarer(PlayerId defender) =>
        BlocksChosenFor(defender) is { } chosenBy ? chosenBy.Chooser
        : State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.AttackingPlayerChoosesBlocks) ? State.ActivePlayer : defender;

    /// <summary>"You choose how those creatures block" this turn, by an opponent of the defending player (the latest such effect).</summary>
    private (PlayerId Chooser, int Turn, CardId Source)? BlocksForcedFor(PlayerId defender) =>
        State.BlocksChosenThisTurn.LastOrDefault(b => b.Turn == State.TurnNumber && State.OpponentsOf(b.Chooser).Contains(defender)) is { Turn: > 0 } found ? found : null;

    /// <summary>Who chooses the blocks of a defending player's creatures by an effect of this turn or this combat (the latest one of this combat first).</summary>
    private (PlayerId Chooser, CardId Source)? BlocksChosenFor(PlayerId defender) =>
        State.BlocksChosenThisCombat.LastOrDefault(b => (b.Combat == State.CombatSerial || b.Combat == -State.TurnNumber) && b.Chooser != defender) is { Combat: not 0 } now ? (now.Chooser, now.Source)
        : BlocksForcedFor(defender) is { } forced ? (forced.Chooser, forced.Source) : null;

    /// <summary>
    /// Banding (rule 702.22c): as attackers are declared, the attacking player may declare bands, each of one or more attacking creatures with
    /// banding and up to one without, all attacking the same player or planeswalker; each creature is in one band at most. A band lasts for
    /// the rest of combat (702.22d).
    /// </summary>
    private async Task DeclareBandsAsync(PlayerId active, CombatState combat)
    {
        int nextBand = 0;
        foreach (var leader in combat.Attacks.ToList())
        {
            var leaderCard = State.GetCard(leader.Attacker);
            if (leader.Band != 0 || !leaderCard.Has(Keyword.Banding)) continue;
            var mates = combat.Attacks.Where(a => a != leader && a.Band == 0 && a.Defender == leader.Defender && a.Planeswalker == leader.Planeswalker).ToList();
            if (mates.Count == 0) continue;
            var picked = await ControllerOf(active).ChooseCardsAsync(ViewFor(active), new CardChoiceRequest(
                $"Form a band with {leaderCard.Name}? Choose creatures attacking with it (any with banding, and up to one without)", leaderCard.Id,
                mates.Select(a => ViewBuilder.Card(State, a.Attacker, active)).ToList(), 0, mates.Count, CardChoicePurpose.Keep));
            Require(picked.Distinct().Count() == picked.Count && picked.All(id => mates.Any(a => a.Attacker == id)), "Choose creatures attacking the same player or planeswalker.");
            Require(picked.Count(id => !State.GetCard(id).Has(Keyword.Banding)) <= 1, "A band can have only one creature without banding.");
            if (picked.Count == 0) continue;
            nextBand++;
            leader.Band = nextBand;
            foreach (var id in picked) combat.FindAttack(id)!.Band = nextBand;
            var names = picked.Prepend(leaderCard.Id).Select(id => State.GetCard(id).Name).ToList();
            Emit(new ChoiceMade(leaderCard.Id, $"{string.Join(", ", names.SkipLast(1))} and {names[^1]} attack as a band") { Sentence = true });
        }
    }

    /// <summary>
    /// "If an attacking creature becomes blocked by a creature, each other creature in the same band as the attacking creature becomes blocked
    /// by that same blocking creature" (rule 702.22h): the declared blocks with those of the band mates added.
    /// </summary>
    private IReadOnlyList<BlockDeclaration> WithBandBlocks(CombatState combat, IReadOnlyList<BlockDeclaration> declared)
    {
        var all = declared.ToList();
        foreach (var b in declared)
            if (combat.FindAttack(b.Attacker) is { Band: > 0 } attack)
                foreach (var mate in combat.Attacks.Where(a => a.Band == attack.Band && a.Attacker != b.Attacker))
                    if (!all.Any(x => x.Blocker == b.Blocker && x.Attacker == mate.Attacker)) all.Add(new BlockDeclaration(b.Blocker, mate.Attacker));
        return all;
    }

    /// <summary>The attack being declared, shown to the active player while they declare it.</summary>
    private AttackRequest? _attackRequest;

    /// <summary>Who may attack whom, and the restrictions and requirements of this declaration (rule 508.1c-d).</summary>
    private AttackRequest AttackRequestFor(PlayerId active, List<CardId> possible, List<PlayerId> defenders)
    {
        var requirements = new List<AttackRequirement>();
        foreach (var id in possible)
        {
            var card = State.GetCard(id);
            if (AttackReturnOf(card) is not null) continue; // no requirement makes a player pay a cost to attack (rule 508.1d)
            if ((card.Definition.AttacksEachCombat && card.HasTextAbilities) || card.Has(Keyword.AttacksEachCombat)) requirements.Add(new AttackRequirement(id, AttackRequirementKind.Attacks));
            // "Attacks an opponent with the most life among your opponents each combat if able unless you control a creature named …":
            // attacking any of the tied opponents obeys it.
            if (card.HasTextAbilities && card.Definition.AttacksMostLifeOpponentUnlessYouControl is { } unlessNamed
                && !(unlessNamed != "" && State.PermanentsControlledBy(card.Controller).Any(c => c.IsCreature && c.Name == unlessNamed))
                && defenders.Where(d => State.OpponentsOf(card.Controller).Contains(d)).ToList() is { Count: > 0 } opponents)
            {
                int most = opponents.Max(d => State.GetPlayer(d).Life);
                foreach (var richest in opponents.Where(d => State.GetPlayer(d).Life == most))
                    requirements.Add(new AttackRequirement(id, AttackRequirementKind.AttacksPlayer, richest));
            }
            if (State.AttacksThisTurnIfAble.Any(r => r.Card == id && r.Version == card.Version && r.Turn == State.TurnNumber)) requirements.Add(new AttackRequirement(id, AttackRequirementKind.Attacks));
            // "Creatures [that player] controls attack this turn if able": also those that came later (rule 611.2c), until each has attacked.
            if (card.AttacksThisTurn == 0 && State.CreaturesAttackThisTurn.Contains((card.Controller, State.TurnNumber))) requirements.Add(new AttackRequirement(id, AttackRequirementKind.Attacks));
            // "Each of those creatures attacks that combat if able."
            if (State.NextCombatRules.Any(r => r.Card == id && r.Version == card.Version && r.Turn == State.TurnNumber)) requirements.Add(new AttackRequirement(id, AttackRequirementKind.Attacks));
            // Each goad: "attacks each combat if able and attacks a player other than [the goader] if able" (701.15b-c).
            foreach (var goader in State.Goads.Concat(State.GoadsForever).Where(g => g.Card == id && g.Version == card.Version).Select(g => g.Goader).Concat(card.StaticGoaders)
                         .Concat(State.OpponentsCreaturesMustAttackOthers.Where(p => State.OpponentsOf(p).Contains(card.Controller)))
                         .Concat(State.EachCreatureMustAttackOthers).Distinct())
            {
                requirements.Add(new AttackRequirement(id, AttackRequirementKind.Attacks));
                requirements.Add(new AttackRequirement(id, AttackRequirementKind.AttacksPlayerOtherThan, goader));
            }
            // "Attacks [player] this turn if able."
            foreach (var r in State.AttackPlayerRequirements.Where(r => r.Card == id && r.Version == card.Version && r.Turn == State.TurnNumber && defenders.Contains(r.Player)))
                requirements.Add(new AttackRequirement(id, AttackRequirementKind.AttacksPlayer, r.Player));
            foreach (var r in State.AttackPlayerUntilEndOfNextTurn.Where(r => r.Card == id && r.Version == card.Version && defenders.Contains(r.Player)))
                requirements.Add(new AttackRequirement(id, AttackRequirementKind.AttacksPlayer, r.Player));
            // "Attacks this combat if able."
            if (State.AttacksThisCombat.Any(r => r.Card == id && r.Version == card.Version && r.Combat == State.CombatSerial))
                requirements.Add(new AttackRequirement(id, AttackRequirementKind.Attacks));
            // "Attacks that player this combat if able."
            foreach (var r in State.AttackPlayerThisCombat.Where(r => r.Card == id && r.Version == card.Version && r.Combat == State.CombatSerial && defenders.Contains(r.Player)))
                requirements.Add(new AttackRequirement(id, AttackRequirementKind.AttacksPlayer, r.Player));
            requirements.AddRange(PlaneswalkerAttackRequirements(card, defenders));
        }
        return new AttackRequest(possible, defenders)
        {
            Planeswalkers = defenders.SelectMany(d => State.PermanentsControlledBy(d).Where(p => p.Is(CardType.Planeswalker) && CanBeAttacked(p)
                    && !State.PlaneswalkerAttackBans.Any(b => b.Attacker == active && b.Protected == d && b.Turn == State.TurnNumber && (b.Subtype == "" || p.HasSubtype(b.Subtype)))
                    && !State.CantAttackUntilProtectedsTurn.Contains((active, d)) && !CantAttackThisTurnByNextTurnBan(active, d))
                .Select(p => new AttackablePlaneswalker(p.Id, d)))
                .Concat(defenders.SelectMany(d => BattlesProtectedBy(d).Select(b => new AttackablePlaneswalker(b.Id, d, Battle: true)))).ToList(),
            Forbidden = possible.SelectMany(id => defenders
                    .Where(d => AttackForbidden(State.GetCard(id), d) || AttackForbiddenWithPlaneswalkers(State.GetCard(id), d))
                    .Select(d => new AttackForbidden(id, d, AttackForbiddenWithPlaneswalkers(State.GetCard(id), d), Battles: BattleAttackForbidden(State.GetCard(id), d))))
                // A defender attacking only because of "can attack players who attacked you" can't attack their planeswalkers.
                .Concat(possible.Where(id => State.GetCard(id) is var c && c.Has(Keyword.Defender) && !c.Has(Keyword.CanAttackWithDefender))
                    .SelectMany(id => defenders.Select(d => new AttackForbidden(id, d, true, OnlyPlaneswalkers: true, Battles: true))))
                .ToList(),
            CantAttackAlone = possible.Where(id => State.GetCard(id).Has(Keyword.CantAttackAlone)).ToList(),
            // "No more than one creature can attack each combat": then every creature can only attack alone.
            OnlyAttackAlone = possible.Where(id => State.GetCard(id).Has(Keyword.CanOnlyAttackAlone) || WithApexRule(null, r => r.OneAttackerEachCombat).Any()).ToList(),
            OneAttackerPlaneswalkers = defenders.SelectMany(d => State.PermanentsControlledBy(d).Where(p => p.Is(CardType.Planeswalker) && p.Has(Keyword.OneAttackerAtMost)).Select(p => p.Id)).ToList(),
            OneAttackerPlayers = defenders.Where(d => State.PermanentsControlledBy(d).Any(p => p.HasTextAbilities && p.Definition.OneAttackerAgainstYouWhile is { } one && Holds(one, d, p))).ToList(),
            Requirements = requirements,
            MustAttackWithOne = defenders.SelectMany(d => State.OpponentsOf(d).Contains(active)
                ? State.PermanentsControlledBy(d).Where(p => p.HasTextAbilities && p.Definition.OpponentsMustAttackYouWithOne).Select(_ => d) : Array.Empty<PlayerId>()).ToList(),
            Taxed = defenders.Where(d => AttackTax(d) is not null).ToList(),
        };
    }

    /// <summary>
    /// Restrictions that keep a creature from attacking a player and their planeswalkers alike, being about the defending
    /// player: "can't attack unless defending player controls an Island".
    /// </summary>
    /// <summary>"Can attack players who attacked you during their last turn as though it didn't have defender."</summary>
    private static bool AttacksDespiteDefenderSometimes(Card c) => c.HasTextAbilities && c.Definition.AttacksPlayersWhoAttackedYouDespiteDefender;

    private bool AttackForbiddenWithPlaneswalkers(Card attacker, PlayerId defender) =>
        attacker.CantAttackPlayersAndPlaneswalkers.Contains(defender) ||
        State.NextCombatRules.Any(r => r.Card == attacker.Id && r.Version == attacker.Version && r.Turn == State.TurnNumber && r.Protected == defender) ||
        AttackForbiddenByDefendingPlayer(attacker, defender);

    /// <summary>A creature that can't attack a battle this player protects: restrictions about the defending player, or defender (it could attack only the player).</summary>
    private bool BattleAttackForbidden(Card attacker, PlayerId protector) =>
        AttackForbiddenByDefendingPlayer(attacker, protector) || (attacker.Has(Keyword.Defender) && !attacker.Has(Keyword.CanAttackWithDefender));

    /// <summary>The battles a player protects (rule 310.8): creatures attack them with that player as the defending player.</summary>
    private IEnumerable<Card> BattlesProtectedBy(PlayerId player) =>
        State.Battlefield.Select(State.GetCard).Where(c => c.Is(CardType.Battle) && c.Protector == player);

    /// <summary>What is attacked (a permanent, if any) is a battle, not a planeswalker the defending player controls.</summary>
    private bool IsBattleAttack(PlayerId defender, CardId? attacked) =>
        attacked is { } id && State.GetCard(id) is var c && c.Is(CardType.Battle) && !(c.Is(CardType.Planeswalker) && c.Controller == defender);

    private bool AttackForbiddenByDefendingPlayer(Card attacker, PlayerId defender) =>
        // Defender lifted only against players who attacked its controller during their last turn (and never their planeswalkers' sake alone).
        (attacker.Has(Keyword.Defender) && !attacker.Has(Keyword.CanAttackWithDefender) && AttacksDespiteDefenderSometimes(attacker)
         && !State.GetPlayer(defender).PlayersAttackedDuringLastTurn.Contains(attacker.Controller)) ||
        (attacker.Definition.CantAttackUnlessDefenderPoisoned && attacker.HasTextAbilities && State.GetPlayer(defender).Poison == 0) ||
        (attacker.Definition.CantAttackUnlessDefenderGraveyard is > 0 and var yard && attacker.HasTextAbilities && State.GetPlayer(defender).Graveyard.Count < yard) ||
        attacker.Definition.CantAttackUnlessDefenderControls is { } needed && attacker.HasTextAbilities
        && !State.PermanentsControlledBy(defender).Any(p => Matches(needed with { Controller = Abilities.ControllerFilter.Any }, p, defender, attacker, attacker.Controller));

    /// <summary>
    /// The total cost to attack <paramref name="defender"/> (or <paramref name="planeswalker"/>, one they control) with one creature, or null
    /// when that attack is free. Some taxes are only on attacking the player ("creatures can't attack you unless …").
    /// </summary>
    private Mana.ManaCost? AttackTax(PlayerId defender, CardId? planeswalker = null, CardId? attacker = null)
    {
        var total = Mana.ManaCost.Zero;
        // A battle's protector isn't being attacked: only what the creature itself costs to attack.
        if (IsBattleAttack(defender, planeswalker))
            return attacker is { } alone && AttackOrBlockCostOf(State.GetCard(alone)) is > 0 and var own ? total.PlusGeneric(own) : null;
        foreach (var c in State.PermanentsControlledBy(defender))
            if (c.Definition.AttackTax is { } tax && c.HasTextAbilities && (c.Definition.AttackTaxIf is not { } cond || Holds(cond, defender, c))
                && !(planeswalker is not null && c.Definition.AttackTaxPlayerOnly)
                && (c.Definition.AttackTaxFilter is not { } only || attacker is not { } who || Matches(only, State.GetCard(who), State.GetCard(who).Controller, c, defender))) total = total.Plus(tax);
            else if (c.Definition.AttackTaxFrom is { } taxFrom && c.HasTextAbilities && !(planeswalker is not null && c.Definition.AttackTaxPlayerOnly))
                total = total.PlusGeneric(Math.Max(0, Eval(taxFrom, new EffectContext(defender, c, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))));
        // "Until your next turn, creatures can't attack you unless their controller pays {2} for each of those creatures" (the player only, unless it says planeswalkers too).
        foreach (var temporary in State.AttackTaxesUntilNextTurn.Where(t => t.Protected == defender && (planeswalker is null || t.PlaneswalkersToo))) total = total.Plus(temporary.Tax);
        if (attacker is { } one) total = total.PlusGeneric(AttackerTax(defender, State.GetCard(one)));
        return total.ManaValue > 0 ? total : null;
    }

    /// <summary>The part of attacking <paramref name="defender"/> (or a planeswalker they control) that depends on the creature: {X} for each permanent saying "unless its controller pays {X}, where X is the number of counters on that creature".</summary>
    private int AttackerTax(PlayerId defender, Card attacker) =>
        (attacker.Counters.Values.Sum() is var counters and > 0
            ? State.PermanentsControlledBy(defender).Count(c => c.HasTextAbilities && c.Definition.AttackTaxPerCounter) * counters
            : 0)
        // "This creature can't attack or block unless you pay {2}."
        + AttackOrBlockCostOf(attacker);

    /// <summary>The creatures of the player whose attacks cost something of their own (<see cref="AttackerTax"/>).</summary>
    private IReadOnlyList<AttackerTaxView> AttackerTaxesFor(PlayerId player) =>
        State.PermanentsControlledBy(player).Where(c => c.IsCreature)
            .SelectMany(c => State.OpponentsOf(player).Select(d => new AttackerTaxView(c.Id, d, AttackerTax(d, c))))
            .Where(t => t.Generic > 0).ToList();

    /// <summary>The generic mana the player can pay now, up to 30 (what attack costs of single creatures can add up to).</summary>
    private int GenericBudget(PlayerId player)
    {
        int n = 0;
        while (n < 30 && Payable(player, new Mana.ManaCost(n + 1, Array.Empty<Mana.ManaType>()), null)) n++;
        return n;
    }

    /// <summary>What attacking each opponent costs the player, and how many creatures they can pay for now.</summary>
    private IReadOnlyList<AttackTaxView> AttackTaxesFor(PlayerId player)
    {
        var result = new List<AttackTaxView>();
        foreach (var defender in State.OpponentsOf(player))
        {
            if (AttackTax(defender) is not { } tax) continue;
            int n = 0;
            var cost = Mana.ManaCost.Zero;
            while (n < 30 && Payable(player, cost.Plus(tax), null)) { cost = cost.Plus(tax); n++; }
            result.Add(new AttackTaxView(defender, tax.ToString(), n));
        }
        return result;
    }

    private bool CanAttack(Card c) =>
        c.IsCreature && !c.Tapped && !c.IsSummoningSick && (!c.Has(Keyword.Defender) || c.Has(Keyword.CanAttackWithDefender) || AttacksDespiteDefenderSometimes(c))
        && !c.Has(Keyword.CantAttack)
        && !State.OnlyMayAttackThisTurn.Any(only => only.Turn == State.TurnNumber && (only.Card != c.Id || only.Version != c.Version)) // "other creatures can't attack this turn"
        && !State.CreaturesCantAttackThisCombat.Contains((c.Id, c.Version, State.CombatSerial))
        && !AttackForbiddenByCasting(c.Controller)
        && (AttackReturnOf(c) is not { } returned || AttackReturnOptions(c, returned).Any()) // a cost that can't be paid
        && State.GetPlayer(c.Controller).CantAttackTurn != State.TurnNumber // "they can't attack this turn"
        // "Only land creatures can attack during that combat phase."
        && (_combatAttackers is not { } onlyAttackers || Matches(onlyAttackers, c, c.Controller, null, c.Controller))
        // "Creatures with power greater than the number of cards in your hand can't attack" (the permanent's controller's hand).
        && !State.Battlefield.Select(State.GetCard).Any(b => b.Definition.CantAttackIfPowerAboveHandSize && b.HasTextAbilities && c.Power > State.GetPlayer(b.Controller).Hand.Count);

    /// <summary>Evasion: flying can only be blocked by flying or reach (702.9b); "can't be blocked by ..." restrictions.</summary>
    private bool CanBlock(Card blocker, Card attacker) =>
        !blocker.Has(Keyword.CantBlock) && !blocker.Has(Keyword.Decayed) && !attacker.Has(Keyword.CantBeBlocked) && !ProtectedFrom(attacker, blocker)
        && (!attacker.Has(Keyword.Flying) || blocker.Has(Keyword.Flying) || blocker.Has(Keyword.Reach)
            || (blocker.HasTextAbilities && blocker.Definition.BlocksAsThoughReach is { } asReach && Matches(asReach, attacker, attacker.Controller, blocker, blocker.Controller)))
        && (!blocker.Has(Keyword.CanBlockOnlyFlyers) || attacker.Has(Keyword.Flying)) // "can block only creatures with flying"
        && attacker.Has(Keyword.Shadow) == blocker.Has(Keyword.Shadow) // shadow (702.28b)
        // "Creatures your opponents control without flying or reach can't block creatures with power 2 or less."
        && !(attacker.Power <= 2 && !blocker.Has(Keyword.Flying) && !blocker.Has(Keyword.Reach)
             && State.Battlefield.Select(State.GetCard).Any(p => p.HasTextAbilities && p.Definition.OpponentsGroundCantBlockSmall && State.OpponentsOf(p.Controller).Contains(blocker.Controller)))
        // "Your opponents can't block with creatures with even mana values."
        && !State.Battlefield.Select(State.GetCard).Any(p => p.HasTextAbilities && p.Definition.OpponentsCantBlockWith is { } unfit && State.OpponentsOf(p.Controller).Contains(blocker.Controller)
             && Matches(unfit with { Controller = Abilities.ControllerFilter.Any }, blocker, blocker.Controller, p, p.Controller))
        && !attacker.UnblockableBy.Contains(blocker.Controller)
        && !State.CantBlockThisCombat.Contains((blocker.Id, blocker.Version, State.CombatSerial))
        && !blocker.CantBlockCreaturesOf.Contains(attacker.Controller) // "creatures with flying can't block creatures you control"
        && !(State.Combat?.Unblockable.Contains((attacker.Id, attacker.Version)) ?? false)
        && !State.CantBeBlockedThisTurn.Any(r => r.Turn == State.TurnNumber && Matches(r.Filter with { Controller = Abilities.ControllerFilter.Any }, attacker, attacker.Controller, null, r.Controller))
        && !(attacker.Definition.CantBeBlockedIfDefenderControls is { } given && attacker.HasTextAbilities
             && State.PermanentsControlledBy(blocker.Controller).Any(p => Matches(given with { Controller = Abilities.ControllerFilter.Any }, p, p.Controller, attacker, attacker.Controller)))
        && !State.CantBlockThisTurn.Any(r => r.Turn == State.TurnNumber && Matches(r.Filter with { Controller = Abilities.ControllerFilter.Any }, blocker, blocker.Controller, null, r.Controller))
        && !State.CantBlockSourceThisTurn.Any(r => r.Turn == State.TurnNumber && r.Blocker == blocker.Id && r.BlockerVersion == blocker.Version && r.Attacker == attacker.Id && r.AttackerVersion == attacker.Version)
        && !Landwalks.Any(w => attacker.Has(w.Keyword) && State.PermanentsControlledBy(blocker.Controller).Any(c => c.Is(CardType.Land) && c.HasSubtype(w.Land)))
        && !attacker.GrantedLandwalks.Any(t => State.PermanentsControlledBy(blocker.Controller).Any(c => c.Is(CardType.Land) && c.HasSubtype(t)))
        && !(attacker.Has(Keyword.NonbasicLandwalk) && State.PermanentsControlledBy(blocker.Controller).Any(c => c.Is(CardType.Land) && (c.Supertypes & Supertype.Basic) == 0))
        && !(attacker.Has(Keyword.ArtifactLandwalk) && State.PermanentsControlledBy(blocker.Controller).Any(c => c.Is(CardType.Land) && c.Is(CardType.Artifact)))
        && !(IsRingBearer(attacker, 1) && blocker.Power > attacker.Power) // the Ring, level 1
        && !(attacker.Has(Keyword.Horsemanship) && !blocker.Has(Keyword.Horsemanship)) // horsemanship (702.31b)
        && !(attacker.Has(Keyword.Skulk) && blocker.Power > attacker.Power) // skulk (702.118)
        && !(attacker.Has(Keyword.Intimidate) && !blocker.Is(CardType.Artifact) && !blocker.Colors.Intersect(attacker.Colors).Any()) // intimidate (702.13b)
        && !(attacker.Has(Keyword.Fear) && !blocker.Is(CardType.Artifact) && !blocker.Colors.Contains("B")) // fear (702.36b)
        && !(attacker.Definition.CantBeBlockedBy is { } restriction && attacker.HasTextAbilities
             && Matches(restriction with { Controller = Abilities.ControllerFilter.Any }, blocker, blocker.Controller, attacker, attacker.Controller))
        // "Can't be blocked by creatures with power 2 or less" / "can't be blocked except by Spirits" from an effect.
        && !attacker.BlockRestrictions.Any(r => Matches(r with { Controller = Abilities.ControllerFilter.Any }, blocker, blocker.Controller, attacker, attacker.Controller))
        && !blocker.CantBlockMatching.Any(r => Matches(r with { Controller = Abilities.ControllerFilter.Any }, attacker, attacker.Controller, blocker, blocker.Controller));

    private static readonly (Keyword Keyword, string Land)[] Landwalks =
    {
        (Keyword.Islandwalk, "Island"), (Keyword.Swampwalk, "Swamp"), (Keyword.Forestwalk, "Forest"), (Keyword.Mountainwalk, "Mountain"), (Keyword.Plainswalk, "Plains"), (Keyword.Desertwalk, "Desert"),
    };

    /// <summary>
    /// The life a player loses from damage: "If you control a creature, damage that would reduce your life total to less than 1
    /// reduces it to 1 instead" (a replacement on the result of the damage, which is still dealt in full).
    /// </summary>
    private int LifeLostToDamage(PlayerId playerId, int amount)
    {
        var player = State.GetPlayer(playerId);
        // "As long as you have 7 or more life, damage that would reduce your life total to less than 7 reduces it to 7 instead."
        int floor = State.PermanentsControlledBy(playerId).Where(c => c.HasTextAbilities && c.Definition.DamageCantReduceYourLifeBelow is > 0 and var least && player.Life >= least)
            .Select(c => c.Definition.DamageCantReduceYourLifeBelow).DefaultIfEmpty(0).Max();
        if (floor > 0 && player.Life - amount < floor) return player.Life - floor;
        if (player.Life - amount < 1 && Has(playerId, Cards.Replacements.DamageCantReduceYourLifeBelowOne)
            && State.PermanentsControlledBy(playerId).Any(c => c.IsCreature))
            return Math.Max(0, player.Life - 1);
        if (player.Life - amount < 1 && player.DamageCantReduceLifeBelowOneTurn == State.TurnNumber) return Math.Max(0, player.Life - 1);
        return amount;
    }

    /// <summary>Whether a player can't lose the game now (and so whether an opponent can't win against them).</summary>
    private bool CantLose(PlayerId player) =>
        Has(player, Cards.Replacements.YouCantLose) || EmblemKeepsFromLosing(player) || State.GetPlayer(player).CantLoseGameTurn == State.TurnNumber
        || State.OpponentsOf(player).Any(o => Has(o, Cards.Replacements.OpponentsCantLoseYouCantWin));

    /// <summary>"You can't win the game": a permanent saying so, or an opponent's "your opponents can't win the game (this turn)".</summary>
    private bool CantWin(PlayerId player) =>
        Has(player, Cards.Replacements.OpponentsCantLoseYouCantWin)
        // "Your opponents can't win the game": any opponent saying so stops the win.
        || State.OpponentsOf(player).Any(o => Has(o, Cards.Replacements.YouCantLose) || EmblemKeepsFromLosing(o) || State.GetPlayer(o).CantLoseGameTurn == State.TurnNumber);

    /// <summary>Whether the creature is its controller's Ring-bearer and the Ring has tempted them at least <paramref name="level"/> times.</summary>
    private bool IsRingBearer(Card card, int level) =>
        State.GetPlayer(card.Controller) is { RingBearer: { } bearer } p && bearer.Card == card.Id && bearer.Version == card.Version && p.RingLevel >= level;

    /// <summary>The combat damage a creature assigns: its power, or its toughness when it says so (rule 510.1c).</summary>
    private int CombatDamageOf(Card creature) =>
        State.NoCombatDamageThisCombat.Contains((creature.Id, creature.Version, State.CombatSerial)) ? 0 // "assigns no combat damage this combat"
        : creature.Has(Keyword.AssignsDamageByToughness)
        || (creature.Toughness > creature.Power && State.GetPlayer(creature.Controller).ToughnessAboveAssignsTurn == State.TurnNumber) ? creature.Toughness
        : creature.Power < 0 && creature.Has(Keyword.AssignsNegativePowerAsPositive) ? -creature.Power : creature.Power;

    /// <summary>Fewest creatures that can block it: two with menace, or more ("except by three or more creatures").</summary>
    private int MinimumBlockersOf(Card attacker, PlayerId defender) => Math.Max(Math.Max(attacker.GrantedMinimumBlockers, attacker.Has(Keyword.Menace) ? 2 : 1), !attacker.HasTextAbilities ? 0
        // "Can't be blocked unless all creatures defending player controls block it": tapped ones count too, so then it can't be blocked.
        : attacker.Definition.CantBeBlockedUnlessAllBlock ? Math.Max(attacker.Definition.MinimumBlockers, State.PermanentsControlledBy(defender).Count(c => c.IsCreature))
        : attacker.Definition.MinimumBlockers);

    /// <summary>The defending player being asked for blocks, as an index in turn order (where a copy resumes).</summary>
    private int _blockingDefender;

    /// <param name="resume">A copy asks again the defender it was copied at; those before it have declared their blocks.</param>
    private async Task DeclareBlockersAsync(bool resume = false)
    {
        var combat = State.Combat!;
        var defenders = State.ApnapOrder().ToList();
        for (int index = resume ? _blockingDefender : 0; index < defenders.Count; index++)
        {
            _blockingDefender = index;
            var defender = defenders[index];
            var attackers = combat.Attacks.Where(a => a.Defender == defender).Select(a => State.GetCard(a.Attacker)).ToList();
            if (attackers.Count == 0) continue;
            var blockers = State.PermanentsControlledBy(defender).Where(c => c.IsCreature && !c.Tapped).ToList();
            var canBlock = blockers.ToDictionary(
                b => b.Id,
                b => (IReadOnlyList<CardId>)attackers.Where(a => CanBlock(b, a)).Select(a => a.Id).ToList());
            var possible = blockers.Where(b => canBlock[b.Id].Count > 0).Select(b => b.Id).ToList();
            if (possible.Count == 0) continue;
            // "No more than one creature can block each combat", whoever controls it.
            bool oneBlocker = WithApexRule(null, r => r.OneBlockerEachCombat).Any();
            if (oneBlocker && combat.Attacks.Any(a => a.Blockers.Count > 0)) continue;

            var request = new BlockRequest(
                attackers.Select(a => a.Id).ToList(),
                possible,
                canBlock.Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value),
                attackers.Where(a => MinimumBlockersOf(a, defender) > 1).ToDictionary(a => a.Id, a => MinimumBlockersOf(a, defender))) // menace, 702.111b
            {
                MustBeBlocked = attackers.Where(a => a.Has(Keyword.MustBeBlocked)).Select(a => a.Id).ToList(),
                MustBeBlockedBy = attackers.SelectMany(a => a.BlockDemands.Select(d => new BlockDemand(a.Id, possible.Where(b => canBlock[b].Contains(a.Id)
                    && Matches(d with { Controller = Abilities.ControllerFilter.Any }, State.GetCard(b), defender, a, a.Controller)).ToList()))).Where(d => d.Blockers.Count > 0).ToList(),
                MaximumBlockers = attackers.Where(a => a.Has(Keyword.CantBeBlockedByMoreThanOne)).ToDictionary(a => a.Id, _ => 1),
                Lures = attackers.Where(a => a.Has(Keyword.Lure)).Select(a => a.Id).ToList(),                          // 509.1c
                CanBlockAny = possible.Where(id => State.GetCard(id).Has(Keyword.CanBlockAnyNumber)).ToList(),         // 509.1a
                CanBlockAdditional = possible.Where(id => State.GetCard(id).Has(Keyword.CanBlockAdditional)).ToList(), // 509.1a
                ExtraBlocks = possible.Select(State.GetCard).Select(c => (c.Id, Extra: (c.Has(Keyword.CanBlockAdditionalNinetyNine) ? 99 : 0) + (c.Has(Keyword.CanBlockAdditionalSeven) ? 7 : 0)
                        + (c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.BlocksAdditionalPerEquipment) != 0
                            ? State.Battlefield.Select(State.GetCard).Count(e => e.AttachedTo == c.Id && e.HasSubtype("Equipment")) : 0)))
                    .Where(x => x.Extra > 0).Select(x => new ExtraBlock(x.Id, x.Extra)).ToList(),
                CantBlockAlone = possible.Where(id => State.GetCard(id).Has(Keyword.CantBlockAlone)).ToList(),         // 506.5
                MustBlock = possible.Where(id => State.GetCard(id).Has(Keyword.BlocksEachCombat) || State.BlocksThisCombat.Contains((id, State.GetCard(id).Version, State.CombatSerial)) || AllCreaturesBlock() || BlocksForcedFor(defender) is not null).ToList(), // 509.1c
                OneBlockingCreature = oneBlocker || State.OneBlockerThisCombat.Any(o => o.Player == defender && o.Combat == State.CombatSerial),
                MustBlockPairs = State.BlockRequirementsThisCombat.Where(r => (r.Combat == State.CombatSerial || r.Combat == -State.TurnNumber) && possible.Contains(r.Blocker)
                        && State.GetCard(r.Blocker).Version == r.BlockerVersion && attackers.Any(a => a.Id == r.Attacker && a.Version == r.AttackerVersion))
                    .Select(r => new BlockDeclaration(r.Blocker, r.Attacker)).ToList(),
            };
            request = WithBlockTax(request, defender);

            var declared = WithBandBlocks(combat, await DeclarePaidBlocksAsync(defender, request));

            var newlyBlocked = new List<CardId>();
            BeginSimultaneous(); // the blocks are declared at the same time: "one or more" triggers see them once
            foreach (var b in declared)
            {
                var attack = combat.FindAttack(b.Attacker)!;
                attack.Blockers.Add(b.Blocker);
                attack.BlockedBy.Add(b.Blocker);
                if (!attack.IsBlocked) newlyBlocked.Add(b.Attacker);
                attack.IsBlocked = true;
                State.BlocksThisTurn.Add((b.Blocker, State.GetCard(b.Blocker).Version, b.Attacker, State.GetCard(b.Attacker).Version));
                combat.Blocked.Add((b.Blocker, State.GetCard(b.Blocker).Version));
                Emit(new BlockerDeclared(b.Blocker, b.Attacker));
                // "Whenever equipped creature blocks or becomes blocked by a creature": once for each creature on the other side.
                foreach (var (equippedOne, other) in new[] { (b.Blocker, b.Attacker), (b.Attacker, b.Blocker) })
                    foreach (var equipment in State.Battlefield.Select(State.GetCard).Where(e => e.AttachedTo == equippedOne).ToList())
                        Queue(equipment.Id, Abilities.TriggerEvent.EquippedBlocksOrBecomesBlocked, equipment.Controller,
                            new TriggerInfo(other, State.GetCard(other).Version, State.GetCard(other).Controller));
                foreach (var equipment in State.Battlefield.Select(State.GetCard).Where(e => e.AttachedTo == b.Blocker).ToList())
                    Queue(equipment.Id, Abilities.TriggerEvent.EquippedBlocksCreature, equipment.Controller,
                        new TriggerInfo(b.Attacker, State.GetCard(b.Attacker).Version, State.GetCard(b.Attacker).Controller));
                foreach (var equipment in State.Battlefield.Select(State.GetCard).Where(e => e.AttachedTo == b.Attacker).ToList())
                    Queue(equipment.Id, Abilities.TriggerEvent.EquippedBecomesBlockedByCreature, equipment.Controller,
                        new TriggerInfo(b.Blocker, State.GetCard(b.Blocker).Version, State.GetCard(b.Blocker).Controller));
                // "Whenever this creature blocks or becomes blocked by a creature" / "blocks a creature": once per creature on the
                // other side, about that creature (rule 509.3d, 509.3f).
                foreach (var (self, other) in new[] { (b.Blocker, b.Attacker), (b.Attacker, b.Blocker) })
                    Queue(self, Abilities.TriggerEvent.BlocksOrBecomesBlockedByCreature, State.GetCard(self).Controller,
                        new TriggerInfo(other, State.GetCard(other).Version, State.GetCard(other).Controller));
                Queue(b.Attacker, Abilities.TriggerEvent.BecomesBlockedByCreature, State.GetCard(b.Attacker).Controller,
                    new TriggerInfo(b.Blocker, State.GetCard(b.Blocker).Version, State.GetCard(b.Blocker).Controller));
                Queue(b.Blocker, Abilities.TriggerEvent.BlocksCreature, State.GetCard(b.Blocker).Controller,
                    new TriggerInfo(b.Attacker, State.GetCard(b.Attacker).Version, State.GetCard(b.Attacker).Controller));
                // The Ring, level 3: the blocker's controller sacrifices it at end of combat.
                if (IsRingBearer(State.GetCard(b.Attacker), 3)) State.SacrificeAtEndOfCombat.Add((b.Blocker, State.GetCard(b.Blocker).Version));
            }
            EndSimultaneous();
            foreach (var attacker in newlyBlocked)
            {
                Queue(attacker, Abilities.TriggerEvent.BecomesBlocked, State.GetCard(attacker).Controller);
                Queue(attacker, Abilities.TriggerEvent.BlocksOrBecomesBlocked, State.GetCard(attacker).Controller);
                QueueCreatureBecameBlocked(State.GetCard(attacker));
                // "Whenever equipped creature becomes blocked": once, about that creature.
                foreach (var equipment in State.Battlefield.Select(State.GetCard).Where(e => e.AttachedTo == attacker).ToList())
                    Queue(equipment.Id, Abilities.TriggerEvent.EquippedBecomesBlocked, equipment.Controller,
                        new TriggerInfo(attacker, State.GetCard(attacker).Version, State.GetCard(attacker).Controller));
            }
            // "When enchanted creature blocks": once however many creatures it blocks.
            foreach (var blocker in declared.Select(b => b.Blocker).Distinct())
                foreach (var aura in State.Battlefield.Select(State.GetCard).Where(e => e.AttachedTo == blocker).ToList())
                    Queue(aura.Id, Abilities.TriggerEvent.AttachedBlocks, aura.Controller, new TriggerInfo(blocker, State.GetCard(blocker).Version, State.GetCard(blocker).Controller));
        }
        QueueUnblockedByOpponent(combat);
    }

    private bool CombatHasFirstStrike() =>
        State.Combat!.Attacks.SelectMany(a => a.Blockers.Prepend(a.Attacker))
            .Select(State.GetCard)
            .Any(c => c.Zone == Zone.Battlefield && (c.Has(Keyword.FirstStrike) || c.Has(Keyword.DoubleStrike)));

    /// <summary>Whether a creature deals damage in the current combat damage pass (rule 510.4).</summary>
    private bool DealsDamageNow(Card c) => _damagePass switch
    {
        DamagePass.FirstStrike => c.Has(Keyword.FirstStrike) || c.Has(Keyword.DoubleStrike),
        DamagePass.Regular => !_firstStrikers.Contains(c.Id) || c.Has(Keyword.DoubleStrike),
        _ => true,
    };

    /// <summary>
    /// Combat damage (rule 510). Unblocked attackers hit the player they attack; blocked attackers divide damage
    /// among blockers (asking their controller when there is a real choice); everything is dealt at once.
    /// </summary>
    private async Task DealCombatDamageAsync()
    {
        var combat = State.Combat!;
        if (_damagePass == DamagePass.FirstStrike)
        {
            _firstStrikers.Clear();
            foreach (var c in combat.Attacks.SelectMany(a => a.Blockers.Prepend(a.Attacker)).Select(State.GetCard))
                if (c.Has(Keyword.FirstStrike) || c.Has(Keyword.DoubleStrike)) _firstStrikers.Add(c.Id);
        }

        var toCards = new List<(Card Source, Card Target, int Amount)>();
        var toPlayers = new List<(Card Source, PlayerId Target, int Amount)>();
        // Damage to the attacked player, or to the attacked planeswalker if there is one (still there, rule 506.4c).
        void ToDefender(Card attacker, AttackInfo attack, int amount)
        {
            if (attack.Planeswalker is not { } pw) toPlayers.Add((attacker, attack.Defender, amount));
            else if (State.GetCard(pw) is { Zone: Zone.Battlefield } walker && (walker.Is(CardType.Planeswalker) || walker.Is(CardType.Battle))) toCards.Add((attacker, walker, amount));
        }

        // 510.1: attackers assign first (the attacking player's choices), then blockers.
        foreach (var attack in combat.Attacks)
        {
            var attacker = State.GetCard(attack.Attacker);
            if (attacker.Zone != Zone.Battlefield || !DealsDamageNow(attacker)) continue;
            int power = CombatDamageOf(attacker);
            if (power <= 0) continue;

            // Trample over planeswalkers attacking a planeswalker (702.19c-e): lethal damage to its blockers, then to the
            // planeswalker (its loyalty), and the rest may go to the planeswalker's controller, blocked or not.
            if (attacker.Has(Keyword.TrampleOverPlaneswalkers) && attack.Planeswalker is { } attackedWalker
                && State.GetCard(attackedWalker) is { Zone: Zone.Battlefield } walkerCard && walkerCard.Is(CardType.Planeswalker))
            {
                bool asUnblocked = attack.IsBlocked && attacker.Has(Keyword.MayAssignDamageAsThoughUnblocked)
                    && await ControllerOf(attacker.Controller).ChooseYesNoAsync(ViewFor(attacker.Controller),
                        new YesNoRequest($"Have {attacker.Name} assign its combat damage as though it weren't blocked?", attacker.Id));
                var recipients = attack.IsBlocked && !asUnblocked ? attack.Blockers.Select(State.GetCard).Where(b => b.Zone == Zone.Battlefield).ToList() : new List<Card>();
                recipients.Add(walkerCard);
                var split = await AssignDamageAsync(attacker, walkerCard.Controller, recipients, power, trample: true);
                foreach (var (recipientId, amount) in split.ToBlockers)
                    if (amount > 0) toCards.Add((attacker, State.GetCard(recipientId), amount));
                if (split.ToPlayer > 0) toPlayers.Add((attacker, walkerCard.Controller, split.ToPlayer));
                continue;
            }

            if (!attack.IsBlocked)
            {
                ToDefender(attacker, attack, power);
                continue;
            }

            // "May have it assign its combat damage as though it weren't blocked": all of it to the player or planeswalker it attacks (510.1c).
            if (attacker.Has(Keyword.MayAssignDamageAsThoughUnblocked) && await ControllerOf(attacker.Controller).ChooseYesNoAsync(ViewFor(attacker.Controller),
                    new YesNoRequest($"Have {attacker.Name} assign its combat damage as though it weren't blocked?", attacker.Id)))
            {
                ToDefender(attacker, attack, power);
                continue;
            }
            var blockers = attack.Blockers.Select(State.GetCard).Where(b => b.Zone == Zone.Battlefield).ToList();
            bool trample = attacker.Has(Keyword.Trample) || attacker.Has(Keyword.TrampleOverPlaneswalkers);
            if (blockers.Count == 0)
            {
                // Blocked but every blocker is gone: only trample still deals damage (702.19e).
                if (trample) ToDefender(attacker, attack, power);
                continue;
            }

            var assignment = await AssignDamageAsync(attacker, attack.Defender, blockers, power, trample);
            foreach (var (blockerId, amount) in assignment.ToBlockers)
                if (amount > 0) toCards.Add((attacker, State.GetCard(blockerId), amount));
            if (assignment.ToPlayer > 0) ToDefender(attacker, attack, assignment.ToPlayer);
        }

        // Blockers assign next (510.1d): all of it to the attacker it blocks, or divided as its controller chooses among the
        // attackers it blocks when it blocks several ("can block any number of creatures").
        foreach (var blockerId in combat.Attacks.SelectMany(a => a.Blockers).Distinct().ToList())
        {
            var blocker = State.GetCard(blockerId);
            int damage = CombatDamageOf(blocker);
            if (blocker.Zone != Zone.Battlefield || damage <= 0 || !DealsDamageNow(blocker)) continue;
            var blocked = combat.Attacks.Where(a => a.Blockers.Contains(blockerId)).Select(a => State.GetCard(a.Attacker))
                .Where(a => a.Zone == Zone.Battlefield).ToList();
            if (blocked.Count == 0) continue;
            if (blocked.Count == 1)
            {
                toCards.Add((blocker, blocked[0], damage));
                continue;
            }
            var split = await AssignBlockerDamageAsync(blocker, blocked, damage);
            foreach (var (attackerId, amount) in split.ToBlockers)
                if (amount > 0) toCards.Add((blocker, State.GetCard(attackerId), amount));
        }

        // All combat damage is dealt simultaneously (rule 510.2).
        BeginCombatDamage();
        BeginSimultaneous(); // all combat damage is one event: "one or more" triggers see it once (rule 510.2)
        var lifeGained = new Dictionary<PlayerId, int>();
        await DealDamageEventAsync(toCards.Select(d => new DamagePart(d.Source, d.Target, null, d.Amount, true))
            .Concat(toPlayers.Select(d => new DamagePart(d.Source, null, d.Target, d.Amount, true))).ToList(), lifeGained);
        foreach (var (player, amount) in lifeGained) await GainLifeAsync(player, amount); // lifelink (702.15b)
        EndCombatDamage();
        EndSimultaneous();
    }

    private async Task<DamageAssignment> AssignDamageAsync(Card attacker, PlayerId defender, List<Card> blockers, int power, bool trample)
    {
        var lethal = blockers.ToDictionary(b => b.Id, b => LethalDamage(b, attacker));
        // "If an attacking creature is being blocked by a creature with banding, the defending player (rather than the active player) divides
        // that attacking creature's combat damage" (rule 702.22j).
        var chooser = blockers.FirstOrDefault(b => b.Has(Keyword.Banding)) is { } bander ? bander.Controller : attacker.Controller;
        var suggested = chooser == attacker.Controller ? SuggestDamage(power, blockers, lethal, trample) : SuggestDamageAgainst(power, blockers, lethal);

        bool hasChoice = blockers.Count > 1 || (trample && power > lethal.Values.Sum());
        if (!hasChoice) return suggested;

        var request = new DamageAssignmentRequest(attacker.Id, power, blockers.Select(b => b.Id).ToList(), lethal, trample, defender, suggested);
        var assignment = await ControllerOf(chooser).AssignCombatDamageAsync(ViewFor(chooser), request);
        Require(assignment.ToBlockers.Keys.All(lethal.ContainsKey), "Damage can only be assigned to blocking creatures.");
        Require(assignment.ToBlockers.Values.All(v => v >= 0) && assignment.ToPlayer >= 0, "Damage amounts cannot be negative.");
        Require(assignment.Total == power, $"Must assign exactly {power} damage.");
        Require(assignment.ToPlayer == 0 || trample, "Only trample can assign damage to the player.");
        Require(assignment.ToPlayer == 0 || lethal.All(kv => assignment.ToBlockers.GetValueOrDefault(kv.Key) >= kv.Value),
            "Trample: every blocker must be assigned lethal damage before the player.");
        return assignment;
    }

    /// <summary>A creature blocking several attackers divides its combat damage among them as its controller chooses (510.1d).</summary>
    private async Task<DamageAssignment> AssignBlockerDamageAsync(Card blocker, List<Card> attackers, int power)
    {
        var lethal = attackers.ToDictionary(a => a.Id, a => LethalDamage(a, blocker));
        // "If a blocking creature is blocking a creature with banding, the active player (rather than the defending player) divides that
        // blocking creature's combat damage" (rule 702.22k).
        var chooser = attackers.FirstOrDefault(a => a.Has(Keyword.Banding)) is { } bander ? bander.Controller : blocker.Controller;
        var suggested = chooser == blocker.Controller ? SuggestDamage(power, attackers, lethal, trample: false) : SuggestDamageAgainst(power, attackers, lethal);
        var request = new DamageAssignmentRequest(blocker.Id, power, attackers.Select(a => a.Id).ToList(), lethal, false, blocker.Controller, suggested)
        {
            ByBlocker = true,
        };
        var assignment = await ControllerOf(chooser).AssignCombatDamageAsync(ViewFor(chooser), request);
        Require(assignment.ToBlockers.Keys.All(lethal.ContainsKey), "Damage can only be assigned to creatures it blocks.");
        Require(assignment.ToBlockers.Values.All(v => v >= 0) && assignment.ToPlayer == 0, "Damage amounts cannot be negative.");
        Require(assignment.Total == power, $"Must assign exactly {power} damage.");
        return assignment;
    }

    /// <summary>Lethal damage for a blocker: what's left of its toughness, or 1 against deathtouch (702.2c).</summary>
    private int LethalDamage(Card blocker, Card source)
    {
        // A planeswalker in a trample-over-planeswalkers assignment: lethal damage is its loyalty (deathtouch doesn't apply).
        if (!blocker.IsCreature && blocker.Is(CardType.Planeswalker)) return blocker.CounterCount(Abilities.CounterKind.Loyalty);
        int remaining = Math.Max(0, LethalThreshold(blocker) - blocker.Damage);
        return source.Has(Keyword.Deathtouch) ? Math.Min(1, remaining) : remaining;
    }

    /// <summary>Lethal damage to each blocker in order, the rest to the player (trample) or the last blocker.</summary>
    /// <summary>
    /// The suggestion for a player dividing an opposing creature's damage among their own creatures (banding): all of it on the creature that
    /// survives it best, or on the least valuable one when none survives.
    /// </summary>
    private static DamageAssignment SuggestDamageAgainst(int power, IReadOnlyList<Card> creatures, IReadOnlyDictionary<CardId, int> lethal)
    {
        var target = creatures.Where(c => lethal[c.Id] > power).OrderByDescending(c => lethal[c.Id]).FirstOrDefault()
                     ?? creatures.OrderBy(c => c.Power + c.Toughness).ThenBy(c => c.ManaValue).First();
        return new DamageAssignment(creatures.ToDictionary(c => c.Id, c => c == target ? power : 0));
    }

    private static DamageAssignment SuggestDamage(int power, IReadOnlyList<Card> blockers, IReadOnlyDictionary<CardId, int> lethal, bool trample)
    {
        var split = new Dictionary<CardId, int>();
        foreach (var blocker in blockers)
        {
            int amount = Math.Min(power, lethal[blocker.Id]);
            split[blocker.Id] = amount;
            power -= amount;
        }
        if (power > 0 && trample) return new DamageAssignment(split, power);
        if (power > 0) split[blockers[^1].Id] += power;
        return new DamageAssignment(split);
    }

    /// <summary>
    /// A player pays life (rule 119.4). "If you would pay life while your library has at least that many cards in it, exile that many cards from
    /// the top of your library instead": a replacement of the payment (whether the player can pay is still decided by their life total).
    /// </summary>
    private void PayLife(PlayerId playerId, int amount)
    {
        if (amount <= 0) return;
        var player = State.GetPlayer(playerId);
        if (player.Library.Count >= amount && State.PermanentsControlledBy(playerId).Any(p => p.HasTextAbilities && p.Definition.PayLifeExilesLibraryInstead))
        {
            foreach (var id in player.Library.Take(amount).ToList()) MoveCard(id, Zone.Exile);
            return;
        }
        ChangeLife(playerId, -amount, paying: true);
        // "Whenever you pay life" (amount: that much).
        foreach (var card in PermanentsAndEmblemsOf(playerId).ToList()) Queue(card.Id, Abilities.TriggerEvent.YouPayLife, playerId, new TriggerInfo(Player: playerId, Amount: amount));
    }

    private void ChangeLife(PlayerId playerId, int delta, bool paying = false, CardId? causingSpell = null)
    {
        var player = State.GetPlayer(playerId);
        if (delta < 0 && player.CantLoseLifeNow(State.TurnNumber)) return; // "you can't lose life this turn"
        // "If an opponent would lose life during your turn, they lose twice that much life instead" (each such permanent doubles it again;
        // paying life is a cost, not changed by replacement effects).
        if (delta < 0 && !paying && State.OpponentsOf(State.ActivePlayer).Contains(playerId))
            foreach (var _ in State.PermanentsControlledBy(State.ActivePlayer).Where(c => c.HasTextAbilities && c.Definition.OpponentsLoseDoubleLifeDuringYourTurn))
                delta *= 2;
        if (player.LifeLocked) return; // "their life total can't change"
        int old = player.Life;
        if (delta < 0 && old + delta <= 0 && TransformsInsteadOfZeroLife(playerId) is { } angel) delta = angel - old;
        player.Life += delta;
        Emit(new LifeChanged(playerId, old, player.Life) { CausingSpell = causingSpell });
    }

    /// <summary>A planeswalker that "can't be attacked" now (attached to a creature, for one that says so).</summary>
    private bool CanBeAttacked(Card planeswalker) =>
        !(planeswalker.Definition.CantBeAttackedWhileAttached && planeswalker.HasTextAbilities && planeswalker.AttachedTo is { } host && State.GetCard(host) is { IsCreature: true });
}
