// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Decks;
using Arcanum.Data.Play;
using Arcanum.Games;
using Arcanum.Games.Table;
using Arcanum.UI.Menu;
using MatchSetup = Arcanum.Games.MatchSetup;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// The board of every game that describes its table (<see cref="ITableGame"/>): it knows no rules, only what a
/// <see cref="TableView"/> says. Each of the two players has a half: the piles, the name and the score at the left, then
/// the cards in play, and the hand at the edge. What happens between them goes from left to right in the middle, and what
/// waits to resolve is at the right. Every redraw places each card where the view says it is, and a card already on the
/// table slides there.
/// </summary>
public partial class TableBoard : BoardScreen
{
    public const string Scene = "res://scenes/game_board/TableBoard.tscn";

    /// <summary>A match for the next board, of a game that needn't be the one chosen in the menu; null: the chosen game's.</summary>
    public static (ITableGame Game, IGameContent Content, MatchSetup Setup)? Next { get; set; }

    private sealed class SideParts
    {
        public readonly TableMat Mat = new();
        public readonly Panel Shade = MakeShade();
        public readonly Label Name = BoardStyle.MakeTitle("", 22);
        /// <summary>Between the name and the score.</summary>
        public readonly FadeDivider Rule = new() { MouseFilter = MouseFilterEnum.Ignore };
        public readonly Label Score = BoardStyle.MakeTitle("", 48, BoardStyle.Playable);
        public readonly Label Points = BoardStyle.MakeLabel("", 15);
        public readonly Label Note = BoardStyle.MakeLabel("", 14, BoardStyle.TextDim); // who plays, when they dropped
        public readonly Dictionary<string, ZonePile> Piles = new();
        public readonly Dictionary<string, Button> Asides = new();
        /// <summary>Where cards come from the first time they are seen.</summary>
        public Rect2 Source;
    }

    /// <summary>Behind what is written over the playmats, whose pictures can be of any color.</summary>
    private static Panel MakeShade()
    {
        var shade = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        shade.AddThemeStyleboxOverride("panel", BoardStyle.Box(new Color(0.06f, 0.06f, 0.07f, 0.78f), 10, BoardStyle.PanelBorder, 1));
        return shade;
    }

    private readonly Panel _momentShade = MakeShade(), _stackShade = MakeShade();
    private readonly SideParts[] _sides = { new(), new() };
    private readonly Label _moment = BoardStyle.MakeTitle("", 20), _note = BoardStyle.MakeLabel("", 17);
    private readonly StackView _stack = new();
    private readonly CardsViewer _viewer = new();
    private readonly TurnChime _chime = new();

    /// <summary>The cards on the table, by id; those nobody may see have negative ones.</summary>
    private readonly Dictionary<int, CardNode> _cards = new();

    /// <summary>What is chosen by a card's node although it isn't it: a weapon's attack, equal tokens in a heap.</summary>
    private readonly Dictionary<int, int> _nodeOf = new();
    private readonly List<CardNode> _hiddenHand = new();
    private ITableGame _game = null!;
    private IGameContent _content = null!;
    private ITable _table = null!;
    private MatchSetup? _setup;
    private ITableSession? _session;

    /// <summary>The table as it was last drawn.</summary>
    private TableView _view = new();

    /// <summary>What is picked so far for the open question, in order.</summary>
    private readonly List<int> _picked = new();
    private object? _shownQuestion, _panelQuestion;

    /// <summary>The card whose several uses are being chosen from.</summary>
    private int _uses = -1;
    private int _number;
    private string _search = "";

    /// <summary>ARCANUM_AUTOPLAY: the computer answers for the person too (test runs).</summary>
    private static readonly bool Autoplay = OS.GetEnvironment("ARCANUM_AUTOPLAY") == "1";

    protected override IMatchSession? Match => _session;
    protected override Control? OpenPanel => _viewer.Visible ? _viewer : null;
    protected override bool WritesCardText => !_table.PicturesSayAll;

    /// <summary>At the side where the card isn't: what is fought over is at the left.</summary>
    protected override Vector2 PreviewPlace(CardNode node)
    {
        float x = node.GetGlobalRect().GetCenter().X;
        // On a small screen the questions' panel is high: beside it.
        float right = _compact ? Size.X * 0.735f : Size.X - 78 - 16;
        return x < right - BoardStyle.PreviewSize.X - 60 && x < Size.X * 0.55f ? new Vector2(right - BoardStyle.PreviewSize.X, 14) : new Vector2(16, (Size.Y - BoardStyle.PreviewSize.Y) / 2);
    }

    protected override bool LooksAtCards => _viewer.Visible;

