// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.Engine.Cards;
using Arcanum.UI.Board;
using Arcanum.UI.Decks;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>The "Search cards" view: the filters, the results to add, and the deck's list beside them.</summary>
public partial class DeckBuilder
{
    /// <summary>The cards' colors as the mockups draw them (frames, the color filter): W U B R G, colorless, multicolor.</summary>
    private static readonly Dictionary<string, Color> CardColors = new()
    {
        ["W"] = new("e9dfb8"), ["U"] = new("3f7fc4"), ["B"] = new("5c5260"), ["R"] = new("c44a30"), ["G"] = new("3a8a4f"),
        ["C"] = new("8d8e96"), ["M"] = new("c79a2e"),
    };

    /// <summary>A card's frame color: its one color, gold for several, gray for none.</summary>
    private static Color FrameColor(CardDefinition d) =>
        d.ColorList.Count switch { 0 => CardColors["C"], 1 => CardColors.GetValueOrDefault(d.ColorList[0].ToUpperInvariant(), CardColors["C"]), _ => CardColors["M"] };

    private static (string Label, CardType Type)[] TypeFilters => new[]
    {
        (Loc.T("Any type"), CardType.None), (Loc.T("Creature"), CardType.Creature), (Loc.T("Instant"), CardType.Instant), (Loc.T("Sorcery"), CardType.Sorcery),
        (Loc.T("Artifact"), CardType.Artifact), (Loc.T("Enchantment"), CardType.Enchantment), (Loc.T("Planeswalker"), CardType.Planeswalker), (Loc.T("Land"), CardType.Land),
        (Loc.T("Battle"), CardType.Battle),
    };

    private static (string Label, string Terms)[] Sorts => new[]
    {
        (Loc.T("Name"), ""), (Loc.T("Mana value"), "order:mv"), (Loc.T("Color"), "order:color"), (Loc.T("Rarity"), "order:rarity dir:desc"),
        (Loc.T("Price: lowest"), "order:eur"), (Loc.T("Price: highest"), "order:eur dir:desc"),
    };

    private static readonly (string Key, string Name)[] Rarities = { ("C", "common"), ("U", "uncommon"), ("R", "rare"), ("M", "mythic") };

