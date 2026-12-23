// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Localization;
using Arcanum.Games.Cards;
using Arcanum.Games.Table;

namespace Arcanum.Games.Example;

/// <summary>
/// The game's table: what the platform's board shows of a match, what is told of what happens, and how each question is
/// asked. It draws nothing.
/// </summary>
public sealed class LanternTable : ITable
{
    public static LanternTable Instance { get; } = new();

    private LanternTable() { }

    // ---------------------------------------------------------------- the table

    public TableView Describe(TableMoment moment)
    {
        var view = (LanternView)moment.View;
        return new TableView
        {
            Turn = view.Turn,
            Active = view.Active,
            Sides = view.Players.Select((p, seat) => new TableSide
            {
                Name = p.Name,
                Score = $"{p.Light}",
                ScoreName = Loc.T("Light left"),
                Counters = new[] { Loc.T("light left") },
                Zones = new[]
                {
                    new TableZone { Id = "deck", Place = TablePlace.Piles, Title = Loc.T("Deck"), Count = p.DeckCount },
                    new TableZone { Id = "discard", Place = TablePlace.Piles, Title = Loc.C("pile", "Discard"), Heading = Loc.T($"{p.Name}'s discard pile"), Cards = p.Discard.Select(c => Card(c)).ToList() },
                    new TableZone { Id = "keepers", Place = TablePlace.Front, Cards = p.Keepers.Select(k => InPlay(k.Card, tired: k.Tired && view.Active == seat)).ToList() },
                    new TableZone { Id = "hand", Place = TablePlace.Hand, Cards = p.Hand?.Select(c => Card(c)).ToList() ?? new List<TableCard>(), Count = p.HandCount },
                },
            }).ToList(),
            // The strike being guarded.
            Middle = view.Strike is { } strike ? new[] { new TableGroup { Lead = InPlay(strike.Card) with { Attacking = true }, Seat = strike.Seat, Active = true } } : Array.Empty<TableGroup>(),
            Arrows = view.Strike is { } aimed ? new[] { new TableArrow { From = TableSpot.Of(aimed.Card.Id), To = TableSpot.Player(1 - aimed.Seat) } } : Array.Empty<TableArrow>(),
            Ask = moment.Question is LanternQuestion question ? Ask(view, question, moment.Picks) : null,
            Winners = view.Winner is { } winner ? new[] { winner } : null,
            Ending = view.Winner is { } won ? Loc.T($"{view.Players[1 - won].Name}'s light went out") : "",
        };
    }

    private static TableCard Card(CardSeen seen)
    {
        var card = LanternCards.Get(seen.Name);
        return new TableCard
        {
            Id = seen.Id,
            Name = card.Name,
            Cost = new[] { new TableSymbol { Text = $"{card.Cost}" } },
            Frame = LanternGuide.ColorOf(card).Frame,
            TypeLine = card.Kind.ToString(),
            Rules = (card.Text.Length > 0 ? card.Text + "\n" : "") + $"Guard {card.Guard} · Fuel {card.Fuel}",
            Printed = card.Kind == LanternKind.Charm ? "" : $"{card.Power}",
        };
    }

    /// <summary>A card on the table: its power is over it.</summary>
    private static TableCard InPlay(CardSeen seen, bool tired = false)
    {
        var card = Card(seen);
        return card with { Printed = "", Number = new TableNumber { Text = card.Printed, Kind = TableNumberKind.Attack }, Marks = tired ? new[] { Loc.T("Tired") } : Array.Empty<string>() };
    }

    public TableCard Listed(CardListing card, string? set, string? number) => Card(new CardSeen(TableCard.Unknown, card.Name));

    // ---------------------------------------------------------------- the questions

