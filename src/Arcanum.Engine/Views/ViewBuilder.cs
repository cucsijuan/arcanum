// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.State;

namespace Arcanum.Engine.Views;

public static class ViewBuilder
{
    /// <param name="revealAll">Show every hidden card (deck-test / hotseat / spectator-with-cheats).</param>
    /// <param name="commanderTaxPerCast">Commander tax per previous cast (0 outside commander games).</param>
    public static GameView Build(GameState state, PlayerId viewer, bool revealAll = false, int commanderTaxPerCast = 0)
    {
        CardView View(CardId id) => Card(state, id, viewer, revealAll, commanderTaxPerCast);
        // While controlling another player, information visible to that player is visible to the controller too (rule 722.3).
        var controlled = state.PlayerControlledBy(viewer);

        IReadOnlyList<CardView> Views(IEnumerable<CardId> ids) => ids.Select(View).ToList();

        return new GameView
        {
            Viewer = viewer,
            TurnNumber = state.TurnNumber,
            ActivePlayer = state.ActivePlayer,
            PriorityPlayer = state.PriorityPlayer,
            Step = state.Step,
            Players = state.Players.Select(p => new PlayerView
            {
                Id = p.Id,
                Name = p.Name,
                Life = p.Life,
                HasLost = p.HasLost,
                LibraryCount = p.Library.Count,
                LibraryTop = p.Library.Count == 0 ? null
                    : ((p.Id == viewer || p.Id == controlled) && MayLookAtLibraryTop(state, p.Id)) || SeenBy(state, state.GetCard(p.Library[0]), viewer)
                        ? Card(state, p.Library[0], viewer, reveal: true)
                        : null,
                KnownLibrary = p.Library.Select((id, i) => (Id: id, Position: i))
                    .Where(x => SeenBy(state, state.GetCard(x.Id), viewer))
                    .Select(x => new LibraryCardView(x.Position, View(x.Id))).ToList(),
                Hand = Views(p.Hand),
                Graveyard = Views(p.Graveyard),
                Exile = Views(p.Exile),
                Command = Views(p.Command),
                // Cards outside the game (the sideboard): only their owner sees them.
                Outside = p.Id == viewer ? p.Outside.Select(id => Card(state, id, viewer, reveal: true)).ToList() : Array.Empty<CardView>(),
                ManaPoolTotal = p.ManaPool.Total,
                CommanderDamage = new Dictionary<CardId, int>(p.CommanderDamageTaken),
                EnduringStory = p.HasEnduringStory,
                CitysBlessing = p.HasCitysBlessing,
                Dungeon = p.Dungeon is { } dungeon && state.GetCard(dungeon).Definition is { Dungeon: { } plan } dungeonCard
                    ? new DungeonView(dungeonCard.Name, dungeonCard.ImageKey, plan.Rooms.Select(r => new DungeonRoomView(r.Name, r.Ability.Text, r.LeadsTo)).ToList(), p.DungeonRoom) : null,
                CompletedDungeons = p.CompletedDungeons.ToList(),
                RingLevel = p.RingLevel,
                RingBearer = p.RingBearer is { } bearer && state.GetCard(bearer.Card) is { Zone: Zone.Battlefield } b && b.Version == bearer.Version ? bearer.Card : null,
                Protected = p.Protected,
                Poison = p.Poison,
                Experience = p.Experience,
                Energy = p.Energy,
                Speed = p.Speed,
                NoMaximumHandSize = p.NoMaximumHandSize,
                Emblems = state.Emblems.Select(state.GetCard).Where(e => e.Owner == p.Id)
                    .Select(e => new EmblemView(e.Name, e.Definition.OracleText, state.EmblemsUntilEndOfTurn.Contains(e.Id))).ToList(),
                ManaPool = Enum.GetValues<Mana.ManaType>().Where(t => p.ManaPool.AllOf(t) > 0).ToDictionary(t => t, t => p.ManaPool.AllOf(t)),
            }).ToList(),
            Battlefield = Views(state.Battlefield),
            Stack = state.Stack.Select(s => new StackItemView(
                View(s.SourceCard), s.Controller, (s as AbilityOnStack)?.Ability.Text, s.Targets.Select(t => t.Target).ToList(), s.Id)
                { Affects = StackEffects.AffectedPlayers(state, s) }).ToList(),
            Acting = state.Acting is { } acting && state.Cards.ContainsKey(acting.Source)
                ? new StackItemView(View(acting.Source), acting.Controller, acting.AbilityText, acting.Targets.Select(t => t.Target).ToList()) : null,
            Attacks = state.Combat?.Attacks
                .Select(a => new AttackView(a.Attacker, a.Defender, a.Blockers.ToList(), a.IsBlocked, a.Planeswalker)).ToList()
                ?? (IReadOnlyList<AttackView>)Array.Empty<AttackView>(),
            IsGameOver = state.IsGameOver,
            Winner = state.Winner,
        };
    }

