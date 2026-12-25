// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Limited;
using Arcanum.Data.Play;
using Arcanum.UI.Board;
using Arcanum.UI.Decks;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// Setting up a game, in the frame the play screens share (<see cref="PlayFrame"/>): who it is against (the computer,
/// hotseat on this device, or online), the kind of game down the left (the content's formats, the game modes, draft and
/// sealed), the seats in the middle with their decks (each chosen in the <see cref="DeckPicker"/> among those legal in the
/// format) and the format's rules on the right. Online, the same setup opens a room that others join (the room itself is
/// the <see cref="OnlineScreen"/>). Draft and sealed choose the boosters, the table and the matches; an unfinished event is
/// offered to be continued or abandoned.
/// </summary>
public partial class PlaySetup : Control
{
    private PlayFrame _frame = null!;
    private PlayFrame.Opponents _opponents = LastOpponents;

    /// <summary>Who the last game was against; the screen opens on it (the room sets it when it is closed for another choice).</summary>
    public static PlayFrame.Opponents LastOpponents { get; set; } = PlayFrame.Opponents.Computer;
    private string _modeId = FormatRules.Casual.Id;
    private FormatRules _format = FormatRules.Casual;
    private int _players = 2;
    private readonly List<DeckInfo> _allDecks = new();
    private readonly Dictionary<string, List<DeckInfo>> _legal = new();
    private readonly List<DeckInfo?> _seatDecks = new();
    private readonly List<string> _names = new();
    private bool _sandbox;
    private string _port = OnlineService.DefaultPort.ToString();
    private static int _sourceIndex, _tableIndex = 6, _bestOfIndex;
    private bool _signedIn;
    private float _leftTrigger, _rightTrigger;
    private Button? _tableOption;
    private bool _focusTable;

    /// <summary>A deck to play: the next time this screen opens, the first seat has it, in a format it is legal in.</summary>
    public static DeckInfo? WithDeck { get; set; }

    /// <summary>Set to open the screen on the online setup (closing a room comes back to it).</summary>
    public static bool OpenOnline { get; set; }

    private static OnlineService Online => App.Instance.Online;
    private static LimitedService Service => App.Instance.Limited;
    private bool Limited => _modeId is "draft" or "sealed";

    public override async void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MenuKit.AddBackdrop(this);
        if (OpenOnline) _opponents = PlayFrame.Opponents.Online;
        if (_opponents == PlayFrame.Opponents.Hotseat && !App.Game.Hotseat) _opponents = PlayFrame.Opponents.Computer;
        OpenOnline = false;
        _frame = PlayFrame.Build(this, Loc.T("Play"), () => App.Instance.GoTo(App.MainMenuScene), ChooseOpponents);

        var loading = RoundStyle.Label(App.Instance.ContentStatus, 16, RoundStyle.Dim);
        _frame.Center.AddChild(loading);
        await App.Instance.ContentReady;
        if (!IsInstanceValid(this)) return;
        loading.QueueFree();
        _allDecks.AddRange(App.Instance.Decks.List(App.Instance.Module));
        if (App.Instance.Cards is not null) Service.Load(); // an event left unfinished
        for (int i = 0; i < 4; i++) _names.Add(Settings.Current.PlayerNames.ElementAtOrDefault(i) ?? $"Player {i + 1}");

