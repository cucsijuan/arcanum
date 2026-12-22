// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.UI.Decks;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// The frame the play screens share, in the rounded style of the deck screens: a header band (the way back and the title,
/// the switch between playing against the computer, hotseat and online, a link on the right), the kinds of game down the
/// left, the middle, a panel on the right and a footer band with a hint and the screen's buttons. On a handheld screen the
/// right panel is left out and the footer shows the controller's buttons instead.
/// </summary>
public sealed class PlayFrame
{
    /// <summary>Who the game is against: the header switch's options.</summary>
    public enum Opponents { Computer, Hotseat, Online }

    private const float CompactBelowWidth = 1700;

    public bool Compact { get; }
    /// <summary>The mockups' sizes are for a 1440 × 900 screen; the full layout draws them this much larger.</summary>
    public float S => Compact ? 1 : 1.2f;
    public int Px(float size) => Mathf.RoundToInt(size * S);
    public float HeaderHeight => Compact ? 60 : Px(76);
    public float FooterHeight => Compact ? 44 : Px(64);

    public List<Button> OpponentTabs { get; private set; } = new();
    public VBoxContainer Nav { get; } = new();
    public Control NavPanel { get; private set; } = null!;
    public VBoxContainer Center { get; } = new();
    public VBoxContainer Aside { get; } = new();
    public Control AsidePanel { get; private set; } = null!;
    public Label FooterHint { get; private set; } = null!;
    public HBoxContainer FooterButtons { get; } = new();
    public HBoxContainer HeaderRight { get; } = new();

    private PlayFrame(bool compact) => Compact = compact;

    /// <summary>
    /// Builds the frame on <paramref name="screen"/>. With <paramref name="chooseOpponents"/> the header has the opponents'
    /// switch; without a nav the middle takes the left too. The right panel is left out on a handheld screen unless
    /// <paramref name="compactAside"/>.
    /// </summary>
    public static PlayFrame Build(Control screen, string title, Action back, Action<Opponents>? chooseOpponents, bool nav = true, bool aside = true,
        bool compactAside = false)
    {
        var frame = new PlayFrame(screen.GetViewportRect().Size.X < CompactBelowWidth);
        frame.BuildHeader(screen, title, back, chooseOpponents);
        frame.BuildBody(screen, nav, aside && (!frame.Compact || compactAside));
        frame.BuildFooter(screen);
        RoundStyle.TightLines(screen);
        return frame;
    }

    private void BuildHeader(Control screen, string title, Action back, Action<Opponents>? chooseOpponents)
    {
        var band = new Panel { AnchorRight = 1, OffsetBottom = HeaderHeight, MouseFilter = Control.MouseFilterEnum.Stop };
        band.AddThemeStyleboxOverride("panel", Band(0.85f, top: false));
        screen.AddChild(band);
        var bar = new HBoxContainer { AnchorRight = 1, OffsetLeft = Compact ? 16 : Px(24), OffsetRight = Compact ? -16 : -Px(24), OffsetBottom = HeaderHeight };
        bar.AddThemeConstantOverride("separation", Compact ? 12 : Px(20));
        screen.AddChild(bar);

        var left = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, CustomMinimumSize = new Vector2(Compact ? 200 : Px(260), 0) };
        left.AddThemeConstantOverride("separation", 0);
        if (!Compact)
        {
            var link = TitleLink("←  " + Loc.T("Menu"), Px(15), Loc.T("Back to the menu"));
            link.Pressed += back;
            PadFocus.BackButton(link);
            left.AddChild(link);
        }
        else
        {
            // No link on a handheld screen, but B still goes back through an unseen one.
            var hidden = new Button { Flat = true, FocusMode = Control.FocusModeEnum.None, MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = Colors.Transparent };
            hidden.Pressed += back;
            PadFocus.UnseenBackButton(hidden);
            bar.AddChild(hidden);
        }
        left.AddChild(RoundStyle.Title(title.ToUpperInvariant(), Compact ? 28 : Px(34)));
        bar.AddChild(left);