    /// <summary>
    /// A card an effect keeps revealed to <paramref name="viewer"/>: a hand while an opponent of its owner controls a permanent saying
    /// "your opponents play with their hands revealed" (revealed means to every player, rule 701.20a), or the top card of a library
    /// whose owner controls a permanent saying "play with the top card of your library revealed".
    /// </summary>
    public static bool RevealedByEffect(GameState state, Card card, PlayerId viewer) => card.Zone switch
    {
        Zone.Hand => state.OpponentsOf(card.Owner).Any(o => Revealing(state, o, Cards.Replacements.OpponentsPlayWithHandsRevealed))
                     || state.HandsRevealedFor.Contains((card.Owner, state.TurnNumber)),
        Zone.Library => state.GetPlayer(card.Owner).Library is { Count: > 0 } library && library[0] == card.Id
                        && (Revealing(state, card.Owner, Cards.Replacements.PlayWithTopCardRevealed)
                            || state.PlayFromLibraryTopOf.Contains((viewer, card.Owner, state.TurnNumber)) // "you may look at the top card of their library any time"
                            || state.Battlefield.Select(state.GetCard).Any(c => c.HasTextAbilities && c.Definition.PlayersPlayWithTopCardRevealed)),
        // "You may look at face-down creatures your opponents control any time."
        Zone.Battlefield => card.TurnedFaceDown && card.IsCreature && !state.GetPlayer(viewer).HasLost
                            && ((state.OpponentsOf(viewer).Contains(card.Controller)
                                 && state.PermanentsControlledBy(viewer).Any(c => c.HasTextAbilities && (c.Definition.ExtraRules & Cards.ExtraRules.LookAtOpponentsFaceDownCreatures) != 0))
                                // "You may look at face-down creatures you don't control any time."
                                || (card.Controller != viewer
                                    && state.PermanentsControlledBy(viewer).Any(c => c.HasTextAbilities && (c.Definition.ExtraRules & Cards.ExtraRules.LookAtFaceDownCreaturesYouDontControl) != 0))
                                // "Until end of turn, you may look at face-down creatures you don't control any time."
                                || (card.Controller != viewer && state.GetPlayer(viewer).LooksAtFaceDownTurn == state.TurnNumber)),
        _ => false,
    };

    /// <summary>Whether <paramref name="viewer"/> sees the card: known to them, revealed, or seen by the player they control this turn (rule 722.3).</summary>
    public static bool SeenBy(GameState state, Card card, PlayerId viewer) =>
        card.IsVisibleTo(viewer) || RevealedByEffect(state, card, viewer)
        || state.PlayerControlledBy(viewer) is { } controlled && (card.IsVisibleTo(controlled) || RevealedByEffect(state, card, controlled));

    private static bool Revealing(GameState state, PlayerId player, Cards.Replacements rule) =>
        !state.GetPlayer(player).HasLost && state.PermanentsControlledBy(player).Any(c => (c.Replaces & rule) != 0);