    /// <summary>The size of a result's card now, and how many columns and rows of them a page has.</summary>
    private Vector2 _tile = new(168, 234);
    private int _columns = 5, _rows = 3;
    private bool _listResults;
    private readonly Control _gridArea = new() { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
    private readonly GridContainer _grid = new() { Columns = 6 };
    private readonly VBoxContainer _resultList = new() { Visible = false };
    private List<(CardEntry Entry, Printing? Printing)> _results = new();
    private int _page;

    // Filters
    private readonly VBoxContainer _filterBox = new();
    private readonly VBoxContainer _filterBody = new();
    private readonly LineEdit _search = RoundStyle.Field(CardSearchBox.Placeholder, 17);
    private readonly Dictionary<string, Button> _colorToggles = new();
    private readonly Dictionary<int, Button> _mvToggles = new();
    private readonly Dictionary<string, Button> _rarityToggles = new();
    private readonly OptionButton _typeFilter = MenuKit.Options(TypeFilters.Select(t => t.Label));
    private readonly OptionButton _sort = MenuKit.Options(Sorts.Select(s => Loc.T("Sort: ") + s.Label));
    private readonly SearchPicker _setFilter = new();
    private IReadOnlyList<SetInfo> _sets = Array.Empty<SetInfo>();
    private readonly RoundSwitch _supportedOnly = new(Loc.T("Playable only"), true, 18);
    private readonly RoundSwitch _legalOnly = new(Loc.T("Legal in the format"), true, 18);
    private readonly Godot.Timer _searchDelay = new() { WaitTime = 0.3, OneShot = true };
    private readonly Label _resultCount = RoundStyle.Title("", 26);
    private readonly Label _resultInfo = RoundStyle.Label("", 18, RoundStyle.Dim);
    private readonly Button _prev = RoundStyle.Button("‹", RoundKind.Button, 22);
    private readonly Button _next = RoundStyle.Button("›", RoundKind.Button, 22);
    private List<Button> _resultModes = new();

    // Handheld: the active filters as chips, the filters opening over the results, the focused card beside them.
    private readonly HBoxContainer _chips = new();
    private readonly Button _searchShown = new() { Alignment = HorizontalAlignment.Left, ClipText = true };
    private Control? _filtersOverlay;
    private readonly CardNode _focusCard = new() { SharpImage = true, ShowsOtherFace = true, MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _focusCount = RoundStyle.Label("", 16), _focusPrice = RoundStyle.Label("", 16, RoundStyle.Dim), _focusHelp = RoundStyle.Label("", 13, RoundStyle.Dim);
    private readonly PanelContainer _focusFrame = new();
    private readonly VBoxContainer _focusPanel = new();
    private readonly HBoxContainer _focusCurve = new();
    private (CardEntry Entry, Printing? Printing)? _focused;

    // The deck beside the results.
    private readonly VBoxContainer _rail = new();
    private readonly HBoxContainer _sectionTabs = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly VBoxContainer _list = new();
    private readonly VBoxContainer _railCurve = new();

    // Suggestions (community statistics from the module's source), shown instead of the search.
    private static string[] SuggestionSorts => new[] { Loc.T("Most played"), Loc.T("Highest synergy"), Loc.T("Lowest price"), Loc.T("Highest price") };
    private PanelContainer _modeRow = null!;
    private List<Button> _modes = new();
    private readonly VBoxContainer _suggestBar = new() { Visible = false };
    private readonly OptionButton _suggestSection = MenuKit.Options(Array.Empty<string>());
    private readonly OptionButton _suggestSort = MenuKit.Options(SuggestionSorts);
    private readonly OptionButton _suggestVariant = MenuKit.Options(Array.Empty<string>());
    private readonly Label _suggestInfo = RoundStyle.Label("", 14, RoundStyle.Dim);
    private bool _suggesting;
    private CommanderInsights? _insights;
    private string? _insightsKey;
    private string _insightsSlug = "";
    private readonly List<string?> _variants = new();
    private readonly Dictionary<string, InsightCard> _suggestStats = new(StringComparer.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- layout

    private void BuildSearchView(Control view)
    {
        var body = new HBoxContainer();
        body.SetAnchorsPreset(LayoutPreset.FullRect);
        body.AddThemeConstantOverride("separation", _compact ? 12 : Px(14));
        view.AddChild(body);

        BuildFilters();
        if (!_compact)
        {
            var aside = RoundStyle.Framed(_filterBox, Px(14));
            aside.CustomMinimumSize = new Vector2(Px(270), 0);
            body.AddChild(aside);
        }

        var center = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        center.AddThemeConstantOverride("separation", _compact ? 10 : Px(12));
        body.AddChild(center);
        center.AddChild(BuildResultsBar());

        _grid.AddThemeConstantOverride("h_separation", GridGap);
        _grid.AddThemeConstantOverride("v_separation", GridGap);
        _gridArea.AddChild(_grid);
        _resultList.SetAnchorsPreset(LayoutPreset.FullRect);
        _resultList.AddThemeConstantOverride("separation", 3);
        _gridArea.AddChild(_resultList);
        _gridArea.Resized += FitGrid;
        center.AddChild(_gridArea);
        if (_compact)
        {
            // The pages under the results: L, "Page 2 of 86", R.
            var pages = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            pages.AddThemeConstantOverride("separation", 12);
            pages.AddChild(PadKey("L"));
            pages.AddChild(_resultInfo);
            pages.AddChild(PadKey("R"));
            center.AddChild(pages);
        }

        _searchDelay.Timeout += RunSearch;
        AddChild(_searchDelay);

        if (_compact) body.AddChild(BuildFocusPanel());
        else body.AddChild(BuildRail());
    }

    private int GridGap => _compact ? 10 : Px(14);

    /// <summary>A filter's name: small spaced gold capitals.</summary>
    private Label FilterHeading(string text)
    {
        int size = Px(15);
        var label = RoundStyle.Title(text.ToUpperInvariant(), size);
        if (RoundStyle.TitleFont is { } font) label.AddThemeFontOverride("font", new FontVariation { BaseFont = font, SpacingGlyph = Mathf.RoundToInt(size * 0.12f) });
        return label;
    }

    /// <summary>The filters: search, colors, mana values, type, set, rarity, playable and legal; or, suggesting, the suggestions' choices.</summary>
    private void BuildFilters()
    {
        _filterBox.AddThemeConstantOverride("separation", Px(14));
        BuildSuggestionControls();
        _filterBody.AddThemeConstantOverride("separation", Px(14));
        _filterBody.SizeFlagsVertical = SizeFlags.ExpandFill;
        _filterBox.AddChild(_filterBody);
        _filterBox.AddChild(_suggestBar);

        var search = new VBoxContainer();
        search.AddThemeConstantOverride("separation", Px(4));
        search.AddChild(FilterHeading(Loc.T("Search")));
        _search.AddThemeFontSizeOverride("font_size", Px(15));
        _search.CustomMinimumSize = new Vector2(0, Px(42));
        _search.TextChanged += _ => _searchDelay.Start();
        search.AddChild(_search);
        _filterBody.AddChild(search);

        var colors = new HBoxContainer();
        colors.AddThemeConstantOverride("separation", Px(6));
        foreach (var color in new[] { "W", "U", "B", "R", "G", "C" })
        {
            var disc = ColorDisc(color);
            _colorToggles[color] = disc;
            colors.AddChild(disc);
        }
        _filterBody.AddChild(Filter(Loc.T("Colors"), colors));

        var values = new HBoxContainer();
        values.AddThemeConstantOverride("separation", Px(3));
        for (int mv = 0; mv <= 7; mv++)
        {
            var toggle = Toggle(mv == 7 ? "7+" : mv.ToString(), mv == 7 ? Loc.T("Mana value 7 or more") : Loc.T($"Mana value {mv}"));
            _mvToggles[mv] = toggle;
            values.AddChild(toggle);
        }
        _filterBody.AddChild(Filter(Loc.T("Mana value"), values));

        var pickers = new GridContainer { Columns = 2 };
        pickers.AddThemeConstantOverride("h_separation", Px(6));
        RoundStyle.StyleOption(_typeFilter, Px(14));
        _typeFilter.ItemSelected += _ => RunSearch();
        _setFilter.ItemSelected += _ => RunSearch();
        _setFilter.TooltipText = Loc.T("Only cards printed in this set, with that set's art");
        RoundStyle.StyleOption(_setFilter, Px(14));
        foreach (var option in new Button[] { _typeFilter, _setFilter })
        {
            option.ClipText = true;
            option.CustomMinimumSize = new Vector2(0, Px(44));
            option.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            pickers.AddChild(option);
        }
        _filterBody.AddChild(pickers);

        var rarities = new HBoxContainer();
        rarities.AddThemeConstantOverride("separation", Px(3));
        foreach (var (key, name) in Rarities)
        {
            var toggle = Toggle(key, Loc.T($"Printed at {CardWords.Rarity(name).ToLowerInvariant()}"));
            var letter = key switch { "U" => new Color("c9d3e0"), "R" => RoundStyle.Gold, "M" => new Color("ffa66b"), _ => RoundStyle.Text };
            foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" }) toggle.AddThemeColorOverride(state, letter);
            _rarityToggles[name] = toggle;
            rarities.AddChild(toggle);
        }
        _filterBody.AddChild(Filter(Loc.T("Rarity"), rarities));

        var switches = new VBoxContainer();
        switches.AddThemeConstantOverride("separation", Px(4));
        foreach (var toggle in new[] { _supportedOnly, _legalOnly })
        {
            toggle.AddThemeFontSizeOverride("font_size", Px(15));
            toggle.CustomMinimumSize = new Vector2(0, Px(26));
            toggle.Toggled += _ => RunSearch();
            switches.AddChild(toggle);
        }
        _supportedOnly.TooltipText = Loc.T("Hide cards whose rules the engine can't run yet");
        _filterBody.AddChild(switches);
        _filterBody.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        var help = RoundStyle.Label(_compact ? Loc.T("A adds the focused card, Y takes one out.") : Loc.T("Click: add · Right-click: take out · Page Up / Down (L / R) turn the pages"), Px(13), RoundStyle.Dim);
        RoundStyle.Wrap(help);
        _filterBody.AddChild(help);
    }

    private Control Filter(string name, Control content)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Px(6));
        box.AddChild(FilterHeading(name));
        box.AddChild(content);
        return box;
    }

    /// <summary>A color of the filter: a disc of that color, its letter on it; faded when off, a gold ring and glow when on.</summary>
    private Button ColorDisc(string color)
    {
        float size = Px(34);
        var disc = new Button { Text = color, ToggleMode = true, FocusMode = FocusModeEnum.All, CustomMinimumSize = new Vector2(size, size), TooltipText = color == "C" ? Loc.T("Colorless") : Loc.T($"Color {CardWords.Color(color)}") };
        disc.AddThemeFontSizeOverride("font_size", Px(14));
        if (RoundStyle.BoldFont is { } bold) disc.AddThemeFontOverride("font", bold);
        var text = color == "W" ? new Color("222222") : Colors.White;
        foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" }) disc.AddThemeColorOverride(state, text);
        StyleBoxFlat Box(bool on, bool hover)
        {
            var box = new StyleBoxFlat { BgColor = CardColors[color], BorderColor = on ? RoundStyle.Gold : new Color("e2b04a") with { A = hover ? 0.6f : 0.25f }, AntiAliasing = true };
            box.SetBorderWidthAll(2);
            box.SetCornerRadiusAll(99);
            if (on) { box.ShadowColor = RoundStyle.Gold with { A = 0.55f }; box.ShadowSize = 8; }
            return box;
        }
        disc.AddThemeStyleboxOverride("normal", Box(false, false));
        disc.AddThemeStyleboxOverride("hover", Box(false, true));
        disc.AddThemeStyleboxOverride("pressed", Box(true, false));
        disc.AddThemeStyleboxOverride("hover_pressed", Box(true, true));
        disc.AddThemeStyleboxOverride("focus", Box(true, true));
        void Fade() => disc.SelfModulate = new Color(1, 1, 1, disc.ButtonPressed ? 1 : 0.5f);
        Fade();
        disc.Toggled += on =>
        {
            // The colors chosen must all be on a card, so colorless and a color exclude each other.
            if (on)
                foreach (var (other, toggle) in _colorToggles)
                    if (other != color && (color == "C" || other == "C") && toggle.ButtonPressed) toggle.SetPressedNoSignal(false);
            foreach (var toggle in _colorToggles.Values) toggle.SelfModulate = new Color(1, 1, 1, toggle.ButtonPressed ? 1 : 0.5f);
            RunSearch();
        };
        return disc;
    }

    /// <summary>A small toggle of the filters (a mana value, a rarity): the row's width shared out.</summary>
    private Button Toggle(string text, string tip)
    {
        var toggle = RoundStyle.Button(text, RoundKind.Small, Px(13));
        toggle.ToggleMode = true;
        toggle.TooltipText = tip;
        toggle.CustomMinimumSize = new Vector2(0, Px(30));
        toggle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var on = RoundStyle.Control(RoundKind.SmallOn);
        toggle.AddThemeStyleboxOverride("pressed", on);
        toggle.AddThemeStyleboxOverride("hover_pressed", on);
        toggle.Toggled += _ => RunSearch();
        return toggle;
    }

    /// <summary>Above the results: how many there are, how they're sorted, images or a list, and the pages.</summary>
    private Control BuildResultsBar()
    {
        var bar = new HBoxContainer();
        bar.AddThemeConstantOverride("separation", _compact ? 8 : Px(12));
        if (_compact)
        {
            // What is searched for (opens the filters), the filters on as chips, and − Filters.
            _searchShown.AddThemeStyleboxOverride("normal", RoundStyle.Well());
            _searchShown.AddThemeStyleboxOverride("hover", RoundStyle.Well());
            _searchShown.AddThemeStyleboxOverride("pressed", RoundStyle.Well());
            var focus = RoundStyle.Well();
            focus.Line = RoundStyle.LineBright;
            _searchShown.AddThemeStyleboxOverride("focus", focus);
            _searchShown.AddThemeColorOverride("font_color", RoundStyle.Dim);
            _searchShown.AddThemeColorOverride("font_hover_color", RoundStyle.Text);
            _searchShown.AddThemeColorOverride("font_focus_color", RoundStyle.Text);
            _searchShown.AddThemeFontSizeOverride("font_size", 16);
            if (RoundStyle.BodyFont is { } font) _searchShown.AddThemeFontOverride("font", font);
            _searchShown.CustomMinimumSize = new Vector2(0, 44);
            _searchShown.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _searchShown.Pressed += OpenFilters;
            bar.AddChild(_searchShown);
            _chips.AddThemeConstantOverride("separation", 8);
            bar.AddChild(_chips);
            var filters = new Button { FocusMode = FocusModeEnum.All, CustomMinimumSize = new Vector2(0, 38), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            RoundStyle.StyleButton(filters, RoundKind.Small);
            var inside = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            inside.SetAnchorsPreset(LayoutPreset.FullRect);
            inside.OffsetLeft = 10; inside.OffsetRight = -10;
            inside.AddThemeConstantOverride("separation", 6);
            inside.AddChild(RoundStyle.Key("−"));
            var label = RoundStyle.Label(Loc.T("Filters"), 16);
            label.VerticalAlignment = VerticalAlignment.Center;
            inside.AddChild(label);
            filters.AddChild(inside);
            filters.CustomMinimumSize = new Vector2(104, 38);
            filters.Pressed += OpenFilters;
            bar.AddChild(filters);
            _resultInfo.AddThemeFontSizeOverride("font_size", 16);
            return bar;
        }
        _resultCount.AddThemeFontSizeOverride("font_size", Px(22));
        _resultCount.VerticalAlignment = VerticalAlignment.Center;
        bar.AddChild(_resultCount);
        RoundStyle.StyleOption(_sort, Px(14));
        _sort.CustomMinimumSize = new Vector2(Px(200), Px(38));
        _sort.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _sort.ItemSelected += _ => RunSearch();
        bar.AddChild(_sort);
        bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var (strip, modes) = RoundStyle.Switch(new[] { Loc.T("Images"), Loc.T("List") }, Px(14), i => SetListResults(i == 1), height: Px(32));
        strip.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _resultModes = modes;
        RoundStyle.SetSwitch(modes, 0);
        bar.AddChild(strip);
        _resultInfo.AddThemeFontSizeOverride("font_size", Px(15));
        _resultInfo.VerticalAlignment = VerticalAlignment.Center;
        // As wide as the longest page count, so a new count doesn't slide the switch beside it.
        _resultInfo.HorizontalAlignment = HorizontalAlignment.Center;
        if (_resultInfo.GetThemeFont("font") is { } infoFont)
            _resultInfo.CustomMinimumSize = new Vector2(Mathf.Ceil(infoFont.GetStringSize(Loc.T("Page 8888 of 8888"), HorizontalAlignment.Left, -1, Px(15)).X), 0);
        bar.AddChild(_resultInfo);
        _prev.CustomMinimumSize = _next.CustomMinimumSize = new Vector2(Px(38), Px(38));
        foreach (var arrow in new[] { _prev, _next })
        {
            arrow.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            arrow.AddThemeColorOverride("font_color", RoundStyle.Gold);
            arrow.AddThemeFontSizeOverride("font_size", Px(18));
        }
        _prev.Pressed += () => ShowPage(_page - 1);
        _next.Pressed += () => ShowPage(_page + 1);
        bar.AddChild(_prev);
        bar.AddChild(_next);
        return bar;
    }

    private void SetListResults(bool list)
    {
        _listResults = list;
        RoundStyle.SetSwitch(_resultModes, list ? 1 : 0);
        _grid.Visible = !list;
        _resultList.Visible = list;
        _columns = -1; // fitted again
        FitGrid();
    }

    private void FillSetFilter()
    {
        _sets = Cards.Sets;
        _setFilter.AddItem(Loc.T("All sets"));
        foreach (var set in _sets) _setFilter.AddItem($"{set.Name} ({set.Code.ToUpperInvariant()})", set.Code);
        _setFilter.Visible = _sets.Count > 0;
    }

    // ---------------------------------------------------------------- handheld: filters and the focused card

    /// <summary>The filters over the results (the − button); closing them searches.</summary>
    private void OpenFilters()
    {
        if (_filtersOverlay is null)
        {
            var overlay = _filtersOverlay = new Control { MouseFilter = MouseFilterEnum.Stop, ZIndex = 120 };
            overlay.SetAnchorsPreset(LayoutPreset.FullRect);
            var dim = new ColorRect { Color = new Color(0, 0, 0, 0.6f), MouseFilter = MouseFilterEnum.Ignore };
            dim.SetAnchorsPreset(LayoutPreset.FullRect);
            overlay.AddChild(dim);
            var box = new VBoxContainer();
            box.AddThemeConstantOverride("separation", 8);
            var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true, SizeFlagsVertical = SizeFlags.ExpandFill };
            _filterBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            scroll.AddChild(_filterBox);
            box.AddChild(scroll);
            var done = RoundStyle.Button(Loc.T("Done"), RoundKind.Primary, 17);
            done.CustomMinimumSize = new Vector2(0, 42);
            done.Pressed += CloseFilters;
            PadFocus.BackButton(done);
            box.AddChild(done);
            var panel = RoundStyle.Framed(box, 12);
            panel.AnchorBottom = 1;
            panel.OffsetLeft = 12; panel.OffsetTop = 12; panel.OffsetRight = 352; panel.OffsetBottom = -12;
            overlay.AddChild(panel);
            AddChild(overlay);
        }
        _filtersOverlay.Visible = true;
        PadFocus.Cover(_filtersOverlay, _search);
    }

    private void CloseFilters()
    {
        if (_filtersOverlay is null) return;
        _filtersOverlay.Visible = false;
        RunSearch();
        if (PadFocus.UsingButtons && _grid.GetChildCount() > 0) _grid.GetChild<Control>(0).GetChild<Control>(1).GrabFocus();
    }

    /// <summary>What is searched for and the active filters as chips above the results (handheld).</summary>
    private void RefreshChips()
    {
        if (!_compact) return;
        _searchShown.Text = "⌕  " + (_search.Text.Trim() is { Length: > 0 } text ? text : Loc.T("Search cards…"));
        RoundStyle.Clear(_chips);
        if (_suggesting) return;
        var chips = new List<string>();
        var colors = _colorToggles.Where(kv => kv.Value.ButtonPressed).Select(kv => kv.Key == "C" ? Loc.T("Colorless") : ColorName(kv.Key)).ToList();
        if (colors.Count > 0) chips.Add(string.Join(" · ", colors));
        var mvs = _mvToggles.Where(kv => kv.Value.ButtonPressed).Select(kv => kv.Key).OrderBy(k => k).ToList();
        if (mvs.Count > 0) chips.Add("MV " + (mvs.Count > 1 && mvs[^1] - mvs[0] == mvs.Count - 1 ? $"{mvs[0]}–{(mvs[^1] == 7 ? "7+" : mvs[^1].ToString())}" : string.Join(",", mvs.Select(k => k == 7 ? "7+" : k.ToString()))));
        if (_typeFilter.Selected > 0) chips.Add(TypeFilters[_typeFilter.Selected].Label);
        if (SelectedSet is { } set) chips.Add(set.Code.ToUpperInvariant());
        var rarities = _rarityToggles.Where(kv => kv.Value.ButtonPressed).Select(kv => kv.Key[..1].ToUpperInvariant()).ToList();
        if (rarities.Count > 0) chips.Add(string.Join("", rarities));
        foreach (var chip in chips.Take(3))
        {
            var tag = RoundStyle.Chip(chip, on: true, size: 16);
            tag.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            _chips.AddChild(tag);
        }
    }

    /// <summary>The focused card large beside the results (handheld), with its copies in the deck, its price and the curve.</summary>
    private Control BuildFocusPanel()
    {
        _focusPanel.AddThemeConstantOverride("separation", 8);
        _focusPanel.CustomMinimumSize = new Vector2(272, 0);
        var size = new Vector2(214, 298);
        _focusCard.Size = size;
        _focusCard.CustomMinimumSize = size;
        _focusFrame.AddThemeStyleboxOverride("panel", new RoundFrame { Fill = Colors.Transparent, Line = new Color("c79a2e"), LineWidth = 2, Radius = 14, Padding = new Vector2(4, 4) });
        _focusFrame.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        _focusFrame.AddChild(_focusCard);
        _focusPanel.AddChild(_focusFrame);
        var row = new HBoxContainer();
        _focusCount.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(_focusCount);
        row.AddChild(_focusPrice);
        _focusPanel.AddChild(row);
        _focusCurve.AddThemeConstantOverride("separation", 0);
        _focusPanel.AddChild(CurveWithRule(_focusCurve));
        RoundStyle.Wrap(_focusHelp);
        _focusHelp.Text = Loc.T("The panel shows the focused card. By touch: one tap shows it, another adds it.");
        _focusPanel.AddChild(_focusHelp);
        return RoundStyle.Framed(_focusPanel, 12);
    }

    /// <summary>A mini curve under a thin gold rule.</summary>
    private static Control CurveWithRule(Control curve)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        box.AddChild(new ColorRect { Color = new Color("e2b04a") with { A = 0.4f }, CustomMinimumSize = new Vector2(0, 1), MouseFilter = MouseFilterEnum.Ignore });
        box.AddChild(curve);
        return box;
    }

