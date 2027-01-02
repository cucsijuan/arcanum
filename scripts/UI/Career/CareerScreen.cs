// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.CardData;
using Arcanum.Data.Career;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Limited;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using Arcanum.UI.Board;
using Arcanum.UI.Menu;
using Godot;

namespace Arcanum.UI.Career;

/// <summary>
/// The career, played on pictures that fill the window. Home is the player's room: its computer zooms in to the store's
/// website (daily matches, events, selling cards, unopened boosters, signing up for a new career), the boxes of cards on
/// the shelf are the decks, the stack on the desk is the collection. The store is the store's picture: the booster rack,
/// the preconstructed decks and the counter that buys cards, each opening a note over the picture.
/// </summary>
public partial class CareerScreen : Control
{
    private enum Place { Room, Store }

    public enum WebPage { Matches, Practice, Challenges, Events, Market, Cards, Chat, Forum, Standings, Regulars }

    private const string Kit = "res://ui-art/kit/career/";
    private static readonly Vector2 TileSize = new(150, 210);

    private static Hotspot[] RoomSpots => new[]
    {
        Hotspot.Rect("computer", Loc.T("Computer"), 0.377f, 0.265f, 0.246f, 0.375f),
        Hotspot.Rect("decks", Loc.T("Decks"), 0.825f, 0.497f, 0.175f, 0.141f),
        Hotspot.Rect("collection", Loc.T("My cards"), 0.029f, 0.523f, 0.327f, 0.339f),
        Hotspot.Rect("door", Loc.T("Go to the store"), 0.03f, 0.1f, 0.21f, 0.42f),
    };

    private static Hotspot[] StoreSpots => new[]
    {
        Hotspot.Rect("boosters", Loc.T("Boosters"), 0.47f, 0.16f, 0.25f, 0.63f),
        Hotspot.Rect("precons", Loc.T("Preconstructed decks"), 0.29f, 0.56f, 0.17f, 0.31f),
        Hotspot.Rect("counter", Loc.T("Sell cards"), 0.25f, 0.87f, 0.6f, 0.13f),
        Hotspot.Rect("offers", Loc.T("Today's offers"), 0.83f, 0.45f, 0.14f, 0.21f),
        Hotspot.Rect("mats", Loc.T("Playmats"), 0.808f, 0.205f, 0.185f, 0.168f),
    };

    /// <summary>Set before coming back to this screen: what to show first ("store", or a website page).</summary>
    public static string? OpenOn { get; set; }

    private static bool _tested;

    private ArtScene _room = null!, _store = null!;
    private Place _place = Place.Room;
    private readonly Control _hud = new() { MouseFilter = MouseFilterEnum.Ignore, ZIndex = 50 };
    private readonly Label _back = CareerStyle.Text("", 20, new Color(1f, 0.95f, 0.85f));
    private readonly Label _money = CareerStyle.Text("", 20, new Color(1f, 0.95f, 0.85f));
    private readonly Label _cloud = CareerStyle.Text("", 18, new Color(1f, 0.95f, 0.85f));
    private PanelContainer? _cloudTag;
    private int _cloudShown;
    private readonly CardNode _preview = new() { SharpImage = true, ShowsOtherFace = true, MouseFilter = MouseFilterEnum.Ignore, Visible = false, ZIndex = 300 };

    // The computer drawn over the dimmed room, the website on its screen, and a note over the store (when one is open).
    private Control? _monitor, _casing, _web, _webArea;
    private bool _webFitQueued;
    private int _webFits; // fits worked out since the page was shown or the monitor changed size
    private Control? _note;
    private WebPage _webPage = WebPage.Forum;
    private string _reward = CareerRules.CashReward;
    private int _deckIndex, _commanderDeckIndex;
    private bool _deckPicked, _commanderDeckPicked; // the player chose one; until then the first playable deck is shown
    private string _filter = "";

    private static CareerService Career => App.Instance.Career;
    private static CareerWorld World => Career.World!;
    private static CareerState State => Career.State;
    private static CardDatabase Cards => App.Instance.Cards!;

    public override async void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        Theme = CareerStyle.Web; // the pixel font everywhere on these screens
        Presence.ShowCareer(Loc.T("In their room"));
        AddChild(new ColorRect { Color = new Color("0d0b0a"), AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore });
        _preview.Size = new Vector2(300, 418);

        var loading = CareerStyle.Text(App.Instance.ContentStatus, 22, new Color(1f, 0.95f, 0.85f));
        loading.Position = new Vector2(40, 40);
        AddChild(loading);
        if (!await App.Instance.ContentReady || Career.World is null)
        {
            loading.Text = Career.World is null && App.Instance.Cards is not null
                ? Career.Problem ?? Loc.T("The installed content has no career.")
                : Loc.T("Card data isn't available: install a content module to play a career.");
            AddChild(BackTag(CareerStyle.Text(Loc.T("Back to the menu"), 20, new Color(1f, 0.95f, 0.85f)), () => App.Instance.GoTo(App.MainMenuScene)));
            return;
        }
        Career.AskConflict = AskCloudConflict;
        TreeExiting += () => Career.AskConflict = null;
        if (Career.NeedsCloudCheck)
        {
            // Coming from the menu: another device may have played the career meanwhile, so the cloud's is fetched
            // before anything can be played here.
            loading.Text = Loc.T("Getting your career from the cloud…");
            var sync = Career.SyncAsync();
            await Task.WhenAny(sync, Task.Delay(TimeSpan.FromSeconds(45)));
            if (!IsInstanceValid(this)) return;
            Career.NeedsCloudCheck = !sync.IsCompleted;
            if (!sync.IsCompleted) MenuKit.Toast(this, Loc.T("Can't reach the cloud. You're playing the career saved on this computer, and it will sync later."));
        }
        loading.QueueFree();

        _room = new ArtScene(Picture("room.jpg"), Hotspot.Load(Kit + "room.json", RoomSpots));
        _room.Activated += OnRoom;
        _room.BackRequested += Back;
        if (_room.Spot("computer") is not null) _room.AddInset(_desktop, Hotspot.LoadArea(Kit + "room.json", "screen", RoomMonitor.Area));
        AddChild(_room);
        var clock = new Godot.Timer { WaitTime = 5, Autostart = true }; // the task bar's clock
        clock.Timeout += UpdateDesktop;
        AddChild(clock);

        _store = new ArtScene(Picture("store.jpg"), Hotspot.Load(Kit + "store.json", StoreSpots)) { Visible = false };
        _store.Activated += OnStore;
        _store.BackRequested += Back;
        if (_store.Spot("boosters") is not null) _store.AddInset(_rack, Hotspot.LoadArea(Kit + "store.json", "rack", StoreRack.Area));
        AddChild(_store);

        BuildHud();
        _room.Covered = _store.Covered = () => _hud.GetChildren().OfType<Control>().Where(c => c.Visible).Select(c => c.GetGlobalRect());
        AddChild(_preview);
        Career.SeasonChanged += Refresh;
        Career.CloudChanged += Refresh;
        Career.CloudActivityChanged += UpdateCloudTag;
        TreeExiting += () =>
        {
            Career.SeasonChanged -= Refresh;
            Career.CloudChanged -= Refresh;
            Career.CloudActivityChanged -= UpdateCloudTag;
        };
        if (!Career.CloudPending) _ = Career.SyncAsync();
        UpdateCloudTag();

        // A match left unfinished (the game closed, or the player left the board) goes on from where it was left, or the
        // player concedes it. One this device didn't keep (played on another device) counts as lost.
        if (Career.HasCareer && State.Pending is { } pending)
        {
            if (Career.ResumableMatch(Settings.PlayerName) is { } resume)
            {
                _askingToResume = true;
                MenuKit.Modal(this, Loc.T("Match in progress"),
                    Loc.T($"Your match against {OpponentName(pending.OpponentId)} wasn't finished. Go on from where you left it, or concede it (it counts as a loss)."), null,
                    (Loc.T("Concede"), () =>
                    {
                        Career.Finish(won: false);
                        _askingToResume = false;
                        Refresh();
                        OfferTour();
                    }),
                    (Loc.T("Go on"), () =>
                    {
                        App.Instance.PendingMatch = resume.Setup;
                        OpenOn = resume.Back;
                        App.Instance.GoTo(App.GameBoardScene);
                    }));
            }
            else
            {
                Career.Finish(won: false);
                MenuKit.Toast(this, Loc.T($"The match against {OpponentName(pending.OpponentId)} wasn't finished: it counts as a loss."));
            }
        }

