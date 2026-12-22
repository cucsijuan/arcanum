// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// The "Stats" view: the main deck's curve by color, the colored symbols its spells ask for against the lands that
/// make each color, its card types (beside the community's average deck when suggestions are loaded), the odds of
/// lands in the opening hand and of a land each turn (playing first or second), its price, a sample hand (draw,
/// mulligan with cards put on the bottom) and the format's problems. On a handheld screen six panels show, the sample
/// hand opening over them (X).
/// </summary>
public partial class DeckBuilder
{
    private static readonly Dictionary<string, Color> CurveColors = new()
    {
        ["W"] = new("e9dfb8"), ["U"] = new("4f8fd4"), ["B"] = new("9a8aa6"), ["R"] = new("e0694c"), ["G"] = new("4fb06a"),
        ["M"] = new("d9ad45"), ["C"] = new("9a9ba3"),
    };

    private readonly VBoxContainer _statsGrid = new();
    private bool _onThePlay = true;

    // The sample hand: the library left after drawing, the hand, and the cards still to put on the bottom after mulligans.
    private readonly List<DeckEntry> _library = new();
    private readonly List<DeckEntry> _hand = new();
    private int _mulligans, _toBottom;
    private readonly Random _shuffle = new();
    private VBoxContainer? _handBox;
    private Control? _handOverlay;

    private void BuildStatsView(Control view)
    {
        _statsGrid.SetAnchorsPreset(LayoutPreset.FullRect);
        _statsGrid.AddThemeConstantOverride("separation", _compact ? 12 : Px(16));
        view.AddChild(_statsGrid);
    }

