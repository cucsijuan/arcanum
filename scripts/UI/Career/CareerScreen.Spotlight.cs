// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Career;
using Arcanum.Data.Limited;
using Godot;

namespace Arcanum.UI.Career;

/// <summary>
/// The forum's spotlight on the circuit's events (<see cref="EventSpec.Circuit"/>): from a week before a run until its last
/// day it gets a gold row under the pinned post, with a countdown or the day of the run, and the pinned post opens with it.
/// </summary>
public partial class CareerScreen
{
    private static readonly Color SpotGold = new("c9971c");
    private static readonly Color SpotPaper = new("fbe9b8");

    /// <summary>The spotlight threads of today: one per run, soonest first; a run that is on opens its event post.</summary>
    private static IEnumerable<ForumThread> SpotlightThreads(DateOnly today, string store) =>
        CareerRules.Spotlight(World, today).Select(r => r.Start <= today
            ? new ForumThread($"event:{r.Event.Id}", ThreadKind.Spotlight, SpotlightTitle(r.Event, r.Start, today), store, Event: r.Event, Start: r.Start)
            : new ForumThread($"spotlight:{r.Event.Id}:{r.Start.DayNumber}", ThreadKind.Spotlight, SpotlightTitle(r.Event, r.Start, today), store, Event: r.Event, Start: r.Start));

    private static string SpotlightTitle(EventSpec e, DateOnly start, DateOnly today)
    {
        if (start <= today)
            return e.Days > 1 ? Loc.T($"[ON NOW] {Loc.Content(e.Name)}, day {today.DayNumber - start.DayNumber + 1} of {e.Days}") : Loc.T($"[TODAY!] {Loc.Content(e.Name)}");
        return $"{Loc.Content(e.Name)}: {RunDates(e, start)}";
    }

    /// <summary>"Friday January 1 to Sunday January 3", "Saturday January 30 and Sunday January 31", or the one day.</summary>
    private static string RunDates(EventSpec e, DateOnly start)
    {
        var last = CareerRules.LastDay(e, start);
        return e.Days switch
        {
            <= 1 => Loc.T($"{start:dddd MMMM d}"),
            2 => Loc.T($"{start:dddd MMMM d} and {last:dddd MMMM d}"),
            _ => Loc.T($"{start:dddd MMMM d} to {last:dddd MMMM d}"),
        };
    }

    /// <summary>The badge: a countdown before the run, then the day of the run.</summary>
    private static string SpotlightBadge(EventSpec e, DateOnly start, DateOnly today)
    {
        int until = start.DayNumber - today.DayNumber;
        if (until <= 0) return e.Days > 1 ? Loc.T($"DAY {1 - until} / {e.Days}") : Loc.T("TODAY");
        return until == 1 ? Loc.T("TOMORROW") : Loc.T($"IN {until} DAYS");
    }

    /// <summary>The line under a spotlight row's title: the event's facts before it, the player's run while it is on.</summary>
    private static string SpotlightFacts(EventSpec e, DateOnly start, DateOnly today)
    {
        var last = CareerRules.LastDay(e, start);
        if (start <= today)
        {
            var facts = new List<string>();
            if (Career.CurrentEvent() is var (current, _, running) && current.Id == e.Id)
                facts.Add(running is null ? Loc.T("You're registered") : RunRecord(running));
            else if (CareerRules.Played(State, e, today)) facts.Add(Loc.T("You played it"));
            else if (e.Invitational && !CareerRules.IsQualified(State, e, today)) facts.Add(Loc.T("By invitation"));
            else facts.Add(Loc.T("You can still enter"));
            if (last > today) facts.Add(Loc.T($"ends {last:dddd MMMM d}"));
            return string.Join(" · ", facts);
        }
        var parts = new List<string>();
        if (e.Invitational) parts.Add(Loc.T("By invitation"));
        parts.Add(FormatName(e));
        parts.Add(e.PlayersMax > e.Players ? Loc.T($"{e.Players}–{e.PlayersMax} players") : Loc.T($"{e.Players} players"));
        if (e.Invitational)
            parts.Add(CareerRules.IsQualified(State, e, start) ? Loc.T("you're invited") : Loc.T("you aren't invited"));
        else
        {
            parts.Add(Loc.T($"entry {CareerRules.Money(e.Entry)}"));
            if (QualifyingPrize(e) is { } prize && World.Event(prize.Qualifies, start) is { } next)
                parts.Add(Loc.T($"{PlaceText(prize)}: invitation to the {LowerFirst(Loc.Content(next.Name))}"));
        }
        return string.Join(" · ", parts);
    }

