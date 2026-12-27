// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.UI.Menu;
using Godot;

namespace Arcanum.UI.Decks;

/// <summary>What a screen does with the deck chosen in the <see cref="DeckPicker"/>; a null action has no button.</summary>
public sealed record DeckPickerActions
{
    /// <summary>Open the deck to edit it.</summary>
    public Action<DeckInfo>? Open { get; init; }
    /// <summary>Look at the deck without changing it.</summary>
    public Action<DeckInfo>? View { get; init; }
    /// <summary>Set up a game with the deck.</summary>
    public Action<DeckInfo>? Play { get; init; }
    /// <summary>Start a new deck.</summary>
    public Action? New { get; init; }
    /// <summary>Import a deck list.</summary>
    public Action? Import { get; init; }
    /// <summary>The picker was closed without choosing.</summary>
    public Action? Closed { get; init; }
    /// <summary>The deck open now, chosen when the picker opens.</summary>
    public string? CurrentPath { get; init; }
    /// <summary>
    /// Choosing a deck for something (a seat of a game): the chosen deck's main button is "Use this deck", beside "View
    /// list" and "Random"; the other actions are left out.
    /// </summary>
    public Action<DeckInfo>? Use { get; init; }
    /// <summary>Only these decks are offered (those legal in a game's format), as <see cref="OnlyLabel"/> says.</summary>
    public Func<DeckInfo, bool>? Only { get; init; }
    public string? OnlyLabel { get; init; }
    /// <summary>The window's title ("Decks" when null) and a line over it (what the deck is for).</summary>
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
}

/// <summary>
/// The window to choose a deck, meant for every screen that asks for one: the player's decks and the ready-made ones
/// apart; the ready-made ones by format (a deck shows under every format it is legal in), by set, and the ones mixing
/// sets ("Custom") by kind. Each deck shows as a <see cref="DeckTile"/>; the chosen one's details (kind, set, size, price,
/// legal formats, its card types and curve) and actions show beside. A ready-made deck isn't changed: it can be copied to
/// the player's decks. On a handheld screen it takes the whole screen, in the play screens' bands, with the controller's
/// buttons along the bottom: ZL / ZR switch between the player's decks and the ready-made ones, L / R go through the
/// groups, − searches, A opens (or uses), X views, Y plays (or picks one at random), + copies, B closes.
/// </summary>
public partial class DeckPicker : Control
{
    private sealed record Group(string Section, string Label, Func<DeckInfo, DeckSummary?, bool> Holds, int Count);

    private readonly DeckPickerActions _actions;
    private readonly bool _compact;
    private readonly List<DeckInfo> _decks = new();
    private bool _premade;
    private string? _groupKey;
    private readonly HashSet<string> _closedSections = new();

    private readonly Button _mineTab, _premadeTab;
    private readonly LineEdit _search;
    private readonly VBoxContainer _nav = new();
    private readonly Label _groupTitle, _groupCount;
    private readonly GridContainer _grid = new();
    private readonly ScrollContainer _gridScroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
    private readonly VBoxContainer _detail = new();
    private readonly Godot.Timer _searchDelay = new() { WaitTime = 0.25, OneShot = true };
    private readonly List<DeckTile> _tiles = new();
    private DeckTile? _chosen;
    private Vector2 _tileSize;
    private Task? _describing;

    /// <summary>Choosing a seat's deck on a computer screen: the window the play screens' mockup draws.</summary>
    private bool Seat => _actions.Use is not null && !_compact;
    /// <summary>The tabs as a switch in Bebas capitals (the handheld layout and choosing a seat's deck).</summary>
    private bool TitleTabs => _compact || _actions.Use is not null;
    private const float S = 1.2f;
    private static int Px(float size) => Mathf.RoundToInt(size * S);

    private DeckPicker(DeckPickerActions actions, bool compact)
    {
        _actions = actions;
        _compact = compact;
        _tileSize = compact ? new Vector2(240, 104) : actions.Use is not null ? new Vector2(Px(160), Px(126)) : DeckTile.FullSize;
        _mineTab = RoundStyle.Button(Loc.T("My decks"));
        _premadeTab = RoundStyle.Button(Loc.T("Premade"));
        _search = RoundStyle.Field(Loc.T("Search decks…"));
        _groupTitle = RoundStyle.Title("", compact ? 22 : 26);
        _groupCount = RoundStyle.Label("", 15, RoundStyle.Dim);
    }

    /// <summary>Opens the picker over <paramref name="screen"/>.</summary>
    public static DeckPicker Open(Control screen, DeckPickerActions actions)
    {
        bool compact = screen.GetViewportRect().Size.X < 1700;
        var picker = new DeckPicker(actions, compact);
        screen.AddChild(picker);
        return picker;
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        ZIndex = 150;
        if (_compact) BuildCompact();
        else if (Seat) BuildSeatWindow();
        else BuildWindow();
        RoundStyle.TightLines(this);

        _searchDelay.Timeout += ShowGroup;
        AddChild(_searchDelay);

        LoadDecks();
        var current = _actions.CurrentPath is { } path ? _decks.FirstOrDefault(d => d.Path == path) : null;
        _premade = current?.IsStarter ?? _decks.All(d => d.IsStarter);
        Describe();
        ShowTab(current);
        PadFocus.Cover(this, _chosen);
    }

