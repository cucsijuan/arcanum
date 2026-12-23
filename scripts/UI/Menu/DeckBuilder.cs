// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Play;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Views;
using Arcanum.UI.Board;
using Arcanum.UI.Decks;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// The deck builder, in three views switched from the header (a controller's ZL / ZR): <b>Search cards</b> (filters, the
/// results to add, the deck's list beside), <b>My deck</b> (the deck in stacks by type, a list or its text, with the
/// pointed card large beside it: copies, printing, foil, sideboard, cover) and <b>Stats</b> (curve by color, colors asked
/// for against the lands that make them, types, the odds of drawing lands, price, a sample hand, the format's problems).
/// Decks are opened, copied, played and deleted from the <see cref="DeckPicker"/> ("Decks ▾"). Premade decks open
/// read-only-saved: saving one makes a copy among the player's decks. On a handheld screen the views take the whole width,
/// the filters open over the results (−), the focused card shows large beside them, and the controller's buttons show
/// along the bottom.
/// </summary>
public partial class DeckBuilder : Control
{
    private enum View { Search, Stacks, Stats }

    private static string[] ViewNames => new[] { Loc.T("Search cards"), Loc.T("My deck"), Loc.T("Stats") };
    private static string[] CompactViewNames => new[] { Loc.T("Cards"), Loc.T("Deck"), Loc.T("Stats") };

    /// <summary>A screen too narrow for the full layout (a handheld console).</summary>
    private bool _compact;
    private const float CompactBelowWidth = 1700;

    // State
    private DeckList _deck = new();
    private DeckInfo? _info;
    private bool _dirty;
    /// <summary>Opened to look at ("View" in the picker): nothing changes until "Edit".</summary>
    private bool _readOnly;
    private bool _editingSideboard;
    private bool _editingCommander;
    private bool _editingTokens;
    private View _view = View.Search;
    private bool _stacksStale = true, _statsStale = true;

    // Header
    private readonly LineEdit _name = new() { PlaceholderText = Loc.T("Deck name") };
    private readonly Label _dirtyMark = RoundStyle.Title("*", 30);
    private readonly OptionButton _format = MenuKit.Options(Array.Empty<string>());
    private List<Button> _viewTabs = new();
    private readonly Label _countChip = RoundStyle.Label("", 18), _priceChip = RoundStyle.Label("", 18, RoundStyle.Dim), _legalChip = RoundStyle.Label("", 17);
    private PanelContainer _legalBox = null!;
    private readonly Button _editButton = RoundStyle.Button(Loc.T("Edit"), RoundKind.Primary);

    /// <summary>The mockups' sizes are for a 1440 × 900 screen; the full layout draws them this much larger.</summary>
    private float S => _compact ? 1 : 1.2f;
    private int Px(float size) => Mathf.RoundToInt(size * S);
    private float HeaderHeight => _compact ? 60 : 92;
    private const float FooterHeight = 44;

    private readonly Control[] _views = new Control[3];
    private readonly CardNode _preview = new() { SharpImage = true, ShowsOtherFace = true, MouseFilter = MouseFilterEnum.Ignore, Visible = false, ZIndex = 300 };
    private readonly AcceptDialog _importDialog = new();
    private readonly TextEdit _importText = new();

    public override async void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        _compact = GetViewportRect().Size.X < CompactBelowWidth;
        MenuKit.AddBackdrop(this);
        BuildHeader();

        // Search and stats keep a margin; the deck view's tool bar runs the whole width under the header.
        float pad = _compact ? 12 : 17, bottom = _compact ? FooterHeight : 0;
        for (int i = 0; i < _views.Length; i++)
        {
            bool edge = i == (int)View.Stacks;
            _views[i] = new Control
            {
                AnchorRight = 1, AnchorBottom = 1, Visible = i == 0,
                OffsetLeft = edge ? 0 : pad, OffsetTop = HeaderHeight + (edge ? 0 : pad), OffsetRight = edge ? 0 : -pad, OffsetBottom = -bottom - (edge ? 0 : pad),
            };
            AddChild(_views[i]);
        }
        BuildSearchView(_views[0]);
        BuildStacksView(_views[1]);
        BuildStatsView(_views[2]);
        if (_compact) AddChild(BuildFooter());
        BuildDialogs();

