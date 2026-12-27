// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games.Table;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// The table of a game whose players fight over places (<see cref="TableView.Lanes"/>): each is a lane across the table,
/// with this seat's cards on its left, the opponent's on its right and the place itself in the middle. The players are in
/// the left column, the hand along the bottom.
/// </summary>
public partial class TableBoard
{
    /// <summary>A lane's middle: its card, and beside it its name and how it goes there.</summary>
    private sealed class LaneParts
    {
        public readonly Panel Lane = new() { MouseFilter = MouseFilterEnum.Ignore };
        public readonly Button Box = new() { FocusMode = FocusModeEnum.None, ClipText = true };
        public readonly CardNode Card = new();
        public readonly VBoxContainer Column = new() { MouseFilter = MouseFilterEnum.Ignore, AnchorRight = 1, AnchorBottom = 1, OffsetTop = 6, OffsetRight = -8, OffsetBottom = -6 };
        public readonly Label Title = BoardStyle.MakeTitle("", 20);
        public readonly Label Text = BoardStyle.MakeLabel("", 13);
    }

    private readonly List<LaneParts> _lanes = new();

    /// <summary>The card a lane is shown by, when it has this id.</summary>
    private CardNode? LaneCard(int id)
    {
        for (int i = 0; id >= 0 && i < _view.Lanes.Count && i < _lanes.Count; i++) if (_view.Lanes[i].Card.Id == id) return _lanes[i].Card;
        return null;
    }

    private LaneParts MakeLane(int which)
    {
        var parts = new LaneParts();
        foreach (var label in new[] { parts.Title, parts.Text })
        {
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.MouseFilter = MouseFilterEnum.Ignore;
            parts.Column.AddChild(label);
        }
        parts.Box.AddChild(parts.Column);
        parts.Box.Pressed += () => PickLane(which);
        parts.Card.Clicked += node => { if (!PickLane(which)) Pick(node.Id); };
        parts.Card.HoverStarted += HoverStarted;
        parts.Card.HoverEnded += HoverEnded;
        foreach (var part in new Control[] { parts.Lane, parts.Box, parts.Card }) AddToTable(part);
        PadFocus.Reachable(parts.Card);
        return parts;
    }

    /// <summary>A lane was clicked: whether the question takes it.</summary>
    private bool PickLane(int which)
    {
        if (_session?.Question is null || _view.Ask?.Lanes.FirstOrDefault(l => l.Lane == which) is not { } choice) return false;
        Answer(choice.Answer);
        return true;
    }

    private void DrawLanes(HashSet<int> choices, HashSet<int> seen)
    {
        float w = Size.X, h = Size.Y, pad = h * 0.01f, left = w * 0.155f, right = w - 78;
        float top = h * 0.075f, height = h * 0.675f / _view.Lanes.Count;
        // Fewer lanes than three don't make the cards bigger than the hand's.
        var card = CardSize(Math.Min(height, h * 0.225f) - 2 * pad);
        var place = CardSize(Math.Min(height, h * 0.225f) - 4 * pad);
        float middle = left + (right - left) / 2, box = place.X + 3 * pad + w * 0.075f;
        int me = _session!.Seat, unseen = 0;
        var open = _view.Ask?.Lanes.Select(l => l.Lane).ToHashSet() ?? new HashSet<int>();
        Placed Numbered(TableCard c) => new(c.Id >= 0 ? c.Id : -5000 - unseen++, c);

        while (_lanes.Count < _view.Lanes.Count) _lanes.Add(MakeLane(_lanes.Count));
        for (int i = 0; i < _view.Lanes.Count; i++)
        {
            var (lane, parts) = (_view.Lanes[i], _lanes[i]);
            float y = top + i * height, inner = y + (height - card.Y) / 2;
            bool chosen = open.Contains(i);
            parts.Lane.Position = new Vector2(left, y + pad / 2);
            parts.Lane.Size = new Vector2(right - left, height - pad);
            parts.Lane.AddThemeStyleboxOverride("panel", BoardStyle.Box(new Color(1, 1, 1, i % 2 == 0 ? 0.035f : 0.06f), 8));
            parts.Box.Position = new Vector2(middle - box / 2, inner);
            parts.Box.Size = new Vector2(box, card.Y);
            var frame = BoardStyle.Box(BoardStyle.Panel, 8, chosen ? BoardStyle.Playable : lane.Holder < 0 ? BoardStyle.PanelBorder : BoardStyle.PlayerColor(lane.Holder), chosen ? 3 : 2);
            foreach (var state in new[] { "normal", "hover", "pressed", "focus", "disabled" }) parts.Box.AddThemeStyleboxOverride(state, frame);
            parts.Box.Disabled = !chosen;
            parts.Card.Setup(TableFaces.Of(lane.Card, lane.Card.Id >= 0 ? lane.Card.Id : -4000 - i), showCostPips: false);
            parts.Card.Position = new Vector2(middle - box / 2 + pad, inner + pad);
            parts.Card.Size = place;
            parts.Card.SetHighlight(chosen ? CardHighlight.Playable : CardHighlight.None);
            parts.Column.OffsetLeft = place.X + 2 * pad;
            parts.Title.Text = lane.Name;
            parts.Title.AddThemeFontSizeOverride("font_size", (int)(h * 0.019f));
            parts.Text.Text = string.Join("\n", lane.Lines);
            parts.Text.AddThemeFontSizeOverride("font_size", (int)(h * 0.0135f));

            DrawRow(lane.Sides[me].Select(Numbered).ToList(), card, inner, left + pad, middle - box / 2 - pad, me, seen, fromRight: true);
            DrawRow(lane.Sides[1 - me].Select(Numbered).ToList(), card, inner, middle + box / 2 + pad, right - pad, 1 - me, seen);
        }

        DrawMoment(left, h * 0.02f);
        for (int seat = 0; seat < 2; seat++) DrawColumn(seat, left, right, middle + box, choices, seen, Numbered);
    }

