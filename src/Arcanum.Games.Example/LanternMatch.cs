// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games.Table;

namespace Arcanum.Games.Example;

/// <summary>
/// The rules. Each player starts with 25 light. A turn: draw up to five cards (one at least; only four on the first turn of all), then play cards and strike with
/// keepers in any order, as long as they can be paid. A card is paid by discarding others from the hand worth its cost in
/// fuel. The player struck may guard with cards from their hand. An empty deck is made again from the discard pile, and
/// costs its player light: 1 the first time, 2 the second… so every match ends. The player whose light goes out loses.
/// <para>
/// All it needs from outside is an answer to each question (<c>ask</c>), so the same rules run here, on a host and in tests.
/// </para>
/// </summary>
public sealed class LanternMatch : IWatchedMatch
{
    public const int StartingLight = 25, HandSize = 5, FirstHandSize = 4, MaxKeepers = 3;

    private sealed record Copy(int Id, LanternCard Card)
    {
        public CardSeen Seen => new(Id, Card.Name);
    }

    private sealed class Keeper(Copy copy)
    {
        public readonly Copy Copy = copy;
        public bool Tired = true;
    }

    private sealed class Side(string name)
    {
        public readonly string Name = name;
        public readonly List<Copy> Hand = new(), Deck = new(), Discard = new();
        public readonly List<Keeper> Keepers = new();
        public int Light = StartingLight, Reshuffles;
    }

    private readonly LanternGame _game;
    private readonly Side[] _sides;
    private readonly Random _random;
    private readonly Func<int, LanternQuestion, Task<LanternAnswer>> _ask;
    private int _turn, _active;
    private (Copy Card, int Seat, int Power)? _strike;

    /// <summary>A match played here: people answer through their <see cref="MatchSeat.Input"/>, the computer by itself.</summary>
    internal LanternMatch(LanternGame game, LanternSetup setup) : this(game, setup, null) { }

    /// <param name="ask">Asks every seat's questions instead (the host of an online match).</param>
    internal LanternMatch(LanternGame game, LanternSetup setup, Func<int, LanternQuestion, Task<LanternAnswer>>? ask)
    {
        if (setup.Seats.Count != 2 || setup.Decks.Count != 2) throw new ArgumentException("Two players duel, each with a deck.", nameof(setup));
        if (setup.Decks.Any(d => d.Count == 0)) throw new ArgumentException("A deck needs cards.", nameof(setup));
        _game = game;
        _random = new Random((int)(setup.Seed ^ setup.Seed >> 32));
        _ask = ask ?? AskHere;
        _sides = setup.Seats.Select(s => new Side(s.Name)).ToArray();
        var ids = Enumerable.Range(1, setup.Decks.Sum(d => d.Count)).ToList();
        Shuffle(ids);
        int next = 0;
        for (int seat = 0; seat < 2; seat++)
        {
            foreach (var card in setup.Decks[seat]) _sides[seat].Deck.Add(new Copy(ids[next++], card));
            Shuffle(_sides[seat].Deck);
        }

        async Task<LanternAnswer> AskHere(int seat, LanternQuestion question)
        {
            if (setup.Seats[seat].Kind == SeatKind.Person)
                return await ((ILanternPlayer)(setup.Seats[seat].Input ?? throw new ArgumentException($"{setup.Seats[seat].Name} has no input."))).AnswerAsync(question);
            if (setup.ComputerPace is { } pace) await pace();
            return LanternComputer.Answer(ViewFor(seat), question);
        }
    }

    public IGameDefinition Definition => _game;

    public int PlayerCount => 2;

    public MatchResult? Result { get; private set; }

    /// <summary>Raised as things happen, with the match already changed.</summary>
    public event Action<LanternEvent>? Happened;

    object IWatchedMatch.Seen(int seat) => ViewFor(seat);
    void IWatchedMatch.Watch(Action<object> told) => Happened += e => told(e);

    /// <param name="revealAll">Every hand is seen (watching, tests).</param>
    public LanternView ViewFor(int seat, bool revealAll = false) => new(_turn, _active,
        _sides.Select((s, i) => new PlayerSeen(s.Name, Math.Max(0, s.Light), s.Hand.Count, i == seat || revealAll ? s.Hand.Select(c => c.Seen).ToList() : null, s.Deck.Count,
            s.Discard.Select(c => c.Seen).ToList(), s.Keepers.Select(k => new KeeperSeen(k.Copy.Seen, k.Tired)).ToList())).ToList(),
        _strike is { } strike ? new StrikeSeen(strike.Card.Seen, strike.Seat, strike.Power) : null, Result?.Winners[0]);

    // ---------------------------------------------------------------- the turn

    public async Task RunAsync(CancellationToken ct = default)
    {
        _active = _random.Next(2);
        Draw(1 - _active, HandSize); // the one who waits can guard from the start
        while (Result is null)
        {
            ct.ThrowIfCancellationRequested();
            _turn++;
            Tell(LanternEventKind.TurnBegan, _active);
            var side = _sides[_active];
            foreach (var keeper in side.Keepers) keeper.Tired = false;
            Draw(_active, _turn == 1 ? FirstHandSize : Math.Max(1, HandSize - side.Hand.Count));
            while (Result is null && await ActAsync()) ct.ThrowIfCancellationRequested();
            _active = 1 - _active;
        }
        _active = Result.Winners[0];
    }

