// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.Rules;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Engine;

public sealed partial class Game
{
    /// <summary>
    /// Priority round (rule 117): the active player acts first; when all players pass in succession the
    /// top of the stack resolves, or the step ends if the stack is empty.
    /// </summary>
    private async Task RunPriorityAsync()
    {
        // A copied game resumes here, asking the player who had priority (with the passes made before it).
        bool resuming = _resume == ResumePoint.Priority;
        _resume = ResumePoint.None;
        var player = resuming ? State.PriorityPlayer!.Value : State.ActivePlayer;
        if (!resuming)
        {
            _passesInARow = 0;
            _forcedResolutions.Clear();
            ForgetLoops();
        }

        while (true)
        {
            if (!resuming)
            {
                _ct.ThrowIfCancellationRequested();
                await SettleBeforePriorityAsync();
                if (State.IsGameOver || _endTurnRequested || _endCombatRequested) break;
                if (State.GetPlayer(player).HasLost) player = State.NextLivingPlayer(player);

                State.PriorityPlayer = player;
                Emit(new PriorityGiven(player));
                await RestInLoopAsync();
            }
            resuming = false;
            // A seat replaying a recorded game gives back an action that was legal in this same position: the legal
            // actions aren't worked out for it.
            var controller = _controllers[DeciderFor(player).Value];
            bool replaying = controller is IReplayingController { Replaying: true };
            // During a loop's shortcut the answer is known (see LoopAnswers).
            if (!LoopAnswers<PlayerAction>(player, AnswerKind.Action, a => a is PassPriority || GetLegalActions(player).Contains(a), out var action))
            {
                if (_loopRun is null) MarkLoop(player);
                var legal = replaying ? Array.Empty<PlayerAction>() : WithLoop(player, GetLegalActions(player));
                _waiting = ResumePoint.Priority; // a copy point (see Copy)
                try { action = await controller.ChooseActionAsync(ViewFor(player), legal); }
                finally { _waiting = ResumePoint.None; }
                if (!replaying) Require(legal.Contains(action), $"Illegal action {action} for {player}.");
                if (action is RepeatLoop loop)
                {
                    await ProposeLoopAsync(player, loop);
                    continue;
                }
                if (_loopRun is null) NoteAnswer(player, AnswerKind.Action, action);
                else LoopLetsPass(player, action);
            }

            if (action is PassPriority)
            {
                _passesInARow++;
                if (_passesInARow >= State.LivingPlayers.Count())
                {
                    if (State.Stack.Count == 0 || EndsInEndlessLoop()) break;
                    await ResolveTopOfStackAsync();
                    _passesInARow = 0;
                    player = State.ActivePlayer; // rule 117.3b
                }
                else
                {
                    player = State.NextLivingPlayer(player);
                }
                continue;
            }

            _forcedResolutions.Clear();
            if (await PerformAsync(player, action)) _passesInARow = 0; // rule 117.3c
        }
        EndLoop();
        State.PriorityPlayer = null;
    }

    /// <summary>
    /// State-based actions and pending triggers, repeated until neither applies (rule 117.5). A game mode sees what happened
    /// and makes its own checks after the state-based actions; when it changes anything they are checked again.
    /// </summary>
    private async Task SettleBeforePriorityAsync()
    {
        bool modeChanged;
        int modeRepeats = 0;
        do
        {
            await ResolveEnterChoicesAsync();
            await CheckStateBasedActionsAsync();
            if (State.IsGameOver) return;
            await OfferCommanderReturnsAsync();
            modeChanged = await DeliverModeEventsAsync();
            modeChanged |= await ModeCheckAsync();
            if (State.IsGameOver) return;
            if (modeChanged && ++modeRepeats == MaxModeRepeats) StopMode($"it changed the game {MaxModeRepeats} times in a row");
        }
        while (await PutPendingTriggersOnStackAsync() | modeChanged);
    }

    private static readonly string[] ColorNames = { "White", "Blue", "Black", "Red", "Green" };
    private static readonly string[] ColorLetters = { "W", "U", "B", "R", "G" };
    private static readonly string[] BasicLandTypes = { "Plains", "Island", "Swamp", "Mountain", "Forest" };

    /// <summary>Every land type (rule 205.3i): the basic ones, then the others.</summary>
    private static readonly string[] LandTypes = BasicLandTypes.Concat(new[] { "Cave", "Desert", "Gate", "Lair", "Locus", "Mine", "Planet", "Power-Plant", "Sphere", "Tower", "Town", "Urza's" }).ToArray();

    /// <summary>
    /// Riot instances a permanent has as it enters: its own, and one for each "nontoken creatures you control have riot" of its
    /// controller's permanents (rule 614.12: they apply to it as it enters).
    /// </summary>
    private int RiotInstances(Card card) =>
        card.GainedRiot + card.Definition.KeywordAbilities.Count(k => k == Keyword.Riot)
        + (card.IsCreature && !card.Definition.IsToken
            ? State.PermanentsControlledBy(card.Controller).Count(c => c.Id != card.Id && c.HasTextAbilities && c.Definition.NontokenCreaturesHaveRiot) : 0)
        + State.PermanentsControlledBy(card.Controller).Count(c => c.Id != card.Id && c.HasTextAbilities && c.Definition.OtherSubtypeHaveRiot is { } riotType && card.IsCreature && card.HasSubtype(riotType));

    /// <summary>Unleash instances it enters with: its own and "other Dogs you control have unleash" (rule 702.98b).</summary>
    private int UnleashInstances(Card card) =>
        card.Definition.KeywordAbilities.Count(k => k == Keyword.Unleash)
        + State.PermanentsControlledBy(card.Controller).Count(c => c.Id != card.Id && c.HasTextAbilities && c.Definition.OtherSubtypeHaveUnleash is { } dogs && card.HasSubtype(dogs));

    /// <summary>A permanent, a card or a token, whose controller chooses something as it enters (rule 614.12): a color, what it devours, riot …</summary>
    private bool ChoosesAsItEnters(Card card) => !card.EnteredWithoutItsRules && (
        card.Is(CardType.Battle) || card.Definition.ChooseOnEnter != EnterChoice.None || card.Definition.Devour > 0 || card.Definition.EntersRemovingCountersFrom is not null
        || RiotInstances(card) > 0 || card.Definition.EntersDiscardingForKeywordCounters is not null || UnleashInstances(card) > 0 || card.Definition.Amplify > 0
        || card.Definition.EntersRevealingForCounters is not null || card.Definition.EntersMayPay is not null
        || card.Definition.Precincts is { EntersMayReturn: not null } || card.Definition.Apex is { EntersWithCounterChoice: not null });

    /// <summary>"As this enters, choose a color / creature type" (rule 614.12), made before anything else happens.</summary>
    private async Task ResolveEnterChoicesAsync()
    {
        await EnterDeferredAsync();
        await ResolvePendingCountersAsync();
        await ChooseEnteredAttackersDefendersAsync();
        await ResolveAttachChoicesAsync();
        while (State.PendingEnterChoices.Count > 0)
        {
            var (id, version) = State.PendingEnterChoices[0];
            State.PendingEnterChoices.RemoveAt(0);
            var card = State.GetCard(id);
            if (card.Version != version || card.Zone != Zone.Battlefield) continue;
            var who = card.Controller;
            if (card.Is(CardType.Battle)) await ChooseProtectorAsync(card); // rule 310.8a, 310.11a
            await ChooseEnteringCountersAsync(card, who);
            // Riot (702.136a): a +1/+1 counter or haste, chosen as it enters; each instance is a separate choice (702.136b).
            for (int riot = RiotInstances(card); riot > 0; riot--)
            {
                bool counter = await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"Riot: {card.Name} enters with a +1/+1 counter? (No: it has haste.)", id));
                if (counter) PutCounters(card, CounterKind.PlusOnePlusOne, 1, who);
                else State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, new[] { Keyword.Haste }) { Timestamp = NewTimestamp() });
                Emit(new ChoiceMade(card.Id, counter ? "a +1/+1 counter" : "haste"));
            }
            // Unleash (702.98a): "You may have this permanent enter with an additional +1/+1 counter on it"; each instance is separate (702.98b).
            for (int unleash = UnleashInstances(card); unleash > 0; unleash--)
            {
                bool counter = await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"Unleash: {card.Name} enters with a +1/+1 counter? (It can't block while it has one.)", id));
                if (counter) PutCounters(card, CounterKind.PlusOnePlusOne, 1, who);
                Emit(new ChoiceMade(card.Id, counter ? "unleashed: a +1/+1 counter" : "not unleashed"));
            }
            // Amplify N (702.38a): reveal any number of cards from the hand that share a creature type with it; N +1/+1 counters for each.
            if (card.Definition.Amplify > 0)
            {
                var sharing = State.GetPlayer(who).Hand.Select(State.GetCard).Where(c => c.Definition.Types.HasFlag(CardType.Creature) || c.Definition.KeywordAbilities.Contains(Keyword.Changeling))
                    .Where(c => SharesCreatureType(c, card)).ToList();
                IReadOnlyList<CardId> shown = Array.Empty<CardId>();
                if (sharing.Count > 0)
                {
                    shown = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Amplify {card.Definition.Amplify}: reveal any number of cards sharing a creature type with {card.Name}", id,
                        sharing.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, sharing.Count, CardChoicePurpose.Keep));
                    Require(shown.Distinct().Count() == shown.Count && shown.All(s => sharing.Any(c => c.Id == s)), "Reveal among the listed cards.");
                }
                if (shown.Count > 0)
                {
                    Emit(new CardsRevealed(who, shown.ToList()));
                    PutCounters(card, CounterKind.PlusOnePlusOne, shown.Count * card.Definition.Amplify, who);
                }
                Emit(new ChoiceMade(card.Id, $"amplified with {shown.Count} card{(shown.Count == 1 ? "" : "s")}"));
            }
            if (card.Definition.EntersRevealingForCounters is { } revealing) await RevealForCountersAsync(card, who, revealing);
            if (card.Definition.EntersMayPay is { } mayPay) await EnterMayPayAsync(card, who, mayPay);
            if (card.Definition.Precincts is { EntersMayReturn: { } mayReturn }) await EnterMayReturnAsync(card, who, mayReturn.Filter, mayReturn.Counters);
            await ResolvePendingCountersAsync();
            if (card.Definition.ChooseOnEnter == EnterChoice.None && card.Definition.Devour == 0 && card.Definition.EntersRemovingCountersFrom is null
                && card.Definition.EntersDiscardingForKeywordCounters is null) continue;
            if (card.Definition.EntersDiscardingForKeywordCounters is { } discardFilter)
            {
                // "As this enters, discard any number of creature cards. It enters with a flying counter on it if a card discarded this way
                // has flying. The same is true for …" (the keywords read from the cards as they were in the hand).
                var discardable = State.GetPlayer(who).Hand.Select(State.GetCard).Where(c => Matches(discardFilter with { Controller = ControllerFilter.Any }, c, who, card, who)).ToList();
                IReadOnlyList<CardId> discarding = Array.Empty<CardId>();
                if (discardable.Count > 0)
                {
                    discarding = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"{card.Name}: discard any number of creature cards (a counter for each of their keywords)", id,
                        discardable.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, discardable.Count, CardChoicePurpose.Discard));
                    Require(discarding.Distinct().Count() == discarding.Count && discarding.All(d => discardable.Any(c => c.Id == d)), "Discard among the listed cards.");
                }
                var kinds = DiscardKeywordCounters.Where(k => discarding.Any(d => State.GetCard(d).Has(k.Keyword))).Select(k => k.Counter).ToList();
                foreach (var d in discarding) await DiscardCardAsync(who, d, who);
                foreach (var kind in kinds) PutCounters(card, kind, 1, who);
                await ResolvePendingCountersAsync();
                if (card.Definition.ChooseOnEnter == EnterChoice.None && card.Definition.Devour == 0 && card.Definition.EntersRemovingCountersFrom is null) continue;
            }
            if (card.Definition.Devour > 0)
            {
                // Devour: "As this enters, you may sacrifice any number of [creatures]. It enters with N +1/+1 counters for each."
                var filter = (card.Definition.DevourFilter ?? new ObjectFilter(CardType.Creature)) with { Controller = ControllerFilter.Any };
                var food = State.PermanentsControlledBy(who).Where(c => c.Id != id && Matches(filter, c, who, card, who)).ToList();
                IReadOnlyList<CardId> eaten = Array.Empty<CardId>();
                if (food.Count > 0)
                {
                    eaten = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Devour: sacrifice any number for {card.Name}", id,
                        food.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, food.Count, CardChoicePurpose.Sacrifice));
                    Require(eaten.Distinct().Count() == eaten.Count && eaten.All(e => food.Any(c => c.Id == e)), "Sacrifice among the listed permanents.");
                }
                card.Devoured.Clear();
                card.Devoured.AddRange(eaten.Select(e => (e, State.GetCard(e).Version)));
                BeginSimultaneous();
                foreach (var e in eaten) await SacrificePermanentAsync(e);
                EndSimultaneous();
                if (eaten.Count > 0) PutCounters(card, CounterKind.PlusOnePlusOne, eaten.Count * card.Definition.Devour, who);
                await ResolvePendingCountersAsync();
                if (card.Definition.ChooseOnEnter == EnterChoice.None) continue;
            }
            if (card.Definition.EntersRemovingCountersFrom is { } removeFrom)
            {
                await EnterRemovingCountersAsync(card, removeFrom, who);
                if (card.Definition.ChooseOnEnter == EnterChoice.None) continue;
            }
            if (card.Definition.ChooseOnEnter == EnterChoice.Color)
            {
                // "Choose a color other than red": that color isn't offered.
                var letters = ColorLetters.Where(l => l != card.Definition.ChosenColorExcept).ToList();
                var names = letters.Select(l => ColorNames[Array.IndexOf(ColorLetters, l)]).ToList();
                int i = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{card.Name}: choose a color", id, names, OptionKind.Color));
                Require(i >= 0 && i < names.Count, "Choose one of the colors.");
                card.ChosenColor = letters[i];
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.TwoColors)
            {
                var picked = new List<string>();
                while (picked.Count < 2)
                {
                    var letters = ColorLetters.Where(l => !picked.Contains(l)).ToList();
                    var names = letters.Select(l => ColorNames[Array.IndexOf(ColorLetters, l)]).ToList();
                    int i = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest(picked.Count == 0 ? $"{card.Name}: choose the first color" : $"{card.Name}: choose the second color", id, names, OptionKind.Color));
                    Require(i >= 0 && i < names.Count, "Choose one of the colors.");
                    picked.Add(letters[i]);
                    Emit(new ChoiceMade(id, names[i]));
                }
                card.ChosenColors = picked;
                RecomputeContinuousEffects();
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.PayLifeOrTapped)
            {
                // "As this enters, you may pay N life. If you don't, it enters tapped."
                int life = Math.Max(card.Definition.EnterLife, 1);
                bool pay = State.GetPlayer(who).Life >= life
                           && await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"Pay {life} life so {card.Name} enters untapped?", id));
                if (pay) PayLife(who, life);
                else EnterTapped(card);
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.RevealForCounters)
            {
                var kind = (card.Definition.EnterRevealFilter ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any };
                bool controls = State.PermanentsControlledBy(who).Any(p => p.Id != id && Matches(kind, p, who, card, who));
                var revealable = State.GetPlayer(who).Hand.Where(h => Matches(kind, State.GetCard(h), who, card, who)).ToList();
                IReadOnlyList<CardId> revealedNow = Array.Empty<CardId>();
                if (revealable.Count > 0 && !controls) // revealing changes nothing when the counter comes anyway
                {
                    revealedNow = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"{card.Name}: reveal a card from your hand so it enters with a counter (or none)", id,
                        revealable.Select(h => ViewBuilder.Card(State, h, who)).ToList(), 0, 1, CardChoicePurpose.Keep));
                    Require(revealedNow.Count <= 1 && revealedNow.All(revealable.Contains), "Reveal one of the listed cards.");
                }
                if (revealedNow.Count == 1) Emit(new CardsRevealed(who, revealedNow.ToList()));
                if (controls || revealedNow.Count == 1) PutCounters(card, card.Definition.EntersWithCounterKind, card.Definition.EntersWithCounters, who);
                RecomputeContinuousEffects();
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.RevealOrTapped)
            {
                // "As this land enters, you may reveal a [kind] card from your hand. If you don't, this land enters tapped."
                var filter = (card.Definition.EnterRevealFilter ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any };
                var eligible = State.GetPlayer(who).Hand.Where(h => Matches(filter, State.GetCard(h), who, card, who)).ToList();
                IReadOnlyList<CardId> shown = Array.Empty<CardId>();
                if (eligible.Count > 0)
                {
                    shown = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"{card.Name}: reveal a card from your hand so it enters untapped (or none)", id,
                        eligible.Select(h => ViewBuilder.Card(State, h, who)).ToList(), 0, 1, CardChoicePurpose.Keep));
                    Require(shown.Count <= 1 && shown.All(eligible.Contains), "Reveal one of the listed cards.");
                }
                if (shown.Count == 1) Emit(new CardsRevealed(who, shown.ToList()));
                else if (card.Definition.EnterUntappedIfControl is not { } alsoIf
                         || !State.PermanentsControlledBy(who).Any(p => p.Id != id && Matches(alsoIf with { Controller = ControllerFilter.Any }, p, who, card, who)))
                    EnterTapped(card);
                if (!card.Definition.EnterAlsoChooseColor) continue;
                var colorNames = ColorLetters.Select(l => ColorNames[Array.IndexOf(ColorLetters, l)]).ToList();
                int colorPick = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{card.Name}: choose a color", id, colorNames, OptionKind.Color));
                Require(colorPick >= 0 && colorPick < colorNames.Count, "Choose one of the colors.");
                card.ChosenColor = ColorLetters[colorPick];
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.BeholdOrTapped)
            {
                // "As this land enters, you may behold a [kind]. If you don't, this land enters tapped."
                var eligible = BeholdCandidates(who, card.Definition.EnterRevealFilter ?? ObjectFilter.Anything, id).Where(c => c.Id != id).ToList();
                IReadOnlyList<CardId> beheld = Array.Empty<CardId>();
                if (eligible.Count > 0)
                {
                    beheld = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"{card.Name}: behold one so it enters untapped (or none)", id,
                        eligible.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 0, 1, CardChoicePurpose.Keep));
                    Require(beheld.Count <= 1 && beheld.All(b => eligible.Any(c => c.Id == b)), "Behold one of the listed cards.");
                }
                if (beheld.Count == 1) { if (State.GetCard(beheld[0]).Zone == Zone.Hand) Emit(new CardsRevealed(who, beheld.ToList())); }
                else EnterTapped(card);
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.LandType)
            {
                // "As this enters, choose a land type."
                int i = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{card.Name}: choose a land type", id, LandTypes, OptionKind.Other));
                Require(i >= 0 && i < LandTypes.Length, "Choose one of the land types.");
                card.ChosenType = LandTypes[i];
                Emit(new ChoiceMade(id, LandTypes[i]));
                RecomputeContinuousEffects();
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.BasicLandType)
            {
                // "As this enters, choose a basic land type."
                int i = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{card.Name}: choose a basic land type", id, BasicLandTypes, OptionKind.Other));
                Require(i >= 0 && i < BasicLandTypes.Length, "Choose one of the basic land types.");
                card.ChosenType = BasicLandTypes[i];
                Emit(new ChoiceMade(id, BasicLandTypes[i]));
                RecomputeContinuousEffects();
                // "Then you may pay 2 life. If you don't, it enters tapped."
                if (card.Definition.EnterLife > 0)
                {
                    int life = card.Definition.EnterLife;
                    bool pay = State.GetPlayer(who).Life >= life
                               && await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"Pay {life} life so {card.Name} enters untapped?", id));
                    if (pay) PayLife(who, life);
                    else EnterTapped(card);
                }
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.CardType)
            {
                // "As this enters, [look at an opponent's hand, then] choose a card type."
                if (card.Definition.LookAtOpponentsHandBeforeChoice && await ChooseOpponentAsync(who, card, "Choose the opponent whose hand you look at") is { } handOwner)
                    Emit(new HandLookedAt(who, handOwner, State.GetPlayer(handOwner).Hand.ToList()));
                var offered = card.Definition.ChoosableCardTypes ?? ChoosableCardTypes;
                if (card.Definition.ChooseCardTypeSharedByExiled)
                {
                    var exiled = CardsExiledWith(card).ToList();
                    offered = offered.Where(t => exiled.Count(c => c.Is(t)) >= 2).ToList();
                    if (offered.Count == 0) continue; // no shared type: nothing is chosen
                }
                var names = offered.Select(t => t.ToString()).ToList();
                int i = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{card.Name}: choose a card type", id, names, OptionKind.Other));
                Require(i >= 0 && i < names.Count, "Choose one of the card types.");
                card.ChosenType = names[i];
                Emit(new ChoiceMade(id, names[i].ToLowerInvariant()));
                RecomputeContinuousEffects();
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.Creature)
            {
                // "As this Aura enters, choose a creature": any creature on the battlefield; the choice is remembered, not a target.
                var creatures = State.Battlefield.Select(State.GetCard).Where(c => c.IsCreature).ToList();
                if (creatures.Count == 0) continue;
                var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"{card.Name}: choose a creature", id,
                    creatures.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(pick.Count == 1 && creatures.Any(c => c.Id == pick[0]), "Choose one of the creatures.");
                card.ChosenCreature = (pick[0], State.GetCard(pick[0]).Version);
                Emit(new ChoiceMade(id, State.GetCard(pick[0]).Name));
                RecomputeContinuousEffects();
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.CounterOnPermanent)
            {
                // "As this enters, put a [kind] counter on a [permanent] you control": chosen (not targeted) as it enters.
                var filter = (card.Definition.EnterCounterOn ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any };
                var options = State.PermanentsControlledBy(who).Where(c => c.Id != id && Matches(filter, c, who, card, who)).ToList();
                if (options.Count == 0) continue;
                var pick = options.Count == 1 ? new[] { options[0].Id } : (await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                    $"{card.Name}: choose the permanent to put a counter on", id, options.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList(), 1, 1, CardChoicePurpose.Keep))).ToArray();
                Require(pick.Length == 1 && options.Any(c => c.Id == pick[0]), "Choose one of the permanents.");
                Emit(new ChoiceMade(id, State.GetCard(pick[0]).Name));
                PutCounters(State.GetCard(pick[0]), card.Definition.EnterCounterKind, 1, who);
                await ResolvePendingCountersAsync();
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.Number)
            {
                var (low, high) = card.Definition.EnterNumberRange;
                int n = await ControllerOf(who).ChooseNumberAsync(ViewFor(who), new NumberRequest($"{card.Name}: choose a number", id, low, high));
                Require(n >= low && n <= high, "Choose a number.");
                card.ChosenNumber = n;
                Emit(new ChoiceMade(id, n.ToString()));
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.OddOrEven)
            {
                int i = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{card.Name}: choose odd or even", id, new[] { "Odd", "Even" }, OptionKind.Other));
                Require(i is 0 or 1, "Choose odd or even.");
                card.ChosenParity = i == 0 ? "odd" : "even";
                Emit(new ChoiceMade(id, i == 0 ? "Odd" : "Even"));
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.Opponent)
            {
                if (await ChooseOpponentAsync(who, card, $"{card.Name}: choose an opponent") is not { } opponent) continue;
                card.ChosenPlayer = opponent;
                Emit(new ChoiceMade(id, State.GetPlayer(opponent).Name));
                // "It enters with a -1/-1 counter on it for each creature that player controls": counted now that the player is known.
                if (card.Definition.EntersWithCountersFrom is { } counted && Eval(counted, new EffectContext(who, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>(), card.CastX)) is var number and > 0)
                    PutCounters(card, card.Definition.EntersWithCounterKind, number, who);
                RecomputeContinuousEffects();
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.Player)
            {
                var players = State.LivingPlayers.Select(p => p.Id).ToList();
                int i = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{card.Name}: choose a player", id,
                    players.Select(p => State.GetPlayer(p).Name).ToList(), OptionKind.Other));
                Require(i >= 0 && i < players.Count, "Choose one of the players.");
                card.ChosenPlayer = players[i];
                Emit(new ChoiceMade(id, State.GetPlayer(players[i]).Name));
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.Option && card.Definition.EnterOptions is { Count: > 0 } named)
            {
                int i = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{card.Name}: choose {string.Join(" or ", named)}", id, named.ToList(), OptionKind.Other));
                Require(i >= 0 && i < named.Count, "Choose one of the options.");
                card.ChosenOption = named[i];
                Emit(new ChoiceMade(id, named[i]));
                continue;
            }
            else if (card.Definition.ChooseOnEnter == EnterChoice.OpponentsRevealHandsThenNonlandName)
            {
                await ChooseRevealedNonlandNameAsync(card, who);
                continue;
            }
            else if (card.Definition.ChooseOnEnter is EnterChoice.CardName or EnterChoice.LookAtOpponentsHandThenCardName or EnterChoice.NonbasicLandCardName or EnterChoice.NonlandCardName
                     or EnterChoice.NoncreatureNonlandCardName)
            {
                // "Look at an opponent's hand, then choose any card name" / "choose a card name".
                var seen = new List<string>();
                if (card.Definition.ChooseOnEnter == EnterChoice.LookAtOpponentsHandThenCardName
                    && await ChooseOpponentAsync(who, card, "Choose the opponent whose hand you look at") is { } opponent)
                {
                    var hand = State.GetPlayer(opponent).Hand;
                    Emit(new HandLookedAt(who, opponent, hand.ToList()));
                    seen.AddRange(hand.Select(c => State.GetCard(c).PrintedDefinition.Name));
                }
                bool nonbasicLand = card.Definition.ChooseOnEnter == EnterChoice.NonbasicLandCardName;
                bool nonland = card.Definition.ChooseOnEnter == EnterChoice.NonlandCardName;
                bool noncreature = card.Definition.ChooseOnEnter == EnterChoice.NoncreatureNonlandCardName;
                if (await ChooseCardNameAsync(who, card.Id, noncreature ? $"{card.Name}: choose a noncreature, nonland card name"
                        : $"{card.Name}: choose a {(nonbasicLand ? "nonbasic land " : nonland ? "nonland " : "")}card name", seen, nonbasicLand,
                        nonland: nonland || noncreature, noncreature: noncreature) is not { } name) continue;
                card.ChosenName = name;
                Emit(new ChoiceMade(id, name));
                continue;
            }
            else
            {
                // "Choose Elemental, Elf, Faerie, …": only those; otherwise any creature type.
                var types = card.Definition.CreatureTypeChoices is { Count: > 0 } listed ? listed.ToList() : CreatureTypeOptions(who);
                int i = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{card.Name}: choose a creature type", id, types, OptionKind.CreatureType));
                Require(i >= 0 && i < types.Count, "Choose one of the creature types.");
                card.ChosenType = types[i];
                if (card.Definition.CountersPerChosenType is { } kind)
                    PutCounters(card, kind, State.PermanentsControlledBy(who).Count(c => c.IsCreature && c.HasSubtype(types[i])), who);
            }
            Emit(new ChoiceMade(id, card.ChosenColor is { } c ? ColorNames[Array.IndexOf(ColorLetters, c)] : card.ChosenType!));
            RecomputeContinuousEffects();
        }
    }

    /// <summary>
    /// "Choose a card name" (rule 201.3): any card's name. The names offered are those of the game's card database
    /// (<see cref="GameConfig.CardNames"/>) or, without one, every card name the chooser knows of — their own cards and
    /// the cards they can see or have seen — so the list never gives away a hidden card. <paramref name="first"/> come first.
    /// </summary>
    /// <param name="nonbasicLand">"Choose a nonbasic land card name": only names of nonbasic land cards.</param>
    private async Task<string?> ChooseCardNameAsync(PlayerId who, CardId? source, string prompt, IReadOnlyList<string>? first = null, bool nonbasicLand = false,
        bool landOnly = false, bool nonland = false, bool noncreature = false)
    {
        var names = landOnly ? LandCardNameOptions(who) : CardNameOptions(who, first, nonbasicLand);
        // "A nonland card name": every name but the land ones (nonbasic land names and the basic land names).
        if (nonland)
        {
            var landNames = LandCardNameOptions(who).ToHashSet(StringComparer.OrdinalIgnoreCase);
            names = names.Where(n => !landNames.Contains(n)).ToList();
        }
        if (noncreature)
        {
            var creatureNames = NamesOfCardsMatching(who, new ObjectFilter(CardType.Creature, Controller: ControllerFilter.Any)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            names = names.Where(n => !creatureNames.Contains(n)).ToList();
        }
        if (names.Count == 0) return null;
        int i = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest(prompt, source, names, OptionKind.CardName));
        Require(i >= 0 && i < names.Count, "Choose one of the names.");
        return names[i];
    }

    /// <summary>The names of every basic land card (rule 205.4c: the basic supertype; snow ones included).</summary>
    private static readonly string[] BasicLandCardNames =
    {
        "Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes",
        "Snow-Covered Plains", "Snow-Covered Island", "Snow-Covered Swamp", "Snow-Covered Mountain", "Snow-Covered Forest", "Snow-Covered Wastes",
    };

    /// <summary>The names offered for "choose a land card name": the nonbasic land names, then the basic ones.</summary>
    private List<string> LandCardNameOptions(PlayerId who) =>
        CardNameOptions(who, null, nonbasicLand: true).Concat(BasicLandCardNames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The card names offered to <paramref name="who"/> for "choose a card name".</summary>
    private List<string> CardNameOptions(PlayerId who, IReadOnlyList<string>? first, bool nonbasicLand = false)
    {
        static bool IsNonbasicLand(Cards.CardDefinition face) => face.Is(CardType.Land) && (face.Supertypes & Supertype.Basic) == 0;
        var known = State.Cards.Values.Where(c => !c.PrintedDefinition.IsToken && !c.PrintedDefinition.IsEmblem
                                                  && (c.Owner == who || c.IsVisibleTo(who) || Views.ViewBuilder.RevealedByEffect(State, c, who)))
            // Either face of a double-faced card, but not both together (rule 712.19).
            .SelectMany(c => c.PrintedDefinition.BackFace is { } back ? new[] { c.PrintedDefinition, back } : new[] { c.PrintedDefinition });
        IEnumerable<string> all = nonbasicLand
            ? Config.NonbasicLandNames ?? known.Where(IsNonbasicLand).Select(f => f.Name)
            : Config.CardNames ?? known.Select(f => f.Name);
        if (nonbasicLand && first is not null)
            first = first.Where(n => known.Any(f => f.Name == n && IsNonbasicLand(f))).ToList();
        return (first ?? Array.Empty<string>()).Concat(all.Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase)).Distinct().ToList();
    }

    /// <summary>Creature types worth offering: those among the player's cards first, then common ones.</summary>
    private List<string> CreatureTypeOptions(PlayerId player)
    {
        var own = State.Cards.Values.Where(c => c.Owner == player && c.Definition.Is(CardType.Creature))
            .SelectMany(c => c.Definition.Subtypes).GroupBy(t => t).OrderByDescending(g => g.Count()).Select(g => g.Key);
        var common = new[] { "Human", "Elf", "Goblin", "Zombie", "Vampire", "Cat", "Dragon", "Angel", "Wizard", "Soldier", "Knight", "Merfolk", "Beast", "Spirit", "Warrior" };
        var inGame = State.Cards.Values.Where(c => c.Definition.Is(CardType.Creature)).SelectMany(c => c.Definition.Subtypes).OrderBy(t => t);
        return own.Concat(common).Concat(inGame).Distinct().ToList();
    }

    private IReadOnlyList<PlayerAction> LegalActionsCore(PlayerId playerId)
    {
        SyncSurveilledPermissions();
        var player = State.GetPlayer(playerId);
        var actions = new List<PlayerAction> { PassPriority.Instance };
        // Split second (702.61): only mana abilities while such a spell is on the stack.
        bool splitSecond = State.Stack.OfType<SpellOnStack>().Any(s => State.GetCard(s.Card) is var sc && (sc.Has(Keyword.SplitSecond)
            // "If this spell was kicked, it has split second."
            || s.Kicked && sc.Definition.SplitSecondIfKicked
            // "Instant and sorcery spells you control have split second."
            || (sc.Is(CardType.Instant) || sc.Is(CardType.Sorcery))
               && State.PermanentsControlledBy(s.Controller).Any(p => p.HasTextAbilities && p.Definition.YourInstantsAndSorceriesHaveSplitSecond)));
        bool sorcerySpeed = playerId == State.ActivePlayer && State.Step.IsMain() && State.Stack.Count == 0;

        // Cards in hand, commanders in the command zone (rule 903.8), cards with flashback or harmonize in the graveyard and
        // exiled cards the player may play this turn.
        List<CardId> Castable() => player.Hand.Concat(player.Command)
                .Concat(player.Graveyard.Where(id => State.GetCard(id).Definition is { Flashback: not null } or { Disturb: not null } || HarmonizeCost(State.GetCard(id)) is not null || HasGrantedFlashback(State.GetCard(id))
                    || BeamMeUpWays(State.GetCard(id), playerId).Count > 0))
                .Concat(PlayableExile(playerId))
                .Concat(State.PlayableFromGraveyard.Concat(State.FlashbackGranted)
                    .Where(p => p.Player == playerId && State.GetCard(p.Card) is { Zone: Zone.Graveyard } c && c.Version == p.Version && MilledPermissionFits(p, c)).Select(p => p.Card))
                .Concat(OtherCastableCards(playerId))
                .Concat(player.Graveyard.Where(id => HasGraveyardCastRight(State.GetCard(id)) || LandMayhemPlayable(State.GetCard(id))))
                .Concat(PlaysLandsFromGraveyard(playerId) ? player.Graveyard.Where(id => State.GetCard(id).Is(CardType.Land))
                    : player.Graveyard.Where(id => State.GetCard(id).Is(CardType.Land) && LandTypePlayableFromGraveyard(playerId, State.GetCard(id))))
                .Distinct().ToList();
        var castable = Castable(); // listed first: checking a card may look at its permissions without them (OnlyAsAdventure)
        // A modal double-faced card can be cast or played with either face (rules 712.11b, 712.12): a permission or rule that lets a
        // player play or cast cards of some kind covers the card when the face they'd play has that kind. The back faces are looked
        // at with those faces up.
        var modal = State.Cards.Values.Where(c => CastableBackFace(c) && c.Zone is Zone.Hand or Zone.Command or Zone.Graveyard or Zone.Exile or Zone.Library).ToList();
        var backCastable = new HashSet<CardId>();
        if (modal.Count > 0)
        {
            foreach (var m in modal) m.Transformed = true;
            try { backCastable.UnionWith(Castable()); }
            finally { foreach (var m in modal) m.Transformed = false; }
            backCastable.IntersectWith(modal.Select(m => m.Id));
        }
        var frontCastable = castable.ToHashSet();
        foreach (var card in castable.Concat(backCastable).Distinct().Select(State.GetCard))
        {
            if (frontCastable.Contains(card.Id)) AddPlays(card, back: false);
            if (!backCastable.Contains(card.Id)) continue;
            card.Transformed = true;
            try { AddPlays(card, back: true); }
            finally { card.Transformed = false; }
        }

        // An exiled card some permission lets the player cast only as a spell of some types: the face (half, Adventure, back) being cast must
        // be one, unless another way to cast it from exile covers that face.
        bool FaceAllowed(Card card)
        {
            if (card.Zone != Zone.Exile || !State.PlayableFromExile.Any(p => p.Card == card.Id && (p.CastTypes != 0 || p.NotCastTypes != 0 || p.CastFilter is not null))) return true;
            _exileFaceStrict = true;
            try { return Castable().Contains(card.Id); }
            finally { _exileFaceStrict = false; }
        }

        void AddPlays(Card card, bool back)
        {
            if (card.Is(CardType.Land))
            {
                if (card.Zone is Zone.Hand or Zone.Exile or Zone.Graveyard or Zone.Library or Zone.Outside && sorcerySpeed && player.LandsPlayedThisTurn < LandsAllowed(playerId)
                    && !(card.Zone == Zone.Hand && State.NoPlaysFromHandUntil.Count > 0)
                    && !LandPlayForbiddenByPrecincts(card, playerId)
                    && !(card.Zone == Zone.Exile && ExiledWithPlayRightFor(card, playerId) is null or { CastOnly: true } && StaticExiledWithPermission(card, playerId) is null
                         && State.PlayableFromExile.Where(p => p.Card == card.Id && p.Version == card.Version && p.Player == playerId).All(p => p.CastOnly)
                         && !card.OnAdventure))
                    actions.Add(new PlayLand(card.Id, back));
                // A land with morph or disguise: cast face down as a 2/2 creature spell (rule 702.37c, 702.168a).
                if (card.Zone == Zone.Hand && card.PrintedDefinition.TurnFaceUpCost is not null && !back && !SpellsForbidden(playerId) && !splitSecond
                    && CanCast(card, playerId, sorcerySpeed))
                    actions.Add(new CastSpell(card.Id));
            }
            else if (SpellsForbidden(playerId) || splitSecond) return;
            else if (card.PrintedDefinition.SplitHalves is { } halves)
            {
                // A split card: each half on its own (an aftermath half only from a graveyard, the other half not from there).
                for (int h = 0; h < halves.Count; h++)
                {
                    if (halves[h].Aftermath != (card.Zone == Zone.Graveyard)) continue;
                    card.CastHalf = h;
                    bool halfCastable = CanCast(card, playerId, sorcerySpeed) && FaceAllowed(card);
                    card.CastHalf = null;
                    if (halfCastable) actions.Add(new CastSpell(card.Id, Half: h));
                }
                // Fuse (702.102a): from its owner's hand, both halves as one spell.
                if (card.PrintedDefinition.Fuse && card.Zone == Zone.Hand && card.Owner == playerId)
                {
                    card.CastHalf = CardDefinition.FusedHalves;
                    bool fusedCastable = CanCast(card, playerId, sorcerySpeed);
                    card.CastHalf = null;
                    if (fusedCastable) actions.Add(new CastSpell(card.Id, Half: CardDefinition.FusedHalves));
                }
            }
            else if (CanCast(card, playerId, sorcerySpeed) && !OnlyAsAdventure(card, playerId, sorcerySpeed) && FaceAllowed(card)) actions.Add(new CastSpell(card.Id, Back: back));
            // An adventurer card can be cast as its Adventure wherever it could be cast (rule 715.3), except from exile after an adventure.
            if (card.PrintedDefinition.Adventure is not null && !card.OnAdventure && card.Zone != Zone.Command)
            {
                card.AsAdventure = true;
                bool canAdventure = CanCast(card, playerId, sorcerySpeed) && FaceAllowed(card);
                card.AsAdventure = false;
                if (canAdventure) actions.Add(new CastSpell(card.Id, Adventure: true));
            }
        }

        GrantLibraryTopPlot(player);
        GrantGraveyardEncore(player);
        GrantHandNinjutsu(player);
        GrantHandCycling(player);
        GrantHandForetell(player);
        foreach (var permanent in State.PermanentsControlledBy(playerId).Concat(player.Graveyard.Select(State.GetCard)).Concat(player.Hand.Select(State.GetCard))
                     .Concat(player.Library.Take(1).Select(State.GetCard).Where(c => c.GrantedAbilities.Count > 0))
                     .Concat(player.Command.Select(State.GetCard).Where(c => c.Definition.CommanderNinjutsu
                         || c.Definition.Abilities.OfType<ActivatedAbility>().Any(a => a.FromCommandZone)))
                     // A card in exile has no controller but its owner (rule 108.4a), who may activate the abilities that work from there.
                     .Concat(player.Exile.Select(State.GetCard).Where(c => c.Abilities.OfType<ActivatedAbility>().Any(a => a.FromExile))))
        {
            var abilities = permanent.Abilities;
            for (int i = 0; i < abilities.Count; i++)
                if (abilities[i] is ActivatedAbility ability && (ability.Cost.FromGraveyard == (permanent.Zone == Zone.Graveyard) || ability.Cost.AlsoFromGraveyard && permanent.Zone is Zone.Graveyard)
                    && ability.FromExile == (permanent.Zone == Zone.Exile)
                    && (ability.Cost.Ninjutsu ? permanent.Zone == Zone.Hand || (permanent.Zone == Zone.Command && permanent.Definition.CommanderNinjutsu)
                        : ability.FromCommandZone ? permanent.Zone == Zone.Command
                        : ability.Cost.FromHand == (permanent.Zone == Zone.Hand) && permanent.Zone != Zone.Command)
                    && !ability.OnlyOpponents && !splitSecond && CanActivate(permanent, ability, i, playerId, sorcerySpeed))
                    actions.Add(new ActivateAbility(permanent.Id, i));
        }
        // Activated abilities of the player's emblems work from the command zone (rule 114.4): "pay 1 life: add {C}" until end of turn.
        foreach (var emblem in State.Emblems.Select(State.GetCard).Where(e => e.Owner == playerId).ToList())
        {
            var abilities = emblem.Abilities;
            for (int i = 0; i < abilities.Count; i++)
                if (abilities[i] is ActivatedAbility ability && !splitSecond && CanActivate(emblem, ability, i, playerId, sorcerySpeed))
                    actions.Add(new ActivateAbility(emblem.Id, i));
        }
        // "Only your opponents may activate this ability" / "Any player may activate this ability": abilities of opponents' permanents this player may activate.
        foreach (var permanent in State.OpponentsOf(playerId).SelectMany(State.PermanentsControlledBy))
        {
            var abilities = permanent.Abilities;
            for (int i = 0; i < abilities.Count; i++)
                if (abilities[i] is ActivatedAbility ability && (ability.OnlyOpponents || ability.AnyPlayer || ability.OnlyAttackedPlayer) && !splitSecond && CanActivate(permanent, ability, i, playerId, sorcerySpeed))
                    actions.Add(new ActivateAbility(permanent.Id, i));
        }

        // Mana abilities can be activated any time the player has priority (rule 605.3a).
        foreach (var source in ManaPayment.AvailableSources(State, playerId, usable: (_, _) => true, includeTaxed: true)
                     .Where(c => c.ManaAbilityTax == 0 || Payable(playerId, ManaCost.Zero.PlusGeneric(c.ManaAbilityTax), c.Id)))
            foreach (var option in ManaPayment.UsableOptions(source, ManaPayment.Affordable(State, (_, _) => true)))
                // "One mana of each color" is a single activation, not a choice of type.
                // "One mana of each color" and "in any combination" are single activations (the combination is chosen as it's activated).
                foreach (var type in source.ManaOptions[option].OneOfEach || source.ManaOptions[option].Combination ? source.ManaOptions[option].Types.Take(1) : source.ManaOptions[option].Types.Distinct())
                    actions.Add(new ActivateManaAbility(source.Id, type, option)
                    {
                        AnyCombination = source.ManaOptions[option] is { Combination: true, OneOfEach: false } any ? any.Amount : 0,
                        AllOf = source.ManaOptions[option] is { OneOfEach: true } each ? string.Concat(each.Types.Select(t => $"{{{t.ToSymbol()}}}")) : null,
                    });
        // Turning a face-down permanent face up is a special action, any time the player has priority (116.2b), even under split second.
        actions.AddRange(TurnFaceUpActions(playerId));
        if (sorcerySpeed) actions.AddRange(UnlockActions(playerId));
        if (sorcerySpeed) actions.AddRange(CompanionActions(playerId));
        actions.AddRange(IgnoreSearchBanActions(playerId));
        actions.AddRange(AvoidDelayedTriggerActions(playerId));
        actions.AddRange(EndLicidActions(playerId));
        return actions;
    }

    /// <summary>
    /// Whether the card (as it is now: the card, or its Adventure) can be cast: timing (or paying extra to cast it as though
    /// it had flash), targets and some way to pay for it.
    /// </summary>
    private bool CanCast(Card card, PlayerId playerId, bool sorcerySpeed)
    {
        bool timing = TimingAllows(card, playerId, sorcerySpeed);
        if (!timing && card.Definition.FlashExtraCost is null && card.Definition.FlashExtraCostExtra is null && SneakCosts(card, playerId).Count == 0
            && card.Definition.Offering is null && !SpellsForEnergyGrants(card, playerId).Any(g => g.AsThoughFlash)
            && card.Definition.AlternativeCost is not { AsThoughFlash: true }) return false;
        return CanBeCastWith(card, playerId, PayableNow(card, playerId, timing));
    }

    /// <summary>The player can't cast spells now ("players can't cast spells this turn", "your opponents can't cast spells this turn").</summary>
    /// <summary>"You may play lands from your graveyard" (a permanent the player controls).</summary>
    /// <summary>"You may play Forests from your graveyard" / "You may play Desert lands from your graveyard" (rules on a permanent you control).</summary>
    private bool LandTypePlayableFromGraveyard(PlayerId player, Card land) =>
        (HasRule(player, ExtraRules.PlayForestsFromGraveyard) && land.HasSubtype("Forest"))
        || (HasRule(player, ExtraRules.PlayDesertsFromGraveyard) && land.HasSubtype("Desert"));

    private bool PlaysLandsFromGraveyard(PlayerId player) =>
        State.PermanentsControlledBy(player).Any(c => c.HasTextAbilities && c.Definition.PlayLandsFromGraveyard
                                                     && (c.Definition.PlayLandsFromGraveyardOption is not { } option || c.ChosenOption == option));

    /// <summary>"Your opponents can't cast spells during your turn": a permanent of the active player says so.</summary>
    private bool OpponentsCantCastNow(PlayerId player) =>
        player != State.ActivePlayer && State.OpponentsOf(State.ActivePlayer).Contains(player)
        && State.PermanentsControlledBy(State.ActivePlayer).Any(c => c.HasTextAbilities && c.Definition.OpponentsCantCastDuringYourTurn)
        || State.OpponentLockedDuringActiveTurn(player);

    /// <summary>"Each opponent who attacked you or a planeswalker you control this turn can't cast spells": an opponent of the player has it, and the player attacked them.</summary>
    private bool AttackedALockingOpponent(PlayerId player) =>
        State.GetPlayer(player).PlayersOrPlaneswalkersAttackedThisTurn.Any(attacked => State.OpponentsOf(player).Contains(attacked)
            && State.PermanentsControlledBy(attacked).Any(c => c.HasTextAbilities && c.Definition.OpponentsWhoAttackedYouCantCast));

    /// <summary>"As long as this creature is attacking, defending player can't cast spells": an attacking creature with it attacks the player.</summary>
    private bool AttackedByASilencer(PlayerId player) =>
        State.Combat?.Attacks.Any(a => a.Defender == player && State.GetCard(a.Attacker) is { Zone: Zone.Battlefield, HasTextAbilities: true } attacker
                                       && attacker.Definition.DefendingPlayerCantCastWhileAttacking) == true;

    private bool SpellsForbidden(PlayerId player) =>
        CombatLockdown() || OpponentsCantCastNow(player) || AttackedALockingOpponent(player) || AttackedByASilencer(player) || CastingForbiddenByAttacking(player) ||
        State.SpellsForbiddenTurn == State.TurnNumber || State.SpellsForbiddenFor.Contains((player, State.TurnNumber)) || ForbiddenDuringEquippersTurn(player)
        || State.GetPlayer(player).CantCastSpellsUntilNextTurn || State.GetPlayer(player).CantCastSpellsRestOfGame;

    /// <summary>Lands the player may play this turn.</summary>
    private int LandsAllowed(PlayerId playerId) =>
        State.PermanentsControlledBy(playerId).Any(c => c.HasTextAbilities && c.Definition.YouCantPlayLands) ? 0 : // "you can't play lands"
        Config.LandsPerTurn + State.GetPlayer(playerId).ExtraLandsThisTurn
        + State.PermanentsControlledBy(playerId).Count(c => (c.Replaces & Replacements.AdditionalLandPlay) != 0
                                                            && (c.Definition.AdditionalLandPlayIf is not { } cond || Holds(cond, playerId, c)))
        + State.PermanentsControlledBy(playerId).Where(c => c.HasTextAbilities).Sum(c => c.Definition.ExtraLandPlays)
        + State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities).Sum(c => c.Definition.EachPlayerExtraLandPlays);

    /// <summary>"Can be cast as though it had flash" from a permanent the caster controls ("the first creature spell you cast each turn").</summary>
    private bool GrantedFlash(Card card, PlayerId caster) =>
        State.PermanentsControlledBy(caster).Concat(State.Emblems.Select(State.GetCard).Where(e => e.Owner == caster))
            .Any(p => p.Abilities.OfType<SpellCostReduction>().Any(r => r.GrantsFlash && ReductionApplies(r, p, card, caster)))
        // "Any player may cast creature and enchantment spells as though they had flash" (another player's permanent).
        || OthersAllPlayerReducers(caster).Any(p => p.Abilities.OfType<SpellCostReduction>().Any(r => r.GrantsFlash && ReductionApplies(r, p.Card, card, caster)))
        || State.GetPlayer(caster).NextSpellOfSubtypeFlashThisTurn.Any(card.HasSubtype)
        || card.IsCreature && State.GetPlayer(caster).NextCreatureSpellFlashThisTurn
        || State.GetPlayer(caster).NextSpellFlashThisTurn.Any(f => Matches(f with { Controller = ControllerFilter.Any }, card, caster, null, caster))
        || card.IsCreature && State.CreaturesUntilNextTurn.Any(e => e.Player == caster)
        || State.GetPlayer(caster).SpellsFlashThisTurn.Any(f => Matches(f, card, caster, null, caster))
        || card.Zone == Zone.Exile && ExilePermissions(caster).Any(p => p.Card == card.Id && p.Version == card.Version && p.AsThoughFlash);

    /// <summary>
    /// The power a creature crews or saddles with: "saddles Mounts and crews Vehicles as though its power were 2 greater" adds to it and
    /// "… using its toughness rather than its power" swaps it, unless it lost its abilities.
    /// </summary>
    private static int CrewingPower(Card c, bool saddling = false) => c.LostAllAbilities ? c.Power
        : (c.Definition.CrewsWithToughness ? c.Toughness : c.Definition.CrewsAndStationsTripled ? c.Power * 3 : c.Power)
          + (saddling && c.Definition.CrewPowerBonusCrewOnly ? 0 : c.Definition.CrewPowerBonus);

    /// <summary>The power a creature counts with for a "tap creatures with total power N" cost: its crewing power when crewing or saddling.</summary>
    private static int TappingPower(ExtraCost extra, Card c) => extra.Teamwork ? c.Power : CrewingPower(c, extra.Saddle);

    /// <summary>Whether a "spells you cast cost less" ability of <paramref name="permanent"/> applies to <paramref name="card"/>.</summary>
    /// <summary>Other players' permanents with "spells cost less" abilities that reduce every player's spells ("instant and sorcery spells cost {2} less").</summary>
    private IEnumerable<(Card Card, IEnumerable<AbilityDefinition> Abilities)> OthersAllPlayerReducers(PlayerId caster) =>
        State.Battlefield.Select(State.GetCard).Where(p => p.Controller != caster)
            .Select(p => (Card: p, Abilities: p.Abilities.Where(a => a is SpellCostReduction { AllPlayers: true } or SpellCostReduction { OpponentsSpellsTargetingThis: true } && State.OpponentsOf(p.Controller).Contains(caster))))
            .Where(p => p.Abilities.Any());

    /// <summary>
    /// "Spells … that target this creature cost less", "spells … that target enchanted player cost less": the chosen targets include it or, before
    /// targets are chosen, some legal target is it (the best case).
    /// </summary>
    private bool TargetsWhatReduces(SpellCostReduction reduction, Card permanent, Card card, PlayerId caster, IReadOnlyList<ChosenTarget>? targets)
    {
        if (!reduction.OpponentsSpellsTargetingThis && !reduction.IfTargetsEnchantedPlayer) return true;
        bool Is(Target t) => reduction.OpponentsSpellsTargetingThis && t.Card == permanent.Id
            || reduction.IfTargetsEnchantedPlayer && t.Player is { } aimed && permanent.AttachedPlayer == aimed;
        return targets?.Any(t => Is(t.Target)) ?? CastingTargets(card.Definition)?.Targets.Any(spec => LegalTargets(spec, caster, card.Id).Any(Is)) == true;
    }

    /// <summary>Whether some permanent makes spells cost less for what they target.</summary>
    private bool AnyTargetingDiscount(PlayerId caster) => State.Battlefield.Select(State.GetCard).Any(p => p.Abilities.OfType<SpellCostReduction>()
        .Any(r => r.OpponentsSpellsTargetingThis && p.Controller != caster || (r.IfTargetsEnchantedPlayer || r.PerTarget is not null) && p.Controller == caster));

    private bool AnyDiscountPerTarget(PlayerId caster) =>
        State.PermanentsControlledBy(caster).Any(p => p.Abilities.OfType<SpellCostReduction>().Any(r => r.PerTarget is not null));

    private bool ReductionApplies(SpellCostReduction reduction, Card permanent, Card card, PlayerId caster) =>
        (!reduction.OpponentsSpellsTargetingThis || permanent.Controller != caster) &&
        Matches(reduction.Spells with { Controller = ControllerFilter.Any }, card, caster, permanent, caster)
        && (reduction.While is not { } holds || Holds(holds, permanent.Controller, permanent))
        && (!reduction.FirstOfTurn || (reduction.Spells.Kicked ? State.GetPlayer(caster).KickedSpellsCastThisTurn == 0 : !State.GetPlayer(caster).SpellsCastThisTurn.Select(State.GetCard)
            .Any(c => c.Id != card.Id && Matches(reduction.Spells with { Controller = ControllerFilter.Any, InHand = null }, c, caster, permanent, caster))))
        // The spell being cast is counted once its costs are paid, so the spells counted are those cast before it.
        && (reduction.NthOfTurn is not { } nth || State.GetPlayer(caster).SpellsCastThisTurn.Count == nth - 1);

    /// <summary>
    /// "You may play lands and cast spells from among cards in your graveyard you've surveilled this turn" (for life): the graveyard
    /// permissions it gives right now, from a permanent each owner controls.
    /// </summary>
    private void SyncSurveilledPermissions()
    {
        State.PlayableFromGraveyard.RemoveAll(p => p.FromSurveilled || p.FromPlayersGraveyard);
        foreach (var right in State.PlayersGraveyardCastRights.Where(r => r.Turn == State.TurnNumber))
            foreach (var card in State.GetPlayer(right.Of).Graveyard.Select(State.GetCard)
                         .Where(c => !c.Is(CardType.Land) && Matches(right.Filter with { Controller = ControllerFilter.Any }, c, c.Owner, null, right.Player)).ToList())
                State.PlayableFromGraveyard.Add(new PlayableFromExile(card.Id, card.Version, right.Player, State.TurnNumber)
                    { AnyManaType = right.AnyColor, AnyColorOnly = right.AnyColor, CastOnly = true, Group = right.Group, FromPlayersGraveyard = true });
        State.SurveilledIntoGraveyard.RemoveAll(s => s.Turn != State.TurnNumber);
        foreach (var (id, version, _) in State.SurveilledIntoGraveyard)
            if (State.GetCard(id) is { Zone: Zone.Graveyard } card && card.Version == version
                && State.PermanentsControlledBy(card.Owner).Any(c => c.HasTextAbilities && c.Definition.PlaySurveilledForLife))
                State.PlayableFromGraveyard.Add(new PlayableFromExile(id, version, card.Owner, State.TurnNumber) { PayLife = true, FromSurveilled = true });
    }

    /// <summary>Cast from exile (or from the graveyard through a permission saying so) by paying life equal to its mana value ("rather than pay its mana cost").</summary>
    private bool PaysLife(Card card) =>
        card.Zone == Zone.Graveyard && State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version && p.PayLife)
        || card.Zone == Zone.Exile && (State.PlayableFromExile.Any(p => p.Card == card.Id && p.Version == card.Version && p.PayLife)
                                    || (State.ExiledWithPlayRights.All(r => card.ExiledWith is not { } w || r.Source != w.Source)
                                        && PlaysExiledForLife(card, State.ActivePlayer) is { } lifeHolder
                                        && (lifeHolder.Definition.ExtraRules & Cards.ExtraRules.PlayExiledWithThisOnYourTurnForLife) != 0));

    /// <summary>
    /// Permanents of the player letting them cast spells matching a filter from the top of their library ("creature spells with
    /// power 4 or greater", "artifact spells"), that match the card on top now (a land is played, never cast).
    /// </summary>
    private IEnumerable<Card> LibraryTopPermissions(PlayerId playerId)
    {
        var library = State.GetPlayer(playerId).Library;
        if (library.Count == 0) return Array.Empty<Card>();
        var top = State.GetCard(library[0]);
        return State.PermanentsControlledBy(playerId).Where(p => p.HasTextAbilities && p.Definition.LibraryTopCastFilter is { } only
            && (p.Definition.LibraryTopCastIf is not { } castIf || Holds(castIf, playerId, p))
            && !top.Is(CardType.Land) && Matches(only with { Controller = ControllerFilter.Any }, top, playerId, p, playerId));
    }

    /// <summary>Cards castable through permissions: the top of the library, stashed cards, permanents from the graveyard.</summary>
    private IEnumerable<CardId> OtherCastableCards(PlayerId playerId)
    {
        var player = State.GetPlayer(playerId);
        if ((Has(playerId, Replacements.CreaturesFromLibraryTop) || Has(playerId, Replacements.CastCreaturesFromLibraryTop))
            && player.Library.Count > 0 && State.GetCard(player.Library[0]).Is(CardType.Creature)
            || LibraryTopPermissions(playerId).Any())
            yield return player.Library[0];
        if (player.Library.Count > 0 && (player.PlayFromLibraryTopTurn == State.TurnNumber || player.PlayFromLibraryTopForLifeTurn == State.TurnNumber)) yield return player.Library[0];
        // "You may play lands and cast spells from that player's hand this turn."
        foreach (var (_, handOwner, _) in State.PlayFromHandOf.Where(p => p.Player == playerId && p.Turn == State.TurnNumber && p.HandOwner != playerId).ToList())
            foreach (var id in State.GetPlayer(handOwner).Hand.ToList()) yield return id;
        // "You may play the top card of their library."
        foreach (var topOwner in State.PlayFromLibraryTopOf.Where(p => p.Player == playerId && p.Turn == State.TurnNumber && p.Owner != playerId).Select(p => p.Owner).Distinct().ToList())
            if (State.GetPlayer(topOwner).Library.Count > 0) yield return State.GetPlayer(topOwner).Library[0];
        // "You may play a card you own from outside the game this turn."
        if (State.PlayOneFromOutside.Contains((playerId, State.TurnNumber)))
            foreach (var id in player.Outside.ToList()) yield return id;
        // "You may play [lands and Bird spells / the top card] from the top of your library [as long as …]."
        if (player.Library.Count > 0 && State.PermanentsControlledBy(playerId).Any(p => p.HasTextAbilities && p.Definition.LibraryTopPlay is { } plays && !LibraryTopOnceUsed(p)
                && (p.Definition.LibraryTopPlayIf is not { } playIf || Holds(playIf, playerId, p))
                && Matches(plays with { Controller = ControllerFilter.Any }, State.GetCard(player.Library[0]), playerId, p, playerId)))
            yield return player.Library[0];
        // "As long as an opponent controls more lands than you, you may play lands from the top of your library."
        if (Has(playerId, Replacements.PlayLandsFromLibraryTopWhileBehind) && player.Library.Count > 0 && State.GetCard(player.Library[0]).Is(CardType.Land)
            && State.OpponentsOf(playerId).Any(o => State.PermanentsControlledBy(o).Count(c => c.Is(CardType.Land)) > State.PermanentsControlledBy(playerId).Count(c => c.Is(CardType.Land))))
            yield return player.Library[0];
        bool myTurn = State.ActivePlayer == playerId;
        if (myTurn && Has(playerId, Replacements.PlayStashedCards))
            foreach (var card in State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.Owner != playerId && c.CounterCount(CounterKind.Stash) > 0))
                yield return card.Id;
        if (myTurn && Has(playerId, Replacements.PermanentsFromGraveyard))
            foreach (var id in player.Graveyard)
            {
                var card = State.GetCard(id);
                var types = card.Types & (CardType.Artifact | CardType.Creature | CardType.Enchantment | CardType.Land | CardType.Planeswalker);
                if (types != 0 && (types & ~player.GraveyardTypesUsedThisTurn) != 0) yield return id;
            }
        // "During your turn, you may play cards from your graveyard", "you may play lands and cast spells from your graveyard".
        if (HadesPermission(playerId))
            foreach (var id in player.Graveyard) yield return id;
        // "You may cast spells that have a cycling ability from your graveyard."
        foreach (var id in player.Graveyard)
            if (GraveyardFilterPermission(State.GetCard(id))) yield return id;
        // "You may cast artifact spells from your graveyard by paying 3 life …"
        if (GraveyardArtifactsLife(playerId) > 0)
            foreach (var id in player.Graveyard.Where(id => State.GetCard(id).Is(CardType.Artifact) && !State.GetCard(id).Is(CardType.Land))) yield return id;
        // "You may play lands from your graveyard."
        if (Has(playerId, Replacements.LandsFromGraveyard))
            foreach (var id in player.Graveyard.Where(id => State.GetCard(id).Is(CardType.Land))) yield return id;
        foreach (var id in player.Graveyard)
            if (OwnGraveyardCastAbility(State.GetCard(id)) || ((State.GetCard(id).Definition.Escape ?? GrantedEscape(State.GetCard(id))) is not null && !State.GetCard(id).Is(CardType.Land))) yield return id;
        foreach (var id in player.Graveyard)
            if (SneakCosts(State.GetCard(id), playerId).Count > 0) yield return id;
        foreach (var id in player.Exile)
            if (Foretold(State.GetCard(id)) || Plotted(State.GetCard(id))) yield return id;
        foreach (var id in player.Graveyard)
            if (MayhemCastable(State.GetCard(id))) yield return id;
        foreach (var opponent in State.OpponentsOf(playerId).ToList())
            foreach (var id in State.GetPlayer(opponent).Exile)
                if (OpponentsExiledCastable(State.GetCard(id), playerId)) yield return id;
        foreach (var id in player.Graveyard)
            if (OncePerTurnGraveyardPermissions(State.GetCard(id), playerId).Any()) yield return id;
        // "Once during each of your turns, you may play a permanent card you own from outside the game."
        foreach (var id in player.Outside)
            if (OncePerTurnGraveyardPermissions(State.GetCard(id), playerId).Any()) yield return id;
        foreach (var id in player.Graveyard)
            if (State.GetCard(id).Definition.GraveyardCastCost is not null || HasJumpStart(State.GetCard(id)) || HasGrantedRetrace(State.GetCard(id)) || GraveyardAlternative(State.GetCard(id), playerId) is not null || State.GetCard(id).PrintedDefinition.SplitHalves?.Any(h => h.Aftermath) == true
                || (State.GetCard(id).Definition.GraveyardCastIf is { } castIf && Holds(castIf, playerId, State.GetCard(id)))) yield return id;
        // Cards that went on an adventure (rule 715.4).
        foreach (var id in player.Exile)
            if (State.GetCard(id).OnAdventure) yield return id;
        // Copies of the prepare spells of the player's prepared creatures, wherever the copy was exiled.
        foreach (var id in PreparedSpells(playerId)) yield return id;
        // "As long as …, you may cast the exiled card."
        foreach (var card in State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is not null && !c.Is(CardType.Land)).ToList())
            if (ExiledCastableWith(card, playerId) is not null) yield return card.Id;
    }

    /// <summary>The extra cost of casting from the graveyard, if the card has one.</summary>
    private ExtraCost? GraveyardCost(Card card) =>
        State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version) || card.Definition.Flashback is not null
        || card.Definition.Disturb is not null || HasGrantedFlashback(card)
            ? null
            : GraveyardRightUsed(card) is { } right ? right.Extra
            : card.Definition.GraveyardCastCost
              ?? (IsJumpStartCast(card) ? new ExtraCost(1) : null)
              ?? (IsGrantedRetraceCast(card) ? new ExtraCost(1) { DiscardFilter = new ObjectFilter(CardType.Land) } : null)
              ?? (CastWithGraveyardArtifactsPermission(card) ? new ExtraCost(0, null, 1, GraveyardArtifactsLife(card.Owner)) : null)
              ?? OncePerTurnGraveyardPermissions(card, card.Owner).Select(p => p.Definition.GraveyardCastOncePerTurn!.Extra).FirstOrDefault(e => e is not null);

    /// <summary>Jump-start (rule 702.133): the card may be cast from its owner's graveyard by paying its mana cost and discarding a card.</summary>
    /// <summary>Retrace granted by a permanent its owner controls ("Merfolk and Druid cards in your graveyard have retrace", rule 702.81).</summary>
    private bool HasGrantedRetrace(Card card) =>
        card.Zone == Zone.Graveyard && !card.Is(CardType.Land)
        && (State.PermanentsControlledBy(card.Owner).Any(p => p.HasTextAbilities && p.Definition.GrantsRetraceInGraveyard is { } granted && Matches(granted, card, card.Owner, p, p.Controller)
                && (!p.Definition.GrantsRetraceYourTurnOnly || State.ActivePlayer == p.Controller))
            || State.Emblems.Select(State.GetCard).Any(e => e.Owner == card.Owner && e.Definition.GrantsRetraceInGraveyard is { } byEmblem && Matches(byEmblem, card, card.Owner, e, e.Owner)));

    /// <summary>The card would be cast with a granted retrace: no other permission to cast it from the graveyard applies, so it costs discarding a land card.</summary>
    private bool IsGrantedRetraceCast(Card card) =>
        HasGrantedRetrace(card) && !IsJumpStartCast(card) && card.Definition.Flashback is null && !HasGrantedFlashback(card)
        && !State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version)
        && GraveyardRightUsed(card) is null && card.Definition.GraveyardCastCost is null && !HadesPermission(card.Owner) && !GraveyardFilterPermission(card);

    private bool HasJumpStart(Card card) => card.Definition.Keywords.Contains("Jump-start", StringComparer.OrdinalIgnoreCase)
        || State.JumpStartGranted.Any(g => g.Card == card.Id && g.Version == card.Version && g.Turn == State.TurnNumber); // "gains jump-start until end of turn"

    /// <summary>
    /// The card in its owner's graveyard would be cast with jump-start: no other permission to cast it from there applies
    /// (an effect's permission, flashback, a right or cost of its own), so it costs a discard and is exiled as it leaves the stack (702.133a).
    /// </summary>
    private bool IsJumpStartCast(Card card) =>
        card.Zone == Zone.Graveyard && HasJumpStart(card) && card.Definition.Flashback is null && !HasGrantedFlashback(card)
        && !State.PlayableFromGraveyard.Any(p => p.Card == card.Id && p.Version == card.Version)
        && GraveyardRightUsed(card) is null && card.Definition.GraveyardCastCost is null && !HadesPermission(card.Owner) && !GraveyardFilterPermission(card);

    /// <summary>
    /// "During your turn, you may play cards from your graveyard", "you may play lands and cast spells from your graveyard" (a permanent
    /// the player controls says so).
    /// </summary>
    private bool HadesPermission(PlayerId player) =>
        State.PermanentsControlledBy(player).Any(c => c.HasTextAbilities && (c.Definition.PlayFromGraveyard || (c.Definition.PlayFromGraveyardOnYourTurn && State.ActivePlayer == player)));

    /// <summary>The life a permanent the player controls asks to cast artifact spells from their graveyard (0: no such permission).</summary>
    private int GraveyardArtifactsLife(PlayerId player) =>
        State.PermanentsControlledBy(player).Where(c => c.HasTextAbilities && c.Definition.GraveyardArtifactsForLife > 0)
            .Select(c => c.Definition.GraveyardArtifactsForLife).DefaultIfEmpty(0).Min();

    /// <summary>
    /// The card would be cast from its owner's graveyard through "cast artifact spells from your graveyard by paying N life" (no other
    /// permission to cast it from there applies), so it pays that life and enters with a finality counter.
    /// </summary>
    private bool CastWithGraveyardArtifactsPermission(Card card) =>
        card.Zone == Zone.Graveyard && card.Is(CardType.Artifact) && card.Definition.GraveyardCastCost is null && card.Definition.GraveyardCastIf is null
        && !HadesPermission(card.Owner) && !GraveyardFilterPermission(card) && !Has(card.Owner, Replacements.PermanentsFromGraveyard) && GraveyardArtifactsLife(card.Owner) > 0;

    /// <summary>"This turn, you may cast [filter] spells from your graveyard": whether the card in its owner's graveyard is one of them.</summary>
    private bool HasGraveyardCastRight(Card card) => GraveyardCastRightsFor(card).Any();

    /// <summary>The graveyard cast rights (this turn's, and those of permanents its owner controls) that let the card be cast from there.</summary>
    private List<GraveyardCastRight> GraveyardCastRightsFor(Card card)
    {
        if (card.Zone != Zone.Graveyard || card.Is(CardType.Land) || card.Definition.Disturb is not null) return new(); // the back face is cast only with disturb
        var rights = State.GraveyardCastRights.Where(r => r.Player == card.Owner && r.Turn == State.TurnNumber).ToList();
        foreach (var p in State.PermanentsControlledBy(card.Owner).Where(p => p.HasTextAbilities && p.Definition.GraveyardCastFilter is not null))
            if (p.Definition.GraveyardCastWhile is not { } cond || Holds(cond, card.Owner, p))
                rights.Add(new GraveyardCastRight(card.Owner, State.TurnNumber, p.Definition.GraveyardCastFilter!) { Extra = p.Definition.GraveyardCastExtra, Finality = p.Definition.GraveyardCastRightFinality });
        foreach (var emblem in State.Emblems.Select(State.GetCard).Where(e => e.Owner == card.Owner && e.Definition.Precincts?.EmblemCastsFromGraveyardExiling is not null))
            rights.Add(new GraveyardCastRight(card.Owner, State.TurnNumber, emblem.Definition.Precincts!.EmblemCastsFromGraveyardExiling!) { ExileInstead = true });
        return rights.Where(r => Matches(r.Filter with { Controller = ControllerFilter.Any }, card, card.Owner, null, r.Player)).ToList();
    }

    /// <summary>The graveyard cast right a card cast from its graveyard is cast through: one without an extra cost if any, else the first.</summary>
    /// A right good for one spell only ("you may cast a creature spell from your graveyard this turn") is used last.
    private GraveyardCastRight? GraveyardRightUsed(Card card) =>
        GraveyardCastRightsFor(card) is { Count: > 0 } rights
            ? rights.FirstOrDefault(r => r.Extra is null && !r.OneSpell && !r.ExileInstead) ?? rights.FirstOrDefault(r => r.Extra is null && !r.OneSpell) ?? rights.FirstOrDefault(r => r.Extra is null) ?? rights[0] : null;

    /// <summary>The "you may play cards exiled with [this] this turn" permission that lets <paramref name="player"/> play this exiled card, if any.</summary>
    private ExiledWithPlayRight? ExiledWithPlayRightFor(Card card, PlayerId player) =>
        card.Zone == Zone.Exile && card.ExiledWith is { } with
            ? State.ExiledWithPlayRights.FirstOrDefault(r => r.Player == player && (r.Turn == State.TurnNumber || r.Turn == int.MaxValue) && r.Source == with.Source && r.SourceVersion == with.Version
                    && (r.Filter is not { } mayCast || Matches(mayCast with { Controller = ControllerFilter.Any }, card, card.Owner, null, player)))
              ?? (PlaysExiledForLife(card, player) is { } holder ? new ExiledWithPlayRight(holder.Id, holder.Version, player, State.TurnNumber, 0) : null)
            : null;

    /// <summary>"During your turn, you may play cards exiled with this": the permanent letting <paramref name="player"/> play the card now, if one does.</summary>
    private Card? PlaysExiledForLife(Card card, PlayerId player) =>
        card.Zone == Zone.Exile && card.ExiledWith is { } with && State.ActivePlayer == player
        && State.GetCard(with.Source) is { Zone: Zone.Battlefield } holder && holder.Version == with.Version && holder.Controller == player && holder.HasTextAbilities
        && ((holder.Definition.ExtraRules & Cards.ExtraRules.PlayExiledWithThisOnYourTurnForLife) != 0
            || ((holder.Definition.ExtraRules & Cards.ExtraRules.PlayExiledWithThisOnYourTurnIfOpponentLostLife) != 0
                && State.OpponentsOf(player).Any(o => State.GetPlayer(o).LifeLostThisTurn > 0))) ? holder : null;

    /// <summary>
    /// A card in a graveyard that only a "cast it as an Adventure" permission lets <paramref name="player"/> cast from there: it can't be cast as
    /// the card itself.
    /// </summary>
    private bool OnlyAsAdventure(Card card, PlayerId player, bool sorcerySpeed)
    {
        if (card.Zone != Zone.Graveyard) return false;
        var adventureOnly = State.PlayableFromGraveyard.Where(p => p.AdventureOnly && p.Card == card.Id && p.Version == card.Version).ToList();
        if (adventureOnly.Count == 0) return false;
        var saved = State.PlayableFromGraveyard.ToList();
        State.PlayableFromGraveyard.RemoveAll(adventureOnly.Contains);
        try { return !CanCast(card, player, sorcerySpeed); }
        finally { State.PlayableFromGraveyard.Clear(); State.PlayableFromGraveyard.AddRange(saved); } // in their order
    }

    /// <summary>"You may activate abilities of creatures you control as though those creatures had haste."</summary>
    private bool ActivatesAsThoughHaste(Card creature, PlayerId player) =>
        creature.IsCreature && creature.Controller == player
        && State.PermanentsControlledBy(player).Any(c => c.HasTextAbilities && c.Definition.YourCreaturesActivateAsThoughHaste);

    /// <summary>The permanent whose "you may cast … from among cards you own exiled with this" lets <paramref name="player"/> cast this card now.</summary>
    private Card? StaticExiledWithPermission(Card card, PlayerId player) =>
        PlaysOwnExiledWithCounter(card, player) is { } countersHolder ? countersHolder :
        card.Zone == Zone.Exile && card.ExiledWith is { } with
        && State.GetCard(with.Source) is { Zone: Zone.Battlefield, HasTextAbilities: true } holder && holder.Version == with.Version
        && !(holder.Definition.CastExiledWithThisOncePerTurn && State.ExiledWithSpellsCast.Contains((holder.Id, holder.Version, State.TurnNumber)))
        && (holder.Definition.CastExiledWithThisEachPlayerNotOwned ? card.Owner != player && State.ActivePlayer == player
            : holder.Definition.CastExiledWithThisEachPlayer ? State.ActivePlayer == player
            : holder.Definition.CastExiledWithThisAnyOwner ? holder.Controller == player : card.Owner == player && holder.Controller == player)
        && !(holder.Definition.CastExiledWithThisOneSpellPerTurn && !card.Is(CardType.Land)
             && State.ExiledWithSpellsCast.Contains((holder.Id, holder.Version, State.TurnNumber)))
        && holder.Definition.CastExiledWithThis is { } filter && (!holder.Definition.CastExiledWithThisYourTurn || State.ActivePlayer == player)
        && (!card.Is(CardType.Land) || holder.Definition.CastExiledWithThisPlay)
        && (holder.Definition.CastExiledWithThisWhile is not { } exiledWhile || Holds(exiledWhile, player, holder))
        && Matches(filter with { Controller = ControllerFilter.Any }, card, player, holder, player)
            ? holder : null;

    /// <summary>Exiled cards <paramref name="player"/> may currently play.</summary>
    private IEnumerable<CardId> PlayableExile(PlayerId player) =>
        State.GetPlayer(player).Exile.Where(id => StaticExiledWithPermission(State.GetCard(id), player) is not null).Concat(
        State.Cards.Values.Where(c => c.ExiledBy == player && PlaysCardsYouExiledWithCounter(c, player) is not null).Select(c => c.Id)).Concat(
        (State.Battlefield.Any(id => State.GetCard(id).Definition is { CastExiledWithThisEachPlayerNotOwned: true } or { CastExiledWithThisAnyOwner: true } or { CastExiledWithThisEachPlayer: true })
            ? State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.Owner != player && StaticExiledWithPermission(c, player) is not null).Select(c => c.Id)
            : Enumerable.Empty<CardId>())).Concat(
        State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is not null && ExiledWithPlayRightFor(c, player) is not null).Select(c => c.Id)).Concat(
        ExilePermissions(player).Select(p => p.Card)).Concat(
        // "You may cast this card from exile."
        State.GetPlayer(player).Exile.Where(id => State.GetCard(id) is { FaceDown: false } own && own.Definition.CastFromExileItself && !own.Is(CardType.Land))).Distinct().ToList();

    /// <summary>While set, a permission for some spell types covers only the face about to be cast (not an Adventure the card could be cast as).</summary>
    private bool _exileFaceStrict;

    /// <summary>The permissions to play a card from exile (<see cref="GameState.PlayableFromExile"/>) the player can use now.</summary>
    private IEnumerable<PlayableFromExile> ExilePermissions(PlayerId player) =>
        State.PlayableFromExile.Where(p => p.Player == player && p.UntilTurn >= State.TurnNumber
                                           && State.GetCard(p.Card) is { Zone: Zone.Exile } c && c.Version == p.Version
                                           && (!p.PermanentsOnly || c.Definition.Types.IsPermanent())
                                           && (!p.LandsOnly || c.Is(CardType.Land))
                                           // "If it's an instant or sorcery spell": the face being cast; when listing, an Adventure counts too.
                                           && (p.CastTypes == 0 || (c.Definition.Types & p.CastTypes) != 0
                                               || !_exileFaceStrict && !c.AsAdventure && c.PrintedDefinition.Adventure is { } adventure && (adventure.Types & p.CastTypes) != 0)
                                           // "Noncreature spells from among them": the face being cast; when listing, an Adventure counts too.
                                           && (p.NotCastTypes == 0 || (c.Definition.Types & p.NotCastTypes) == 0
                                               || !_exileFaceStrict && !c.AsAdventure && c.PrintedDefinition.Adventure is { } notAdventure && (notAdventure.Types & p.NotCastTypes) == 0)
                                           // "Red spells from among them": likewise.
                                           && (p.CastFilter is not { } castable || Matches(castable with { Controller = ControllerFilter.Any }, c, c.Owner, null, player)
                                               || !_exileFaceStrict && !c.AsAdventure && c.PrintedDefinition.Adventure is not null)
                                           && !(p.LaterTurnOnly && State.TurnNumber <= p.MadeOnTurn)
                                           && (p.While is not { } condition || Holds(condition, player, null))
                                           && (p.LoreSource is not { } lore || State.LoreCounterTurns.Contains((lore.Card, lore.Version, State.TurnNumber)))
                                           && (p.WhileControlling is not { } held || State.GetCard(held.Card) is { Zone: Zone.Battlefield } holder && holder.Version == held.Version && holder.Controller == player)
                                           && (p.WhileOnBattlefield is not { } kept || State.GetCard(kept.Card) is { Zone: Zone.Battlefield } keeper && keeper.Version == kept.Version)
                                           && (p.MaxManaValue is not { } most || ManaValueOf(c) <= Eval(most, new EffectContext(player,
                                               p.WhileControlling is { } by ? State.GetCard(by.Card) : c, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))));

    /// <summary>"During combat, players can't cast spells or activate abilities that aren't mana abilities."</summary>
    private bool CombatLockdown() =>
        State.Step.GetPhase() == Phase.Combat && State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.NoSpellsOrAbilitiesDuringCombat);

    /// <summary>
    /// "The top card of your library has plot. The plot cost is equal to its mana cost. You may plot nonland cards from the top of your
    /// library": the top card, if nonland, gets a plot ability usable from there (and its own plot abilities work from there too).
    /// Cards no longer on top lose it.
    /// </summary>
    private void GrantLibraryTopPlot(Player player)
    {
        foreach (var card in player.Library.Select(State.GetCard).Where(c => c.GrantedAbilities.Count > 0)) card.GrantedAbilities.Clear();
        if (player.Library.Count == 0) return;
        var granter = State.PermanentsControlledBy(player.Id).FirstOrDefault(c => c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.LibraryTopHasPlot) != 0);
        if (granter is null) return;
        var top = State.GetCard(player.Library[0]);
        if (top.Is(CardType.Land)) return;
        var own = top.Definition.Abilities.OfType<ActivatedAbility>().Where(a => a.Cost.Plot && a.Cost.FromHand)
            .Select(a => a with { Cost = a.Cost with { FromHand = false }, GrantedBy = granter.Id, Text = $"{a.Text} (from the top of your library)" });
        var granted = own.ToList<AbilityDefinition>();
        if (!top.Definition.NoManaCost)
            granted.Add(new ActivatedAbility
            {
                Cost = new AbilityCost(top.Definition.ManaCost) { Plot = true },
                SpecialAction = true,
                SorcerySpeed = true,
                Effects = Array.Empty<Effect>(),
                GrantedBy = granter.Id,
                Text = $"Plot {top.Definition.ManaCost} (from the top of your library): exile this card. Cast it as a sorcery on a later turn without paying its mana cost.",
            });
        top.GrantedAbilities.AddRange(granted);
    }

    /// <summary>
    /// "Each outlaw creature card in your graveyard has encore {X}, where X is its mana value": the matching cards in the player's graveyard
    /// get an encore ability while the player controls a permanent with that ability (worked out whenever the player's actions are listed).
    /// </summary>
    /// <summary>"Each creature card in your hand has ninjutsu {2}{U}{B}" (702.49): a ninjutsu ability for each such permanent of the player's.</summary>
    private void GrantHandNinjutsu(Player player)
    {
        foreach (var card in player.Hand.Select(State.GetCard))
            card.GrantedAbilities.RemoveAll(a => a.GrantedBy is not null && a is ActivatedAbility { Cost.Ninjutsu: true });
        var granters = State.PermanentsControlledBy(player.Id).Where(c => c.HasTextAbilities && c.Definition.HandCreaturesHaveNinjutsu is not null).ToList();
        if (granters.Count == 0) return;
        foreach (var card in player.Hand.Select(State.GetCard).Where(c => c.Definition.Types.HasFlag(CardType.Creature)).ToList())
            foreach (var granter in granters)
            {
                var cost = granter.Definition.HandCreaturesHaveNinjutsu!;
                card.GrantedAbilities.Add(new ActivatedAbility
                {
                    Cost = new AbilityCost(cost) { Ninjutsu = true },
                    Effects = new Effect[] { new NinjutsuEnter() },
                    GrantedBy = granter.Id,
                    Text = $"Ninjutsu {cost}",
                });
            }
    }

    /// <summary>"Each land card in your hand has cycling {R}" (702.29): a cycling ability for each permanent that gives it.</summary>
    private void GrantHandCycling(Player player)
    {
        foreach (var card in player.Hand.Select(State.GetCard))
            card.GrantedAbilities.RemoveAll(a => a.GrantedBy is not null && a is ActivatedAbility { IsCycling: true });
        foreach (var granter in State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities && c.Definition.HandCardsHaveCycling is { } gives
                     && (gives.EachPlayer || c.Controller == player.Id)).ToList())
        {
            var gives = granter.Definition.HandCardsHaveCycling!;
            foreach (var card in player.Hand.Select(State.GetCard)
                         .Where(c => Matches(gives.Filter with { Controller = ControllerFilter.Any }, c, player.Id, granter, player.Id)).ToList())
                card.GrantedAbilities.Add(new ActivatedAbility
                {
                    Cost = new AbilityCost(gives.Cost) { FromHand = true },
                    Effects = new Effect[]
                    {
                        gives.Type is null ? new DrawCards(1, Subject.You)
                            : new SearchLibrary(new ObjectFilter(Subtype: gives.Type, Controller: ControllerFilter.Any), 1, Zone.Hand) { Reveal = true },
                    },
                    IsCycling = true,
                    GrantedBy = granter.Id,
                    Text = gives.Type is null ? $"Cycling {gives.Cost}" : $"{gives.Type}cycling {gives.Cost}",
                });
        }
    }

    private void GrantGraveyardEncore(Player player)
    {
        foreach (var card in player.Graveyard.Select(State.GetCard))
            card.GrantedAbilities.RemoveAll(a => a.GrantedBy is not null && a.Effects is [Encore] or [CreateTokenCopy { Embalm: true }]);
        // Embalm granted until end of turn (rule 702.128a), its cost the card's mana cost.
        foreach (var (id, version, granter, turn) in State.EmbalmGranted)
        {
            if (turn != State.TurnNumber || State.GetCard(id) is not { Zone: Zone.Graveyard } embalming || embalming.Version != version || embalming.Owner != player.Id) continue;
            if (embalming.GrantedAbilities.Any(a => a.Effects is [CreateTokenCopy { Embalm: true }])) continue;
            var cost = embalming.Definition.ManaCost;
            embalming.GrantedAbilities.Add(new ActivatedAbility
            {
                Cost = new AbilityCost(cost, false, true) { FromGraveyard = true },
                SorcerySpeed = true,
                Effects = new Effect[]
                {
                    new CreateTokenCopy(Subject.Self, 1) { SetColors = new[] { "W" }, AddSubtypes = new[] { "Zombie" }, NoManaCost = true, Embalm = true },
                },
                GrantedBy = granter,
                Text = $"Embalm {cost} ({cost}, Exile this card from your graveyard: Create a token that's a copy of it, except it's a white Zombie in addition to its other types and has no mana cost. Embalm only as a sorcery.)",
            });
        }
        // "Each Sliver creature card in your graveyard has unearth {2}" (702.84a).
        var unearthers = State.PermanentsControlledBy(player.Id).Where(c => c.HasTextAbilities && c.Definition.GraveyardCardsHaveUnearth is not null).ToList();
        foreach (var card in unearthers.Count == 0 ? new List<Card>() : player.Graveyard.Select(State.GetCard).ToList())
            foreach (var unearther in unearthers.Where(g => Matches(g.Definition.GraveyardCardsHaveUnearth! with { Controller = ControllerFilter.Any }, card, player.Id, g, player.Id)))
            {
                var cost = unearther.Definition.GraveyardUnearthCost ?? ManaCost.Zero;
                card.GrantedAbilities.Add(new ActivatedAbility
                {
                    Cost = new AbilityCost(cost) { FromGraveyard = true },
                    SorcerySpeed = true,
                    Effects = new Effect[]
                    {
                        new PutOntoBattlefield(Subject.Self) { ExileIfLeaves = true, AddKeywords = new[] { Keyword.Haste } },
                        new AtNextEndStepAbout(Subject.Self, new Effect[] { new ExileIt(Subject.Triggered) }),
                    },
                    GrantedBy = unearther.Id,
                    Text = $"Unearth {cost}",
                });
            }
        GrantScavenge(player);
        var granters = State.PermanentsControlledBy(player.Id).Where(c => c.HasTextAbilities && c.Definition.GraveyardCardsHaveEncore is not null).ToList();
        if (granters.Count == 0) return;
        foreach (var card in player.Graveyard.Select(State.GetCard).ToList())
        {
            var granter = granters.FirstOrDefault(g => Matches(g.Definition.GraveyardCardsHaveEncore! with { Controller = ControllerFilter.Any }, card, player.Id, g, player.Id));
            if (granter is null) continue;
            int value = card.ManaValue;
            card.GrantedAbilities.Add(new ActivatedAbility
            {
                Cost = new AbilityCost(ManaCost.Parse($"{{{value}}}"), false, true) { FromGraveyard = true },
                SorcerySpeed = true,
                Effects = new Effect[] { new Encore() },
                GrantedBy = granter.Id,
                Text = $"Encore {{{value}}}",
            });
        }
    }

    /// <summary>The permanent's loyalty ability for this turn, or one it may activate "as though none had been activated".</summary>
    private static void UseLoyaltyActivation(Card source)
    {
        if (source.LoyaltyActivatedThisTurn && source.ExtraLoyaltyActivationsThisTurn > 0) source.ExtraLoyaltyActivationsThisTurn--;
        source.LoyaltyActivatedThisTurn = true;
    }

    private bool CanActivate(Card source, ActivatedAbility ability, int index, PlayerId player, bool sorcerySpeed)
    {
        ability = WithFreeCycling(ability, player);
        // A choice of costs: activatable when one of them can be paid.
        if (ability.CostOptions is { } costOptions)
            return costOptions.Any(o => CanActivate(source, ability with { Cost = o.Cost, CostOptions = null }, index, player, sorcerySpeed));
        // "Exile a creature card from your graveyard and pay its mana cost": activatable when some card's cost can be paid.
        if (ability.Cost.PaysExiledCardsManaCost)
            return CardsPayableForTheirCost(source, ability, player).Any(c => CanActivate(source, PayingFor(ability, c), index, player, sorcerySpeed));
        if (CombatLockdown() && !IsManaAbility(ability)) return false;
        // "Players can't activate abilities of cards in graveyards" (mana abilities too).
        if (source.Zone == Zone.Graveyard && State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.GraveyardCardAbilitiesCantBeActivated)) return false;
        // "Its activated abilities can't be activated" (mana abilities too).
        if (source.Zone == Zone.Battlefield && source.AbilitiesCantBeActivated) return false;
        if (source.Zone == Zone.Battlefield && source.Has(Keyword.CantActivateNonManaAbilities) && !IsManaAbility(ability)) return false;
        if (State.ActivationLockedFor(source, player)) return false;
        // "Only the player this creature is attacking may activate this ability."
        if (ability.OnlyAttackedPlayer && !(State.Combat?.FindAttack(source.Id) is { Planeswalker: null } attack && attack.Defender == player)) return false;
        if (OnlyManaAndLoyaltyAbilities(player) && !IsManaAbility(ability) && ability.Cost is { Loyalty: null, LoyaltyX: false, ExileFaceDown: false, Plot: false }) return false;
        if (ability.Cost.UnattachEquipment && !State.Battlefield.Select(State.GetCard).Any(c => c.AttachedTo == source.Id && c.HasSubtype("Equipment"))) return false;
        // "Exile one or more [creature] cards from your graveyard": enough such cards to exile at least MinX of them.
        if (ability.Cost.ExileGraveyardX && ExilableFromGraveyard(State.GetPlayer(player), ability.Cost.Extra ?? new ExtraCost(), source.Id).Count < Math.Max(ability.MinX, 0)) return false;
        // Loyalty abilities: sorcery timing (or instant timing through an effect), one per planeswalker per turn (606.3).
        bool loyaltyTiming = sorcerySpeed || State.GetPlayer(player).InstantLoyaltySubtypes.Any(source.HasSubtype)
            || (source.Definition.LoyaltyAtInstantSpeedIfEnteredThisTurn && source.HasTextAbilities && source.ZoneChangedTurn == State.TurnNumber);
        // "Players can't activate planeswalkers' loyalty abilities."
        if ((ability.Cost.Loyalty is not null || ability.Cost.LoyaltyX) && source.Is(CardType.Planeswalker)
            && State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.NoPlaneswalkerLoyaltyAbilities)) return false;
        bool loyaltyUsed = source.LoyaltyActivatedThisTurn && source.ExtraLoyaltyActivationsThisTurn == 0;
        if (ability.Cost.LoyaltyX && (!loyaltyTiming || loyaltyUsed)) return false; // −X: X can be 0
        if (ability.Cost.Loyalty is { } loyalty)
        {
            // ... and enough loyalty to pay.
            if (!loyaltyTiming || loyaltyUsed) return false;
            int net = loyalty + LoyaltyCostIncrease(player, source);
            if (net < 0 && source.CounterCount(CounterKind.Loyalty) < -net) return false;
        }
        // "During your turn, you may activate equip abilities any time you could cast an instant."
        bool instantEquip = ability.IsEquip && State.ActivePlayer == player && Has(player, Replacements.EquipAtInstantSpeedOnYourTurn);
        if (ability.SorcerySpeed && !sorcerySpeed && !instantEquip) return false;
        if (ability.TimingAsCast && (!TimingAllows(source, player, sorcerySpeed) || SpellsForbidden(player))) return false;
        if (ability.OncePerTurn && source.ActivatedThisTurn.Contains(index)) return false;
        if (ability.Boast && !MayBoast(player, source, index)) return false;
        // "Activated abilities of lands your opponents control can't be activated unless they're mana abilities."
        if (source.Is(CardType.Land) && !IsManaAbility(ability) && State.OpponentsOf(source.Controller).Any(o => State.PermanentsControlledBy(o).Any(c => (c.Replaces & Replacements.AnyManaForItsAbilities) != 0)))
            return false;
        if (ability.PowerUp && State.PowerUpsForbidden) return false;
        if (ability.OnlyOnce && (ability.PowerUp
                ? source.PowerUpActivations.GetValueOrDefault(index) >= 1 + State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Definition.PowerUpExtraActivation)
                : source.ActivatedEver.Contains(index) && !(ability.Exhaust && ExhaustMayBeActivatedAgain(player)))) return false;
        // "Activated abilities of sources with the chosen name can't be activated" (mana abilities aside).
        if (!IsManaAbility(ability) && State.Battlefield.Select(State.GetCard)
                .Any(c => (c.Replaces & Replacements.StopsChosenNameAbilities) != 0 && c.ChosenName == source.Name)) return false;
        if (ability.Cost.ReturnSelfToHand && source.Zone != Zone.Battlefield) return false;
        if (ability.Cost.SelfToLibraryBottom && source.Zone != Zone.Battlefield) return false;
        if (ability.Cost.SacrificeSelf && source.Zone == Zone.Battlefield && !CanBeSacrificedForCost(source, player)) return false;
        if (ability.Cost.TapGranter && (ability.GrantedBy is not { } granter || State.GetCard(granter) is not { Zone: Zone.Battlefield, Tapped: false })) return false;
        if (ability.Cost.UnattachGranter && (ability.GrantedBy is not { } unattached || State.GetCard(unattached) is not { Zone: Zone.Battlefield } unattachedCard
            || unattachedCard.AttachedTo != source.Id)) return false;
        if (ability.Cost.UnattachSelf && (source.Zone != Zone.Battlefield || source.AttachedTo is null)) return false;
        if (ability.Cost.ExileGranter && (ability.GrantedBy is not { } exiled || State.GetCard(exiled) is not { Zone: Zone.Battlefield })) return false;
        if (ability.Cost.SacrificeGranter && (ability.GrantedBy is not { } sacrificed || State.GetCard(sacrificed) is not { Zone: Zone.Battlefield } sacrificedCard
            || !CanBeSacrificedForCost(sacrificedCard, player))) return false;
        if (ability.ActivationCondition is { } condition && !(ability.Cost.ExileFaceDown && ForetellsOnAnyTurn(player)) && !Holds(condition, player, source)) return false;
        if (ability.Cost.Tap && (source.Tapped || (source.IsSummoningSick && !ActivatesAsThoughHaste(source, player)))) return false;
        if (ability.Cost.UntapSelf && (!source.Tapped || (source.IsSummoningSick && !ActivatesAsThoughHaste(source, player)))) return false;
        if (ability.Cost.Ninjutsu && UnblockedAttackers(player).Count == 0) return false;
        if (ability.Cost.RemoveCounters > 0 && source.CounterCount(ability.Cost.RemoveCounterKind) < ability.Cost.RemoveCounters) return false;
        if (!CanPayExtra(player, TapsOthers(ability.Cost, ability.Cost.Extra), source.Id)) return false;
        if (ability.Cost.SnowMana > 0 && SnowSourcesFor(player, ability.Cost.Tap ? source.Id : null) < ability.Cost.SnowMana) return false;
        bool targetingBefore = _abilityTargeting;
        _abilityTargeting = true;
        bool anyTargets;
        int announcedBefore = _announcedX;
        try
        {
            // "Target card with mana value X": X isn't announced yet, so any X that could be paid for may be the one with a target.
            if (_announcedX < 0 && ability.Targets.Any(t => t.Filter is { ManaValueIsX: true }) && ActivationCost(source, ability, player, null) is { XCount: > 0 } withX)
            {
                int most = MaxAffordableX(source, ability, player, withX);
                anyTargets = false;
                for (_announcedX = ability.MinX; _announcedX <= most && !anyTargets; _announcedX++) anyTargets = HasLegalTargets(ability, player, source.Id);
            }
            else if (_announcedX < 0 && ability.XFromDiscardedManaValue) anyTargets = DiscardableManaValues(ability, player, source).Count > 0;
            else
            {
                // "Power X or less" with X counters or permanents given up as a cost: the greatest X reaches the most targets.
                if (_announcedX < 0 && ability.Targets.Any(BoundedByX) && MostXFromCost(ability, player, source) is { } greatestX) _announcedX = greatestX;
                anyTargets = HasLegalTargets(ability, player, source.Id);
            }
        }
        finally { _abilityTargeting = targetingBefore; _announcedX = announcedBefore; }
        if (!anyTargets) return false;
        var needed = ActivationCost(source, ability, player, null).PlusGeneric(ability.Cost.SnowMana)
            .WithX(ability.XIs is { } fixedX ? Math.Max(0, Eval(fixedX, new EffectContext(player, source, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))) : ability.MinX);
        // Creatures tapped for mana of the cost: those that add no mana themselves can't make the rest harder to pay.
        if (ability.TapCreaturesForMana)
            needed = TapForManaReduced(needed, State.PermanentsControlledBy(player).Count(c => c.IsCreature && !c.Tapped && c.Id != source.Id && c.ManaOptions.Count == 0));
        return AbilityManaUsable(source, ability, player, needed) is not null;
    }

    /// <summary>A cost with up to <paramref name="creatures"/> of its mana symbols paid by tapping creatures instead (generic first, then colored).</summary>
    private static ManaCost TapForManaReduced(ManaCost cost, int creatures)
    {
        int generic = Math.Min(creatures, cost.Generic);
        var reduced = cost.MinusGeneric(generic);
        int left = creatures - generic;
        foreach (var color in reduced.Pips.ToList())
        {
            if (left-- <= 0) break;
            reduced = reduced.MinusColored(color, 1);
        }
        return reduced;
    }

    /// <summary>"You may pay {0} rather than pay the power-up cost of the first power-up ability you activate during each of your turns."</summary>
    private bool FreePowerUpAvailable(PlayerId player) =>
        State.ActivePlayer == player && State.GetPlayer(player).PowerUpsThisTurn == 0
        && State.PermanentsControlledBy(player).Any(c => c.HasTextAbilities && c.Definition.FreeFirstPowerUp);

    /// <summary>"You may pay {0} rather than pay the equip cost of the first equip ability you activate each turn."</summary>
    private bool FreeEquipAvailable(PlayerId player) =>
        State.GetPlayer(player).EquipsThisTurn == 0
        && State.PermanentsControlledBy(player).Any(c => c.Definition.FreeFirstEquipIf is { } free && c.HasTextAbilities && Holds(free, player, c));

    /// <summary>
    /// An activated ability's mana cost after reductions: "costs {1} less for each …", equip discounts of the creature it
    /// targets (before targets are chosen, the best legal one), and a free first equip each turn.
    /// </summary>
    private ManaCost ActivationCost(Card source, ActivatedAbility ability, PlayerId player, IReadOnlyList<ChosenTarget>? targets, bool useFreeEquip = true)
    {
        var cost = ability.Cost.Mana;
        // "Mana of any type can be spent to activate [this]'s abilities": colored symbols can be paid with any mana.
        // "As though it were mana of any color": the colored symbols take any mana, a {C} still takes colorless mana.
        if (source.HasTextAbilities && source.Definition.Apex is { SpendAnyColorOnOwnAbilities: true })
        {
            int colorless = cost.Pips.Count(p => p == ManaType.Colorless);
            cost = new ManaCost(Math.Max(0, cost.Generic + cost.Pips.Count - colorless + cost.Hybrid.Count + cost.MonoHybrid.Count - cost.PendingGenericReduction),
                Enumerable.Repeat(ManaType.Colorless, colorless).ToList(), null, cost.XCount) { Phyrexian = cost.Phyrexian };
        }
        if ((source.Replaces & Replacements.AnyManaForItsAbilities) != 0 && cost.Pips.Count > 0)
            cost = new ManaCost(Math.Max(0, cost.Generic + cost.Pips.Count + cost.Hybrid.Count + cost.MonoHybrid.Count - cost.PendingGenericReduction), Array.Empty<ManaType>(), null, cost.XCount);
        // "Abilities your opponents activate cost {1} more to activate unless they're mana abilities" (rule 601.2f, applied before reductions).
        foreach (var taxer in State.Battlefield.Select(State.GetCard))
            foreach (var increase in taxer.Abilities.OfType<AbilityCostIncrease>())
                if ((increase.Sources is { } taxed ? Matches(taxed with { Controller = ControllerFilter.Any }, source, source.Controller, taxer, taxer.Controller) : !IsManaAbility(ability))
                        && (!increase.OpponentsOnly || State.OpponentsOf(taxer.Controller).Contains(player))
                        && (increase.While is not { } taxWhile || Holds(taxWhile, taxer.Controller, taxer)))
                        cost = cost.PlusGeneric(increase.Amount);
        if (!IsManaAbility(ability)) cost = cost.PlusGeneric(TargetingTax(player, targets, spells: false));
        // "Activated abilities of Foods you control cost {1} less", "Equip abilities you activate cost {1} less".
        foreach (var reducer in State.PermanentsControlledBy(player).Concat(State.OpponentsOf(player).SelectMany(State.PermanentsControlledBy)).ToList())
            foreach (var r in reducer.Abilities.OfType<AbilityCostReduction>())
                if ((reducer.Controller == player || r.AllPlayers) && (!r.EquipOnly || ability.IsEquip) && (!r.CyclingOnly || ability.IsCycling)
                    // Suspending, foretelling and plotting a card aren't activating an ability.
                    && (!r.NotManaAbilities || !IsManaAbility(ability) && ability.Cost is { ExileFaceDown: false, Plot: false }) && (!r.ExhaustOnly || ability.Exhaust) && (!r.BoastOnly || ability.Boast) && (!r.PowerUpOnly || ability.PowerUp) && (!r.PlotOnly || ability.Cost is { Plot: true, FromHand: true }) && (!r.NinjutsuOnly || ability.Cost.Ninjutsu)
                    // "Of creatures you control" is about permanents; "of creature cards in your graveyard" about those cards.
                    && (r.InYourGraveyard ? source.Zone == Zone.Graveyard && source.Owner == reducer.Controller
                        : source.Zone == Zone.Battlefield || r.PlotOnly || r.NinjutsuOnly || r.CyclingOnly || r.Sources.Equals(ObjectFilter.Anything))
                    && Matches(r.Sources with { Controller = ControllerFilter.Any }, source, source.Controller, reducer, player)
                    && (r.While is not { } reduceWhile || Holds(reduceWhile, reducer.Controller, reducer))
                    && (!r.FirstTargetingYourCreatureOnYourTurn || FirstTargetingOwnCreatureApplies(source, ability, player, targets))
                    && (!r.FirstOfArtifactEachTurn || (source.IsArtifact && State.GetPlayer(player).ArtifactAbilityActivationsThisTurn == 0))
                    && (!r.TargetingSelf || (targets is not null ? targets.Any(t => t.Target.Card == reducer.Id)
                        : ability.Targets.Any(spec => LegalTargets(spec, player, source.Id).Any(t => t.Card == reducer.Id)))))
                {
                    int amount = r.AmountFrom is { } from ? Eval(from, new EffectContext(player, reducer, Array.Empty<ChosenTarget>(), Array.Empty<bool>())) : r.Amount;
                    // "Can't reduce the mana in that cost to less than one mana."
                    if (r.LeavesOneMana)
                        amount = Math.Min(amount, cost.Generic + cost.Pips.Count + cost.Hybrid.Count + cost.Phyrexian.Count + cost.MonoHybrid.Count - 1);
                    cost = cost.MinusGeneric(amount);
                }
        if (ability.Cost.ExileFaceDown && State.GetPlayer(player).ForetoldACardTurn != State.TurnNumber
            && State.PermanentsControlledBy(player).Any(c => c.HasTextAbilities && c.Definition.FirstForetellEachTurnFree)) cost = ManaCost.Zero;
        if (ability.Cost.ExileFaceDown) cost = cost.MinusGeneric(State.PermanentsControlledBy(player).Where(c => c.HasTextAbilities).Sum(c => c.Definition.ForetellReduction));
        if (ability.CostReductionPer is { } per)
            cost = cost.MinusGeneric(per.InZone == Zone.Graveyard
                // "For each instant and sorcery card in your graveyard".
                ? State.GetPlayer(player).Graveyard.Select(State.GetCard).Count(c => Matches(per with { Controller = ControllerFilter.Any, InZone = null }, c, player, source, player))
                : State.Battlefield.Select(State.GetCard).Count(c => Matches(per, c, c.Controller, source, player)));
        if (ability.CostReductionPerCountersOn is { } countersOn)
            cost = cost.MinusGeneric(State.Battlefield.Select(State.GetCard).Where(c => Matches(countersOn, c, c.Controller, source, player)).Sum(c => c.CounterCount(CounterKind.PlusOnePlusOne)));
        if (ability.CostReductionPerSourceCounter is { } perCounter) cost = cost.MinusGeneric(source.CounterCount(perCounter));
        if (ability.CostReductionIf is { } reduceIf && Holds(reduceIf, player, source))
        {
            cost = cost.MinusGeneric(ability.CostReductionAmount);
            if (ability.CostReductionMana is { } less)
            {
                cost = cost.MinusGeneric(less.Generic);
                foreach (var color in less.Pips) cost = cost.MinusColored(color, 1);
            }
        }
        if (ability.CostReductionIfTargets is { } reduceFor
            && (targets is not null ? targets.Select(t => t.Target.Card) : ability.Targets.SelectMany(spec => LegalTargets(spec, player, source.Id)).Select(t => t.Card))
               .OfType<CardId>().Any(id => Matches(reduceFor with { Controller = ControllerFilter.Any }, State.GetCard(id), State.GetCard(id).Controller, source, player)))
            cost = cost.MinusGeneric(ability.CostReductionAmount);
        if (ability.IsEquip && source.HasTextAbilities && source.Definition.EquipCostsLessIfTargets is var (lessFor, less2)
            && (targets is not null ? targets.Select(t => t.Target.Card) : ability.Targets.SelectMany(spec => LegalTargets(spec, player, source.Id)).Select(t => t.Card))
               .OfType<CardId>().Any(id => Matches(lessFor with { Controller = ControllerFilter.Any }, State.GetCard(id), State.GetCard(id).Controller, source, player)))
            cost = cost.MinusGeneric(less2);
        // "Costs {X} less, where X is the power of the creature it targets": before targets are chosen, the greatest among those it could target.
        if (ability.CostReductionPerTargetPower)
            cost = cost.MinusGeneric((targets is not null ? targets.Select(t => t.Target.Card) : ability.Targets.SelectMany(spec => LegalTargets(spec, player, source.Id)).Select(t => t.Card))
                .OfType<CardId>().Select(id => State.GetCard(id).Power).Append(0).Max());
        // Before targets are chosen, whether two of the player's creatures could be its targets.
        if (ability.CostReductionIfTargetsTwoOfYours && (targets is not null
                ? targets.Select(t => t.Target.Card).OfType<CardId>().Distinct().Count(id => State.GetCard(id) is { Zone: Zone.Battlefield, IsCreature: true } t && t.Controller == player) >= 2
                : ability.Targets.Count >= 2 && ability.Targets.Take(2).All(spec => LegalTargets(spec, player, source.Id).Any(t => t.Card is { } c && State.GetCard(c).Controller == player))
                  && State.PermanentsControlledBy(player).Count(c => c.IsCreature) >= 2))
            cost = cost.MinusGeneric(ability.CostReductionAmount);
        // Power-up: {X} less, X being this permanent's mana cost, if it entered this turn. A colored symbol the cost doesn't have
        // reduces its generic part instead (rule 118.7d).
        if (ability.PowerUp && Holds(new SourceEnteredThisTurn(), player, source))
        {
            var own = source.Definition.ManaCost;
            int excess = 0;
            foreach (var color in own.Pips)
            {
                var less = cost.MinusColored(color, 1);
                if (less.Pips.Count + less.Hybrid.Count + less.Phyrexian.Count == cost.Pips.Count + cost.Hybrid.Count + cost.Phyrexian.Count) excess++;
                cost = less;
            }
            // A hybrid symbol of the mana cost reduces the same hybrid symbol of the cost, else a symbol of one of its halves,
            // else the generic part. (Each printed power-up card with a hybrid mana cost has the same hybrid symbol in its cost.)
            foreach (var h in own.Hybrid)
            {
                int same = cost.Hybrid.ToList().IndexOf(h);
                if (same >= 0)
                {
                    var hybrid = cost.Hybrid.ToList();
                    hybrid.RemoveAt(same);
                    cost = new ManaCost(cost.Generic, cost.Pips, hybrid, cost.XCount) { Phyrexian = cost.Phyrexian, MonoHybrid = cost.MonoHybrid, PendingGenericReduction = cost.PendingGenericReduction };
                    continue;
                }
                var first = cost.MinusColored(h.First, 1);
                var less = first.ManaValue < cost.ManaValue ? first : cost.MinusColored(h.Second, 1);
                if (less.ManaValue == cost.ManaValue) excess++;
                cost = less;
            }
            cost = cost.MinusGeneric(own.Generic + excess);
        }
        if (ability.CostReductionFrom is { } reduceBy)
            cost = cost.MinusGeneric(Math.Max(0, Eval(reduceBy, new EffectContext(player, source, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))));
        // "Costs {1} less for each +1/+1 counter on the creature it targets" (before targets are chosen, the best legal one).
        if (ability.CostReductionPerTargetCounter)
            cost = cost.MinusGeneric((targets is not null ? targets.Select(t => t.Target.Card).OfType<CardId>()
                    : ability.Targets.SelectMany(spec => LegalTargets(spec, player, source.Id)).Select(t => t.Card).OfType<CardId>())
                .Select(State.GetCard).Select(h => h.CounterCount(CounterKind.PlusOnePlusOne)).DefaultIfEmpty(0).Max());
        if (ability.CostReductionPerTargetColor)
            cost = cost.MinusGeneric((targets is not null ? targets.Select(t => t.Target.Card).OfType<CardId>()
                    : ability.Targets.SelectMany(spec => LegalTargets(spec, player, source.Id)).Select(t => t.Card).OfType<CardId>())
                .Select(State.GetCard).Select(h => h.Colors.Distinct().Count()).DefaultIfEmpty(0).Max());
        cost = BlackLifeRule(player, cost);
        // "Spend only mana of the chosen color to activate this ability": the generic part becomes symbols of that color.
        if (ability.OnlyChosenColorMana && source.ChosenColor is { } chosenColor && Mana.ManaTypeExtensions.TryParse(chosenColor[0], out var onlyType) && cost.Generic > 0)
            cost = new ManaCost(0, cost.Pips.Concat(Enumerable.Repeat(onlyType, cost.Generic)).ToList(), cost.Hybrid, cost.XCount)
                { Phyrexian = cost.Phyrexian, MonoHybrid = cost.MonoHybrid };
        // "You may spend mana as though it were mana of any color to activate abilities of creatures you control": colored symbols take any
        // mana (a {C} still takes colorless mana, rule 609.4b).
        if (source.IsCreature && source.Controller == player && State.PermanentsControlledBy(player).Any(p => p.HasTextAbilities && p.Definition.AnyColorForYourCreatureAbilities))
        {
            var colorless = cost.Pips.Where(p => p == ManaType.Colorless).ToList();
            cost = new ManaCost(cost.Generic + cost.Pips.Count - colorless.Count + cost.Hybrid.Count + cost.MonoHybrid.Count, colorless, null, cost.XCount) { Phyrexian = cost.Phyrexian };
        }
        if (ability.PowerUp && useFreeEquip && FreePowerUpAvailable(player)) return ManaCost.Zero;
        if (!ability.IsEquip) return cost;
        if (useFreeEquip && FreeEquipAvailable(player)) return ManaCost.Zero;
        var hosts = targets is not null
            ? targets.Select(t => t.Target.Card).OfType<CardId>()
            : ability.Targets.SelectMany(spec => LegalTargets(spec, player, source.Id)).Select(t => t.Card).OfType<CardId>();
        return cost.MinusGeneric(hosts.Select(State.GetCard).Select(h => h.HasTextAbilities ? h.Definition.EquipDiscount : 0).DefaultIfEmpty(0).Max());
    }

    /// <summary>
    /// "The first activated ability you activate during your turn that targets a creature you control": it's their turn, no earlier activation this turn
    /// targeted one of their creatures, and this one does (before targets are chosen: some legal target is such a creature).
    /// </summary>
    private bool FirstTargetingOwnCreatureApplies(Card source, ActivatedAbility ability, PlayerId player, IReadOnlyList<ChosenTarget>? targets) =>
        State.ActivePlayer == player && State.GetPlayer(player).OwnCreatureAbilityActivationsThisTurn == 0
        && (targets is not null ? targets.Any(t => IsCreatureOf(t.Target, player))
            : ability.Targets.Any(spec => LegalTargets(spec, player, source.Id).Any(t => IsCreatureOf(t, player))));

    private bool IsCreatureOf(Abilities.Target t, PlayerId player) => t.Card is { } id && State.GetCard(id) is { Zone: Zone.Battlefield, IsCreature: true } c && c.Controller == player;

    /// <summary>Times a player backed out of something they were doing (a target, mode or mana payment request answered with nothing).</summary>
    private int _playerCancels;

    private readonly List<string> _failedActions = new();

    /// <summary>
    /// Legal actions that were chosen and then came to nothing without the player backing out: the list of legal actions
    /// offered something that couldn't be done, which is an engine error.
    /// </summary>
    public IReadOnlyList<string> FailedActions => _failedActions;

    private string Describe(PlayerAction action) => action switch
    {
        CastSpell c => $"cast {State.GetCard(c.Card).Name}{(c.Adventure ? $" ({State.GetCard(c.Card).PrintedDefinition.AlternativeSpellKind.ToLowerInvariant()})" : "")}{(c.Half is { } half ? half == CardDefinition.FusedHalves ? " (fused)" : $" (half {half})" : "")}{(c.Back ? " (back face)" : "")}",
        ActivateAbility a => $"activate {State.GetCard(a.Source).Name} #{a.Index}",
        _ => action.ToString() ?? "",
    };

    /// <returns>False if the action was cancelled and nothing happened.</returns>
    private async Task<bool> PerformCoreAsync(PlayerId playerId, PlayerAction action)
    {
        SyncSurveilledPermissions();
        var player = State.GetPlayer(playerId);
        switch (action)
        {
            case PlayLand play:
                // A modal double-faced card played with its back face up (rule 712.12): the permissions below look at that face.
                if (play.Back && State.GetCard(play.Card).PrintedDefinition.IsModalDoubleFaced) State.GetCard(play.Card).Transformed = true;
                await NoteExilePlayAsync(State.GetCard(play.Card), playerId);
                player.LandsPlayedThisTurn++;
                // A land played from the graveyard uses up that type's permission, unless a permission without that limit covers it.
                bool surveilledLand = State.PlayableFromGraveyard.Any(p => p.Card == play.Card && p.Version == State.GetCard(play.Card).Version && (p.FromSurveilled || p.MilledHolder is not null));
                bool mayhemLand = LandMayhemPlayable(State.GetCard(play.Card));
                if (State.GetCard(play.Card).Zone == Zone.Graveyard && !Has(playerId, Replacements.LandsFromGraveyard) && !PlaysLandsFromGraveyard(playerId)
                    && !LandTypePlayableFromGraveyard(playerId, State.GetCard(play.Card)) && !surveilledLand && !mayhemLand) player.GraveyardTypesUsedThisTurn |= CardType.Land;
                // Played with a once-per-turn permission ("play a land from your graveyard or cast …"), when nothing else lets it be played.
                var landPermission = (State.GetCard(play.Card).Zone == Zone.Outside
                                      || (State.GetCard(play.Card).Zone == Zone.Graveyard && !Has(playerId, Replacements.LandsFromGraveyard) && !PlaysLandsFromGraveyard(playerId)
                                          && !HadesPermission(playerId) && !Has(playerId, Replacements.PermanentsFromGraveyard)
                                          && !LandTypePlayableFromGraveyard(playerId, State.GetCard(play.Card)) && !surveilledLand && !mayhemLand))
                    ? OncePerTurnGraveyardPermissions(State.GetCard(play.Card), playerId).FirstOrDefault() : null;
                if (landPermission is not null) State.GraveyardCastsUsed.Add((landPermission.Id, landPermission.Version, State.TurnNumber));
                else if (State.GetCard(play.Card).Zone == Zone.Outside) State.PlayOneFromOutside.Remove((playerId, State.TurnNumber));
                // "Each land played this way enters tapped": when only that kind of permission lets it be played.
                var playedCard = State.GetCard(play.Card);
                bool landFromHand = playedCard.Zone == Zone.Hand;
                _playedExiledWith = playedCard.Zone == Zone.Exile ? playedCard.ExiledWith : null;
                NotePlayedFromExiledWith(playedCard, playerId);
                if (!landFromHand) player.PlayedOrCastNotFromHandThisTurn = true;
                bool playedTapped = playedCard.Zone == Zone.Exile && ExiledWithPlayRightFor(playedCard, playerId) is null
                    && State.PlayableFromExile.Where(p => p.Card == play.Card && p.Version == playedCard.Version && p.Player == playerId && !p.CastOnly).ToList() is { Count: > 0 } landPerms
                    && landPerms.All(p => p.LandEntersTapped);
                playedTapped |= playedCard.Zone == Zone.Graveyard && State.PlayableFromGraveyard.Where(p => p.Card == play.Card && p.Version == playedCard.Version && p.Player == playerId).ToList()
                    is { Count: > 0 } gravePerms && gravePerms.All(p => p.EntersTapped); // "you may play that card. If you do, it enters tapped"
                // It enters under the control of the player who played it, whoever owns it (rule 110.2).
                await MovePlayedLandAsync(play.Card, playerId, playedTapped, play.Back && playedCard.PrintedDefinition.IsModalDoubleFaced);
                if (landPermission?.Definition.GraveyardCastOncePerTurn?.Grants is { } landGrants && State.GetCard(play.Card) is { Zone: Zone.Battlefield } playedLand)
                    State.LastingEffects.Add(new UntilEndOfTurnEffect(playedLand.Id, playedLand.Version, 0, 0, Array.Empty<Keyword>())
                    {
                        Abilities = landGrants.Select(a => BindGranter(a, playerId)).ToList(), Timestamp = NewTimestamp(),
                    });
                Emit(new LandPlayed(playerId, play.Card, landFromHand));
                return true;

            case ActivateManaAbility mana:
            {
                var source = State.GetCard(mana.Source);
                // "Activated abilities of enchanted creature cost {3} more to activate" (mana abilities too).
                if (source.ManaAbilityTax > 0 && !await PayManaAsync(player, source.Id, ManaCost.Zero.PlusGeneric(source.ManaAbilityTax), source.Id)) return false;
                if (mana.Option < source.ManaOptions.Count && source.ManaOptions[mana.Option] is { Combination: true, RemovesCounters: not null } removingAny)
                {
                    // "Remove X counters: add X mana in any combination of colors": the player chooses X, then the mana.
                    int removed = await ControllerOf(playerId).ChooseNumberAsync(ViewFor(playerId),
                        new NumberRequest($"{source.Name}: remove how many counters (one mana each)?", source.Id, 0, removingAny.Amount));
                    Require(removed >= 0 && removed <= removingAny.Amount, $"Remove between 0 and {removingAny.Amount} counters.");
                    if (removed == 0) { await TapForManaAsync(player, new ManaTap(mana.Source, mana.Type, mana.Option) { Amount = 0 }); return true; }
                    var some = await ChooseCombinationAsync(playerId, source, removingAny with { Amount = removed });
                    await TapForManaAsync(player, new ManaTap(mana.Source, some[0], mana.Option, some) { Amount = removed });
                    return true;
                }
                if (mana.Option < source.ManaOptions.Count && source.ManaOptions[mana.Option].Combination)
                {
                    // "Add two mana in any combination of …": the player chooses the mana.
                    var combination = await ChooseCombinationAsync(playerId, source, source.ManaOptions[mana.Option]);
                    await TapForManaAsync(player, new ManaTap(mana.Source, combination[0], mana.Option, combination));
                    return true;
                }
                if (mana.Option < source.ManaOptions.Count && source.ManaOptions[mana.Option] is { RemovesCounters: not null } removing)
                {
                    // "Remove any number of counters": the player chooses how many as the ability is activated.
                    int count = await ControllerOf(playerId).ChooseNumberAsync(ViewFor(playerId),
                        new NumberRequest($"{source.Name}: remove how many counters (one mana each)?", source.Id, 0, removing.Amount));
                    Require(count >= 0 && count <= removing.Amount, $"Remove between 0 and {removing.Amount} counters.");
                    await TapForManaAsync(player, new ManaTap(mana.Source, mana.Type, mana.Option) { Amount = count });
                    return true;
                }
                await TapForManaAsync(player, new ManaTap(mana.Source, mana.Type, mana.Option));
                return true;
            }

            case PutCompanionIntoHand companion:
                return await PutCompanionIntoHandAsync(player, companion);

            case IgnoreSearchBan ignore:
                return await IgnoreSearchBanAsync(player, ignore);
            case EndLicidEffect endLicid:
                return await EndLicidEffectAsync(player, endLicid);
            case PayToAvoidDelayedTrigger avoid:
                return await PayToAvoidDelayedTriggerAsync(player, avoid);

            case UnlockDoor unlock:
            {
                int cancels = _playerCancels;
                bool done = await UnlockDoorAsync(player, unlock);
                if (!done && _playerCancels == cancels) _failedActions.Add($"turn {State.TurnNumber}, {playerId}: unlock door {unlock.Door} of {unlock.Card}");
                return done;
            }

            case TurnFaceUp turn:
            {
                int cancels = _playerCancels;
                bool done = await TurnFaceUpAsync(player, turn);
                if (!done && _playerCancels == cancels) _failedActions.Add($"turn {State.TurnNumber}, {playerId}: turn {turn.Card} face up");
                return done;
            }

            case CastSpell or ActivateAbility:
            {
                int cancels = _playerCancels;
                bool done = action is CastSpell cast
                    ? await CastSpellAsync(player, cast.Card, cast.Adventure, half: cast.Half, withPriority: true, back: cast.Back)
                    : await ActivateAbilityAsync(player, (ActivateAbility)action);
                // A legal action can only come to nothing because the player backed out of it; anything else is an engine error.
                if (!done && _playerCancels == cancels) _failedActions.Add($"turn {State.TurnNumber}, {playerId}: {Describe(action)}");
                return done;
            }

            default:
                throw new InvalidDecisionException($"Unsupported action {action}.");
        }
    }

    /// <summary>
    /// Casting (rule 601.2): announce how it's paid for, additional costs, modes and X (601.2b), choose targets (601.2c),
    /// work out the total cost (601.2f), then pay it (601.2g-h). Every step up to paying mana can be cancelled with nothing changed.
    /// </summary>
    /// <param name="exileAfter">Exiled instead of going anywhere else when it leaves the stack (as with flashback).</param>
    /// <param name="withPriority">Cast as an action with priority, rather than by an effect that's resolving (which ignores timing).</param>
    /// <param name="back">A modal double-faced card cast with its back face up (rule 712.11b); null: its caster chooses the face as it's cast.</param>
    /// <param name="faceAllowed">For that choice: what the face cast must be (an effect casting "an instant or sorcery card"); by default, castable.</param>
    private Task<bool> CastSpellAsync(Player player, CardId cardId, bool adventure = false, bool exileAfter = false, int? half = null, bool withPriority = false,
        bool? back = null, Func<Card, bool>? faceAllowed = null) =>
        ActingAsync(new ActingObject(cardId, player.Id, null, Array.Empty<ChosenTarget>()),
            async () =>
            {
                bool cast = await CastSpellUnwrappedAsync(player, cardId, adventure, exileAfter, half, withPriority, back, faceAllowed);
                if (!cast && State.GetCard(cardId) is { Zone: not (Zone.Stack or Zone.Battlefield) } undone) undone.Kicked = false; // a cast undone after announcing the kicker
                return cast;
            });

    /// <summary>Runs <paramref name="body"/> with <paramref name="acting"/> as the spell or ability its choices are for (<see cref="GameState.Acting"/>).</summary>
    private async Task<T> ActingAsync<T>(ActingObject acting, Func<Task<T>> body)
    {
        var saved = State.Acting;
        State.Acting = acting;
        try { return await body(); }
        finally { State.Acting = saved; }
    }

    private async Task<bool> CastSpellUnwrappedAsync(Player player, CardId cardId, bool adventure, bool exileAfter, int? half, bool withPriority,
        bool? back, Func<Card, bool>? faceAllowed)
    {
        var card = State.GetCard(cardId);
        if (_castTransformed == card.Id) back = true;
        if (card.PrintedDefinition.IsModalDoubleFaced && card.Zone != Zone.Stack && back is null)
        {
            back = await ChooseModalFaceAsync(player, card, faceAllowed);
            if (back is null) return false;
        }
        card.AsAdventure = adventure;
        card.CastHalf = half;
        card.Transformed = back == true && CastableBackFace(card) && card.Zone != Zone.Stack;
        // An aftermath half is exiled whenever it would leave the stack (702.127a).
        if (half is { } h && h != CardDefinition.FusedHalves && card.PrintedDefinition.SplitHalves?[h].Aftermath == true) exileAfter = true;
        if (!await HoldingDilemmasAsync(() => CastAsItIsAsync(player, card, exileAfter, withPriority)))
        {
            if (card.Zone != Zone.Stack) card.TurnedFaceDown = false; // a face-down cast backed out of
            if (card.Zone != Zone.Stack) card.Bestowed = false;
            if (card.Zone != Zone.Stack) card.Mutating = false;
            if (card.Zone != Zone.Stack) card.Prototyped = false;
            card.AsAdventure = false;
            card.CastHalf = null;
            if (card.Zone is not (Zone.Stack or Zone.Battlefield)) card.Transformed = false;
            return false;
        }
        return true;
    }

    /// <summary>
    /// An effect casting a modal double-faced card: its caster chooses which face to cast (rule 712.11b), among the faces that
    /// can be cast that way (<paramref name="faceAllowed"/>, by default any face that can be cast now). Null when neither can.
    /// </summary>
    private async Task<bool?> ChooseModalFaceAsync(Player player, Card card, Func<Card, bool>? faceAllowed = null)
    {
        var faces = CastableFaces(card, faceAllowed ?? (c => !c.Is(CardType.Land) && CanBeCast(c, player.Id, flashExtra: false)));
        if (faces.Count <= 1) return faces.Count == 1 ? faces[0] : null;
        int chosen = await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id), new OptionRequest(
            $"Cast which face of {card.PrintedDefinition.Name}?", card.Id,
            faces.Select(b => b ? card.PrintedDefinition.BackFace!.Name : card.PrintedDefinition.Name).ToList(), OptionKind.Other));
        Require(chosen >= 0 && chosen < faces.Count, "Choose one of the faces.");
        return faces[chosen];
    }

    /// <summary>
    /// The faces a card could be cast with that pass <paramref name="test"/>, as back-face flags: each face of a modal double-faced card
    /// looked at with that face up (an effect that lets a player cast cards of some kind lets them cast a face of that kind), or
    /// the card as it is.
    /// </summary>
    private List<bool> CastableFaces(Card card, Func<Card, bool> test)
    {
        if (!card.PrintedDefinition.IsModalDoubleFaced || card.Zone is Zone.Stack or Zone.Battlefield)
            return test(card) ? new List<bool> { card.Transformed } : new List<bool>();
        var faces = new List<bool>();
        bool was = card.Transformed;
        try
        {
            foreach (bool back in new[] { false, true })
            {
                card.Transformed = back;
                if (test(card)) faces.Add(back);
            }
        }
        finally { card.Transformed = was; }
        return faces;
    }

    /// <summary>Whether an effect could cast the card now: a face of it that isn't a land and can be cast (rule 712.11b).</summary>
    private bool CanBeCastAnyFace(Card card, PlayerId caster) =>
        CastableFaces(card, c => !c.Is(CardType.Land) && CanBeCast(c, caster, flashExtra: false)).Count > 0;

    private Task<bool> CastAsItIsAsync(Player player, Card card, bool exileAfter, bool withPriority) => AsAbilityTargeting(false, () => CastAsItIsUnwrappedAsync(player, card, exileAfter, withPriority));

    private async Task<bool> CastAsItIsUnwrappedAsync(Player player, Card card, bool exileAfter, bool withPriority)
    {
        var cardId = card.Id;
        // Only a spell cast with priority needs flash or the extra cost for it: an effect that casts it ignores timing.
        bool sorceryTiming = player.Id == State.ActivePlayer && State.Step.IsMain() && State.Stack.Count == 0;
        bool flashExtra = withPriority && !TimingAllows(card, player.Id, sorceryTiming);
        // A spell none of whose ways to pay can be paid can't be cast (rule 601.2h), however it's being cast.
        if (!LegendarySpellAllowed(card, player.Id)) return false;
        // "Can't cast spells" also stops casting as part of an effect (rule 101.2).
        if (SpellsForbidden(player.Id) || CastForbiddenByName(card, player.Id) || CastForbiddenThisEarly(card, player.Id) || NoncreatureForbidden(card, player.Id)) return false;
        var payable = withPriority ? PayableNow(card, player.Id, timing: !flashExtra) : PayableCastingWays(card, player.Id, flashExtra: false);
        if (payable.Count == 0) return false;
        bool flashback = exileAfter || IsFlashbackCast(card);
        bool fromGraveyard = card.Zone == Zone.Graveyard, fromExile = card.Zone == Zone.Exile, fromLibrary = card.Zone == Zone.Library;
        // "A spell from among those cards": casting one of a group ends the permission for the others.
        int permissionGroup = fromGraveyard ? State.PlayableFromGraveyard.FirstOrDefault(p => p.Card == cardId && p.Version == card.Version && p.Player == player.Id)?.Group ?? 0 : 0;
        bool viaArtifactsPermission = CastWithGraveyardArtifactsPermission(card) && GraveyardCost(card) is { PayLife: > 0 };
        bool viaFinalityRight = fromGraveyard && card.Definition.Flashback is null && !State.PlayableFromGraveyard.Any(p => p.Card == cardId && p.Version == card.Version)
                                && GraveyardRightUsed(card) is { Finality: true }
                                || (card.Zone == Zone.Exile && StaticExiledWithPermission(card, player.Id) is { Definition.CastExiledWithThisFinality: true });
        var rightSubtypes = viaFinalityRight ? GraveyardRightUsed(card)?.AddSubtypes : null;
        // "You can't cast more than one spell this way each turn": casting one uses this turn's spell.
        var oneSpellRightExiled = fromExile && ExiledWithPlayRightFor(card, player.Id) is { OneSpell: true } oneExiledRight ? oneExiledRight : null;
        var oneSpellExiledHolder = fromExile && !card.Is(CardType.Land) && StaticExiledWithPermission(card, player.Id) is { } oneHolder
            && (oneHolder.Definition.CastExiledWithThisOneSpellPerTurn || oneHolder.Definition.CastExiledWithThisOncePerTurn)
            && ExiledWithPlayRightFor(card, player.Id) is null ? oneHolder : null;
        // "You may cast a creature spell from your graveyard this turn": casting one ends that permission.
        var oneSpellRight = fromGraveyard && !flashback && permissionGroup == 0 && !State.PlayableFromGraveyard.Any(p => p.Card == cardId && p.Version == card.Version)
                            && GraveyardRightUsed(card) is { OneSpell: true } usedRight ? usedRight : null;
        bool exiledInsteadOfGraveyard = CastWithExilingPermission(card);
        // An emblem's permission, which exiles the spell afterwards: used when nothing else lets the card be cast from there.
        bool viaExilingRight = fromGraveyard && !flashback && permissionGroup == 0 && !State.PlayableFromGraveyard.Any(p => p.Card == cardId && p.Version == card.Version)
                               && card.Definition.GraveyardCastCost is null && !HadesPermission(card.Owner) && !GraveyardFilterPermission(card) && GraveyardRightUsed(card) is { ExileInstead: true };
        bool bottomInsteadOfGraveyard = card.Zone == Zone.Exile && State.PlayableFromExile.Any(pe => pe.Card == card.Id && pe.Version == card.Version && pe.BottomInsteadOfGraveyard);
        if (card.Zone == Zone.Hand) card.CastFromHand = true;

        // 601.2b: announcements, each one only if what's been announced so far can still be paid with it.
        // A gift is promised (or not) as the spell is cast, to an opponent (rule 702.174a).
        PlayerId? giftTo = null;
        if (card.Definition.HasGift && State.OpponentsOf(player.Id).Any()
            && await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest($"Promise an opponent a gift ({card.Definition.GiftName}) for {card.Name}?", cardId)))
            giftTo = await ChooseOpponentAsync(player.Id, card, "Choose the opponent who gets the gift");
        // The mana cost or an alternative cost (118.9), such as dash or "without paying its mana cost".
        var way = await ChooseCastingWayAsync(player.Id, card, payable.Select(c => c.Way).Distinct().ToList());
        // Cast face down: from here on it's the face-down spell (702.37c, 708.4), known only to its caster.
        if (way.Kind == CastingWayKind.FaceDown)
        {
            card.TurnedFaceDown = true;
            // Cast with disguise, it's a 2/2 face-down creature spell with ward {2} (702.168a, 708.2a).
            if (card.PrintedDefinition.Morph is null && card.PrintedDefinition.Disguise is not null) card.FaceDownAs = Card.FaceDownWardCreature;
        }
        // Cast bestowed: from here on it's an Aura spell with enchant creature (702.103b), so its target is a creature.
        if (way.Kind == CastingWayKind.Bestow) card.Bestowed = true;
        // Cast for its mutate cost: from here on it's a mutating creature spell, with a target (702.140a).
        if (way.Kind == CastingWayKind.Mutate) card.Mutating = true;
        // Cast prototyped (702.160b): from here on it has the prototype's mana cost, color, power and toughness. Cast without paying its
        // mana cost, the caster still chooses whether to cast it prototyped (601.2b).
        if (way.Kind == CastingWayKind.Prototype
            || (way.Kind == CastingWayKind.WithoutPaying && card.PrintedDefinition.Prototype is { } freeProto && !card.TurnedFaceDown
                && await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id),
                    new YesNoRequest($"Cast {card.Name} prototyped ({freeProto.Power}/{freeProto.Toughness})?", card.Id))))
            card.Prototyped = true;
        // Additional cost with alternatives: the caster picks one that can be paid.
        // An offering variant is chosen after the way (below), so the ways are listed without it unless only offering pays for them.
        var withWay = payable.Where(c => c.Way == way && c.OfferingSacrificed is null).ToList();
        if (withWay.Count == 0) withWay = payable.Where(c => c.Way == way).ToList();
        int pick = 0;
        if (withWay.Count > 1)
        {
            var labels = withWay.Select(c => c.Option!.Extra is { } e ? DescribeCost(e) : $"Pay {c.Option.Mana}").ToList();
            pick = await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id), new OptionRequest($"{card.Name}: choose the additional cost", cardId, labels, OptionKind.Other));
            Require(pick >= 0 && pick < withWay.Count, "Choose one of the costs.");
        }
        var choices = withWay[pick];
        if (viaExilingRight && choices.Way.Kind is not (CastingWayKind.Harmonize)) exiledInsteadOfGraveyard = true;
        // Offering (702.48a): sacrifice a permanent of its kind, the total cost less by that permanent's mana cost; required when only that
        // pays for it or lets it be cast now.
        if (card.Definition.Offering is not null)
        {
            var bare = choices with { OfferingSacrificed = null };
            var offerable = OfferingSacrifices(card, player.Id, bare);
            bool mustOffer = (withPriority && !TimingAllows(card, player.Id, sorceryTiming)) || !CanPayToCast(card, player.Id, bare);
            if (offerable.Count > 0 && (mustOffer || await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id),
                    new YesNoRequest($"Cast {card.Name} with offering (sacrifice a permanent; it costs less by that permanent's mana cost)?", cardId))))
            {
                var offerPick = await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                    $"Offering: sacrifice a permanent ({card.Name} costs less by its mana cost)", cardId,
                    offerable.Select(id => ViewBuilder.Card(State, id, player.Id)).ToList(), 1, 1, CardChoicePurpose.Sacrifice));
                Require(offerPick.Count == 1 && offerable.Contains(offerPick[0]), "Choose a permanent you control.");
                choices = bare with { OfferingSacrificed = offerPick[0] };
            }
            else if (mustOffer) return false;
            else choices = bare;
        }
        var oncePermission = way.Kind is CastingWayKind.ManaCost or CastingWayKind.Prototype ? await ChooseOncePerTurnGraveyardPermissionAsync(player.Id, card) : null;
        bool viaOutsideRight = card.Zone == Zone.Outside && oncePermission is null;
        // Kicker, and costs that may be paid any number of times.
        if (card.Definition.Kicker is { } kicker && CanPayToCast(card, player.Id, choices with { Kicked = true, X = Math.Max(choices.X, kicker.XCount > 0 ? card.Definition.MinX : 0) })
            && await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest($"Pay kicker {kicker} for {card.Name}?", cardId)))
            choices = choices with { Kicked = true };
        if (card.Definition.Kicker2 is { } kicker2 && CanPayToCast(card, player.Id, choices with { Kicked2 = true })
            && await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest($"Pay kicker {kicker2} for {card.Name}?", cardId)))
            choices = choices with { Kicked2 = true };
        if (card.Definition.KickerExtra is { } kickerExtra && CanPayToCast(card, player.Id, choices with { Kicked = true })
            && await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest($"Kick {card.Name} ({DescribeCost(kickerExtra)})?", cardId)))
            choices = choices with { Kicked = true };
        // Buyback (702.27a): an optional additional cost, mana or not.
        if ((card.Definition.Buyback is not null || card.Definition.BuybackExtra is not null) && CanPayToCast(card, player.Id, choices with { BuybackPaid = true })
            && await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest(
                $"Pay buyback {(card.Definition.Buyback is { } bb ? bb.ToString() : DescribeCost(card.Definition.BuybackExtra!))} for {card.Name}? (It returns to your hand as it resolves.)", cardId)))
            choices = choices with { BuybackPaid = true };
        // "You may cast this spell as though it had flash if it's cast using teamwork": cast with flash, it's cast using teamwork.
        if (choices.FlashExtra && card.Definition.FlashExtraCostExtra is { Teamwork: true } && card.Definition.OptionalAdditionalCost is { Teamwork: true })
            choices = choices with { AdditionalCostPaid = true };
        else if (card.Definition.OptionalAdditionalCost is { } optional && CanPayToCast(card, player.Id, choices with { AdditionalCostPaid = true })
            && await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest($"{card.Name}: {DescribeCost(optional)} as an additional cost?", cardId)))
            choices = choices with { AdditionalCostPaid = true };
        if (card.Definition.Multikicker is { } multi)
        {
            // "Another target for each time this spell was kicked": no more kicks than there are different legal targets.
            Func<int, bool>? kickTargetable = CastingTargets(card.Definition) is { } kickAbility && kickAbility.Targets.Any(t => t.RepeatFrom is not null && t.RepeatExactly)
                ? n =>
                {
                    int before = card.TimesKicked;
                    try { card.TimesKicked = n; return HasLegalTargets(WithRepeatedTargets(kickAbility, player.Id, card, null, 0), player.Id, cardId); }
                    finally { card.TimesKicked = before; }
                }
                : null;
            choices = choices with { KickCount = await ChooseTimesAsync(player.Id, card, n => choices with { KickCount = n }, multi, "multikicker", kickTargetable) };
        }
        if (card.Definition.Replicate is { } replicate)
            choices = choices with { ReplicateCount = await ChooseTimesAsync(player.Id, card, n => choices with { ReplicateCount = n }, replicate, "replicate") };
        else if (card.Definition.ReplicateEnergy > 0)
        {
            int maxReplicate = 0;
            while (maxReplicate < 30 && CanPayToCast(card, player.Id, choices with { ReplicateCount = maxReplicate + 1 })) maxReplicate++;
            if (maxReplicate > 0)
            {
                int replicated = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest(
                    $"{card.Name}: pay its replicate cost ({card.Definition.ReplicateEnergy} energy) how many times?", card.Id, 0, maxReplicate));
                Require(replicated >= 0 && replicated <= maxReplicate, $"Choose between 0 and {maxReplicate}.");
                choices = choices with { ReplicateCount = replicated };
            }
        }
        // "Artifact spells you cast have replicate {2}{U}": each such ability is paid on its own (rule 702.56b).
        foreach (var grantedReplicate in State.PermanentsControlledBy(player.Id).Where(p => p.HasTextAbilities)
                     .SelectMany(p => p.Abilities.OfType<SpellsHaveReplicate>().Where(g => Matches(g.Spells with { Controller = ControllerFilter.Any }, card, player.Id, p, player.Id)))
                     // "Equal to its mana cost": a card without one can't have it paid (rule 118.6).
                     .Select(g => g.Cost ?? SpellManaCost(card)).OfType<ManaCost>().ToList())
        {
            var before = choices.GrantedReplicatePaid;
            int times = await ChooseTimesAsync(player.Id, card, n => choices with { GrantedReplicatePaid = before.Append((grantedReplicate, n)).ToList() }, grantedReplicate, "replicate");
            choices = choices with { GrantedReplicatePaid = before.Append((grantedReplicate, times)).ToList() };
        }
        if (card.Definition.Squad is { } squad)
            choices = choices with { SquadCount = await ChooseTimesAsync(player.Id, card, n => choices with { SquadCount = n }, squad, "squad") };
        if (card.Definition.CastSacrificeAny is not null && SacrificeAnyCounts(card, player.Id, choices) is { Count: > 0 } sacrificeCounts && sacrificeCounts.Max() > 0)
        {
            int n = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest(
                card.Definition.SacrificeAnyNoReduction ? $"{card.Name}: sacrifice how many?" : $"{card.Name}: sacrifice how many permanents ({{{card.Definition.SacrificeAnyReductionEach}}} less each)?",
                cardId, sacrificeCounts.Min(), sacrificeCounts.Max()));
            Require(sacrificeCounts.Contains(n), "That many can't be sacrificed and still pay for the spell.");
            choices = choices with { SacrificeAnyCount = n };
        }
        // "As an additional cost to cast this spell, you may tap any number of untapped creatures you control. This spell costs {1} less
        // to cast for each creature tapped this way": announced with the other costs (601.2b).
        if (card.Definition.CastTapAny is not null && TapAnyCounts(card, player.Id, choices) is { Count: > 0 } tapCounts && tapCounts.Max() > 0)
        {
            int n = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest(
                card.Definition.TapAnyNoReduction ? $"{card.Name}: tap how many untapped creatures?" : $"{card.Name}: tap how many untapped creatures ({{1}} less each)?", cardId, tapCounts.Min(), tapCounts.Max()));
            Require(tapCounts.Contains(n), "That many creatures can't be tapped and still pay for the spell.");
            choices = choices with { TapAnyCount = n };
        }
        // "As an additional cost to cast this spell, you may exile any number of [color] cards from your hand. This spell costs {2}
        // less to cast for each card exiled this way": how many is announced with the other costs (601.2b) and cut from the total (601.2f).
        if (card.Definition.CastExileFromHandAny is not null && ExileFromHandAnyCounts(card, player.Id, choices) is { Count: > 0 } exileCounts && exileCounts.Max() > 0)
        {
            int n = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest(
                $"{card.Name}: exile how many cards from your hand ({{{card.Definition.ExileFromHandAnyReductionEach}}} less each)?", cardId, exileCounts.Min(), exileCounts.Max()));
            Require(exileCounts.Contains(n), "That many cards can't be exiled and still pay for the spell.");
            choices = choices with { ExileFromHandAnyCount = n };
        }
        // "As an additional cost to cast this spell, you may exile any number of [filter] cards from your graveyard. This spell costs {2} less …"
        if (card.Definition.CastExileGraveyardAny is { } graveAny && ExileGraveyardAnyCounts(card, player.Id, choices) is { Count: > 0 } graveCounts && graveCounts.Max() > 0)
        {
            int n = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest(
                $"{card.Name}: exile how many cards from your graveyard ({{{graveAny.ReducesEach}}} less each)?", cardId, graveCounts.Min(), graveCounts.Max()));
            Require(graveCounts.Contains(n), "That many cards can't be exiled and still pay for the spell.");
            choices = choices with { ExileGraveyardAnyCount = n };
        }
        // Harmonize (702.180b): tapping an untapped creature is an optional additional cost, announced now and paid with the rest.
        if (choices.Way.Kind == CastingWayKind.Harmonize)
            choices = choices with { HarmonizeTapped = await ChooseHarmonizeTapAsync(player.Id, card, choices) };
        // Emerge (702.119a): the creature to sacrifice is chosen with the cost, and the cost is less by its mana value.
        if (choices.Way.Kind == CastingWayKind.Emerge)
        {
            var emergeOptions = EmergeSacrifices(card, player.Id, choices with { EmergeSacrificed = null });
            if (emergeOptions.Count == 0) return false;
            var emergePick = await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                $"Emerge: sacrifice {(card.Definition.EmergeFromArtifact ? "an artifact" : "a creature")} ({card.Name} costs less by its mana value)", cardId,
                emergeOptions.Select(id => ViewBuilder.Card(State, id, player.Id)).ToList(), 1, 1, CardChoicePurpose.Sacrifice));
            Require(emergePick.Count == 1 && emergeOptions.Contains(emergePick[0]), "Choose one of the listed permanents you control.");
            choices = choices with { EmergeSacrificed = emergePick[0] };
        }
        if (card.Definition.Offspring is { } offspring && CanPayToCast(card, player.Id, choices with { OffspringPaid = true })
            && await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest($"Pay offspring {offspring} for {card.Name}?", cardId)))
            choices = choices with { OffspringPaid = true };
        // "Creature spells you cast gain offspring {2} as you cast them": each such ability is one more offspring cost to pay or not.
        if (card.IsCreature)
            foreach (var granted in State.PermanentsControlledBy(player.Id).Where(p => p.HasTextAbilities && p.Definition.CreatureSpellsGainOffspring is not null)
                         .Select(p => p.Definition.CreatureSpellsGainOffspring!).ToList())
                if (CanPayToCast(card, player.Id, choices with { GrantedOffspringPaid = choices.GrantedOffspringPaid.Append(granted).ToList() })
                    && await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest($"Pay offspring {granted} for {card.Name}?", cardId)))
                    choices = choices with { GrantedOffspringPaid = choices.GrantedOffspringPaid.Append(granted).ToList() };
        // Splice onto Arcane / onto instant or sorcery (702.47): cards revealed from the hand add their effects to this spell.
        if (card.Is(CardType.Instant) || card.Is(CardType.Sorcery))
            foreach (var other in player.Hand.Where(h => h != cardId).Select(State.GetCard)
                         .Where(c => c.Definition.Splice is not null && (!c.Definition.SpliceOntoArcane || card.HasSubtype("Arcane"))).ToList())
            {
                var spliced = choices with { Spliced = choices.Spliced.Append(other).ToList() };
                string price = other.Definition.SpliceExtraCost is null ? other.Definition.Splice!.ToString()
                    : other.Definition.Splice!.ManaValue == 0 ? "its splice cost" : $"{other.Definition.Splice} and its other splice cost";
                if (CanPayToCast(card, player.Id, spliced)
                    && await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest($"Splice {other.Name} onto {card.Name} (pay {price})?", other.Id)))
                    choices = spliced;
            }
        if (choices.Spliced.Count > 0) Emit(new CardsRevealed(player.Id, choices.Spliced.Select(c => c.Id).ToList()));
        // Conspire (702.78): you may tap two untapped creatures you control that share a color with it.
        for (int instance = ConspireInstances(card, player.Id); instance > 0; instance--)
            if (CanPayToCast(card, player.Id, choices with { ConspireCount = choices.ConspireCount + 1 })
                && await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest($"Conspire: tap two untapped creatures that share a color with {card.Name} to copy it?", cardId)))
                choices = choices with { ConspireCount = choices.ConspireCount + 1 };
        // Casualty N (702.153): you may sacrifice a creature with power N or greater, for each instance.
        foreach (int n in CasualtyInstances(card, player.Id))
            if (CanPayToCast(card, player.Id, choices with { CasualtyPaid = choices.CasualtyPaid.Append(n).ToList() })
                && await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest($"Casualty {n}: sacrifice a creature with power {n} or greater to copy {card.Name}?", cardId)))
                choices = choices with { CasualtyPaid = choices.CasualtyPaid.Append(n).ToList() };
        bool kicked = choices.IsKicked;
        card.Kicked = kicked; // "the first kicked spell you cast each turn costs {1} less"; put back if the cast is undone
        // "Choose another target for each time this spell was kicked": the multikicker count is known now (601.2b), and the
        // spell keeps it while it resolves ("draw a card for each time it was kicked").
        card.TimesKicked = choices.KickCount;
        // Modes.
        var ability = choices.Way.Kind == CastingWayKind.Overload && card.Definition.Overloaded is { } overloaded ? overloaded
            : choices.Way.Kind == CastingWayKind.Cleave && card.Definition.Cleaved is { } cleaved ? cleaved // 702.148b: without the bracketed words
            : CastingTargets(card.Definition);
        if (kicked && ability?.WhenKicked is { } kickedVersion) ability = kickedVersion;
        if (choices.AdditionalCostPaid && ability?.WhenAdditionalCostPaid is { } paidVersion) ability = paidVersion;
        if (ability is not null)
        {
            // Escalate: no more modes than the extra costs can be paid for.
            if (card.Definition.HasEscalate && ability.Modes is not null)
            {
                int escalations = 0;
                while (escalations + 1 < ability.ModeCount && CanPayToCast(card, player.Id, choices with { EscalatedModes = escalations + 1 })) escalations++;
                ability = ability with { ModeCount = Math.Min(ability.ModeCount, escalations + 1) };
            }
            // Tiered (702.183a): only the modes whose additional cost can be paid with everything announced so far.
            var tiers = ability.Modes?.Any(m => m.Cost is not null) == true ? ability.Modes : null;
            if (tiers is not null && ability.ModeCount > 1)
            {
                // Spree (702.172): one or more modes, each adding its cost; a mode is offered only while the total can be paid.
                var picks = new List<int>();
                var total = ManaCost.Zero;
                while (true)
                {
                    var sprees = Enumerable.Range(0, tiers.Count)
                        .Where(i => !picks.Contains(i) && tiers[i].Targets.All(spec => IsUpTo(spec) || LegalTargets(spec, player.Id, cardId).Any())
                                    && CanPayToCast(card, player.Id, choices with { Tier = total.Plus(tiers[i].Cost ?? ManaCost.Zero) }))
                        .ToList();
                    if (sprees.Count == 0) break;
                    var request = new ModeRequest(cardId, $"{card.Name}: choose {(picks.Count == 0 ? "a mode" : "another mode, or stop")}", tiers.Select(m => m.Text).ToList(), sprees, picks.Count == 0 ? 1 : 0, 1, picks.Count == 0);
                    var answer = await ControllerOf(player.Id).ChooseModesAsync(ViewFor(player.Id), request);
                    if (answer is null)
                    {
                        Require(picks.Count == 0, "Modes must be chosen.");
                        _playerCancels++;
                        return false;
                    }
                    if (answer.Count == 0) { Require(picks.Count > 0, "Choose at least one mode."); break; }
                    Require(answer.Count == 1 && sprees.Contains(answer[0]), "Choose one of the possible modes.");
                    picks.Add(answer[0]);
                    total = total.Plus(tiers[answer[0]].Cost ?? ManaCost.Zero);
                }
                if (picks.Count == 0) return false;
                ability = ability.WithModes(picks.OrderBy(i => i).ToList());
                FaceDilemma(player.Id); // spree modes are modes chosen too
                choices = choices with { Tier = total };
                tiers = null;
            }
            else if (tiers is not null)
                ability = ability with { Modes = tiers.Where(m => CanPayToCast(card, player.Id, choices with { Tier = m.Cost ?? ManaCost.Zero })).ToList() };
            // Entwine: all the modes may be chosen instead, paying the entwine cost.
            int unentwinedModes = ability.ModeCount;
            bool mayEntwine = card.Definition.Entwine is not null && ability.Modes is { } entwineModes && ability.ModeCount < entwineModes.Count
                              && CanPayToCast(card, player.Id, choices with { Entwined = true });
            if (mayEntwine) ability = ability with { ModeCount = ability.Modes!.Count, UpToModes = true };
            ability = await ChooseModesAsync(player.Id, ability, cardId, canCancel: true);
            if (ability is null) return false;
            if (mayEntwine)
            {
                int chosenModes = ability.Effects.OfType<ModeEffects>().Count();
                Require(chosenModes == unentwinedModes || chosenModes == ability.ModeCount, $"Choose {unentwinedModes} mode(s), or all of them with entwine.");
                if (chosenModes > unentwinedModes) choices = choices with { Entwined = true };
            }
            if (tiers is not null && ability.Effects.OfType<ModeEffects>().FirstOrDefault() is { } tierChosen)
                choices = choices with { Tier = tiers.First(m => ReferenceEquals(m.Effects, tierChosen.Effects)).Cost ?? ManaCost.Zero };
            if (card.Definition.HasEscalate)
                choices = choices with { EscalatedModes = Math.Max(0, ability.Effects.OfType<ModeEffects>().Count() - 1) };
        }
        // Targets that only a promised gift gives the spell (702.174).
        if (ability?.Targets.Any(t => giftTo is null ? t.OnlyIfGiftPromised : t.OnlyIfGiftNotPromised) == true)
            ability = ability with { Targets = ability.Targets.Where(t => giftTo is null ? !t.OnlyIfGiftPromised : !t.OnlyIfGiftNotPromised).ToList() };
        // Targets the spell has only when its optional additional cost was paid (bargained).
        if (ability?.Targets.Any(t => t.OnlyIfAdditionalCostPaid) == true && !choices.AdditionalCostPaid)
            ability = ability with { Targets = ability.Targets.Where(t => !t.OnlyIfAdditionalCostPaid).ToList() };
        // Targets the spell has only when it was kicked.
        if (ability?.Targets.Any(t => t.OnlyIfKicked || t.OnlyIfNotKicked) == true)
            ability = ability with { Targets = ability.Targets.Where(t => choices.Kicked ? !t.OnlyIfNotKicked : !t.OnlyIfKicked).ToList() };
        // Targets the spell has only when cast during its caster's main phase.
        if (ability?.Targets.Any(t => t.OnlyIfCastDuringYourMainPhase) == true && !(State.ActivePlayer == player.Id && State.Step.IsMain()))
            ability = ability with { Targets = ability.Targets.Where(t => !t.OnlyIfCastDuringYourMainPhase).ToList() };
        // The spliced cards' text follows the spell's own (702.47c): each card's targets come after the spell's, its effects reading
        // its own targets (chosen like those of a mode), its target rule only among them.
        if (choices.Spliced.Count > 0)
        {
            var own = ability ?? new SpellAbility();
            var splicedTargets = (own.TargetRule == TargetRule.None ? own.Targets : own.Targets.Select(t => t.ModeRule == TargetRule.None ? t with { ModeRule = own.TargetRule, ModeStart = 0 } : t)).ToList();
            var splicedEffects = own.Effects.ToList();
            foreach (var splicedCard in choices.Spliced)
            {
                var text = splicedCard.Definition.Spell ?? new SpellAbility();
                int start = splicedTargets.Count;
                splicedEffects.Add(new ModeEffects(start, text.Effects));
                splicedTargets.AddRange(text.TargetRule == TargetRule.None ? text.Targets.Select(t => t with { Word = start * 100 + t.Word, ModeStart = t.ModeRule == TargetRule.None ? t.ModeStart : t.ModeStart + start })
                    : text.Targets.Select(t => t with { Word = start * 100 + t.Word, ModeRule = text.TargetRule, ModeStart = start }));
            }
            ability = own with { Targets = splicedTargets, Effects = splicedEffects, TargetRule = TargetRule.None };
        }
        // X: in the cost it's cast for, or in an additional cost ("pay X life", "exile X cards from your graveyard").
        bool removesCountersX = flashback && card.Zone == Zone.Graveyard && card.Definition.FlashbackExtra?.RemoveCountersX == true;
        bool exilesX = flashback && card.Zone == Zone.Graveyard && card.Definition.FlashbackExilesX || card.Definition.AdditionalCost?.ExileGraveyardX == true;
        bool blightsX = card.Definition.AdditionalCost?.BlightX == true || card.Definition.AdditionalCost?.WaterbendX == true || card.Definition.AdditionalCost?.DiscardX == true
            || flashback && card.Zone == Zone.Graveyard && card.Definition.FlashbackExtra?.DiscardX == true // "Flashback—{R}{R}, Discard X cards"
            || removesCountersX;
        bool kickerX = choices.Kicked && card.Definition.Kicker is { XCount: > 0 };
        if (choices.Way.Kind == CastingWayKind.Alternative && card.Definition.AlternativeCost?.Extra is { ExileFromHandSetsX: true } fromHandX)
        {
            // "Exile a blue card with mana value X from your hand": the X that can be chosen are those cards' mana values.
            var values = ExilableFromHand(player.Id, fromHandX, cardId).Select(id => ManaValueOf(State.GetCard(id))).Distinct().Order().ToList();
            if (values.Count == 0) { _playerCancels++; return false; }
            int which = values.Count == 1 ? 0 : await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id),
                new OptionRequest($"{card.Name}: choose X", cardId, values.Select(v => $"X = {v}").ToList(), OptionKind.Other));
            Require(which >= 0 && which < values.Count, "Choose one of the values.");
            choices = choices with { X = values[which], XFromExiledHandCard = true };
        }
        else if (choices.Way.Mana.XCount > 0 || card.Definition.PayXLife || exilesX || blightsX || kickerX)
        {
            int minX = Math.Max(card.Definition.MinX, removesCountersX ? 1 : 0); // "If you cast this spell this way, X can't be 0"
            int limit = card.Definition.MaxX is { } maxX ? Eval(maxX, new EffectContext(player.Id, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>())) : 99;
            int max = 0;
            while (max < Math.Min(99, limit) && CanPayToCast(card, player.Id, choices with { X = max + 1 })) max++;
            if (ReducedByExactXTarget(card)) max = Enumerable.Range(minX, 100).LastOrDefault(n => PayableWithExactX(card, player.Id, choices with { X = n }), max);
            // "X target creatures": an X above the number of different legal targets can't be cast (601.2c), so it isn't offered.
            if (ability is not null && ability.Targets.Any(t => t.RepeatFrom is not null && t.RepeatExactly))
            {
                try
                {
                    while (max > minX)
                    {
                        _announcedX = max;
                        if (HasLegalTargets(WithRepeatedTargets(ability, player.Id, card, null, max), player.Id, cardId)) break;
                        max--;
                    }
                }
                finally { _announcedX = -1; }
            }
            // "Target creature with power X or less": an X without a legal target isn't offered.
            if (ability is not null && ability.Targets.Any(BoundedByX) && max > minX) minX = LeastXWithTargets(minX, max, () => HasLegalTargets(ability, player.Id, cardId));
            var prompt = choices.Way.Mana.XCount > 0 || kickerX ? $"{card.Name}: choose X"
                : card.Definition.PayXLife ? $"{card.Name}: choose X (pay X life)"
                : blightsX && (card.Definition.AdditionalCost?.DiscardX == true || card.Definition.FlashbackExtra?.DiscardX == true) ? $"{card.Name}: choose X (discard X cards)"
                : removesCountersX ? $"{card.Name}: choose X (remove X loyalty counters)"
                : blightsX ? $"{card.Name}: choose X (blight X)" : $"{card.Name}: choose X (exile X cards from your graveyard)";
            if (max < minX) { _playerCancels++; return false; } // "X can't be 0" and no X can be paid
            // "Target spell with mana value X": when only some values have a target, those are the ones to choose among.
            var withTarget = new List<int>();
            if (ability is not null && ability.Targets.Any(t => t.Filter?.PowerIsX == true || t.Filter?.ManaValueIsX == true) && ability.Targets.All(t => t.RepeatFrom is null))
            {
                try
                {
                    for (_announcedX = minX; _announcedX <= max; _announcedX++) if (HasLegalTargets(ability, player.Id, cardId)) withTarget.Add(_announcedX);
                }
                finally { _announcedX = -1; }
            }
            int chosenX;
            if (withTarget.Count > 0 && withTarget.Count <= max - minX)
            {
                int xPick = withTarget.Count == 1 ? 0 : await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id),
                    new OptionRequest(prompt, cardId, withTarget.Select(v => $"X = {v}").ToList(), OptionKind.Other));
                Require(xPick >= 0 && xPick < withTarget.Count, "Choose one of the values.");
                chosenX = withTarget[xPick];
            }
            else chosenX = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest(prompt, cardId, minX, max) { CanCancel = true });
            if (chosenX == NumberRequest.Cancelled)
            {
                _playerCancels++;
                return false;
            }
            Require(chosenX >= minX && chosenX <= max, $"X must be between {minX} and {max}.");
            // A spell whose mana value with this X can't be cast: the cast is reversed (601.2, 601.5).
            if (card.Definition.ManaCost.XCount > 0 && ManaValueForbidden(player.Id, ManaValueOf(card) + chosenX * card.Definition.ManaCost.XCount))
            {
                Emit(new ChoiceMade(cardId, $"{card.Name} can't be cast with mana value {ManaValueOf(card) + chosenX * card.Definition.ManaCost.XCount}"));
                _playerCancels++;
                return false;
            }
            choices = choices with { X = chosenX };
        }
        if (card.Definition.XIsSacrificeCount) choices = choices with { X = choices.SacrificeAnyCount };
        int x = choices.X;
        if (x > 0 && card.Definition.ManaCost.XCount > 0 && AboveOwnLands(player.Id, card.Definition.ManaCost.ManaValue + x * card.Definition.ManaCost.XCount, card.Definition.Types))
        {
            Emit(new ChoiceMade(cardId, $"{card.Name} can't be cast with mana value {card.Definition.ManaCost.ManaValue + x * card.Definition.ManaCost.XCount}"));
            _playerCancels++;
            return false;
        }
        // A noncreature spell whose mana value with the announced X is a forbidden number can't be cast (601.2e: the cast is reversed).
        if (x > 0 && card.Definition.ManaCost.XCount > 0 && ManaValueForbidden(card, card.Definition.ManaCost.ManaValue + x * card.Definition.ManaCost.XCount))
        {
            _playerCancels++;
            return false;
        }
        // "Up to N target …": N optional targets, N known now that X is announced (601.2b-c).
        if (ability is not null) ability = WithRepeatedTargets(ability, player.Id, card, null, x);

        // 601.2c: targets. "Costs {N} less if it targets …": when the announcements need that reduction, only targets that
        // give it can be chosen; "costs {N} more if it targets …": only targets it can still be paid with.
        // With several targets, only taxes for targeting count: a target that alone makes the spell unaffordable can't be in any choice.
        Func<Abilities.Target, bool>? affordable = ability is { Targets.Count: 1 }
                                                   && (card.Definition.SelfCostReduction?.IfTargets is not null || card.Definition.CostIncreaseIfTargetsFilter is not null
                                                       || State.Battlefield.Any(id => State.GetCard(id).Definition.OpponentSpellsTargetingThisCostLife > 0) || AnyTargetingTax() || AnyTargetingDiscount(player.Id))
                                                   || ability is { Targets.Count: > 1 } && card.Definition.SelfCostReduction?.IfTargets is null
                                                      && !State.PermanentsControlledBy(player.Id).Any(p => p.HasTextAbilities && p.Definition.YourSpellsCostLessPerTarget) && !AnyDiscountPerTarget(player.Id)
                                                      && (State.Battlefield.Any(id => State.GetCard(id).Definition.OpponentSpellsTargetingThisCostLife > 0) || AnyTargetingTax())
            ? t => CanPayToCast(card, player.Id, choices, new[] { new ChosenTarget(t, VersionOf(t)) })
            : null;
        // "As though it had flash if it targets …": cast at a time only that allows, its target has to be one that does.
        if (withPriority && ability is { Targets.Count: 1 } && card.Definition.FlashIfTargets is { } flashTarget && NeedsFlashFromTargets(card, player.Id, sorceryTiming))
        {
            var before = affordable;
            affordable = t => FlashTargetMatches(flashTarget, t, card, player.Id) && (before?.Invoke(t) ?? true);
        }
        IReadOnlyList<ChosenTarget>? targets;
        // "Costs {1} more for each target beyond the first": no more targets than can be paid for.
        int? maxTargets = null;
        if (card.Definition.ExtraTargetCost > 0 || card.Definition.ExtraTargetCostMana is not null)
        {
            static IReadOnlyList<ChosenTarget> Some(int n) => Enumerable.Repeat(new ChosenTarget(Abilities.Target.Of(new PlayerId(0)), 0), n).ToList();
            // "Costs {1} less for each creature it targets": counted with the targets there are, those that cost the least first.
            var cheapest = !AnyDiscountPerTarget(player.Id) || ability is null ? null
                : ability.Targets.SelectMany(spec => LegalTargets(spec, player.Id, card.Id)).Distinct().Select(t => new ChosenTarget(t, VersionOf(t)))
                    .OrderBy(t => TargetingTax(player.Id, new[] { t }, spells: true) - CostReductionFor(card, player.Id, new[] { t })).ToList();
            IReadOnlyList<ChosenTarget> First(int n) => cheapest is null ? Some(n) : cheapest.Take(n).ToList();
            int most = 1;
            while (most < (cheapest?.Count ?? 100) && CanPayToCast(card, player.Id, choices, First(most + 1))) most++;
            maxTargets = most;
        }
        // "Collect evidence X, where X is the total mana value of the permanents this spell targets": no targets whose total is
        // more than the cards in the graveyard could pay for.
        Func<Abilities.Target, IReadOnlyList<Abilities.Target>, bool>? evidenceBudget = null;
        if (NonManaCastingCosts(card, choices).FirstOrDefault(e => e.CollectEvidenceTargetsManaValue) is { } byTargets)
        {
            int pool = ExilableFromGraveyard(player, byTargets, cardId).Sum(id => State.GetCard(id).ManaValue);
            evidenceBudget = (candidate, before) => candidate.IsNone || before.Append(candidate)
                .Where(t => !t.IsNone && t.Card is not null).Select(t => State.GetCard(t.Card!.Value)).Where(t => t.Zone == Zone.Battlefield).Sum(ManaValueOf) <= pool;
        }
        _announcedX = x;
        // "X target creatures" with X above the number there are: the spell can't be cast with that X (rule 601.2c).
        try { targets = HasLegalTargets(ability, player.Id, cardId) ? await ChooseTargetsAsync(player.Id, ability, cardId, card.Name, canCancel: true, affordable, maxTargets, alsoAllowed: evidenceBudget) : null; }
        finally { _announcedX = -1; }
        if (targets is null) return false;
        // 601.2d: how damage or counters are divided among the targets.
        _announcedX = x;
        IReadOnlyList<int>? division;
        try { division = await ChooseDivisionAsync(player.Id, ability, cardId, targets); }
        finally { _announcedX = -1; }

        // 601.2f: the total cost, locked in.
        var cost = TotalCastingCost(card, player.Id, choices, targets);
        int targetingLife = TargetingLifeTax(player.Id, targets);
        if (!CanPayCastingCost(card, player.Id, choices, cost, targetingLife))
        {
            // The targets chosen together cost more than can be paid: the cast is illegal and is undone (rules 601.2h, 732).
            _playerCancels++;
            return false;
        }
        var nonMana = NonManaCastingCosts(card, choices);
        // "Collect evidence X, where X is the total mana value of the permanents this spell targets": the targets are chosen by now.
        if (nonMana.Any(e => e.CollectEvidenceTargetsManaValue))
        {
            int total = targets.Where(t => t.Target.Card is not null).Select(t => State.GetCard(t.Target.Card!.Value))
                .Where(t => t.Zone == Zone.Battlefield).Sum(ManaValueOf);
            nonMana = nonMana.Select(e => e.CollectEvidenceTargetsManaValue ? e with { CollectEvidenceTargetsManaValue = false, CollectEvidence = total } : e).ToList();
            if (nonMana.Any(e => !CanPayExtra(player.Id, e, cardId))) return false;
        }
        // What the additional costs will sacrifice, discard, ...: chosen first, while backing out still changes nothing.
        var extraPicks = new List<ExtraPicks>();
        foreach (var extra in nonMana)
            if (await ChooseExtraAsync(player.Id, extra, cardId) is { } picked) extraPicks.Add(picked);
            else return false;
        // "Reveal a Dinosaur card from your hand or pay {1}": the player reveals one, or the total cost goes up (rule 601.2f).
        foreach (var extra in nonMana.Where(e => e.RevealFromHandOrPay is not null))
        {
            var revealable = RevealableInsteadOfPaying(card, player.Id, extra);
            if (revealable.Count == 0) continue; // the total cost has the mana already
            var shown = (await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                $"{card.Name}: reveal a card from your hand, or choose none to pay {{{extra.RevealOrPay}}}", cardId,
                revealable.Select(id => ViewBuilder.Card(State, id, player.Id)).ToList(), 0, 1, CardChoicePurpose.Keep) { CanCancel = true })).ToList();
            Require(shown.Count <= 1 && shown.All(revealable.Contains), "Reveal one of the listed cards.");
            if (shown.Count == 1) Emit(new CardsRevealed(player.Id, shown));
            else
            {
                cost = cost.PlusGeneric(extra.RevealOrPay);
                if (!CanPayCastingCost(card, player.Id, choices, cost, targetingLife)) return false;
            }
        }
        // "As an additional cost to cast this spell, you may reveal a Dragon card from your hand" (601.2b-f). Controlling one
        // as the spell is cast counts the same, so the player is asked only when they control none.
        bool revealedForCast = false;
        if (card.Definition.MayRevealFromHand is { } mayReveal
            && !State.PermanentsControlledBy(player.Id).Any(p => Matches(mayReveal with { Controller = ControllerFilter.Any }, p, player.Id, card, player.Id)))
        {
            var revealable = player.Hand.Where(id => id != cardId && Matches(mayReveal with { Controller = ControllerFilter.Any }, State.GetCard(id), player.Id, card, player.Id)).ToList();
            if (revealable.Count > 0)
            {
                var shown = await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                    $"{card.Name}: you may reveal a card from your hand", cardId,
                    revealable.Select(id => ViewBuilder.Card(State, id, player.Id)).ToList(), 0, 1, CardChoicePurpose.Keep));
                Require(shown.Count <= 1 && shown.All(revealable.Contains), "Reveal one of the listed cards.");
                if (shown.Count == 1) { Emit(new CardsRevealed(player.Id, shown)); revealedForCast = true; }
            }
        }
        // 601.2g-h: paying. Delve (702.66): each card exiled from the graveyard while casting pays for {1}.
        List<CardId> delved = new();
        if (HasDelve(card, player.Id) && cost.Generic > 0)
        {
            var graveyard = player.Graveyard.Where(id => id != cardId).ToList();
            int most = Math.Min(cost.Generic, graveyard.Count - nonMana.Sum(e => e.ExileFromGraveyard));
            int least = 0;
            while (least < most && !CanPayCastingMana(card, player.Id, choices, cost.MinusGeneric(least))) least++;
            if (most > 0)
            {
                var exiled = await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest($"Delve: exile up to {most} cards from your graveyard (each pays for {{1}})", cardId,
                    graveyard.Select(id => ViewBuilder.Card(State, id, player.Id)).ToList(), least, most, CardChoicePurpose.Discard));
                Require(exiled.Count >= least && exiled.Count <= most && exiled.Distinct().Count() == exiled.Count && exiled.All(graveyard.Contains), "Choose cards from your graveyard.");
                delved = exiled.ToList();
                cost = cost.MinusGeneric(delved.Count);
            }
        }
        // What harmonize, improvise and convoke tap is chosen now and kept out of the mana payment, but only tapped once the mana is
        // paid: backing out of the payment leaves them untapped, like the lands.
        var tapAfterMana = new List<Card>();
        if (choices.HarmonizeTapped is { } harmonizer) tapAfterMana.Add(State.GetCard(harmonizer));
        // Improvise (702.126): each artifact tapped while paying pays for {1}.
        if (HasImprovise(card, player.Id) && cost.Generic > 0)
        {
            var artifacts = ImproviseCandidates(card, player.Id);
            int most = Math.Min(cost.Generic, artifacts.Count);
            int least = 0;
            while (least < most && !CanPayCastingMana(card, player.Id, choices with { Improvised = artifacts.Take(least).Select(a => a.Id).ToList() }, cost.MinusGeneric(least))) least++;
            if (most > 0)
            {
                // Artifacts the rest of the cost still needs for mana can't all be tapped: the player chooses again (after a few tries, the
                // artifacts that don't make mana are tapped).
                IReadOnlyList<CardId> picked = Array.Empty<CardId>();
                for (int attempt = 0; ; attempt++)
                {
                    picked = await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                        attempt == 0 ? $"Improvise: tap up to {most} artifacts (each pays for {{1}})" : $"Improvise: those artifacts are needed for mana; choose again (up to {most})", cardId,
                        artifacts.Select(a => ViewBuilder.Card(State, a.Id, player.Id)).ToList(), least, most, CardChoicePurpose.Sacrifice));
                    Require(picked.Count >= least && picked.Count <= most && picked.Distinct().Count() == picked.Count && picked.All(id => artifacts.Any(a => a.Id == id)),
                        "Choose untapped artifacts you control.");
                    if (CanPayCastingMana(card, player.Id, choices with { Improvised = picked.ToList() }, cost.MinusGeneric(picked.Count))) break;
                    if (attempt >= 2) { picked = artifacts.Take(least).Select(a => a.Id).ToList(); break; }
                }
                choices = choices with { Improvised = picked.ToList() };
                tapAfterMana.AddRange(picked.Select(State.GetCard));
                cost = cost.MinusGeneric(picked.Count);
            }
        }
        // Waterbend {N} as an additional cost: artifacts and creatures tapped while paying pay for {1} each, up to N.
        int waterbend = nonMana.Sum(e => e.Waterbend);
        if (waterbend > 0 && cost.Generic > 0)
        {
            if (SpellManaUsable(card, player.Id, choices, cost, waterbend, ExtraPicksKept.Of(extraPicks.ToArray())) is not { } waterbendUsable) return false;
            var helped = await ChooseWaterbendHelpersAsync(player.Id, cardId, cost, waterbend, cardId, waterbendUsable,
                UnitUsableFor(card, isAbility: false, costHasX: card.Definition.ManaCost.XCount > 0));
            if (helped is null) return false;
            choices = choices with { Improvised = choices.Improvised.Concat(helped).ToList() };
            tapAfterMana.AddRange(helped.Select(State.GetCard));
            cost = cost.MinusGeneric(helped.Count);
        }
        card.Convokers = new();
        if (HasConvoke(card, player.Id) && cost.ManaValue > 0)
        {
            (cost, choices) = await ConvokeAsync(player.Id, card, choices, cost);
            tapAfterMana.AddRange(choices.Convoked.Select(State.GetCard));
        }
        // Assist (702.132a): the caster chooses another player, who may pay any amount of the generic mana in the total cost.
        if (card.Has(Keyword.Assist) && cost.Generic > 0 && State.LivingPlayers.Where(p => p.Id != player.Id).ToList() is { Count: > 0 } helpers)
        {
            var names = helpers.Select(p => p.Name).Prepend("No one").ToList();
            int who = await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id),
                new OptionRequest($"Assist: choose a player who may pay up to {{{cost.Generic}}} of {card.Name}'s cost", cardId, names, OptionKind.Other) { Suggested = 0 });
            Require(who >= 0 && who < names.Count, "Choose one of the players.");
            if (who > 0)
            {
                var helper = helpers[who - 1];
                int most = Math.Min(cost.Generic, GenericBudget(helper.Id));
                int paid = most == 0 ? 0 : await ControllerOf(helper.Id).ChooseNumberAsync(ViewFor(helper.Id),
                    new NumberRequest($"Assist: pay how much of {State.GetPlayer(player.Id).Name}'s {card.Name} (up to {{{most}}})?", cardId, 0, most));
                Require(paid >= 0 && paid <= most, $"Choose a number from 0 to {most}.");
                if (paid > 0 && await PayManaAsync(helper, cardId, new ManaCost(paid, Array.Empty<ManaType>()), null))
                {
                    cost = cost.MinusGeneric(paid);
                    Emit(new ChoiceMade(cardId, $"{helper.Name} pays {{{paid}}} of {card.Name}'s cost") { Sentence = true });
                }
            }
        }
        // "You can't spend mana to cast this spell": what convoke and delve left can't be paid.
        if (card.Definition.CantSpendManaToCast && cost.ManaValue > 0) { card.Convokers = new(); return false; }
        // {S} (107.4h): one mana from a snow source each, paid first (snow mana in the pool, or a snow source tapped now).
        int snowPaid = cost.Snow;
        _snowSymbolsPaid.Clear();
        for (int s = 0; s < snowPaid; s++)
            if (!await PaySnowManaAsync(player, card, null)) { card.Convokers = new(); return false; }
        cost = cost.WithoutSnow();
        // What the additional costs tap, sacrifice, … is kept back while the mana is paid.
        if (SpellManaUsable(card, player.Id, choices, cost, picks: ExtraPicksKept.Of(extraPicks.ToArray())) is not { } spellUsable)
        {
            card.Convokers = new();
            return false;
        }
        var paidMana = await PayManaTapsAsync(player, cardId, cost, exclude: null, spellUsable, UnitUsableFor(card, isAbility: false, costHasX: card.Definition.ManaCost.XCount > 0));
        if (paidMana is null)
        {
            card.Convokers = new();
            return false;
        }
        foreach (var tapped in tapAfterMana) Tap(tapped);
        if (waterbend > 0) Bend(player.Id, Bending.Water);
        // Compleated (702.150a): two fewer loyalty counters for each of its own Phyrexian symbols paid with life. Symbols only made
        // Phyrexian by another effect take the life first: the payer says which symbol each payment is for (601.2h).
        int ownPhyrexian = choices.Way.Kind == CastingWayKind.ManaCost && card.Definition.Keywords.Contains("Compleated", StringComparer.OrdinalIgnoreCase)
            ? card.Definition.ManaCost.LifeSymbolCount : 0;
        int compleatedFewer = 2 * Math.Clamp(paidMana.PhyrexianPaidWithLife - (cost.LifeSymbolCount - ownPhyrexian), 0, ownPhyrexian);
        if (paidMana.Spent + snowPaid > 0)
        {
            int spentBefore = player.ManaSpentOnSpellsThisTurn;
            player.ManaSpentOnSpellsThisTurn += paidMana.Spent + snowPaid;
            Emit(new ManaSpentOnSpell(player.Id, spentBefore, player.ManaSpentOnSpellsThisTurn));
        }
        if (choices.Way.Life + targetingLife > 0) PayLife(player.Id, choices.Way.Life + targetingLife);
        BeginSimultaneous(); // "whenever one or more cards are put into exile from your graveyard"
        foreach (var id in delved) await MoveCardAsync(id, Zone.Exile);
        EndSimultaneous();
        // The cards exiled with delve to cast it, known to the spell once it's on the stack (and to the permanent it becomes).
        var delvedCards = delved.Select(State.GetCard).Where(c => c.Zone == Zone.Exile).Select(c => (c.Id, c.Version)).ToList();
        List<Card>? conspirators = null;
        if (choices.ConspireCount > 0)
        {
            int n = 2 * choices.ConspireCount;
            var candidates = ConspireCandidates(card, player.Id);
            var tapped = await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest($"Conspire: tap {n} creatures", cardId,
                candidates.Select(c => ViewBuilder.Card(State, c.Id, player.Id)).ToList(), n, n, CardChoicePurpose.Sacrifice));
            Require(tapped.Count == n && tapped.Distinct().Count() == n && tapped.All(id => candidates.Any(c => c.Id == id)), "Choose creatures among the listed ones.");
            conspirators = tapped.Select(State.GetCard).ToList();
            foreach (var c in conspirators) Tap(c);
        }
        // Sneak: return an unblocked attacker you control to its owner's hand as part of the cost; the spell remembers what it attacked.
        (PlayerId Defender, CardId? Planeswalker)? sneakAttack = null;
        if (choices.Way.Kind == CastingWayKind.Sneak)
        {
            var unblocked = UnblockedAttackers(player.Id);
            Require(unblocked.Count > 0, "Sneak needs an unblocked attacker you control.");
            var returnedPick = unblocked.Count == 1 ? new[] { unblocked[0].Attacker } : await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                $"Sneak: return an unblocked attacker you control to its owner's hand to cast {card.Name}", cardId,
                unblocked.Select(a => ViewBuilder.Card(State, a.Attacker, player.Id)).ToList(), 1, 1, CardChoicePurpose.ToHand));
            Require(returnedPick.Count == 1 && unblocked.Any(a => a.Attacker == returnedPick[0]), "Choose one of your unblocked attackers.");
            var returned = unblocked.First(a => a.Attacker == returnedPick[0]);
            sneakAttack = (returned.Defender, returned.Planeswalker);
            await MoveCardAsync(returned.Attacker, Zone.Hand);
        }
        bool treasure = paidMana.Taps.Any(t => State.GetCard(t.Source).HasSubtype("Treasure")) || paidMana.SpecialSpent.Any(u => State.GetCard(u.Source).HasSubtype("Treasure"));
        // What the additional costs sacrificed or discarded stays known to the spell ("the sacrificed creature's power").
        var costSacrificed = new List<CardId>();
        var costDiscarded = new List<CardId>();
        var costExiled = new List<CardId>(); // "the exiled card's power"
        _lastTappedForCost.Clear();
        _lastRevealedForCostPower = 0;
        _lastRevealedForCostManaValue = 0; // "the revealed card's mana value"
        card.Beheld = Array.Empty<(CardId, int)>();
        foreach (var (extra, picked) in nonMana.Zip(extraPicks))
        {
            _lastBeheld.Clear();
            _lastExiledForCost.Clear();
            costSacrificed.AddRange(await PayExtraAsync(player.Id, extra, cardId, picks: picked));
            costExiled.AddRange(_lastExiledForCost);
            if (extra.Discard > 0) costDiscarded.AddRange(_lastDiscardedForCost);
            if (_lastBeheld.Count > 0) card.Beheld = _lastBeheld.Select(id => (id, State.GetCard(id).Version)).ToList();
        }
        if (choices.EmergeSacrificed is { } emergeVictim && State.GetCard(emergeVictim).Zone == Zone.Battlefield)
        {
            await SacrificePermanentAsync(emergeVictim);
            // "When you sacrifice this creature while casting a spell with emerge": it looks back at the creature it was (rule 603.10a).
            Queue(emergeVictim, TriggerEvent.SacrificedForEmerge, player.Id, new TriggerInfo(emergeVictim, State.GetCard(emergeVictim).Version, player.Id));
            costSacrificed.Add(emergeVictim);
        }
        if (choices.OfferingSacrificed is { } offeringVictim && State.GetCard(offeringVictim).Zone == Zone.Battlefield)
        {
            await SacrificePermanentAsync(offeringVictim);
            costSacrificed.Add(offeringVictim);
        }
        if (card.Definition.PayXLife && x > 0) PayLife(player.Id, x);
        if (card.Zone == Zone.Graveyard && Has(player.Id, Replacements.PermanentsFromGraveyard) && GraveyardCost(card) is null
            && card.Definition.Flashback is null && !State.PlayableFromGraveyard.Any(p => p.Card == cardId && p.Version == card.Version) && !HasGraveyardCastRight(card))
            player.GraveyardTypesUsedThisTurn |= await ChoosePermanentTypeAsync(player, card);
        // Mana riders: haste for Dragon creature spells, copies of red instants and sorceries.
        var riders = paidMana.SpecialSpent.Select(u => u.Rider).ToList();
        if (riders.Contains(ManaRider.HasteForDragonCreatureSpells) && card.Is(CardType.Creature) && card.HasSubtype("Dragon")) card.HasteOnEnter = true;
        if (riders.Contains(ManaRider.HasteForCreatureSpells) && card.Is(CardType.Creature)) card.HasteOnEnter = true;
        // "Once each turn, you may cast an instant or sorcery spell from the top of your library": the permission is used when it's the only one.
        if (card.Zone == Zone.Library && OnlyOncePerTurnLibraryTopPermission(card, player.Id) is { } onceTop)
            State.LibraryTopCastsUsed.Add((onceTop.Id, onceTop.Version, State.TurnNumber));
        // "If you cast a creature spell this way, it gains haste until end of turn."
        if (card.Zone == Zone.Library && LibraryTopPermissions(player.Id).Any(p => p.Definition.LibraryTopCastHaste)) card.HasteOnEnter = true;
        var topPermissions = card.Zone == Zone.Library && State.GetPlayer(player.Id).Library.FirstOrDefault() == card.Id
            ? LibraryTopPermissions(player.Id).Where(p => p.Abilities.OfType<TriggeredAbility>().Any(a => a.Trigger == TriggerEvent.YouCastFromLibraryTopWithThis)).ToList() : new List<Card>();
        // "If you cast a creature spell this way, that creature enters with an additional +1/+1 counter on it."
        bool libraryTopCounter = card.Zone == Zone.Library && card.IsCreature && State.PermanentsControlledBy(player.Id).Any(p => p.HasTextAbilities
            && p.Definition.LibraryTopPlayCounter && p.Definition.LibraryTopPlay is { } plays && !LibraryTopOnceUsed(p) && (p.Definition.LibraryTopPlayIf is not { } playIf || Holds(playIf, player.Id, p))
            && Matches(plays with { Controller = ControllerFilter.Any }, card, player.Id, p, player.Id));
        bool uncounterable = (riders.Contains(ManaRider.LegendaryUncounterable) && (card.Supertypes & Supertype.Legendary) != 0)
                             || riders.Contains(ManaRider.Uncounterable)
                             || (riders.Contains(ManaRider.InstantOrSorceryUncounterable) && (card.Is(CardType.Instant) || card.Is(CardType.Sorcery)));
        // "When that mana is spent to cast a creature spell that shares a creature type with your commander, scry 1."
        var scrySources = card.IsCreature && SharesCreatureTypeWithCommander(card, player.Id)
            ? paidMana.SpecialSpent.Where(u => u.Rider == ManaRider.ScryIfSharesTypeWithCommander).Select(u => u.Source).ToList()
            : new List<CardId>();
        // "When that mana is spent to cast a red instant or sorcery spell, copy that spell": one trigger of the mana's
        // source for each such mana spent, put on the stack above the spell.
        var copySources = (card.Is(CardType.Instant) || card.Is(CardType.Sorcery)) && card.Colors.Contains("R")
            ? paidMana.SpecialSpent.Where(u => u.Rider == ManaRider.CopyRedInstantOrSorcery).Select(u => u.Source).ToList()
            : new List<CardId>();

        // "When you spend this mana to cast a spell or activate an ability, copy that spell or ability": any spell.
        copySources.AddRange(paidMana.SpecialSpent.Where(u => u.Rider == ManaRider.CopySpellOrAbility).Select(u => u.Source));
        // "When that mana is spent to cast an instant or sorcery spell, copy that spell."
        if (card.Is(CardType.Instant) || card.Is(CardType.Sorcery)) copySources.AddRange(paidMana.SpecialSpent.Where(u => u.Rider == ManaRider.CopyInstantOrSorcery).Select(u => u.Source));

        // "When you spend this mana to cast an instant or sorcery spell with mana value 3 or less, you may exile that spell …"
        var exileWithSources = (card.Is(CardType.Instant) || card.Is(CardType.Sorcery)) && card.ManaValue <= 3
            ? paidMana.SpecialSpent.Where(u => u.Rider == ManaRider.MayExileSmallInstantOrSorceryWithSource).Select(u => u.Source).ToList()
            : new List<CardId>();
        if (card.Zone == Zone.Command) player.CommanderCasts[cardId] = player.CommanderCasts.GetValueOrDefault(cardId) + 1;
        var commanderScrySources = card.IsCommander && card.Owner == player.Id
            ? paidMana.SpecialSpent.Where(u => u.Rider == ManaRider.ScryCommanderCasts).Select(u => u.Source).ToList() : new List<CardId>();
        // "If you spend this mana to cast your commander, it enters with a number of additional +1/+1 counters on it equal to the
        // number of times it's been cast from the command zone this game" (this cast included), for each such mana spent.
        int commanderBonus = card.IsCommander && card.Owner == player.Id
            ? paidMana.SpecialSpent.Count(u => u.Rider == ManaRider.CommanderEntersWithCastCountCounters) * player.CommanderCasts.GetValueOrDefault(cardId) : 0;
        bool fromHand = card.CastFromHand, haste = card.HasteOnEnter, asAdventure = card.AsAdventure;
        bool backFaceUp = card.Transformed && CastableBackFace(card); // the face it's cast with stays up on the stack (712.8f)
        var castHalf = card.CastHalf;
        await NoteExilePlayAsync(card, player.Id);
        // "When you next cast a creature spell of that type this turn": the spell will enter with an additional +1/+1 counter.
        var bonus = card.IsCreature ? State.NextCreatureSpellBonus.Where(b => b.Player == player.Id && b.Turn == State.TurnNumber && card.HasSubtype(b.Type)).ToList() : new();
        // "When you next cast a creature spell this turn, it gains haste / enters with an additional +1/+1 counter."
        var nextCreature = card.IsCreature ? State.NextCreatureSpell.Where(n => n.Player == player.Id && n.Turn == State.TurnNumber).ToList() : new();
        foreach (var n in nextCreature) State.NextCreatureSpell.Remove(n);
        if (nextCreature.Any(n => n.Haste)) haste = true;
        var preparedOn = card.PreparedSpellOf;
        (CardId, int)? castFromExileAs = card.Zone == Zone.Exile ? (card.Id, card.Version) : null;
        var castExiledWith = card.Zone == Zone.Exile ? card.ExiledWith : null;
        // "If this spell's mayhem cost was paid": cast from the graveyard for its mayhem cost the turn it was discarded.
        bool castWithMayhem = choices.Way.Kind == CastingWayKind.ManaCost && MayhemCastable(card) && MayhemCost(card)!.Equals(choices.Way.Mana);
        await MoveCardAsync(cardId, Zone.Stack, controller: player.Id);
        if (card.Zone == Zone.Stack) card.Transformed = backFaceUp;
        if (card.Zone == Zone.Stack) { card.Delved.Clear(); card.Delved.AddRange(delvedCards); }
        // "Choose a creature type and behold …" as a cost: the spell's chosen type.
        if (_beholdType.Remove(cardId, out var beheldType) && card.Zone == Zone.Stack) card.ChosenType = beheldType;
        if (preparedOn is { } preparedCreature && card.Zone == Zone.Stack) CastPreparedSpell(card, preparedCreature);
        // "… until this card is cast from exile": those effects end now.
        if (castFromExileAs is { } exiledAs && card.Zone == Zone.Stack && State.LastingEffects.RemoveAll(e => e.UntilCastFromExile == exiledAs) > 0) RecomputeContinuousEffects();
        // "If that spell would be put into your graveyard, exile it instead" (the permission it was cast with).
        if (exiledInsteadOfGraveyard && card.Zone == Zone.Stack) State.ExileInsteadOfGraveyard.Add((card.Id, card.Version));
        if (bottomInsteadOfGraveyard && card.Zone == Zone.Stack) State.BottomInsteadOfGraveyard.Add((card.Id, card.Version));
        if (libraryTopCounter && card.Zone == Zone.Stack)
            State.ExtraCountersOnEnter[(card.Id, card.Version)] = State.ExtraCountersOnEnter.GetValueOrDefault((card.Id, card.Version)) + 1;
        int nonHumanBonus = card.IsCreature && !card.HasSubtype("Human") ? paidMana.SpecialSpent.Count(u => u.Rider == ManaRider.NonHumanCreatureEntersWithCounter) : 0;
        if (card.IsCreature && card.Colors.Count() > 1) nonHumanBonus += paidMana.SpecialSpent.Count(u => u.Rider == ManaRider.MulticoloredCreatureEntersWithCounter);
        if (nonHumanBonus > 0 && card.Zone == Zone.Stack)
            State.ExtraCountersOnEnter[(card.Id, card.Version)] = State.ExtraCountersOnEnter.GetValueOrDefault((card.Id, card.Version)) + nonHumanBonus;
        if (commanderBonus > 0 && card.Zone == Zone.Stack)
            State.ExtraCountersOnEnter[(card.Id, card.Version)] = State.ExtraCountersOnEnter.GetValueOrDefault((card.Id, card.Version)) + commanderBonus;
        if (nextCreature.Sum(n => n.Counters) is var nextCounters and > 0)
            State.ExtraCountersOnEnter[(card.Id, card.Version)] = State.ExtraCountersOnEnter.GetValueOrDefault((card.Id, card.Version)) + nextCounters;
        foreach (var b in bonus)
        {
            State.NextCreatureSpellBonus.Remove(b);
            State.ExtraCountersOnEnter[(card.Id, card.Version)] = State.ExtraCountersOnEnter.GetValueOrDefault((card.Id, card.Version)) + 1;
        }
        if (_hasteAndSacrificeCasts.Contains(cardId) && card.Zone == Zone.Stack) State.HasteAndSacrificeOnEnter.Add((card.Id, card.Version));
        card.AsAdventure = asAdventure;
        card.CastHalf = castHalf;
        card.CastFromGraveyard = fromGraveyard;
        if (fromGraveyard && card.Zone == Zone.Stack && State.PlayableFromGraveyard.Where(p => p.Card == card.Id && p.Version == card.Version - 1 && p.Player == player.Id).ToList() is { Count: > 0 } tappedPerms
            && tappedPerms.All(p => p.EntersTapped)) State.EntersTappedFromStack.Add((card.Id, card.Version));
        if (permissionGroup != 0) State.PlayableFromGraveyard.RemoveAll(p => p.Group == permissionGroup);
        if (permissionGroup != 0) State.PlayersGraveyardCastRights.RemoveAll(r => r.Group == permissionGroup);
        if (oneSpellRight is not null) State.GraveyardCastRights.Remove(oneSpellRight);
        if (oneSpellRightExiled is not null) State.ExiledWithPlayRights.Remove(oneSpellRightExiled);
        if (oneSpellExiledHolder is not null) State.ExiledWithSpellsCast.Add((oneSpellExiledHolder.Id, oneSpellExiledHolder.Version, State.TurnNumber));
        card.CastFromExile = fromExile;
        card.CastFromLibrary = fromLibrary;
        card.AsCastConditionHeld = card.Definition.AsCastCondition is { } asCast && Holds(asCast, player.Id, card);
        card.AsCastQuantityValue = card.Definition.AsCastQuantity is { } asCastQuantity
            ? Eval(asCastQuantity, new EffectContext(player.Id, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>())) : 0;
        card.GreatestPowerAsCast = State.PermanentsControlledBy(player.Id).Where(c => c.IsCreature).Select(c => c.Power).DefaultIfEmpty(0).Max();
        if (viaArtifactsPermission || viaFinalityRight || (fromGraveyard && card.Definition.GraveyardCastFinality)) State.FinalityOnEnter.Add((card.Id, card.Version));
        // "When you cast an Equipment spell this way, it gains …"
        foreach (var topPermission in topPermissions)
            foreach (var whenCast in topPermission.Abilities.OfType<TriggeredAbility>().Where(a => a.Trigger == TriggerEvent.YouCastFromLibraryTopWithThis
                         && (a.Filter is not { } spells || Matches(spells with { Controller = ControllerFilter.Any }, card, player.Id, topPermission, player.Id))).ToList())
                AddPending(topPermission.Id, whenCast, player.Id, new TriggerInfo(card.Id, card.Version, player.Id));
        if (rightSubtypes is { Count: > 0 } && card.Zone == Zone.Stack) State.SubtypesOnEnter[(card.Id, card.Version)] = rightSubtypes;
        if (viaOutsideRight) State.PlayOneFromOutside.Remove((player.Id, State.TurnNumber));
        if (oncePermission is { } once)
        {
            State.GraveyardCastsUsed.Add((once.Id, once.Version, State.TurnNumber));
            if (once.Definition.GraveyardCastOncePerTurn!.EntersTapped && card.Zone == Zone.Stack) State.EntersTappedFromStack.Add((card.Id, card.Version));
            if (once.Definition.GraveyardCastOncePerTurn.Grants is { } grants && card.Zone == Zone.Stack) State.AbilitiesOnEnter[(card.Id, card.Version)] = grants;
            if (once.Definition.GraveyardCastOncePerTurn.ExileInstead && card.Zone == Zone.Stack) State.ExileInsteadOfGraveyard.Add((card.Id, card.Version));
            if (once.Definition.GraveyardCastOncePerTurn.Finality && card.Zone == Zone.Stack && !State.FinalityOnEnter.Contains((card.Id, card.Version))) State.FinalityOnEnter.Add((card.Id, card.Version));
        }
        card.ManaSpent = cost.ManaValue;
        card.SpentManaTypes = paidMana.Types;
        card.ArtifactManaSpent = paidMana.SpecialSpent.Count(u => u.FromArtifact);
        card.ManaSourcesSpent.Clear();
        card.ManaSourcesSpent.UnionWith(paidMana.SpecialSpent.Select(u => u.Source));
        card.DesertManaSpent = paidMana.SpecialSpent.Count(u => u.FromDesert);
        card.SnowManaSpent = _snowSymbolsPaid.Concat(paidMana.SpecialSpent.Where(u => u.Snow).Select(u => u.Type)).ToList();
        card.TreasureManaSpent = paidMana.SpecialSpent.Count(u => u.FromTreasure);
        card.CaveManaSpent = paidMana.SpecialSpent.Count(u => State.Cards.TryGetValue(u.Source, out var manaSource) && manaSource.HasSubtype("Cave"));
        card.PaidWithTreasure = treasure;
        card.GiftPromised = giftTo is not null;
        card.GiftTo = giftTo;
        if (player.NextSpellUncounterableThisTurn) { uncounterable = true; player.NextSpellUncounterableThisTurn = false; }
        if (!card.IsCreature) player.NextNoncreatureSpellAffinityThisTurn = 0;
        player.NextSpellMayPayLifeThisTurn = false; // the next spell cast this turn, whichever way it was paid for
        player.NextSpellOfTypeFreeThisTurn.RemoveAll(card.Is); // the next spell of that type, whichever way it was paid for
        player.NextSpellFreeThisTurn.RemoveAll(f => Matches(f with { Controller = ControllerFilter.Any }, card, player.Id, null, player.Id));
        player.NextSpellOfSubtypeFlashThisTurn.RemoveAll(card.HasSubtype); // the next spell of that type, whether or not it needed the flash
        if (card.IsCreature)
        {
            player.NextCreatureSpellFlashThisTurn = false;
            if (player.NextCreatureSpellUncounterableThisTurn) uncounterable = true;
            player.NextCreatureSpellUncounterableThisTurn = false;
        }
        player.NextSpellFlashThisTurn.RemoveAll(f => Matches(f with { Controller = ControllerFilter.Any }, card, player.Id, null, player.Id));
        player.SpellCostReductionsThisTurn.RemoveAll(r => r.Next && Matches(r.Filter with { Controller = ControllerFilter.Any }, card, player.Id, card, player.Id));
        if (player.CreatureSpellsUncounterableThisTurn && card.IsCreature) uncounterable = true;
        card.Uncounterable = uncounterable;
        card.Kicked = kicked;
        card.KickedWith = (choices.Kicked ? 1 : 0) | (choices.Kicked2 ? 2 : 0);
        card.CastForetold = choices.Way.Kind == CastingWayKind.Foretold;
        card.Sneaked = choices.Way.Kind == CastingWayKind.Sneak;
        card.CastWithMayhem = castWithMayhem;
        card.WebSlung = choices.Way.Kind == CastingWayKind.WebSlinging;
        // "If you cast it any time a sorcery couldn't have been cast": not the caster's main phase with an empty stack (this spell aside).
        card.CastAtInstantSpeed = !(player.Id == State.ActivePlayer && State.Step.IsMain()
            && State.Stack.All(item => item is SpellOnStack own && own.Card == card.Id));
        card.RevealedOrControlledAsCast = revealedForCast || (card.Definition.MayRevealFromHand is { } revealFilter
            && State.PermanentsControlledBy(player.Id).Any(p => Matches(revealFilter with { Controller = ControllerFilter.Any }, p, player.Id, card, player.Id)));
        card.AdditionalCostOptionPaid = choices.Option is { } paidOption && card.Definition.AdditionalCostOptions is { } costOptions && costOptions.ToList().FindIndex(o => ReferenceEquals(o, paidOption)) is var optionIndex and >= 0 ? optionIndex : null;
        card.CastWithAlternativeCost = choices.Way.Kind == CastingWayKind.Alternative && (card.Zone != Zone.Graveyard
            ? card.Definition.AlternativeCost?.Cost.Equals(choices.Way.Mana) == true
            // "You may cast this card from your graveyard by paying … rather than paying its mana cost" (an alternative cost too).
            : card.Definition.GraveyardAlternativeCost?.Equals(choices.Way.Mana) == true);
        // "If you cast this card this way and it would be put into your graveyard, exile it instead."
        if (fromGraveyard && choices.Way.Kind == CastingWayKind.Alternative && card.Definition.GraveyardAlternativeCostExile && card.Definition.GraveyardAlternativeCost?.Equals(choices.Way.Mana) == true)
            State.ExileInsteadOfGraveyard.Add((card.Id, card.Version));
        if (choices.Way.Kind == CastingWayKind.LifeOncePerTurn && State.PermanentsControlledBy(player.Id).FirstOrDefault(c => c.HasTextAbilities
                && !_freeFromExileUsed.Contains((c.Id, c.Version, State.TurnNumber))
                && (((c.Definition.ExtraRules & ExtraRules.LifeCastFromHandOncePerTurn) != 0 && card.CastFromHand)
                    || ((c.Definition.ExtraRules & ExtraRules.LifeCastEnchantmentOncePerTurn) != 0 && card.Is(CardType.Enchantment)))) is { } lifeSource)
            _freeFromExileUsed.Add((lifeSource.Id, lifeSource.Version, State.TurnNumber));
        if (choices.Way.Kind == CastingWayKind.FreeUpToTimeCounters && FreeUpToTimeCountersSource(card, player.Id) is { } foretoldSource)
            _freeFromExileUsed.Add((foretoldSource.Id, foretoldSource.Version, State.TurnNumber));
        // The card is on the stack now: the permission used is the one for the zone it was cast from.
        if (choices.Way.Kind == CastingWayKind.FreeFromExile && (card.CastFromExile ? FreeFromExileSource(player.Id)
                : State.PermanentsControlledBy(player.Id).FirstOrDefault(c => c.HasTextAbilities && OffersFreeCast(c, fromHand, card)
                    && !_freeFromExileUsed.Contains((c.Id, c.Version, State.TurnNumber)))) is { } freeSource)
            _freeFromExileUsed.Add((freeSource.Id, freeSource.Version, State.TurnNumber));
        card.AdditionalCostPaid = choices.AdditionalCostPaid;
        card.CastFromHand = fromHand;
        card.WasCast = true;
        card.SpectaclePaid = choices.Way.Kind == CastingWayKind.Spectacle;
        card.FirstSpellOfGame = player.SpellsCastThisGame++ == 0;
        player.SpellNamesCastThisGame.Add(card.Name);
        card.CastDuringMainPhase = player.Id == State.ActivePlayer && State.Step.IsMain();
        card.HasteOnEnter = haste;
        player.SpellsCastThisTurn.Add(cardId);
        card.SpellNumberThisTurn = player.SpellsCastThisTurn.Count;
        if (card.Kicked) player.KickedSpellsCastThisTurn++;
        if (fromHand) player.SpellsCastFromHandThisTurn++;
        else player.PlayedOrCastNotFromHandThisTurn = true;
        // "The next time you cast an instant or sorcery spell from your hand this turn": every such effect applies to this spell, then ends.
        if (fromHand && (card.Is(CardType.Instant) || card.Is(CardType.Sorcery))
            && State.NextInstantSorceryFromHandToHand.RemoveAll(n => n.Player == player.Id && n.Turn == State.TurnNumber) > 0)
            State.ToHandOnResolution.Add((cardId, card.Version));
        if (!card.Is(CardType.Creature)) player.NoncreatureSpellsCastThisTurn++;
        int castBefore = State.SpellsCastThisTurnCount++;
        card.SpellNumberOfTurn = State.SpellsCastThisTurnCount;
        PushStack(new SpellOnStack(cardId, player.Id, targets)
        {
            TappedForCost = _lastTappedForCost.ToList(),
            Ability = ability != CastingTargets(card.Definition) ? ability : null,
            X = x, Kicked = kicked, BuybackPaid = choices.BuybackPaid, Flashback = flashback || choices.Way.Kind is CastingWayKind.Harmonize or CastingWayKind.BeamMeUp, GiftTo = giftTo, SacrificedForCost = costSacrificed, DiscardedForCost = costDiscarded, ExiledForCost = costExiled, RevealedForCostManaValue = _lastRevealedForCostManaValue, RevealedForCostPower = _lastRevealedForCostPower, Division = division, KickCount = choices.KickCount, SquadCount = choices.SquadCount, Dashed = choices.Way.Kind == CastingWayKind.Dash, Warped = choices.Way.Kind == CastingWayKind.Warp, Blitzed = choices.Way.Kind == CastingWayKind.Blitz, Evoked = choices.Way.Kind == CastingWayKind.Evoke, CompleatedFewer = compleatedFewer,
            WebSlung = choices.Way.Kind == CastingWayKind.WebSlinging, WebSlungReturnedManaValue = choices.Way.Kind == CastingWayKind.WebSlinging ? _lastReturnedForCostManaValue : 0,
            SneakAttack = sneakAttack,
            SpectaclePaid = card.SpectaclePaid, CastFromLibrary = fromLibrary,
            GainedRiot = card.Is(CardType.Creature) ? paidMana.SpecialSpent.Count(u => u.Rider == ManaRider.CreatureGainsRiot) : 0,
            Impended = choices.Way.Kind == CastingWayKind.Impending, Escaped = choices.Way.Kind == CastingWayKind.Escape, Prowled = choices.Way.Kind == CastingWayKind.Prowl, KickedWith = (choices.Kicked ? 1 : 0) | (choices.Kicked2 ? 2 : 0), OffspringPaid = choices.OffspringPaid, GrantedOffspringPaid = choices.GrantedOffspringPaid.Count,
        });
        player.SpellManaValuesThisTurn.Add(ManaValueOf(card));
        player.SpellTypesThisTurn.Add(card.Types);
        player.SpellColorsThisTurn.Add(card.Colors.ToList());
        _playedExiledWith = castExiledWith;
        Emit(new SpellCast(player.Id, cardId));
        _playedExiledWith = null;
        foreach (var castThis in card.Definition.Abilities.OfType<TriggeredAbility>().Where(a => a.Trigger == TriggerEvent.CastThis))
            AddPending(cardId, castThis, player.Id, new TriggerInfo(cardId, card.Version, player.Id, ManaValueOf(card))
            {
                SpellX = State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == cardId)?.X,
            });
        // "The next instant or sorcery spell you cast this turn has storm / cascade": this spell uses up each such grant it matches.
        var keywordGrants = State.NextSpellGrants.Where(g => g.Player == player.Id && g.Turn == State.TurnNumber
                                                      && Matches(g.Spells with { Controller = ControllerFilter.Any }, card, player.Id, card, player.Id)).ToList();
        foreach (var grant in keywordGrants) State.NextSpellGrants.Remove(grant);
        State.NextSpellImprovise.RemoveAll(g => g.Player == player.Id && (g.Turn != State.TurnNumber
                                                || Matches(g.Spells with { Controller = ControllerFilter.Any }, card, player.Id, card, player.Id)));
        State.NextSpellUndaunted.RemoveAll(g => g.Player == player.Id && (g.Turn != State.TurnNumber
                                                || Matches(g.Spells with { Controller = ControllerFilter.Any }, card, player.Id, card, player.Id)));
        // Storm, replicate and conspire trigger as the spell is cast (702.40a, 702.56a, 702.78a).
        int storms = (card.Definition.Storm ? 1 : 0) + keywordGrants.Count(g => !g.Cascade)
            + State.PermanentsControlledBy(player.Id).Concat(State.Emblems.Select(State.GetCard).Where(e => e.Owner == player.Id))
                .SelectMany(p => p.Abilities.OfType<SpellsHaveStorm>().Select(g => (p, g)))
                .Count(x => Matches(x.g.Spells with { Controller = ControllerFilter.Any }, card, player.Id, x.p, player.Id));
        // "Creature spells you cast have demonstrate": each such permanent grants an instance of its own (each triggers).
        foreach (var _ in State.PermanentsControlledBy(player.Id).Where(p => p.HasTextAbilities && p.Definition.SpellsHaveDemonstrate is { } demo
                     && Matches(demo with { Controller = ControllerFilter.Any }, card, player.Id, p, player.Id)).ToList())
            _pendingTriggers.Add(new PendingTrigger(cardId, DemonstrateTrigger, player.Id, new TriggerInfo(cardId, card.Version, player.Id, 1)));
        for (int i = 0; i < storms && castBefore > 0; i++)
            _pendingTriggers.Add(new PendingTrigger(cardId, StormTrigger, player.Id, new TriggerInfo(cardId, card.Version, player.Id, castBefore)));
        if (card.Definition.CopyPerSacrificed && choices.SacrificeAnyCount > 0)
            _pendingTriggers.Add(new PendingTrigger(cardId, CopyPerSacrificedTrigger, player.Id, new TriggerInfo(cardId, card.Version, player.Id, choices.SacrificeAnyCount)));
        if (choices.ReplicateCount > 0)
            _pendingTriggers.Add(new PendingTrigger(cardId, ReplicateTrigger, player.Id, new TriggerInfo(cardId, card.Version, player.Id, choices.ReplicateCount)));
        foreach (var (_, times) in choices.GrantedReplicatePaid.Where(r => r.Times > 0))
            _pendingTriggers.Add(new PendingTrigger(cardId, ReplicateTrigger, player.Id, new TriggerInfo(cardId, card.Version, player.Id, times)));
        for (int i = 0; i < choices.ConspireCount; i++)
            _pendingTriggers.Add(new PendingTrigger(cardId, ConspireTrigger, player.Id, new TriggerInfo(cardId, card.Version, player.Id, 1)));
        if (choices.Way.Kind == CastingWayKind.Warp) State.SpellWarpedThisTurn = true;
        for (int i = 0; i < card.Definition.Gravestorm; i++) // each instance triggers separately (702.69b)
            _pendingTriggers.Add(new PendingTrigger(cardId, GravestormTrigger, player.Id, new TriggerInfo(cardId, card.Version, player.Id)));
        foreach (int _ in choices.CasualtyPaid) // "When you cast this spell, if a casualty cost was paid for it, copy it" (one for each paid)
            _pendingTriggers.Add(new PendingTrigger(cardId, CasualtyTrigger, player.Id, new TriggerInfo(cardId, card.Version, player.Id, 1)));
        if (card.PaidWithTreasure) player.TreasureSpellsThisTurn++;
        int cascades = card.Definition.Cascade + keywordGrants.Count(g => g.Cascade)
            + (card.Definition.CascadeIf is { } cascadeIf && Holds(cascadeIf, player.Id, card) ? 1 : 0)
            + (card.PaidWithTreasure && player.TreasureSpellsThisTurn == 1
                ? State.PermanentsControlledBy(player.Id).Count(p => p.HasTextAbilities && p.Definition.FirstTreasureSpellHasCascade) : 0)
            + (player.SpellsCastThisTurn.Count == 1 // this spell, already counted, is the first this turn
                ? State.PermanentsControlledBy(player.Id).Count(p => p.HasTextAbilities && p.Definition.FirstSpellEachTurnHasCascade) : 0)
            + State.PermanentsControlledBy(player.Id).Where(p => p.HasTextAbilities)
                .SelectMany(p => p.Abilities.OfType<SpellsHaveCascade>().Select(g => (p, g)))
                .Count(x => Matches(x.g.Spells with { Controller = ControllerFilter.Any }, card, player.Id, x.p, player.Id));
        if (card.CastFromExile && ++player.SpellsCastFromExileThisTurn == 1)
            cascades += State.PermanentsControlledBy(player.Id).Count(p => p.HasTextAbilities && p.Definition.FirstExileSpellEachTurnHasCascade);
        for (int i = 0; i < cascades; i++) // cascade triggers as the spell is cast (rule 702.85a)
            _pendingTriggers.Add(new PendingTrigger(cardId, CascadeTrigger, player.Id, new TriggerInfo(cardId, card.Version, player.Id, card.ManaValue)));
        // Ripple triggers as the spell is cast, each instance separately (rules 702.60a and 702.60b).
        foreach (var ripple in State.PermanentsControlledBy(player.Id).Where(p => p.HasTextAbilities)
                     .SelectMany(p => p.Abilities.OfType<SpellsHaveRipple>().Where(r => Matches(r.Spells with { Controller = ControllerFilter.Any }, card, player.Id, p, player.Id))).ToList())
            _pendingTriggers.Add(new PendingTrigger(cardId, RippleTrigger(ripple.Count), player.Id, new TriggerInfo(cardId, card.Version, player.Id)));
        foreach (var source in copySources) QueueCopyThatSpell(source, player.Id, card);
        foreach (var source in scrySources) _pendingTriggers.Add(new PendingTrigger(source, ScryOneForSharedType, player.Id));
        foreach (var source in exileWithSources) _pendingTriggers.Add(new PendingTrigger(source, ExileSpellWithSourceTrigger, player.Id, new TriggerInfo(cardId, card.Version, player.Id)));
        foreach (var source in commanderScrySources) _pendingTriggers.Add(new PendingTrigger(source, ScryCommanderCastsTrigger, player.Id, new TriggerInfo(cardId, card.Version, player.Id)));
        return true;
    }

    private static readonly TriggeredAbility GrantedOffspringTrigger = new()
    {
        Trigger = TriggerEvent.EntersBattlefield,
        Effects = new Effect[] { new CreateTokenCopy(Subject.Self, 1, false, false) { SetPower = 1, SetToughness = 1 } },
        Text = "Offspring — When this creature enters, if its offspring cost was paid, create a token that's a copy of it, except it's 1/1.",
    };

    private static readonly TriggeredAbility CopyPerSacrificedTrigger = new()
    {
        Trigger = TriggerEvent.Reflexive,
        Effects = new Effect[] { new CopySpell(Subject.Triggered, new Quantity(0, QuantityKind.TriggerAmount)) },
        Text = "When you do, copy this spell for each creature sacrificed this way. You may choose new targets for the copies.",
    };

    private static readonly TriggeredAbility StormTrigger = new()
    {
        Trigger = TriggerEvent.YouCastSpell,
        Effects = new Effect[] { new CopySpell(Subject.Triggered, new Quantity(0, QuantityKind.TriggerAmount)) },
        Text = "Storm: copy this spell for each spell cast before it this turn. You may choose new targets for the copies.",
    };

    private static readonly TriggeredAbility ReplicateTrigger = StormTrigger with
    {
        Text = "Replicate: copy this spell for each time its replicate cost was paid. You may choose new targets for the copies.",
    };

    private static readonly TriggeredAbility ConspireTrigger = StormTrigger with
    {
        Text = "Conspire: copy this spell. You may choose new targets for the copy.",
    };

    /// <summary>A granted demonstrate ("creature spells you cast have demonstrate", rule 702.144a).</summary>
    private static readonly TriggeredAbility DemonstrateTrigger = new()
    {
        Trigger = TriggerEvent.CastThis,
        Effects = new Effect[] { new Demonstrate() },
        Text = "Demonstrate (When you cast this spell, you may copy it. If you do, choose an opponent to also copy it. Players may choose new targets for their copies.)",
    };

    private static readonly TriggeredAbility GravestormTrigger = new()
    {
        Trigger = TriggerEvent.YouCastSpell,
        Effects = new Effect[] { new CopySpell(Subject.Triggered, new Quantity(0, QuantityKind.PermanentsPutIntoGraveyardThisTurn)) },
        Text = "Gravestorm: copy this spell for each permanent put into a graveyard from the battlefield this turn. You may choose new targets for the copies.",
    };

    private static readonly TriggeredAbility CasualtyTrigger = StormTrigger with
    {
        Text = "Casualty: copy this spell. You may choose new targets for the copy.",
    };

    private static readonly TriggeredAbility ExileSpellWithSourceTrigger = new()
    {
        Trigger = TriggerEvent.YouCastSpell,
        Effects = new Effect[] { new MayExileTriggeredSpellWithSource() },
        Text = "That mana was spent to cast an instant or sorcery spell with mana value 3 or less: you may exile that spell instead of putting it into its owner's graveyard as it resolves.",
    };

    private static readonly TriggeredAbility ScryCommanderCastsTrigger = new()
    {
        Trigger = TriggerEvent.YouCastSpell,
        Effects = new Effect[] { new Scry(0) { CountFrom = new Quantity(0, QuantityKind.TriggeredCommanderCasts) } },
        Text = "That mana was spent to cast your commander: scry X, where X is the number of times it's been cast from the command zone this game.",
    };

    private static readonly TriggeredAbility ScryOneForSharedType = new()
    {
        Trigger = TriggerEvent.YouCastSpell,
        Effects = new Effect[] { new Scry(1) },
        Text = "That mana was spent on a creature spell that shares a creature type with your commander: scry 1.",
    };

    /// <summary>Whether a creature spell shares a creature type with a commander the player owns (in any zone).</summary>
    private bool SharesCreatureTypeWithCommander(Card spell, PlayerId player) =>
        State.Cards.Values.Where(c => c.IsCommanderCard && c.Owner == player)
            .Any(commander => spell.CurrentSubtypes.Where(Card.IsCreatureType).Any(t => commander.HasSubtype(t)) || (spell.HasEveryCreatureType && commander.CurrentSubtypes.Any(Card.IsCreatureType))
                              || (commander.HasEveryCreatureType && spell.CurrentSubtypes.Any(Card.IsCreatureType)));

    /// <summary>Which permanent type a card cast from the graveyard uses up ("a permanent spell of each permanent type").</summary>
    private async Task<CardType> ChoosePermanentTypeAsync(Player player, Card card)
    {
        var unused = new[] { CardType.Creature, CardType.Artifact, CardType.Enchantment, CardType.Planeswalker }
            .Where(t => card.Is(t) && (player.GraveyardTypesUsedThisTurn & t) == 0).ToList();
        if (unused.Count <= 1) return unused.FirstOrDefault();
        int i = await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id),
            new OptionRequest($"Which permanent type does {card.Name} use?", card.Id, unused.Select(t => t.ToString()).ToList(), OptionKind.Other));
        Require(i >= 0 && i < unused.Count, "Choose one of the types.");
        return unused[i];
    }

    /// <summary>Activating (rule 602.2): choose modes and targets, pay every cost, put the ability on the stack.</summary>
    private Task<bool> ActivateAbilityAsync(Player player, ActivateAbility action) => HoldingDilemmasAsync(() => ActivateAbilityCoreAsync(player, action));

    private Task<bool> ActivateAbilityCoreAsync(Player player, ActivateAbility action) => AsAbilityTargeting(true, () =>
        ActingAsync(new ActingObject(action.Source, player.Id, State.GetCard(action.Source).Abilities is var all && action.Index < all.Count ? all[action.Index].Text : null,
            Array.Empty<ChosenTarget>()), () => ActivateAbilityCoreUnwrappedAsync(player, action)));

    private async Task<bool> ActivateAbilityCoreUnwrappedAsync(Player player, ActivateAbility action)
    {
        var source = State.GetCard(action.Source);
        var ability = await ChooseModesAsync(player.Id, (ActivatedAbility)source.Abilities[action.Index], source.Id, canCancel: true);
        if (ability is null) return false;
        ability = WithFreeCycling(ability, player.Id);
        if (ability.CostOptions is { } costOptions)
        {
            // The cost is chosen as the ability is activated (rule 602.2b with 601.2f): among those that can be paid now.
            bool sorceryNow = State.ActivePlayer == player.Id && State.Step.IsMain() && State.Stack.Count == 0;
            var payable = costOptions.Where(o => CanActivate(source, ability with { Cost = o.Cost, CostOptions = null }, action.Index, player.Id, sorceryNow)).ToList();
            if (payable.Count == 0) return false;
            int pick = 0;
            if (payable.Count > 1)
            {
                pick = await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id), new OptionRequest($"{source.Name}: choose the cost to pay", source.Id,
                    payable.Select(o => o.Label).ToList(), OptionKind.Other));
                Require(pick >= 0 && pick < payable.Count, "Choose one of the costs.");
            }
            ability = ability with { Cost = payable[pick].Cost, CostOptions = null };
        }
        if (ability.Cost.PaysExiledCardsManaCost)
        {
            bool sorceryNow = State.ActivePlayer == player.Id && State.Step.IsMain() && State.Stack.Count == 0;
            var payableCards = CardsPayableForTheirCost(source, ability, player.Id).Where(c => CanActivate(source, PayingFor(ability, c), action.Index, player.Id, sorceryNow)).ToList();
            if (payableCards.Count == 0) return false;
            var exiling = await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest($"{source.Name}: exile a card from your graveyard and pay its mana cost", source.Id,
                payableCards.Select(c => ViewBuilder.Card(State, c.Id, player.Id)).ToList(), 1, 1, CardChoicePurpose.ToBattlefield) { CanCancel = true });
            if (exiling.Count == 0)
            {
                _playerCancels++;
                return false;
            }
            Require(exiling.Count == 1 && payableCards.Any(c => c.Id == exiling[0]), "Choose one of the cards.");
            ability = PayingFor(ability, State.GetCard(exiling[0]));
        }
        var exclude = ability.Cost.Tap ? source.Id : (CardId?)null;
        // X is announced before targets are chosen (rule 601.2b): "target creature with power X" needs it.
        int? announcedX = null;
        // "X is the mana value of that card": X is set, not chosen.
        if (ability.XIs is { } xIs)
        {
            announcedX = Math.Max(0, Eval(xIs, new EffectContext(player.Id, source, Array.Empty<ChosenTarget>(), Array.Empty<bool>())));
            _announcedX = announcedX.Value;
        }
        // A loyalty cost of −X: X is announced, at most the loyalty it has (rule 606.4, 107.3k: no more counters than it has can be removed).
        if (ability.Cost.LoyaltyX)
        {
            // "Cost an additional [+1]": the total is −X+1, so X may be one more than the loyalty it has.
            int loyaltyNow = source.CounterCount(CounterKind.Loyalty) + LoyaltyCostIncrease(player.Id, source);
            announcedX = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest($"{source.Name}: choose X (remove X loyalty counters)", source.Id, 0, loyaltyNow));
            Require(announcedX >= 0 && announcedX <= loyaltyNow, $"X must be between 0 and {loyaltyNow}.");
            _announcedX = announcedX.Value;
        }
        if (announcedX is null && ability.Targets.Any(t => t.Filter?.PowerIsX == true || t.Filter?.ManaValueIsX == true || t.RepeatFrom is not null) && ActivationCost(source, ability, player.Id, null).XCount > 0)
        {
            int maxX = MaxAffordableX(source, ability, player.Id, ActivationCost(source, ability, player.Id, null));
            // "Target artifact with mana value X": when only some values have a target, those are the ones to choose among.
            var withTarget = new List<int>();
            if (ability.Targets.Any(t => t.Filter?.PowerIsX == true || t.Filter?.ManaValueIsX == true) && ability.Targets.All(t => t.RepeatFrom is null))
                for (_announcedX = 0; _announcedX <= maxX; _announcedX++) if (HasLegalTargets(ability, player.Id, source.Id)) withTarget.Add(_announcedX);
            _announcedX = -1;
            if (withTarget.Count > 0 && withTarget.Count <= maxX)
            {
                int pick = withTarget.Count == 1 ? 0 : await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id),
                    new OptionRequest($"{source.Name}: choose X", source.Id, withTarget.Select(v => $"X = {v}").ToList(), OptionKind.Other));
                Require(pick >= 0 && pick < withTarget.Count, "Choose one of the values.");
                announcedX = withTarget[pick];
            }
            else announcedX = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest($"{source.Name}: choose X", source.Id, 0, maxX) { CanCancel = true });
            if (announcedX == NumberRequest.Cancelled)
            {
                _playerCancels++;
                return false;
            }
            Require(announcedX >= 0 && announcedX <= maxX, $"X must be between 0 and {maxX}.");
            _announcedX = announcedX.Value;
        }
        // "Pay X {E}": X is announced now, before targets (601.2b); it can't be more than the energy the player has.
        if (announcedX is null && ability.Cost.EnergyX)
        {
            int energyNow = player.Energy;
            announcedX = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest($"{source.Name}: choose X (pay X {{E}})", source.Id, 0, energyNow) { CanCancel = true });
            if (announcedX == NumberRequest.Cancelled)
            {
                _playerCancels++;
                return false;
            }
            Require(announcedX >= 0 && announcedX <= energyNow, $"X must be between 0 and {energyNow}.");
            _announcedX = announcedX.Value;
        }
        // "Sacrifice X creatures: return X target cards", "Remove X counters: tap X target creatures": the same.
        // "… target creature with power X or less" needs it too (rule 602.2b → 601.2b).
        if (announcedX is null && ability.Targets.Any(t => t.RepeatFrom is not null || BoundedByX(t))
            && (ability.Cost.RemoveSelfCountersX || (ability.Cost.SacrificeX && ability.Cost.Extra?.Sacrifice is not null)))
        {
            int most = ability.Cost.RemoveSelfCountersX ? source.CounterCount(ability.Cost.RemoveCounterKind)
                : SacrificeCandidates(player.Id, ability.Cost.Extra!.Sacrifice!, source.Id).Count;
            if (most < ability.MinX) return false;
            int least = ability.Targets.Any(BoundedByX) ? LeastXWithTargets(ability.MinX, most, () => HasLegalTargets(ability, player.Id, source.Id)) : ability.MinX;
            announcedX = ability.Cost.RemoveSelfCountersAll ? most : await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest(
                ability.Cost.RemoveSelfCountersX ? $"{source.Name}: choose X (remove X counters)" : $"{source.Name}: choose X (sacrifice X)", source.Id, least, most) { CanCancel = true });
            if (announcedX == NumberRequest.Cancelled)
            {
                _playerCancels++;
                return false;
            }
            Require(announcedX >= least && announcedX <= most, $"X must be between {least} and {most}.");
            _announcedX = announcedX.Value;
        }
        // "Up to N target …": N optional targets, N known now that X is announced (602.2b → 601.2b-c).
        if (ability.XFromSacrificedManaValue && ability.Cost.Extra?.Sacrifice is { } xSacrifice)
        {
            // X is announced (601.2b): the mana value of a creature that can be sacrificed for it.
            var values = SacrificeCandidates(player.Id, xSacrifice, source.Id).Select(c => ManaValueOf(c)).Distinct().OrderBy(v => v).ToList();
            if (values.Count == 0) return false;
            int pick = values.Count == 1 ? 0 : await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id), new OptionRequest(
                $"{source.Name}: choose X (the mana value of the creature to sacrifice)", source.Id, values.Select(v => $"X = {v}").ToList(), OptionKind.Other));
            Require(pick >= 0 && pick < values.Count, "Choose one of the values.");
            int xv = values[pick];
            announcedX = xv;
            int targetValue = xv + ability.TargetManaValueOffset;
            ability = ability with
            {
                Targets = ability.Targets.Select(t => t with { Filter = ability.TargetManaValueBelowX
                    ? (t.Filter ?? ObjectFilter.Anything) with { MaxManaValue = Math.Min((t.Filter ?? ObjectFilter.Anything).MaxManaValue ?? int.MaxValue, xv - 1) } // "less than X"
                    : (t.Filter ?? ObjectFilter.Anything) with { MinManaValue = targetValue, MaxManaValue = targetValue } }).ToList(),
                Cost = ability.Cost with { Extra = ability.Cost.Extra with { Sacrifice = xSacrifice with { MinManaValue = xv, MaxManaValue = xv } } },
            };
        }
        if (ability.XFromDiscardedManaValue)
        {
            var values = DiscardableManaValues(ability, player.Id, source);
            if (values.Count == 0) return false;
            int pick = values.Count == 1 ? 0 : await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id), new OptionRequest(
                $"{source.Name}: choose X (the mana value of the card to discard)", source.Id, values.Select(v => $"X = {v}").ToList(), OptionKind.Other));
            Require(pick >= 0 && pick < values.Count, "Choose one of the values.");
            announcedX = values[pick];
            _announcedX = values[pick];
            ability = ability with { Cost = ability.Cost with { Extra = DiscardingManaValue(ability.Cost.Extra!, values[pick]) } };
        }
        List<CardId>? exiledForX = null;
        if (ability.XFromExiledManaValue && ability.Cost.Extra?.ExileYouControl is { } exileForX)
        {
            // The permanents to exile are chosen first: their total mana value is X, which the target's mana value can't exceed.
            var pool = ExilablePermanents(player.Id, exileForX, source.Id);
            if (pool.Count == 0) return false;
            exiledForX = new List<CardId>();
            while (true)
            {
                var left = pool.Where(c => !exiledForX.Contains(c.Id)).ToList();
                if (left.Count == 0) break;
                int soFar = exiledForX.Sum(id => ManaValueOf(State.GetCard(id)));
                var one = await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                    exiledForX.Count == 0 ? $"{source.Name}: exile one or more other permanents you control (X is their total mana value)"
                        : $"{source.Name}: exile another one (X = {soFar} so far; choose none to stop)",
                    source.Id, left.Select(c => ViewBuilder.Card(State, c.Id, player.Id)).ToList(), exiledForX.Count == 0 ? 1 : 0, 1, CardChoicePurpose.Sacrifice));
                Require(one.Count <= 1 && one.All(id => left.Any(c => c.Id == id)), "Choose one of the listed permanents.");
                if (one.Count == 0) break;
                exiledForX.Add(one[0]);
            }
            int exiledValue = exiledForX.Sum(id => ManaValueOf(State.GetCard(id)));
            announcedX = exiledValue;
            _announcedX = exiledValue;
            ability = ability with { Targets = ability.Targets.Select(t => t with { Filter = (t.Filter ?? ObjectFilter.Anything) with { MaxManaValue = exiledValue } }).ToList() };
        }
        ability = WithRepeatedTargets(ability, player.Id, source, null, announcedX ?? 0);
        // Equip discounts depend on the creature targeted: only creatures it can be paid for can be chosen.
        Func<Abilities.Target, bool>? affordable = ability is { IsEquip: true, Targets.Count: 1 }
            ? t => Payable(player.Id, ActivationCost(source, ability, player.Id, new[] { new ChosenTarget(t, VersionOf(t)) }).WithX(0), exclude,
                UsableFor(source, isAbility: true, isEquip: true))
            : null;
        // A reduction that depends on what the ability targets ("the first ability that targets a creature you control"): only targets that make it payable.
        if (affordable is null && ability is { Targets.Count: 1 } && (ability.Cost.Mana.ManaValue > 0
            && State.PermanentsControlledBy(player.Id).Any(r => r.Abilities.OfType<AbilityCostReduction>().Any(a => a.FirstTargetingYourCreatureOnYourTurn)) || AnyTargetingTax()))
            affordable = t => AbilityManaUsable(source, ability, player.Id, ActivationCost(source, ability, player.Id, new[] { new ChosenTarget(t, VersionOf(t)) }).WithX(0)) is not null;
        var targets = HasLegalTargets(ability, player.Id, source.Id) // rule 602.2b → 601.2c, as for a spell
            ? await ChooseTargetsAsync(player.Id, ability, source.Id, ability.Text, canCancel: true, affordable)
            : null;
        if (targets is null)
        {
            _announcedX = -1;
            return false;
        }
        var division = await ChooseDivisionAsync(player.Id, ability, source.Id, targets); // rule 602.2b → 601.2d ("X damage divided": X still counts)
        _announcedX = -1;
        // The free first equip is an alternative cost the player may choose (or not).
        bool free = ((ability.IsEquip && FreeEquipAvailable(player.Id)) || (ability.PowerUp && FreePowerUpAvailable(player.Id)))
                    && (AbilityManaUsable(source, ability, player.Id, ActivationCost(source, ability, player.Id, targets, useFreeEquip: false).WithX(0)) is null
                        || await ControllerOf(player.Id).ChooseYesNoAsync(ViewFor(player.Id), new YesNoRequest($"Pay {{0}} rather than the {(ability.PowerUp ? "power-up" : "equip")} cost of {source.Name}?", source.Id)));

        var cost = ActivationCost(source, ability, player.Id, targets, useFreeEquip: free);
        int x = announcedX ?? 0;
        if (ability.Cost.DiscardX && announcedX is null)
        {
            int cards = player.Hand.Count(id => id != source.Id);
            x = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest($"{source.Name}: choose X (discard X cards)", source.Id, 0, cards));
            Require(x >= 0 && x <= cards, $"X must be between 0 and {cards}.");
            announcedX = x;
        }
        if (cost.XCount > 0 && announcedX is null)
        {
            int max = MaxAffordableX(source, ability, player.Id, cost);
            if (max < ability.MinX) return false;
            x = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest($"{source.Name}: choose X", source.Id, ability.MinX, max) { CanCancel = true });
            if (x == NumberRequest.Cancelled)
            {
                _playerCancels++;
                return false;
            }
            Require(x >= ability.MinX && x <= max, $"X must be between {ability.MinX} and {max}.");
        }
        if (ability.Cost.SacrificeX && announcedX is null && ability.Cost.Extra?.Sacrifice is { } sacrificeXFilter)
        {
            int most = SacrificeCandidates(player.Id, sacrificeXFilter, source.Id).Count;
            x = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest($"{source.Name}: choose X (sacrifice X)", source.Id, Math.Min(ability.MinX, most), most) { CanCancel = true });
            if (x == NumberRequest.Cancelled)
            {
                _playerCancels++;
                return false;
            }
            Require(x >= ability.MinX && x <= most, $"X must be between {ability.MinX} and {most}.");
            announcedX = x;
        }
        if (ability.Cost.TapX && announcedX is null && ability.Cost.Extra?.TapCreatures is { } tapXFilter)
        {
            int most = State.PermanentsControlledBy(player.Id).Count(c => !c.Tapped && c.Id != source.Id && Matches(tapXFilter with { Controller = ControllerFilter.Any }, c, player.Id, source, player.Id));
            x = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest($"{source.Name}: choose X (tap X)", source.Id, 0, most) { CanCancel = true });
            if (x == NumberRequest.Cancelled)
            {
                _playerCancels++;
                return false;
            }
            Require(x >= 0 && x <= most, $"X must be between 0 and {most}.");
            announcedX = x;
        }
        if (ability.Cost.RevealX && announcedX is null && ability.Cost.Extra?.RevealFromHand is { } revealXFilter)
        {
            int most = RevealableFromHand(player.Id, revealXFilter, source.Id).Count;
            x = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest($"{source.Name}: choose X (reveal X cards from your hand)", source.Id, 0, most) { CanCancel = true });
            if (x == NumberRequest.Cancelled)
            {
                _playerCancels++;
                return false;
            }
            Require(x >= 0 && x <= most, $"X must be between 0 and {most}.");
            announcedX = x;
        }
        if (ability.Cost.RemoveSelfCountersX && announcedX is null)
        {
            int most = source.CounterCount(ability.Cost.RemoveCounterKind);
            x = ability.Cost.RemoveSelfCountersAll ? most : await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest($"{source.Name}: choose X (remove X counters)", source.Id, 0, most) { CanCancel = true });
            if (x == NumberRequest.Cancelled)
            {
                _playerCancels++;
                return false;
            }
            Require(x >= 0 && x <= most, $"X must be between 0 and {most}.");
            announcedX = x;
        }
        if (ability.Cost.ExileGraveyardX && announcedX is null)
        {
            // "Exile X [creature] cards from your graveyard" with no {X} to pay: X is how many cards you choose to exile (Rule 107.3a);
            // "one or more" sets MinX to 1.
            int most = ExilableFromGraveyard(player, ability.Cost.Extra ?? new ExtraCost(), source.Id).Count;
            if (most < ability.MinX) return false;
            x = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest($"{source.Name}: choose X (exile X cards from your graveyard)", source.Id, ability.MinX, most) { CanCancel = true });
            if (x == NumberRequest.Cancelled)
            {
                _playerCancels++;
                return false;
            }
            Require(x >= ability.MinX && x <= most, $"X must be between {ability.MinX} and {most}.");
            announcedX = x;
        }
        if (ability.Cost.RemoveCountersX && announcedX is null && ability.Cost.Extra is { RemoveCountersFrom: not null } removeXExtra)
        {
            var removable = CounterHolders(player.Id, removeXExtra, source.Id).Select(c => RemovableCounters(c, removeXExtra)).DefaultIfEmpty(0).ToList();
            int most = removeXExtra.RemoveCountersFromOne ? removable.Max() : removable.Sum(); // "from an artifact" / "from among creatures"
            x = await ControllerOf(player.Id).ChooseNumberAsync(ViewFor(player.Id), new NumberRequest($"{source.Name}: choose X (remove X counters)", source.Id, 0, most) { CanCancel = true });
            if (x == NumberRequest.Cancelled)
            {
                _playerCancels++;
                return false;
            }
            Require(x >= 0 && x <= most, $"X must be between 0 and {most}.");
            announcedX = x;
        }
        cost = cost.WithX(x);
        var extraCost = TapsOthers(ability.Cost, ability.Cost.DiscardX && x > 0 ? (ability.Cost.Extra ?? new ExtraCost()) with { Discard = x } : ability.Cost.Extra);
        if (ability.Cost.TapX) extraCost = x > 0 ? extraCost! with { TapCount = x } : extraCost! with { TapCreatures = null, TapCount = 0 };
        if (ability.Cost.RevealX) extraCost = x > 0 ? extraCost! with { RevealFromHandCount = x } : extraCost! with { RevealFromHand = null };
        if (ability.Cost.SacrificeX) extraCost = x > 0 ? extraCost! with { SacrificeCount = x } : extraCost! with { Sacrifice = null, SacrificeCount = 1 };
        if (ability.Cost.RemoveCountersX) extraCost = x > 0 ? extraCost! with { RemoveCountersFromYourCreatures = x } : extraCost! with { RemoveCountersFrom = null, RemoveCountersFromYourCreatures = 0 };
        if (ability.Cost.EnergyX && x > 0) extraCost = (extraCost ?? new ExtraCost()) with { Energy = (extraCost?.Energy ?? 0) + x };
        if (ability.Cost.PayLifeX && x > 0) extraCost = (extraCost ?? new ExtraCost()) with { PayLife = (extraCost?.PayLife ?? 0) + x };
        if (ability.Cost.ExileGraveyardX && x > 0) extraCost = (extraCost ?? new ExtraCost()) with { ExileFromGraveyard = (extraCost?.ExileFromGraveyard ?? 0) + x };
        if (exiledForX is not null) extraCost = extraCost! with { ExileYouControl = null };
        if (!CanPayExtra(player.Id, extraCost, source.Id)) return false; // more life or cards than X allows
        // With X known, the mana sources its cost needs are kept back as well; the rest must still be able to pay.
        var payingFor = ability;
        if (ability.Cost.SacrificeX || ability.Cost.TapX || ability.Cost.RemoveCountersX)
        {
            payingFor = ability with { Cost = ability.Cost with { Extra = extraCost } };
            if (!ability.TapCreaturesForMana && !ability.Waterbend && ability.Cost.SnowMana == 0
                && AbilityManaUsable(source, payingFor, player.Id, cost) is null)
            {
                _playerCancels++;
                return false;
            }
        }
        // The counters X removes from the source itself have to be left on it too.
        if (ability.Cost.RemoveSelfCountersX && x > 0) payingFor = payingFor with { Cost = payingFor.Cost with { RemoveCounters = payingFor.Cost.RemoveCounters + x } };
        // What the cost will sacrifice, discard, ...: chosen first, while backing out still changes nothing.
        if (await ChooseExtraAsync(player.Id, extraCost, source.Id) is not { } extraPicks) return false;

        // {S}: one mana from a snow source each, paid first (from snow mana in the pool, or by tapping a snow source now).
        for (int s = 0; s < ability.Cost.SnowMana; s++)
            if (!await PaySnowManaAsync(player, source, exclude)) return false;
        if (ability.TapCreaturesForMana && cost.ManaValue > 0)
        {
            var creatures = State.PermanentsControlledBy(player.Id).Where(c => c.IsCreature && !c.Tapped && c.Id != source.Id).ToList();
            bool RestPayable(int tapped) => AbilityManaUsable(source, payingFor, player.Id, TapForManaReduced(cost, tapped)) is not null;
            // Creatures that add no mana can't make the rest harder to pay, so the fewest of them that leave a payable rest is the least to tap.
            var plain = creatures.Where(c => c.ManaOptions.Count == 0).ToList();
            int most = Math.Min(creatures.Count, cost.Generic + cost.Pips.Count);
            int least = Enumerable.Range(0, Math.Min(plain.Count, most) + 1).FirstOrDefault(RestPayable);
            async Task<IReadOnlyList<CardId>?> TapAsync(List<Card> among)
            {
                var picked = await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                    $"{source.Name}: tap {(least > 0 ? $"{least} to " : "up to ")}{Math.Min(most, among.Count)} untapped creatures you control, each paying for one mana", source.Id,
                    among.Select(c => ViewBuilder.Card(State, c.Id, player.Id)).ToList(), least, Math.Min(most, among.Count), CardChoicePurpose.Sacrifice));
                Require(picked.Count >= least && picked.Count <= most && picked.Distinct().Count() == picked.Count && picked.All(id => among.Any(c => c.Id == id)),
                    "Choose among your untapped creatures.");
                foreach (var id in picked) Tap(State.GetCard(id));
                if (RestPayable(picked.Count)) return picked;
                foreach (var id in picked) Untap(State.GetCard(id));
                return null;
            }
            if (creatures.Count > 0)
            {
                // A choice that taps mana sources the rest needs is asked again among creatures that add no mana (always payable from the least).
                var tapped = await TapAsync(creatures) ?? await TapAsync(plain);
                Require(tapped is not null, "The rest of the cost can't be paid with those creatures tapped.");
                cost = TapForManaReduced(cost, tapped!.Count);
            }
        }
        ManaPaid? manaPaid;
        // The picks stay for their part of the cost when the mana can be paid without them; if it can't, they're picked again as they're paid.
        if (AbilityManaUsable(source, payingFor, player.Id, cost, ExtraPicksKept.Of(extraPicks)) is not { } manaUsable)
        {
            _playerCancels++;
            return false;
        }
        if (ability.Waterbend)
        {
            // "Waterbend {N}": artifacts and creatures tapped while paying pay for {1} each (not the source when {T} is also a cost).
            if ((manaPaid = await PayWaterbendAsync(player, source.Id, cost, cost.Generic, ability.Cost.Tap ? source.Id : exclude, manaUsable,
                    UnitUsableFor(source, isAbility: true, ability.IsEquip, ability.Cost.Mana?.XCount > 0, ability.PowerUp, ability.Cost.ExileFaceDown, GainsClassLevel(ability)))) is null) return false;
        }
        else if ((manaPaid = await PayManaTapsAsync(player, source.Id, cost, exclude, manaUsable, UnitUsableFor(source, isAbility: true, ability.IsEquip, ability.Cost.Mana?.XCount > 0, ability.PowerUp, ability.Cost.ExileFaceDown, GainsClassLevel(ability)))) is null) return false;
        int manaTimes = ability.Cost.Tap ? source.ManaMultiplier : 1; // "if you tap a permanent for mana, it produces twice as much", as it is when tapped
        if (ability.Cost.Tap)
        {
            Tap(source);
        }
        if (ability.Cost.UntapSelf) Untap(source);
        if (ability.Cost.RemoveCounters > 0)
            RemoveCountersFrom(source, ability.Cost.RemoveCounterKind, ability.Cost.RemoveCounters);
        if (ability.Cost.RemoveSelfCountersX && x > 0) RemoveCountersFrom(source, ability.Cost.RemoveCounterKind, x);
        if (ability.Cost.ExileSelf) await MoveCardAsync(source.Id, Zone.Exile);
        if (ability.Cost.FromHand && ability.Cost.ExileFaceDown) await ForetellAsync(player.Id, source);
        else if (ability.Cost.FromHand && ability.Cost.Plot) await PlotAsync(player.Id, source);
        else if (ability.Cost.Plot && source.Zone == Zone.Library) await PlotAsync(player.Id, source);
        else if (ability.Cost.FromHand && ability.Cost.ExileFromHand) await MoveCardAsync(source.Id, Zone.Exile);
        else if (ability.Cost.FromHand && ability.Cost.StaysInHand) // only the mana cost (and revealing it, for forecast): the card stays in the hand
        {
            if (ability.Cost.RevealFromHand) Emit(new CardsRevealed(player.Id, new[] { source.Id }));
        }
        else if (ability.Cost.FromHand)
        {
            if (ability.IsCycling)
            {
                player.CycledNamesThisGame.Add(source.Definition.Name); // "if you've cycled a card named ~ ... times this game"
                player.Cycled = (State.TurnNumber, player.CyclesThisTurn(State.TurnNumber) + 1);
            }
            _cycled = ability.IsCycling ? source.Id : null;
            await DiscardCardAsync(player.Id, source.Id, null); // cycling (or channel, reinforce): discard this card
            _cycled = null;
            // "When you cycle this card" (the discarded card's own ability, from wherever it went).
            if (ability.IsCycling)
            {
                foreach (var cycled in source.Definition.Abilities.OfType<TriggeredAbility>().Where(a => a.Trigger == TriggerEvent.Cycled))
                    AddPending(source.Id, cycled, player.Id, new TriggerInfo(source.Id, source.Version, player.Id, x));
                foreach (var (observer, abilities) in Observers())
                    foreach (var cycles in abilities.Where(a => a.Trigger == TriggerEvent.PlayerCycles))
                        AddPending(observer.Id, cycles, observer.Controller, new TriggerInfo(source.Id, source.Version, player.Id));
            }
        }
        if (ability.IsEquip) player.EquipsThisTurn++;
        if (State.ActivePlayer == player.Id && targets.Any(t => IsCreatureOf(t.Target, player.Id))) player.OwnCreatureAbilityActivationsThisTurn++;
        if (source.IsArtifact) player.ArtifactAbilityActivationsThisTurn++;
        (PlayerId Defender, CardId? Planeswalker)? ninjaAttack = null;
        if (ability.Cost.Ninjutsu)
        {
            // Return an unblocked attacker you control to its owner's hand (rule 702.49a); the ninja attacks what it was attacking.
            var unblocked = UnblockedAttackers(player.Id);
            var pick = unblocked.Count == 1 ? new[] { unblocked[0].Attacker } : await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                "Ninjutsu: return an unblocked attacker you control to its owner's hand", source.Id,
                unblocked.Select(a => ViewBuilder.Card(State, a.Attacker, player.Id)).ToList(), 1, 1, CardChoicePurpose.Keep));
            Require(pick.Count == 1 && unblocked.Any(a => a.Attacker == pick[0]), "Choose one of your unblocked attackers.");
            var returned = unblocked.First(a => a.Attacker == pick[0]);
            ninjaAttack = (returned.Defender, returned.Planeswalker);
            await MoveCardAsync(returned.Attacker, Zone.Hand);
        }
        _lastRolledForCost = null;
        _lastDiscardedForCost.Clear();
        _lastExiledForCost.Clear();
        _lastTappedForCost.Clear();
        _lastUnattachedForCost.Clear();
        _lastReturnedForCost.Clear();
        var sacrificed = await PayExtraAsync(player.Id, extraCost, source.Id, picks: extraPicks);
        if (exiledForX is not null)
        {
            Require(exiledForX.All(id => State.GetCard(id) is { Zone: Zone.Battlefield } c && c.Controller == player.Id), "The permanents chosen to exile are no longer there.");
            BeginSimultaneous();
            foreach (var id in exiledForX) await MoveCardAsync(id, Zone.Exile);
            EndSimultaneous();
            _lastExiledForCost.AddRange(exiledForX.Where(id => State.GetCard(id).Zone == Zone.Exile));
        }
        if (ability.OncePerTurn) source.ActivatedThisTurn.Add(action.Index);
        if (ability.OnlyOnce) source.ActivatedEver.Add(action.Index);
        if (ability.PowerUp)
        {
            source.PowerUpActivations[action.Index] = source.PowerUpActivations.GetValueOrDefault(action.Index) + 1;
            player.PowerUpsThisTurn++;
        }
        if (ability.Cost.AddCounters > 0)
        {
            PutCounters(source, ability.Cost.AddCounterKind, ability.Cost.AddCounters, player.Id);
            await ResolvePendingCountersAsync();
        }
        if (ability.Cost.ReturnSelfToHand) await MoveCardAsync(source.Id, Zone.Hand);
        if (ability.Cost.UnattachEquipment)
        {
            var gear = State.Battlefield.Select(State.GetCard).Where(c => c.AttachedTo == source.Id && c.HasSubtype("Equipment")).ToList();
            var pickGear = gear.Count == 1 ? new List<CardId> { gear[0].Id } : (await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                $"{source.Name}: unattach an Equipment", source.Id, gear.Select(c => ViewBuilder.Card(State, c.Id, player.Id)).ToList(), 1, 1, CardChoicePurpose.Keep))).ToList();
            Require(pickGear.Count == 1 && gear.Any(c => c.Id == pickGear[0]), "Choose an Equipment attached to it.");
            NoteUnattached(State.GetCard(pickGear[0]));
            State.GetCard(pickGear[0]).AttachedTo = null;
            _lastUnattachedForCost.Add((pickGear[0], State.GetCard(pickGear[0]).Version));
            Emit(new ChoiceMade(source.Id, $"unattached {State.GetCard(pickGear[0]).Name}"));
        }
        if (ability.Cost.UnattachGranter && ability.GrantedBy is { } unattachedGranter && State.GetCard(unattachedGranter) is { Zone: Zone.Battlefield } unattachedGear
            && unattachedGear.AttachedTo == source.Id)
        {
            NoteUnattached(unattachedGear);
            unattachedGear.AttachedTo = null;
            Emit(new ChoiceMade(source.Id, $"unattached {unattachedGear.Name}"));
        }
        if (ability.Cost.UnattachSelf && source.Zone == Zone.Battlefield && source.AttachedTo is not null)
        {
            NoteUnattached(source);
            source.AttachedTo = null;
            Emit(new ChoiceMade(source.Id, $"unattached {source.Name}"));
        }
        if (ability.Cost.SelfToLibraryBottom) await MoveCardAsync(source.Id, Zone.Library, toBottom: true);
        if (ability.Cost.ExertSelf && source.Zone == Zone.Battlefield)
        {
            Exert(source, player.Id);
        }
        if (ability.Cost.TapGranter && ability.GrantedBy is { } granter)
        {
            Tap(State.GetCard(granter));
        }
        if (ability.Cost.ExileGranter && ability.GrantedBy is { } exiledGranter && State.GetCard(exiledGranter).Zone == Zone.Battlefield)
            await MoveCardAsync(exiledGranter, Zone.Exile);
        if (ability.Cost.SacrificeGranter && ability.GrantedBy is { } sacrificedGranter && State.GetCard(sacrificedGranter).Zone == Zone.Battlefield)
            await SacrificePermanentAsync(sacrificedGranter);
        int loyaltyRemoved = 0;
        if (ability.Cost.Loyalty is { } loyalty)
        {
            UseLoyaltyActivation(source);
            int net = loyalty + LoyaltyCostIncrease(player.Id, source);
            if (net > 0) PutCounters(source, CounterKind.Loyalty, net, player.Id);
            else if (net < 0) RemoveCountersFrom(source, CounterKind.Loyalty, -net);
            loyaltyRemoved = Math.Max(0, -net);
        }
        else if (ability.Cost.LoyaltyX)
        {
            UseLoyaltyActivation(source);
            int net = LoyaltyCostIncrease(player.Id, source) - x;
            if (net > 0) PutCounters(source, CounterKind.Loyalty, net, player.Id);
            else if (net < 0) RemoveCountersFrom(source, CounterKind.Loyalty, -net);
            loyaltyRemoved = Math.Max(0, -net);
        }
        // "If this ability has been activated four or more times this turn": every activation counts, resolved or not.
        source.ActivationsThisTurn[action.Index] = source.ActivationsThisTurn.GetValueOrDefault(action.Index) + 1;
        if (ability.Cost.SacrificeSelf)
        {
            if (source.Zone == Zone.Graveyard && ability.Cost.BottomFromGraveyard) await MoveCardAsync(source.Id, Zone.Library, toBottom: true); // "Put this card from your graveyard on the bottom of your library"
            else if (source.Zone == Zone.Graveyard) await MoveCardAsync(source.Id, Zone.Exile); // "Exile this card from your graveyard"
            else await SacrificePermanentAsync(source.Id);
        }

        if (ability.SpecialAction)
        {
            await ApplyResolutionAsync(new AbilityOnStack(source.Id, ability, player.Id, targets) { X = x, SourceVersion = source.Version }, ability, source);
            return true;
        }
        Emit(new AbilityActivated(player.Id, source.Id, ability.Text));
        var item = new AbilityOnStack(source.Id, ability, player.Id, targets)
        {
            ReturnedForCost = _lastReturnedForCost.ToList(), X = x, SacrificedForCost = sacrificed, SourceVersion = source.Version, DiscardedForCost = _lastDiscardedForCost.ToList(), ExiledForCost = _lastExiledForCost.ToList(), TappedForCost = _lastTappedForCost.ToList(), UnattachedForCost = _lastUnattachedForCost.ToList(), Division = division,
            AbilityIndex = action.Index, SourceTransforms = source.TransformCount, NinjutsuAttack = ninjaAttack, Rolled = _lastRolledForCost, TreasureManaSpent = manaPaid?.SpecialSpent.Count(u => u.FromTreasure) ?? 0,
        };
        if (IsManaAbility(ability))
        {
            if (ability.Exhaust) NoteExhaustActivated(player.Id, source, null);
            if (ability.Cost.Tap) Emit(new TappedForMana(player.Id, source.Id));
            int logBefore = _log.Count;
            // A land tapped for mana while its mana is replaced by one {B} (Game.Effects ApplyAsync).
            var blackBefore = (_blackInsteadOf, _blackInsteadAdded);
            if (ability.Cost.Tap && source.ProducesBlackInstead) (_blackInsteadOf, _blackInsteadAdded) = (source.Id, false);
            var poolsBefore = manaTimes > 1 ? State.Players.Select(p => (p, p.ManaPool.Clone())).ToList() : null;
            // A land tapped for two or more mana while that is replaced by one {C}: what the ability adds is checked once it's done.
            var dampenedBefore = ability.Cost.Tap && source.ProducesColorlessIfTwoOrMore ? player.ManaPool.Clone() : null;
            try { await ApplyResolutionAsync(item, ability, source); } // mana abilities don't use the stack (rule 605.3b)
            finally { (_blackInsteadOf, _blackInsteadAdded) = blackBefore; }
            if (dampenedBefore is not null && player.ManaPool.ReplaceAddedSinceWithOne(dampenedBefore, ManaType.Colorless, source.Id))
            {
                Emit(new ManaAdded(player.Id, ManaType.Colorless, source.Id));
                ManaPoolChanged();
            }
            // "If you tap a permanent for mana, it produces twice as much of that mana instead": the same mana again, with its restrictions.
            foreach (var (producer, before) in poolsBefore ?? new())
                foreach (var type in producer.ManaPool.MultiplyAddedSince(before, manaTimes)) Emit(new ManaAdded(producer.Id, type, source.Id));
            QueueCopyForManaSpent(manaPaid, item);
            if (ability.Cost.Tap && _log.Skip(logBefore).OfType<ManaAdded>().Any(m => m.Source == source.Id && m.Type == ManaType.Colorless)) AddExtraColorless(player, source);
            return true;
        }
        PushStack(item);
        QueueCopyForManaSpent(manaPaid, (AbilityOnStack)State.Stack[^1]);
        if (ability.Exhaust) NoteExhaustActivated(player.Id, source, State.Stack[^1].Id);
        if (ability.Boast) NoteBoast(player.Id, source);
        // "Whenever you activate a ninjutsu ability".
        if (ability.Cost.Ninjutsu)
            foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller == player.Id).ToList())
                foreach (var watching in abilities.Where(a => a.Trigger == TriggerEvent.YouActivateNinjutsu))
                    AddPending(observer.Id, watching, player.Id, new TriggerInfo(source.Id, source.Version, player.Id));
        // "Whenever you activate a power-up ability".
        if (ability.PowerUp)
            foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller == player.Id).ToList())
                foreach (var watching in abilities.Where(a => a.Trigger == TriggerEvent.YouActivatePowerUp))
                    AddPending(observer.Id, watching, player.Id, new TriggerInfo(source.Id, source.Version, player.Id));
        if (IsEmbalmOrEternalize(ability))
            foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller == player.Id).ToList())
                foreach (var watching in abilities.Where(a => a.Trigger == TriggerEvent.YouActivateEmbalmOrEternalize))
                    AddPending(observer.Id, watching, player.Id, new TriggerInfo(source.Id, source.Version, player.Id));
        // "Whenever you activate this creature's outlast ability".
        if (ability.Outlast)
            foreach (var watching in Observers().Where(o => o.Card.Id == source.Id && o.Card.Controller == player.Id).SelectMany(o => o.Abilities)
                         .Where(a => a.Trigger == TriggerEvent.YouActivateThisOutlast).ToList())
                AddPending(source.Id, watching, player.Id, new TriggerInfo(source.Id, source.Version, player.Id));
        // "Whenever an opponent activates an ability of [a permanent] that isn't a mana ability" / "whenever you activate an ability".
        if (source.Zone == Zone.Battlefield)
            foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller != player.Id))
                foreach (var watching in abilities.Where(a => a.Trigger == TriggerEvent.OpponentActivatesAbility))
                    if (Matches((watching.Filter ?? ObjectFilter.Anything) with { Controller = ControllerFilter.Any }, source, source.Controller, observer, observer.Controller))
                        AddPending(observer.Id, watching, observer.Controller, new TriggerInfo(source.Id, source.Version, player.Id));
        foreach (var (observer, abilities) in Observers())
            foreach (var watching in abilities.Where(a => a.Trigger == TriggerEvent.PlayerActivatesAbility
                         && (a.Filter is not { } ofAny || Matches(ofAny with { Controller = ControllerFilter.Any }, source, player.Id, observer, observer.Controller, lastKnown: source.Zone is not (Zone.Battlefield or Zone.Stack)))))
                AddPending(observer.Id, watching, observer.Controller, new TriggerInfo(source.Id, source.Version, player.Id));
        foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller == player.Id))
            foreach (var watching in abilities.Where(a => a.Trigger == TriggerEvent.YouActivateNonManaAbility
                         // "An ability of an artifact" (as it last existed, when the cost made it leave).
                         && (a.Filter is not { } ofSource || Matches(ofSource with { Controller = ControllerFilter.Any }, source, player.Id, observer, observer.Controller, lastKnown: source.Zone is not (Zone.Battlefield or Zone.Stack)))
                         && (!a.ActivatedTargetsCreatureOrPlayer || State.Stack[^1].Targets.Any(t => t.Target.Player is not null
                             || t.Target.Card is { } tc && State.GetCard(tc) is { Zone: Zone.Battlefield, IsCreature: true }))))
                AddPending(observer.Id, watching, observer.Controller, new TriggerInfo(source.Id, source.Version, player.Id, State.Stack[^1].Id));
        QueueEquippedAbilityActivated(source, player.Id, State.Stack[^1].Id);
        // "Whenever you / an opponent activates a loyalty ability" (amount: the loyalty counters removed to activate it).
        if (ability.Cost.Loyalty is not null || ability.Cost.LoyaltyX)
        {
            player.ActivatedLoyaltyThisTurn = true;
            int removed = loyaltyRemoved;
            foreach (var (observer, abilities) in Observers())
                foreach (var watching in abilities.Where(a => a.Trigger == (observer.Controller == player.Id ? TriggerEvent.YouActivateLoyaltyAbility
                             : State.OpponentsOf(observer.Controller).Contains(player.Id) ? TriggerEvent.OpponentActivatesLoyaltyAbility : (TriggerEvent)(-1))))
                    AddPending(observer.Id, watching, observer.Controller, new TriggerInfo(source.Id, source.Version, player.Id, removed));
        }
        return true;
    }

    /// <summary>An activated ability that only adds mana and has no targets (rule 605.1a).</summary>
    private static bool IsManaAbility(ActivatedAbility ability) => IsManaAbilityOf(ability);

    /// <summary>"Planeswalkers' loyalty abilities you activate cost an additional [+1] to activate": the loyalty added on top of a
    /// planeswalker's loyalty cost, combined with it into one total cost (rule 601.2f).</summary>
    private int LoyaltyCostIncrease(PlayerId player, Card source) =>
        !source.Is(CardType.Planeswalker) ? 0
            : State.PermanentsControlledBy(player).Where(c => c.HasTextAbilities).Sum(c => c.Definition.LoyaltyAbilitiesCostExtra);

    private bool Payable(PlayerId player, ManaCost cost, CardId? exclude, ManaPayment.OptionUsable? usable = null) =>
        LifeAffordable(player, cost).Any(m => m.Variants().Any(v => ManaPayment.FindPlan(State, player, v, exclude, usable) is not null));

    /// <summary>Which restricted mana in the pool can pay for a spell (or an ability of <paramref name="use"/>).</summary>
    private Func<ManaUnit, bool> UnitUsableFor(Card? use, bool isAbility, bool isEquip = false, bool costHasX = false, bool isPowerUp = false, bool isForetell = false, bool isClassLevel = false) => unit =>
        !isAbility && use is not null && use.Definition.SpendOnlyCreatureManaToCast && !unit.FromCreature ? false // "spend only mana produced by creatures to cast this spell"
        : !isAbility && use is not null && use.Definition.SpendOnlyBasicLandManaToCast && !unit.FromBasicLand ? false // "… produced by basic lands …"
        : unit.XCostsOnly ? costHasX
        : unit.AbilitiesOnly && !isAbility ? false
        : unit.NotForSpellsFromHand && !isAbility && use is not null && (use.Zone == Zone.Hand || (use.Zone == Zone.Stack && use.CastFromHand)) ? false
        : unit.OnlyFor is not { } only
        || (isAbility && isEquip && unit.EquipOnly)
        || (isForetell && unit.ForForetell)
        || (isClassLevel && unit.ForClassLevels)
        || (isAbility && isPowerUp && unit.PowerUpOnly)
        || (isAbility && unit.AnyAbility)
        || (use is not null && (!isAbility || (unit.AbilitiesToo && !unit.EquipOnly)) && Matches(only with { Controller = ControllerFilter.Any }, use, use.Controller, null, use.Controller));

    /// <summary>A Class's ability to gain a level (rule 716.2a).</summary>
    private static bool GainsClassLevel(ActivatedAbility ability) => ability.Effects is [BecomeClassLevel];

    /// <summary>Which mana abilities can pay for a spell (or an ability of <paramref name="use"/>): restricted mana only for what it allows.</summary>
    private ManaPayment.OptionUsable UsableFor(Card? use, bool isAbility, bool isEquip = false, bool costHasX = false, bool isPowerUp = false, bool isForetell = false, bool isClassLevel = false) => (source, option) =>
        !isAbility && use is not null && use.Definition.SpendOnlyCreatureManaToCast && !source.IsCreature ? false
        : !isAbility && use is not null && use.Definition.SpendOnlyBasicLandManaToCast && !(source.Is(CardType.Land) && (source.Supertypes & Supertype.Basic) != 0) ? false
        : option.XCostsOnly ? costHasX
        : option.AbilitiesOnly && !isAbility ? false
        : option.OnlyFor is not { } only
        || (isAbility && isEquip && option.EquipOnly)
        || (isForetell && option.ForForetell)
        || (isClassLevel && option.ForClassLevels)
        || (isAbility && isPowerUp && option.PowerUpOnly)
        || (isAbility && option.AnyAbility)
        || (use is not null && (!isAbility || (option.AbilitiesToo && !option.EquipOnly))
            && Matches(only with { Controller = ControllerFilter.Any }, use, use.Controller, source, source.Controller));

    /// <summary>
    /// "Add N mana in any combination of …": the player picks one of the combinations, or, when they are too many for a list, how much
    /// of each type.
    /// </summary>
    private async Task<IReadOnlyList<ManaType>> ChooseCombinationAsync(PlayerId playerId, Card source, ManaOption option)
    {
        if (option.CombinationCount <= ManaOption.MostListedCombinations)
        {
            var combinations = option.Combinations().ToList();
            int pick = await ControllerOf(playerId).ChooseOptionAsync(ViewFor(playerId), new OptionRequest($"{source.Name}: choose the mana to add", source.Id,
                combinations.Select(c => string.Concat(c.Select(t => $"{{{t.ToSymbol()}}}"))).ToList(), OptionKind.Other));
            Require(pick >= 0 && pick < combinations.Count, "Choose one of the combinations.");
            return combinations[pick];
        }
        var types = option.Types.Distinct().OrderBy(t => t).ToList();
        var mana = new List<ManaType>();
        for (int i = 0; i < types.Count; i++)
        {
            int left = option.Amount - mana.Count;
            int n = left;
            if (left > 0 && i < types.Count - 1)
            {
                n = await ControllerOf(playerId).ChooseNumberAsync(ViewFor(playerId),
                    new NumberRequest($"{source.Name}: how much of the {left} mana is {{{types[i].ToSymbol()}}}?", source.Id, 0, left));
                Require(n >= 0 && n <= left, $"Choose between 0 and {left}.");
            }
            mana.AddRange(Enumerable.Repeat(types[i], n));
        }
        return mana;
    }

    private int MaxAffordableX(PlayerId player, ManaCost cost, CardId? exclude)
    {
        int x = 0;
        while (x < 99 && Payable(player, cost.WithX(x + 1), exclude)) x++;
        return x;
    }

    /// <summary>The largest X an ability's mana cost can be paid with, what the rest of its cost needs kept back.</summary>
    private int MaxAffordableX(Card source, ActivatedAbility ability, PlayerId player, ManaCost cost)
    {
        int x = 0;
        while (x < 99 && AbilityManaUsable(source, ability, player, cost.WithX(x + 1)) is not null) x++;
        return x;
    }

    /// <summary>"When you play a card this way": a card played from exile with such an ability triggers it.</summary>
    private async Task NoteExilePlayAsync(Card card, PlayerId player)
    {
        if (card.Zone != Zone.Exile) return;
        var groups = State.PlayableFromExile.Where(p => p.Card == card.Id && p.Version == card.Version && p.Player == player && p.Group != 0).Select(p => p.Group).Distinct().ToList();
        // One card in several groups ("for each nonland card type, a spell of that type"): its caster chooses the permission it uses.
        if (groups.Count > 1 && State.PlayableFromExile.FirstOrDefault(p => p.Card == card.Id && p.Version == card.Version && p.GroupLabel is not null) is not null)
        {
            var labels = groups.Select(g => State.PlayableFromExile.First(p => p.Card == card.Id && p.Group == g).GroupLabel ?? g.ToString()).ToList();
            int i = await ControllerOf(player).ChooseOptionAsync(ViewFor(player), new OptionRequest($"{card.Name}: which permission does it use?", card.Id, labels, OptionKind.Other));
            groups = new List<int> { groups[Math.Clamp(i, 0, groups.Count - 1)] };
        }
        foreach (var used in groups)
        {
            // "Up to two of those cards": the others stay playable until the last allowed one is played.
            if (_playGroupUsesLeft.TryGetValue(used, out int usesLeft) && usesLeft > 1) { _playGroupUsesLeft[used] = usesLeft - 1; continue; }
            State.PlayableFromExile.RemoveAll(p => p.Group == used && p.Card != card.Id);
            _usedPlayGroups.Add(used);
        }
        foreach (var entry in State.PlayableFromExile.Where(p => p.Card == card.Id && p.Version == card.Version && p.Player == player && p.WhenPlayed is not null).ToList())
            _pendingTriggers.Add(new PendingTrigger(entry.WhenPlayed!.Value.Source, entry.WhenPlayed.Value.Ability, player));
    }

    /// <summary>The life an extra cost has its player pay.</summary>
    private int LifeToPay(ExtraCost extra, PlayerId player) =>
        extra.PayLife + (extra.LifeFromCommanderColors ? CommanderColorCount(player) : 0) + (extra.LifeFromHandSize ? State.GetPlayer(player).Hand.Count : 0);

    /// <summary>The number of colors in a player's commanders' color identity (none without a commander).</summary>
    private int CommanderColorCount(PlayerId player) =>
        State.Cards.Values.Where(c => c.IsCommanderCard && c.Owner == player).SelectMany(c => c.Definition.ColorIdentity).Distinct().Count();

    /// <summary>Whether the cards can be matched one-to-one to the filters ("a Swamp and a Forest"), each card used once.</summary>
    private bool CoversEachOnce(List<CardId> cards, IReadOnlyList<ObjectFilter> filters, PlayerId player, CardId source)
    {
        bool Assign(int i, HashSet<CardId> used)
        {
            if (i == filters.Count) return true;
            foreach (var id in cards.Where(id => !used.Contains(id) && Matches(filters[i] with { Controller = ControllerFilter.Any }, State.GetCard(id), player, State.GetCard(source), player)))
            {
                used.Add(id);
                if (Assign(i + 1, used)) return true;
                used.Remove(id);
            }
            return false;
        }
        return Assign(0, new HashSet<CardId>());
    }

    /// <summary>The cards in exile an opponent of the player owns (what a processor's cost can put into their owners' graveyards).</summary>
    private List<Card> OpponentsExiledCards(PlayerId player) =>
        State.OpponentsOf(player).SelectMany(o => State.GetPlayer(o).Exile).Select(State.GetCard).Where(c => c.Zone == Zone.Exile).ToList();

    /// <summary>Whether discard / sacrifice / life costs can be paid (the source itself can't pay them).</summary>
    /// <summary>A cost of "half the [filter] you control, rounded up" as a number, counted now.</summary>
    private ExtraCost? ResolvedExtra(PlayerId playerId, ExtraCost? extra, CardId source) =>
        extra is { SacrificeHalfRoundedUp: true, Sacrifice: { } halfOf }
            ? extra with { SacrificeHalfRoundedUp = false, SacrificeCount = (State.PermanentsControlledBy(playerId).Count(c => Matches(halfOf, c, playerId, State.GetCard(source), playerId)) + 1) / 2 }
            : extra;

    /// <summary>A cost with {T} that also taps permanents ("{T}, tap an untapped artifact you control"): the source is tapped by {T},
    /// so it can't count among the others (rule 602.2b: each part of the cost is paid separately).</summary>
    private static ExtraCost? TapsOthers(AbilityCost cost, ExtraCost? extra) =>
        cost.Tap && extra?.TapCreatures is { Other: false } filter ? extra with { TapCreatures = filter with { Other = true } } : extra;

    private bool CanPayExtra(PlayerId playerId, ExtraCost? extra, CardId source)
    {
        extra = ResolvedExtra(playerId, extra, source);
        if (extra is null) return true;
        var player = State.GetPlayer(playerId);
        if (extra.GetPoison > 0 && PoisonBanned(playerId)) return false; // a player who can't get poison counters can't pay them (rule 118.3)
        if (extra.OpponentGainsLife > 0 && State.OpponentsOf(playerId).All(CantGainLife)) return false; // rule 119.7
        if (player.Hand.Count(id => id != source && DiscardableFor(extra, id, playerId, source)) < extra.Discard) return false;
        if (extra.DiscardIncluding is not null && !player.Hand.Any(id => id != source && DiscardIncludes(extra, id, playerId, source))) return false;
        if (extra.DiscardDifferentNames && player.Hand.Where(id => id != source && DiscardableFor(extra, id, playerId, source))
                .Select(id => State.GetCard(id).Name).Distinct().Count() < extra.Discard) return false;
        if (extra.DiscardSameName && !player.Hand.Any(id => id != source && DiscardableFor(extra, id, playerId, source) && SameNameInHand(playerId, extra, source, id).Count >= extra.Discard)) return false;
        if (extra.ExileSpell is { } spellFilter && ExilableSpells(playerId, spellFilter, source).Count == 0) return false;
        int life = LifeToPay(extra, playerId);
        if (life > player.Life || (life > 0 && (player.CantLoseLifeNow(State.TurnNumber) || (State.CostsCantTakeLife && !_effectCost)))) return false; // rule 119.8
        if (ExilableFromGraveyard(player, extra, source).Count < extra.ExileFromGraveyard) return false;
        if (extra.CollectEvidence > 0 && ExilableFromGraveyard(player, extra, source).Sum(id => State.GetCard(id).ManaValue) < extra.CollectEvidence) return false;
        if (extra.ExileBlackSymbols > 0 && ExilableFromGraveyard(player, extra, source).Sum(id => BlackSymbols(State.GetCard(id))) < extra.ExileBlackSymbols) return false;
        if (extra.ExileCardTypes > 0 && CardTypesAmong(ExilableFromGraveyard(player, extra, source)) < extra.ExileCardTypes) return false;
        if (extra.ReturnExiledWithSource is { } exiledFilter && !ExiledWith(State.GetCard(source), exiledFilter).Any()) return false;
        if (extra.ProcessOpponentsExiled && OpponentsExiledCards(playerId).Count() < Math.Max(1, extra.ProcessCount)) return false;
        if (extra.RevealChosenPlayer && State.GetCard(source).ChosenPlayer is null) return false;
        if (extra.Sacrifice is { } filter && SacrificeCandidates(playerId, filter, source).Count < extra.SacrificeCount) return false;
        if (extra.SacrificeDifferentNames && extra.Sacrifice is { } namedFilter
            && SacrificeCandidates(playerId, namedFilter, source).Select(c => c.Name).Distinct().Count() < extra.SacrificeCount) return false;
        if (extra.SacrificeEachOf is { } eachOf && extra.Sacrifice is { } eachFilter
            && !CoversEachOnce(SacrificeCandidates(playerId, eachFilter, source).Select(c => c.Id).ToList(), eachOf, playerId, source)) return false;
        if (extra.ReturnToHand is { } returnFilter && ReturnCandidates(playerId, returnFilter, source, extra.ReturnToHandExcept, extra.ReturnToHandBeam).Count < extra.ReturnToHandCount) return false;
        if (extra.Behold is { } beholdFilter && BeholdCandidates(playerId, beholdFilter, source, extra.BeholdWarpedExile).Count < extra.BeholdCount) return false;
        if (extra.BeholdChooseType && BeholdTypeOptions(playerId, extra, source).Count == 0) return false;
        if (extra.TapCreatures is { } tapFilter && TapCandidates(playerId, tapFilter, source).Count < extra.TapCount) return false;
        if (extra.CrewPower > 0 && TapCandidates(playerId, new ObjectFilter(CardType.Creature, Other: true), source).Where(c => CanTapToCrew(extra, c)).Sum(c => TappingPower(extra, c)) < extra.CrewPower) return false;
        if (extra.RemoveCountersFromYourCreatures > 0 && extra.RemoveCountersFromOne
            && !CounterHolders(playerId, extra, source).Any(c => RemovableCounters(c, extra) >= extra.RemoveCountersFromYourCreatures)) return false;
        if (extra.RemoveCountersFromYourCreatures > 0
            && (extra.RemoveCountersFromDifferent
                ? CounterHolders(playerId, extra, source).Count(c => RemovableCounters(c, extra) > 0)
                : CounterHolders(playerId, extra, source).Sum(c => RemovableCounters(c, extra))) < extra.RemoveCountersFromYourCreatures) return false;
        if (extra.Mill > player.Library.Count) return false;
        if (extra.Forage && ForageWays(playerId, extra, source).Count == 0) return false;
        if (extra.Blight > 0 && BlightCandidates(playerId).Count == 0) return false;
        if (extra.Energy > player.Energy) return false; // rule 107.14
        if (extra.ExileFromHand is not null && ExilableFromHand(playerId, extra, source).Count < extra.ExileFromHandCount) return false;
        if (extra.RevealFromHand is { } revealing && RevealableFromHand(playerId, revealing, source).Count < extra.RevealFromHandCount) return false;
        if (extra.ExileYouControl is { } exileFilter && ExilablePermanents(playerId, exileFilter, source).Count < extra.ExileYouControlCount) return false;
        if (extra is { ExileYouControl: { } exileAny, ExileYouControlEachOf: { } exileEach }
            && !CoversEachOnce(ExilablePermanents(playerId, exileAny, source).Select(c => c.Id).ToList(), exileEach, playerId, source)) return false;
        if (extra.Craft is { } craft && !CraftPayable(playerId, craft, source)) return false;
        return true;
    }

    /// <summary>What can be exiled as craft materials: other permanents you control and cards in your graveyard that match (rule 702.167b).</summary>
    private List<CardId> CraftCandidates(PlayerId player, CraftMaterials craft, CardId source)
    {
        bool Fits(Card c) => craft.EachOf is { } each
            ? each.Any(f => Matches(f with { Controller = ControllerFilter.Any }, c, player, State.GetCard(source), player))
            : Matches(craft.Filter with { Controller = ControllerFilter.Any }, c, player, State.GetCard(source), player);
        return State.PermanentsControlledBy(player).Where(c => c.Id != source && Fits(c)).Select(c => c.Id)
            .Concat(State.GetPlayer(player).Graveyard.Where(id => id != source && Fits(State.GetCard(id)))).ToList();
    }

    /// <summary>Whether these objects pay the craft materials.</summary>
    private bool CraftPaidBy(PlayerId player, CraftMaterials craft, CardId source, IReadOnlyList<CardId> chosen, List<CardId> candidates)
    {
        if (chosen.Distinct().Count() != chosen.Count || !chosen.All(candidates.Contains)) return false;
        if (craft.EachOf is { } each) return chosen.Count == each.Count && CoversEachOnce(chosen.ToList(), each, player, source);
        if (craft.OrMore ? chosen.Count < craft.Count : chosen.Count != craft.Count) return false;
        return !craft.ShareCardType || SharedCardType(chosen) != CardType.None;
    }

    /// <summary>The card types every one of these objects has.</summary>
    private CardType SharedCardType(IEnumerable<CardId> ids) =>
        ids.Select(id => State.GetCard(id).Types).Aggregate((CardType)~0, (acc, t) => acc & t)
        & (CardType.Artifact | CardType.Battle | CardType.Creature | CardType.Enchantment | CardType.Instant | CardType.Land | CardType.Planeswalker | CardType.Sorcery | CardType.Kindred);

    private bool CraftPayable(PlayerId player, CraftMaterials craft, CardId source)
    {
        var candidates = CraftCandidates(player, craft, source);
        if (craft.EachOf is { } each) return candidates.Count >= each.Count && CoversEachOnce(candidates, each, player, source);
        if (!craft.ShareCardType) return candidates.Count >= craft.Count;
        return Enum.GetValues<CardType>().Where(t => t != CardType.None)
            .Any(t => candidates.Count(id => State.GetCard(id).Is(t)) >= craft.Count);
    }

    /// <summary>The creatures a player can blight: those they control that -1/-1 counters can be put on (the source too).</summary>
    private List<Card> BlightCandidates(PlayerId player) =>
        State.PermanentsControlledBy(player).Where(c => c.IsCreature && CanHaveMinusCountersPut(c)).ToList();

    private static readonly ObjectFilter Food = new(CardType.Artifact, Subtype: "Food");

    /// <summary>
    /// The ways a player can forage now (rule 701.61a): false to exile three cards from their graveyard, true to sacrifice a
    /// Food; beside the cost's other parts, which take their own cards first.
    /// </summary>
    private List<bool> ForageWays(PlayerId playerId, ExtraCost extra, CardId source)
    {
        var ways = new List<bool>();
        if (State.GetPlayer(playerId).Graveyard.Count(id => id != source) >= extra.ExileFromGraveyard + 3) ways.Add(false);
        if (extra.Sacrifice is null && SacrificeCandidates(playerId, Food, source).Count > 0) ways.Add(true);
        return ways;
    }

    /// <summary>A forage cost as the way the player chose: three more cards to exile, or a Food to sacrifice.</summary>
    private static ExtraCost Foraging(ExtraCost extra, bool sacrificeFood) => sacrificeFood
        ? extra with { Forage = false, Sacrifice = Food, SacrificeCount = 1 }
        : extra with { Forage = false, ExileFromGraveyard = extra.ExileFromGraveyard + 3, ExileFromGraveyardFilter = null };

    /// <summary>Which way a player forages: asked when both are possible.</summary>
    private async Task<bool> ChooseForageWayAsync(PlayerId playerId, ExtraCost extra, CardId source)
    {
        var ways = ForageWays(playerId, extra, source);
        Require(ways.Count > 0, "You can't forage.");
        if (ways.Count == 1) return ways[0];
        var labels = ways.Select(w => w ? "Sacrifice a Food" : "Exile three cards from your graveyard").ToList();
        int pick = await ControllerOf(playerId).ChooseOptionAsync(ViewFor(playerId), new OptionRequest("Forage", source, labels, OptionKind.Other));
        Require(pick >= 0 && pick < ways.Count, "Choose how to forage.");
        return ways[pick];
    }

    /// <summary>The cards in a graveyard that can be exiled to pay a cost (other than the source, which may be in it); only matching ones when it names a kind.</summary>
    /// <summary>The black mana symbols in a card's mana cost (hybrid and Phyrexian black symbols count).</summary>
    private static int BlackSymbols(Card card) =>
        System.Text.RegularExpressions.Regex.Matches(card.Definition.ManaCost.ToString(), @"\{[^}]*B[^}]*\}").Count;

    private List<CardId> ExilableFromGraveyard(Player player, ExtraCost extra, CardId source)
    {
        var cards = player.Graveyard.Where(id => id != source && (extra.ExileFromGraveyardFilter is not { } filter
            || Matches(filter with { Controller = ControllerFilter.Any }, State.GetCard(id), player.Id, State.GetCard(source), player.Id))).ToList();
        // The graveyard keeps the order cards were put into it; the last one is on top (rule 404.2).
        return extra.ExileTopmostFromGraveyard && cards.Count > 1 ? new List<CardId> { cards[^1] } : cards;
    }

    /// <summary>Whether a card in hand can be discarded to pay the cost ("discard a legendary card with the same name as …").</summary>
    private bool DiscardableFor(ExtraCost extra, CardId card, PlayerId player, CardId source) =>
        extra.DiscardFilter is not { } filter || Matches(filter with { Controller = ControllerFilter.Any }, State.GetCard(card), player, State.GetCard(source), player);

    /// <summary>The permanents a "remove counters" cost may take counters from: creatures you control, or those matching the cost's filter.</summary>
    private static int RemovableCounters(Card card, ExtraCost extra) =>
        extra.RemoveCountersKind is { } kind ? card.CounterCount(kind)
        : extra.RemoveCounterKinds is { } kinds ? kinds.Sum(card.CounterCount) : card.Counters.Values.Sum();

    private List<Card> CounterHolders(PlayerId player, ExtraCost extra, CardId source) =>
        State.PermanentsControlledBy(player).Where(c => extra.RemoveCountersFrom is { } filter
            ? Matches(filter with { Controller = ControllerFilter.Any }, c, player, State.GetCard(source), player) : c.IsCreature)
            .Concat(extra.RemoveCountersAlsoFromSuspended ? State.GetPlayer(player).Exile.Select(State.GetCard).Where(c => c.Suspended) : Enumerable.Empty<Card>()).ToList();

    /// <summary>"Can't crew Vehicles": such a creature isn't tapped for a crew cost (saddle and teamwork aren't crewing).</summary>
    private static bool CanTapToCrew(ExtraCost extra, Card c) => extra.CrewPower <= 0 || extra.Saddle || extra.Teamwork || !c.Has(Keyword.CantCrew);

    private List<Card> TapCandidates(PlayerId player, ObjectFilter filter, CardId source)
    {
        var sourceCard = State.GetCard(source);
        return State.PermanentsControlledBy(player)
            .Where(c => !c.Tapped && Matches(filter with { Controller = ControllerFilter.Any }, c, player, sourceCard, player)).ToList();
    }

    private List<Card> ReturnCandidates(PlayerId player, ObjectFilter filter, CardId source, CardId? except = null, bool beam = false) =>
        State.PermanentsControlledBy(player).Where(c => c.Id != except && !(beam && c.Has(Keyword.CantBeBeamedUp)) && Matches(filter with { Controller = ControllerFilter.Any }, c, player, State.GetCard(source), player)).ToList();

    private List<Card> SacrificeCandidates(PlayerId player, ObjectFilter filter, CardId source)
    {
        var sourceCard = State.GetCard(source);
        var any = filter with { Controller = ControllerFilter.Any };
        return State.PermanentsControlledBy(player).Where(c => Matches(any, c, player, sourceCard, player) && CanBeSacrificedForCost(c, player)).ToList();
    }

    /// <summary>The cards an additional cost's choices name (exile, tap, discard, return, sacrifice), chosen before anything is paid.</summary>
    private sealed record ExtraPicks(IReadOnlyDictionary<ExtraChoice, IReadOnlyList<CardId>> Chosen)
    {
        /// <summary>The way chosen for a forage cost (true: sacrifice a Food).</summary>
        public bool? ForageSacrifices { get; init; }
    }

    /// <summary>What the last behold cost chose or revealed.</summary>
    private readonly List<CardId> _lastBeheld = new();

    private enum ExtraChoice { Exile, Tap, Discard, Return, Sacrifice, Behold, Blight, ExileFromHand, ExilePermanent, Craft, RevealFromHand, ExileSpell }

    /// <summary>The permanents a player may exile for "exile a creature you control" (not the source).</summary>
    private List<Card> ExilablePermanents(PlayerId player, ObjectFilter filter, CardId source) =>
        State.PermanentsControlledBy(player).Where(c => c.Id != source && Matches(filter with { Controller = ControllerFilter.Any }, c, player, State.GetCard(source), player)).ToList();

    /// <summary>What a player may behold: a matching permanent they control or a matching card in their hand (not the source).</summary>
    /// <summary>The creature type chosen for "choose a creature type and behold N of that type", by the spell paying it.</summary>
    private readonly Dictionary<CardId, string> _beholdType = new();

    /// <summary>The creature types with enough beholdable objects of that type to pay the cost.</summary>
    private List<string> BeholdTypeOptions(PlayerId player, ExtraCost extra, CardId source)
    {
        var candidates = BeholdCandidates(player, extra.Behold ?? new ObjectFilter(CardType.Creature), source);
        return CreatureTypeOptions(player).Where(t => candidates.Count(c => c.HasSubtype(t)) >= extra.BeholdCount).ToList();
    }

    private async Task ChooseBeholdTypeAsync(PlayerId player, ExtraCost extra, CardId source)
    {
        var types = BeholdTypeOptions(player, extra, source);
        if (types.Count == 0) return;
        int i = await ControllerOf(player).ChooseOptionAsync(ViewFor(player), new OptionRequest($"{State.GetCard(source).Name}: choose a creature type", source, types, OptionKind.CreatureType));
        Require(i >= 0 && i < types.Count, "Choose one of the creature types.");
        _beholdType[source] = types[i];
        Emit(new ChoiceMade(source, types[i]));
    }

    private List<Card> BeholdCandidates(PlayerId player, ObjectFilter filter, CardId source, bool warpedExile = false) =>
        State.PermanentsControlledBy(player).Concat(warpedExile
                ? State.GetPlayer(player).Exile.Select(State.GetCard).Where(c => c.WarpedInExile)
                : State.GetPlayer(player).Hand.Where(id => id != source).Select(State.GetCard))
            .Where(c => Matches(filter with { Controller = ControllerFilter.Any }, c, player, State.GetCard(source), player)).ToList();

    /// <summary>
    /// The question an additional cost asks for one kind of choice, with the check an answer must pass; null when the
    /// cost has no such choice (or nothing to choose between).
    /// </summary>
    private (CardChoiceRequest Request, Func<IReadOnlyList<CardId>, bool> Valid, string Error)? ExtraChoiceFor(PlayerId playerId, ExtraCost extra, CardId source, ExtraChoice kind)
    {
        extra = ResolvedExtra(playerId, extra, source)!;
        var player = State.GetPlayer(playerId);
        List<CardView> Views(IEnumerable<CardId> ids, bool reveal = false) => ids.Select(id => ViewBuilder.Card(State, id, playerId, reveal)).ToList();
        static bool Distinct(IReadOnlyList<CardId> ids) => ids.Distinct().Count() == ids.Count;
        switch (kind)
        {
            case ExtraChoice.Exile when extra.ExileBlackSymbols > 0:
            {
                // "Exile any number of black cards … with fifteen or more black mana symbols among their mana costs."
                var cards = ExilableFromGraveyard(player, extra, source);
                return (new CardChoiceRequest($"Exile cards from your graveyard with {extra.ExileBlackSymbols} or more black mana symbols among their mana costs",
                        source, Views(cards), 1, cards.Count, CardChoicePurpose.Sacrifice),
                    c => Distinct(c) && c.All(cards.Contains) && c.Sum(id => BlackSymbols(State.GetCard(id))) >= extra.ExileBlackSymbols,
                    $"Exile cards with {extra.ExileBlackSymbols} or more black mana symbols.");
            }
            case ExtraChoice.Exile when extra.ExileCardTypes > 0:
            {
                var cards = ExilableFromGraveyard(player, extra, source);
                return (new CardChoiceRequest($"Exile cards from your graveyard with {extra.ExileCardTypes} or more card types among them",
                        source, Views(cards), 1, cards.Count, CardChoicePurpose.Sacrifice),
                    c => Distinct(c) && c.All(cards.Contains) && CardTypesAmong(c) >= extra.ExileCardTypes,
                    $"Exile cards with {extra.ExileCardTypes} or more card types among them.");
            }
            case ExtraChoice.Exile when extra.CollectEvidence > 0:
            {
                // Collect evidence N: any number of cards with total mana value N or greater (701.59a).
                var cards = ExilableFromGraveyard(player, extra, source);
                return (new CardChoiceRequest($"Collect evidence {extra.CollectEvidence}: exile cards from your graveyard with total mana value {extra.CollectEvidence} or more",
                        source, Views(cards), 1, cards.Count, CardChoicePurpose.Sacrifice) { MinTotalManaValue = extra.CollectEvidence },
                    c => Distinct(c) && c.All(cards.Contains) && c.Sum(id => State.GetCard(id).ManaValue) >= extra.CollectEvidence,
                    $"Exile cards with total mana value {extra.CollectEvidence} or more.");
            }
            case ExtraChoice.Exile when extra.ExileFromGraveyard > 0:
            {
                var cards = ExilableFromGraveyard(player, extra, source);
                return (new CardChoiceRequest($"Exile {extra.ExileFromGraveyard} cards from your graveyard", source, Views(cards),
                        extra.ExileFromGraveyard, extra.ExileFromGraveyard, CardChoicePurpose.Sacrifice),
                    c => c.Count == extra.ExileFromGraveyard && Distinct(c) && c.All(cards.Contains), "Exile cards from your graveyard.");
            }
            case ExtraChoice.Tap when extra.TapCreatures is not null || extra.CrewPower > 0:
            {
                var candidates = TapCandidates(playerId, extra.TapCreatures ?? new ObjectFilter(CardType.Creature, Other: true), source).Where(c => CanTapToCrew(extra, c)).ToList();
                int min = extra.CrewPower > 0 ? 1 : extra.TapCount;
                var prompt = extra.CrewPower > 0 ? $"{(extra.Teamwork ? "Teamwork" : extra.Saddle ? "Saddle" : "Crew")} {extra.CrewPower}: tap creatures with total power {extra.CrewPower} or more" : $"Tap {extra.TapCount} to pay the cost";
                return (new CardChoiceRequest(prompt, source, Views(candidates.Select(c => c.Id)), min, extra.CrewPower > 0 ? candidates.Count : extra.TapCount, CardChoicePurpose.Sacrifice)
                        { MinTotalPower = extra.CrewPower },
                    c => c.All(id => candidates.Any(x => x.Id == id)) && Distinct(c)
                         && (extra.CrewPower > 0 ? c.Sum(id => TappingPower(extra, State.GetCard(id))) >= extra.CrewPower : c.Count == extra.TapCount),
                    "Not enough to pay the cost.");
            }
            case ExtraChoice.Discard when extra.Discard > 0:
            {
                var hand = player.Hand.Where(id => id != source && DiscardableFor(extra, id, playerId, source)
                    && (!extra.DiscardSameName || SameNameInHand(playerId, extra, source, id).Count >= extra.Discard)).ToList();
                return (new CardChoiceRequest(extra.DiscardSameName ? $"Discard {extra.Discard} cards with the same name to pay the cost" : $"Discard {extra.Discard} to pay the cost", source, Views(hand), extra.Discard, extra.Discard, CardChoicePurpose.Discard),
                    c => c.Count == extra.Discard && Distinct(c) && c.All(hand.Contains)
                         && (!extra.DiscardDifferentNames || c.Select(id => State.GetCard(id).Name).Distinct().Count() == c.Count)
                         && (!extra.DiscardSameName || c.All(id => HasName(State.GetCard(id), State.GetCard(c[0]).Name)))
                         && (extra.DiscardIncluding is null || c.Any(id => DiscardIncludes(extra, id, playerId, source))),
                    extra.DiscardDifferentNames ? "Discard cards with different names." : extra.DiscardSameName ? "Discard cards with the same name." : extra.DiscardIncluding is { Subtype: { } including } ? $"One of the cards discarded must be: {including}." : "Discard from your hand.");
            }
            case ExtraChoice.Behold when extra.Behold is { } beholding:
            {
                var beholdable = BeholdCandidates(playerId, beholding, source, extra.BeholdWarpedExile)
                    .Where(c => !extra.BeholdChooseType || _beholdType.TryGetValue(source, out var type) && c.HasSubtype(type)).ToList();
                int n = extra.BeholdCount;
                return (new CardChoiceRequest(extra.BeholdWarpedExile ? "Choose a creature you control or a warped creature card you own in exile"
                        : n == 1 ? "Behold: choose one you control or reveal one from your hand" : $"Behold {n}: choose them among those you control and cards in your hand",
                        source, Views(beholdable.Select(c => c.Id)), n, n, CardChoicePurpose.Keep),
                    c => c.Count == n && Distinct(c) && c.All(id => beholdable.Any(x => x.Id == id)), "Choose among the listed cards.");
            }
            case ExtraChoice.Return when extra.ReturnToHand is { } toReturn:
            {
                var returnable = ReturnCandidates(playerId, toReturn, source, extra.ReturnToHandExcept, extra.ReturnToHandBeam);
                int returnCount = extra.ReturnToHandCount;
                if (returnable.Count == returnCount) return null; // nothing to choose: those go back
                return (new CardChoiceRequest(returnCount == 1 ? "Return a permanent to its owner's hand to pay the cost" : $"Return {returnCount} permanents to their owners' hands to pay the cost",
                        source, Views(returnable.Select(c => c.Id)), returnCount, returnCount, CardChoicePurpose.ToHand),
                    c => c.Count == returnCount && Distinct(c) && c.All(id => returnable.Any(x => x.Id == id)), "Return the listed permanents.");
            }
            case ExtraChoice.ExileFromHand when extra.ExileFromHand is not null:
            {
                var cards = ExilableFromHand(playerId, extra, source);
                int n = extra.ExileFromHandCount;
                return (new CardChoiceRequest(n == 1 ? "Exile a card from your hand to pay the cost" : $"Exile {n} cards from your hand to pay the cost", source, Views(cards), n, n, CardChoicePurpose.Discard),
                    c => c.Count == n && Distinct(c) && c.All(cards.Contains), n == 1 ? "Exile one of the listed cards." : $"Exile {n} of the listed cards.");
            }
            case ExtraChoice.RevealFromHand when extra.RevealFromHand is { } revealing:
            {
                var cards = RevealableFromHand(playerId, revealing, source);
                int n = extra.RevealFromHandCount;
                return (new CardChoiceRequest(n == 1 ? "Reveal a card from your hand to pay the cost" : $"Reveal {n} cards from your hand to pay the cost", source, Views(cards), n, n, CardChoicePurpose.Keep),
                    c => c.Count == n && Distinct(c) && c.All(cards.Contains), n == 1 ? "Reveal one of the listed cards." : $"Reveal {n} of the listed cards.");
            }
            case ExtraChoice.ExilePermanent when extra.ExileYouControl is { } exileFilter:
            {
                var exilable = ExilablePermanents(playerId, exileFilter, source);
                int n = extra.ExileYouControlCount;
                return (new CardChoiceRequest(n == 1 ? "Exile a permanent you control to pay the cost" : $"Exile {n} permanents you control to pay the cost", source,
                        Views(exilable.Select(c => c.Id)), n, n, CardChoicePurpose.Sacrifice),
                    c => c.Count == n && Distinct(c) && c.All(id => exilable.Any(x => x.Id == id))
                         && (extra.ExileYouControlEachOf is not { } each || CoversEachOnce(c.ToList(), each, playerId, source)), "Exile the listed permanents.");
            }
            case ExtraChoice.ExileSpell when extra.ExileSpell is { } exileSpell:
            {
                var spells = ExilableSpells(playerId, exileSpell, source);
                return (new CardChoiceRequest("Exile a spell you control to pay the cost", source, Views(spells), 1, 1, CardChoicePurpose.Sacrifice),
                    c => c.Count == 1 && spells.Contains(c[0]), "Exile one of the listed spells.");
            }
            case ExtraChoice.Craft when extra.Craft is { } craft:
            {
                // Craft (rule 702.167a): the materials, among other permanents you control and cards in your graveyard.
                var candidates = CraftCandidates(playerId, craft, source);
                int most = craft.OrMore ? candidates.Count : craft.Least;
                return (new CardChoiceRequest($"Craft: exile {craft.Text} from among other permanents you control and cards in your graveyard",
                        source, Views(candidates, reveal: true), craft.Least, most, CardChoicePurpose.Sacrifice),
                    c => CraftPaidBy(playerId, craft, source, c, candidates), $"Exile {craft.Text}.");
            }
            case ExtraChoice.Blight when extra.Blight > 0:
            {
                var blightable = BlightCandidates(playerId);
                return (new CardChoiceRequest(extra.BlightUnnamed ? $"Put {CountersText(extra.Blight)} on a creature you control to pay the cost" : $"Blight {extra.Blight}: put {CountersText(extra.Blight)} on a creature you control", source, Views(blightable.Select(c => c.Id)), 1, 1, CardChoicePurpose.Weaken) { Amount = extra.Blight },
                    c => c.Count == 1 && blightable.Any(x => x.Id == c[0]), "Choose a creature you control.");
            }
            case ExtraChoice.Sacrifice when extra.Sacrifice is { } filter:
            {
                var candidates = SacrificeCandidates(playerId, filter, source);
                return (new CardChoiceRequest($"Sacrifice {extra.SacrificeCount} to pay the cost", source, Views(candidates.Select(c => c.Id)),
                        extra.SacrificeCount, extra.SacrificeCount, CardChoicePurpose.Sacrifice),
                    c => c.Count == extra.SacrificeCount && Distinct(c) && c.All(id => candidates.Any(x => x.Id == id))
                         && (extra.SacrificeEachOf is not { } each || CoversEachOnce(c.ToList(), each, playerId, source))
                         && (!extra.SacrificeDifferentNames || c.Select(id => State.GetCard(id).Name).Distinct().Count() == c.Count),
                    extra.SacrificeDifferentNames ? "Sacrifice permanents with different names." : extra.SacrificeEachOf is null ? "Sacrifice one of the listed permanents." : "Sacrifice one of each kind the cost names.");
            }
        }
        return null;
    }

    /// <summary>
    /// Asks now, before any cost is paid, which cards an additional cost will exile, tap, discard, return or sacrifice
    /// (rule 601.2h lets the costs be paid in any order), so the player can still back out of the spell or ability with
    /// nothing changed. Null if they backed out.
    /// </summary>
    private async Task<ExtraPicks?> ChooseExtraAsync(PlayerId playerId, ExtraCost? extra, CardId source)
    {
        var chosen = new Dictionary<ExtraChoice, IReadOnlyList<CardId>>();
        if (extra is null) return new ExtraPicks(chosen);
        bool? forageSacrifices = null;
        if (extra.Forage)
        {
            forageSacrifices = await ChooseForageWayAsync(playerId, extra, source);
            extra = Foraging(extra, forageSacrifices.Value);
        }
        if (extra.BeholdChooseType) await ChooseBeholdTypeAsync(playerId, extra, source);
        foreach (var kind in Enum.GetValues<ExtraChoice>())
        {
            if (ExtraChoiceFor(playerId, extra, source, kind) is not { } choice) continue;
            // The card to exile was chosen first ("exile a creature card from your graveyard and pay its mana cost").
            if (kind == ExtraChoice.Exile && extra.ExileFromGraveyardFilter?.OnlyCard is { } known && choice.Valid(new[] { known }))
            {
                chosen[kind] = new[] { known };
                continue;
            }
            var answer = await ControllerOf(playerId).ChooseCardsAsync(ViewFor(playerId), choice.Request with { CanCancel = true });
            if (answer.Count == 0 && choice.Request.Min > 0)
            {
                _playerCancels++;
                return null;
            }
            Require(choice.Valid(answer), choice.Error);
            chosen[kind] = answer;
        }
        return new ExtraPicks(chosen) { ForageSacrifices = forageSacrifices };
    }

    /// <summary>
    /// Pays an additional cost. The cards chosen in advance (<paramref name="picks"/>) are used when still allowed;
    /// otherwise (paying mana used one of them) the player chooses again.
    /// </summary>
    private async Task<IReadOnlyList<CardId>> PayExtraAsync(PlayerId playerId, ExtraCost? extra, CardId source, PlayerId? causedBy = null, ExtraPicks? picks = null)
    {
        if (extra is null) return Array.Empty<CardId>();
        if (extra.GetPoison > 0)
        {
            int given = GivePlayerCounters(playerId, "poison", extra.GetPoison, playerId, source);
            if (given > 0) Emit(new PlayerCountersPut(playerId, given, playerId));
        }
        if (extra.OpponentGainsLife > 0
            && await ChooseOpponentAsync(playerId, State.GetCard(source), $"Choose the opponent who gains {extra.OpponentGainsLife} life",
                State.OpponentsOf(playerId).Where(o => !CantGainLife(o)).ToList()) is { } gainer)
            await GainLifeAsync(gainer, extra.OpponentGainsLife);
        bool foraged = extra.Forage;
        if (foraged)
        {
            bool sacrificeFood = picks?.ForageSacrifices is { } chosenWay && ForageWays(playerId, extra, source).Contains(chosenWay)
                ? chosenWay : await ChooseForageWayAsync(playerId, extra, source);
            extra = Foraging(extra, sacrificeFood);
        }
        var player = State.GetPlayer(playerId);
        if (extra.RevealChosenPlayer && State.GetCard(source).ChosenPlayer is { } revealed)
            Emit(new ChoiceMade(source, $"chose {State.GetPlayer(revealed).Name}"));
        async Task<IReadOnlyList<CardId>> Choose(ExtraChoice kind)
        {
            var choice = ExtraChoiceFor(playerId, extra, source, kind)!.Value;
            if (picks?.Chosen.TryGetValue(kind, out var pre) == true && choice.Valid(pre)) return pre;
            var answer = await ControllerOf(playerId).ChooseCardsAsync(ViewFor(playerId), choice.Request);
            Require(choice.Valid(answer), choice.Error);
            return answer;
        }
        if (LifeToPay(extra, playerId) is > 0 and var lifePaid) PayLife(playerId, lifePaid);
        if (extra.Energy > 0) PayEnergy(playerId, extra.Energy, source);
        if (extra.RollDie > 0) _lastRolledForCost = Roll(playerId, State.GetCard(source), extra.RollDie, 1, 0, 0) is { Count: > 0 } costRoll ? costRoll[0] : 0;
        if (extra.ExileFromGraveyard > 0 || extra.CollectEvidence > 0 || extra.ExileBlackSymbols > 0 || extra.ExileCardTypes > 0)
        {
            var exiled = await Choose(ExtraChoice.Exile);
            var linkedTo = State.GetCard(source);
            BeginSimultaneous();
            foreach (var id in exiled)
            {
                await MoveCardAsync(id, Zone.Exile);
                if (extra.ExileLinked && State.GetCard(id).Zone == Zone.Exile)
                    State.GetCard(id).ExiledWith = (source, linkedTo.Version + (linkedTo.Zone == Zone.Stack ? 1 : 0));
            }
            EndSimultaneous();
            _lastExiledForCost.AddRange(exiled);
            if (extra.CollectEvidence > 0)
            {
                Emit(new ChoiceMade(source, $"collected evidence {extra.CollectEvidence}"));
                Emit(new EvidenceCollected(playerId, extra.CollectEvidence));
            }
        }
        if (extra.ProcessOpponentsExiled)
        {
            var exiled = OpponentsExiledCards(playerId).ToList();
            int processing = Math.Max(1, extra.ProcessCount);
            var pick = await ControllerOf(playerId).ChooseCardsAsync(ViewFor(playerId), new CardChoiceRequest(processing == 1 ? "Choose a card an opponent owns in exile to put into that player's graveyard"
                    : $"Choose {processing} cards your opponents own in exile to put into their owners' graveyards", source,
                exiled.Select(c => ViewBuilder.Card(State, c.Id, playerId)).ToList(), processing, processing, CardChoicePurpose.Discard));
            Require(pick.Count == processing && pick.Distinct().Count() == processing && pick.All(p => exiled.Any(c => c.Id == p)), "Choose among the exiled cards.");
            BeginSimultaneous();
            foreach (var id in pick) await MoveCardAsync(id, Zone.Graveyard);
            EndSimultaneous();
        }
        if (extra.ReturnExiledWithSource is { } returnFilter)
        {
            var exiled = ExiledWith(State.GetCard(source), returnFilter).ToList();
            var pick = await ControllerOf(playerId).ChooseCardsAsync(ViewFor(playerId), new CardChoiceRequest("Choose a card exiled with it to put into its owner's graveyard", source,
                exiled.Select(c => ViewBuilder.Card(State, c.Id, playerId, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Discard));
            Require(pick.Count == 1 && exiled.Any(c => c.Id == pick[0]), "Choose one of the exiled cards.");
            await MoveCardAsync(pick[0], Zone.Graveyard);
        }
        if (extra.TapCreatures is not null || extra.CrewPower > 0)
            foreach (var id in await Choose(ExtraChoice.Tap))
            {
                Tap(State.GetCard(id));
                _lastTappedForCost.Add((id, State.GetCard(id).Version));
                if (extra.Saddle) State.SaddledThisTurn.Add((source, id, State.GetCard(id).Version, State.TurnNumber));
                else if (extra.CrewPower > 0 && !extra.Teamwork) State.CrewedThisTurn.Add((source, id, State.TurnNumber));
                if (extra.Saddle || (extra.CrewPower > 0 && !extra.Teamwork))
                    Queue(id, TriggerEvent.CrewsOrSaddles, State.GetCard(id).Controller, new TriggerInfo(source, State.GetCard(source).Version, playerId));
                if (extra.Teamwork) Queue(id, TriggerEvent.TappedForTeamwork, State.GetCard(id).Controller, new TriggerInfo(source, State.GetCard(source).Version, playerId));
            }
        if (extra.Mill > 0)
            await ApplyAsync(new Mill(extra.Mill, Subject.You), new EffectContext(playerId, State.GetCard(source), Array.Empty<ChosenTarget>(), Array.Empty<bool>()));
        if (extra.RemoveCountersFromYourCreatures > 0)
        {
            // The player picks each counter to remove (a creature, then the kind when it has several).
            var removedFrom = new HashSet<CardId>();
            for (int left = extra.RemoveCountersFromYourCreatures; left > 0; left--)
            {
                var holders = CounterHolders(playerId, extra, source).Where(c => RemovableCounters(c, extra) >= (extra.RemoveCountersFromOne ? left : 1)
                    && !(extra.RemoveCountersFromDifferent && removedFrom.Contains(c.Id))
                    && !(extra.RemoveCountersFromOne && removedFrom.Count > 0 && !removedFrom.Contains(c.Id))).ToList();
                var options = holders.Select(c => ViewBuilder.Card(State, c.Id, playerId)).ToList();
                var pick = await ControllerOf(playerId).ChooseCardsAsync(ViewFor(playerId),
                    new CardChoiceRequest($"Remove a counter ({left} left)", source, options, 1, 1, CardChoicePurpose.Sacrifice));
                Require(pick.Count == 1 && holders.Any(c => c.Id == pick[0]), "Choose a creature with counters.");
                var creature = State.GetCard(pick[0]);
                removedFrom.Add(creature.Id);
                var kinds = creature.Counters.Where(kv => kv.Value > 0 && (extra.RemoveCountersKind is not { } only || kv.Key == only)
                    && (extra.RemoveCounterKinds is not { } among || among.Contains(kv.Key))).Select(kv => kv.Key).ToList();
                var kind = kinds[0];
                if (kinds.Count > 1)
                {
                    int k = await ControllerOf(playerId).ChooseOptionAsync(ViewFor(playerId),
                        new OptionRequest($"Which counter from {creature.Name}?", creature.Id, kinds.Select(x => x.ToString()).ToList(), OptionKind.Other));
                    Require(k >= 0 && k < kinds.Count, "Choose a counter kind.");
                    kind = kinds[k];
                }
                RemoveCountersFrom(creature, kind, 1);
            }
        }
        if (extra.Craft is not null)
        {
            var materials = await Choose(ExtraChoice.Craft);
            var craftedFromBattlefield = materials.Where(id => State.GetCard(id).Zone == Zone.Battlefield).ToList();
            BeginSimultaneous();
            foreach (var id in materials) await MoveCardAsync(id, Zone.Exile);
            EndSimultaneous();
            // "When this is exiled from the battlefield while you're activating a craft ability" (a leaves-the-battlefield ability, rule 603.10a).
            foreach (var id in craftedFromBattlefield)
                if (State.Cards.TryGetValue(id, out var material) && material.Zone == Zone.Exile)
                    foreach (var ability in material.Definition.Abilities.OfType<TriggeredAbility>().Where(a => a.Trigger == TriggerEvent.ExiledForCraft))
                        AddPending(material.Id, ability, playerId, new TriggerInfo(material.Id, material.Version, playerId));
            // Tokens cease to exist in exile (rule 111.7): only cards are "exiled cards used to craft it".
            _lastExiledForCost.AddRange(materials.Where(id => State.Cards.TryGetValue(id, out var m) && m.Zone == Zone.Exile && !m.PrintedDefinition.IsToken));
        }
        if (extra.ExileFromHand is not null)
        {
            var exiled = await Choose(ExtraChoice.ExileFromHand);
            BeginSimultaneous();
            foreach (var id in exiled) await MoveCardAsync(id, Zone.Exile); // exile is public: the card is seen as it goes
            EndSimultaneous();
            _lastExiledForCost.AddRange(exiled);
        }
        if (extra.RevealFromHand is not null)
        {
            var shown = await Choose(ExtraChoice.RevealFromHand);
            Emit(new CardsRevealed(playerId, shown.ToList()));
            _lastRevealedForCostManaValue = shown.Sum(id => ManaValueOf(State.GetCard(id)));
            _lastRevealedForCostPower = shown.Sum(id => State.GetCard(id).Power);
        }
        _lastDiscardedForCost.Clear();
        if (extra.DiscardHand)
        {
            var hand = State.GetPlayer(playerId).Hand.Where(id => id != source).ToList();
            foreach (var id in hand) await DiscardCardAsync(playerId, id, causedBy);
            _lastDiscardedForCost.AddRange(hand);
        }
        if (extra.Discard > 0 && extra.DiscardAtRandom)
        {
            var pool = State.GetPlayer(playerId).Hand.Where(id => id != source && DiscardableFor(extra, id, playerId, source)).ToList();
            var picked = new List<CardId>();
            for (int i = 0; i < extra.Discard && pool.Count > 0; i++)
            {
                var pick = pool[Rng.Next(pool.Count)];
                pool.Remove(pick);
                picked.Add(pick);
            }
            foreach (var id in picked) await DiscardCardAsync(playerId, id, causedBy);
            _lastDiscardedForCost.AddRange(picked);
        }
        else if (extra.Discard > 0)
        {
            var chosen = await Choose(ExtraChoice.Discard);
            foreach (var id in chosen) await DiscardCardAsync(playerId, id, causedBy);
            _lastDiscardedForCost.AddRange(chosen);
        }
        if (extra.Behold is not null)
        {
            if (extra.BeholdChooseType && !_beholdType.ContainsKey(source)) await ChooseBeholdTypeAsync(playerId, extra, source);
            var beheld = await Choose(ExtraChoice.Behold);
            _lastBeheld.AddRange(beheld);
            var fromHand = beheld.Where(id => State.GetCard(id).Zone == Zone.Hand).ToList();
            if (fromHand.Count > 0 && !extra.BeholdExile) Emit(new CardsRevealed(playerId, fromHand));
            if (extra.BeholdExile && beheld.Count == 1)
            {
                var sourceCard = State.GetCard(source);
                await MoveCardAsync(beheld[0], Zone.Exile);
                // Linked to the permanent the spell becomes (it changes zones once more), or to the permanent itself.
                if (State.GetCard(beheld[0]).Zone == Zone.Exile)
                    State.GetCard(beheld[0]).ExiledWith = (source, sourceCard.Version + (sourceCard.Zone == Zone.Stack ? 1 : 0));
                _lastExiledForCost.AddRange(beheld);
            }
        }
        if (extra.ExileSpell is not null)
        {
            var spell = (await Choose(ExtraChoice.ExileSpell))[0];
            State.Stack.RemoveAll(s => s is SpellOnStack onStack && onStack.Card == spell);
            await MoveCardAsync(spell, Zone.Exile);
            _lastExiledForCost.Add(spell);
        }
        if (extra.ExileYouControl is not null)
        {
            var picked = await Choose(ExtraChoice.ExilePermanent);
            var sourceCard = State.GetCard(source);
            int linkVersion = sourceCard.Version + (sourceCard.Zone == Zone.Stack ? 1 : 0);
            if (picked.Count > 1) BeginSimultaneous();
            foreach (var exiled in picked)
            {
                await MoveCardAsync(exiled, Zone.Exile);
                // Linked to the permanent the spell becomes (it changes zones once more): "each card exiled with it" (rule 607.2).
                if (State.GetCard(exiled).Zone == Zone.Exile)
                    State.GetCard(exiled).ExiledWith = (source, linkVersion);
                _lastExiledForCost.Add(exiled);
            }
            if (picked.Count > 1) EndSimultaneous();
        }
        if (extra.ReturnToHand is { } toReturn)
        {
            var returnable = ReturnCandidates(playerId, toReturn, source, extra.ReturnToHandExcept, extra.ReturnToHandBeam);
            var pick = returnable.Count == extra.ReturnToHandCount ? returnable.Select(c => c.Id).ToList() : (await Choose(ExtraChoice.Return)).ToList();
            Require(pick.Count == extra.ReturnToHandCount && pick.All(id => returnable.Any(c => c.Id == id)), "Return the listed permanents.");
            _lastReturnedForCostManaValue = pick.Sum(id => ManaValueOf(State.GetCard(id)));
            _lastReturnedForCost.AddRange(pick.Select(id => (id, State.GetCard(id).Version)));
            foreach (var id in pick) await MoveCardAsync(id, Zone.Hand);
        }
        if (extra.Blight > 0)
        {
            var blighted = (await Choose(ExtraChoice.Blight))[0];
            BeginSimultaneous();
            Blight(playerId, extra.Blight, blighted, extra.BlightUnnamed);
            EndSimultaneous();
        }
        IReadOnlyList<CardId> sacrificed = Array.Empty<CardId>();
        if (extra.Sacrifice is not null && ResolvedExtra(playerId, extra, source)!.SacrificeCount > 0)
        {
            sacrificed = await Choose(ExtraChoice.Sacrifice);
            foreach (var id in sacrificed) await SacrificePermanentAsync(id);
        }
        if (foraged) Emit(new Foraged(playerId));
        return sacrificed;
    }

    /// <summary>Cards in exile exiled with this object (as it is now) that match the filter.</summary>
    private IEnumerable<Card> ExiledWith(Card source, ObjectFilter filter) =>
        State.Cards.Values.Where(c => c.Zone == Zone.Exile && c.ExiledWith is { } w && w.Source == source.Id && w.Version == source.Version
                                      && Matches(filter with { Controller = ControllerFilter.Any }, c, c.Owner, source, source.Controller));

    /// <summary>Snow mana a player could spend now: snow mana in their pool and untapped snow permanents with a mana ability.</summary>
    private int SnowSourcesFor(PlayerId player, CardId? exclude) =>
        State.GetPlayer(player).ManaPool.Special.Count(u => u.Snow && u.OnlyFor is null)
        + ManaPayment.AvailableSources(State, player, exclude).Count(c => (c.Supertypes & Supertype.Snow) != 0);

    private async Task<bool> PaySnowManaAsync(Player player, Card source, CardId? exclude)
    {
        var pool = player.ManaPool;
        if (pool.Special.FirstOrDefault(u => u.Snow && u.OnlyFor is null) is not { } unit)
        {
            var snowy = ManaPayment.AvailableSources(State, player.Id, exclude).Where(c => (c.Supertypes & Supertype.Snow) != 0).ToList();
            if (snowy.Count == 0) return false;
            var pick = snowy.Count == 1 ? new[] { snowy[0].Id } : await ControllerOf(player.Id).ChooseCardsAsync(ViewFor(player.Id), new CardChoiceRequest(
                "Pay {S}: tap a snow source for mana", source.Id, snowy.Select(c => ViewBuilder.Card(State, c.Id, player.Id)).ToList(), 1, 1, CardChoicePurpose.Keep));
            if (pick.Count != 1 || snowy.All(c => c.Id != pick[0])) return false;
            var snowSource = State.GetCard(pick[0]);
            int option = ManaPayment.UsableOptions(snowSource, ManaPayment.Affordable(State, null))[0];
            await TapForManaAsync(player, new ManaTap(snowSource.Id, snowSource.ManaOptions[option].Types[0], option));
            unit = pool.Special.LastOrDefault(u => u.Snow && u.Source == snowSource.Id);
            if (unit is null) return false;
        }
        pool.RemoveSpecial(unit);
        _snowSymbolsPaid.Add(unit.Type);
        return true;
    }

    /// <summary>The types of the mana that paid the {S} symbols of the cost being paid.</summary>
    private readonly List<ManaType> _snowSymbolsPaid = new();

    /// <summary>Groups of exiled cards of which only one may be played.</summary>
    private int _playGroups;

    /// <summary>Groups already used (one cast each turn): cards added to them later that turn get no permission.</summary>
    private readonly HashSet<int> _usedPlayGroups = new();

    /// <summary>Play groups with a limit above one ("play up to two of those cards"): the plays each has left.</summary>
    private readonly Dictionary<int, int> _playGroupUsesLeft = new();

    /// <summary>The once-each-turn group of a source's exiled cards, by source object and turn.</summary>
    private readonly Dictionary<(CardId Source, int Version, int Turn), int> _onceEachTurnGroups = new();

    /// <summary>Cards discarded by the last cost paid.</summary>
    private readonly List<CardId> _lastDiscardedForCost = new();
    private readonly List<CardId> _lastExiledForCost = new();

    /// <summary>The mana value of the card revealed from hand by the last cost paid that way.</summary>
    private int _lastRevealedForCostManaValue;
    private int _lastRevealedForCostPower;
    private readonly List<(CardId Card, int Version)> _lastTappedForCost = new();

    /// <summary>The Equipment unattached to pay the ability being activated.</summary>
    private readonly List<(CardId Card, int Version)> _lastUnattachedForCost = new();
    private readonly List<(CardId Card, int Version)> _lastReturnedForCost = new();

    /// <summary>Asks the player how to pay a mana cost (floating mana first). Returns false if they cancel.</summary>
    private async Task<bool> PayManaAsync(Player player, CardId source, ManaCost cost, CardId? exclude) =>
        await PayManaTapsAsync(player, source, cost, exclude, null, null) is not null;

    /// <summary>Paying to unlock a door (<paramref name="unlock"/>) or turn a permanent face up: unrestricted mana, or mana that may be spent on that.</summary>
    /// <remarks><paramref name="morph"/>: the cost is a morph cost or a manifested creature's mana cost (mana "only to pay a morph cost" may pay it).</remarks>
    private static ManaPayment.OptionUsable SpecialActionOptions(bool unlock, bool morph = false) => (_, option) => !option.XCostsOnly
        && (option.OnlyFor is null || (unlock ? option.ForUnlock : option.ForFaceUp || (morph && option.ForMorph)));
    private static Func<ManaUnit, bool> SpecialActionUnits(bool unlock, bool morph = false) => unit => !unit.XCostsOnly
        && (unit.OnlyFor is null || (unlock ? unit.ForUnlock : unit.ForFaceUp || (morph && unit.ForMorph)));

    private async Task<bool> PayForSpecialActionAsync(Player player, CardId source, ManaCost cost, bool unlock, bool morph = false) =>
        await PayManaTapsAsync(player, source, cost, null, SpecialActionOptions(unlock, morph), SpecialActionUnits(unlock, morph)) is not null;

    private bool AffordableForSpecialAction(PlayerId player, ManaCost cost, bool unlock, bool morph = false) =>
        AnyColorRule(player, cost).Variants().Any(v => ManaPayment.FindPlan(State, player, v, null, SpecialActionOptions(unlock, morph), SpecialActionUnits(unlock, morph)) is not null);

    /// <summary>What paid a mana cost: sources tapped and restricted / rider mana spent.</summary>
    private sealed record ManaPaid(IReadOnlyList<ManaTap> Taps, IReadOnlyList<ManaUnit> SpecialSpent)
    {
        /// <summary>How much mana was spent (not life for Phyrexian symbols).</summary>
        public int Spent { get; init; }
        /// <summary>How many Phyrexian symbols were paid with life (2 life each, rule 107.4f).</summary>
        public int PhyrexianPaidWithLife { get; init; }
        /// <summary>The mana spent, one entry per mana, by type.</summary>
        public IReadOnlyList<ManaType> Types { get; init; } = Array.Empty<ManaType>();
    }

    /// <summary>Like <see cref="PayManaAsync"/>, returning what paid (null if cancelled).</summary>
    private async Task<ManaPaid?> PayManaTapsAsync(Player player, CardId source, ManaCost cost, CardId? exclude, ManaPayment.OptionUsable? usable,
        Func<ManaUnit, bool>? unitUsable)
    {
        if (cost.ManaValue == 0) return new ManaPaid(Array.Empty<ManaTap>(), Array.Empty<ManaUnit>());
        (usable, unitUsable) = ManaPayment.ForCost(cost, usable, unitUsable);
        cost = AnyColorRule(player.Id, cost);
        // Phyrexian symbols: the player chooses which to pay with 2 life each (rule 107.4f), among the ways that can be paid.
        int phyrexianLife = 0;
        if (cost.HasLifeSymbols)
        {
            var ways = cost.LifeOptions().Where(o => (o.Life == 0 || (o.Life <= player.Life && player.CantLoseLifeTurn != State.TurnNumber && !State.CostsCantTakeLife))
                && o.Mana.Variants().Any(v => ManaPayment.FindPlan(State, player.Id, v, exclude, usable, unitUsable) is not null))
                .GroupBy(o => o.Life).Select(g => g.First()).OrderBy(o => o.Life).ToList();
            if (ways.Count == 0) throw new InvalidOperationException($"Legal action became unpayable: {State.GetCard(source).Name} costing {cost}.");
            int pick = 0;
            if (ways.Count > 1)
            {
                pick = await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id), new OptionRequest($"{State.GetCard(source).Name}: pay {cost}", source,
                    ways.Select(w => w.Life == 0 ? $"Pay all of it with mana ({w.Mana})" : $"Pay {w.Life} life and {w.Mana}").ToList(), OptionKind.Other));
                Require(pick >= 0 && pick < ways.Count, "Choose one of the ways to pay.");
            }
            (cost, phyrexianLife) = ways[pick];
            if (cost.ManaValue == 0)
            {
                PayLife(player.Id, phyrexianLife);
                return new ManaPaid(Array.Empty<ManaTap>(), Array.Empty<ManaUnit>()) { PhyrexianPaidWithLife = phyrexianLife / 2 };
            }
        }
        // Hybrid symbols: pay the first way that works (the payment dialog then works on a concrete cost).
        cost = cost.Variants().FirstOrDefault(v => ManaPayment.FindPlan(State, player.Id, v, exclude, usable, unitUsable) is not null)
               ?? throw new InvalidOperationException($"Legal action became unpayable: {State.GetCard(source).Name} costing {cost}.");
        var plan = ManaPayment.FindPlan(State, player.Id, cost, exclude, usable, unitUsable, snowFirst: CountsSnowMana(player, State.GetCard(source)),
            manyColors: CountsColorsSpent(State.GetCard(source)))!;
        var (fromPool, remaining) = ManaPayment.ApplyPool(cost, player.ManaPool, unitUsable);
        // One entry per usable mana ability, bigger ones first (a click picks the first that helps).
        var sources = ManaPayment.AvailableSources(State, player.Id, exclude, usable)
            .SelectMany(c => ManaPayment.UsableOptions(c, ManaPayment.Affordable(State, usable)).Select(i => new ManaSourceOption(c.Id, c.ManaOptions[i].Types, ManaPayment.UsableAmount(c, i, ManaPayment.Affordable(State, usable)), i)
                { Combination = c.ManaOptions[i].Combination, AnyAmount = c.ManaOptions[i].RemovesCounters is not null, CantPayGeneric = c.ManaOptions[i].CantPayGeneric })
                .OrderByDescending(o => o.Amount))
            .ToList();
        var request = new ManaPaymentRequest(source, cost, fromPool, remaining, plan.Taps, sources);

        var taps = await ControllerOf(player.Id).ChooseManaPaymentAsync(ViewFor(player.Id), request);
        if (taps is null)
        {
            _playerCancels++;
            return null;
        }

        var wrong = PaymentError(request, taps);
        Require(wrong is null, wrong ?? "");

        foreach (var tap in taps) await TapForManaAsync(player, tap);
        // Pay the whole cost from the pool; any surplus keeps floating (rule 106.4).
        var plainUsed = new List<ManaType>();
        var specialUsed = new List<ManaUnit>();
        var (_, left) = ManaPayment.ApplyPool(cost, player.ManaPool, unitUsable, plainUsed, specialUsed);
        Require(left.ManaValue == 0, "Payment is short.");
        foreach (var type in plainUsed) player.ManaPool.Remove(type);
        foreach (var unit in specialUsed) player.ManaPool.RemoveSpecial(unit);
        if (phyrexianLife > 0) PayLife(player.Id, phyrexianLife);
        ManaPoolChanged();
        return new ManaPaid(taps, specialUsed)
        {
            Spent = plainUsed.Count + specialUsed.Count, PhyrexianPaidWithLife = phyrexianLife / 2, Types = plainUsed.Concat(specialUsed.Select(u => u.Type)).ToList(),
        };
    }

    /// <summary>
    /// Plain mana from <paramref name="source"/> into the player's pool; an artifact's is kept apart, remembered as from an artifact
    /// ("for each mana from an artifact source spent to cast it"), and spends like any other.
    /// </summary>
    /// <summary>Whether mana's source is a Treasure (as it last existed, once it was sacrificed for the mana).</summary>
    private bool MadeByTreasure(Card source) => source.HasSubtype("Treasure")
        || (source.Zone != Zone.Battlefield && Matches(new ObjectFilter(Subtype: "Treasure", Controller: ControllerFilter.Any), source, source.Controller, null, source.Controller, lastKnown: true));

    private void AddPoolMana(Player player, ManaType type, Card source)
    {
        bool snow = (source.Supertypes & Supertype.Snow) != 0;
        if (snow || source.IsArtifact || MadeByTreasure(source) || source.HasSubtype("Desert") || source.IsCreature || IsBasicLand(source))
            player.ManaPool.AddSpecial(new ManaUnit(type, source.Id, null, true, ManaRider.None) { Snow = snow, FromArtifact = source.IsArtifact, FromDesert = source.HasSubtype("Desert"), FromTreasure = MadeByTreasure(source), FromCreature = source.IsCreature, FromBasicLand = IsBasicLand(source) });
        else player.ManaPool.Add(type);
    }

    /// <summary>A basic land whose mana is kept apart in the pool: only in a game with a card that may be cast only with mana from
    /// basic lands ("spend only mana produced by basic lands to cast this spell"), so other games keep their plain pool.</summary>
    private bool IsBasicLand(Card source) =>
        source.Is(CardType.Land) && (source.Supertypes & Supertype.Basic) != 0
        && (_basicLandManaKeptApart ??= State.Cards.Values.Any(c => c.Definition.SpendOnlyBasicLandManaToCast));

    private bool? _basicLandManaKeptApart;

    private async Task TapForManaAsync(Player player, ManaTap tap)
    {
        var savedController = _resolvingController;
        _resolvingController = player.Id; // a mana ability's own instructions (rule 605.3b), even while paying during a resolution
        try { await TapForManaCoreAsync(player, tap); }
        finally { _resolvingController = savedController; }
    }

    private async Task TapForManaCoreAsync(Player player, ManaTap tap)
    {
        var source = State.GetCard(tap.Source);
        if (source.IsArtifact) player.ArtifactAbilityActivationsThisTurn++; // a mana ability is an activated ability too
        QueueOpponentActivatedAnyAbility(player.Id, source);
        Tap(source);
        Emit(new TappedForMana(player.Id, tap.Source));
        var option = tap.Option < source.ManaOptions.Count ? source.ManaOptions[tap.Option] : null;
        // Restricted mana remembers what it may pay for; the source's "chosen" type or color is fixed now.
        var onlyFor = option?.OnlyFor is { } only
            ? only with
            {
                Subtype = only.ChosenType ? source.ChosenType : only.Subtype, ChosenType = false,
                AnyOf = only.AnyOf?.Select(f => f.ChosenType ? f with { Subtype = source.ChosenType, ChosenType = false } : f).ToList(),
                Colors = only.ChosenColor && source.ChosenColor is { } chosen ? new[] { chosen } : only.Colors, ChosenColor = false,
            }
            : null;
        if (option is { LifeCost: > 0 } paysLife) PayLife(player.Id, paysLife.LifeCost); // "{T}, Pay 1 life: Add …"
        if (option is { OncePerTurn: true }) source.ManaOptionsUsedThisTurn.Add(option);
        // "{T}, Remove any number of [kind] counters": removing them is part of the cost, paid with the tap (rule 605.1a).
        var produced = ManaPayment.Produced(source, tap).ToList();
        if (option is { RemovesCounters: { } removedKind })
        {
            RemoveCountersFrom(source, removedKind, produced.Count);
            if (source.ManaMultiplier > 1) produced = Enumerable.Repeat(produced, source.ManaMultiplier).SelectMany(m => m).ToList(); // one counter, twice the mana
        }
        var rider = option is { Rider: not ManaRider.None } ? option.Rider : source.Definition.ManaRider;
        bool snow = (source.Supertypes & Supertype.Snow) != 0;
        foreach (var type in produced)
        {
            if (onlyFor is not null || rider != ManaRider.None || snow || option is { CantPayGeneric: true } || option is { XCostsOnly: true })
                player.ManaPool.AddSpecial(new ManaUnit(type, source.Id, onlyFor, option?.AbilitiesToo ?? false, rider)
                    { Snow = snow, ForForetell = option?.ForForetell ?? false, ForClassLevels = option?.ForClassLevels ?? false, ForColorlessCosts = option?.ForColorlessCosts ?? false, EquipOnly = option?.EquipOnly ?? false, PowerUpOnly = option?.PowerUpOnly ?? false, AbilitiesOnly = option?.AbilitiesOnly ?? false, AnyAbility = option?.AnyAbility ?? false, ForUnlock = option?.ForUnlock ?? false, ForFaceUp = option?.ForFaceUp ?? false, ForMorph = option?.ForMorph ?? false, CantPayGeneric = option?.CantPayGeneric ?? false, XCostsOnly = option?.XCostsOnly ?? false, FromArtifact = source.IsArtifact, FromDesert = source.HasSubtype("Desert"), FromTreasure = MadeByTreasure(source), FromCreature = source.IsCreature, FromBasicLand = IsBasicLand(source) });
            else AddPoolMana(player, type, source);
            Emit(new ManaAdded(player.Id, type, tap.Source));
        }
        // "This land deals 1 damage to you" / "You gain 1 life" (part of the mana ability, rule 605.3b).
        if (option is { DamageToController: > 0 } hurts) await DealDamageAsync(source, null, player.Id, hurts.DamageToController);
        if (option is { EachPlayerLosesLife: > 0 } drains)
            foreach (var drained in State.ApnapOrder().ToList()) ChangeLife(drained, -drains.EachPlayerLosesLife);
        if (option is { GainLife: > 0 } heals && (heals.GainLifeIf is null || Holds(heals.GainLifeIf, player.Id, State.GetCard(tap.Source)))) await GainLifeAsync(player.Id, heals.GainLife);
        if (option is { OpponentsGainLife: > 0 } gift)
            foreach (var opponent in State.OpponentsOf(player.Id).ToList()) await GainLifeAsync(opponent, gift.OpponentsGainLife);
        // An ability that adds only {C} already includes the additional {C} (Card.ManaOptions); one that could add something else gets it now.
        if (produced.Contains(ManaType.Colorless) && option is not { Types: [ManaType.Colorless], Combination: false }) AddExtraColorless(player, source);
        // A Mountain tapped for mana other than only {R}: its additional {R} now (the {R}-only ability already includes it).
        if (source.ExtraRed > 0 && produced.Count > 0 && option is not { Types: [ManaType.Red], Combination: false } && option is not { ExtrasIncluded: true })
            for (int i = 0; i < source.ExtraRed; i++)
            {
                player.ManaPool.Add(ManaType.Red);
                Emit(new ManaAdded(player.Id, ManaType.Red, source.Id));
            }
        if (source.ExtraGreen > 0 && produced.Count > 0 && option is not { Types: [ManaType.Green], Combination: false } && option is not { ExtrasIncluded: true })
            for (int i = 0; i < source.ExtraGreen; i++)
            {
                player.ManaPool.Add(ManaType.Green);
                Emit(new ManaAdded(player.Id, ManaType.Green, source.Id));
            }
        if (source.ExtraBlack > 0 && produced.Count > 0 && option is not { Types: [ManaType.Black], Combination: false } && option is not { ExtrasIncluded: true })
            for (int i = 0; i < source.ExtraBlack; i++)
            {
                player.ManaPool.Add(ManaType.Black);
                Emit(new ManaAdded(player.Id, ManaType.Black, source.Id));
            }
        if (source.Definition.SacrificeForMana || option is { SacrificeSelf: true }) await SacrificePermanentAsync(source.Id);
        // "Whenever you tap a land for mana while you're the monarch, add an additional one mana of any color" (a triggered mana ability, 605.1b).
        if (source.Is(CardType.Land) && produced.Count > 0 && State.Monarch == player.Id)
            foreach (var crowned in State.PermanentsControlledBy(player.Id).Where(c => c.HasTextAbilities && c.Definition.YourLandsExtraAnyColorWhileMonarch).ToList())
            {
                var colors = new[] { ManaType.White, ManaType.Blue, ManaType.Black, ManaType.Red, ManaType.Green };
                int color = await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id), new OptionRequest(
                    $"{crowned.Name}: add one mana of which color?", crowned.Id, colors.Select(k => k.ToString()).ToList(), OptionKind.Other));
                Require(color >= 0 && color < colors.Length, "Choose one of the colors.");
                AddPoolMana(player, colors[color], crowned);
                Emit(new ManaAdded(player.Id, colors[color], crowned.Id));
            }
        // "Whenever you tap a nonland permanent for mana" / "a land for mana", "add one mana of any type that permanent produced" (triggered mana abilities, 605.1b).
        if (produced.Count > 0)
            foreach (var kinnan in State.PermanentsControlledBy(player.Id).Where(c => c.HasTextAbilities
                         && (source.Is(CardType.Land) ? c.Definition.ExtraManaFromLands : c.Definition.ExtraManaFromNonlandPermanents)).ToList())
            {
                // An ability that adds a single type already includes it (Card.ManaOptions, ExtraWhileWatchersTapped).
                if (option is { Types.Count: 1, Combination: false }) continue;
                var kinds = produced.Distinct().ToList();
                int pick = kinds.Count == 1 ? 0 : await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id), new OptionRequest(
                    $"{kinnan.Name}: add one mana of which type?", kinnan.Id, kinds.Select(k => k.ToString()).ToList(), OptionKind.Other));
                Require(pick >= 0 && pick < kinds.Count, "Choose one of the types.");
                AddPoolMana(player, kinds[pick], kinnan);
                Emit(new ManaAdded(player.Id, kinds[pick], kinnan.Id));
            }
        // "Whenever a land's ability causes you to add one or more mana of the chosen color, add an additional one mana of that color" (605.1b).
        if (source.Is(CardType.Land) && produced.Count > 0)
            foreach (var sun in State.PermanentsControlledBy(player.Id).Where(c => c.HasTextAbilities && c.Definition.ExtraManaOfChosenColorFromLands).ToList())
                // An ability that adds only that color already includes it (Card.ManaOptions, ExtraIfProduces).
                if (sun.ChosenColor is { Length: > 0 } sunColor && Mana.ManaTypeExtensions.TryParse(sunColor[0], out var sunType) && produced.Contains(sunType)
                    && option is not { Types.Count: 1, Combination: false })
                {
                    AddPoolMana(player, sunType, sun);
                    Emit(new ManaAdded(player.Id, sunType, sun.Id));
                }
        // "Whenever you tap an artifact token for mana, add one mana of any type that artifact token produced" (a triggered mana ability, 605.1b).
        if (source.Definition.IsToken && source.Is(CardType.Artifact) && produced.Count > 0)
            foreach (var roxanne in State.PermanentsControlledBy(player.Id).Where(c => c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.ArtifactTokensTappedAddOne) != 0).ToList())
            {
                // An ability that adds a single type already includes it (Card.ManaOptions, ExtraWhileWatchersTapped).
                if (option is { Types.Count: 1, Combination: false }) continue;
                var kinds = produced.Distinct().ToList();
                int pick = kinds.Count == 1 ? 0 : await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id), new OptionRequest(
                    $"{roxanne.Name}: add one mana of which type?", roxanne.Id, kinds.Select(k => k.ToString()).ToList(), OptionKind.Other));
                Require(pick >= 0 && pick < kinds.Count, "Choose one of the types.");
                AddPoolMana(player, kinds[pick], roxanne);
                Emit(new ManaAdded(player.Id, kinds[pick], roxanne.Id));
            }
        // "Whenever you tap a creature for mana, add an additional {G}" (a triggered mana ability, 605.1b).
        if (source.IsCreature && produced.Count > 0)
            foreach (var leyline in State.PermanentsControlledBy(player.Id).Where(c => c.HasTextAbilities && c.Definition.ExtraGreenWhenYouTapCreatureForMana).ToList())
            {
                AddPoolMana(player, ManaType.Green, leyline);
                Emit(new ManaAdded(player.Id, ManaType.Green, leyline.Id));
            }
        if (source.Is(CardType.Land) && produced.Count > 0) await AddLandManaBonusAsync(player, source, produced);
        // "Whenever a player taps a land for mana, if this creature is tapped, that player adds one mana of any type that land produced. Then that
        // land deals 1 damage to that player" (a triggered mana ability, 605.1b: it doesn't use the stack).
        if (source.Is(CardType.Land) && produced.Count > 0)
            foreach (var flare in State.Battlefield.Select(State.GetCard).Where(c => c.Tapped && c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.LandsTappedAddOneAndDamageWhileTapped) != 0).ToList())
            {
                // An ability that adds a single type already includes it (Card.ManaOptions); the land deals its damage either way.
                if (option is { Types.Count: 1, Combination: false })
                {
                    await DealDamageAsync(source, null, player.Id, 1);
                    continue;
                }
                var kinds = produced.Distinct().ToList();
                int pick = kinds.Count == 1 ? 0 : await ControllerOf(player.Id).ChooseOptionAsync(ViewFor(player.Id), new OptionRequest(
                    $"{flare.Name}: add one mana of which type?", flare.Id, kinds.Select(k => k.ToString()).ToList(), OptionKind.Other));
                Require(pick >= 0 && pick < kinds.Count, "Choose one of the types.");
                player.ManaPool.Add(kinds[pick]);
                Emit(new ManaAdded(player.Id, kinds[pick], flare.Id));
                await DealDamageAsync(source, null, player.Id, 1);
            }
        if (option is { AddsCounter: { } addsCounter }) PutCounters(source, addsCounter, 1, player.Id);
        if (option is { ExileSelf: true }) await MoveCardAsync(source.Id, Zone.Exile);
        if (option is { CopyNextInstantOrSorcery: true }) State.CopyNextInstantOrSorcery.Add((player.Id, State.TurnNumber, 1, false, int.MaxValue));
        if (option?.WhenNextCast is { } whenNext)
            State.WhenNextCast.Add((new DelayedTrigger(source.Id, whenNext.Ability, player.Id, 0) { SourceVersion = source.Version }, whenNext.Spells, State.TurnNumber));
        ManaPoolChanged();
    }

    /// <summary>Something counts unspent mana ("gets +1/+1 for each unspent mana you have"): its value follows the pool.</summary>
    private void ManaPoolChanged()
    {
        if (State.Battlefield.Select(State.GetCard).Any(c => c.Definition.UnspentManaBecomesColorless || c.Definition.UnspentManaBecomesRed)) RecomputeContinuousEffects();
    }

    /// <summary>
    /// "Whenever you tap a permanent for {C}, add an additional {C}": a triggered mana ability (rule 605.1b), resolved at once, for each
    /// permanent of the player that has it.
    /// </summary>
    /// <summary>The land whose mana ability is resolving while lands produce {B} instead, and whether its {B} was added.</summary>
    private CardId? _blackInsteadOf;
    private bool _blackInsteadAdded;

    private void AddExtraColorless(Player player, Card tapped)
    {
        int extra = State.PermanentsControlledBy(player.Id).Count(c => (c.Replaces & Replacements.ExtraColorlessWhenTappedForColorless) != 0);
        for (int i = 0; i < extra; i++)
        {
            player.ManaPool.Add(ManaType.Colorless);
            Emit(new ManaAdded(player.Id, ManaType.Colorless, tapped.Id));
        }
    }

    /// <summary>Cards being cast for their miracle cost right now.</summary>
    private readonly Dictionary<CardId, ManaCost> _miracleCost = new();

    private static readonly TriggeredAbility MadnessTrigger = new()
    {
        Trigger = TriggerEvent.DiscardedThis,
        Effects = new Effect[] { new CastWithMadness() },
        Text = "Madness: you may cast it by paying its madness cost. If you don't, put it into your graveyard.",
    };

    private static readonly TriggeredAbility MiracleTrigger = new()
    {
        Trigger = TriggerEvent.YouDrawCard,
        Effects = new Effect[] { new CastForMiracle() },
        Text = "Miracle: you may cast it by paying its miracle cost.",
    };

    /// <summary>The resolving spell exiles itself ("then you exile [this]") / goes to the bottom of its owner's library.</summary>
    private CardId? _exileResolvingSpell;

    /// <summary>The spell resolving now (it left the stack as it began to resolve): what it targets, for triggers on the damage it deals.</summary>
    private SpellOnStack? _resolvingSpell;
    private CardId? _spellToLibraryBottom;

    /// <summary>The resolving spell that said "return [this] to its owner's hand".</summary>
    private CardId? _spellToHand;

    /// <summary>Cards being cast "without paying their mana cost" from the hand right now.</summary>
    private readonly HashSet<CardId> _castFree = new();

    /// <summary>"Cast that card by discarding a card rather than paying its mana cost": the non-mana cost of such a free cast.</summary>
    private readonly Dictionary<CardId, ExtraCost> _castFreeExtra = new();

    /// <summary>Spells being cast now that, as creatures, gain haste and "At the beginning of the end step, sacrifice this creature" (the cast is the one in progress).</summary>
    private readonly HashSet<CardId> _hasteAndSacrificeCasts = new();

    /// <summary>
    /// Casts a card without paying its mana cost as part of an effect that's resolving (rule 608.2g): the permission
    /// lasts only for this cast, so a cast that's backed out of or can't be completed leaves nothing behind.
    /// <paramref name="hasteOnEnter"/> is a rider that applies only if the spell is actually cast.
    /// </summary>
    private async Task<bool> CastNowWithoutPayingAsync(Player player, CardId cardId, bool hasteOnEnter = false, bool hasteAndSacrifice = false, bool exileAfter = false)
    {
        var card = State.GetCard(cardId);
        if (hasteAndSacrifice) _hasteAndSacrificeCasts.Add(cardId);
        bool hadHaste = card.HasteOnEnter;
        if (hasteOnEnter) card.HasteOnEnter = true;
        _castFree.Add(cardId);
        bool cast = false;
        try { cast = await CastSpellAsync(player, cardId, exileAfter: exileAfter); }
        finally
        {
            _castFree.Remove(cardId);
            _hasteAndSacrificeCasts.Remove(cardId);
            if (!cast) card.HasteOnEnter = hadHaste;
        }
        return cast;
    }

    /// <summary>"That copy costs {2} less to cast": copies being cast now, while the effect that made them resolves.</summary>
    private readonly Dictionary<CardId, int> _copyCostLess = new();

    /// <summary>How much generic mana the reductions that apply take off casting the card (601.2f).</summary>
    private int CostReductionFor(Card card, PlayerId caster, IReadOnlyList<ChosenTarget>? targets)
    {
        int total = _copyCostLess.GetValueOrDefault(card.Id);
        if (card.Definition.SelfCostReduction is { AmountFrom: { } amountFrom, ColorTimesAmount: false })
            total += Math.Max(0, Eval(amountFrom, new EffectContext(caster, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>())));
        if (card.Definition.SelfCostReduction is { IfTargets: not null } byTarget)
        {
            if (ReducedByTargets(card, caster, targets)) total += byTarget.Amount;
        }
        else if (card.Definition.SelfCostReduction is { IfAdditionalCostPaid: true }) { } // applied with the cast's choices (CastingCosts)
        else for (var self = card.Definition.SelfCostReduction; self is not null; self = self.Also)
        {
            if (self.PerPermanent is { } perPermanent)
                total += self.Amount * State.Battlefield.Select(State.GetCard).Count(c => Matches(perPermanent, c, c.Controller, card, caster));
            else if (self.PerGraveyardCard is { } perCard)
                total += self.Amount * State.GetPlayer(caster).Graveyard.Select(State.GetCard)
                    .Count(c => Matches(perCard with { Controller = ControllerFilter.Any }, c, caster, card, caster));
            else if (self.ByTotalPower)
                total += self.Amount * State.PermanentsControlledBy(caster)
                    .Where(c => c.IsCreature && (self.PowerFilter is not { } pf || Matches(pf, c, c.Controller, card, caster))).Sum(c => Math.Max(0, c.Power));
            else if (self.Condition is null || Holds(self.Condition, caster, card))
                total += self.Amount;
        }
        if (card.Definition.Undaunted) total += State.OpponentsOf(caster).Count(); // "costs {1} less to cast for each opponent"
        // "The next artifact creature spell you cast this turn has undaunted": each such grant is one more instance (702.125b).
        total += State.NextSpellUndaunted.Count(g => g.Player == caster && g.Turn == State.TurnNumber
                                                     && Matches(g.Spells with { Controller = ControllerFilter.Any }, card, caster, card, caster)) * State.OpponentsOf(caster).Count();
        // "The next noncreature spell you cast this turn has affinity for artifacts" (each instance counts, 702.41b).
        if (!card.IsCreature && State.GetPlayer(caster).NextNoncreatureSpellAffinityThisTurn is > 0 and var affinity)
            total += affinity * State.PermanentsControlledBy(caster).Count(c => c.Is(CardType.Artifact));
        foreach (var turnReduction in State.GetPlayer(caster).SpellCostReductionsThisTurn)
            if (Matches(turnReduction.Filter with { Controller = ControllerFilter.Any }, card, caster, card, caster)) total += turnReduction.Amount;
        if (ExiledWithPlayRightFor(card, caster) is { } exiledWithRight) total += exiledWithRight.CostLess; // "spells you cast this way cost {2} less"
        // Eminence (a commander's ability that also works from the command zone).
        var reducers = State.PermanentsControlledBy(caster).Select(p => (Card: p, Abilities: (IEnumerable<AbilityDefinition>)p.Abilities))
            .Concat(OthersAllPlayerReducers(caster))
            .Concat(State.GetPlayer(caster).Command.Select(State.GetCard).Where(c => c.Id != card.Id)
                .Select(c => (Card: c, Abilities: c.Definition.Abilities.Where(x => x is SpellCostReduction { FromCommandZone: true }))));
        foreach (var (permanent, abilities) in reducers)
            foreach (var reduction in abilities.OfType<SpellCostReduction>().Where(r => r.Color is null && r.Colors is null))
                if (ReductionApplies(reduction, permanent, card, caster) && (reduction.IfTargets is not { } wantedTarget || ReducedByTargets(card, caster, targets, wantedTarget))
                    && TargetsWhatReduces(reduction, permanent, card, caster, targets))
                    total += ReductionAmount(reduction, permanent, caster) * (reduction.PerTarget is { } each ? TargetsReducing(each, permanent, card, caster, targets) : 1)
                        * (reduction.PerTypeSharedWithExiled ? TypesSharedWithExiled(permanent, card) : 1);
        return total;
    }

    /// <summary>
    /// How many different targets of the spell match a "for each [creature] it targets" reduction. Before targets are chosen, the best case: one
    /// for each of its targets, or as many as there are for a spell with any number of them at no extra cost.
    /// </summary>
    private int TargetsReducing(ObjectFilter filter, Card permanent, Card card, PlayerId caster, IReadOnlyList<ChosenTarget>? targets)
    {
        bool Counts(Target t) => t.Card is { } id && State.GetCard(id) is var aimed && Matches(filter, aimed, aimed.Controller, permanent, permanent.Controller);
        if (targets is not null) return targets.Select(t => t.Target).Where(Counts).Distinct().Count();
        if (CastingTargets(card.Definition) is not { } ability) return 0;
        bool dearer = card.Definition.ExtraTargetCost > 0 || card.Definition.ExtraTargetCostMana is not null;
        var legal = ability.Targets.Select(spec => (Spec: spec, Matching: LegalTargets(spec, caster, card.Id).Where(Counts).ToList())).ToList();
        return Math.Min(legal.Sum(l => l.Spec.AnyNumber && !dearer ? l.Matching.Count : Math.Min(1, l.Matching.Count)), legal.SelectMany(l => l.Matching).Distinct().Count());
    }

    private int ReductionAmount(SpellCostReduction reduction, Card permanent, PlayerId caster) =>
        reduction.AmountFrom is { } from
            ? Math.Max(0, Eval(from, new EffectContext(caster, permanent, Array.Empty<ChosenTarget>(), Array.Empty<bool>())))
            : reduction.Amount;

    /// <summary>
    /// "Costs less to cast if it targets a [filter]": the chosen targets qualify, or, before targets are chosen, some legal target does
    /// (the best case).
    /// </summary>
    private bool ReducedByTargets(Card card, PlayerId caster, IReadOnlyList<ChosenTarget>? targets, ObjectFilter? filter = null)
    {
        if ((filter ?? card.Definition.SelfCostReduction?.IfTargets) is not { } wanted) return false;
        var candidates = targets?.Where(t => t.Target.Card is not null).Select(t => State.GetCard(t.Target.Card!.Value))
                         ?? (CastingTargets(card.Definition)?.Targets.SelectMany(spec => LegalTargets(spec, caster, card.Id))
                             .Where(t => t.Card is not null).Select(t => State.GetCard(t.Card!.Value)) ?? Enumerable.Empty<Card>());
        return candidates.Any(c => Matches(wanted with { Controller = ControllerFilter.Any }, c, c.Controller, card, caster));
    }

    /// <summary>A spell's cost after the "costs {U} less" abilities of the caster's permanents and of the spell itself (rule 118.7c).</summary>
    private ManaCost MinusColoredReductions(ManaCost cost, Card card, PlayerId caster, IReadOnlyList<ChosenTarget>? targets)
    {
        // "This spell costs {1}{U} less to cast if it targets an instant or sorcery spell": the colored part.
        if (card.Definition.SelfCostReduction is { Color: { } own, IfTargets: not null } && ReducedByTargets(card, caster, targets)) cost = cost.MinusColored(own, 1);
        if (card.Definition.SelfCostReduction is { Color: { } each, ColorTimesAmount: true, AmountFrom: { } times })
            cost = cost.MinusColoredOrGeneric(each, Math.Max(0, Eval(times, new EffectContext(caster, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>()))));
        foreach (var (permanent, colorAbilities) in State.PermanentsControlledBy(caster).Select(p => (Card: p, Abilities: (IEnumerable<AbilityDefinition>)p.Abilities)).Concat(OthersAllPlayerReducers(caster)))
            foreach (var reduction in colorAbilities.OfType<SpellCostReduction>())
                if ((reduction.Color is not null || reduction.Colors is not null) && ReductionApplies(reduction, permanent, card, caster))
                    foreach (var color in reduction.Colors ?? new[] { reduction.Color!.Value })
                        cost = reduction.ReducesGeneric
                            ? cost.MinusColoredOrGeneric(color, ReductionAmount(reduction, permanent, caster))
                            : cost.MinusColored(color, ReductionAmount(reduction, permanent, caster));
        return cost;
    }

    /// <summary>What a spell targets when cast: an instant/sorcery's targets, or an Aura's enchant target.</summary>
    private static AbilityDefinition? CastingTargets(CardDefinition definition) =>
        definition.Spell ?? ((definition.EnchantTarget ?? definition.MutateTarget) is { } wanted ? new SpellAbility { Targets = new[] { wanted } } : null);

    private Task ResolveTopOfStackAsync() => AsAbilityTargeting(State.Stack.Count > 0 && State.Stack[^1] is not SpellOnStack, () =>
        State.Stack.Count == 0 ? Task.FromResult(true) : ActingAsync(new ActingObject(State.Stack[^1].SourceCard, State.Stack[^1].Controller,
            (State.Stack[^1] as AbilityOnStack)?.Ability.Text, State.Stack[^1].Targets), async () => { await ResolveTopOfStackUnwrappedAsync(); return true; }));

    private async Task ResolveTopOfStackUnwrappedAsync()
    {
        var item = State.Stack[^1];
        State.Stack.RemoveAt(State.Stack.Count - 1);
        switch (item)
        {
            case SpellOnStack spell:
            {
                var card = State.GetCard(spell.Card);
                var discard = spell.Flashback ? Zone.Exile : Zone.Graveyard; // flashback: exiled whenever it leaves the stack
                if ((spell.Ability ?? card.Definition.Spell) is SpellAbility { ExileAfterResolving: true }) discard = Zone.Exile;
                _exileResolvingSpell = null;
                // A bestowed Aura spell whose target is illegal ceases to be bestowed and resolves as a creature spell (702.103e).
                bool unbestowed = false;
                if (card.Bestowed && item.Targets.Count > 0 && card.Definition.EnchantTarget is { } bestowedEnchant
                    && !IsStillLegal(item.Targets[0], bestowedEnchant, item.Controller, card.Id))
                {
                    card.Bestowed = false; // now a creature spell: no target to check, nothing to attach to
                    unbestowed = true;
                }
                // A mutating creature spell merges with its target instead of entering; with an illegal target it's a creature spell from now on (702.140b, c).
                if (card.Mutating)
                {
                    if (item.Targets is [{ Target.Card: { } mutateOnto }] && card.Definition.MutateTarget is { } mutateTarget
                        && IsStillLegal(item.Targets[0], mutateTarget, item.Controller, card.Id))
                    {
                        await MutateAsync(spell, card, State.GetCard(mutateOnto));
                        break;
                    }
                    card.Mutating = false;
                    unbestowed = true;
                }
                _resolvingSpell = spell;
                bool resolved;
                try { resolved = unbestowed || (spell.Ability ?? CastingTargets(card.Definition)) is not { } effect || await ApplyResolutionAsync(item, effect, card); }
                finally { _resolvingSpell = null; }
                if (!resolved)
                {
                    await MoveCardAsync(spell.Card, discard);
                    Emit(new FizzledOnResolution(spell.Card));
                    break;
                }
                // Paradigm (rule 702.192a): the first time a spell its controller controls with this name resolves, the delayed ability for the
                // rest of the game, copying this object as it is now; then "exile this spell".
                bool firstOfItsName = State.ResolvedSpellNames.Add((spell.Controller, card.Name));
                if (card.Definition.Paradigm)
                {
                    if (firstOfItsName) State.Paradigms.Add(new ParadigmTrigger(card.Id, spell.Controller, card.Definition));
                    discard = Zone.Exile;
                }
                // Epic (rule 702.50a): the spell's last abilities, for the rest of the game.
                if (card.Definition.Epic)
                {
                    State.GetPlayer(spell.Controller).CantCastSpellsRestOfGame = true;
                    State.Epics.Add(new EpicTrigger(card.Id, spell.Controller, spell, card.Definition with { Epic = false }));
                    Emit(new ChoiceMade(card.Id, $"{State.GetPlayer(spell.Controller).Name} can't cast spells for the rest of the game; {card.Name} is copied at the beginning of each of their upkeeps"));
                }
                // Cipher (rule 702.99a): the last instruction of the spell; a copy isn't represented by a card.
                if (card.Definition.Cipher && !card.Definition.IsToken && card.Zone == Zone.Stack) await CipherAsync(card, spell.Controller);
                if (card.Zone != Zone.Stack) break; // the spell moved itself (shuffled away, exiled...)
                if (_exileResolvingSpell == card.Id) discard = Zone.Exile;
                // "Exile that card with three time counters on it instead of putting it into your graveyard as it resolves."
                if (!card.Types.IsPermanent() && discard == Zone.Graveyard && State.SuspendOnResolution.Remove((card.Id, card.Version), out int timeCounters))
                {
                    await MoveCardAsync(spell.Card, Zone.Exile);
                    if (card.Zone == Zone.Exile)
                    {
                        card.Counters[CounterKind.Time] = timeCounters;
                        card.Suspended = true; // "if the exiled card doesn't have suspend, it gains suspend"
                    }
                    Emit(new SpellResolved(spell.Card));
                    break;
                }
                // "Exile that card with a dream counter on it instead of putting it into your graveyard as it resolves."
                if (!card.Types.IsPermanent() && discard == Zone.Graveyard && State.ExileWithCounterOnResolution.Remove((card.Id, card.Version), out var exiledKind))
                {
                    await MoveCardAsync(spell.Card, Zone.Exile);
                    if (card.Zone == Zone.Exile) card.Counters[exiledKind] = card.CounterCount(exiledKind) + 1; // not a permanent: no counter replacements
                    Emit(new SpellResolved(spell.Card));
                    break;
                }
                // "You may exile that spell instead of putting it into its owner's graveyard as it resolves" (exiled with that permanent).
                if (!card.Types.IsPermanent() && discard == Zone.Graveyard && State.ExileWithSourceOnResolution.Remove((card.Id, card.Version), out var exileWith)
                    && (exileWith.Chooser is not { } exileChooser || await ControllerOf(exileChooser).ChooseYesNoAsync(ViewFor(exileChooser), new YesNoRequest(
                        $"Exile {card.Name} with {State.GetCard(exileWith.Source).Name} instead of putting it into its owner's graveyard?", card.Id))))
                {
                    await MoveCardAsync(spell.Card, Zone.Exile);
                    if (card.Zone == Zone.Exile) card.ExiledWith = (exileWith.Source, exileWith.SourceVersion);
                    Emit(new SpellResolved(spell.Card));
                    break;
                }
                if (await ExileThenToHandAsync(spell, card, discard == Zone.Graveyard)) break;
                // "Exile that spell instead of putting it into your graveyard as it resolves. If you do, it becomes plotted."
                if (!card.Types.IsPermanent() && discard == Zone.Graveyard && State.PlotOnResolution.Remove((card.Id, card.Version)))
                {
                    await MoveCardAsync(spell.Card, Zone.Exile);
                    if (card.Zone == Zone.Exile)
                    {
                        card.PlottedTurn = State.TurnNumber;
                        Emit(new BecamePlotted(card.Id));
                    }
                    Emit(new SpellResolved(spell.Card));
                    break;
                }
                // "Put that card into your hand instead of into your graveyard as it resolves"; with rebound too, its controller chooses which applies (616.1).
                if (!card.Types.IsPermanent() && discard == Zone.Graveyard && State.ToHandOnResolution.Remove((card.Id, card.Version))
                    && !(card.CastFromHand && HasRebound(card)
                         && !await ControllerOf(card.Controller).ChooseYesNoAsync(ViewFor(card.Controller), new YesNoRequest(
                             $"Put {card.Name} into your hand instead of exiling it with rebound?", card.Id))))
                {
                    await MoveCardAsync(spell.Card, Zone.Hand);
                    Emit(new ChoiceMade(card.Id, "returned to its owner's hand as it resolved"));
                    Emit(new SpellResolved(spell.Card));
                    break;
                }
                if (!card.Types.IsPermanent() && discard == Zone.Graveyard && await ReboundAsync(card)) break;
                // Buyback (702.27a): "put this spell into its owner's hand instead of into that player's graveyard as it resolves".
                if (!card.Types.IsPermanent() && discard == Zone.Graveyard && spell.BuybackPaid)
                {
                    await MoveCardAsync(spell.Card, Zone.Hand);
                    Emit(new SpellResolved(spell.Card));
                    break;
                }
                if (_spellToHand == card.Id && !spell.Flashback)
                {
                    _spellToHand = null;
                    await MoveCardAsync(spell.Card, Zone.Hand);
                    Emit(new SpellResolved(spell.Card));
                    break;
                }
                if (_spellToLibraryBottom == card.Id && !spell.Flashback)
                {
                    _spellToLibraryBottom = null;
                    await MoveCardAsync(spell.Card, Zone.Library, toBottom: true);
                    Emit(new SpellResolved(spell.Card));
                    break;
                }
                // An Omen spell (the Omen subtype on its alternative characteristics) is shuffled into its owner's library as it resolves, not exiled.
                if (card.AsAdventure && !card.Definition.IsToken && card.PrintedDefinition.Adventure?.Subtypes.Contains("Omen") == true)
                {
                    await MoveCardAsync(spell.Card, Zone.Library);
                    Shuffle(State.GetPlayer(card.Owner));
                    Emit(new SpellResolved(spell.Card));
                    break;
                }
                if (card.AsAdventure && !card.Definition.IsToken)
                {
                    // A resolved Adventure goes on an adventure: exiled, castable from there later (rule 715.4).
                    await MoveCardAsync(spell.Card, Zone.Exile);
                    if (card.Zone == Zone.Exile) card.OnAdventure = true;
                    Emit(new SpellResolved(spell.Card));
                    break;
                }
                bool hasteOnEnter = card.HasteOnEnter;
                int castVersion = card.Version;
                // An Aura spell enters attached to the object it targeted (rule 303.4f).
                bool nightSide = EntersNightSide(card); // daybound: it enters as its back face, not an Aura
                var attachTo = card.Definition.EnchantTarget is not null && !nightSide ? item.Targets[0].Target.Card : null;
                _enteringAttachedPlayer = !nightSide && card.Definition.EnchantTarget is { Kind: TargetKind.Player } && item.Targets[0].Target.Player is { } enchanted ? (spell.Card, enchanted) : null;
                // Impending: it enters with N time counters (rule 702.176a).
                _enteringImpended = spell.Impended && card.Types.IsPermanent() ? spell.Card : null;
                _enteringOffspring = spell.OffspringPaid && card.Types.IsPermanent() ? spell.Card : null;
                _enteringEvoked = spell.Evoked && card.Types.IsPermanent() ? spell.Card : null;
                _enteringEscaped = spell.Escaped && card.Types.IsPermanent() ? spell.Card : null;
                _enteringProwled = spell.Prowled && card.Types.IsPermanent() ? spell.Card : null;
                _enteringSpell = card.Types.IsPermanent() ? spell : null;
                _enteringKickedWith = card.Types.IsPermanent() ? (spell.Card, spell.KickedWith) : null;
                _enteringWebSlung = spell.WebSlung && card.Types.IsPermanent() ? spell.Card : null;
                _enteringSneaked = spell.SneakAttack is not null && card.Types.IsPermanent() ? spell.Card : null;
                if (_enteringSneaked is not null) State.EntersTappedFromStack.Add((card.Id, card.Version));
                _enteringFewerLoyalty = spell.CompleatedFewer > 0 ? (spell.Card, spell.CompleatedFewer) : null;
                _enteringCastX = (spell.Card, spell.X);
                bool castAtInstantSpeed = card.CastAtInstantSpeed; // the move gives it a new object without that history
                // "Escapes with your choice of a +1/+1 counter or a flying counter on it" (702.138c): chosen as it enters.
                CounterKind? escapeChoice = null;
                if (spell.Escaped && card.Types.IsPermanent() && card.Definition.EscapesWithCounterChoice is { Count: > 0 } escapeKinds)
                {
                    var names = escapeKinds.Select(CounterName).ToList();
                    int pick = await ControllerOf(spell.Controller).ChooseOptionAsync(ViewFor(spell.Controller),
                        new OptionRequest($"{card.Name} escapes with your choice of counter", card.Id, names, OptionKind.Other));
                    Require(pick >= 0 && pick < names.Count, "Choose one of the counters.");
                    escapeChoice = escapeKinds[pick];
                    Emit(new ChoiceMade(card.Id, names[pick]));
                }
                await MoveCardAsync(spell.Card, card.Types.IsPermanent() ? Zone.Battlefield : discard, controller: spell.Controller, attachTo: attachTo,
                    kicked: spell.Kicked && card.Types.IsPermanent(), castFromHand: card.CastFromHand && card.Types.IsPermanent(),
                    wasCast: card.Types.IsPermanent() && !card.Definition.IsToken, timesKicked: spell.KickCount, squadPaid: spell.SquadCount,
                    withCounters: EnteringCounters(card, spell, escapeChoice),
                    // It enters with the face up that was up on the stack (rule 712.13).
                    transformed: card.Transformed && card.Types.IsPermanent());
                // Haunt on a spell (702.55a): "when this spell card is put into a graveyard after resolving".
                if (card.Zone == Zone.Graveyard && !card.Types.IsPermanent() && !card.Definition.IsToken && card.Has(Keyword.Haunt)) QueueHaunt(card, spell.Controller);
                if (card.Zone == Zone.Battlefield && castAtInstantSpeed && card.HasTextAbilities && card.Definition.SacrificeAtCleanupIfFlashed)
                    State.SacrificeAtNextCleanup.Add((card.Id, card.Version));
                _enteringImpended = null;
                _enteringOffspring = null;
                _enteringEvoked = null;
                _enteringEscaped = null;
                _enteringProwled = null;
                _enteringSpell = null;
                _enteringKickedWith = null;
                _enteringWebSlung = null;
                _enteringSneaked = null;
                _enteringFewerLoyalty = null;
                _enteringCastX = null;
                _enteringAttachedPlayer = null;
                // Each offspring ability it gained as it was cast triggers as it enters, if its cost was paid (702.175a).
                if (card.Zone == Zone.Battlefield)
                    for (int i = 0; i < spell.GrantedOffspringPaid; i++)
                        _pendingTriggers.Add(new PendingTrigger(card.Id, GrantedOffspringTrigger, card.Controller) { SourceVersion = card.Version });
                if (card.Zone == Zone.Battlefield && spell.Dashed)
                {
                    // Dash: it gains haste, and it returns to its owner's hand at the beginning of the next end step.
                    State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, new[] { Keyword.Haste }) { Timestamp = NewTimestamp() });
                    State.AtNextEndStepEffects.Add((card.Id, spell.Controller, card.Id, card.Version, new Effect[] { new ReturnToHand(Subject.Triggered) }, null, null));
                }
                if (card.Zone == Zone.Battlefield && spell.Blitzed) Blitzed(card, spell.Controller);
                // Sneak: a creature enters attacking what the returned creature was attacking (it was never declared as an attacker).
                if (card.Zone == Zone.Battlefield && spell.SneakAttack is { } sneakAttack && card.IsCreature && State.Combat is { } sneakCombat)
                    sneakCombat.Attacks.Add(new AttackInfo { Attacker = card.Id, Defender = sneakAttack.Defender, Planeswalker = sneakAttack.Planeswalker, Battle = IsBattleAttack(sneakAttack.Defender, sneakAttack.Planeswalker) });
                // Warp (702.185a): the permanent is exiled at the beginning of the next end step; its owner may cast it from exile on a later turn.
                if (card.Zone == Zone.Battlefield && spell.Warped) card.CastForWarp = true;
                if (card.Zone == Zone.Battlefield && spell.Warped)
                    State.AtNextEndStepEffects.Add((card.Id, spell.Controller, card.Id, card.Version, new Effect[] { new WarpExile() }, null, null));
                if (_copiesGainHasteAndSacrifice.Remove(card.Id) && card.Zone == Zone.Battlefield)
                    State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, new[] { Keyword.Haste })
                    {
                        Abilities = new AbilityDefinition[] { BindGranter(SacrificeThisAtEndStep, spell.Controller) }, Timestamp = NewTimestamp(),
                    });
                if (_copiesGainHaste.Remove(card.Id) && card.Zone == Zone.Battlefield)
                    State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, new[] { Keyword.Haste }) { Timestamp = NewTimestamp() });
                if (card.Zone == Zone.Battlefield && hasteOnEnter)
                    State.UntilEndOfTurn.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, new[] { Keyword.Haste }) { Timestamp = NewTimestamp() });
                if (card.Zone == Zone.Battlefield && State.HasteAndSacrificeOnEnter.Remove((spell.Card, castVersion)))
                    State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, new[] { Keyword.Haste })
                        { Timestamp = NewTimestamp(), Abilities = new AbilityDefinition[] { SacrificeThisCreatureAtEndStep } });
                Emit(new SpellResolved(spell.Card));
                break;
            }
            case AbilityOnStack ability:
                _resolvingCycling = ability.Ability is ActivatedAbility { IsCycling: true } ? ability.Source : null;
                bool abilityResolved = await ApplyResolutionAsync(item, ability.Ability, State.GetCard(ability.Source));
                _resolvingCycling = null;
                if (!abilityResolved)
                {
                    Emit(new FizzledOnResolution(ability.Source));
                    break;
                }
                Emit(new AbilityResolved(ability.Source, ability.Ability.Text));
                // The crew ability resolved: the Vehicle became crewed (rule 702.122d).
                if (IsCrewAbility(ability.Ability)
                    && State.GetCard(ability.Source) is { Zone: Zone.Battlefield } crewedVehicle)
                {
                    State.Crewed.Add((crewedVehicle.Id, crewedVehicle.Version, State.TurnNumber));
                    Emit(new BecameCrewed(crewedVehicle.Id));
                }
                break;
        }
    }

    /// <summary>
    /// The counters a resolving permanent spell enters with (rule 122.6, before its enters triggers look): impending's time counters
    /// (702.176a), "enters with X +1/+1 counters" and ravenous (702.156a), and the counters it escapes with (702.138c).
    /// </summary>
    private IReadOnlyList<(CounterKind Kind, int Count)>? EnteringCounters(Card card, SpellOnStack spell, CounterKind? escapeChoice = null)
    {
        if (!card.Types.IsPermanent()) return null;
        var counters = new List<(CounterKind Kind, int Count)>();
        if (spell.Impended) counters.Add((CounterKind.Time, card.Definition.ImpendingCount));
        // "If X is 5 or more, it enters with an additional X +1/+1 counters on it": one number of counters, put as one event.
        if (card.Definition.EntersWithXCounters && spell.X > 0)
            counters.Add((card.Definition.EntersWithCounterKind, spell.X * card.Definition.XCountersMultiplier
                + (card.Definition.ExtraXCountersIfXAtLeast is > 0 and var least && spell.X >= least ? spell.X : 0)));
        if (spell.Escaped && card.Definition.EscapesWithCounters > 0) counters.Add((CounterKind.PlusOnePlusOne, card.Definition.EscapesWithCounters));
        if (escapeChoice is { } chosenKind) counters.Add((chosenKind, 1));
        // "If it was cast using web-slinging, it enters with X +1/+1 counters, where X is the mana value of the returned creature."
        if (spell.WebSlung && card.Definition.WebSlingingCountersFromReturned && spell.WebSlungReturnedManaValue > 0)
            counters.Add((CounterKind.PlusOnePlusOne, spell.WebSlungReturnedManaValue));
        // "That creature enters with N additional +1/+1 counters on it" (from abilities that saw it cast).
        if (State.ExtraCountersOnEnter.Remove((spell.Card, card.Version), out var extra) && extra > 0) counters.Add((CounterKind.PlusOnePlusOne, extra));
        foreach (var other in State.OtherExtraCountersOnEnter.Where(o => o.Card == spell.Card && o.Version == card.Version).ToList())
        {
            State.OtherExtraCountersOnEnter.Remove(other);
            counters.Add((other.Kind, other.Count));
        }
        // A granted bloodthirst N: if an opponent was dealt damage this turn, N +1/+1 counters (each instance on its own, 702.54c).
        if (State.GrantedBloodthirst.Remove((spell.Card, card.Version), out var bloodthirst) && bloodthirst > 0
            && State.OpponentsOf(spell.Controller).Any(o => State.GetPlayer(o).DamageTakenThisTurn > 0))
            counters.Add((CounterKind.PlusOnePlusOne, bloodthirst));
        return counters.Count > 0 ? counters : null;
    }

    /// <summary>How many card types are among these cards (artifact, battle, creature, enchantment, instant, kindred, land, planeswalker, sorcery).</summary>
    private int CardTypesAmong(IEnumerable<CardId> cards)
    {
        var defs = cards.Select(id => State.GetCard(id).Definition).ToList();
        return new[] { CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Instant, CardType.Kindred, CardType.Land, CardType.Planeswalker, CardType.Sorcery }
            .Count(t => defs.Any(d => d.Is(t)));
    }
}