    /// <summary>"You may look at the top card of your library any time" (a permanent the player controls says so).</summary>
    public static bool MayLookAtLibraryTop(GameState state, PlayerId player) =>
        state.GetPlayer(player).PlayFromLibraryTopTurn == state.TurnNumber || state.GetPlayer(player).PlayFromLibraryTopForLifeTurn == state.TurnNumber ||
        state.PermanentsControlledBy(player).Any(c => (c.Replaces & (Cards.Replacements.CreaturesFromLibraryTop
            | Cards.Replacements.CastCreaturesFromLibraryTop | Cards.Replacements.LookAtLibraryTop)) != 0
            || (c.Solved && c.HasTextAbilities && (c.Definition.ExtraRules & Cards.ExtraRules.LookAtLibraryTopWhileSolved) != 0))
        || state.Battlefield.Select(state.GetCard).Any(e => e.HasTextAbilities && e.Definition.EquippedLooksAtLibraryTop && e.AttachedTo is { } host
            && state.GetCard(host) is { Zone: State.Zone.Battlefield, IsCreature: true } equipped && equipped.Controller == player);

    /// <summary>
    /// The permanent a card in exile is held under: the one it was exiled by "until this leaves the battlefield", while
    /// that still applies, or the one that exiled it and returns it when it leaves the battlefield ("when this leaves the
    /// battlefield, return the exiled card"), while it is still there with that ability.
    /// </summary>
    private static CardId? HeldUnder(GameState state, Card card)
    {
        if (card.Zone != Zone.Exile) return null;
        foreach (var link in state.LinkedExiles)
            if (link.Exiled == card.Id && link.ExiledVersion == card.Version
                && state.GetCard(link.Source) is { Zone: Zone.Battlefield } source && source.Version == link.SourceVersion)
                return link.Source;
        if (card.ExiledWith is { } with && state.GetCard(with.Source) is { Zone: Zone.Battlefield } exiler && exiler.Version == with.Version
            && exiler.Definition.Abilities.Any(a => a is Abilities.TriggeredAbility { Trigger: Abilities.TriggerEvent.LeavesBattlefield } leaves
                                                    && Abilities.EffectTree.All(leaves).Any(e => e is Abilities.ReturnLinkedExiled)))
            return with.Source;
        return null;
    }