    /// <summary>The player's record so far: "You're 3-1 after round 4" (draws when there are some).</summary>
    private static string RunRecord(LimitedEvent running)
    {
        int seat = running.HumanSeat, wins = 0, losses = 0, draws = 0, rounds = 0;
        foreach (var match in running.Rounds.SelectMany(r => r).Where(m => m.Done && m.Involves(seat)))
        {
            rounds++;
            int? other = match.Opponent(seat);
            if (other is null) wins++;
            else if (match.BothLost) losses++;
            else if (match.WinsOf(seat) > match.WinsOf(other.Value)) wins++;
            else if (match.WinsOf(seat) < match.WinsOf(other.Value)) losses++;
            else draws++;
        }
        if (rounds == 0) return Loc.T("You're registered, round 1 is next");
        return Loc.T($"You're {Score(wins, losses, draws)} after round {rounds}");
    }

    private static string Score(int wins, int losses, int draws) => draws > 0 ? $"{wins}-{losses}-{draws}" : $"{wins}-{losses}";

    private static string FormatName(EventSpec e) => e.Kind switch
    {
        CareerRules.Draft => Loc.T("Draft"),
        CareerRules.Commander => Loc.T("Commander"),
        _ => string.IsNullOrEmpty(e.Format) ? Loc.T("Constructed") : World.FormatOf(e).Name,
    };

    private static PrizeSpec? QualifyingPrize(EventSpec e) => e.Prizes.FirstOrDefault(p => p.Qualifies.Length > 0);

    private static string PlaceText(PrizeSpec p) => p.Place switch { 1 => Loc.T("1st place"), 2 => Loc.T("2nd place"), 3 => Loc.T("3rd place"), _ => Loc.T($"top {p.Place}") };

    private static string LowerFirst(string s) => s.Length > 0 ? char.ToLowerInvariant(s[0]) + s[1..] : s;