    /// <summary>
    /// The panels in rows of three, as the mockups lay them out: curve, colors, types; opening hand, a land each turn,
    /// price; the sample hand (two columns wide) and the validation. A handheld screen shows the first two rows (the
    /// sample hand opens over them).
    /// </summary>
    private void RefreshStats()
    {
        if (App.Instance.Cards is null || App.Instance.Formats.Count == 0) return;
        _statsStale = false;
        RoundStyle.Clear(_statsGrid);
        // Commander-style decks play their commander from the command zone: the curve and types count it, the draws don't.
        var all = DeckSummaries.StatCards(_deck.Commander.Concat(_deck.Main), Cards);
        var main = DeckSummaries.StatCards(_deck.Main, Cards);
        HBoxContainer Row(float share)
        {
            var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsStretchRatio = share };
            row.AddThemeConstantOverride("separation", _compact ? 12 : Px(16));
            _statsGrid.AddChild(row);
            return row;
        }
        var first = Row(1);
        first.AddChild(CurvePanel(all));
        first.AddChild(ColorsPanel(all));
        first.AddChild(TypesPanel(all));
        var second = Row(1);
        second.AddChild(OpeningHandPanel(main));
        second.AddChild(LandDropsPanel(main));
        second.AddChild(PricePanel());
        if (!_compact)
        {
            var third = Row(0.9f);
            var hand = SampleHandPanel();
            hand.SizeFlagsStretchRatio = 2;
            third.AddChild(hand);
            third.AddChild(ValidationPanel());
            // Two columns of three, with the gap between them.
            // Two columns of three, with the gap between them.
            Callable.From(() =>
            {
                if (IsInstanceValid(hand) && IsInstanceValid(first)) hand.CustomMinimumSize = new Vector2(first.GetChild<Control>(0).Size.X * 2 + Px(16), 0);
            }).CallDeferred();
        }
        if (_handBox is not null) ShowHand();
    }

    // The stats keep to the screen's height: their text grows less than the rest of the full layout.
    private int TitleSize => _compact ? 20 : 25;
    private int TextSize => _compact ? 14 : 16;
    private int SmallSize => _compact ? 12 : 13;

    /// <summary>A stats panel: its title (and what shows at its right), then its content.</summary>
    private PanelContainer StatsPanel(string title, Control? right, out VBoxContainer content, int gap = 10)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", _compact ? gap - 4 : gap - 2);
        var head = new HBoxContainer();
        var name = RoundStyle.Title(title.ToUpperInvariant(), TitleSize);
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.AddThemeConstantOverride("line_spacing", -Mathf.RoundToInt(TitleSize * 0.75f));
        if (RoundStyle.TitleFont is { } font) name.AddThemeFontOverride("font", new FontVariation { BaseFont = font, SpacingGlyph = Mathf.RoundToInt(TitleSize * 0.07f) });
        head.AddChild(name);
        if (right is not null)
        {
            right.SizeFlagsVertical = SizeFlags.ShrinkBegin;
            head.AddChild(right);
        }
        box.AddChild(head);
        content = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", _compact ? gap - 4 : gap - 2);
        box.AddChild(content);
        var panel = RoundStyle.Framed(box, _compact ? 10 : 14);
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;
        return panel;
    }

    private Label Dim(string text, int size = 0)
    {
        var label = RoundStyle.Label(text, size > 0 ? size : TextSize, RoundStyle.Dim);
        label.VerticalAlignment = VerticalAlignment.Center;
        return label;
    }

    private Label Strong(string text, Color? color = null, int size = 0)
    {
        var label = RoundStyle.Label(text, size > 0 ? size : TextSize, color ?? RoundStyle.Text);
        if (RoundStyle.BoldFont is { } bold) label.AddThemeFontOverride("font", bold);
        return label;
    }

    /// <summary>A horizontal bar <paramref name="fraction"/> full.</summary>
    private Control Bar(double fraction, Color color, float height, Color? to = null)
    {
        var track = new Panel { CustomMinimumSize = new Vector2(0, height), SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        int r = Mathf.RoundToInt(height / 2);
        var back = new StyleBoxFlat { BgColor = new Color("241a36"), AntiAliasing = true };
        back.SetCornerRadiusAll(r);
        track.AddThemeStyleboxOverride("panel", back);
        var fill = RoundBar.Solid(color, r, r);
        fill.To = to ?? color;
        fill.AnchorBottom = 1;
        fill.AnchorRight = (float)Math.Clamp(fraction, 0, 1);
        track.AddChild(fill);
        return track;
    }

    private static string Percent(double p) => (p * 100).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " %";

    // ---------------------------------------------------------------- curve, colors, types

    /// <summary>A column chart: each column's value over its bar(s), its key under it.</summary>
    private Control Columns(int count, Func<int, (string Value, (Color Color, float Height)[] Parts, string Key, string Tip)> column)
    {
        var columns = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", _compact ? 8 : Px(10));
        for (int i = 0; i < count; i++)
        {
            var (value, parts, key, tip) = column(i);
            var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.End, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = tip, MouseFilter = MouseFilterEnum.Pass };
            box.AddThemeConstantOverride("separation", 0);
            var label = Strong(value, null, _compact ? 11 : Px(11));
            label.HorizontalAlignment = HorizontalAlignment.Center;
            box.AddChild(label);
            box.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4), MouseFilter = MouseFilterEnum.Ignore });
            // The column's top part has the rounded top.
            bool first = true;
            foreach (var (color, height) in parts)
            {
                var part = RoundBar.Solid(color, first && height > 0 ? (_compact ? 4 : Px(4)) : 0);
                part.CustomMinimumSize = new Vector2(0, height);
                box.AddChild(part);
                if (height > 0) first = false;
            }
            box.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4), MouseFilter = MouseFilterEnum.Ignore });
            var name = Dim(key, _compact ? 11 : Px(11));
            name.HorizontalAlignment = HorizontalAlignment.Center;
            box.AddChild(name);
            columns.AddChild(box);
        }
        return columns;
    }

    /// <summary>The tallest bar of a panel's chart.</summary>
    private float ChartHeight => _compact ? 66 : 84;

    private Control CurvePanel(List<StatCard> cards)
    {
        var panel = StatsPanel(Loc.T("Mana curve"), Dim(Loc.T($"Average {DeckStatistics.AverageManaValue(cards):0.00} · without lands")), out var content);
        var curve = DeckStatistics.Curve(cards);
        int max = Math.Max(1, curve.Max(b => b.Values.Sum()));
        var order = DeckStatistics.ColorOrder.Append("M").Append("C").ToArray();
        content.AddChild(Columns(curve.Count, i =>
        {
            int n = curve[i].Values.Sum();
            // Stacked by color, the first color on top.
            var parts = order.Where(k => curve[i].GetValueOrDefault(k) > 0).Select(k => (CurveColors[k], ChartHeight * curve[i][k] / max)).ToArray();
            string key = i == DeckStatistics.CurveTop ? "7+" : i.ToString();
            string tip = (i == DeckStatistics.CurveTop ? Loc.T($"Mana value {i} or more") : Loc.T($"Mana value {i}")) + ": " +
                         (n == 0 ? Loc.T("none") : string.Join(", ", order.Where(k => curve[i].ContainsKey(k)).Select(k => $"{curve[i][k]} {CardWords.Color(k).ToLowerInvariant()}")));
            return (n.ToString(), parts, key, tip);
        }));
        var legend = new HBoxContainer();
        legend.AddThemeConstantOverride("separation", _compact ? 14 : Px(14));
        foreach (var key in order.Where(k => curve.Any(b => b.ContainsKey(k))))
        {
            var item = new HBoxContainer();
            item.AddThemeConstantOverride("separation", 4);
            item.AddChild(new ColorRect { Color = CurveColors[key], CustomMinimumSize = new Vector2(SmallSize - 3, SmallSize - 3), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            item.AddChild(Dim(CardWords.Color(key), _compact ? 11 : Px(11)));
            legend.AddChild(item);
        }
        content.AddChild(legend);
        return panel;
    }

    private Control ColorsPanel(List<StatCard> cards)
    {
        var panel = StatsPanel(Loc.T("Colors: what they ask for vs. what your lands make"), null, out var content, 8);
        var demand = DeckStatistics.ColorDemand(cards);
        var sources = DeckStatistics.ColorSources(cards);
        var colors = DeckStatistics.ColorOrder.Where(c => demand.ContainsKey(c) || sources.ContainsKey(c)).ToList();
        int max = Math.Max(1, colors.Select(c => Math.Max(demand.GetValueOrDefault(c), sources.GetValueOrDefault(c))).DefaultIfEmpty(1).Max());
        foreach (var color in colors)
        {
            int asks = demand.GetValueOrDefault(color), makes = sources.GetValueOrDefault(color);
            var item = new VBoxContainer();
            item.AddThemeConstantOverride("separation", _compact ? 4 : Px(5));
            var head = new HBoxContainer();
            var name = Strong(CardWords.Color(color));
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            head.AddChild(name);
            head.AddChild(Dim(Loc.N(asks, $"{asks} symbol", $"{asks} symbols") + " · " + Loc.N(makes, $"{makes} source", $"{makes} sources")));
            item.AddChild(head);
            item.AddChild(Bar((double)asks / max, CurveColors[color], _compact ? 9 : Px(10)));
            item.AddChild(Bar((double)makes / max, CurveColors[color].Darkened(0.35f), _compact ? 9 : Px(10)));
            content.AddChild(item);
        }
        if (colors.Count == 0) content.AddChild(Dim(Loc.T("No colored mana symbols or colored lands yet.")));
        else
        {
            var note = Dim(Loc.T("Top bar: the cards' costs. Below: the lands that make that color."), SmallSize);
            RoundStyle.Wrap(note);
            content.AddChild(note);
        }
        return panel;
    }

    private Control TypesPanel(List<StatCard> cards)
    {
        var average = _insights?.AverageTypes;
        bool community = average is { Count: > 0 };
        var panel = StatsPanel(Loc.T("Types"), community ? Dim(Loc.T("vs. the community's average")) : null, out var content, 9);
        var types = DeckStatistics.Types(cards);
        int max = Math.Max(1, Math.Max(types.Values.DefaultIfEmpty(1).Max(), community ? average!.Values.DefaultIfEmpty(1).Max() : 1));
        foreach (var group in DeckSummaries.GroupOrder.Where(types.ContainsKey))
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", _compact ? 10 : Px(10));
            var name = RoundStyle.Label(CardWords.Group(group), TextSize, RoundStyle.Text);
            name.CustomMinimumSize = new Vector2(_compact ? 110 : Px(110), 0);
            row.AddChild(name);
            var bar = Bar((double)types[group] / max, new Color("f5d98f"), _compact ? 12 : Px(12));
            bar.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(bar);
            var count = Strong(types[group].ToString());
            count.CustomMinimumSize = new Vector2(_compact ? 26 : Px(26), 0);
            count.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(count);
            if (community)
            {
                var key = CommunityTypes.FirstOrDefault(t => t.Group == group).Key;
                var avg = Dim(key is not null && average!.TryGetValue(key, out var a) ? a.ToString() : "–");
                avg.CustomMinimumSize = new Vector2(_compact ? 34 : Px(34), 0);
                avg.HorizontalAlignment = HorizontalAlignment.Right;
                row.AddChild(avg);
            }
            content.AddChild(row);
        }
        if (types.Count == 0) content.AddChild(Dim(Loc.T("The deck is empty.")));
        return panel;
    }

    // ---------------------------------------------------------------- odds

    private Control OpeningHandPanel(List<StatCard> cards)
    {
        int size = cards.Sum(c => c.Count), lands = cards.Where(c => c.IsLand).Sum(c => c.Count);
        const int hand = 7;
        double keepable = Enumerable.Range(2, 4).Sum(k => DeckStatistics.Exactly(size, lands, hand, k));
        var panel = StatsPanel(Loc.T("Lands in the opening hand"), size < hand ? null : Strong(Loc.T($"{Percent(keepable)} with 2–5"), new Color("7fe0a0")), out var content);
        if (size < hand)
        {
            content.AddChild(Dim(Loc.T($"The main deck needs at least {hand} cards.")));
            return panel;
        }
        var odds = Enumerable.Range(0, hand + 1).Select(k => DeckStatistics.Exactly(size, lands, hand, k)).ToList();
        double max = Math.Max(0.01, odds.Max());
        content.AddChild(Columns(hand + 1, k =>
        {
            var color = k is >= 2 and <= 5 ? new Color("f5d98f") : k == 1 ? new Color("5b5468") : new Color("4a4357");
            string value = (odds[k] * 100).ToString(odds[k] < 0.1 ? "0.0" : "0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
            return (value, new[] { (color, Math.Max(3f, (float)(ChartHeight * odds[k] / max))) }, k.ToString(),
                Loc.N(k, $"Exactly {k} land in the opening hand: {Percent(odds[k])}", $"Exactly {k} lands in the opening hand: {Percent(odds[k])}"));
        }));
        content.AddChild(Dim(Loc.N(lands, $"{hand} cards of {size}, with {lands} land", $"{hand} cards of {size}, with {lands} lands"), SmallSize));
        return panel;
    }

    private Control LandDropsPanel(List<StatCard> cards)
    {
        int size = cards.Sum(c => c.Count), lands = cards.Where(c => c.IsLand).Sum(c => c.Count);
        var order = MenuKit.Options(new[] { Loc.T("playing first"), Loc.T("playing second") });
        RoundStyle.StyleOption(order, TextSize);
        order.Flat = true;
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" }) order.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        order.AddThemeColorOverride("font_color", RoundStyle.Dim);
        order.CustomMinimumSize = new Vector2(_compact ? 132 : 160, 0);
        // Grey text with a small arrow, as a link: no box, no arrow icon; focus turns the text gold.
        order.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        order.AddThemeIconOverride("arrow", new ImageTexture());
        foreach (var state in new[] { "font_hover_color", "font_pressed_color", "font_hover_pressed_color" }) order.AddThemeColorOverride(state, RoundStyle.Text);
        order.AddThemeColorOverride("font_focus_color", RoundStyle.Gold);
        order.Alignment = HorizontalAlignment.Right;
        order.ClipText = false;
        order.Selected = _onThePlay ? 0 : 1;
        order.Text += " ▾";
        order.ItemSelected += i => SetOnThePlay(i == 0);
        order.TooltipText = Loc.T("Playing first skips the first draw");
        var panel = StatsPanel(Loc.T("Land chances by turn"), order, out var content, 9);
        if (size == 0) return panel;
        for (int turn = 1; turn <= 5; turn++)
        {
            double p = DeckStatistics.LandDrops(size, lands, turn, _onThePlay);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", _compact ? 10 : Px(10));
            var label = RoundStyle.Label(Loc.N(turn, $"{turn} land by turn {turn}", $"{turn} lands by turn {turn}"), TextSize, RoundStyle.Text);
            label.CustomMinimumSize = new Vector2(_compact ? 150 : Px(150), 0);
            row.AddChild(label);
            var bar = Bar(p, new Color("5c2e87"), _compact ? 12 : Px(12), new Color("9a6ad0"));
            bar.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(bar);
            var value = Strong(Percent(p));
            value.CustomMinimumSize = new Vector2(_compact ? 60 : Px(56), 0);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(value);
            content.AddChild(row);
        }
        return panel;
    }

    private void SetOnThePlay(bool onThePlay)
    {
        _onThePlay = onThePlay;
        RefreshStats();
        UpdateHints();
    }

    // ---------------------------------------------------------------- price, validation

    private Control PricePanel()
    {
        double SectionPrice(List<DeckEntry> section, out int unpriced)
        {
            double total = 0;
            int missing = 0;
            foreach (var e in section)
            {
                if (Cards.Find(e.Name) is { } c && PriceOf(c, e.Set, e.Number, e.Foil) is { } price) total += price * e.Count;
                else missing += e.Count;
            }
            unpriced = missing;
            return total;
        }
        double commander = SectionPrice(_deck.Commander, out int u1), main = SectionPrice(_deck.Main, out int u2), side = SectionPrice(_deck.Sideboard, out int u3);
        int unpriced = u1 + u2 + u3;
        var total = Strong(Euros(commander + main + side), RoundStyle.Gold, _compact ? 22 : Px(22));
        var panel = StatsPanel(Loc.T("Price"), total, out var content, 4);
        var parts = new List<string>();
        if (_deck.Commander.Count > 0) parts.Add(Loc.T($"Commander {Euros(commander)}"));
        parts.Add(Loc.T($"Main {Euros(main)}"));
        if (_deck.Sideboard.Count > 0) parts.Add(Loc.T($"Side {Euros(side)}"));
        var line = Dim(string.Join(" · ", parts) + " · " + (unpriced > 0 ? Loc.T($"{unpriced} without a price") : Loc.T("all priced")), SmallSize);
        line.TooltipText = Loc.T("Cardmarket prices: the chosen printings, else the cheapest");
        content.AddChild(line);
        var top = _deck.Commander.Concat(_deck.Main).Concat(_deck.Sideboard)
            .Select(e => (Entry: e, Price: Cards.Find(e.Name) is { } c ? PriceOf(c, e.Set, e.Number, e.Foil) : null))
            .Where(x => x.Price is not null)
            .OrderByDescending(x => x.Price!.Value * x.Entry.Count)
            .Take(5);
        foreach (var (entry, price) in top)
        {
            var row = new VBoxContainer();
            row.AddThemeConstantOverride("separation", _compact ? 3 : Px(3));
            var cells = new HBoxContainer();
            cells.AddThemeConstantOverride("separation", _compact ? 10 : Px(10));
            var count = RoundStyle.Label($"{entry.Count}", TextSize, RoundStyle.Gold);
            count.CustomMinimumSize = new Vector2(_compact ? 22 : Px(22), 0);
            cells.AddChild(count);
            var name = RoundStyle.Label(entry.Name + (entry.Foil ? " ✦" : ""), TextSize, RoundStyle.Text);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.ClipText = true;
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            cells.AddChild(name);
            cells.AddChild(RoundStyle.Label(Euros(price!.Value * entry.Count), TextSize, RoundStyle.Text));
            row.AddChild(cells);
            row.AddChild(new ColorRect { Color = new Color("e2b04a") with { A = 0.3f }, CustomMinimumSize = new Vector2(0, 1), MouseFilter = MouseFilterEnum.Ignore });
            content.AddChild(row);
        }
        return panel;
    }

    private Control ValidationPanel()
    {
        var panel = StatsPanel(Loc.T("Validation"), null, out var content, 8);
        var issues = DeckValidator.Validate(_deck, Format, Cards);
        var errors = issues.Where(i => i.Severity == IssueSeverity.Error).ToList();
        var warnings = issues.Where(i => i.Severity == IssueSeverity.Warning).ToList();
        content.AddChild(errors.Count == 0 ? Strong(Loc.T($"✓ Legal in {Loc.Content(Format.Name)}"), new Color("7fe0a0"))
            : Strong(Loc.N(errors.Count, $"✗ {errors.Count} problem for {Loc.Content(Format.Name)}", $"✗ {errors.Count} problems for {Loc.Content(Format.Name)}"), new Color("ff8a6c")));
        int main = _deck.Main.Sum(e => e.Count), side = _deck.Sideboard.Sum(e => e.Count), commanders = _deck.Commander.Sum(e => e.Count);
        content.AddChild(RoundStyle.Label((commanders > 0 ? Loc.N(commanders, $"{commanders} commander", $"{commanders} commanders") + ", " : "") + Loc.T($"{main} cards in the main deck, {side} in the side"), TextSize));
        content.AddChild(RoundStyle.Label(warnings.Count == 0 ? Loc.T("Every card playable") : Loc.N(warnings.Count, $"{warnings.Count} card not fully supported", $"{warnings.Count} cards not fully supported"), TextSize,
            warnings.Count == 0 ? RoundStyle.Text : new Color("e0b050")));
        var note = Dim(errors.Count == 0 ? Loc.T("Problems would show here.") : string.Join("\n", errors.Take(6).Select(e => "• " + Loc.Said(e.Message))) + (errors.Count > 6 ? "\n• " + Loc.T($"…and {errors.Count - 6} more") : ""), SmallSize);
        RoundStyle.Wrap(note);
        content.AddChild(note);
        return panel;
    }

    // ---------------------------------------------------------------- sample hand

    private Control SampleHandPanel()
    {
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", Px(10));
        _handButtons = buttons;
        var panel = StatsPanel(Loc.T("Sample hand"), buttons, out var content, 12);
        _handBox = content;
        if (_hand.Count == 0 && _library.Count == 0) DealHand(show: false);
        ShowHand();
        return panel;
    }

    private HBoxContainer? _handButtons;

    /// <summary>A new sample hand: the main deck shuffled, seven drawn, no mulligans.</summary>
    private void DealHand() => DealHand(show: true);

    private void DealHand(bool show)
    {
        _mulligans = 0;
        Shuffle();
        if (_compact && show) OpenHandOverlay();
        else if (show) ShowHand();
    }

    private void Shuffle()
    {
        _library.Clear();
        _hand.Clear();
        foreach (var line in _deck.Main)
            for (int i = 0; i < line.Count; i++) _library.Add(line);
        for (int i = _library.Count - 1; i > 0; i--)
        {
            int j = _shuffle.Next(i + 1);
            (_library[i], _library[j]) = (_library[j], _library[i]);
        }
        Draw(7);
        _toBottom = _mulligans;
    }

    private void Draw(int count)
    {
        for (int i = 0; i < count && _library.Count > 0; i++)
        {
            _hand.Add(_library[0]);
            _library.RemoveAt(0);
        }
    }

    /// <summary>A mulligan: a new hand of seven, then as many cards on the bottom as mulligans taken (chosen by clicking them).</summary>
    private void Mulligan()
    {
        _mulligans++;
        Shuffle();
        ShowHand();
    }

    private void ShowHand()
    {
        if (_handBox is null || !IsInstanceValid(_handBox)) return;
        RoundStyle.Clear(_handBox);
        bool overlay = _handOverlay is not null && IsInstanceValid(_handOverlay);
        var buttons = !overlay && _handButtons is not null && IsInstanceValid(_handButtons) ? _handButtons : new HBoxContainer();
        RoundStyle.Clear(buttons);
        buttons.AddThemeConstantOverride("separation", _compact ? 8 : Px(10));
        var status = _deck.Main.Sum(e => e.Count) < 7 ? Loc.T("The main deck needs at least seven cards.")
            : _toBottom > 0 ? Loc.N(_toBottom, $"Mulligan {_mulligans}: click {_toBottom} card to put on the bottom.", $"Mulligan {_mulligans}: click {_toBottom} cards to put on the bottom.")
            : Loc.T($"{_hand.Count} cards · {_library.Count} in the library") + (_mulligans > 0 ? " · " + Loc.N(_mulligans, $"{_mulligans} mulligan", $"{_mulligans} mulligans") : "");
        var label = Dim(status, SmallSize);
        if (_toBottom > 0) label.AddThemeColorOverride("font_color", RoundStyle.Gold);
        buttons.AddChild(label);
        foreach (var (text, action) in new (string, Action)[] { (Loc.T("Draw one"), () => { Draw(1); ShowHand(); }), (Loc.T("Mulligan"), Mulligan), (Loc.T("New hand"), () => DealHand()) })
        {
            var button = RoundStyle.Button(text, text == Loc.T("New hand") ? RoundKind.Primary : RoundKind.Button, _compact ? 15 : Px(15));
            if (text == Loc.T("New hand") && RoundStyle.BoldFont is { } bold) button.AddThemeFontOverride("font", bold);
            button.CustomMinimumSize = new Vector2(0, _compact ? 38 : Px(40));
            button.Disabled = text == Loc.T("Draw one") && (_library.Count == 0 || _toBottom > 0);
            button.Pressed += action;
            buttons.AddChild(button);
        }
        if (overlay) _handBox.AddChild(buttons);
        ShowHandCards(_handBox);
    }

    /// <summary>The hand as cards: pointed at, a card shows large; after a mulligan, clicked, it goes to the bottom.</summary>
    private void ShowHandCards(VBoxContainer box)
    {
        var row = new HBoxContainer { Alignment = _compact ? BoxContainer.AlignmentMode.Center : BoxContainer.AlignmentMode.Begin };
        row.AddThemeConstantOverride("separation", _compact ? 8 : Px(12));
        // On the full layout the cards take the panel's height (two thirds of the screen's width for eight cards).
        float height = _compact ? 206 : 160;
        var size = new Vector2(MathF.Floor(height * 63 / 88), MathF.Floor(height));
        for (int i = 0; i < _hand.Count; i++)
        {
            var line = _hand[i];
            int index = i;
            var node = new CardNode { Size = size, CustomMinimumSize = size };
            if (Cards.Find(line.Name) is not null) node.Setup(ViewOf(DefinitionOf(line.Name, line.Set, line.Number, line.Foil), -7), showCostPips: false);
            node.Clicked += _ => PutOnBottom(index);
            if (!_compact)
            {
                node.HoverStarted += c => ShowPreview(c, node);
                node.HoverEnded += _ => HidePreview();
            }
            PadFocus.Pressable(node);
            row.AddChild(node);
        }
        var scroll = new ScrollContainer { VerticalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(0, size.Y + 12), FollowFocus = true, SizeFlagsVertical = SizeFlags.ExpandFill };
        scroll.AddChild(row);
        box.AddChild(scroll);
    }

    private void PutOnBottom(int index)
    {
        if (_toBottom <= 0 || index >= _hand.Count) return;
        _library.Add(_hand[index]);
        _hand.RemoveAt(index);
        _toBottom--;
        HidePreview();
        ShowHand();
    }

    /// <summary>The sample hand over the stats (handheld: the X button).</summary>
    private void OpenHandOverlay()
    {
        if (_handOverlay is not null && IsInstanceValid(_handOverlay)) { ShowHand(); return; }
        var overlay = _handOverlay = new Control { MouseFilter = MouseFilterEnum.Stop, ZIndex = 120 };
        overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.65f), MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        overlay.AddChild(dim);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        box.AddChild(Heading(Loc.T("Sample hand"), 22));
        var content = _handBox = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 8);
        box.AddChild(content);
        var close = RoundStyle.Button(Loc.T("Close"), RoundKind.Primary, 16);
        close.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        close.CustomMinimumSize = new Vector2(120, 40);
        close.Pressed += () => { overlay.QueueFree(); _handOverlay = null; _handBox = null; };
        PadFocus.BackButton(close);
        box.AddChild(close);
        var panel = RoundStyle.Framed(box, 14);
        panel.AnchorRight = 1;
        panel.OffsetLeft = 20; panel.OffsetRight = -20; panel.OffsetTop = 140;
        overlay.AddChild(panel);
        AddChild(overlay);
        ShowHand();
        PadFocus.Cover(overlay, close);
    }
}