    /// <summary>One card as <paramref name="viewer"/> may see it; <paramref name="reveal"/> shows it even if hidden.</summary>
    public static CardView Card(GameState state, CardId id, PlayerId viewer, bool reveal = false, int commanderTaxPerCast = 0)
    {
        var card = state.GetCard(id);
        bool visible = reveal || SeenBy(state, card, viewer);
        // A face-down spell or permanent shows its face-down characteristics to everyone (708.2), and what it is only to those who may look.
        bool faceDown = card.TurnedFaceDown && card.Zone is Zone.Battlefield or Zone.Stack;
        var faceDownCard = faceDown && visible ? PrintedFace(card, card.PrintedDefinition, isBack: false) : null;
        if (faceDown) visible = true;
        if (!visible)
        {
            return new CardView
            {
                Id = card.Id, Owner = card.Owner, Controller = card.Controller, Zone = card.Zone, IsHidden = true, HeldUnder = HeldUnder(state, card),
            };
        }
        var face = new CardView
        {
            Id = card.Id,
            Owner = card.Owner,
            Controller = card.Controller,
            Zone = card.Zone,
            IsHidden = false,
            Name = card.Name.Length == 0 && card.PrintedDefinition.IsRoom ? "Room (both doors locked)" : card.Name, // a fully locked Room has no name
            ManaCost = card.Definition.ManaCost.ToString(),
            Types = card.Types,
            Power = card.Definition.Power is null && card.Definition.PowerFrom is null ? null : card.Power,
            Toughness = card.Definition.Toughness is null && card.Definition.ToughnessFrom is null ? null : card.Toughness,
            Tapped = card.Tapped,
            Damage = card.Damage,
            SummoningSick = card.Zone == Zone.Battlefield && card.IsSummoningSick,
            Keywords = Enum.GetValues<Cards.Keyword>().Where(card.Has).Select(Cards.Keywords.DisplayName).ToList(),
            Wards = card.Zone == Zone.Battlefield ? WardsOf(card) : Array.Empty<string>(),
            PlusOneCounters = card.CounterCount(Abilities.CounterKind.PlusOnePlusOne),
            MinusOneCounters = card.CounterCount(Abilities.CounterKind.MinusOneMinusOne),
            Loyalty = card.CounterCount(card.Is(Cards.CardType.Battle) ? Abilities.CounterKind.Defense : Abilities.CounterKind.Loyalty),
            PrintedLoyalty = card.Definition.Loyalty ?? card.Definition.Defense,
            Protector = card.Protector,
            LoreCounters = card.CounterCount(Abilities.CounterKind.Lore),
            FinalChapter = card.Definition.FinalChapter,
            AttacksEachCombat = card.Definition.AttacksEachCombat && card.HasTextAbilities,
            Unblockable = card.Zone == Zone.Battlefield && card.Has(Cards.Keyword.CantBeBlocked),
            UnblockableBy = card.Zone == Zone.Battlefield ? card.UnblockableBy.ToList() : Array.Empty<PlayerId>(),
            IsToken = card.Definition.IsToken,
            OracleText = card.Definition.OracleText,
            Colors = card.Colors,
            ImageKey = card.Definition.ImageKey,
            ImageByName = card.Definition.ImageByName,
            Foil = card.Definition.Foil,
            Surge = card.Definition.Surge,
            Etched = card.Definition.Etched,
            SpecialFoil = card.Definition.SpecialFoil,
            AttachedTo = card.AttachedTo,
            AttachedToPlayer = card.Zone == Zone.Battlefield ? card.AttachedPlayer : null,
            HeldUnder = HeldUnder(state, card),
            IsCommander = card.IsCommander,
            CommanderTax = card.IsCommanderCard ? commanderTaxPerCast * state.GetPlayer(card.Owner).CommanderCasts.GetValueOrDefault(card.Id) : 0,
            BasePower = card.Definition.Power,
            BaseToughness = card.Definition.Toughness,
            AbilityTexts = card.Abilities.Select(a => a.Text).ToList(),
            Supertypes = card.Supertypes,
            Subtypes = card.CurrentSubtypes,
            PrintedTypes = card.Definition.Types,
            PrintedSubtypes = card.Definition.Subtypes,
            PrintedColors = card.Definition.ColorList,
            PrintedKeywords = card.Definition.KeywordAbilities.Select(Cards.Keywords.DisplayName).ToList(),
            LostAllAbilities = card.LostAllAbilities,
            GainedAbilityTexts = card.GainedAbilities.Select(a => a.Text).Where(t => !string.IsNullOrEmpty(t)).ToList(),
            OtherCounters = card.Counters.Where(kv => kv.Value > 0 && kv.Key is not (Abilities.CounterKind.PlusOnePlusOne or Abilities.CounterKind.MinusOneMinusOne or Abilities.CounterKind.Loyalty)
                    && !(kv.Key == Abilities.CounterKind.Defense && card.Is(Cards.CardType.Battle)))
                .ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
            ChosenColor = card.ChosenColor,
            ChosenColors = card.ChosenColors,
            ChosenType = card.ChosenTypeSecret && card.Controller != viewer ? null : card.ChosenType,
            AdventureName = card.PrintedDefinition.Adventure?.Name,
            AdventureCost = card.PrintedDefinition.Adventure?.ManaCost.ToString(),
            AdventureText = card.PrintedDefinition.Adventure?.OracleText,
            AdventureKind = card.PrintedDefinition.Adventure is null ? null : card.PrintedDefinition.AlternativeSpellKind,
            OnAdventure = card.OnAdventure,
            PrepareName = card.Definition.PrepareSpell?.Name,
            PrepareCost = card.Definition.PrepareSpell?.ManaCost.ToString(),
            Prepared = card.PreparedCopy is not null,
            ClassLevel = card.Zone == Zone.Battlefield && card.HasSubtype("Class") ? card.ClassLevel : 0,
            PreparedSpellOf = card.PreparedSpellOf,
            SplitHalves = card.PrintedDefinition.SplitHalves?.Select(h => $"{h.Name} {h.ManaCost}").ToList(),
            DoorsUnlocked = card.Zone == Zone.Battlefield && !faceDown && card.PrintedDefinition.IsRoom ? new[] { card.IsUnlocked(0), card.IsUnlocked(1) } : null,
            Transformed = card.Transformed && (card.Merged is null || card.Merged[0].Card == card),
            Flipped = card.Flipped && !faceDown,
            IsBackFace = card.Transformed && !card.IsCopy && card.IsDoubleFaced,
            FaceDown = faceDown,
            FaceDownCard = faceDownCard,
        };
        // A merged permanent shows every card it's represented by, from top to bottom; one that is face down, only to those who may look at it.
        if (card.Merged is { } merged && card.Zone == Zone.Battlefield)
            face = face with
            {
                Merged = merged.Select(m => m.FaceDown && !SeenBy(state, m.Card, viewer) ? PrintedFace(m.Card, State.Card.FaceDownCreature, isBack: false) with { FaceDown = true }
                    : PrintedCard(m.Card)).ToList(),
            };
        // A double-faced card shows its other face on request; a copy of one has only the face it copied (rule 707.8).
        if (!faceDown && card.IsDoubleFaced && !card.IsCopy && card.PrintedDefinition.BackFace is { } back)
            face = face with { OtherFace = PrintedFace(card, card.Transformed ? card.PrintedDefinition : back, isBack: !card.Transformed) };
        return face;
    }