    public override async void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var next = Next;
        Next = null;
        (_game, _setup) = next is { } own ? (own.Game, own.Setup) : ((ITableGame)App.Game, App.Instance.PendingSetup);
        BuildTable();
        BuildAnnouncer();
        AddChild(_chime);
        BuildCorner();
        BuildActionPanelFrame();
        BuildLog();
        BuildPreview();
        BuildGameOver();
        BuildMenu();
        UpdateLogBadge();
        Resized += () => { if (_session is not null) Refresh(); };
        if (next is null && (!await App.Instance.ContentReady || !IsInsideTree())) return;
        _content = next?.Content ?? App.Instance.Play!;
        _table = _game.Table(_content);
        if (next is null && App.Instance.Online.Session is TableOnlineSession online)
        {
            FollowHost(online);
            Begin(online);
            ShowSeats();
            return;
        }
        // ARCANUM_SEED makes the first match reproducible (testing, screenshots).
        Begin(ulong.TryParse(OS.GetEnvironment("ARCANUM_SEED"), out var seed) ? seed : _setup?.Seed ?? (ulong)Random.Shared.NextInt64());
    }

    private void BuildTable()
    {
        AddChild(new ColorRect { Color = BoardStyle.Background, MouseFilter = MouseFilterEnum.Ignore, AnchorRight = 1, AnchorBottom = 1 });
        foreach (var side in _sides)
        {
            side.Note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            side.Name.ClipText = true;
            side.Score.VerticalAlignment = side.Points.VerticalAlignment = VerticalAlignment.Center;
            foreach (var part in new Control[] { side.Mat, side.Shade, side.Note, side.Name, side.Rule, side.Score, side.Points }) AddChild(part);
        }
        AddChild(_momentShade);
        AddChild(_moment);
        _note.HorizontalAlignment = HorizontalAlignment.Left;
        AddChild(_note);
        _stackShade.ZIndex = BoardStyle.Z.Stack - 1;
        AddChild(_stackShade);
        _stack.ZIndex = BoardStyle.Z.Stack;
        _stack.CardHoverStarted += HoverStarted;
        _stack.CardHoverEnded += HoverEnded;
        _stack.ItemClicked += i => { if (_view.Stack.ElementAtOrDefault(i) is { } item) Pick(item.Card.Id); };
        AddChild(_stack);
        _arrows.ZIndex = BoardStyle.Z.Arrows;
        AddChild(_arrows);
        _viewer.CardHoverStarted += ShowPreview;
        _viewer.CardHoverEnded += HoverEnded;
        _viewer.CardClicked += node => Pick(node.Id);
        AddChild(_viewer);
        ReturnToQuestion(_viewer);
    }

    /// <summary>Under everything that moves over the table.</summary>
    private void AddToTable(Control part)
    {
        AddChild(part);
        MoveChild(part, _momentShade.GetIndex());
    }

    private ZonePile PileOf(int seat, TableZone zone)
    {
        if (_sides[seat].Piles.TryGetValue(zone.Id, out var known)) return known;
        var pile = _sides[seat].Piles[zone.Id] = new ZonePile(zone.Title);
        pile.CardHoverStarted += HoverStarted;
        pile.CardHoverEnded += HoverEnded;
        pile.CardClicked += _ => ShowZone(seat, zone.Id);
        AddToTable(pile);
        return pile;
    }

    private Button AsideOf(int seat, TableZone zone)
    {
        if (_sides[seat].Asides.TryGetValue(zone.Id, out var known)) return known;
        var button = _sides[seat].Asides[zone.Id] = BoardStyle.MakeButton("", 14, compact: true);
        button.Pressed += () => ShowZone(seat, zone.Id);
        AddToTable(button);
        return button;
    }

    // ---------------------------------------------------------------- the match

    protected override void NewGame() => Begin((ulong)Random.Shared.NextInt64());

    protected override bool CanStartNewGame => Hosted is null;

    /// <summary>A match on this device: the one the play screen set up, or the first two ready decks against each other.</summary>
    private void Begin(ulong seed)
    {
        _setup ??= _content.Setup(new MatchOrder(_content.Formats[0], seed,
            new[] { new MatchSeat(Settings.PlayerName, SeatKind.Person), new MatchSeat(Loc.T("Computer"), SeatKind.Computer) }, ReadyDecks().Select(DeckList.Parse).ToList()));
        Begin(new TableSession(_game, _table, _setup with { Seed = seed }));
    }

    private IEnumerable<string> ReadyDecks()
    {
        // ARCANUM_DECKS=<name>,<name>: other decks of the module, or files (testing).
        if (OS.GetEnvironment("ARCANUM_DECKS") is { Length: > 0 } asked) return asked.Split(',').Select(n => File.Exists(n) ? File.ReadAllText(n) : App.Instance.Module!.ReadDeck(n));
        if (_content.ReadyDecks.Count >= 2) return _content.ReadyDecks.Take(2).Select(d => d.Text);
        var module = App.Instance.Module!;
        return module.DeckNames().Take(2).Select(module.ReadDeck);
    }

    private void Begin(ITableSession session)
    {
        _session?.Leave();
        _announcer.Clear();
        _gameOver.Visible = false;
        _viewer.Visible = false;
        ClearLog();
        _session = session;
        _resultShown = false;
        session.Presentation = PresentationAsync;
        for (int seat = 0; seat < 2; seat++)
        {
            _sides[seat].Mat.Turned = seat != session.Seat; // whoever sits here is at the bottom
            _sides[seat].Mat.SetStyle(Settings.Current.Playmats.ElementAtOrDefault(seat == session.Seat ? 0 : 1) ?? "grid");
        }
        session.Changed += () => { if (_session == session && IsInsideTree()) Refresh(); };
        session.Happened += e => { if (_session == session && IsInsideTree()) OnHappened(e); };
        session.Failed += e =>
        {
            GD.PushError(e.ToString());
            if (_session == session && IsInsideTree()) MenuKit.Toast(this, Loc.T("The game stopped because of an error."));
        };
        session.Start();
    }

    protected override void Undo()
    {
        if (_session is not { CanUndo: true } session || InEvent) return;
        ClearLog();
        session.Undo();
    }

    protected override string SeatName(int seat) => _view.Sides.ElementAtOrDefault(seat)?.Name ?? "";

    private readonly string?[] _seatNotes = new string?[2];
    protected override void ShowSeatNote(int seat, string? note) => _seatNotes[seat] = note;

    private string TurnName(int seat) => seat == _session!.Seat ? Loc.T("Your turn") : Loc.T($"{SeatName(seat)}'s turn");

    private TableView Described() => _table.Describe(new TableMoment(_session!.View, _session.Question, _session.Seat, _picked));

    // ---------------------------------------------------------------- what happened

    private void OnHappened(object happened)
    {
        if (_table.Tell(happened, _session!.View, _session.Seat) is not { } news)
        {
            if (!_session.IsReplaying) Refresh();
            return;
        }
        if (news.TurnOf is { } began)
        {
            _view = Described();
            Log($"\n[b]{(_view.TurnName.Length > 0 ? $"{_view.TurnName}: {SeatName(began)}" : Loc.T($"Turn {_view.Turn}: {SeatName(began)}"))}[/b]");
            if (_session.IsReplaying) return;
            Refresh();
            _announcer.Enqueue(new Announcer.Announcement(TurnName(began), null, 1.1,
                Turn: new Announcer.TurnInfo(_view.TurnName.Length > 0 ? _view.TurnName : Loc.T($"Turn {_view.Turn}"), BoardStyle.PlayerColor(began)), OnShown: began == _session.Seat ? _chime.Chime : null));
            return;
        }
        if (news.Line is { } line)
        {
            Log(line(c => LogLink(TableFaces.Of(c), c.Name)));
            if (Autoplay && !_session.IsReplaying) GD.Print($"T{_view.Turn} {line(c => c.Name)}");
        }
        if (_session.IsReplaying) return;
        Refresh();
        if (news.Change != 0 && PlaceOf(news.At) is { } changed)
            FloatChange(null, news.Change, changed.GetGlobalRect().GetCenter(), news.Change < 0 ? BoardStyle.Attacking : new Color("6fd08c"), 60);
        if (news.Seconds > 0) Hold(news.Seconds);
        if (news.Said.Length == 0) return;
        var color = ColorOf(news.AimKind);
        _announcer.Enqueue(new Announcer.Announcement(news.Said, news.Card is { } card ? TableFaces.Of(card) : null, Seconds(news.Said),
            news.Aims.Count == 0 ? null : from => news.Aims.Select(PlaceOf).OfType<Control>().Select(to => new ArrowLayer.Arrow(from, to, color)).ToList()));
    }

    /// <summary>Long texts stay longer.</summary>
    private static double Seconds(string text) => Math.Clamp(1.1 + text.Length * 0.018, 1.5, 4.5);

    private static Color ColorOf(TableArrowKind kind) => kind == TableArrowKind.Attack ? BoardStyle.Attacking : BoardStyle.Targeting;

    // ---------------------------------------------------------------- drawing

    private double _sizeCheck;
    private bool _resultShown;

    public override void _Process(double delta)
    {
        base._Process(delta);
        TickSeats();
        if (_session is null) return;
        // The last blow is shown before the result, and nothing else happens after it.
        if (!_resultShown && _view.Winners is not null && !IsPresenting) Refresh();
        // The compact board can be turned on in the settings, or by the screen becoming small.
        _sizeCheck -= delta;
        if (_sizeCheck > 0) return;
        _sizeCheck = 0.5;
        if (Settings.CompactBoard != _compact) Refresh();
    }

    protected override void Refresh()
    {
        if (_session is null) return;
        _compact = Settings.CompactBoard;
        var question = _session.Question;
        bool asked = !ReferenceEquals(question, _shownQuestion);
        if (asked)
        {
            _shownQuestion = question;
            _picked.Clear();
            _uses = -1;
            _search = "";
            if (_viewerAsks) _viewer.Close();
            _viewerAsks = false;
            if (Autoplay && question is not null)
            {
                // Later: the match goes on from the answer at once, and this is still its question being shown.
                var session = _session;
                Callable.From(() => session.Answer(_table.Computer(session.View, question))).CallDeferred();
            }
        }
        _view = Described();
        if (asked && _view.Ask?.Amount is { } amount) _number = amount.Start ?? amount.Max;
        _turnNumber.Text = $"{Math.Max(1, _view.Turn)}";
        _undoButton.Disabled = !_session.CanUndo || InEvent; // no take-backs in event games
        DrawTable();
        DrawQuestion(question);
        if (_view.Winners is { } winners && !IsPresenting)
        {
            _resultShown = true;
            int? winner = winners.Count == 1 ? winners[0] : null;
            ReportWinner(winner);
            if (Autoplay && InEvent) GetTree().CreateTimer(2).Timeout += BackToEvent;
            ShowGameOver((winner is not { } won ? Loc.T("The game is a draw") : won == _session.Seat ? Loc.T("You win") : Loc.T($"{SeatName(won)} wins")) + (_view.Ending.Length > 0 ? "\n" + _view.Ending : ""));
        }
    }

    private static Vector2 CardSize(float height) => new Vector2(height * BoardStyle.HandCardSize.X / BoardStyle.HandCardSize.Y, height).Round();

    /// <summary>A card to place in a row.</summary>
    /// <param name="Heap">How many equal ones it stands for.</param>
    private sealed record Placed(int Id, TableCard Card, int Heap = 1);

    /// <summary>Everything is placed by fractions of the screen, so one layout does for a monitor and for a handheld screen.</summary>
    private void DrawTable()
    {
        float w = Size.X, h = Size.Y, pad = h * 0.012f, corner = 78, label = 22;
        var pile = CardSize(h * 0.135f);
        float left = 5 * pad + 2 * pile.X + 2 * pad, right = w - corner;
        var seen = new HashSet<int>();
        _nodeOf.Clear();
        // What is between the players is drawn there, not where it was.
        var fighting = _view.Middle.SelectMany(g => g.Against.Append(g.Lead)).Select(c => c.Id).Where(id => id >= 0).ToHashSet();
        var choices = _view.Ask?.Cards.Select(c => c.Card).ToHashSet() ?? new HashSet<int>();

        if (_view.Lanes.Count > 0) DrawLanes(choices, seen);
        else for (int seat = 0; seat < 2; seat++)
        {
            var side = _sides[seat];
            var player = _view.Sides[seat];
            bool own = seat == _session!.Seat;
            float edge = own ? h / 2 : 0;
            side.Mat.Position = new Vector2(pad, own ? h / 2 + pad / 2 : pad);
            side.Mat.Size = new Vector2(right - pad, h / 2 - 1.5f * pad);

            // Name, score and counters over the piles, on both sides.
            side.Shade.Position = new Vector2(1.7f * pad, side.Mat.Position.Y + 0.7f * pad);
            side.Shade.Size = new Vector2(left - 2.8f * pad, side.Mat.Size.Y - 1.4f * pad);
            float x = 2.5f * pad, column = left - 4.5f * pad, top = edge + 1.6f * pad;
            side.Name.Text = player.Name;
            side.Name.AddThemeFontSizeOverride("font_size", (int)(h * 0.024f));
            side.Name.AddThemeColorOverride("font_color", _view.Active == seat ? BoardStyle.ActiveBorder : BoardStyle.Text);
            side.Name.Position = new Vector2(x, top);
            side.Name.Size = new Vector2(column, h * 0.03f);
            side.Rule.Position = new Vector2(x, top + h * 0.037f);
            side.Rule.Size = new Vector2(column, Math.Max(1.5f, h * 0.0017f));
            side.Score.Text = player.Score;
            side.Score.TooltipText = player.ScoreName;
            side.Score.AddThemeFontSizeOverride("font_size", (int)(h * 0.055f));
            Center(side.Score, new Rect2(x, top + h * 0.047f, column * 0.38f, h * 0.05f));
            side.Points.Text = string.Join("\n", player.Counters);
            side.Points.AddThemeFontSizeOverride("font_size", (int)Math.Max(12, h * 0.0155f));
            Center(side.Points, new Rect2(x + column * 0.4f, top + h * 0.047f, column * 0.6f, h * 0.05f));
            side.Note.Text = _seatNotes[seat] ?? "";
            side.Note.Position = new Vector2(left, own ? h * 0.735f : h * 0.255f);
            side.Note.Size = new Vector2((right - left) * 0.5f, 0);

            float first = top + h * 0.11f + label;
            int piles = 0;
            foreach (var zone in player.Zones.Where(z => z.Place == TablePlace.Piles))
            {
                var node = PileOf(seat, zone);
                node.SetCardSize(pile);
                node.Position = new Vector2(x + piles % 2 * (pile.X + 1.5f * pad), first + piles / 2 * (pile.Y + label + 4));
                if (piles++ == 0) side.Source = new Rect2(node.Position, pile);
                FillPile(node, zone, choices);
            }

            var arena = CardSize(h * 0.158f);
            float rowTop = own ? h * 0.566f : h * 0.075f, rowRight = own ? HandRight(right) : right - StackWidth;
            int unseen = 0;
            Placed Numbered(TableCard card) => new(card.Id >= 0 ? card.Id : -1000 * (seat + 1) - unseen++, card);
            var row = player.Zones.Where(z => z.Place == TablePlace.Front)
                .SelectMany(z => z.Cards.Where(c => c.Id < 0 || !fighting.Contains(c.Id)) is var cards && z.Gathers ? Heaps(cards.ToList(), choices) : cards.Select(Numbered)).ToList();
            DrawField(row, arena, rowTop, left, rowRight, seat, seen);

            float aside = left;
            foreach (var zone in player.Zones.Where(z => z.Place == TablePlace.Aside))
            {
                var button = AsideOf(seat, zone);
                int count = Math.Max(zone.Count, zone.Cards.Count);
                button.Visible = count > 0;
                button.Text = $"{zone.Title} ({count})";
                button.Size = new Vector2(arena.X, 28);
                button.Position = new Vector2(aside, rowTop + arena.Y + 4);
                if (count > 0) aside += Math.Max(arena.X, button.GetCombinedMinimumSize().X) + 8;
            }

            var hand = player.Zones.Where(z => z.Place == TablePlace.Hand).ToList();
            var held = hand.SelectMany(z => z.Cards).ToList();
            if (held.Count > 0 || own) DrawRow(held.Select(Numbered).ToList(), CardSize(h * 0.215f), h - 1.8f * pad - h * 0.215f, left, HandRight(right), seat, seen);
            if (!own) DrawHiddenHand(held.Count > 0 ? 0 : hand.Sum(z => z.Count), CardSize(h * 0.17f), left, right - StackWidth);
        }

        if (_view.Lanes.Count == 0) DrawMiddle(left, DrawShared(left, seen), right, seen);
        DrawStack(choices, right);

        foreach (var (id, node) in _cards.Where(c => !seen.Contains(c.Key)).ToList())
        {
            _cards.Remove(id);
            HidePreview(node);
            node.QueueFree();
        }
        foreach (int id in choices) if (OnTable(id) is { } node) node.SetHighlight(_picked.Contains(id) ? CardHighlight.Selected : CardHighlight.Playable);
        if (_uses >= 0) OnTable(_uses)?.SetHighlight(CardHighlight.Selected);
        _arrows.SetArrows(_view.Arrows.Select(a => (From: PlaceOf(a.From), To: PlaceOf(a.To), a.Kind)).Where(a => a.From is not null && a.To is not null)
            .Select(a => new ArrowLayer.Arrow(a.From!, a.To, ColorOf(a.Kind))).ToList());
    }

    private static void FillPile(ZonePile node, TableZone zone, HashSet<int> choices)
    {
        int count = Math.Max(zone.Count, zone.Cards.Count);
        node.Refresh(count, zone.Cards.Count > 0 ? TableFaces.Of(zone.Cards[^1]) : count > 0 ? TableFaces.Of(TableCard.Hidden) : null);
        if (zone.Cards.Count > 0) PadFocus.Reachable(node.TopCard);
        // A pile with something to use or choose in it shines.
        if (zone.Cards.Any(c => choices.Contains(c.Id))) node.TopCard.SetHighlight(CardHighlight.Playable);
    }

    /// <summary>Puts a label's text in the middle of a place's height: a font's lines are taller than its letters.</summary>
    private static void Center(Label label, Rect2 place)
    {
        float height = label.GetCombinedMinimumSize().Y;
        label.Size = new Vector2(place.Size.X, height);
        label.Position = new Vector2(place.Position.X, place.Position.Y + (place.Size.Y - height) / 2);
    }

    /// <summary>The room at the right for what waits to resolve.</summary>
    private float StackWidth => _stack.Visible ? 290 : 0;

    /// <summary>Where the hand ends: on the compact board the question panel stands on the bottom edge, at its right.</summary>
    private float HandRight(float right) => _compact ? right - Size.X * 0.27f : right - Size.X * 0.2f;

    /// <summary>Equal cards are one with their number, unless one of them can be chosen apart from the others.</summary>
    private IEnumerable<Placed> Heaps(IReadOnlyList<TableCard> cards, HashSet<int> choices)
    {
        foreach (var heap in cards.GroupBy(c => (c.Name, c.Number, c.Caption, Counters: string.Join("\n", c.Counters), Marks: string.Join("\n", c.Marks))))
        {
            var usable = heap.Where(c => choices.Contains(c.Id)).ToList();
            // Only what is asked one at a time can be told by the first of them.
            if (heap.Count() > 1 && usable.Count > 1 && _view.Ask is { Max: > 1 } ask && ask.Cards.All(c => c.Uses.Count == 0))
            {
                foreach (var c in heap) yield return new Placed(c.Id, c);
                continue;
            }
            var shown = usable.FirstOrDefault() ?? heap.First();
            foreach (var c in heap) if (c.Id != shown.Id) _nodeOf[c.Id] = shown.Id;
            yield return new Placed(shown.Id, shown, heap.Count());
        }
    }

    /// <summary>What is nobody's lies over the line between the players, at its left end.</summary>
    /// <returns>Where the rest of the middle begins.</returns>
    private float DrawShared(float left, HashSet<int> seen)
    {
        var size = CardSize(Size.Y * 0.158f);
        for (int i = 0; i < _view.Shared.Count; i++)
        {
            var card = _view.Shared[i];
            Place(card.Id >= 0 ? card.Id : -4000 - i, card, new Vector2(left + i * (size.X + 8), Size.Y * 0.39f), size, _session!.Seat, seen).ZIndex = i;
        }
        return left + _view.Shared.Count * (size.X + 8) + (_view.Shared.Count > 0 ? 16 : 0);
    }

    /// <summary>What happens between the players: each card with the ones against it half behind it; what is happening now is bigger.</summary>
    private void DrawMiddle(float left, float from, float right, HashSet<int> seen)
    {
        float h = Size.Y, top = h * 0.297f;
        DrawMoment(left, h * 0.253f);

        const float behind = 0.52f;
        Vector2 big = CardSize(h * 0.228f), small = CardSize(h * 0.17f);
        float Width(TableGroup group) => (group.Active ? big : small).X * (1 + behind * group.Against.Count) + 14;
        float room = right - StackWidth - from, wanted = _view.Middle.Sum(Width), k = wanted > room ? room / wanted : 1, x = from;
        int unseen = 0;
        foreach (var group in _view.Middle)
        {
            var size = group.Active ? big : small;
            float y = top + (big.Y - size.Y) / 2;
            var node = Place(group.Lead.Id >= 0 ? group.Lead.Id : -3000 - unseen++, group.Lead, new Vector2(x, y), size, group.Seat, seen);
            node.ZIndex = 20;
            for (int i = 0; i < group.Against.Count; i++)
            {
                var against = group.Against[i];
                Place(against.Id >= 0 ? against.Id : -3000 - unseen++, against, new Vector2(x + size.X * (1 + behind * i) * k + 4, y + size.Y * 0.06f), size * 0.94f, 1 - group.Seat, seen).ZIndex = 21 + i;
            }
            x += Width(group) * k;
        }
    }

    /// <summary>Whose turn it is, which part of it, and the note beside it.</summary>
    private void DrawMoment(float left, float y)
    {
        float h = Size.Y;
        string turn = _view.Active >= 0 ? TurnName(_view.Active) : "";
        _moment.Text = string.Join(" · ", new[] { turn, _view.Moment }.Where(t => t.Length > 0));
        _moment.AddThemeFontSizeOverride("font_size", (int)(h * 0.02f));
        _note.Visible = _view.Note.Length > 0;
        _note.AddThemeFontSizeOverride("font_size", (int)Math.Max(13, h * 0.0185f));
        _note.Text = _view.Note;

        float said = _moment.GetCombinedMinimumSize().X, noted = _note.Visible ? _note.GetCombinedMinimumSize().X + 24 : 0;
        var line = new Rect2(left, y, said, h * 0.032f);
        Center(_moment, line);
        Center(_note, line with { Position = line.Position + new Vector2(said + 24, 0) });
        _momentShade.Visible = _moment.Text.Length > 0 || _note.Visible;
        _momentShade.Position = line.Position - new Vector2(10, 0);
        _momentShade.Size = new Vector2(said + noted + 20, line.Size.Y);
    }

    private void DrawStack(HashSet<int> choices, float right)
    {
        var stack = _view.Stack;
        _stack.Position = new Vector2(right - 290 + 14, Size.Y * 0.075f);
        _stack.Refresh(Loc.T($"Stack ({stack.Count})"), stack.Select(i => new StackView.Item(TableFaces.Of(i.Card), i.Text.Length > 0 ? i.Text : null)).ToList(),
            (a, b) => stack[a].Gathers && stack[b].Gathers && stack[a].Card.Name == stack[b].Card.Name && stack[a].Text == stack[b].Text && !choices.Contains(stack[a].Card.Id) && !choices.Contains(stack[b].Card.Id));
        _stackShade.Visible = _stack.Visible;
        _stackShade.Position = _stack.Position - new Vector2(10, 30);
        _stackShade.Size = new Vector2(290, _stack.GetChildren().OfType<ScrollContainer>().First().Size.Y + 20);
        for (int i = 0; i < stack.Count; i++)
            _stack.NodeAt(i)?.SetHighlight(_picked.Contains(stack[i].Card.Id) ? CardHighlight.Selected : choices.Contains(stack[i].Card.Id) ? CardHighlight.Playable : CardHighlight.None);
    }

    /// <summary>What a spot is seen by: the card, on the table or on the stack, or the player's score; null when it isn't in sight.</summary>
    private Control? PlaceOf(TableSpot spot) => spot.Card >= 0 && NodeOf(spot.Card) is { } node ? node : _sides.ElementAtOrDefault(spot.Seat)?.Score;

    private Control? NodeOf(int id)
    {
        if (OnTable(id) is { } node) return node;
        for (int i = 0; i < _view.Stack.Count; i++) if (_view.Stack[i].Card.Id == id) return _stack.NodeAt(i);
        return null;
    }

    private CardNode? OnTable(int id) => _cards.GetValueOrDefault(id) ?? LaneCard(id) ?? (_nodeOf.TryGetValue(id, out int other) ? _cards.GetValueOrDefault(other) : null);

    /// <summary>
    /// The cards in play, side by side so none hides the numbers on another: when they don't fit they are drawn smaller, in one line
    /// or two, whichever leaves them bigger. Only when they would be too small to tell apart do they go over each other.
    /// </summary>
    private void DrawField(IReadOnlyList<Placed> cards, Vector2 size, float y, float left, float right, int seat, HashSet<int> seen)
    {
        const float gap = 8, between = 6, smallest = 0.4f;
        float Fits(int inLine) => ((right - left + gap) / Math.Max(1, inLine) - gap) / size.X;
        int half = (cards.Count + 1) / 2;
        float one = Math.Min(1, Fits(cards.Count)), two = Math.Min((size.Y - between) / 2 / size.Y, Fits(half));
        if (one >= two)
        {
            var whole = size * Math.Max(one, smallest);
            DrawRow(cards, whole, y + (size.Y - whole.Y) / 2, left, right, seat, seen);
            return;
        }
        var small = size * Math.Max(two, smallest);
        float top = y + (size.Y - between - 2 * small.Y) / 2;
        DrawRow(cards.Take(half).ToList(), small, top, left, right, seat, seen);
        DrawRow(cards.Skip(half).ToList(), small, top + small.Y + between, left, right, seat, seen);
    }

    /// <summary>A row of cards from the left, closer together when they don't fit.</summary>
    /// <param name="fromRight">From the right edge instead.</param>
    private void DrawRow(IReadOnlyList<Placed> cards, Vector2 size, float y, float left, float right, int seat, HashSet<int> seen, bool fromRight = false)
    {
        float step = Math.Min(size.X + 8, cards.Count > 1 ? (right - left - size.X) / (cards.Count - 1) : 0);
        for (int i = 0; i < cards.Count; i++)
        {
            var node = Place(cards[i].Id, cards[i].Card, new Vector2(fromRight ? right - size.X - i * step : left + i * step, y), size, seat, seen);
            node.ZIndex = fromRight ? cards.Count - i : i;
            node.SetStack(cards[i].Heap, behind: false);
        }
    }

    private CardNode Place(int id, TableCard card, Vector2 position, Vector2 size, int seat, HashSet<int> seen)
    {
        seen.Add(id);
        foreach (int other in card.AlsoIds) _nodeOf[other] = id;
        if (!_cards.TryGetValue(id, out var node))
        {
            node = _cards[id] = new CardNode { Position = _sides[seat].Source.Position, Size = _sides[seat].Source.Size };
            node.Clicked += n => Pick(n.Id);
            node.HoverStarted += HoverStarted;
            node.HoverEnded += HoverEnded;
            PadFocus.Reachable(node); // a controller's arrows reach it
            AddChild(node);
            MoveChild(node, _stackShade.GetIndex());
        }
        node.Setup(TableFaces.Of(card, id), showCostPips: false);
        node.SetHighlight(card.Attacking ? CardHighlight.Attacking : CardHighlight.None);
        node.SetCaption(CaptionOf(id) ?? (card.Caption.Length > 0 ? card.Caption : null));
        if (node.TargetPosition == position && node.TargetSize == size) return node;
        (node.TargetPosition, node.TargetSize) = (position, size);
        node.LayoutTween?.Kill(); // the newest place wins
        var tween = node.LayoutTween = node.CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(node, "position", position, 0.22f * BoardStyle.AnimationScale);
        tween.TweenProperty(node, "size", size, 0.22f * BoardStyle.AnimationScale);
        tween.Chain().TweenCallback(Callable.From(() => { if (_session is not null) Refresh(); })); // captions and tags over the card's new size
        return node;
    }

    /// <summary>The opponent's hand: as many card backs as cards, half off the screen.</summary>
    private void DrawHiddenHand(int count, Vector2 size, float left, float right)
    {
        while (_hiddenHand.Count < count)
        {
            var back = new CardNode { MouseFilter = MouseFilterEnum.Ignore };
            _hiddenHand.Add(back);
            AddChild(back);
            MoveChild(back, _sides[1].Mat.GetIndex() + 1);
        }
        for (int i = 0; i < _hiddenHand.Count; i++)
        {
            var back = _hiddenHand[i];
            back.Visible = i < count;
            back.Size = size;
            back.Position = new Vector2(left + i * Math.Min(size.X * 0.55f, (right - left - size.X) / Math.Max(1, count - 1)), size.Y * -0.66f);
            back.BackUpsideDown = true;
            back.Setup(TableFaces.Of(TableCard.Hidden, -2 - i), showCostPips: false);
        }
    }

    // ---------------------------------------------------------------- the question

    /// <summary>What a card counts for in the open question, written over it.</summary>
    private string? CaptionOf(int card) => _view.Ask is not { } ask ? null
        : ask.Ordered && _picked.IndexOf(card) is >= 0 and var at ? $"{at + 1}"
        : ask.Cards.FirstOrDefault(c => c.Card == card) is { Caption: { Length: > 0 } worth } ? worth : null;

    /// <summary>A card was clicked: it is used, or picked, or let go.</summary>
    private void Pick(int id)
    {
        if (_session?.Question is null || _view.Ask is not { Look: false } ask) return;
        // A node stands for what is chosen by it.
        var choice = ask.Cards.FirstOrDefault(c => c.Card == id) ?? ask.Cards.FirstOrDefault(c => _nodeOf.TryGetValue(c.Card, out int node) && node == id);
        if (choice is null) return;
        id = choice.Card;
        if (choice.Uses.Count == 1)
        {
            Answer(choice.Uses[0].Answer);
            return;
        }
        if (choice.Uses.Count > 1) _uses = _uses == id ? -1 : id;
        else if (ask is { Min: 1, Max: 1 })
        {
            Answer(new[] { id });
            return;
        }
        else if (!_picked.Remove(id))
        {
            // One more than fit takes the place of the last one.
            if (_picked.Count >= ask.Max && ask.Max > 0) _picked.RemoveAt(_picked.Count - 1);
            _picked.Add(id);
        }
        Refresh();
    }

    private void Answer(IReadOnlyList<int> answer, int? settles = null)
    {
        _actionPanel.Visible = false; // until the next question
        if (_viewerAsks) _viewer.Close();
        _viewerAsks = false;
        _session!.Answer(answer, settles);
    }

    /// <summary>The viewer shows the cards of the question, not a pile the player opened.</summary>
    private bool _viewerAsks;

    private void DrawQuestion(object? question)
    {
        bool opening = !ReferenceEquals(question, _panelQuestion);
        _panelQuestion = question;
        foreach (var child in _actionButtons.GetChildren()) child.QueueFree();
        foreach (var child in _actionExtra.GetChildren()) child.QueueFree();
        _primaryAction = null;
        _actionCard.Visible = false;
        _panelRichTexts.Clear();
        _panelAway = question is not null && IsPanelAway(question);
        _actionPanel.Visible = question is not null && _view.Ask is not null && !_panelAway;
        if (question is null || _view.Ask is not { } ask)
        {
            _panelTabBox.Visible = false;
            return;
        }
        _stepLabel.Text = ask.Title;
        _prompt.Text = ask.Text;
        if (_uses >= 0 && ask.Cards.FirstOrDefault(c => c.Card == _uses) is { } used)
        {
            _prompt.Text = used.Face?.Name ?? OnTable(_uses)?.Face?.Name ?? "";
            foreach (var use in used.Uses) AddUse(used, use, named: false);
            AddButton(Loc.T("Back"), () => { _uses = -1; Refresh(); }, primary: true);
        }
        else
        {
            if (ask.About is { } about) ShowAbout(question, about);
            // What isn't on the table (a card in a graveyard, say) is a button.
            foreach (var choice in ask.Cards.Where(c => c.Uses.Count > 0 && OnTable(c.Card) is null))
                foreach (var use in choice.Uses) AddUse(choice, use, named: true);
            ShowCards(ask);
            foreach (var option in ask.Options) AddChoiceButton(option.Text, () => Answer(option.Answer));
            if (ask.Amount is { } amount) AskAmount(amount);
            if (ask.Names.Count > 0) AskName(ask.Names);
            foreach (var button in ask.Buttons)
                AddButton(button.Text, () => Answer(button.Answer ?? _picked.ToList(), button.Settles), button.Primary).Disabled = !button.Enabled;
        }
        _actionExtra.Visible = _actionExtra.GetChildren().Any(c => !c.IsQueuedForDeletion());
        _prompt.Visible = _prompt.Text.Length > 0;
        // A card's words go in lines, not across the table.
        float widest = _compact ? 520 : 420;
        _prompt.AutowrapMode = TextServer.AutowrapMode.Off;
        _prompt.CustomMinimumSize = Vector2.Zero;
        if (_prompt.GetCombinedMinimumSize().X > widest)
        {
            _prompt.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _prompt.CustomMinimumSize = new Vector2(widest, 0);
        }
        _stepLabel.Visible = _stepLabel.Text.Length > 0;
        PlaceActionPanel();
        ShowPanelTab(_stepLabel.Text);
        // While cards are being picked the controller's focus stays on them; what is chosen from the table starts there.
        if (_actionPanel.Visible && opening && PadFocus.UsingButtons && ask.StartsOnCards && ask.Cards.Select(c => OnTable(c.Card)).FirstOrDefault(n => n is not null) is { } first)
            Callable.From(() => { if (ReferenceEquals(_panelQuestion, question) && IsInstanceValid(first)) first.GrabFocus(); }).CallDeferred();
        else if (_actionPanel.Visible && !_viewer.Visible && (opening || !PadFocus.UsingButtons || GetViewport().GuiGetFocusOwner() is not (CardNode or LineEdit))) PadFocus.Offer(_actionPanel, PanelAnswer());
    }

    /// <param name="named">The button says which card it is of.</param>
    private void AddUse(TableChoice choice, TableUse use, bool named)
    {
        string card = choice.Face?.Name ?? "";
        string words = use.Text.Length == 0 ? Loc.T($"Play {card}") : named ? $"{card}: {use.Text}" : use.Text;
        AddChoiceButton(use.Cost.Length > 0 ? $"{words} ({use.Cost})" : words, () => Answer(use.Answer));
    }

    /// <summary>The question said by what waits on the stack itself: a dim line with whose it is, then what it does.</summary>
    private void ShowAbout(object question, TableAbout about)
    {
        _stepLabel.Text = _prompt.Text = "";
        var origin = BoardStyle.MakeLabel(about.Origin, _compact ? 16 : 13, BoardStyle.TextDim);
        origin.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        origin.CustomMinimumSize = new Vector2(_compact ? 0 : 360, 0);
        _actionExtra.AddChild(origin);
        static string Bb(string text) => text.Replace("[", "[lb]");
        AddPanelRichText((big, small) => $"[font_size={big}]{Bb(about.Text)}[/font_size]"
            + (about.Aim.Length == 0 ? "" : $"[font_size={small}][color=#{BoardStyle.TextDim.ToHtml(false)}] — {Bb(about.Aim)}[/color][/font_size]"), _compact ? 26 : 18, _compact ? 18 : 13, _compact);
        if (about.Hint.Length > 0) _actionExtra.AddChild(BoardStyle.MakeLabel(about.Hint, _compact ? 16 : 13, about.CanAnswer ? BoardStyle.Playable : BoardStyle.TextDim));
        if (!_compact) return;
        ShowActionCard(TableFaces.Of(about.Card));
        AddButton(Loc.T("See table"), () => PutPanelAway(question));
    }

    /// <summary>The cards of the question over the table, when they aren't on it or their order matters.</summary>
    private void ShowCards(TableAsk ask)
    {
        if (ask.Cards.Count == 0 || ask.Cards.Any(c => c.Face is null || c.Uses.Count > 0)) return;
        if (!ask.Look && !ask.Ordered && ask.Cards.All(c => NodeOf(c.Card) is not null)) return;
        void ShowThem()
        {
            _viewerAsks = true;
            _viewer.Visible = true;
            _viewer.Show(ask.Title.Length > 0 ? ask.Title : Loc.T("Choose"), ask.Text.Split('\n')[0], ask.Cards.Select(c => TableFaces.Of(c.Face!)).ToList(), _ => !ask.Look, _picked.Contains);
            foreach (var c in ask.Cards) if (CaptionOf(c.Card) is { } caption) _viewer.FindCard(c.Card)?.SetCaption(caption);
        }
        if (!_viewerAsks || _viewer.Visible) ShowThem();
        else AddChoiceButton(Loc.T("See the cards"), () => { ShowThem(); Refresh(); });
    }

    private void AskAmount(TableAmount amount)
    {
        AddButton("−", () => { _number = Math.Max(amount.Min, _number - 1); Refresh(); }).Disabled = _number <= amount.Min;
        AddButton($"{_number}", () => Answer(new[] { _number }), primary: true);
        AddButton("+", () => { _number = Math.Min(amount.Max, _number + 1); Refresh(); }).Disabled = _number >= amount.Max;
    }

    /// <summary>The most names offered at a time.</summary>
    private const int NamesShown = 8;

    private void AskName(IReadOnlyList<TableOption> names)
    {
        var field = RoundStyle.Field(Loc.T("Search"));
        (field.Text, field.CustomMinimumSize) = (_search, new Vector2(320, 41));
        _actionExtra.AddChild(field);
        var list = new VBoxContainer();
        _actionExtra.AddChild(list);
        void Fill()
        {
            foreach (var child in list.GetChildren()) child.QueueFree();
            // The likeliest come first; among what is searched, the ones that begin so.
            var found = names.Where(n => n.Text.Contains(_search, StringComparison.OrdinalIgnoreCase));
            if (_search.Length > 0) found = found.OrderBy(n => n.Text.StartsWith(_search, StringComparison.OrdinalIgnoreCase) ? 0 : 1);
            foreach (var name in found.Take(NamesShown)) AddChoiceButton(name.Text, () => Answer(name.Answer)).Reparent(list);
        }
        field.TextChanged += text => { _search = text; Fill(); };
        Fill();
    }

    private void ShowZone(int seat, string id)
    {
        if (_view.Sides[seat].Zones.FirstOrDefault(z => z.Id == id) is not { Cards.Count: > 0 } zone || _viewerAsks && _viewer.Visible) return;
        var choices = _view.Ask?.Cards.Select(c => c.Card).ToHashSet() ?? new HashSet<int>();
        _viewer.Visible = true;
        _viewer.Show(zone.Heading.Length > 0 ? zone.Heading : zone.Title, "", zone.Cards.Reverse().Select(c => TableFaces.Of(c)).ToList(), choices.Contains, _picked.Contains);
    }
}
