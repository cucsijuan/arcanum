// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.State;

namespace Arcanum.Bots.Positions;

/// <summary>
/// How good a position is for one player, from 0 (lost) to 1 (won): what each player has (life, cards, mana, the
/// permanents with their current stats, keywords, abilities and synergies, the commander on the battlefield) and the race
/// (how fast each one's creatures take the others' life, poison or commander damage, and whether a player is dead on the
/// next attack). Used to score the positions a bot reaches when it plays a decision out.
/// </summary>
public sealed class PositionEvaluator
{
    public PositionWeights Weights { get; }

    public PositionEvaluator(PositionWeights? weights = null)
    {
        Weights = weights ?? PositionWeights.Default;
        _weights = FeatureNames.Select(n => (double)typeof(PositionWeights).GetProperty(n)!.GetValue(Weights)!).ToArray();
    }

    /// <summary>The features a player's strength adds up, one per weight of <see cref="PositionWeights"/> (but the two settings).</summary>
    public static readonly string[] FeatureNames = typeof(PositionWeights).GetProperties()
        .Where(p => p.PropertyType == typeof(double) && p.Name is not (nameof(PositionWeights.ManaWanted) or nameof(PositionWeights.Scale)))
        .Select(p => p.Name).ToArray();

    private static readonly Dictionary<string, int> Index = FeatureNames.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i);

    private readonly double[] _weights;

    /// <summary>The position's worth for <paramref name="me"/> against the strongest opponent still in the game, in (0, 1).</summary>
    public double Score(GameState state, PlayerId me)
    {
        if (state.Winner is { } winner) return winner == me ? 1 : 0;
        var self = state.GetPlayer(me);
        if (self.HasLost) return 0;
        var living = state.LivingPlayers.ToList();
        if (living.All(p => p.Id == me)) return 1;
        var boards = living.ToDictionary(p => p.Id, p => Board.Of(state, p.Id));
        double mine = Strength(state, self, living, boards);
        double best = living.Where(p => p.Id != me).Max(p => Strength(state, p, living, boards));
        return 1 / (1 + Math.Exp(-(mine - best) / Weights.Scale));
    }

    /// <summary>What a player has and how the race stands for them, in cards.</summary>
    public double Strength(GameState state, Player player, IReadOnlyList<Player> living, IReadOnlyDictionary<PlayerId, Board> boards) =>
        Dot(Features(state, player, living, boards));

    private double Dot(double[] features)
    {
        double sum = 0;
        for (int i = 0; i < features.Length; i++) sum += features[i] * _weights[i];
        return sum;
    }

    /// <summary>A player's features (see <see cref="FeatureNames"/>): their strength is these times the weights.</summary>
    public double[] Features(GameState state, Player player, IReadOnlyList<Player> living, IReadOnlyDictionary<PlayerId, Board> boards)
    {
        var f = new double[FeatureNames.Length];
        void Add(string name, double value) => f[Index[name]] += value;
        double wanted = Weights.ManaWanted;
        var board = boards[player.Id];
        Add(nameof(PositionWeights.Life), player.Life <= 0 ? -2 : Math.Sqrt(Math.Min(player.Life, 60) / 20.0));
        int hand = player.Hand.Count;
        Add(nameof(PositionWeights.Card), Math.Min(hand, 7));
        Add(nameof(PositionWeights.ExtraCard), Math.Max(0, hand - 7));
        Add(nameof(PositionWeights.HandLand), player.Hand.Count(id => state.GetCard(id).Is(CardType.Land)));
        Add(nameof(PositionWeights.Mana), Math.Min(board.ManaSources, wanted));
        Add(nameof(PositionWeights.ExtraMana), Math.Max(0, board.ManaSources - wanted));
        foreach (var card in board.Permanents) AddPermanent(f, card);
        Add(nameof(PositionWeights.Synergy), board.Synergy);
        Add(nameof(PositionWeights.CommanderTax), player.CommanderCasts.Values.Sum());
        Add(nameof(PositionWeights.Poison), player.Poison);
        if (player.CommanderDamageTaken.Count > 0) Add(nameof(PositionWeights.CommanderDamage), player.CommanderDamageTaken.Values.Max());
        int library = player.Library.Count;
        if (library < 5) Add(nameof(PositionWeights.ShortLibrary), 5 - library);

        // The race against each opponent: what we take of theirs each turn, and what they take of ours.
        double offense = 0, defense = 0;
        bool dead = false;
        foreach (var other in living.Where(o => o.Id != player.Id))
        {
            offense = Math.Max(offense, Pressure(board, boards[other.Id], other));
            double against = Pressure(boards[other.Id], board, player);
            defense = Math.Max(defense, against);
            // Dead on their next attack, unless we act first (then halved: there may be an answer).
            if (against >= 1 && !dead) Add(nameof(PositionWeights.LethalDanger), state.ActivePlayer == other.Id ? 1 : 0.5);
            if (against >= 1) dead = true;
        }
        Add(nameof(PositionWeights.Pressure), Math.Min(offense, 1.5) - Math.Min(defense, 1.5));
        return f;
    }

    /// <summary>What a permanent adds to its controller: a creature by its current stats and keywords, others by kind; plus its abilities.</summary>
    public double PermanentValue(Card card)
    {
        var f = new double[FeatureNames.Length];
        AddPermanent(f, card);
        return Dot(f);
    }

    /// <summary>Triggers on the permanent's own one-time events: entering, leaving, dying, being cast or turned face up.</summary>
    private static readonly HashSet<TriggerEvent> OneTime = new()
    {
        TriggerEvent.EntersBattlefield, TriggerEvent.Reflexive, TriggerEvent.Dies, TriggerEvent.CastThis, TriggerEvent.LeavesBattlefield,
        TriggerEvent.LeavesWithoutDying, TriggerEvent.SelfSacrificed, TriggerEvent.PutIntoGraveyard, TriggerEvent.ThisPutIntoGraveyard,
        TriggerEvent.DiesOrExiled, TriggerEvent.Cycled, TriggerEvent.DiscardedThis, TriggerEvent.DiscardedByOpponent, TriggerEvent.Championed,
        TriggerEvent.Transforms, TriggerEvent.TurnedFaceUp, TriggerEvent.LeavesGraveyard, TriggerEvent.ExiledFromLibraryOrGraveyard,
        TriggerEvent.ExiledFromGraveyardOrBattlefield, TriggerEvent.NextUpkeep, TriggerEvent.NextDeclareAttackers, TriggerEvent.BecomesPlotted,
        TriggerEvent.ExiledForCraft, TriggerEvent.PhasesIn,
    };

    private static void AddPermanent(double[] f, Card card)
    {
        void Add(string name, double value) => f[Index[name]] += value;
        bool land = card.Is(CardType.Land);
        if (card.IsCreature)
        {
            int power = Math.Max(0, card.Power), toughness = Math.Max(0, card.Toughness);
            Add(nameof(PositionWeights.CreatureBase), 1);
            Add(nameof(PositionWeights.Power), card.Has(Keyword.DoubleStrike) ? 2 * power : power);
            Add(nameof(PositionWeights.Toughness), toughness);
            if (Board.Evasive(card)) Add(nameof(PositionWeights.EvasivePower), power);
            if (card.Has(Keyword.Deathtouch)) Add(nameof(PositionWeights.Deathtouch), 1);
            if (card.Has(Keyword.DoubleStrike)) Add(nameof(PositionWeights.DoubleStrike), 1);
            else if (card.Has(Keyword.FirstStrike)) Add(nameof(PositionWeights.FirstStrike), 1);
            if (card.Has(Keyword.Lifelink)) Add(nameof(PositionWeights.Lifelink), 1);
            if (card.Has(Keyword.Trample)) Add(nameof(PositionWeights.Trample), 1);
            if (card.Has(Keyword.Vigilance)) Add(nameof(PositionWeights.Vigilance), 1);
            if (!Board.CanAttack(card)) Add(nameof(PositionWeights.CantAttack), 1);
        }
        else if (card.Is(CardType.Planeswalker))
        {
            Add(nameof(PositionWeights.Planeswalker), 1);
            Add(nameof(PositionWeights.Loyalty), card.CounterCount(CounterKind.Loyalty));
        }
        else if (!land) Add(nameof(PositionWeights.OtherPermanent), 1);
        if (!land || card.IsCreature)
        {
            if (Board.HardToRemove(card)) Add(nameof(PositionWeights.Protected), 1);
            if (card.HasTextAbilities)
            {
                // A permanent on the battlefield gets nothing more from its own one-time triggers (it already entered).
                var lasting = card.Abilities.Where(a => a is not TriggeredAbility t || !OneTime.Contains(t.Trigger)).ToList();
                Add(nameof(PositionWeights.Ability), lasting.Count);
                // Engines: abilities that keep giving value (repeating triggers, activated ones that don't only make mana).
                Add(nameof(PositionWeights.Engine), lasting.Count(a => a is TriggeredAbility || a is ActivatedAbility act && !Arcanum.Engine.Game.IsManaAbilityOf(act)));
            }
            if (card.Definition.IsToken) Add(nameof(PositionWeights.Token), 1);
            if (card.IsCommander && card.Controller == card.Owner) Add(nameof(PositionWeights.CommanderOnBattlefield), 1);
        }
    }

    /// <summary>
    /// The share of <paramref name="defender"/>'s life (or poison, or commander damage) the attacking board takes in one
    /// attack against the defending board: its attackers less the biggest ones the defender's creatures can stop (one
    /// each, two for menace; fliers only by fliers and creatures with reach).
    /// </summary>
    public static double Pressure(Board attacking, Board defending, Player defender)
    {
        var through = attacking.Attackers.Where(a => !Board.CantBeBlocked(a)).OrderByDescending(Board.AttackDamage).ToList();
        var unblocked = attacking.Attackers.Where(Board.CantBeBlocked).ToList();
        var high = defending.Blockers.Count(b => b.Has(Keyword.Flying) || b.Has(Keyword.Reach));
        var ground = defending.Blockers.Count - high;
        foreach (var attacker in through)
        {
            int needs = attacker.Has(Keyword.Menace) ? 2 : 1;
            bool flies = attacker.Has(Keyword.Flying);
            if (!flies && ground >= needs) { ground -= needs; continue; }
            if (!flies && ground + high >= needs) { high -= needs - ground; ground = 0; continue; }
            if (flies && high >= needs) { high -= needs; continue; }
            unblocked.Add(attacker);
        }
        double damage = unblocked.Where(a => !a.Has(Keyword.Infect)).Sum(Board.AttackDamage);
        double share = defender.Life <= 0 ? 2 : damage / defender.Life;
        double poison = unblocked.Where(a => a.Has(Keyword.Infect)).Sum(Board.AttackDamage);
        if (poison > 0) share = Math.Max(share, poison / Math.Max(1, 10 - defender.Poison));
        foreach (var commander in unblocked.Where(a => a.IsCommander))
        {
            int taken = defender.CommanderDamageTaken.GetValueOrDefault(commander.Id);
            share = Math.Max(share, Board.AttackDamage(commander) / (double)Math.Max(1, 21 - taken));
        }
        return share;
    }
}