    /// <summary>One face of a double-faced card as printed (its own characteristics, without effects or counters).</summary>
    /// <summary>The costs of a permanent's ward abilities, as players read them.</summary>
    private static string LowerFirst(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    private static List<string> WardsOf(State.Card card)
    {
        var wards = new List<string>();
        if (card.HasTextAbilities)
        {
            var d = card.Definition;
            if (d.WardMana is not null || d.WardLife > 0)
                wards.Add(string.Join(" and ", new[] { d.WardMana is { } m && m.ManaValue > 0 ? m.ToString() : null, d.WardLife > 0 ? $"{d.WardLife} life" : null }.OfType<string>()));
            if (d.WardCost is { } cost) wards.Add(LowerFirst(Game.DescribeCost(cost)) + (d.WardCostOrMana is { } orMana ? $" or {orMana}" : ""));
            if (d.WardLifeFromPower) wards.Add("life equal to its power");
        }
        wards.AddRange(card.GrantedWards.Select(w => w.ToString()));
        return wards;
    }

    /// <summary>The card itself with the face it has up, apart from anything on it or merged with it.</summary>
    internal static CardView PrintedCard(State.Card card) =>
        PrintedFace(card, card.Transformed && card.PrintedDefinition.BackFace is { } back ? back : card.PrintedDefinition, card.Transformed && card.PrintedDefinition.BackFace is not null);

    private static CardView PrintedFace(State.Card card, Cards.CardDefinition face, bool isBack) => new()
    {
        Id = card.Id,
        Owner = card.Owner,
        Controller = card.Controller,
        Zone = card.Zone,
        IsHidden = false,
        Name = face.Name,
        ManaCost = face.ManaCost.ToString(),
        Types = face.Types,
        Power = face.Power,
        Toughness = face.Toughness,
        BasePower = face.Power,
        BaseToughness = face.Toughness,
        Keywords = face.KeywordAbilities.Select(Cards.Keywords.DisplayName).ToList(),
        PrintedKeywords = face.KeywordAbilities.Select(Cards.Keywords.DisplayName).ToList(),
        Loyalty = face.Loyalty ?? face.Defense ?? 0,
        PrintedLoyalty = face.Loyalty ?? face.Defense,
        FinalChapter = face.FinalChapter,
        IsToken = card.PrintedDefinition.IsToken,
        OracleText = face.OracleText,
        Colors = face.ColorList,
        PrintedColors = face.ColorList,
        ImageKey = face.ImageKey ?? card.PrintedDefinition.ImageKey,
        ImageByName = face.ImageByName || card.PrintedDefinition.ImageByName,
        Foil = card.PrintedDefinition.Foil,
        Surge = card.PrintedDefinition.Surge,
        Etched = card.PrintedDefinition.Etched,
        SpecialFoil = card.PrintedDefinition.SpecialFoil,
        Supertypes = face.Supertypes,
        Subtypes = face.Subtypes,
        PrintedTypes = face.Types,
        PrintedSubtypes = face.Subtypes,
        AbilityTexts = face.Abilities.Select(a => a.Text).ToList(),
        Transformed = isBack,
        IsBackFace = isBack,
    };
}