    /// <summary>A window over the screen, with a margin of it showing around.</summary>
    private void BuildWindow()
    {
        var dim = new ColorRect { Color = new Color(0.01f, 0.0f, 0.03f, 0.72f), MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", _compact ? 8 : 14);
        var panel = RoundStyle.Framed(box, _compact ? 12 : 20);
        // Handheld: the whole screen; else a window with a margin of the editor showing around it.
        var screen = GetViewportRect().Size;
        var window = new MarginContainer();
        window.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        int x = _compact ? 6 : (int)(screen.X * 0.035f), y = _compact ? 6 : (int)(screen.Y * 0.05f);
        foreach (var (side, value) in new[] { ("left", x), ("right", x), ("top", y), ("bottom", y) }) window.AddThemeConstantOverride("margin_" + side, value);
        window.AddChild(panel);
        AddChild(window);

        box.AddChild(BuildHeader());
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", _compact ? 10 : 18);
        box.AddChild(body);

        var navScroll = new ScrollContainer { CustomMinimumSize = new Vector2(_compact ? 190 : 250, 0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        _nav.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _nav.AddThemeConstantOverride("separation", 4);
        navScroll.AddChild(_nav);
        body.AddChild(navScroll);

        var center = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        center.AddThemeConstantOverride("separation", 8);
        var titleRow = new HBoxContainer();
        titleRow.AddThemeConstantOverride("separation", 12);
        titleRow.AddChild(_groupTitle);
        _groupCount.VerticalAlignment = VerticalAlignment.Center;
        titleRow.AddChild(_groupCount);
        center.AddChild(titleRow);
        _gridScroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        _grid.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _grid.AddThemeConstantOverride("h_separation", _compact ? 10 : 14);
        _grid.AddThemeConstantOverride("v_separation", _compact ? 10 : 14);
        // A margin so the chosen tile's glow isn't cut off.
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var side in new[] { "left", "top", "right", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 6);
        margin.AddChild(_grid);
        _gridScroll.AddChild(margin);
        _gridScroll.Resized += FitColumns;
        center.AddChild(_gridScroll);
        body.AddChild(center);

        _detail.CustomMinimumSize = new Vector2(_compact ? 290 : 380, 0);
        _detail.AddThemeConstantOverride("separation", 10);
        var detailScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = _detail.CustomMinimumSize };
        _detail.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        detailScroll.AddChild(_detail);
        body.AddChild(RoundStyle.Framed(detailScroll, _compact ? 10 : 14));

    }

    /// <summary>
    /// Choosing a seat's deck on a computer screen: a window in the middle of the screen with the title, the tabs, the
    /// formats it must be legal in and the search along its top, the groups, the decks and, beside a line, the chosen one.
    /// </summary>
    private void BuildSeatWindow()
    {
        var dim = new ColorRect { Color = new Color(5 / 255f, 3 / 255f, 10 / 255f, 0.76f), MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Px(12));
        var panel = RoundStyle.Framed(box, Px(20));
        var screen = GetViewportRect().Size;
        var size = new Vector2(Mathf.Min(Px(1300), screen.X - 40), Mathf.Min(Px(780), screen.Y - 40));
        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        panel.CustomMinimumSize = size;
        center.AddChild(panel);
        AddChild(center);

        // The header: the title, the tabs, the formats, the search and the close button.
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", Px(14));
        var title = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        title.AddThemeConstantOverride("separation", 0);
        if (_actions.Subtitle is { } subtitle)
        {
            var sub = RoundStyle.Title(subtitle.ToUpperInvariant(), Px(15), RoundStyle.Dim);
            if (RoundStyle.TitleFont is { } bebas) sub.AddThemeFontOverride("font", new FontVariation { BaseFont = bebas, SpacingGlyph = Px(2) });
            title.AddChild(sub);
        }
        title.AddChild(RoundStyle.Title((_actions.Title ?? Loc.T("Decks")).ToUpperInvariant(), Px(30)));
        header.AddChild(title);
        var strip = new PanelContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter, CustomMinimumSize = new Vector2(Px(340), 0) };
        strip.AddThemeStyleboxOverride("panel", RoundStyle.Strip());
        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 4);
        foreach (var (tab, premade) in new[] { (_mineTab, false), (_premadeTab, true) })
        {
            tab.CustomMinimumSize = new Vector2(0, Px(41));
            tab.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            tab.Pressed += () => ShowPremade(premade);
            tabs.AddChild(tab);
        }
        strip.AddChild(tabs);
        header.AddChild(strip);
        if (_actions.OnlyLabel is { } only)
        {
            var label = RoundStyle.Label(only, Px(14));
            var pill = RoundStyle.Pill(label, true);
            if (pill.GetThemeStylebox("panel") is StyleBoxFlat pillBox)
            {
                pillBox.ContentMarginLeft = pillBox.ContentMarginRight = Px(12);
                pillBox.ContentMarginTop = pillBox.ContentMarginBottom = Px(3);
            }
            if (RoundStyle.BodyFont is { } body) label.AddThemeFontOverride("font", body);
            header.AddChild(pill);
        }
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _search.PlaceholderText = Loc.T("Search decks by name…");
        _search.AddThemeFontSizeOverride("font_size", Px(15));
        _search.CustomMinimumSize = new Vector2(Px(300), Px(42));
        _search.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _search.TextChanged += _ => _searchDelay.Start();
        header.AddChild(_search);
        var close = Action("✕", Cancel);
        close.AddThemeColorOverride("font_color", RoundStyle.Gold);
        close.AddThemeFontSizeOverride("font_size", Px(18));
        close.CustomMinimumSize = new Vector2(Px(42), Px(42));
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.TooltipText = Loc.T("Close");
        PadFocus.BackButton(close);
        header.AddChild(close);
        box.AddChild(header);
        box.AddChild(new RoundDivider { CustomMinimumSize = new Vector2(0, 8) });

        var bodyRow = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        bodyRow.AddThemeConstantOverride("separation", Px(16));
        box.AddChild(bodyRow);

        var navScroll = new ScrollContainer { CustomMinimumSize = new Vector2(Px(230), 0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        _nav.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _nav.AddThemeConstantOverride("separation", Px(2));
        navScroll.AddChild(_nav);
        bodyRow.AddChild(navScroll);

        var middle = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        middle.AddThemeConstantOverride("separation", Px(10));
        var titleRow = new HBoxContainer();
        titleRow.AddThemeConstantOverride("separation", Px(10));
        _groupTitle.AddThemeFontSizeOverride("font_size", Px(24));
        titleRow.AddChild(_groupTitle);
        _groupCount.AddThemeFontSizeOverride("font_size", Px(16));
        _groupCount.VerticalAlignment = VerticalAlignment.Bottom;
        _groupCount.SizeFlagsVertical = SizeFlags.ShrinkEnd;
        titleRow.AddChild(_groupCount);
        middle.AddChild(titleRow);
        _gridScroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        _grid.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _grid.AddThemeConstantOverride("h_separation", Px(12));
        _grid.AddThemeConstantOverride("v_separation", Px(12));
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var side in new[] { "left", "top", "right", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 6);
        margin.AddChild(_grid);
        _gridScroll.AddChild(margin);
        _gridScroll.Resized += FitColumns;
        middle.AddChild(_gridScroll);
        bodyRow.AddChild(middle);

        // The chosen deck, beside a line.
        var line = new ColorRect { Color = new Color("e2b04a") with { A = 0.35f }, CustomMinimumSize = new Vector2(1, 0), MouseFilter = MouseFilterEnum.Ignore };
        bodyRow.AddChild(line);
        _detail.AddThemeConstantOverride("separation", Px(10));
        _detail.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _detail.SizeFlagsVertical = SizeFlags.ExpandFill;
        var detailScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(Px(290) - Px(16), 0) };
        detailScroll.AddChild(_detail);
        bodyRow.AddChild(detailScroll);
    }

    private readonly Label _navHeading = RoundStyle.Title("", 17);
    private Control? _searchHint;

    /// <summary>
    /// The handheld layout: the whole screen, the title and the switch in a band at the top, the groups, the decks and the
    /// chosen one's details below, and the controller's buttons in a band at the bottom.
    /// </summary>
    private void BuildCompact()
    {
        MenuKit.AddBackdrop(this);
        const float bandHeight = 60, footHeight = 44;
        var band = new Panel { AnchorRight = 1, OffsetBottom = bandHeight, MouseFilter = MouseFilterEnum.Stop };
        band.AddThemeStyleboxOverride("panel", PlayFrame.Band(0.85f, top: false));
        AddChild(band);
        var header = new HBoxContainer { AnchorRight = 1, OffsetLeft = 16, OffsetRight = -16, OffsetBottom = bandHeight };
        header.AddThemeConstantOverride("separation", 12);
        AddChild(header);
        var title = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, CustomMinimumSize = new Vector2(260, 0) };
        title.AddThemeConstantOverride("separation", 0);
        if (_actions.Subtitle is { } subtitle) title.AddChild(RoundStyle.Title(subtitle.ToUpperInvariant(), 13, RoundStyle.Dim));
        title.AddChild(RoundStyle.Title((_actions.Title ?? Loc.T("Decks")).ToUpperInvariant(), 26));
        header.AddChild(title);
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        header.AddChild(Centered(RoundStyle.Key("ZL")));
        var strip = new PanelContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        strip.AddThemeStyleboxOverride("panel", RoundStyle.Strip());
        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 3);
        foreach (var (tab, premade) in new[] { (_mineTab, false), (_premadeTab, true) })
        {
            tab.CustomMinimumSize = new Vector2(168, 34);
            tab.FocusMode = FocusModeEnum.None;
            tab.Pressed += () => ShowPremade(premade);
            tabs.AddChild(tab);
        }
        strip.AddChild(tabs);
        header.AddChild(strip);
        header.AddChild(Centered(RoundStyle.Key("ZR")));
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var right = new HBoxContainer { CustomMinimumSize = new Vector2(260, 0), Alignment = BoxContainer.AlignmentMode.End };
        if (_actions.OnlyLabel is { } only) right.AddChild(Centered(RoundStyle.Pill(RoundStyle.Label(only, 14), true)));
        if (_actions.New is { } create && _actions.Use is null) right.AddChild(Centered(Action(Loc.T("+ New deck"), () => { Close(); create(); })));
        header.AddChild(right);
        // No close button on the screen: B goes back through an unseen one.
        var back = new Button { Flat = true, FocusMode = FocusModeEnum.None, MouseFilter = MouseFilterEnum.Ignore, Modulate = Colors.Transparent };
        back.Pressed += Cancel;
        PadFocus.UnseenBackButton(back);
        header.AddChild(back);

