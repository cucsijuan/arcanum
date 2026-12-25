// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Formats;
using Arcanum.Data.Play;
using Arcanum.Engine.Core;
using Arcanum.Net.Lobby;
using Arcanum.Net.Protocol;
using Arcanum.Net.Services;
using Arcanum.UI.Decks;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// Online play by direct connection, in the frame of the play screens. With no room it is the join page: an invite code, an
/// address, or one of the open rooms (rooms are opened from Play). In a room it shows the seats with their decks: the host's
/// room keeps Play's header (Online chosen, the kind of game shown but fixed) with the invite code and the buttons to fill
/// seats with the computer and start; a guest sees the seats, changes their deck and waits for the host to start.
/// </summary>
public partial class OnlineScreen : Control
{
    /// <summary>Set when the player chose, at the start of the game, to get back into their unfinished game.</summary>
    public static bool RejoinOnOpen { get; set; }

    private enum PageKind { None, Join, Host, Guest }

    private readonly List<DeckInfo> _decks = new();
    private Control? _page;
    private PlayFrame _frame = null!;
    private PageKind _kind;
    private float _leftTrigger, _rightTrigger;
    private static OnlineService Online => App.Instance.Online;

    public override async void _Ready()
    {
        _backToPlay = BackToPlay;
        BackToPlay = false;
        SetAnchorsPreset(LayoutPreset.FullRect);
        MenuKit.AddBackdrop(this);
        var loading = RoundStyle.Label(App.Instance.ContentStatus, 16, RoundStyle.Dim);
        loading.SetAnchorsPreset(LayoutPreset.Center);
        AddChild(loading);
        await App.Instance.ContentReady;
        if (!IsInstanceValid(this)) return;
        loading.QueueFree();
        _decks.AddRange(App.Instance.Decks.List(App.Instance.Module));

        Online.SignIn(PlayerName);
        Online.Changed += Rebuild;
        Online.Status += ShowStatus;
        Rebuild();
        AutoStart();
        OfferRejoin();
        OnlinePrompts.OfferAccount(this, Rebuild, ShowStatus);
    }

    private static bool _replayed;

    /// <summary>
    /// Quick testing without the menus: ARCANUM_ONLINE_HOST=port[,players] hosts with the first deck (the computer takes
    /// seats left free after ARCANUM_ONLINE_WAIT seconds, default 20) and starts when the lobby is complete
    /// (ARCANUM_ONLINE_EVENT=draft|sealed hosts an event with the first booster source instead);
    /// ARCANUM_ONLINE_JOIN=address joins; ARCANUM_ONLINE_CODE=invite code joins by code; ARCANUM_ONLINE_BROWSE=1 joins the first
    /// lobby the browser finds; ARCANUM_ONLINE_REJOIN=1 gets back into the last joined game.
    /// </summary>
    private void AutoStart()
    {
        var host = OS.GetEnvironment("ARCANUM_ONLINE_HOST");
        var join = OS.GetEnvironment("ARCANUM_ONLINE_JOIN");
        var code = OS.GetEnvironment("ARCANUM_ONLINE_CODE");
        bool browse = OS.GetEnvironment("ARCANUM_ONLINE_BROWSE") == "1";
        // ARCANUM_REPLAY=<file>: plays a recording again (the "Record games" setting), "latest" for the newest one.
        if (OS.GetEnvironment("ARCANUM_REPLAY") is { Length: > 0 } replay && !_replayed)
        {
            _replayed = true;
            Online.Status += text => GD.Print($"ONLINE {text}");
            if ((replay == "latest" ? OnlineService.LatestRecording() : replay) is { } path) Online.ReplayRecording(path);
            return;
        }
        if (OS.GetEnvironment("ARCANUM_ONLINE_REJOIN") == "1")
        {
            Online.Status += text => GD.Print($"ONLINE {text}");
            Online.Rejoin("Guest");
            return;
        }
        if (_decks.Count == 0 || (host.Length == 0 && join.Length == 0 && code.Length == 0 && !browse)) return;
        Online.Status += text => GD.Print($"ONLINE {text}");
        Online.Changed += () => GD.Print($"ONLINE lobby: {Online.HostedLobby?.StartProblem ?? Online.Lobby?.State?.Seats.Count.ToString() ?? "-"}");
        string? internet = null;
        Online.Changed += () =>
        {
            if (Online.InternetStatus == internet) return;
            internet = Online.InternetStatus;
            GD.Print($"ONLINE {internet}");
        };
        bool playing = false;
        Online.Changed += () =>
        {
            if (playing || Online.Session is null) return;
            playing = true;
            GD.Print("ONLINE game started");
        };
        int deckIndex = int.TryParse(OS.GetEnvironment("ARCANUM_ONLINE_DECK"), out int d) ? d % _decks.Count : 0;
        var deck = _decks[deckIndex];
        if (join.Length > 0 || code.Length > 0 || browse) _lastDeckName = deck.Name; // the room sends it once it is seen to take one (an event doesn't)
        if (join.Length > 0)
        {
            Online.Join($"Guest {OS.GetProcessId() % 100}", join);
            return;
        }
        if (code.Length > 0)
        {
            Online.JoinByCode($"Guest {OS.GetProcessId() % 100}", code);
            return;
        }
        if (browse)
        {
            BrowseAndJoin();
            return;
        }
        string? printedCode = null;
        Online.Changed += () =>
        {
            if (Online.PublishedLobby is not { } published || published.InviteCode == printedCode) return;
            printedCode = published.InviteCode;
            GD.Print($"ONLINE invite code {Arcanum.Net.Services.InviteCode.Display(printedCode)}");
        };
        var parts = host.Split(',');
        int port = int.TryParse(parts[0], out int p) ? p : OnlineService.DefaultPort;
        int players = parts.Length > 1 && int.TryParse(parts[1], out int n) ? Math.Clamp(n, 2, 4) : 2;
        var eventMode = OS.GetEnvironment("ARCANUM_ONLINE_EVENT");
        if (eventMode.Length > 0 && App.Instance.Limited.Sources().FirstOrDefault() is { } eventSource)
            Online.HostEvent("Host", eventMode == "sealed" ? Arcanum.Data.Limited.LimitedMode.Sealed : Arcanum.Data.Limited.LimitedMode.Draft,
                eventSource, 1, players, port);
        else Online.Host("Host", App.Instance.FormatById(deck.FormatId), players, port, deck);
        int wait = int.TryParse(OS.GetEnvironment("ARCANUM_ONLINE_WAIT"), out int w) ? w : 20;
        GetTree().CreateTimer(wait).Timeout += () =>
        {
            if (Online.HostedLobby is not { Game: null } lobby) return;
            for (int i = 1; i < lobby.Settings.Seats; i++)
                if (lobby.State.Seats[i].Kind == LobbySeatKind.Open)
                {
                    var (list, _) = App.Instance.Decks.Load(_decks[(deckIndex + i) % _decks.Count]);
                    if (lobby.Settings.Event is not null) lobby.SetComputer(i, Loc.T($"Computer {i}"), "", "");
                    else lobby.SetComputer(i, Loc.T($"Computer {i}"), _decks[(deckIndex + i) % _decks.Count].Name, list.Export());
                }
        };
        Online.Changed += () =>
        {
            if (Online.HostedLobby is { Game: null, Event: null, StartProblem: null }) Online.StartGame();
        };
    }

