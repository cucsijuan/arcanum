// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Table;

/// <summary>
/// For a game's tests: plays whole matches through its table, as the board does, and says what a player would find wrong.
/// The computer answers for every seat.
/// </summary>
public static class TableCheck
{
    /// <summary>Plays a match to its end; what comes back is what is wrong, empty when nothing is.</summary>
    /// <param name="setup">A match of the game; everyone in it is made a person at a board.</param>
    public static async Task<IReadOnlyList<string>> PlayAsync(IGameDefinition game, ITable table, MatchSetup setup)
    {
        var wrong = new List<string>();
        IWatchedMatch match = null!;
        var seats = setup.Seats.Select((s, seat) => s with
        {
            Kind = SeatKind.Person,
            Input = table.Input(question =>
            {
                var view = match.Seen(seat);
                if (table.Settled(view, question, null) is { } only)
                {
                    if (!table.Takes(question, only)) wrong.Add($"{question}: settled with what it doesn't take.");
                    return Task.FromResult(only);
                }
                var answer = table.Computer(view, question);
                wrong.AddRange(Question(table, view, question, seat, answer));
                return Task.FromResult(answer);
            }),
        }).ToList();
        match = (IWatchedMatch)game.CreateMatch(setup with { Seats = seats });
        match.Watch(e =>
        {
            for (int seat = 0; seat < seats.Count; seat++)
            {
                var view = match.Seen(seat);
                wrong.AddRange(View(table.Describe(new TableMoment(view, null, seat, Array.Empty<int>())), seats.Count));
                if (table.Tell(e, view, seat) is { Line: { } line }) line(c => c.Name);
            }
        });
        await match.RunAsync();
        for (int seat = 0; seat < seats.Count; seat++)
            if (table.Describe(new TableMoment(match.Seen(seat), null, seat, Array.Empty<int>())).Winners is null) wrong.Add($"Seat {seat} isn't told how the match ended.");
        return wrong.Distinct().ToList();
    }

    private static IEnumerable<string> View(TableView view, int seats)
    {
        if (view.Sides.Count != seats) yield return $"{view.Sides.Count} sides for {seats} players.";
        // A card in play that is also between the players is the same one, drawn there.
        var known = view.Sides.SelectMany(s => s.Zones).SelectMany(z => z.Cards).Concat(view.Shared).Concat(view.Lanes.SelectMany(l => l.Sides.SelectMany(s => s).Append(l.Card))).Select(c => c.Id).Where(id => id != TableCard.Unknown);
        foreach (var twice in known.GroupBy(id => id).Where(g => g.Count() > 1)) yield return $"Two cards of the table have the id {twice.Key}.";
        if (view.Lanes.Count > 0 && view.Middle.Count + view.Shared.Count > 0) yield return "A table with lanes shows nothing else between the players.";
        foreach (var lane in view.Lanes.Where(l => l.Sides.Count != seats)) yield return $"The lane '{lane.Name}' has {lane.Sides.Count} sides for {seats} players.";
        foreach (var side in view.Sides)
            foreach (var twice in side.Zones.GroupBy(z => z.Id).Where(g => g.Count() > 1)) yield return $"Two zones of a player are called '{twice.Key}'.";
    }

    private static IEnumerable<string> Question(ITable table, object view, object question, int seat, IReadOnlyList<int> answer)
    {
        string name = question.GetType().Name;
        var shown = table.Describe(new TableMoment(view, question, seat, Array.Empty<int>()));
        if (shown.Ask is not { } ask)
        {
            yield return $"{name}: nothing is asked.";
            yield break;
        }
        if (ask.Title.Length + ask.Text.Length == 0) yield return $"{name}: it says nothing.";
        // Whatever can be pressed is an answer.
        var pressed = ask.Options.Concat(ask.Names).Select(o => (o.Text, o.Answer)).Concat(ask.Cards.SelectMany(c => c.Uses).Select(u => (u.Text, u.Answer)))
            .Concat(ask.Buttons.Where(b => b.Enabled && b.Answer is not null).Select(b => (b.Text, Answer: b.Answer!))).ToList();
        foreach (var lane in ask.Lanes.Where(l => l.Lane < 0 || l.Lane >= shown.Lanes.Count)) yield return $"{name}: there is no lane {lane.Lane}.";
        pressed.AddRange(ask.Lanes.Select(l => ($"lane {l.Lane}", l.Answer)));
        if (ask.Amount is { } amount) pressed.AddRange(new[] { amount.Min, amount.Max }.Select(n => ($"{n}", (IReadOnlyList<int>)new[] { n })));
        foreach (var (text, given) in pressed) if (!table.Takes(question, given)) yield return $"{name}: '{text}' isn't an answer.";
        if (ask is { Min: 1, Max: 1 })
            foreach (var card in ask.Cards.Where(c => c.Uses.Count == 0)) if (!table.Takes(question, new[] { card.Card })) yield return $"{name}: clicking a card isn't an answer.";
        // And the computer's answer can be given with what is shown: pressing it, or picking its cards.
        if (pressed.Any(p => p.Answer.SequenceEqual(answer)) || ask.Amount is { } range && answer.Count == 1 && answer[0] >= range.Min && answer[0] <= range.Max) yield break;
        if (answer.Except(ask.Cards.Where(c => c.Uses.Count == 0).Select(c => c.Card)).Any()) yield return $"{name}: an answer of the computer isn't among what is offered.";
        else if (ask is not { Min: 1, Max: 1 } && table.Describe(new TableMoment(view, question, seat, answer)).Ask?.Buttons.Any(b => b.Enabled && b.Answer is null) != true)
            yield return $"{name}: with the computer's cards picked no button takes them.";
    }
}
