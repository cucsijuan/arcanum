// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Limited;
using Arcanum.Data.Play;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Mana;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// Draft and sealed: start an event, draft against computer players, build a 40-card deck from the pool, then play
/// Swiss rounds and see the standings. The event is saved after every step and can be resumed.
/// </summary>
public partial class LimitedScreen : Control
{
    private static readonly Vector2 TileSize = new(150, 210);

    private readonly VBoxContainer _content = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
    private readonly CardNode _preview = new() { SharpImage = true, ShowsOtherFace = true, MouseFilter = MouseFilterEnum.Ignore, Visible = false, ZIndex = 300 };
    private readonly PreviewFoot _foot = new(new StyleBoxFlat
    {
        BgColor = UiArt.ModalFill, BorderColor = UiArt.Gold with { A = 0.85f },
        BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
        CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8,
        ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 5, ContentMarginBottom = 5,
    });

    /// <summary>The rarities of the booster's cards on screen.</summary>
    private readonly Dictionary<CardNode, string> _rarities = new();
    private Label _title = null!;
    private int _selected = -1;
    private string? _selectedFor; // the pick _selected belongs to
    private bool _editingDuringEvent;

    // New-event choices.
    private LimitedMode _mode = LimitedMode.Draft;
    private int _sourceIndex, _seatsIndex = 6, _bestOfIndex;

    private static LimitedService Service => App.Instance.Limited;

    /// <summary>The event shown: an online one this device takes part in, or the local one.</summary>
    private static ILimitedSession Session => (ILimitedSession?)App.Instance.Online.EventSession ?? App.Instance.Limited;

    private readonly Label _timer = BoardStyle.MakeLabel("", 30, BoardStyle.Attacking, bold: true);

    // The clock under the header: a bar emptying as time runs out, with soft sounds near the end.
    private readonly ColorRect _clockTrack = new() { AnchorRight = 1, OffsetLeft = 24, OffsetTop = 80, OffsetRight = -24, OffsetBottom = 88, Color = new Color(1, 1, 1, 0.08f), Visible = false, MouseFilter = MouseFilterEnum.Ignore };
    private readonly ColorRect _clockFill = new() { AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore };
    private readonly ClockSound _clockSound = new();
    private string? _clockKey;
    private int _clockTotal = 1, _clockLeft = -1, _clockSounded = -1;
    private double _clockSince;
    private ILimitedSession? _watched;
    private static ICardCatalog Cards => App.Instance.Play!.Cards;
    private static ILimitedGame Game => App.Instance.Play!.Limited!;

    public override async void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MenuKit.AddBackdrop(this);
        // Back goes to the Play screen a local event is chosen on (from an online event, to the main menu as before).
        var header = MenuKit.AddHeader(this, Loc.T("Limited"), () => App.Instance.GoTo(Session.IsOnline ? App.MainMenuScene : App.PlaySetupScene));
        _title = header.GetChild<Label>(1);
        header.AddChild(_timer);
        _timer.VerticalAlignment = VerticalAlignment.Center;
        _clockTrack.AddChild(_clockFill);
        AddChild(_clockTrack);
        AddChild(_clockSound);
        _abandon.CustomMinimumSize = new Vector2(170, 44);
        _abandon.ZIndex = 500; // stays usable over a booster being opened
        _abandon.Pressed += AskAbandon;
        header.AddChild(_abandon);
        var frame = new MarginContainer { AnchorRight = 1, AnchorBottom = 1, OffsetLeft = 24, OffsetTop = 92, OffsetRight = -24, OffsetBottom = -20 };
        frame.AddChild(_content);
        AddChild(frame);
        _preview.Size = new Vector2(300, 418);
        AddChild(_preview);
        _preview.AddChild(_foot);