        bar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        if (chooseOpponents is not null)
        {
            if (Compact) bar.AddChild(RoundStyle.Key("ZL"));
            var labels = Compact ? new[] { Loc.T("Computer"), Loc.T("Hotseat"), Loc.T("Online") } : new[] { Loc.T("Vs computer"), Loc.T("Hotseat"), Loc.T("Online") };
            var (strip, tabs) = RoundStyle.Switch(labels, Compact ? 17 : Px(19), i => chooseOpponents((Opponents)i), titles: true, height: Compact ? 36 : Px(40));
            strip.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            foreach (var tab in tabs) tab.CustomMinimumSize = new Vector2(Mathf.Max(Compact ? 130 : Px(190), tab.CustomMinimumSize.X), tab.CustomMinimumSize.Y);
            OpponentTabs = tabs;
            bar.AddChild(strip);
            if (Compact) bar.AddChild(RoundStyle.Key("ZR"));
        }
        bar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        HeaderRight.CustomMinimumSize = new Vector2(Compact ? 200 : Px(260), 0);
        HeaderRight.Alignment = BoxContainer.AlignmentMode.End;
        HeaderRight.AddThemeConstantOverride("separation", 10);
        bar.AddChild(HeaderRight);
    }

    private void BuildBody(Control screen, bool nav, bool aside)
    {
        float pad = Compact ? 12 : Px(18);
        var row = new HBoxContainer
        {
            AnchorRight = 1, AnchorBottom = 1, OffsetLeft = Compact ? 12 : Px(20), OffsetRight = Compact ? -12 : -Px(20),
            OffsetTop = HeaderHeight + pad, OffsetBottom = -FooterHeight - pad,
        };
        row.AddThemeConstantOverride("separation", Compact ? 12 : Px(16));
        screen.AddChild(row);

        var navScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        Nav.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        Nav.AddThemeConstantOverride("separation", Compact ? 1 : 2);
        navScroll.AddChild(Nav);
        NavPanel = RoundStyle.Framed(navScroll, Px(16));
        NavPanel.CustomMinimumSize = new Vector2(Compact ? 200 : Px(250), 0);
        NavPanel.Visible = nav;
        row.AddChild(NavPanel);

        var centerScroll = new ScrollContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        Center.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        Center.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        Center.AddThemeConstantOverride("separation", Compact ? 10 : Px(12));
        // A margin so a chosen tile's glow isn't cut off at the edges.
        var margin = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        foreach (var side in new[] { "left", "top", "right", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 6);
        margin.AddChild(Center);
        centerScroll.AddChild(margin);
        row.AddChild(centerScroll);

        Aside.AddThemeConstantOverride("separation", Compact ? 8 : Px(10));
        var asideScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        Aside.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        Aside.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        asideScroll.AddChild(Aside);
        AsidePanel = RoundStyle.Framed(asideScroll, Px(16));
        AsidePanel.CustomMinimumSize = new Vector2(Compact ? 270 : Px(290), 0);
        AsidePanel.Visible = aside;
        row.AddChild(AsidePanel);
    }

    private void BuildFooter(Control screen)
    {
        var band = new Panel { AnchorTop = 1, AnchorRight = 1, AnchorBottom = 1, OffsetTop = -FooterHeight, MouseFilter = Control.MouseFilterEnum.Stop };
        band.AddThemeStyleboxOverride("panel", Band(0.92f, top: true));
        screen.AddChild(band);
        var bar = new HBoxContainer { AnchorTop = 1, AnchorRight = 1, AnchorBottom = 1, OffsetTop = -FooterHeight, OffsetLeft = Compact ? 18 : Px(24), OffsetRight = Compact ? -18 : -Px(24) };
        bar.AddThemeConstantOverride("separation", Compact ? 22 : Px(16));
        screen.AddChild(bar);
        FooterHint = RoundStyle.Label("", Compact ? 15 : Px(14), RoundStyle.Dim);
        FooterHint.VerticalAlignment = VerticalAlignment.Center;
        FooterHint.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        FooterHint.ClipText = true;
        FooterHint.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        bar.AddChild(FooterHint);
        FooterButtons.AddThemeConstantOverride("separation", Compact ? 22 : Px(16));
        FooterButtons.Alignment = BoxContainer.AlignmentMode.End;
        bar.AddChild(FooterButtons);
    }

    /// <summary>Shows the controller's buttons in the footer (handheld screen): what each does, and B to go back at the right.</summary>
    public void SetPadHints(params (string Button, string Does)[] hints)
    {
        RoundStyle.Clear(FooterButtons);
        FooterHint.Visible = false;
        FooterButtons.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        if (hints.Length > 0) FooterButtons.AddChild(RoundStyle.HintBar(hints));
        FooterButtons.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        FooterButtons.AddChild(RoundStyle.HintBar(("B", Loc.T("Back"))));
    }

    /// <summary>A footer button: every button has the same text, size and height; the main one only has the highlight fill.</summary>
    public Button FooterButton(string text, Action action, bool primary = false)
    {
        var button = RoundStyle.Button(text, primary ? RoundKind.Primary : RoundKind.Button, Px(16));
        Pad(button, Px(23), 0);
        button.CustomMinimumSize = new Vector2(0, Px(41));
        button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        button.Pressed += action;
        FooterButtons.AddChild(button);
        return button;
    }

    /// <summary>A button in the header's right slot.</summary>
    public Button HeaderLink(string text, Action action, string tip)
    {
        var button = RoundStyle.Button(text, RoundKind.Button, Compact ? 16 : Px(17));
        button.CustomMinimumSize = new Vector2(Compact ? 0 : Px(260), Px(38));
        button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        button.TooltipText = tip;
        button.Pressed += action;
        HeaderRight.AddChild(button);
        return button;
    }

    /// <summary>The dark band behind the header or the footer, a gold line along its inner edge.</summary>
    public static StyleBoxFlat Band(float alpha, bool top)
    {
        var box = new StyleBoxFlat { BgColor = new Color(10 / 255f, 7 / 255f, 19 / 255f, alpha), BorderColor = new Color("e2b04a") with { A = 0.5f } };
        if (top) box.BorderWidthTop = 2; else box.BorderWidthBottom = 2;
        return box;
    }

    /// <summary>A link in gold capitals.</summary>
    private static Button TitleLink(string text, int size, string tip)
    {
        var link = new Button { Text = text.ToUpperInvariant(), Flat = true, TooltipText = tip, FocusMode = Control.FocusModeEnum.All, Alignment = HorizontalAlignment.Left };
        link.AddThemeFontSizeOverride("font_size", size);
        if (RoundStyle.SpacedTitleFont(size) is { } font)
            link.AddThemeFontOverride("font", new FontVariation { BaseFont = font, SpacingGlyph = Mathf.RoundToInt(size * 0.14f) });
        foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" })
            link.AddThemeColorOverride(state, state == "font_color" ? RoundStyle.Gold : RoundStyle.TextOnHighlight);
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" }) link.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        link.AddThemeStyleboxOverride("focus", new RoundFrame { Fill = Colors.Transparent, Line = RoundStyle.LineBright with { A = 0.6f }, Radius = 6, Padding = Vector2.Zero });
        return link;
    }

    // ---------------------------------------------------------------- pieces

    /// <summary>A section's name in gold Bebas capitals (the nav's groups, the side panel's parts).</summary>
    public Label Heading(string text, float size = 17)
    {
        var label = RoundStyle.Title(text.ToUpperInvariant(), Compact ? Mathf.RoundToInt(size) : Px(size));
        if (RoundStyle.TitleFont is { } font)
            label.AddThemeFontOverride("font", new FontVariation { BaseFont = font, SpacingGlyph = Mathf.RoundToInt(size * 0.12f) });
        return label;
    }

    /// <summary>The thin gold line between parts, fading out at its ends, with <paramref name="margin"/> above and below.</summary>
    public Control Divider(float margin = 0) => new FadeDivider { CustomMinimumSize = new Vector2(0, 1 + 2 * Px(margin)) };

    /// <summary>Sets a button's room around its text in every state (the mockups' padding plus the line).</summary>
    public static void Pad(Button button, float across, float down)
    {
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
            if (button.HasThemeStyleboxOverride(state) && button.GetThemeStylebox(state) is RoundFrame frame)
                frame.Padding = new Vector2(across, down);
    }

    /// <summary>A row of the nav: chosen, it is the highlighted one.</summary>
    public Button NavItem(string text, bool chosen, Action pressed, bool enabled = true)
    {
        var item = RoundStyle.Button(text, chosen ? RoundKind.Chosen : RoundKind.Flat, Compact ? 15 : Px(16));
        item.Alignment = HorizontalAlignment.Left;
        Pad(item, Px(10), Compact ? 4 : Px(6));
        item.Disabled = !enabled;
        // A choice that can't change (a room already open) still reads as the list does.
        item.AddThemeColorOverride("font_disabled_color", chosen ? RoundStyle.TextOnHighlight : RoundStyle.Text);
        item.AddThemeStyleboxOverride("disabled", item.GetThemeStylebox("normal"));
        RoundStyle.ListRow(item, chosen);
        item.Pressed += pressed;
        return item;
    }

    /// <summary>
    /// The kinds of game down the left: the content's formats ("Constructed"), the game modes ("Variants") and, when cards
    /// can be opened, draft and sealed ("Limited"). <paramref name="enabled"/> false shows the choice without letting it change.
    /// </summary>
    public void BuildFormatNav(string chosen, Action<string> choose, bool enabled = true, OnlineChoices? online = null, bool showFormats = true)
    {
        RoundStyle.Clear(Nav);
        var formats = App.Instance.Formats.Where(f => !f.Limited).ToList();
        if (online is not null)
        {
            // Playing online: open a room of one's own or join someone else's, above the kinds of game.
            if (!Compact) Nav.AddChild(Indent(Heading(Loc.T("Online"))));
            Nav.AddChild(NavItem(Loc.T("Open a room"), !online.Joining, online.OpenRoom));
            Nav.AddChild(NavItem(Loc.T("Join a game"), online.Joining, online.Join));
            if (!showFormats) return;
            Nav.AddChild(Divider(Compact ? 6 : 8));
        }
        if (Compact)
        {
            // L and R go through the kinds of game; only the chosen one's section is open, the others a line each.
            var head = new HBoxContainer();
            head.AddThemeConstantOverride("separation", 6);
            head.AddChild(RoundStyle.Key("L"));
            var title = Heading(Loc.T("Format"), 15);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            head.AddChild(title);
            head.AddChild(RoundStyle.Key("R"));
            Nav.AddChild(head);
        }
        int start = Nav.GetChildCount();
        void Section(string name, IEnumerable<(string Id, string Name, string Tip)> items, bool first, bool joined = false)
        {
            var list = items.ToList();
            if (list.Count == 0) return;
            if (Compact && list.All(i => i.Id != chosen))
            {
                var closed = NavItem((joined ? string.Join(" · ", list.Select(i => i.Name)) : name) + " ▸", false, () => choose(list[0].Id), enabled);
                RoundStyle.ListRow(closed, false, null, RoundStyle.Dim);
                closed.TooltipText = string.Join(", ", list.Select(i => i.Name));
                Nav.AddChild(closed);
                return;
            }
            if (Compact && Nav.GetChildCount() > start)
            {
                // A handheld screen names the open section only when closed ones come before it.
                Nav.AddChild(Divider(6));
                Nav.AddChild(Indent(Heading(name, 15)));
            }
            else if (!Compact)
            {
                if (!first) Nav.AddChild(Divider(8));
                Nav.AddChild(Indent(Heading(name)));
            }
            foreach (var (id, label, tip) in list)
            {
                var item = NavItem(label, id == chosen, () => choose(id), enabled || id == chosen);
                item.TooltipText = tip;
                Nav.AddChild(item);
            }
        }
        Section(Loc.T("Constructed"), formats.Where(f => f.Mode is null).Select(f => (f.Id, Loc.Content(f.Name), Loc.Content(f.Description))), true);
        Section(Loc.T("Variants"), formats.Where(f => f.Mode is not null).Select(f => (f.Id, Loc.Content(f.Name), Loc.Content(f.Description))), false);
        if (App.Instance.Cards is not null)
            Section(Loc.T("Limited"), new[] { ("draft", Loc.T("Draft"), DraftText), ("sealed", Loc.T("Sealed"), SealedText) }, false, joined: true);
    }

    /// <summary>The online rows of the nav: whether joining is the page shown, and what each row does.</summary>
    public sealed record OnlineChoices(bool Joining, Action OpenRoom, Action Join);

    public static string DraftText => Loc.T("Open boosters at a table, take one card and pass the rest. With what you took you build a deck and play the event's rounds.");
    public static string SealedText => Loc.T("Open six boosters, build a deck from what you get and play the event's rounds.");

    private MarginContainer Indent(Control content)
    {
        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", Px(10));
        margin.AddThemeConstantOverride("margin_bottom", Px(8));
        margin.AddChild(content);
        return margin;
    }

    /// <summary>A grid label and value, as the side panel lists the rules.</summary>
    public GridContainer Facts(IEnumerable<(string Label, string Value)> facts)
    {
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", Px(14));
        grid.AddThemeConstantOverride("v_separation", Px(6));
        foreach (var (label, value) in facts)
        {
            grid.AddChild(RoundStyle.Label(label, Compact ? 15 : Px(15), RoundStyle.Dim));
            var text = RoundStyle.Label(value, Compact ? 15 : Px(15));
            text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            RoundStyle.Wrap(text);
            grid.AddChild(text);
        }
        return grid;
    }

    /// <summary>The rules a format sets for the game, as the side panel lists them.</summary>
    public static List<(string, string)> RulesOf(FormatRules format)
    {
        string size = format.MaxDeckSize is { } max && max == format.MinDeckSize ? Loc.T($"{max} cards") : Loc.T($"{format.MinDeckSize}+ cards");
        string copies = format.MaxCopies == 1 ? Loc.T("one of each") : Loc.T($"up to {format.MaxCopies} of each");
        var facts = new List<(string, string)> { (Loc.T("Life"), format.StartingLife.ToString()), (Loc.T("Deck"), $"{size}, {copies}") };
        facts.Add((Loc.T("Commander"), format.Commander ? Loc.T("Yes, with commander tax") : Loc.T("No")));
        if (format.Commander) facts.Add((Loc.T("Commander damage"), "21"));
        if (format.Mode is { } mode) facts.Add((Loc.T("Players"), mode.MinPlayers == mode.MaxPlayers ? $"{mode.MinPlayers}" : Loc.T($"{mode.MinPlayers} to {mode.MaxPlayers}")));
        return facts;
    }

    /// <summary>The format's rules in one line, as a handheld screen shows them under its name ("40 life · 60+ cards, up to 4 of each").</summary>
    public static string RulesLine(FormatRules format)
    {
        string size = format.MaxDeckSize is { } max && max == format.MinDeckSize ? Loc.T($"{max} cards") : Loc.T($"{format.MinDeckSize}+ cards");
        string copies = format.MaxCopies == 1 ? Loc.T("one of each") : Loc.T($"up to {format.MaxCopies} of each");
        var parts = new List<string> { Loc.T($"{format.StartingLife} life"), $"{size}, {copies}" };
        if (format.Commander) parts.Add(Loc.T("21 commander damage"));
        if (format.Mode is { } mode) parts.Add(mode.MinPlayers == mode.MaxPlayers ? Loc.T($"{mode.MinPlayers} players") : Loc.T($"{mode.MinPlayers} to {mode.MaxPlayers} players"));
        return string.Join(" · ", parts);
    }

    /// <summary>The format's name and what it is, over the middle.</summary>
    public HBoxContainer TitleBlock(string title, string description, Control? right = null)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", Px(16));
        var text = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.End };
        text.AddThemeConstantOverride("separation", Compact ? 2 : Px(4));
        text.AddChild(RoundStyle.Title(title.ToUpperInvariant(), Compact ? 28 : Px(32)));
        var line = RoundStyle.Label(description, Compact ? 14 : Px(15), RoundStyle.Dim);
        RoundStyle.Wrap(line);
        text.AddChild(line);
        row.AddChild(text);
        if (right is not null) row.AddChild(right);
        return row;
    }

    /// <summary>A small switch with its name over it (beside it on a handheld screen): the players, the table, the matches.</summary>
    public (BoxContainer Box, List<Button> Options) LabelledSwitch(string name, IReadOnlyList<string> labels, int on, Action<int> chosen, float width, bool nameLeft = false)
    {
        BoxContainer box = Compact ? new HBoxContainer() : new VBoxContainer();
        box.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        box.AddThemeConstantOverride("separation", Compact ? 6 : Px(4));
        var heading = Heading(name, 14);
        heading.HorizontalAlignment = nameLeft ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        heading.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        box.AddChild(heading);
        var (strip, options) = RoundStyle.Switch(labels, Compact ? 16 : Px(17), chosen, titles: true, height: Compact ? 25 : Px(30));
        foreach (var option in options) Pad(option, 16, 0);
        strip.CustomMinimumSize = new Vector2(Compact ? width / 1.2f : Px(width), 0);
        RoundStyle.SetSwitch(options, on, RoundStyle.Text);
        box.AddChild(strip);
        return (box, options);
    }

    // ---------------------------------------------------------------- seats

    /// <summary>What a seat card shows.</summary>
    public sealed record SeatView
    {
        public required string Who { get; init; }
        public int Number { get; init; }
        /// <summary>A short state beside the name ("ready", "connected"), shown as a green pill; null for none.</summary>
        public string? State { get; init; }
        public bool StateGood { get; init; } = true;
        /// <summary>The deck, when it is one of this device's; else <see cref="DeckName"/> shows on a plain tile.</summary>
        public DeckInfo? Deck { get; init; }
        public string? DeckName { get; init; }
        public string Line { get; init; } = "";
        public bool LineIsProblem { get; init; }
        /// <summary>The name field (editable seats); null for none.</summary>
        public LineEdit? Name { get; init; }
        /// <summary>A free seat: a dashed place with <see cref="FreeText"/> and the buttons.</summary>
        public bool Free { get; init; }
        public string FreeText { get; init; } = Loc.T("Waiting for someone to join…");
        public List<Button> Buttons { get; init; } = new();
        /// <summary>A click on the deck's art.</summary>
        public Action? DeckPressed { get; init; }
        /// <summary>On a handheld screen, A on the seat (the deck's art when null).</summary>
        public Action? Pressed { get; init; }
    }

    /// <summary>On a handheld screen, the seat the controller is on (its index from 0).</summary>
    public int FocusedSeat { get; private set; }
    private readonly List<Button> _seatFocus = new();

    /// <summary>Puts the controller on a seat (the nearest one there is).</summary>
    public void FocusSeat(int seat)
    {
        _seatFocus.RemoveAll(b => !GodotObject.IsInstanceValid(b));
        if (_seatFocus.Count == 0) return;
        var button = _seatFocus[Math.Clamp(seat, 0, _seatFocus.Count - 1)];
        Callable.From(() => { if (GodotObject.IsInstanceValid(button) && button.IsInsideTree()) button.GrabFocus(); }).CallDeferred();
    }

    /// <summary>The seats two by two, each a framed card with its deck's art (see <see cref="SeatView"/>).</summary>
    public GridContainer Seats(IEnumerable<SeatView> seats)
    {
        var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", Compact ? 12 : Px(14));
        grid.AddThemeConstantOverride("v_separation", Compact ? 12 : Px(14));
        var described = new List<(DeckTile Tile, DeckInfo Info)>();
        _seatFocus.Clear();
        foreach (var seat in seats) grid.AddChild(SeatCard(seat, described));
        if (described.Count > 0) Describe(described);
        return grid;
    }

    private static async void Describe(List<(DeckTile Tile, DeckInfo Info)> tiles)
    {
        await DeckCatalog.DescribeAsync(tiles.Select(t => t.Info).ToList());
        foreach (var (tile, info) in tiles)
            if (GodotObject.IsInstanceValid(tile) && tile.Summary is null) tile.SetSummary(DeckCatalog.Get(info));
    }

    private Control SeatCard(SeatView seat, List<(DeckTile, DeckInfo)> described)
    {
        var card = SeatCardContent(seat, described);
        if (!Compact) return card;
        // On a handheld screen the whole card takes the controller: A does the seat's action, and the screen's buttons act on it.
        // Focused, the card gets a light line inside a gold ring and a glow.
        var focus = new Button { Flat = true, FocusMode = Control.FocusModeEnum.All, MouseFilter = Control.MouseFilterEnum.Ignore };
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" }) focus.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        var ring = new StyleBoxFlat
        {
            DrawCenter = false, BorderColor = new Color("e9c065"), ShadowColor = Gold55, ShadowSize = 18, AntiAliasing = true,
            ExpandMarginLeft = 5, ExpandMarginTop = 5, ExpandMarginRight = 5, ExpandMarginBottom = 5,
        };
        ring.SetBorderWidthAll(3);
        ring.SetCornerRadiusAll(17);
        focus.AddThemeStyleboxOverride("focus", ring);
        int index = Math.Max(0, seat.Number - 1);
        focus.FocusEntered += () =>
        {
            FocusedSeat = index;
            card.AddThemeStyleboxOverride("panel", CompactCardBox(true));
        };
        focus.FocusExited += () => card.AddThemeStyleboxOverride("panel", CompactCardBox(false));
        if ((seat.Pressed ?? seat.DeckPressed) is { } pressed) focus.Pressed += pressed;
        // Over the whole card, frame included, so the ring goes round its edge.
        var holder = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        holder.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        holder.AddChild(card);
        holder.AddChild(focus);
        _seatFocus.Add(focus);
        return holder;
    }

    private static readonly Color Gold55 = new Color("f5d98f") with { A = 0.55f };

    /// <summary>A handheld seat card's box: dark, one gold line (a light one when the controller is on it).</summary>
    private static StyleBoxFlat CompactCardBox(bool focused)
    {
        var box = new StyleBoxFlat
        {
            BgColor = new Color(10 / 255f, 7 / 255f, 19 / 255f, 0.7f), BorderColor = focused ? RoundStyle.TextOnHighlight : RoundStyle.Line, AntiAliasing = true,
            ContentMarginLeft = 12, ContentMarginTop = 12, ContentMarginRight = 12, ContentMarginBottom = 12,
        };
        box.SetBorderWidthAll(focused ? 2 : 1);
        box.SetCornerRadiusAll(12);
        return box;
    }

    /// <summary>The seat's state ("ready", "connected") in a small green pill (red when it isn't good).</summary>
    private PanelContainer StatePill(string state, bool good)
    {
        var label = RoundStyle.Label(state, Compact ? 13 : Px(13));
        var pill = RoundStyle.Pill(label, good);
        if (pill.GetThemeStylebox("panel") is StyleBoxFlat box)
        {
            box.ContentMarginLeft = box.ContentMarginRight = Compact ? 8 : 9;
            box.ContentMarginTop = box.ContentMarginBottom = Compact ? 0 : 1;
        }
        // The mockups set it in the body font's medium weight, not bold.
        if (RoundStyle.BodyFont is { } font) label.AddThemeFontOverride("font", font);
        pill.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        return pill;
    }

    private PanelContainer SeatCardContent(SeatView seat, List<(DeckTile, DeckInfo)> described)
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Compact ? 6 : Px(8));
        PanelContainer card;
        if (Compact)
        {
            card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", CompactCardBox(false));
            card.AddChild(box);
            if (seat.Free) card.Modulate = Colors.White with { A = 0.75f };
        }
        else card = RoundStyle.Framed(box, Px(16));
        card.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        // The art's height inside its four-pixel ring of the deck's colors.
        float artHeight = Compact ? 96 : Px(112);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 8);
        head.AddChild(RoundStyle.Title(seat.Who.ToUpperInvariant(), Compact ? 19 : Px(20)));
        if (!Compact && seat.State is { } state) head.AddChild(StatePill(state, seat.StateGood));
        head.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        if (Compact && seat.State is { } compactState) head.AddChild(StatePill(compactState, seat.StateGood));
        if (!Compact && seat.Number > 0) head.AddChild(RoundStyle.Label(Loc.T($"Seat {seat.Number}"), Px(13), RoundStyle.Dim));
        box.AddChild(head);

        if (seat.Free && !Compact)
        {
            var place = new DashedPanel { CustomMinimumSize = new Vector2(0, artHeight + Px(56)), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            var inside = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            inside.AddThemeConstantOverride("separation", Px(10));
            var text = RoundStyle.Label(seat.FreeText, Px(16), RoundStyle.Dim);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            inside.AddChild(text);
            var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            buttons.AddThemeConstantOverride("separation", 8);
            foreach (var button in seat.Buttons) buttons.AddChild(button);
            inside.AddChild(buttons);
            place.AddChild(inside);
            box.AddChild(place);
            return card;
        }

        Control art;
        if (seat.Free)
        {
            // A free seat on a handheld screen: a dashed place where the deck goes, "Waiting…" where its name would be.
            var place = new DashedPanel { CustomMinimumSize = new Vector2(0, artHeight), Radius = 11, Fill = new Color("120d1f") };
            var name = RoundStyle.Label(Loc.T("Waiting…"), 16, RoundStyle.TextOnHighlight);
            if (RoundStyle.BoldFont is { } bold) name.AddThemeFontOverride("font", bold);
            name.VerticalAlignment = VerticalAlignment.Bottom;
            var margin = new MarginContainer();
            foreach (var (side, value) in new[] { ("left", 14), ("right", 14), ("top", 4), ("bottom", 9) }) margin.AddThemeConstantOverride("margin_" + side, value);
            margin.AddChild(name);
            place.AddChild(margin);
            art = place;
        }
        else if (seat.Deck is { } deck)
        {
            var tile = new DeckTile(deck, DeckCatalog.Get(deck), new Vector2(Compact ? 200 : Px(240), artHeight)) { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            if (seat.DeckPressed is { } pressed)
            {
                tile.Chosen += _ => pressed();
                tile.Opened += _ => pressed();
                tile.TooltipText = Loc.T("Change the deck");
            }
            else tile.FocusMode = Control.FocusModeEnum.None;
            if (Compact) tile.FocusMode = Control.FocusModeEnum.None; // the card takes the controller
            if (tile.Summary is null) described.Add((tile, deck));
            art = tile;
        }
        else
        {
            // A deck known only by name (another player's): a plain tile.
            var plain = new PanelContainer { CustomMinimumSize = new Vector2(0, artHeight) };
            plain.AddThemeStyleboxOverride("panel", new RoundFrame { Fill = new Color("120d1f"), Line = RoundStyle.Line with { A = 0.7f }, Radius = 11, Padding = new Vector2(12, 8) });
            var name = RoundStyle.Label(seat.DeckName ?? Loc.T("No deck yet"), Compact ? 16 : Px(17), seat.DeckName is null ? RoundStyle.Dim : RoundStyle.TextOnHighlight);
            name.VerticalAlignment = VerticalAlignment.Bottom;
            name.ClipText = true;
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            plain.AddChild(name);
            art = plain;
        }
        box.AddChild(art);

        var line = RoundStyle.Label(seat.Free ? Loc.T("Nobody yet") : seat.Line, Compact ? 14 : Px(14), seat.LineIsProblem ? new Color("ff9a8a") : RoundStyle.Dim);
        line.ClipText = true;
        line.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        line.TooltipText = seat.Line;
        line.MouseFilter = Control.MouseFilterEnum.Pass;
        box.AddChild(line);

        if (!Compact && (seat.Name is not null || seat.Buttons.Count > 0))
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            if (seat.Name is { } field)
            {
                row.AddChild(RoundStyle.Label(Loc.T("Name"), Px(14), RoundStyle.Dim));
                RoundStyle.StyleField(field);
                field.AddThemeFontSizeOverride("font_size", Px(15));
                field.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                field.CustomMinimumSize = new Vector2(0, Px(36));
                row.AddChild(field);
            }
            else row.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
            foreach (var button in seat.Buttons) row.AddChild(button);
            box.AddChild(row);
        }
        return card;
    }

    /// <summary>A button of a seat card.</summary>
    public Button SeatButton(string text, Action action, string tip = "")
    {
        var button = RoundStyle.Button(text, RoundKind.Button, Compact ? 14 : Px(15));
        Pad(button, Px(13), 0);
        button.CustomMinimumSize = new Vector2(0, Compact ? 34 : Px(36));
        button.TooltipText = tip;
        button.Pressed += action;
        return button;
    }

    /// <summary>The summary line of a deck for a format: its size, who leads it, and whether it is legal.</summary>
    public static (string Line, bool Problem) DeckLine(DeckInfo info, FormatRules format)
    {
        if (App.Instance.Cards is not { } cards) return ("", false);
        DeckList deck;
        try { deck = App.Instance.Decks.Peek(info); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { return (Loc.T("The deck can't be read"), true); }
        var issues = DeckValidator.Validate(deck, format, cards);
        var error = issues.FirstOrDefault(i => i.Severity == IssueSeverity.Error);
        int warnings = issues.Count(i => i.Severity != IssueSeverity.Error);
        string led = deck.Commander.Count > 0 ? " · " + Loc.T($"led by {string.Join(" & ", deck.Commander.Select(c => c.Name))}") : "";
        string text = Loc.T($"{deck.Main.Sum(e => e.Count) + deck.Commander.Sum(e => e.Count)} cards") + $"{led} · " + (error is null ? Loc.T("legal") : Loc.Said(error.Message))
                      + (warnings > 0 ? " · " + Loc.N(warnings, $"{warnings} card not fully supported", $"{warnings} cards not fully supported") : "");
        return (text, error is not null);
    }
}