        _preview.Size = new Vector2(320, 446);
        AddChild(_preview);

        var loading = MenuKit.Hint(App.Instance.ContentStatus);
        loading.Position = new Vector2(140, 140);
        AddChild(loading);
        if (!await App.Instance.ContentReady)
        {
            loading.Text = Loc.T("Card data isn't available: install a content module to build decks.");
            return;
        }
        loading.QueueFree();

        foreach (var f in App.Instance.Formats) _format.AddItem(f.Name);
        _format.Selected = 0;
        FillSetFilter();
        NewDeck();
        RunSearch();
        ShowView(View.Search);
        // Debug: ARCANUM_OPEN_DECK=<n> opens the n-th saved/starter deck (screenshots, smoke tests).
        var saved = App.Instance.Decks.List(App.Instance.Module);
        if (int.TryParse(OS.GetEnvironment("ARCANUM_OPEN_DECK"), out int open) && open >= 0 && open < saved.Count) LoadDeck(saved[open]);
        // Debug: ARCANUM_SUGGEST=1 shows the commander suggestions of the opened deck.
        if (OS.GetEnvironment("ARCANUM_SUGGEST") == "1") SetSuggesting(true);
        // Debug: ARCANUM_DECK_VIEW=1 or 2 opens the stacks or the stats; ARCANUM_DECK_PICKER=1 opens the picker.
        if (int.TryParse(OS.GetEnvironment("ARCANUM_DECK_VIEW"), out int shown) && shown is >= 0 and <= 2) ShowView((View)shown);
        if (OS.GetEnvironment("ARCANUM_DECK_PICKER") is "1" or "2") OpenPicker();
    }

    private static IGameContent Play => App.Instance.Play!;
    private static ICardCatalog Cards => Play.Cards;

    /// <summary>The deck's sections besides the main one, in the chosen format; a section the format hasn't shows while the deck has cards in it.</summary>
    private DeckSection? Leaders => Play.Sections(Format).Leaders
        ?? (_deck.Commander.Count > 0 ? new DeckSection(Loc.T("Commander"), "", "", "Commander") : null);
    private DeckSection? Side => Play.Sections(Format).Side ?? (_deck.Sideboard.Count > 0 ? DeckSection.Sideboard : null);
    private FormatRules Format => App.Instance.Formats[Math.Max(0, _format.Selected)];

    // ---------------------------------------------------------------- header

    private void BuildHeader()
    {
        var back = new Panel { AnchorRight = 1, OffsetBottom = HeaderHeight, MouseFilter = MouseFilterEnum.Stop };
        back.AddThemeStyleboxOverride("panel", Band(0.85f, 0.5f, 2));
        AddChild(back);
        var bar = new HBoxContainer { AnchorRight = 1, OffsetLeft = _compact ? 16 : 24, OffsetRight = _compact ? -16 : -24, OffsetBottom = HeaderHeight };
        bar.AddThemeConstantOverride("separation", _compact ? 12 : 19);
        AddChild(bar);

        // The deck: "DECKS ▾" (the picker) over its name.
        var left = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, CustomMinimumSize = new Vector2(_compact ? 330 : 300, 0) };
        left.AddThemeConstantOverride("separation", 0);
        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", 10);
        var menu = TitleLink("←", _compact ? 15 : 18, Loc.T("Back to the menu"));
        menu.Pressed += () => ConfirmDiscard(() => App.Instance.GoTo(App.MainMenuScene));
        PadFocus.BackButton(menu);
        top.AddChild(menu);
        var decks = TitleLink(Loc.T("Decks ▾"), _compact ? 15 : 18, Loc.T("Open, copy, play or delete a deck, or start a new one"));
        decks.Pressed += OpenPicker;
        top.AddChild(decks);
        if (_compact)
        {
            // The handheld header has no room for the format beside the views: it sits by the picker.
            top.AddChild(RoundStyle.Title("·", 15, RoundStyle.Dim));
            top.AddChild(_format);
        }
        left.AddChild(top);
        var title = new HBoxContainer();
        title.AddThemeConstantOverride("separation", 4);
        StyleName(_compact ? 25 : 34);
        _name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _name.TextChanged += _ => MarkDirty();
        title.AddChild(_name);
        _dirtyMark.AddThemeFontSizeOverride("font_size", _compact ? 25 : 34);
        _dirtyMark.TooltipText = Loc.T("Unsaved changes");
        _dirtyMark.MouseFilter = MouseFilterEnum.Pass;
        _dirtyMark.Visible = false;
        title.AddChild(_dirtyMark);
        left.AddChild(title);
        bar.AddChild(left);

        // The views.
        if (_compact) bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        if (_compact) bar.AddChild(RoundStyle.Key("ZL"));
        var (strip, tabs) = RoundStyle.Switch(_compact ? CompactViewNames : ViewNames, _compact ? 18 : 23, i => ShowView((View)i), titles: true, height: _compact ? 40 : 50);
        strip.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        foreach (var tab in tabs) tab.CustomMinimumSize = new Vector2(Mathf.Max(_compact ? 0 : 150, tab.CustomMinimumSize.X), tab.CustomMinimumSize.Y);
        _viewTabs = tabs;
        bar.AddChild(strip);
        if (_compact) bar.AddChild(RoundStyle.Key("ZR"));
        bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        RoundStyle.StyleOption(_format, _compact ? 15 : 18);
        _format.CustomMinimumSize = new Vector2(_compact ? 120 : 160, _compact ? 0 : 46);
        _format.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _format.Flat = _compact;
        if (_compact)
        {
            _format.AddThemeColorOverride("font_color", RoundStyle.Gold);
            foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" }) _format.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
            if (RoundStyle.SpacedTitleFont(15) is { } font) _format.AddThemeFontOverride("font", font);
        }
        _format.ClipText = !_compact;
        _format.TooltipText = Loc.T("The deck is checked against this format, and the search shows only its legal cards");
        _format.ItemSelected += _ => { MarkDirty(); RunSearch(); RefreshDeck(); };
        if (!_compact) bar.AddChild(_format);

        if (RoundStyle.BoldFont is { } bold) _countChip.AddThemeFontOverride("font", bold);
        _countChip.AddThemeFontSizeOverride("font_size", _compact ? 16 : 18);
        _countChip.TooltipText = Loc.T("Cards in the deck (commander and main deck) and the least the format asks for");
        _countChip.MouseFilter = MouseFilterEnum.Pass;
        bar.AddChild(_countChip);
        if (!_compact)
        {
            _priceChip.TooltipText = Loc.T("Price on Cardmarket, for the printings you chose or the cheapest ones");
            _priceChip.MouseFilter = MouseFilterEnum.Pass;
            bar.AddChild(_priceChip);
        }
        _legalChip.AddThemeFontSizeOverride("font_size", _compact ? 16 : 18);
        _legalBox = RoundStyle.Pill(_legalChip, true);
        _legalBox.MouseFilter = MouseFilterEnum.Stop;
        _legalBox.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) ShowView(View.Stats); };
        bar.AddChild(_legalBox);

        _editButton.CustomMinimumSize = new Vector2(_compact ? 70 : 96, _compact ? 38 : 46);
        _editButton.AddThemeFontSizeOverride("font_size", _compact ? 15 : 18);
        _editButton.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _editButton.TooltipText = Loc.T("This deck was opened to look at: edit it");
        _editButton.Visible = false;
        _editButton.Pressed += () => SetReadOnly(false);
        bar.AddChild(_editButton);
        if (_compact) return; // the controller's + saves (see the footer)
        bar.AddChild(HeaderButton(Loc.T("Import"), OpenImport, Loc.T("Paste a deck list")));
        bar.AddChild(HeaderButton(Loc.T("Export"), Export, Loc.T("Copy the deck list to the clipboard")));
        var save = RoundStyle.Button(Loc.T("Save"), RoundKind.Primary, 18);
        if (RoundStyle.BoldFont is { } b) save.AddThemeFontOverride("font", b);
        save.CustomMinimumSize = new Vector2(112, 52);
        save.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        save.Pressed += Save;
        bar.AddChild(save);
    }

    /// <summary>The dark band behind the header (and the deck view's tool bar), a gold line under it.</summary>
    private static StyleBoxFlat Band(float alpha, float line, int width = 1)
    {
        var box = new StyleBoxFlat { BgColor = new Color(10 / 255f, 7 / 255f, 19 / 255f, alpha), BorderColor = new Color("e2b04a") with { A = line } };
        box.BorderWidthBottom = width;
        return box;
    }

    /// <summary>A link in gold capitals ("DECKS ▾", the way back).</summary>
    private static Button TitleLink(string text, int size, string tip)
    {
        var link = new Button { Text = text.ToUpperInvariant(), Flat = true, TooltipText = tip, FocusMode = FocusModeEnum.All };
        link.AddThemeFontSizeOverride("font_size", size);
        if (RoundStyle.SpacedTitleFont(size) is { } font)
            link.AddThemeFontOverride("font", new FontVariation { BaseFont = font, SpacingGlyph = Mathf.RoundToInt(size * 0.14f) });
        foreach (var name in new[] { "font_color", "font_pressed_color", "font_focus_color" }) link.AddThemeColorOverride(name, RoundStyle.Gold);
        link.AddThemeColorOverride("font_hover_color", new Color("fff0c4"));
        var empty = new StyleBoxEmpty();
        foreach (var name in new[] { "normal", "hover", "pressed", "hover_pressed" }) link.AddThemeStyleboxOverride(name, empty);
        link.AddThemeStyleboxOverride("focus", new RoundFrame { Fill = Colors.Transparent, Line = RoundStyle.LineBright with { A = 0.7f }, Radius = 6 });
        return link;
    }

    /// <summary>The deck's name as the header's title: gold Bebas capitals, a field only when clicked.</summary>
    private void StyleName(int size)
    {
        _name.AddThemeFontSizeOverride("font_size", size);
        if (RoundStyle.SpacedTitleFont(size) is { } font) _name.AddThemeFontOverride("font", new FontVariation { BaseFont = font, SpacingGlyph = Mathf.RoundToInt(size * 0.04f) });
        _name.AddThemeColorOverride("font_color", RoundStyle.Gold);
        _name.AddThemeColorOverride("font_uneditable_color", RoundStyle.Gold);
        _name.AddThemeColorOverride("font_placeholder_color", RoundStyle.Dim);
        _name.AddThemeColorOverride("caret_color", RoundStyle.Gold);
        _name.AddThemeColorOverride("selection_color", RoundStyle.Highlight);
        var empty = new StyleBoxEmpty();
        _name.AddThemeStyleboxOverride("normal", empty);
        _name.AddThemeStyleboxOverride("read_only", empty);
        _name.AddThemeStyleboxOverride("focus", new RoundFrame { Fill = RoundStyle.WellFill with { A = 0.6f }, Line = RoundStyle.Line with { A = 0.6f }, Radius = 6 });
        _name.ExpandToTextLength = false;
        _name.CustomMinimumSize = new Vector2(0, size + 6);
    }

    private Button HeaderButton(string text, Action action, string tip)
    {
        var button = RoundStyle.Button(text, RoundKind.Button, 18);
        button.CustomMinimumSize = new Vector2(104, 52);
        button.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        button.TooltipText = tip;
        button.Pressed += action;
        return button;
    }

    /// <summary>A controller button's name beside the control it works (L / R beside the pages or the sections).</summary>
    private static Control PadKey(string name) => RoundStyle.Key(name);

    private void ShowView(View view)
    {
        _view = view;
        HidePreview();
        for (int i = 0; i < _views.Length; i++) _views[i].Visible = i == (int)view;
        RoundStyle.SetSwitch(_viewTabs, (int)view, RoundStyle.Text);
        if (view == View.Stacks && _stacksStale) RefreshStacks();
        if (view == View.Stats && _statsStale) RefreshStats();
        UpdateHints();
        PadFocus.Offer(_views[(int)view]);
    }

    private void UpdateTitle()
    {
        _countChip.Text = "";
        if (App.Instance.Formats.Count == 0 || App.Instance.Play is null) return;
        int cards = _deck.Commander.Sum(e => e.Count) + _deck.Main.Sum(e => e.Count);
        _countChip.Text = _compact ? $"{cards}/{Format.MinDeckSize}" : $"{cards} / {Format.MinDeckSize}";
        var prices = _deck.Commander.Concat(_deck.Main).Concat(_deck.Sideboard)
            .Select(e => (e.Count, Price: Cards.Find(e.Name) is { } c ? PriceOf(c, e.Set, e.Number, e.Foil) : null)).ToList();
        _priceChip.Visible = HasPrices;
        _priceChip.Text = Euros(prices.Sum(p => p.Count * (p.Price ?? 0)));
        var issues = Play.Check(_deck, Format);
        var errors = issues.Where(i => i.Severity == IssueSeverity.Error).ToList();
        _legalChip.Text = errors.Count == 0 ? Loc.T("✓ Legal") : Loc.N(errors.Count, $"✗ {errors.Count} problem", $"✗ {errors.Count} problems");
        RoundStyle.SetPill(_legalBox, _legalChip, errors.Count == 0);
        _legalBox.TooltipText = (errors.Count == 0 ? Loc.T($"Legal in {Loc.Content(Format.Name)}") : string.Join("\n", errors.Take(8).Select(e => "• " + Loc.Said(e.Message))))
                                + "\n" + Loc.T("Click for the deck's statistics");
        _dirtyMark.Visible = _dirty;
    }

    // ---------------------------------------------------------------- the deck changes

    private List<DeckEntry> Section => _editingTokens ? _deck.Main : _editingCommander ? _deck.Commander : _editingSideboard ? _deck.Sideboard : _deck.Main;

    private void Add(string name, int delta, string? set = null, string? number = null, bool foil = false) =>
        AddTo(delta > 0 && Section == _deck.Main && Cards.Find(name) is { } card && Play.Leads(card, Format) ? _deck.Commander : Section, name, delta, set, number, foil);

    private void AddTo(List<DeckEntry> section, string name, int delta, string? set = null, string? number = null, bool foil = false)
    {
        if (_readOnly)
        {
            MenuKit.Toast(this, Loc.T("Press Edit to change this deck."));
            return;
        }
        // Removing from the results takes a copy of any printing when that exact printing isn't in the deck.
        if (delta < 0 && !section.Any(e => e.SameCard(name, set, number, foil)) && section.LastOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } other)
            (set, number, foil) = (other.Set, other.Number, other.Foil);
        DeckList.Adjust(section, name, delta, set, number, foil);
        MarkDirty();
        RefreshDeck();
        RefreshCopyBadges();
    }

    private void MarkDirty()
    {
        _dirty = true;
        UpdateTitle();
    }

    /// <summary>Everything that shows the deck again: the header, the deck beside the search, and the view shown (the others when next shown).</summary>
    private void RefreshDeck()
    {
        if (App.Instance.Play is null) return;
        if (Leaders is null) _editingCommander = false;
        else if (Play.Sections(Format).Leaders is { } leaders) _deck.LeaderHeading = leaders.Heading;
        if (Side is null) _editingSideboard = false;
        if (DeckTokens().Count == 0) _editingTokens = false;
        UpdateTitle();
        RefreshRail();
        RefreshFocusPanel();
        _stacksStale = _statsStale = true;
        if (_view == View.Stacks) RefreshStacks();
        if (_view == View.Stats) RefreshStats();
        RefreshSuggestMode();
    }

    private void SetReadOnly(bool on)
    {
        _readOnly = on;
        _editButton.Visible = on;
        _name.Editable = !on;
        _format.Disabled = on;
    }

    // ---------------------------------------------------------------- shared helpers

    private static CardView ViewOf(CardDefinition d, int id) => MenuKit.CardViewOf(d, id);

    /// <summary>A card the game knows, in a printing (its art, foil when asked and possible) or its default one.</summary>
    private static CardFace FaceOf(string name, string? set, string? number, bool foil = false, int id = -1) =>
        GameScreens.Of(App.Game).Face(Cards.Find(name)!, set, number, foil) with { Id = id };

    /// <summary>
    /// What a copy goes for on Cardmarket (prices from when the card data was downloaded): its printing's, foil or not, when one
    /// is chosen, else the cheapest printing's. Null: not listed.
    /// </summary>
    private static double? PriceOf(CardListing entry, string? set, string? number, bool foil = false) =>
        set is not null && entry.Info.FindPrinting(set, number) is { } printing ? printing.Prices.EurFor(foil) : CardFilter.CheapestPrice(entry, euros: true);

    /// <summary>The game's cards come in printings to choose from.</summary>
    private static bool HasPrintings => App.PlaysClassic || Cards.Sets.Count > 0;

    /// <summary>The game's cards have market prices (else nothing about prices shows).</summary>
    private static bool HasPrices => App.PlaysClassic || (_priced ??= new()).GetValue(Play, p => new(p.Cards.Cards.Any(c => CardFilter.CheapestPrice(c, euros: true) is not null))).Value;
    private static System.Runtime.CompilerServices.ConditionalWeakTable<IGameContent, System.Runtime.CompilerServices.StrongBox<bool>>? _priced;

    /// <summary>What a copy costs, beside the card ("" in a game without prices).</summary>
    private static string PriceText(CardListing entry, string? set, string? number, bool foil = false) =>
        PriceOf(entry, set, number, foil) is { } price ? Loc.T($"{Euros(price)} each") : HasPrices ? Loc.T("no price") : "";

    private static string Euros(double price) => price.ToString("€0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static string GroupName(CardDefinition? d) => DeckSummaries.Group(d);

    /// <summary>Shows the large card beside <paramref name="anchor"/>, on whichever side has room.</summary>
    private void ShowPreview(CardNode card, Control anchor)
    {
        if (card.Face is not { } face) return;
        _preview.MirrorFoil(card); // a foil card shines on the preview as it does under the pointer
        _preview.Setup(face, showCostPips: false);
        PlacePreview(anchor.GetGlobalRect());
    }

    private void ShowPreviewOf(CardFace face, Rect2 beside)
    {
        _preview.MirrorFoil(null);
        _preview.Setup(face, false);
        PlacePreview(beside);
    }

    private void PlacePreview(Rect2 rect)
    {
        var screen = GetViewportRect().Size;
        float x = rect.End.X + 12 + _preview.Size.X < screen.X - 10 ? rect.End.X + 12 : rect.Position.X - _preview.Size.X - 12;
        _preview.Position = new Vector2(Math.Max(10, x), Math.Clamp(rect.Position.Y - 60, 80, screen.Y - _preview.Size.Y - 20));
        _preview.Visible = true;
        MoveChild(_preview, -1);
    }

    private void HidePreview()
    {
        _preview.MirrorFoil(null);
        _preview.Visible = false;
    }

    /// <summary>A section's title in the rounded look's gold capitals.</summary>
    private static Label Heading(string text, int size = 17) => RoundStyle.Title(text.ToUpperInvariant(), size);

    // ---------------------------------------------------------------- the controller

    private readonly HBoxContainer _hintBar = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private float _leftTrigger, _rightTrigger;

    /// <summary>The handheld footer: the controller's buttons for the view shown, and + Save at the right.</summary>
    private Control BuildFooter()
    {
        var footer = new PanelContainer { AnchorTop = 1, AnchorRight = 1, AnchorBottom = 1, OffsetTop = -FooterHeight, MouseFilter = MouseFilterEnum.Stop };
        var box = new StyleBoxFlat { BgColor = new Color(10 / 255f, 7 / 255f, 19 / 255f, 0.92f), BorderColor = new Color("e2b04a") with { A = 0.5f }, ContentMarginLeft = 18, ContentMarginRight = 18 };
        box.BorderWidthTop = 1;
        footer.AddThemeStyleboxOverride("panel", box);
        var row = new HBoxContainer();
        row.AddChild(_hintBar);
        row.AddChild(Hint("+", Loc.T("Save")));
        footer.AddChild(row);
        return footer;
    }

    private static Control Hint(string button, string does)
    {
        var hint = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        hint.AddThemeConstantOverride("separation", 7);
        hint.AddChild(RoundStyle.Key(button));
        var text = RoundStyle.Label(does, 15);
        text.VerticalAlignment = VerticalAlignment.Center;
        hint.AddChild(text);
        return hint;
    }

    /// <summary>The controller's buttons along the bottom of a handheld screen, for the view shown.</summary>
    private void UpdateHints()
    {
        if (!_compact) return;
        RoundStyle.Clear(_hintBar);
        _hintBar.AddThemeConstantOverride("separation", 22);
        // What the game or the deck has none of (printings, a side, playing first in the statistics) isn't offered.
        string printing = HasPrintings ? Loc.T("Printing & foil") : "", move = Side is null && !_editingCommander ? "" : _editingSideboard || _editingCommander ? Loc.T("To main") : Loc.T("To side");
        (string, string)[] hints = _view switch
        {
            View.Search => new[] { ("A", Loc.T("Add")), ("Y", Loc.T("Remove")), ("X", printing), ("−", Loc.T("Filters")), ("B", Loc.T("Back")) },
            View.Stacks => new[] { ("A", Loc.T("Add one")), ("Y", Loc.T("Remove one")), ("X", printing), ("−", move), ("B", Loc.T("Back")) },
            _ => new[] { ("X", Loc.T("Sample hand")), ("Y", !_asksWhoIsFirst ? "" : _onThePlay ? Loc.T("Playing first / second") : Loc.T("Playing second / first")), ("B", Loc.T("Back")) },
        };
        foreach (var (button, does) in hints.Where(h => h.Item2.Length > 0)) _hintBar.AddChild(Hint(button, does));
    }

    /// <summary>
    /// The controller: ZL / ZR switch views; L / R (or Page Up / Down) turn the results' pages or switch the deck's
    /// sections; Y takes a copy of the focused card out; − opens the filters or moves the card to the other section;
    /// + saves; on the stats, X deals a sample hand and Y switches playing first or second.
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
            int step = trigger.Axis == JoyAxis.TriggerLeft ? -1 : 1;
            ShowView((View)(((int)_view + step + 3) % 3));
            GetViewport().SetInputAsHandled();
            return;
        }
        int page = @event switch
        {
            InputEventKey { Pressed: true, Echo: false, Keycode: Key.Pageup } => -1,
            InputEventKey { Pressed: true, Echo: false, Keycode: Key.Pagedown } => 1,
            InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.LeftShoulder } => -1,
            InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.RightShoulder } => 1,
            _ => 0,
        };
        if (page != 0)
        {
            if (_view == View.Search) ShowPage(_page + page);
            else if (_view == View.Stacks) StepSection(page);
            else return;
            GetViewport().SetInputAsHandled();
            return;
        }
        if (@event is not InputEventJoypadButton { Pressed: true } pad) return;
        var focused = GetViewport().GuiGetFocusOwner();
        switch (pad.ButtonIndex)
        {
            case JoyButton.Start:
                Save();
                break;
            case JoyButton.Back when _view == View.Search:
                if (_compact) OpenFilters();
                else return;
                break;
            case JoyButton.Back when _view == View.Stacks && _stackLine is { } line:
                MoveToOtherSection(line);
                break;
            case JoyButton.Y when _view == View.Search && focused?.GetMeta("card", "").AsString() is { Length: > 0 } name:
                Add(name, -1, NullIfEmpty(focused.GetMeta("set", "").AsString()), NullIfEmpty(focused.GetMeta("number", "").AsString()));
                break;
            case JoyButton.Y when _view == View.Stacks && _stackLine is { } line:
                Add(line.Name, -1, line.Set, line.Number, line.Foil);
                break;
            case JoyButton.Y when _view == View.Stats && _asksWhoIsFirst:
                SetOnThePlay(!_onThePlay);
                break;
            case JoyButton.X when _view == View.Stats:
                DealHand();
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }

    private static string? NullIfEmpty(string text) => text.Length == 0 ? null : text;

    // ---------------------------------------------------------------- files

    private void OpenPicker()
    {
        HidePreview();
        var picker = DeckPicker.Open(this, new DeckPickerActions
        {
            CurrentPath = _info?.Path,
            Open = info => ConfirmDiscard(() => { LoadDeck(info); ShowView(View.Search); }),
            View = info => ConfirmDiscard(() => { LoadDeck(info); SetReadOnly(true); ShowView(View.Stacks); }),
            Play = info => ConfirmDiscard(() => { PlaySetup.WithDeck = info; App.Instance.GoTo(App.PlaySetupScene); }),
            New = () => ConfirmDiscard(() => { NewDeck(); ShowView(View.Search); }),
            Import = OpenImport,
        });
        // Debug: ARCANUM_DECK_PICKER=2 opens it on the premade decks.
        if (OS.GetEnvironment("ARCANUM_DECK_PICKER") == "2") Callable.From(() => picker.ShowPremade(true)).CallDeferred();
    }

    private void NewDeck()
    {
        _deck = new DeckList();
        _info = null;
        _name.Text = Loc.T("New deck");
        _editingSideboard = false;
        _editingCommander = false;
        _editingTokens = false;
        SetReadOnly(false);
        _dirty = false;
        RefreshDeck();
        ShowPage(_page);
    }

    private void LoadDeck(DeckInfo info)
    {
        var (deck, _) = App.Instance.Decks.Load(info);
        _deck = deck;
        _info = info;
        _name.Text = DeckTile.DisplayName(info);
        int formatIndex = App.Instance.Formats.FindIndex(f => f.Id == info.FormatId);
        _format.Selected = Math.Max(0, formatIndex);
        _editingSideboard = false;
        _editingCommander = false;
        _editingTokens = false;
        SetReadOnly(false);
        _dirty = false;
        RefreshDeck();
        RunSearch();
    }

    private void Save()
    {
        var name = _name.Text.Trim();
        if (name.Length == 0)
        {
            MenuKit.Toast(this, Loc.T("Give the deck a name first."));
            return;
        }
        // Premade decks aren't changed: saving one makes a copy of the player's.
        var previous = _info is { IsStarter: true } ? null : _info;
        if (previous is not null) DeckCatalog.Forget(previous);
        _info = App.Instance.Decks.Save(name, Format.Id, _deck, previous);
        DeckCatalog.Forget(_info);
        _dirty = false;
        SetReadOnly(false);
        UpdateTitle();
        MenuKit.Toast(this, Loc.T($"Saved “{name}”"));
    }

    private void Export()
    {
        DisplayServer.ClipboardSet(_deck.Export());
        MenuKit.Toast(this, Loc.T("Deck list copied to the clipboard"));
    }

    private void OpenImport()
    {
        _importText.Text = "";
        _importDialog.PopupCentered();
    }

    private void BuildDialogs()
    {
        _importDialog.Title = Loc.T("Import deck");
        _importDialog.OkButtonText = Loc.T("Import");
        _importDialog.Size = new Vector2I(720, 560);
        var box = new VBoxContainer();
        box.AddChild(MenuKit.Hint(Loc.T("Paste a deck list: one \"4 Card Name\" per line, optionally with the set code and collector number (\"4 Card Name (ABC) 123\") to choose the printing. \"Sideboard\", \"Commander\" and \"Companion\" sections are understood.")));
        _importText.CustomMinimumSize = new Vector2(680, 420);
        _importText.AddThemeFontSizeOverride("font_size", 14);
        box.AddChild(_importText);
        _importDialog.AddChild(box);
        _importDialog.Confirmed += Import;
        AddChild(_importDialog);
    }

    private void Import()
    {
        try
        {
            var deck = DeckList.Parse(_importText.Text);
            var unknown = deck.Main.Concat(deck.Sideboard).Concat(deck.Commander).Where(e => Cards.Find(e.Name) is null).Select(e => e.Name).Distinct().ToList();
            _deck = deck;
            _info = null;
            if (_name.Text.Length == 0 || _name.Text == Loc.T("New deck")) _name.Text = Loc.T("Imported deck");
            _editingSideboard = false;
            _editingCommander = false;
            _editingTokens = false;
            SetReadOnly(false);
            MarkDirty();
            RefreshDeck();
            ShowPage(_page);
            MenuKit.Toast(this, unknown.Count == 0 ? Loc.T("Deck imported") : Loc.T($"Imported; {unknown.Count} unknown card(s) shown in red"));
        }
        catch (FormatException e)
        {
            MenuKit.Toast(this, Loc.Said(e.Message));
        }
    }

    private void ConfirmDiscard(Action proceed, Action? cancelled = null)
    {
        if (!_dirty) { proceed(); return; }
        Ask(Loc.T("Discard unsaved changes to this deck?"), proceed, cancelled);
    }

    /// <summary>A yes/no question over the screen.</summary>
    private void Ask(string question, Action yes, Action? no = null) =>
        MenuKit.Modal(this, "Arcanum", question, null, (Loc.T("Cancel"), () => no?.Invoke()), (Loc.T("Yes"), yes));
}
