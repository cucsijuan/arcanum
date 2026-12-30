// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using static Arcanum.Bots.Evaluation;

namespace Arcanum.Bots;

/// <summary>
/// A computer opponent with simple, readable heuristics: develop the board on curve, use removal on the biggest
/// threat, attack when it's safe or lethal, block to survive and trade well, and use tricks in combat.
/// It decides only from its own <see cref="GameView"/> plus the printed rules of cards it can see.
/// </summary>
public sealed partial class BotController : IPlayerController
{
    private readonly PlayerId _me;

    /// <summary>Turn number when each opponent last attacked us: recent attackers are treated as bigger threats.</summary>
    private readonly Dictionary<PlayerId, int> _lastAttackedUs = new();
    private Func<CardId, CardDefinition?> _definitions = _ => null;

    /// <summary>Keep any opening hand (prepared scenarios and the sandbox, where hands are set up on purpose).</summary>
    public bool AlwaysKeep { get; set; }

    /// <summary>Optional pause before visible actions so a person can follow what the bot does.</summary>
    public Func<Task>? Pace { get; set; }

    public BotController(PlayerId me) => _me = me;

    /// <summary>
    /// Bots playing the players this one controls during their turns (rule 722.4): a decision whose view is another
    /// player's is that player's to make, so it is made as that player, with this bot's settings.
    /// </summary>
    private readonly Dictionary<PlayerId, BotController> _controlled = new();

    private BotController For(GameView view)
    {
        if (!_controlled.TryGetValue(view.Viewer, out var bot))
        {
            bot = new BotController(view.Viewer) { AlwaysKeep = AlwaysKeep, Pace = Pace, Level = Level };
            bot.UseCardRules(_definitions);
            _controlled[view.Viewer] = bot;
        }
        return bot;
    }

    /// <summary>
    /// How to read the printed rules of a card by id. The bot only asks about cards visible in its view
    /// (its hand, the battlefield, the stack), so it never learns hidden information.
    /// </summary>
    public void UseCardRules(Func<CardId, CardDefinition?> definitions) => _definitions = definitions;

    private CardDefinition? Rules(GameView view, CardId id) =>
        view.FindCard(id) is { IsHidden: false } ? _definitions(id) : null;

    /// <summary>What casting it means: the card, its Adventure, or the back face of a modal double-faced card.</summary>
    private CardDefinition? SpellRules(GameView view, CastSpell cast) =>
        Rules(view, cast.Card) is { } rules
            ? cast.Back ? rules.BackFace
            : cast.Half is { } half && rules.SplitHalves is { } halves ? (half == CardDefinition.FusedHalves ? rules.AsFused() : halves[half])
            : cast.Adventure ? rules.Adventure : rules.Adventure is not null ? rules with { Adventure = null } : rules
            : null;

    /// <summary>The mana cost of the face being cast.</summary>
    private static string? CastCost(GameView view, CastSpell cast) =>
        view.FindCard(cast.Card) is { } card ? cast.Back ? card.OtherFace?.ManaCost : card.ManaCost : null;

    private async Task PaceAsync()
    {
        if (Pace is not null) await Pace();
    }

    // ---------------------------------------------------------------- opening hand

    public Task<bool> KeepHandAsync(GameView view, int mulligansTaken)
    {
        if (view.Viewer != _me) return For(view).KeepHandAsync(view, mulligansTaken);
        var hand = view.Self.Hand;
        int lands = hand.Count(c => (c.Types & CardType.Land) != 0);
        bool keep = AlwaysKeep || mulligansTaken >= 2 || SloppyKeep(view) || (lands >= 2 && lands <= hand.Count - 2 && (!Uses(PlanParts.Mulligan) || HandHasColors(view)));
        return Task.FromResult(keep);
    }

    public Task<IReadOnlyList<CardId>> ChooseCardsToBottomAsync(GameView view, int count) => view.Viewer != _me ? For(view).ChooseCardsToBottomAsync(view, count) :
        Task.FromResult<IReadOnlyList<CardId>>(LeastUseful(view, count));

    public Task<IReadOnlyList<CardId>> ChooseDiscardAsync(GameView view, int count) => view.Viewer != _me ? For(view).ChooseDiscardAsync(view, count) :
        Task.FromResult<IReadOnlyList<CardId>>(LeastUseful(view, count));

    /// <summary>Modes picked for each source's latest modal spell or ability, to choose its targets accordingly.</summary>
    private readonly Dictionary<CardId, IReadOnlyList<int>> _lastModes = new();

