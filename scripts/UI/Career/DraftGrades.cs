// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Limited;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Career;

/// <summary>The set's draft statistics as the player sees them in career drafts: a grade at each card's foot and the module's credit line.</summary>
public static class DraftGrades
{
    /// <summary>The statistics of the event's set when the player may see them, else null.</summary>
    public static DraftRatings? ForPlayer(LimitedService service) => service.RatingsForPlayer ? service.Ratings : null;

    /// <summary>A dark strip across the foot of a card tile, with a short text.</summary>
    public static void Strip(Control tile, string text, Color color)
    {
        var strip = new PanelContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore, AnchorTop = 1, AnchorBottom = 1, AnchorRight = 1,
            OffsetLeft = 4, OffsetRight = -4, OffsetBottom = -4, GrowVertical = Control.GrowDirection.Begin,
        };
        strip.AddThemeStyleboxOverride("panel", CareerStyle.Box(new Color(0.07f, 0.08f, 0.1f, 0.88f), null, 0, 8, 3));
        var label = CareerStyle.Text(text, 15, color);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        strip.AddChild(label);
        tile.AddChild(strip);
    }

    /// <summary>Marks a card tile with its grade and win rate (or its place in the set's pick order), and explains them in the card's tooltip (unless the screen shows <see cref="Facts"/>).</summary>
    public static void Mark(Control tile, Control card, DraftRatings ratings, string name, bool tooltip = true)
    {
        if (ratings.Stats(name) is not { } stats) return;
        var grade = ratings.Grade(name);
        var text = grade is null ? "–" : stats.InHandWinRate is { } rate ? $"{grade} · {rate.ToString("P1", Loc.Culture)}" : stats.Rank is { } place ? $"{grade} · #{place}" : grade;
        Strip(tile, text, GradeColor(grade));
        if (!tooltip) return;
        var lines = new List<string>();
        if (stats.InHandWinRate is { } wr)
            lines.Add(Loc.T($"Grade {grade ?? "–"}: in hand it won {wr:P1} of {stats.Games:N0} games (the set's average is {ratings.Mean:P1}).")
                      + (grade is null ? " " + Loc.T("Too few games for a grade.") : ""));
        else if (stats.Rank is { } rank) lines.Add(Loc.T($"Grade {grade}: number {rank} of {ratings.Ranked} in the set's pick order, best first (an opinion, not results)."));
        if (stats.TakenAt is { } at) lines.Add(Loc.T($"Usually taken around pick {at:0.#} of a booster."));
        card.TooltipText = (card.TooltipText.Length > 0 ? card.TooltipText + "\n" : "") + string.Join("\n", lines);
    }

    /// <summary>
    /// A card's grade and what it comes from, for the strip under the card shown large: the grade beside the win rate and
    /// the set's average (or the place in the set's pick order), and when it is usually taken. Null without statistics.
    /// </summary>
    public static Control? Facts(DraftRatings ratings, string name)
    {
        if (ratings.Stats(name) is not { } stats) return null;
        var grade = ratings.Grade(name);
        var lines = new List<string>();
        if (stats.InHandWinRate is { } rate)
        {
            lines.Add(Loc.T($"Wins {rate:P1} when in hand"));
            lines.Add(grade is null ? Loc.T("Too few games for a grade") : Loc.T($"Set average: {ratings.Mean:P1}"));
        }
        else if (stats.Rank is { } rank)
        {
            lines.Add(Loc.T($"Number {rank} of {ratings.Ranked}"));
            lines.Add(Loc.T("in the set's pick order"));
        }
        if (stats.TakenAt is { } at) lines.Add(Loc.T($"Usually picked {new Ordinal((int)Math.Round(at))}"));
        if (lines.Count == 0) return null;

        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 12);
        var letter = CareerStyle.Text(grade ?? "–", 40, GradeColor(grade));
        letter.CustomMinimumSize = new Vector2(52, 0);
        letter.HorizontalAlignment = HorizontalAlignment.Center;
        letter.VerticalAlignment = VerticalAlignment.Center;
        letter.SizeFlagsVertical = Control.SizeFlags.Fill;
        row.AddChild(letter);
        row.AddChild(new ColorRect { Color = CareerStyle.Gold with { A = 0.5f }, CustomMinimumSize = new Vector2(2, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
        var text = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        text.AddThemeConstantOverride("separation", 4);
        for (int i = 0; i < lines.Count; i++)
            text.AddChild(CareerStyle.Text(lines[i], 16, i == 0 ? CareerStyle.Paper : CareerStyle.Chrome.Darkened(0.1f)));
        row.AddChild(text);
        return row;
    }

    private static Color GradeColor(string? grade) => grade?[0] switch
    {
        'A' => new Color("7be08a"),
        'B' => new Color("c5e87a"),
        'C' => new Color("f2e6c4"),
        'D' => new Color("f0a35a"),
        'F' => new Color("ef6a5a"),
        _ => new Color(1, 1, 1, 0.6f),
    };

    /// <summary>The module's credit line for the statistics, to show wherever the grades are.</summary>
    public static Label Credit(DraftRatings ratings, Color color) => CareerStyle.Text(Loc.Content(ratings.Credit), 14, color, wrap: true);
}