        string mode = Settings.PlayMode;
        DeckInfo? preset = WithDeck is { } chosen ? _allDecks.FirstOrDefault(d => d.Path == chosen.Path) : null;
        WithDeck = null;
        if (preset is not null)
        {
            // Come to play a deck (from the deck picker): its own format when it is legal there, else the first it is.
            var formats = App.Instance.Formats.Where(f => !f.Limited).ToList();
            mode = (formats.FirstOrDefault(f => f.Id == preset.FormatId && LegalDecks(f).Contains(preset))
                    ?? formats.FirstOrDefault(f => LegalDecks(f).Contains(preset)))?.Id ?? mode;
        }
        ChooseMode(mode, preset);
        if (_opponents == PlayFrame.Opponents.Online) EnterOnline();
    }

    // ---------------------------------------------------------------- choices

    private void ChooseOpponents(PlayFrame.Opponents opponents)
    {
        _opponents = LastOpponents = opponents;
        if (opponents == PlayFrame.Opponents.Online) EnterOnline();
        Rebuild();
    }

    /// <summary>Online needs the online services (signed in, and the offer to sign in for the internet).</summary>
    private void EnterOnline()
    {
        if (_signedIn) return;
        _signedIn = true;
        Online.SignIn(Settings.PlayerName);
        OnlinePrompts.OfferAccount(this, Rebuild, text => MenuKit.Toast(this, text));
    }

    /// <summary>A format offers its legal decks and sets the game's rules; draft and sealed show how to set up their event.</summary>
    private void ChooseMode(string id, DeckInfo? firstSeat = null)
    {
        if (id is "draft" or "sealed" && App.Instance.Play?.Limited is null) id = FormatRules.Casual.Id;
        if (Settings.PlayMode != id)
        {
            Settings.PlayMode = id;
            Settings.Save();
        }
        _modeId = id;
        if (!Limited)
        {
            _format = App.Instance.Formats.FirstOrDefault(f => f.Id == id && !f.Limited) ?? App.Instance.Formats.FirstOrDefault(f => !f.Limited) ?? FormatRules.Casual;
            _modeId = _format.Id;
            _players = Math.Clamp(_players, MinPlayers, MaxPlayers);
            // Each seat keeps its deck when it is legal in the new format; else the seats share the legal ones out.
            var legal = LegalDecks(_format);
            for (int i = 0; i < 4; i++)
            {
                var kept = i == 0 && firstSeat is not null ? firstSeat : _seatDecks.ElementAtOrDefault(i);
                var deck = kept is not null && legal.Contains(kept) ? kept : legal.Count == 0 ? null : legal[i % legal.Count];
                if (i < _seatDecks.Count) _seatDecks[i] = deck;
                else _seatDecks.Add(deck);
            }
        }
        Rebuild();
    }

    private int MinPlayers => _format.FewestPlayers;
    private int MaxPlayers => _format.MostPlayers;

    /// <summary>The saved and starter decks with no problem in <paramref name="format"/> (all of them without card data to check).</summary>
    private List<DeckInfo> LegalDecks(FormatRules format)
    {
        if (App.Instance.Play is not { } play) return _allDecks;
        if (!_legal.TryGetValue(format.Id, out var legal))
            _legal[format.Id] = legal = _allDecks
                .Where(d => play.IsLegal(App.Instance.Decks.Peek(d), format))
                .ToList();
        return legal;
    }

    private bool IsComputer(int seat) => _opponents == PlayFrame.Opponents.Computer && seat > 0;

    private string Who(int seat) => _opponents switch
    {
        PlayFrame.Opponents.Hotseat => Loc.T($"Player {seat + 1}"),
        _ when seat == 0 => Loc.T("You"),
        PlayFrame.Opponents.Computer => _players > 2 ? Loc.T($"Computer {seat}") : Loc.T("Computer"),
        _ => Loc.T("Free seat"),
    };

    // ---------------------------------------------------------------- building

    private void Rebuild()
    {
        if (!IsInsideTree()) return;
        int boostersAt = _boosterScroll is { } shown && IsInstanceValid(shown) ? shown.ScrollVertical : 0;
        _boosterScroll = null;
        RoundStyle.SetSwitch(_frame.OpponentTabs, (int)_opponents, RoundStyle.Text);
        var online = _opponents == PlayFrame.Opponents.Online
            ? new PlayFrame.OnlineChoices(false, () => { }, () => { OnlineScreen.BackToPlay = true; App.Instance.GoTo(App.OnlineScene); })
            : null;
        _frame.BuildFormatNav(_modeId, id => ChooseMode(id), online: online);
        RoundStyle.Clear(_frame.Center);
        RoundStyle.Clear(_frame.Aside);
        RoundStyle.Clear(_frame.FooterButtons);
        _frame.FooterHint.Visible = true;
        if (Limited) BuildLimited();
        else BuildConstructed();
        if (_boosterScroll is { } boosters) MenuKit.KeepScroll(boosters, boostersAt); // choosing a booster doesn't take the list back to its top
    }

    /// <summary>The list of boosters on screen, while a draft or a sealed event is set up.</summary>
    private ScrollContainer? _boosterScroll;

    private void BuildConstructed()
    {
        var f = _frame;
        bool online = _opponents == PlayFrame.Opponents.Online;
        var counts = Enumerable.Range(2, 3).ToList();
        var (players, options) = f.LabelledSwitch(Loc.T("Players"), counts.Select(n => n.ToString()).ToList(), _players - 2, i =>
        {
            _players = i + 2;
            Rebuild();
        }, 180);
        for (int i = 0; i < options.Count; i++) options[i].Disabled = i + 2 < MinPlayers || i + 2 > MaxPlayers;
        string description = f.Compact ? PlayFrame.RulesLine(_format) : Loc.Content(_format.Description);
        f.Center.AddChild(f.TitleBlock(Loc.Content(_format.Name), description, players));

        var legal = LegalDecks(_format);
        if (legal.Count == 0 && App.Instance.Play is not null)
        {
            var none = RoundStyle.Label(Loc.T($"No deck is legal in {Loc.Content(_format.Name)} yet: build one under Decks, or choose another kind of game."), f.Px(16), RoundStyle.Text);
            RoundStyle.Wrap(none);
            f.Center.AddChild(none);
        }
        else
        {
            var seats = new List<PlayFrame.SeatView>();
            for (int i = 0; i < _players; i++) seats.Add(SeatView(i, online));
            f.Center.AddChild(f.Seats(seats));
        }

        // The rules and options (on a handheld screen the options open with X).
        if (!f.Compact)
        {
            f.Aside.AddChild(f.Heading(online ? Loc.T("Room") : Loc.T("Game rules")));
            if (online) BuildRoomPanel();
            else
            {
                f.Aside.AddChild(f.Facts(PlayFrame.RulesOf(_format)));
                if (App.PlaysClassic)
                {
                    f.Aside.AddChild(f.Divider());
                    f.Aside.AddChild(f.Heading(Loc.T("Options")));
                    f.Aside.AddChild(SandboxSwitch());
                }
            }
            f.Aside.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
            f.Aside.AddChild(f.Divider());
            var note = RoundStyle.Label(Loc.T($"Only decks legal in {Loc.Content(_format.Name)} are offered. The last kind of game chosen is remembered."), f.Px(13), RoundStyle.Dim);
            RoundStyle.Wrap(note);
            f.Aside.AddChild(note);
        }

        bool startable = legal.Count > 0 || App.Instance.Play is null;
        if (f.Compact)
        {
            if (online) f.SetPadHints(("A", Loc.T("Change deck")), ("X", Loc.T("Room")), ("+", Loc.T("Open room")));
            else f.SetPadHints(("A", Loc.T("Change deck")), ("X", Loc.T("Options")), ("Y", Loc.T("Name")), ("+", Loc.T("Start game")));
            f.FocusSeat(f.FocusedSeat);
            return;
        }
        f.FooterHint.Text = online
            ? Loc.T("Others join with the room's invite code, or from the open rooms on the local network and the internet")
            : _opponents == PlayFrame.Opponents.Computer
                ? Loc.T("Click a deck's art to change it · The computer plays the deck of its seat")
                : Loc.T("Click a deck's art to change it · Everyone plays on this device, taking turns");
        f.FooterButton(Loc.T("Back"), () => App.Instance.GoTo(App.MainMenuScene));
        var start = f.FooterButton(online ? Loc.T("Open room") : Loc.T("Start game"), Start, primary: true);
        start.Disabled = !startable;
    }

    private PlayFrame.SeatView SeatView(int seat, bool online)
    {
        var f = _frame;
        if (online && seat > 0)
            return new PlayFrame.SeatView { Who = Loc.T("Free seat"), Number = seat + 1, Free = true, FreeText = Loc.T("Others join once the room is open") };
        var deck = _seatDecks.ElementAtOrDefault(seat);
        var (line, problem) = deck is null ? (Loc.T("No deck"), true) : PlayFrame.DeckLine(deck, _format);
        bool bot = IsComputer(seat);
        var name = new LineEdit { Text = bot ? Who(seat) : _names[seat], Editable = !bot, PlaceholderText = Loc.T("Name"), FocusMode = bot ? FocusModeEnum.None : FocusModeEnum.All };
        int index = seat;
        name.TextChanged += text => _names[index] = text;
        return new PlayFrame.SeatView
        {
            Who = Who(seat), Number = seat + 1, Deck = deck, Line = line, LineIsProblem = problem, Name = f.Compact ? null : name,
            Buttons = f.Compact ? new() : new() { f.SeatButton(Loc.T("Change deck"), () => PickDeck(index)) },
            DeckPressed = () => PickDeck(index),
        };
    }

    /// <summary>The deck picker, offering the decks legal in the format, for one seat.</summary>
    private void PickDeck(int seat)
    {
        var legal = LegalDecks(_format).Select(d => d.Path).ToHashSet();
        DeckPicker.Open(this, new DeckPickerActions
        {
            Title = Loc.T("Choose a deck"),
            Subtitle = Loc.T($"Seat {seat + 1} · {Who(seat)}"),
            Only = d => legal.Contains(d.Path),
            OnlyLabel = Loc.T($"Only legal in {Loc.Content(_format.Name)}"),
            CurrentPath = _seatDecks.ElementAtOrDefault(seat)?.Path,
            Use = deck =>
            {
                _seatDecks[seat] = deck;
                Rebuild();
            },
        });
    }

    private Control SandboxSwitch()
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 2);
        var toggle = new RoundSwitch(Loc.T("Sandbox board"), _sandbox, _frame.Px(16)) { Disabled = App.Instance.Cards is null };
        toggle.Toggled += on => _sandbox = on;
        box.AddChild(toggle);
        var text = RoundStyle.Label(Loc.T("Start from the sandbox board (test mode)."), _frame.Compact ? 14 : _frame.Px(13), RoundStyle.Dim);
        RoundStyle.Wrap(text);
        box.AddChild(text);
        return box;
    }

    /// <summary>Online: how the room works, the port (advanced) and what can be hosted again.</summary>
    private void BuildRoomPanel()
    {
        var f = _frame;
        var text = RoundStyle.Label(Loc.T("Opening the room gives it an invite code; it is also listed among the open rooms of the local network and of the internet."), f.Compact ? 14 : f.Px(14), RoundStyle.Dim);
        RoundStyle.Wrap(text);
        f.Aside.AddChild(text);
        if (!Limited) f.Aside.AddChild(f.Facts(PlayFrame.RulesOf(_format)));
        f.Aside.AddChild(f.Divider());
        f.Aside.AddChild(f.Heading(Loc.T("Advanced")));
        var port = RoundStyle.Field(Loc.T("Port"), f.Compact ? 15 : f.Px(15));
        port.Text = _port;
        port.TextChanged += t => _port = t;
        f.Aside.AddChild(MenuKit.Row(Loc.T("Port"), port, f.Px(60)));
        if (OnlineService.HasSavedEvent)
            f.Aside.AddChild(AsideButton(Loc.T("Resume interrupted event"), Loc.T("Host again the draft or sealed event that was running when this device stopped hosting."),
                () => { if (Online.ResumeSavedEvent(Settings.PlayerName)) App.Instance.GoTo(App.OnlineScene); }));
        if (OnlineService.HasSavedGame)
            f.Aside.AddChild(AsideButton(Loc.T("Resume interrupted game"), Loc.T("Host again the game that was running when this device stopped hosting; players get back in with their seats."),
                () => { if (Online.ResumeSavedGame()) App.Instance.GoTo(App.OnlineScene); }));
        if (Settings.Current.RecordGames && OnlineService.LatestRecording() is { } recording)
            f.Aside.AddChild(AsideButton(Loc.T("Replay the last recording"), Loc.T($"Testing: play {System.IO.Path.GetFileName(recording)} again on this device, every recorded choice in order; then the first seat is yours and the computer takes the others."),
                () => Online.ReplayRecording(recording)));
    }

    private Button AsideButton(string text, string tip, Action action)
    {
        var button = RoundStyle.Button(text, RoundKind.Button, _frame.Px(15));
        button.TooltipText = tip;
        button.CustomMinimumSize = new Vector2(0, _frame.Px(38));
        button.Pressed += action;
        return button;
    }

    // ---------------------------------------------------------------- limited events

    private void BuildLimited()
    {
        var f = _frame;
        var mode = _modeId == "draft" ? LimitedMode.Draft : LimitedMode.Sealed;
        bool online = _opponents == PlayFrame.Opponents.Online;
        var sources = Service.Sources();
        _sourceIndex = Math.Clamp(_sourceIndex, 0, Math.Max(0, sources.Count - 1));
        var source = sources.ElementAtOrDefault(_sourceIndex);
        int players = _tableIndex + 2;
        int boosters = source?.Boosters(mode, players) ?? 0;
        string tableText = online ? Loc.T($"{players} players: you and others, or the computer") : Loc.N(players - 1, $"{players} players: you and {players - 1} computer", $"{players} players: you and {players - 1} computers");
        // On a handheld screen the event's facts go in the line under the title (there is no side panel).
        f.Center.AddChild(f.TitleBlock(mode == LimitedMode.Draft ? Loc.T("Draft") : Loc.T("Sealed"), f.Compact
            ? Loc.N(boosters, $"{boosters} booster", $"{boosters} boosters") + $" · {tableText} · " + Loc.T($"best of {(_bestOfIndex == 0 ? 1 : 3)}")
            : mode == LimitedMode.Draft ? PlayFrame.DraftText : PlayFrame.SealedText));
        bool unfinished = !online && Service.Current is { Stage: not EventStage.Finished };
        if (unfinished) f.Center.AddChild(UnfinishedBanner(Service.Current!));

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 10);
        head.AddChild(f.Heading(Loc.T("Boosters")));
        var what = RoundStyle.Label(Loc.T("the set the boosters come from"), f.Compact ? 14 : f.Px(14), RoundStyle.Dim);
        what.VerticalAlignment = VerticalAlignment.Center;
        head.AddChild(what);
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        if (!f.Compact) head.AddChild(f.SeatButton(Loc.T("Use a cube…"), () => LimitedScreen.AskCube(this, Rebuild), Loc.T("Add a cube list to draft from")));
        f.Center.AddChild(head);
        if (sources.Count == 0)
        {
            var none = RoundStyle.Label(Loc.T("No set with boosters or cube is available. Card data with printings is needed (it downloads on first start)."), f.Px(15), RoundStyle.Dim);
            RoundStyle.Wrap(none);
            f.Center.AddChild(none);
        }
        else
        {
            // The boosters scroll by themselves, so the table and the matches stay in sight: at the bottom on a handheld
            // screen, under two rows of boosters on a computer's.
            float twoRows = 2 * (f.Px(118) + f.Px(36)) + f.Px(12) + 12;
            var scroll = new ScrollContainer { SizeFlagsVertical = f.Compact ? SizeFlags.ExpandFill : SizeFlags.Fill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                FollowFocus = true, CustomMinimumSize = new Vector2(0, f.Compact ? 150 : twoRows) };
            var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            foreach (var side in new[] { "left", "top", "right", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 6);
            margin.AddChild(BoosterGrid(sources));
            scroll.AddChild(margin);
            f.Center.AddChild(scroll);
            _boosterScroll = scroll;
        }

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", f.Compact ? 22 : f.Px(28));
        var (table, tableOptions) = f.LabelledSwitch(mode == LimitedMode.Draft ? Loc.T("Table") : Loc.T("Players"), Enumerable.Range(2, 7).Select(n => n.ToString()).ToList(), _tableIndex, i =>
        {
            _tableIndex = i;
            _focusTable = f.Compact;
            Rebuild();
        }, f.Compact ? 396 : 420, nameLeft: true);
        row.AddChild(table);
        var (matches, _) = f.LabelledSwitch(Loc.T("Matches"), new[] { Loc.T("Best of 1"), Loc.T("Best of 3") }, _bestOfIndex, i =>
        {
            _bestOfIndex = i;
            _focusTable = f.Compact;
            Rebuild();
        }, 300, nameLeft: true);
        row.AddChild(matches);
        _tableOption = tableOptions.ElementAtOrDefault(_tableIndex);

        f.Center.AddChild(row);
        if (_focusTable && _tableOption is { } option)
        {
            _focusTable = false;
            Callable.From(() => { if (IsInstanceValid(option)) option.GrabFocus(); }).CallDeferred();
        }

        if (!f.Compact)
        {
            f.Aside.AddChild(f.Heading(online ? Loc.T("Room") : Loc.T("The event")));
            if (online) BuildRoomPanel();
            f.Aside.AddChild(f.Facts(new[]
            {
                (Loc.T("Boosters"), source is null ? "—" : Loc.T($"{boosters} of {source.Name}")),
                (mode == LimitedMode.Draft ? Loc.T("Table") : Loc.T("Players"), tableText),
                (Loc.T("Matches"), _bestOfIndex == 0 ? Loc.T("Best of 1") : Loc.T("Best of 3")),
            }));
            f.Aside.AddChild(f.Divider());
            var note = RoundStyle.Label(online
                ? Loc.T("Free seats are taken by others, or given to the computer in the room. Everyone gets a time limit for each pick and for building their deck.")
                : Loc.T("With Online chosen above, the event opens as a room: free seats are taken by other players or by the computer."), f.Px(13), RoundStyle.Dim);
            RoundStyle.Wrap(note);
            f.Aside.AddChild(note);
        }
        if (f.Compact)
        {
            f.SetPadHints(("A", Loc.T("Choose boosters")), ("X", mode == LimitedMode.Draft ? Loc.T("Table and matches") : Loc.T("Players and matches")), ("R3", Loc.T("Use a cube")),
                ("+", online ? Loc.T("Open room") : mode == LimitedMode.Draft ? Loc.T("Start draft") : Loc.T("Start sealed")));
            return;
        }
        f.FooterHint.Text = unfinished ? Loc.T("Starting a new event abandons the unfinished one") : "";
        f.FooterButton(Loc.T("Back"), () => App.Instance.GoTo(App.MainMenuScene));
        var start = f.FooterButton(online ? Loc.T("Open room") : mode == LimitedMode.Draft ? Loc.T("Start draft") : Loc.T("Start sealed"), Start, primary: true);
        start.Disabled = sources.Count == 0;
    }

    private Control UnfinishedBanner(LimitedEvent ev)
    {
        var f = _frame;
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", f.Px(14));
        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        text.AddThemeConstantOverride("separation", 2);
        text.AddChild(RoundStyle.Title((ev.Mode == LimitedMode.Draft ? Loc.T("You have an unfinished draft") : Loc.T("You have an unfinished sealed event")).ToUpperInvariant(), f.Compact ? 18 : f.Px(20)));
        text.AddChild(RoundStyle.Label(Loc.T($"{LimitedService.SourceName(ev.Source)} · {ev.Seats.Count} players · best of {ev.BestOf} · {Progress(ev)}"), f.Compact ? 14 : f.Px(14), RoundStyle.Dim));
        row.AddChild(text);
        if (f.Compact)
        {
            // − continues, Y abandons.
            foreach (var (key, does, color) in new[] { ("−", Loc.T("Continue"), RoundStyle.Text), ("Y", Loc.T("Abandon"), new Color("ff9a8a")) })
            {
                var hint = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
                hint.AddThemeConstantOverride("separation", 6);
                hint.AddChild(RoundStyle.Key(key));
                hint.AddChild(RoundStyle.Label(does, 15, color));
                row.AddChild(hint);
            }
            return RoundStyle.Framed(row, 10);
        }
        var abandon = f.SeatButton(Loc.T("Abandon"), AskAbandon);
        abandon.AddThemeColorOverride("font_color", new Color("ff9a8a"));
        abandon.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(abandon);
        var resume = RoundStyle.Button(Loc.T("Continue"), RoundKind.Primary, f.Px(15));
        resume.CustomMinimumSize = new Vector2(f.Px(110), f.Px(38));
        resume.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        resume.Pressed += ContinueEvent;
        row.AddChild(resume);
        return RoundStyle.Framed(row, f.Compact ? 10 : f.Px(12));
    }

    private LimitedEvent? UnfinishedEvent => _opponents != PlayFrame.Opponents.Online && Service.Current is { Stage: not EventStage.Finished } ev ? ev : null;

    private void AskAbandon() => MenuKit.Modal(this, Loc.T("Abandon the event"), Loc.T("Abandon this event? Its picks, deck and results are lost."), null,
        (Loc.T("Cancel"), () => { }), (Loc.T("Abandon"), () => { Service.Abandon(); Rebuild(); }));

    private static void ContinueEvent()
    {
        LimitedScreen.OfferToResume = false;
        App.Instance.GoTo(App.LimitedScene);
    }

    private static string Progress(LimitedEvent ev) => ev.Stage switch
    {
        EventStage.Drafting => "drafting",
        EventStage.Building => Loc.T("building the deck"),
        _ => Loc.T($"round {ev.Rounds.Count} of {ev.RoundsTotal}"),
    };

    /// <summary>The booster sources as tiles: the set's pack picture (or a plain pack) over its name; the chosen one glows.</summary>
    private Control BoosterGrid(List<LimitedSource> sources)
    {
        var f = _frame;
        var grid = new GridContainer { Columns = 5, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", f.Px(12));
        grid.AddThemeConstantOverride("v_separation", f.Px(12));
        var sets = App.Instance.Module?.LoadSets() ?? new List<SetDefinition>();
        for (int i = 0; i < sources.Count; i++)
        {
            int index = i;
            var source = sources[i];
            var set = source.Id.StartsWith("set:") ? sets.FirstOrDefault(s => "set:" + s.Code == source.Id) : null;
            grid.AddChild(BoosterTile(source, set, i == _sourceIndex, () => { _sourceIndex = index; Rebuild(); }));
        }
        return grid;
    }

    private static readonly Color[][] PackColors =
    {
        new[] { new Color("3a1d5c"), new Color("c44a30") }, new[] { new Color("0c2340"), new Color("3c86b8") },
        new[] { new Color("14301c"), new Color("5d8a3a") }, new[] { new Color("2a0b0b"), new Color("ffcf6b") },
        new[] { new Color("120d16"), new Color("9b7bd6") },
    };

    private Control BoosterTile(LimitedSource source, SetDefinition? set, bool chosen, Action choose)
    {
        var f = _frame;
        var button = new Button { FocusMode = FocusModeEnum.All, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = source.Name, ToggleMode = false };
        float artHeight = f.Compact ? 84 : f.Px(118);
        button.CustomMinimumSize = new Vector2(0, artHeight + (f.Compact ? 34 : f.Px(36)));
        var normal = new RoundFrame { Fill = chosen ? new Color("2a1748") : new Color(10 / 255f, 7 / 255f, 19 / 255f, 0.6f), Line = chosen ? RoundStyle.LineBright : RoundStyle.Line with { A = 0.7f }, LineWidth = chosen ? 2 : 1, Radius = 12, Padding = new Vector2(6, 6) };
        if (chosen) normal.Glow = RoundStyle.Gold with { A = 0.55f };
        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", new RoundFrame { Fill = new Color("2a1748"), Line = RoundStyle.LineBright, Radius = 12, Padding = new Vector2(6, 6), Glow = chosen ? normal.Glow : Colors.Transparent });
        button.AddThemeStyleboxOverride("pressed", normal);
        button.AddThemeStyleboxOverride("focus", new RoundFrame { Fill = Colors.Transparent, Line = RoundStyle.Gold, LineWidth = 2, Radius = 12 });
        button.Pressed += choose;

        var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.SetAnchorsPreset(LayoutPreset.FullRect);
        box.OffsetLeft = 6; box.OffsetTop = 6; box.OffsetRight = -6; box.OffsetBottom = -6;
        box.AddThemeConstantOverride("separation", 4);
        var colors = PackColors[source.Id.Sum(c => c) % PackColors.Length]; // the same colors on every run
        var art = new PackArt(colors[1], colors[0]) { CustomMinimumSize = new Vector2(0, artHeight) };
        if (set?.PackImage is { } url)
            CardImageCache.Request(CardImageCache.PictureKey(url), texture => { if (IsInstanceValid(art)) art.Pack = texture; });
        var code = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(6, 6) };
        var badge = new StyleBoxFlat { BgColor = new Color(7 / 255f, 5 / 255f, 13 / 255f, 0.8f), BorderColor = RoundStyle.Line with { A = 0.6f }, ContentMarginLeft = 6, ContentMarginRight = 6 };
        badge.SetBorderWidthAll(1);
        badge.SetCornerRadiusAll(5);
        code.AddThemeStyleboxOverride("panel", badge);
        code.AddChild(RoundStyle.Label(source.IsCube ? "CUBE" : source.Id.Split(':').Last().ToUpperInvariant(), 11, RoundStyle.Gold));
        art.AddChild(code);
        box.AddChild(art);
        var name = RoundStyle.Label(source.IsCube ? source.Name[(source.Name.IndexOf(": ", StringComparison.Ordinal) + 2)..] : set?.Name ?? source.Name, f.Compact ? 13 : f.Px(14), chosen ? RoundStyle.TextOnHighlight : RoundStyle.Text);
        name.ClipText = true;
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        box.AddChild(name);
        button.AddChild(box);
        return button;
    }

    // ---------------------------------------------------------------- starting

    private void Start()
    {
        Settings.Current.PlayerNames[0] = _names[0] is { Length: > 0 } n0 ? n0 : "Player 1";
        if (_opponents == PlayFrame.Opponents.Hotseat && Settings.Current.PlayerNames.Length > 1) Settings.Current.PlayerNames[1] = _names[1] is { Length: > 0 } n1 ? n1 : "Player 2";
        Settings.Save();
        if (_opponents == PlayFrame.Opponents.Online)
        {
            OpenRoom();
            return;
        }
        if (Limited)
        {
            StartEvent(_modeId == "draft" ? LimitedMode.Draft : LimitedMode.Sealed);
            return;
        }
        if (App.Instance.Play is { } play && !App.PlaysClassic)
        {
            if (Enumerable.Range(0, _players).Any(i => _seatDecks.ElementAtOrDefault(i) is null)) return;
            var players = Enumerable.Range(0, _players).Select(i => IsComputer(i) ? new Arcanum.Games.MatchSeat(Who(i), Arcanum.Games.SeatKind.Computer)
                : new Arcanum.Games.MatchSeat(_names[i] is { Length: > 0 } named ? named : Loc.T($"Player {i + 1}"), Arcanum.Games.SeatKind.Person)).ToList();
            App.Instance.PendingSetup = play.Setup(new MatchOrder(_format, (ulong)Random.Shared.NextInt64(), players,
                Enumerable.Range(0, _players).Select(i => App.Instance.Decks.Load(_seatDecks[i]!).Deck).ToList()));
            App.Instance.GoTo(App.GameBoardScene);
            return;
        }
        if (App.Instance.Cards is not { } cards || Enumerable.Range(0, _players).Any(i => _seatDecks.ElementAtOrDefault(i) is null))
        {
            App.Instance.PendingMatch = null; // generic demo
            App.Instance.GoTo(App.GameBoardScene);
            return;
        }
        var format = _format;
        var seats = new List<GameSession.Seat>();
        for (int i = 0; i < _players; i++)
        {
            var info = _seatDecks[i]!;
            var (deck, _) = App.Instance.Decks.Load(info);
            var (definitions, unknown) = deck.Resolve(cards);
            if (unknown.Count > 0) GD.PushWarning($"Deck '{info.Name}': unknown cards {string.Join(", ", unknown)}");
            var commanders = format.Commander ? deck.ResolveCommanders(cards) : null;
            if (!format.Commander) definitions.AddRange(deck.ResolveCommanders(cards));
            bool bot = IsComputer(i);
            string name = bot ? Who(i) : _names[i] is { Length: > 0 } n ? n : Loc.T($"Player {i + 1}");
            seats.Add(new GameSession.Seat(name, definitions, bot, commanders, format.Commander ? deck.ResolveCompanions(cards) : deck.ResolveSideboard(cards)));
        }
        App.Instance.PendingMatch = new MatchSetup(seats, format.LifeFor(_players), format.Commander, _sandbox)
            { Label = Loc.T($"{Loc.Content(format.Name)} match"), Mode = format.Mode, Format = format };
        App.Instance.GoTo(App.GameBoardScene);
    }

    /// <summary>A new event with the options chosen, then on to the limited screen to play it.</summary>
    private void StartEvent(LimitedMode mode)
    {
        var sources = Service.Sources();
        if (sources.Count == 0) return;
        var error = Service.Start(mode, sources[Math.Min(_sourceIndex, sources.Count - 1)], _tableIndex + 2, _bestOfIndex == 0 ? 1 : 3, Settings.PlayerName);
        if (error is not null)
        {
            MenuKit.Toast(this, error);
            return;
        }
        LimitedScreen.OfferToResume = false;
        App.Instance.GoTo(App.LimitedScene);
    }

    /// <summary>Opens the room with the setup chosen; the room itself is the online screen.</summary>
    private void OpenRoom()
    {
        if (!int.TryParse(_port, out int port) || port is < 1 or > 65535)
        {
            MenuKit.Toast(this, Loc.T("The port must be a number from 1 to 65535."));
            return;
        }
        // A refusal (a port in use, players the mode doesn't allow) comes as a status line.
        void Show(string text) => MenuKit.Toast(this, text);
        Online.Status += Show;
        if (Limited)
        {
            var sources = Service.Sources();
            if (sources.Count == 0) MenuKit.Toast(this, Loc.T("No set with boosters or cube is available."));
            else Online.HostEvent(Settings.PlayerName, _modeId == "draft" ? LimitedMode.Draft : LimitedMode.Sealed, sources[Math.Min(_sourceIndex, sources.Count - 1)],
                _bestOfIndex == 0 ? 1 : 3, _tableIndex + 2, port);
        }
        else Online.Host(Settings.PlayerName, _format, _players, port, _seatDecks.ElementAtOrDefault(0));
        Online.Status -= Show;
        if (Online.Lobby is not null || Online.IsHosting) App.Instance.GoTo(App.OnlineScene);
    }

    // ---------------------------------------------------------------- the controller

    /// <summary>
    /// The controller (handheld screen): ZL / ZR switch who the game is against, L / R the kind of game; A on a seat changes
    /// its deck; X shows the options (or the room's), + starts.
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
            int step = trigger.Axis == JoyAxis.TriggerLeft ? 2 : 1;
            var next = (PlayFrame.Opponents)(((int)_opponents + step) % 3);
            if (next == PlayFrame.Opponents.Hotseat && !App.Game.Hotseat) next = (PlayFrame.Opponents)(((int)next + step) % 3);
            ChooseOpponents(next);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (@event is not InputEventJoypadButton { Pressed: true } pad) return;
        switch (pad.ButtonIndex)
        {
            case JoyButton.LeftShoulder or JoyButton.RightShoulder:
                var ids = App.Instance.Formats.Where(f => !f.Limited).Select(f => f.Id).ToList();
                if (App.Instance.Play?.Limited is not null) ids.AddRange(new[] { "draft", "sealed" });
                int at = Math.Max(0, ids.IndexOf(_modeId));
                ChooseMode(ids[(at + (pad.ButtonIndex == JoyButton.LeftShoulder ? ids.Count - 1 : 1)) % ids.Count]);
                break;
            case JoyButton.Start:
                Start();
                break;
            case JoyButton.X when !Limited:
                ShowOptions();
                break;
            case JoyButton.X when _tableOption is not null && IsInstanceValid(_tableOption):
                _tableOption.GrabFocus();
                break;
            case JoyButton.RightStick when Limited:
                LimitedScreen.AskCube(this, Rebuild);
                break;
            case JoyButton.Back when Limited && UnfinishedEvent is not null:
                ContinueEvent();
                break;
            case JoyButton.Y when Limited && UnfinishedEvent is not null:
                AskAbandon();
                break;
            case JoyButton.Y when !Limited && _frame.Compact && _opponents != PlayFrame.Opponents.Online:
                AskName(_frame.FocusedSeat);
                break;
            default:
                return;
        }
        GetViewport()?.SetInputAsHandled();
    }

    /// <summary>Asks for the name of a player's seat (the handheld layout has no name fields); a computer's seat says so.</summary>
    private void AskName(int seat)
    {
        if (seat < 0 || seat >= _players) return;
        if (IsComputer(seat))
        {
            MenuKit.Toast(this, Loc.T("The computer's seats keep their names."));
            return;
        }
        var field = RoundStyle.Field(Loc.T("Name"), 18);
        field.Text = _names[seat];
        field.CustomMinimumSize = new Vector2(0, 44);
        void Save()
        {
            _names[seat] = field.Text.Trim();
            Rebuild();
        }
        field.TextSubmitted += _ => Save();
        MenuKit.Modal(this, Loc.T($"Seat {seat + 1}"), Loc.T("The name the game shows for this player."), field, (Loc.T("Cancel"), () => { }), (Loc.T("Save"), Save));
        Callable.From(() => { if (IsInstanceValid(field)) field.GrabFocus(); }).CallDeferred();
    }

    /// <summary>The side panel's content in a window (the handheld layout has no room for it).</summary>
    private void ShowOptions()
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(460, 0) };
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(_frame.Facts(PlayFrame.RulesOf(_format)));
        if (_opponents != PlayFrame.Opponents.Online && App.PlaysClassic) box.AddChild(SandboxSwitch());
        MenuKit.Modal(this, _opponents == PlayFrame.Opponents.Online ? Loc.T("Room") : Loc.T("Rules and options"), "", box, (Loc.T("Close"), () => { }));
    }
}