    private async void BrowseAndJoin()
    {
        var found = await Online.SearchLobbiesAsync();
        GD.Print($"ONLINE browser found {found.Count}: {string.Join("; ", found.Select(l => $"{l.HostName} {l.Format} {l.OpenSeats}/{l.Seats}"))}");
        if (found.FirstOrDefault() is { } first) Online.JoinListing($"Guest {OS.GetProcessId() % 100}", first);
    }

    public override void _ExitTree()
    {
        Online.Changed -= Rebuild;
        Online.Status -= ShowStatus;
    }

    private void ShowStatus(string text)
    {
        if (IsInsideTree()) MenuKit.Toast(this, text);
    }

    private static string PlayerName => Settings.PlayerName;

    /// <summary>
    /// After a disconnection, or a restart of the game: the unfinished game this device was playing is offered to be got back
    /// into. Declined, it isn't offered again (joining its lobby again still gets the seat back).
    /// </summary>
    private void OfferRejoin()
    {
        if (RejoinOnOpen)
        {
            RejoinOnOpen = false;
            Online.Rejoin(PlayerName);
            return;
        }
        if (!OnlineService.OffersRejoin || Online.IsActive || OS.GetEnvironment("ARCANUM_ONLINE_REJOIN") == "1") return;
        MenuKit.Modal(this, Loc.T("Game in progress"), Loc.T($"You were playing a game at {OnlineService.RejoinPlace} that hasn't finished. Get back into it?"), null,
            (Loc.T("Not now"), OnlineService.DeclineRejoin),
            (Loc.T("Get back in"), () => Online.Rejoin(PlayerName)));
    }

    // ------------------------------------------------------------------ the page

    private PageKind KindNow => Online.Lobby is null ? PageKind.Join : Online.IsHosting ? PageKind.Host : PageKind.Guest;

    /// <summary>Redraws the page; the frame itself is built again only when the page changes (join, host's room, guest's room).</summary>
    private void Rebuild()
    {
        if (!IsInsideTree()) return;
        Presence.ShowScreen(App.OnlineScene); // who has joined the lobby
        var kind = KindNow;
        if (kind != _kind)
        {
            _kind = kind;
            _page?.QueueFree();
            _page = new Control { MouseFilter = MouseFilterEnum.Ignore };
            _page.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(_page);
            _frame = kind switch
            {
                PageKind.Join => PlayFrame.Build(_page, Loc.T("Play"), _backToPlay ? OpenInPlay : ToMenu, LeaveOnline, aside: false),
                PageKind.Host => PlayFrame.Build(_page, Loc.T("Play"), () => AskClose(ToMenu), LeaveOnline, compactAside: true),
                _ => PlayFrame.Build(_page, Loc.T("Room"), LeaveRoom, null, nav: false, compactAside: true),
            };
            if (kind == PageKind.Join)
            {
                // Joining is one of the online choices of Play: its tab and its row in the nav.
                RoundStyle.SetSwitch(_frame.OpponentTabs, (int)PlayFrame.Opponents.Online, RoundStyle.Text);
                _frame.BuildFormatNav("", _ => { }, online: new PlayFrame.OnlineChoices(true, OpenInPlay, () => { }), showFormats: false);
                _frame.NavPanel.Visible = !_frame.Compact;
                if (_found is null) SearchLobbies();
            }
        }
        RoundStyle.Clear(_frame.Center);
        RoundStyle.Clear(_frame.Aside);
        RoundStyle.Clear(_frame.FooterButtons);
        _frame.FooterHint.Visible = true;
        if (kind == PageKind.Join) BuildJoin();
        else BuildRoom(Online.Lobby!);
    }

