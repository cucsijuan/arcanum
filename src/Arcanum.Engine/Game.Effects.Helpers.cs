// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using Arcanum.Engine.Mana;

namespace Arcanum.Engine;

public sealed partial class Game
{
    /// <summary>
    /// "You may choose new targets for [a spell or ability]" (rule 115.7d): its controller's targets, chosen by this effect's controller;
    /// a target left unchanged keeps the object it was.
    /// </summary>
    private async Task ChooseNewTargetsAsync(StackItem item, EffectContext ctx, bool ask)
    {
        var itemAbility = item switch
        {
            SpellOnStack sp => sp.Ability ?? CastingTargets(State.GetCard(sp.Card).Definition),
            AbilityOnStack ab => ab.Ability,
            _ => null,
        };
        if (itemAbility is null || itemAbility.Targets.Count == 0) return;
        string itemName = State.GetCard(item.SourceCard).Name;
        if (ask && !await ControllerOf(ctx.Controller).ChooseYesNoAsync(ViewFor(ctx.Controller), new YesNoRequest($"Choose new targets for {itemName}?", ctx.Source.Id))) return;
        var savedPlayer = _triggeredPlayer;
        _triggeredPlayer = (item as AbilityOnStack)?.Trigger?.Player;
        IReadOnlyList<ChosenTarget>? fresh;
        try { fresh = await ChooseTargetsAsync(item.Controller, itemAbility, item.SourceCard, itemName, canCancel: true, exactCount: item.Targets.Count, chooser: ctx.Controller); }
        finally { _triggeredPlayer = savedPlayer; }
        if (fresh is null || State.Stack.IndexOf(item) is var at && at < 0) return;
        var kept = fresh.Select((t, i) => i < item.Targets.Count && item.Targets[i].Target == t.Target ? item.Targets[i] : t).ToList();
        State.Stack[at] = item with { Targets = kept };
        if (State.Stack[at] is SpellOnStack retargetedSpell) _spellsOnStack[(retargetedSpell.Card, State.GetCard(retargetedSpell.Card).Version)] = retargetedSpell;
        var newlyAimed = kept.Where((t, i) => !(i < item.Targets.Count && item.Targets[i].Target == t.Target)).Select(t => t.Target.Card).OfType<CardId>().ToList();
        if (newlyAimed.Count > 0) QueueBecameTarget(State.Stack[at], newlyAimed);
    }

    /// <summary>
    /// "Reselect the targets at random … The new targets can't be you or a permanent you control": each target chosen at random among
    /// the legal ones but those (the current one included); a target with no such choice stays as it was.
    /// </summary>
    private void RetargetAtRandom(SpellOnStack item, PlayerId you)
    {
        var ability = item.Ability ?? CastingTargets(State.GetCard(item.Card).Definition);
        if (ability is null || ability.Targets.Count == 0 || item.Targets.Count == 0 || State.Stack.IndexOf(item) is var at && at < 0) return;
        int savedX = _announcedX;
        _announcedX = item.X;
        var targets = item.Targets.ToList();
        try
        {
            for (int i = 0; i < targets.Count; i++)
            {
                var options = LegalTargets(SpecAt(ability, i), item.Controller, item.Card)
                    .Where(t => !t.IsNone && t.Player != you && !(t.Card is { } c && t.StackObject is null && State.GetCard(c) is { Zone: Zone.Battlefield } p && p.Controller == you))
                    .Distinct().ToList();
                if (options.Count == 0) continue;
                var pick = options[Rng.Next(options.Count)];
                if (pick != targets[i].Target) targets[i] = new ChosenTarget(pick, VersionOf(pick));
            }
        }
        finally { _announcedX = savedX; }
        var retargeted = item with { Targets = targets };
        State.Stack[at] = retargeted;
        _spellsOnStack[(retargeted.Card, State.GetCard(retargeted.Card).Version)] = retargeted;
        var newlyAimed = targets.Where((t, i) => t.Target != item.Targets[i].Target).Select(t => t.Target.Card).OfType<CardId>().ToList();
        if (newlyAimed.Count > 0) QueueBecameTarget(retargeted, newlyAimed);
        Emit(new ChoiceMade(item.Card, $"{State.GetCard(item.Card).Name}: targets reselected at random"));
    }