    private static TableAsk Ask(LanternView view, LanternQuestion question, IReadOnlyList<int> picks)
    {
        string CardName(int id) => view.Players.SelectMany(p => (p.Hand ?? Array.Empty<CardSeen>()).Concat(p.Keepers.Select(k => k.Card))).Append(view.Strike?.Card).First(c => c?.Id == id)!.Name;
        var answer = new LanternAnswer(picks);
        switch (question)
        {
            case TurnQuestion turn:
                return new TableAsk
                {
                    Title = Loc.T("Your turn"),
                    Text = turn.Playable.Count + turn.Ready.Count > 0 ? Loc.T("Play a card or strike with a keeper") : Loc.T("Nothing left to play"),
                    Cards = turn.Playable.Concat(turn.Ready).Select(id => new TableChoice { Card = id, Uses = new[] { new TableUse { Answer = new[] { id } } } }).ToList(),
                    Buttons = new[] { new TableButton { Text = Loc.T("End turn"), Answer = Array.Empty<int>(), Primary = true } },
                };
            case PayQuestion pay:
                int fuel = pay.Options.Where(o => picks.Contains(o.Card)).Sum(o => o.Worth);
                return new TableAsk
                {
                    Title = CardName(pay.Card),
                    // Too many cards is the one mistake the numbers don't show.
                    Text = Loc.T($"Discard cards to pay: fuel {fuel} of {pay.Cost}") + (fuel >= pay.Cost && pay.Check(answer) is { } wrong ? "\n" + Loc.Said(wrong) : ""),
                    Cards = pay.Options.Select(o => new TableChoice { Card = o.Card, Caption = Loc.T($"Fuel {o.Worth}") }).ToList(),
                    StartsOnCards = true,
                    Buttons = new[]
                    {
                        new TableButton { Text = Loc.T("Pay"), Primary = true, Enabled = picks.Count > 0 && pay.Check(answer) is null },
                        new TableButton { Text = Loc.T("Cancel"), Answer = Array.Empty<int>() },
                    },
                };
            case GuardQuestion guard:
                int stopped = guard.Options.Where(o => picks.Contains(o.Card)).Sum(o => o.Worth), lost = Math.Max(0, guard.Power - stopped);
                return new TableAsk
                {
                    Title = Loc.T("Guard"),
                    Text = Loc.T($"{CardName(guard.Striker)} strikes for {guard.Power}") + "\n" + (lost > 0 ? Loc.T($"You lose {lost} light") : Loc.T("Stopped")),
                    Cards = guard.Options.Select(o => new TableChoice { Card = o.Card, Caption = Loc.T($"Guard {o.Worth}") }).ToList(),
                    Buttons = new[] { new TableButton { Text = picks.Count > 0 ? Loc.T("Guard with these") : Loc.T("Don't guard"), Primary = true } },
                };
            default: throw new ArgumentOutOfRangeException(nameof(question));
        }
    }

    public bool Takes(object question, IReadOnlyList<int> answer) => ((LanternQuestion)question).Check(new LanternAnswer(answer)) is null;

    /// <summary>A card, a strike, a guard or the end of the turn is taken back with its payment.</summary>
    public bool IsPart(object question) => question is PayQuestion;

    public IReadOnlyList<int> Computer(object view, object question) => LanternComputer.Answer((LanternView)view, (LanternQuestion)question).Cards;

    public object Input(Func<object, Task<IReadOnlyList<int>>> answer) => new Answers(answer);

    internal sealed class Answers(Func<object, Task<IReadOnlyList<int>>> answer) : ILanternPlayer
    {
        public async Task<LanternAnswer> AnswerAsync(LanternQuestion question) => new(await answer(question));
    }

    // ---------------------------------------------------------------- what happens

    public TableNews? Tell(object happened, object view, int seat)
    {
        var e = (LanternEvent)happened;
        var players = ((LanternView)view).Players;
        string who = players[e.Seat].Name;
        bool mine = e.Seat == seat;
        if (e.Kind == LanternEventKind.TurnBegan) return new TableNews { TurnOf = e.Seat };
        // What the computer does, and what happens to either hand by chance, is said before the match goes on.
        bool said = !mine && e.Kind is LanternEventKind.Played or LanternEventKind.KeeperStruck or LanternEventKind.Guarded || e.Kind is LanternEventKind.Snuffed or LanternEventKind.Reshuffled;
        bool strikes = e.Kind == LanternEventKind.KeeperStruck || e.Kind == LanternEventKind.Played && e.Card is { } played && LanternCards.Get(played.Name).Kind == LanternKind.Strike;
        int change = e.Kind switch { LanternEventKind.LostLight or LanternEventKind.Reshuffled => -e.Amount, LanternEventKind.GainedLight => e.Amount, _ => 0 };
        return new TableNews
        {
            Line = link => Line(e, who, c => link(Card(c))),
            Said = said ? Line(e, who, c => c.Name) : "",
            Card = e.Card is { } card ? Card(card) : null,
            Aims = strikes ? new[] { TableSpot.Player(1 - e.Seat) } : Array.Empty<TableSpot>(),
            AimKind = TableArrowKind.Attack,
            Change = change,
            At = TableSpot.Player(e.Seat),
            Seconds = change != 0 ? 0.6 : 0,
        };
    }

    /// <param name="name">How a card's name is written.</param>
    private static string Line(LanternEvent e, string who, Func<CardSeen, string> name)
    {
        string card = e.Card is { } c ? name(c) : "", others = e.Others is null ? "" : string.Join(", ", e.Others.Select(name));
        return e.Kind switch
        {
            LanternEventKind.Drew => Loc.T($"{who} draws {e.Amount}"),
            LanternEventKind.Reshuffled => Loc.T($"{who} shuffles the discard pile into a new deck and loses {e.Amount} light"),
            LanternEventKind.Played => others.Length > 0 ? Loc.T($"{who} plays {card}, paid with {others}") : Loc.T($"{who} plays {card}"),
            LanternEventKind.KeeperStruck => Loc.T($"{who} strikes with {card}"),
            LanternEventKind.Guarded => Loc.T($"{who} guards with {others}"),
            LanternEventKind.LostLight => Loc.T($"{who} loses {e.Amount} light to {card}"),
            LanternEventKind.GainedLight => Loc.T($"{who} gains {e.Amount} light from {card}"),
            LanternEventKind.Snuffed => Loc.T($"{who} discards {others}"),
            LanternEventKind.Won => Loc.T($"{who} wins"),
            _ => e.Kind.ToString(),
        };
    }
}