        if (!Career.HasCareer && OS.GetEnvironment("ARCANUM_CAREER_PAGE") is { Length: > 0 } before && OS.GetEnvironment("ARCANUM_CAREER_START").Length == 0)
        {
            // Testing, before a career starts: a starter deck's window (pick:<deck>), the sign-up page (signup), the welcome mail (welcome).
            OpenWeb(before == "welcome" ? WebPage.Matches : WebPage.Forum, instant: true);
            if (before.StartsWith("pick:")) ShowDeckWindow(before[5..]);
            if (before == "welcome")
            {
                _mailOpen = "welcome";
                MarkRead("welcome");
                ShowWebPage();
            }
            return;
        }
        if (RunTestHooks()) return;
        var open = OpenOn;
        OpenOn = null;
        if (open == "store" && Career.HasCareer) GoTo(Place.Store);
        else if (!Career.HasCareer) OpenWeb(WebPage.Matches, instant: true);
        else if (Enum.TryParse<WebPage>(open, out var page)) OpenWeb(page, instant: true);
        UpdateHud();
        FocusPlace();
        if (Career.AnteResult is { } ante)
        {
            Career.AnteResult = null;
            ShowAnteResult(ante.Card, ante.Won, ante.Opponent);
        }
        else if (open is null && !_askingToResume) OfferTour();
    }

    /// <summary>The player is asked whether to go on with a match left unfinished (the welcome tour waits).</summary>
    private bool _askingToResume;

    private static Texture2D? Picture(string file) => ScenePictures.Load(Kit + file);

    /// <summary>Testing (ARCANUM_CAREER_PAGE=online:&lt;event id&gt;): registers online for today's run of the event, with the first deck.</summary>
    private async void EnterOnlineForTest(EventSpec e)
    {
        try
        {
            await Career.EnterOnlineAsync(e, e.Kind == CareerRules.Draft && e.EntryBoosters > 0 ? CareerRules.PayBoosters : CareerRules.PayCash,
                e.Kind == CareerRules.Draft ? null : Career.Decks.Load(Career.Decks.List(null)
                    .First(d => (d.FormatId == CareerRules.Commander) == (e.Kind == CareerRules.Commander))).Deck);
            App.Instance.GoTo(App.EventScene);
        }
        catch (CareerRuleException problem)
        {
            GD.PrintErr($"Online entry: {problem.Message}");
        }
    }

    /// <summary>
    /// Testing: ARCANUM_CAREER_START=&lt;starting deck&gt; starts a career when there is none; ARCANUM_CAREER_PAGE=&lt;page&gt; opens
    /// store, boosters, precons, counter, a website page (Matches, Practice, Challenges, Events, Market, Cards), opening
    /// (the first unopened booster), decks (the deck builder), collection (the cards on the desk), daily or ante (plays one), enter or enter:&lt;id&gt; (today's first event, or that one), event (the event entered), buy:&lt;deck&gt; (buys a preconstructed deck), booster:&lt;set&gt;:&lt;kind&gt; (buys a booster and opens it), surge:&lt;set&gt; or fracture:&lt;set&gt; (opens collector boosters until a surge or fracture foil comes), chat or chat2 (the ante chat), thread:&lt;id prefix&gt; (a forum thread: pinned, event:, ante:, practice:).
    /// </summary>
    private bool RunTestHooks()
    {
        if (!Career.HasCareer && OS.GetEnvironment("ARCANUM_CAREER_START") is { Length: > 0 } start) Career.Start(start, DeckTitle(start));
        if (_tested || OS.GetEnvironment("ARCANUM_CAREER_PAGE") is not { Length: > 0 } test || !Career.HasCareer) return false;
        _tested = true;
        switch (test.ToLowerInvariant())
        {
            case "decks": OpenDeckBuilder(); return true;
            case "collection": OpenCollection(); return true;
            case "daily" when Career.Decks.List(null).Select(d => Career.Decks.Load(d).Deck)
                                   .FirstOrDefault(d => CareerRules.DeckProblems(d, State, World).Count == 0) is { } testDeck:
                Career.Do(new StartDaily(Career.Now, _reward, testDeck.Export()));
                App.Instance.PendingMatch = Career.Match(testDeck, Settings.PlayerName);
                App.Instance.GoTo(App.GameBoardScene);
                return true;
            case "ante" when Career.Decks.List(null) is [var anteDeck, ..]:
                var list = Career.Decks.Load(anteDeck).Deck;
                Career.Do(new StartAnte(Career.Now, CareerRules.Opponents(State, World)[0].Id, list.Export()));
                // (the older random ante: the negotiation is on the website)
                Play(list, WebPage.Practice);
                return true;
            case "event" when Career.CurrentEvent() is not null:
                App.Instance.GoTo(App.EventScene);
                return true;
            case var enter when (enter == "enter" || enter.StartsWith("enter:"))
                                && CareerRules.EventsOn(World, CareerRules.DayOf(Career.Now)).FirstOrDefault(e => enter == "enter" || e.Id == enter[6..]) is { } today:
                Career.Enter(today, today.Kind == CareerRules.Draft && today.EntryBoosters > 0 ? CareerRules.PayBoosters : CareerRules.PayCash,
                    today.Kind == CareerRules.Draft ? null : Career.Decks.Load(Career.Decks.List(null)
                        .First(d => (d.FormatId == CareerRules.Commander) == (today.Kind == CareerRules.Commander))).Deck);
                App.Instance.GoTo(App.EventScene);
                return true;
            case var online when online.StartsWith("online:")
                                 && CareerRules.EventsOn(World, CareerRules.DayOf(Career.Now)).FirstOrDefault(e => e.Id == online[7..]) is { Online: not null } onlineEvent:
                EnterOnlineForTest(onlineEvent);
                return true;
            case var drops when drops == "drops" || drops.StartsWith("drops:"):
                // The drop shop: drops (its page), drops:queue (in the queue), drops:in (let in), drops:product (the first product's page),
                // drops:open (orders the first product it can, then opens an arrived order).
                _site = Site.Drops;
                if (CareerDrops.Current(World, Career.Now) is { } live)
                {
                    int opening = OpeningAt(live.Day, Career.Now);
                    if (drops == "drops:queue") { _dropQueueUntil = Career.Now.AddSeconds(30); _dropQueueFrom = 4321; }
                    if (drops is "drops:in" or "drops:open") _dropInside = (live.Day, opening);
                    if (drops == "drops:product") _dropProduct = live.Drop.Products[0].Id;
                    if (drops == "drops:open" && CareerDrops.Arrived(State, Today).FirstOrDefault() is { } arrived)
                    {
                        OpenWeb(WebPage.Forum, instant: true);
                        OpenDropOrder(arrived.Id);
                        return true;
                    }
                    if (drops == "drops:open")
                        foreach (var p in live.Drop.Products.Where(p => CareerDrops.Status(World, live.Day, p, Career.Now) == DropStatus.Open))
                            try { Career.Do(new BuyDrop(Career.Now, live.Day, p.Id)); } catch (CareerRuleException) { }
                }
                OpenWeb(WebPage.Forum, instant: true);
                return true;
            case var mart when mart == "mart" || mart.StartsWith("mart:") || mart.StartsWith("martcard:"):
                // The market's results for a search (mart:<search>), or the first result's page (martcard:<search>).
                _site = Site.Mart;
                _martQuery = mart.Contains(':') ? test[(test.IndexOf(':') + 1)..] : "";
                if (mart.StartsWith("martcard:") && MartBoosters(Today).FirstOrDefault() is { } firstBooster) _martBooster = firstBooster.Key;
                else if (mart.StartsWith("martcard:") && MartSearch(Today).Found is [var first, ..]) _martCard = (first.Printing.Key, first.Foil);
                OpenWeb(WebPage.Forum, instant: true);
                return true;
            case var buy when buy.StartsWith("buy:"):
                foreach (var name in Career.Do(new BuyPrecon(Career.Now, test[4..])).Decks)
                    Career.Decks.Save(UniqueDeckName(DeckTitle(name)), World.Deck(name).Commander.Count > 0 ? CareerRules.Commander : "casual", World.Deck(name));
                OpenWeb(WebPage.Events, instant: true);
                return true;
            case var pack when pack.StartsWith("booster:"):
            {
                // booster:<set>:<kind>: buys one and opens it.
                var (set, kind) = CareerRules.ParseSealed(test[8..]);
                Career.Do(new BuyBooster(Career.Now, set, kind));
                OpenBooster(CareerRules.SealedKey(set, kind));
                return true;
            }
            case var special when special.StartsWith("surge:") || special.StartsWith("fracture:"):
            {
                // Buys and opens collector boosters of a set until one has a surge (or fracture) foil, and shows it.
                var set = special[(special.IndexOf(':') + 1)..];
                bool fracture = special.StartsWith("fracture:");
                for (int i = 0; i < 1000; i++)
                {
                    Career.Do(new BuyBooster(Career.Now, set, "collector"));
                    var key = CareerRules.SealedKey(set, "collector");
                    var peek = CareerRandom.For(State.Seed, "booster", State.BoostersOpened);
                    if (World.Generator(set, "collector").Open(peek).Any(c => fracture ? c.Foil && Cards.SpecialFoil(c.Name, c.Set, c.Number) == "fracture" : c.Surge))
                    {
                        OpenBooster(key);
                        return true;
                    }
                    Career.Do(new OpenBooster(Career.Now, set, "collector"));
                }
                return true;
            }
            case "chat" or "chat2" when Career.Decks.List(null).FirstOrDefault(d => d.FormatId != CareerRules.Commander) is { } chatDeck:
                OpenWeb(WebPage.Practice, instant: true);
                OpenChat(CareerRules.Opponents(State, World)[0].Id, Career.Decks.Load(chatDeck).Deck);
                if (test == "chat2")
                {
                    // Asks for the dearest card, offers the default stake (often turned down), then the dearest stake.
                    var offer = CareerRules.AnteOfferOf(State, World, _chatWith, Today);
                    _chatWant = offer.Cards[^1];
                    _chat.Add(new ChatLine(true, Loc.T($"I'll play for your {_chatWant.Card.Name}."), new[] { _chatWant.Card }));
                    _chat.Add(new ChatLine(false, Say(World.Content.Ante.AskStake)));
                    _chatStep = ChatStep.Stake;
                    var cheapest = State.Cards.Select(c => c.Card).Where(c => !World.IsBasicLand(c.Name)).OrderBy(c => CareerMarket.Price(State, World, c, Today)).First();
                    OfferStake(offer, _chatWant, cheapest);
                    if (OS.GetEnvironment("ARCANUM_CAREER_PICK") == "1") PickStake(offer.Opponent.Name);
                }
                return true;
            case "antewon" or "antelost" when State.Cards.FirstOrDefault(c => !World.IsBasicLand(c.Card.Name)).Card is { Name: not null } shown:
                ShowAnteResult(shown, test == "antewon", World.Content.Opponents[0].Id);
                return true;
            case "store": GoTo(Place.Store); return true;
            case "tour": StartTour(); return true;
            case "mail": OpenWeb(WebPage.Matches, instant: true); return true;
            case "log": _site = Site.Store; OpenWeb(WebPage.Cards, instant: true); return true;
            case var mail when mail.StartsWith("mail:"):
                // A mail of the mailbox: welcome, gift, daily (today's current challenge).
                OpenWeb(WebPage.Matches, instant: true);
                _mailOpen = mail[5..] == "daily" ? Mails().First(m => m.Id.StartsWith("daily:")).Id : mail[5..];
                ShowWebPage();
                return true;
            case "boosters" or "precons" or "counter" or "offers": GoTo(Place.Store); OnStore(test.ToLowerInvariant()); return true;
            case "opening" when State.Sealed.Count > 0: OpenBooster(State.Sealed.Keys.First()); return true;
        }
        if (test.StartsWith("thread:") && ForumThreads().FirstOrDefault(t => t.Id.StartsWith(test[7..])) is { } thread)
        {
            _forumThread = thread.Id;
            OpenWeb(WebPage.Forum, instant: true);
            return true;
        }
        if (Enum.TryParse<WebPage>(test, true, out var page)) OpenWeb(page, instant: true);
        return false;
    }

    // ---------------------------------------------------------------- places and the hud

    private void GoTo(Place place)
    {
        _place = place;
        CloseNote();
        if (_web is not null) CloseWeb(instant: true);
        _room.Visible = place == Place.Room;
        _store.Visible = place == Place.Store;
        FocusPlace();
        UpdateHud();
    }

    private void BuildHud()
    {
        _hud.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_hud);
        _hud.AddChild(BackTag(_back, Back));
        var money = CareerStyle.Tag(_money);
        money.SetAnchorsPreset(LayoutPreset.TopRight);
        money.GrowHorizontal = GrowDirection.Begin;
        money.OffsetRight = -20;
        money.OffsetTop = 20;
        _hud.AddChild(money);
        // What the career is doing with the cloud: shown while it saves or fetches, then what came of it for a moment.
        _cloudTag = CareerStyle.Tag(_cloud);
        _cloudTag.SetAnchorsPreset(LayoutPreset.TopRight);
        _cloudTag.GrowHorizontal = GrowDirection.Begin;
        _cloudTag.OffsetRight = -20;
        _cloudTag.OffsetTop = 74;
        _cloudTag.Visible = false;
        _hud.AddChild(_cloudTag);
        // New mail: a tag over the computer that opens it.
        var mailRow = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        mailRow.AddThemeConstantOverride("separation", 8);
        mailRow.AddChild(new TextureRect { Texture = Icon(MailIconSvg, 30), StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(30, 30), MouseFilter = MouseFilterEnum.Ignore });
        mailRow.AddChild(_mailCount);
        _mailTag = BackTag(mailRow, OpenComputer);
        _mailTag.Visible = false;
        _hud.AddChild(_mailTag);
        _room.ViewChanged += PlaceMailTag;
        _room.Resized += PlaceMailTag;
    }

    private PanelContainer? _mailTag;
    private readonly Label _mailCount = CareerStyle.Text("", 20, new Color(1f, 0.95f, 0.85f));

    /// <summary>The new mail tag just above the computer in the room, bobbing a little.</summary>
    private void PlaceMailTag()
    {
        if (_mailTag is null || _room.Spot("computer") is not { } spot) return;
        var rect = _room.ScreenRect(spot);
        var size = _mailTag.GetCombinedMinimumSize();
        _mailTag.Position = new Vector2(rect.GetCenter().X - size.X / 2, Math.Max(10, rect.Position.Y - size.Y - 10));
    }

    private async void UpdateCloudTag()
    {
        if (_cloudTag is null) return;
        int shown = ++_cloudShown;
        if (Career.CloudActivity.Length > 0)
        {
            _cloud.Text = Career.CloudActivity;
            _cloudTag.Visible = true;
            return;
        }
        if (!_cloudTag.Visible) return; // nothing was going on to report the end of
        bool inStep = Career.InStep;
        // Up to date, saved, or brought from the cloud (what it brought): the status without its time.
        if (inStep) _cloud.Text = Career.CloudStatus[..Career.CloudStatus.LastIndexOf(" (", StringComparison.Ordinal)];
        else
        {
            // Not saved: the reason stays on the PC's home page; here it shows a while longer.
            _cloud.Text = Loc.T("Not saved to the cloud (see the PC)");
        }
        await ToSignal(GetTree().CreateTimer(inStep ? 4 : 8), SceneTreeTimer.SignalName.Timeout);
        if (IsInstanceValid(this) && shown == _cloudShown) _cloudTag.Visible = false;
    }

    private static PanelContainer BackTag(Control text, Action pressed)
    {
        var tag = CareerStyle.Tag(text);
        tag.Position = new Vector2(20, 20);
        tag.MouseFilter = MouseFilterEnum.Stop;
        tag.MouseDefaultCursorShape = CursorShape.PointingHand;
        tag.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) pressed();
        };
        return tag;
    }

    private void Back()
    {
        if (_note is not null) CloseNote();
        else if (_web is not null && _site == Site.Mart && (_martCard is not null || _martBooster is not null))
        {
            _martCard = null; // a card's page on the market goes back to the results first
            _martBooster = null;
            ShowWebPage();
        }
        else if (_web is not null) CloseWeb();
        else if (_place == Place.Store) GoTo(Place.Room);
        else App.Instance.GoTo(App.MainMenuScene);
    }

    /// <summary>Escape or the controller's back button closes the note or the computer (the covered picture, which takes
    /// it otherwise, doesn't react then), unless something is open over it: a question, an opened booster.</summary>
    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsActionPressed("ui_cancel") || (_note is null && _web is null) || GetTree().Root.GetEmbeddedSubwindows().Any(w => w.Visible)) return;
        if (GetChildren().OfType<Control>().Any(c => c.ZIndex > _hud.ZIndex && c.MouseFilter == MouseFilterEnum.Stop && c.Visible && !c.IsQueuedForDeletion())) return;
        var viewport = GetViewport();
        Back();
        viewport.SetInputAsHandled();
    }

    private readonly RoomMonitor _desktop = new();

    /// <summary>The room's computer shows the career's mailbox and the time.</summary>
    private void UpdateDesktop()
    {
        if (!_room.Visible) return;
        var day = CareerRules.DayOf(Career.Now);
        var tabs = new List<(MonitorSite, string)> { (MonitorSite.Mail, World.Content.Mail.Service), (MonitorSite.Store, World.Content.StoreName.Split(' ')[0]) };
        if (Career.HasCareer && CareerMart.Open(World, day)) tabs.Add((MonitorSite.Mart, Loc.T("Mart")));
        if (DropsOpen) tabs.Add((MonitorSite.Drops, Loc.T("Drops")));
        var mails = Mails().Select(m => (m.From.Split(' ')[0], m.Subject, !IsRead(m.Id))).ToList();
        _desktop.Show(new MonitorDesktop(World.Content.Mail.Service, tabs, mails.Take(5).ToList(), mails.Count(m => m.Item3), Career.Now.ToLocalTime().ToString("HH:mm")));
    }

    private readonly StoreRack _rack = new();

    /// <summary>The store's rack holds what it sells today: the week's set first, then the newest ones.</summary>
    private void UpdateRack()
    {
        if (!_store.Visible) return;
        var day = CareerRules.DayOf(Career.Now);
        var featured = World.FeaturedSet(day);
        _rack.Show(World.Content.Sets.Where(s => World.StoreSellsBoosters(s, day)).Select(s => (Code: s, Set: World.Sets[s])).Where(s => s.Set.PackImage is not null)
            .OrderByDescending(s => s.Code.Equals(featured, StringComparison.OrdinalIgnoreCase)).ThenByDescending(s => s.Set.Released, StringComparer.Ordinal)
            .Take(StoreRack.Places).Select(s => s.Set.PackImage!).ToList());
    }

    private void UpdateHud()
    {
        UpdateDesktop();
        UpdateRack();
        Presence.ShowCareer(_web is not null ? Loc.T("Looking at the PC") : _place == Place.Store ? Loc.T("At the LGS") : Loc.T("In their room"));
        _back.Text = _note is not null || _web is not null ? Loc.T("Close") : _place == Place.Store ? Loc.T("Back home") : Loc.T("Exit");
        if (_mailTag is not null)
        {
            int unread = UnreadMail();
            _mailCount.Text = unread == 1 ? Loc.T("1 new mail") : Loc.T($"{unread} new mails");
            _mailTag.Visible = unread > 0 && _web is null && _note is null && _place == Place.Room;
            PlaceMailTag();
        }
        if (!Career.HasCareer)
        {
            _money.Text = World.Content.StoreName;
            return;
        }
        var now = Career.Now;
        _money.Text = Loc.T($"{CareerRules.DayOf(now):ddd MMM d}   ·   {CareerRules.Money(State.Cash)}   ·   {CareerRules.DailiesLeft(State, World, now)} daily left");
    }

    private void Refresh()
    {
        UpdateHud();
        if (_web is not null) ShowWebPage();
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (CareerRuleException e) { MenuKit.Toast(this, Loc.Said(e.Message)); }
        Refresh();
    }

    private void OnRoom(string id)
    {
        if (!Career.HasCareer && id != "computer")
        {
            MenuKit.Toast(this, Loc.T("You have mail: click the computer."));
            return;
        }
        switch (id)
        {
            case "computer": OpenComputer(); break;
            case "decks": OpenDeckBuilder(); break;
            case "collection": OpenCollection(); break;
            case "door": GoTo(Place.Store); break;
        }
    }

    private static void OpenDeckBuilder() => App.Instance.GoTo(App.DeckDeskScene);

    /// <summary>
    /// The collection on the desk: every card owned (basic lands aside) with its copies and what it goes for, how much
    /// of each set is collected and its scenes; a card's menu posts it for sale on the forum.
    /// </summary>
    private static void OpenCollection()
    {
        DeckDesk.Picking = new DeckDesk.CardPick(Loc.T("My cards"), Stakes(),
            card => CareerRules.Money(CareerMarket.Price(State, World, card, Today)),
            _ => { }, () => App.Instance.GoTo(App.CareerScene), NotInDecks()) { Browse = true, SellOnForum = SellOnForum };
        App.Instance.GoTo(App.DeckDeskScene);
    }

    /// <summary>Opens the forum's new sale post with this card chosen.</summary>
    private static void SellOnForum(CardKey card)
    {
        _saleCard = card;
        _forumThread = "newpost";
        OpenOn = nameof(WebPage.Forum);
        App.Instance.GoTo(App.CareerScene);
    }

    // ---------------------------------------------------------------- the website

    /// <summary>The computer, on the mailbox when there is new mail, else where it was left.</summary>
    private void OpenComputer() => OpenWeb(UnreadMail() > 0 ? WebPage.Matches : _webPage);

    /// <summary>Opens the computer on a page; <see cref="WebPage.Matches"/> is the mailbox (where the daily matches are).</summary>
    private void OpenWeb(WebPage page, bool instant = false)
    {
        if (page == WebPage.Matches)
        {
            _site = Site.Mail;
            _mailOpen = null;
            page = _webPage == WebPage.Matches ? WebPage.Forum : _webPage;
        }
        else if (_site == Site.Mail) _site = Site.Store;
        _webPage = page;
        _room.Interactive = false;
        if (_monitor is not null)
        {
            ShowWebPage();
            return;
        }
        // The computer is drawn (not the picture zoomed in, which would blur): it grows from where it stands in the room.
        _monitor = new Control { ZIndex = 5, MouseFilter = MouseFilterEnum.Stop, Theme = CareerStyle.Web };
        _monitor.SetAnchorsPreset(LayoutPreset.FullRect);
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0), AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore };
        _monitor.AddChild(dim);
        _casing = Casing(out _web);
        _monitor.AddChild(_casing);
        AddChild(_monitor);
        MoveChild(_monitor, _room.GetIndex() + 1);
        _monitor.Resized += PlaceCasing;
        PlaceCasing();
        ShowWebPage();

        var final = new Rect2(_casing.Position, _casing.Size);
        var from = _room.Spot("computer") is { } spot ? _room.ScreenRect(spot) : new Rect2(final.GetCenter(), Vector2.One);
        float seconds = instant ? 0.01f : 0.45f;
        _casing.Position = from.Position;
        _casing.Scale = Vector2.One * Math.Max(0.05f, from.Size.X / final.Size.X);
        var tween = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(_casing, "position", final.Position, seconds);
        tween.TweenProperty(_casing, "scale", Vector2.One, seconds);
        tween.TweenProperty(dim, "color:a", 0.7f, seconds);
        UpdateHud();
        FocusPlace();
    }

    /// <summary>
    /// The picture's hotspots take the arrows while nothing is open over it; with the computer or a note open, the
    /// picture lets go of the focus so the arrows move between the open page's buttons (the current link first).
    /// </summary>
    private void FocusPlace()
    {
        var art = _place == Place.Store ? _store : _room;
        bool covered = _web is not null || _note is not null;
        // A covered picture can't take the focus at all: else an arrow with nothing that way on the page would send it
        // there (the engine's own navigation), where the arrows do nothing.
        foreach (var scene in new[] { _room, _store })
            scene.FocusMode = !covered && scene.Spots.Count > 0 ? FocusModeEnum.All : FocusModeEnum.None;
        if (!covered) art.GrabFocus();
        else if (GetViewport().GuiGetFocusOwner() is { } owner && (owner == _room || owner == _store)) owner.ReleaseFocus();
    }

    private void CloseWeb(bool instant = false)
    {
        var monitor = _monitor;
        var casing = _casing;
        _monitor = _casing = _web = null;
        UpdateHud();
        FocusPlace();
        if (monitor is null || casing is null) return;
        var to = _room.Spot("computer") is { } spot ? _room.ScreenRect(spot) : new Rect2(casing.Position + casing.Size / 2, Vector2.One);
        var tween = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.In);
        float seconds = instant ? 0.01f : 0.3f;
        tween.TweenProperty(casing, "position", to.Position, seconds);
        tween.TweenProperty(casing, "scale", Vector2.One * Math.Max(0.05f, to.Size.X / casing.Size.X), seconds);
        tween.TweenProperty(monitor, "modulate:a", 0f, seconds);
        tween.Chain().TweenCallback(Callable.From(() =>
        {
            monitor.QueueFree();
            _room.Interactive = _note is null && _monitor is null;
        }));
    }

    /// <summary>The computer as large as the window allows (an old monitor: a 4:3 screen in a beige casing with a chin).</summary>
    private void PlaceCasing()
    {
        if (_monitor is null || _casing is null) return;
        var room = _monitor.Size;
        const float aspect = 1.3f;
        var size = new Vector2(Math.Min(room.X * 0.92f, room.Y * 0.95f * aspect), 0);
        size.Y = size.X / aspect;
        _casing.Size = size;
        _casing.Position = (room - size) / 2;
    }

    private static Control Casing(out Control screen)
    {
        var casing = new Control { MouseFilter = MouseFilterEnum.Ignore };
        var shell = new Panel { AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore };
        var plastic = CareerStyle.Box(new Color("d9d1bd"), new Color("a99f87"), 4, 34);
        plastic.ShadowColor = new Color(0, 0, 0, 0.55f);
        plastic.ShadowSize = 30;
        plastic.ShadowOffset = new Vector2(0, 12);
        shell.AddThemeStyleboxOverride("panel", plastic);
        casing.AddChild(shell);

        // The screen sits in a dark recessed bezel; the chin below has the brand, a vent and the power light.
        var bezel = new PanelContainer { AnchorRight = 1, AnchorBottom = 1, OffsetLeft = 42, OffsetTop = 40, OffsetRight = -42, OffsetBottom = -86 };
        var recess = CareerStyle.Box(new Color("1b1d22"), new Color("8e856f"), 6, 20, 14);
        bezel.AddThemeStyleboxOverride("panel", recess);
        casing.AddChild(bezel);
        screen = new Control { ClipContents = true };
        bezel.AddChild(screen);

        var brand = CareerStyle.Text(Loc.T("ARCANUM 486"), 22, new Color("7d735e"));
        brand.SetAnchorsPreset(LayoutPreset.BottomLeft);
        brand.OffsetLeft = 52; brand.OffsetTop = -66; brand.OffsetBottom = -30;
        casing.AddChild(brand);
        for (int i = 0; i < 6; i++)
        {
            var slot = new ColorRect { Color = new Color("b7ad95"), MouseFilter = MouseFilterEnum.Ignore };
            slot.SetAnchorsPreset(LayoutPreset.CenterBottom);
            slot.OffsetLeft = -90 + i * 32; slot.OffsetRight = slot.OffsetLeft + 22; slot.OffsetTop = -54; slot.OffsetBottom = -48;
            casing.AddChild(slot);
        }
        var led = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        var light = CareerStyle.Box(new Color("6dff8a"), null, 0, 7);
        light.ShadowColor = new Color(0.4f, 1f, 0.5f, 0.6f);
        light.ShadowSize = 8;
        led.AddThemeStyleboxOverride("panel", light);
        led.SetAnchorsPreset(LayoutPreset.BottomRight);
        led.OffsetLeft = -74; led.OffsetRight = -60; led.OffsetTop = -56; led.OffsetBottom = -42;
        casing.AddChild(led);
        return casing;
    }

    private void ShowWebPage()
    {
        if (_web is null) return;
        foreach (var child in _web.GetChildren()) child.QueueFree();
        var window = new PanelContainer();
        window.AddThemeStyleboxOverride("panel", CareerStyle.Box(CareerStyle.Chrome, CareerStyle.InkDim, 2));
        window.SetAnchorsPreset(LayoutPreset.FullRect);
        _web.AddChild(window);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 0);
        window.AddChild(column);

        // Title bar.
        var bar = new PanelContainer();
        // A slim bar: about 5 px above and below its text, the room goes to the page.
        var barBox = CareerStyle.Box(CareerStyle.TitleBar, null, 0, 0, 6);
        barBox.ContentMarginTop = barBox.ContentMarginBottom = 3;
        bar.AddThemeStyleboxOverride("panel", barBox);
        var barRow = new HBoxContainer();
        var url = World.Content.StoreName.ToLowerInvariant().Replace(" & ", "and").Replace(' ', '-').Replace("'", "");
        bool mart = _site == Site.Mart && Career.HasCareer && CareerMart.Open(World, CareerRules.DayOf(Career.Now));
        if (!mart && _site == Site.Mart) _site = Site.Store;
        if (_site == Site.Drops && !DropsOpen) _site = Site.Store;
        var dropsName = World.Content.Drops.Name;
        var martName = World.Content.Mart.Name;
        var title = CareerStyle.Text(_site == Site.Mail ? Loc.T($"{World.Content.Mail.Service}  —  Inbox")
            : _site == Site.Drops ? Loc.T($"{dropsName}  —  www.{dropsName.ToLowerInvariant().Replace(' ', '-')}.com")
            : mart ? Loc.T($"{martName}  —  www.{martName.ToLowerInvariant().Replace(' ', '-')}.com") : Loc.T($"{World.Content.StoreName}  —  www.{url}.com"), 20, Colors.White);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.ClipText = true;
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        barRow.AddChild(title);
        var close = CareerStyle.Button("X", () => CloseWeb(), 16);
        CareerStyle.Slim(close, 1);
        close.TooltipText = Loc.T("Close (Esc)");
        barRow.AddChild(close);
        bar.AddChild(barRow);
        column.AddChild(bar);
        _marks.Clear();
        column.AddChild(BrowserTabs());
        // Below the title bar and the tabs, which keep their size, the page's area: only the page is drawn smaller
        // when it needs more room than the screen has.
        _webArea = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, ClipContents = true };
        _webArea.Resized += FitWebWindow;
        column.AddChild(_webArea);
        if (_site == Site.Mail)
        {
            MailSite();
            return;
        }
        if (mart)
        {
            MartSite();
            return;
        }
        if (_site == Site.Drops)
        {
            DropsSite();
            return;
        }

        // The page.
        var page = WebPageBox(CareerStyle.Page, 18);
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 4);
        page.AddChild(body);

        var banner = CareerStyle.Text(World.Content.StoreName, 36, CareerStyle.TitleBar);
        // The banner's font leaves room under its letters: the links come up close to it.
        banner.AddThemeConstantOverride("line_spacing", -8);
        body.AddChild(banner);
        if (!Career.HasCareer)
        {
            SignUpPage(body);
            return;
        }
        // The links wrap onto a second line on a narrow screen instead of widening the page past the monitor.
        var nav = new HFlowContainer();
        nav.AddThemeConstantOverride("h_separation", 18);
        // Selling moved: to the store at its counter, to other players on the forum. The daily matches are in the mailbox.
        var current = _webPage is WebPage.Practice or WebPage.Events or WebPage.Chat or WebPage.Market or WebPage.Matches ? WebPage.Forum : _webPage;
        foreach (var (p, text) in new[] { (WebPage.Forum, World.Content.Forum.Name), (WebPage.Regulars, Loc.T("The regulars")), (WebPage.Challenges, Loc.T("Challenges")), (WebPage.Standings, Loc.T("Standings")), (WebPage.Cards, Loc.T("My log")) })
        {
            var link = CareerStyle.LinkButton(text, p == current);
            _marks["web:" + p.ToString().ToLowerInvariant()] = link;
            if (p == current) PadFocus.Prefer(link);
            link.Pressed += () => { _webPage = p; _forumThread = null; ShowWebPage(); };
            nav.AddChild(link);
        }
        // (The store itself is through the room's door.)
        body.AddChild(nav);
        body.AddChild(new HSeparator());

        var content = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 10);
        body.AddChild(content);
        switch (_webPage)
        {
            case WebPage.Practice or WebPage.Events or WebPage.Forum: ForumPage(content); break;
            case WebPage.Chat: ChatPage(content); break;
            case WebPage.Challenges: ChallengesPage(content); break;
            case WebPage.Market: ForumPage(content); break;
            case WebPage.Cards: CardsPage(content); break;
            case WebPage.Standings: StandingsPage(content); break;
            case WebPage.Regulars: RegularsPage(content); break;
            default: ForumPage(content); break;
        }
    }

    /// <summary>A website's page in the area under the browser's tabs, refitted whenever what it needs changes.</summary>
    private PanelContainer WebPageBox(Color background, int margin)
    {
        var page = new PanelContainer();
        page.AddThemeStyleboxOverride("panel", CareerStyle.Box(background, null, 0, 0, margin));
        _webArea!.AddChild(page);
        page.MinimumSizeChanged += () =>
        {
            if (_webFitQueued) return;
            _webFitQueued = true;
            Callable.From(RefitWebWindow).CallDeferred();
        };
        FitWebWindow();
        return page;
    }

    /// <summary>Keeps the website's page inside the area under the browser's tabs: the page fills it, and if its content
    /// still needs more room than that (a long line that can't wrap), the page alone is drawn smaller until it fits.</summary>
    private void FitWebWindow()
    {
        _webFits = 0;
        ScaleWebWindow(1f);
    }

    /// <summary>
    /// What the page needs changed. Its wrapped text gets taller as the page narrows, so the fit is worked out again a
    /// few times; from there it only gets smaller: a page too tall at one width and too short at the next would be
    /// fitted to one and the other without end.
    /// </summary>
    private void RefitWebWindow()
    {
        _webFitQueued = false;
        if (WebWindow() is not { } window) return;
        ScaleWebWindow(_webFits++ < 4 ? 1f : window.Scale.X);
    }

    private PanelContainer? WebWindow() =>
        _webArea is { } area && IsInstanceValid(area) && !area.IsQueuedForDeletion() && area.GetChildCount() > 0
            && area.GetChild(area.GetChildCount() - 1) is PanelContainer page && !page.IsQueuedForDeletion() ? page : null;

    /// <summary>The website's page at the largest scale (up to the one given) at which it fits its area.</summary>
    private void ScaleWebWindow(float largest)
    {
        if (WebWindow() is not { } window) return;
        var screen = _webArea!.Size;
        if (screen.X <= 0 || screen.Y <= 0) return;
        var need = window.GetCombinedMinimumSize();
        float fit = Math.Min(largest, Math.Min(screen.X / Math.Max(1f, need.X), screen.Y / Math.Max(1f, need.Y)));
        float scale = Math.Max(0.5f, fit >= largest - 0.001f ? largest : fit);
        window.Position = Vector2.Zero;
        window.Scale = Vector2.One * scale;
        window.Size = screen / scale;
    }

    /// <summary>The store's sign-up page (the welcome mail's link): the starter decks on a shelf, each opening its window.</summary>
    private void SignUpPage(VBoxContainer body)
    {
        body.AddChild(CareerStyle.Text(Loc.T("Join the store's league: choose your deck"), 28, CareerStyle.Ink));
        if (Career.Problem is { } problem) body.AddChild(CareerStyle.Text(Loc.Said(problem) + " " + Loc.T("You can start a new career."), 20, CareerStyle.Bad, wrap: true));
        body.AddChild(CareerStyle.Text(Loc.T($"Members play {World.Content.Dailies.PerDay} free daily matches every day against the store's regulars, for cash or boosters. "
            + $"New members get {CareerRules.Money(World.Content.Starter.Cash)} and {World.Content.Starter.Boosters} boosters of this week's featured set "
            + $"({World.SetName(World.FeaturedSet(Today))}). Click a deck to see what it is about:"), 20, CareerStyle.InkDim, wrap: true));
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", 14);
        flow.AddThemeConstantOverride("v_separation", 14);
        Control? first = null;
        foreach (var deck in World.Content.Starter.Decks)
        {
            var tile = StarterTile(deck);
            first ??= tile;
            flow.AddChild(tile);
        }
        body.AddChild(Scrolled(flow));
        PadFocus.Prefer(first);
    }

    /// <summary>The challenge mail's answer: who the regular is, the deck to play and the prize, and the button that plays.</summary>
    private void ChallengeReply(VBoxContainer page, OpponentSpec opponent, string deck)
    {
        var featured = World.FeaturedSet(Today);
        // Who they are on one line: their level, then their style (wrapping beside it).
        var who = new HBoxContainer();
        who.AddThemeConstantOverride("separation", 14);
        var level = CareerStyle.Text($"{LevelStars(opponent.Level)}  {LevelName(opponent.Level)}", 20, CareerStyle.TitleBar);
        level.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        who.AddChild(level);
        var style = CareerStyle.Text(Loc.Content(opponent.Style) + "  " + Loc.T($"Plays {DeckColors(CareerRules.OpponentDeck(State, World, opponent.Id, deck))}.") + (opponent.Rival ? " " + Loc.T("A rival: their decks get better every week.") : ""), 20, CareerStyle.InkDim, wrap: true);
        style.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        who.AddChild(style);
        page.AddChild(who);

        if (DeckPicker(page) is not var (chosen, problems)) return;

        var dailies = World.Content.Dailies;
        var prizes = new HBoxContainer();
        prizes.AddThemeConstantOverride("separation", 12);
        prizes.AddChild(CareerStyle.Text(Loc.T("Prize for a win:"), 22));
        foreach (var (reward, text) in new[] { (CareerRules.CashReward, CareerRules.Money(dailies.Win)), (CareerRules.BoosterReward, Loc.N(dailies.WinBoosters, $"{dailies.WinBoosters} {World.SetName(featured)} booster", $"{dailies.WinBoosters} {World.SetName(featured)} boosters")) })
        {
            var b = CareerStyle.Button((_reward == reward ? "(*) " : "( ) ") + text, () => { _reward = reward; ShowWebPage(); }, 20);
            prizes.AddChild(b);
        }
        page.AddChild(prizes);
        page.AddChild(CareerStyle.Text(Loc.T($"A loss pays {CareerRules.Money(dailies.Loss)}. Leaving a match before it ends counts as a loss."), 18, CareerStyle.InkDim));
        var play = CareerStyle.Button(Loc.T($"Play against {opponent.Name}"), () =>
        {
            try
            {
                Career.Do(new StartDaily(Career.Now, _reward, chosen.Export()));
                Play(chosen, WebPage.Matches);
            }
            catch (CareerRuleException e)
            {
                MenuKit.Toast(this, Loc.Said(e.Message));
                Refresh();
            }
        }, 26, primary: true);
        play.Disabled = problems.Count > 0;
        play.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        page.AddChild(play);
        PadFocus.Prefer(play.Disabled ? null : play);
    }

    private static void Record(VBoxContainer page)
    {
        page.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        page.AddChild(CareerStyle.Text(Loc.T($"Your record: {State.Wins} wins, {State.Losses} losses  ·  {TierText()}"), 18, CareerStyle.InkDim));
    }

    /// <summary>"Regular (45 reputation, 55 to Local favorite)".</summary>
    private static string TierText()
    {
        var tiers = World.Content.Tiers;
        int tier = CareerRules.Tier(State, World);
        return tier + 1 < tiers.Count
            ? Loc.T($"{Loc.Content(tiers[tier].Name)} ({State.Reputation} reputation, {tiers[tier + 1].Reputation - State.Reputation} to {Loc.Content(tiers[tier + 1].Name)})")
            : Loc.T($"{Loc.Content(tiers[tier].Name)} ({State.Reputation} reputation)");
    }

    /// <summary>The career deck chooser (shared by every kind of match) and what keeps the chosen deck from being played; null without decks.</summary>
    /// <param name="format">The format the deck must be legal in (null: Commander or casual, as <paramref name="commander"/> says).</param>
    private (DeckList Deck, List<string> Problems)? DeckPicker(VBoxContainer page, bool commander = false, Arcanum.Data.Formats.FormatRules? format = null)
    {
        format ??= commander ? World.CommanderFormat : Arcanum.Data.Formats.FormatRules.Casual;
        var decks = Career.Decks.List(null).Where(d => (d.FormatId == CareerRules.Commander) == commander).ToList();
        if (decks.Count == 0)
        {
            page.AddChild(CareerStyle.Text(commander
                ? Loc.T("You have no Commander decks: buy a Commander deck at the store or build one with the boxes of cards on your shelf.")
                : Loc.T("You have no decks: build one with the boxes of cards on your shelf."), 22, CareerStyle.Bad, wrap: true));
            return null;
        }
        ref int index = ref commander ? ref _commanderDeckIndex : ref _deckIndex;
        if (!(commander ? _commanderDeckPicked : _deckPicked))
            index = Math.Max(0, decks.FindIndex(d => CareerRules.DeckProblems(Career.Decks.Load(d).Deck, State, World, format).Count == 0));
        index = Math.Clamp(index, 0, decks.Count - 1);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        row.AddChild(CareerStyle.Text(commander ? Loc.T("Your Commander deck:") : Loc.T("Your deck:"), 22));
        var picker = new OptionButton { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(360, 0) };
        foreach (var d in decks) picker.AddItem(d.Name);
        picker.Selected = index;
        picker.ItemSelected += i =>
        {
            if (commander) (_commanderDeckIndex, _commanderDeckPicked) = ((int)i, true);
            else (_deckIndex, _deckPicked) = ((int)i, true);
            ShowWebPage();
        };
        row.AddChild(picker);
        page.AddChild(row);
        var (chosen, _) = Career.Decks.Load(decks[index]);
        var problems = CareerRules.DeckProblems(chosen, State, World, format);
        foreach (var problem in problems.Take(3)) page.AddChild(CareerStyle.Text(problem, 18, CareerStyle.Bad, wrap: true));
        return (chosen, problems);
    }

    /// <summary>Goes to the board for the match just started; afterwards the website opens on <paramref name="back"/>.</summary>
    private static void Play(DeckList deck, WebPage back)
    {
        App.Instance.PendingMatch = Career.Match(deck, Settings.PlayerName, back.ToString());
        OpenOn = back.ToString();
        App.Instance.GoTo(App.GameBoardScene);
    }

    // ---------------------------------------------------------------- the ante chat

    private enum ChatStep { Choose, Stake, Agreed }

    /// <summary>A message of the chat: the player's or the regular's, with cards shown under it.</summary>
    private sealed record ChatLine(bool Mine, string Text, IReadOnlyList<CardKey>? Cards = null);

    // The chat lives on while the player chooses a stake on the desk (another screen).
    private static readonly List<ChatLine> _chat = new();
    private static string _chatWith = "";
    private static DeckList? _chatDeck;
    private static CareerRules.AnteCard? _chatWant;
    private static CardKey? _chatStake;
    private static ChatStep _chatStep;
    private static bool _chatPractice; // a practice game agreed on the forum, not an ante

    /// <summary>A stake chosen on the desk, offered when the chat shows again.</summary>
    private static CardKey? _pickedStake;

    private static string Say(IReadOnlyList<string> lines) => lines.Count == 0 ? "" : Loc.Content(lines[Random.Shared.Next(lines.Count)]);

    /// <summary>Starts a chat with a regular about an ante match: they greet and show what they'd put up.</summary>
    private void OpenChat(string opponentId, DeckList deck)
    {
        var offer = CareerRules.AnteOfferOf(State, World, opponentId, Today);
        _chat.Clear();
        _chatWith = opponentId;
        _chatDeck = deck;
        _chatWant = null;
        _chatPractice = false;
        _chatStep = ChatStep.Choose;
        _chat.Add(new ChatLine(false, Say(World.Content.Ante.Greetings), offer.Cards.Select(c => c.Card).ToList()));
        _webPage = WebPage.Chat;
        ShowWebPage();
    }

    private void ChatPage(VBoxContainer page)
    {
        if (_chatDeck is not { } deck || _chatWith.Length == 0)
        {
            _webPage = WebPage.Forum;
            ForumPage(page);
            return;
        }
        var offer = CareerRules.AnteOfferOf(State, World, _chatWith, Today);
        if (_pickedStake is { } picked && _chatWant is { } wanted && _chatStep == ChatStep.Stake)
        {
            _pickedStake = null;
            OfferStake(offer, wanted, picked);
            return;
        }
        var head = new HBoxContainer();
        var back = CareerStyle.LinkButton(Loc.T("<< Back"));
        back.Pressed += () => { _webPage = WebPage.Forum; ShowWebPage(); };
        head.AddChild(back);
        head.AddChild(CareerStyle.Text(Loc.T($"  Chat with {offer.Opponent.Name}"), 26, CareerStyle.TitleBar));
        page.AddChild(head);

        // The conversation.
        var lines = new VBoxContainer();
        lines.AddThemeConstantOverride("separation", 10);
        foreach (var line in _chat) lines.AddChild(Bubble(line, offer));
        var scroll = new ScrollContainer { FollowFocus = true, SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        lines.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(lines);
        page.AddChild(scroll);
        Callable.From(() => { if (IsInstanceValid(scroll)) scroll.ScrollVertical = int.MaxValue; }).CallDeferred();

        // What the player can say now.
        var reply = new HBoxContainer();
        reply.AddThemeConstantOverride("separation", 10);
        switch (_chatStep)
        {
            case ChatStep.Choose:
                reply.AddChild(CareerStyle.Text(Loc.T("Click the card you want."), 20, CareerStyle.InkDim));
                break;
            case ChatStep.Stake:
                var want = _chatWant!;
                var stakes = Stakes();
                if (stakes.Count == 0)
                {
                    reply.AddChild(CareerStyle.Text(Loc.T("You have nothing to stake."), 20, CareerStyle.Bad));
                    break;
                }
                // The cheapest stake the regular would take is offered first (the dearest when none would do).
                var suggested = stakes.FirstOrDefault(c => CareerRules.AnteAccepted(State, World, want, c, Today));
                if (suggested == default) suggested = stakes[^1];
                reply.AddChild(SmallCard(suggested));
                var choose = new VBoxContainer();
                choose.AddThemeConstantOverride("separation", 8);
                choose.AddChild(CareerStyle.Text(Loc.T($"Your stake: {suggested.Name} · {CareerRules.Money(CareerMarket.Price(State, World, suggested, Today))}"), 20, wrap: true));
                var buttons = new HFlowContainer();
                buttons.AddThemeConstantOverride("h_separation", 10);
                buttons.AddThemeConstantOverride("v_separation", 8);
                buttons.AddChild(CareerStyle.Button(Loc.T("Offer it"), () => OfferStake(offer, want, suggested), 20, primary: true));
                buttons.AddChild(CareerStyle.Button(Loc.T("Choose another card…"), () => PickStake(offer.Opponent.Name), 20));
                buttons.AddChild(CareerStyle.Button(Loc.T("Ask for another card"), () =>
                {
                    _chat.Add(new ChatLine(true, Loc.T("Actually, let me pick another one.")));
                    _chat.Add(new ChatLine(false, Loc.T("Sure, take your time."), offer.Cards.Select(c => c.Card).ToList()));
                    _chatStep = ChatStep.Choose;
                    ShowWebPage();
                }, 18));
                choose.AddChild(buttons);
                choose.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                reply.AddChild(choose);
                break;
            case ChatStep.Agreed:
                reply.AddChild(CareerStyle.Button(Loc.T("Go to the store"), () =>
                {
                    try
                    {
                        if (_chatPractice) Career.Do(new StartPractice(Career.Now, offer.Opponent.Id, deck.Export()));
                        else Career.Do(new StartAnte(Career.Now, offer.Opponent.Id, deck.Export(), _chatStake!.Value.ToString(), _chatWant!.Card.ToString()));
                        _forumThread = null; // the offers change after a match
                        Play(deck, WebPage.Forum);
                    }
                    catch (CareerRuleException e) { MenuKit.Toast(this, Loc.Said(e.Message)); Refresh(); }
                }, 22, primary: true));
                break;
        }
        if (_chatStep != ChatStep.Agreed)
        {
            var leave = CareerStyle.Button(Loc.T("Never mind"), () =>
            {
                _webPage = WebPage.Forum;
                ShowWebPage();
            }, 18);
            leave.SizeFlagsVertical = SizeFlags.ShrinkEnd;
            reply.AddChild(leave);
        }
        page.AddChild(reply);
    }

    /// <summary>The cards the player can stake: every card of the collection but basic lands (not worth it), cheapest first.</summary>
    private static List<CardKey> Stakes() =>
        State.Cards.Select(c => c.Card).Where(c => !World.IsBasicLand(c.Name)).OrderBy(c => CareerMarket.Price(State, World, c, Today)).ToList();

    /// <summary>Choosing the stake on the desk, the deck's cards on the mat with their prices; the chat comes back with it offered.</summary>
    private static void PickStake(string opponent)
    {
        DeckDesk.Picking = new DeckDesk.CardPick(Loc.T($"Choose the card you put up against {opponent}"), Stakes(),
            card => CareerRules.Money(CareerMarket.Price(State, World, card, Today)),
            card =>
            {
                _pickedStake = card;
                OpenOn = nameof(WebPage.Chat);
                App.Instance.GoTo(App.CareerScene);
            },
            () =>
            {
                OpenOn = nameof(WebPage.Chat);
                App.Instance.GoTo(App.CareerScene);
            },
            NotInDecks());
        App.Instance.GoTo(App.DeckDeskScene);
    }

    /// <summary>The player offers a stake for the card they chose: the regular takes it or turns it down.</summary>
    private void OfferStake(CareerRules.AnteOffer offer, CareerRules.AnteCard want, CardKey stake)
    {
        _chat.Add(new ChatLine(true, Loc.T($"How about my {stake.Name}?"), new[] { stake }));
        if (!CareerRules.AnteAccepted(State, World, want, stake, Today))
        {
            _chat.Add(new ChatLine(false, Say(World.Content.Ante.Declines)));
        }
        else
        {
            _chatStake = stake;
            _chat.Add(new ChatLine(false, Say(World.Content.Ante.Accepts)));
            _chat.Add(new ChatLine(false, Say(World.Content.Ante.Farewells)));
            _chatStep = ChatStep.Agreed;
        }
        ShowWebPage();
    }

    /// <summary>One message: the regular's on the left, the player's on the right; the regular's offered cards can be chosen.</summary>
    private Control Bubble(ChatLine line, CareerRules.AnteOffer offer)
    {
        // A bubble takes up to three quarters of the width, its text wrapping inside.
        var row = new HBoxContainer();
        if (line.Mine) row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1 });
        var bubble = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 3 };
        bubble.AddThemeStyleboxOverride("panel", CareerStyle.Box(line.Mine ? new Color("cfe0ff") : new Color("e6e1d6"), null, 0, 12, 12));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        box.AddChild(CareerStyle.Text((line.Mine ? "" : offer.Opponent.Name + ": ") + line.Text, 20, CareerStyle.Ink, wrap: true));
        if (line.Cards is { Count: > 0 } cards)
        {
            var row2 = new HBoxContainer();
            row2.AddThemeConstantOverride("separation", 10);
            bool choosing = !line.Mine && _chatStep == ChatStep.Choose && ReferenceEquals(line, _chat.Last(l => !l.Mine && l.Cards is not null));
            foreach (var card in cards)
            {
                var cell = new VBoxContainer();
                var small = SmallCard(card);
                cell.AddChild(small);
                var price = offer.Cards.FirstOrDefault(c => c.Card == card)?.Value ?? CareerMarket.Price(State, World, card, Today);
                cell.AddChild(CareerStyle.Text(CareerRules.Money(price), 16, CareerStyle.InkDim));
                if (choosing && offer.Cards.FirstOrDefault(c => c.Card == card) is { } wanted)
                {
                    var node = small.GetChild<CardNode>(0);
                    node.MouseDefaultCursorShape = CursorShape.PointingHand;
                    node.Clicked += _ =>
                    {
                        _chatWant = wanted;
                        _chat.Add(new ChatLine(true, Loc.T($"I'll play for your {card.Name}."), new[] { card }));
                        _chat.Add(new ChatLine(false, Say(World.Content.Ante.AskStake)));
                        _chatStep = ChatStep.Stake;
                        ShowWebPage();
                    };
                }
                row2.AddChild(cell);
            }
            box.AddChild(row2);
        }
        bubble.AddChild(box);
        row.AddChild(bubble);
        if (!line.Mine) row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1 });
        return row;
    }

    /// <summary>
    /// After an ante match, over the dimmed room: the card won (gold light coming out of it) or lost (red light), until
    /// the player moves on.
    /// </summary>
    private void ShowAnteResult(CardKey card, bool won, string opponent)
    {
        var glow = won ? CareerStyle.Gold : new Color(0.95f, 0.22f, 0.18f);
        var overlay = new Control { ZIndex = 80, MouseFilter = MouseFilterEnum.Stop };
        overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        var shade = new ColorRect { Color = new Color(0, 0, 0, 0), AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore };
        overlay.AddChild(shade);

        var column = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, AnchorRight = 1, AnchorBottom = 1 };
        column.AddThemeConstantOverride("separation", 26);
        overlay.AddChild(column);
        var title = CareerStyle.Text(won ? Loc.T("You won this card!") : Loc.T("You lost this card"), 44, glow);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(title);

        // The card with light coming out of it, a little larger than the board's preview.
        var size = new Vector2(330, 460);
        var frame = new Control { CustomMinimumSize = size, SizeFlagsHorizontal = SizeFlags.ShrinkCenter, PivotOffset = size / 2 };
        var reach = new Vector2(2.6f, 2.0f);
        var rays = new ColorRect
        {
            Size = size * reach, Position = -size * (reach - Vector2.One) / 2, MouseFilter = MouseFilterEnum.Ignore, ShowBehindParent = true,
            Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/card_rays.gdshader") },
        };
        var light = (ShaderMaterial)rays.Material;
        light.SetShaderParameter("color", glow);
        light.SetShaderParameter("card", Vector2.One / reach);
        frame.AddChild(rays);
        var node = new CardNode { Size = size, SharpImage = true };
        node.Setup(ViewOf(DefinitionOf(card)), showCostPips: false);
        frame.AddChild(node);
        column.AddChild(frame);

        var line = CareerStyle.Text(won ? Loc.T($"{card.Name} is in your collection now, and you keep your own card.")
            : Loc.T($"{card.Name} goes home with {OpponentName(opponent)}."), 22, new Color(1f, 0.95f, 0.85f));
        line.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(line);
        var go = CareerStyle.Button(won ? Loc.T("Nice!") : Loc.T("Next time"), () =>
        {
            var fade = overlay.CreateTween();
            fade.TweenProperty(overlay, "modulate:a", 0f, 0.25);
            fade.TweenCallback(Callable.From(overlay.QueueFree));
        }, 24, primary: won);
        go.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        go.Theme = CareerStyle.Notes;
        column.AddChild(go);
        PadFocus.BackButton(go);
        AddChild(overlay);
        PadFocus.Cover(overlay, go);

        // The room darkens, the card grows in and its glow breathes.
        var tween = overlay.CreateTween();
        tween.TweenProperty(shade, "color:a", 0.78f, 0.35);
        frame.Scale = new Vector2(0.6f, 0.6f);
        tween.Parallel().TweenProperty(frame, "scale", Vector2.One, 0.45).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        light.SetShaderParameter("strength", 0f);
        tween.Parallel().TweenMethod(Callable.From<float>(v => light.SetShaderParameter("strength", v)), 0f, 1f, 0.6);
    }

    private static void ChallengesPage(VBoxContainer page)
    {
        var day = CareerRules.DayOf(Career.Now);
        var monday = DateOnly.FromDayNumber(CareerRules.WeekOf(day) * 7);
        page.AddChild(CareerStyle.Text(Loc.T($"This week's challenges (until {monday.AddDays(6):dddd, MMMM d})"), 26));
        foreach (var challenge in CareerRules.WeekChallenges(State, World, day))
        {
            int progress = Math.Min(challenge.Count, CareerRules.Progress(State, challenge, day));
            bool done = progress >= challenge.Count;
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 14);
            var text = CareerStyle.Text((done ? Loc.T("Done: ") : "") + Loc.Content(challenge.Text), 22, done ? CareerStyle.Good : CareerStyle.Ink);
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(text);
            var prize = string.Join(" + ", new[]
            {
                challenge.Cash > 0 ? CareerRules.Money(challenge.Cash) : null,
                challenge.Boosters > 0 ? Loc.N(challenge.Boosters, $"{challenge.Boosters} booster", $"{challenge.Boosters} boosters") : null,
            }.OfType<string>());
            row.AddChild(CareerStyle.Text(prize, 18, CareerStyle.InkDim));
            var bar = new ProgressBar { MaxValue = challenge.Count, Value = progress, ShowPercentage = false, CustomMinimumSize = new Vector2(180, 18), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            bar.AddThemeStyleboxOverride("background", CareerStyle.Box(new Color("ddd6c8"), CareerStyle.InkDim, 1));
            bar.AddThemeStyleboxOverride("fill", CareerStyle.Box(CareerStyle.Good));
            row.AddChild(bar);
            row.AddChild(CareerStyle.Text($"{progress}/{challenge.Count}", 18, CareerStyle.InkDim));
            page.AddChild(row);
        }
        page.AddChild(new Control { CustomMinimumSize = new Vector2(0, 10) });
        page.AddChild(CareerStyle.Text(Loc.T("Reputation"), 26));
        page.AddChild(CareerStyle.Text(Loc.T($"You are a {TierText()}. Reputation comes from matches and challenges; each tier lets you meet tougher regulars."), 19, CareerStyle.InkDim, wrap: true));
        foreach (var (tier, i) in World.Content.Tiers.Select((t, i) => (t, i)))
        {
            var names = World.Content.Opponents.Where(o => o.Tier == i).Select(o => o.Name).ToList();
            bool reached = State.Reputation >= tier.Reputation;
            page.AddChild(CareerStyle.Text($"{(reached ? "[x]" : "[ ]")} {Loc.Content(tier.Name)} ({tier.Reputation}){(names.Count > 0 ? ": " + string.Join(", ", names) : "")}", 18, reached ? CareerStyle.Ink : CareerStyle.InkDim, wrap: true));
        }
    }

    /// <summary>When an online event starts (in the player's time), and what playing it against the computer pays.</summary>
    private static string OnlineText(EventSpec e, DateOnly day)
    {
        if (e.Online is not { } online) return "";
        var times = online.Starts.Select(t => TimeOnly.TryParseExact(t, "HH:mm", out var utc)
            ? day.ToDateTime(utc, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm") : t);
        var when = " " + Loc.T($"Online at {string.Join(", ", times)} (your time)");
        return online.PvpOnly ? Loc.T($"{when}, online only.")
            : online.Prizes.Count > 0 ? Loc.T($"{when}; online against people it pays its online prizes.")
            : Loc.T($"{when}; against the computer it pays {online.OfflineScale:0%} of the prizes.");
    }

    private void CardsPage(VBoxContainer page)
    {
        page.AddChild(CareerStyle.Text(Loc.T($"{State.CollectionSize} cards in your collection"), 26));
        page.AddChild(CareerStyle.Text(Loc.T("Unopened boosters"), 24, CareerStyle.TitleBar));
        if (State.Sealed.Count == 0) page.AddChild(CareerStyle.Text(Loc.T("None. Win daily matches or buy some at the store."), 20, CareerStyle.InkDim));
        foreach (var (set, count) in State.Sealed)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);
            var name = CareerStyle.Text($"{count} × {World.BoosterName(set)}", 22, wrap: true);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(name);
            row.AddChild(CareerStyle.Button(Loc.T("Open one"), () => OpenBooster(set), 20, primary: true));
            page.AddChild(row);
        }
        page.AddChild(CareerStyle.Text(Loc.T("Latest news"), 24, CareerStyle.TitleBar));
        var notes = new VBoxContainer();
        foreach (var note in Enumerable.Reverse(State.Notes))
            notes.AddChild(CareerStyle.Text(Loc.T($"{note.Utc.ToLocalTime():MMM d, HH:mm}") + "  " + Loc.Said(note.Text), 18, CareerStyle.InkDim, wrap: true));
        page.AddChild(Scrolled(notes));
        if (Career.CloudStatus.Length > 0) page.AddChild(CareerStyle.Text(Career.CloudStatus, 18, CareerStyle.InkDim, wrap: true));
        if (Career.CheckStatus.Length > 0) page.AddChild(CareerStyle.Text(Career.CheckStatus, 18, CareerStyle.InkDim, wrap: true));
        if (Career.CheckedCareerDiffers)
        {
            var back = CareerStyle.Button(Loc.T("Go back to the checked career"), () => MenuKit.Modal(this, Loc.T("Go back to the checked career?"),
                Loc.T("This career will be replaced by the last verified one. A backup of this one is kept."), null,
                (Loc.T("Keep this one"), () => { }), (Loc.T("Go back"), async () => { if (!await Career.TakeCheckedCareerAsync()) MenuKit.Modal(this, Loc.T("The checked career couldn't be fetched"), Loc.T("Try again later."), null, ("OK", () => { })); Refresh(); })), 16);
            back.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
            page.AddChild(back);
        }
        var end = CareerStyle.Button(Loc.T("End this career"), () => MenuKit.Modal(this, Loc.T("End this career?"), Loc.T("Your cards, cash and career decks are gone for good (the save is kept as a backup file)."), null,
            (Loc.T("Keep playing"), () => { }), (Loc.T("End it"), () => { Career.Abandon(); Refresh(); })), 16);
        end.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        page.AddChild(end);
    }

    /// <summary>The career here and the cloud's went on separately: the player keeps one (the other is kept as a backup file).</summary>
    private Task<bool?> AskCloudConflict(CareerSave mine, CareerSave theirs)
    {
        var answer = new TaskCompletionSource<bool?>();
        static string Summary(CareerSave save) =>
            Loc.T($"{save.State.Day:MMM d}, {CareerRules.Money(save.State.Cash)}, {save.State.CollectionSize} cards, last played {save.State.LastUtc.ToLocalTime():MMM d HH:mm}");
        MenuKit.Modal(this, Loc.T("Two careers"),
            Loc.T("You played this career on two computers without syncing, so there are two versions.") + "\n\n"
            + Loc.T($"This computer: {Summary(mine)}") + "\n" + Loc.T($"The cloud: {Summary(theirs)}") + "\n\n"
            + Loc.T("Which one do you keep? The other is saved as a backup file in the career's folder."), null,
            (Loc.T("Decide later"), () => answer.TrySetResult(null)),
            (Loc.T("Use the cloud's"), () => answer.TrySetResult(false)),
            (Loc.T("Keep this computer's"), () => answer.TrySetResult(true)));
        return answer.Task;
    }

    // ---------------------------------------------------------------- the store

    private void OnStore(string id)
    {
        switch (id)
        {
            case "boosters": OpenNote(Loc.T("Boosters"), BoostersNote); break;
            case "precons": OpenNote(Loc.T("Preconstructed decks"), PreconsNote); break;
            case "counter": OpenNote(Loc.T("The counter"), CounterNote); break;
            case "offers": OpenNote(Loc.T("Today's offers"), OffersNote); break;
            case "mats": OpenNote(Loc.T("Playmats"), PlaymatsNote); break;
        }
    }

    private Action<VBoxContainer>? _noteContent;
    private string _noteTitle = "";

    /// <summary>A note over the store's picture (the picture dims and stops reacting until it closes).</summary>
    private void OpenNote(string title, Action<VBoxContainer> content)
    {
        _noteTitle = title;
        _noteContent = content;
        _store.Interactive = false;
        _note?.QueueFree();
        _note = new Control { ZIndex = 20, MouseFilter = MouseFilterEnum.Stop };
        _note.SetAnchorsPreset(LayoutPreset.FullRect);
        _note.Theme = CareerStyle.Notes;
        _note.AddChild(new ColorRect { Color = new Color(0, 0, 0, 0.45f), AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore });
        AddChild(_note);
        MoveChild(_note, _hud.GetIndex());
        DrawNote();
        UpdateHud();
        FocusPlace();
    }

    private void DrawNote()
    {
        if (_note is null || _noteContent is null) return;
        while (_note.GetChildCount() > 1) { var c = _note.GetChild(1); _note.RemoveChild(c); c.QueueFree(); }
        var paper = new PanelContainer { AnchorLeft = 0.2f, AnchorRight = 0.8f, AnchorTop = 0.1f, AnchorBottom = 0.92f };
        paper.AddThemeStyleboxOverride("panel", CareerStyle.Box(CareerStyle.Paper, CareerStyle.PaperEdge, 4, 6, 24));
        _note.AddChild(paper);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 12);
        paper.AddChild(box);
        var head = new HBoxContainer();
        var title = CareerStyle.Text(_noteTitle, 34, CareerStyle.PaperEdge);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(title);
        head.AddChild(CareerStyle.Button("X", CloseNote, 20));
        box.AddChild(head);
        _noteContent(box);
    }

    private void CloseNote()
    {
        _note?.QueueFree();
        _note = null;
        _noteContent = null;
        _store.Interactive = true;
        UpdateHud();
        FocusPlace();
    }

    private void RefreshNote()
    {
        DrawNote();
        Refresh();
    }

    // The week's shipment notice: the store owner's handwriting on a taped-up card.
    private static readonly Color NoticeFill = new("e7d5ad");
    private static readonly Color NoticeEdge = new("a88848");
    private static readonly Color NoticeTitle = new("7a4e12");
    private static readonly Color NoticeText = new("5a4a30");

    private void BoostersNote(VBoxContainer box)
    {
        var day = CareerRules.DayOf(Career.Now);
        var featured = World.FeaturedSet(day);
        bool standardOnly = CareerMart.StandardBoostersOnly(World, day);
        var sets = World.Content.Sets.Where(s => World.StoreSellsBoosters(s, day)).ToList();
        var shipment = sets.FirstOrDefault(s => World.IsShipment(s, day));
        box.AddChild(CareerStyle.Text(standardOnly
            ? Loc.T($"This week's boosters and every booster still in Standard. You have {CareerRules.Money(State.Cash)}.")
            : Loc.T($"Every kind of booster each set was sold in. You have {CareerRules.Money(State.Cash)}."), 22, CareerStyle.InkDim, wrap: true));
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 8);
        if (shipment is not null)
        {
            // Inner padding all round: nothing touches the notice's dashed edge.
            var notice = new DashedPanel { Radius = 6, Fill = NoticeFill, Line = NoticeEdge, LineWidth = 2, Dash = 6 };
            var pad = new StyleBoxFlat { BgColor = Colors.Transparent, ContentMarginLeft = 24, ContentMarginRight = 24, ContentMarginTop = 18, ContentMarginBottom = 18 };
            notice.AddThemeStyleboxOverride("panel", pad);
            var inside = new VBoxContainer();
            inside.AddThemeConstantOverride("separation", 8);
            var stories = World.Content.Shipments;
            var story = stories.Count == 0 ? null : stories[CareerRandom.For(State.Seed, "shipment", CareerRules.WeekOf(day)).Next(stories.Count)];
            string setName = World.SetName(shipment);
            inside.AddChild(CareerStyle.Text(Loc.T("★ This week only: ") + (story is null ? Loc.T($"{setName} is back") : Loc.Content(story.Title).ToLowerInvariant()), 22, NoticeTitle, wrap: true));
            if (story is not null)
            {
                inside.AddChild(CareerStyle.Text($"\"{Loc.Content(story.Text).Replace("{set}", setName)}\"", 18, NoticeText, wrap: true));
                var signed = CareerStyle.Text($"— {World.Content.Mail.Owner}", 18, NoticeText);
                signed.HorizontalAlignment = HorizontalAlignment.Right;
                inside.AddChild(signed);
            }
            var rows = new VBoxContainer();
            rows.AddThemeConstantOverride("separation", 8);
            BoosterRows(rows, shipment, day, featured, Loc.T(" (this week)"), World.BoosterKinds(shipment, day), canBuy: true);
            inside.AddChild(rows);
            notice.AddChild(inside);
            list.AddChild(notice);
            list.AddChild(CareerStyle.Text(Loc.T("STANDARD"), 18, CareerStyle.PaperEdge));
        }
        foreach (var set in sets)
            if (set != shipment) BoosterRows(list, set, day, featured, "  (featured)", World.BoosterKinds(set, day), canBuy: true);
        // Boosters the player has of sets no longer on the rack (bought on the market, or before): open them here.
        var others = State.Sealed.Where(s => s.Value > 0).Select(s => CareerRules.ParseSealed(s.Key))
            .Where(s => World.Sets.ContainsKey(s.Set) && !World.BoosterKinds(s.Set, day).Contains(s.Kind))
            .GroupBy(s => s.Set).OrderBy(g => World.Content.Sets.ToList().IndexOf(g.Key)).ToList();
        if (others.Count > 0)
        {
            list.AddChild(CareerStyle.Text(Loc.T("YOUR OTHER BOOSTERS"), 18, CareerStyle.PaperEdge));
            foreach (var group in others)
                BoosterRows(list, group.Key, day, featured, "", group.Select(s => s.Kind).OrderBy(k => k is null ? "" : k).ToList(), canBuy: false);
        }
        box.AddChild(Scrolled(list));
        if (standardOnly)
            box.AddChild(CareerStyle.Text(Loc.T($"Older boosters turn up on {World.Content.Mart.Name} now and then."), 18, CareerStyle.InkDim, wrap: true));
    }

    /// <summary>A set's rows in the boosters note: each kind with its price, Buy and Open (equal-width buttons).</summary>
    private void BoosterRows(VBoxContainer list, string set, DateOnly day, string featured, string featuredMark, IReadOnlyList<string?> kinds, bool canBuy)
    {
        {
            bool first = true;
            foreach (var kind in kinds)
            {
                var key = CareerRules.SealedKey(set, kind);
                int price = canBuy ? World.StoreBoosterPrice(set, kind, day) : 0;
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 12);
                var name = CareerStyle.Text(World.BoosterName(key) + (first && set.Equals(featured, StringComparison.OrdinalIgnoreCase) ? featuredMark : ""), first ? 22 : 20,
                    first ? CareerStyle.Ink : CareerStyle.PaperEdge, wrap: true); // a long name takes two lines instead of widening the note
                name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                name.VerticalAlignment = VerticalAlignment.Center;
                if (World.Sets[set].BoosterOf(kind) is { Description.Length: > 0 } spec)
                {
                    name.TooltipText = Loc.Content(spec.Description);
                    name.MouseFilter = MouseFilterEnum.Pass;
                }
                row.AddChild(name);
                int owned = State.Sealed.GetValueOrDefault(key);
                if (owned > 0) row.AddChild(CareerStyle.Text(Loc.T($"{owned} unopened"), 18, CareerStyle.InkDim));
                var buy = CareerStyle.Button(Loc.T($"Buy · {CareerRules.Money(price)}"), () => { Try(() => Career.Do(new BuyBooster(Career.Now, set, kind))); RefreshNote(); }, 20, primary: true);
                buy.Disabled = State.Cash < price;
                buy.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                buy.CustomMinimumSize = new Vector2(170, 0);
                if (canBuy) row.AddChild(buy);
                else buy.Free();
                var open = CareerStyle.Button(Loc.T("Open"), () => OpenBooster(key), 20);
                open.Disabled = owned == 0;
                open.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                open.CustomMinimumSize = new Vector2(80, 0);
                row.AddChild(open);
                list.AddChild(row);
                first = false;
            }
        }
    }

    private static bool _sellingAtCounter;

    /// <summary>The counter: the case of singles the store sells today, or the store buying the player's cards.</summary>
    private void CounterNote(VBoxContainer box)
    {
        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 18);
        foreach (var (selling, text) in new[] { (false, Loc.T("Singles case")), (true, Loc.T("Sell to the store")) })
        {
            var tab = CareerStyle.LinkButton(text, selling == _sellingAtCounter, 22);
            tab.AddThemeStyleboxOverride("focus", new StyleBoxEmpty()); // on paper the d-pad's ring marks it, not the website's highlight
            tab.Pressed += () => { _sellingAtCounter = selling; DrawNote(); };
            tabs.AddChild(tab);
        }
        box.AddChild(tabs);
        if (_sellingAtCounter)
        {
            CollectionList(box, CareerStyle.Ink);
            return;
        }
        var day = CareerRules.DayOf(Career.Now);
        var singles = CareerRules.StoreSingles(State, World, day);
        if (singles.Count == 0)
        {
            box.AddChild(CareerStyle.Text(Loc.T("The case is being set up: the store starts selling singles soon."), 20, CareerStyle.InkDim, wrap: true));
            return;
        }
        box.AddChild(CareerStyle.Text(Loc.T($"Today's singles at the store's prices (the case changes every day). You have {CareerRules.Money(State.Cash)}."), 18, CareerStyle.InkDim, wrap: true));
        var grid = new HFlowContainer();
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 14);
        foreach (var single in singles)
        {
            var cell = new VBoxContainer { CustomMinimumSize = new Vector2(130, 0) };
            cell.AddThemeConstantOverride("separation", 4);
            cell.AddChild(SmallCard(single.Card));
            if (ArtTag(single.Card, single.Art) is { } tag) cell.AddChild(CareerStyle.Text(tag, 14, CareerStyle.PaperEdge));
            bool sold = CareerRules.SingleBought(State, day, single.Index);
            var buy = CareerStyle.Button(sold ? Loc.T("Sold") : CareerRules.Money(single.Price), () =>
            {
                Try(() =>
                {
                    Career.Do(new BuySingle(Career.Now, single.Index));
                    MenuKit.Toast(this, Loc.T($"{single.Card.Name} is yours."));
                });
                RefreshNote();
            }, 18, primary: true);
            buy.Disabled = sold || State.Cash < single.Price;
            cell.AddChild(buy);
            grid.AddChild(cell);
        }
        box.AddChild(Scrolled(grid));
    }

    /// <summary>"foil", "surge foil", "foil-etched" or the special treatment's name ("galaxy foil").</summary>
    private string FoilWord(CardKey card) => card.Surge ? Loc.T("surge foil") : card.Etched ? Loc.T("foil-etched") : Cards.SpecialFoil(card.Name, card.Set, card.Number) switch
    {
        "fracture" => Loc.T("fracture foil"),
        "ripple" => Loc.T("ripple foil"),
        "galaxy" => Loc.T("galaxy foil"),
        "halo" => Loc.T("halo foil"),
        "confetti" => Loc.T("confetti foil"),
        "dazzle" => Loc.T("dazzle foil"),
        "mana" => Loc.T("mana foil"),
        "dragonscale" => Loc.T("dragonscale foil"),
        "textured" => Loc.T("textured foil"),
        "raised" => Loc.T("raised foil"),
        "embossed" => Loc.T("embossed foil"),
        "double rainbow" => Loc.T("double rainbow foil"),
        "rainbow" => Loc.T("rainbow foil"),
        "neon ink" => Loc.T("neon ink foil"),
        "invisible ink" => Loc.T("invisible ink foil"),
        "facet" => Loc.T("facet foil"),
        "silver scroll" => Loc.T("silver scroll foil"),
        "gleaming gold" => Loc.T("gleaming gold foil"),
        "cosmic" => Loc.T("cosmic foil"),
        "singularity" => Loc.T("singularity foil"),
        _ => "foil",
    };

    /// <summary>"Foil", "Special art", "Special art · foil" (collector-only arts say so), or null for a plain card.</summary>
    private string? ArtTag(CardKey card, CardArt art)
    {
        var parts = new List<string>();
        if (art == CardArt.SpecialPlay) parts.Add(Loc.T("Special art"));
        if (art == CardArt.SpecialCollector) parts.Add(Loc.T("Collector art"));
        if (card.Surge) parts.Add(Loc.T("Surge foil"));
        else if (card.Etched) parts.Add(Loc.T("Foil-etched"));
        else if (card.Foil) parts.Add(FoilWord(card) switch { var word => char.ToUpperInvariant(word[0]) + word[1..] });
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>The regulars' offers of the day: a bargain and a trade, each with its cards.</summary>
    private void OffersNote(VBoxContainer box)
    {
        var day = State.Day < CareerRules.DayOf(Career.Now) ? CareerRules.DayOf(Career.Now) : State.Day;
        var offers = CareerRules.Offers(State, World, day);
        box.AddChild(CareerStyle.Text(Loc.T("The regulars' offers change every day. Hover a card to see it."), 20, CareerStyle.InkDim, wrap: true));
        if (offers.Count == 0) box.AddChild(CareerStyle.Text(Loc.T("Nothing today."), 22));
        foreach (var offer in offers)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 16);
            var who = OpponentName(offer.OpponentId);
            var get = CardKey.Parse(offer.Get);
            CardKey? give = offer.Give.Length > 0 ? CardKey.Parse(offer.Give) : null;
            row.AddChild(SmallCard(get));
            var text = offer.Kind == CareerRules.Bargain
                ? Loc.T($"{who} needs cash and sells {get.Name} for {CareerRules.Money(offer.Price)} (it's worth {CareerRules.Money(World.Value(get))}).")
                : Loc.T($"{who} offers {get.Name} for your {give!.Value.Name}. You have {State.OwnedByName(give.Value.Name)}.");
            var label = CareerStyle.Text(text, 20, CareerStyle.Ink, wrap: true);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(label);
            if (give is { } asked) row.AddChild(SmallCard(asked));
            bool taken = CareerRules.OfferTaken(State, day, offer.Index);
            var take = CareerStyle.Button(taken ? Loc.T("Taken") : offer.Kind == CareerRules.Bargain ? Loc.T("Buy") : Loc.T("Trade"), () =>
            {
                Try(() =>
                {
                    Career.Do(new TakeOffer(Career.Now, offer.Index));
                    MenuKit.Toast(this, Loc.T($"{get.Name} is yours."));
                });
                RefreshNote();
            }, 20, primary: true);
            take.Disabled = taken || (offer.Kind == CareerRules.Bargain ? State.Cash < offer.Price : State.OwnedByName(give!.Value.Name) == 0);
            take.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(take);
            box.AddChild(row);
        }
    }

    /// <summary>A card small enough for a row, its preview on hover.</summary>
    private Control SmallCard(CardKey key)
    {
        var size = new Vector2(110, 153);
        var holder = new Control { CustomMinimumSize = size };
        var node = new CardNode { Size = size };
        node.Setup(ViewOf(DefinitionOf(key)), showCostPips: false);
        node.HoverStarted += _ => ShowPreview(DefinitionOf(key), holder);
        node.HoverEnded += _ => _preview.Visible = false;
        holder.AddChild(node);
        return holder;
    }

    private void PreconsNote(VBoxContainer box)
    {
        box.AddChild(CareerStyle.Text(Loc.T($"The cards go into your collection and the deck into your decks. You have {CareerRules.Money(State.Cash)}."), 20, CareerStyle.InkDim, wrap: true));
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 8);
        foreach (var precon in World.Content.Precons)
        {
            var decks = precon.AllDecks.Select(d => (Name: d, Deck: World.Deck(d))).ToList();
            int price = World.PreconPrice(precon);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);
            var name = CareerStyle.Text(precon.Name ?? DeckTitle(precon.Deck), 20);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.TooltipText = (precon.RandomDecks > 0 ? Loc.T($"{precon.RandomDecks} of these {decks.Count} decks, picked at random:") + "\n\n" : "")
                               + string.Join("\n\n", decks.Select(d => decks.Count > 1 ? $"{DeckTitle(d.Name)}\n{DeckSummary(d.Deck)}" : DeckSummary(d.Deck)))
                               + (precon.Boosters > 0 && precon.BoosterSet is { } packed ? "\n\n" + Loc.N(precon.Boosters, $"With {precon.Boosters} {World.BoosterName(CareerRules.SealedKey(packed, null))}.", $"With {precon.Boosters} {World.BoosterName(CareerRules.SealedKey(packed, null))}s.") : "");
            name.MouseFilter = MouseFilterEnum.Pass;
            row.AddChild(name);
            var buy = CareerStyle.Button(Loc.T($"Buy · {CareerRules.Money(price)}"), () =>
            {
                Try(() =>
                {
                    var bought = Career.Do(new BuyPrecon(Career.Now, precon.Deck)).Decks;
                    foreach (var (deckName, deck) in decks.Where(d => bought.Contains(d.Name)))
                        Career.Decks.Save(UniqueDeckName(DeckTitle(deckName)), deck.Commander.Count > 0 ? CareerRules.Commander : "casual", deck);
                    MenuKit.Toast(this, precon.RandomDecks > 0 ? Loc.T($"You got {string.Join(", ", bought.Select(d => DeckTitle(d).Split(" (")[0]))}")
                        : precon.Boosters > 0 ? Loc.T("Added to your collection and your decks, the boosters to your sealed products") : Loc.T("Added to your collection and your decks"));
                });
                RefreshNote();
            }, 18, primary: true);
            buy.Disabled = State.Cash < price;
            row.AddChild(buy);
            list.AddChild(row);
        }
        box.AddChild(Scrolled(list));
    }

    /// <summary>The store's playmats: buying one puts it on the table at the player's matches; the ones owned can be swapped.</summary>
    private void PlaymatsNote(VBoxContainer box)
    {
        box.AddChild(CareerStyle.Text(Loc.T($"Your playmat goes on the table at your matches and events. You have {CareerRules.Money(State.Cash)}."), 20, CareerStyle.InkDim, wrap: true));
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 8);
        foreach (var (id, label) in BoardStyle.Playmats.Prepend(("", Loc.T("No playmat"))))
        {
            int price = World.Content.Playmats.GetValueOrDefault(id);
            if (id.Length > 0 && price == 0) continue; // not sold here
            bool owned = id.Length == 0 || State.Playmats.Contains(id), onTable = State.Playmat == id;
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 16);
            var swatch = new Control { CustomMinimumSize = new Vector2(132, 66), MouseFilter = MouseFilterEnum.Ignore };
            if (id.Length > 0)
            {
                var mat = new TableMat { AnchorLeft = 0, AnchorTop = 0, AnchorRight = 1, AnchorBottom = 1, OffsetLeft = 4, OffsetTop = 4, OffsetRight = -4, OffsetBottom = -6 };
                mat.SetStyle(id);
                swatch.AddChild(mat);
            }
            row.AddChild(swatch);
            var name = CareerStyle.Text(label.Replace(" (default)", ""), 20);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(name);
            Button button;
            if (onTable) (button = CareerStyle.Button(Loc.T("On the table"), () => { }, 18)).Disabled = true;
            else if (owned) button = CareerStyle.Button(Loc.T("Use"), () => { Try(() => Career.Do(new UsePlaymat(Career.Now, id))); RefreshNote(); }, 18);
            else
            {
                button = CareerStyle.Button(Loc.T($"Buy · {CareerRules.Money(price)}"), () =>
                {
                    Try(() => { Career.Do(new BuyPlaymat(Career.Now, id)); MenuKit.Toast(this, Loc.T("Your new playmat goes on the table")); });
                    RefreshNote();
                }, 18, primary: true);
                button.Disabled = State.Cash < price;
            }
            button.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(button);
            list.AddChild(row);
        }
        box.AddChild(Scrolled(list));
    }

    private static string UniqueDeckName(string name)
    {
        var taken = Career.Decks.List(null).Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(name)) return name;
        for (int i = 2; ; i++)
            if (!taken.Contains($"{name} {i}")) return $"{name} {i}";
    }

    // ---------------------------------------------------------------- selling cards (website and counter)

    private void CollectionList(VBoxContainer box, Color ink)
    {
        box.AddChild(MarketNews());
        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", 10);
        var search = new LineEdit { Text = _filter, PlaceholderText = CardSearchBox.Placeholder, CustomMinimumSize = new Vector2(420, 0) };
        var filter = CardSearchBox.Read(search, Cards);
        search.TextSubmitted += text => { _filter = text; Redraw(); };
        top.AddChild(search);
        top.AddChild(CareerStyle.Button(Loc.T("Filter"), () => { _filter = search.Text; Redraw(); }, 18));
        top.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var extras = Extras();
        var sellExtras = CareerStyle.Button(Loc.T($"Sell extras ({extras.Sum(e => e.Count)}) · {CareerRules.Money(extras.Sum(e => SellPrice(e.Card) * e.Count))}"), () =>
            MenuKit.Modal(this, Loc.T("Sell extras?"), Loc.T($"Sell every copy beyond the fourth of each card (or beyond what your decks use): {extras.Sum(e => e.Count)} cards for {CareerRules.Money(extras.Sum(e => SellPrice(e.Card) * e.Count))}?"), null,
                (Loc.T("Cancel"), () => { }), (Loc.T("Sell"), () => { Try(() => { foreach (var (card, count) in Extras()) Career.Do(new SellCard(Career.Now, card.ToString(), count)); }); Redraw(); })), 18);
        sellExtras.Disabled = extras.Count == 0;
        top.AddChild(sellExtras);
        box.AddChild(top);

        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 2);
        var cards = State.Cards
            .Where(c => _filter.Length == 0 || Cards.Find(c.Card.Name) is { } entry && filter.Matches(entry, c.Card.Set, c.Card.Number, c.Card.Foil))
            .OrderByDescending(c => SellPrice(c.Card)).ThenBy(c => c.Card.Name).ToList();
        foreach (var (card, count) in cards.Take(300))
        {
            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Stop };
            row.AddThemeConstantOverride("separation", 12);
            var name = CareerStyle.Text($"{count} × {card.Name}{(card.Foil ? $" ({FoilWord(card)})" : "")}", 19, ink);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.ClipText = true;
            row.AddChild(name);
            row.AddChild(CareerStyle.Text(card.Set.Length > 0 ? $"{card.Set} #{card.Number}" : "", 16, CareerStyle.InkDim));
            int price = SellPrice(card);
            double factor = CareerMarket.Factor(State, World, card.Name, Today);
            if (price > 0 && Math.Abs(factor - 1) >= 0.05)
                row.AddChild(CareerStyle.Text($"{(factor > 1 ? "+" : "")}{(factor - 1) * 100:0}%", 16, factor > 1 ? CareerStyle.Good : CareerStyle.Bad));
            var sell = CareerStyle.Button(price > 0 ? Loc.T($"Sell · {CareerRules.Money(price)}") : Loc.T("Not bought"), () => SellOne(card, price), 16);
            sell.CustomMinimumSize = new Vector2(150, 0);
            sell.Disabled = price == 0;
            row.AddChild(sell);
            var def = DefinitionOf(card);
            row.MouseEntered += () => ShowPreview(def, row);
            row.MouseExited += () => _preview.Visible = false;
            list.AddChild(row);
        }
        if (cards.Count > 300) list.AddChild(CareerStyle.Text(Loc.T($"…and {cards.Count - 300} more: filter by name to find them."), 18, CareerStyle.InkDim));
        box.AddChild(Scrolled(list));
    }

    /// <summary>
    /// Sells a copy; when a deck needs it (by name, or that printing) it asks first, while copies no deck uses sell
    /// straight away.
    /// </summary>
    private void SellOne(CardKey card, int price)
    {
        void Sell() { Try(() => Career.Do(new SellCard(Career.Now, card.ToString(), 1))); Redraw(); }
        var uses = DeckUses();
        int byName = State.OwnedByName(card.Name) - 1, printing = State.Owned(card) - 1;
        var decks = uses.Where(d => d.Names.GetValueOrDefault(card.Name) > byName || d.Printings.GetValueOrDefault(card.ToString()) > printing)
            .Select(d => d.Name).ToList();
        if (decks.Count == 0 || World.IsBasicLand(card.Name)) { Sell(); return; }
        MenuKit.Modal(this, Loc.T("Sell a card from your decks?"),
            Loc.T($"{card.Name} is in {string.Join(", ", decks)}. Sell it for {CareerRules.Money(price)} anyway?"), null,
            (Loc.T("Cancel"), () => { }), (Loc.T("Sell"), Sell));
    }

    /// <summary>The career's decks: copies each uses of every card, by name and by printing.</summary>
    private static List<(string Name, Dictionary<string, int> Names, Dictionary<string, int> Printings)> DeckUses() =>
        Career.Decks.List(null).Select(info =>
        {
            var entries = Career.Decks.Load(info).Deck is var deck ? deck.Main.Concat(deck.Sideboard).Concat(deck.Commander).ToList() : new();
            var names = entries.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(e => e.Count), StringComparer.OrdinalIgnoreCase);
            var printings = entries.Where(e => e.Set is not null).GroupBy(e => CardKey.Of(e).ToString()).ToDictionary(g => g.Key, g => g.Sum(e => e.Count));
            return (info.Name, names, printings);
        }).ToList();

    /// <summary>The career's day now (the day the website shows).</summary>
    private static DateOnly Today => CareerRules.DayOf(Career.Now) is var now && (!Career.HasCareer || now > State.Day) ? now : State.Day;

    private static int SellPrice(CardKey card) => CareerMarket.SellPrice(State, World, card, Today);

    /// <summary>The week's market: who won the store's tournaments, and what that does to their cards.</summary>
    private static Control MarketNews()
    {
        var wins = CareerMarket.Meta(State, World, CareerRules.WeekOf(Today));
        var text = Loc.T($"{string.Join(Loc.T(" and "), wins.Select(w => $"{w.Opponent.Name} ({DeckColors(w.Deck)})"))} won this week's tournaments.") + " "
            + Loc.T($"Their cards are in demand; {World.SetName(World.FeaturedSet(Today))}, this week's featured set, sells a little lower.");
        return CareerStyle.Text(Loc.T("This week at the store: ") + text, 18, CareerStyle.InkDim, wrap: true);
    }

    /// <summary>Redraws whichever panel lists the collection (the website or a note).</summary>
    private void Redraw()
    {
        _preview.Visible = false;
        if (_note is not null) DrawNote();
        Refresh();
    }

    /// <summary>
    /// Copies beyond the fourth of each card, or beyond what a deck uses when that's more (by name, keeping the printings
    /// decks use, then the most valuable); basic lands left out.
    /// </summary>
    private static List<(CardKey Card, int Count)> Extras() => Beyond(used => Math.Max(4, used), sellable: true);

    /// <summary>
    /// The copies of each printing no deck uses (<see cref="CardKey"/> text: copies), counted as <see cref="Extras"/> does
    /// with nothing kept beyond what the decks use; basic lands left out.
    /// </summary>
    internal static Lazy<Dictionary<string, int>> NotInDecks() =>
        new(() => Beyond(used => used, sellable: false).ToDictionary(e => e.Card.ToString(), e => e.Count));

    /// <summary>
    /// Copies beyond what is kept of each card (<paramref name="keepOf"/>: from the most any deck uses), keeping first the
    /// printings decks use, then the most valuable; basic lands left out, and cards the counter doesn't buy when only
    /// <paramref name="sellable"/> ones count.
    /// </summary>
    private static List<(CardKey Card, int Count)> Beyond(Func<int, int> keepOf, bool sellable)
    {
        var extras = new List<(CardKey, int)>();
        var uses = DeckUses();
        foreach (var group in State.Cards.GroupBy(c => c.Card.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (World.IsBasicLand(group.Key) || sellable && group.All(c => SellPrice(c.Card) == 0)) continue;
            int keep = keepOf(uses.Select(d => d.Names.GetValueOrDefault(group.Key)).DefaultIfEmpty().Max());
            foreach (var (card, count) in group.OrderByDescending(c => uses.Any(d => d.Printings.ContainsKey(c.Card.ToString()))).ThenByDescending(c => World.Value(c.Card)))
            {
                int kept = Math.Min(keep, count);
                keep -= kept;
                if (count > kept) extras.Add((card, count - kept));
            }
        }
        return extras;
    }

    // ---------------------------------------------------------------- opening boosters

    /// <summary>Opens an unopened booster (its key: the set code, ":collector" after it for a collector booster).</summary>
    private void OpenBooster(string key)
    {
        var (set, kind) = CareerRules.ParseSealed(key);
        List<PoolCard> cards;
        try { cards = Career.Do(new OpenBooster(Career.Now, set, kind)).Cards.ToList(); }
        catch (CareerRuleException e)
        {
            MenuKit.Toast(this, Loc.Said(e.Message));
            return;
        }
        Refresh();
        if (_note is not null) DrawNote();
        int left = State.Sealed.GetValueOrDefault(key);
        BoosterOpening? opening = null;
        if (BoosterOpening.Available && Settings.Current.BoosterOpening != "skip" && World.Sets.TryGetValue(set, out var definition))
        {
            var spec = definition.BoosterOf(kind);
            opening = new BoosterOpening(spec?.PackImage ?? definition.PackImage,
                spec?.PackImage is not null ? spec.PackImageSeals ?? (0.07, 0.06) : definition.PackImageSeals,
                World.BoosterName(key), automatic: Settings.Current.BoosterOpening == "auto") { Front = spec?.PackFront };
        }
        ShowOpened(World.BoosterName(key), cards, opening, Loc.T($"Open another ({left} left)"), left > 0 ? () => OpenBooster(key) : null);
    }

    /// <summary>
    /// What a pack held, over the screen: its cards turn over once <paramref name="opening"/> (the pack in 3D, null for
    /// none) tears open; <paramref name="another"/> opens the next one (null: the button is off).
    /// </summary>
    private void ShowOpened(string title, IReadOnlyList<PoolCard> cards, BoosterOpening? opening, string anotherText, Action? another)
    {
        var overlay = new Control { ZIndex = 60, MouseFilter = MouseFilterEnum.Stop, Theme = CareerStyle.Notes };
        overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        overlay.AddChild(new ColorRect { Color = new Color(0, 0, 0, 0.8f), AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore });
        var box = new VBoxContainer { AnchorRight = 1, AnchorBottom = 1, OffsetLeft = 40, OffsetTop = 40, OffsetRight = -40, OffsetBottom = -30 };
        box.AddThemeConstantOverride("separation", 16);
        overlay.AddChild(box);
        box.AddChild(CareerStyle.Text(title, 34, CareerStyle.Gold));
        var flow = new Control { MouseFilter = MouseFilterEnum.Pass };
        var nodes = new List<CardNode>();
        foreach (var card in cards)
        {
            var cardKey = CardKey.Of(card);
            var holder = new Control { CustomMinimumSize = TileSize };
            var node = new CardNode { Size = TileSize };
            holder.AddChild(node);
            node.Setup(ViewOf(DefinitionOf(cardKey)), showCostPips: false);
            node.HoverStarted += _ => ShowPreview(DefinitionOf(cardKey), holder);
            node.HoverEnded += _ => _preview.Visible = false;
            PadFocus.Pressable(node);
            node.TooltipText = Loc.T($"{card.Rarity}{(card.Foil ? $" · {FoilWord(cardKey)}" : "")} · sells for {CareerRules.Money(SellPrice(cardKey))}");
            flow.AddChild(holder);
            nodes.Add(node);
        }
        box.AddChild(MenuKit.FittedCards(flow, cards.Count, TileSize, 10));
        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 12);
        var again = CareerStyle.Button(anotherText, () => { overlay.QueueFree(); _preview.Visible = false; another?.Invoke(); }, 22, primary: true);
        again.Disabled = another is null;
        actions.AddChild(again);
        var done = CareerStyle.Button(Loc.T("Done"), () => { overlay.QueueFree(); _preview.Visible = false; }, 22);
        PadFocus.BackButton(done);
        actions.AddChild(done);
        box.AddChild(actions);
        AddChild(overlay);
        PadFocus.Cover(overlay);
        MoveChild(_preview, GetChildCount() - 1);

        // The booster opens in 3D first, then the cards turn over.
        if (opening is not null)
        {
            foreach (var node in nodes) node.Modulate = Colors.Transparent;
            opening.Opened += _ => Reveal(nodes);
            // The buttons go to the first card once the pack is gone.
            opening.TreeExited += () => Callable.From(() => { if (IsInstanceValid(overlay) && !overlay.IsQueuedForDeletion()) PadFocus.Prefer(nodes.FirstOrDefault()); }).CallDeferred();
            overlay.AddChild(opening);
        }
        else PadFocus.Prefer(nodes.FirstOrDefault());
    }

    private static void Reveal(List<CardNode> nodes)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (!IsInstanceValid(node)) continue;
            var tween = node.CreateTween();
            tween.TweenInterval(i * 0.06);
            tween.TweenProperty(node, "modulate", Colors.White, 0.25);
        }
    }

    // ---------------------------------------------------------------- helpers

    private static string OpponentName(string id) => World.Content.Opponents.FirstOrDefault(o => o.Id == id)?.Name ?? id;

    /// <summary>"xyz-night-vigil" → "Night Vigil (Commander deck)" (a real product's name), "fdn-br" → "Foundations (black-red)".</summary>
    private static string DeckTitle(string deck)
    {
        if (World.OfficialDeckTitle(deck) is { } official) return official;
        var parts = deck.Split('-', 2);
        if (parts.Length != 2 || !World.Sets.ContainsKey(parts[0])) return deck;
        var kind = parts[1].StartsWith("starter-", StringComparison.OrdinalIgnoreCase) ? " Starter Kit" : "";
        return $"{World.SetName(parts[0])}{kind} ({DeckColors(World.Deck(deck))})";
    }

    private static string DeckSummary(DeckList deck) =>
        Loc.T($"{deck.Main.Sum(e => e.Count)} cards, {DeckColors(deck)}, worth {CareerRules.Money(deck.Main.Sum(e => World.Value(CardKey.Of(e)) * e.Count))}");

    private static string DeckColors(DeckList deck)
    {
        var colors = new HashSet<char>();
        foreach (var entry in deck.Main)
            if (Cards.Find(entry.Name) is { } card)
                foreach (char c in card.Definition.ManaCost.ToString())
                    if ("WUBRG".Contains(c)) colors.Add(c);
        var names = new[] { ('W', Loc.T("white")), ('U', Loc.T("blue")), ('B', Loc.T("black")), ('R', Loc.T("red")), ('G', Loc.T("green")) };
        var chosen = names.Where(n => colors.Contains(n.Item1)).Select(n => n.Item2).ToList();
        return chosen.Count == 0 ? Loc.T("colorless") : string.Join("-", chosen);
    }

    private static CardDefinition DefinitionOf(CardKey card) =>
        DeckList.TryResolve(Cards, card.ToEntry(), out var d) ? d : Cards.Find(card.Name)!.Definition;

    private static CardView ViewOf(CardDefinition d) => MenuKit.CardViewOf(d);

    private void ShowPreview(CardDefinition definition, Control anchor)
    {
        _preview.Setup(ViewOf(definition), false);
        var rect = anchor.GetGlobalRect();
        float x = rect.End.X + 16 + _preview.Size.X < GetViewportRect().Size.X ? rect.End.X + 16 : rect.Position.X - _preview.Size.X - 16;
        _preview.Position = new Vector2(x, Math.Clamp(rect.Position.Y - 120, 20, GetViewportRect().Size.Y - _preview.Size.Y - 20));
        _preview.Visible = true;
    }

    private static ScrollContainer Scrolled(Control inner)
    {
        var scroll = new ScrollContainer { FollowFocus = true, SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        inner.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(inner);
        return scroll;
    }
}