    private static void ToMenu()
    {
        Online.Leave();
        App.Instance.GoTo(App.MainMenuScene);
    }

    /// <summary>Set when the join page is opened from Play: going back returns there instead of to the menu.</summary>
    public static bool BackToPlay { get; set; }
    private bool _backToPlay;

    private static void OpenInPlay()
    {
        PlaySetup.LastOpponents = PlayFrame.Opponents.Online;
        App.Instance.GoTo(App.PlaySetupScene);
    }

    private void LeaveRoom()
    {
        Online.Leave();
        Rebuild();
    }

    /// <summary>The header switch in the host's room: another choice than online closes the room first.</summary>
    private void LeaveOnline(PlayFrame.Opponents opponents)
    {
        RoundStyle.SetSwitch(_frame.OpponentTabs, (int)PlayFrame.Opponents.Online, RoundStyle.Text);
        if (opponents == PlayFrame.Opponents.Online) return;
        AskClose(() =>
        {
            PlaySetup.LastOpponents = opponents;
            App.Instance.GoTo(App.PlaySetupScene);
        });
    }

    /// <summary>Closing the room sends everyone in it away: asked first when someone else is in it.</summary>
    private void AskClose(Action then)
    {
        void Close()
        {
            Online.Leave();
            if (IsInsideTree()) Rebuild();
            then();
        }
        bool others = Online.Lobby?.State?.Seats.Skip(1).Any(s => s.Kind == LobbySeatKind.Person) == true;
        if (!others)
        {
            Close();
            return;
        }
        MenuKit.Modal(this, Loc.T("Close the room?"), Loc.T("Everyone will be disconnected."), null, (Loc.T("Keep it open"), () => { }), (Loc.T("Close the room"), Close));
    }

    private void CloseToPlay() => AskClose(() =>
    {
        PlaySetup.LastOpponents = PlayFrame.Opponents.Online;
        App.Instance.GoTo(App.PlaySetupScene);
    });

    // ------------------------------------------------------------------ joining

    private IReadOnlyList<LobbyListing>? _found;
    private bool _searching;
    private static string _code = "";
    private LineEdit? _codeField, _addressField;
    private Button? _firstRoom;

    private void BuildJoin()
    {
        var f = _frame;
        _firstRoom = null;
        var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", f.Compact ? 12 : f.Px(16));
        f.Center.AddChild(row);

        // An invite code, an address.
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(f.Compact ? 330 : f.Px(420), 0) };
        left.AddThemeConstantOverride("separation", f.Px(16));
        row.AddChild(left);

        _codeField = new LineEdit { Text = _code, PlaceholderText = "ABC-DEF", Alignment = HorizontalAlignment.Center, MaxLength = 8 };
        RoundStyle.StyleField(_codeField);
        _codeField.AddThemeFontSizeOverride("font_size", f.Compact ? 32 : f.Px(34));
        if (RoundStyle.TitleFont is { } title)
            _codeField.AddThemeFontOverride("font", new FontVariation { BaseFont = title, SpacingGlyph = f.Px(7) });
        _codeField.AddThemeColorOverride("font_color", RoundStyle.TextOnHighlight);
        _codeField.CustomMinimumSize = new Vector2(0, f.Compact ? 56 : f.Px(64));
        _codeField.TextChanged += text => _code = text;
        _codeField.TextSubmitted += _ => JoinByCode();
        _addressField = RoundStyle.Field($"192.168.1.20:{OnlineService.DefaultPort}", f.Compact ? 15 : f.Px(15));
        _addressField.Text = Settings.Current.LastHostAddress;
        _addressField.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _addressField.CustomMinimumSize = new Vector2(0, f.Compact ? 36 : f.Px(42));
        _addressField.TextSubmitted += _ => JoinByAddress();

        if (f.Compact)
        {
            // One panel: the code and the address, each typed with a button of the controller.
            var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
            box.AddThemeConstantOverride("separation", 10);
            box.AddChild(RoundStyle.Title(Loc.T("WITH A CODE"), 22));
            box.AddChild(_codeField);
            box.AddChild(KeyLine("Y", Loc.T("Type the code")));
            box.AddChild(f.Divider());
            box.AddChild(RoundStyle.Title(Loc.T("WITH AN ADDRESS"), 22));
            box.AddChild(_addressField);
            box.AddChild(KeyLine("X", Loc.T("Type the address")));
            var panel = RoundStyle.Framed(box, 14);
            panel.SizeFlagsVertical = SizeFlags.ExpandFill;
            left.AddChild(panel);
        }
        else
        {
            var code = Section(Loc.T("With a code"), Loc.T("The code the person who opened the room gave you."));
            code.Box.AddChild(_codeField);
            var join = RoundStyle.Button(Loc.T("Join"), RoundKind.Primary, f.Px(16));
            join.CustomMinimumSize = new Vector2(0, f.Px(41));
            join.Pressed += JoinByCode;
            code.Box.AddChild(join);
            left.AddChild(code.Panel);

            var address = Section(Loc.T("With an address"), Loc.T("For the local network, or an address you were given."));
            var line = new HBoxContainer();
            line.AddThemeConstantOverride("separation", 8);
            line.AddChild(_addressField);
            var go = f.SeatButton(Loc.T("Join"), JoinByAddress);
            go.CustomMinimumSize = new Vector2(f.Px(90), f.Px(42));
            line.AddChild(go);
            address.Box.AddChild(line);
            left.AddChild(address.Panel);

            left.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        }

        row.AddChild(Rooms());