    private void ShowFocused(CardEntry entry, Printing? printing)
    {
        _focused = (entry, printing);
        RefreshFocusPanel();
    }

    private void RefreshFocusPanel()
    {
        if (!_compact || App.Instance.Cards is null) return;
        RoundStyle.Clear(_focusCurve);
        var curve = DeckPicker.MiniCurve(DeckSummaries.StatCards(_deck.Main, Cards), 40);
        curve.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _focusCurve.AddChild(curve);
        if (_focused is not { } f)
        {
            _focusFrame.Visible = false;
            _focusCount.Text = "";
            _focusPrice.Text = "";
            return;
        }
        string? set = f.Printing?.Set.ToUpperInvariant(), number = f.Printing?.CollectorNumber;
        _focusFrame.Visible = true;
        _focusCard.Setup(ViewOf(DefinitionOf(f.Entry.Name, set, number), -5), showCostPips: false);
        _focusCount.Text = Loc.T($"In the deck: {Section.Where(e => e.Name.Equals(f.Entry.Name, StringComparison.OrdinalIgnoreCase)).Sum(e => e.Count)}");
        _focusPrice.Text = PriceOf(f.Entry, set, number) is { } price ? Loc.T($"{Euros(price)} each") : Loc.T("no price");
    }

    // ---------------------------------------------------------------- the deck beside the results

