// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Play;
using Arcanum.UI.Decks;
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
    private readonly VBoxContainer _statsGrid = new();
    private bool _onThePlay = true, _asksWhoIsFirst;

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
        if (App.Instance.Play is null || App.Instance.Formats.Count == 0) return;
        _statsStale = false;
        RoundStyle.Clear(_statsGrid);
        // Commander-style decks play their commander from the command zone: the curve and types count it, the draws don't.
        List<DeckLine> Lines(IEnumerable<DeckEntry> entries) => DeckPicker.LinesOf(entries, Cards);
        var counted = Guide.Panels(new DeckCount(Lines(_deck.Commander.Concat(_deck.Main)), Lines(_deck.Main), _onThePlay)).ToList();
        bool asks = counted.OfType<BarsPanel>().Any(p => p.AsksWhoIsFirst);
        if (asks != _asksWhoIsFirst)
        {
            _asksWhoIsFirst = asks;
            UpdateHints();
        }
        var panels = counted.Select(GamePanel).Concat(HasPrices ? new[] { PricePanel() } : Array.Empty<Control>()).ToList();
        HBoxContainer Row(float share)
        {
            var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsStretchRatio = share };
            row.AddThemeConstantOverride("separation", _compact ? 12 : Px(16));
            _statsGrid.AddChild(row);
            return row;
        }
        HBoxContainer? first = null;
        foreach (var three in panels.Chunk(3))
        {
            var row = Row(1);
            first ??= row;
            foreach (var panel in three) row.AddChild(panel);
        }
        if (!_compact)
        {
            var third = Row(0.9f);
            var hand = SampleHandPanel();
            hand.SizeFlagsStretchRatio = 2;
            third.AddChild(hand);
            third.AddChild(ValidationPanel());
            // Two columns of three, with the gap between them.
            Callable.From(() =>
            {
                if (IsInstanceValid(hand) && first is not null && IsInstanceValid(first)) hand.CustomMinimumSize = new Vector2(first.GetChildCount() < 3 ? 0 : first.GetChild<Control>(0).Size.X * 2 + Px(16), 0);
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

    // ---------------------------------------------------------------- the game's panels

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

    /// <summary>A panel the game describes, drawn.</summary>
    private Control GamePanel(DeckPanel panel) => panel switch
    {
        ColumnsPanel columns => ChartPanel(columns),
        PairsPanel pairs => PairPanel(pairs),
        BarsPanel bars => BarPanel(bars),
        _ => throw new NotSupportedException(panel.GetType().Name),
    };

    private Control? NoteOf(DeckPanel panel) =>
        panel.Note is not { } note ? null : panel.NoteStands ? Strong(note, new Color("7fe0a0")) : Dim(note);

    private Control ChartPanel(ColumnsPanel chart)
    {
        var panel = StatsPanel(chart.Title, NoteOf(chart), out var content);
        if (chart.Columns.Count == 0)
        {
            if (chart.Empty is { } empty) content.AddChild(Dim(empty));
            return panel;
        }
        double max = chart.Columns.Max(c => c.Parts.Sum(p => p.Amount));
        if (max <= 0) max = 1;
        content.AddChild(Columns(chart.Columns.Count, i =>
        {
            var column = chart.Columns[i];
            var parts = column.Parts.Select(p => (new Color(p.Color), Math.Max(chart.Traces ? 3f : 0f, (float)(ChartHeight * p.Amount / max)))).ToArray();
            return (column.Value, parts, column.Key, column.Tip);
        }));
        if (chart.Legend.Count > 0)
        {
            var legend = new HBoxContainer();
            legend.AddThemeConstantOverride("separation", _compact ? 14 : Px(14));
            foreach (var color in chart.Legend)
            {
                var item = new HBoxContainer();
                item.AddThemeConstantOverride("separation", 4);
                item.AddChild(new ColorRect { Color = new Color(color.Chart), CustomMinimumSize = new Vector2(SmallSize - 3, SmallSize - 3), SizeFlagsVertical = SizeFlags.ShrinkCenter });
                item.AddChild(Dim(color.Name, _compact ? 11 : Px(11)));
                legend.AddChild(item);
            }
            content.AddChild(legend);
        }
        if (chart.Footnote is { } footnote) content.AddChild(Dim(footnote, SmallSize));
        return panel;
    }

    private Control PairPanel(PairsPanel pairs)
    {
        var panel = StatsPanel(pairs.Title, NoteOf(pairs), out var content, 8);
        double max = pairs.Items.Select(i => Math.Max(i.Above, i.Below)).Append(1).Max();
        foreach (var pair in pairs.Items)
        {
            var item = new VBoxContainer();
            item.AddThemeConstantOverride("separation", _compact ? 4 : Px(5));
            var head = new HBoxContainer();
            var name = Strong(pair.Name);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            head.AddChild(name);
            head.AddChild(Dim(pair.Detail));
            item.AddChild(head);
            var color = new Color(pair.Color);
            item.AddChild(Bar(pair.Above / max, color, _compact ? 9 : Px(10)));
            item.AddChild(Bar(pair.Below / max, color.Darkened(0.35f), _compact ? 9 : Px(10)));
            content.AddChild(item);
        }
        if (pairs.Items.Count == 0)
        {
            if (pairs.Empty is { } empty) content.AddChild(Dim(empty));
        }
        else if (pairs.Footnote is { } footnote)
        {
            var note = Dim(footnote, SmallSize);
            RoundStyle.Wrap(note);
            content.AddChild(note);
        }
        return panel;
    }

    private Control BarPanel(BarsPanel bars)
    {
        // The community's average deck has counts for some groups of cards: they go beside the game's.
        var average = bars.Rows.Any(r => CommunityTypes.Any(t => t.Group == r.Id)) && _insights?.AverageTypes is { Count: > 0 } known ? known : null;
        var panel = StatsPanel(bars.Title, bars.AsksWhoIsFirst ? WhoIsFirst() : average is not null ? Dim(Loc.T("vs. the community's average")) : NoteOf(bars), out var content, 9);
        double full = bars.Full ?? Math.Max(1, Math.Max(bars.Rows.Select(r => r.Amount).DefaultIfEmpty(1).Max(), average?.Values.DefaultIfEmpty(1).Max() ?? 1));
        int nameWidth = bars.Chances ? 150 : 110;
        foreach (var bar in bars.Rows)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", _compact ? 10 : Px(10));
            var name = RoundStyle.Label(bar.Name, TextSize, RoundStyle.Text);
            name.CustomMinimumSize = new Vector2(_compact ? nameWidth : Px(nameWidth), 0);
            row.AddChild(name);
            var line = bars.Chances ? Bar(bar.Amount / full, new Color("5c2e87"), _compact ? 12 : Px(12), new Color("9a6ad0")) : Bar(bar.Amount / full, new Color("f5d98f"), _compact ? 12 : Px(12));
            line.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(line);
            var value = Strong(bar.Value);
            value.CustomMinimumSize = new Vector2(bars.Chances ? (_compact ? 60 : Px(56)) : _compact ? 26 : Px(26), 0);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(value);
            if (average is not null)
            {
                var key = CommunityTypes.FirstOrDefault(t => t.Group == bar.Id).Key;
                var avg = Dim(key is not null && average.TryGetValue(key, out var a) ? a.ToString() : "–");
                avg.CustomMinimumSize = new Vector2(_compact ? 34 : Px(34), 0);
                avg.HorizontalAlignment = HorizontalAlignment.Right;
                row.AddChild(avg);
            }
            content.AddChild(row);
        }
        if (bars.Rows.Count == 0 && bars.Empty is { } empty) content.AddChild(Dim(empty));
        return panel;
    }

    /// <summary>The choice of counting as the player who goes first or second, at a panel's title.</summary>
    private OptionButton WhoIsFirst()
    {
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
        return order;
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
        if (_deck.Commander.Count > 0) parts.Add($"{Leaders!.Title} {Euros(commander)}");
        parts.Add(Loc.T($"Main {Euros(main)}"));
        if (_deck.Sideboard.Count > 0) parts.Add($"{Side!.Title} {Euros(side)}");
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
        var issues = Play.Check(_deck, Format);
        var errors = issues.Where(i => i.Severity == IssueSeverity.Error).ToList();
        var warnings = issues.Where(i => i.Severity == IssueSeverity.Warning).ToList();
        content.AddChild(errors.Count == 0 ? Strong(Loc.T($"✓ Legal in {Loc.Content(Format.Name)}"), new Color("7fe0a0"))
            : Strong(Loc.N(errors.Count, $"✗ {errors.Count} problem for {Loc.Content(Format.Name)}", $"✗ {errors.Count} problems for {Loc.Content(Format.Name)}"), new Color("ff8a6c")));
        int main = _deck.Main.Sum(e => e.Count), side = _deck.Sideboard.Sum(e => e.Count), commanders = _deck.Commander.Sum(e => e.Count);
        content.AddChild(RoundStyle.Label((commanders > 0 ? (Format.Commander ? Loc.N(commanders, $"{commanders} commander", $"{commanders} commanders") : $"{Leaders!.Title}: {commanders}") + ", " : "")
            + (Side is null ? Loc.T($"{main} cards in the main deck") : Loc.T($"{main} cards in the main deck, {side} in the side")), TextSize));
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

    /// <summary>A new sample hand: the main deck shuffled and the opening hand drawn, no mulligans.</summary>
    private void DealHand() => DealHand(show: true);

    private void DealHand(bool show)
    {
        _mulligans = 0;
        Shuffle();
        if (_compact && show) OpenHandOverlay();
        else if (show) ShowHand();
    }

    private OpeningHand Opening => Play.Opening(_deck, Format);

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
        Draw(Opening.Cards);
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

    /// <summary>A mulligan: a new hand, then as many cards on the bottom as mulligans taken (chosen by clicking them).</summary>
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
        var status = _deck.Main.Sum(e => e.Count) < Opening.Cards ? Loc.T($"The main deck needs at least {Opening.Cards} cards.")
            : _toBottom > 0 ? Loc.N(_toBottom, $"Mulligan {_mulligans}: click {_toBottom} card to put on the bottom.", $"Mulligan {_mulligans}: click {_toBottom} cards to put on the bottom.")
            : Loc.T($"{_hand.Count} cards · {_library.Count} in the deck") + (_mulligans > 0 ? " · " + Loc.N(_mulligans, $"{_mulligans} mulligan", $"{_mulligans} mulligans") : "");
        var label = Dim(status, SmallSize);
        if (_toBottom > 0) label.AddThemeColorOverride("font_color", RoundStyle.Gold);
        buttons.AddChild(label);
        foreach (var (text, action) in new (string, Action)[] { (Loc.T("Draw one"), () => { Draw(1); ShowHand(); }), (Loc.T("Mulligan"), Mulligan), (Loc.T("New hand"), () => DealHand()) })
        {
            if (text == Loc.T("Mulligan") && !Opening.Mulligans) continue;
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
            if (Cards.Find(line.Name) is not null) node.Setup(FaceOf(line.Name, line.Set, line.Number, line.Foil, id: -7), showCostPips: false);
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
