// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Games;
using Arcanum.Games.Example;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Example;

/// <summary>
/// The example game's board: what <see cref="BoardScreen"/> gives every game (menu, question panel, preview, log,
/// announcements, end of the game) around a table drawn from the match's view. Each redraw places every card where the view
/// says it is; a card already on the table slides there.
/// </summary>
public partial class LanternBoard : BoardScreen
{
    /// <summary>The deck the person plays with (set by whoever opens the board); the computer takes the other one.</summary>
    public static bool PlaysVigil { get; set; }

    /// <summary>What one side of the table shows besides its cards.</summary>
    private sealed class SideParts
    {
        public readonly TableMat Mat = new();
        public readonly Label Name = BoardStyle.MakeTitle("", 22);
        public readonly Label Light = BoardStyle.MakeTitle("", 48, BoardStyle.Playable);
        public readonly Label Note = BoardStyle.MakeLabel("", 14, BoardStyle.TextDim); // who plays, when they dropped
        public readonly ZonePile Deck = new(Loc.T("Deck")), Discard = new(Loc.C("pile", "Discard"));
    }

    private readonly SideParts[] _sides = { new(), new() };
    private readonly Dictionary<int, CardNode> _cards = new();
    private readonly List<CardNode> _hiddenHand = new();
    private readonly CardsViewer _viewer = new();
    private readonly TurnChime _chime = new();
    private ILanternTable? _session;

    /// <summary>The cards picked so far for the open question.</summary>
    private readonly HashSet<int> _picked = new();
    private object? _shownQuestion;

    /// <summary>ARCANUM_AUTOPLAY: the computer answers for the person too (test runs).</summary>
    private static readonly bool Autoplay = OS.GetEnvironment("ARCANUM_AUTOPLAY") == "1";