    /// <summary>What a card put onto the battlefield becomes as it enters ("They're an artifact", "They are Food artifacts with …").</summary>
    private void BecomeAsItEnters(Card card, PutOntoBattlefield p, EffectContext ctx)
    {
        if (card.Zone != Zone.Battlefield) return;
        if (p.SetTypes is not null || p.SetSubtypes is not null || p.AddAbilities is not null || p.SetPower is not null || p.SetToughness is not null
            || p.SetName is not null || p.GrantsMana is not null)
            State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, Array.Empty<Keyword>())
            {
                SetName = p.SetName, GrantsMana = p.GrantsMana,
                SetTypes = p.SetTypes, SetSubtypes = p.SetSubtypes ?? (p.SetTypes is not null ? Array.Empty<string>() : null),
                Abilities = p.AddAbilities?.Select(a => BindGranter(a, ctx.Controller)).ToList(), Timestamp = NewTimestamp(),
                SetPower = p.SetPower, SetToughness = p.SetToughness,
            });
        if (p.AddSubtypes is not null || p.AddKeywords is not null || p.AddColors is not null || p.AddTypes != 0 || p.NoAbilities)
            State.LastingEffects.Add(new UntilEndOfTurnEffect(card.Id, card.Version, 0, 0, p.AddKeywords ?? (IReadOnlyList<Keyword>)Array.Empty<Keyword>())
            {
                AddSubtypes = p.AddSubtypes, AddColors = p.AddColors, AddTypes = p.AddTypes, Timestamp = NewTimestamp(), LosesAbilities = p.NoAbilities,
            });
        RecomputeContinuousEffects();
    }

    /// <summary>Amass (rule 701.47): an Army gets the counters, creating one first if the player has none.</summary>
    private async Task AmassAsync(PlayerId player, Amass amass, int count, EffectContext ctx)
    {
        bool IsArmy(Card c) => c.IsCreature && c.HasSubtype("Army");
        if (!State.PermanentsControlledBy(player).Any(IsArmy))
        {
            ctx.Results.Created.AddRange((await CreateTokenEventAsync(player, amass.Token, 1, false, ctx.Source)).Originals);
        }
        var armies = State.PermanentsControlledBy(player).Where(IsArmy).ToList();
        if (armies.Count == 0) return;
        var army = armies[0];
        if (armies.Count > 1)
        {
            var options = armies.Select(c => ViewBuilder.Card(State, c.Id, player)).ToList();
            var pick = await ControllerOf(player).ChooseCardsAsync(ViewFor(player),
                new CardChoiceRequest($"Amass {amass.Subtype}s {count}: choose an Army", ctx.Source.Id, options, 1, 1, CardChoicePurpose.Keep));
            Require(pick.Count == 1 && armies.Any(c => c.Id == pick[0]), "Choose one of your Armies.");
            army = State.GetCard(pick[0]);
        }
        PutCounters(army, CounterKind.PlusOnePlusOne, count, ctx.Controller);
        if (!army.HasSubtype(amass.Subtype))
            State.LastingEffects.Add(new UntilEndOfTurnEffect(army.Id, army.Version, 0, 0, Array.Empty<Keyword>())
            {
                AddSubtypes = new[] { amass.Subtype }, Timestamp = NewTimestamp(),
            });
        ctx.Results.Amassed = army.Id;
    }

    /// <summary>
    /// One event that creates tokens for a player, after the replacement effects that modify it: each one applies once, in
    /// the order the player chooses (rules 614.5 and 616.1) — "twice that many", "plus an additional Food", "a Food and a
    /// Treasure instead of a Food". Returns the tokens of the original kind and every token made.
    /// </summary>
    /// <param name="backFaceUp">A double-faced token copying a permanent with its back face up enters that way (rule 707.8a).</param>
    private async Task<(List<CardId> Originals, List<CardId> All)> CreateTokenEventAsync(PlayerId player, CardDefinition token, int count, bool tapped, Card source,
        bool backFaceUp = false, int enterCounters = 0)
    {
        var originals = new List<CardId>();
        var all = new List<CardId>();
        if (count <= 0) return (originals, all);
        if (State.TokensCreatedForThisTurn.Count > 0) player = await TokenCreatorAsync(player, count == 1 ? $"{token.Name} token" : $"{count} {token.Name} tokens");
        var batch = new List<(CardDefinition Token, int Count, bool Original)> { (token, count, true) };
        int doublings = Instances(player, Replacements.DoubleTokens) + State.GetPlayer(player).TokenDoublingsThisTurn.Count(t => t == State.TurnNumber)
            + State.Battlefield.Select(State.GetCard).Count(c => c.HasTextAbilities && c.Definition.DoublesEveryonesTokens); // "if one or more tokens would be created"
        int angels = State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Definition.CreatureTokensBecomeAngels);
        int triplings = State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Definition.TriplesYourCreatureTokens);
        int extraFoods = Instances(player, Replacements.ExtraFoodWithTokens);
        int extraFrogs = Instances(player, Replacements.ExtraFrogWithTokens);
        int extraClues = State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Solved && (c.Definition.ExtraRules & ExtraRules.ExtraClueWithTokensWhileSolved) != 0);
        int extraMutagens = State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Definition.ExtraMutagenWithTokens);
        int extraThopters = State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Definition.ExtraThopterWithArtifactTokens);
        int extraMaps = State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.ExtraMapWithArtifactTokens) != 0);
        int treasures = Instances(player, Replacements.FoodAlsoTreasure);
        int extraTreasures = State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.ExtraTreasureWithTreasures) != 0);
        int dragons = State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Definition.ArtifactTokensBecomeDragons);
        int eachOfThree = State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Definition.ClueFoodTreasureEach);
        int squirrels = State.PermanentsControlledBy(player).Count(c => c.HasTextAbilities && c.Definition.TokensPlusThatManySquirrels);
        var replacements = State.PermanentsControlledBy(player).SelectMany(c => c.Abilities.OfType<TokenReplacement>()).ToList();
        // "The first time you would create one or more tokens each turn, you may instead create that many copies of equipped creature"
        // (or "of enchanted permanent").
        bool CopiesHost(Card c) => c.HasTextAbilities && c.AttachedTo is { } host && State.GetCard(host) is { Zone: Zone.Battlefield } h
                                   && (c.Definition.FirstTokensCopyEquipped && h.IsCreature || c.Definition.FirstTokensCopyEnchanted);
        bool firstThisTurn = State.TokensCreatedOnTurn.GetValueOrDefault(player, -1) != State.TurnNumber;
        State.TokensCreatedOnTurn[player] = State.TurnNumber;
        var crowns = new List<Card>();
        // "… you may instead choose a creature other than [this]": the creature chosen as it applies.
        var chosenModels = new Dictionary<CardId, (CardId Card, int Version)>();
        if (firstThisTurn)
            foreach (var crown in State.PermanentsControlledBy(player).Where(CopiesHost).ToList())
                if (await ControllerOf(player).ChooseYesNoAsync(ViewFor(player), new YesNoRequest(
                        $"{crown.Name}: create copies of {State.GetCard(crown.AttachedTo!.Value).Name} instead?", crown.Id)))
                    crowns.Add(crown);
        if (firstThisTurn && State.ActivePlayer == player)
            foreach (var esix in State.PermanentsControlledBy(player).Where(c => c.HasTextAbilities && c.Definition.FirstTokensCopyChosenCreatureOnYourTurn).ToList())
            {
                var models = State.Battlefield.Select(State.GetCard).Where(c => c.IsCreature && c.Id != esix.Id).ToList();
                if (models.Count == 0) continue;
                var model = await ControllerOf(player).ChooseCardsAsync(ViewFor(player), new CardChoiceRequest(
                    $"{esix.Name}: you may choose a creature to create copies of instead", esix.Id,
                    models.Select(c => ViewBuilder.Card(State, c.Id, player)).ToList(), 0, 1, CardChoicePurpose.Keep));
                Require(model.Count <= 1 && model.All(id => models.Any(c => c.Id == id)), "Choose one of the creatures, or none.");
                if (model.Count == 0) continue;
                chosenModels[esix.Id] = (model[0], State.GetCard(model[0]).Version);
                crowns.Add(esix);
            }
        static bool ClueFoodOrTreasure(CardDefinition t) => t.Types.HasFlag(CardType.Artifact) && (t.Subtypes.Contains("Clue") || t.Subtypes.Contains("Food") || t.Subtypes.Contains("Treasure"));
        while (true)
        {
            int foods = batch.Where(b => b.Token.Subtypes.Contains("Food")).Sum(b => b.Count);
            var choices = new List<(string Label, Action Apply)>();
            if (doublings > 0) choices.Add(("Twice that many tokens", () => { batch = batch.Select(b => (b.Token, b.Count * 2, b.Original)).ToList(); doublings--; }));
            if (triplings > 0 && batch.Any(b => b.Token.Types.HasFlag(CardType.Creature)))
                choices.Add(("Three times that many creature tokens", () =>
                {
                    batch = batch.Select(b => b.Token.Types.HasFlag(CardType.Creature) ? (b.Token, b.Count * 3, b.Original) : b).ToList();
                    triplings--;
                }));
            if (angels > 0 && batch.Any(b => b.Token.Types.HasFlag(CardType.Creature) && b.Token.Name != AngelToken.Name))
                choices.Add(("That many 4/4 white Angels with flying and vigilance instead of the creature tokens", () =>
                {
                    batch = batch.Select(b => b.Token.Types.HasFlag(CardType.Creature) ? (AngelToken, b.Count, b.Original) : b).ToList();
                    angels--;
                }));
            if (extraFoods > 0) choices.Add(("Those tokens plus an additional Food", () => { batch.Add((PredefinedTokens.Food, 1, false)); extraFoods--; }));
            if (extraClues > 0) choices.Add(("Those tokens plus a Clue", () => { batch.Add((PredefinedTokens.Clue, 1, false)); extraClues--; }));
            if (extraFrogs > 0) choices.Add(("Those tokens plus a 1/1 green Frog", () => { batch.Add((FrogToken, 1, false)); extraFrogs--; }));
            if (extraMaps > 0 && batch.Any(b => b.Token.Types.HasFlag(CardType.Artifact)))
                choices.Add(("Those tokens plus an additional Map", () => { batch.Add((PredefinedTokens.Map, 1, false)); extraMaps--; }));
            if (extraThopters > 0 && batch.Any(b => b.Token.Types.HasFlag(CardType.Artifact)))
                choices.Add(("Those tokens plus a 1/1 Thopter with flying", () => { batch.Add((ThopterToken, 1, false)); extraThopters--; }));
            if (extraMutagens > 0) choices.Add(("Those tokens plus a Mutagen", () => { batch.Add((PredefinedTokens.Mutagen, 1, false)); extraMutagens--; }));
            if (extraTreasures > 0 && batch.Any(b => b.Token.Subtypes.Contains("Treasure")))
                choices.Add(("Those tokens plus an additional Treasure", () => { batch.Add((PredefinedTokens.Treasure, 1, false)); extraTreasures--; }));
            if (treasures > 0 && foods > 0) choices.Add(("A Treasure for each Food", () => { batch.Add((PredefinedTokens.Treasure, foods, false)); treasures--; }));
            if (dragons > 0 && batch.Any(b => b.Token.Types.HasFlag(CardType.Artifact)))
                choices.Add(("That many 5/5 red Dragons with flying instead of the artifact tokens", () =>
                {
                    batch = batch.Select(b => b.Token.Types.HasFlag(CardType.Artifact) ? (VisitingDragon, b.Count, b.Original) : b).ToList();
                    dragons--;
                }));
            // "Instead create one of each": each Clue, Food or Treasure about to be made becomes a Clue, a Food and a Treasure.
            if (eachOfThree > 0 && batch.Any(b => ClueFoodOrTreasure(b.Token)))
                choices.Add(("A Clue, a Food and a Treasure for each Clue, Food or Treasure", () =>
                {
                    int n = batch.Where(b => ClueFoodOrTreasure(b.Token)).Sum(b => b.Count);
                    bool original = batch.Any(b => ClueFoodOrTreasure(b.Token) && b.Original);
                    batch = batch.Where(b => !ClueFoodOrTreasure(b.Token))
                        .Concat(new[] { PredefinedTokens.Clue, PredefinedTokens.Food, PredefinedTokens.Treasure }.Select(t => (t, n, original))).ToList();
                    eachOfThree--;
                }));
            // "any": "if one or more tokens would be created under your control, that many [tokens] are created instead".
            bool Replaced(TokenReplacement r, CardDefinition t) => r.Subtype == "any" ? t.Name != r.Instead.Name : t.Subtypes.Contains(r.Subtype);
            foreach (var r in replacements.ToList().Where(r => batch.Any(b => Replaced(r, b.Token))))
                choices.Add((r.Subtype == "any" ? $"That many {r.Instead.Name} tokens instead" : $"A {r.Instead.Name} instead of each {r.Subtype}", () =>
                {
                    batch = batch.Select(b => Replaced(r, b.Token) ? (r.Instead, b.Count, b.Original) : b).ToList();
                    replacements.Remove(r);
                }));
            foreach (var crown in crowns.ToList())
                choices.Add((chosenModels.TryGetValue(crown.Id, out var named) ? $"That many copies of {State.GetCard(named.Card).Name} instead"
                    : crown.Definition.FirstTokensCopyEnchanted ? "That many copies of the enchanted permanent instead" : "That many copies of the equipped creature instead", () =>
                {
                    crowns.Remove(crown);
                    Card equipped;
                    if (chosenModels.TryGetValue(crown.Id, out var model))
                    {
                        if (State.GetCard(model.Card) is not { Zone: Zone.Battlefield } m || m.Version != model.Version) return;
                        equipped = m;
                    }
                    else
                    {
                        if (!CopiesHost(crown)) return;
                        equipped = State.GetCard(crown.AttachedTo!.Value);
                    }
                    var (copied, copiedBackFaceUp) = CopiableForToken(equipped);
                    CardDefinition AsToken(CardDefinition face) => face with { IsToken = true, ImageByName = face.ImageByName || (!face.IsToken && face.ImageKey is null) };
                    var copyToken = AsToken(copied) with { BackFace = copied.BackFace is { } back ? AsToken(back) : null };
                    batch = new() { (copyToken, batch.Sum(b => b.Count), true) };
                    backFaceUp = copiedBackFaceUp;
                }));
            if (squirrels > 0)
                choices.Add(("Those tokens plus that many 1/1 green Squirrels", () => { batch.Add((SquirrelToken, batch.Sum(b => b.Count), false)); squirrels--; }));
            if (choices.Count == 0) break;
            int pick = 0;
            if (choices.Count > 1)
            {
                pick = await ControllerOf(player).ChooseOptionAsync(ViewFor(player), new OptionRequest(
                    $"Creating {string.Join(", ", batch.Select(b => $"{b.Count} {b.Token.Name}"))}: which replacement applies next?", source.Id,
                    choices.Select(c => c.Label).ToList(), OptionKind.Other));
                Require(pick >= 0 && pick < choices.Count, "Choose one of the replacements.");
            }
            choices[pick].Apply();
        }
        BeginEnteringTogether();
        foreach (var (def, n, original) in batch)
            for (int i = 0; i < n; i++)
                if (await CreateTokenAsync(def, player, original && tapped, original && backFaceUp, original ? enterCounters : 0) is { } made)
                {
                    all.Add(made);
                    State.GetCard(made).CreatedBy = (source.Id, source.Version);
                    if (original) originals.Add(made);
                }
        EndEnteringTogether();
        if (all.Count > 0) Emit(new TokensCreated(all, player));
        State.GetPlayer(player).TokensCreatedThisTurn += all.Count;
        return (originals, all);
    }

    private static readonly TriggeredAbility ReturnThatCreatureToHand = new()
    {
        Trigger = TriggerEvent.EndOfCombat,
        Effects = new Effect[] { new ReturnToHand(Subject.Triggered) },
        Text = "At end of combat, return that creature to its owner's hand.",
    };

    /// <summary>
    /// "Creatures you control are every creature type. The same is true for creature spells you control and creature cards you own that
    /// aren't on the battlefield."
    /// </summary>
    private void RecomputeEveryCreatureType()
    {
        var granters = State.Battlefield.Select(State.GetCard).Where(c => c.HasTextAbilities && c.Definition.YourCreaturesAreEveryType).Select(c => c.Controller).ToHashSet();
        var chosen = State.Battlefield.Select(State.GetCard)
            .Where(c => c.HasTextAbilities && (c.Definition.ExtraRules & ExtraRules.YourCreaturesAreChosenType) != 0 && c.ChosenType is not null)
            .GroupBy(c => c.Controller).ToDictionary(g => g.Key, g => (IReadOnlyCollection<string>)g.Select(c => c.ChosenType!).Distinct().ToList());
        if (granters.Count == 0 && chosen.Count == 0 && !_everyCreatureTypeApplied) return;
        _everyCreatureTypeApplied = granters.Count > 0 || chosen.Count > 0;
        foreach (var card in State.Cards.Values)
        {
            var whose = card.Zone is Zone.Battlefield or Zone.Stack ? card.Controller : card.Owner;
            card.EveryCreatureType = granters.Contains(whose);
            card.ChosenCreatureTypes = chosen.TryGetValue(whose, out var types) ? types : Array.Empty<string>();
        }
    }

    private bool _everyCreatureTypeApplied;

    /// <summary>The 1/1 green Squirrel creature token created along with other tokens.</summary>
    private static readonly CardDefinition SquirrelToken = new()
    {
        Name = "Squirrel", Types = CardType.Creature, Subtypes = new[] { "Squirrel" }, Power = 1, Toughness = 1, Colors = new[] { "G" }, IsToken = true,
    };

    /// <summary>The 5/5 red Dragon creature token with flying created instead of artifact tokens.</summary>
    private static readonly CardDefinition VisitingDragon = new()
    {
        Name = "Dragon", Types = CardType.Creature, Subtypes = new[] { "Dragon" }, Power = 5, Toughness = 5, Colors = new[] { "R" }, Keywords = new[] { "Flying" }, IsToken = true,
    };

    /// <summary>
    /// The picture for a token made without one (a Food, Clue or Treasure made by a replacement rather than by a card's own
    /// ability): another token of its kind in this game (made earlier, or made by a card in the game), else
    /// <see cref="TokenPicture"/>. Null keeps it without a picture.
    /// </summary>
    private string? PictureForToken(CardDefinition token)
    {
        static string Kind(CardDefinition t) =>
            $"{t.Name}|{(t.Power is { } p ? $"{p}/{t.Toughness}" : "")}|{string.Concat(t.ColorList.OrderBy(c => c))}";
        var kind = Kind(token);
        if (_tokenPictures.TryGetValue(kind, out var known)) return known;
        string? found = State.Cards.Values.Select(c => c.Definition).FirstOrDefault(d => d.IsToken && d.ImageKey is not null && Kind(d) == kind)?.ImageKey;
        if (found is null)
            foreach (var card in State.Cards.Values)
            {
                foreach (var face in new[] { card.Definition, card.Definition.BackFace, card.Definition.Adventure })
                {
                    if (face is null) continue;
                    var abilities = face.Spell is { } spell ? face.Abilities.Prepend(spell) : face.Abilities;
                    found = abilities.SelectMany(EffectTree.All).OfType<CreateTokens>()
                        .FirstOrDefault(c => c.Token.ImageKey is not null && Kind(c.Token) == kind)?.Token.ImageKey;
                    if (found is not null) break;
                }
                if (found is not null) break;
            }
        found ??= TokenPicture?.Invoke(token);
        if (found is not null) _tokenPictures[kind] = found;
        return found;
    }

    private readonly Dictionary<string, string?> _tokenPictures = new();

    /// <summary>Where a token kind with no picture in the game gets one (the client's card data); null leaves it without.</summary>
    public Func<CardDefinition, string?>? TokenPicture { get; set; }

    /// <summary>While set, Aura and Equipment tokens being created enter attached to this permanent.</summary>
    private CardId? _tokensEnterAttachedTo;

    private async Task<CardId?> CreateTokenAsync(CardDefinition definition, PlayerId controller, bool tapped = false, bool backFaceUp = false, int enterCounters = 0)
    {
        var token = definition with { IsToken = true };
        if (token.ImageKey is null && !token.ImageByName && PictureForToken(token) is { } picture) token = token with { ImageKey = picture };
        var id = new CardId(State.Cards.Keys.Max(k => k.Value) + 1);
        var card = new Card(id, token, controller) { Zone = Zone.Battlefield, Transformed = (backFaceUp || EntersNightSide(token)) && token.BackFace is not null };
        // The player who creates a token owns it (rule 111.2), even if it enters under another player's control.
        var creator = controller;
        if (State.EnterUnderYourControl.Count > 0 && await EnteringControllerAsync(card, card.Transformed, controller) is var taker && taker != controller)
            card.Controller = card.BaseController = controller = taker;
        // "If a creature would enter and it wasn't cast, exile it instead": the token is exiled and ceases to exist (rule 111.7).
        if (TokenExiledInsteadOfEntering(card)) return null;
        card.EnteredWithoutItsRules = card.Is(CardType.Land) && EntersWithoutItsRules(card);
        card.Tapped = (tapped || card.Definition.EntersTapped && !card.EnteredWithoutItsRules || (card.Definition.IsCreature() && OpponentsCreaturesEnterTapped(controller))
                       || EntersTappedByOtherPermanents(id, controller, card.Definition.Is(CardType.Artifact), card.Definition.IsCreature(), card.Definition.Is(CardType.Land)))
                      && !(card.Definition.Is(CardType.Land) && Has(controller, Replacements.YourLandsEnterUntapped));
        // A token that "may enter as a copy of" something chooses as it enters too (a token copy of a clone, an embalmed one).
        if (await ChooseCopyAsync(card, controller, card.Transformed) is { } copiedAs)
        {
            card.CopyEndsAtCleanup = card.Definition.EntersAsCopyUntilEndOfTurn;
            card.CopiedDefinition = copiedAs;
        }
        if (await EnterAsYourMoldAsync(card, card.CopiedDefinition ?? card.Definition, controller, faceDown: false) is { } moldedToken) card.CopiedDefinition = moldedToken;
        State.Cards.Add(id, card);
        State.Battlefield.Add(id);
        // "A token that's a copy of that Aura attached to that creature": it enters attached (rule 303.4f / 301.5c).
        if (_tokensEnterAttachedTo is { } enterHost && State.GetCard(enterHost) is { Zone: Zone.Battlefield } enterHostCard
            && ((card.HasSubtype("Equipment") && enterHostCard.IsCreature)
                || (card.HasSubtype("Aura") && (card.Definition.EnchantTarget is not { } enchantSpec || CanEnchant(card, enchantSpec, enterHostCard)))))
            BecomeAttached(card, enterHost);
        BringsTheDay(card);
        card.NotedLifeTotal = card.Definition.NotesLifeAsItEnters ? State.GetPlayer(card.Controller).Life : null;
        EnterAttackingIfReplaced(card);
        State.GetPlayer(creator).CreatedTokenThisTurn = true;
        // It enters with the counters other permanents give it (rule 614.1c), so they are there when its enters triggers are collected.
        var entering = new List<(CounterKind Kind, int Count)>();
        if (enterCounters > 0) entering.Add((CounterKind.PlusOnePlusOne, enterCounters)); // "a token with N +1/+1 counters on it"
        if (!card.EnteredWithoutItsRules) AddOwnEnterCounters(card, entering); // "enters with", loyalty, vanishing: a token copy has them too (rule 707.5)
        if (card.Definition.FinalChapter > 0)
        {
            card.ReadAheadChapter = 1;
            entering.Add((CounterKind.Lore, 1)); // 714.3a
        }
        if (_pendingCopyCounters.Remove((id, card.Version), out int copyCounters)) entering.Add((CounterKind.PlusOnePlusOne, copyCounters));
        if (_pendingCopyCounterKinds.Remove((id, card.Version), out var copiedKinds)) entering.AddRange(copiedKinds);
        if (ExtraEnterCounters(card) is var extra and > 0) entering.Add((CounterKind.PlusOnePlusOne, extra));
        entering.AddRange(CounterKindsFromOthers(card));
        AddEnterSubtypes(card);
        if (ChoosesAsItEnters(card)) State.PendingEnterChoices.Add((id, card.Version));
        var placed = PlaceEnterCounters(card, entering, await OrderEnterCountersAsync(card, entering));
        Emit(new TokenCreated(id, creator));
        Emit(new CardMoved(id, creator, Zone.Exile, Zone.Battlefield, controller));
        if (_pendingCopyOrigins.Remove((id, card.Version), out var copyOrigin))
            _pendingTriggers.Add(new PendingTrigger(id, CopyExileOriginalTrigger, controller, new TriggerInfo(copyOrigin.Original, copyOrigin.Version)));
        AnnounceEnterCounters(card, placed);
        return id;
    }

    /// <summary>Scry or surveil: the player looks at the top cards and picks which ones leave the top.</summary>
    private async Task LookAtTopAsync(PlayerId who, int count, CardChoicePurpose purpose, Card source)
    {
        var player = State.GetPlayer(who);
        if (count <= 0) return; // scry 0 / surveil 0: no event, nothing triggers (rules 701.22b, 701.25c)
        bool scry = purpose == CardChoicePurpose.ScryToBottom;
        // "You may look at an additional two cards each time you surveil": the player may look at fewer (that many more at most).
        int extra = scry ? 0 : State.PermanentsControlledBy(who).Where(c => c.HasTextAbilities).Sum(c => c.Definition.SurveilExtraCards);
        if (extra > 0)
        {
            var more = await ControllerOf(who).ChooseNumberAsync(ViewFor(who), new NumberRequest(
                $"Surveil {count}: how many additional cards do you look at?", source.Id, 0, extra));
            Require(more >= 0 && more <= extra, "Choose a number in range.");
            count += more;
        }
        var top = player.Library.Take(count).ToList();
        // With an empty library nothing is looked at, but the player still scried or surveilled (rules 701.22d, 701.25d).
        if (top.Count > 0) await LookAtTopCardsAsync(who, top, count, scry, purpose, source);
        var happened = scry ? TriggerEvent.YouScry : TriggerEvent.YouSurveil;
        player.ScriedOrSurveilledThisTurn = true;
        if (!scry) player.SurveilledThisTurn++;
        foreach (var card in State.PermanentsControlledBy(who).ToList()) Queue(card.Id, happened, who, new TriggerInfo(Player: who, Amount: top.Count));
        foreach (var card in State.PermanentsControlledBy(who).ToList()) Queue(card.Id, TriggerEvent.YouScryOrSurveil, who, new TriggerInfo(Player: who, Amount: top.Count));
        foreach (var card in player.Graveyard.Select(State.GetCard).ToList())
            foreach (var ability in card.Definition.Abilities.OfType<TriggeredAbility>().Where(a => a.FromGraveyard && a.Trigger == happened))
                AddPending(card.Id, ability, who, new TriggerInfo(Player: who, Amount: top.Count));
    }

    /// <summary>The looking and moving part of a scry or surveil, for the cards actually on top.</summary>
    private async Task LookAtTopCardsAsync(PlayerId who, List<CardId> top, int count, bool scry, CardChoicePurpose purpose, Card source)
    {
        var player = State.GetPlayer(who);
        Look(who, top);
        var prompt = scry
            ? $"Scry {count}: click the cards to put on the bottom of your library, any number; the rest stay on top"
            : $"Surveil {count}: click the cards to put into your graveyard, any number; the rest stay on top";
        var options = top.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList();
        var chosen = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(prompt, source.Id, options, 0, top.Count, purpose));
        Require(chosen.Distinct().Count() == chosen.Count && chosen.All(top.Contains), "Choose among the cards looked at.");

        var kept = top.Where(id => !chosen.Contains(id)).ToList();
        foreach (var id in top) player.Library.Remove(id);
        // The player orders the cards left on top, and (scry) those put on the bottom (rule 701.22a).
        foreach (var id in (await OrderAsync(who, kept, "Choose the card to put on top next", source)).Reverse()) player.Library.Insert(0, id);
        if (scry)
            foreach (var id in await OrderAsync(who, chosen.ToList(), "Choose the next card for the bottom (first goes deepest)", source)) player.Library.Add(id);
        else
            foreach (var id in chosen)
            {
                player.Library.Insert(0, id); // briefly back on top so it moves from the library
                await MoveCardAsync(id, Zone.Graveyard);
                if (State.GetCard(id) is { Zone: Zone.Graveyard } surveilled)
                    State.SurveilledIntoGraveyard.Add((id, surveilled.Version, State.TurnNumber));
            }
        // The cards go back face down: only the player who looked follows them, unless a single one stays in the library.
        PlacedInUnseenOrder(top, who);
        Emit(new LookedAtTop(who, top.Count, chosen.Count, scry));
    }

    /// <summary>Cards a search puts onto the battlefield together with what it finds (<see cref="SearchLibrary.WithExiled"/>).</summary>
    private List<CardId> _searchWithExiled = new();

    /// <summary>A player searched their own library (rule 701.23): "whenever an opponent searches their library" triggers.</summary>
    /// <summary>
    /// A player searching their library while an opponent controls a permanent that controls opponents' searches: that opponent makes
    /// the searcher's decisions, and each card found is exiled instead, playable by that opponent. Ends with the effect that searched.
    /// </summary>
    private (PlayerId Searcher, PlayerId Agent)? _searchControl;

    private void SearchedOwnLibrary(PlayerId searcher)
    {
        if (_searchControl is null && State.ApnapOrder().Where(p => State.OpponentsOf(searcher).Contains(p))
                .SelectMany(p => State.PermanentsControlledBy(p)).FirstOrDefault(c => c.HasTextAbilities && c.Definition.ControlsOpponentsSearches) is { } agentCard)
        {
            _searchControl = (searcher, agentCard.Controller);
            Emit(new ChoiceMade(agentCard.Id, $"{State.GetPlayer(agentCard.Controller).Name} controls {State.GetPlayer(searcher).Name} while searching"));
        }
        State.GetPlayer(searcher).SearchedLibraryTurn = State.TurnNumber;
        foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller != searcher && State.OpponentsOf(o.Card.Controller).Contains(searcher)))
            foreach (var ability in abilities.Where(a => a.Trigger == TriggerEvent.OpponentSearchesLibrary))
                AddPending(observer.Id, ability, observer.Controller, new TriggerInfo(Player: searcher));
    }

    /// <summary>
    /// "Players can't search libraries" (and "… unless they paid to ignore it this turn"): a search instruction does nothing for that player,
    /// though a "then shuffle" still happens; "you may search … if you do, shuffle" can't be chosen.
    /// </summary>
    private bool CantSearch(PlayerId searcher, PlayerId? owner = null) =>
        State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.PlayersCantSearchLibraries
            && !State.SearchBanIgnored.Contains((searcher, c.Id, c.Version, State.TurnNumber)))
        // "Spells and abilities your opponents control can't cause their controller to search their library."
        || (_resolvingController == searcher && (owner ?? searcher) == searcher
            && State.Battlefield.Select(State.GetCard).Any(c => c.HasTextAbilities && c.Definition.OpponentsCantMakeThemSearch
                && State.OpponentsOf(c.Controller).Contains(searcher)));

    /// <summary>
    /// "Spells and abilities your opponents control can't cause you to discard cards or sacrifice permanents": whether the spell or
    /// ability being carried out (or <paramref name="causedBy"/>) is an opponent's and <paramref name="who"/> controls such a permanent.
    /// </summary>
    private bool ShieldedFromOpponentsDiscardOrSacrifice(PlayerId who, PlayerId? causedBy = null) =>
        (causedBy ?? _resolvingController) is { } cause && State.OpponentsOf(who).Contains(cause)
        && State.PermanentsControlledBy(who).Any(c => c.HasTextAbilities && c.Definition.OpponentsCantMakeYouDiscardOrSacrifice);

    /// <summary>
    /// The start of a search of <paramref name="owner"/>'s library by <paramref name="searcher"/>: false (nothing looked at) when they can't search.
    /// Otherwise the searcher looks through it (rule 701.23a) and, in their own library, may cast cards that can be cast while they search it.
    /// </summary>
    private async Task<bool> BeginSearchAsync(PlayerId searcher, Player owner, CardId source)
    {
        if (CantSearch(searcher, owner.Id))
        {
            Emit(new ChoiceMade(source, $"{State.GetPlayer(searcher).Name} can't search libraries") { Sentence = true });
            return false;
        }
        LimitSearch(searcher, owner);
        Look(searcher, SearchedCards(owner));
        if (owner.Id == searcher)
        {
            SearchedOwnLibrary(searcher);
            await CastWhileSearchingAsync(searcher);
        }
        return true;
    }

    /// <summary>"While you're searching your library, you may cast this card from your library" (its costs paid, any time during the search).</summary>
    private async Task CastWhileSearchingAsync(PlayerId searcher)
    {
        var player = State.GetPlayer(searcher);
        foreach (var id in SearchedCards(player).Where(id => State.GetCard(id).Definition.CastWhileSearchingLibrary).ToList())
        {
            var card = State.GetCard(id);
            if (card.Zone != Zone.Library || !CanBeCastAnyFace(card, searcher)) continue;
            if (!await ControllerOf(searcher).ChooseYesNoAsync(ViewFor(searcher), new YesNoRequest($"Cast {card.Name} from your library while you search it?", id))) continue;
            await CastSpellAsync(player, id);
        }
    }

    private async Task<IReadOnlyList<CardId>> SearchLibraryAsync(PlayerId who, SearchLibrary search, Card source, PlayerId? libraryOwner = null)
    {
        var player = State.GetPlayer(libraryOwner ?? who);
        bool canSearch = await BeginSearchAsync(who, player, source.Id);
        var filter = search.Filter with { Controller = ControllerFilter.Any };
        var options = (canSearch ? SearchedCards(player) : new List<CardId>()).Select(State.GetCard).Where(c => Matches(filter, c, who, source, who))
            .Select(c => ViewBuilder.Card(State, c.Id, who, reveal: true)).ToList();
        if (options.Count > 0)
        {
            var purpose = search.To == Zone.Battlefield ? CardChoicePurpose.ToBattlefield : CardChoicePurpose.ToHand;
            var where = search.To switch
            {
                Zone.Battlefield => "onto the battlefield" + (search.Tapped ? " tapped" : ""),
                Zone.Graveyard => "into your graveyard",
                Zone.Library => "on top of your library",
                Zone.Exile => "into exile",
                _ => "into your hand",
            };
            var request = new CardChoiceRequest($"Search your library: choose {(search.Count >= 100 ? "any number" : $"up to {search.Count}")} to put {where}", source.Id, options, 0,
                Math.Min(search.Count, options.Count), purpose);
            IReadOnlyList<CardId> chosen;
            if (search.Each is { } each)
            {
                // "A Forest card and a Plains card": one at a time, each among the cards matching that part and not picked yet.
                var picked = new List<CardId>();
                foreach (var part in each)
                {
                    var partFilter = part with { Controller = ControllerFilter.Any };
                    var left = options.Where(o => !picked.Contains(o.Id) && Matches(partFilter, State.GetCard(o.Id), who, source, who)).ToList();
                    if (left.Count == 0) continue;
                    var one = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                        $"Search your library: choose {(part.Subtype is { } partName ? $"a {partName}" : "a matching")} card to put {where}", source.Id, left, 0, 1, purpose));
                    Require(one.Count <= 1 && one.All(id => left.Any(o => o.Id == id)), "Choose among the matching cards.");
                    if (one.Count == 1) picked.Add(one[0]);
                }
                chosen = picked;
            }
            else if (search.TotalManaValueAtMost is { } total)
            {
                // "Any number … with total mana value N or less": one at a time, each within what is left of the total.
                var picked = new List<CardId>();
                while (picked.Count < search.Count)
                {
                    int leftOver = total - picked.Sum(id => State.GetCard(id).ManaValue);
                    var left = options.Where(o => !picked.Contains(o.Id) && State.GetCard(o.Id).ManaValue <= leftOver).ToList();
                    if (left.Count == 0) break;
                    var one = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                        $"Search your library: choose a card to put {where} (mana value {leftOver} or less left)", source.Id, left, 0, 1, purpose));
                    Require(one.Count <= 1 && one.All(id => left.Any(o => o.Id == id)), "Choose among the matching cards.");
                    if (one.Count == 0) break;
                    picked.Add(one[0]);
                }
                chosen = picked;
            }
            else if (search.DifferentNames && search.Count > 1)
            {
                // "With different names": one at a time, each among the names not chosen yet.
                var picked = new List<CardId>();
                for (int i = 0; i < search.Count; i++)
                {
                    var left = options.Where(o => picked.All(p => State.GetCard(p).Name != State.GetCard(o.Id).Name)).ToList();
                    if (left.Count == 0) break;
                    var one = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                        $"Search your library: choose a card with a different name to put {where} ({i + 1} of up to {search.Count})", source.Id, left, 0, 1, purpose));
                    Require(one.Count <= 1 && one.All(id => left.Any(o => o.Id == id)), "Choose among the matching cards.");
                    if (one.Count == 0) break;
                    picked.Add(one[0]);
                }
                chosen = picked;
            }
            else
            {
                chosen = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), request);
                Require(chosen.Count <= search.Count && chosen.Distinct().Count() == chosen.Count && chosen.All(id => options.Any(o => o.Id == id)),
                    "Choose among the matching cards.");
            }
            if (search.ShareLandType && chosen.Count > 1)
            {
                var landTypes = new[] { "Plains", "Island", "Swamp", "Mountain", "Forest", "Desert", "Gate", "Lair", "Locus", "Mine", "Power-Plant", "Tower", "Urza's", "Cave", "Sphere", "Town" };
                // Cards that don't share a land type with the first one chosen aren't found.
                var first = State.GetCard(chosen[0]).Definition.Subtypes;
                var shared = landTypes.Where(first.Contains).ToList();
                chosen = chosen.Where((id, i) => i == 0 || shared.Any(t => State.GetCard(id).Definition.Subtypes.Contains(t))).Take(shared.Count == 0 ? 1 : chosen.Count).ToList();
                if (shared.Count > 0 && chosen.Count > 1)
                {
                    var common = shared.Where(t => chosen.All(id => State.GetCard(id).Definition.Subtypes.Contains(t))).ToList();
                    if (common.Count == 0) chosen = chosen.Take(1).ToList();
                }
            }
            if (search.Reveal && chosen.Count > 0) Emit(new CardsRevealed(who, chosen.ToList()));
            // "Put one onto the battlefield tapped and the other into your hand."
            CardId? toBattlefield = null;
            if (search.OneToBattlefieldRestToHand && chosen.Count > 0)
            {
                toBattlefield = chosen[0];
                if (chosen.Count > 1)
                {
                    var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest("Choose the card to put onto the battlefield tapped", source.Id,
                        chosen.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), 1, 1, CardChoicePurpose.ToBattlefield));
                    Require(pick.Count == 1 && chosen.Contains(pick[0]), "Choose one of the cards found.");
                    toBattlefield = pick[0];
                }
            }
            if (search.MayBattlefieldIf is { } mayIf && chosen.Count > 0 && Holds(mayIf, who, source)
                && await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest(search.MayBattlefieldUntapped ? $"Put {State.GetCard(chosen[0]).Name} onto the battlefield (instead of into your hand)?" : $"Put {State.GetCard(chosen[0]).Name} onto the battlefield tapped (instead of into your hand)?", chosen[0])))
                toBattlefield = chosen[0];
            bool untappedInstead = search.MayBattlefieldUntapped && toBattlefield is not null;
            if (search.BattlefieldInsteadIf is { } insteadIf && chosen.Count > 0 && Holds(insteadIf, who, source)
                && (search.BattlefieldInsteadIfFound is not { } insteadFilter || Matches(insteadFilter with { Controller = ControllerFilter.Any }, State.GetCard(chosen[0]), who, source, who)))
            {
                toBattlefield = chosen[0];
                untappedInstead = !search.Tapped;
            }
            var toGraveyard = new HashSet<CardId>();
            if (search.OneToHandRestToGraveyard && chosen.Count > 1)
            {
                var kept = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest("Choose the card to put into your hand", source.Id,
                    chosen.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList(), 1, 1, CardChoicePurpose.ToHand));
                Require(kept.Count == 1 && chosen.Contains(kept[0]), "Choose one of the cards found.");
                toGraveyard.UnionWith(chosen.Where(id => id != kept[0]));
            }
            if (search.OpponentChoosesToGraveyard > 0 && chosen.Count > 0)
            {
                int n = Math.Min(search.OpponentChoosesToGraveyard, chosen.Count);
                var chooser = await ChooseOpponentAsync(who, source, $"{source.Name}: choose the opponent who picks the cards") ?? who;
                var picked = await ControllerOf(chooser).ChooseCardsAsync(ViewFor(chooser), new CardChoiceRequest(
                    $"{source.Name}: choose {n} cards {State.GetPlayer(who).Name} puts into their graveyard", source.Id,
                    chosen.Select(id => ViewBuilder.Card(State, id, chooser, reveal: true)).ToList(), n, n, CardChoicePurpose.Discard));
                Require(picked.Count == n && picked.Distinct().Count() == n && picked.All(chosen.Contains), "Choose among the revealed cards.");
                Emit(new ChoiceMade(picked[0], $"chosen by {State.GetPlayer(chooser).Name}"));
                toGraveyard.UnionWith(picked);
            }
            var onTop = new List<CardId>();
            BeginEnteringTogether();
            if (search.WithExiled)
                foreach (var exiledId in _searchWithExiled.Where(id => State.GetCard(id).Zone == Zone.Exile).ToList())
                    await MoveCardAsync(exiledId, Zone.Battlefield, controller: who);
            foreach (var id in chosen)
            {
                if (search.To == Zone.Library) { onTop.Add(id); continue; }
                var to = toGraveyard.Contains(id) ? Zone.Graveyard : toBattlefield is null ? search.To : id == toBattlefield ? Zone.Battlefield : Zone.Hand;
                // "Put it into your hand or graveyard."
                // "Onto the battlefield attached to [it]": an Aura that can't enchant it stays in the library (rule 303.4g).
                CardId? searchHost = null;
                if (search.AttachToCard is { } attachHost && to == Zone.Battlefield)
                {
                    var found = State.GetCard(id);
                    if (found.Definition.EnchantTarget is not { } enchant || !AuraHosts(found, found.Definition, enchant, who).Contains(attachHost)) continue;
                    searchHost = attachHost;
                }
                if (search.AttachToPlayer is { } cursedPlayer && to == Zone.Battlefield)
                {
                    var found = State.GetCard(id);
                    if (!PlayersAuraMayEnchant(found, found.Definition, who).Contains(cursedPlayer)) continue; // it stays in the library
                    _enteringAttachedPlayer = (id, cursedPlayer);
                }
                if (search.HandOrGraveyard)
                    to = await ControllerOf(who).ChooseOptionAsync(ViewFor(who), new OptionRequest($"{source.Name}: put {State.GetCard(id).Name} into your hand or graveyard?",
                        id, new[] { "Hand", "Graveyard" }, OptionKind.Other)) == 1 ? Zone.Graveyard : Zone.Hand;
                await MoveCardAsync(id, to, controller: to == Zone.Battlefield && search.UnderPlayer is { } under ? under : who, attachTo: searchHost, tapped: search.Tapped || (toBattlefield is not null && !untappedInstead),
                    withCounters: search.EntersWithCounter is { } enterKind && to == Zone.Battlefield ? new[] { (enterKind, search.EntersWithCounterCount) } : null,
                    faceDown: search.FaceDown && to == Zone.Exile);
                if (search.AttachToPlayer is not null) _enteringAttachedPlayer = null;
                if (search.FaceDown && to == Zone.Exile) Look(who, new[] { id });
            }
            EndEnteringTogether();
            if (!search.NoShuffle) Shuffle(player);
            // "Put those cards on top in any order": the searcher orders them (the first one picked ends up on top).
            foreach (var id in (await OrderAsync(who, onTop, "Choose the card to put on top next", source)).Reverse()) { player.Library.Remove(id); player.Library.Insert(0, id); }
            // The cards found are put on top after the shuffle: the searcher knows them (everyone, when they were revealed).
            Look(who, onTop);
            if (search.Reveal) RevealToAll(onTop);
            PlacedInUnseenOrder(onTop, who);
            return chosen;
        }
        if (search.WithExiled)
        {
            BeginEnteringTogether();
            foreach (var exiledId in _searchWithExiled.Where(id => State.GetCard(id).Zone == Zone.Exile).ToList())
                await MoveCardAsync(exiledId, Zone.Battlefield, controller: who);
            EndEnteringTogether();
        }
        if (!search.NoShuffle) Shuffle(player);
        return Array.Empty<CardId>();
    }

    private async Task<IReadOnlyList<CardId>> SacrificeAsync(PlayerId who, int count, ObjectFilter filter, Card source)
    {
        var chosen = await ChooseSacrificesAsync(who, count, filter, source);
        BeginSimultaneous();
        foreach (var id in chosen) await SacrificePermanentAsync(id);
        EndSimultaneous();
        return chosen;
    }

    /// <summary>The permanents a player chooses to sacrifice (all of them when there's no real choice).</summary>
    private async Task<IReadOnlyList<CardId>> ChooseSacrificesAsync(PlayerId who, int count, ObjectFilter filter, Card source)
    {
        var any = filter with { Controller = ControllerFilter.Any };
        var candidates = State.PermanentsControlledBy(who).Where(c => Matches(any, c, who, source, who) && CanBeSacrificedBy(c, who)).ToList();
        count = Math.Min(count, candidates.Count);
        if (count <= 0) return Array.Empty<CardId>();
        IReadOnlyList<CardId> chosen;
        if (count == candidates.Count) chosen = candidates.Select(c => c.Id).ToList();
        else
        {
            var options = candidates.Select(c => ViewBuilder.Card(State, c.Id, who)).ToList();
            chosen = await ControllerOf(who).ChooseCardsAsync(ViewFor(who),
                new CardChoiceRequest($"Sacrifice {count}", source.Id, options, count, count, CardChoicePurpose.Sacrifice));
            Require(chosen.Count == count && chosen.Distinct().Count() == count && chosen.All(id => candidates.Any(c => c.Id == id)),
                $"Sacrifice exactly {count} of the listed permanents.");
        }
        return chosen;
    }

    /// <summary>
    /// "Sacrifices a creature and a planeswalker of their choice": one of each kind, two objects if able, so a permanent of both kinds is
    /// only the one or the other, and can't be picked so that nothing is left for the other kind when it could be.
    /// </summary>
    private async Task<IReadOnlyList<CardId>> ChooseSacrificePairAsync(PlayerId who, ObjectFilter first, ObjectFilter second, Card source)
    {
        List<CardId> Candidates(ObjectFilter f) => State.PermanentsControlledBy(who)
            .Where(c => Matches(f with { Controller = ControllerFilter.Any }, c, who, source, who) && CanBeSacrificedBy(c, who)).Select(c => c.Id).ToList();
        async Task<CardId> Pick(List<CardId> from)
        {
            if (from.Count == 1) return from[0];
            var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who),
                new CardChoiceRequest($"Sacrifice {1}", source.Id, from.Select(id => ViewBuilder.Card(State, id, who)).ToList(), 1, 1, CardChoicePurpose.Sacrifice));
            Require(pick.Count == 1 && from.Contains(pick[0]), $"Sacrifice exactly {1} of the listed permanents.");
            return pick[0];
        }
        var firsts = Candidates(first);
        var seconds = Candidates(second);
        if (firsts.Count == 0 && seconds.Count == 0) return Array.Empty<CardId>();
        if (firsts.Count == 0) return new[] { await Pick(seconds) };
        if (seconds.Count == 0) return new[] { await Pick(firsts) };
        var leavingOne = firsts.Where(id => seconds.Any(other => other != id)).ToList();
        if (leavingOne.Count == 0) return new[] { await Pick(firsts) }; // a single permanent of both kinds
        var one = await Pick(leavingOne);
        return new[] { one, await Pick(seconds.Where(id => id != one).ToList()) };
    }

    /// <summary>Whether a player can sacrifice the permanent ("this artifact can't be sacrificed", "you can't sacrifice those creatures this turn").</summary>
    private bool CanBeSacrificedBy(Card card, PlayerId player) =>
        !(card.Definition.CantBeSacrificed && card.HasTextAbilities) && !card.StaticCantBeSacrificed
        && !(card.Controller == player && (ShieldedFromOpponentsDiscardOrSacrifice(player) || ShieldedFromOpponentsSacrifice(player)))
        && !State.CantSacrificeThisTurn.Any(r => r.Card == card.Id && r.Version == card.Version && r.Player == player && r.Turn == State.TurnNumber);

    /// <summary>A cost being paid as an effect resolves (ward, "unless they pay", "you may pay"), not to cast a spell or activate an ability.</summary>
    private bool _effectCost;

    /// <summary>Whether the permanent can be sacrificed to pay the cost being worked out now.</summary>
    private bool CanBeSacrificedForCost(Card card, PlayerId player) => CanBeSacrificedBy(card, player) && (_effectCost || !State.CostsCantSacrifice(card));

    /// <summary><see cref="CanPayExtra"/> for a cost paid as an effect resolves.</summary>
    private bool CanPayEffectCost(PlayerId player, ExtraCost? extra, CardId source)
    {
        bool before = _effectCost;
        _effectCost = true;
        try { return CanPayExtra(player, extra, source); }
        finally { _effectCost = before; }
    }

    /// <summary><see cref="PayExtraAsync"/> for a cost paid as an effect resolves.</summary>
    private async Task<IReadOnlyList<CardId>> PayEffectCostAsync(PlayerId player, ExtraCost? extra, CardId source, PlayerId? causedBy = null)
    {
        bool before = _effectCost;
        _effectCost = true;
        try { return await PayExtraAsync(player, extra, source, causedBy); }
        finally { _effectCost = before; }
    }

    private async Task SacrificePermanentAsync(CardId id)
    {
        if (State.GetCard(id) is { Zone: Zone.Battlefield } doomed && !CanBeSacrificedBy(doomed, doomed.Controller)) return;
        var card = State.GetCard(id);
        bool creature = card.IsCreature;
        await MoveCardAsync(id, Zone.Graveyard);
        Emit(new PermanentSacrificed(id));
        if (creature && card.Zone == Zone.Graveyard) Emit(new CreatureDied(id));
    }

    /// <summary>Replaces "the granter" in a granted ability's effects with the player who granted it.</summary>
    private static AbilityDefinition BindGranter(AbilityDefinition ability, PlayerId granter)
    {
        Subject Bind(Subject s) => s.Kind == SubjectKind.Granter ? new Subject(SubjectKind.FixedPlayer) { Player = granter } : s;
        Effect BindEffect(Effect e) => e switch
        {
            CreateTokens t => t with { Controller = Bind(t.Controller) },
            DrawCards d => d with { Who = Bind(d.Who) },
            GainLife g => g with { Who = Bind(g.Who) },
            LoseLife l => l with { Who = Bind(l.Who) },
            _ => e,
        };
        var bound = ability with { Effects = ability.Effects.Select(BindEffect).ToList() };
        return bound is TriggeredAbility { Condition: TriggeredPlayerIsGranter } about ? about with { Condition = new TriggeredPlayerIsGranter(granter) } : bound;
    }

    /// <summary>What a sacrifice cost asks for: "a legendary artifact or legendary creature", "2 Food", "a token".</summary>
    private static string SacrificeNoun(ObjectFilter s, int count)
    {
        string plural = count > 1 ? "s" : "";
        if (s.Subtype is { } st) return $"{(count > 1 ? count.ToString() : "a")} {st}{plural}";
        if (s.Token == true) return $"{(count > 1 ? count.ToString() : "a")} token{plural}";
        string legendary = (s.Supertype & Supertype.Legendary) != 0 ? "legendary " : "";
        var kinds = new[] { CardType.Artifact, CardType.Enchantment, CardType.Creature, CardType.Land, CardType.Planeswalker, CardType.Battle }.Where(k => (s.Types & k) != 0)
            .Select(k => legendary + k.ToString().ToLowerInvariant() + plural).ToList();
        if (kinds.Count == 0) kinds.Add(legendary + (s.ExcludedTypes == CardType.Land ? "nonland " : "") + "permanent" + plural);
        string first = kinds[0];
        string article = count > 1 ? count.ToString() : "aeiou".Contains(first[0]) ? "an" : "a";
        return $"{article} {string.Join(" or ", kinds)}";
    }

    internal static string DescribeCost(ExtraCost cost) =>
        cost.GetPoison > 0 ? $"Get {cost.GetPoison} poison counter{(cost.GetPoison > 1 ? "s" : "")}"
        : cost.OpponentGainsLife > 0 ? $"Have an opponent gain {cost.OpponentGainsLife} life"
        : cost.Bargain ? "Bargain (sacrifice an artifact, enchantment, or token)"
        : cost.Teamwork ? $"Teamwork {cost.CrewPower} (tap creatures you control with total power {cost.CrewPower} or more)"
        : cost.Discard > 0 ? $"Discard {cost.Discard} card{(cost.Discard > 1 ? "s" : "")}{(cost.DiscardAtRandom ? " at random" : "")}"
        : cost.Sacrifice is { } s ? $"Sacrifice {SacrificeNoun(s, cost.SacrificeCount)}"
        : cost.PayLife > 0 ? $"Pay {cost.PayLife} life"
        : cost.Energy > 0 ? $"Pay {EnergyText(cost.Energy)}"
        : cost.RevealFromHand is not null ? "Reveal a card from your hand"
        : cost.ExileTopmostFromGraveyard ? "Exile the top matching card of your graveyard"
        : cost.ExileFromGraveyard > 0 ? $"Exile {cost.ExileFromGraveyard} cards from your graveyard"
        : cost.ExileCardTypes > 0 ? $"Exile cards from your graveyard with {cost.ExileCardTypes} or more card types among them"
        : cost.ProcessOpponentsExiled ? "Put a card an opponent owns from exile into that player's graveyard"
        : cost.CollectEvidence > 0 ? $"Collect evidence {cost.CollectEvidence} (exile cards with total mana value {cost.CollectEvidence} or more from your graveyard)"
        : cost.ExileYouControl is not null ? "Exile a permanent you control"
        : cost.ExileSpell is not null ? "Exile a spell you control"
        : cost.Craft is { } craft ? $"Craft with {craft.Text}"
        : cost.ExileFromHand is { } fromHand ? $"Exile {(fromHand.Colors is { Count: 1 } colors ? (colors[0] switch { "W" => "a white", "U" => "a blue", "B" => "a black", "R" => "a red", "G" => "a green", _ => "a" }) : "a")} card from your hand"
        : cost.Blight > 0 && cost.BlightUnnamed ? $"Put {CountersText(cost.Blight)} on a creature you control"
        : cost.ReturnToHand is { } r ? $"Return {SacrificeNoun(r, cost.ReturnToHandCount)} you control to its owner's hand"
        : cost.Blight > 0 ? $"Blight {cost.Blight} (put {CountersText(cost.Blight)} on a creature you control)"
        : cost.Waterbend > 0 ? $"Waterbend {{{cost.Waterbend}}} (tap artifacts and creatures you control to help, each paying for {{1}})"
        : cost.Forage ? "Forage (exile three cards from your graveyard or sacrifice a Food)" : "Pay";

    /// <summary>Copies a spell on the stack (rule 707.10); the copy's controller may choose new targets.</summary>
    /// <summary>Copies of permanent spells whose token gains haste and "At the beginning of the end step, sacrifice this token" as it enters.</summary>
    private readonly HashSet<CardId> _copiesGainHasteAndSacrifice = new();

    /// <summary>The color the last "one mana of any color" was added as (for "two mana of different colors").</summary>
    private ManaType? _lastAnyColorMana;
    private readonly HashSet<CardId> _copiesGainHaste = new();

    private async Task CopySpellAsync(SpellOnStack original, PlayerId controller, bool notLegendary = false, IReadOnlyList<ChosenTarget>? fixedTargets = null,
        CardDefinition? definition = null, CopySpell? except = null)
    {
        var card = State.GetCard(original.Card);
        var id = new CardId(State.Cards.Keys.Max(k => k.Value) + 1);
        // A copy copies the choices made when casting (rule 707.10): modes, X and whether it was kicked. An epic copy copies the spell as it
        // resolved (its card has moved on since).
        definition = (definition ?? card.Definition) with { IsToken = true, MutateTarget = null }; // a copy of a mutating spell mutates too
        if (except is { } differs)
            definition = definition with
            {
                Power = differs.SetPower ?? definition.Power, Toughness = differs.SetToughness ?? definition.Toughness,
                PowerFrom = differs.SetPower is null ? definition.PowerFrom : null, ToughnessFrom = differs.SetToughness is null ? definition.ToughnessFrom : null,
                Subtypes = differs.AddSubtypes is { } gained ? definition.Subtypes.Concat(gained).Distinct().ToList() : definition.Subtypes,
            };
        if (notLegendary) definition = definition with { Supertypes = definition.Supertypes & ~Supertype.Legendary }; // "except the copy isn't legendary"
        var copy = new Card(id, definition, controller) { Zone = Zone.Stack, Mutating = card.Mutating, Controller = controller, Kicked = original.Kicked, KickedWith = original.KickedWith, AdditionalCostPaid = card.AdditionalCostPaid, CastForMadness = card.CastForMadness };
        State.Cards.Add(id, copy);
        var ability = original.Ability ?? CastingTargets(card.Definition);
        IReadOnlyList<ChosenTarget> targets = fixedTargets ?? original.Targets;
        if (fixedTargets is null && ability is { Targets.Count: > 0 }
            && await ControllerOf(controller).ChooseYesNoAsync(ViewFor(controller), new YesNoRequest($"Choose new targets for the copy of {card.Name}?", id)))
            targets = await ChooseTargetsAsync(controller, ability, id, card.Name, canCancel: true, exactCount: original.Targets.Count) ?? original.Targets;
        copy.TimesKicked = original.KickCount;
        PushStack(original with { Card = id, Controller = controller, Targets = targets, Flashback = false, GiftTo = null, Dashed = false, GainedRiot = 0, CastFromLibrary = false, Id = 0 });
        Emit(new SpellCopied(id, original.Card, controller));
    }

    /// <summary>An activated or triggered ability on the stack can be countered (not while "spells and abilities can't be countered").</summary>
    private bool AbilityCanBeCountered() => !State.Battlefield.Select(State.GetCard).Any(p => p.HasTextAbilities && p.Definition.AbilitiesCantBeCountered);

    private bool CanBeCountered(Card spell) =>
        !spell.Definition.CantBeCountered && !spell.Uncounterable
        && !(spell.Definition.CantBeCounteredIf is { } uncounterableIf && Holds(uncounterableIf, spell.Controller, spell)) // spell mastery: "this spell can't be countered"
        && !(spell.Definition.CantBeCounteredIfXAtLeast is { } xLimit && State.Stack.OfType<SpellOnStack>().FirstOrDefault(s => s.Card == spell.Id)?.X >= xLimit) // "if X is 5 or more, this spell can't be countered"
        && !((spell.Is(CardType.Instant) || spell.Is(CardType.Sorcery)) && Has(spell.Controller, Replacements.YourInstantsAndSorceriesCantBeCountered))
        && !State.PermanentsControlledBy(spell.Controller).Any(p => p.HasTextAbilities && (p.Definition.YourSpellsCantBeCountered || (spell.IsCreature && p.Definition.YourCreatureSpellsCantBeCountered) || (spell.Is(CardType.Enchantment) && p.Definition.YourEnchantmentSpellsCantBeCountered)))
        && !State.PermanentsControlledBy(spell.Controller).Any(p => p.HasTextAbilities && p.Definition.YourSpellsCantBeCounteredFilter is { } uncounterable
             && Matches(uncounterable with { Controller = ControllerFilter.Any }, spell, spell.Controller, p, p.Controller)) // "Green spells you control can't be countered."
        && !State.Battlefield.Select(State.GetCard).Any(p => p.HasTextAbilities && p.Definition.SpellsCantBeCountered) // "Spells can't be countered."
        // "Spells you control can't be countered by blue or black spells this turn": while such a spell is resolving.
        && !(_resolvingSpell is { } countering && State.WardedFromSpells.Any(w => w.Turn == State.TurnNumber && w.Player == spell.Controller
             && Matches(w.Spells with { Controller = ControllerFilter.Any }, State.GetCard(countering.Card), countering.Controller, null, w.Player)))
        && State.GetPlayer(spell.Controller).SpellsCantBeCounteredTurn != State.TurnNumber; // "Spells you control can't be countered this turn."

    private async Task LookAtTopTakeAsync(PlayerId who, LookAtTopTake look, Card source, EffectResults? results = null, Func<Task<ObjectFilter?>>? beforeTake = null,
        PlayerId? libraryOf = null)
    {
        // "Look at the top two cards of that library": another player's library (libraryOf); who looks and chooses.
        var player = State.GetPlayer(libraryOf ?? who);
        var top = player.Library.Take(look.Count).ToList();
        if (top.Count == 0) return;
        Look(who, top);
        if (beforeTake is not null)
        {
            // "Then you may sacrifice a creature. If you do, you may put …": the cards stay looked at; the filter is known only now.
            var after = await beforeTake();
            look = after is null ? look with { Take = 0 } : look with { Filter = after };
        }
        if (look.RevealAll) Emit(new CardsRevealed(who, top));
        var options = top.Select(id => ViewBuilder.Card(State, id, who, reveal: true)).ToList();
        var eligible = top.Where(id => look.Filter is null || Matches(look.Filter with { Controller = ControllerFilter.Any }, State.GetCard(id), who, source, who)).ToList();
        IReadOnlyList<CardId> chosen = Array.Empty<CardId>();
        // A look that takes nothing ("look at the top four, then put them back in any order") only orders them.
        if (eligible.Count > 0 && look.MaxTotalManaValue > 0)
        {
            // "With total mana value N or less": one at a time, among the cards that still fit.
            var picked = new List<CardId>();
            while (look.MaxTotalCards == 0 || picked.Count < look.MaxTotalCards)
            {
                int left = look.MaxTotalManaValue - picked.Sum(id => State.GetCard(id).ManaValue);
                var fits = eligible.Where(id => !picked.Contains(id) && State.GetCard(id).ManaValue <= left).ToList();
                if (fits.Count == 0) break;
                var one = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(
                    $"Look at the top {top.Count}: choose another card (total mana value {look.MaxTotalManaValue} or less, {left} left), or none", source.Id,
                    options.Where(o => fits.Contains(o.Id)).ToList(), 0, 1, look.TakeTo == Zone.Battlefield ? CardChoicePurpose.ToBattlefield : CardChoicePurpose.ToHand));
                if (one.Count == 0) break;
                Require(one.Count == 1 && fits.Contains(one[0]), "Choose one of the cards that fit.");
                picked.Add(one[0]);
            }
            chosen = picked;
        }
        else if (look.EachOf is { } eachOf)
        {
            // "A creature card and/or a land card": up to one for each kind, different cards.
            var picked = new List<CardId>();
            foreach (var kind in eachOf)
            {
                var fits = top.Where(id => !picked.Contains(id) && Matches(kind with { Controller = ControllerFilter.Any }, State.GetCard(id), who, source, who)).ToList();
                if (fits.Count == 0) continue;
                var one = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Look at the top {top.Count}: choose up to one", source.Id,
                    options.Where(o => fits.Contains(o.Id)).ToList(), 0, 1, look.TakeTo == Zone.Battlefield ? CardChoicePurpose.ToBattlefield : CardChoicePurpose.ToHand));
                Require(one.Count <= 1 && one.All(fits.Contains), "Choose one of the matching cards.");
                picked.AddRange(one);
            }
            chosen = picked;
        }
        else if (look.RevealAll && look.Required && eligible.Count > 0 && eligible.Count <= look.Take)
            chosen = eligible.ToList(); // "put all creature cards revealed this way into your hand": nothing to choose
        else if (eligible.Count > 0 && look.Take > 0)
        {
            var purpose = look.TakeTo == Zone.Battlefield ? CardChoicePurpose.ToBattlefield : CardChoicePurpose.ToHand; // exiled cards are chosen the same way as cards taken into hand
            var request = new CardChoiceRequest($"Look at the top {top.Count}: choose {(look.Required ? "" : "up to ")}{Math.Min(look.Take, eligible.Count)}", source.Id,
                options.Where(o => eligible.Contains(o.Id)).ToList(), look.Required ? Math.Min(look.Take, eligible.Count) : 0, Math.Min(look.Take, eligible.Count), purpose);
            chosen = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), request);
            Require(chosen.Count <= look.Take && chosen.Distinct().Count() == chosen.Count && chosen.All(eligible.Contains), "Choose among the matching cards.");
        }
        if (look.Reveal && !look.RevealAll && chosen.Count > 0) Emit(new CardsRevealed(who, chosen.ToList()));
        // "If you don't, put a card from among them into your hand."
        CardId? elseToHand = null;
        if (look.ElseOneToHand && chosen.Count == 0)
        {
            var one = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest($"Look at the top {top.Count}: choose a card to put into your hand", source.Id,
                options, 1, 1, CardChoicePurpose.ToHand));
            Require(one.Count == 1 && top.Contains(one[0]), "Choose one of the cards.");
            elseToHand = one[0];
        }
        BeginEnteringTogether();
        foreach (var id in chosen)
        {
            if (look.TakeTo == Zone.Library) continue; // stays on top
            // "You may put it onto the battlefield if it's your turn. If you don't, put it into your hand."
            if (look.BattlefieldIfYourTurnElseHand || look.BattlefieldIfElseHand is not null)
            {
                bool onto = (!look.BattlefieldIfYourTurnElseHand || State.ActivePlayer == who)
                            && (look.BattlefieldIfElseHand is not { } ontoIf || Matches(ontoIf with { Controller = ControllerFilter.Any }, State.GetCard(id), who, source, who))
                            && await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"Put {State.GetCard(id).Name} onto the battlefield?", source.Id));
                await MoveCardAsync(id, onto ? Zone.Battlefield : Zone.Hand, controller: who);
                results?.Found.Add(id);
                continue;
            }
            if (look.Cloak)
            {
                if (await CloakAsync(who, id) is { } cloaked) results?.Found.Add(cloaked);
                continue;
            }
            if (look.LandsToBattlefieldTapped && State.GetCard(id).Is(CardType.Land))
            {
                await MoveCardAsync(id, Zone.Battlefield, controller: who, tapped: true);
                continue;
            }
            bool enterTransformed = look.MayTransform && look.TakeTo == Zone.Battlefield && State.GetCard(id) is { PrintedDefinition: { BackFace: not null, IsModalDoubleFaced: false } } twoFaced
                && await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"Transform {twoFaced.Name} as it enters?", source.Id));
            await MoveCardAsync(id, look.TakeTo, controller: who, tapped: look.Tapped || look.Attacking, transformed: enterTransformed, faceDown: look.FaceDown && look.TakeTo == Zone.Exile,
                withCounters: look.EnterCountersIf is { } extraCounters && look.TakeTo == Zone.Battlefield && Matches(extraCounters.If with { Controller = ControllerFilter.Any }, State.GetCard(id), who, source, who)
                    ? new List<(CounterKind, int)> { (extraCounters.Kind, extraCounters.Count) } : null);
            if (look.TakeTo == Zone.Exile && State.GetCard(id) is { Zone: Zone.Exile } exiledNow)
            {
                if (look.FaceDown) Look(who, new[] { id });
                // Not a permanent: the counter is simply put on the card (no counter replacements).
                if (look.ExileCounter is { } exileKind) exiledNow.Counters[exileKind] = exiledNow.CounterCount(exileKind) + 1;
            }
            // "Tapped and attacking": its controller chooses which player it attacks (rule 508.4).
            if (look.Attacking && look.TakeTo == Zone.Battlefield && State.GetCard(id) is { Zone: Zone.Battlefield, IsCreature: true } entered && State.Combat is { } lookCombat)
                lookCombat.Attacks.Add(await AttackFor(entered, new EffectContext(who, source, Array.Empty<ChosenTarget>(), Array.Empty<bool>())));
            if (State.GetCard(id).Zone == look.TakeTo) results?.Found.Add(id);
            if (look.PlayableThisTurn && look.TakeTo == Zone.Exile && State.GetCard(id).Zone == Zone.Exile)
                State.PlayableFromExile.Add(new PlayableFromExile(id, State.GetCard(id).Version, who, State.TurnNumber));
        }
        EndEnteringTogether();
        if (elseToHand is { } toHand)
        {
            await MoveCardAsync(toHand, Zone.Hand);
            if (State.GetCard(toHand).Zone == Zone.Hand) results?.Found.Add(toHand);
        }
        if (look.RestShuffled)
        {
            Shuffle(player);
            Emit(new LookedAtTop(who, top.Count, chosen.Count, Scry: false));
            return;
        }
        // "Put up to two of them back on top of your library in any order": the player orders the cards kept on top.
        if (look.TakeTo == Zone.Library && chosen.Count > 1)
        {
            foreach (var id in chosen) player.Library.Remove(id);
            var ordered = await OrderAsync(who, chosen.ToList(), "Choose the card to put on top next", source);
            player.Library.InsertRange(0, ordered);
            PlacedInUnseenOrder(ordered, who);
        }
        var rest = top.Where(id => !chosen.Contains(id) && id != elseToHand).ToList();
        if (look.RestExiled)
        {
            BeginSimultaneous();
            foreach (var id in rest) await MoveCardAsync(id, Zone.Exile);
            EndSimultaneous();
            results?.Exiled.AddRange(rest);
            Emit(new LookedAtTop(who, top.Count, top.Count, Scry: false));
            return;
        }
        if (look.RestToHand)
        {
            foreach (var id in rest) await MoveCardAsync(id, Zone.Hand);
            Emit(new LookedAtTop(who, top.Count, top.Count, Scry: false));
            return;
        }
        if (look.RestMayBottom)
        {
            int bottomed = 0;
            foreach (var id in rest)
                if (await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"Put {State.GetCard(id).Name} on the bottom of your library?", source.Id)))
                {
                    player.Library.Remove(id);
                    player.Library.Add(id);
                    bottomed++;
                }
            Emit(new LookedAtTop(who, top.Count, bottomed, Scry: false));
            return;
        }
        if (look.RestOnTop)
        {
            if (look.RestOrder == RestOrder.Chosen && rest.Count > 1)
            {
                // "Put the rest back on top of your library in any order."
                foreach (var id in rest) player.Library.Remove(id);
                var ordered = await OrderAsync(who, rest, "Choose the card to put on top next", source);
                player.Library.InsertRange(0, ordered);
                PlacedInUnseenOrder(ordered, who);
            }
            Emit(new LookedAtTop(who, top.Count, 0, Scry: false)); // otherwise the rest stays where it was
            return;
        }
        if (look.RestToGraveyard) { }
        else if (look.RestOrder == RestOrder.Chosen) rest = (await OrderAsync(who, rest, "Choose the next card for the bottom (first goes deepest)", source)).ToList(); // "in any order"
        else Rng.Shuffle(rest); // "on the bottom of your library in a random order"
        foreach (var id in rest)
        {
            if (look.RestToGraveyard)
            {
                await MoveCardAsync(id, Zone.Graveyard);
                if (State.GetCard(id).Zone == Zone.Graveyard) results?.PutIntoGraveyard.Add(id);
            }
            else
            {
                player.Library.Remove(id);
                player.Library.Add(id);
            }
        }
        if (!look.RestToGraveyard) PlacedInUnseenOrder(rest, look.RestOrder == RestOrder.Chosen ? who : null);
        Emit(new LookedAtTop(who, top.Count, top.Count - chosen.Count, Scry: !look.RestToGraveyard));
        // "You may cast the exiled card without paying its mana cost."
        if (look.CastTakenFree)
            foreach (var id in chosen.Where(c => State.GetCard(c).Zone == Zone.Exile).ToList())
                if (HasLegalTargets(CastingTargets(State.GetCard(id).Definition), who, id)
                    && await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"Cast {State.GetCard(id).Name} without paying its mana cost?", id)))
                    await CastNowWithoutPayingAsync(player, id);
    }

    /// <summary>
    /// Removes a spell from the stack to its owner's graveyard (exile if it was cast with flashback). <paramref name="by"/> controls the
    /// spell or ability that counters it.
    /// </summary>
    private async Task CounterSpellOnStackAsync(CardId spellCard, PlayerId by, bool toHand = false, bool? toLibraryBottom = null)
    {
        var item = State.Stack.OfType<SpellOnStack>().FirstOrDefault(sp => sp.Card == spellCard);
        var spell = State.GetCard(spellCard);
        // "If a spell or ability you control would counter a spell, instead exile that spell and you may play that card without
        // paying its mana cost" (a replacement effect, rule 614.1a): the spell isn't countered.
        if (item is not null && State.PermanentsControlledBy(by).FirstOrDefault(c => c.HasTextAbilities && c.Definition.CounterBecomesExileAndPlay) is { } exiler)
        {
            State.Stack.RemoveAll(s => s is SpellOnStack sp && sp.Card == spellCard);
            await MoveCardAsync(spellCard, Zone.Exile);
            if (spell.Zone == Zone.Exile && !spell.IsCopy && !spell.Definition.IsToken && CastableFreeNow(spell, by))
            {
                var pick = await ControllerOf(by).ChooseCardsAsync(ViewFor(by), new CardChoiceRequest(
                    $"{exiler.Name}: you may cast {spell.Name} without paying its mana cost", exiler.Id,
                    new[] { ViewBuilder.Card(State, spellCard, by, reveal: true) }, 0, 1, CardChoicePurpose.ToBattlefield));
                if (pick.Count == 1 && pick[0] == spellCard) await CastNowWithoutPayingAsync(State.GetPlayer(by), spellCard);
            }
            return;
        }
        // "If a creature spell you cast this turn was countered by a spell or ability an opponent controlled": a copy wasn't cast (rule 707.10).
        if (item is not null && spell.IsCreature && !spell.IsCopy && !spell.Definition.IsToken && State.OpponentsOf(item.Controller).Contains(by))
            State.GetPlayer(item.Controller).CreatureSpellCounteredByOpponentThisTurn = true;
        State.Stack.RemoveAll(s => s is SpellOnStack sp && sp.Card == spellCard);
        // "Put it into its owner's hand instead of into that player's graveyard"; flashback's exile still applies to that move (rule 702.34a).
        await MoveCardAsync(spellCard, item?.Flashback == true ? Zone.Exile : toHand ? Zone.Hand : toLibraryBottom is not null ? Zone.Library : Zone.Graveyard,
            toBottom: item?.Flashback != true && !toHand && toLibraryBottom == true);
        Emit(new SpellCountered(spellCard, by));
        foreach (var (observer, abilities) in Observers().Where(o => o.Card.Controller == by))
            foreach (var ability in abilities.Where(a => a.Trigger == TriggerEvent.YourSpellOrAbilityCountersSpell))
                AddPending(observer.Id, ability, observer.Controller, new TriggerInfo(spellCard, spell.Version, by));
    }

    /// <summary>A card's colors: from its mana cost, or its definition (tokens).</summary>
    internal static IReadOnlyList<string> ColorsOf(Card card) => card.Colors;

    /// <summary>The player puts cards in order, one pick at a time (first picked comes first).</summary>
    private async Task<IReadOnlyList<CardId>> OrderAsync(PlayerId who, List<CardId> cards, string prompt, Card source, bool asPrinted = false)
    {
        if (cards.Count < 2) return cards;
        var order = new List<CardId>();
        var left = cards.ToList();
        while (left.Count > 1)
        {
            var options = left.Select(id => asPrinted ? ViewBuilder.PrintedCard(State.GetCard(id)) : ViewBuilder.Card(State, id, who, reveal: true)).ToList();
            var pick = await ControllerOf(who).ChooseCardsAsync(ViewFor(who), new CardChoiceRequest(prompt, source.Id, options, 1, 1, CardChoicePurpose.Order));
            var next = pick.Count == 1 && left.Contains(pick[0]) ? pick[0] : left[0];
            order.Add(next);
            left.Remove(next);
        }
        order.Add(left[0]);
        return order;
    }

    /// <summary>"An opponent" (the controller chooses which when there are several).</summary>
    private async Task<PlayerId?> ChooseOpponentAsync(PlayerId controller, Card source, string prompt, IReadOnlyList<PlayerId>? among = null)
    {
        var opponents = (among ?? State.OpponentsOf(controller)).ToList();
        if (opponents.Count <= 1) return opponents.FirstOrDefault();
        int i = await ControllerOf(controller).ChooseOptionAsync(ViewFor(controller),
            new OptionRequest(prompt, source.Id, opponents.Select(o => State.GetPlayer(o).Name).ToList(), OptionKind.Other));
        Require(i >= 0 && i < opponents.Count, "Choose one of the opponents.");
        return opponents[i];
    }

    /// <summary>
    /// Discards a card: it moves from its owner's hand to the graveyard after the replacement effects that modify that (rule 614),
    /// among them a card that says so going onto the battlefield instead when a spell or ability an opponent controls caused the
    /// discard. Those effects replace only where the card goes ("instead of putting it into your graveyard"), not the discard, so
    /// the card is discarded wherever it ends up (as with madness, rule 702.35).
    /// </summary>
    private async Task DiscardCardAsync(PlayerId who, CardId card, PlayerId? causedBy, bool byEffect = false)
    {
        if (ShieldedFromOpponentsDiscardOrSacrifice(who, causedBy)) return;
        var discarded = State.GetCard(card);
        bool byOpponent = causedBy is { } cause && State.OpponentsOf(who).Contains(cause);
        // "If an effect causes you to discard a card, … you may put it on top of your library instead of into your graveyard."
        bool madness = false;
        Mana.ManaCost? madnessCost = null;
        if (byEffect && HasRule(who, Cards.ExtraRules.EffectDiscardsMayGoOnTop)
            && await ControllerOf(who).ChooseYesNoAsync(ViewFor(who), new YesNoRequest($"Put the discarded {discarded.Name} on top of your library instead of into your graveyard?", card)))
        {
            _movePlans[(card, discarded.Version)] = (Zone.Graveyard, new MovePlan(Zone.Library, false, Array.Empty<ZoneReplacement>()));
        }
        else
        {
            var plan = await PlanMoveAsync(discarded, Zone.Graveyard, discardedByOpponent: byOpponent, discarded: true);
            _movePlans[(card, discarded.Version)] = (Zone.Graveyard, plan);
            madness = plan.Applied.Any(r => r.Kind == ZoneReplacementKind.Madness);
            madnessCost = plan.Applied.FirstOrDefault(r => r.Kind == ZoneReplacementKind.Madness).MadnessCost;
        }
        await MoveCardAsync(card, Zone.Graveyard);
        // Madness (rule 702.35a): "When this card is exiled this way, its owner may cast it by paying [cost] rather than paying its mana cost."
        // The cost is the one it had as it was discarded, even if what gave it madness is gone by then.
        if (madness && discarded.Zone == Zone.Exile && madnessCost is not null) State.MadnessCosts.Add((card, discarded.Version, madnessCost));
        if (madness && discarded.Zone == Zone.Exile) AddPending(card, MadnessTrigger, discarded.Owner, new TriggerInfo(card, discarded.Version, discarded.Owner));
        if (discarded.Zone == Zone.Graveyard) discarded.DiscardedTurn = State.TurnNumber;
        Emit(new CardDiscarded(who, card));
        State.GetPlayer(who).CardsDiscardedThisTurn++;
        // "When a spell or ability an opponent controls causes you to discard this card": it triggers wherever the card ended up.
        if (byOpponent)
            foreach (var ability in discarded.Definition.Abilities.OfType<TriggeredAbility>().Where(a => a.Trigger == TriggerEvent.DiscardedByOpponent))
                AddPending(card, ability, who, new TriggerInfo(card, discarded.Version, who));
        foreach (var ability in discarded.Definition.Abilities.OfType<TriggeredAbility>().Where(a => a.Trigger == TriggerEvent.DiscardedThis))
            AddPending(card, ability, who, new TriggerInfo(card, discarded.Version, who));
        foreach (var (observer, abilities) in Observers())
            foreach (var ability in abilities.Where(a => a.Trigger == TriggerEvent.PlayerDiscards
                         && (a.Filter is not { } wanted || Matches(wanted, discarded, who, observer, observer.Controller)))) // "a creature card", "one or more land cards"
                AddPending(observer.Id, ability, observer.Controller, new TriggerInfo(card, discarded.Version, who));
    }

    /// <summary>
    /// "Discards N cards at random" (rule 701.9b): N cards of the hand chosen at random (all of them if fewer), discarded at once.
    /// </summary>
    private async Task<IReadOnlyList<CardId>> DiscardAtRandomAsync(PlayerId who, int count, PlayerId? causedBy)
    {
        var hand = State.GetPlayer(who).Hand.ToList();
        count = Math.Min(count, hand.Count);
        if (count <= 0 || ShieldedFromOpponentsDiscardOrSacrifice(who, causedBy)) return Array.Empty<CardId>();
        Rng.Shuffle(hand);
        var chosen = hand.Take(count).ToList();
        BeginSimultaneous();
        foreach (var card in chosen) await DiscardCardAsync(who, card, causedBy, byEffect: true);
        EndSimultaneous();
        return chosen;
    }

    private async Task<IReadOnlyList<CardId>> DiscardAsync(PlayerId who, int count, PlayerId? causedBy = null)
    {
        var player = State.GetPlayer(who);
        count = Math.Min(count, player.Hand.Count);
        if (count <= 0 || ShieldedFromOpponentsDiscardOrSacrifice(who, causedBy)) return Array.Empty<CardId>();
        var chosen = await ControllerOf(who).ChooseDiscardAsync(ViewFor(who), count);
        Require(chosen.Count == count && chosen.Distinct().Count() == count && chosen.All(player.Hand.Contains),
            $"Must discard exactly {count} distinct cards from hand.");
        // Discarding several cards is one event: "one or more" triggers see it once.
        BeginSimultaneous();
        try { foreach (var card in chosen) await DiscardCardAsync(who, card, causedBy, byEffect: true); }
        finally { EndSimultaneous(); }
        return chosen;
    }

    /// <summary>Activated abilities a permanent has from lands its controller's opponents control.</summary>
    private readonly Dictionary<CardId, List<ActivatedAbility>> _borrowedLandAbilities = new();

    /// <summary>
    /// A mana ability (rule 605.1a): it has no target, isn't a loyalty ability and could add mana as it resolves (it may do other things too:
    /// "{T}: Add one mana of any color. When you next cast a creature spell this turn, …").
    /// </summary>
    public static bool IsManaAbilityOf(ActivatedAbility ability) =>
        ability.Targets.Count == 0 && ability.Cost.Loyalty is null && !ability.Cost.LoyaltyX && ability.Effects.Count > 0 && ability.Effects.Any(AddsManaOnly);

    /// <summary>A mana ability, activated (rule 605.1a) or triggered (605.1b: from an ability that adds mana, without a target, and could add mana).</summary>
    internal static bool IsManaAbilityDefinition(AbilityDefinition ability) =>
        ability is ActivatedAbility activated && IsManaAbilityOf(activated)
        || ability is TriggeredAbility { Trigger: TriggerEvent.YouTapThisForMana or TriggerEvent.PlayerTapsLandForMana, Targets.Count: 0 } triggered && triggered.Effects.Any(AddsManaOnly);

    /// <summary>An effect that only adds mana (or a choice among ways to add mana: "Add {G}{G}, {G}{U}, or {U}{U}").</summary>
    private static bool AddsManaOnly(Effect effect) =>
        effect is AddMana or AddManaOfAnyColor or AddManaInAnyCombination or AddManaOfOneColor or AddManaColorsAmong
        || effect is ChooseOneEffect choose && choose.Choices.All(c => c.Effects.Count > 0 && c.Effects.All(AddsManaOnly));

    /// <summary>"Up to X target …": the requirement repeated X times, all optional and different (X worked out now).</summary>
    private T WithRepeatedTargets<T>(T ability, PlayerId controller, Card source, TriggerInfo? info, int x = 0) where T : AbilityDefinition
    {
        if (!ability.Targets.Any(t => t.RepeatFrom is not null || t.PerPlayer)) return ability;
        var ctx = new EffectContext(controller, source, Array.Empty<ChosenTarget>(), Array.Empty<bool>(), x) { Trigger = info };
        var targets = ability.Targets.SelectMany(t => t.PerPlayer
            // "For each player, choose target … that player controls": one requirement for each player who has a legal choice, in turn order.
            ? State.ApnapOrder().Select(p => t with { PerPlayer = false, OnlyControlledBy = p }).Where(spec => LegalTargets(spec, controller, source.Id).Any(target => !target.IsNone)).ToList()
            : t.RepeatFrom is { } count
                ? Enumerable.Repeat(t with { RepeatFrom = null, Optional = !t.RepeatExactly }, Math.Max(0, Eval(count, ctx)))
                : new[] { t }).ToList();
        return ability with { Targets = targets, TargetRule = ability.TargetRule == TargetRule.None ? TargetRule.AllDifferent : ability.TargetRule };
    }

    /// <summary>The X announced for the ability whose targets are being chosen or checked ("target creature with power X").</summary>
    private int _announcedX = -1;

    /// <summary>The land being played as it moves to the battlefield (it enters "played", rule 305.1).</summary>
    private CardId? _playingLand;

    /// <summary>Puts a land onto the battlefield as the play of a land.</summary>
    private async Task MovePlayedLandAsync(CardId land, PlayerId controller, bool tapped = false, bool transformed = false)
    {
        _playingLand = land;
        try { await MoveCardAsync(land, Zone.Battlefield, controller: controller, tapped: tapped, transformed: transformed); }
        finally { _playingLand = null; }
    }

    /// <summary>The object a pending or resolving trigger is about, while its targets are chosen and checked.</summary>
    private CardId? _triggeredSubject;

    /// <summary>Creature types (subtypes that aren't land, artifact or enchantment types and the like).</summary>
    private static readonly HashSet<string> NonCreatureSubtypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Plains", "Island", "Swamp", "Mountain", "Forest", "Desert", "Gate", "Lair", "Locus", "Mine", "Power-Plant", "Tower", "Urza's", "Cave", "Sphere", "Town",
        "Equipment", "Food", "Treasure", "Clue", "Vehicle", "Blood", "Gold", "Map", "Powerstone", "Junk", "Incubator", "Fortification", "Contraption", "Attraction", "Bobblehead",
        "Aura", "Saga", "Shrine", "Curse", "Background", "Cartouche", "Class", "Case", "Room", "Rune", "Role", "Shard", "Army",
    };

    private static bool IsCreatureType(string subtype) => !NonCreatureSubtypes.Contains(subtype) || subtype == "Army";

    /// <summary>
    /// A creature put onto the battlefield attacking (rule 508.4): its controller chooses an opponent, a planeswalker an opponent controls or a battle one protects
    /// for it to attack, whoever the other attackers attack. It was never declared as an attacker.
    /// </summary>
    private async Task<AttackInfo> AttackFor(Card creature, EffectContext ctx)
    {
        var options = State.OpponentsOf(creature.Controller).Select(p => (Player: p, Planeswalker: (CardId?)null, Label: State.GetPlayer(p).Name))
            .Concat(State.OpponentsOf(creature.Controller).SelectMany(p => State.PermanentsControlledBy(p).Where(c => c.Is(CardType.Planeswalker))
                .Select(w => (Player: p, Planeswalker: (CardId?)w.Id, Label: $"{w.Name} ({State.GetPlayer(p).Name})"))))
            .Concat(State.OpponentsOf(creature.Controller).SelectMany(p => BattlesProtectedBy(p).Select(b => (Player: p, Planeswalker: (CardId?)b.Id, Label: $"{b.Name} ({State.GetPlayer(p).Name})"))))
            .ToList();
        int pick = 0;
        if (options.Count > 1)
        {
            pick = await ControllerOf(creature.Controller).ChooseOptionAsync(ViewFor(creature.Controller),
                new OptionRequest($"Choose what {creature.Name} attacks", creature.Id, options.Select(o => o.Label).ToList(), OptionKind.Other));
            Require(pick >= 0 && pick < options.Count, "Choose one of the listed players or planeswalkers.");
        }
        return new AttackInfo { Attacker = creature.Id, Defender = options[pick].Player, Planeswalker = options[pick].Planeswalker, Battle = IsBattleAttack(options[pick].Player, options[pick].Planeswalker) };
    }

    /// <summary>Whether that object is legendary (as it last existed if it left the battlefield).</summary>
    private bool WasLegendary(CardId id, int version) =>
        State.GetCard(id) is var c && ((c.Version == version && c.Zone == Zone.Battlefield ? c.Supertypes : c.LastKnownInfo?.Supertypes ?? c.Supertypes) & Supertype.Legendary) != 0;

    /// <summary>A permanent's power, or its power as it last existed on the battlefield.</summary>
    private int PowerOrLastKnown(Card card) => card.Zone == Zone.Battlefield || card.LastKnownInfo is null ? card.Power : card.LastKnownInfo.Power;

    /// <summary>
    /// The power of a resolving ability's source: the object that put it on the stack, as it last existed if it has left the
    /// battlefield, even when the card has come back since as a new object (rules 400.7, 608.2h).
    /// </summary>
    private int SourceToughnessOrLastKnown(Card source) =>
        ResolvingVersionOf(source) is { } version && (source.Version != version || source.Zone != Zone.Battlefield) && ResolvingSourceLastKnown(source, version) is { } lki
            ? lki.Toughness
            : source.Zone == Zone.Battlefield || source.LastKnownInfo is null ? source.Toughness : source.LastKnownInfo.Toughness;

    private int SourcePowerOrLastKnown(Card source) =>
        ResolvingVersionOf(source) is { } version && (source.Version != version || source.Zone != Zone.Battlefield) && ResolvingSourceLastKnown(source, version) is { } lki
            ? lki.Power
            : PowerOrLastKnown(source);

    /// <summary>Whether a permanent with the given subtype (an Aura, an Equipment) is attached to <paramref name="obj"/>.</summary>
    /// <summary>Attaches it to the host: a new timestamp (rule 613.7e), and "whenever [it] becomes attached" triggers.</summary>
    /// <summary>"This Equipment can be attached only to a creature with toughness 4 or greater" (rule 301.5c): whether <paramref name="host"/> qualifies.</summary>
    private bool MayBeAttachedTo(Card attachment, Card host) =>
        attachment.Definition.AttachOnlyTo is not { } only || !attachment.HasTextAbilities
        || Matches(only with { Controller = ControllerFilter.Any }, host, host.Controller, attachment, attachment.Controller);

    private void BecomeAttached(Card attachment, CardId host)
    {
        if (attachment.AttachedTo is { } previousHost && previousHost != host) NoteUnattached(attachment);
        attachment.AttachedTo = host;
        attachment.ReconfiguredTo = null; // attached by other means than reconfigure (the reconfigure attach sets it again)
        attachment.Timestamp = 0;
        Emit(new BecameAttached(attachment.Id, host));
    }

    /// <summary>
    /// "As this Equipment becomes attached to a creature, choose an exiled creature card used to craft this Equipment. Equipped creature is a
    /// copy of the last chosen card": the choice as it becomes attached (with none to choose, the last chosen card stays), then the copy.
    /// </summary>
    private async Task ChooseCopiedOnAttachAsync(Card attachment)
    {
        if (!attachment.Definition.CopyChosenExiledWhenAttached || attachment.Zone != Zone.Battlefield
            || attachment.AttachedTo is not { } hostId || State.GetCard(hostId) is not { Zone: Zone.Battlefield } host) return;
        var exiled = CardsExiledWith(attachment).Where(c => c.Is(CardType.Creature)).ToList();
        if (exiled.Count > 0)
        {
            var copied = exiled[0];
            if (exiled.Count > 1)
            {
                var pick = await ControllerOf(attachment.Controller).ChooseCardsAsync(ViewFor(attachment.Controller), new CardChoiceRequest(
                    $"{attachment.Name}: choose the card {host.Name} is a copy of", attachment.Id,
                    exiled.Select(c => ViewBuilder.Card(State, c.Id, attachment.Controller, reveal: true)).ToList(), 1, 1, CardChoicePurpose.Keep));
                Require(pick.Count == 1 && exiled.Any(c => c.Id == pick[0]), "Choose one of the cards.");
                copied = State.GetCard(pick[0]);
            }
            attachment.ChosenCreature = (copied.Id, copied.Version);
            Emit(new ChoiceMade(copied.Id, $"chosen for {attachment.Name}"));
        }
        if (attachment.ChosenCreature is not { } last) return;
        State.AttachedCopies.RemoveAll(a => a.Attachment == attachment.Id);
        State.AttachedCopies.Add((attachment.Id, attachment.Version, host.Id, host.Version, last.Card, NewTimestamp()));
        RecomputeContinuousEffects();
    }

    private bool HasAttached(Card obj, string subtype) =>
        State.Battlefield.Select(State.GetCard).Any(c => c.AttachedTo == obj.Id && c.HasSubtype(subtype));

    /// <summary>
    /// A creature put onto the battlefield attacking: its controller chooses which defending player it attacks (rule 508.4), or it
    /// attacks the player the trigger is about when <paramref name="triggeredPlayer"/>. Nothing happens outside combat.
    /// </summary>
    private async Task PutIntoCombatAttackingAsync(Card card, EffectContext ctx, bool triggeredPlayer)
    {
        if (State.Combat is not { } combat || !card.IsCreature) return;
        combat.Attacks.RemoveAll(a => a.Attacker == card.Id); // it may already attack by a replacement as it entered
        var defending = combat.Attacks.Select(a => a.Defender).Distinct().ToList();
        if (defending.Count == 0) defending = State.OpponentsOf(card.Controller).ToList();
        if (triggeredPlayer && ctx.Trigger?.Player is { } attacked && attacked != card.Controller) defending = new() { attacked };
        var defender = defending.Count == 1 ? defending[0]
            : await ChooseOpponentAsync(card.Controller, ctx.Source, $"Choose the player {card.Name} attacks", defending) ?? defending[0];
        combat.Attacks.Add(new AttackInfo { Attacker = card.Id, Defender = defender });
    }
}