    /// <summary>A spotlight row: gold paper with a gold edge on the left, the circuit's shield, the title and its facts, and the badge.</summary>
    private Control SpotlightRow(ForumThread thread)
    {
        var today = CareerRules.DayOf(Career.Now);
        var e = thread.Event!;
        var start = thread.Start!.Value;
        var panel = new PanelContainer();
        var gradient = new Gradient();
        gradient.SetColor(0, SpotPaper);
        gradient.SetColor(1, Stock);
        gradient.SetOffset(1, 0.7f);
        var paper = new StyleBoxTexture { Texture = new GradientTexture2D { Gradient = gradient, Width = 256, Height = 4, FillTo = new Vector2(1, 0) } };
        paper.ContentMarginLeft = 0;
        panel.AddThemeStyleboxOverride("panel", paper);
        var line = new HBoxContainer();
        line.AddThemeConstantOverride("separation", 0);
        line.AddChild(new ColorRect { Color = SpotGold, CustomMinimumSize = new Vector2(6, 0) });

        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 12);
        row.AddChild(new CircuitShield { CustomMinimumSize = new Vector2(38, 42), SizeFlagsVertical = SizeFlags.ShrinkCenter });
        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        text.AddThemeConstantOverride("separation", 0);
        var title = CareerStyle.LinkButton(thread.Title, size: 22);
        title.AddThemeColorOverride("font_color", CareerStyle.TitleBar);
        title.Alignment = HorizontalAlignment.Left;
        title.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        title.Pressed += () => { _forumThread = thread.Id; ShowWebPage(); };
        text.AddChild(title);
        text.AddChild(CareerStyle.Text(SpotlightFacts(e, start, today), 15, CareerStyle.Ink, wrap: true));
        row.AddChild(text);
        var badge = new PanelContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        badge.AddThemeStyleboxOverride("panel", CareerStyle.Box(CareerStyle.TitleBar, SpotGold, 2, 6, 4));
        badge.AddChild(CareerStyle.Text(SpotlightBadge(e, start, today), 14, CareerStyle.Gold));
        row.AddChild(badge);
        line.AddChild(Padded(row, 8, 10));
        line.GetChild<Control>(1).SizeFlagsHorizontal = SizeFlags.ExpandFill;
        panel.AddChild(line);
        return panel;
    }

    /// <summary>The spotlight thread before its run: the callout and the event's details.</summary>
    private static void SpotlightPost(VBoxContainer body, EventSpec e, DateOnly start)
    {
        body.AddChild(SpotlightCallout(e, start));
        foreach (var detail in EventDetails(e, start)) body.AddChild(Bullet(detail, 0, 18, CareerStyle.Ink));
        body.AddChild(CareerStyle.Text(Loc.T($"Registration opens on {start:dddd MMMM d}."), 18, CareerStyle.InkDim));
    }

    /// <summary>
    /// The box the pinned post opens with: the run's name and dates, how it is played, what it qualifies for (or whether
    /// the player is invited), and the circuit it belongs to with this step marked.
    /// </summary>
    private static Control SpotlightCallout(EventSpec e, DateOnly start)
    {
        var today = CareerRules.DayOf(Career.Now);
        var box = new PanelContainer();
        var gradient = new Gradient();
        gradient.SetColor(0, SpotPaper);
        gradient.SetColor(1, new Color("fbf3dc"));
        var paper = new StyleBoxTexture { Texture = new GradientTexture2D { Gradient = gradient, Width = 4, Height = 64, FillTo = new Vector2(0, 1) } };
        paper.SetContentMarginAll(14);
        var frame = new PanelContainer();
        frame.AddThemeStyleboxOverride("panel", CareerStyle.Box(Colors.Transparent, SpotGold, 2, 8, 0));
        box.AddThemeStyleboxOverride("panel", paper);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 14);
        row.AddChild(new CircuitShield { CustomMinimumSize = new Vector2(52, 58), SizeFlagsVertical = SizeFlags.ShrinkBegin });
        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        text.AddThemeConstantOverride("separation", 4);
        var when = start < today ? Loc.T("On now") : start == today ? Loc.T("Today") : Loc.T("This week");
        text.AddChild(CareerStyle.Text($"{when}: {Loc.Content(e.Name)}", 24, CareerStyle.TitleBar));

        var how = new List<string>();
        how.Add(e.Days > 1 ? Loc.T($"{RunDates(e, start)}: play the rounds on any of these days.") : $"{RunDates(e, start)}.");
        var play = new List<string> { FormatName(e) };
        if (e.BestOf > 1) play.Add(Loc.T($"best of {e.BestOf}"));
        play.Add(e.Rounds > 0 ? Loc.T($"{e.Rounds} Swiss rounds") : Loc.T("Swiss rounds by attendance"));
        how.Add(string.Join(", ", play) + (e.TopCut > 0 ? ", " + Loc.T($"then a top {e.TopCut}") + "." : "."));
        if (!e.Invitational) how.Add(Loc.T($"Entry {CareerRules.Money(e.Entry)}."));
        text.AddChild(CareerStyle.Text(string.Join(" ", how), 16, CareerStyle.Ink, wrap: true));

        if (e.Invitational)
            text.AddChild(CareerStyle.Text(CareerRules.IsQualified(State, e, start) ? Loc.T("You're invited.") : Loc.T("By invitation: only players invited by a qualifier may enter."),
                16, CareerRules.IsQualified(State, e, start) ? CareerStyle.Good : CareerStyle.InkDim, wrap: true));
        else if (QualifyingPrize(e) is { } first && World.Event(first.Qualifies, start) is { } next)
        {
            var places = e.Prizes.Where(p => p.Qualifies == first.Qualifies).ToList();
            var who = PlaceText(places[0]) + string.Concat(places.Skip(1).Select(p =>
                p.MinPlayers > 0 ? " " + Loc.T($"(and {PlaceText(p)} with {p.MinPlayers}+ players)") : " " + Loc.T($"(and {PlaceText(p)})")));
            var nextDay = CareerRules.NextStart(World, next.Id, CareerRules.LastDay(e, start));
            text.AddChild(CareerStyle.Text(nextDay is { } d ? Loc.T($"{who}: an invitation to the {LowerFirst(Loc.Content(next.Name))}, {d:dddd MMMM d}.") : Loc.T($"{who}: an invitation to the {LowerFirst(Loc.Content(next.Name))}."), 16, CareerStyle.Good, wrap: true));
        }
        text.AddChild(CircuitChain(e, start));
        row.AddChild(text);
        box.AddChild(row);
        frame.AddChild(box);
        return frame;
    }

    /// <summary>"The circuit: qualifier › championship › …", this event's step marked, then the steps still to come.</summary>
    private static Control CircuitChain(EventSpec e, DateOnly day)
    {
        var steps = World.Events(day).Where(x => x.Circuit).ToList();
        var leadsTo = steps.ToDictionary(x => x.Id, x => QualifyingPrize(x)?.Qualifies ?? "");
        var first = steps.FirstOrDefault(x => !leadsTo.ContainsValue(x.Id)) ?? e;
        var chain = new List<EventSpec>();
        for (var step = first; step is not null && !chain.Contains(step); step = steps.FirstOrDefault(x => x.Id == leadsTo.GetValueOrDefault(step.Id)))
            chain.Add(step);
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", 6);
        flow.AddChild(CareerStyle.Text(Loc.T("The circuit:"), 14, CareerStyle.InkDim));
        var names = chain.Select(x => (Name: Loc.Content(x.Name), Current: x.Id == e.Id)).Concat(World.Content.Forum.CircuitComingSoon.Select(n => (Loc.T($"{Loc.Content(n)} (coming soon)"), false))).ToList();
        for (int i = 0; i < names.Count; i++)
        {
            if (i > 0) flow.AddChild(CareerStyle.Text("›", 14, CareerStyle.InkDim));
            var label = CareerStyle.Text(names[i].Item1, 14, names[i].Item2 ? CareerStyle.TitleBar : CareerStyle.InkDim);
            if (names[i].Item2)
            {
                var marked = new VBoxContainer();
                marked.AddThemeConstantOverride("separation", 0);
                marked.AddChild(label);
                marked.AddChild(new ColorRect { Color = CareerStyle.TitleBar, CustomMinimumSize = new Vector2(0, 1) });
                flow.AddChild(marked);
            }
            else flow.AddChild(label);
        }
        return flow;
    }

    /// <summary>The circuit's shield: navy with a gold edge and a rounded point, a gold star in the middle.</summary>
    private sealed partial class CircuitShield : Control
    {
        public override void _Draw()
        {
            var size = Size;
            float w = size.X, h = size.Y, r = w / 2;
            var outline = new List<Vector2> { new(0, 0), new(w, 0), new(w, h - r) };
            for (int i = 1; i < 16; i++)
            {
                float a = Mathf.Pi * i / 16;
                outline.Add(new Vector2(r + r * Mathf.Cos(a), h - r + r * Mathf.Sin(a)));
            }
            outline.Add(new Vector2(0, h - r));
            var points = outline.ToArray();
            DrawColoredPolygon(points, CareerStyle.TitleBar);
            DrawPolyline(points.Append(points[0]).ToArray(), SpotGold, 2, true);
            var center = new Vector2(r, (h - r) * 0.5f + r * 0.45f);
            float outer = w * 0.27f, inner = outer * 0.42f;
            var star = new Vector2[10];
            for (int i = 0; i < 10; i++)
            {
                float a = -Mathf.Pi / 2 + Mathf.Pi * i / 5;
                float len = i % 2 == 0 ? outer : inner;
                star[i] = center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * len;
            }
            DrawColoredPolygon(star, CareerStyle.Gold);
        }
    }

    /// <summary>A small gold star, the week list's bullet for a circuit event.</summary>
    private sealed partial class CircuitStar : Control
    {
        public override void _Draw()
        {
            var center = Size / 2;
            float outer = Mathf.Min(Size.X, Size.Y) / 2, inner = outer * 0.42f;
            var star = new Vector2[10];
            for (int i = 0; i < 10; i++)
            {
                float a = -Mathf.Pi / 2 + Mathf.Pi * i / 5;
                star[i] = center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (i % 2 == 0 ? outer : inner);
            }
            DrawColoredPolygon(star, SpotGold);
        }
    }
}