    /// <summary>A player in the left column, the opponent above; their hand along their edge of the table.</summary>
    /// <param name="hidden">Where the backs of the opponent's hand begin.</param>
    private void DrawColumn(int seat, float left, float right, float hidden, HashSet<int> choices, HashSet<int> seen, Func<TableCard, Placed> numbered)
    {
        float h = Size.Y, pad = h * 0.01f, x = 2 * pad, column = left - 3 * pad;
        var (side, player) = (_sides[seat], _view.Sides[seat]);
        bool own = seat == _session!.Seat;
        float top = own ? h * 0.5f : pad;
        side.Mat.Visible = side.Shade.Visible = side.Rule.Visible = false;
        side.Name.Text = player.Name;
        side.Name.AddThemeFontSizeOverride("font_size", (int)(h * 0.024f));
        side.Name.AddThemeColorOverride("font_color", _view.Active == seat ? BoardStyle.ActiveBorder : BoardStyle.Text);
        side.Name.Position = new Vector2(x, top);
        side.Name.Size = new Vector2(column, h * 0.035f);
        side.Score.Text = player.Score;
        side.Score.TooltipText = player.ScoreName;
        side.Score.AddThemeFontSizeOverride("font_size", (int)(h * 0.05f));
        Center(side.Score, new Rect2(x, top + h * 0.038f, column, h * 0.055f));
        side.Points.Text = string.Join("\n", player.Counters);
        side.Points.AddThemeFontSizeOverride("font_size", (int)Math.Max(12, h * 0.0145f));
        side.Points.Position = new Vector2(x, top + h * 0.1f);
        side.Points.Size = new Vector2(column, 0);
        side.Note.Text = _seatNotes[seat] ?? "";
        side.Note.Position = new Vector2(left + pad, own ? h * 0.752f : h * 0.05f);
        side.Note.Size = new Vector2((right - left) * 0.4f, 0);

        var pile = CardSize(h * 0.1f);
        float piles = own ? h - 2 * pad - pile.Y : h * 0.325f;
        int count = 0;
        foreach (var zone in player.Zones.Where(z => z.Place == TablePlace.Piles))
        {
            var node = PileOf(seat, zone);
            node.SetCardSize(pile);
            node.LabelBelow = !own;
            node.Position = new Vector2(x + count * 1.25f * pile.X, piles);
            if (count++ == 0) side.Source = new Rect2(node.Position, pile);
            FillPile(node, zone, choices);
        }

        // What is always at hand, small and in sight.
        var small = CardSize(Math.Min(h * 0.1f, (column - 3 * pad) / 4 * BoardStyle.HandCardSize.Y / BoardStyle.HandCardSize.X));
        DrawRow(player.Zones.Where(z => z.Place == TablePlace.Front).SelectMany(z => z.Cards).Select(numbered).ToList(), small, own ? h * 0.735f : h * 0.207f, x, x + column, seat, seen);

        float aside = x;
        foreach (var zone in player.Zones.Where(z => z.Place == TablePlace.Aside))
        {
            var button = AsideOf(seat, zone);
            int within = Math.Max(zone.Count, zone.Cards.Count);
            button.Visible = within > 0;
            button.Text = $"{zone.Title} ({within})";
            button.Size = new Vector2(small.X, 28);
            button.Position = new Vector2(aside, own ? h * 0.7f : h * 0.287f);
            if (within > 0) aside += button.GetCombinedMinimumSize().X + 8;
        }

        var hand = player.Zones.Where(z => z.Place == TablePlace.Hand).ToList();
        var held = hand.SelectMany(z => z.Cards).ToList();
        if (held.Count > 0 || own) DrawRow(held.Select(numbered).ToList(), CardSize(h * 0.235f), h - pad - h * 0.235f, left + pad, HandRight(right), seat, seen);
        if (!own) DrawHiddenHand(held.Count > 0 ? 0 : hand.Sum(z => z.Count), CardSize(h * 0.15f), hidden, right - StackWidth);
    }
}