        if (f.Compact)
        {
            f.SetPadHints(("A", Loc.T("Join the room")), ("+", Loc.T("Refresh")));
            if (_firstRoom is { } first)
                Callable.From(() => { if (IsInstanceValid(first) && first.IsInsideTree() && GetViewport().GuiGetFocusOwner() is null) first.GrabFocus(); }).CallDeferred();
            return;
        }
        f.FooterHint.Text = Loc.T("Enter an invite code or an address, or choose one of the open rooms");
        f.FooterButton(Loc.T("Back"), ToMenu);
    }

    private (PanelContainer Panel, VBoxContainer Box) Section(string title, string text)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", _frame.Px(10));
        box.AddChild(RoundStyle.Title(title.ToUpperInvariant(), _frame.Px(24)));
        var line = RoundStyle.Label(text, _frame.Px(14), RoundStyle.Dim);
        RoundStyle.Wrap(line);
        box.AddChild(line);
        return (RoundStyle.Framed(box, _frame.Px(14)), box);
    }

    private static HBoxContainer KeyLine(string key, string text)
    {
        var line = new HBoxContainer();
        line.AddThemeConstantOverride("separation", 7);
        line.AddChild(RoundStyle.Key(key));
        line.AddChild(RoundStyle.Label(text, 14, RoundStyle.Dim));
        return line;
    }

    private void JoinByCode()
    {
        if (_code.Trim().Length == 0) ShowStatus(Loc.T("Enter the invite code the host gave you."));
        else Online.JoinByCode(PlayerName, _code.Trim());
    }

    private void JoinByAddress()
    {
        var address = _addressField?.Text.Trim() ?? "";
        if (address.Length == 0) ShowStatus(Loc.T("Enter the host's address."));
        else Online.Join(PlayerName, address);
    }

    // The columns of the open rooms: host, game, format, players, where.
    private static readonly float[] Columns = { 1.4f, 1, 1, 0.7f, 0.9f };

    /// <summary>The open rooms the online services list, on the local network and (signed in) on the internet.</summary>
    private Control Rooms()
    {
        var f = _frame;
        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", f.Compact ? 8 : f.Px(10));
        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 12);
        head.AddChild(RoundStyle.Title(Loc.T("OPEN ROOMS"), f.Compact ? 22 : f.Px(24)));
        var where = RoundStyle.Label(Loc.T("Local network and internet"), f.Compact ? 14 : f.Px(14), RoundStyle.Dim);
        where.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(where);
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        if (!f.Compact)
        {
            var refresh = f.SeatButton(_searching ? Loc.T("Searching…") : Loc.T("Refresh"), SearchLobbies);
            refresh.Disabled = _searching;
            head.AddChild(refresh);
        }
        box.AddChild(head);
        box.AddChild(RoomRow(new[] { Loc.T("Host"), Loc.T("Game"), Loc.T("Format"), Loc.T("Players"), Loc.T("Where") }, null, -1));
        if (_found is null || _found.Count == 0)
        {
            var none = RoundStyle.Label(_found is null || _searching ? Loc.T("Looking for rooms…") : Loc.T("No open room was found."), f.Compact ? 15 : f.Px(15), RoundStyle.Dim);
            none.HorizontalAlignment = HorizontalAlignment.Center;
            box.AddChild(none);
        }
        else
            for (int i = 0; i < _found.Count; i++)
            {
                var listing = _found[i];
                bool commander = listing.Commander && !listing.Format.Contains("Commander", StringComparison.OrdinalIgnoreCase);
                string game = listing.Event is { } ev ? Loc.Said(ev).Split(" · ")[0] : Loc.T("Game");
                string format = listing.Event is { } e2 ? string.Join(" · ", Loc.Said(e2).Split(" · ").Skip(1)) : Loc.Content(listing.Format) + (commander ? " (Commander)" : "");
                var cells = new[]
                {
                    listing.HostName, game, format.Length == 0 ? "—" : format, $"{listing.Seats - listing.OpenSeats} / {listing.Seats}",
                    listing.Address is null ? Loc.T("Internet") : Loc.T("Local network"),
                };
                box.AddChild(RoomRow(cells, () => Online.JoinListing(PlayerName, listing), i));
            }
        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        if (!f.Compact)
        {
            var note = RoundStyle.Label(Loc.T($"Rooms on the internet show with the account signed in; without it, only those of the local network. {Online.InternetStatus}"), f.Px(13), RoundStyle.Dim);
            RoundStyle.Wrap(note);
            box.AddChild(note);
        }
        var panel = RoundStyle.Framed(box, f.Compact ? 14 : f.Px(14));
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;
        return panel;
    }

    /// <summary>A line of the open rooms (the column names when <paramref name="join"/> is null), every other one shaded.</summary>
    private Control RoomRow(string[] cells, Action? join, int index)
    {
        var f = _frame;
        bool heading = join is null;
        var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", f.Px(14));
        for (int c = 0; c < cells.Length; c++)
        {
            var label = RoundStyle.Label(cells[c], heading ? (f.Compact ? 13 : f.Px(13)) : (f.Compact ? 15 : f.Px(15)),
                heading || c == 4 && !f.Compact ? RoundStyle.Dim : RoundStyle.Text);
            if (c == 0 && !heading && RoundStyle.BoldFont is { } bold) label.AddThemeFontOverride("font", bold);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            label.SizeFlagsStretchRatio = Columns[c];
            label.ClipText = true;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.MouseFilter = MouseFilterEnum.Ignore;
            line.AddChild(label);
        }
        if (!f.Compact)
        {
            if (heading) line.AddChild(new Control { CustomMinimumSize = new Vector2(f.Px(84), 0) });
            else
            {
                var go = f.SeatButton(Loc.T("Join"), join!);
                go.CustomMinimumSize = new Vector2(f.Px(84), f.Px(34));
                line.AddChild(go);
            }
        }
        var frame = new RoundFrame { Fill = index >= 0 && index % 2 == 0 ? new Color(33 / 255f, 20 / 255f, 58 / 255f, 0.55f) : Colors.Transparent,
            Line = Colors.Transparent, LineWidth = 0, Radius = 9, Padding = new Vector2(12, heading ? 0 : 8) };
        if (f.Compact && !heading)
        {
            // The whole line takes the controller: A joins.
            var button = new Button { FocusMode = FocusModeEnum.All, CustomMinimumSize = new Vector2(0, 40) };
            foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" }) button.AddThemeStyleboxOverride(state, frame);
            button.AddThemeStyleboxOverride("focus", new RoundFrame { Fill = Colors.Transparent, Line = RoundStyle.LineBright, LineWidth = 2, Radius = 9, Padding = Vector2.Zero });
            button.Pressed += join;
            if (index == 0) _firstRoom = button;
            line.SetAnchorsPreset(LayoutPreset.FullRect);
            line.OffsetLeft = 12;
            line.OffsetRight = -12;
            button.AddChild(line);
            return button;
        }
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", frame);
        panel.AddChild(line);
        return panel;
    }

    private async void SearchLobbies()
    {
        if (_searching) return;
        _searching = true;
        if (IsInsideTree() && _kind == PageKind.Join) Rebuild();
        string? problem = null;
        try { _found = await Online.SearchLobbiesAsync(); }
        catch (Exception e)
        {
            _found = Array.Empty<LobbyListing>();
            problem = e.Message;
        }
        _searching = false;
        if (!IsInstanceValid(this) || !IsInsideTree()) return; // the screen was closed while it looked
        if (problem is not null) ShowStatus(Loc.T($"Couldn't look for rooms: {Loc.Said(problem)}"));
        if (_kind == PageKind.Join) Rebuild();
    }

    // ------------------------------------------------------------------ the room

    /// <summary>The decks offered in a lobby: those legal in its format (by name), all of them when the format isn't known here.</summary>
    private List<DeckInfo> LobbyDecks(string formatName)
    {
        if (_lobbyDecksFor == formatName) return _lobbyDecks;
        _lobbyDecksFor = formatName;
        _lobbyDecks.Clear();
        var format = LobbyFormat(formatName);
        _lobbyDecks.AddRange(format is null || App.Instance.Play is not { } play ? _decks
            : _decks.Where(d => play.IsLegal(App.Instance.Decks.Peek(d), format)));
        return _lobbyDecks;
    }

    private readonly List<DeckInfo> _lobbyDecks = new();
    private string? _lobbyDecksFor;

    private static FormatRules? LobbyFormat(string formatName) =>
        App.Instance.Online.LobbyModeFormat ?? App.Instance.Formats.FirstOrDefault(f => f.Name == formatName && !f.Limited);

    /// <summary>The deck last chosen for online games, by name.</summary>
    private static string? _lastDeckName;

    /// <summary>The lobby the default deck was sent to (once each).</summary>
    private LobbyClient? _sentDefaultTo;

    private DeckInfo? LocalDeck(string? name) => name is null ? null : _decks.FirstOrDefault(d => d.Name == name);

    private void BuildRoom(LobbyClient lobby)
    {
        var f = _frame;
        var state = lobby.State;
        var hosted = Online.HostedLobby;
        bool host = _kind == PageKind.Host;
        if (host) RoundStyle.SetSwitch(f.OpponentTabs, (int)PlayFrame.Opponents.Online, RoundStyle.Text);
        if (state is null)
        {
            f.Center.AddChild(f.TitleBlock(Loc.T("Joining…"), Loc.T("Waiting for the host's room to answer.")));
            f.FooterHint.Text = "";
            if (f.Compact) f.SetPadHints();
            else f.FooterButton(Loc.T("Leave"), LeaveRoom);
            return;
        }
        bool isEvent = state.Event is not null;
        var format = isEvent ? null : LobbyFormat(state.Format);
        if (host)
        {
            string chosen = isEvent ? (state.Event!.StartsWith("Draft") ? "draft" : "sealed") : format?.Id ?? "";
            f.BuildFormatNav(chosen, _ => { }, enabled: false, online: new PlayFrame.OnlineChoices(false, () => { }, () => AskClose(() => { })));
            f.NavPanel.Visible = !f.Compact;
        }
        int taken = state.Seats.Count(s => s.Kind != LobbySeatKind.Open);
        int open = state.Seats.Count - taken;

        // The title: what is played, and (fixed once the room is open) how many play.
        string name = state.Event is { } eventName ? Loc.Said(eventName) : Loc.Content(format?.Name ?? state.Format);
        if (f.Compact)
            f.Center.AddChild(f.TitleBlock(host ? Loc.T($"Room open · {name}") : Loc.T($"Room · {name}"),
                Loc.T($"{taken} of {state.Seats.Count} players") + " · " + (host ? Loc.T("free seats wait for someone or for the computer") : Loc.T("waiting for the host to start"))));
        else
        {
            string description = isEvent ? (state.Event!.StartsWith("Draft") ? PlayFrame.DraftText : PlayFrame.SealedText) : Loc.Content(format?.Description ?? "");
            Control? count = null;
            if (host)
            {
                var counts = isEvent ? Enumerable.Range(2, 7).ToList() : Enumerable.Range(2, 3).ToList();
                var (box, options) = f.LabelledSwitch(isEvent ? Loc.T("Table") : Loc.T("Players"), counts.Select(n => n.ToString()).ToList(),
                    Math.Max(0, counts.IndexOf(state.Seats.Count)), _ => { }, isEvent ? 360 : 180);
                // Fixed once the room is open, but drawn as the setup screen drew it.
                foreach (var option in options)
                {
                    option.Disabled = option != options[Math.Max(0, counts.IndexOf(state.Seats.Count))];
                    option.AddThemeColorOverride("font_disabled_color", RoundStyle.Text);
                    option.AddThemeStyleboxOverride("disabled", option.GetThemeStylebox("normal"));
                }
                count = box;
            }
            f.Center.AddChild(f.TitleBlock(name, description, count));
        }

        var seats = new List<PlayFrame.SeatView>();
        for (int i = 0; i < state.Seats.Count; i++) seats.Add(RoomSeat(i, state.Seats[i], lobby.Seat == i, state, hosted, format));
        f.Center.AddChild(f.Seats(seats));

        if (!isEvent) SendDefaultDeck(lobby, state);
        BuildRoomAside(state, host, taken, format);

        // The footer: what the room waits for, and its buttons (the controller's on a handheld screen).
        string? problem = hosted?.StartProblem;
        if (f.Compact)
        {
            if (host) f.SetPadHints(("A", Loc.T("Change deck")), ("X", Loc.T("Put the computer")), ("Y", Loc.T("Free the seat")), ("+", Loc.T("Start game")), ("−", Loc.T("Close room")));
            else f.SetPadHints(("A", Loc.T("Change deck")));
            f.FocusSeat(f.FocusedSeat);
            return;
        }
        if (host && hosted is not null)
        {
            f.FooterHint.Text = problem is not null && open == 0 ? problem
                : open > 0 ? Loc.N(open, $"{open} free seat", $"{open} free seats") + " · " + Loc.T("The game can start when they are taken or filled with the computer")
                : Loc.T("Every seat is taken: the game can start");
            f.FooterButton(Loc.T("Close room"), CloseToPlay);
            if (open > 0)
            {
                var fill = f.FooterButton(Loc.T("Fill with the computer"), Online.FillWithComputer);
                fill.TooltipText = Loc.T("The computer plays the empty seats");
            }
            // Always offered: while the room can't start, it says why instead.
            var start = f.FooterButton(isEvent ? Loc.T("Start event") : Loc.T("Start game"), () =>
            {
                if (Online.HostedLobby?.StartProblem is { } why) ShowStatus(why);
                else Online.StartGame();
            }, primary: true);
            start.TooltipText = problem ?? "";
        }
        else
        {
            f.FooterHint.Text = Loc.T("Waiting for the host to start…");
            f.FooterButton(Loc.T("Leave"), LeaveRoom);
        }
    }

    /// <summary>Until a deck is sent, the last one used goes (once, after this redraw, while the lobby still waits).</summary>
    private void SendDefaultDeck(LobbyClient lobby, LobbyState state)
    {
        int seat = lobby.Seat;
        if (seat < 0 || seat >= state.Seats.Count || state.Seats[seat].Deck is not null || _sentDefaultTo == lobby || lobby.Started) return;
        var decks = LobbyDecks(state.Format);
        if (decks.Count == 0) return;
        _sentDefaultTo = lobby;
        var deck = decks.FirstOrDefault(d => d.Name == _lastDeckName) ?? decks[0];
        Callable.From(() =>
        {
            if (Online.Lobby == lobby && !lobby.Started && Online.Session is null) Online.SubmitDeck(deck);
        }).CallDeferred();
    }

    private PlayFrame.SeatView RoomSeat(int index, LobbySeat seat, bool isMe, LobbyState state, LobbyHost? hosted, FormatRules? format)
    {
        var f = _frame;
        bool isEvent = state.Event is not null;
        bool canHost = hosted is not null && index > 0;
        if (seat.Kind == LobbySeatKind.Open)
            return new PlayFrame.SeatView
            {
                Who = Loc.T("Free seat"), Number = index + 1, Free = true, FreeText = Loc.T("Waiting for someone to join…"),
                Buttons = canHost && !f.Compact ? new() { f.SeatButton(Loc.T("Put the computer here"), () => PutComputer(index), Loc.T("The computer plays this seat")) } : new(),
                Pressed = canHost ? () => PutComputer(index) : null,
            };

        string who = isMe ? (index == 0 && Online.IsHosting ? Loc.T("You · host") : Loc.T("You")) : index == 0 ? Loc.T($"{seat.Name} · host") : seat.Name;
        bool computer = seat.Kind == LobbySeatKind.Computer;
        bool ready = isEvent || seat.Deck is not null && seat.Problem is null;
        string state2 = computer ? "computer" : !seat.Connected ? "disconnected" : ready ? "ready" : "connected";
        var deck = isEvent ? null : LocalDeck(seat.Deck);
        string line;
        bool problem = false;
        if (isEvent) line = computer ? Loc.T("Drafts and builds its own deck") : Loc.T("Plays the deck built from the event's boosters");
        else if (seat.Problem is { } p)
        {
            line = $"{seat.Deck ?? Loc.T("No deck")}: {Loc.Said(p)}";
            problem = true;
        }
        else if (deck is not null && format is not null) (line, problem) = PlayFrame.DeckLine(deck, format);
        else line = seat.Deck is null ? Loc.T("No deck chosen yet") : "legal";

        Action? change = null;
        if (isMe && !isEvent) change = PickMyDeck;
        else if (canHost && computer && !isEvent) change = () => PickComputerDeck(index);
        var buttons = new List<Button>();
        if (!f.Compact)
        {
            if (change is not null) buttons.Add(f.SeatButton(Loc.T("Change deck"), change));
            if (canHost && seat.Kind == LobbySeatKind.Person && !seat.Connected)
                buttons.Add(f.SeatButton(Loc.T("Computer"), () => PutComputer(index), Loc.T("The computer plays this seat")));
            if (canHost) buttons.Add(f.SeatButton(Loc.T("Free seat"), () => hosted!.Open(index), Loc.T("Remove whoever sits here")));
        }
        return new PlayFrame.SeatView
        {
            Who = who, Number = index + 1, State = state2, StateGood = seat.Connected || computer,
            Deck = deck, DeckName = isEvent ? Loc.T("Deck from the event") : seat.Deck, Line = line, LineIsProblem = problem,
            Buttons = buttons, DeckPressed = change, Pressed = change,
        };
    }

    private string ComputerName(int index, LobbyHost hosted) => index == 1 && hosted.Settings.Seats == 2 ? Loc.T("Computer") : Loc.T($"Computer {index}");

    /// <summary>The computer takes a seat: in an event it opens its own cards; in a game it plays one of the legal decks.</summary>
    private void PutComputer(int index)
    {
        if (Online.HostedLobby is not { } hosted || index <= 0 || index >= hosted.State.Seats.Count) return;
        if (hosted.Settings.Event is not null)
        {
            hosted.SetComputer(index, ComputerName(index, hosted), "", "");
            return;
        }
        var decks = LobbyDecks(hosted.State.Format);
        if (decks.Count == 0)
        {
            ShowStatus(Loc.T($"No deck is legal in {hosted.State.Format} for the computer."));
            return;
        }
        var info = decks[index % decks.Count];
        hosted.SetComputer(index, ComputerName(index, hosted), info.Name, App.Instance.Decks.Load(info).Deck.Export());
    }

    private void PickMyDeck()
    {
        if (Online.Lobby?.State is not { } state || Online.Lobby.Seat is var seat && seat < 0) return;
        OpenPicker(state, Loc.T($"Seat {seat + 1} · You"), LocalDeck(state.Seats.ElementAtOrDefault(seat)?.Deck), deck =>
        {
            _lastDeckName = deck.Name;
            Online.SubmitDeck(deck);
        });
    }

    private void PickComputerDeck(int index)
    {
        if (Online.HostedLobby is not { } hosted || index >= hosted.State.Seats.Count) return;
        var seat = hosted.State.Seats[index];
        OpenPicker(hosted.State, Loc.T($"Seat {index + 1} · {seat.Name}"), LocalDeck(seat.Deck),
            deck => hosted.SetComputer(index, seat.Kind == LobbySeatKind.Computer ? seat.Name : ComputerName(index, hosted), deck.Name,
                App.Instance.Decks.Load(deck).Deck.Export()));
    }

    /// <summary>The deck picker, offering the decks legal in the room's format.</summary>
    private void OpenPicker(LobbyState state, string subtitle, DeckInfo? current, Action<DeckInfo> use)
    {
        var legal = LobbyDecks(state.Format).Select(d => d.Path).ToHashSet();
        if (legal.Count == 0)
        {
            ShowStatus(Loc.T($"No deck of yours is legal in {state.Format}: build one under Decks."));
            return;
        }
        DeckPicker.Open(this, new DeckPickerActions
        {
            Title = Loc.T("Choose a deck"),
            Subtitle = subtitle,
            Only = d => legal.Contains(d.Path),
            OnlyLabel = Loc.T($"Only legal in {state.Format}"),
            CurrentPath = current?.Path,
            Use = use,
        });
    }

    /// <summary>The right panel: the invite code and addresses (the host's), then the rules.</summary>
    private void BuildRoomAside(LobbyState state, bool host, int taken, FormatRules? format)
    {
        var f = _frame;
        int small = f.Compact ? 13 : f.Px(13), text = f.Compact ? 14 : f.Px(14);
        string? code = host && Online.PublishedLobby is { } published ? InviteCode.Display(published.InviteCode) : null;
        if (f.Compact)
        {
            if (host)
            {
                f.Aside.AddChild(f.Heading(Loc.T("Invite code")));
                f.Aside.AddChild(CodeWell(code));
                f.Aside.AddChild(Wrapped(Loc.T("Listed among the open rooms of the local network and of the internet."), text));
                foreach (var address in Online.ShareAddresses) f.Aside.AddChild(Wrapped(Loc.T($"Local network: {address.Split(' ')[0]}"), small));
            }
            else
            {
                f.Aside.AddChild(f.Heading(Loc.T("Rules")));
                f.Aside.AddChild(f.Facts(RoomFacts(state, taken, format)));
            }
            return;
        }
        if (host)
        {
            f.Aside.AddChild(f.Heading(Loc.T("Room open")));
            f.Aside.AddChild(Wrapped(Loc.T("Give them the code. The room is also listed among the open rooms of the local network and of the internet."), text));
            f.Aside.AddChild(Wrapped(Loc.T("Invite code"), small));
            var line = new HBoxContainer();
            line.AddThemeConstantOverride("separation", 8);
            var well = CodeWell(code);
            well.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            line.AddChild(well);
            var copy = f.SeatButton(Loc.T("Copy"), () =>
            {
                DisplayServer.ClipboardSet(code ?? "");
                ShowStatus(Loc.T("Invite code copied."));
            });
            copy.Disabled = code is null;
            line.AddChild(copy);
            f.Aside.AddChild(line);
            if (Online.ShareAddresses.Count > 0)
            {
                f.Aside.AddChild(Wrapped(Loc.T("On the local network"), small));
                foreach (var address in Online.ShareAddresses)
                {
                    string plain = address.Split(' ')[0];
                    var link = RoundStyle.Button(plain, RoundKind.Flat, f.Px(15));
                    PlayFrame.Pad(link, 0, 0);
                    link.Alignment = HorizontalAlignment.Left;
                    link.TooltipText = Loc.T("Copy the address");
                    link.AddThemeColorOverride("font_color", RoundStyle.Text);
                    link.Pressed += () =>
                    {
                        DisplayServer.ClipboardSet(plain);
                        ShowStatus(Loc.T("Address copied."));
                    };
                    f.Aside.AddChild(link);
                }
            }
            f.Aside.AddChild(f.Divider());
        }
        f.Aside.AddChild(f.Heading(Loc.T("Rules")));
        f.Aside.AddChild(f.Facts(RoomFacts(state, taken, format)));
        f.Aside.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        f.Aside.AddChild(f.Divider());
        f.Aside.AddChild(Wrapped(host
            ? Loc.T("The kind of game and the players are chosen before the room opens; the port is in Play's options.")
            : Loc.T("The host starts the game; until then you can change your deck."), small));
    }

    private List<(string, string)> RoomFacts(LobbyState state, int taken, FormatRules? format)
    {
        if (state.Event is { } ev) return new() { (Loc.T("Event"), Loc.Said(ev)), (Loc.T("Players"), Loc.T($"{taken} of {state.Seats.Count}")) };
        var facts = new List<(string, string)> { (Loc.T("Format"), Loc.Content(format?.Name ?? state.Format)), (Loc.T("Players"), Loc.T($"{taken} of {state.Seats.Count}")) };
        if (format is not null) facts.AddRange(PlayFrame.RulesOf(format).Take(1));
        return facts;
    }

    private Label Wrapped(string text, int size)
    {
        var label = RoundStyle.Label(text, size, RoundStyle.Dim);
        RoundStyle.Wrap(label);
        return label;
    }

    /// <summary>The invite code in large spaced capitals on a dark well.</summary>
    private PanelContainer CodeWell(string? code)
    {
        var f = _frame;
        var label = RoundStyle.Title(code ?? "…", f.Compact ? 30 : f.Px(30), code is null ? RoundStyle.Dim : RoundStyle.TextOnHighlight);
        if (RoundStyle.TitleFont is { } font) label.AddThemeFontOverride("font", new FontVariation { BaseFont = font, SpacingGlyph = f.Px(6) });
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TooltipText = code is null ? Loc.T("The code comes once the room is listed") : "";
        label.MouseFilter = MouseFilterEnum.Pass;
        var well = new PanelContainer();
        well.AddThemeStyleboxOverride("panel", RoundStyle.Well());
        well.AddChild(label);
        return well;
    }

    // ------------------------------------------------------------------ the controller

    /// <summary>
    /// Handheld controls. Joining: Y types the code, X the address, + looks for rooms again. In the host's room: ZL/ZR leave
    /// online play for another choice (closing the room), X puts the computer on the chosen seat, Y frees it, + starts and −
    /// closes the room.
    /// </summary>
    public override void _UnhandledInput(InputEvent @event)
    {
        if (PadFocus.IsStray(@event) || !IsVisibleInTree() || PadFocus.IsCovered(this) || _page is null) return;
        if (_kind == PageKind.Host && @event is InputEventJoypadMotion { Axis: JoyAxis.TriggerLeft or JoyAxis.TriggerRight } trigger)
        {
            ref float last = ref trigger.Axis == JoyAxis.TriggerLeft ? ref _leftTrigger : ref _rightTrigger;
            bool pressed = trigger.AxisValue > 0.6f && last <= 0.6f;
            last = trigger.AxisValue;
            if (!pressed) return;
            LeaveOnline(trigger.Axis == JoyAxis.TriggerLeft ? PlayFrame.Opponents.Hotseat : PlayFrame.Opponents.Computer);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (@event is not InputEventJoypadButton { Pressed: true } pad) return;
        switch (_kind, pad.ButtonIndex)
        {
            case (PageKind.Join, JoyButton.Y):
                _codeField?.GrabFocus();
                break;
            case (PageKind.Join, JoyButton.X):
                _addressField?.GrabFocus();
                break;
            case (PageKind.Join, JoyButton.Start):
                SearchLobbies();
                break;
            case (PageKind.Host, JoyButton.X):
                if (Online.Lobby?.State?.Seats.ElementAtOrDefault(_frame.FocusedSeat) is { } seat
                    && (seat.Kind == LobbySeatKind.Open || seat.Kind == LobbySeatKind.Person && !seat.Connected)) PutComputer(_frame.FocusedSeat);
                break;
            case (PageKind.Host, JoyButton.Y):
                if (_frame.FocusedSeat > 0 && Online.HostedLobby is { } hosted) hosted.Open(_frame.FocusedSeat);
                break;
            case (PageKind.Host, JoyButton.Start):
                if (Online.HostedLobby?.StartProblem is { } problem) ShowStatus(problem);
                else Online.StartGame();
                break;
            case (PageKind.Host, JoyButton.Back):
                CloseToPlay();
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }
}