        var body = new HBoxContainer { AnchorRight = 1, AnchorBottom = 1, OffsetLeft = 12, OffsetRight = -12, OffsetTop = bandHeight + 12, OffsetBottom = -footHeight - 12 };
        body.AddThemeConstantOverride("separation", 12);
        AddChild(body);

        var navBox = new VBoxContainer();
        navBox.AddThemeConstantOverride("separation", 4);
        var navHead = new HBoxContainer();
        navHead.AddThemeConstantOverride("separation", 6);
        navHead.AddChild(RoundStyle.Key("L"));
        _navHeading.HorizontalAlignment = HorizontalAlignment.Center;
        _navHeading.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        navHead.AddChild(_navHeading);
        navHead.AddChild(RoundStyle.Key("R"));
        navBox.AddChild(navHead);
        var navScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        _nav.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _nav.AddThemeConstantOverride("separation", 1);
        navScroll.AddChild(_nav);
        navBox.AddChild(navScroll);
        var navPanel = RoundStyle.Framed(navBox, 16);
        navPanel.CustomMinimumSize = new Vector2(200, 0);
        body.AddChild(navPanel);

        var center = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        center.AddThemeConstantOverride("separation", 8);
        var titleRow = new HBoxContainer();
        titleRow.AddThemeConstantOverride("separation", 10);
        titleRow.AddChild(_groupTitle);
        _groupCount.VerticalAlignment = VerticalAlignment.Center;
        _groupCount.AddThemeFontSizeOverride("font_size", 14);
        titleRow.AddChild(_groupCount);
        titleRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        // − types the search; the field shows once there is something in it.
        var hint = new HBoxContainer();
        hint.AddThemeConstantOverride("separation", 7);
        hint.AddChild(Centered(RoundStyle.Key("−")));
        hint.AddChild(RoundStyle.Label(Loc.T("Search by name"), 14, RoundStyle.Dim));
        _searchHint = hint;
        titleRow.AddChild(hint);
        _search.CustomMinimumSize = new Vector2(240, 34);
        _search.Visible = false;
        _search.TextChanged += _ => _searchDelay.Start();
        _search.FocusExited += () => ShowSearch(_search.Text.Length > 0);
        titleRow.AddChild(_search);
        center.AddChild(titleRow);
        _gridScroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        _grid.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _grid.AddThemeConstantOverride("h_separation", 10);
        _grid.AddThemeConstantOverride("v_separation", 10);
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var side in new[] { "left", "top", "right", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 6);
        margin.AddChild(_grid);
        _gridScroll.AddChild(margin);
        _gridScroll.Resized += FitColumns;
        center.AddChild(_gridScroll);
        body.AddChild(center);