/// <summary>One player's battlefield as the evaluator reads it.</summary>
public sealed class Board
{
    public required IReadOnlyList<Card> Permanents { get; init; }
    /// <summary>The creatures that could attack on the player's next turn.</summary>
    public required IReadOnlyList<Card> Attackers { get; init; }
    /// <summary>The creatures that can block.</summary>
    public required IReadOnlyList<Card> Blockers { get; init; }
    public required int ManaSources { get; init; }
    /// <summary>The payoffs on the battlefield times what feeds them there (up to five per theme).</summary>
    public required double Synergy { get; init; }

    public static Board Of(GameState state, PlayerId player)
    {
        var permanents = state.Battlefield.Select(state.GetCard).Where(c => c.Controller == player).ToList();
        var creatures = permanents.Where(c => c.IsCreature).ToList();
        return new Board
        {
            Permanents = permanents,
            Attackers = creatures.Where(c => CanAttack(c) && c.Power > 0).ToList(),
            Blockers = creatures.Where(c => !c.Has(Keyword.CantBlock)).ToList(),
            ManaSources = permanents.Count(c => c.Is(CardType.Land) || c.PrintedManaOptions().Any()),
            Synergy = SynergyOf(permanents),
        };
    }

    private static double SynergyOf(List<Card> permanents)
    {
        double total = 0;
        foreach (var payoff in permanents)
        {
            if (!payoff.HasTextAbilities) continue;
            foreach (var theme in Arcanum.Bots.Synergy.Payoffs(payoff.Definition))
                total += Math.Min(permanents.Where(c => c != payoff).Sum(c => Arcanum.Bots.Synergy.Enables(c.Definition, theme)), 5);
        }
        return total;
    }

    public static bool CanAttack(Card c) => !c.Has(Keyword.Defender) && !c.Has(Keyword.CantAttack);

    public static bool CantBeBlocked(Card c) => c.Has(Keyword.CantBeBlocked) || c.Has(Keyword.Shadow);

    public static bool Evasive(Card c) => CantBeBlocked(c) || c.Has(Keyword.Flying) || c.Has(Keyword.Fear) || c.Has(Keyword.Intimidate)
                                          || c.Has(Keyword.Skulk) || c.Has(Keyword.Menace);

    public static bool HardToRemove(Card c) => c.Has(Keyword.Hexproof) || c.Has(Keyword.Shroud) || c.Has(Keyword.Indestructible)
                                               || c.Has(Keyword.ProtectionFromEverything);

    /// <summary>The damage an attacker deals if unblocked (twice its power with double strike).</summary>
    public static int AttackDamage(Card c) => Math.Max(0, c.Power) * (c.Has(Keyword.DoubleStrike) ? 2 : 1);
}
