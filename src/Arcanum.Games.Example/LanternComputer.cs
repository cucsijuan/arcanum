// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Example;

/// <summary>
/// The computer player: an answer to a question from what its seat may see, nothing more, so it can't cheat and a match
/// played again from its seed gets the same answers.
/// </summary>
public static class LanternComputer
{
    public static LanternAnswer Answer(LanternView view, LanternQuestion question) => question switch
    {
        TurnQuestion turn => Act(view, turn),
        PayQuestion pay => new LanternAnswer(Cheapest(view, pay.Options, pay.Cost, pay.Seat)),
        GuardQuestion guard => Guard(view, guard),
        _ => LanternAnswer.Nothing,
    };

    private static LanternCard CardOf(LanternView view, int seat, int id)
    {
        var player = view.Players[seat];
        return LanternCards.Get(player.Hand!.Concat(player.Keepers.Select(k => k.Card)).First(c => c.Id == id).Name);
    }

    private static LanternAnswer Act(LanternView view, TurnQuestion turn)
    {
        var me = view.Players[turn.Seat];
        // Keepers strike first: it costs nothing and uses up the opponent's guard.
        if (turn.Ready.Count > 0) return LanternAnswer.Of(turn.Ready.MaxBy(id => CardOf(view, turn.Seat, id).Power));
        int opponent = view.Players[1 - turn.Seat].Light;
        (int Card, double Value)? best = null;
        foreach (int id in turn.Playable)
        {
            var card = CardOf(view, turn.Seat, id);
            var left = me.Hand!.Where(c => c.Id != id).Select(c => new LanternOption(c.Id, LanternCards.Get(c.Name).Fuel)).ToList();
            int used = 1 + (card.Cost == 0 ? 0 : Cheapest(view, left, card.Cost, turn.Seat).Count);
            var effect = card.Effect;
            double value = effect.Draw * 1.5 + effect.Burn * 1.3 + effect.Snuff * 1.5 + (me.Light < LanternMatch.StartingLight ? effect.Light * 1.1 : 0)
                + (card.Kind == LanternKind.Keeper ? card.Power * 3 : card.Power)
                - used * (me.Light <= 8 ? 1.6 : 0.9); // each card spent is one less to guard with
            if (card.Power + effect.Burn >= opponent && card.Kind == LanternKind.Strike) value += 20;
            if (value > 0 && (best is null || value > best.Value.Value)) best = (id, value);
        }
        return best is { } play ? LanternAnswer.Of(play.Card) : LanternAnswer.Nothing;
    }

    /// <summary>The cards that pay <paramref name="cost"/> and are missed the least.</summary>
    private static IReadOnlyList<int> Cheapest(LanternView view, IReadOnlyList<LanternOption> options, int cost, int seat) =>
        Best(options, set => set.Sum(o => o.Worth) >= cost, set => set.Sum(o => 2 + Worth(CardOf(view, seat, o.Card))));

    private static LanternAnswer Guard(LanternView view, GuardQuestion guard)
    {
        int light = view.Players[guard.Seat].Light;
        // A strike that would put the light out is guarded with whatever it takes, if that is enough.
        if (guard.Power >= light) return new LanternAnswer(Best(guard.Options, set => guard.Power - set.Sum(o => o.Worth) < light, set => set.Sum(o => 2 + Worth(CardOf(view, guard.Seat, o.Card)))));
        // Otherwise with the cards that stop the most for what they are worth; the hand is filled again next turn.
        int left = guard.Power;
        var used = new List<int>();
        foreach (var o in guard.Options.OrderBy(o => Worth(CardOf(view, guard.Seat, o.Card)) - Math.Min(o.Worth, guard.Power)))
        {
            if (used.Count == (light <= 12 ? 3 : 2) || Math.Min(o.Worth, left) < 2) break;
            used.Add(o.Card);
            left -= o.Worth;
        }
        return new LanternAnswer(used);
    }

    private static double Worth(LanternCard card) => card.Power * 0.5 + card.Cost * 0.5 + card.Effect.Draw + card.Effect.Snuff;

    /// <summary>The set of options that is enough and costs the least, with none to spare; empty when no set is enough.</summary>
    private static IReadOnlyList<int> Best(IReadOnlyList<LanternOption> options, Func<IReadOnlyList<LanternOption>, bool> enough, Func<IReadOnlyList<LanternOption>, double> price)
    {
        var from = options.Take(12).ToList(); // 4096 sets at most
        IReadOnlyList<LanternOption>? best = null;
        for (int bits = 1; bits < 1 << from.Count; bits++)
        {
            var set = from.Where((_, i) => (bits >> i & 1) == 1).ToList();
            if (enough(set) && (best is null || price(set) < price(best))) best = set;
        }
        return best?.Select(o => o.Card).ToList() ?? (IReadOnlyList<int>)Array.Empty<int>();
    }
}