    private Control BuildRail()
    {
        _rail.CustomMinimumSize = new Vector2(Px(300) - 2 * Px(14), 0);
        _rail.AddThemeConstantOverride("separation", Px(10));
        _rail.AddChild(_sectionTabs);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        _list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        // The body font's line box is tall: rows overlap it to sit as close as the rail's list is set.
        _list.AddThemeConstantOverride("separation", -Px(9));
        var inset = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        inset.AddThemeConstantOverride("margin_right", 12);
        inset.AddChild(_list);
        scroll.AddChild(inset);
        _rail.AddChild(scroll);
        _rail.AddChild(CurveWithRule(_railCurve));
        var full = RoundStyle.Button(Loc.T("See the whole deck  →"), RoundKind.Button, Px(16));
        full.CustomMinimumSize = new Vector2(0, Px(41));
        full.Pressed += () => ShowView(View.Stacks);
        _rail.AddChild(full);
        return RoundStyle.Framed(_rail, Px(14));
    }

    /// <summary>The section switch (commander, main deck, sideboard, tokens) of the rail or the deck view.</summary>
    private void FillSectionTabs(HBoxContainer holder, bool stretch)
    {
        RoundStyle.Clear(holder);
        bool commanderFormat = App.Instance.Formats.Count > 0 && Format.Commander;
        var tokens = DeckTokens();
        var labels = new List<string>();
        var choices = new List<Action>();
        int on = 0;
        void Tab(string text, bool chosen, Action choose)
        {
            if (chosen) on = labels.Count;
            labels.Add(text);
            choices.Add(choose);
        }
        if (commanderFormat || _deck.Commander.Count > 0)
            Tab(Loc.T($"Commander {_deck.Commander.Sum(e => e.Count)}"), _editingCommander && !_editingTokens,
                () => (_editingTokens, _editingCommander, _editingSideboard) = (false, true, false));
        Tab(Loc.T($"Main {_deck.Main.Sum(e => e.Count)}"), !_editingSideboard && !_editingCommander && !_editingTokens,
            () => (_editingTokens, _editingCommander, _editingSideboard) = (false, false, false));
        Tab(Loc.T($"Side {_deck.Sideboard.Sum(e => e.Count)}"), _editingSideboard && !_editingCommander && !_editingTokens,
            () => (_editingTokens, _editingCommander, _editingSideboard) = (false, false, true));
        if (tokens.Count > 0) Tab(Loc.T($"Tokens {tokens.Count}"), _editingTokens, () => _editingTokens = true);
        int size = _compact ? 17 : Px(14);
        var (strip, options) = RoundStyle.Switch(labels, size, i => { choices[i](); RefreshDeck(); UpdateHints(); }, height: _compact ? 40 : Px(36));
        foreach (var option in options)
        {
            if (stretch) continue;
            option.SizeFlagsHorizontal = SizeFlags.Fill;
            option.CustomMinimumSize = new Vector2(Mathf.Max(Px(84), option.CustomMinimumSize.X), option.CustomMinimumSize.Y);
        }
        RoundStyle.SetSwitch(options, on);
        if (options.Count > on && RoundStyle.BoldFont is { } bold) options[on].AddThemeFontOverride("font", bold);
        strip.SizeFlagsHorizontal = stretch ? SizeFlags.ExpandFill : SizeFlags.ShrinkEnd;
        strip.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        if (tokens.Count > 0) options[^1].TooltipText = Loc.T("The tokens this deck's cards make: choose the pictures they are shown with");
        holder.AddChild(strip);
    }

    /// <summary>The section's lines by type group beside the results; the curve of the main deck under them.</summary>
    private void RefreshRail()
    {
        if (_compact) return;
        FillSectionTabs(_sectionTabs, stretch: true);
        RoundStyle.Clear(_list);
        RoundStyle.Clear(_railCurve);
        var curve = DeckPicker.MiniCurve(DeckSummaries.StatCards(_deck.Main, Cards), Px(40));
        curve.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _railCurve.AddChild(curve);
        if (_editingTokens)
        {
            ShowTokens(_list, DeckTokens());
            return;
        }
        var groups = Section.Select(e => (Entry: e, Card: Cards.Find(e.Name)))
            .GroupBy(x => GroupName(x.Card?.Definition))
            .OrderBy(g => Array.IndexOf(DeckSummaries.GroupOrder, g.Key));
        foreach (var group in groups)
        {
            var heading = RoundStyle.RuleHeading(CardWords.Group(group.Key), group.Sum(x => x.Entry.Count).ToString(), Px(15));
            heading.CustomMinimumSize = new Vector2(0, Px(26) + Px(9));
            _list.AddChild(heading);
            foreach (var (entry, card) in group.OrderBy(x => x.Card?.ManaValue ?? 99).ThenBy(x => x.Entry.Name))
                _list.AddChild(RailRow(entry, card));
        }
        if (Section.Count == 0)
        {
            var hint = RoundStyle.Label(_editingCommander ? Loc.T("Click a legendary creature on the left to make it your commander.")
                : _editingSideboard ? Loc.T("The sideboard is empty.") : Loc.T("Click cards on the left to add them."), Px(14), RoundStyle.Dim);
            RoundStyle.Wrap(hint);
            _list.AddChild(hint);
        }
    }

