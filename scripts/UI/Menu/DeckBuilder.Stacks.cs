// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.Engine.Cards;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// The "My deck" view: the section shown (commander, main deck, sideboard, tokens) in stacks of cards by type, mana
/// value or color, as a list, or as its text; the card pointed at (or focused) large beside, with its copies, price,
/// printing, foil finish, a move to the other section and the choice of the deck's cover.
/// </summary>
public partial class DeckBuilder
{
    private enum StackMode { Stacks, List, Text }

    private static string[] StackGroupings => new[] { Loc.T("Type"), Loc.T("Mana value"), Loc.T("Color") };
    private static string[] StackSorts => new[] { Loc.T("Mana value"), Loc.T("Name"), Loc.T("Price") };

    private StackMode _stackMode = StackMode.Stacks;
    private readonly HBoxContainer _stackTabs = new();
    private List<Button> _stackModeButtons = new();
    private readonly OptionButton _stackModeOption = MenuKit.Options(new[] { Loc.T("Stacks"), Loc.T("List"), Loc.T("Text") });
    private readonly OptionButton _stackGroup = MenuKit.Options(StackGroupings.Select(g => Loc.T("Group: ") + g));
    private readonly OptionButton _stackSort = MenuKit.Options(StackSorts.Select(g => Loc.T("Sort: ") + g));
    private readonly LineEdit _addByName = RoundStyle.Field(Loc.T("Add a card by name…"), 18);
    private readonly ScrollContainer _stackScroll = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, FollowFocus = true };
    private readonly VBoxContainer _stackDetail = new();

    /// <summary>The line shown beside the stacks (its card, printing and finish).</summary>
    private DeckEntry? _stackLine;
    private float _stackWidth;

    /// <summary>
    /// The stacks' card size: as wide as the columns can be to fill the space beside the card shown (one column per group),
    /// between a least and a largest size.
    /// </summary>
    private Vector2 StackCardFor(int columns)
    {
        float gap = StackGap;
        float room = _stackScroll.Size.X > 0 ? _stackScroll.Size.X - 16 : (_compact ? 900 : 1440);
        float width = Math.Clamp((room - gap * (Math.Max(1, columns) - 1)) / Math.Max(1, columns), _compact ? 120 : 150, _compact ? 152 : 230);
        return new Vector2(MathF.Floor(width), MathF.Floor(width * 88 / 63));
    }

    /// <summary>How much of each covered card shows: its name line.</summary>
    private static float OverlapFor(Vector2 card) => MathF.Round(card.X * 0.19f);

    private float StackGap => _compact ? 12 : Px(14);

    private void BuildStacksView(Control view)
    {
        // The tool bar: a band the whole width under the header.
        float band = _compact ? 52 : Px(66);
        var back = new Panel { AnchorRight = 1, OffsetBottom = band, MouseFilter = MouseFilterEnum.Ignore };
        back.AddThemeStyleboxOverride("panel", Band(0.55f, 0.3f));
        view.AddChild(back);
        var bar = new HBoxContainer { AnchorRight = 1, OffsetLeft = _compact ? 14 : Px(20), OffsetRight = _compact ? -14 : -Px(20), OffsetBottom = band };
        bar.AddThemeConstantOverride("separation", _compact ? 10 : Px(14));
        view.AddChild(bar);
        _stackTabs.AddThemeConstantOverride("separation", 0);
        if (_compact)
        {
            bar.AddChild(PadKey("L"));
            bar.AddChild(_stackTabs);
            bar.AddChild(PadKey("R"));
            bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            RoundStyle.StyleOption(_stackModeOption, 16);
            _stackModeOption.CustomMinimumSize = new Vector2(104, 38);
            _stackModeOption.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            _stackModeOption.ItemSelected += i => { _stackMode = (StackMode)(int)i; RefreshStacks(); };
            bar.AddChild(_stackModeOption);
        }
        else
        {
            var (strip, modes) = RoundStyle.Switch(new[] { Loc.T("Stacks"), Loc.T("List"), Loc.T("Text") }, Px(15), i => { _stackMode = (StackMode)i; RefreshStacks(); }, height: Px(36));
            strip.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            foreach (var mode in modes) mode.CustomMinimumSize = new Vector2(Mathf.Max(Px(56), mode.CustomMinimumSize.X), mode.CustomMinimumSize.Y);
            _stackModeButtons = modes;
            bar.AddChild(strip);
        }
        foreach (var option in _compact ? new[] { _stackGroup } : new[] { _stackGroup, _stackSort })
        {
            RoundStyle.StyleOption(option, _compact ? 16 : Px(15));
            option.CustomMinimumSize = new Vector2(_compact ? 150 : Px(190), _compact ? 38 : Px(40));
            option.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            option.ItemSelected += _ => RefreshStacks();
            bar.AddChild(option);
        }
        if (!_compact)
        {
            bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            _addByName.AddThemeFontSizeOverride("font_size", Px(15));
            _addByName.CustomMinimumSize = new Vector2(Px(300), Px(42));
            _addByName.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            _addByName.TooltipText = Loc.T("Type a card's name and press Enter to add a copy to the section shown");
            _addByName.TextSubmitted += AddByName;
            bar.AddChild(_addByName);
            bar.AddChild(_stackTabs);
        }

        var body = new HBoxContainer { AnchorRight = 1, AnchorBottom = 1, OffsetTop = band };
        body.AddThemeConstantOverride("separation", 0);
        view.AddChild(body);
        var stacks = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var (side, value) in new[] { ("left", _compact ? 14 : Px(20)), ("right", _compact ? 10 : Px(20)), ("top", _compact ? 12 : Px(18)), ("bottom", _compact ? 8 : Px(18)) })
            stacks.AddThemeConstantOverride("margin_" + side, value);
        stacks.AddChild(_stackScroll);
        body.AddChild(stacks);
        // A new width sizes the cards again (only when the width changes: the stacks' own height can't start a loop).
        _stackScroll.Resized += () =>
        {
            if (Math.Abs(_stackScroll.Size.X - _stackWidth) < 4) return;
            _stackWidth = _stackScroll.Size.X;
            if (_view == View.Stacks && _stackMode == StackMode.Stacks && !_editingTokens) Callable.From(RefreshStacks).CallDeferred();
        };

        // As wide as the large card, so the controls under it line up with its edges.
        _stackDetail.CustomMinimumSize = new Vector2(_compact ? 216 : Px(230) + 12, 0);
        _stackDetail.AddThemeConstantOverride("separation", _compact ? 8 : Px(12));
        var aside = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) aside.AddThemeConstantOverride("margin_" + side, _compact ? 10 : Px(14));
        aside.AddThemeConstantOverride("margin_left", 0);
        aside.AddChild(RoundStyle.Framed(_stackDetail, _compact ? 12 : Px(18)));
        body.AddChild(aside);
    }

    /// <summary>Adds a copy of the card named in the tool bar's field (its exact name, else the first card whose name starts so).</summary>
    private void AddByName(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || App.Instance.Cards is null) return;
        var card = Cards.Find(text) ?? Cards.Search(new CardQuery { Text = text, SupportedOnly = false })
            .OrderBy(c => c.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(c => c.Name.Length).FirstOrDefault();
        if (card is null)
        {
            MenuKit.Toast(this, Loc.T($"No card is named “{text}”."));
            return;
        }
        Add(card.Name, 1);
        _stackLine = Section.LastOrDefault(e => e.Name.Equals(card.Name, StringComparison.OrdinalIgnoreCase));
        _addByName.Text = "";
        ShowStackLine();
    }

    /// <summary>The view shown again: the section's tabs, its stacks (or list, or text) and the line beside.</summary>
    private void RefreshStacks()
    {
        if (App.Instance.Cards is null) return;
        _stacksStale = false;
        FillSectionTabs(_stackTabs, stretch: false);
        if (_stackModeButtons.Count > 0) RoundStyle.SetSwitch(_stackModeButtons, (int)_stackMode);
        _stackModeOption.Selected = (int)_stackMode;
        _stackGroup.Disabled = _stackSort.Disabled = _stackMode == StackMode.Text || _editingTokens;
        RoundStyle.Clear(_stackScroll);
        if (_stackLine is { } shown) _stackLine = Section.FirstOrDefault(e => e.SameCard(shown.Name, shown.Set, shown.Number, shown.Foil))
                                                  ?? Section.FirstOrDefault(e => e.Name.Equals(shown.Name, StringComparison.OrdinalIgnoreCase));
        // Something always shows beside the stacks: the first card of the section until another is pointed at.
        _stackLine ??= _editingTokens ? null : StackGroups().SelectMany(g => g.Lines).Select(l => l.Entry).FirstOrDefault();
        if (_editingTokens)
        {
            var tokens = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            tokens.AddThemeConstantOverride("separation", 6);
            ShowTokens(tokens, DeckTokens());
            _stackScroll.AddChild(tokens);
            ShowStackLine();
            return;
        }
        switch (_stackMode)
        {
            case StackMode.Stacks: _stackScroll.AddChild(Stacks()); break;
            case StackMode.List: _stackScroll.AddChild(FullList()); break;
            default: _stackScroll.AddChild(DeckText()); break;
        }
        ShowStackLine();
    }

    /// <summary>The section's lines grouped and sorted as chosen.</summary>
    private List<(string Group, List<(DeckEntry Entry, CardEntry? Card)> Lines)> StackGroups()
    {
        var lines = Section.Select(e => (Entry: e, Card: Cards.Find(e.Name))).ToList();
        string GroupOf((DeckEntry Entry, CardEntry? Card) line)
        {
            var d = line.Card?.Definition;
            if (_stackGroup.Selected == 0 || d is null) return GroupName(d);
            if (d.Is(CardType.Land)) return Loc.T("Lands");
            if (_stackGroup.Selected == 1) return line.Card!.ManaValue >= DeckStatistics.CurveTop ? "7+" : line.Card.ManaValue.ToString();
            return d.ColorList.Count switch { 0 => Loc.T("Colorless"), 1 => ColorName(d.ColorList[0]), _ => Loc.T("Multicolor") };
        }
        int Order(string group) => _stackGroup.Selected switch
        {
            0 => Array.IndexOf(DeckSummaries.GroupOrder, group),
            1 => group == Loc.T("Lands") ? 99 : group == "7+" ? 7 : int.TryParse(group, out int value) ? value : 98,
            _ => Array.IndexOf(new[] { Loc.T("White"), Loc.T("Blue"), Loc.T("Black"), Loc.T("Red"), Loc.T("Green"), Loc.T("Multicolor"), Loc.T("Colorless"), Loc.T("Lands") }, group),
        };
        IEnumerable<(DeckEntry Entry, CardEntry? Card)> Sorted(IEnumerable<(DeckEntry Entry, CardEntry? Card)> group) => _stackSort.Selected switch
        {
            1 => group.OrderBy(x => x.Entry.Name, StringComparer.OrdinalIgnoreCase),
            2 => group.OrderByDescending(x => x.Card is { } c ? PriceOf(c, x.Entry.Set, x.Entry.Number, x.Entry.Foil) ?? -1 : -1).ThenBy(x => x.Entry.Name),
            _ => group.OrderBy(x => x.Card?.ManaValue ?? 99).ThenBy(x => x.Entry.Name, StringComparer.OrdinalIgnoreCase),
        };
        return lines.GroupBy(GroupOf).OrderBy(g => Order(g.Key)).Select(g => (g.Key, Sorted(g).ToList())).ToList();
    }

    private static string ColorName(string color) => color.ToUpperInvariant() switch
    {
        "W" => Loc.T("White"), "U" => Loc.T("Blue"), "B" => Loc.T("Black"), "R" => Loc.T("Red"), "G" => Loc.T("Green"), _ => Loc.T("Colorless"),
    };

    /// <summary>
    /// A column per group under its rule heading ("CREATURES —— 22"), its cards overlapping so each one's name shows,
    /// the last one whole; each card in a frame of its color, its copies at the start of its name line.
    /// </summary>
    private Control Stacks()
    {
        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", (int)StackGap);
        var groups = StackGroups();
        var size = StackCardFor(groups.Count);
        float overlap = OverlapFor(size);
        foreach (var (group, lines) in groups)
        {
            var column = new VBoxContainer { CustomMinimumSize = new Vector2(size.X, 0) };
            column.AddThemeConstantOverride("separation", _compact ? 6 : Px(8));
            string title = (_stackGroup.Selected == 1 && group != Loc.T("Lands") ? Loc.T("Mana value") + " " : "") + CardWords.Group(group);
            column.AddChild(RoundStyle.RuleHeading(title, lines.Sum(l => l.Entry.Count).ToString(), _compact ? 16 : Px(19), countAtEnd: true));
            var stack = new Control { CustomMinimumSize = new Vector2(size.X, (lines.Count - 1) * overlap + size.Y) };
            for (int i = 0; i < lines.Count; i++)
            {
                var (entry, card) = lines[i];
                var frame = new Panel { MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(0, i * overlap), Size = size };
                frame.AddThemeStyleboxOverride("panel", new RoundFrame
                {
                    Fill = new Color("0d0a14"), Line = card is null ? BoardStyle.Attacking : FrameColor(card.Definition), LineWidth = 2, Radius = 10,
                });
                stack.AddChild(frame);
                var node = new CardNode { Size = size - new Vector2(4, 4), Position = new Vector2(2, i * overlap + 2) };
                stack.AddChild(node);
                if (card is null)
                {
                    node.Setup(MenuKit.CardViewOf(new CardDefinition { Name = entry.Name }, -3), showCostPips: false);
                    node.Modulate = new Color(1, 0.6f, 0.6f);
                }
                else node.Setup(ViewOf(DefinitionOf(entry.Name, entry.Set, entry.Number, entry.Foil), -3), showCostPips: false);
                if (card is { Support: not CardSupport.Full }) node.Modulate = new Color(1, 1, 1, 0.65f);
                var line = entry;
                node.Clicked += _ => Add(line.Name, 1, line.Set, line.Number, line.Foil);
                node.RightClicked += _ =>
                {
                    if (_compact) { if (card is not null) OpenPrintingMenu(line, card, node); }
                    else Add(line.Name, -1, line.Set, line.Number, line.Foil);
                };
                node.HoverStarted += _ => { _stackLine = line; ShowStackLine(); };
                node.FocusEntered += () => { _stackLine = line; ShowStackLine(); };
                PadFocus.Pressable(node, i < lines.Count - 1 ? overlap : null);
                // The copies, at the start of the name line that shows.
                var badge = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, ZIndex = 1 };
                var box = new StyleBoxFlat { BgColor = RoundStyle.Highlight, BorderColor = RoundStyle.Gold, ContentMarginLeft = 5, ContentMarginRight = 5 };
                box.SetBorderWidthAll(1);
                box.SetCornerRadiusAll(3);
                badge.AddThemeStyleboxOverride("panel", box);
                var count = RoundStyle.Label($"{entry.Count}{(entry.Foil ? "✦" : "")}", _compact ? 12 : Px(12), RoundStyle.TextOnHighlight);
                if (RoundStyle.BoldFont is { } bold) count.AddThemeFontOverride("font", bold);
                badge.AddChild(count);
                stack.AddChild(badge);
                var badgeSize = badge.GetCombinedMinimumSize();
                badge.Position = new Vector2(-badgeSize.X * 0.55f, i * overlap + MathF.Round(size.X * 0.055f));
            }
            column.AddChild(stack);
            columns.AddChild(column);
        }
        if (Section.Count == 0) columns.AddChild(EmptyHint());
        // The badges stick out to the left of the first column.
        var inset = new MarginContainer();
        inset.AddThemeConstantOverride("margin_left", 12);
        inset.AddChild(columns);
        return inset;
    }

    private Control EmptyHint()
    {
        var hint = RoundStyle.Label(_editingCommander ? Loc.T("No commander yet: choose a legendary creature in Search cards.")
            : _editingSideboard ? Loc.T("The sideboard is empty.") : Loc.T("The deck is empty: add cards in Search cards."), 17, RoundStyle.Dim);
        RoundStyle.Wrap(hint);
        hint.CustomMinimumSize = new Vector2(420, 0);
        return hint;
    }

    /// <summary>The section as lines by group, each with its printing button.</summary>
    private Control FullList()
    {
        var flow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        flow.AddThemeConstantOverride("h_separation", 18);
        flow.AddThemeConstantOverride("v_separation", 14);
        foreach (var (group, lines) in StackGroups())
        {
            var box = new VBoxContainer { CustomMinimumSize = new Vector2(_compact ? 430 : 520, 0) };
            box.AddThemeConstantOverride("separation", 2);
            box.AddChild(Heading($"{CardWords.Group(group)}  {lines.Sum(l => l.Entry.Count)}", 16));
            foreach (var (entry, card) in lines) box.AddChild(DeckRow(entry, card));
            flow.AddChild(box);
        }
        if (Section.Count == 0) flow.AddChild(EmptyHint());
        else
        {
            var prices = Section.Select(e => (e.Count, Price: Cards.Find(e.Name) is { } c ? PriceOf(c, e.Set, e.Number, e.Foil) : null)).ToList();
            int unpriced = prices.Where(p => p.Price is null).Sum(p => p.Count);
            var total = RoundStyle.Label($"Cardmarket: {Euros(prices.Sum(p => p.Count * (p.Price ?? 0)))}"
                + (unpriced > 0 ? " (" + Loc.T($"{unpriced} without a price") + ")" : "") + " · " + Loc.T("the chosen printings, else the cheapest"), 14, RoundStyle.Dim);
            total.CustomMinimumSize = new Vector2(600, 0);
            flow.AddChild(total);
        }
        return flow;
    }

    /// <summary>The deck's list as text, as it is exported.</summary>
    private Control DeckText()
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 8);
        var text = new TextEdit { Text = _deck.Export(), Editable = false, CustomMinimumSize = new Vector2(0, _compact ? 440 : 760), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        text.AddThemeFontSizeOverride("font_size", 16);
        text.AddThemeStyleboxOverride("normal", RoundStyle.Well());
        text.AddThemeStyleboxOverride("read_only", RoundStyle.Well());
        text.AddThemeColorOverride("font_readonly_color", RoundStyle.Text);
        box.AddChild(text);
        var copy = RoundStyle.Button(Loc.T("Copy to the clipboard"), RoundKind.Button, 15);
        copy.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        copy.Pressed += Export;
        box.AddChild(copy);
        return box;
    }

    /// <summary>The card shown beside the stacks: large, with its copies, price and the line's choices.</summary>
    private void ShowStackLine()
    {
        RoundStyle.Clear(_stackDetail);
        if (_editingTokens)
        {
            var tip = RoundStyle.Label(Loc.T("Each game shows a token with one of the pictures chosen for it, at random; with none chosen, any of its pictures."), 15, RoundStyle.Dim);
            RoundStyle.Wrap(tip);
            _stackDetail.AddChild(tip);
            return;
        }
        var line = _stackLine;
        var card = line is null ? null : Cards.Find(line.Name);
        var size = _compact ? new Vector2(200, 279) : new Vector2(Px(230), Px(321));
        var preview = new CardNode { SharpImage = true, ShowsOtherFace = true, MouseFilter = MouseFilterEnum.Ignore, Size = size, CustomMinimumSize = size };
        var frame = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        frame.AddThemeStyleboxOverride("panel", new RoundFrame { Fill = Colors.Transparent, Line = new Color("c79a2e"), LineWidth = 2, Radius = 14, InnerLine = RoundStyle.Gold with { A = 0.35f }, InnerInset = 3, Padding = new Vector2(5, 5) });
        frame.AddChild(preview);
        _stackDetail.AddChild(frame);
        var help = RoundStyle.Label(_compact ? Loc.T("The d-pad moves between the stacks and within each; by touch, tap the card.")
            : Loc.T("Point at a card (or move the controller's focus to it) to see it here. Click adds a copy, right-click takes one out."), _compact ? 13 : Px(13), RoundStyle.Dim);
        RoundStyle.Wrap(help);
        if (line is null || card is null)
        {
            frame.Visible = false;
            _stackDetail.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
            _stackDetail.AddChild(help);
            return;
        }
        preview.Setup(ViewOf(DefinitionOf(line.Name, line.Set, line.Number, line.Foil), -6), showCostPips: false);
        preview.ShineFoil(line.Foil);
        var each = RoundStyle.Label(PriceOf(card, line.Set, line.Number, line.Foil) is { } price ? Loc.T($"{Euros(price)} each") : Loc.T("no price"), _compact ? 16 : Px(15), RoundStyle.Dim);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", Px(8));
        if (_compact)
        {
            var copies = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollActive = false, AutowrapMode = TextServer.AutowrapMode.Off, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            copies.AddThemeFontSizeOverride("normal_font_size", 16);
            copies.AddThemeFontSizeOverride("bold_font_size", 16);
            if (RoundStyle.BodyFont is { } body) copies.AddThemeFontOverride("normal_font", body);
            if (RoundStyle.BoldFont is { } strong) copies.AddThemeFontOverride("bold_font", strong);
            copies.AddThemeColorOverride("default_color", RoundStyle.Text);
            copies.Text = Loc.T($"Copies: [b][color=#f5d98f]{line.Count}[/color][/b]");
            row.AddChild(copies);
        }
        else
        {
            var less = RoundStyle.Button("−", RoundKind.Button, Px(20));
            var more = RoundStyle.Button("+", RoundKind.Button, Px(20));
            foreach (var button in new[] { less, more })
            {
                button.CustomMinimumSize = new Vector2(Px(44), Px(44));
                button.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                // Square: no padding over and under the sign (the font's line box alone is as tall as the button).
                foreach (var state in new[] { "normal", "hover", "pressed", "focus", "disabled", "hover_pressed" })
                    if (button.GetThemeStylebox(state)?.Duplicate() is StyleBox box)
                    {
                        box.ContentMarginTop = box.ContentMarginBottom = 0;
                        button.AddThemeStyleboxOverride(state, box);
                    }
                button.AddThemeColorOverride("font_color", RoundStyle.Gold);
            }
            less.Pressed += () => Add(line.Name, -1, line.Set, line.Number, line.Foil);
            more.Pressed += () => Add(line.Name, 1, line.Set, line.Number, line.Foil);
            row.AddChild(less);
            var count = RoundStyle.Label(line.Count.ToString(), Px(18), RoundStyle.Text);
            if (RoundStyle.BoldFont is { } bold) count.AddThemeFontOverride("font", bold);
            count.CustomMinimumSize = new Vector2(Px(30), 0);
            count.HorizontalAlignment = HorizontalAlignment.Center;
            count.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(count);
            row.AddChild(more);
            row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        }
        each.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(each);
        _stackDetail.AddChild(row);

        if (card.Record.Printings.Count > 0)
        {
            var printingBox = new VBoxContainer();
            printingBox.AddThemeConstantOverride("separation", Px(6));
            if (!_compact) printingBox.AddChild(FilterHeading(Loc.T("Printing")));
            var printing = line.Set is null ? null : card.Record.FindPrinting(line.Set, line.Number);
            var choose = RoundStyle.Button((printing is null ? Loc.T("Default art") : $"{printing.SetName} · {printing.CollectorNumber}") + (line.Foil ? "  ✦" : "") + "  ▾", RoundKind.Button, _compact ? 16 : Px(15));
            choose.CustomMinimumSize = new Vector2(0, _compact ? 40 : Px(44));
            choose.Alignment = HorizontalAlignment.Left;
            choose.TooltipText = (printing is null ? Loc.T("Default art") : printing.SetName) + Loc.T(": choose the printing or the foil finish");
            choose.ClipText = true;
            choose.Pressed += () => OpenPrintingMenu(line, card, choose);
            printingBox.AddChild(choose);
            _stackDetail.AddChild(printingBox);
        }
        if (!_compact)
        {
            var actions = new HBoxContainer();
            actions.AddThemeConstantOverride("separation", Px(8));
            var foil = RoundStyle.Button(Loc.T("✦ Foil"), line.Foil ? RoundKind.Primary : RoundKind.Button, Px(15));
            foil.Disabled = !line.Foil && !Cards.CanBeFoil(line.Name, line.Set, line.Number);
            foil.TooltipText = foil.Disabled ? Loc.T("This printing wasn't made in foil") : Loc.T("The foil finish");
            foil.Pressed += () => { if (!_readOnly) MoveLine(line, line.Set, line.Number, !line.Foil); };
            var move = RoundStyle.Button(_editingSideboard || _editingCommander ? Loc.T("Move to the main deck") : Loc.T("Move to the side"), RoundKind.Button, Px(15));
            move.Pressed += () => MoveToOtherSection(line);
            foreach (var button in new[] { foil, move })
            {
                button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                button.CustomMinimumSize = new Vector2(0, Px(44));
                actions.AddChild(button);
            }
            _stackDetail.AddChild(actions);
            bool isCover = _deck.Cover?.Equals(line.Name, StringComparison.OrdinalIgnoreCase) == true;
            var cover = RoundStyle.Button(isCover ? Loc.T("★ The deck's cover") : Loc.T("Use as the deck's cover"), isCover ? RoundKind.Primary : RoundKind.Button, Px(15));
            cover.TooltipText = Loc.T("The card whose art the deck picker shows for this deck");
            cover.CustomMinimumSize = new Vector2(0, Px(44));
            cover.Pressed += () =>
            {
                if (_readOnly) { MenuKit.Toast(this, Loc.T("Press Edit to change this deck.")); return; }
                _deck.Cover = isCover ? null : line.Name;
                MarkDirty();
                ShowStackLine();
            };
            _stackDetail.AddChild(cover);
        }
        _stackDetail.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        _stackDetail.AddChild(help);
    }

    /// <summary>One copy of the line to the other section: main deck and sideboard, a commander back to the main deck.</summary>
    private void MoveToOtherSection(DeckEntry line)
    {
        if (_readOnly) { MenuKit.Toast(this, Loc.T("Press Edit to change this deck.")); return; }
        var from = Section;
        var to = _editingSideboard ? _deck.Main : _editingCommander ? _deck.Main : _deck.Sideboard;
        DeckList.Adjust(from, line.Name, -1, line.Set, line.Number, line.Foil);
        DeckList.Adjust(to, line.Name, 1, line.Set, line.Number, line.Foil);
        MarkDirty();
        RefreshDeck();
        RefreshCopyBadges();
    }

    /// <summary>The section L / R switch to (commander when there is one, main deck, sideboard, tokens when there are).</summary>
    private void StepSection(int step)
    {
        var sections = new List<(bool Tokens, bool Commander, bool Side)>();
        if (Format.Commander || _deck.Commander.Count > 0) sections.Add((false, true, false));
        sections.Add((false, false, false));
        sections.Add((false, false, true));
        if (DeckTokens().Count > 0) sections.Add((true, false, false));
        int at = sections.FindIndex(s => s == (_editingTokens, _editingCommander && !_editingTokens, _editingSideboard && !_editingTokens && !_editingCommander));
        (_editingTokens, _editingCommander, _editingSideboard) = sections[((at < 0 ? 0 : at) + step + sections.Count) % sections.Count];
        RefreshDeck();
        UpdateHints();
    }

    /// <summary>
    /// A deck line with its printing: count, name, cost and its set (a ✦ when foil). Click the line to add a copy,
    /// right-click to take one out; the set opens a menu of printings and the foil finish.
    /// </summary>
    private Control DeckRow(DeckEntry entry, CardEntry? card)
    {
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Stop, FocusMode = FocusModeEnum.All, TooltipText = Loc.T("Click: one more copy · Right-click: one fewer") };
        row.AddThemeConstantOverride("separation", 8);
        var count = RoundStyle.Label(entry.Count.ToString(), 15, RoundStyle.Gold);
        count.CustomMinimumSize = new Vector2(26, 0);
        count.HorizontalAlignment = HorizontalAlignment.Right;
        row.AddChild(count);
        var name = RoundStyle.Label(entry.Name, 15, card is null ? BoardStyle.Attacking : card.Support == CardSupport.Full ? RoundStyle.Text : new Color("e0b050"));
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.ClipText = true;
        row.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } click)
                Add(entry.Name, click.ButtonIndex == MouseButton.Left ? 1 : -1, entry.Set, entry.Number, entry.Foil);
        };
        row.MouseEntered += () => { _stackLine = entry; ShowStackLine(); };
        row.FocusEntered += () => { _stackLine = entry; ShowStackLine(); };
        row.AddChild(name);
        if (card is not null) row.AddChild(BoardStyle.MakeCostRow(card.Definition.ManaCost.ToString(), 18, 11));
        if (card is { Record.Printings.Count: > 0 })
        {
            var button = RoundStyle.Button((entry.Set ?? Loc.T("Any")) + (entry.Foil ? " ✦" : ""), entry.Foil ? RoundKind.SmallOn : RoundKind.Small, 13);
            button.CustomMinimumSize = new Vector2(60, 0);
            var printing = entry.Set is null ? null : card.Record.FindPrinting(entry.Set, entry.Number);
            button.TooltipText = (printing is null ? Loc.T("Default art") : $"{printing.SetName} #{entry.Number}") + (entry.Foil ? ", foil" : "") + Loc.T(": choose the printing or the finish");
            button.Pressed += () => OpenPrintingMenu(entry, card, button);
            row.AddChild(button);
        }
        PadFocus.Pressable(row);
        return row;
    }

    /// <summary>The foil finish (when the printing exists in foil) and the card's printings to switch the line to.</summary>
    private void OpenPrintingMenu(DeckEntry entry, CardEntry card, Control at)
    {
        if (_readOnly) { MenuKit.Toast(this, Loc.T("Press Edit to change this deck.")); return; }
        const int foilId = 1000000;
        var menu = new PopupMenu();
        menu.AddCheckItem(Loc.T("Foil  ✦"), foilId);
        menu.SetItemChecked(0, entry.Foil);
        menu.SetItemDisabled(0, !entry.Foil && !Cards.CanBeFoil(entry.Name, entry.Set, entry.Number));
        menu.AddSeparator();
        var printings = card.Record.Printings.Reverse().ToList(); // newest first
        menu.AddItem(Loc.T("Default art"), 0);
        // ✦: the printing was also made in foil (the line can then be made foil).
        for (int i = 0; i < printings.Count; i++)
        {
            var p = printings[i];
            menu.AddItem($"{p.SetName} ({p.Set.ToUpperInvariant()}) #{p.CollectorNumber}{(p.Foil ? "  ✦" : "")}", i + 1);
        }
        menu.IdPressed += id =>
        {
            if (id == foilId) MoveLine(entry, entry.Set, entry.Number, !entry.Foil);
            else
            {
                var chosen = id == 0 ? null : printings[(int)id - 1];
                SetPrinting(entry, chosen?.Set.ToUpperInvariant(), chosen?.CollectorNumber);
            }
            menu.QueueFree();
        };
        menu.PopupHide += () => menu.QueueFree();
        menu.AddThemeFontSizeOverride("font_size", _compact ? 17 : 15);
        AddChild(menu);
        menu.Position = (Vector2I)at.GetScreenPosition() + new Vector2I(0, (int)Math.Min(at.Size.Y, 40));
        menu.Popup();
    }

    /// <summary>Moves every copy of a line to another printing, keeping foil when that printing exists in foil.</summary>
    private void SetPrinting(DeckEntry entry, string? set, string? number) =>
        MoveLine(entry, set, number, entry.Foil && Cards.CanBeFoil(entry.Name, set, number));

    /// <summary>Moves every copy of a line to another printing or finish (joining a line of it if there is one).</summary>
    private void MoveLine(DeckEntry entry, string? set, string? number, bool foil)
    {
        if (entry.SameCard(entry.Name, set, number, foil)) return;
        DeckList.Adjust(Section, entry.Name, -entry.Count, entry.Set, entry.Number, entry.Foil);
        DeckList.Adjust(Section, entry.Name, entry.Count, set, number, foil);
        _stackLine = Section.FirstOrDefault(e => e.SameCard(entry.Name, set, number, foil));
        MarkDirty();
        RefreshDeck();
    }

    // ---------------------------------------------------------------- token pictures

    /// <summary>The tokens the deck's cards make (commander, main deck and sideboard), one per kind, by name.</summary>
    private List<CardDefinition> DeckTokens() =>
        _deck.Commander.Concat(_deck.Main).Concat(_deck.Sideboard)
            .Select(e => Cards.Find(e.Name)?.Definition).OfType<CardDefinition>()
            .SelectMany(CardDatabase.TokensMadeBy)
            .DistinctBy(CardDatabase.TokenKind)
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ThenBy(CardDatabase.TokenKind)
            .ToList();

    private List<string> ChosenArts(CardDefinition token) =>
        _deck.TokenArt.TryGetValue(CardDatabase.TokenKind(token), out var chosen) ? chosen : new List<string>();

    private void ShowTokens(VBoxContainer list, IReadOnlyList<CardDefinition> tokens)
    {
        var hint = RoundStyle.Label(Loc.T("Each game shows a token with one of the pictures chosen for it, at random; with none chosen, any of its pictures."), 14, RoundStyle.Dim);
        RoundStyle.Wrap(hint);
        list.AddChild(hint);
        foreach (var token in tokens)
        {
            var arts = Cards.TokenArts(token);
            var chosen = ChosenArts(token).Where(id => arts.Any(a => a.Id == id)).ToList();
            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Stop };
            row.AddThemeConstantOverride("separation", 8);
            var stats = token.Power is { } p ? $" {p}/{token.Toughness}" : "";
            var colors = token.ColorList.Count > 0 ? " · " + string.Join("", token.ColorList) : " · colorless";
            var name = RoundStyle.Label($"{token.Name}{stats}{colors}", 15);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.ClipText = true;
            row.AddChild(name);
            row.AddChild(RoundStyle.Label(arts.Count == 0 ? Loc.T("no pictures") : chosen.Count == 0 ? Loc.T($"any of {arts.Count}") : Loc.T($"{chosen.Count} of {arts.Count}"), 13, RoundStyle.Dim));
            var choose = RoundStyle.Button(Loc.T("Choose…"), chosen.Count > 0 ? RoundKind.Primary : RoundKind.Button, 14);
            choose.Disabled = arts.Count == 0 || _readOnly;
            choose.Pressed += () => OpenTokenPicker(token, arts);
            row.AddChild(choose);
            var shown = chosen.FirstOrDefault() ?? arts.FirstOrDefault()?.Id;
            row.MouseEntered += () => ShowPreviewOf(ViewOf(token with { ImageKey = shown ?? token.ImageKey }, -2), row.GetGlobalRect() with { Size = new Vector2(0, row.Size.Y) });
            row.MouseExited += HidePreview;
            list.AddChild(row);
        }
    }

    /// <summary>
    /// Every picture of a token, to pick the ones this deck shows it with: click to choose or drop one; "Any picture"
    /// clears the choice.
    /// </summary>
    private void OpenTokenPicker(CardDefinition token, IReadOnlyList<TokenArt> arts)
    {
        var kind = CardDatabase.TokenKind(token);
        var chosen = new HashSet<string>(ChosenArts(token));
        var overlay = new Control { MouseFilter = MouseFilterEnum.Stop, ZIndex = 200 };
        overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.7f), MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        overlay.AddChild(dim);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        var panel = RoundStyle.Framed(box, 18);
        panel.AnchorLeft = 0.08f; panel.AnchorTop = 0.08f; panel.AnchorRight = 0.92f; panel.AnchorBottom = 0.92f;
        overlay.AddChild(panel);
        var stats = token.Power is { } p ? $" {p}/{token.Toughness}" : "";
        box.AddChild(RoundStyle.Title(Loc.T($"{token.Name}{stats} token"), 26));
        var status = RoundStyle.Label("", 15, RoundStyle.Dim);
        box.AddChild(status);

        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", 10);
        flow.AddThemeConstantOverride("v_separation", 10);
        var scroll = new ScrollContainer { FollowFocus = true, SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        flow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(flow);
        box.AddChild(scroll);

        var tiles = new List<(CardNode Node, string Id)>();
        void Update()
        {
            foreach (var (node, id) in tiles) node.SetHighlight(chosen.Contains(id) ? CardHighlight.Selected : CardHighlight.None);
            status.Text = chosen.Count == 0
                ? Loc.T("Click the pictures this deck shows its tokens with. None chosen: each game picks any of them.")
                : Loc.T($"{chosen.Count} chosen: each game picks one of them at random.");
        }
        var size = new Vector2(150, 210);
        foreach (var art in arts)
        {
            var node = new CardNode { Size = size, CustomMinimumSize = size, TooltipText = art.SetName };
            node.Setup(ViewOf(token with { ImageKey = art.Id }, -4), showCostPips: false);
            var id = art.Id;
            node.Clicked += _ =>
            {
                if (!chosen.Remove(id)) chosen.Add(id);
                Update();
            };
            PadFocus.Pressable(node);
            node.HoverStarted += c => ShowPreview(c, node);
            node.HoverEnded += _ => HidePreview();
            tiles.Add((node, id));
            flow.AddChild(node);
        }

        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        buttons.AddThemeConstantOverride("separation", 12);
        var any = RoundStyle.Button(Loc.T("Any picture"), RoundKind.Button, 16);
        any.Pressed += () => { chosen.Clear(); Update(); };
        var done = RoundStyle.Button(Loc.T("Done"), RoundKind.Primary, 16);
        done.Pressed += () =>
        {
            if (chosen.Count > 0) _deck.TokenArt[kind] = arts.Select(a => a.Id).Where(chosen.Contains).ToList();
            else _deck.TokenArt.Remove(kind);
            HidePreview();
            overlay.QueueFree();
            MarkDirty();
            RefreshDeck();
        };
        PadFocus.BackButton(done);
        buttons.AddChild(any);
        buttons.AddChild(done);
        box.AddChild(buttons);
        Update();
        AddChild(overlay);
        PadFocus.Cover(overlay, tiles.Count > 0 ? tiles[0].Node : done);
        MoveChild(_preview, -1); // the large preview shows over the picker
    }
}