/// <summary>A place drawn with a dashed gold line (a free seat), its content inside.</summary>
public partial class DashedPanel : PanelContainer
{
    public float Radius { get; set; } = 10;
    public Color Fill { get; set; } = Colors.Transparent;
    public Color Line { get; set; } = new Color("e2b04a") with { A = 0.45f };
    public float LineWidth { get; set; } = 1;
    public float Dash { get; set; } = 4;

    public DashedPanel()
    {
        var box = new StyleBoxFlat { BgColor = Colors.Transparent, ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 10, ContentMarginBottom = 10 };
        AddThemeStyleboxOverride("panel", box);
        MouseFilter = MouseFilterEnum.Pass;
    }

    public override void _Draw()
    {
        var rect = new Rect2(Vector2.Zero, Size).Grow(-0.5f);
        if (Fill.A > 0)
        {
            var fill = new StyleBoxFlat { BgColor = Fill, AntiAliasing = true };
            fill.SetCornerRadiusAll(Mathf.RoundToInt(Radius));
            DrawStyleBox(fill, new Rect2(Vector2.Zero, Size));
        }
        var line = Line;
        float r = Radius, dash = Dash, width = LineWidth;
        rect = rect.Grow(-(width - 1) / 2);
        // The straight sides dashed, the corners as quarter arcs.
        void Side(Vector2 from, Vector2 to)
        {
            if (from.DistanceTo(to) > 0) DrawDashedLine(from, to, line, width, dash, true);
        }
        var (x0, y0, x1, y1) = (rect.Position.X, rect.Position.Y, rect.End.X, rect.End.Y);
        Side(new Vector2(x0 + r, y0), new Vector2(x1 - r, y0));
        Side(new Vector2(x0 + r, y1), new Vector2(x1 - r, y1));
        Side(new Vector2(x0, y0 + r), new Vector2(x0, y1 - r));
        Side(new Vector2(x1, y0 + r), new Vector2(x1, y1 - r));
        foreach (var (center, start) in new[] { (new Vector2(x0 + r, y0 + r), Mathf.Pi), (new Vector2(x1 - r, y0 + r), 1.5f * Mathf.Pi), (new Vector2(x1 - r, y1 - r), 0f), (new Vector2(x0 + r, y1 - r), 0.5f * Mathf.Pi) })
            DrawArc(center, r, start, start + Mathf.Pi / 2, 8, line, width, true);
    }
}