    /// <summary>A mana cost written plainly, as the rail shows it: "{2}{G}{R/W}" reads "2G(R/W)".</summary>
    private static string CostText(string cost) =>
        string.Concat(System.Text.RegularExpressions.Regex.Matches(cost, @"\{([^}]*)\}").Select(m => m.Groups[1].Value.Contains('/') ? $"({m.Groups[1].Value})" : m.Groups[1].Value));

    /// <summary>A line of the rail: count, name and cost. Click adds a copy, right-click takes one out; pointed at, the card shows large.</summary>
    private Control RailRow(DeckEntry entry, CardEntry? card)
    {
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Stop, FocusMode = FocusModeEnum.All, TooltipText = Loc.T("Click: one more copy · Right-click: one fewer") };
        row.AddThemeConstantOverride("separation", Px(8));
        var count = RoundStyle.Label(entry.Count.ToString(), Px(14), RoundStyle.Gold);
        if (RoundStyle.BoldFont is { } bold) count.AddThemeFontOverride("font", bold);
        count.CustomMinimumSize = new Vector2(Px(18), 0);
        row.AddChild(count);
        var name = RoundStyle.Label(entry.Name + (entry.Foil ? " ✦" : ""), Px(14), card is null ? BoardStyle.Attacking : card.Support == CardSupport.Full ? RoundStyle.Text : new Color("e0b050"));
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.ClipText = true;
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        row.AddChild(name);
        if (card is not null && !card.Definition.Is(CardType.Land) && !card.Definition.NoManaCost)
            row.AddChild(RoundStyle.Label(CostText(card.Definition.ManaCost.ToString()), Px(13), RoundStyle.Dim));
        row.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } click)
                Add(entry.Name, click.ButtonIndex == MouseButton.Left ? 1 : -1, entry.Set, entry.Number, entry.Foil);
            else if (e is InputEventMouseMotion motion && row.Size.X > 0)
                _preview.FoilAt = (motion.Position / row.Size).Clamp(Vector2.Zero, Vector2.One);
        };
        if (card is not null)
        {
            void Show()
            {
                ShowPreviewOf(ViewOf(DefinitionOf(entry.Name, entry.Set, entry.Number, entry.Foil), -2), row.GetGlobalRect());
                _preview.ShineFoil(true);
            }
            row.MouseEntered += Show;
            row.MouseExited += HidePreview;
            row.FocusEntered += () => { if (PadFocus.UsingButtons) Show(); };
            row.FocusExited += HidePreview;
        }
        PadFocus.Pressable(row);
        return row;
    }

    // ---------------------------------------------------------------- commander suggestions

    private void BuildSuggestionControls()
    {
        (_modeRow, _modes) = RoundStyle.Switch(new[] { Loc.T("Search"), Loc.T("Suggestions") }, _compact ? 16 : Px(15), i => SetSuggesting(i == 1), height: _compact ? 38 : Px(38));
        RoundStyle.SetSwitch(_modes, 0);
        _modeRow.Visible = false;
        _filterBox.AddChild(_modeRow);

        foreach (var option in new[] { _suggestSection, _suggestSort, _suggestVariant })
        {
            RoundStyle.StyleOption(option);
            option.ClipText = true;
        }
        _suggestSection.ItemSelected += _ => ShowSuggestions();
        _suggestSort.ItemSelected += _ => ShowSuggestions();
        _suggestVariant.TooltipText = Loc.T("All the commander's decks, only budget or expensive ones, or one theme");
        _suggestVariant.ItemSelected += _ => LoadInsights();
        var average = RoundStyle.Button(Loc.T("Use the average deck"), RoundKind.Button, 15);
        average.CustomMinimumSize = new Vector2(0, 38);
        average.TooltipText = Loc.T("Replace the main deck with the average deck of the suggestions (or with the deck chosen above)");
        average.Pressed += AskAverageDeck;
        _suggestBar.AddThemeConstantOverride("separation", 8);
        _suggestBar.AddChild(Heading(Loc.T("Group")));
        _suggestBar.AddChild(_suggestSection);
        _suggestBar.AddChild(Heading(Loc.T("Sort")));
        _suggestBar.AddChild(_suggestSort);
        _suggestBar.AddChild(Heading(Loc.T("Decks")));
        _suggestBar.AddChild(_suggestVariant);
        _suggestBar.AddChild(average);
        RoundStyle.Wrap(_suggestInfo);
        _suggestBar.AddChild(_suggestInfo);
    }

    private static string Signed(double share) => (share >= 0 ? "+" : "−") + Math.Abs(share).ToString("P0");

    private static string PriceSortHint => " · " + Loc.T("Lowest / Highest price: on Cardmarket, its cheapest printing");

    /// <summary>
    /// Whether suggestions can be shown: in a commander format, with a commander chosen and the module's commander
    /// statistics; in another format (not limited), with the module's deck search for it.
    /// </summary>
    private bool CanSuggest => App.Instance.Formats.Count > 0 && (Format.Commander
        ? _deck.Commander.Count > 0 && CommanderInsightsSource.Available(App.Instance.Module)
        : SimilarDecksSource.Available(App.Instance.Module, Format.Id));

    /// <summary>What the suggestions are for: the commander, or the format (decks like this one are looked for again each time suggestions are opened).</summary>
    private string SuggestKey() => Format.Commander ? CommanderInsights.Slug(_deck.Commander.Select(e => e.Name)) : "similar:" + Format.Id;

    // Decks like this one are looked for again on the next load (opening suggestions).
    private bool _refind;

    /// <summary>Shows or hides the Search / Suggestions switch as the deck changes, and reloads suggestions for a new commander.</summary>
    private void RefreshSuggestMode()
    {
        _modeRow.Visible = CanSuggest;
        // Choosing a commander is done from the search.
        if ((!CanSuggest || _editingCommander) && _suggesting) SetSuggesting(false);
        else if (_suggesting && SuggestKey() != _insightsSlug) LoadInsights();
        else if (_suggesting) RefreshSuggestInfo();
    }

    private void SetSuggesting(bool on)
    {
        _suggesting = on && CanSuggest;
        RoundStyle.SetSwitch(_modes, _suggesting ? 1 : 0);
        _filterBody.Visible = !_suggesting;
        _suggestBar.Visible = _suggesting;
        RefreshChips();
        if (_suggesting && _deck.Commander.Count > 0 && _editingCommander)
        {
            // Suggestions are cards for the main deck.
            _editingCommander = false;
            RefreshDeck();
        }
        if (_suggesting)
        {
            bool commander = Format.Commander;
            _modes[1].TooltipText = commander ? Loc.T("The cards most played with your commander, by the community's decks")
                : Loc.T("The cards played by the community's decks most like yours");
            _suggestSort.TooltipText = commander
                ? Loc.T("Most played: in the most decks · Highest synergy: played more here than in other decks of these colors") + PriceSortHint
                : Loc.T("Most played: in the most decks like yours · Highest synergy: played more by the decks most like yours") + PriceSortHint;
            _suggestVariant.TooltipText = commander ? Loc.T("All the commander's decks, only budget or expensive ones, or one theme")
                : Loc.T("All the decks like yours, or one of them (with how many of your cards it plays)");
            if (!commander)
            {
                // The deck may have changed since the decks like it were found.
                _refind = true;
                _insightsKey = null;
                _insightsSlug = "";
            }
            LoadInsights();
        }
        else
        {
            if (_insights is null) _insightsKey = null; // try again next time
            RunSearch();
        }
    }

    private string? SelectedVariant => _suggestVariant.Selected >= 0 && _suggestVariant.Selected < _variants.Count ? _variants[_suggestVariant.Selected] : null;

    /// <summary>Downloads (or reads from the cache) the statistics for the deck's commander and the chosen theme, then shows them.</summary>
    private async void LoadInsights()
    {
        if (App.Instance.Module is not { } module) return;
        string slug = SuggestKey();
        bool commander = Format.Commander;
        if (slug != _insightsSlug)
        {
            _variants.Clear();
            _insightsSlug = slug;
        }
        string? variant = SelectedVariant;
        string key = slug + "|" + variant;
        if (key == _insightsKey)
        {
            // Already shown, or still loading.
            if (_insights is not null) ShowSuggestions();
            return;
        }
        _insightsKey = key;
        _insights = null;
        _results = new List<(CardEntry, Printing?)>();
        ShowPage(0);
        _resultInfo.Text = commander ? Loc.T("Loading suggestions…") : Loc.T("Looking for decks like yours…");
        _suggestInfo.Text = "";
        bool refind = _refind;
        _refind = false;
        var insights = commander
            ? await CommanderInsightsSource.PageAsync(module, slug, variant)
            : await SimilarDecksSource.SuggestAsync(module, Cards, Format.Id, Format.MinDeckSize, _deck, variant, refind);
        if (_insightsKey != key || !IsInsideTree()) return; // the commander, format or theme changed while loading
        _insights = insights;
        if (insights is null)
        {
            _resultInfo.Text = commander ? Loc.T("No suggestions for this commander") : Loc.T("No decks like yours");
            _suggestInfo.Text = commander ? Loc.T("There are no community statistics for this commander (or they couldn't be downloaded).")
                : Loc.T("No community decks like this one were found (or they couldn't be downloaded).");
            return;
        }
        if (_variants.Count == 0)
        {
            // Themes come with the commander's own page; a theme's page lists the same ones. For other formats each deck
            // like this one is a "theme".
            _suggestVariant.Clear();
            void Variant(string label, string? value) { _variants.Add(value); _suggestVariant.AddItem(label); }
            if (commander)
            {
                Variant(Loc.T($"All decks ({insights.Decks:N0})"), null);
                Variant(Loc.T("Budget"), "budget");
                Variant(Loc.T("Expensive"), "expensive");
                foreach (var theme in insights.Themes.Take(30)) Variant($"{theme.Name} ({theme.Decks:N0})", theme.Slug);
            }
            else
            {
                Variant(Loc.T($"All decks like yours ({insights.Decks})"), null);
                foreach (var theme in insights.Themes) Variant(Loc.T($"{theme.Name} ({theme.Decks} of your cards)"), theme.Slug);
            }
            _suggestVariant.Selected = 0;
        }
        _suggestSection.Clear();
        _suggestSection.AddItem(Loc.T("All suggestions"));
        foreach (var section in insights.Sections) _suggestSection.AddItem($"{section.Title} ({section.Cards.Count})");
        _suggestSection.Selected = 0;
        ShowSuggestions();
    }

    /// <summary>Fills the results with the chosen group of suggestions the card pool has, sorted as chosen.</summary>
    private void ShowSuggestions()
    {
        if (_insights is not { } insights) return;
        int section = _suggestSection.Selected;
        var cards = section <= 0 || section > insights.Sections.Count
            ? insights.Sections.SelectMany(s => s.Cards).DistinctBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            : insights.Sections[section - 1].Cards;
        cards = _suggestSort.Selected == 1 ? cards.OrderByDescending(c => c.Synergy) : cards.OrderByDescending(c => c.Inclusion);
        _suggestStats.Clear();
        var results = new List<(CardEntry, Printing?)>();
        int missing = 0, hidden = 0;
        string? legality = _legalOnly.ButtonPressed ? Format.Legality : null;
        foreach (var suggestion in cards)
        {
            if (Cards.Find(suggestion.Name) is not { } entry) { missing++; continue; }
            if (_supportedOnly.ButtonPressed && entry.Support != CardSupport.Full) { hidden++; continue; }
            if (legality is not null && !(entry.Record.Legalities.TryGetValue(legality, out var status) && status is "legal" or "restricted")) { hidden++; continue; }
            if (!_suggestStats.TryAdd(entry.Name, suggestion)) continue;
            results.Add((entry, null));
        }
        if (_suggestSort.Selected >= 2)
        {
            // By Cardmarket price (its cheapest printing); cards with no price listed last.
            bool highest = _suggestSort.Selected == 3;
            var priced = results.Where(r => PriceOf(r.Item1, null, null) is not null).ToList();
            results = (highest ? priced.OrderByDescending(r => PriceOf(r.Item1, null, null)) : priced.OrderBy(r => PriceOf(r.Item1, null, null)))
                .Concat(results.Where(r => PriceOf(r.Item1, null, null) is null)).ToList();
        }
        _results = results;
        ShowPage(0);
        var notes = new List<string>();
        if (hidden > 0) notes.Add(Loc.T($"{hidden} hidden by the filters"));
        if (missing > 0) notes.Add(Loc.T($"{missing} not in the card pool"));
        if (notes.Count > 0) _resultInfo.Text += " · " + string.Join(" · ", notes);
        RefreshSuggestInfo();
    }

    /// <summary>The number of decks behind the suggestions and the average deck's card types beside this deck's.</summary>
    private void RefreshSuggestInfo()
    {
        if (_insights is not { } insights) return;
        var mine = _deck.Main.GroupBy(e => GroupName(Cards.Find(e.Name)?.Definition)).ToDictionary(g => g.Key, g => g.Sum(e => e.Count));
        var parts = CommunityTypes.Where(t => insights.AverageTypes.GetValueOrDefault(t.Key) > 0)
            .Select(t => Loc.T($"{insights.AverageTypes[t.Key]} {CardWords.Group(t.Group).ToLowerInvariant()} (yours {mine.GetValueOrDefault(t.Group)})"));
        _suggestInfo.Text = (Format.Commander
                                ? Loc.T($"From {insights.Decks:N0} community decks · % = decks that play it · synergy = above other decks of its colors") + "\n"
                                : Loc.N(insights.Decks, $"From {insights.Decks:N0} community deck like yours · % = decks that play it · synergy = played more by the decks most like yours",
                                    $"From {insights.Decks:N0} community decks like yours · % = decks that play it · synergy = played more by the decks most like yours") + "\n")
                            + (insights.Decks == 1 ? Loc.T("This deck: ") : Loc.T("Average deck: ")) + string.Join(" · ", parts);
    }

    /// <summary>The community statistics' card type keys and the deck's groups they match.</summary>
    private static readonly (string Key, string Group)[] CommunityTypes =
    {
        ("creature", "Creatures"), ("planeswalker", "Planeswalkers"), ("instant", "Instants"), ("sorcery", "Sorceries"),
        ("artifact", "Artifacts"), ("enchantment", "Enchantments"), ("battle", "Battles"), ("land", "Lands"),
    };

    private void AskAverageDeck()
    {
        if (App.Instance.Module is not { } module || !CanSuggest) return;
        string slug = SuggestKey();
        string? variant = SelectedVariant;
        bool commander = Format.Commander;
        string question = commander
            ? variant is null ? Loc.T("Replace the main deck with the average deck of this commander?")
                : Loc.T($"Replace the main deck with the average deck of this commander ({_suggestVariant.GetItemText(_suggestVariant.Selected)})?")
            : variant is null ? Loc.T("Replace the main deck with the average of the decks like yours?") : Loc.T($"Replace the main deck with {_suggestVariant.GetItemText(_suggestVariant.Selected)}?");
        Ask(question,
            async () =>
            {
                var average = commander
                    ? await CommanderInsightsSource.AverageDeckAsync(module, slug, variant)
                    : SimilarDecksSource.Average(Format.Id, variant, Format.MinDeckSize);
                if (!IsInsideTree() || SuggestKey() != slug) return;
                if (average is null)
                {
                    MenuKit.Toast(this, commander ? Loc.T("There is no average deck for this commander.") : Loc.T("There are no decks like yours yet."));
                    return;
                }
                UseAverageDeck(average);
            });
    }

    /// <summary>Makes the average deck the main deck, leaving out cards the pool lacks (and, with "Playable only", unsupported ones).</summary>
    private void UseAverageDeck(DeckList average)
    {
        if (_readOnly) SetReadOnly(false);
        var missing = new List<string>();
        var unsupported = new List<string>();
        _deck.Main.Clear();
        foreach (var line in average.Main)
        {
            if (Cards.Find(line.Name) is not { } entry) { missing.Add(line.Name); continue; }
            if (_supportedOnly.ButtonPressed && entry.Support != CardSupport.Full) { unsupported.Add(entry.Name); continue; }
            DeckList.Adjust(_deck.Main, entry.Name, line.Count);
        }
        _editingCommander = false;
        _editingSideboard = false;
        _editingTokens = false;
        MarkDirty();
        RefreshDeck();
        ShowPage(_page);
        if (missing.Count == 0 && unsupported.Count == 0)
        {
            MenuKit.Toast(this, Loc.T($"Average deck loaded: {_deck.Main.Sum(e => e.Count)} cards"));
            return;
        }
        var text = Loc.T($"Average deck loaded: {_deck.Main.Sum(e => e.Count)} cards. Left out:");
        if (unsupported.Count > 0) text += "\n\n" + Loc.T($"Not playable yet ({unsupported.Count}): ") + string.Join(", ", unsupported);
        if (missing.Count > 0) text += "\n\n" + Loc.T($"Not in the card pool ({missing.Count}): ") + string.Join(", ", missing);
        MenuKit.Modal(this, Loc.T("Average deck"), text, null, ("OK", () => { }));
    }

    // ---------------------------------------------------------------- search

    private void RunSearch()
    {
        if (App.Instance.Cards is null) return;
        RefreshChips();
        if (_suggesting)
        {
            ShowSuggestions();
            return;
        }
        var colors = _colorToggles.Where(kv => kv.Key != "C" && kv.Value.ButtonPressed).Select(kv => kv.Key).ToHashSet();
        // Mana values, rarities and the order are terms of the search language added to what was typed.
        var terms = new List<string>();
        var mvs = _mvToggles.Where(kv => kv.Value.ButtonPressed).Select(kv => kv.Key == 7 ? "mv>=7" : $"mv={kv.Key}").ToList();
        if (mvs.Count > 0) terms.Add("(" + string.Join(" or ", mvs) + ")");
        var rarities = _rarityToggles.Where(kv => kv.Value.ButtonPressed).Select(kv => "r:" + kv.Key).ToList();
        if (rarities.Count > 0) terms.Add("(" + string.Join(" or ", rarities) + ")");
        if (Sorts[Math.Max(0, _sort.Selected)].Terms is { Length: > 0 } order) terms.Add(order);
        var query = new CardQuery
        {
            Text = string.Join(" ", terms.Prepend(_search.Text)),
            Colors = colors,
            Colorless = _colorToggles["C"].ButtonPressed,
            Types = TypeFilters[Math.Max(0, _typeFilter.Selected)].Type,
            SupportedOnly = _supportedOnly.ButtonPressed,
            LegalIn = _legalOnly.ButtonPressed ? Format.Legality : null,
            Set = SelectedSet?.Code,
        };
        CardSearchBox.Read(_search, Cards);
        var found = Cards.Search(query);
        _results = SelectedSet is { } set
            ? found.SelectMany(e => e.Record.Printings.Where(p => p.Set == set.Code && (rarities.Count == 0 || _rarityToggles.TryGetValue(p.Rarity.ToLowerInvariant(), out var on) && on.ButtonPressed))
                    .Select(p => (e, (Printing?)p)))
                .OrderBy(x => x.Item2!.CollectorNumber, Comparer<string>.Create(OracleJsonl.CompareNumbers)).ToList()
            : found.Select(e => (e, (Printing?)null)).ToList();
        ShowPage(0);
    }

    /// <summary>
    /// Sizes the results to the space they have: five cards a row, three rows (two on a handheld screen), as large as
    /// fit; a list fits as many lines as there is room for. The page shown keeps its first card.
    /// </summary>
    private void FitGrid()
    {
        var area = _gridArea.Size;
        if (area.X <= 0 || area.Y <= 0) return;
        float gap = GridGap;
        int columns = 5, rows = _compact ? 2 : 3;
        float width = MathF.Floor(Math.Min((area.X - gap * (columns - 1)) / columns, (area.Y - gap * (rows - 1) - 4) / rows * 63 / 88));
        var tile = new Vector2(width, MathF.Floor(width * 88 / 63));
        if (_listResults) (columns, rows) = (1, Math.Max(1, (int)(area.Y / 39)));
        if (tile == _tile && columns == _columns && rows == _rows) return;
        int first = Math.Max(0, _page * Math.Max(1, _columns * _rows));
        (_tile, _columns, _rows) = (tile, columns, rows);
        _grid.Columns = _columns;
        // The cards in the middle of the space they have.
        float used = _columns * _tile.X + (_columns - 1) * gap;
        _grid.Position = new Vector2(_listResults ? 0 : MathF.Floor(Math.Max(0, (area.X - used) / 2)), 2);
        if (_results.Count > 0) ShowPage(first / (_columns * _rows));
    }

    private SetInfo? SelectedSet => _setFilter.Selected > 0 && _setFilter.Selected <= _sets.Count ? _sets[_setFilter.Selected - 1] : null;

    private void ShowPage(int page)
    {
        int pageSize = Math.Max(1, _columns * _rows);
        int pages = Math.Max(1, (_results.Count + pageSize - 1) / pageSize);
        _page = Math.Clamp(page, 0, pages - 1);
        RoundStyle.Clear(_grid);
        RoundStyle.Clear(_resultList);
        // Handheld, the panel beside the results always shows a card: the page's first until another is focused.
        if (_compact && _results.Count > 0 && (_focused is null || !_results.Skip(_page * pageSize).Take(pageSize).Any(r => r.Entry == _focused.Value.Entry)))
            ShowFocused(_results[_page * pageSize].Entry, _results[_page * pageSize].Printing);
        foreach (var (entry, printing) in _results.Skip(_page * pageSize).Take(pageSize))
        {
            if (_listResults) _resultList.AddChild(ResultRow(entry, printing));
            else _grid.AddChild(Tile(entry, printing));
        }
        _resultCount.Text = _results.Count == 0 ? Loc.T("NO CARDS MATCH") : Loc.N(_results.Count, $"{_results.Count:N0} CARD", $"{_results.Count:N0} CARDS");
        _resultInfo.Text = _results.Count == 0 ? (_compact ? Loc.T("No cards match") : "") : Loc.T($"Page {_page + 1} of {pages}");
        _resultInfo.TooltipText = Loc.T($"{_results.Count:N0} cards");
        _prev.Disabled = _page == 0;
        _next.Disabled = _page >= pages - 1;
    }

    /// <summary>How many copies of a card the section shown has.</summary>
    private int CopiesOf(string name) => Section.Where(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Sum(e => e.Count);

    /// <summary>The copies badges of the results shown again (the deck changed), and the focused card's.</summary>
    private void RefreshCopyBadges()
    {
        if (_view == View.Search) ShowPage(_page);
        RefreshFocusPanel();
    }

    /// <summary>
    /// A result: the card in a frame of its color (gold with a violet ring when the deck has it), its price at the bottom
    /// left and the copies in the deck at the bottom right.
    /// </summary>
    private Control Tile(CardEntry entry, Printing? printing)
    {
        var tile = new Control { CustomMinimumSize = _tile };
        string? set = printing?.Set.ToUpperInvariant(), number = printing?.CollectorNumber;
        var definition = DefinitionOf(entry.Name, set, number);
        int copies = CopiesOf(entry.Name);
        var frame = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        frame.SetAnchorsPreset(LayoutPreset.FullRect);
        frame.AddThemeStyleboxOverride("panel", copies > 0
            ? new RoundFrame { Fill = new Color("0d0a14"), Line = RoundStyle.Gold, LineWidth = 2, Radius = 11, Glow = RoundStyle.Highlight with { A = 0.95f } }
            : new RoundFrame { Fill = new Color("0d0a14"), Line = FrameColor(definition), LineWidth = 2, Radius = 11 });
        tile.AddChild(frame);
        var card = new CardNode { Size = _tile - new Vector2(6, 6), Position = new Vector2(3, 3) };
        tile.AddChild(card);
        card.Setup(ViewOf(definition, -1), showCostPips: false);
        card.SetMeta("card", entry.Name);
        card.SetMeta("set", set ?? "");
        card.SetMeta("number", number ?? "");
        card.Clicked += _ =>
        {
            // Handheld, a touch first shows the card beside the results; touched again, it is added.
            if (_compact && !PadFocus.UsingButtons && _focused?.Entry != entry) { ShowFocused(entry, printing); return; }
            Add(entry.Name, 1, set, number);
        };
        PadFocus.Pressable(card);
        // A mouse's right-click takes a copy out; on a handheld (the controller's X) it opens the printings to add.
        card.RightClicked += _ =>
        {
            if (_compact) PrintingsToAdd(entry, card);
            else Add(entry.Name, -1, set, number);
        };
        card.FocusEntered += () => { if (_compact) ShowFocused(entry, printing); };
        if (printing is not null) card.TooltipText = $"{printing.SetName} #{printing.CollectorNumber} · {CardWords.Rarity(printing.Rarity)}";
        if (!_compact)
        {
            card.HoverStarted += c => ShowPreview(c, tile);
            card.HoverEnded += _ => HidePreview();
        }
        else card.HoverStarted += _ => ShowFocused(entry, printing);
        if (entry.Support != CardSupport.Full)
        {
            card.Modulate = new Color(1, 1, 1, 0.6f);
            card.TooltipText = (card.TooltipText.Length > 0 ? card.TooltipText + "\n" : "") + Loc.T("Not fully supported yet: some of its rules won't work in games.");
        }
        int tagSize = _compact ? 12 : Px(12);
        float bottom = _tile.Y - tagSize - 16;
        if (_suggesting && _suggestStats.TryGetValue(entry.Name, out var stats))
        {
            var strip = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(8, bottom - 34), Size = new Vector2(_tile.X - 16, 28) };
            strip.AddThemeStyleboxOverride("panel", new RoundFrame { Fill = new Color(0.05f, 0.03f, 0.09f, 0.9f), Line = RoundStyle.Line, Radius = 7, Padding = new Vector2(4, 1) });
            var text = RoundStyle.Label($"{stats.Inclusion:P0} · {Signed(stats.Synergy)}", tagSize + 1, RoundStyle.Text);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            strip.AddChild(text);
            tile.AddChild(strip);
            card.TooltipText = (card.TooltipText.Length > 0 ? card.TooltipText + "\n" : "")
                + Loc.T($"In {stats.Inclusion:P0} of the decks that could play it ({stats.Decks:N0} of {stats.PotentialDecks:N0}).") + "\n"
                + Loc.T($"Synergy {Signed(stats.Synergy)}: how much more it is played with this commander than in other decks of its colors.");
        }
        if (PriceOf(entry, set, number) is { } price)
        {
            var tag = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(8, bottom) };
            var box = new StyleBoxFlat { BgColor = new Color(7 / 255f, 5 / 255f, 13 / 255f, 0.85f), ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 1, ContentMarginBottom = 1 };
            box.SetCornerRadiusAll(5);
            tag.AddThemeStyleboxOverride("panel", box);
            tag.AddChild(RoundStyle.Label(Euros(price), tagSize, RoundStyle.Text));
            tile.AddChild(tag);
            card.TooltipText = (card.TooltipText.Length > 0 ? card.TooltipText + "\n" : "")
                + (printing is null ? Loc.T($"Cardmarket: from {Euros(price)} (its cheapest printing)") : Loc.T($"Cardmarket: {Euros(price)}"));
        }
        if (copies > 0)
        {
            var badge = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
            var box = new StyleBoxFlat { BgColor = RoundStyle.Highlight, BorderColor = RoundStyle.Gold, ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 1, ContentMarginBottom = 1 };
            box.SetBorderWidthAll(1);
            box.SetCornerRadiusAll(5);
            badge.AddThemeStyleboxOverride("panel", box);
            var count = RoundStyle.Label($"×{copies}", tagSize, RoundStyle.TextOnHighlight);
            if (RoundStyle.BoldFont is { } bold) count.AddThemeFontOverride("font", bold);
            badge.AddChild(count);
            tile.AddChild(badge);
            badge.Position = new Vector2(_tile.X - 8 - badge.GetCombinedMinimumSize().X, bottom);
        }
        return tile;
    }

    /// <summary>A result as a line of the list: name, cost, type, price and the copies in the deck.</summary>
    private Control ResultRow(CardEntry entry, Printing? printing)
    {
        string? set = printing?.Set.ToUpperInvariant(), number = printing?.CollectorNumber;
        var row = new PanelContainer { MouseFilter = MouseFilterEnum.Stop, FocusMode = FocusModeEnum.All, CustomMinimumSize = new Vector2(0, 36) };
        var normal = new RoundFrame { Fill = RoundStyle.PanelFill, Line = RoundStyle.Line with { A = 0.35f }, Radius = 8, Padding = new Vector2(10, 2) };
        row.AddThemeStyleboxOverride("panel", normal);
        var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", 12);
        int copies = CopiesOf(entry.Name);
        var count = RoundStyle.Label(copies > 0 ? $"×{copies}" : "", 15, RoundStyle.Gold);
        count.CustomMinimumSize = new Vector2(30, 0);
        line.AddChild(count);
        var name = RoundStyle.Label(entry.Name, 16, entry.Support == CardSupport.Full ? RoundStyle.Text : new Color("e0b050"));
        name.CustomMinimumSize = new Vector2(280, 0);
        name.ClipText = true;
        line.AddChild(name);
        line.AddChild(BoardStyle.MakeCostRow(entry.Definition.ManaCost.ToString(), 18, 11));
        var type = RoundStyle.Label(entry.Record.TypeLine, 15, RoundStyle.Dim);
        type.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        type.ClipText = true;
        line.AddChild(type);
        if (printing is not null) line.AddChild(RoundStyle.Label($"{printing.Set.ToUpperInvariant()} #{printing.CollectorNumber}", 14, RoundStyle.Dim));
        line.AddChild(RoundStyle.Label(PriceOf(entry, set, number) is { } price ? Euros(price) : "", 15, RoundStyle.Text));
        row.AddChild(line);
        row.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } click)
                Add(entry.Name, click.ButtonIndex == MouseButton.Left ? 1 : -1, set, number);
        };
        void Show() => ShowPreviewOf(ViewOf(DefinitionOf(entry.Name, set, number), -1), row.GetGlobalRect() with { Size = new Vector2(row.Size.X * 0.45f, row.Size.Y) });
        row.MouseEntered += Show;
        row.MouseExited += HidePreview;
        row.FocusEntered += () => { if (PadFocus.UsingButtons) Show(); };
        row.FocusExited += HidePreview;
        PadFocus.Pressable(row);
        return row;
    }

    /// <summary>The printings of a result to add a copy of (handheld, the controller's X): foil or not, each printing.</summary>
    private void PrintingsToAdd(CardEntry entry, Control at)
    {
        if (entry.Record.Printings.Count == 0) return;
        const int foilId = 1000000;
        bool foil = false;
        var menu = new PopupMenu();
        menu.AddCheckItem(Loc.T("Foil  ✦"), foilId);
        menu.AddSeparator();
        var printings = entry.Record.Printings.Reverse().ToList(); // newest first
        for (int i = 0; i < printings.Count; i++)
        {
            var p = printings[i];
            menu.AddItem(Loc.T($"Add: {p.SetName} ({p.Set.ToUpperInvariant()}) #{p.CollectorNumber}{(p.Foil ? "  ✦" : "")}"), i);
        }
        menu.HideOnCheckableItemSelection = false;
        menu.IdPressed += id =>
        {
            if (id == foilId)
            {
                foil = !foil;
                menu.SetItemChecked(0, foil);
                return;
            }
            var p = printings[(int)id];
            string set = p.Set.ToUpperInvariant();
            Add(entry.Name, 1, set, p.CollectorNumber, foil && Cards.CanBeFoil(entry.Name, set, p.CollectorNumber));
            menu.QueueFree();
        };
        menu.PopupHide += () => menu.QueueFree();
        menu.AddThemeFontSizeOverride("font_size", 17);
        AddChild(menu);
        menu.Position = (Vector2I)at.GetScreenPosition() + new Vector2I(20, 20);
        menu.Popup();
    }
}