    /// <summary>One thing the active player does; false: they end the turn.</summary>
    private async Task<bool> ActAsync()
    {
        int seat = _active;
        var side = _sides[seat];
        var answer = await AskAsync(new TurnQuestion(seat, side.Hand.Where(c => CanPlay(side, c)).Select(c => c.Id).ToList(),
            side.Keepers.Where(k => !k.Tired).Select(k => k.Copy.Id).ToList()));
        if (answer.Cards.Count == 0) return false;
        int id = answer.Cards[0];
        if (side.Keepers.Find(k => k.Copy.Id == id) is { } keeper)
        {
            keeper.Tired = true;
            Tell(LanternEventKind.KeeperStruck, seat, keeper.Copy);
            await StrikeAsync(keeper.Copy, seat);
            return true;
        }
        var card = side.Hand.Find(c => c.Id == id)!;
        var paid = new List<Copy>();
        if (card.Card.Cost > 0)
        {
            var payment = await AskAsync(new PayQuestion(seat, id, card.Card.Cost,
                side.Hand.Where(c => c != card).Select(c => new LanternOption(c.Id, c.Card.Fuel)).ToList()));
            if (payment.Cards.Count == 0) return true; // thought better of it
            paid = Take(side, payment);
        }
        side.Hand.Remove(card);
        if (card.Card.Kind == LanternKind.Keeper) side.Keepers.Add(new Keeper(card));
        else if (card.Card.Kind == LanternKind.Strike) _strike = (card, seat, card.Card.Power);
        else side.Discard.Add(card);
        Tell(LanternEventKind.Played, seat, card, others: paid);
        if (card.Card.Kind == LanternKind.Strike)
        {
            bool hit = await StrikeAsync(card, seat);
            side.Discard.Add(card);
            if (!hit) return true;
        }
        Resolve(card, seat);
        return true;
    }

    private static bool CanPlay(Side side, Copy card) =>
        (card.Card.Kind != LanternKind.Keeper || side.Keepers.Count < MaxKeepers)
        && side.Hand.Where(c => c != card).Sum(c => c.Card.Fuel) >= card.Card.Cost;

    /// <summary>The opponent guards, or loses light; true if any was lost.</summary>
    private async Task<bool> StrikeAsync(Copy striker, int seat)
    {
        int struck = 1 - seat, power = striker.Card.Power;
        var side = _sides[struck];
        _strike = (striker, seat, power);
        var guards = new List<Copy>();
        if (side.Hand.Count > 0)
            guards = Take(side, await AskAsync(new GuardQuestion(struck, striker.Id, power, side.Hand.Select(c => new LanternOption(c.Id, c.Card.Guard)).ToList())));
        _strike = null;
        if (guards.Count > 0) Tell(LanternEventKind.Guarded, struck, striker, others: guards);
        int through = Math.Max(0, power - guards.Sum(c => c.Card.Guard));
        LoseLight(struck, through, striker);
        return through > 0;
    }

    private void Resolve(Copy card, int seat)
    {
        var effect = card.Card.Effect;
        if (Result is null && effect.Draw > 0) Draw(seat, effect.Draw);
        if (Result is null && effect.Light > 0)
        {
            _sides[seat].Light += effect.Light;
            Tell(LanternEventKind.GainedLight, seat, card, effect.Light);
        }
        if (Result is null) LoseLight(1 - seat, effect.Burn, card);
        if (Result is null && effect.Snuff > 0)
        {
            var side = _sides[1 - seat];
            var lost = new List<Copy>();
            for (int i = 0; i < effect.Snuff && side.Hand.Count > 0; i++)
            {
                var card2 = side.Hand[_random.Next(side.Hand.Count)];
                side.Hand.Remove(card2);
                side.Discard.Add(card2);
                lost.Add(card2);
            }
            if (lost.Count > 0) Tell(LanternEventKind.Snuffed, 1 - seat, card, others: lost);
        }
    }

    // ---------------------------------------------------------------- pieces

    private void Draw(int seat, int count)
    {
        var side = _sides[seat];
        int drawn = 0;
        for (; drawn < count; drawn++)
        {
            if (side.Deck.Count == 0)
            {
                side.Deck.AddRange(side.Discard);
                side.Discard.Clear();
                Shuffle(side.Deck);
                int cost = ++side.Reshuffles;
                side.Light -= cost;
                Tell(LanternEventKind.Reshuffled, seat, amount: cost);
                CheckLight(seat);
                if (Result is not null || side.Deck.Count == 0) break;
            }
            side.Hand.Add(side.Deck[^1]);
            side.Deck.RemoveAt(side.Deck.Count - 1);
        }
        if (drawn > 0) Tell(LanternEventKind.Drew, seat, amount: drawn);
    }

    private void LoseLight(int seat, int amount, Copy source)
    {
        if (amount <= 0) return;
        _sides[seat].Light -= amount;
        Tell(LanternEventKind.LostLight, seat, source, amount);
        CheckLight(seat);
    }

    private void CheckLight(int seat)
    {
        if (_sides[seat].Light > 0 || Result is not null) return;
        Result = new MatchResult(new[] { 1 - seat });
        Tell(LanternEventKind.Won, 1 - seat);
    }

    /// <summary>The cards chosen go from the hand to the discard pile.</summary>
    private static List<Copy> Take(Side side, LanternAnswer answer)
    {
        var cards = side.Hand.Where(c => answer.Cards.Contains(c.Id)).ToList();
        foreach (var card in cards)
        {
            side.Hand.Remove(card);
            side.Discard.Add(card);
        }
        return cards;
    }

    private async Task<LanternAnswer> AskAsync(LanternQuestion question)
    {
        var answer = await _ask(question.Seat, question);
        return question.Check(answer) is { } wrong ? throw new InvalidOperationException(wrong) : answer;
    }

    private void Tell(LanternEventKind kind, int seat, Copy? card = null, int amount = 0, IReadOnlyList<Copy>? others = null) =>
        Happened?.Invoke(new LanternEvent(kind, seat, card?.Seen, amount, others?.Select(c => c.Seen).ToList()));

    private void Shuffle<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = _random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