    public Task<IReadOnlyList<int>?> ChooseModesAsync(GameView view, ModeRequest request)
    {
        if (view.Viewer != _me) return For(view).ChooseModesAsync(view, request);
        var rules = Rules(view, request.Source) ?? _definitions(request.Source);
        var ability = rules?.Spell?.Modes is not null ? rules.Spell : rules?.Abilities.FirstOrDefault(a => a.Modes is not null);
        var scores = request.Possible.ToDictionary(i => i, i => ability?.Modes is { } modes ? SpellScore(view, modes[i].AsAbility()) : 1);
        var ranked = request.Possible
            .Where(i => !request.Modes[i].Contains("lose the game", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(i => scores[i])
            .ToList();
        if (ranked.Count < request.Min) ranked = request.Possible.ToList();
        // The modes it must choose, then the optional ones only when they do something for it ("one or both" with
        // nothing worth the second mode is cast with one).
        int count = Math.Max(request.Min, Math.Min(request.Max, ranked.Count(i => scores[i] > 0)));
        var chosen = ranked.Take(Math.Min(count, ranked.Count)).OrderBy(i => i).ToList();
        _lastModes[request.Source] = chosen;
        return Task.FromResult<IReadOnlyList<int>?>(chosen);
    }

    /// <summary>The color or creature type most common among the bot's own visible cards.</summary>
    public Task<int> ChooseOptionAsync(GameView view, OptionRequest request)
    {
        if (view.Viewer != _me) return For(view).ChooseOptionAsync(view, request);
        if (request.Suggested is { } suggested) return Task.FromResult(suggested);
        if (request.Kind == OptionKind.CardName) return Task.FromResult(ChooseCardName(view, request));
        if (request.Kind == OptionKind.Other && CostChoice(view, request) is { } way) return Task.FromResult(way);
        // A creature mutating onto another: the one with the greater power and toughness gives them.
        if (request.Kind == OptionKind.MutateOver)
            return Task.FromResult(request.Source is { } mutating && (Rules(view, mutating) ?? _definitions(mutating)) is { } spell && request.About is { } about && view.FindCard(about) is { } under
                && (spell.Power ?? 0) + (spell.Toughness ?? 0) < (under.BasePower ?? 0) + (under.BaseToughness ?? 0) ? 1 : 0);
        if (TapOrUntapChoice(view, request) is { } tapOrNot) return Task.FromResult(tapOrNot);
        // A card type to have protection from: creatures are what attacks and blocks.
        if (request.Prompt.Contains("card type", StringComparison.OrdinalIgnoreCase)
            && request.Options.ToList().FindIndex(o => o.Equals("Creature", StringComparison.OrdinalIgnoreCase)) is var creature and >= 0)
            return Task.FromResult(creature);
        // "Choose a land type" (landwalk of the chosen type): the type the opponents' lands have most.
        if (request.Prompt.EndsWith(": choose a land type", StringComparison.Ordinal))
        {
            var theirLands = view.Battlefield.Where(c => c.Controller != _me && !c.IsHidden && _definitions(c.Id) is { } d && d.Types.HasFlag(Arcanum.Engine.Cards.CardType.Land)).ToList();
            var counts = request.Options.Select(o => theirLands.Count(c => _definitions(c.Id)!.Subtypes.Contains(o))).ToList();
            return Task.FromResult(counts.IndexOf(counts.Max()));
        }
        // "Choose a player" for its own permanent (protection from the chosen player): an opponent, the one with the most life.
        if (request.Prompt.EndsWith("choose a player", StringComparison.OrdinalIgnoreCase)
            && view.Players.Where(p => p.Id != _me && request.Options.Contains(p.Name)).OrderByDescending(p => p.Life).FirstOrDefault() is { } foe)
            return Task.FromResult(request.Options.ToList().IndexOf(foe.Name));
        // An opponent's piles, one of which they get back ("the pile … exiles (the other returns to the battlefield)"): exile the bigger one.
        if (request.Prompt.Contains("exiles (the other returns", StringComparison.Ordinal))
        {
            static int Size(string label) => label.IndexOf('(') is var open and >= 0 && label.IndexOf(')', open) is var close and > 0
                && int.TryParse(label[(open + 1)..close], out var n) ? n : 0;
            return Task.FromResult(Size(request.Options[0]) >= Size(request.Options[^1]) ? 0 : request.Options.Count - 1);
        }
        var mine = view.Battlefield.Where(c => c.Controller == _me).Concat(view.Self.Hand).Where(c => !c.IsHidden).ToList();
        int best = 0, bestScore = -1;
        for (int i = 0; i < request.Options.Count; i++)
        {
            var option = request.Options[i];
            int score = request.Kind switch
            {
                OptionKind.Color => mine.Count(c => c.ManaCost?.Contains("{" + ColorLetter(option) + "}") == true || c.Colors.Contains(ColorLetter(option))),
                OptionKind.CreatureType => mine.Count(c => _definitions(c.Id)?.Subtypes.Contains(option) == true),
                _ => 0,
            };
            if (score > bestScore) { best = i; bestScore = score; }
        }
        return Task.FromResult(best);
    }

    /// <summary>
    /// A card name: for its own permanent ("activated abilities of sources with the chosen name …") the name of an opponent's
    /// visible permanent with the most abilities; asked by an opponent's effect ("that player chooses a card name"), the name
    /// of its own best creature card it can see, which is what the opponent would most like to find.
    /// </summary>
    private int ChooseCardName(GameView view, OptionRequest request)
    {
        bool ours = request.Source is { } source && view.FindCard(source) is { } src && src.Controller == _me;
        var candidates = ours
            ? view.Battlefield.Where(c => c.Controller != _me && !c.IsHidden).OrderByDescending(c => c.AbilityTexts.Count).ThenByDescending(c => ManaValue(c.ManaCost))
            : view.Self.Hand.Concat(view.Self.Graveyard).Concat(view.Battlefield.Where(c => c.Owner == _me))
                .Where(c => !c.IsHidden && (c.Types & CardType.Creature) != 0 && !c.IsToken).OrderByDescending(CreatureValue);
        foreach (var card in candidates)
        {
            int index = request.Options.ToList().IndexOf(card.Name ?? "");
            if (index >= 0) return index;
        }
        return 0;
    }

    private static string ColorLetter(string color) => color switch { "Blue" => "U", _ => color[..1] };

    /// <summary>
    /// A choice among ways to pay ("choose the additional cost", "you may sacrifice a Food or pay {2}{W}"): mana rather than
    /// giving up a permanent or a card, and an optional payment declined when what it gives isn't worth it. Null: not a cost.
    /// </summary>
    private int? CostChoice(GameView view, OptionRequest request)
    {
        bool optional = request.Options.Count > 0 && request.Options[^1] == "Don't pay";
        if (!optional && !request.Prompt.EndsWith(": choose the additional cost", StringComparison.Ordinal)) return null;
        int mana = request.Options.ToList().FindIndex(o => (o.StartsWith('{') || o.StartsWith("Pay {", StringComparison.Ordinal)) && !o.Contains(" and ", StringComparison.Ordinal));
        if (mana >= 0) return mana;
        if (optional && request.Source is { } source && FindMayPay(view, source, request.Prompt) is { Options: { } ways } pay
            && !ways.Any(w => PaymentWorthIt(view, source, pay, w.Extra))) return request.Options.Count - 1;
        return 0;
    }

    /// <summary>The "you may pay … If you do, …" of a source with this prompt, if any.</summary>
    private MayPay? FindMayPay(GameView view, CardId source, string prompt)
    {
        var rules = Rules(view, source) ?? _definitions(source);
        if (rules is null) return null;
        var abilities = rules.Spell is { } spell ? rules.Abilities.Append(spell) : rules.Abilities;
        return abilities.SelectMany(a => AllEffects(a.Effects)).OfType<MayPay>().FirstOrDefault(m => m.Prompt == prompt);
    }

    private static IEnumerable<Effect> AllEffects(IEnumerable<Effect> effects)
    {
        foreach (var effect in effects)
        {
            yield return effect;
            var inner = effect switch
            {
                MayDo m => m.Effects, MayPay m => m.Else is { } e ? m.Effects.Concat(e) : m.Effects, MayPayX m => m.Effects,
                IfThen i => i.Else is { } e ? i.Then.Concat(e) : i.Then,
                _ => null,
            };
            if (inner is not null) foreach (var e in AllEffects(inner)) yield return e;
        }
    }

    /// <summary>
    /// Whether to sacrifice for an optional payoff: never the commander, and only what is worth less than the payoff, or, for
    /// a look at the top of the library (surveil, scry), something cheap when there are no spells left in hand to cast.
    /// Paying mana or life is left as it was (yes).
    /// </summary>
    private bool PaymentWorthIt(GameView view, CardId source, MayPay pay, ExtraCost? extra)
    {
        // "You may discard a card. If you do, …": worth it when the payoff beats the least worth card in hand.
        if (extra is { Discard: > 0, Sacrifice: null }) return DiscardTrade(view, extra.Discard, pay.Effects) >= 0;
        if (extra is not { Sacrifice: { } filter }) return true;
        var given = SacrificeCandidates(view, filter, source).OrderBy(KeepValue).Take(extra.SacrificeCount).ToList();
        if (given.Count < extra.SacrificeCount || given.Any(c => c.IsCommander)) return false;
        double lost = given.Sum(KeepValue), gain = PayoffValue(pay.Effects);
        if (gain >= lost) return true;
        bool selection = Unwrapped(pay.Effects).All(e => e is Scry or Surveil or DrawCards);
        return selection && NeedsCards(view) && given.All(c => KeepValue(c) <= CheapPermanent);
    }

    /// <summary>Roughly what effects done for us are worth, on the scale of <see cref="KeepValue"/>.</summary>
    private static double PayoffValue(IEnumerable<Effect> effects) => Unwrapped(effects).Sum(effect => effect switch
    {
        DrawCards d when d.Who.Kind == SubjectKind.You => 1.5 * d.Count.Estimate,
        CreateTokens t => 2 * t.Count.Estimate,
        Scry s => 0.4 * s.Count,
        Surveil s => 0.4 * s.Count,
        DealDamage d => d.Amount.Estimate,
        GainLife g => 0.3 * g.Amount.Estimate,
        AddCounters { Kind: CounterKind.PlusOnePlusOne } a => 1.5 * a.Count.Estimate,
        _ => 1.0,
    });

    /// <summary>
    /// Use everything available for X; a loyalty cost of −X keeps the planeswalker alive; X paid in life is the X planned when
    /// the spell was chosen, and never all our life.
    /// </summary>
    public Task<int> ChooseNumberAsync(GameView view, NumberRequest request)
    {
        if (view.Viewer != _me) return For(view).ChooseNumberAsync(view, request);
        if (request.Suggested is { } suggested) return Task.FromResult(Math.Clamp(suggested, request.Min, request.Max));
        // Assist: another player's spell; no help for an opponent.
        if (request.Prompt.StartsWith("Assist:", StringComparison.Ordinal)) return Task.FromResult(request.Min);
        int chosen = request.Prompt.Contains("loyalty counters", StringComparison.Ordinal) ? Math.Max(request.Min, request.Max - 1) : request.Max;
        if (request.Prompt.Contains("pay X life", StringComparison.Ordinal))
        {
            int planned = request.Source is { } planFor && _plannedLifeX.Remove(planFor, out int x) ? x : 0;
            chosen = Math.Max(request.Min, Math.Min(Math.Min(planned, request.Max), view.Self.Life - 1));
        }
        // "You may pay any amount of life": keep at least half of it, and never go below 7.
        if (request.Prompt.Contains("pay how much life", StringComparison.Ordinal))
            chosen = Math.Max(request.Min, Math.Min(request.Max, view.Self.Life - Math.Max(7, (view.Self.Life + 1) / 2)));
        // "Target artifact with mana value X", "target creature with power X": the largest X that one of the opponents' permanents has
        // (one of ours when none fits), so the spell has a target.
        if (request.Prompt.EndsWith(": choose X", StringComparison.Ordinal) && request.Source is { } exactFor
            && Rules(view, exactFor) is { } exactRules
            && (exactRules.Spell?.Targets ?? exactRules.Abilities.OfType<ActivatedAbility>().SelectMany(a => a.Targets))
                .FirstOrDefault(t => t.Filter is { ManaValueIsX: true } or { PowerIsX: true }) is { } exact)
        {
            int ValueOf(CardView c) => exact.Filter!.ManaValueIsX ? ManaValue(c.ManaCost) - System.Text.RegularExpressions.Regex.Matches(c.ManaCost ?? "", @"\{X\}").Count : c.Power ?? -1;
            var fits = view.Battlefield.Where(c => !c.IsHidden && Matches(c, exact.Kind)).Select(c => (Value: ValueOf(c), Theirs: c.Controller != _me))
                .Where(f => f.Value >= request.Min && f.Value <= request.Max).ToList();
            // "Target creature card with mana value X from your graveyard": the largest that card it could return.
            if (exact.Kind == TargetKind.GraveyardCard)
                fits = view.Players.Where(p => exact.Controller != ControllerFilter.You || p.Id == _me).SelectMany(p => p.Graveyard)
                    .Where(c => exact.Filter!.Types == 0 || (c.Types & exact.Filter.Types) != 0)
                    .Select(c => (Value: ValueOf(c), Theirs: false)).Where(f => f.Value >= request.Min && f.Value <= request.Max).ToList();
            if (fits.Count > 0) chosen = fits.OrderByDescending(f => f.Theirs).ThenByDescending(f => f.Value).First().Value;
        }
        if (request.Source is { } source) _announcedX[source] = chosen; // X is announced before targets (rule 601.2b)
        return Task.FromResult(chosen);
    }

    /// <summary>The X the spell or ability being judged or targeted has, when known (null: planned as a rough 2).</summary>
    private int? _x;

    /// <summary>The last number each source announced (its X), for choosing its targets.</summary>
    private readonly Dictionary<CardId, int> _announcedX = new();

    /// <summary>The X planned for a spell whose X is paid in life ("pay X life"), from when it was chosen to cast.</summary>
    private readonly Dictionary<CardId, int> _plannedLifeX = new();

    /// <summary>
    /// The best X to pay in life for a spell, and its score less the life: the smallest X that does the most good, keeping at
    /// least a quarter of our life (and 6) in hand. 0 when no X is worth it.
    /// </summary>
    private (double Score, int X) BestLifeX(GameView view, AbilityDefinition spell)
    {
        int life = view.Self.Life;
        int most = life - Math.Max(6, life / 4);
        (double Score, int X) best = (0, 0);
        for (int x = 1; x <= most; x++)
        {
            _x = x;
            double score = SpellScore(view, spell) - 0.2 * x;
            if (score > best.Score) best = (score, x);
        }
        _x = null;
        return best.Score >= 2 ? best : (0, 0);
    }

    /// <summary>The largest X a spell with this cost could have now: our untapped lands and floating mana, less the rest of the cost.</summary>
    private int AffordableX(GameView view, string cost)
    {
        int xs = 0;
        for (int i = cost.IndexOf("{X}", StringComparison.Ordinal); i >= 0; i = cost.IndexOf("{X}", i + 3, StringComparison.Ordinal)) xs++;
        return Math.Max(0, (AvailableMana(view) - (ManaValue(cost) - xs)) / Math.Max(1, xs)); // ManaValue counts each {X} as 1
    }

    public Task<IReadOnlyList<CardId>> ChooseCardsAsync(GameView view, CardChoiceRequest request)
    {
        if (view.Viewer != _me) return For(view).ChooseCardsAsync(view, request);
        int lands = view.Battlefield.Count(c => c.Controller == _me && (c.Types & CardType.Land) != 0)
                    + view.Self.Hand.Count(c => (c.Types & CardType.Land) != 0);
        // Lands are dead draws once there are enough; spells far above the mana available are slow.
        bool Unwanted(CardView c) => (c.Types & CardType.Land) != 0 ? lands >= 5 : ManaValue(c.ManaCost) > lands + 2;
        double Value(CardView c) => request.Purpose == CardChoicePurpose.Sacrifice ? KeepValue(c) + OnBoardSynergy(view, c)
            : ((c.Types & CardType.Creature) != 0 ? CreatureValue(c) : 1 + ManaValue(c.ManaCost))
              + (request.Purpose is CardChoicePurpose.ToHand or CardChoicePurpose.ToBattlefield or CardChoicePurpose.Keep ? Wanted(view, c, lands) : 0);

        // Banding (rule 702.22c): every other attacker with banding, and the best one without.
        if (request.Prompt.StartsWith("Form a band with", StringComparison.Ordinal))
        {
            bool Bands(CardView c) => c.Keywords.Contains("Banding");
            var band = request.Options.Where(Bands).Concat(request.Options.Where(c => !Bands(c)).OrderByDescending(Value).Take(1));
            return Task.FromResult<IReadOnlyList<CardId>>(band.Select(c => c.Id).ToList());
        }

        IEnumerable<CardView> picks = request.Purpose switch
        {
            CardChoicePurpose.ScryToBottom or CardChoicePurpose.SurveilToGraveyard => request.Options.Where(Unwanted),
            CardChoicePurpose.ToHand or CardChoicePurpose.ToBattlefield or CardChoicePurpose.Keep => request.Options.OrderByDescending(Value).Take(request.Max),
            // "A source of your choice": the opponents' most dangerous creature.
            // -1/-1 counters: on the least valuable creature that survives them, else on the least valuable one.
            // Life for creatures: the most valuable ones, keeping half the life.
            CardChoicePurpose.PayLife => request.Options.OrderByDescending(Value)
                .Take(request.Amount <= 0 ? request.Max : Math.Min(request.Max, view.Self.Life / 2 / request.Amount)),
            CardChoicePurpose.Weaken => request.Options.OrderByDescending(c => c.Toughness is { } t && t > request.Amount).ThenBy(Value).Take(request.Min),
            CardChoicePurpose.DamageSource => request.Options.OrderByDescending(c => c.Controller != _me).ThenByDescending(c => c.Power ?? 0).ThenByDescending(Value).Take(request.Min),
            _ => request.Options.OrderBy(Value).Take(request.Min),
        };
        // Crew, teamwork, saddle: those that can't attack yet first, then the least valuable creatures, until their total power is enough.
        if (request.MinTotalPower > 0)
        {
            var tapped = new List<CardId>();
            int power = 0;
            foreach (var c in request.Options.Where(c => (c.Power ?? 0) > 0).OrderByDescending(c => c.SummoningSick).ThenBy(Value).ThenByDescending(c => c.Power ?? 0))
            {
                if (power >= request.MinTotalPower) break;
                tapped.Add(c.Id);
                power += c.Power ?? 0;
            }
            if (power < request.MinTotalPower) tapped = request.Options.Select(c => c.Id).ToList();
            return Task.FromResult<IReadOnlyList<CardId>>(tapped);
        }
        // Collect evidence: the fewest cards that reach the total, the biggest mana values first.
        if (request.MinTotalManaValue > 0)
        {
            var evidence = new List<CardId>();
            foreach (var c in request.Options.OrderByDescending(c => ManaValue(c.ManaCost)).ThenBy(Value))
            {
                if (evidence.Sum(id => ManaValue(request.Options.First(o => o.Id == id).ManaCost)) >= request.MinTotalManaValue) break;
                evidence.Add(c.Id);
            }
            return Task.FromResult<IReadOnlyList<CardId>>(evidence);
        }
        var chosen = picks.Take(request.Max).Select(c => c.Id).ToList();
        foreach (var extra in request.Options.OrderBy(Value).Where(c => !chosen.Contains(c.Id)))
        {
            if (chosen.Count >= request.Min) break;
            chosen.Add(extra.Id);
        }
        return Task.FromResult<IReadOnlyList<CardId>>(chosen);
    }

    /// <summary>Extra lands when flooded, otherwise the most expensive spells (with a plan: those that fit the deck least).</summary>
    private List<CardId> LeastUseful(GameView view, int count)
    {
        // The least worth keeping first (dead weight, spare lands); among equals, the costliest.
        return view.Self.Hand
            .OrderBy(c => HandWorth(view, c))
            .ThenByDescending(c => ManaValue(c.ManaCost))
            .Take(count)
            .Select(c => c.Id)
            .ToList();
    }

    // ---------------------------------------------------------------- priority

    public async Task<PlayerAction> ChooseActionAsync(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        if (view.Viewer != _me) return await For(view).ChooseActionAsync(view, legal);
        // Asked again with nothing changed: the last action came to nothing (the bot backed out of a target choice it had no
        // good answer for), so it isn't tried again from this same position. Only a safety net against looping: an action
        // that fails without the bot backing out is recorded by the engine (Game.FailedActions) and reported as an error.
        var signature = (view.TurnNumber, view.Step, view.Stack.Count, view.Self.Hand.Count, view.Self.ManaPoolTotal,
            view.Battlefield.Count, view.Battlefield.Count(c => c.Tapped), view.Players.Sum(p => p.Life));
        if (!signature.Equals(_lastSignature)) _backedOut.Clear();
        else if (_lastAction is { } previous && previous is not PassPriority) _backedOut.Add(previous);
        _lastSignature = signature;
        if (_backedOut.Count > 0) legal = legal.Where(a => !_backedOut.Contains(a)).ToList();
        if (_takenThisTurn.Values.Any(t => t.Turn == view.TurnNumber && t.Count >= LoopLimit)) legal = legal.Where(a => !TakenTooOften(view, a)).ToList();
        var loop = legal.OfType<RepeatLoop>().FirstOrDefault();
        if (loop is not null) legal = legal.Where(a => a is not RepeatLoop).ToList();
        var action = Decide(view, legal);
        // It would go around once more: say at once how many times (rule 732.2a).
        if (loop is not null && (loop.Passing ? action is PassPriority : LoopKey(view, action) is { } again && again == LoopKey(view, loop))) action = loop;
        else if (Search is not null) action = await SearchActionAsync(view, legal, action);
        _lastAction = action;
        CountTaken(view, action);
        if (action is not PassPriority) await PaceAsync();
        return action;
    }

    private object? _lastSignature;
    private PlayerAction? _lastAction;
    private readonly HashSet<PlayerAction> _backedOut = new();

    /// <summary>How many times this turn the bot cast a card of that name (no index) or activated that ability of one.</summary>
    private readonly Dictionary<(string Name, int? Ability), (int Turn, int Count)> _takenThisTurn = new();

    private (string Name, int? Ability)? LoopKey(GameView view, PlayerAction action) => action switch
    {
        CastSpell cast when Rules(view, cast.Card) is { } card => (card.Name, null),
        ActivateAbility act when Rules(view, act.Source) is { } card => (card.Name, act.Index),
        RepeatLoop loop when Rules(view, loop.Source) is { } card => (card.Name, loop.Ability),
        _ => null,
    };

    private void CountTaken(GameView view, PlayerAction action)
    {
        if (LoopKey(view, action) is not { } key) return;
        var (turn, count) = _takenThisTurn.GetValueOrDefault(key);
        // A loop repeated as many times as it wanted isn't gone through again this turn.
        _takenThisTurn[key] = (view.TurnNumber, action is RepeatLoop ? LoopLimit : turn == view.TurnNumber ? count + 1 : 1);
    }

    /// <summary>
    /// A spell or ability that pays for itself could be used without end; the player taking it chooses how many times (rule 732.2a):
    /// after <see cref="LoopLimit"/> in one turn, counted by card name (each time around it may be another copy), the bot stops.
    /// </summary>
    private bool TakenTooOften(GameView view, PlayerAction action) =>
        LoopKey(view, action) is { } key && _takenThisTurn.TryGetValue(key, out var taken) && taken.Turn == view.TurnNumber && taken.Count >= LoopLimit;

    private void RememberAttacks(GameView view)
    {
        foreach (var attack in view.Attacks.Where(a => a.Defender == _me))
            if (view.FindCard(attack.Attacker) is { } attacker) _lastAttackedUs[attacker.Controller] = view.TurnNumber;
    }

    /// <summary>
    /// How dangerous an opponent is to us: their board, cards in hand, whether they attacked us recently and the
    /// commander damage they've dealt us. Low life slightly lowers it (they're closer to being out anyway).
    /// </summary>
    private double Threat(GameView view, PlayerId opponent)
    {
        var p = view.Players[opponent.Value];
        double board = view.Battlefield.Where(c => c.Controller == opponent && (c.Types & CardType.Creature) != 0).Sum(CreatureValue);
        double threat = board + 0.7 * p.Hand.Count;
        if (_lastAttackedUs.TryGetValue(opponent, out int turn) && view.TurnNumber - turn <= 4) threat += 6;
        threat += view.Self.CommanderDamage.Where(kv => view.FindCard(kv.Key)?.Controller == opponent).Sum(kv => kv.Value) * 0.5;
        threat += Math.Min(p.Life, 40) * 0.05;
        return threat;
    }

    /// <summary>Total power an opponent could swing at us next turn with their creatures.</summary>
    private static int PotentialAttack(GameView view, PlayerId opponent) =>
        view.Battlefield.Where(c => c.Controller == opponent && (c.Types & CardType.Creature) != 0 && !Has(c, "Defender"))
            .Sum(c => c.Power ?? 0);

    private PlayerAction Decide(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        RememberAttacks(view);
        bool myTurn = view.ActivePlayer == _me;
        bool emptyStack = view.Stack.Count == 0;

        // Respond to an opponent's spell: counter it if it matters.
        if (!emptyStack && view.Stack[^1].Controller != _me)
            return CounterIfWorthIt(view, legal) is { } counter && !Slips() ? counter : PassPriority.Instance;

        if (myTurn && view.Step.IsMain() && emptyStack)
        {
            // A land card first; a modal double-faced card's land face only when there's no other land to play.
            if (Uses(PlanParts.Lands) && legal.OfType<PlayLand>().ToList() is { Count: > 1 } many && ChooseLand(view, many) is { } chosen) return chosen;
            if (legal.OfType<PlayLand>().OrderBy(l => l.Back).FirstOrDefault() is { } land) return land;
            // A face-down creature it can turn face up: before combat, so it attacks as what it really is.
            if (view.Step == Step.PrecombatMain && legal.OfType<TurnFaceUp>().FirstOrDefault() is { } faceUp) return faceUp;
            if (BestSpell(view, legal, mainPhase: true) is { } spell) return SlipSpell(view, legal, spell);
            // Mana left after its spells: a locked door of one of its Rooms.
            if (legal.OfType<UnlockDoor>().FirstOrDefault() is { } unlock) return unlock;
            if (LoyaltyAbility(view, legal) is { } loyalty) return loyalty;
            if (view.Step == Step.PrecombatMain && Equip(view, legal) is { } equip) return equip;
            if (view.Step == Step.PrecombatMain && Saddle(view, legal) is { } saddle) return saddle;
            if (view.Step == Step.PostcombatMain && UsefulActivation(view, legal) is { } ping) return ping;
            // Mana left over with nothing better to do: the companion comes into the hand.
            if (legal.OfType<PutCompanionIntoHand>().FirstOrDefault() is { } companion) return companion;
            return PassPriority.Instance;
        }

        // Combat tricks once blocks are known.
        if (view.Step == Step.DeclareBlockers && CombatTrick(view, legal) is { } trick && !Slips()) return trick;

        // End of the opponent's turn: use instant-speed removal and pingers we held back.
        if (!myTurn && view.Step == Step.End && emptyStack)
            return (legal.OfType<PayToAvoidDelayedTrigger>().FirstOrDefault() as PlayerAction)
                   ?? (BestSpell(view, legal, mainPhase: false) is { } removal && !Slips() ? removal : null)
                   ?? UsefulActivation(view, legal) ?? (PlayerAction)PassPriority.Instance;

        return PassPriority.Instance;
    }

    private PlayerAction? CounterIfWorthIt(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        var top = view.Stack[^1];
        bool threat = top.AbilityText is null && (ManaValue(top.Card.ManaCost) >= 3 || top.Targets.Any(t => t.Card is { } c && view.FindCard(c)?.Controller == _me));
        if (!threat) return null;
        foreach (var cast in legal.OfType<CastSpell>())
        {
            var rules = SpellRules(view, cast);
            if (rules?.Spell is { } spell && (spell.Effects.Any(e => e is CounterSpell) || WeighsSpells && CountersUnpaid(view, spell, top)) && CounterCostWorthIt(view, cast, rules, top)) return cast;
        }
        return null;
    }

    /// <summary>
    /// A counterspell whose cost sacrifices (when no way of paying it with mana alone is affordable) is cast only when what it
    /// gives up is worth less than what it saves, and never to save the very permanent it would sacrifice.
    /// </summary>
    private bool CounterCostWorthIt(GameView view, CastSpell cast, CardDefinition rules, StackItemView top)
    {
        int mana = AvailableMana(view) - ManaValue(CastCost(view, cast));
        var sacrifices = new List<ExtraCost>();
        if (rules.AdditionalCost is { Sacrifice: not null } always) sacrifices.Add(always);
        if (rules.AdditionalCostOptions is { Count: > 0 } options
            && !options.Any(o => o.Extra is not { Sacrifice: not null } && (o.Mana?.ManaValue ?? 0) <= mana))
            sacrifices.AddRange(options.Select(o => o.Extra).OfType<ExtraCost>().Where(e => e.Sacrifice is not null).Take(1));
        if (sacrifices.Count == 0) return true;
        var saved = top.Targets.Select(t => t.Card).OfType<CardId>().Select(view.FindCard).OfType<CardView>()
            .Where(c => c.Controller == _me && c.Zone == Zone.Battlefield).ToList();
        double worth = saved.Count > 0 ? saved.Sum(PermanentValue) : ManaValue(top.Card.ManaCost);
        foreach (var cost in sacrifices)
        {
            var given = SacrificeCandidates(view, cost.Sacrifice!, cast.Card).OrderBy(KeepValue).Take(cost.SacrificeCount).ToList();
            if (given.Count < cost.SacrificeCount || given.Any(g => saved.Any(s => s.Id == g.Id)) || given.Sum(KeepValue) >= worth) return false;
        }
        return true;
    }

    /// <summary>The spell worth casting most right now, or null. Creatures and permanents in main phases; removal when it has a good target.</summary>
    private CastSpell? BestSpell(GameView view, IReadOnlyList<PlayerAction> legal, bool mainPhase)
    {
        CastSpell? best = null;
        double bestScore = 0.5;
        var scored = new List<(CastSpell Cast, double Score, int Cost)>();
        foreach (var cast in legal.OfType<CastSpell>())
        {
            var rules = SpellRules(view, cast);
            var card = view.FindCard(cast.Card);
            if (rules is null || card is null) continue;
            var cost = CastCost(view, cast);
            int spent = ManaValue(cost);
            double score = 0;
            if (rules is { Spell: { } lifeSpell, PayXLife: true })
            {
                (score, int x) = BestLifeX(view, lifeSpell);
                _plannedLifeX[card.Id] = x;
            }
            else if (rules.Spell is { } spell)
            {
                _x = cost?.Contains("{X}") == true ? AffordableX(view, cost) : null;
                _judgedCard = cast.Card;
                score = SpellScore(view, spell);
                double? aimed = WeighsSpells ? AimedScore(view, spell, mainPhase) : null;
                CardId? finisher = WeighsSpells && mainPhase && spell.Targets.Count == 1 && spell.Targets[0].Kind == TargetKind.Creature
                    && spell.Effects.OfType<PumpUntilEndOfTurn>().FirstOrDefault(p => RefersToTarget(p, 0) && !IsHarmful(p)) is { } finishing
                    ? FinishingPump(view, finishing) : null;
                _x = null;
                _judgedCard = null;
                // Tricks (pump our own creature) are for combat, not the main phase.
                // Returning a creature card from a graveyard to the battlefield is no trick.
                // Neither is a fight, removal that puts a permanent into a library, nor a target player's draw.
                if (spell.Effects.All(e => !IsHarmful(e)) && spell.Targets.Count > 0 && !IsReanimation(spell) && FightPairs(spell).Count == 0
                    && !DrawsForTargetPlayer(spell) && !Enumerable.Range(0, spell.Targets.Count).Any(i => TargetIsHarmed(spell, i))) score = 0;
                // What the spells those rules don't know are worth, and a pump that wins the game this turn.
                if (aimed is { } known) score = known;
                if (finisher is { } winner)
                {
                    score = 100;
                    _plannedHelp[card.Id] = winner;
                }
                // A flashback cast from the graveyard that sacrifices permanents gives up what it sacrifices.
                if (card.Zone == Zone.Graveyard && rules.FlashbackExtra is { Sacrifice: { } fodder } flashbackExtra && score > 0)
                {
                    var given = SacrificeCandidates(view, fodder, cast.Card).OrderBy(KeepValue).Take(flashbackExtra.SacrificeCount).ToList();
                    score = given.Count < flashbackExtra.SacrificeCount || given.Any(c => c.IsCommander) ? 0 : score - given.Sum(KeepValue);
                }
                // An Adventure is worth a little more: the card can still be cast from exile afterwards.
                if (cast.Adventure && score > 0) score += 1;
                else if (cast.Adventure && mainPhase && spell.Targets.Count == 0) score = Math.Max(score, 1);
            }
            else if (mainPhase && rules.Types.IsPermanent())
            {
                // A creature that enters with X counters waits for a big X, and is cast with all the mana it can get.
                if (rules.EntersWithXCounters && cost?.Contains("{X}") == true)
                {
                    int x = AffordableX(view, cost);
                    if (x < SmallestXWorthIt(view, cost)) continue;
                    spent += (x - 1) * XCount(cost);
                }
                score = 1 + spent + (rules.Is(CardType.Creature) ? 1 : 0);
                if (rules.EnchantTarget is not null) score = AuraScore(view, rules, spent);
            }
            if (score > 0) score += PlanBonus(view, rules, mainPhase);
            if (score > 0.5) scored.Add((cast, score, spent));
            if (score > bestScore) { bestScore = score; best = cast; }
        }
        if (Uses(PlanParts.Curve) && mainPhase && scored.Count > 1) return BestUseOfMana(view, scored) ?? best;
        return best;
    }

    /// <summary>Net value of an effect hitting every permanent matching the filter: theirs minus ours.</summary>
    private double EachValue(GameView view, ObjectFilter filter)
    {
        var hit = view.Battlefield.Where(c => Hits(filter, c)).ToList();
        return hit.Where(c => c.Controller != _me).Sum(CreatureValue) - hit.Where(c => c.Controller == _me).Sum(CreatureValue) - 1;
    }

    private bool Hits(ObjectFilter filter, CardView c) =>
        (filter.Types == 0 || (c.Types & filter.Types) != 0)
        && (filter.Controller == ControllerFilter.Any || (filter.Controller == ControllerFilter.Opponent) == (c.Controller != _me));

    /// <summary>
    /// Net value of a sweeper that kills the creatures matching the filter for which <paramref name="dies"/> holds: the
    /// opponents' creatures it kills less ours, which weigh more (and our commander most), so only a lopsided sweep pays.
    /// </summary>
    private double EachKillValue(GameView view, ObjectFilter filter, Func<CardView, bool> dies)
    {
        var killed = view.Battlefield.Where(c => (c.Types & CardType.Creature) != 0 && Hits(filter, c) && dies(c)).ToList();
        return killed.Where(c => c.Controller != _me).Sum(CreatureValue)
               - killed.Where(c => c.Controller == _me).Sum(c => 1.5 * CreatureValue(c) + (c.IsCommander ? 6 : 0)) - 1;
    }

    /// <summary>The spell being judged, left out of the hand it would leave (null: the whole hand counts).</summary>
    private CardId? _judgedCard;

    /// <summary>What a card drawn is worth, unseen (as card draw is scored).</summary>
    private const double DrawnCardWorth = 1.5;

    /// <summary>The worth of each card in our hand but the one being judged (see <see cref="HandWorth"/>).</summary>
    private List<double> HandWorths(GameView view) =>
        view.Self.Hand.Where(c => c.Id != _judgedCard && !c.IsHidden).Select(c => HandWorth(view, c)).ToList();

    /// <summary>Takes the <paramref name="count"/> least worth cards out of <paramref name="hand"/> (as discarding them would); returns their worth.</summary>
    private static double ThrowAway(List<double> hand, int count)
    {
        hand.Sort();
        var gone = hand.Take(Math.Min(count, hand.Count)).ToList();
        hand.RemoveRange(0, gone.Count);
        return gone.Sum();
    }

    /// <summary>
    /// What a card in our hand is worth keeping, on the scale of a card drawn (1.5): a land is worth little once there are
    /// enough to cast the hand; a spell we can cast soon is worth its fit with the deck; one far from castable is dead weight
    /// unless it's a key card worth waiting for; and in trouble, only what can be cast soon counts. A discard throws away the
    /// least worth first, and looting is worth it only when it throws away less than the cards it draws.
    /// </summary>
    private double HandWorth(GameView view, CardView card)
    {
        var hand = view.Self.Hand;
        int landsOut = view.Battlefield.Count(c => c.Controller == _me && (c.Types & CardType.Land) != 0);
        int landsInHand = hand.Count(c => (c.Types & CardType.Land) != 0);
        if ((card.Types & CardType.Land) != 0)
        {
            int highest = hand.Where(c => (c.Types & CardType.Land) == 0).Select(c => ManaValue(c.ManaCost)).DefaultIfEmpty(0).Max();
            int enough = Math.Max(highest, Math.Min(6, 3 + view.TurnNumber / 2));
            return landsOut + landsInHand - 1 >= enough ? 0.3 : 1.7;
        }
        int cost = ManaValue(card.ManaCost);
        int reach = landsOut + Math.Min(landsInHand, 2); // what we can spend within a couple of turns
        double worth = DrawnCardWorth + 0.5 * Fit(view, card);
        bool key = Fit(view, card) >= 1 || (cost >= 5 && (card.Power ?? 0) >= 5);
        if (cost > reach + 1) worth = key && !InTrouble(view) ? Math.Max(worth, 2.0) : 0.6;
        else if (InTrouble(view) && cost > reach) worth = Math.Min(worth, 0.8);
        return worth;
    }

    /// <summary>Losing: our life is within reach of what the opponents have on the table (or simply low).</summary>
    private bool InTrouble(GameView view)
    {
        int life = view.Players[_me.Value].Life;
        int threat = view.Battlefield.Where(c => c.Controller != _me && (c.Types & CardType.Creature) != 0).Sum(c => Math.Max(0, c.Power ?? 0));
        return life <= 5 || life <= threat;
    }

    /// <summary>
    /// What discarding <paramref name="discard"/> cards for <paramref name="payoff"/> nets us: the payoff, less the worth of the
    /// least worth cards in hand (with the cards it draws first, when it draws before discarding).
    /// </summary>
    private double DiscardTrade(GameView view, int discard, IEnumerable<Effect> payoff)
    {
        var hand = HandWorths(view);
        if (hand.Count < discard) return double.NegativeInfinity;
        return PayoffValue(payoff) - ThrowAway(hand, discard);
    }

    /// <summary>A quantity's value with the X being judged.</summary>
    private int Amount(Quantity q) => q.Kind == QuantityKind.X && _x is { } x ? x * q.Multiplier : q.Estimate;

    /// <summary>A spell whose first target is a graveyard card it puts onto the battlefield.</summary>
    private static bool IsReanimation(AbilityDefinition spell) =>
        spell.Targets.Count > 0 && spell.Targets[0].Kind == TargetKind.GraveyardCard
        && spell.Effects.OfType<PutOntoBattlefield>().Any(p => p.What is { Kind: SubjectKind.Target, Index: 0 });

    /// <summary>Value of casting a non-permanent spell now: removal against the best target, card draw, face damage.</summary>
    private double SpellScore(GameView view, AbilityDefinition spell)
    {
        if (spell.Modes is { } modes) return modes.Max(m => SpellScore(view, m.AsAbility()));
        if (spell.Targets.Count == 0)
        {
            double value = 0;
            // What stays in hand as the spell goes on: the other cards' worth, then a fresh card's for each one drawn.
            var hand = HandWorths(view);
            foreach (var effect in spell.Effects.SelectMany(e => e is Simultaneously together ? together.Effects : new[] { e }))
            {
                if (effect is DrawCards { Who.Kind: SubjectKind.You } draw) hand.AddRange(Enumerable.Repeat(DrawnCardWorth, draw.Count.Estimate));
                value += effect switch
                {
                    DrawCards d when d.Who.Kind == SubjectKind.You => DrawnCardWorth * d.Count.Estimate,
                    Discard { Who.Kind: SubjectKind.You } d => -ThrowAway(hand, d.Count.Estimate),
                    CreateTokens t => 2 * t.Count.Estimate,
                    DealDamage { To.Kind: SubjectKind.EachOpponent } d => d.Amount.Estimate,
                    GainLife g when g.Who.Kind == SubjectKind.You => 0.3 * g.Amount.Estimate,
                    LoseLife { Who.Kind: SubjectKind.You } => -1,
                    SearchLibrary => 1.5,
                    Destroy { What.Kind: SubjectKind.Each } d => EachValue(view, d.What.Filter!),
                    DealDamage { To.Kind: SubjectKind.Each } d => EachKillValue(view, d.To.Filter!,
                        c => !Has(c, "Indestructible") && Amount(d.Amount) >= RemainingToughness(c)),
                    PumpUntilEndOfTurn { What.Kind: SubjectKind.Each } p when IsHarmful(p) => EachKillValue(view, p.What.Filter!,
                        c => (c.Toughness ?? 0) + Amount(p.Toughness) is var t && (t <= 0 || t <= c.Damage && !Has(c, "Indestructible"))),
                    _ => UntargetedValue(view, effect),
                };
            }
            return value;
        }
        if (IsReanimation(spell))
        {
            // Reanimation: worth the best creature card in a graveyard it may target, less the life it may cost.
            var from = spell.Targets[0].Controller;
            var best = view.Players.Where(p => from == ControllerFilter.Any || (from == ControllerFilter.You) == (p.Id == _me)).SelectMany(p => p.Graveyard).Where(c => (c.Types & CardType.Creature) != 0).Select(c => (Value: CreatureValue(c), c.ManaCost)).DefaultIfEmpty().MaxBy(c => c.Value);
            double cost = spell.Effects.OfType<LoseLife>().Any(l => l.Who.Kind == SubjectKind.You) ? ManaValue(best.ManaCost) * 0.4 : 0;
            return best.Value - cost;
        }
        if (FightScore(view, spell) is { } fight) return fight;
        if (!TargetIsHarmed(spell, 0)) return Unwrapped(spell.Effects).OfType<DrawCards>().Sum(d => DrawnCardWorth * d.Count.Estimate);
        if (DamagesTarget(spell, 0) && DamageTo(spell, 0, _x) <= 0) return 0; // an X of 0 does nothing
        var target = BestHarmTarget(view, spell, 0, LegalHarmTargets(view, spell.Targets[0]));
        if (target is null) return 0;
        if (target.Value.Player is { } facePlayer)
        {
            int damage = DamageTo(spell, 0, _x);
            return damage >= view.Players[facePlayer.Value].Life ? 100 : 0; // burn to the face only to finish a player
        }
        if (StealValue(view, spell, target.Value) is { } stolen) return stolen;
        // A noncreature by what it does (a Food or Treasure token is barely worth a card).
        return view.FindCard(target.Value.Card!.Value) is { } victim ? victim.Power is null ? PermanentValue(victim) : 1 + CreatureValue(victim) : 0;
    }

    private double AuraScore(GameView view, CardDefinition aura, int manaValue)
    {
        bool beneficial = !AuraIsHarmful(aura);
        var candidates = view.Battlefield.Where(c => (c.Types & CardType.Creature) != 0 && (beneficial ? c.Controller == _me : c.Controller != _me));
        return candidates.Any() ? 1 + manaValue : 0;
    }

    private PlayerAction? Equip(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        foreach (var activate in legal.OfType<ActivateAbility>())
        {
            var source = view.FindCard(activate.Source);
            var ability = Rules(view, activate.Source)?.Abilities.ElementAtOrDefault(activate.Index);
            if (source is null || ability is null || !ability.Effects.Any(e => e is AttachSelf)) continue;
            if (source.AttachedTo is null) return activate; // targets: our best creature (see ChooseTargets)
        }
        return null;
    }

    /// <summary>
    /// Saddle a Mount that can attack this turn when creatures that can't attack yet (summoning sick) are enough to pay for it:
    /// they cost nothing to tap, and the chooser taps those first.
    /// </summary>
    private PlayerAction? Saddle(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        foreach (var activate in legal.OfType<ActivateAbility>())
        {
            var mount = view.FindCard(activate.Source);
            if (mount is null || mount.Tapped || mount.SummoningSick
                || Rules(view, activate.Source)?.Abilities.ElementAtOrDefault(activate.Index) is not ActivatedAbility { Cost.Extra: { Saddle: true } extra }) continue;
            int idle = view.Battlefield.Where(c => c.Controller == _me && c.Id != mount.Id && (c.Types & CardType.Creature) != 0 && !c.Tapped && c.SummoningSick)
                .Sum(c => Math.Max(0, c.Power ?? 0));
            if (idle >= extra.CrewPower) return activate;
        }
        return null;
    }

    /// <summary>Tap/sacrifice abilities that harm something worthwhile, or gain value with no target.</summary>
    /// <summary>
    /// A planeswalker ability: the ultimate when affordable, otherwise a minus ability worth its loyalty when it
    /// leaves the planeswalker alive and has a good effect, otherwise the plus ability.
    /// </summary>
    private PlayerAction? LoyaltyAbility(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        var options = legal.OfType<ActivateAbility>()
            .Select(a => (Action: a, Ability: Rules(view, a.Source)?.Abilities.ElementAtOrDefault(a.Index) as ActivatedAbility, Card: view.FindCard(a.Source)))
            .Where(o => (o.Ability?.Cost.Loyalty is not null || o.Ability?.Cost.LoyaltyX == true) && o.Card is not null)
            .ToList();
        if (options.Count == 0) return null;
        foreach (var group in options.GroupBy(o => o.Action.Source))
        {
            int loyalty = group.First().Card!.Loyalty;
            var ultimate = group.Where(o => o.Ability!.Cost.Loyalty! < 0).OrderBy(o => o.Ability!.Cost.Loyalty).FirstOrDefault();
            if (ultimate.Ability is not null && -ultimate.Ability.Cost.Loyalty! >= 6) return ultimate.Action;
            // −X: worth it when X (all but one loyalty) does something good.
            var minusX = group.FirstOrDefault(o => o.Ability!.Cost.LoyaltyX);
            if (minusX.Ability is not null && loyalty > 1 && SpellScore(view, minusX.Ability) >= 4) return minusX.Action;
            var minus = group.Where(o => o.Ability!.Cost.Loyalty! < 0 && loyalty + o.Ability.Cost.Loyalty! > 0)
                .OrderByDescending(o => SpellScore(view, o.Ability!)).FirstOrDefault();
            if (minus.Ability is not null && SpellScore(view, minus.Ability) >= 4) return minus.Action;
            var plus = group.Where(o => o.Ability!.Cost.Loyalty! >= 0).OrderByDescending(o => o.Ability!.Cost.Loyalty).FirstOrDefault();
            if (plus.Ability is not null) return plus.Action;
        }
        return null;
    }

    private PlayerAction? UsefulActivation(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        foreach (var activate in legal.OfType<ActivateAbility>())
        {
            var ability = Rules(view, activate.Source)?.Abilities.ElementAtOrDefault(activate.Index) as ActivatedAbility;
            if (ability is null || ability.Effects.Any(e => e is AttachSelf) || ability.Cost.Loyalty is not null || ability.Cost.LoyaltyX) continue;
            if (ability.Cost.SacrificeSelf) continue; // keep sacrifice outlets for emergencies
            // A card for two artifacts, a draw for a discard: only worth it out of cards, with cheap things to give up.
            // Discarding to draw (or for another payoff): only when what goes is worth less than what comes.
            if (ability.Cost is { Extra: { Discard: > 0 } discard } onlyDiscard && !onlyDiscard.ExileSelf && !onlyDiscard.ReturnSelfToHand && !onlyDiscard.DiscardX
                && discard.Sacrifice is null && discard.ReturnToHand is null)
            {
                if (DiscardTrade(view, discard.Discard, ability.Effects) < 0.5) continue;
            }
            else if (SpendsCards(ability.Cost) && !(ability.Effects.Any(e => e is DrawCards) && NeedsCards(view) && CheapSacrifice(view, ability.Cost, activate.Source))) continue;
            if (ability.Targets.Count == 0)
            {
                // A Class's next level: its new section is the point of the card.
                if (ability.Effects.Any(e => e is DrawCards or CreateTokens or BecomeClassLevel
                        or LoseLife { Who.Kind: SubjectKind.EachOpponent } or DealDamage { To.Kind: SubjectKind.EachOpponent })) return activate;
                continue;
            }
            if (!TargetIsHarmed(ability, 0)) continue;
            var target = BestHarmTarget(view, ability, 0, LegalHarmTargets(view, ability.Targets[0]));
            if (target is { Card: { } c } && view.FindCard(c) is { } victim && DamageTo(ability, 0) >= RemainingToughness(victim)) return activate;
            if (target is { Player: not null } && DamageTo(ability, 0) > 0) return activate; // chip damage at the right moment
        }
        return null;
    }

    /// <summary>
    /// Costs that give up other cards or permanents (sacrifice another permanent, discard, return or exile one):
    /// paying them just to draw or make a token loses board for nothing.
    /// </summary>
    private static bool SpendsCards(AbilityCost cost) =>
        cost.ExileSelf || cost.ReturnSelfToHand || cost.DiscardX
        || cost.Extra is { } extra && (extra.Sacrifice is not null || extra.Discard > 0 || extra.ReturnToHand is not null);

    /// <summary>Out of things to do: no spells left in hand (only lands, or nothing).</summary>
    private static bool NeedsCards(GameView view) => view.Self.Hand.All(c => (c.Types & CardType.Land) != 0);

    /// <summary>
    /// A cost that only sacrifices permanents (the least valuable ones, as <see cref="ChooseCardsAsync"/> picks them) and those
    /// are worth little: tokens, small artifacts. Never the commander, never cards from the hand.
    /// </summary>
    private bool CheapSacrifice(GameView view, AbilityCost cost, CardId source)
    {
        if (cost.ExileSelf || cost.ReturnSelfToHand || cost.DiscardX || cost.Extra is not { Sacrifice: { } filter } extra
            || extra.Discard > 0 || extra.ReturnToHand is not null) return false;
        var picks = SacrificeCandidates(view, filter, source).OrderBy(KeepValue).Take(extra.SacrificeCount).ToList();
        return picks.Count == extra.SacrificeCount && picks.All(c => !c.IsCommander && KeepValue(c) <= CheapPermanent);
    }

    /// <summary>Our permanents a sacrifice cost could take (roughly: its types, supertype, subtype and token-ness).</summary>
    private IEnumerable<CardView> SacrificeCandidates(GameView view, ObjectFilter filter, CardId source) =>
        view.Battlefield.Where(c => c.Controller == _me && !(filter.Other && c.Id == source) && SacrificeMatches(filter, c));

    private static bool SacrificeMatches(ObjectFilter f, CardView c) =>
        (f.AnyOf is not { Count: > 0 } any || any.Any(a => SacrificeMatches(a, c)))
        && (f.Types == 0 || (c.Types & f.Types) != 0) && (f.ExcludedTypes & c.Types) == 0
        && (f.Supertype == 0 || (c.Supertypes & f.Supertype) != 0)
        && (f.Subtype is null || c.Subtypes.Contains(f.Subtype, StringComparer.OrdinalIgnoreCase))
        && (f.Token is null || c.IsToken == f.Token);

    /// <summary>Our untapped lands and floating mana: about what we could still pay.</summary>
    private int AvailableMana(GameView view) =>
        view.Battlefield.Count(c => c.Controller == _me && !c.Tapped && (c.Types & CardType.Land) != 0) + view.Self.ManaPoolTotal;

    /// <summary>The most a permanent may be worth to be sacrificed for a card (a 1/1 flying token, a small artifact).</summary>
    private const double CheapPermanent = 4.5;

    /// <summary>How much we'd rather keep a permanent of ours: creatures by their stats, mana sources higher, the commander most.</summary>
    private static double KeepValue(CardView c)
    {
        double value = (c.Types & CardType.Creature) != 0 ? CreatureValue(c) : 1 + ManaValue(c.ManaCost) + c.AbilityTexts.Count;
        if (c.AbilityTexts.Any(t => t.Contains("Add {", StringComparison.Ordinal))) value += 2;
        if ((c.Types & CardType.Land) != 0) value += 4;
        if (c.IsCommander) value += 100;
        return value;
    }

    /// <summary>A pump spell that wins a combat for one of our creatures, or a "gets -N/-N" that turns a combat our way.</summary>
    private PlayerAction? CombatTrick(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        foreach (var cast in legal.OfType<CastSpell>())
        {
            var spell = SpellRules(view, cast)?.Spell;
            if (spell is null || spell.Targets.Count != 1) continue;
            var pump = spell.Effects.OfType<PumpUntilEndOfTurn>().FirstOrDefault(p => p.Power.Estimate + p.Toughness.Estimate > 0
                                                                                   || WeighsSpells && !IsHarmful(p) && p.Keywords is { Count: > 0 });
            if (pump is not null && WeighsSpells && spell.Targets[0].Kind == TargetKind.Creature && spell.Targets[0].Controller != ControllerFilter.Opponent)
            {
                if (PumpToWin(view, pump) is { } winner)
                {
                    _plannedHelp[cast.Card] = winner.Id;
                    return cast;
                }
            }
            else if (pump is not null && FightToWin(view, pump) is not null) return cast;
            if (OnlyLethalHarm(spell, 0) && ShrinkToWin(view, spell) is { } victim)
            {
                _plannedHarm[cast.Card] = victim.Id;
                return cast;
            }
        }
        return null;
    }

    /// <summary>
    /// An opposing creature in combat that a "gets -N/-N" spell is worth a card on, once blocks are known: one it kills, an
    /// attacker or blocker our creatures then kill, one that then no longer kills our creature, or an unblocked attacker
    /// whose damage would otherwise finish us.
    /// </summary>
    private CardView? ShrinkToWin(GameView view, AbilityDefinition spell)
    {
        int damage = DamageTo(spell, 0), shrink = ShrinkOf(spell, 0);
        int lost = Unwrapped(spell.Effects).OfType<PumpUntilEndOfTurn>().Where(p => RefersToTarget(p, 0)).Sum(p => -p.Power.Estimate);
        static int PowerOf(CardView c) => Math.Max(0, c.Power ?? 0);
        bool Targetable(CardView c) => c.Controller != _me && !Has(c, "Hexproof") && !Has(c, "Shroud");
        int unblocked = view.Attacks.Where(a => a.Defender == _me && a.Planeswalker is null && !a.IsBlocked)
            .Select(a => view.FindCard(a.Attacker)).OfType<CardView>().Sum(PowerOf);

        CardView? best = null;
        double bestGain = 1.5; // worth about a card
        void Consider(CardView c, double gain)
        {
            if (Targetable(c) && gain > bestGain) { bestGain = gain; best = c; }
        }
        foreach (var attack in view.Attacks)
        {
            var attacker = view.FindCard(attack.Attacker);
            if (attacker is null) continue;
            var blockers = attack.Blockers.Select(view.FindCard).OfType<CardView>().ToList();
            if (attacker.Controller != _me)
            {
                if (attack.Defender != _me && blockers.All(b => b.Controller != _me)) continue;
                int incoming = blockers.Sum(PowerOf);
                bool deathtouch = blockers.Any(b => Has(b, "Deathtouch"));
                double gain = DiesFrom(attacker, damage + incoming, shrink, deathtouch) && !DiesFrom(attacker, incoming, 0, deathtouch) ? CreatureValue(attacker) : 0;
                // Our blockers it no longer kills (each judged as if it took all the attacker's damage).
                int power = PowerOf(attacker), weaker = Math.Max(0, power - lost);
                gain += blockers.Where(b => b.Controller == _me && DiesFrom(b, power, 0, Has(attacker, "Deathtouch")) && !DiesFrom(b, weaker, 0, Has(attacker, "Deathtouch") && weaker > 0))
                    .Sum(CreatureValue);
                // Unblocked: damage that would finish us, but not once it's smaller.
                if (!attack.IsBlocked && attack.Defender == _me && attack.Planeswalker is null && unblocked >= view.Self.Life && unblocked - Math.Min(lost, power) < view.Self.Life)
                    gain += 100;
                Consider(attacker, gain);
            }
            else
            {
                // Our attacker blocked: a blocker it then kills, or that no longer kills it.
                int incoming = blockers.Sum(PowerOf);
                foreach (var blocker in blockers)
                {
                    double gain = DiesFrom(blocker, damage + PowerOf(attacker), shrink, Has(attacker, "Deathtouch")) && !DiesFrom(blocker, PowerOf(attacker), 0, Has(attacker, "Deathtouch"))
                        ? CreatureValue(blocker) : 0;
                    int after = incoming - Math.Min(lost, PowerOf(blocker));
                    bool deathtouch = blockers.Any(b => Has(b, "Deathtouch"));
                    if (DiesFrom(attacker, incoming, 0, deathtouch) && !DiesFrom(attacker, after, 0, deathtouch && after > 0)) gain += CreatureValue(attacker);
                    Consider(blocker, gain);
                }
            }
        }
        return best;
    }

    /// <summary>Our creature in a combat that the pump turns from losing into surviving/killing.</summary>
    private CardView? FightToWin(GameView view, PumpUntilEndOfTurn pump)
    {
        foreach (var attack in view.Attacks.Where(a => a.IsBlocked))
        {
            var attacker = view.FindCard(attack.Attacker);
            var blockers = attack.Blockers.Select(view.FindCard).OfType<CardView>().ToList();
            if (attacker is null || blockers.Count == 0) continue;
            if (attacker.Controller == _me)
            {
                int incoming = blockers.Sum(b => b.Power ?? 0);
                bool diesNow = incoming >= RemainingToughness(attacker);
                bool survivesPumped = incoming < RemainingToughness(attacker) + pump.Toughness.Estimate;
                if (diesNow && survivesPumped) return attacker;
            }
            else
            {
                foreach (var blocker in blockers.Where(b => b.Controller == _me))
                {
                    bool diesNow = (attacker.Power ?? 0) >= RemainingToughness(blocker);
                    bool survivesPumped = (attacker.Power ?? 0) < RemainingToughness(blocker) + pump.Toughness.Estimate;
                    if (diesNow && survivesPumped) return blocker;
                }
            }
        }
        return null;
    }

    // ---------------------------------------------------------------- targets

    public Task<IReadOnlyList<Target>?> ChooseTargetsAsync(GameView view, TargetRequest request)
    {
        if (view.Viewer != _me) return For(view).ChooseTargetsAsync(view, request);
        var ability = FindAbility(view, request);
        _x = _announcedX.TryGetValue(request.Source, out var announced) ? announced : null;
        try { return Task.FromResult(ChooseTargets(view, request, ability)); }
        finally { _x = null; }
    }

    private IReadOnlyList<Target>? ChooseTargets(GameView view, TargetRequest request, AbilityDefinition? ability)
    {
        var chosen = new List<Target>();
        int specIndex(int i) => Math.Min(i, request.Specs.Count - 1);
        var fightPlan = _plannedFight.Remove(request.Source, out var plan) && ability?.Modes is null ? plan : null;
        for (int i = 0; ; i++)
        {
            // An "any number" requirement (the last one) takes zero or more targets, within the request's cap (Fireball pays per target).
            bool extra = i >= request.Specs.Count - (request.LastIsAnyNumber ? 1 : 0);
            if (extra && !request.CanAddMore(i)) break;
            var allowed = request.LegalAt(i).Where(t => request.IsAllowed(i, t, chosen)).ToList();
            var real = allowed.Where(t => !t.IsNone).ToList();
            // A modal spell's target is judged by the effects of the mode it belongs to.
            var (part, at) = ModePart(ability, specIndex(i));
            if (extra)
            {
                // Helpful "any number" effects take everything useful; harmful ones spread over a few of the best targets.
                bool harmful = part is not null && TargetIsHarmed(part, at);
                if (real.Count == 0 || (harmful && chosen.Count >= 3)) break;
                var next = harmful ? BestHarmTarget(view, part!, at, real) : BestHelpTarget(view, real) ?? real[0];
                if (next is not { } n || (harmful && n.Player is not null)) break;
                chosen.Add(n);
                continue;
            }
            if (real.Count == 0)
            {
                if (allowed.Count == 0) return request.CanCancel ? null : chosen.Append(request.LegalAt(i)[0]).ToList();
                chosen.Add(Target.None);
                continue;
            }
            Target pick;
            // A fight spell's fighters and victim, as planned when it was judged.
            if (fightPlan is not null && fightPlan.TryGetValue(i, out var fightPick) && real.Contains(Target.Of(fightPick))
                && request.IsAllowed(i, Target.Of(fightPick), chosen)) pick = Target.Of(fightPick);
            else if (part is not null && TapOrUntap(part, at) is not null) pick = TapOrUntapTarget(view, real);
            else if (part is not null && TargetIsHarmed(part, at))
            {
                // What a combat trick was cast for, else the best opposing target, else any opposing one. With only our own
                // things to aim it at, a spell being cast is called off; anything else hits the one we'd miss least (a "you may"
                // effect is then declined).
                var planned = _plannedHarm.Remove(request.Source, out var p) && real.Contains(Target.Of(p)) ? Target.Of(p) : (Target?)null;
                var opposing = real.Where(t => !Ours(view, t))
                    .OrderByDescending(t => t.Card is { } c && view.FindCard(c) is { Zone: Zone.Battlefield } card ? PermanentValue(card) : 0).ToList();
                var harm = planned ?? BestHarmTarget(view, part, at, real) ?? (opposing.Count > 0 ? opposing[0] : null);
                if (harm is null && request.CanCancel) return null;
                pick = harm ?? real.OrderBy(t => t.Card is { } c && view.FindCard(c) is { } own ? PermanentValue(own) : double.MaxValue).First();
            }
            else
            {
                var pump = part?.Effects.OfType<PumpUntilEndOfTurn>().FirstOrDefault(p => RefersToTarget(p, at));
                if (_plannedHelp.Remove(request.Source, out var helped) && real.Contains(Target.Of(helped))) pick = Target.Of(helped);
                // A copy: of the best creature there, whoever controls it. A card back from a graveyard: the one worth most in hand.
                else if (WeighsSpells && part is not null && Unwrapped(part.Effects).Any(e => e is CreateTokenCopy { ForItsController: false } copy && IsTarget(copy.Of, at)))
                    pick = real.OrderByDescending(t => t.Card is { } c && view.FindCard(c) is { } copied ? PermanentValue(copied) : 0).First();
                else if (WeighsSpells && part is not null && at < part.Targets.Count && part.Targets[at].Kind == TargetKind.GraveyardCard
                         && Unwrapped(part.Effects).Any(e => e is ReturnToHand back && IsTarget(back.What, at)))
                    pick = real.Where(t => !chosen.Contains(t)).DefaultIfEmpty(real[0]).OrderByDescending(t => t.Card is { } c && view.FindCard(c) is { } card ? HandWorth(view, card) + 0.1 * ManaValue(card.ManaCost) : 0).First();
                else pick = (pump is not null ? FightToWin(view, pump) is { } fighter && real.Contains(Target.Of(fighter.Id)) ? Target.Of(fighter.Id) : (Target?)null : null)
                       ?? BestHelpTarget(view, real) ?? real[0];
            }
            if (!request.IsAllowed(i, pick, chosen)) pick = real[0];
            chosen.Add(pick);
        }
        if (ability is not null) _lastTargets[request.Source] = (ability, chosen);
        return chosen;
    }

    /// <summary>
    /// The part of an ability that target <paramref name="index"/> belongs to, and its index there: for a modal spell with
    /// its modes chosen, the chosen mode's effects and targets (their indices start at the mode's offset); otherwise the
    /// ability itself.
    /// </summary>
    private static (AbilityDefinition? Part, int Index) ModePart(AbilityDefinition? ability, int index)
    {
        if (ability is null) return (null, index);
        var modes = ability.Effects.OfType<ModeEffects>().ToList();
        if (modes.Count == 0) return (ability, index);
        int m = modes.FindLastIndex(x => x.TargetOffset <= index);
        if (m < 0) return (ability, index);
        int offset = modes[m].TargetOffset, end = m + 1 < modes.Count ? modes[m + 1].TargetOffset : ability.Targets.Count;
        var part = ability with { Effects = modes[m].Effects, Targets = ability.Targets.Skip(offset).Take(Math.Max(0, end - offset)).ToList() };
        return (part, index - offset);
    }

    /// <summary>The creature each combat trick that shrinks was cast for (by the spell's card), for its target.</summary>
    private readonly Dictionary<CardId, CardId> _plannedHarm = new();

    /// <summary>Whether a target is us or something we control.</summary>
    private bool Ours(GameView view, Target t) => t.Player == _me || t.Card is { } c && view.FindCard(c)?.Controller == _me;

    private AbilityDefinition? FindAbility(GameView view, TargetRequest request)
    {
        var rules = Rules(view, request.Source) ?? _definitions(request.Source); // trigger sources may have left play
        if (rules is null) return null;
        if (rules.Spell is { } spell && request.Text == rules.Name)
            return spell.Modes is not null && _lastModes.TryGetValue(request.Source, out var modes) ? spell.WithModes(modes) : spell;
        if (_lastModes.TryGetValue(request.Source, out var chosenModes)
            && rules.Abilities.FirstOrDefault(a => a.Modes is not null && a.Targets.Count == 0) is { } modal)
            return modal.WithModes(chosenModes);
        if (rules.EnchantTarget is { } enchant && request.Text == rules.Name)
        {
            // The Aura's target is judged by the Aura as a whole: a harmful one goes on an opponent's creature.
            var statics = rules.Abilities.OfType<StaticAbility>().ToList();
            var st = AuraIsHarmful(rules)
                ? statics.FirstOrDefault(StaticIsHarmful) ?? new StaticAbility(new AffectedFilter(AffectedScope.Enchanted)) { LosesAllAbilities = true }
                : statics.FirstOrDefault(s => !StaticIsHarmful(s)) ?? new StaticAbility(new AffectedFilter(AffectedScope.Enchanted));
            return st with { Targets = new[] { enchant } };
        }
        return rules.Abilities.FirstOrDefault(a => a.Text == request.Text && a.Targets.Count == request.Specs.Count)
               ?? rules.Abilities.FirstOrDefault(a => a.Targets.Count == request.Specs.Count);
    }

    private List<Target> LegalHarmTargets(GameView view, TargetSpec spec)
    {
        var targets = new List<Target>();
        if (spec.Kind is TargetKind.Any or TargetKind.Player or TargetKind.PlayerOrPlaneswalker or TargetKind.PermanentOrPlayer)
            targets.AddRange(view.Players.Where(p => p.Id != _me && !p.HasLost).Select(p => Target.Of(p.Id)));
        if (spec.Kind != TargetKind.Player)
            targets.AddRange(view.Battlefield.Where(c => c.Controller != _me && !Has(c, "Hexproof") && !Has(c, "Shroud") && Matches(c, spec.Kind)).Select(c => Target.Of(c.Id)));
        return targets;
    }

    private static bool Matches(CardView c, TargetKind kind) => kind switch
    {
        TargetKind.Any or TargetKind.Creature => (c.Types & CardType.Creature) != 0,
        TargetKind.CreatureOrPlaneswalker => (c.Types & (CardType.Creature | CardType.Planeswalker)) != 0,
        TargetKind.Planeswalker or TargetKind.PlayerOrPlaneswalker => (c.Types & CardType.Planeswalker) != 0,
        TargetKind.Artifact => (c.Types & CardType.Artifact) != 0,
        TargetKind.Enchantment => (c.Types & CardType.Enchantment) != 0,
        TargetKind.Land => (c.Types & CardType.Land) != 0,
        TargetKind.Permanent or TargetKind.PermanentOrPlayer => true,
        _ => false,
    };

    /// <summary>
    /// Best opposing target for a harmful effect: a valuable creature it actually kills, else the most valuable
    /// creature, else an opponent. Damage that can't kill anything goes to the opponent when allowed.
    /// </summary>
    private Target? BestHarmTarget(GameView view, AbilityDefinition ability, int index, IEnumerable<Target> legal)
    {
        var options = legal.ToList();
        int damage = DamageTo(ability, index, _x);
        var creatures = options
            .Where(t => t.Card is { } c && view.FindCard(c) is { } card && card.Controller != _me)
            .Select(t => (Target: t, Card: view.FindCard(t.Card!.Value)!))
            .ToList();
        // In multiplayer, a creature matters more when its controller is the biggest threat to us.
        double Weight(CardView c) => (CreatureValue(c) + OnBoardSynergy(view, c)) * (view.Players.Count(p => !p.HasLost) > 2 ? 1 + Threat(view, c.Controller) / 30 : 1);
        if (OnlyLethalHarm(ability, index))
        {
            // "Gets -2/-2" (with damage or not) only matters to a creature it kills; in a combat it changes, CombatTrick aims it.
            int shrink = ShrinkOf(ability, index, _x);
            var dies = creatures.Where(x => x.Card.Power is not null && DiesFrom(x.Card, damage, shrink))
                .OrderByDescending(x => Weight(x.Card)).FirstOrDefault();
            return dies.Card is not null ? dies.Target : null;
        }
        if (damage > 0)
        {
            var killables = creatures.Where(x => damage >= RemainingToughness(x.Card) && !Has(x.Card, "Indestructible"))
                .OrderByDescending(x => Weight(x.Card)).ToList();
            // A slip: another creature it kills than the one that matters most.
            var killable = killables.Count > 1 && Slips() ? SlipPick(killables) : killables.FirstOrDefault();
            if (killable.Card is not null && CreatureValue(killable.Card) >= 2) return killable.Target;
            // To the face: a player it finishes off first, otherwise the biggest threat.
            var face = options.Where(t => t.Player is { } p && p != _me)
                .OrderBy(t => view.Players[t.Player!.Value.Value].Life <= damage ? 0 : 1)
                .ThenByDescending(t => Threat(view, t.Player!.Value))
                .FirstOrDefault();
            if (face.Player is not null) return face;
            return killable.Card is not null ? killable.Target : null;
        }
        var best = creatures.Count > 1 && Slips() ? SlipPick(creatures)
            : creatures.OrderByDescending(x => x.Card.Power is null ? PermanentValue(x.Card) + OnBoardSynergy(view, x.Card) : Weight(x.Card)).FirstOrDefault();
        if (best.Card is not null) return best.Target;
        var opponent = options.FirstOrDefault(t => t.Player is { } pl && pl != _me);
        return opponent.Player is not null ? opponent : null;
    }

    /// <summary>Best friendly target for a helpful effect: our most valuable creature, else ourselves.</summary>
    private Target? BestHelpTarget(GameView view, IEnumerable<Target> legal)
    {
        var options = legal.ToList();
        var mine = options
            .Where(t => t.Card is { } c && view.FindCard(c) is { } card && card.Controller == _me && (card.Types & CardType.Creature) != 0)
            .OrderByDescending(t => CreatureValue(view.FindCard(t.Card!.Value)!))
            .FirstOrDefault();
        if (mine.Card is not null) return mine;
        var self = options.FirstOrDefault(t => t.Player == _me);
        return self.Player is not null ? self : null;
    }

    // ---------------------------------------------------------------- combat

    public async Task<IReadOnlyList<AttackDeclaration>> DeclareAttackersAsync(
        GameView view, IReadOnlyList<CardId> possibleAttackers, IReadOnlyList<PlayerId> defenders)
    {
        if (view.Viewer != _me) return await For(view).DeclareAttackersAsync(view, possibleAttackers, defenders);
        var planned = SlipAttacks(view, possibleAttackers, defenders, await HeuristicAttacksAsync(view, possibleAttackers, defenders));
        return Search is null ? planned : await SearchAttacksAsync(view, possibleAttackers, defenders, planned);
    }

    private async Task<IReadOnlyList<AttackDeclaration>> HeuristicAttacksAsync(
        GameView view, IReadOnlyList<CardId> possibleAttackers, IReadOnlyList<PlayerId> defenders)
    {
        var declared = (await ChooseAttackersAsync(view, possibleAttackers, defenders))
            // A creature that can't attack the chosen player attacks another it may attack, or stays home.
            .Select(d => view.MayAttack(d.Attacker, d.Defender) || d.Planeswalker is not null ? d
                : defenders.FirstOrDefault(p => view.MayAttack(d.Attacker, p)) is var other && view.MayAttack(d.Attacker, other) ? d with { Defender = other } : null)
            .OfType<AttackDeclaration>().ToList();
        // Requirements and restrictions ("attacks each combat if able", goad, "can't attack alone"): made legal, keeping the plan.
        if (view.AttackRequest is { } rules && !rules.IsLegal(declared, out _)) declared = rules.Complete(declared).ToList();
        // Creatures whose attack costs something of their own: only those the mana can pay for, the strongest first.
        if (view.AttackerTaxes.Count > 0)
        {
            int left = view.AttackTaxBudget;
            var paid = new List<AttackDeclaration>();
            foreach (var d in declared.OrderByDescending(d => view.FindCard(d.Attacker)?.Power ?? 0))
            {
                int cost = view.AttackerTaxes.Where(t => t.Attacker == d.Attacker && t.Defender == d.Defender).Sum(t => t.Generic);
                if (cost > left) continue;
                left -= cost;
                paid.Add(d);
            }
            declared = paid;
            if (view.AttackRequest is { } paidRules && !paidRules.IsLegal(declared, out _)) declared = paidRules.Complete(declared).ToList();
        }
        if (view.AttackTaxes.Count == 0) return declared;
        // Only as many attackers as the attack taxes can be paid for, the strongest first; taxes add up across defenders.
        var budget = view.AttackTaxes.ToDictionary(t => t.Defender, t => t.Affordable);
        int affordable = view.AttackTaxes.Select(t => t.Affordable).DefaultIfEmpty(int.MaxValue).Min();
        var kept = new List<AttackDeclaration>();
        int taxedSoFar = 0;
        foreach (var d in declared.OrderByDescending(d => view.FindCard(d.Attacker)?.Power ?? 0))
        {
            if (!budget.ContainsKey(d.Defender)) { kept.Add(d); continue; }
            if (taxedSoFar >= affordable || taxedSoFar >= budget[d.Defender]) continue;
            kept.Add(d);
            taxedSoFar++;
        }
        // Leaving taxed attackers home may leave a creature that can't attack alone on its own: keep the rest legal.
        if (view.AttackRequest is { } rest && !rest.IsLegal(kept, out _)) kept = rest.WithoutTaxedDefenders().Complete(kept).ToList();
        return kept;
    }

    private async Task<IReadOnlyList<AttackDeclaration>> ChooseAttackersAsync(
        GameView view, IReadOnlyList<CardId> possibleAttackers, IReadOnlyList<PlayerId> defenders)
    {
        var attackers = possibleAttackers.Select(view.FindCard).OfType<CardView>().ToList();
        if (Plan is not null && Environment.GetEnvironmentVariable("SABOTAGE") == "1") return new List<AttackDeclaration>();
        List<CardView> BlockersOf(PlayerId p) =>
            view.Battlefield.Where(c => c.Controller == p && (c.Types & CardType.Creature) != 0 && !c.Tapped && !Has(c, "Can't block")).ToList();

        // Alpha strike at an opponent our whole attack finishes even after their best blocks (chumps included).
        foreach (var defender in defenders.OrderBy(d => view.Players[d.Value].Life))
        {
            var swing = attackers.Where(a => (a.Power ?? 0) > 0).ToList();
            if (swing.Count == 0) break;
            int life = view.Players[defender.Value].Life;
            var predicted = AssignBlocks(swing, BlockersOf(defender), life, (b, a) => CanBlock(b, a) && !Has(a, "Can't be blocked"), a => Has(a, "Menace") ? 2 : 1);
            if (swing.Sum(a => Through(a, predicted[a.Id])) >= life)
            {
                await PaceAsync();
                return swing.Select(a => new AttackDeclaration(a.Id, defender)).ToList();
            }
        }

        // Otherwise pressure the biggest threat rather than the weakest player: hitting someone who is no danger
        // spends creatures we may need against the strong ones. Creatures that only defend well stay home.
        var candidates = attackers.Where(a => !IsDefensive(a)).ToList();
        if (defenders.Count > 1)
        {
            // Keep blockers back against whoever could hit us hardest next turn: creatures that block their attackers
            // well (survive or trade up), or anything at all if their swing would be lethal.
            var dangerous = defenders.OrderByDescending(d => PotentialAttack(view, d)).First();
            int danger = PotentialAttack(view, dangerous);
            var theirAttackers = view.Battlefield.Where(c => c.Controller == dangerous && (c.Types & CardType.Creature) != 0 && !Has(c, "Defender")).ToList();
            bool BlocksWell(CardView guard) => theirAttackers.Any(a =>
                CanBlock(guard, a) && ((guard.Toughness ?? 0) > (a.Power ?? 0) || (guard.Power ?? 0) >= RemainingToughness(a) || Has(guard, "Deathtouch")));
            var guards = danger >= view.Self.Life
                ? candidates.OrderByDescending(c => c.Toughness ?? 0).Take(2).ToList()
                : danger >= view.Self.Life / 3
                    ? candidates.Where(BlocksWell).OrderByDescending(c => c.Toughness ?? 0).Take(1).ToList()
                    : new List<CardView>();
            foreach (var guard in guards) candidates.Remove(guard);
        }
        var byThreat = defenders.OrderByDescending(d => Threat(view, d)).ToList();
        var declarations = new List<AttackDeclaration>();
        // Opposing planeswalkers and its own battles: attack one with enough safe power to finish it.
        foreach (var walker in view.Battlefield.Where(c => c.CanBeAttacked && defenders.Contains(c.AttackedThrough)
                     && (c.Protector is null || c.Controller == _me)).OrderByDescending(c => c.Loyalty))
        {
            var safe = candidates.Where(a => SafeToAttack(a, BlockersOf(walker.AttackedThrough), TradeMargin(view, walker.AttackedThrough))).OrderByDescending(a => a.Power ?? 0).ToList();
            var sent = new List<CardView>();
            foreach (var a in safe)
            {
                if (sent.Sum(x => x.Power ?? 0) >= walker.Loyalty) break;
                sent.Add(a);
            }
            if (sent.Sum(x => x.Power ?? 0) < walker.Loyalty) continue;
            foreach (var a in sent)
            {
                declarations.Add(new AttackDeclaration(a.Id, walker.AttackedThrough, walker.Id));
                candidates.Remove(a);
            }
        }
        foreach (var attacker in candidates)
        {
            foreach (var defender in byThreat)
            {
                if (!SafeToAttack(attacker, BlockersOf(defender), TradeMargin(view, defender))) continue;
                declarations.Add(new AttackDeclaration(attacker.Id, defender));
                break;
            }
        }
        // Creatures that attack each combat if able always go (at the biggest threat).
        foreach (var forced in attackers.Where(a => a.AttacksEachCombat && declarations.All(d => d.Attacker != a.Id)))
            declarations.Add(new AttackDeclaration(forced.Id, byThreat[0]));
        if (declarations.Count > 0) await PaceAsync();
        return declarations;
    }

    /// <summary>Better kept back as a blocker than sent in: no power, or a wall-like body.</summary>
    private static bool IsDefensive(CardView c)
    {
        int power = c.Power ?? 0, toughness = c.Toughness ?? 0;
        return power <= 0 || (power <= 2 && toughness >= 2 * Math.Max(1, power) && toughness >= 4);
    }

    /// <summary>No blocker can kill it without dying in return, or nothing can block it at all.</summary>
    private static bool SafeToAttack(CardView attacker, List<CardView> blockers, double tradeMargin = 1)
    {
        var able = blockers.Where(b => CanBlock(b, attacker)).ToList();
        if (able.Count == 0 || Has(attacker, "Can't be blocked")) return true;
        if (Has(attacker, "Menace") && able.Count < 2) return true;
        if (!Has(attacker, "Menace"))
            foreach (var b in able)
            {
                bool killsAttacker = Kills(attacker, new[] { b });
                bool dies = Dies(b, attacker);
                if (killsAttacker && !dies) return false;                                         // bad trade for us
                if (killsAttacker && dies && CreatureValue(attacker) > CreatureValue(b) + tradeMargin) return false; // we'd lose more
            }
        // Two blockers that kill it while losing clearly less than it is worth.
        for (int i = 0; i < able.Count; i++)
            for (int j = i + 1; j < able.Count; j++)
            {
                var pair = new[] { able[i], able[j] };
                if (!Kills(attacker, pair)) continue;
                if (MostLost(attacker, pair) + tradeMargin < CreatureValue(attacker)) return false;
            }
        return true;
    }

    private static bool CanBlock(CardView blocker, CardView attacker) =>
        !Has(blocker, "Can't block") && (!Has(attacker, "Flying") || Has(blocker, "Flying") || Has(blocker, "Reach"));

    public async Task<IReadOnlyList<BlockDeclaration>> DeclareBlockersAsync(GameView view, BlockRequest request)
    {
        if (view.Viewer != _me) return await For(view).DeclareBlockersAsync(view, request);
        // Choosing an opponent's blocks ("the attacking player chooses how each creature blocks").
        if (request.Attackers.Select(view.FindCard).Any(a => a?.Controller == _me))
        {
            var hostile = HostileBlocks(view, request);
            if (!request.IsLegal(hostile, out _)) hostile = request.Complete(hostile).ToList();
            if (hostile.Count > 0) await PaceAsync();
            return hostile;
        }
        RememberAttacks(view);
        var blocks = PlanBlocks(view, request);
        // Requirements (lures, "must be blocked") and restrictions: the closest legal declaration to the plan (rule 509.1c).
        if (!request.IsLegal(blocks, out _)) blocks = request.Complete(blocks).ToList();
        blocks = SlipBlocks(view, request, blocks);
        // A block tax: only as many blocking creatures as can be paid for, kept in the plan's order (then made legal again).
        if (request.TaxPerBlocker is not null && blocks.Select(b => b.Blocker).Distinct().Count() > request.AffordableBlockers)
        {
            var paid = blocks.Select(b => b.Blocker).Distinct().Take(request.AffordableBlockers).ToHashSet();
            blocks = request.Complete(blocks.Where(b => paid.Contains(b.Blocker)).ToList()).ToList();
        }
        // Creatures with a cost of their own to block: only those the mana left pays for, cheapest first in the plan's order.
        if (request.BlockerCosts.Count > 0)
        {
            int budget = request.GenericBudget;
            var unpaid = new List<CardId>();
            foreach (var blocker in blocks.Select(b => b.Blocker).Distinct())
                if (request.BlockerCosts.TryGetValue(blocker, out int cost))
                {
                    if (cost <= budget) budget -= cost;
                    else unpaid.Add(blocker);
                }
            var costly = request.BlockerCosts.Keys.Where(k => !blocks.Any(b => b.Blocker == k) || unpaid.Contains(k));
            var free = request.WithoutBlockers(costly);
            blocks = free.Complete(blocks.Where(b => free.Blockers.Contains(b.Blocker)).ToList()).ToList();
        }
        if (Search is not null && request.TaxPerBlocker is null && request.BlockerCosts.Count == 0) blocks = (await SearchBlocksAsync(view, request, blocks)).ToList();
        if (blocks.Count > 0) await PaceAsync();
        return blocks;
    }

    /// <summary>
    /// An opponent's blocks chosen by us as the attacking player: only the creatures that must block do, each where it dies without killing
    /// our attacker if it can, else where it costs us the least (damage piled on one attacker counts).
    /// </summary>
    private static List<BlockDeclaration> HostileBlocks(GameView view, BlockRequest request)
    {
        var blocks = new List<BlockDeclaration>();
        var damageOn = new Dictionary<CardId, int>();
        foreach (var blocker in request.MustBlock.Select(view.FindCard).OfType<CardView>().OrderByDescending(CreatureValue))
        {
            if (!request.CanBlock.TryGetValue(blocker.Id, out var options) || options.Count == 0) continue;
            double Score(CardId attackerId)
            {
                if (view.FindCard(attackerId) is not { } attacker) return double.MinValue;
                bool blockerDies = (attacker.Power ?? 0) >= RemainingToughness(blocker);
                bool attackerDies = damageOn.GetValueOrDefault(attackerId) + (blocker.Power ?? 0) >= RemainingToughness(attacker);
                return (blockerDies ? CreatureValue(blocker) : 0) - (attackerDies ? CreatureValue(attacker) : 0);
            }
            var best = options.OrderByDescending(Score).First();
            damageOn[best] = damageOn.GetValueOrDefault(best) + (blocker.Power ?? 0);
            blocks.Add(new BlockDeclaration(blocker.Id, best));
        }
        return blocks;
    }

    /// <summary>
    /// Blocks in three steps: first survive if the attack is lethal (chump the biggest threats, two blockers on a
    /// menace attacker); if nothing saves us, use every blocker to take as many attackers down as possible; otherwise
    /// make good blocks (free kills, safe walls, fair trades) and double blocks that kill a big attacker.
    /// </summary>
    public static List<BlockDeclaration> PlanBlocks(GameView view, BlockRequest request)
    {
        var attackers = request.Attackers.Select(view.FindCard).OfType<CardView>().ToList();
        var blockers = request.Blockers.Select(view.FindCard).OfType<CardView>().ToList();
        var assigned = AssignBlocks(attackers, blockers, view.Self.Life,
            (b, a) => request.CanBlock.TryGetValue(b.Id, out var list) && list.Contains(a.Id),
            a => Math.Max(1, request.MinimumBlockers.GetValueOrDefault(a.Id, 1)));
        return assigned.SelectMany(kv => kv.Value.Select(b => new BlockDeclaration(b.Id, kv.Key))).ToList();
    }

    /// <summary>Damage that still gets through from an attacker with these blockers (trample goes past lethal damage).</summary>
    private static int Through(CardView a, IReadOnlyList<CardView> by) =>
        by.Count == 0 ? a.Power ?? 0
        : Has(a, "Trample") ? Math.Max(0, (a.Power ?? 0) - by.Sum(b => Has(a, "Deathtouch") ? 1 : Math.Max(0, RemainingToughness(b)))) : 0;

    /// <summary>
    /// Whether these blockers together destroy the attacker. A first striker kills blockers before they hit back, and it
    /// picks which ones: the blockers kill it only if every way it can spend its first-strike damage leaves enough of them.
    /// </summary>
    private static bool Kills(CardView a, IReadOnlyList<CardView> by)
    {
        if (Has(a, "Indestructible")) return false;
        bool HitBack(IEnumerable<CardView> hitting) =>
            hitting.Any(b => Has(b, "Deathtouch") && (b.Power ?? 0) > 0) || hitting.Sum(b => b.Power ?? 0) >= RemainingToughness(a);
        if (!Has(a, "First strike") && !Has(a, "Double strike")) return HitBack(by);
        var exposed = by.Where(b => !Has(b, "First strike") && !Has(b, "Double strike")).ToList();
        return KillableSets(a, exposed, a.Power ?? 0).All(killed => HitBack(by.Except(killed)));
    }

    /// <summary>Damage the attacker must assign to a blocker to destroy it (none can if it's indestructible).</summary>
    private static int LethalNeed(CardView a, CardView b) =>
        Has(b, "Indestructible") ? int.MaxValue : Has(a, "Deathtouch") && (a.Power ?? 0) > 0 ? 1 : Math.Max(0, RemainingToughness(b));

    /// <summary>Every set of these blockers that <paramref name="damage"/> points of the attacker's damage can destroy (the empty set too).</summary>
    private static IEnumerable<List<CardView>> KillableSets(CardView a, IReadOnlyList<CardView> blockers, int damage)
    {
        var list = blockers.Take(10).ToList();
        for (int mask = 0; mask < 1 << list.Count; mask++)
        {
            var set = list.Where((_, i) => (mask & (1 << i)) != 0).ToList();
            if (set.Sum(b => (long)LethalNeed(a, b)) <= damage) yield return set;
        }
    }

    /// <summary>
    /// What a group of blockers loses: the most valuable set the attacker can destroy with its damage (twice its power
    /// with double strike); nothing if first-striking blockers destroy it before it deals damage.
    /// </summary>
    private static double MostLost(CardView a, IReadOnlyList<CardView> by)
    {
        bool attackerFirst = Has(a, "First strike") || Has(a, "Double strike");
        var firstStrikers = by.Where(b => Has(b, "First strike") || Has(b, "Double strike")).ToList();
        if (!attackerFirst && !Has(a, "Indestructible") && firstStrikers.Count > 0
            && (firstStrikers.Any(b => Has(b, "Deathtouch") && (b.Power ?? 0) > 0) || firstStrikers.Sum(b => b.Power ?? 0) >= RemainingToughness(a)))
            return 0;
        int damage = (a.Power ?? 0) * (Has(a, "Double strike") ? 2 : 1);
        return KillableSets(a, by, damage).Select(set => set.Sum(CreatureValue)).DefaultIfEmpty(0).Max();
    }

    /// <summary>Whether a blocker dies to the attacker's damage.</summary>
    private static bool Dies(CardView b, CardView a) =>
        !Has(b, "Indestructible") && ((a.Power ?? 0) >= RemainingToughness(b) || (Has(a, "Deathtouch") && (a.Power ?? 0) > 0));

    /// <summary>
    /// The blocking plan for a defender at <paramref name="life"/>: which blockers go on which attacker. Used for
    /// our own blocks and to predict an opponent's blocks when deciding how to attack.
    /// </summary>
    public static Dictionary<CardId, List<CardView>> AssignBlocks(IReadOnlyList<CardView> attackers, IReadOnlyList<CardView> allBlockers, int life,
        Func<CardView, CardView, bool> Able, Func<CardView, int> Needed)
    {
        var assigned = attackers.ToDictionary(a => a.Id, _ => new List<CardView>());
        var free = allBlockers.ToList();
        int Incoming() => attackers.Sum(a => Through(a, assigned[a.Id]));
        void Assign(CardView a, IEnumerable<CardView> by)
        {
            foreach (var b in by.ToList()) { assigned[a.Id].Add(b); free.Remove(b); }
        }

        // The cheapest group of free blockers that can legally block this attacker (with the most damage stopped).
        List<CardView>? CheapestGroup(CardView a, Func<List<CardView>, bool>? goal = null)
        {
            var able = free.Where(b => Able(b, a)).OrderBy(CreatureValue).ToList();
            int need = Needed(a) - assigned[a.Id].Count;
            if (able.Count < Math.Max(0, need)) return null;
            var group = able.Take(Math.Max(0, need)).ToList();
            if (goal is null) return group;
            foreach (var extra in able.Skip(group.Count))
            {
                if (goal(assigned[a.Id].Concat(group).ToList())) return group;
                group.Add(extra);
            }
            return goal(assigned[a.Id].Concat(group).ToList()) ? group : null;
        }

        // 1. Survive: stop the most damage per blocker spent until the attack isn't lethal.
        while (Incoming() >= life)
        {
            var best = attackers
                .Where(a => assigned[a.Id].Count == 0)
                .Select(a => (Attacker: a, Group: CheapestGroup(a)))
                .Where(x => x.Group is { Count: > 0 })
                .Select(x => (x.Attacker, Group: x.Group!, Saved: (x.Attacker.Power ?? 0) - Through(x.Attacker, x.Group!)))
                .Where(x => x.Saved > 0)
                .OrderByDescending(x => (double)x.Saved / x.Group.Count).ThenBy(x => x.Group.Sum(CreatureValue))
                .FirstOrDefault();
            if (best.Attacker is null) break;
            Assign(best.Attacker, best.Group);
        }

        if (Incoming() >= life)
        {
            // 2. We lose anyway: throw everything in to destroy as many attackers as we can, most valuable first.
            foreach (var a in attackers) assigned[a.Id].Clear();
            free = allBlockers.ToList();
            foreach (var a in attackers.OrderByDescending(CreatureValue))
                if (CheapestGroup(a, by => Kills(a, by)) is { } group) Assign(a, group);
            // Whatever is left still blocks (it can't make things worse): pile on blocked attackers that would survive,
            // then on unblocked ones it can block alone.
            foreach (var b in free.ToList())
            {
                var target = attackers.Where(a => Able(b, a) && assigned[a.Id].Count > 0 && !Kills(a, assigned[a.Id])).OrderByDescending(CreatureValue).FirstOrDefault()
                             ?? attackers.Where(a => Able(b, a) && assigned[a.Id].Count == 0 && Needed(a) == 1).OrderByDescending(a => a.Power ?? 0).FirstOrDefault();
                if (target is not null) Assign(target, new[] { b });
            }
        }
        else
        {
            // 3. Not lethal: good single blocks, then double blocks that kill a big attacker.
            foreach (var a in attackers.Where(a => assigned[a.Id].Count == 0 && Needed(a) == 1).OrderByDescending(a => a.Power ?? 0))
            {
                var able = free.Where(b => Able(b, a)).ToList();
                CardView? pick =
                    able.Where(b => Kills(a, new[] { b }) && !Dies(b, a)).OrderBy(CreatureValue).FirstOrDefault()                       // free kill
                    ?? able.Where(b => !Dies(b, a)).OrderBy(CreatureValue).FirstOrDefault(b => (a.Power ?? 0) >= 2)                      // safe wall
                    ?? able.Where(b => Kills(a, new[] { b }) && CreatureValue(b) <= CreatureValue(a)).OrderBy(CreatureValue).FirstOrDefault(); // fair trade
                if (pick is not null) Assign(a, new[] { pick });
            }
            foreach (var a in attackers.Where(a => assigned[a.Id].Count == 0).OrderByDescending(CreatureValue))
            {
                var able = free.Where(b => Able(b, a)).OrderByDescending(b => b.Power ?? 0).ToList();
                (CardView, CardView)? bestPair = null;
                double bestCost = double.MaxValue;
                for (int i = 0; i < able.Count; i++)
                    for (int j = i + 1; j < able.Count; j++)
                    {
                        var pair = new[] { able[i], able[j] };
                        if (!Kills(a, pair)) continue;
                        // The attacker spends its damage on what it can destroy; count the most we'd lose.
                        double lost = MostLost(a, pair);
                        if (lost < CreatureValue(a) && lost < bestCost) { bestCost = lost; bestPair = (able[i], able[j]); }
                    }
                if (bestPair is { } p2) Assign(a, new[] { p2.Item1, p2.Item2 });
            }
        }
        return assigned;
    }

    /// <summary>
    /// Says yes (the commander goes back to the command zone, optional effects are done), except to a "you may" effect
    /// that would hurt our own permanent or us: one we had to target because nothing else was legal; and to an optional
    /// sacrifice that isn't worth its payoff (see <see cref="PaymentWorthIt"/>).
    /// </summary>
    public Task<bool> ChooseYesNoAsync(GameView view, YesNoRequest request) => view.Viewer != _me ? For(view).ChooseYesNoAsync(view, request) : request.Suggested is { } suggested ? Task.FromResult(suggested) :
        // Another player goes infinite: it looks at the first round if it holds something to answer with, and lets it go on if it doesn't use it.
        request.Prompt.EndsWith(" times. Respond?", StringComparison.Ordinal) ? Task.FromResult(CanAnswer(view)) :
        // Asked only when the full cost can be paid too: a card with morph is cast face up then (face down only when that's all it can afford),
        // and a card with evoke is cast to stay rather than evoked.
        Task.FromResult(!EndsALoop(view, request) && !request.Prompt.Contains(" face down as a 2/2", StringComparison.Ordinal)
                        && !request.Prompt.Contains(" for its evoke cost ", StringComparison.Ordinal)
                        && !(request.Card is { } source && HurtsOwnTarget(view, source, request.Prompt))
                        && !(request.Card is { } payer && FindMayPay(view, payer, request.Prompt) is { Options: null } pay && !PaymentWorthIt(view, payer, pay, pay.Extra))
                        && !(request.Card is { } looter && FindMayDo(view, looter, request.Prompt) is { } may && !MayDiscardWorthIt(view, may)));

    /// <summary>An instant (or a card with flash) in hand, and mana for something.</summary>
    private bool CanAnswer(GameView view) =>
        view.Battlefield.Any(c => c.Controller == _me && !c.Tapped && (c.Types & CardType.Land) != 0)
        && view.Self.Hand.Any(c => Rules(view, c.Id) is { } card && (card.Types.HasFlag(CardType.Instant) || card.KeywordAbilities.Contains(Keyword.Flash)));

    /// <summary>The "you may …" of a source with this prompt, if any.</summary>
    private MayDo? FindMayDo(GameView view, CardId source, string prompt)
    {
        var rules = Rules(view, source) ?? _definitions(source);
        if (rules is null) return null;
        var abilities = rules.Spell is { } spell ? rules.Abilities.Append(spell) : rules.Abilities;
        return abilities.SelectMany(a => AllEffects(a.Effects)).OfType<MayDo>().FirstOrDefault(m => m.Prompt == prompt);
    }

    /// <summary>
    /// An optional loot or rummage ("you may draw a card; if you do, discard a card", "you may discard a card; if you do, draw
    /// a card"): taken when it would throw away less than it brings. Other optional actions are left as they were (yes).
    /// </summary>
    private bool MayDiscardWorthIt(GameView view, MayDo may)
    {
        var effects = Unwrapped(may.Effects).ToList();
        if (!effects.Any(e => e is Discard { Who.Kind: SubjectKind.You })) return true;
        var hand = HandWorths(view);
        double value = 0;
        foreach (var effect in effects)
        {
            if (effect is DrawCards { Who.Kind: SubjectKind.You } draw)
            {
                hand.AddRange(Enumerable.Repeat(DrawnCardWorth, draw.Count.Estimate));
                value += DrawnCardWorth * draw.Count.Estimate;
            }
            else if (effect is Discard { Who.Kind: SubjectKind.You } discard) value -= ThrowAway(hand, discard.Count.Estimate);
            else value += PayoffValue(new[] { effect });
        }
        return value >= 0;
    }

    /// <summary>How many times this turn the same "you may" of the same source was asked.</summary>
    private readonly Dictionary<(CardId? Source, string Prompt), (int Turn, int Count)> _askedThisTurn = new();

    /// <summary>The most times in one turn the bot says yes to the same optional action of the same source, casts the same card or activates the same ability.</summary>
    private const int LoopLimit = 40;

    /// <summary>
    /// A loop that only goes on while this player keeps taking an optional action (rule 732.2a: that player chooses how many times):
    /// past <see cref="LoopLimit"/> repetitions in one turn the bot stops it.
    /// </summary>
    private bool EndsALoop(GameView view, YesNoRequest request)
    {
        var key = (request.Card, request.Prompt);
        var (turn, count) = _askedThisTurn.GetValueOrDefault(key);
        count = turn == view.TurnNumber ? count + 1 : 1;
        _askedThisTurn[key] = (view.TurnNumber, count);
        return count > LoopLimit;
    }

    /// <summary>The targets last chosen for each source's ability, to judge its "you may" choice as it resolves.</summary>
    private readonly Dictionary<CardId, (AbilityDefinition Ability, IReadOnlyList<Target> Targets)> _lastTargets = new();

    private bool HurtsOwnTarget(GameView view, CardId source, string prompt)
    {
        if (!_lastTargets.TryGetValue(source, out var last)) return false;
        var may = MayEffects(last.Ability.Effects).FirstOrDefault(m => m.Prompt == prompt);
        if (may is null) return false;
        for (int i = 0; i < last.Targets.Count; i++)
        {
            var t = last.Targets[i];
            bool ours = t.Player == _me || (t.Card is { } c && view.FindCard(c) is { } card && card.Controller == _me);
            if (ours && Unwrapped(may.Effects).Any(e => RefersToTarget(e, i) && IsHarmful(e))) return true;
        }
        return false;
    }

    private static IEnumerable<MayDo> MayEffects(IEnumerable<Effect> effects)
    {
        foreach (var effect in effects)
        {
            if (effect is MayDo m) { yield return m; foreach (var inner in MayEffects(m.Effects)) yield return inner; }
            else if (effect is IfThen i) foreach (var inner in MayEffects(i.Else is { } e ? i.Then.Concat(e) : i.Then)) yield return inner;
        }
    }

    public Task<DamageAssignment> AssignCombatDamageAsync(GameView view, DamageAssignmentRequest request) => view.Viewer != _me ? For(view).AssignCombatDamageAsync(view, request) :
        Task.FromResult(request.Suggested);

    public Task<IReadOnlyList<ManaTap>?> ChooseManaPaymentAsync(GameView view, ManaPaymentRequest request) => view.Viewer != _me ? For(view).ChooseManaPaymentAsync(view, request) :
        Task.FromResult<IReadOnlyList<ManaTap>?>(request.SuggestedTaps);
}