/// <summary>
/// A booster's art on its tile: a diagonal gradient from the pack's light color to its dark one, and the pack's picture
/// over it as wide as the tile, its band with the set's name (lower on every pack) in sight; the rest is cut off.
/// </summary>
public partial class PackArt : Control
{
    /// <summary>Where the band with the set's name is centered, down the pack's height; how much wider than the tile the pack is drawn (its own white edges cut off).</summary>
    private const float NameAt = 0.72f, Overscan = 1.08f;
    private readonly Panel _clip = new() { MouseFilter = MouseFilterEnum.Ignore, ClipChildren = ClipChildrenMode.Only };
    private readonly TextureRect _picture = new() { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore };

    public PackArt(Color light, Color dark)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        var shape = new StyleBoxFlat { BgColor = Colors.White, AntiAliasing = true };
        shape.SetCornerRadiusAll(9);
        _clip.AddThemeStyleboxOverride("panel", shape);
        _clip.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_clip);
        // linear-gradient(160deg, light 0%, dark 70%)
        var gradient = new Gradient { Offsets = new[] { 0f, 0.7f, 1f }, Colors = new[] { light, dark, dark } };
        var fill = new TextureRect
        {
            Texture = new GradientTexture2D { Gradient = gradient, FillFrom = new Vector2(0.33f, 0), FillTo = new Vector2(0.67f, 1), Width = 64, Height = 64 },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore,
        };
        fill.SetAnchorsPreset(LayoutPreset.FullRect);
        _clip.AddChild(fill);
        // The light top edge and the shaded bottom one the mockup's packs have.
        var top = new ColorRect { Color = Colors.White with { A = 0.08f }, MouseFilter = MouseFilterEnum.Ignore, AnchorRight = 1, OffsetBottom = 10 };
        var bottom = new ColorRect { Color = Colors.Black with { A = 0.25f }, MouseFilter = MouseFilterEnum.Ignore, AnchorRight = 1, AnchorTop = 1, AnchorBottom = 1, OffsetTop = -10 };
        _clip.AddChild(top);
        _clip.AddChild(bottom);
        _clip.AddChild(_picture);
        var line = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        var edge = new StyleBoxFlat { DrawCenter = false, BorderColor = Colors.White with { A = 0.12f }, AntiAliasing = true };
        edge.SetBorderWidthAll(1);
        edge.SetCornerRadiusAll(9);
        line.AddThemeStyleboxOverride("panel", edge);
        line.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(line);
        Resized += Place;
    }

    public Texture2D? Pack
    {
        get => _picture.Texture;
        set
        {
            _picture.Texture = value is null ? null : Trimmed(value);
            Place();
        }
    }

    private static readonly Dictionary<Texture2D, Texture2D> TrimmedPacks = new();

    /// <summary>The pack without the white or clear margin some pictures have around it.</summary>
    private static Texture2D Trimmed(Texture2D texture)
    {
        if (TrimmedPacks.TryGetValue(texture, out var known)) return known;
        var result = texture;
        if (texture.GetImage() is { } image && !image.IsEmpty())
        {
            if (image.IsCompressed()) image.Decompress();
            int w = image.GetWidth(), h = image.GetHeight();
            bool Blank(Color c) => c.A < 0.1f || c.R > 0.94f && c.G > 0.94f && c.B > 0.94f;
            // A column (or row) is margin when nearly all of a sample of its pixels is blank.
            bool BlankColumn(int x)
            {
                int blank = 0;
                for (int i = 1; i <= 20; i++) if (Blank(image.GetPixel(x, i * (h - 1) / 21))) blank++;
                return blank >= 19;
            }
            bool BlankRow(int y)
            {
                int blank = 0;
                for (int i = 1; i <= 20; i++) if (Blank(image.GetPixel(i * (w - 1) / 21, y))) blank++;
                return blank >= 19;
            }
            int left = 0, right = w - 1, top = 0, bottom = h - 1;
            while (left < right && BlankColumn(left)) left++;
            while (right > left && BlankColumn(right)) right--;
            while (top < bottom && BlankRow(top)) top++;
            while (bottom > top && BlankRow(bottom)) bottom--;
            if (left > 0 || top > 0 || right < w - 1 || bottom < h - 1)
                result = new AtlasTexture { Atlas = texture, Region = new Rect2(left, top, right - left + 1, bottom - top + 1) };
        }
        TrimmedPacks[texture] = result;
        return result;
    }

    private void Place()
    {
        if (_picture.Texture is not { } texture || texture.GetWidth() == 0) return;
        // The whole width, the name's band in the middle of the tile (never past the pack's bottom).
        float width = Size.X * Overscan;
        float height = width * texture.GetHeight() / texture.GetWidth();
        // A picture shorter than the tile (or a tile that has no size yet) goes in its middle.
        float y = height <= Size.Y ? (Size.Y - height) / 2 : Mathf.Clamp(Size.Y / 2 - NameAt * height, Size.Y - height, 0);
        _picture.Position = new Vector2((Size.X - width) / 2, y);
        _picture.Size = new Vector2(width, height);
    }
}
