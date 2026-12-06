// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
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
}

/// <summary>
/// The window to choose a deck, meant for every screen that asks for one: the player's decks and the ready-made ones
/// apart; the ready-made ones by format (a deck shows under every format it is legal in), by set, and the ones mixing
/// sets ("Custom") by kind. Each deck shows as a <see cref="DeckTile"/>; the chosen one's details (kind, set, size, price,
/// legal formats, its card types and curve) and actions show beside. A ready-made deck isn't changed: it can be copied to
/// the player's decks. On a handheld screen it takes the whole screen, with the controller's buttons along the bottom:
/// L / R switch between the player's decks and the ready-made ones, A opens, X views, Y plays, + copies, B closes.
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

    private DeckPicker(DeckPickerActions actions, bool compact)
    {
        _actions = actions;
        _compact = compact;
        _tileSize = compact ? new Vector2(168, 122) : DeckTile.FullSize;
        _mineTab = RoundStyle.Button("My decks");
        _premadeTab = RoundStyle.Button("Premade");
        _search = RoundStyle.Field("Search decks…");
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

        if (_compact)
            box.AddChild(RoundStyle.HintBar(("A", "Open"), ("X", "View"), ("Y", "Play"), ("+", "Copy to my decks"), ("L R", "My decks / Premade"), ("B", "Close")));

        _searchDelay.Timeout += ShowGroup;
        AddChild(_searchDelay);

        _decks.AddRange(App.Instance.Decks.List(App.Instance.Module));
        var current = _actions.CurrentPath is { } path ? _decks.FirstOrDefault(d => d.Path == path) : null;
        _premade = current?.IsStarter ?? _decks.All(d => d.IsStarter);
        Describe();
        ShowTab(current);
        PadFocus.Cover(this, _chosen);
    }

    private Control BuildHeader()
    {
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 12);
        header.AddChild(RoundStyle.Title("Decks", _compact ? 28 : 34));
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
        _search.CustomMinimumSize = new Vector2(_compact ? 200 : 300, 40);
        _search.TextChanged += _ => _searchDelay.Start();
        header.AddChild(_search);
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        if (_actions.Import is { } import && !_compact) header.AddChild(Action("Import list", () => { Close(); import(); }));
        if (_actions.New is { } create) header.AddChild(Action("+ New deck", () => { Close(); create(); }));
        var close = Action("✕", Cancel);
        close.CustomMinimumSize = new Vector2(44, 40);
        close.TooltipText = "Close";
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
            groups.Add(new Group("", "All my decks", (_, _) => true, decks.Count));
            foreach (var format in formats)
                if (decks.Count(d => d.Info.FormatId == format.Id) is var n and > 0)
                    groups.Add(new Group("By format", format.Name, (d, _) => d.FormatId == format.Id, n));
            return groups;
        }
        if (Describing)
        {
            groups.Add(new Group("", "All premade decks", (_, _) => true, decks.Count));
            return groups;
        }
        foreach (var format in formats)
            if (decks.Count(d => d.Summary?.LegalFormats.Contains(format.Id) == true) is var n and > 0)
                groups.Add(new Group("By format", format.Name, (_, s) => s?.LegalFormats.Contains(format.Id) == true, n));
        var sets = App.Instance.Cards?.Sets ?? Array.Empty<Arcanum.Data.CardData.SetInfo>();
        foreach (var set in decks.Where(d => d.Summary?.Set is not null).GroupBy(d => d.Summary!.Set!)
                     .OrderByDescending(g => sets.FirstOrDefault(s => s.Code == g.Key)?.Released ?? "").ThenBy(g => g.Key))
        {
            var name = sets.FirstOrDefault(s => s.Code == set.Key)?.Name ?? set.Key.ToUpperInvariant();
            string code = set.Key;
            groups.Add(new Group("By set", $"{code.ToUpperInvariant()} · {name}", (_, s) => s?.Set == code, set.Count()));
        }
        foreach (var kind in decks.Where(d => d.Summary is { Set: null }).GroupBy(d => d.Summary!.Kind).OrderBy(g => g.Key))
        {
            string k = kind.Key;
            groups.Add(new Group("Custom", k, (_, s) => s is { Set: null } && s.Kind == k, kind.Count()));
        }
        return groups;
    }

    private static string KeyOf(Group group) => group.Section + "|" + group.Label;

    private void ShowTab(DeckInfo? choose)
    {
        RoundStyle.StyleButton(_mineTab, _premade ? RoundKind.Button : RoundKind.Primary);
        RoundStyle.StyleButton(_premadeTab, _premade ? RoundKind.Primary : RoundKind.Button);
        _mineTab.Text = $"My decks  {_decks.Count(d => !d.IsStarter)}";
        _premadeTab.Text = $"Premade  {_decks.Count(d => d.IsStarter)}";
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
                    head.Pressed += () => { if (!_closedSections.Remove(name)) _closedSections.Add(name); BuildNav(); };
                    _nav.AddChild(head);
                }
            }
            if (section.Length > 0 && _closedSections.Contains(section)) continue;
            var key = KeyOf(group);
            var item = RoundStyle.Button("", key == _groupKey ? RoundKind.Primary : RoundKind.Button, 15);
            item.CustomMinimumSize = new Vector2(0, _compact ? 34 : 38);
            item.ClipText = true;
            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.SetAnchorsPreset(LayoutPreset.FullRect);
            row.OffsetLeft = 12; row.OffsetRight = -10;
            var label = RoundStyle.Label(group.Label, 15, key == _groupKey ? RoundStyle.TextOnHighlight : RoundStyle.Text);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            label.ClipText = true;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            label.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(label);
            var count = RoundStyle.Label(group.Count.ToString(), 14, RoundStyle.Dim);
            count.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(count);
            item.AddChild(row);
            item.TooltipText = group.Label;
            item.Pressed += () => { _groupKey = key; BuildNav(); ShowGroup(); };
            _nav.AddChild(item);
        }
        if (_premade && Describing) _nav.AddChild(RoundStyle.Label("Sorting the decks by format and set…", 14, RoundStyle.Dim));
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
        _groupTitle.Text = group?.Label ?? (_premade ? "Premade" : "My decks");
        _groupCount.Text = decks.Count == 1 ? "1 deck" : $"{decks.Count} decks";
        foreach (var tile in _tiles) tile.QueueFree();
        _tiles.Clear();
        _chosen = null;
        foreach (var deck in decks)
        {
            var tile = new DeckTile(deck, DeckCatalog.Get(deck), _tileSize);
            tile.Chosen += Choose;
            tile.Opened += t => Do(_actions.Open ?? _actions.View, t.Info);
            tile.Viewed += t => Do(_actions.View, t.Info);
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
        float gap = _compact ? 10 : 14;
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
        _detail.AddChild(RoundStyle.Label(_premade ? "No premade decks here." : "No decks of yours here yet: start one with “+ New deck”, or copy a premade one.", 16, RoundStyle.Dim));
        _detail.GetChild<Label>(0).AutowrapMode = TextServer.AutowrapMode.WordSmart;
    }

    private void ShowDetail(DeckTile tile)
    {
        RoundStyle.Clear(_detail);
        var info = tile.Info;
        var summary = DeckCatalog.Get(info);
        var name = RoundStyle.Title(DeckTile.DisplayName(info), _compact ? 24 : 28);
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.AddChild(name);
        if (summary is null)
        {
            _detail.AddChild(RoundStyle.Label("Reading the deck…", 15, RoundStyle.Dim));
            AddButtons(info);
            return;
        }
        var parts = new List<string> { DeckTile.KindLabel(summary, info) };
        if (summary.Set is { } set) parts.Add(set.ToUpperInvariant());
        parts.Add($"{summary.Cards} cards");
        if (summary.Price is { } price) parts.Add(price.ToString("€0.00", System.Globalization.CultureInfo.InvariantCulture));
        var meta = RoundStyle.Label(string.Join(" · ", parts), 16, RoundStyle.Dim);
        meta.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.AddChild(meta);

        _detail.AddChild(RoundStyle.Title("Legal in", 18));
        var chips = new HFlowContainer();
        chips.AddThemeConstantOverride("h_separation", 6);
        chips.AddThemeConstantOverride("v_separation", 6);
        foreach (var format in App.Instance.Formats.Where(f => summary.LegalFormats.Contains(f.Id)))
            chips.AddChild(RoundStyle.Chip(format.Name, on: format.Id == info.FormatId));
        if (summary.LegalFormats.Count == 0) chips.AddChild(RoundStyle.Label("No format: see the deck's problems in the editor.", 14, RoundStyle.Dim));
        _detail.AddChild(chips);

        if (App.Instance.Cards is { } cards && Peek(info) is { } deck)
        {
            var stats = DeckSummaries.StatCards(deck.Commander.Concat(deck.Main), cards);
            var types = DeckStatistics.Types(stats);
            var line = string.Join(" · ", DeckSummaries.GroupOrder.Where(types.ContainsKey).Select(g => $"{g} {types[g]}"));
            var typesLabel = RoundStyle.Label(line, 15, RoundStyle.Text);
            typesLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _detail.AddChild(RoundStyle.Title("Cards", 18));
            _detail.AddChild(typesLabel);
            _detail.AddChild(MiniCurve(stats, _compact ? 44 : 60));
            _detail.AddChild(RoundStyle.Label($"Average mana value {DeckStatistics.AverageManaValue(stats):0.00}", 14, RoundStyle.Dim));
        }
        if (info.IsStarter)
        {
            var note = RoundStyle.Label("Premade decks aren't changed: a copy goes to your decks.", 14, RoundStyle.Dim);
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

    /// <summary>The curve of a deck's spells, bars by mana value 0 to 7+.</summary>
    public static Control MiniCurve(IReadOnlyCollection<StatCard> stats, float height)
    {
        var curve = DeckStatistics.Curve(stats);
        int max = Math.Max(1, curve.Max(b => b.Values.Sum()));
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, height + 18) };
        row.AddThemeConstantOverride("separation", 4);
        for (int i = 0; i < curve.Count; i++)
        {
            int n = curve[i].Values.Sum();
            var column = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.End, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            column.AddThemeConstantOverride("separation", 2);
            var bar = n > 0
                ? new RoundBar { From = new Color("e9c065"), To = new Color("a8762a"), Vertical = true, RadiusTop = 3 }
                : RoundBar.Solid(RoundStyle.Line with { A = 0.25f }, 0);
            bar.CustomMinimumSize = new Vector2(0, 2 + height * n / max);
            column.AddChild(bar);
            var label = RoundStyle.Label(i == DeckStatistics.CurveTop ? "7+" : i.ToString(), 12, RoundStyle.Dim);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            column.AddChild(label);
            column.TooltipText = $"{n} card(s) of mana value {(i == DeckStatistics.CurveTop ? "7 or more" : i)}";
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
        if (_actions.View is not null) Add(row, "View", () => Do(_actions.View, info));
        if (_actions.Play is not null) Add(row, "Play", () => Do(_actions.Play, info));
        if (_actions.Open is not null) Add(row, "Open", () => Do(_actions.Open, info), RoundKind.Primary);
        buttons.AddChild(row);
        var more = new HBoxContainer();
        more.AddThemeConstantOverride("separation", 8);
        if (info.IsStarter) Add(more, "Copy to my decks", () => Copy(info));
        else
        {
            Add(more, "Duplicate", () => Copy(info));
            Add(more, "Delete", () => AskDelete(info));
        }
        buttons.AddChild(more);
        _detail.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });
        _detail.AddChild(buttons);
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
        _decks.Clear();
        _decks.AddRange(App.Instance.Decks.List(App.Instance.Module));
        MenuKit.Toast(GetParent<Control>(), $"Copied to your decks as “{name}”");
        _premade = false;
        _groupKey = null;
        Describe();
        ShowTab(saved);
    }

    private void AskDelete(DeckInfo info)
    {
        MenuKit.Modal(this, "Delete deck", $"Delete “{info.Name}”? This can't be undone.", null,
            ("Cancel", () => { }),
            ("Delete", () =>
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

    /// <summary>The controller's buttons: L / R switch between the player's decks and the premade ones; Y plays; + copies.</summary>
    public override void _UnhandledInput(InputEvent @event)
    {
        if (PadFocus.IsStray(@event) || @event is not InputEventJoypadButton { Pressed: true } pad || !IsVisibleInTree() || PadFocus.IsCovered(this)) return;
        switch (pad.ButtonIndex)
        {
            case JoyButton.LeftShoulder or JoyButton.RightShoulder:
                _premade = !_premade;
                _groupKey = null;
                ShowTab(null);
                if (_tiles.Count > 0) _tiles[0].GrabFocus();
                break;
            case JoyButton.Y when _chosen is not null:
                Do(_actions.Play, _chosen.Info);
                break;
            case JoyButton.Start when _chosen is not null:
                Copy(_chosen.Info);
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }
}