    protected override IMatchSession? Match => _session;
    protected override Control? OpenPanel => _viewer.Visible ? _viewer : null;
    protected override bool LooksAtCards => _viewer.Visible;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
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
        if (App.Instance.Online.Session is LanternOnlineSession online)
        {
            FollowHost(online);
            Begin(online);
            ShowSeats();
            return;
        }
        // ARCANUM_SEED makes the first match reproducible (testing, screenshots).
        Begin(ulong.TryParse(OS.GetEnvironment("ARCANUM_SEED"), out var seed) ? seed : (ulong)Time.GetTicksUsec());
    }

    private void BuildTable()
    {
        AddChild(new ColorRect { Color = BoardStyle.Background, MouseFilter = MouseFilterEnum.Ignore, AnchorRight = 1, AnchorBottom = 1 });
        for (int seat = 0; seat < 2; seat++)
        {
            var side = _sides[seat];
            int whose = seat;
            side.Note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            side.Note.HorizontalAlignment = side.Light.HorizontalAlignment = side.Name.HorizontalAlignment = HorizontalAlignment.Center;
            foreach (var part in new Control[] { side.Mat, side.Note, side.Name, side.Light, side.Deck, side.Discard }) AddChild(part);
            side.Discard.CardHoverStarted += HoverStarted;
            side.Discard.CardHoverEnded += HoverEnded;
            side.Discard.CardClicked += _ => ShowDiscard(whose);
            PadFocus.Reachable(side.Discard.TopCard);
        }
        _arrows.ZIndex = BoardStyle.Z.Arrows;
        AddChild(_arrows);
        _viewer.CardHoverStarted += ShowPreview;
        _viewer.CardHoverEnded += HoverEnded;
        AddChild(_viewer);
        ReturnToQuestion(_viewer);
    }

    // ---------------------------------------------------------------- the match

    protected override void NewGame() => Begin((ulong)Time.GetTicksUsec());

    protected override bool CanStartNewGame => Hosted is null;

    /// <summary>A match on this device: the one the play screen set up, or a ready deck against the other.</summary>
    private void Begin(ulong seed)
    {
        var (mine, theirs) = PlaysVigil ? (LanternCards.Vigil, LanternCards.Blaze) : (LanternCards.Blaze, LanternCards.Vigil);
        var setup = App.Instance.PendingSetup as LanternSetup ?? new LanternSetup(seed,
            new[] { new MatchSeat(Settings.PlayerName, SeatKind.Person), new MatchSeat(Loc.T("Computer"), SeatKind.Computer) }, new[] { mine, theirs });
        Begin(new LanternSession(setup with { Seed = seed }));
    }

    private void Begin(ILanternTable session)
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
            if (_session == session && IsInsideTree()) Menu.MenuKit.Toast(this, Loc.T("The game stopped because of an error."));
        };
        session.Start();
    }

    protected override void Undo()
    {
        if (_session is not { CanUndo: true } session || InEvent) return;
        ClearLog();
        session.Undo();
    }

    private void OnHappened(LanternEvent e)
    {
        Log(Line(e));
        if (Autoplay && e.Kind is LanternEventKind.TurnBegan or LanternEventKind.Won) GD.Print(Line(e));
        if (_session!.IsReplaying) return;
        Refresh();
        bool mine = e.Seat == _session.Seat;
        switch (e.Kind)
        {
            case LanternEventKind.TurnBegan:
                _announcer.Enqueue(new Announcer.Announcement(mine ? Loc.T("Your turn") : Loc.T($"{NameOf(e.Seat)}'s turn"), null, 1.1,
                    Turn: new Announcer.TurnInfo(Loc.T($"Turn {_session.View.Turn}"), BoardStyle.PlayerColor(e.Seat)), OnShown: mine ? _chime.Chime : null));
                break;
            case LanternEventKind.LostLight or LanternEventKind.Reshuffled:
                FloatChange(null, -e.Amount, _sides[e.Seat].Light.GetGlobalRect().GetCenter(), BoardStyle.Attacking, 60);
                Hold(0.6);
                break;
            case LanternEventKind.GainedLight:
                FloatChange(null, e.Amount, _sides[e.Seat].Light.GetGlobalRect().GetCenter(), new Color("6fd08c"), 60);
                Hold(0.6);
                break;
        }
        // What the computer does, and what happens to either hand by chance, is said before the match goes on.
        if (!mine && e.Kind is LanternEventKind.Played or LanternEventKind.KeeperStruck or LanternEventKind.Guarded || e.Kind is LanternEventKind.Snuffed or LanternEventKind.Reshuffled)
            _announcer.Enqueue(new Announcer.Announcement(Said(e), e.Card is { } card ? LanternFaces.Of(card) : null, 1.8,
                e.Kind == LanternEventKind.KeeperStruck || e.Kind == LanternEventKind.Played && KindOf(e) == LanternKind.Strike
                    ? from => new[] { new ArrowLayer.Arrow(from, _sides[1 - e.Seat].Light, BoardStyle.Attacking) } : null));
    }

    private static LanternKind? KindOf(LanternEvent e) => e.Card is { } card ? LanternCards.Get(card.Name).Kind : null;

    protected override string SeatName(int seat) => NameOf(seat);

    private readonly string?[] _seatNotes = new string?[2];
    protected override void ShowSeatNote(int seat, string? note) => _seatNotes[seat] = note;

    private string NameOf(int seat) => _session!.View.Players[seat].Name;

    // ---------------------------------------------------------------- words

    private static string Names(LanternEvent e) => string.Join(", ", e.Others!.Select(c => c.Name));

    /// <summary>An event as an announcement says it.</summary>
    private string Said(LanternEvent e) => e.Kind switch
    {
        LanternEventKind.Played => Loc.T($"{NameOf(e.Seat)} plays {e.Card!.Name}"),
        LanternEventKind.KeeperStruck => Loc.T($"{NameOf(e.Seat)} strikes with {e.Card!.Name}"),
        LanternEventKind.Guarded => Loc.T($"{NameOf(e.Seat)} guards with {Names(e)}"),
        LanternEventKind.Snuffed => Loc.T($"{NameOf(e.Seat)} discards {Names(e)}"),
        LanternEventKind.Reshuffled => Loc.T($"{NameOf(e.Seat)} shuffles the discard pile into a new deck and loses {e.Amount} light"),
        _ => "",
    };

    /// <summary>An event as the log keeps it (in English, like every game's log).</summary>
    private string Line(LanternEvent e)
    {
        string who = NameOf(e.Seat), card = e.Card is { } c ? LogLink(LanternFaces.Of(c), c.Name) : "", others = e.Others is null ? "" : string.Join(", ", e.Others.Select(o => LogLink(LanternFaces.Of(o), o.Name)));
        return e.Kind switch
        {
            LanternEventKind.TurnBegan => $"\n[b]Turn {_session!.View.Turn}: {who}[/b]",
            LanternEventKind.Drew => $"{who} draws {e.Amount}",
            LanternEventKind.Reshuffled => $"{who} shuffles the discard pile into a new deck and loses {e.Amount} light",
            LanternEventKind.Played => $"{who} plays {card}" + (others.Length > 0 ? $", paid with {others}" : ""),
            LanternEventKind.KeeperStruck => $"{who} strikes with {card}",
            LanternEventKind.Guarded => $"{who} guards with {others}",
            LanternEventKind.LostLight => $"{who} loses {e.Amount} light to {card}",
            LanternEventKind.GainedLight => $"{who} gains {e.Amount} light from {card}",
            LanternEventKind.Snuffed => $"{who} discards {others} to {card}",
            LanternEventKind.Won => $"{who} wins",
            _ => e.Kind.ToString(),
        };
    }

    // ---------------------------------------------------------------- drawing

    private double _sizeCheck;
    private bool _resultShown;

    public override void _Process(double delta)
    {
        base._Process(delta);
        TickSeats();
        // The last blow is shown before the result, and nothing else happens after it.
        if (!_resultShown && _session?.View.Winner is not null && !IsPresenting) Refresh();
        // The compact board can be turned on in the settings, or by the screen becoming small.
        _sizeCheck -= delta;
        if (_sizeCheck > 0 || _session is null) return;
        _sizeCheck = 0.5;
        if (Settings.CompactBoard != _compact) Refresh();
    }

    protected override void Refresh()
    {
        if (_session is null) return;
        _compact = Settings.CompactBoard;
        var question = _session.Question as LanternQuestion;
        if (!ReferenceEquals(question, _shownQuestion))
        {
            _shownQuestion = question;
            _picked.Clear();
            if (Autoplay && question is not null)
            {
                // Later: the match goes on from the answer at once, and this is still its question being shown.
                var session = _session;
                Callable.From(() => session.Answer(LanternComputer.Answer(session.View, question))).CallDeferred();
            }
        }
        var view = _session.View;
        _turnNumber.Text = $"{Math.Max(1, view.Turn)}";
        _undoButton.Disabled = !_session.CanUndo || InEvent; // no take-backs in event games
        DrawTable(view, question);
        DrawQuestion(view, question);
        if (view.Winner is { } winner && !IsPresenting)
        {
            _resultShown = true;
            ReportWinner(winner);
            if (Autoplay && InEvent) GetTree().CreateTimer(2).Timeout += BackToEvent;
            ShowGameOver((winner == _session.Seat ? Loc.T("You win") : Loc.T($"{NameOf(winner)} wins")) + "\n" + Loc.T($"{NameOf(1 - winner)}'s light went out"));
        }
    }

    /// <summary>Everything is placed by fractions of the screen, so one layout does for a monitor and for a handheld screen.</summary>
    private void DrawTable(LanternView view, LanternQuestion? question)
    {
        float w = Size.X, h = Size.Y, pad = h * 0.012f;
        var pile = CardSize(h * 0.13f);
        float left = 2 * pad + 3 * pile.X, right = w - 78; // between the piles and the corner's buttons
        var seen = new HashSet<int>();
        for (int seat = 0; seat < 2; seat++)
        {
            var side = _sides[seat];
            var player = view.Players[seat];
            bool own = seat == _session!.Seat;
            side.Mat.Position = new Vector2(pad, own ? h / 2 + pad / 2 : pad);
            side.Mat.Size = new Vector2(right - pad, h / 2 - 1.5f * pad);

            // Name and light over the piles (under them, on the far side).
            float column = left - 3 * pad, top = own ? h * 0.56f : h * 0.215f;
            side.Name.Text = player.Name;
            side.Note.Text = _seatNotes[seat] ?? "";
            side.Note.Position = new Vector2(2 * pad, own ? h * 0.69f : h * 0.345f);
            side.Note.Size = new Vector2(left - 5 * pad, 0);
            side.Name.ClipText = true;
            side.Name.AddThemeColorOverride("font_color", view.Active == seat ? BoardStyle.ActiveBorder : BoardStyle.Text);
            side.Light.Text = $"{player.Light}";
            side.Light.TooltipText = Loc.T("Light left");
            side.Light.AddThemeFontSizeOverride("font_size", (int)(h * 0.055f));
            side.Name.AddThemeFontSizeOverride("font_size", (int)(h * 0.026f));
            side.Name.Position = new Vector2(2 * pad, top);
            side.Name.Size = new Vector2(column, h * 0.045f);
            side.Light.Position = new Vector2(2 * pad, top + h * 0.045f);
            side.Light.Size = new Vector2(column, h * 0.09f);
            float piles = own ? h - 2.5f * pad - pile.Y : 2.5f * pad;
            foreach (var (zone, x) in new[] { (side.Deck, 0.3f), (side.Discard, 1.6f) })
            {
                zone.SetCardSize(pile);
                zone.LabelBelow = !own;
                zone.Position = new Vector2(2 * pad + x * pile.X, piles);
            }
            side.Deck.Refresh(player.DeckCount, player.DeckCount > 0 ? LanternFaces.Hidden(-1) : null);
            side.Discard.Refresh(player.Discard.Count, player.Discard.Count > 0 ? LanternFaces.Of(player.Discard[^1]) : null);

            // Keepers beside the line between the two sides; the hand at the edge.
            var keeper = CardSize(h * 0.19f);
            DrawRow(player.Keepers.Select(k => (k.Card, LanternFaces.Of(k.Card, inPlay: true, tired: k.Tired && view.Active == seat))).ToList(), keeper, own ? h * 0.52f : h * 0.29f, left, left + (right - left) * 0.62f, seat, seen);
            if (player.Hand is { } hand) DrawRow(hand.Select(c => (c, LanternFaces.Of(c))).ToList(), CardSize(h * 0.245f), h - 1.8f * pad - h * 0.245f, left, HandRight(right), seat, seen);
            else DrawHiddenHand(player.HandCount, CardSize(h * 0.2f), left, right);
        }

        // The strike being guarded, right of the keepers.
        var arrows = new List<ArrowLayer.Arrow>();
        if (view.Strike is { } strike)
        {
            var struck = _sides[1 - strike.Seat].Light;
            if (_cards.GetValueOrDefault(strike.Card.Id) is { } striker && seen.Contains(strike.Card.Id)) arrows.Add(new ArrowLayer.Arrow(striker, struck, BoardStyle.Attacking));
            else
            {
                var size = CardSize(h * 0.24f);
                var node = Place(strike.Card, LanternFaces.Of(strike.Card, inPlay: true), new Vector2(left + (right - left) * 0.64f, h * 0.30f), size, strike.Seat, seen);
                arrows.Add(new ArrowLayer.Arrow(node, struck, BoardStyle.Attacking));
            }
            _cards[strike.Card.Id].SetHighlight(CardHighlight.Attacking);
        }
        _arrows.SetArrows(arrows);

        foreach (var (id, node) in _cards.Where(c => !seen.Contains(c.Key)).ToList())
        {
            _cards.Remove(id);
            HidePreview(node);
            node.QueueFree();
        }
        foreach (int id in Choices(question)) _cards.GetValueOrDefault(id)?.SetHighlight(_picked.Contains(id) ? CardHighlight.Selected : CardHighlight.Playable);
    }

    /// <summary>Where the hand ends: on the compact board the question panel stands on the bottom edge, at its right.</summary>
    private float HandRight(float right) => _compact ? right - Size.X * 0.27f : right - Size.X * 0.2f;

    private static Vector2 CardSize(float height) => new Vector2(height * BoardStyle.HandCardSize.X / BoardStyle.HandCardSize.Y, height).Round();

    /// <summary>A row of cards from the left, closer together when they don't fit.</summary>
    private void DrawRow(IReadOnlyList<(CardSeen Card, CardFace Face)> cards, Vector2 size, float y, float left, float right, int seat, HashSet<int> seen)
    {
        float step = Math.Min(size.X + 10, cards.Count > 1 ? (right - left - size.X) / (cards.Count - 1) : 0);
        for (int i = 0; i < cards.Count; i++) Place(cards[i].Card, cards[i].Face, new Vector2(left + i * step, y), size, seat, seen).ZIndex = i;
    }

    private CardNode Place(CardSeen card, CardFace face, Vector2 position, Vector2 size, int seat, HashSet<int> seen)
    {
        seen.Add(card.Id);
        if (!_cards.TryGetValue(card.Id, out var node))
        {
            node = _cards[card.Id] = new CardNode { Position = _sides[seat].Deck.Position, Size = _sides[seat].Deck.Size };
            node.Clicked += OnCardClicked;
            node.HoverStarted += HoverStarted;
            node.HoverEnded += HoverEnded;
            PadFocus.Reachable(node); // a controller's arrows reach it
            AddChild(node);
            MoveChild(node, _arrows.GetIndex());
        }
        node.Setup(face, showCostPips: false);
        node.SetHighlight(CardHighlight.None);
        node.SetCaption(Worth(card.Id));
        if (node.TargetPosition == position && node.TargetSize == size) return node;
        (node.TargetPosition, node.TargetSize) = (position, size);
        node.LayoutTween?.Kill(); // the newest place wins
        var tween = node.LayoutTween = node.CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(node, "position", position, 0.22f * BoardStyle.AnimationScale);
        tween.TweenProperty(node, "size", size, 0.22f * BoardStyle.AnimationScale);
        tween.Chain().TweenCallback(Callable.From(() => node.SetCaption(Worth(card.Id)))); // centered over the card's new size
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
            MoveChild(back, _arrows.GetIndex());
        }
        for (int i = 0; i < _hiddenHand.Count; i++)
        {
            var back = _hiddenHand[i];
            back.Visible = i < count;
            back.Size = size;
            back.Position = new Vector2(left + i * Math.Min(size.X * 0.7f, (right - left - size.X) / Math.Max(1, count - 1)), size.Y * -0.3f);
            back.Setup(LanternFaces.Hidden(-2 - i), showCostPips: false);
        }
    }

    // ---------------------------------------------------------------- the question

    private static IEnumerable<int> Choices(LanternQuestion? question) => question switch
    {
        TurnQuestion turn => turn.Playable.Concat(turn.Ready),
        PayQuestion pay => pay.Options.Select(o => o.Card),
        GuardQuestion guard => guard.Options.Select(o => o.Card),
        _ => Array.Empty<int>(),
    };

    /// <summary>What a card counts for in the open question, written over it.</summary>
    private string? Worth(int card) => _session?.Question switch
    {
        PayQuestion pay when pay.Options.FirstOrDefault(o => o.Card == card) is { } fuel => Loc.T($"Fuel {fuel.Worth}"),
        GuardQuestion guard when guard.Options.FirstOrDefault(o => o.Card == card) is { } stops => Loc.T($"Guard {stops.Worth}"),
        _ => null,
    };

    private void OnCardClicked(CardNode node)
    {
        if (_session?.Question is not LanternQuestion question || !Choices(question).Contains(node.Id)) return;
        if (question is TurnQuestion)
        {
            Answer(LanternAnswer.Of(node.Id));
            return;
        }
        if (!_picked.Remove(node.Id)) _picked.Add(node.Id);
        Refresh();
    }

    private void Answer(LanternAnswer answer)
    {
        _actionPanel.Visible = false; // until the next question
        _session!.Answer(answer);
    }

    /// <summary>The question the panel was last drawn for.</summary>
    private object? _panelQuestion;

    private void DrawQuestion(LanternView view, LanternQuestion? question)
    {
        bool opening = !ReferenceEquals(question, _panelQuestion);
        _panelQuestion = question;
        foreach (var child in _actionButtons.GetChildren()) child.QueueFree();
        _primaryAction = null;
        _actionCard.Visible = false;
        _panelAway = question is not null && IsPanelAway(question);
        _actionPanel.Visible = question is not null && !_panelAway;
        if (question is null)
        {
            _panelTabBox.Visible = false;
            return;
        }
        var answer = new LanternAnswer(_picked.ToList());
        string CardName(int id) => view.Players.SelectMany(p => (p.Hand ?? Array.Empty<CardSeen>()).Concat(p.Keepers.Select(k => k.Card))).Append(view.Strike?.Card).First(c => c?.Id == id)!.Name;
        switch (question)
        {
            case TurnQuestion turn:
                _stepLabel.Text = Loc.T("Your turn");
                _prompt.Text = turn.Playable.Count + turn.Ready.Count > 0 ? Loc.T("Play a card or strike with a keeper") : Loc.T("Nothing left to play");
                AddButton(Loc.T("End turn"), () => Answer(LanternAnswer.Nothing), primary: true);
                break;
            case PayQuestion pay:
                int fuel = pay.Options.Where(o => _picked.Contains(o.Card)).Sum(o => o.Worth);
                _stepLabel.Text = CardName(pay.Card);
                // Too many cards is the one mistake the numbers don't show.
                _prompt.Text = Loc.T($"Discard cards to pay: fuel {fuel} of {pay.Cost}") + (fuel >= pay.Cost && pay.Check(answer) is { } wrong ? "\n" + Loc.Said(wrong) : "");
                AddButton(Loc.T("Pay"), () => Answer(answer), primary: true).Disabled = _picked.Count == 0 || pay.Check(answer) is not null;
                AddButton(Loc.T("Cancel"), () => Answer(LanternAnswer.Nothing));
                break;
            case GuardQuestion guard:
                int stopped = guard.Options.Where(o => _picked.Contains(o.Card)).Sum(o => o.Worth), lost = Math.Max(0, guard.Power - stopped);
                _stepLabel.Text = Loc.T("Guard");
                _prompt.Text = Loc.T($"{CardName(guard.Striker)} strikes for {guard.Power}") + "\n" + (lost > 0 ? Loc.T($"You lose {lost} light") : Loc.T("Stopped"));
                AddButton(_picked.Count > 0 ? Loc.T("Guard with these") : Loc.T("Don't guard"), () => Answer(answer), primary: true);
                break;
        }
        PlaceActionPanel();
        ShowPanelTab(_stepLabel.Text);
        // While cards are being picked the controller's focus stays on them.
        // Paying starts on the cards: nothing can be paid yet, and the panel's first answer would be "Cancel".
        if (_actionPanel.Visible && opening && question is PayQuestion { Options: [var first, ..] } && PadFocus.UsingButtons)
            Callable.From(() => { if (_panelQuestion == question && _cards.TryGetValue(first.Card, out var card)) card.GrabFocus(); }).CallDeferred();
        else if (_actionPanel.Visible && (opening || !PadFocus.UsingButtons || GetViewport().GuiGetFocusOwner() is not CardNode)) PadFocus.Offer(_actionPanel, PanelAnswer());
    }

    private void ShowDiscard(int seat)
    {
        var player = _session!.View.Players[seat];
        if (player.Discard.Count == 0) return;
        _viewer.Visible = true;
        _viewer.Show(Loc.T($"{player.Name}'s discard pile"), "", player.Discard.Reverse().Select(c => LanternFaces.Of(c)).ToList(), _ => false, _ => false);
    }
}