        var loading = MenuKit.Hint(App.Instance.ContentStatus);
        _content.AddChild(loading);
        if (!await App.Instance.ContentReady)
        {
            loading.Text = Loc.T("Card data isn't available: install a content module to play limited.");
            return;
        }
        // ARCANUM_CELEBRATE=<module deck name>: the winner's celebration with that deck (screenshots).
        if (OS.GetEnvironment("ARCANUM_CELEBRATE") is { Length: > 0 } celebrateDeck && App.Instance.Module is { } module)
        {
            var celebrated = DeckList.Parse(module.ReadDeck(celebrateDeck));
            var basics = Game.FreeCards(null).Select(f => f.Card.Name).ToHashSet();
            AddChild(new Celebration(celebrated.Main.Where(e => !basics.Contains(e.Name) && Cards.Find(e.Name) is not null)
                .SelectMany(e => Enumerable.Repeat(FaceOf(e), e.Count)).ToList(), Loc.T("You won the draft!")));
        }
        if (!Session.IsOnline) Service.Load();
        _watched = Session;
        _watched.Changed += OnSessionChanged;
        Show();
        AutoPlay();
    }

    public override void _ExitTree()
    {
        OfferToResume = false;
        if (_watched is not null) _watched.Changed -= OnSessionChanged;
    }

    private bool _showQueued;

    /// <summary>Online updates: redraw once per frame at most.</summary>
    private void OnSessionChanged()
    {
        if (_showQueued) return;
        _showQueued = true;
        Callable.From(() =>
        {
            _showQueued = false;
            if (IsInsideTree()) Show();
            if (_autoOnline) AutoOnline();
        }).CallDeferred();
    }

    public override void _Process(double delta)
    {
        int left = Session.SecondsLeft;
        bool shown = left >= 0 && !_booster.IsClosed; // the clock shows once the booster is open
        _timer.Text = shown ? $"⏱ {left / 60}:{left % 60:00}" : "";
        _clockTrack.Visible = shown;
        if (!shown) return;

        // A new thing to do (the next pick, building) starts a new clock; the bar empties smoothly between the seconds.
        var ev = Session.Current;
        var key = $"{ev?.Stage}:{_title.Text}";
        double now = Time.GetTicksMsec() / 1000.0;
        if (key != _clockKey || left > _clockLeft + 1)
        {
            _clockKey = key;
            _clockTotal = Math.Max(1, left);
            _clockSounded = -1;
        }
        if (left != _clockLeft) _clockSince = now;
        _clockLeft = left;
        double precise = Math.Max(0, left - Math.Min(1, now - _clockSince));
        float share = (float)Math.Clamp(precise / _clockTotal, 0, 1);
        _clockFill.AnchorRight = share;
        _clockFill.Color = share > 0.5f ? UiArt.Gold : share > 0.25f ? new Color("ff9f43") : new Color("ff5a4f");

        // The last ten seconds pulse, call softly once, and tick through the last five, while this player still has to act.
        bool waiting = ev?.Stage == EventStage.Drafting && Session.DraftState is { Picked: true };
        float pulse = left <= 10 && !waiting ? 1 + 0.08f * (float)Math.Max(0, Math.Sin(now * Math.PI * 2)) : 1;
        _timer.PivotOffset = _timer.Size / 2;
        _timer.Scale = new Vector2(pulse, pulse);
        _timer.AddThemeColorOverride("font_color", left <= 10 ? new Color("ff5a4f") : BoardStyle.Attacking);
        if (waiting || left == _clockSounded || _clockTotal <= 10) return;
        if (left == 10) _clockSound.Warn();
        else if (left is > 0 and <= 5) _clockSound.Tick();
        _clockSounded = left;
    }

    private static readonly bool _autoOnline = OS.GetEnvironment("ARCANUM_AUTOPLAY") == "1";

    /// <summary>
    /// Set when the player comes in from the main menu: an event left unfinished on this device is offered to be
    /// continued or abandoned before going on with it (not when coming back from one of its games).
    /// </summary>
    public static bool OfferToResume { get; set; }

    private readonly Button _abandon = BoardStyle.MakeButton(Loc.T("Abandon event"), 14);
    private readonly DraftBooster _booster;

    public LimitedScreen() => _booster = new DraftBooster(this, card => ShowPreview(card, card.GetParent<Control>()), _abandon);

    /// <summary>Abandons the event (online: leaves it) at whatever stage it is, after asking.</summary>
    private void AskAbandon()
    {
        Ask(Session.IsOnline ? Loc.T("Leave this event? The computer plays for you from now on.") : Loc.T("Abandon this event? It can't be resumed."), () =>
        {
            _booster.Close();
            Session.Abandon();
            OfferToResume = false;
            Show();
        });
    }

    /// <summary>An event left unfinished: what it is and how far it got, to continue it or abandon it for a new one.</summary>
    private void ShowResume(LimitedEvent ev)
    {
        _title.Text = Loc.T("Event in progress");
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(620, 0) };
        box.AddThemeConstantOverride("separation", 14);
        var source = LimitedService.SourceName(ev.Source);
        box.AddChild(MenuKit.SectionTitle((ev.Mode == LimitedMode.Draft ? Loc.T("Draft") : Loc.T("Sealed")) + $" · {source}"));
        box.AddChild(BoardStyle.MakeLabel(Loc.T($"{ev.Seats.Count} players · best of {ev.BestOf}"), 16, BoardStyle.TextDim));
        box.AddChild(BoardStyle.MakeLabel(Progress(ev), 18));
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        buttons.AddThemeConstantOverride("separation", 12);
        var abandon = BoardStyle.MakeButton(Loc.T("Abandon and start a new one"), 16);
        abandon.CustomMinimumSize = new Vector2(280, 52);
        abandon.Pressed += AskAbandon;
        buttons.AddChild(abandon);
        var resume = BoardStyle.MakePrimaryButton(Loc.T("Continue"), 20);
        resume.CustomMinimumSize = new Vector2(220, 52);
        resume.Pressed += () => { OfferToResume = false; Show(); };
        buttons.AddChild(resume);
        box.AddChild(buttons);
        var center = new CenterContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        center.AddChild(MenuKit.Card(box, 24));
        _content.AddChild(center);
        resume.CallDeferred(Control.MethodName.GrabFocus);
    }

    private string Progress(LimitedEvent ev) => ev.Stage switch
    {
        EventStage.Drafting when Session.DraftState is { } d => Loc.T($"Drafting: pack {d.Round + 1} of {d.Rounds}, pick {d.PickInRound + 1}"),
        EventStage.Drafting => Loc.T("Drafting"),
        EventStage.Building => Loc.T("Building your deck"),
        EventStage.Playing => Loc.T($"Playing: round {ev.Rounds.Count} of {ev.RoundsTotal}, your record {Record(ev, Session.Seat)}"),
        _ => Loc.T($"Finished: your record {Record(ev, Session.Seat)}"),
    };

    /// <summary>Automatic play of an online event (smoke tests): first card, automatic deck, always ready.</summary>
    private void AutoOnline()
    {
        var session = Session;
        if (!session.IsOnline || session.Current is not { } ev) return;
        GD.Print($"EVENT {ev.Stage} draft={session.DraftState?.Round}/{session.DraftState?.PickInRound} picked={session.DraftState?.Picked} "
                 + $"round={ev.Rounds.Count} status={session.Status} game={session.GameInProgress} waiting={session.WaitingForOpponent}");
        if (session.DraftState is { Picked: false, Pack.Count: > 0 }) session.Pick(0);
        var seat = ev.Seats[session.Seat];
        if (ev.Stage == EventStage.Building && session.Status is null)
        {
            seat.Deck = session.AutoBuild(seat.Pool);
            session.FinishBuilding();
        }
        if (ev.Stage == EventStage.Playing && !session.GameInProgress && !session.WaitingForOpponent && ev.CurrentMatch is not null) session.PlayNext();
        if (ev.Stage == EventStage.Finished)
            foreach (var s in ev.Standings()) GD.Print($"LIMITED standing {ev.Seats[s].Name} {Record(ev, s)} {ev.Points(s)} pts");
    }

    /// <summary>
    /// ARCANUM_LIMITED=draft|sealed runs a whole event without input (smoke tests): picks like a computer player,
    /// builds the deck automatically and plays every game with ARCANUM_AUTOPLAY.
    /// </summary>
    private void AutoPlay()
    {
        var mode = OS.GetEnvironment("ARCANUM_LIMITED");
        if (Session.IsOnline)
        {
            if (_autoOnline) AutoOnline();
            return;
        }
        if (mode.Length == 0) return;
        if (Service.Current is null)
        {
            // ARCANUM_LIMITED_SOURCE picks the source whose id contains it ("cube", "set:abc").
            var wanted = OS.GetEnvironment("ARCANUM_LIMITED_SOURCE");
            var source = Service.Sources().FirstOrDefault(s => wanted.Length == 0 || s.Id.Contains(wanted, StringComparison.OrdinalIgnoreCase));
            if (source is null) { GD.PrintErr("LIMITED no source"); GetTree().Quit(1); return; }
            var error = Service.Start(mode == "sealed" ? LimitedMode.Sealed : LimitedMode.Draft, source, 8, 1, "Player 1");
            if (error is not null) { GD.PrintErr("LIMITED " + error); GetTree().Quit(1); return; }
            GD.Print($"LIMITED started {mode} with {source.Name}");
        }
        var ev = Service.Current!;
        while (ev.Stage == EventStage.Drafting) Service.HumanPick(Service.AutoPickIndex());
        if (ev.Stage == EventStage.Building)
        {
            var seat = ev.Seats[ev.HumanSeat];
            GD.Print($"LIMITED pool {seat.Pool.Count} cards");
            seat.Deck = Service.AutoBuild(seat.Pool);
            var errors = Service.Validate(seat).Where(i => i.Severity == IssueSeverity.Error).ToList();
            if (errors.Count > 0) { GD.PrintErr("LIMITED deck invalid: " + errors[0].Message); GetTree().Quit(1); return; }
            GD.Print($"LIMITED deck {seat.Deck.Main.Sum(e => e.Count)} cards ({DeckColors(seat.Deck)})");
            Service.StartPlaying();
        }
        if (ev.Stage == EventStage.Finished)
        {
            foreach (var s in ev.Standings()) GD.Print($"LIMITED standing {ev.Seats[s].Name} {Record(ev, s)} {ev.Points(s)} pts");
            Service.Abandon();
            GetTree().Quit();
            return;
        }
        GD.Print($"LIMITED round {ev.Rounds.Count} game");
        Service.PrepareNextGame();
        App.Instance.GoTo(App.GameBoardScene);
    }

    /// <summary>Shows the part of the event that comes next.</summary>
    /// <summary>
    /// Redraws the screen for the event's stage. Redrawn as the same screen (an online update, a card moved into the
    /// deck), its lists keep where they were scrolled to.
    /// </summary>
    private new void Show()
    {
        var title = _title.Text;
        var scrolls = ScrollsIn(_content).Select(s => s.ScrollVertical).ToList();
        ShowStage();
        if (_title.Text == title) KeepScrolls(scrolls);
    }

    /// <summary>The lists under <paramref name="node"/>, gathered at once child by child (no engine array of children
    /// kept open between steps, which once crashed on the console).</summary>
    private static List<ScrollContainer> ScrollsIn(Node node, List<ScrollContainer>? found = null)
    {
        found ??= new List<ScrollContainer>();
        for (int i = 0; i < node.GetChildCount(); i++)
        {
            var child = node.GetChild(i);
            if (child.IsQueuedForDeletion()) continue;
            if (child is ScrollContainer scroll) found.Add(scroll);
            ScrollsIn(child, found);
        }
        return found;
    }

    /// <summary>Scrolls the new lists back to <paramref name="positions"/> once their content has its size.</summary>
    private void KeepScrolls(IReadOnlyList<int> positions)
    {
        var scrolls = ScrollsIn(_content).ToList();
        for (int i = 0; i < Math.Min(scrolls.Count, positions.Count); i++)
        {
            var (scroll, position) = (scrolls[i], positions[i]);
            if (position <= 0) continue;
            var bar = scroll.GetVScrollBar();
            void Apply()
            {
                if (!IsInstanceValid(scroll)) return;
                scroll.ScrollVertical = position;
                if (scroll.ScrollVertical >= position) bar.Changed -= Apply;
            }
            bar.Changed += Apply;
            GetTree().CreateTimer(0.5).Timeout += () => { if (IsInstanceValid(bar)) bar.Changed -= Apply; };
        }
    }

    private void ShowStage()
    {
        foreach (var child in _content.GetChildren()) child.QueueFree();
        _preview.Visible = false;
        var ev = Session.Current;
        bool resuming = OfferToResume && ev is not null && !Session.IsOnline && ev.Stage != EventStage.Finished;
        if (ev?.Stage != EventStage.Drafting) _booster.Close();
        _abandon.Visible = ev is not null && ev.Stage != EventStage.Finished && !resuming;
        _abandon.Text = Session.IsOnline ? Loc.T("Leave event") : Loc.T("Abandon event");
        if (resuming)
        {
            ShowResume(ev!);
            return;
        }
        OfferToResume = false;
        switch (ev?.Stage)
        {
            case null when Session.IsOnline:
                _title.Text = Loc.T("Online event");
                _content.AddChild(MenuKit.Hint(Session.Status ?? Loc.T("Waiting for the host…")));
                break;
            case null:
                ShowSetup();
                break;
            case EventStage.Drafting:
                ShowDraft();
                break;
            case EventStage.Building:
                ShowBuilder(finishLabel: Session.IsOnline ? Loc.T("Deck done") : Loc.T("Start playing"), onFinish: () => { Session.FinishBuilding(); Show(); });
                break;
            case EventStage.Playing when _editingDuringEvent:
                ShowBuilder(finishLabel: Loc.T("Done"), onFinish: () => { _editingDuringEvent = false; Session.DeckEdited(); Show(); });
                break;
            case EventStage.Playing:
            case EventStage.Finished:
                ShowRounds();
                break;
        }
    }

    /// <summary>Events whose win was celebrated already (each is, once).</summary>
    private static readonly HashSet<int> Celebrated = new();

    /// <summary>The winner's cards bounce across the screen (the basic lands stay home).</summary>
    private void Celebrate(LimitedEvent ev, int seat)
    {
        if (_autoOnline || OS.GetEnvironment("ARCANUM_LIMITED").Length > 0) return;
        var basics = Game.FreeCards(null).Select(f => f.Card.Name).ToHashSet();
        var cards = (ev.Seats[seat].Deck?.Main ?? new List<DeckEntry>())
            .Where(e => !basics.Contains(e.Name) && Cards.Find(e.Name) is not null)
            .SelectMany(e => Enumerable.Repeat(FaceOf(e), e.Count))
            .OrderBy(_ => Random.Shared.Next())
            .ToList();
        AddChild(new Celebration(cards, ev.Mode == LimitedMode.Draft ? Loc.T("You won the draft!") : Loc.T("You won the event!")));
    }

    // ---------------------------------------------------------------- helpers

    private static CardFace FaceOf(PoolCard card) => FaceOf(card.ToEntry());

    private static CardFace FaceOf(DeckEntry entry) => GameScreens.Of(App.Game).Face(Cards.Find(entry.Name)!, entry.Set, entry.Number, entry.Foil);

    private static int CostOf(string name) => App.Game.Cards.Cost.Of(Cards.Find(name)!);

    private static CardGroup PileOf(string name) => Game.Piles.GroupOf(Cards.Find(name));

    /// <summary>The cards in the game's piles, each by cost and name.</summary>
    private static IEnumerable<(string Title, List<PoolCard> Cards)> Piles(IEnumerable<PoolCard> cards) => cards.GroupBy(c => PileOf(c.Name))
        .OrderBy(g => g.Key.Order).Select(g => (g.Key.Title, g.OrderBy(c => CostOf(c.Name)).ThenBy(c => c.Name).ToList()));

    private CardNode Tile(CardFace face, Control parent)
    {
        var holder = new Control { CustomMinimumSize = TileSize };
        var card = new CardNode { Size = TileSize };
        holder.AddChild(card);
        card.Setup(face, showCostPips: false);
        card.HoverStarted += c => ShowPreview(c, holder);
        card.HoverEnded += _ => _preview.Visible = false;
        parent.AddChild(holder);
        return card;
    }

    private void ShowPreview(CardNode card, Control anchor)
    {
        if (card.Face is not { FaceUp: true } face) return; // (still face down, out of the pack)
        _preview.Setup(face, showCostPips: false);
        Label? rarity = null;
        if (_rarities.TryGetValue(card, out var word) && word.Length > 0)
        {
            rarity = BoardStyle.MakeLabel(CardWords.Rarity(word), 18, BoardStyle.Text);
            rarity.HorizontalAlignment = HorizontalAlignment.Center;
        }
        float height = _preview.Size.Y + _foot.Fill(_preview, rarity);
        var rect = anchor.GetGlobalRect();
        var screen = GetViewportRect().Size;
        float x = rect.End.X + 12 + _preview.Size.X < screen.X ? rect.End.X + 12 : rect.Position.X - _preview.Size.X - 12;
        _preview.Position = new Vector2(x, Math.Clamp(rect.Position.Y - 60, 90, Math.Max(90, screen.Y - height - 20)));
        _preview.Visible = true;
    }

    /// <summary>The card large, beside a list row (lists sit on the right, so the preview goes to their left).</summary>
    private void ShowPreviewLeftOf(CardFace face, Control row)
    {
        _preview.Setup(face, false);
        _foot.Fill(_preview, null);
        var rect = row.GetGlobalRect();
        _preview.Position = new Vector2(rect.Position.X - _preview.Size.X - 16, Math.Clamp(rect.Position.Y - 120, 90, GetViewportRect().Size.Y - _preview.Size.Y - 20));
        _preview.Visible = true;
    }

    private static ScrollContainer Scroll(Control inner)
    {
        var scroll = new ScrollContainer { FollowFocus = true, SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        inner.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(inner);
        return scroll;
    }

    /// <summary>A deck in a word, as its game puts it.</summary>
    private static string DeckColors(DeckList? deck) => deck is null ? "" : Game.InShort(deck);

    // ---------------------------------------------------------------- setup

    /// <summary>A new event of the kind chosen on the Play screen: where its boosters come from, the table and the matches.</summary>
    private void ShowSetup()
    {
        _title.Text = _mode == LimitedMode.Draft ? Loc.T("Draft") : Loc.T("Sealed");
        var sources = Service.Sources();
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 18);
        _content.AddChild(Scroll(column));

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 14);
        box.AddChild(MenuKit.SectionTitle(Loc.T("New event")));


        if (sources.Count == 0)
        {
            box.AddChild(MenuKit.Hint(Loc.T("No set with boosters or cube is available. Card data with printings is needed (it downloads on first start).")));
        }
        else
        {
            var sourcePick = MenuKit.Options(sources.Select(s => s.Name), Math.Min(_sourceIndex, sources.Count - 1));
            sourcePick.ItemSelected += i => _sourceIndex = (int)i;
            box.AddChild(MenuKit.Row(Loc.T("Boosters"), sourcePick, 180));
            var seats = MenuKit.Options(Enumerable.Range(2, 7).Select(n => Loc.T($"{n} players")), _seatsIndex);
            seats.ItemSelected += i => _seatsIndex = (int)i;
            box.AddChild(MenuKit.Row(_mode == LimitedMode.Draft ? Loc.T("Draft table") : Loc.T("Players"), seats, 180));
            var bestOf = MenuKit.Options(new[] { Loc.T("Best of one"), Loc.T("Best of three") }, _bestOfIndex);
            bestOf.ItemSelected += i => _bestOfIndex = (int)i;
            box.AddChild(MenuKit.Row(Loc.T("Matches"), bestOf, 180));
            // Most games let a deck be bigger; some say its exact size.
            int size = Game.Format.MinDeckSize;
            bool exact = Game.Format.MaxDeckSize == size;
            box.AddChild(MenuKit.Hint((_mode == LimitedMode.Draft, exact) switch
            {
                (true, false) => Loc.T($"Everyone opens a booster, takes a card and passes the rest: left, then right, then left. Then build a deck of {size} or more cards and play three Swiss rounds against the computer players at your table."),
                (true, true) => Loc.T($"Everyone opens a booster, takes a card and passes the rest: left, then right, then left. Then build a deck of {size} cards and play three Swiss rounds against the computer players at your table."),
                (false, false) => Loc.T($"Open your boosters, build a deck of {size} or more cards and play three Swiss rounds."),
                (false, true) => Loc.T($"Open your boosters, build a deck of {size} cards and play three Swiss rounds."),
            }));

            var actions = new HBoxContainer();
            actions.AddThemeConstantOverride("separation", 12);
            var start = BoardStyle.MakePrimaryButton(Loc.T("Start"), 20);
            start.CustomMinimumSize = new Vector2(200, 52);
            start.Pressed += () =>
            {
                var error = Service.Start(_mode, sources[Math.Min(_sourceIndex, sources.Count - 1)], _seatsIndex + 2, _bestOfIndex == 0 ? 1 : 3,
                    Settings.Current.PlayerNames.ElementAtOrDefault(0) ?? "Player 1");
                if (error is not null) MenuKit.Toast(this, error);
                Show();
            };
            actions.AddChild(start);
            var cube = BoardStyle.MakeButton(Loc.T("Add a cube…"), 16);
            cube.CustomMinimumSize = new Vector2(160, 52);
            cube.Pressed += () => AskCube(this, Show);
            actions.AddChild(cube);
            box.AddChild(actions);
        }
        column.AddChild(MenuKit.Card(box));
    }

    /// <summary>Asks for a cube's card list and saves it as a booster source; <paramref name="saved"/> runs once it is.</summary>
    internal static void AskCube(Control parent, Action saved)
    {
        var dialog = new AcceptDialog { Title = Loc.T("Add a cube"), OkButtonText = Loc.T("Save cube"), Size = new Vector2I(720, 600) };
        var box = new VBoxContainer();
        var name = MenuKit.TextField("", Loc.T("Cube name"));
        box.AddChild(name);
        box.AddChild(MenuKit.Hint(Loc.T("Paste the cube's card list: one \"1 Card Name\" per line (a set code and collector number choose the printing). Boosters of 15 cards are dealt from it.")));
        var text = new TextEdit { CustomMinimumSize = new Vector2(680, 420) };
        box.AddChild(text);
        dialog.AddChild(box);
        dialog.Confirmed += () =>
        {
            try
            {
                DeckList.Parse(text.Text);
                Service.SaveUserCube(name.Text.Trim().Length > 0 ? name.Text.Trim() : Loc.T("My cube"), text.Text);
                MenuKit.Toast(parent, Loc.T("Cube saved"));
                saved();
            }
            catch (FormatException e) { MenuKit.Toast(parent, e.Message); }
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        parent.AddChild(dialog);
        dialog.PopupCentered();
    }

    // ---------------------------------------------------------------- draft

    private void ShowDraft()
    {
        var draft = Session.DraftState!;
        _title.Text = draft.PassesLeft
            ? Loc.T($"Draft · pack {draft.Round + 1} of {draft.Rounds} · pick {draft.PickInRound + 1} · passing left")
            : Loc.T($"Draft · pack {draft.Round + 1} of {draft.Rounds} · pick {draft.PickInRound + 1} · passing right");
        // An online update redraws the pick screen while this player is choosing: the card they selected stays selected.
        var pickKey = $"{Session.Current!.Seed}:{draft.Round}:{draft.PickInRound}";
        if (draft.Picked || _selectedFor != pickKey) _selected = -1;
        _selectedFor = pickKey;

        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 20);
        _content.AddChild(body);

        var left = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        left.AddThemeConstantOverride("separation", 12);
        body.AddChild(left);
        left.AddChild(MenuKit.Hint(draft.Picked ? Session.Status ?? Loc.T("Waiting for the other players…")
            : Loc.T("Click a card to select it, then take it (or double-click). The other players pick at the same time.")
              + (Session.IsOnline ? " " + Loc.T("When time runs out, a card is taken for you.") : "")));
        var grid = new Control { MouseFilter = MouseFilterEnum.Pass };
        left.AddChild(MenuKit.FittedCards(grid, draft.Pack.Count + draft.PickInRound, TileSize, 10));
        var take = BoardStyle.MakePrimaryButton(Loc.T("Take card"), 20);
        take.CustomMinimumSize = new Vector2(220, 52);
        take.Disabled = true;
        take.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        left.AddChild(take);

        var nodes = new List<CardNode>();
        _rarities.Clear();
        var pack = draft.Picked ? Array.Empty<PoolCard>() : draft.Pack;
        for (int i = 0; i < pack.Count; i++)
        {
            int index = i;
            var node = Tile(FaceOf(pack[i]), grid);
            _rarities[node] = pack[i].Rarity;
            PadFocus.Reachable(node);
            nodes.Add(node);
            node.Clicked += _ =>
            {
                if (_selected == index) { Pick(index); return; } // second click on the same card takes it
                _selected = index;
                foreach (var (n, j) in nodes.Select((n, j) => (n, j))) n.SetHighlight(j == index ? CardHighlight.Selected : CardHighlight.None);
                take.Disabled = false;
            };
        }
        take.Pressed += () => { if (_selected >= 0) Pick(_selected); };
        if (_selected >= 0 && _selected < nodes.Count)
        {
            nodes[_selected].SetHighlight(CardHighlight.Selected);
            take.Disabled = false;
        }
        else _selected = -1;
        PadFocus.Prefer(nodes.FirstOrDefault());

        if (!_autoOnline && OS.GetEnvironment("ARCANUM_LIMITED").Length == 0)
            _booster.Update($"{Session.Current!.Seed}:{draft.Round}", Session.Current!.Source, firstPick: !draft.Picked && draft.PickInRound == 0, nodes);

        var right = new VBoxContainer { CustomMinimumSize = new Vector2(360, 0) };
        right.AddThemeConstantOverride("separation", 6);
        var picks = draft.Picks;
        right.AddChild(MenuKit.SectionTitle(Loc.T($"Your picks ({picks.Count})")));
        right.AddChild(PickList(picks));
        body.AddChild(MenuKit.Card(right, 14));
    }

    private void Pick(int index)
    {
        Session.Pick(index);
        Show();
    }

    /// <summary>Cards grouped by color with counts.</summary>
    private Control PickList(IReadOnlyList<PoolCard> cards)
    {
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 2);
        foreach (var (title, pile) in Piles(cards))
        {
            list.AddChild(BoardStyle.MakeLabel($"{title} ({pile.Count})", 14, BoardStyle.TextDim, bold: true));
            foreach (var card in pile)
            {
                var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Stop };
                var name = BoardStyle.MakeLabel(card.Name, 14);
                name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                name.ClipText = true;
                row.AddChild(name);
                var face = FaceOf(card);
                row.AddChild(BoardStyle.MakeCost(face.Cost, 16, 10));
                PadFocus.Shows(row, () => ShowPreviewLeftOf(face, row), () => _preview.Visible = false);
                list.AddChild(row);
            }
        }
        return Scroll(list);
    }

    // ---------------------------------------------------------------- deck building

    private void ShowBuilder(string finishLabel, Action onFinish)
    {
        var ev = Session.Current!;
        var seat = ev.Seats[Session.Seat];
        seat.Deck ??= new DeckList();
        var deck = seat.Deck;
        _title.Text = _editingDuringEvent ? Loc.T("Sideboarding") : Loc.T("Build your deck");

        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 20);
        _content.AddChild(body);

        // Left: the pool cards not in the deck, by color.
        var left = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        left.AddThemeConstantOverride("separation", 10);
        body.AddChild(left);
        left.AddChild(MenuKit.Hint(Game.BuilderHint));
        var poolBox = new VBoxContainer();
        poolBox.AddThemeConstantOverride("separation", 10);
        left.AddChild(Scroll(poolBox));

        var inDeck = deck.Main.ToList();
        var sideboard = new List<PoolCard>();
        foreach (var card in seat.Pool)
        {
            var entry = card.ToEntry();
            int i = inDeck.FindIndex(e => e.SameCard(entry.Name, entry.Set, entry.Number) && e.Count > 0);
            if (i < 0 && Game.Turned(entry.Name) is { } turned) i = inDeck.FindIndex(e => e.SameCard(turned, entry.Set, entry.Number) && e.Count > 0);
            if (i >= 0) inDeck[i] = inDeck[i] with { Count = inDeck[i].Count - 1 };
            else sideboard.Add(card);
        }
        foreach (var (title, pile) in Piles(sideboard))
        {
            poolBox.AddChild(BoardStyle.MakeLabel($"{title} ({pile.Count})", 15, BoardStyle.TextDim, bold: true));
            var flow = new HFlowContainer();
            flow.AddThemeConstantOverride("h_separation", 8);
            flow.AddThemeConstantOverride("v_separation", 8);
            poolBox.AddChild(flow);
            foreach (var card in pile)
            {
                var node = Tile(FaceOf(card), flow);
                PadFocus.Pressable(node);
                var entry = card.ToEntry();
                node.Clicked += _ =>
                {
                    DeckList.Adjust(deck.Main, entry.Name, 1, entry.Set, entry.Number);
                    DeckList.Adjust(deck.Sideboard, entry.Name, -1, entry.Set, entry.Number);
                    Session.DeckEdited();
                    Show();
                };
            }
        }

        // Right: the deck, basic lands, checks.
        var right = new VBoxContainer { CustomMinimumSize = new Vector2(420, 0) };
        right.AddThemeConstantOverride("separation", 8);
        body.AddChild(MenuKit.Card(right, 14));
        right.AddChild(MenuKit.SectionTitle(Loc.T($"Deck ({deck.Main.Sum(e => e.Count)})")));
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 2);
        var basics = Game.FreeCards(null).Select(f => f.Card.Name).ToHashSet();
        foreach (var entry in deck.Main.Where(e => !basics.Contains(e.Name)).OrderBy(e => PileOf(e.Name).Order >= CardGroup.Apart).ThenBy(e => CostOf(e.Name)).ThenBy(e => e.Name))
        {
            var face = FaceOf(entry);
            var row = new Button { Flat = true, FocusMode = FocusModeEnum.None, Alignment = HorizontalAlignment.Left };
            row.Text = $"{entry.Count}  {entry.Name}";
            row.AddThemeFontSizeOverride("font_size", 14);
            PadFocus.Shows(row, () => ShowPreviewLeftOf(face, row), () => _preview.Visible = false);
            var otherSide = Game.Turned(entry.Name);
            row.Pressed += () =>
            {
                // Out of the deck, a card lies again on the side its booster gave.
                var name = otherSide is not null && seat.Pool.All(c => c.Name != entry.Name) ? otherSide : entry.Name;
                DeckList.Adjust(deck.Main, entry.Name, -1, entry.Set, entry.Number);
                DeckList.Adjust(deck.Sideboard, name, 1, entry.Set, entry.Number);
                Session.DeckEdited();
                Show();
            };
            if (otherSide is null) { list.AddChild(row); continue; }
            var line = new HBoxContainer();
            (row.SizeFlagsHorizontal, row.ClipText) = (SizeFlags.ExpandFill, true);
            line.AddChild(row);
            var turn = BoardStyle.MakeButton(Loc.T("Turn over"), 13, compact: true);
            turn.CustomMinimumSize = new Vector2(104, 34);
            turn.TooltipText = Loc.T("Bring the card on its other side");
            turn.Pressed += () =>
            {
                DeckList.Adjust(deck.Main, entry.Name, -1, entry.Set, entry.Number);
                DeckList.Adjust(deck.Main, otherSide, 1, entry.Set, entry.Number);
                Session.DeckEdited();
                Show();
            };
            line.AddChild(turn);
            list.AddChild(line);
        }
        right.AddChild(Scroll(list));

        var free = Game.FreeCards(LimitedService.SetOf(ev.Source));
        if (free.Count > 0) right.AddChild(MenuKit.SectionTitle(Game.FreeCardsTitle));
        // A few go in a row; a game with many of them (its heroes, say) has them in lines that scroll.
        bool many = free.Count > 6;
        Container lands = many ? new HFlowContainer() : new HBoxContainer();
        foreach (var gap in new[] { "separation", "h_separation", "v_separation" }) lands.AddThemeConstantOverride(gap, 8);
        foreach (var (basic, color) in free)
        {
            var name = basic.Name;
            int count = deck.Main.Where(e => e.Name == name).Sum(e => e.Count);
            var cell = new VBoxContainer();
            var label = BoardStyle.MakeLabel($"{name}\n{count}", 13, count > 0 && many ? BoardStyle.Playable : BoardStyle.Text);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            if (many) (label.CustomMinimumSize, label.ClipText, label.TextOverrunBehavior) = (new Vector2(116, 0), true, TextServer.OverrunBehavior.TrimEllipsis);
            cell.AddChild(label);
            var buttons = new HBoxContainer { Alignment = many ? BoxContainer.AlignmentMode.Center : BoxContainer.AlignmentMode.Begin };
            foreach (var (text, delta) in new[] { ("−", -1), ("+", 1) })
            {
                var b = BoardStyle.MakeButton(text, 14, compact: true);
                b.CustomMinimumSize = new Vector2(34, 30);
                b.Disabled = delta < 0 && count == 0;
                b.Pressed += () =>
                {
                    var existing = deck.Main.FirstOrDefault(e => e.Name == name);
                    DeckList.Adjust(deck.Main, name, delta, existing?.Set ?? basic.Set, existing?.Number ?? basic.Number);
                    Session.DeckEdited();
                    Show();
                };
                buttons.AddChild(b);
            }
            cell.AddChild(buttons);
            var panel = new PanelContainer();
            panel.AddThemeStyleboxOverride("panel", BoardStyle.Box(new Color(color) with { A = 0.25f }, 6));
            panel.AddChild(cell);
            if (many && Cards.Find(name) is not null)
            {
                panel.MouseFilter = MouseFilterEnum.Pass;
                PadFocus.Shows(panel, () => ShowPreviewLeftOf(FaceOf(basic), panel), () => _preview.Visible = false);
            }
            lands.AddChild(panel);
        }
        if (many)
        {
            var scroll = Scroll(lands);
            // On a handheld screen the deck keeps most of the room.
            (scroll.CustomMinimumSize, scroll.SizeFlagsVertical) = (new Vector2(560, GetViewportRect().Size.Y < 900 ? 110 : 260), SizeFlags.Fill);
            right.AddChild(scroll);
        }
        else if (free.Count > 0) right.AddChild(lands);

        var issues = Session.Validate(seat);
        var errors = issues.Where(i => i.Severity == IssueSeverity.Error).ToList();
        var status = MenuKit.Hint(Session.Status is { } note ? note
            : errors.Count == 0 ? Loc.T("✓ Ready to play") : string.Join("\n", errors.Take(4).Select(i => "• " + Loc.Said(i.Message))));
        status.AddThemeColorOverride("font_color", errors.Count == 0 ? new Color("6fd08c") : new Color("ff8a70"));
        right.AddChild(status);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 10);
        var auto = BoardStyle.MakeButton(Loc.T("Build for me"), 16);
        auto.CustomMinimumSize = new Vector2(150, 46);
        auto.TooltipText = Game.AutoBuildHint;
        auto.Pressed += () => { seat.Deck = Session.AutoBuild(seat.Pool); Session.DeckEdited(); Show(); };
        actions.AddChild(auto);
        var clear = BoardStyle.MakeButton(Loc.T("Clear"), 16);
        clear.CustomMinimumSize = new Vector2(100, 46);
        clear.Pressed += () => { seat.Deck = new DeckList(); Session.DeckEdited(); Show(); };
        actions.AddChild(clear);
        var finish = BoardStyle.MakePrimaryButton(finishLabel, 18);
        finish.CustomMinimumSize = new Vector2(160, 46);
        finish.Disabled = errors.Count > 0;
        finish.Pressed += onFinish;
        actions.AddChild(finish);
        right.AddChild(actions);
    }

    // ---------------------------------------------------------------- rounds and standings

    private void ShowRounds()
    {
        var ev = Session.Current!;
        int human = Session.Seat;
        bool finished = ev.Stage == EventStage.Finished;
        _title.Text = finished ? Loc.T("Event results")
            : ev.IsPlayoff(ev.Rounds.Count - 1) ? LimitedService.RoundName(ev, ev.Rounds.Count - 1)
            : ev.TopCut > 1 ? Loc.T($"Round {ev.Rounds.Count} of {ev.RoundsTotal}, then the top {ev.TopCut}") : Loc.T($"Round {ev.Rounds.Count} of {ev.RoundsTotal}");
        // A big event (a regional championship's hall): only the player's matches and the playoff's are listed.
        bool big = ev.Seats.Count > BigEvent;

        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 20);
        _content.AddChild(body);

        var left = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        left.AddThemeConstantOverride("separation", 16);
        body.AddChild(left);

        var matchBox = new VBoxContainer();
        matchBox.AddThemeConstantOverride("separation", 12);
        if (ev.CurrentMatch is { } match && !finished)
        {
            int opponent = match.Opponent(human)!.Value;
            var colors = DeckColors(ev.Seats[opponent].Deck);
            matchBox.AddChild(MenuKit.SectionTitle(Loc.T($"Your match: {ev.Seats[human].Name} vs {ev.Seats[opponent].Name}") + (colors.Length > 0 ? $" ({colors})" : "")));
            matchBox.AddChild(BoardStyle.MakeLabel(Loc.T($"Games: {match.WinsOf(human)} – {match.WinsOf(opponent)}") + (match.Draws > 0 ? " (" + Loc.T($"{match.Draws} drawn") + ")" : "")
                                                 + (ev.BestOf > 1 ? " · " + Loc.T($"best of {ev.BestOf}") : ""), 16));
            // Tardiness: a game loss after the seat call, a match loss when the player doesn't show up.
            foreach (var seat in match.Late)
                matchBox.AddChild(BoardStyle.MakeLabel(seat == human ? Loc.T("You came late: a game loss.") : Loc.T($"{ev.Seats[seat].Name} came late: a game loss."), 16, BoardStyle.TextDim));
            if (match is { Waiting: true, Due: { } due })
            {
                var away = BoardStyle.MakeLabel(Loc.T($"{ev.Seats[opponent].Name} isn't at the table.") + " "
                    + (match.Late.Count == 0 ? Loc.T($"They lose a game at {(due + LimitedEvent.SeatCall).ToLocalTime():HH:mm:ss} and the match at {(due + LimitedEvent.NoShowAfter).ToLocalTime():HH:mm:ss}.")
                        : Loc.T($"They lose the match at {(due + LimitedEvent.NoShowAfter).ToLocalTime():HH:mm:ss}.")), 16, BoardStyle.ActiveBorder);
                away.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                matchBox.AddChild(away);
            }
            if (ev.Deadline(match) is { } deadline) matchBox.AddChild(RoundClock(deadline));
            else if (ev.RoundMinutes > 0 && !ev.IsPlayoff(ev.Rounds.Count - 1))
                matchBox.AddChild(BoardStyle.MakeLabel(Loc.T($"Rounds are {ev.RoundMinutes} minutes: the clock starts with your first game."), 15, BoardStyle.TextDim));
            var actions = new HBoxContainer();
            actions.AddThemeConstantOverride("separation", 12);
            int next = match.WinsA + match.WinsB + match.Draws + 1;
            if (Session.GameInProgress)
            {
                var back = BoardStyle.MakePrimaryButton(Loc.T($"Return to game {next}"), 20);
                back.CustomMinimumSize = new Vector2(240, 52);
                back.Pressed += Session.ReturnToGame;
                actions.AddChild(back);
            }
            else if (Session.WaitingForOpponent)
            {
                actions.AddChild(BoardStyle.MakeLabel(Loc.T("Ready. Waiting for your opponent…"), 16, BoardStyle.TextDim));
            }
            else
            {
                var play = BoardStyle.MakePrimaryButton(Session.IsOnline ? Loc.T($"Ready for game {next}") : Loc.T($"Play game {next}"), 20);
                play.CustomMinimumSize = new Vector2(220, 52);
                play.Pressed += () =>
                {
                    Session.PlayNext();
                    if (Session.IsOnline) Show();
                };
                actions.AddChild(play);
            }
            bool played = match.WinsA + match.WinsB + match.Draws > 0;
            if (ev.Seats[human].Registered is { } registered)
            {
                // A constructed deck changes between games only with its sideboard.
                if (played && Session.ConstructedFormat is { } format)
                {
                    var side = BoardStyle.MakeButton(Loc.T("Sideboard"), 16);
                    side.CustomMinimumSize = new Vector2(150, 52);
                    side.Disabled = Session.GameInProgress;
                    side.Pressed += () =>
                    {
                        var seat = ev.Seats[human];
                        Arcanum.UI.Career.DeckDesk.Building = Arcanum.UI.Career.DeckDesk.Sideboarding(seat.Deck ?? registered, registered, format, deck =>
                        {
                            seat.Deck = deck;
                            Session.DeckEdited();
                            App.Instance.GoTo(App.LimitedScene);
                        });
                        App.Instance.GoTo(App.DeckDeskScene);
                    };
                    actions.AddChild(side);
                }
            }
            else
            {
                var edit = BoardStyle.MakeButton(ev.BestOf > 1 && played ? Loc.T("Sideboard") : Loc.T("Edit deck"), 16);
                edit.CustomMinimumSize = new Vector2(150, 52);
                edit.Pressed += () => { _editingDuringEvent = true; Show(); };
                edit.Disabled = Session.GameInProgress;
                actions.AddChild(edit);
            }
            matchBox.AddChild(actions);
        }
        else if (!finished && ev.Dropped.Contains(human))
        {
            matchBox.AddChild(MenuKit.SectionTitle(ev.CutAfter > 0 && ev.Rounds.Count > ev.CutAfter && ev.Points(human) < ev.CutPoints
                ? Loc.T($"You didn't make the cut ({ev.CutPoints} points after round {ev.CutAfter}). The others play on.")
                : Loc.T("You're out of the event. The others play on.")));
        }
        else if (!finished)
        {
            matchBox.AddChild(MenuKit.SectionTitle(Loc.T("Your match is over. Waiting for the other matches of this round…")));
        }
        else
        {
            int place = ev.Standings().IndexOf(human) + 1;
            matchBox.AddChild(MenuKit.SectionTitle(Loc.T($"You finished {new Ordinal(place)} of {ev.Seats.Count} with {Record(ev, human)}.")));
            if (place == 1 && Celebrated.Add(ev.Seed)) Celebrate(ev, human);
            var actions = new HBoxContainer();
            actions.AddThemeConstantOverride("separation", 12);
            var save = BoardStyle.MakeButton(Loc.T("Save my deck"), 16);
            save.CustomMinimumSize = new Vector2(160, 48);
            save.Pressed += () =>
            {
                App.Instance.Decks.Save(ev.Mode == LimitedMode.Draft ? Loc.T($"{ev.Seats[human].Name}'s draft deck") : Loc.T($"{ev.Seats[human].Name}'s sealed deck"), LimitedService.Format.Id, ev.Seats[human].Deck!);
                MenuKit.Toast(this, Loc.T("Deck saved to your decks"));
            };
            actions.AddChild(save);
            var again = BoardStyle.MakePrimaryButton(Loc.T("New event"), 18);
            again.CustomMinimumSize = new Vector2(180, 48);
            again.Text = Session.IsOnline ? Loc.T("Leave event") : Loc.T("New event");
            again.Pressed += () => { Session.Abandon(); Show(); };
            actions.AddChild(again);
            matchBox.AddChild(actions);
        }
        left.AddChild(MenuKit.Card(matchBox));

        var roundsBox = new VBoxContainer();
        roundsBox.AddThemeConstantOverride("separation", 6);
        for (int r = ev.Rounds.Count - 1; r >= 0; r--)
        {
            var shown = ev.Rounds[r].Where(m => !big || ev.IsPlayoff(r) || m.Involves(human)).ToList();
            if (shown.Count == 0) continue;
            roundsBox.AddChild(BoardStyle.MakeLabel(LimitedService.RoundName(ev, r), 15, BoardStyle.TextDim, bold: true));
            foreach (var m in shown)
            {
                string text = m.SeatB is not { } b
                    ? Loc.T($"{ev.Seats[m.SeatA].Name} has a bye")
                    : $"{ev.Seats[m.SeatA].Name} {m.WinsA} – {m.WinsB} {ev.Seats[b].Name}" + (m.Done ? "" : " " + Loc.T("(in progress)"));
                roundsBox.AddChild(BoardStyle.MakeLabel(text, 14, m.Involves(human) ? BoardStyle.Playable : BoardStyle.Text));
            }
        }
        left.AddChild(Scroll(roundsBox));

        var right = new VBoxContainer { CustomMinimumSize = new Vector2(420, 0) };
        right.AddThemeConstantOverride("separation", 6);
        right.AddChild(MenuKit.SectionTitle(Loc.T("Standings")));
        int rank = 0;
        foreach (var s in ev.Standings())
        {
            // A big event: the top of the standings and the player's row.
            if (++rank > StandingsShown && s != human) continue;
            if (rank > StandingsShown) right.AddChild(BoardStyle.MakeLabel("…", 15, BoardStyle.TextDim));
            var row = new HBoxContainer();
            var name = BoardStyle.MakeLabel($"{rank}. {ev.Seats[s].Name}  {DeckColors(ev.Seats[s].Deck)}", 15, s == human ? BoardStyle.Playable : BoardStyle.Text);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(name);
            row.AddChild(BoardStyle.MakeLabel(Loc.T($"{Record(ev, s)} · {ev.Points(s)} pts"), 15, BoardStyle.TextDim));
            right.AddChild(row);
        }
        right.AddChild(new Control { CustomMinimumSize = new Vector2(0, 16) });
        if (finished) // an unfinished event is abandoned from the header, at any stage
        {
            var close = BoardStyle.MakeButton(Loc.T("Close event"), 14);
            close.Pressed += () => Ask(Loc.T("Close this event?"), () => { Session.Abandon(); Show(); });
            right.AddChild(close);
        }
        body.AddChild(MenuKit.Card(right, 14));
    }

    /// <summary>An event with more players than this lists only the player's matches and the playoff's.</summary>
    private const int BigEvent = 16;

    /// <summary>The standings' rows shown (the player's own is always shown).</summary>
    private const int StandingsShown = 32;

    /// <summary>The time left in the player's match, counting down; "Time!" once it is up.</summary>
    private static Label RoundClock(DateTime deadline)
    {
        var clock = BoardStyle.MakeLabel("", 16);
        void Tick()
        {
            var left = deadline - DateTime.UtcNow;
            clock.Text = left > TimeSpan.Zero ? Loc.T($"Round time left: {(int)left.TotalMinutes:00}:{left.Seconds:00}") : Loc.T("Time! No new game begins in this match.");
        }
        Tick();
        var timer = new Godot.Timer { WaitTime = 1, Autostart = true };
        timer.Timeout += Tick;
        clock.AddChild(timer);
        return clock;
    }

    private static string Record(LimitedEvent ev, int seat)
    {
        var matches = ev.Rounds.SelectMany(r => r).Where(m => m.Done && m.Involves(seat)).ToList();
        int wins = matches.Count(m => m.SeatB is null || m.WinsOf(seat) > m.WinsOf(m.Opponent(seat)!.Value));
        int draws = matches.Count(m => m.SeatB is not null && m.WinsOf(seat) == m.WinsOf(m.Opponent(seat)!.Value));
        return $"{wins}–{matches.Count - wins - draws}" + (draws > 0 ? $"–{draws}" : "");
    }

    private static string Ordinal(int n) => n + (n % 100 is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    private void Ask(string question, Action yes)
    {
        var dialog = new ConfirmationDialog { Title = "Arcanum", DialogText = question, Size = new Vector2I(460, 160) };
        dialog.Confirmed += () => { yes(); dialog.QueueFree(); };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered();
    }
}