        _detail.AddThemeConstantOverride("separation", 8);
        _detail.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var detailScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
        detailScroll.AddChild(_detail);
        var detailPanel = RoundStyle.Framed(detailScroll, 16);
        detailPanel.CustomMinimumSize = new Vector2(270, 0);
        body.AddChild(detailPanel);

        var foot = new Panel { AnchorTop = 1, AnchorRight = 1, AnchorBottom = 1, OffsetTop = -footHeight, MouseFilter = MouseFilterEnum.Stop };
        foot.AddThemeStyleboxOverride("panel", PlayFrame.Band(0.92f, top: true));
        AddChild(foot);
        var bar = new HBoxContainer { AnchorTop = 1, AnchorRight = 1, AnchorBottom = 1, OffsetTop = -footHeight, OffsetLeft = 18, OffsetRight = -18 };
        AddChild(bar);
        bar.AddChild(_actions.Use is not null
            ? RoundStyle.HintBar(("A", Loc.T("Use this deck")), ("X", Loc.T("View list")), ("Y", Loc.T("Random")), ("L R", Loc.T("Group")))
            : RoundStyle.HintBar(("A", Loc.T("Open")), ("X", Loc.T("View")), ("Y", Loc.T("Play")), ("+", Loc.T("Copy to my decks")), ("L R", Loc.T("Group"))));
        bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        bar.AddChild(RoundStyle.HintBar(("B", Loc.T("Back"))));
    }

    private static Control Centered(Control control)
    {
        control.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        return control;
    }

    /// <summary>Handheld: the search field in place of its hint (shown while something is searched).</summary>
    private void ShowSearch(bool show)
    {
        _search.Visible = show;
        if (_searchHint is not null) _searchHint.Visible = !show;
    }

    /// <summary>The decks offered: all of them, or those <see cref="DeckPickerActions.Only"/> lets through.</summary>
    private void LoadDecks()
    {
        _decks.Clear();
        _decks.AddRange(App.Instance.Decks.List(App.Instance.Module).Where(d => _actions.Only?.Invoke(d) ?? true));
    }

    private Control BuildHeader()
    {
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 12);
        var title = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        title.AddThemeConstantOverride("separation", 0);
        if (_actions.Subtitle is { } subtitle) title.AddChild(RoundStyle.Title(subtitle.ToUpperInvariant(), _compact ? 14 : 16, RoundStyle.Dim));
        title.AddChild(RoundStyle.Title(_actions.Title ?? Loc.T("Decks"), _compact ? 28 : 34));
        header.AddChild(title);
        var strip = new PanelContainer();
        strip.AddThemeStyleboxOverride("panel", RoundStyle.Strip());
        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 4);
        foreach (var (tab, premade) in new[] { (_mineTab, false), (_premadeTab, true) })
        {
            tab.CustomMinimumSize = new Vector2(_compact ? 130 : 160, 38);
            tab.Pressed += () => { if (_premade != premade) { _premade = premade; _groupKey = null; ShowTab(null); } };
            tabs.AddChild(tab);
        }
        strip.AddChild(tabs);
        header.AddChild(strip);
        if (_actions.OnlyLabel is { } only)
        {
            var chip = RoundStyle.Pill(RoundStyle.Label(only, _compact ? 13 : 14), true);
            header.AddChild(chip);
        }
        _search.CustomMinimumSize = new Vector2(_compact ? 200 : 300, 40);
        _search.TextChanged += _ => _searchDelay.Start();
        header.AddChild(_search);
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        if (_actions.Import is { } import && !_compact) header.AddChild(Action(Loc.T("Import list"), () => { Close(); import(); }));
        if (_actions.New is { } create) header.AddChild(Action(Loc.T("+ New deck"), () => { Close(); create(); }));
        var close = Action("✕", Cancel);
        close.CustomMinimumSize = new Vector2(44, 40);
        close.TooltipText = Loc.T("Close");
        PadFocus.BackButton(close);
        header.AddChild(close);
        return header;
    }

    private static Button Action(string text, Action action, RoundKind kind = RoundKind.Button)
    {
        var button = RoundStyle.Button(text, kind);
        button.CustomMinimumSize = new Vector2(0, 40);
        button.Pressed += action;
        return button;
    }

    // ---------------------------------------------------------------- summaries

    /// <summary>Works out the decks' summaries in the background; the groups and tiles fill in when they are known.</summary>
    private async void Describe()
    {
        _describing = DeckCatalog.DescribeAsync(_decks);
        await _describing;
        if (!IsInsideTree()) return;
        _describing = null;
        foreach (var tile in _tiles) if (tile.Summary is null) tile.SetSummary(DeckCatalog.Get(tile.Info));
        BuildNav();
        if (_chosen is not null) ShowDetail(_chosen);
    }

    private bool Describing => _describing is not null;

    /// <summary>Shows the player's decks or the premade ones.</summary>
    public void ShowPremade(bool premade)
    {
        if (_premade == premade) return;
        _premade = premade;
        _groupKey = null;
        ShowTab(null);
    }

    // ---------------------------------------------------------------- groups

    private List<Group> Groups()
    {
        var groups = new List<Group>();
        var decks = _decks.Where(d => d.IsStarter == _premade).Select(d => (Info: d, Summary: DeckCatalog.Get(d))).ToList();
        var formats = App.Instance.Formats.Where(f => !f.Limited).ToList();
        if (!_premade)
        {
            groups.Add(new Group("", Loc.T("All my decks"), (_, _) => true, decks.Count));
            foreach (var format in formats)
                if (decks.Count(d => d.Info.FormatId == format.Id) is var n and > 0)
                    groups.Add(new Group(Loc.T("By format"), Loc.Content(format.Name), (d, _) => d.FormatId == format.Id, n));
            return groups;
        }
        if (Describing || _actions.Only is not null)
        {
            groups.Add(new Group("", _actions.Only is null ? Loc.T("All premade decks") : Loc.T("All"), (_, _) => true, decks.Count));
            if (Describing) return groups;
        }
        // Offering only some decks (those legal in a game's format), the formats aren't a way to find them.
        foreach (var format in _actions.Only is null ? formats : new List<Arcanum.Data.Formats.FormatRules>())
            if (decks.Count(d => d.Summary?.LegalFormats.Contains(format.Id) == true) is var n and > 0)
                groups.Add(new Group(Loc.T("By format"), Loc.Content(format.Name), (_, s) => s?.LegalFormats.Contains(format.Id) == true, n));
        var sets = App.Instance.Play?.Cards.Sets ?? Array.Empty<SetInfo>();
        foreach (var set in decks.Where(d => d.Summary?.Set is not null).GroupBy(d => d.Summary!.Set!)
                     .OrderByDescending(g => sets.FirstOrDefault(s => s.Code == g.Key)?.Released ?? "").ThenBy(g => g.Key))
        {
            var name = sets.FirstOrDefault(s => s.Code == set.Key)?.Name ?? set.Key.ToUpperInvariant();
            string code = set.Key;
            groups.Add(new Group(Loc.T("By set"), $"{code.ToUpperInvariant()} · {name}", (_, s) => s?.Set == code, set.Count()));
        }
        foreach (var kind in decks.Where(d => d.Summary is { Set: null }).GroupBy(d => d.Summary!.Kind).OrderBy(g => g.Key))
        {
            string k = kind.Key;
            groups.Add(new Group(Loc.T("Custom"), k, (_, s) => s is { Set: null } && s.Kind == k, kind.Count()));
        }
        return groups;
    }

    private static string KeyOf(Group group) => group.Section + "|" + group.Label;

    private void ShowTab(DeckInfo? choose)
    {
        var off = TitleTabs ? RoundKind.Flat : RoundKind.Button;
        var on = TitleTabs ? RoundKind.Chosen : RoundKind.Primary;
        RoundStyle.StyleButton(_mineTab, _premade ? off : on);
        RoundStyle.StyleButton(_premadeTab, _premade ? on : off);
        _mineTab.Text = Loc.T($"My decks  {_decks.Count(d => !d.IsStarter)}");
        _premadeTab.Text = Loc.T($"Premade  {_decks.Count(d => d.IsStarter)}");
        if (TitleTabs)
        {
            int size = _compact ? 17 : Px(19);
            foreach (var tab in new[] { _mineTab, _premadeTab })
            {
                tab.Text = tab.Text.Replace("  ", " ").ToUpperInvariant();
                tab.AddThemeFontSizeOverride("font_size", size);
                if (RoundStyle.SpacedTitleFont(size) is { } font) tab.AddThemeFontOverride("font", font);
                tab.RemoveMeta("tight");
                RoundStyle.Tighten(tab);
                if (tab != (_premade ? _premadeTab : _mineTab)) tab.AddThemeColorOverride("font_color", RoundStyle.Text);
            }
        }
        BuildNav();
        ShowGroup();
        if (choose is not null && _tiles.FirstOrDefault(t => t.Info.Path == choose.Path) is { } tile) Choose(tile);
    }

    /// <summary>The groups down the left, by section; a section's name opens or closes it.</summary>
    private void BuildNav()
    {
        RoundStyle.Clear(_nav);
        var groups = Groups();
        if (_groupKey is null || groups.All(g => KeyOf(g) != _groupKey)) _groupKey = groups.Count > 0 ? KeyOf(groups[0]) : null;
        var chosenGroup = groups.FirstOrDefault(g => KeyOf(g) == _groupKey);
        _navHeading.Text = (chosenGroup is { Section.Length: > 0 } ? chosenGroup.Section : Loc.T("Groups")).ToUpperInvariant();
        string? section = null;
        foreach (var group in groups)
        {
            if (group.Section != section)
            {
                section = group.Section;
                if (section.Length > 0)
                {
                    string name = section;
                    bool closed = _closedSections.Contains(name);
                    var head = RoundStyle.Button((closed ? "▸  " : "▾  ") + name.ToUpperInvariant(), RoundKind.Button, 15);
                    head.Alignment = HorizontalAlignment.Left;
                    head.Flat = true;
                    head.AddThemeColorOverride("font_color", RoundStyle.Gold);
                    if (Seat)
                    {
                        // A heading in gold Bebas capitals, as the window's mockup draws the groups' sections.
                        head.Text = name.ToUpperInvariant() + (closed ? "  ▸" : "");
                        head.AddThemeFontSizeOverride("font_size", Px(17));
                        if (RoundStyle.TitleFont is { } bebas) head.AddThemeFontOverride("font", new FontVariation { BaseFont = bebas, SpacingGlyph = Px(2) });
                        PlayFrame.Pad(head, Px(8), Px(2));
                    }
                    RoundStyle.ListRow(head, false, null, RoundStyle.Gold);
                    head.Pressed += () => { if (!_closedSections.Remove(name)) _closedSections.Add(name); BuildNav(); };
                    _nav.AddChild(head);
                }
            }
            if (section.Length > 0 && _closedSections.Contains(section)) continue;
            var key = KeyOf(group);
            var item = RoundStyle.Button("", key == _groupKey ? RoundKind.Chosen : RoundKind.Flat, 15);
            item.CustomMinimumSize = new Vector2(0, _compact ? 30 : Seat ? Px(30) : 38);
            item.ClipText = true;
            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.SetAnchorsPreset(LayoutPreset.FullRect);
            row.OffsetLeft = 12; row.OffsetRight = -10;
            var label = RoundStyle.Label(group.Label, Seat ? Px(15) : 15, key == _groupKey ? RoundStyle.TextOnHighlight : RoundStyle.Text);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            label.ClipText = true;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            label.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(label);
            var count = RoundStyle.Label(group.Count.ToString(), Seat ? Px(15) : 14, RoundStyle.Dim);
            count.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(count);
            item.AddChild(row);
            RoundStyle.ListRow(item, key == _groupKey, label);
            item.TooltipText = group.Label;
            item.Pressed += () => { _groupKey = key; BuildNav(); ShowGroup(); };
            _nav.AddChild(item);
        }
        if (_premade && Describing) _nav.AddChild(RoundStyle.Label(Loc.T("Sorting the decks by format and set…"), 14, RoundStyle.Dim));
    }

    /// <summary>The chosen group's decks (those whose name has the searched words) as tiles.</summary>
    private void ShowGroup()
    {
        var group = Groups().FirstOrDefault(g => KeyOf(g) == _groupKey);
        var words = _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var decks = _decks.Where(d => d.IsStarter == _premade)
            .Where(d => group is null || group.Holds(d, DeckCatalog.Get(d)))
            .Where(d => words.All(w => d.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(d => DeckTile.DisplayName(d), StringComparer.OrdinalIgnoreCase)
            .ToList();
        _groupTitle.Text = group?.Label ?? (_premade ? Loc.T("Premade") : Loc.T("My decks"));
        _groupCount.Text = decks.Count == 1 ? Loc.T("1 deck") : Loc.T($"{decks.Count} decks");
        foreach (var tile in _tiles) tile.QueueFree();
        _tiles.Clear();
        _chosen = null;
        foreach (var deck in decks)
        {
            var tile = new DeckTile(deck, DeckCatalog.Get(deck), _tileSize);
            tile.Chosen += Choose;
            tile.Opened += t => Do(_actions.Use ?? _actions.Open ?? _actions.View, t.Info);
            tile.Viewed += t => { if (_actions.Use is not null) ShowList(t.Info); else Do(_actions.View, t.Info); };
            _tiles.Add(tile);
            _grid.AddChild(tile);
        }
        _gridScroll.ScrollVertical = 0;
        FitColumns();
        if (_tiles.Count > 0) Choose(_tiles[0]);
        else ShowEmpty();
    }

    private void FitColumns()
    {
        float width = _gridScroll.Size.X - 12;
        float gap = _compact ? 10 : Seat ? Px(12) : 14;
        _grid.Columns = Math.Max(1, (int)((width + gap) / (_tileSize.X + gap)));
    }

    // ---------------------------------------------------------------- the chosen deck

    private void Choose(DeckTile tile)
    {
        if (_chosen is not null && IsInstanceValid(_chosen)) _chosen.Selected = false;
        _chosen = tile;
        tile.Selected = true;
        ShowDetail(tile);
    }

    private void ShowEmpty()
    {
        RoundStyle.Clear(_detail);
        _detail.AddChild(RoundStyle.Label(_premade ? Loc.T("No premade decks here.")
            : _actions.Only is not null ? Loc.T("No deck of yours can be used here: look among the premade ones, or build one under Decks.")
            : Loc.T("No decks of yours here yet: start one with “+ New deck”, or copy a premade one."), 16, RoundStyle.Dim));
        _detail.GetChild<Label>(0).AutowrapMode = TextServer.AutowrapMode.WordSmart;
    }

    private void ShowDetail(DeckTile tile)
    {
        RoundStyle.Clear(_detail);
        var info = tile.Info;
        var summary = DeckCatalog.Get(info);
        if (_compact || Seat)
        {
            // The deck's art over its details, as big as the panel is wide.
            var art = new DeckTile(info, summary, Seat ? new Vector2(Px(290) - Px(16), Px(158)) : new Vector2(246, 118)) { FocusMode = FocusModeEnum.None, MouseFilter = MouseFilterEnum.Ignore };
            _detail.AddChild(art);
        }
        var name = RoundStyle.Title(DeckTile.DisplayName(info).ToUpperInvariant(), _compact ? 24 : Seat ? Px(26) : 28);
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        if (_compact) RoundStyle.Wrap(name);
        _detail.AddChild(name);
        if (summary is null)
        {
            _detail.AddChild(RoundStyle.Label(Loc.T("Reading the deck…"), 15, RoundStyle.Dim));
            AddButtons(info);
            return;
        }
        var parts = new List<string> { DeckTile.KindLabel(summary, info) };
        if (summary.Set is { } set) parts.Add(set.ToUpperInvariant());
        parts.Add(Loc.T($"{summary.Cards} cards"));
        if (summary.Price is { } price) parts.Add(price.ToString("€0.00", System.Globalization.CultureInfo.InvariantCulture));
        var meta = RoundStyle.Label(string.Join(" · ", parts), 16, RoundStyle.Dim);
        meta.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        if (_compact || Seat)
        {
            meta.AddThemeFontSizeOverride("font_size", _compact ? 14 : Px(14));
            RoundStyle.Wrap(meta);
        }
        _detail.AddChild(meta);

        if (!_compact && !Seat) _detail.AddChild(RoundStyle.Title(Loc.T("Legal in"), 18));
        var chips = new HFlowContainer();
        chips.AddThemeConstantOverride("h_separation", 6);
        chips.AddThemeConstantOverride("v_separation", 6);
        foreach (var format in App.Instance.Formats.Where(f => summary.LegalFormats.Contains(f.Id)))
            chips.AddChild(_compact || Seat ? RoundStyle.Pill(RoundStyle.Label(Loc.Content(format.Name), _compact ? 13 : Px(13)), true) : RoundStyle.Chip(Loc.Content(format.Name), on: format.Id == info.FormatId));
        if (summary.LegalFormats.Count == 0) chips.AddChild(RoundStyle.Label(Loc.T("No format: see the deck's problems in the editor."), 14, RoundStyle.Dim));
        _detail.AddChild(chips);

        if (App.Instance.Play is { Cards: var cards } && Peek(info) is { } deck)
        {
            var lines = LinesOf(deck.Commander.Concat(deck.Main), cards);
            var piles = App.Game.Cards.Groupings[0];
            var line = string.Join(" · ", lines.GroupBy(l => piles.GroupOf(l.Card)).OrderBy(g => g.Key.Order).Select(g => $"{g.Key.Title} {g.Sum(l => l.Count)}"));
            var glance = App.Game.Cards.Glance(lines);
            var typesLabel = RoundStyle.Label(line, 15, RoundStyle.Text);
            typesLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            if (_compact || Seat)
            {
                typesLabel.AddThemeFontSizeOverride("font_size", _compact ? 13 : Px(13));
                typesLabel.AddThemeColorOverride("font_color", RoundStyle.Dim);
                RoundStyle.Wrap(typesLabel);
            }
            else _detail.AddChild(RoundStyle.Title(Loc.T("Cards"), 18));
            _detail.AddChild(typesLabel);
            _detail.AddChild(MiniCurve(glance, _compact ? 44 : 60));
            _detail.AddChild(RoundStyle.Label(glance.Note, 14, RoundStyle.Dim));
        }
        if (info.IsStarter && _actions.Use is null)
        {
            var note = RoundStyle.Label(Loc.T("Premade decks aren't changed: a copy goes to your decks."), 14, RoundStyle.Dim);
            note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _detail.AddChild(note);
        }
        AddButtons(info);
    }

    private static DeckList? Peek(DeckInfo info)
    {
        try { return App.Instance.Decks.Peek(info); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { return null; }
    }

    /// <summary>The cards of a deck the game knows, for what it says of the deck.</summary>
    public static List<DeckLine> LinesOf(IEnumerable<DeckEntry> entries, ICardCatalog cards) =>
        entries.Select(e => (Card: cards.Find(e.Name), e.Count)).Where(x => x.Card is not null).Select(x => new DeckLine(x.Card!, x.Count)).ToList();

    /// <summary>The game's small chart of a deck.</summary>
    public static Control MiniCurve(DeckGlance glance, float height)
    {
        double max = Math.Max(1, glance.Columns.Select(c => c.Parts.Sum(p => p.Amount)).DefaultIfEmpty(1).Max());
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, height + 18) };
        row.AddThemeConstantOverride("separation", 4);
        foreach (var part in glance.Columns)
        {
            double n = part.Parts.Sum(p => p.Amount);
            var column = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.End, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            column.AddThemeConstantOverride("separation", 2);
            var bar = n > 0
                ? new RoundBar { From = new Color("e9c065"), To = new Color("a8762a"), Vertical = true, RadiusTop = 3 }
                : RoundBar.Solid(RoundStyle.Line with { A = 0.25f }, 0);
            bar.CustomMinimumSize = new Vector2(0, 2 + (float)(height * n / max));
            column.AddChild(bar);
            var label = RoundStyle.Label(part.Key, 12, RoundStyle.Dim);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            column.AddChild(label);
            column.TooltipText = part.Tip;
            row.AddChild(column);
        }
        return row;
    }

    private void AddButtons(DeckInfo info)
    {
        var buttons = new VBoxContainer();
        buttons.AddThemeConstantOverride("separation", 8);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        void Add(HBoxContainer to, string text, Action action, RoundKind kind = RoundKind.Button)
        {
            var button = Action(text, action, kind);
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            to.AddChild(button);
        }
        if (_actions.Use is { } use)
        {
            if (_compact) return; // A, X and Y in the footer
            var main = Action(Loc.T("Use this deck"), () => Do(use, info), RoundKind.Primary);
            main.AddThemeFontSizeOverride("font_size", Px(16));
            main.CustomMinimumSize = new Vector2(0, Px(41));
            buttons.AddChild(main);
            Add(row, Loc.T("View list"), () => ShowList(info));
            Add(row, Loc.T("Random"), UseRandom);
            buttons.AddChild(row);
            _detail.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4), SizeFlagsVertical = SizeFlags.ExpandFill });
            _detail.AddChild(buttons);
            return;
        }
        if (_actions.View is not null) Add(row, Loc.T("View"), () => Do(_actions.View, info));
        if (_actions.Play is not null) Add(row, Loc.T("Play"), () => Do(_actions.Play, info));
        if (_actions.Open is not null) Add(row, Loc.T("Open"), () => Do(_actions.Open, info), RoundKind.Primary);
        buttons.AddChild(row);
        var more = new HBoxContainer();
        more.AddThemeConstantOverride("separation", 8);
        if (info.IsStarter) Add(more, Loc.T("Copy to my decks"), () => Copy(info));
        else
        {
            Add(more, Loc.T("Duplicate"), () => Copy(info));
            Add(more, Loc.T("Delete"), () => AskDelete(info));
        }
        buttons.AddChild(more);
        _detail.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });
        _detail.AddChild(buttons);
    }

    /// <summary>The deck's list in a window, to read before choosing it.</summary>
    private void ShowList(DeckInfo info)
    {
        if (Peek(info) is not { } deck) return;
        var text = new TextEdit { Text = deck.Export(), Editable = false, CustomMinimumSize = new Vector2(_compact ? 520 : 620, _compact ? 380 : 520) };
        text.AddThemeFontSizeOverride("font_size", 16);
        MenuKit.Modal(this, DeckTile.DisplayName(info), "", text, (Loc.T("Close"), () => { }));
    }

    /// <summary>Uses one of the decks offered, at random.</summary>
    private void UseRandom()
    {
        var pool = _decks.Where(d => d.IsStarter == _premade).ToList();
        if (pool.Count == 0) pool = _decks;
        if (pool.Count > 0) Do(_actions.Use, pool[Random.Shared.Next(pool.Count)]);
    }

    private void Do(Action<DeckInfo>? action, DeckInfo info)
    {
        if (action is null) return;
        Close();
        action(info);
    }

    /// <summary>Saves a copy of the deck among the player's, under a name no deck of theirs has, and shows it.</summary>
    private void Copy(DeckInfo info)
    {
        if (Peek(info) is not { } deck) return;
        var copy = DeckList.Parse(deck.Export()); // the shared list of a premade deck isn't changed
        string baseName = DeckTile.DisplayName(info) + (info.IsStarter ? "" : " copy");
        string name = baseName;
        for (int i = 2; _decks.Any(d => !d.IsStarter && d.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); i++) name = $"{baseName} {i}";
        var saved = App.Instance.Decks.Save(name, info.FormatId, copy);
        LoadDecks();
        MenuKit.Toast(GetParent<Control>(), Loc.T($"Copied to your decks as “{name}”"));
        _premade = false;
        _groupKey = null;
        Describe();
        ShowTab(saved);
    }

    private void AskDelete(DeckInfo info)
    {
        MenuKit.Modal(this, Loc.T("Delete deck"), Loc.T($"Delete “{info.Name}”? This can't be undone."), null,
            (Loc.T("Cancel"), () => { }),
            (Loc.T("Delete"), () =>
            {
                App.Instance.Decks.Delete(info);
                DeckCatalog.Forget(info);
                _decks.RemoveAll(d => d.Path == info.Path);
                ShowTab(null);
            }));
    }

    private void Cancel()
    {
        Close();
        _actions.Closed?.Invoke();
    }

    private void Close()
    {
        if (!IsQueuedForDeletion()) QueueFree();
    }

    private float _leftTrigger, _rightTrigger;

    /// <summary>
    /// The controller's buttons: ZL / ZR switch between the player's decks and the premade ones, L / R go through the groups,
    /// − searches; Y plays (or uses one at random); + copies.
    /// </summary>
    public override void _UnhandledInput(InputEvent @event)
    {
        if (PadFocus.IsStray(@event) || !IsVisibleInTree() || PadFocus.IsCovered(this)) return;
        if (@event is InputEventJoypadMotion { Axis: JoyAxis.TriggerLeft or JoyAxis.TriggerRight } trigger)
        {
            ref float last = ref trigger.Axis == JoyAxis.TriggerLeft ? ref _leftTrigger : ref _rightTrigger;
            bool pressed = trigger.AxisValue > 0.6f && last <= 0.6f;
            last = trigger.AxisValue;
            if (!pressed) return;
            ShowPremade(!_premade);
            if (_tiles.Count > 0) _tiles[0].GrabFocus();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (@event is not InputEventJoypadButton { Pressed: true } pad) return;
        switch (pad.ButtonIndex)
        {
            case JoyButton.LeftShoulder or JoyButton.RightShoulder:
                var groups = Groups();
                if (groups.Count == 0) break;
                int at = Math.Max(0, groups.FindIndex(g => KeyOf(g) == _groupKey));
                var next = groups[(at + (pad.ButtonIndex == JoyButton.LeftShoulder ? groups.Count - 1 : 1)) % groups.Count];
                _groupKey = KeyOf(next);
                _closedSections.Remove(next.Section);
                BuildNav();
                ShowGroup();
                if (_tiles.Count > 0) _tiles[0].GrabFocus();
                break;
            case JoyButton.Back:
                ShowSearch(true);
                _search.GrabFocus();
                break;
            case JoyButton.Y when _actions.Use is not null:
                UseRandom();
                break;
            case JoyButton.Y when _chosen is not null:
                Do(_actions.Play, _chosen.Info);
                break;
            case JoyButton.Start when _chosen is not null && _actions.Use is null:
                Copy(_chosen.Info);
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }
}
