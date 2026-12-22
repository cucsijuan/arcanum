// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Rules;
using Arcanum.Engine.Players;
using Arcanum.Engine.Views;
using Arcanum.Net.Protocol;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// The game screen: two player areas split horizontally, turn/menu controls top-right,
/// card preview on hover, an action panel for the pending decision and a toggleable game log.
/// </summary>
public partial class GameBoard : Control
{
    /// <summary>The seat shown at the bottom: the person in front of the screen.</summary>
    private PlayerId Bottom => _session.LocalSeat;

    private IBoardSession _session = null!;
    /// <summary>Players who lost so far, and why (shown when the game ends).</summary>
    private readonly List<PlayerLost> _lost = new();
    /// <summary>One area per player: seat 0 across the bottom half, opponents side by side across the top half.</summary>
    private readonly List<PlayerArea> _areas = new();

    // A career table: its picture across the whole board and each seat's playmat on it, under the player areas.
    private readonly TextureRect _tablePicture = new()
    {
        MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, Visible = false,
    };
    private readonly TableMat[] _tableMats = { new() { Visible = false }, new() { Visible = false } };
    private readonly TournamentMat _tournamentMat = new() { Visible = false };
    private readonly BroadcastOverlay _broadcast = new() { Visible = false };

    /// <summary>
    /// At a table the divider between the two halves sits higher, so that this player's three rows fit on the table's
    /// surface above its front edge (the opponent's hand takes less room than this player's).
    /// </summary>
    private const float TableDivider = 0.463f;

    /// <summary>The playmats' places at a table, as fractions of the board (overridable in the JSON next to the table's picture).</summary>
    private static readonly Rect2 TableMatTop = new(0.035f, 0.059f, 0.73f, 0.378f), TableMatBottom = new(0.035f, 0.489f, 0.73f, 0.378f);

    /// <summary>Space kept between a playmat's edge and the rows of cards on it.</summary>
    private const float MatMargin = 8;

    private bool AtTable => _match?.Table is not null && _areas.Count == 2;
    private readonly CardNode _preview = new();

    /// <summary>The card shown in the preview, whether it shows that card's other face (double-faced cards), and the hint saying so.</summary>
    private CardView? _previewView;
    private bool _previewOtherFace;
    private readonly Label _previewHint = new();
    /// <summary>Under the preview with a controller: the buttons that show its rules text and flip a double-faced card.</summary>
    private readonly Control _previewPadHint = new();
    private readonly CardStatusPanel _status = new() { Visible = false };
    private readonly Label _turnNumber = BoardStyle.MakeLabel("1", 22, bold: true);
    private readonly Label _stepLabel = BoardStyle.MakeTitle("", 20);
    /// <summary>Online: time left for the pending decision before the computer makes it.</summary>
    private readonly Label _decisionTimer = BoardStyle.MakeLabel("", 14, BoardStyle.Attacking, bold: true);
    private readonly PanelContainer _actionPanel = new();
    private readonly Label _prompt = BoardStyle.MakeLabel("", 15);
    // A flow: on a narrow panel (a handheld screen) the answers go on two lines instead of widening it off the screen.
    private readonly HFlowContainer _actionButtons = new();
    private readonly PanelContainer _logPanel = new();
    private readonly RichTextLabel _log = new();
    private readonly Label _logBadge = BoardStyle.MakeLabel("", 10, Colors.White);
    private readonly Control _gameOver = new();
    private readonly Label _gameOverText = BoardStyle.MakeTitle("", 42);
    private readonly Label _gameOverReasons = BoardStyle.MakeLabel("", 18, BoardStyle.TextDim);

    // A game that belongs to an event (limited): the result is reported once and the game ends with a way back.
    private MatchSetup? _match;
    private bool _resultReported;
    private Button? _newGameButton, _backToEventButton;
    private int _unreadLog;

    // In-progress choices for the pending decision.
    private readonly HashSet<CardId> _selected = new();
    private readonly List<int> _chosenModes = new();
    private int _number;

    /// <summary>What the player typed to search card names ("choose a card name").</summary>
    private string _nameFilter = "";
    private readonly Dictionary<CardId, PlayerId> _attackTargets = new(); // attacker -> player it attacks
    private PlayerId? _attackDefender;                                    // where newly picked attackers go
    private readonly Dictionary<CardId, CardId> _attackWalkers = new();   // attacker -> planeswalker it attacks
    private CardId? _attackWalker;                                        // planeswalker newly picked attackers go after
    private readonly Dictionary<CardId, List<CardId>> _blocks = new(); // blocker -> attackers it blocks (several: "can block any number")
    private CardId? _pendingBlocker;
    private readonly List<CardId> _pendingGroup = new();  // more tokens of the pending blocker's stack that block along with it
    /// <summary>"Attack (or block) with how many?" for part of a stack of identical creatures, asked in the action panel.</summary>
    private sealed class CountAsk(Decision decision, string title, int min, int max, int value, Action<int> chosen)
    {
        public Decision Decision { get; } = decision;
        public string Title { get; } = title;
        public int Min { get; } = min;
        public int Max { get; } = max;
        public int Value { get; set; } = value;
        public Action<int> Chosen { get; } = chosen;
    }

    private CountAsk? _countAsk;
    private HSlider? _countSlider;
    private readonly List<ManaTap> _staged = new();  // sources picked for an unconfirmed payment
    private ManaSourceOption? _comboSource;          // a source whose mana combination is being chosen
    private CardId? _abilityChoiceSource;              // permanent with several abilities waiting for a choice
    private (PriorityDecision Decision, PlayerAction Action, string Name)? _legendConfirm; // a second legendary permanent waiting for "cast anyway"
    /// <summary>A warded permanent picked as a target, waiting for "target it anyway" in the action panel (rule 702.21).</summary>
    private (TargetDecision Decision, Arcanum.Engine.Abilities.Target Target, string Name, string Cost)? _wardConfirm;
    private readonly List<Arcanum.Engine.Abilities.Target> _chosenTargets = new(); // targets picked so far
    private readonly VBoxContainer _actionExtra = new();
    private readonly VBoxContainer _actionBox = new();
    /// <summary>
    /// The panel's prompt and texts, between its title and its answers: past the height the panel has room for they scroll,
    /// so a long text never pushes the answers off the screen (see <c>FitPanelHeight</c>).
    /// </summary>
    private readonly ScrollContainer _actionScroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
    private readonly Dictionary<CardId, int> _damageSplit = new(); // blocker -> damage, for an unconfirmed assignment
    private int _damageToPlayer;                                   // trample damage to the defending player
    private readonly ArrowLayer _arrows = new();
    private readonly Announcer _announcer = new();
    private readonly TurnChime _turnChime = new();
    private readonly TurnChime _respondChime = new(respond: true);
    /// <summary>The stack object the respond chime last sounded for (once per spell or ability), and when it last sounded.</summary>
    private string? _respondChimedFor;
    private ulong _respondChimedAt;
    private readonly MulliganView _mulligan = new();
    private ulong _holdUntilMs;
    private readonly List<EventView> _pendingAttacks = new();
    private readonly List<EventView> _pendingBlocks = new();
    private bool _combatFlushQueued;
    private PlayerId? _handLookedAt;                    // whose hand another player is looking at right now
    private readonly PhaseBar _phaseBar = new();
    private readonly StackView _stackView = new();
    private Button _undoButton = null!;
    private DragState? _drag;

    /// <summary>A hand card held with the mouse: played on release unless dropped back onto the hand.</summary>
    private sealed class DragState
    {
        public required CardNode Node { get; init; }
        public required PlayerArea Area { get; init; }
        public required Vector2 Start { get; init; }
        public required PriorityDecision Decision { get; init; }
        public required PlayerAction Action { get; init; }
        public bool Dragging { get; set; }

        /// <summary>Let go without moving, the card is played (a click); a first touch only picks it, so only sliding it out plays it.</summary>
        public bool PlaysOnRelease { get; init; } = true;
    }

    private readonly Label _loading = BoardStyle.MakeLabel("", 22);
    private Button? _newGameItem;
    private readonly Control _menu = new();
    private Func<ulong, IBoardSession> _newSession = GameSession.CreateHotseatDemo;

    public override async void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        BuildLayout();
        BuildMenu();

        // The board can open before card data is ready (e.g. launched directly); wait for it.
        _loading.SetAnchorsPreset(LayoutPreset.Center);
        _loading.GrowHorizontal = GrowDirection.Both;
        _loading.GrowVertical = GrowDirection.Both;
        _loading.ZIndex = BoardStyle.Z.Loading;
        _loading.Text = App.Instance.ContentStatus;
        AddChild(_loading);
        void OnProgress(string message) => _loading.Text = message;
        App.Instance.ContentProgress += OnProgress;
        bool loaded = await App.Instance.ContentReady;
        App.Instance.ContentProgress -= OnProgress;
        _loading.Visible = false;

        if (App.Instance.Online.Session is { } online)
        {
            StartOnline(online);
            return;
        }

        var match = App.Instance.PendingMatch;
        if (match is not null) UseMatch(match);
        else if (loaded) UseModuleDecks();

        // The table is seen while the game is set up: that takes a second on slow devices, with the screen left otherwise on
        // the one before.
        _loading.Text = Loc.T("Shuffling…");
        _loading.Visible = true;
        for (int frame = 0; frame < 2; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!IsInsideTree()) return; // left meanwhile
        _loading.Visible = false;

        // ARCANUM_SEED makes the first game reproducible (debugging, screenshots).
        StartNewGame(ulong.TryParse(OS.GetEnvironment("ARCANUM_SEED"), out var seed) ? seed : (ulong)Time.GetTicksUsec());
    }

    /// <summary>The turn shown (testing reports).</summary>
    internal string TurnForTesting => _turnNumber.Text;

    private static AutoPassPolicy PolicyFromSettings()
    {
        var policy = new AutoPassPolicy();
        policy.OwnTurnStops.Clear();
        policy.OwnTurnStops.UnionWith(Settings.ParseSteps(Settings.Current.OwnTurnStops));
        policy.OpponentTurnStops.UnionWith(Settings.ParseSteps(Settings.Current.OpponentTurnStops));
        policy.FullControl = Settings.Current.FullControl;
        return policy;
    }

    private Func<ulong, GameSession> MatchFactory(IReadOnlyList<GameSession.Seat> seats, int life, bool commander, Action<Arcanum.Engine.Game>? setup,
        Arcanum.Data.GameModes.GameModeScript? mode = null, string? limitedSet = null) =>
        seed =>
        {
            var session = GameSession.CreateMatch(seed, seats, setup, life, PolicyFromSettings(), Settings.Current.ConfirmManaPayment, commander, mode, limitedSet);
            // The computer's hand stays hidden; with only people at the table it's the players' choice.
            session.RevealAll = !seats.Any(s => s.IsBot) && Settings.Current.RevealHandsInHotseat;
            return session;
        };

    private void UseMatch(MatchSetup match)
    {
        _match = match;
        var setup = match.Sandbox ? SandboxSetup() : null;
        _newSession = MatchFactory(match.Seats, match.StartingLife, match.Commander, setup, match.Mode, match.LimitedSet);
    }

    /// <summary>Hotseat with the module's sample decks; falls back to generic cards if they can't be built.</summary>
    private void UseModuleDecks()
    {
        var module = App.Instance.Module!;
        var cards = App.Instance.Cards!;
        if (OS.GetEnvironment("ARCANUM_COMMANDER") == "1" && UseCommanderDecks(module, cards)) return;
        // ARCANUM_DECKS=first,second picks the module decks to play (quick testing without the menus).
        var chosen = OS.GetEnvironment("ARCANUM_DECKS");
        var names = chosen.Length > 0 ? chosen.Split(',').Select(n => n.Trim()).ToList() : module.DeckNames().Take(2).ToList();
        if (names.Count < 2) return;

        var seats = new List<GameSession.Seat>();
        foreach (var (name, index) in names.Select((n, i) => (n, i)))
        {
            var (deck, unknown) = Arcanum.Data.Decks.DeckList.Parse(module.ReadDeck(name)).Resolve(cards);
            if (unknown.Count > 0) GD.PushWarning($"Deck '{name}': unknown cards {string.Join(", ", unknown)}");
            if (deck.Count == 0) return;
            // ARCANUM_VS_BOT=1: the second seat is the computer (quick testing without the menus).
            bool bot = index == 1 && OS.GetEnvironment("ARCANUM_VS_BOT") == "1";
            seats.Add(new GameSession.Seat(bot ? Loc.T("Computer") : Settings.Current.PlayerNames.ElementAtOrDefault(index) ?? $"Player {index + 1}", deck, bot));
        }
        var setup = OS.GetEnvironment("ARCANUM_SANDBOX") == "1" ? SandboxSetup() : null;
        // ARCANUM_MODE=<id>: played with that game mode (quick testing of plugins without the menus).
        var mode = App.Instance.Formats.FirstOrDefault(f => f.Id == OS.GetEnvironment("ARCANUM_MODE"))?.Mode;
        _newSession = MatchFactory(seats, mode?.Format.StartingLife ?? 20, commander: false, setup, mode);
        // ARCANUM_CAREER_TABLE=<n>: at the career's n-th table, with two picture playmats (testing the table's look).
        if (CareerService.AnyTable(Random.Shared) is { } table && OS.GetEnvironment("ARCANUM_CAREER_TABLE").Length > 0)
            _match = new MatchSetup(seats, mode?.Format.StartingLife ?? 20) { Table = table, TableMats = new[] { "red-dragon", "elves" } };
    }

    /// <summary>
    /// ARCANUM_COMMANDER=1 (with ARCANUM_PLAYERS=2..4, default 4): a commander game with the module's commander
    /// decks (ARCANUM_COMMANDER_DECKS=prefix picks other decks by name prefix); with ARCANUM_VS_BOT=1 every seat but the
    /// first is the computer. For quick testing without the menus.
    /// </summary>
    private bool UseCommanderDecks(Arcanum.Data.Modules.ContentModule module, Arcanum.Data.CardData.CardDatabase cards)
    {
        var prefix = OS.GetEnvironment("ARCANUM_COMMANDER_DECKS") is { Length: > 0 } p ? p : "commander";
        var names = module.DeckNames().Where(n => n.StartsWith(prefix)).ToList();
        int players = int.TryParse(OS.GetEnvironment("ARCANUM_PLAYERS"), out int n) ? Math.Clamp(n, 2, 4) : 4;
        if (names.Count == 0) return false;
        bool vsBot = OS.GetEnvironment("ARCANUM_VS_BOT") == "1";
        var seats = new List<GameSession.Seat>();
        for (int i = 0; i < players; i++)
        {
            var list = Arcanum.Data.Decks.DeckList.Parse(module.ReadDeck(names[i % names.Count]));
            var (deck, _) = list.Resolve(cards);
            var commanders = list.ResolveCommanders(cards);
            bool bot = vsBot && i > 0;
            seats.Add(new GameSession.Seat(bot ? Loc.T($"Computer {i}") : Loc.T($"Player {i + 1}"), deck, bot, commanders, list.ResolveCompanions(cards)));
        }
        _newSession = MatchFactory(seats, 40, commander: true, setup: null);
        return true;
    }

    /// <summary>
    /// ARCANUM_SANDBOX=1: start from a prepared board of the generic cards for manual testing of attachments, static
    /// abilities, targeted spells and activated abilities: player one has a creature carrying an aura and an equipment,
    /// a spare equipment, a creature with a tap ability and burn, pump and destroy in hand; player two has creatures, a
    /// creature-boosting enchantment, a creature with ward and burn and bounce in hand; both have stacks of identical tokens; each holds the
    /// other's creatures in exile under an enchantment until it leaves the battlefield. It needs no card module.
    /// </summary>
    private static Action<Arcanum.Engine.Game> SandboxSetup()
    {
        var p1 = new PlayerId(0);
        var p2 = new PlayerId(1);
        return game =>
        {
            void Put(PlayerId owner, Arcanum.Engine.Cards.CardDefinition d, int count = 1)
            {
                for (int i = 0; i < count; i++) game.SetupPermanent(owner, d);
            }

            Put(p1, Arcanum.Cards.GenericCards.Forest, 3);
            Put(p1, Arcanum.Cards.GenericCards.Mountain, 2);
            Put(p1, Arcanum.Cards.GenericCards.Swamp);
            // ARCANUM_SANDBOX_LANDS=<n>: that many more Mountains on each side (how crowded rows look).
            if (int.TryParse(OS.GetEnvironment("ARCANUM_SANDBOX_LANDS"), out int lands))
                foreach (var side in new[] { p1, p2 }) Put(side, Arcanum.Cards.GenericCards.Mountain, lands);
            var cub = game.SetupPermanent(p1, Arcanum.Cards.GenericCards.GladeCub);
            game.SetupPermanent(p1, Arcanum.Cards.GenericCards.StoneSkin, attachTo: cub);
            game.SetupPermanent(p1, Arcanum.Cards.GenericCards.IronBlade, attachTo: cub);
            Put(p1, Arcanum.Cards.GenericCards.IronBlade);
            Put(p1, Arcanum.Cards.GenericCards.SparkMage);
            Put(p1, Arcanum.Cards.GenericCards.HillBrute);
            // Identical tokens show as one stack with a count.
            var sprite = Arcanum.Cards.GenericCards.RiverScout with { Name = "Sprite", ManaCost = Arcanum.Engine.Mana.ManaCost.Zero, IsToken = true };
            var gem = new Arcanum.Engine.Cards.CardDefinition { Name = "Gem", Types = Arcanum.Engine.Cards.CardType.Artifact, IsToken = true };
            Put(p1, sprite, 4);
            Put(p1, gem, 3);
            // ARCANUM_SANDBOX_RESTART=1: an artifact that restarts the game at its controller's upkeep (the restart's announcement).
            if (OS.GetEnvironment("ARCANUM_SANDBOX_RESTART") == "1")
                game.SetupPermanent(p1, new Arcanum.Engine.Cards.CardDefinition
                {
                    Name = "Second Dawn", Types = Arcanum.Engine.Cards.CardType.Artifact, ManaCost = Arcanum.Engine.Mana.ManaCost.Parse("{4}"),
                    OracleText = "At the beginning of your upkeep, restart the game.",
                    Abilities = new Arcanum.Engine.Abilities.AbilityDefinition[]
                    {
                        new Arcanum.Engine.Abilities.TriggeredAbility
                        {
                            Trigger = Arcanum.Engine.Abilities.TriggerEvent.YourUpkeep,
                            Effects = new Arcanum.Engine.Abilities.Effect[] { new Arcanum.Engine.Abilities.RestartGame(null) },
                            Text = "At the beginning of your upkeep, restart the game.",
                        },
                    },
                });
            // ARCANUM_SANDBOX_CARDS=<name>;<name>: those cards of the card data on player one's battlefield too (a card's choices on screen).
            if (App.Instance.Cards is { } cardData)
                foreach (var name in OS.GetEnvironment("ARCANUM_SANDBOX_CARDS").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (cardData.TryGet(name, out var extra)) game.SetupPermanent(p1, extra);
            game.SetupInHand(p1, Arcanum.Cards.GenericCards.EmberBolt);
            game.SetupInHand(p1, Arcanum.Cards.GenericCards.MightySurge);
            game.SetupInHand(p1, Arcanum.Cards.GenericCards.Rend);

            Put(p2, Arcanum.Cards.GenericCards.Mountain, 3);
            Put(p2, Arcanum.Cards.GenericCards.Island, 2);
            Put(p2, Arcanum.Cards.GenericCards.OgreBrute, 2);
            Put(p2, Arcanum.Cards.GenericCards.StoneElemental);
            // A warded creature: targeting it asks first (the ward warning).
            Put(p2, Arcanum.Cards.GenericCards.OgreBrute with { Name = "Warded Ogre", WardMana = Arcanum.Engine.Mana.ManaCost.Parse("{2}") });
            Put(p2, sprite, 3);
            Put(p2, Arcanum.Cards.GenericCards.RallyBanner);
            game.SetupInHand(p2, Arcanum.Cards.GenericCards.EmberBolt);
            game.SetupInHand(p2, Arcanum.Cards.GenericCards.GustAway);
            game.State.GetPlayer(p2).RingLevel = 2; // a player tag with a tooltip (the Ring's abilities so far)
            // A trigger for every creature that dies, and a spell that destroys them all: the same ability resolving again and again.
            game.SetupPermanent(p2, new Arcanum.Engine.Cards.CardDefinition
            {
                Name = "Grim Vigil", Types = Arcanum.Engine.Cards.CardType.Enchantment, ManaCost = Arcanum.Engine.Mana.ManaCost.Parse("{2}{B}"), Colors = new[] { "B" },
                OracleText = "Whenever a creature dies, each opponent loses 1 life and you gain 1 life.",
                Abilities = new Arcanum.Engine.Abilities.AbilityDefinition[]
                {
                    new Arcanum.Engine.Abilities.TriggeredAbility
                    {
                        Trigger = Arcanum.Engine.Abilities.TriggerEvent.CreatureDies,
                        Filter = new Arcanum.Engine.Abilities.ObjectFilter(Arcanum.Engine.Cards.CardType.Creature) { Controller = Arcanum.Engine.Abilities.ControllerFilter.Any },
                        Effects = new Arcanum.Engine.Abilities.Effect[]
                        {
                            new Arcanum.Engine.Abilities.LoseLife(1, Arcanum.Engine.Abilities.Subject.EachOpponent),
                            new Arcanum.Engine.Abilities.GainLife(1, Arcanum.Engine.Abilities.Subject.You),
                        },
                        Text = "Whenever a creature dies, each opponent loses 1 life and you gain 1 life.",
                    },
                },
            });
            game.SetupInHand(p1, new Arcanum.Engine.Cards.CardDefinition
            {
                Name = "Cleansing Wave", Types = Arcanum.Engine.Cards.CardType.Sorcery, ManaCost = Arcanum.Engine.Mana.ManaCost.Parse("{1}"), Colors = new[] { "W" },
                OracleText = "Destroy all creatures.",
                Spell = new Arcanum.Engine.Abilities.SpellAbility
                {
                    Effects = new Arcanum.Engine.Abilities.Effect[] { new Arcanum.Engine.Abilities.Destroy(Arcanum.Engine.Abilities.Subject.Each(new Arcanum.Engine.Abilities.ObjectFilter(Arcanum.Engine.Cards.CardType.Creature) { Controller = Arcanum.Engine.Abilities.ControllerFilter.Any })) },
                },
            });

            // Creatures exiled until an enchantment leaves lie under it, on the enchantment's side.
            var glow = new Arcanum.Engine.Cards.CardDefinition
            {
                Name = "Warding Glow", Types = Arcanum.Engine.Cards.CardType.Enchantment, ManaCost = Arcanum.Engine.Mana.ManaCost.Parse("{2}{W}"), Colors = new[] { "W" },
                Abilities = new Arcanum.Engine.Abilities.AbilityDefinition[]
                {
                    new Arcanum.Engine.Abilities.TriggeredAbility
                    {
                        Trigger = Arcanum.Engine.Abilities.TriggerEvent.EntersBattlefield,
                        Targets = new[] { new Arcanum.Engine.Abilities.TargetSpec(Arcanum.Engine.Abilities.TargetKind.Creature, Arcanum.Engine.Abilities.ControllerFilter.Opponent) },
                        Effects = new Arcanum.Engine.Abilities.Effect[] { new Arcanum.Engine.Abilities.ExileUntilSourceLeaves(Arcanum.Engine.Abilities.Subject.TargetAt(0)) },
                        Text = "When this enchantment enters, exile target creature an opponent controls until this enchantment leaves the battlefield.",
                    },
                },
            };
            var mine = game.SetupPermanent(p1, glow);
            game.SetupExiledUntilLeaves(p2, Arcanum.Cards.GenericCards.OgreBrute, mine);
            game.SetupExiledUntilLeaves(p2, Arcanum.Cards.GenericCards.StoneElemental, mine);
            game.SetupExiledUntilLeaves(p1, Arcanum.Cards.GenericCards.GladeCub, game.SetupPermanent(p2, glow));
        };
    }

    private void StartNewGame(ulong seed) => StartSession(_newSession(seed));

    // ---------------------------------------------------------------- online

    private NetSession? _online;
    private bool _leavingToEvent;
    private readonly Dictionary<PlayerId, (SeatState State, DateTime? Deadline)> _seatStates = new();
    private readonly VBoxContainer _seatPanel = new();
    private readonly Label _connectionLost = BoardStyle.MakeLabel(Loc.T("Connection to the host lost — reconnecting…"), 18, BoardStyle.Attacking);
    private ulong _nextSeatTick;

    /// <summary>A seat in a game run by a host: no new game or undo; who plays each seat is shown.</summary>
    private void StartOnline(NetSession online)
    {
        _online = online;
        // A game of a career event played online looks as it does offline (the event's table, mat and overlay).
        if (App.Instance.Online.EventSession is not null && App.Instance.Career.OnlineEventLook() is { } look) _match = look;
        if (_newGameItem is not null) _newGameItem.Visible = false;
        online.SeatChanged += OnSeatChanged;
        online.Notice += text => Arcanum.UI.Menu.MenuKit.Toast(this, text);
        online.ConnectionChanged += connected => _connectionLost.Visible = !connected;

        _connectionLost.Visible = false;
        _connectionLost.AnchorLeft = 0.5f; _connectionLost.AnchorRight = 0.5f;
        _connectionLost.GrowHorizontal = GrowDirection.Both;
        _connectionLost.OffsetTop = 14;
        _connectionLost.ZIndex = BoardStyle.Z.Menu - 1;
        AddChild(_connectionLost);
        _seatPanel.AnchorLeft = 0.5f; _seatPanel.AnchorRight = 0.5f;
        _seatPanel.GrowHorizontal = GrowDirection.Both;
        _seatPanel.OffsetTop = 44;
        _seatPanel.ZIndex = BoardStyle.Z.Menu - 1;
        AddChild(_seatPanel);
        StartSession(online);
        foreach (var status in online.Seats.Values) OnSeatChanged(status);
    }

    private void OnSeatChanged(SeatStatus status)
    {
        DateTime? deadline = status is { State: SeatState.Disconnected, SecondsLeft: >= 0 } ? DateTime.UtcNow.AddSeconds(status.SecondsLeft) : null;
        _seatStates[status.Seat] = (status.State, deadline);
        UpdateSeatNotes();
    }

    /// <summary>Shows who plays each seat beside its name, and lets the host give a dropped player's seat to the computer.</summary>
    private void UpdateSeatNotes()
    {
        if (_online is null) return;
        foreach (var child in _seatPanel.GetChildren()) child.QueueFree();
        foreach (var (seat, (state, deadline)) in _seatStates)
        {
            if (seat.Value >= _areas.Count) continue;
            string? note = state switch
            {
                SeatState.Computer => "\U0001F916 computer",
                SeatState.Disconnected when deadline is { } d => Loc.T($"disconnected · computer in {Math.Max(0, (int)(d - DateTime.UtcNow).TotalSeconds) / 60}:{Math.Max(0, (int)(d - DateTime.UtcNow).TotalSeconds) % 60:00}"),
                SeatState.Disconnected => "disconnected",
                _ => null,
            };
            _areas[seat.Value].SeatNote = note;
            if (state == SeatState.Disconnected && App.Instance.Online.IsHostingGame)
            {
                var name = _session.ViewFor(Bottom).Players[seat.Value].Name;
                var button = BoardStyle.MakeButton(Loc.T($"\U0001F916 Let the computer play for {name} now"), 14);
                var target = seat;
                button.Pressed += () => App.Instance.Online.ReplaceWithComputer(target);
                _seatPanel.AddChild(button);
            }
        }
        if (_online.Client.View is not null) Refresh();
    }

    private void StartSession(IBoardSession session)
    {
        _session?.Leave();
        _session = session;
        // A game played here knows every card in it: their pictures download ahead, this screen's own cards first.
        if (session is GameSession { Game: var game })
            CardImageCache.Prefetch(game.State.Cards.Values
                .OrderBy(c => c.Owner == Bottom ? 0 : 1)
                .SelectMany(c => CardImageCache.KeysFor(c.PrintedDefinition)));
        _lost.Clear();
        _announcer.Clear();
        _holdUntilMs = 0;
        session.Presentation = PresentationAsync;
        ConfigureAreas(session.PlayerCount);
        _session.Changed += Refresh;
        _session.Failed += e => ShowGameOver(Loc.T($"Engine error:\n{Loc.Said(e.Message)}"));
        _session.EventRaised += OnGameEvent;
        _phaseBar.Bind(session.Policy);
        _stopsPanel.Bind(session.Policy);
        ClearLog();
        _unreadLog = 0;
        UpdateLogBadge();
        _gameOver.Visible = false;
        _lastDecision = null;
        _sessionStart = DateTimeOffset.UtcNow;
        _broadcast.Visible = false;
        if (session is GameSession local && _match?.Broadcast is { } broadcast)
            _broadcast.Show(broadcast, () => local.Game.State.TurnNumber, () => local.Game.TimeCalledAt, () => local.Game.CallTime());
        else if (session is NetSession net && _match?.Broadcast is { } online)
            // Online the host calls time; the overlay follows the game's view.
            _broadcast.Show(online, () => net.Client.View?.TurnNumber ?? 0, () => net.Client.View?.TimeCalledAt, () => { });
        _session.Start();
    }

    private DateTimeOffset _sessionStart = DateTimeOffset.UtcNow;

    /// <summary>The turn the round's time was called at (the host calls it online), or null.</summary>
    private int? TimeCalledAt => _session switch
    {
        GameSession local => local.Game.TimeCalledAt,
        NetSession net => net.Client.View?.TimeCalledAt,
        _ => null,
    };

    /// <summary>The player's Discord activity: which game ("Modern match", an event's name), its turn and their life, and since when.</summary>
    private void ShowPresence(GameView view)
    {
        var lobby = _online is not null ? App.Instance.Online.Lobby?.State : null;
        string details = _match?.Label
            ?? (lobby is not null ? lobby.Event ?? Loc.T($"{lobby.Format} match") : null)
            ?? _match?.Event?.Title
            ?? (view.Players.Any(p => p.Command.Count > 0) ? Loc.T("Commander match") : Loc.T("Match"));
        string state = view.TurnNumber == 0 ? Loc.T("Mulligan phase") : Loc.T($"Turn {view.TurnNumber} · Life {view.Players[Bottom.Value].Life}");
        Presence.Show(new Arcanum.Net.Services.DiscordActivity(details, state, _sessionStart));
    }

    /// <summary>Test-mode undo: rebuild the game up to the last decision a person made and ask it again.</summary>
    private void Undo()
    {
        if (_match?.Event is not null) return; // no take-backs in event games
        if (_session is GameSession local && local.CreateUndo() is { } previous) StartSession(previous);
    }

    // ---------------------------------------------------------------- layout

    private void BuildLayout()
    {
        AddChild(new ColorRect { Color = BoardStyle.Background, MouseFilter = MouseFilterEnum.Ignore, AnchorRight = 1, AnchorBottom = 1 });


        _arrows.ZIndex = BoardStyle.Z.Arrows;
        AddChild(_arrows);
        _mulligan.ZIndex = BoardStyle.Z.Mulligan;
        _mulligan.CardClicked += OnCardClicked;
        _mulligan.CardHoverStarted += ShowPreview;
        _mulligan.CardHoverEnded += HoverEnded;
        AddChild(_mulligan);
        _announcer.ZIndex = BoardStyle.Z.Announcer;
        _announcer.ArrowsChanged += arrows => _arrows.SetOverlayArrows(arrows);
        _announcer.Shown += PreviewGivesWay;
        AddChild(_announcer);
        AddChild(_turnChime);
        AddChild(_respondChime);

        // Top-right: menu, turn counter, undo, log.
        var corner = new VBoxContainer { AnchorLeft = 1, AnchorRight = 1, OffsetLeft = -62, OffsetTop = 14, OffsetRight = -14 };
        corner.AddThemeConstantOverride("separation", 8);
        var menu = BoardStyle.MakeButton("≡", 22, compact: true);
        BoardStyle.RaiseLabel(menu, 3);
        menu.CustomMinimumSize = new Vector2(48, 40);
        menu.Pressed += () => _menu.Visible = true;
        menu.TooltipText = Loc.T("Menu");
        corner.AddChild(menu);

        var turnBox = new PanelContainer { CustomMinimumSize = new Vector2(48, 48) };
        turnBox.AddThemeStyleboxOverride("panel", BoardStyle.Box(BoardStyle.Panel, 6, BoardStyle.PanelBorder, 1));
        var turnStack = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        turnStack.AddThemeConstantOverride("separation", -4);
        var turnTitle = BoardStyle.MakeLabel(Loc.T("TURN"), 9, BoardStyle.TextDim);
        turnTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _turnNumber.HorizontalAlignment = HorizontalAlignment.Center;
        turnStack.AddChild(turnTitle);
        turnStack.AddChild(_turnNumber);
        turnBox.AddChild(turnStack);
        corner.AddChild(turnBox);

        _undoButton = BoardStyle.MakeButton("↶", 22, compact: true);
        BoardStyle.RaiseLabel(_undoButton, 4);
        _undoButton.CustomMinimumSize = new Vector2(48, 40);
        _undoButton.TooltipText = Loc.T("Undo (Ctrl+Z)");
        _undoButton.Pressed += Undo;
        corner.AddChild(_undoButton);

        // The log, with a badge for its unread entries.
        var logButton = BoardStyle.MakeButton(Loc.T("Log"), 13, compact: true);
        logButton.CustomMinimumSize = new Vector2(48, 40);
        logButton.TooltipText = Loc.T("Game log");
        logButton.Pressed += ToggleLog;
        var badge = new Panel { Position = new Vector2(34, -8), Size = new Vector2(20, 18), MouseFilter = MouseFilterEnum.Ignore, Name = "Badge" };
        badge.AddThemeStyleboxOverride("panel", BoardStyle.Box(new Color("b3261e"), 9));
        _logBadge.HorizontalAlignment = HorizontalAlignment.Center;
        _logBadge.Size = badge.Size;
        badge.AddChild(_logBadge);
        logButton.AddChild(badge);
        corner.AddChild(logButton);
        AddChild(corner);

        // Phase bar on the divider, left of the top player's hand.
        // Just below the divider, so it never covers an opponent's hand (they sit along the divider's top side).
        _phaseBar.AnchorTop = 0.5f; _phaseBar.AnchorBottom = 0.5f;
        _phaseBar.OffsetLeft = 110;
        _phaseBar.OffsetTop = 8;
        _phaseBar.GrowVertical = GrowDirection.End;
        _phaseBar.ZIndex = BoardStyle.Z.PhaseBar;
        _phaseBar.Resized += QueueClearPhaseBar;
        _phaseBar.VisibilityChanged += QueueClearPhaseBar;
        AddChild(_phaseBar);

        // A tournament's broadcast overlay: the round's clock and the players' plates.
        _broadcast.SetAnchorsPreset(LayoutPreset.FullRect);
        _broadcast.ZIndex = BoardStyle.Z.PhaseBar;
        AddChild(_broadcast);

        // Stack: right of center, clear of the zone piles.
        // In the local player's half (left, under the phase bar): same place for any number of players.
        _stackView.AnchorTop = 0.5f; _stackView.AnchorBottom = 0.5f;
        _stackView.OffsetLeft = 120; _stackView.OffsetTop = 120;
        _stackView.ZIndex = BoardStyle.Z.Stack;
        _stackView.CardHoverStarted += ShowPreview;
        _stackView.CardHoverEnded += HoverEnded;
        _stackView.ItemClicked += OnStackItemClicked;
        AddChild(_stackView);

        // Action panel: right side of the bottom half, clear of both players' zone piles.
        _actionPanel.AnchorLeft = 1; _actionPanel.AnchorRight = 1; _actionPanel.AnchorTop = 0.75f; _actionPanel.AnchorBottom = 0.75f;
        _actionPanel.GrowHorizontal = GrowDirection.Begin;
        _actionPanel.ZIndex = BoardStyle.Z.ActionPanel;
        _actionPanel.GrowVertical = GrowDirection.Both;
        _actionPanel.OffsetRight = -16;
        _actionPanelBox = BoardStyle.DialogBox(PanelKind.Modal, new Color(0.06f, 0.06f, 0.07f, 0.92f), 10, BoardStyle.PanelBorder, 1, artPadding: 14);
        _actionPanel.AddThemeStyleboxOverride("panel", _actionPanelBox);
        var actionBox = _actionBox;
        actionBox.AddThemeConstantOverride("separation", 6);
        _stepLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _prompt.HorizontalAlignment = HorizontalAlignment.Center;
        _actionButtons.Alignment = FlowContainer.AlignmentMode.Center;
        _actionButtons.AddThemeConstantOverride("h_separation", 8);
        _actionButtons.AddThemeConstantOverride("v_separation", 4);
        _decisionTimer.HorizontalAlignment = HorizontalAlignment.Center;
        _decisionTimer.Visible = false;
        actionBox.AddChild(_decisionTimer);
        actionBox.AddChild(_stepLabel);
        _actionExtra.AddThemeConstantOverride("separation", 6);
        var actionText = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        actionText.AddThemeConstantOverride("separation", 6);
        actionText.AddChild(_prompt);
        actionText.AddChild(_actionExtra);
        _actionScroll.AddChild(actionText);
        // Texts that change while the panel is up (a payment, a count) refit its height.
        actionText.MinimumSizeChanged += () =>
        {
            if (_panelFitQueued) return;
            _panelFitQueued = true;
            Callable.From(() => { _panelFitQueued = false; if (_actionPanel.Visible) FitPanelHeightNow(); }).CallDeferred();
        };
        // The right stick scrolls the texts while the focus is on an answer.
        _actionBox.SetMeta(Arcanum.UI.ScrollGestures.ScrollsMeta, _actionScroll);
        actionBox.AddChild(_actionScroll);
        actionBox.AddChild(_actionButtons);
        _actionPanel.AddChild(actionBox);
        BuildPanelTab();
        AddChild(_actionPanel);
        // The compact board shows the top of the stack's card big, beside the panel.
        _actionCard.ZIndex = BoardStyle.Z.ActionPanel;
        AddChild(_actionCard);
        // Shown again as it was (after an announcement, say): its answer takes the focus again.
        Arcanum.UI.PadFocus.OfferWhenShown(_actionPanel, PanelAnswer);

        _logPanel.AnchorTop = 1; _logPanel.AnchorBottom = 1;
        _logPanel.OffsetLeft = 14; _logPanel.OffsetTop = -420; _logPanel.OffsetRight = 384; _logPanel.OffsetBottom = -64;
        _logPanel.AddThemeStyleboxOverride("panel", BoardStyle.DialogBox(PanelKind.Board, new Color(0.06f, 0.06f, 0.07f, 0.95f), 8, BoardStyle.PanelBorder, 1, artPadding: 8));
        _log.ScrollFollowing = true;
        _log.BbcodeEnabled = true;
        _log.AddThemeFontSizeOverride("normal_font_size", 13);
        _log.AddThemeColorOverride("default_color", BoardStyle.Text);
        _logPanel.AddChild(_log);
        SetUpLogLinks();
        _logPanel.Visible = false;
        _logPanel.ZIndex = BoardStyle.Z.Log;
        AddChild(_logPanel);

        // Hover preview on the left edge.
        _preview.MouseFilter = MouseFilterEnum.Ignore;
        _preview.SharpImage = true;
        _preview.ShowCounterBadge = false;
        _preview.Size = BoardStyle.PreviewSize;
        _preview.Visible = false;
        _preview.ZIndex = BoardStyle.Z.Preview;
        AddChild(_preview);
        _previewHint.MouseFilter = MouseFilterEnum.Ignore;
        _previewHint.HorizontalAlignment = HorizontalAlignment.Center;
        _previewHint.AddThemeFontSizeOverride("font_size", 13);
        _previewHint.AddThemeColorOverride("font_color", BoardStyle.Text);
        _previewHint.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0));
        _previewHint.AddThemeConstantOverride("outline_size", 4);
        _previewHint.Visible = false;
        _previewHint.ZIndex = BoardStyle.Z.Preview;
        AddChild(_previewHint);
        _previewPadHint.MouseFilter = MouseFilterEnum.Ignore;
        _previewPadHint.Visible = false;
        _previewPadHint.ZIndex = BoardStyle.Z.Preview;
        AddChild(_previewPadHint);
        _status.ZIndex = BoardStyle.Z.Preview;
        AddChild(_status);
        BuildCompactControls();

        // Game over overlay.
        _gameOver.SetAnchorsPreset(LayoutPreset.FullRect);
        _gameOver.Visible = false;
        _gameOver.ZIndex = BoardStyle.Z.GameOver;
        _gameOver.AddChild(new ColorRect { Color = new Color(0, 0, 0, 0.7f), AnchorRight = 1, AnchorBottom = 1 });
        var overBox = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, AnchorRight = 1, AnchorBottom = 1 };
        overBox.AddThemeConstantOverride("separation", 24);
        _gameOverText.HorizontalAlignment = HorizontalAlignment.Center;
        overBox.AddChild(_gameOverText);
        _gameOverReasons.HorizontalAlignment = HorizontalAlignment.Center;
        overBox.AddChild(_gameOverReasons);
        var again = BoardStyle.MakePrimaryButton(Loc.T("New game"), 20);
        again.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        again.CustomMinimumSize = new Vector2(220, 52);
        again.Pressed += () => StartNewGame((ulong)Time.GetTicksUsec());
        overBox.AddChild(again);
        _newGameButton = again;
        var back = BoardStyle.MakePrimaryButton(Loc.T("Back to event"), 20);
        back.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        back.CustomMinimumSize = new Vector2(220, 52);
        back.Visible = false;
        back.Pressed += () =>
        {
            if (_match?.Event is { } hook) App.Instance.GoTo(hook.ReturnScene);
            else if (App.Instance.Online.EventSession is not null) App.Instance.Online.BackToEvent();
        };
        overBox.AddChild(back);
        _backToEventButton = back;
        var toMenu = BoardStyle.MakeButton(Loc.T("Main menu"), 18);
        toMenu.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        toMenu.CustomMinimumSize = new Vector2(220, 46);
        toMenu.Pressed += () => App.Instance.GoTo(App.MainMenuScene);
        overBox.AddChild(toMenu);
        _gameOver.AddChild(overBox);
        AddChild(_gameOver);
        Arcanum.UI.PadFocus.OfferWhenShown(_gameOver);

        UpdateLogBadge();
    }

    /// <summary>In-game menu opened from the ≡ button (or Escape).</summary>
    private void BuildMenu()
    {
        _menu.SetAnchorsPreset(LayoutPreset.FullRect);
        _menu.ZIndex = BoardStyle.Z.Menu;
        _menu.Visible = false;
        var shade = new ColorRect { Color = new Color(0, 0, 0, 0.6f), AnchorRight = 1, AnchorBottom = 1 };
        shade.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true }) _menu.Visible = false; };
        _menu.AddChild(shade);

        var panel = new PanelContainer();
        panel.SetAnchorsPreset(LayoutPreset.Center);
        panel.GrowHorizontal = GrowDirection.Both;
        panel.GrowVertical = GrowDirection.Both;
        panel.AddThemeStyleboxOverride("panel", BoardStyle.DialogBox(PanelKind.Modal, BoardStyle.Panel, 12, BoardStyle.PanelBorder, 1, artPadding: 24));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        var title = BoardStyle.MakeTitle(Loc.T("Menu"), 24);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(title);
        box.AddChild(UiArt.Divider());
        Button Item(string text, Action action, bool primary = false)
        {
            var button = BoardStyle.MakeModalButton(text, primary, 20);
            button.CustomMinimumSize = new Vector2(280, 40);
            button.Pressed += () => { _menu.Visible = false; action(); };
            box.AddChild(button);
            return button;
        }
        Item(Loc.T("Resume"), () => { }, primary: true);
        _newGameItem = Item(Loc.T("New game (same decks)"), () => StartNewGame((ulong)Time.GetTicksUsec()));
        Item(Loc.T("Main menu"), () => App.Instance.GoTo(App.MainMenuScene));
        panel.AddChild(box);
        _menu.AddChild(panel);
        AddChild(_menu);
        Arcanum.UI.PadFocus.OfferWhenShown(_menu);
    }

    // ---------------------------------------------------------------- refresh

    private PlayerArea AreaOf(PlayerId player) => _areas[player.Value];

    private readonly Dictionary<Control, MouseFilterEnum> _phaseBarFilters = new();

    /// <summary>
    /// A raised permanent whose attached cards reach under the phase bar: the bar steps behind them and lets the mouse
    /// through, so they can be seen and pointed at; it comes back once the permanent is put back.
    /// </summary>
    private void OnGroupLifted(IReadOnlyList<CardNode>? group)
    {
        // The broadcast overlay's panels go under a lifted card over them, like the phase bar.
        if (group is not null && _broadcast.Visible
            && _broadcast.Panels.Any(p => group.Any(n => IsInstanceValid(n) && n.GetGlobalRect().Intersects(p.GetGlobalRect()))))
            _broadcast.ZIndex = 0;
        else if (group is null)
            Callable.From(() =>
            {
                if (!_areas.Any(a => a.HasLiftedGroup)) _broadcast.ZIndex = BoardStyle.Z.PhaseBar;
            }).CallDeferred();
        if (group is not null)
        {
            var bar = _phaseBar.GetGlobalRect();
            if (_phaseBarFilters.Count > 0 || !group.Any(n => IsInstanceValid(n) && n.GetGlobalRect().Intersects(bar))) return;
            void Pass(Control c)
            {
                _phaseBarFilters[c] = c.MouseFilter;
                c.MouseFilter = MouseFilterEnum.Ignore;
                foreach (var child in c.GetChildren().OfType<Control>()) Pass(child);
            }
            Pass(_phaseBar);
            _phaseBar.ZIndex = 0;
            return;
        }
        // Later, after the mouse has moved on: pointing from the permanent to a card under it raises the group again.
        Callable.From(() =>
        {
            if (_phaseBarFilters.Count == 0 || _areas.Any(a => a.HasLiftedGroup)) return;
            foreach (var (control, filter) in _phaseBarFilters)
                if (IsInstanceValid(control)) control.MouseFilter = filter;
            _phaseBarFilters.Clear();
            _phaseBar.ZIndex = BoardStyle.Z.PhaseBar;
        }).CallDeferred();
    }

    private CardNode? FindCard(CardId id) => _areas.Select(a => a.FindCard(id)).FirstOrDefault(n => n is not null);

    /// <summary>A card shown on top of a pile (a commander that can be cast from the command zone...).</summary>
    private CardNode? PileCard(CardId id) => _areas.Select(a => a.PileCard(id)).FirstOrDefault(n => n is not null);

    private PlayerId _areasBottom;

    /// <summary>
    /// (Re)creates the player areas for <paramref name="count"/> players: this screen's seat across the bottom half,
    /// the others in seat order (starting after it) across the top half.
    /// </summary>
    private void ConfigureAreas(int count)
    {
        if (_areas.Count == count && _areasBottom == Bottom) return;
        foreach (var old in _areas) old.QueueFree();
        _areas.Clear();
        _areasBottom = Bottom;
        int opponents = count - 1;
        float divider = _match?.Table is not null && count == 2 ? TableDivider : 0.5f;
        _phaseBar.AnchorTop = _phaseBar.AnchorBottom = divider;
        _stackView.AnchorTop = _stackView.AnchorBottom = divider;
        for (int i = 0; i < count; i++)
        {
            int place = (i - Bottom.Value + count) % count; // 0: bottom, then left to right on top
            // The menu buttons stand at the right edge of the screen, over the top half's piles. Opponents share the top half
            // and get smaller cards when there are several; this screen's seat has the whole bottom half, so its cards keep
            // their 1v1 size.
            var area = new PlayerArea { Player = new PlayerId(i), Compact = count > 2 && place != 0, RightInset = place == opponents ? 64 : 0 };
            if (place == 0)
            {
                area.AnchorTop = divider; area.AnchorRight = 1; area.AnchorBottom = 1;
            }
            else
            {
                area.AnchorLeft = (place - 1) / (float)opponents; area.AnchorRight = place / (float)opponents; area.AnchorBottom = divider;
                area.FacesDown = true;
            }
            area.CardClicked += OnCardClicked;
            area.StackMark = StackMark;
            area.ZoneClicked += OpenZone;
            area.PlayerClicked += OnPlayerClicked;
            area.CardHoverStarted += HoverStarted;
            area.CardHoverEnded += HoverEnded;
            area.GroupLiftChanged += OnGroupLifted;
            area.Resized += QueueClearPhaseBar;
            AddChild(area);
            MoveChild(area, 1 + i); // above the background, below arrows and overlays
            _areas.Add(area);
        }
        ApplyPlaymats();
    }

    private bool _clearPhaseBarQueued;

    private void QueueClearPhaseBar()
    {
        if (_clearPhaseBarQueued) return;
        _clearPhaseBarQueued = true;
        Callable.From(ClearPhaseBar).CallDeferred();
    }

    /// <summary>Tells each side how much of its left column the phase bar covers, so its commander damage shows below it.</summary>
    private void ClearPhaseBar()
    {
        _clearPhaseBarQueued = false;
        var bar = _phaseBar.GetGlobalRect();
        foreach (var area in _areas)
        {
            if (!IsInstanceValid(area) || area.IsQueuedForDeletion()) continue;
            var rect = area.GetGlobalRect();
            bool covers = _phaseBar.IsVisibleInTree() && bar.Position.Y >= rect.Position.Y && bar.Position.Y < rect.End.Y
                && bar.Position.X < rect.Position.X + 320 && bar.End.X > rect.Position.X;
            area.LeftCovered = covers ? (area.GetGlobalTransform().AffineInverse() * bar.End).Y : 0;
        }
    }

    /// <summary>
    /// Each side of the table gets its playmat: this screen's own setting for its seat, and for an opponent the
    /// built-in playmat they chose when it is known (online), otherwise this screen's setting for opponents.
    /// </summary>
    private void ApplyPlaymats()
    {
        for (int i = 0; i < _areas.Count; i++)
        {
            var player = new PlayerId(i);
            var mine = player == Bottom;
            if (AtTable)
            {
                _areas[i].SetPlaymatStyle(Playmat.Clear); // the table shows through
                continue;
            }
            _areas[i].FieldBand = null;
            var chosen = mine ? null : _session.PlaymatOf(player) is { } id && BoardStyle.Playmats.Any(p => p.Id == id) ? id : null;
            _areas[i].SetPlaymatStyle(chosen ?? Settings.Current.Playmats.ElementAtOrDefault(mine ? 0 : 1) ?? "grid");
        }
    }

    /// <summary>
    /// A career table: its picture over the whole board, each seat's playmat on it, and each player's rows of cards laid
    /// out on their playmat.
    /// </summary>
    private void LayoutTable()
    {
        _tablePicture.Visible = AtTable;
        if (!AtTable)
        {
            foreach (var mat in _tableMats) mat.Visible = false;
            _tournamentMat.Visible = false;
            foreach (var area in _areas) area.OpenEdge = false;
            return;
        }
        var table = _match!.Table!;
        if (_tablePicture.GetParent() is null)
        {
            AddChild(_tablePicture);
            _tablePicture.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            foreach (var mat in _tableMats) AddChild(mat);
            AddChild(_tournamentMat);
            // Above the background, below the player areas.
            MoveChild(_tablePicture, 1);
            for (int m = 0; m < _tableMats.Length; m++) MoveChild(_tableMats[m], 2 + m);
            MoveChild(_tournamentMat, 2 + _tableMats.Length);
            Resized += LayoutTable;
        }
        _tablePicture.Texture ??= ScenePictures.Load(table);
        var json = System.IO.Path.ChangeExtension(table, ".json");
        if (_compact)
        {
            LayoutCompactTable(json);
            return;
        }
        float height = Size.Y, divider = TableDivider * height;
        var shared = _match.TournamentMat;
        var span = new Rect2();
        for (int i = 0; i < _areas.Count; i++)
        {
            bool mine = new PlayerId(i) == Bottom;
            var place = Arcanum.UI.Career.Hotspot.LoadArea(json, mine ? "matBottom" : "matTop", mine ? TableMatBottom : TableMatTop);
            var rect = new Rect2(place.Position * Size, place.Size * Size);
            var mat = _tableMats[mine ? 1 : 0];
            if (_match.TableMats?.ElementAtOrDefault(i) is { } id) mat.SetStyle(id);
            mat.Turned = !mine;
            mat.Visible = shared is null && _match.TableMats?.ElementAtOrDefault(i) is not null;
            mat.Position = rect.Position;
            mat.Size = rect.Size;
            span = i == 0 ? rect : span.Merge(rect);
            // The rows go on the playmat (measured from the divider, as the area lays them out), whether or not there is one.
            _areas[i].FieldBand = mine
                ? (rect.Position.Y + MatMargin - divider, rect.End.Y - MatMargin - divider)
                : (divider - rect.End.Y + MatMargin, divider - rect.Position.Y - MatMargin);
        }
        // A big tournament: one mat under both players' playmat places, its band on the line between them.
        _tournamentMat.Visible = shared is not null;
        foreach (var area in _areas) area.OpenEdge = shared is not null;
        // The overlay's clock sits on the line between the players, at the right of the mats.
        _broadcast.Place(divider, shared is null ? span.End.X : 0);
        if (shared is null) return;
        // The whole table top, where the table's picture says (the rows stay where the playmats would be).
        if (Arcanum.UI.Career.Hotspot.LoadArea(json, "tournamentMat", new Rect2()) is { Size.X: > 0 } whole)
            span = new Rect2(whole.Position * Size, whole.Size * Size);
        _tournamentMat.Position = span.Position;
        _tournamentMat.Size = span.Size;
        _tournamentMat.SetName(shared);
        _tournamentMat.SetLine(divider - span.Position.Y);
        _broadcast.Place(divider, span.End.X);
    }

    private void Refresh()
    {
        var decision = _session.CurrentDecision;
        PlaceAreas(_session.ViewFor(Bottom), decision);
        ApplyPlaymats(); // an opponent's playmat can become known after the table was laid out
        LayoutTable();
        if (decision is not null && !ReferenceEquals(decision, _lastDecision))
        {
            _selected.Clear();
            _attackTargets.Clear();
            _attackWalkers.Clear();
            _attackWalker = null;
            _attackDefender = decision is AttackDecision ad ? ad.Defenders[0] : null;
            // Creatures that must attack (each combat if able, goaded, "attacks you this turn if able") start selected, at the
            // player they have to attack (their target can still be changed where the requirements allow it).
            if (decision is AttackDecision { Request: { } rules })
                foreach (var forced in rules.Complete(Array.Empty<AttackDeclaration>()))
                {
                    _attackTargets[forced.Attacker] = forced.Defender;
                    if (forced.Planeswalker is { } pw) _attackWalkers[forced.Attacker] = pw;
                }
            else if (decision is AttackDecision forced)
                foreach (var id in forced.PossibleAttackers.Where(id => _session.ViewFor(forced.Player).FindCard(id)?.AttacksEachCombat == true))
                    _attackTargets[id] = AllowedDefender(forced, id, forced.Defenders[0]);
            _blocks.Clear();
            _pendingBlocker = null;
            _pendingGroup.Clear();
            ClosePicker();
            _abilityChoiceSource = null;
            _legendConfirm = null;
            _wardConfirm = null;
            _chosenTargets.Clear();
            _chosenModes.Clear();
            _number = decision is ChooseNumberDecision nd ? nd.Request.Max : 0;
            _staged.Clear();
            _comboSource = null;
            if (decision is ManaPaymentDecision pay) _staged.AddRange(pay.Request.SuggestedTaps);
            if (decision is DamageAssignmentDecision dmg) ResetDamage(dmg);
            _lastDecision = decision;
            ChimeIfResponding(decision);
            if (decision is TargetDecision mustTarget && mustTarget.Request.SoleChoice() is { } only)
            {
                PickSoleTargets(mustTarget, only);
                decision = null; // answered: the table shows no question for it
            }
        }

        var view = _session.ViewFor(Bottom);
        var staged = _staged.Select(t => t.Source).ToHashSet();
        var attacking = view.Attacks.Select(a => a.Attacker).ToHashSet();
        if (decision is AttackDecision) attacking.UnionWith(_attackTargets.Keys);
        // The active player's side is laid out first so blockers can line up with where attackers will be.
        var activeArea = AreaOf(view.ActivePlayer);
        activeArea.Refresh(view, true, staged, attacking);
        var blockerAlign = new Dictionary<CardId, float>();
        void Align(CardId blocker, CardId attacker)
        {
            if (activeArea.TargetGlobalCenter(attacker) is { } center) blockerAlign[blocker] = center.X;
        }
        foreach (var attack in view.Attacks)
            foreach (var blocker in attack.Blockers) Align(blocker, attack.Attacker);
        if (decision is BlockDecision)
            foreach (var (blocker, blocked) in _blocks) Align(blocker, blocked[0]);
        foreach (var area in _areas.Where(a => a != activeArea))
        {
            // Blockers stay in their owner's area: they line up with the attacker only when it's above or below them (two
            // players); with opponents side by side they keep their place and the arrow shows what they block.
            var rect = area.GetGlobalRect();
            var own = blockerAlign.Where(kv => kv.Value >= rect.Position.X && kv.Value <= rect.End.X).ToDictionary(kv => kv.Key, kv => kv.Value);
            area.Refresh(view, false, staged, attacking, own);
        }
        _turnNumber.Text = Math.Max(1, view.TurnNumber).ToString();
        _stepLabel.Text = view.TurnNumber == 0 ? Loc.T("Mulligan") : EventLogFormatter.StepName(view.Step);
        ShowPresence(view);
        _phaseBar.SetCurrentStep(view.TurnNumber == 0 ? null : view.Step);
        _phaseBar.SetActivePlayer(view.TurnNumber == 0 ? null : view.Players[view.ActivePlayer.Value].Name, view.ActivePlayer == Bottom,
            BoardStyle.PlayerColor(view.ActivePlayer.Value));
        _stepTrack.SetCurrentStep(view.TurnNumber == 0 ? null : view.Step);
        _stepTrack.SetActivePlayer(view.TurnNumber == 0 ? null : view.Players[view.ActivePlayer.Value].Name, view.ActivePlayer == Bottom,
            BoardStyle.PlayerColor(view.ActivePlayer.Value));
        _stackView.Refresh(view.Stack);
        CheckPreview(view);
        _undoButton.Disabled = !_session.CanUndo || _match?.Event is not null; // no take-backs in event games

        if (view.IsGameOver)
        {
            PadPlayReport(view);
            // Say why everyone else lost, so a sudden defeat is never a mystery.
            var winner = view.Winner is { } w ? Loc.T($"{view.Players[w.Value].Name} wins!") : Loc.T("Draw");
            var reasons = _lost.Select(l => Loc.T($"{view.Players[l.Player.Value].Name} lost: {Loc.Said(l.Reason)}"));
            if (_match?.Event is { } hook && !_resultReported)
            {
                _resultReported = true;
                hook.RecordWinner(view.Winner?.Value);
            }
            ShowGameOver(winner + "\n" + string.Join("\n", reasons));
            // Automatic play of a whole event (smoke tests): go back to the event on its own.
            if (_autoplay && _match?.Event is { } back)
                GetTree().CreateTimer(0.5).Timeout += () => App.Instance.GoTo(back.ReturnScene);
            else if (_autoplay && _online is not null && App.Instance.Online.EventSession is not null && !_leavingToEvent)
            {
                _leavingToEvent = true;
                GetTree().CreateTimer(0.5).Timeout += App.Instance.Online.BackToEvent;
            }
        }

        ApplyHighlights(view, decision);
        if (_zoneViewer.Pile is not null && decision is not TargetDecision) _zoneViewer.Close(); // the targets were chosen or the choice ended
        if (_zoneOpenFor is { } choosing && !ReferenceEquals(choosing, decision)) // likewise, a graveyard or exile opened to choose from
        {
            _zoneOpenFor = null;
            _zoneViewer.Close();
        }
        _zoneViewer.Refresh(view, id => UsableNow(decision, id),
            id => decision is ChooseCardsDecision ? _selected.Contains(id) : _chosenTargets.Any(t => t.Card == id),
            ChoicePiles(decision).Count > 1 ? Loc.T("Back") : Loc.T("Close"));
        UpdateArrows(view, decision);
        BuildActionPanel(view, decision);
        PlaceActionPanel();
        ShowPanelTab(view, decision);
        // The large view covers the table: the arrows stay on its answers ("See table" among them).
        Arcanum.UI.PadFocus.KeepInside(_actionPanel, _actionCard.Visible);
        if (_actionPanel.Visible) Arcanum.UI.PadFocus.Offer(_actionPanel, PanelAnswer());
        UpdateMulliganView(decision);
        if (_autoplay && decision is not null)
        {
            // ARCANUM_AUTOPLAY=showcase[:DecisionType] freezes on the first decision of that type (default:
            // ManaPaymentDecision) so screenshots can capture it; showcase:StackPriority, on the first "respond?" question.
            if (_showcase is { } freezeOn && (decision.GetType().Name == freezeOn
                || freezeOn == "StackPriority" && decision is PriorityDecision && view.Stack.Count > 0))
            {
                GD.Print($"SHOWCASE frozen on {freezeOn}");
                if (decision is ManaPaymentDecision pay && FindCard(pay.Request.Source) is { } spellNode) ShowPreview(spellNode);
                return;
            }
            // ARCANUM_TEST_UNDO=1: every 7th manual decision, undo once first (exercises replay end to end).
            int manual = _session is GameSession { Log: var log } ? log.Entries.Count(e => e.Manual) : 0;
            if (_testUndo && manual > 0 && manual % 7 == 0 && _undoneAt.Add(manual))
            {
                GD.Print($"TEST_UNDO at {manual} manual decisions");
                GetTree().CreateTimer(0.2).Timeout += Undo;
                return;
            }
            GetTree().CreateTimer(0.35).Timeout += () => { if (!TestStackPick(decision)) AutoAnswer(decision, view); };
        }
        else if (decision is not null) PadPlayDecision(decision, view);
    }

    /// <summary>Debug autopilot (ARCANUM_AUTOPLAY=1): plays both seats greedily for smoke tests and screenshots.</summary>
    private readonly bool _testUndo = OS.GetEnvironment("ARCANUM_TEST_UNDO") == "1";
    private readonly HashSet<int> _undoneAt = new();

    private static readonly string AutoplayEnv = OS.GetEnvironment("ARCANUM_AUTOPLAY");
    private readonly bool _autoplay = AutoplayEnv == "1" || AutoplayEnv.StartsWith("showcase");
    private readonly string? _showcase = AutoplayEnv.StartsWith("showcase")
        ? (AutoplayEnv.Contains(':') ? AutoplayEnv[(AutoplayEnv.IndexOf(':') + 1)..] : nameof(ManaPaymentDecision))
        : null;

    /// <summary>
    /// ARCANUM_TEST_STACKS=1 (with autoplay): attacks and blocks go through the same code as the stack picker, choosing
    /// half of every group of identical creatures, so smoke tests exercise stacks. Returns whether it handled the decision.
    /// ARCANUM_TEST_STACKS=picker stops on the first attack with identical creatures, with the picker open (screenshots).
    /// </summary>
    private static readonly string TestStacksEnv = OS.GetEnvironment("ARCANUM_TEST_STACKS");
    private readonly bool _testStacks = TestStacksEnv is "1" or "picker";

    private bool TestStackPick(Decision decision)
    {
        if (!_testStacks || decision.IsAnswered) return false;
        var view = _session.ViewFor(decision.Player);
        CardNode? NodeOf(CardId id) => view.FindCard(id) is { } card ? AreaOf(card.Controller).FindCard(id) : null;
        switch (decision)
        {
            case AttackDecision a:
            {
                var done = new HashSet<CardId>();
                foreach (var id in a.PossibleAttackers)
                {
                    if (!done.Add(id) || NodeOf(id) is not { } node) continue;
                    var same = SameKindAmong(node, a.PossibleAttackers);
                    if (same.Count > 1 && TestStacksEnv == "picker")
                    {
                        OpenAttackPicker(a, same, node.View?.Name);
                        return true;
                    }
                    if (same.Count > 1)
                    {
                        done.UnionWith(same);
                        ApplyAttackCount(a, same, (same.Count + 1) / 2);
                        GD.Print($"STACKTEST attack with {same.Count - same.Count / 2} of {same.Count} {node.View?.Name}");
                    }
                    else _attackTargets[id] = AllowedDefender(a, id, a.Defenders[0]);
                }
                IReadOnlyList<AttackDeclaration> picked = _attackTargets.Select(kv => new AttackDeclaration(kv.Key, kv.Value, null)).ToList();
                if (a.Request is { } rules && !rules.IsLegal(picked, out _)) picked = rules.Complete(picked);
                a.Answer(picked);
                return true;
            }
            case BlockDecision b when b.Request.MinimumBlockers.Count == 0 && !b.Request.HasRequirements:
            {
                var target = b.Attackers[0];
                var done = new HashSet<CardId>();
                foreach (var id in b.PossibleBlockers.Where(bl => b.Request.CanBlock[bl].Contains(target)))
                {
                    if (!done.Add(id) || NodeOf(id) is not { } node) continue;
                    var same = SameKindAmong(node, b.PossibleBlockers);
                    done.UnionWith(same);
                    if (same.Count > 1)
                    {
                        ChoosePendingBlockers(same, (same.Count + 1) / 2);
                        GD.Print($"STACKTEST block with {(same.Count + 1) / 2} of {same.Count} {node.View?.Name}");
                    }
                    else _pendingBlocker = id;
                    foreach (var picked in PendingBlockers().Where(p => b.Request.CanBlock[p].Contains(target))) _blocks[picked] = new List<CardId> { target };
                    ClearPendingBlockers();
                    ApplyBlockCount(same, same.Count);
                }
                var blocks = BlockPairs();
                if (b.Request.IsLegal(blocks, out _)) { b.Answer(blocks); return true; }
                _blocks.Clear();
                return false;
            }
        }
        return false;
    }

    private static void AutoAnswer(Decision decision, GameView view)
    {
        if (decision.IsAnswered) return;
        switch (decision)
        {
            case MulliganDecision m: m.Answer(true); break;
            case PriorityDecision p: p.Answer(p.Legal.FirstOrDefault(a => a is PlayLand or CastSpell) ?? PassPriority.Instance); break;
            case TargetDecision t:
            {
                var picks = new List<Arcanum.Engine.Abilities.Target>();
                for (int i = 0; i < t.Request.Specs.Count; i++)
                {
                    var options = t.Request.LegalAt(i).Where(o => t.Request.IsAllowed(i, o, picks)).ToList();
                    if (options.Count == 0) break; // no legal combination of targets: cancel below
                    picks.Add(options.FirstOrDefault(o => !o.IsNone) is { } o && !o.IsNone ? o : options[0]);
                }
                t.Answer(picks.Count < t.Request.Specs.Count && t.Request.CanCancel ? null : picks);
                break;
            }
            case ManaPaymentDecision pay: pay.Answer(pay.Request.SuggestedTaps); break;
            case YesNoDecision yn: yn.Answer(true); break;
            case DamageAssignmentDecision dmg: dmg.Answer(dmg.Request.Suggested); break;
            case BlockDecision b when b.Request.MinimumBlockers.Count > 0 || b.Request.HasRequirements:
                b.Answer(b.Request.Complete(Array.Empty<BlockDeclaration>())); // keep autoplay simple around menace and lures
                break;
            case AttackDecision a:
            {
                IReadOnlyList<AttackDeclaration> attacks = a.PossibleAttackers.Take(view.AttackTaxes.FirstOrDefault(t => t.Defender == a.Defenders[0])?.Affordable ?? int.MaxValue)
                    .Select(id => new AttackDeclaration(id, view.MayAttack(id, a.Defenders[0]) ? a.Defenders[0] : a.Defenders.FirstOrDefault(d => view.MayAttack(id, d), a.Defenders[0]))).ToList();
                if (a.Request is { } rules && !rules.IsLegal(attacks, out _)) attacks = rules.Complete(attacks);
                a.Answer(attacks);
                break;
            }
            // Double-block the first attacker when possible so damage assignment gets exercised too.
            case BlockDecision b:
            {
                var target = b.Attackers[0];
                IReadOnlyList<BlockDeclaration> blocks = b.PossibleBlockers.Where(bl => b.Request.CanBlock[bl].Contains(target)).Take(2)
                    .Select(bl => new BlockDeclaration(bl, target)).ToList();
                if (!b.Request.IsLegal(blocks, out _)) blocks = b.Request.Complete(blocks);
                b.Answer(blocks);
                break;
            }
            case SelectCardsDecision s: s.Answer(view.Players[s.Player.Value].Hand.Take(s.Count).Select(c => c.Id).ToList()); break;
            case ChooseModesDecision md: md.Answer(md.Request.Possible.Take(Math.Max(1, md.Request.Min)).ToList()); break;
            case ChooseNumberDecision nd: nd.Answer(nd.Request.Max); break;
            case ChooseOptionDecision od: od.Answer(0); break;
            case ChooseCardsDecision c: c.Answer(c.Request.Options.Take(Math.Max(c.Request.Min, 1)).Take(c.Request.Max).Select(o => o.Id).ToList()); break;
        }
    }

    private Decision? _lastDecision;

    private void ApplyHighlights(GameView view, Decision? decision)
    {
        foreach (var area in _areas) area.SetPlayerTargetable(false);
        foreach (var attack in view.Attacks)
        {
            FindCard(attack.Attacker)?.SetHighlight(CardHighlight.Attacking);
            foreach (var blocker in attack.Blockers) FindCard(blocker)?.SetHighlight(CardHighlight.Blocking);
        }

        switch (decision)
        {
            case PriorityDecision p:
                foreach (var action in p.Legal)
                {
                    var id = action switch { PlayLand l => l.Card, CastSpell c => c.Card, ActivateAbility a => a.Source, TurnFaceUp t => t.Card, UnlockDoor u => u.Card, _ => (CardId?)null };
                    if (id is { } cardId) (FindCard(cardId) ?? PileCard(cardId))?.SetHighlight(CardHighlight.Playable);
                }
                break;
            case TargetDecision t:
            {
                FindCard(t.Request.Source)?.SetHighlight(CardHighlight.Selected);
                foreach (var chosen in _chosenTargets)
                    if (chosen.Card is { } c) FindCard(c)?.SetHighlight(CardHighlight.Selected);
                if (t.Request.CanAddMore(_chosenTargets.Count))
                {
                    foreach (var option in t.Request.LegalAt(_chosenTargets.Count).Where(o => t.Request.IsAllowed(_chosenTargets.Count, o, _chosenTargets)))
                    {
                        if (option.Card is { } c) FindCard(c)?.SetHighlight(CardHighlight.Playable);
                        if (option.Player is { } pl) AreaOf(pl).SetPlayerTargetable(true);
                    }
                    // Spells and abilities on the stack that can be targeted.
                    for (int i = 0; i < view.Stack.Count; i++)
                        if (t.Request.IsAllowed(_chosenTargets.Count, StackTarget(view.Stack[i]), _chosenTargets))
                            _stackView.NodeAt(i)?.SetHighlight(CardHighlight.Playable);
                }
                break;
            }
            case ManaPaymentDecision pay:
            {
                FindCard(pay.Request.Source)?.SetHighlight(CardHighlight.Selected);
                var remaining = RemainingCost(pay);
                foreach (var source in pay.Request.Sources)
                {
                    if (_staged.Any(t => t.Source == source.Source)) FindCard(source.Source)?.SetHighlight(CardHighlight.Selected);
                    else if (UsefulType(source, remaining) is not null) FindCard(source.Source)?.SetHighlight(CardHighlight.Playable);
                }
                break;
            }
            case DamageAssignmentDecision dmg:
                FindCard(dmg.Request.Attacker)?.SetHighlight(dmg.Request.ByBlocker ? CardHighlight.Blocking : CardHighlight.Attacking);
                foreach (var id in dmg.Request.Blockers)
                {
                    FindCard(id)?.SetHighlight(dmg.Request.ByBlocker ? CardHighlight.Attacking : CardHighlight.Blocking);
                    FindCard(id)?.SetAssignedDamage(_damageSplit.GetValueOrDefault(id));
                }
                break;
            case AttackDecision a:
                foreach (var id in a.PossibleAttackers)
                {
                    bool attacking = _attackTargets.TryGetValue(id, out var target);
                    FindCard(id)?.SetHighlight(attacking ? CardHighlight.Attacking : CardHighlight.Playable);
                    if (attacking && _attackWalkers.TryGetValue(id, out var walker)) FindCard(id)?.SetCaption("\u2192 " + (view.FindCard(walker)?.Name ?? "planeswalker"));
                    else if (attacking && a.Defenders.Count > 1) FindCard(id)?.SetCaption("\u2192 " + view.Players[target.Value].Name);
                }
                // Opponents' planeswalkers can be attacked too: click one to send the selected attackers at it.
                foreach (var walker in view.Battlefield.Where(c => (c.Types & Arcanum.Engine.Cards.CardType.Planeswalker) != 0 && a.Defenders.Contains(c.Controller)))
                    FindCard(walker.Id)?.SetHighlight(_attackWalker == walker.Id ? CardHighlight.Selected : CardHighlight.Playable);
                foreach (var defender in a.Defenders) AreaOf(defender).SetPlayerTargetable(defender == _attackDefender);
                break;
            case BlockDecision b:
                foreach (var id in b.Attackers)
                {
                    // With a blocker picked, only the attackers it may legally block light up.
                    bool target = _pendingBlocker is { } picked && b.Request.CanBlock[picked].Contains(id);
                    FindCard(id)?.SetHighlight(target ? CardHighlight.Playable : CardHighlight.Attacking);
                }
                foreach (var id in b.PossibleBlockers)
                {
                    var h = IsPendingBlocker(id) ? CardHighlight.Selected
                        : _blocks.ContainsKey(id) ? CardHighlight.Blocking
                        : CardHighlight.Playable;
                    FindCard(id)?.SetHighlight(h);
                }
                break;
            case SelectCardsDecision s:
                foreach (var card in view.Players[s.Player.Value].Hand)
                    FindCard(card.Id)?.SetHighlight(_selected.Contains(card.Id) ? CardHighlight.Selected : CardHighlight.Playable);
                break;
        }
    }

    /// <summary>Blocker → attacker arrows for declared and in-progress blocks, plus one following the mouse.</summary>
    private void UpdateArrows(GameView view, Decision? decision)
    {
        var arrows = new List<ArrowLayer.Arrow>();
        if (view.IsGameOver) { _arrows.SetArrows(arrows); return; }
        void Add(CardId from, CardId? to, Color color)
        {
            var fromNode = FindCard(from);
            CardNode? toNode = to is { } t ? FindCard(t) : null;
            if (fromNode is not null && (to is null || toNode is not null)) arrows.Add(new(fromNode, toNode, color));
        }

        foreach (var attack in view.Attacks)
            foreach (var blocker in attack.Blockers) Add(blocker, attack.Attacker, BoardStyle.Blocking);

        // With several opponents, show who each attacker goes after.
        if (_areas.Count > 2)
        {
            var targets = decision is AttackDecision
                ? _attackTargets.Select(kv => (kv.Key, kv.Value))
                : view.Attacks.Where(at => !at.IsBlocked).Select(at => (at.Attacker, at.Defender));
            foreach (var (attacker, defender) in targets)
                if (FindCard(attacker) is { } node && !_attackWalkers.ContainsKey(attacker)) arrows.Add(new(node, AreaOf(defender).LifeBox, BoardStyle.Attacking));
        }
        // Attacks on planeswalkers point at the planeswalker.
        {
            var walkerTargets = decision is AttackDecision
                ? _attackWalkers.Select(kv => (kv.Key, kv.Value))
                : view.Attacks.Where(at => at.Planeswalker is not null && !at.IsBlocked).Select(at => (at.Attacker, at.Planeswalker!.Value));
            foreach (var (attacker, walker) in walkerTargets)
                if (FindCard(attacker) is { } from && FindCard(walker) is { } to) arrows.Add(new(from, to, BoardStyle.Attacking));
        }

        // Spells and abilities on the stack point at their targets.
        for (int i = 0; i < view.Stack.Count; i++)
        {
            if (_stackView.NodeAt(i) is not { } stackNode) continue;
            foreach (var target in view.Stack[i].Targets)
                if (TargetControl(target) is { } to) arrows.Add(new(stackNode, to, BoardStyle.Targeting));
        }

        // While choosing targets: arrows to the ones picked so far and one following the mouse.
        if (decision is TargetDecision td && FindCard(td.Request.Source) is { } sourceNode)
        {
            foreach (var chosen in _chosenTargets)
                if (TargetControl(chosen) is { } to) arrows.Add(new(sourceNode, to, BoardStyle.Targeting));
            // A warded target waiting for "target it anyway": the arrow points at it, not at the pointer.
            if (_wardConfirm is { } ward && ward.Decision == td && TargetControl(ward.Target) is { } warded) arrows.Add(new(sourceNode, warded, BoardStyle.Targeting));
            else if (td.Request.CanAddMore(_chosenTargets.Count)) arrows.Add(new(sourceNode, null, BoardStyle.Targeting));
        }

        if (decision is BlockDecision)
        {
            foreach (var (blocker, blocked) in _blocks)
                foreach (var attacker in blocked) Add(blocker, attacker, BoardStyle.Blocking);
            if (_pendingBlocker is { } pending) Add(pending, null, BoardStyle.Selected);
        }
        _arrows.SetArrows(arrows);
    }

    /// <summary>
    /// Takes an action at priority. Casting a legendary permanent with the name of one the player already controls first
    /// asks "cast it anyway?": the legend rule (704.5j) would make them keep only one.
    /// </summary>
    private void Choose(PriorityDecision p, PlayerAction action)
    {
        var view = _session.ViewFor(p.Player);
        static bool Legendary(CardView c) => (c.Supertypes & Arcanum.Engine.Cards.Supertype.Legendary) != 0;
        if (action is CastSpell { Adventure: false, Half: null } cast && view.FindCard(cast.Card) is { } cardInZone
            && (cast.Back ? cardInZone.OtherFace : cardInZone) is { } card && Legendary(card)
            && Arcanum.Engine.Cards.CardTypeExtensions.IsPermanent(card.Types)
            && view.Battlefield.Any(c => c.Controller == p.Player && c.Name == card.Name && Legendary(c)))
        {
            _legendConfirm = (p, action, card.Name);
            _abilityChoiceSource = null;
            Refresh();
            return;
        }
        p.Answer(action);
    }

    /// <summary>
    /// What a spell or ability is, in the panel: a dim line with whose it is, its card and when it triggered, then what it does,
    /// big, with "— Target: …" or "— Affects: …" after it.
    /// </summary>
    private void AddStackItemText(GameView view, StackItemView top, bool large)
    {
        var name = top.Card.Name ?? "spell";
        var caster = view.Players[top.Controller.Value].Name;
        // An ability says what it will do (its effect), not its whole line; a spell shows its rules text.
        var parts = top.AbilityText is { } abilityText ? Arcanum.Engine.Views.AbilityTextParts.Of(abilityText) : null;
        bool triggered = parts?.Triggered == true;
        string about = $"{caster} \u00b7 {name}" + (parts is null ? "" : triggered && parts.Condition is { Length: > 0 } condition
            ? $" \u00b7 {char.ToLowerInvariant(condition[0])}{condition[1..]}" : " \u00b7 ability");
        var aboutLabel = BoardStyle.MakeLabel(about, large ? 16 : 13, BoardStyle.TextDim);
        aboutLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        aboutLabel.CustomMinimumSize = new Vector2(large ? 0 : 360, 0);
        _actionExtra.AddChild(aboutLabel);

        // What it does, big, then on the same line "— Target: …" (what it targets) or "— Affects: …" (the players it does
        // something to, when the engine can tell them for sure), small; only the names in color.
        string Bb(string text) => text.Replace("[", "[lb]");
        string PlayerName(Arcanum.Engine.Core.PlayerId player) =>
            $"[color=#{BoardStyle.PlayerColor(player.Value).ToHtml(false)}]{Bb(player == Bottom ? Loc.T("You") : view.Players[player.Value].Name)}[/color]";
        var targets = top.Targets.Where(t => !t.IsNone).ToList(); // an "up to" target may have been left unchosen
        string? tail = targets.Count > 0
            ? (targets.Count > 1 ? Loc.T("Targets: ") : Loc.T("Target: ")) + string.Join(", ", targets.Select(t => t.Player is { } pl ? PlayerName(pl)
                : Bb(t.Card is { } c ? view.FindCard(c)?.Name ?? "?" : view.Stack.FirstOrDefault(x => x.Id == t.StackObject)?.Card.Name ?? Loc.T("a spell or ability"))))
            : top.Affects is { Count: > 0 } affected ? Loc.T("Affects: ") + string.Join(", ", affected.Select(PlayerName)) : null;
        string effect = parts?.Effect ?? top.Card.OracleText;
        // A spell's whole text is longer than an ability's effect: a size smaller.
        int big = parts is not null ? (large ? 26 : 18) : (large ? 20 : 14), small = large ? 18 : 13;
        string Said(int bigSize, int smallSize) => $"[font_size={bigSize}]{Bb(effect)}[/font_size]"
            + (tail is null ? "" : $"[font_size={smallSize}][color=#{BoardStyle.TextDim.ToHtml(false)}] \u2014\u00a0{tail}[/color][/font_size]"); // the dash stays with its words
        if (effect.Length > 0 || tail is not null) AddPanelRichText(Said, big, small, large);
    }

    private Control? TargetControl(Arcanum.Engine.Abilities.Target target) =>
        target.Card is { } c ? FindCard(c) : target.Player is { } p ? AreaOf(p).LifeBox : null;

    private void BuildActionPanel(GameView view, Decision? decision)
    {
        _actionCard.Visible = false;
        foreach (var child in _actionButtons.GetChildren()) child.QueueFree();
        foreach (var child in _actionExtra.GetChildren()) child.QueueFree();
        _primaryAction = null;
        _actionExtra.Visible = false;
        _prompt.Visible = true;
        _stepLabel.Visible = true;
        _panelRichTexts.Clear();
        _actionScroll.ScrollVertical = 0;
        bool asked = decision is not null && !view.IsGameOver && !LargeMulligan(decision);
        _panelAway = asked && IsPanelAway(decision);
        _actionPanel.Visible = asked && !_panelAway;
        if (decision is null) return;

        string who = view.Players[decision.Player.Value].Name;
        if (_countAsk is { } ask && ReferenceEquals(ask.Decision, decision))
        {
            BuildCountAsk(who, ask);
            return;
        }
        // A choice asked by a spell or ability (its targets, "you may pay", a card or number to choose): what that spell or ability
        // is and does, said the same way as when it waits on the stack, above the question.
        if (decision is not (PriorityDecision or AttackDecision or BlockDecision or MulliganDecision or ManaPaymentDecision or DamageAssignmentDecision)
            && view.Acting is { } acting)
        {
            _actionExtra.Visible = true;
            AddStackItemText(view, acting, _compact);
        }
        switch (decision)
        {
            case MulliganDecision m:
                _prompt.Text = m.MulligansTaken == 0 ? Loc.T($"{who}: keep this hand?") : Loc.N(m.MulligansTaken, $"{who}: keep? ({m.MulligansTaken} mulligan)", $"{who}: keep? ({m.MulligansTaken} mulligans)");
                AddButton(Loc.T("Mulligan"), () => m.Answer(false));
                AddButton(Loc.T("Keep"), () => m.Answer(true), primary: true);
                break;

            case PriorityDecision p when _legendConfirm is { } legend && legend.Decision == p:
                _prompt.Text = Loc.T($"{who}: you already control {legend.Name}. With two, you keep one and the other goes to the graveyard. Cast it anyway?");
                AddButton(Loc.T("Cancel"), () => { _legendConfirm = null; Refresh(); });
                AddButton(Loc.T("Cast anyway"), () => { _legendConfirm = null; p.Answer(legend.Action); }, primary: true);
                break;

            case PriorityDecision p when _abilityChoiceSource is { } source:
            {
                var card = view.FindCard(source);
                _prompt.Text = Loc.T($"{who}: use {card?.Name}");
                AddButton(Loc.T("Cancel"), () => { _abilityChoiceSource = null; Refresh(); });
                foreach (var option in SourceActions(p, source))
                {
                    var label = option switch
                    {
                        PlayLand { Back: true } => Loc.T($"Play {card?.OtherFace?.Name}"),
                        PlayLand => Loc.T($"Play {card?.Name}"),
                        CastSpell { Back: true } => Loc.T($"Cast {card?.OtherFace?.Name} {card?.OtherFace?.ManaCost}"),
                        CastSpell { Adventure: true } => $"{card?.AdventureKind ?? Loc.T("Adventure")}: {card?.AdventureName} {card?.AdventureCost}",
                        CastSpell { Half: { } half } when card?.SplitHalves is { } halves && half < halves.Count => Loc.T($"Cast {halves[half]}"),
                        CastSpell { Half: Arcanum.Engine.Cards.CardDefinition.FusedHalves } when card?.SplitHalves is { Count: 2 } both => Loc.T($"Fuse: cast {both[0]} and {both[1]}"),
                        CastSpell => Loc.T($"Cast {card?.Name}"),
                        ActivateManaAbility m => Loc.T($"Add {{{m.Type.ToSymbol()}}}"),
                        TurnFaceUp { ForManaCost: true } => Loc.T($"Turn face up for {card?.FaceDownCard?.ManaCost} ({card?.FaceDownCard?.Name})"),
                        TurnFaceUp => Loc.T($"Turn face up ({card?.FaceDownCard?.Name})"),
                        UnlockDoor u when card?.SplitHalves is { } doors && u.Door < doors.Count => Loc.T($"Unlock {doors[u.Door]}"),
                        ActivateAbility a when card is not null && a.Index < card.AbilityTexts.Count => Shorten(card.AbilityTexts[a.Index]),
                        _ => Loc.T("Activate"),
                    };
                    AddButton(label, () => Choose(p, option));
                }
                break;
            }

            case YesNoDecision yn:
                _prompt.Text = $"{who}: {Loc.Said(yn.Request.Prompt)}";
                AddButton(Loc.T("No"), () => yn.Answer(false));
                AddButton(Loc.T("Yes"), () => yn.Answer(true), primary: true);
                break;

            // The target picked has ward: said in this same panel (the step being played), with the ways on from here.
            case TargetDecision t when _wardConfirm is { } ward && ward.Decision == t:
            {
                var source = view.FindCard(t.Request.Source)?.Name ?? "spell";
                _prompt.Text = Loc.T($"{who}: {ward.Name} has ward.\nTargeting it triggers ward: {source} is countered\nunless you pay {ward.Cost}.");
                if (t.Request.CanCancel) AddButton(Loc.T("Cancel"), () => { _wardConfirm = null; t.Answer(null); });
                AddButton(Loc.T("Choose another target"), () => { _wardConfirm = null; Refresh(); });
                AddButton(Loc.T("Target it anyway"), () => { _wardConfirm = null; if (_session.CurrentDecision == t) AddTarget(t, ward.Target); }, primary: true);
                break;
            }

            case TargetDecision t:
            {
                var source = view.FindCard(t.Request.Source)?.Name ?? "spell";
                var spec = t.Request.SpecAt(_chosenTargets.Count);
                bool more = spec.AnyNumber && _chosenTargets.Count >= t.Request.Specs.Count - 1;
                _prompt.Text = more
                    ? Loc.T($"{who}: choose any number of {Loc.Said(spec.Describe())} for {source} ({_chosenTargets.Count - (t.Request.Specs.Count - 1)} chosen)")
                    : spec.Optional ? Loc.T($"{who}: choose up to one {Loc.Said(spec.Describe())} for {source}") : Loc.T($"{who}: choose {Loc.Said(spec.Describe())} for {source}");
                if (ChoicePiles(t).Count > 1 && !_zoneViewer.Visible) _prompt.Text += "\n" + Loc.T("Choose where to look:");
                AddPileButtons(t);
                if (t.Request.CanCancel) AddButton(Loc.T("Cancel"), () => t.Answer(null));
                if (_chosenTargets.Count > 0) AddButton(Loc.T("Back"), () => { _chosenTargets.RemoveAt(_chosenTargets.Count - 1); Refresh(); });
                if (more)
                {
                    var done = AddButton(Loc.T("Done"), () => t.Answer(_chosenTargets.ToList()), primary: true);
                    done.Disabled = !t.Request.IsComplete(_chosenTargets.Count);
                }
                else if (spec.Optional) AddButton(Loc.T("None"), () => PickTarget(Arcanum.Engine.Abilities.Target.None), primary: true);
                break;
            }

            case ChooseModesDecision md:
            {
                var source = view.FindCard(md.Request.Source)?.Name ?? "spell";
                var count = md.Request.Min == md.Request.Max ? $"{md.Request.Max}" : $"{md.Request.Min}–{md.Request.Max}";
                _prompt.Text = Loc.T($"{who}: {source} — choose {count}");
                _actionExtra.Visible = true;
                foreach (var i in md.Request.Possible)
                {
                    int mode = i;
                    var text = (md.Request.Max > 1 && _chosenModes.Contains(mode) ? "\u2713 " : "") + md.Request.Modes[mode]; // whole: long modes wrap
                    AddChoiceButton(text, () =>
                    {
                        if (md.Request.Max == 1) { md.Answer(new[] { mode }); return; }
                        if (!_chosenModes.Remove(mode) && _chosenModes.Count < md.Request.Max) _chosenModes.Add(mode);
                        Refresh();
                    });
                }
                if (md.Request.CanCancel) AddButton(Loc.T("Cancel"), () => md.Answer(null));
                if (md.Request.Max > 1)
                {
                    var done = AddButton(Loc.T($"Confirm ({_chosenModes.Count})"), () => md.Answer(_chosenModes.OrderBy(m => m).ToList()), primary: true);
                    done.Disabled = _chosenModes.Count < md.Request.Min || _chosenModes.Count > md.Request.Max;
                }
                break;
            }

            case ChooseOptionDecision { Request.Kind: OptionKind.CardName } nameDecision:
            {
                // "Choose a card name": any card's name, so the player searches the names instead of scrolling through them all.
                _prompt.Text = $"{who}: {Loc.Said(nameDecision.Request.Prompt)}";
                var box = new VBoxContainer();
                box.AddThemeConstantOverride("separation", 6);
                var search = new LineEdit { PlaceholderText = Arcanum.UI.Menu.CardSearchBox.Placeholder, Text = _nameFilter, CustomMinimumSize = new Vector2(340, 34) };
                var results = new GridContainer { Columns = 3 };
                results.AddThemeConstantOverride("h_separation", 6);
                results.AddThemeConstantOverride("v_separation", 6);
                box.AddChild(search);
                box.AddChild(results);
                _actionExtra.Visible = true;
                _actionExtra.AddChild(box);
                void Fill(string filter)
                {
                    foreach (var child in results.GetChildren()) child.QueueFree();
                    var options = nameDecision.Request.Options;
                    var cards = App.Instance.Cards;
                    var query = cards is null ? null : Arcanum.UI.Menu.CardSearchBox.Read(search, cards);
                    bool Found(string name) => query is null || cards!.Find(name) is not { } entry
                        ? name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        : query.Matches(entry);
                    var matches = Enumerable.Range(0, options.Count)
                        .Where(i => filter.Length == 0 || Found(options[i]))
                        .OrderBy(i => filter.Length > 0 && !options[i].StartsWith(filter, StringComparison.OrdinalIgnoreCase)).Take(24).ToList();
                    foreach (var index in matches)
                    {
                        int option = index;
                        var button = BoardStyle.MakeButton(options[index], 14);
                        button.CustomMinimumSize = new Vector2(180, 34);
                        button.Pressed += () =>
                        {
                            if (_session.CurrentDecision is null) return;
                            _nameFilter = "";
                            nameDecision.Answer(option);
                            _actionPanel.Visible = false;
                        };
                        results.AddChild(button);
                    }
                }
                search.TextChanged += text => { _nameFilter = text; Fill(text); };
                Fill(_nameFilter);
                search.CallDeferred(Control.MethodName.GrabFocus);
                break;
            }

            case ChooseOptionDecision od:
            {
                _prompt.Text = $"{who}: {Loc.Said(od.Request.Prompt)}";
                // One column (long texts such as triggered abilities wrap); past six options it scrolls.
                var list = new VBoxContainer();
                list.AddThemeConstantOverride("separation", 6);
                var scroll = new ScrollContainer
                {
                    HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                    CustomMinimumSize = new Vector2(380, Math.Min(od.Request.Options.Count, 6) * 46),
                };
                list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                scroll.AddChild(list);
                _actionExtra.Visible = true;
                _actionExtra.AddChild(scroll);
                var grid = list;
                for (int i = 0; i < od.Request.Options.Count; i++)
                {
                    int option = i;
                    var button = BoardStyle.MakeButton(Loc.Said(od.Request.Options[i]), 14);
                    button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    button.CustomMinimumSize = new Vector2(0, 40);
                    button.Pressed += () =>
                    {
                        if (_session.CurrentDecision is null) return;
                        od.Answer(option);
                        _actionPanel.Visible = false;
                    };
                    grid.AddChild(button);
                }
                break;
            }

            case ChooseNumberDecision nd:
            {
                _prompt.Text = $"{who}: {Loc.Said(nd.Request.Prompt)} ({nd.Request.Min}–{nd.Request.Max})";
                var less = AddButton("\u2212", () => { _number = Math.Max(nd.Request.Min, _number - 1); Refresh(); });
                less.CustomMinimumSize = new Vector2(52, 44);
                less.Disabled = _number <= nd.Request.Min;
                var more = AddButton("+", () => { _number = Math.Min(nd.Request.Max, _number + 1); Refresh(); });
                more.CustomMinimumSize = new Vector2(52, 44);
                more.Disabled = _number >= nd.Request.Max;
                AddButton($"X = {_number}", () => nd.Answer(_number), primary: true);
                if (nd.Request.CanCancel) AddButton(Loc.T("Cancel"), () => nd.Answer(NumberRequest.Cancelled));
                break;
            }

            case ManaPaymentDecision pay:
            {
                var spell = view.FindCard(pay.Request.Source)?.Name ?? "spell";
                var remaining = RemainingCost(pay);
                _prompt.Text = Loc.T($"{who}: cast {spell}");
                _actionExtra.Visible = true;
                _actionExtra.AddChild(CostLine(Loc.T("Cost"), pay.Request.Cost.ToString()));
                if (pay.Request.FromPool.Count > 0)
                    _actionExtra.AddChild(CostLine(Loc.T("Floating mana used"), string.Concat(pay.Request.FromPool.Select(t => $"{{{t.ToSymbol()}}}"))));
                if (remaining.ManaValue > 0)
                    _actionExtra.AddChild(CostLine(Loc.T("Still needed"), remaining.ToString(), BoardStyle.Attacking));
                else
                    _actionExtra.AddChild(BoardStyle.MakeLabel(Loc.T("Fully paid \u2713"), 14, new Color("6fd08c")));
                if (_comboSource is { } combo)
                {
                    // "Add two mana in any combination of …": choose the mana this source adds.
                    var name = view.FindCard(combo.Source)?.Name ?? "source";
                    _actionExtra.AddChild(BoardStyle.MakeLabel(Loc.T($"{name}: choose the mana to add"), 14, BoardStyle.Text, bold: true));
                    foreach (var mana in Combinations(combo, remaining))
                    {
                        var (_, excess) = ManaPayment.Apply(remaining, mana);
                        var button = AddChoiceButton(string.Concat(mana.Select(t => $"{{{t.ToSymbol()}}}")) + (excess > 0 ? Loc.T("  (some of it floats)") : ""), () =>
                        {
                            _staged.Add(new ManaTap(combo.Source, mana[0], combo.Option, mana) { Amount = combo.AnyAmount ? mana.Count : null });
                            _comboSource = null;
                            Refresh();
                        });
                    }
                    AddButton(Loc.T("Back"), () => { _comboSource = null; Refresh(); });
                    break;
                }
                AddButton(Loc.T("Cancel"), () => pay.Answer(null));
                AddButton(Loc.T("Auto"), () => { _staged.Clear(); _staged.AddRange(pay.Request.SuggestedTaps); Refresh(); });
                var confirmPay = AddButton(Loc.T("Confirm"), () => pay.Answer(_staged.ToList()), primary: true);
                confirmPay.Disabled = remaining.ManaValue > 0;
                break;
            }

            case PriorityDecision p:
            {
                _prompt.Text = Loc.T($"{who}: your move");
                string resolve = Loc.T("Next");
                if (view.Stack.Count > 0)
                {
                    // Say exactly what passing lets resolve: name, rules text and targets of the top of the stack.
                    var top = view.Stack[^1];
                    var name = top.Card.Name ?? "spell";
                    resolve = Loc.T("Let it resolve");
                    // One question, said by the spell or ability itself: no step title and no prompt over it (the step column says
                    // the step). A dim line says whose it is and when it triggered, a big one what it does and to whom.
                    _prompt.Visible = false;
                    _stepLabel.Visible = false;
                    _actionExtra.Visible = true;
                    // The compact board shows it large (card and whole text).
                    bool large = _compact;
                    AddStackItemText(view, top, large);

                    // Whether the player has anything to answer with (the cards and permanents that can glow): only for someone else's.
                    if (top.Controller != decision.Player)
                    {
                        int answers = p.Legal.Select(a => a switch { CastSpell c => (Arcanum.Engine.Core.CardId?)c.Card, ActivateAbility x => x.Source, _ => null })
                            .OfType<Arcanum.Engine.Core.CardId>().Distinct().Count();
                        _actionExtra.AddChild(answers > 0
                            ? BoardStyle.MakeLabel(Loc.N(answers, $"You can answer with {answers} card.", $"You can answer with {answers} cards."), large ? 16 : 13, BoardStyle.Playable)
                            : BoardStyle.MakeLabel(Loc.T("Nothing you have can answer it."), large ? 16 : 13, BoardStyle.TextDim));
                    }
                    if (large)
                    {
                        ShowActionCard(top.Card);
                        // The small stack is under this view: what waits below the top is named here.
                        if (view.Stack.Count > 1)
                        {
                            // The same name in a row once, with a count ("Grim Vigil ×13").
                            var runs = new List<(string Name, int Count)>();
                            foreach (var item in view.Stack.Take(view.Stack.Count - 1).Reverse())
                                if (runs.Count > 0 && runs[^1].Name == (item.Card.Name ?? "?")) runs[^1] = (runs[^1].Name, runs[^1].Count + 1);
                                else runs.Add((item.Card.Name ?? "?", 1));
                            var below = BoardStyle.MakeLabel(Loc.T("Below it on the stack: ") + string.Join(", ", runs.Select(r => r.Count > 1 ? $"{r.Name} \u00d7{r.Count}" : r.Name)), 15, BoardStyle.TextDim);
                            below.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                            _actionExtra.AddChild(below);
                        }
                        AddButton(Loc.T("See table"), () => PutPanelAway(p));
                    }
                }
                // Cards in the graveyard aren't on the board: flashback and graveyard abilities get their own buttons.
                foreach (var action in p.Legal)
                {
                    var (id, label) = action switch
                    {
                        CastSpell { Half: { } half } c when view.FindCard(c.Card) is { Zone: Arcanum.Engine.State.Zone.Graveyard, SplitHalves: { } halves } g && half < halves.Count
                            => (c.Card, Loc.T($"Cast {halves[half]} (graveyard)")),
                        CastSpell { Back: true } c when view.FindCard(c.Card) is { Zone: Arcanum.Engine.State.Zone.Graveyard or Arcanum.Engine.State.Zone.Exile } g
                            => (c.Card, g.Zone == Arcanum.Engine.State.Zone.Exile ? Loc.T($"Cast {g.OtherFace?.Name} (exile)") : Loc.T($"Cast {g.OtherFace?.Name} (graveyard)")),
                        CastSpell c when view.FindCard(c.Card) is { Zone: Arcanum.Engine.State.Zone.Graveyard } g => (c.Card, Loc.T($"Flashback {g.Name}")),
                        CastSpell { Adventure: true } c when view.FindCard(c.Card) is { Zone: Arcanum.Engine.State.Zone.Exile } x => (c.Card, $"{x.AdventureKind ?? Loc.T("Adventure")}: {x.AdventureName} (" + Loc.T("exile") + ")"),
                        CastSpell c when view.FindCard(c.Card) is { Zone: Arcanum.Engine.State.Zone.Exile, PreparedSpellOf: { } on } x
                            => (c.Card, Loc.T($"Prepared: {x.Name} {x.ManaCost} ({view.FindCard(on)?.Name})")),
                        CastSpell c when view.FindCard(c.Card) is { Zone: Arcanum.Engine.State.Zone.Exile } x => (c.Card, Loc.T($"Cast {x.Name} (exile)")),
                        PlayLand l when view.FindCard(l.Card) is { Zone: Arcanum.Engine.State.Zone.Exile } x => (l.Card, Loc.T($"Play {(l.Back ? x.OtherFace?.Name : x.Name)} (exile)")),
                        // Cards outside the game (the sideboard) a permission lets the player play.
                        CastSpell c when view.FindCard(c.Card) is { Zone: Arcanum.Engine.State.Zone.Outside } o => (c.Card, Loc.T($"Cast {o.Name} (outside the game)")),
                        PlayLand l when view.FindCard(l.Card) is { Zone: Arcanum.Engine.State.Zone.Outside } o => (l.Card, Loc.T($"Play {o.Name} (outside the game)")),
                        // Cards in another player's hand a permission lets this player play.
                        CastSpell c when view.FindCard(c.Card) is { Zone: Arcanum.Engine.State.Zone.Hand } h && h.Owner != decision.Player
                            => (c.Card, Loc.T($"Cast {h.Name} ({view.Players.FirstOrDefault(pl => pl.Id == h.Owner)?.Name}'s hand)")),
                        PlayLand l when view.FindCard(l.Card) is { Zone: Arcanum.Engine.State.Zone.Hand } h && h.Owner != decision.Player
                            => (l.Card, Loc.T($"Play {h.Name} ({view.Players.FirstOrDefault(pl => pl.Id == h.Owner)?.Name}'s hand)")),
                        ActivateAbility a when view.FindCard(a.Source) is { Zone: Arcanum.Engine.State.Zone.Graveyard } g
                            => (a.Source, $"{g.Name}: {Shorten(a.Index < g.AbilityTexts.Count ? g.AbilityTexts[a.Index] : Loc.T("activate"))}"),
                        ActivateAbility a when view.FindCard(a.Source) is { Zone: Arcanum.Engine.State.Zone.Exile } x
                            => (a.Source, Loc.T($"{x.Name} (exile): {Shorten(a.Index < x.AbilityTexts.Count ? x.AbilityTexts[a.Index] : Loc.T("activate"))}")),
                        // The companion waits outside the game, not on the board.
                        PutCompanionIntoHand pc => (pc.Card, Loc.T($"Companion: {view.FindCard(pc.Card)?.Name} into your hand ({{3}})")),
                        EndLicidEffect ele => (ele.Card, Loc.T($"Pay to end the effect: {view.FindCard(ele.Card)?.Name} becomes a creature again")),
                        PayToAvoidDelayedTrigger pad => (pad.Source, Loc.T($"Pay to avoid {view.FindCard(pad.Source)?.Name}'s ability at your next upkeep")),
                        IgnoreSearchBan isb => (isb.Card, Loc.T($"Pay to ignore {view.FindCard(isb.Card)?.Name} until end of turn (you may search libraries)")),
                        _ => (default(CardId?), ""),
                    };
                    if (id is not null) AddChoiceButton(label, () => Choose(p, action));
                }
                // Only the active player ends the turn; during someone else's turn the player can only pass priority.
                if (view.ActivePlayer == decision.Player)
                    AddButton(Loc.T("End turn"), () =>
                    {
                        _session.Policy.PassTurn(view.TurnNumber); // skip the rest of the turn unless an opponent acts
                        p.Answer(PassPriority.Instance);
                    });
                if (view.Stack.Count > 0)
                    AddButton(Loc.T("Pass this turn"), () =>
                    {
                        _session.Policy.ResolveAllThisTurn(view.TurnNumber); // no more "respond?" stops until the turn ends
                        p.Answer(PassPriority.Instance);
                    });
                AddButton(resolve, () => p.Answer(PassPriority.Instance), primary: true);
                break;
            }

            case DamageAssignmentDecision dmg:
            {
                var attackerName = view.FindCard(dmg.Request.Attacker)?.Name ?? (dmg.Request.ByBlocker ? Loc.T("Blocker") : Loc.T("Attacker"));
                int remaining = dmg.Request.Power - _damageSplit.Values.Sum() - _damageToPlayer;
                _prompt.Text = dmg.Request.Prompt is { } prompt ? $"{who}: {Loc.Said(prompt)}"
                    : dmg.Request.ByBlocker ? Loc.T($"{who}: divide {dmg.Request.Power} damage from {attackerName} among the attackers it blocks")
                    : Loc.T($"{who}: assign {dmg.Request.Power} damage from {attackerName}");
                _actionExtra.Visible = true;
                foreach (var blocker in dmg.Request.Blockers) _actionExtra.AddChild(DamageRow(view, dmg, blocker, remaining));
                bool lethalToAll = dmg.Request.Lethal.All(kv => _damageSplit.GetValueOrDefault(kv.Key) >= kv.Value);
                if (dmg.Request.Trample) _actionExtra.AddChild(PlayerDamageRow(view, dmg, remaining, lethalToAll));
                _actionExtra.AddChild(BoardStyle.MakeLabel(remaining == 0 ? Loc.T("All damage assigned \u2713") : Loc.T($"Left to assign: {remaining}"), 14,
                    remaining == 0 ? new Color("6fd08c") : BoardStyle.Attacking));
                AddButton(Loc.T("Auto"), () => { ResetDamage(dmg); Refresh(); });
                var confirmDamage = AddButton(Loc.T("Confirm"), () =>
                    dmg.Answer(new DamageAssignment(new Dictionary<CardId, int>(_damageSplit), _damageToPlayer)), primary: true);
                confirmDamage.Disabled = remaining != 0 || (_damageToPlayer > 0 && !lethalToAll);
                break;
            }

            case AttackDecision a:
                _prompt.Text = Loc.T($"{who}: choose attackers");
                foreach (var tax in view.AttackTaxes)
                {
                    _actionExtra.Visible = true;
                    _actionExtra.AddChild(BoardStyle.MakeLabel(Loc.T($"Attacking {view.Players[tax.Defender.Value].Name} costs {tax.CostPerCreature} per creature (you can pay for {tax.Affordable})"), 14, BoardStyle.Attacking));
                }
                foreach (var group in view.AttackerTaxes.GroupBy(t => t.Defender))
                {
                    _actionExtra.Visible = true;
                    var each = string.Join(", ", group.Select(t => $"{view.FindCard(t.Attacker)?.Name} {{{t.Generic}}}"));
                    _actionExtra.AddChild(BoardStyle.MakeLabel(Loc.T($"Attacking {view.Players[group.Key.Value].Name} costs: {each} (you can pay {{{view.AttackTaxBudget}}})"), 14, BoardStyle.Attacking));
                }
                if (a.Defenders.Count > 1)
                {
                    // Several opponents: pick who the next attackers go after.
                    _actionExtra.Visible = true;
                    var targets = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
                    targets.AddThemeConstantOverride("separation", 6);
                    targets.AddChild(BoardStyle.MakeLabel(Loc.T("Attack:"), 13, BoardStyle.TextDim));
                    foreach (var defender in a.Defenders)
                    {
                        bool current = defender == _attackDefender;
                        var pick = current ? BoardStyle.MakePrimaryButton(view.Players[defender.Value].Name, 14) : BoardStyle.MakeButton(view.Players[defender.Value].Name, 14);
                        pick.CustomMinimumSize = new Vector2(0, 34);
                        pick.Pressed += () => ChooseAttackTarget(defender);
                        targets.AddChild(pick);
                    }
                    _actionExtra.AddChild(targets);
                }
                if (_attackTargets.Count < a.PossibleAttackers.Count)
                    AddButton(Loc.T("All"), () =>
                    {
                        foreach (var id in a.PossibleAttackers) _attackTargets.TryAdd(id, _attackDefender ?? a.Defenders[0]);
                        Refresh();
                    });
                var attacks = _attackTargets.Select(kv => new AttackDeclaration(kv.Key, kv.Value, _attackWalkers.TryGetValue(kv.Key, out var w) ? w : null)).ToList();
                // Restrictions ("can't attack alone") and requirements ("attacks each combat if able", goad, "attacks you this
                // turn if able"): only a legal declaration can be confirmed (rule 508.1c-d).
                string? attackProblem = null;
                bool attackLegal = a.Request is not { } attackRules || attackRules.IsLegal(attacks, out attackProblem);
                if (!attackLegal) _prompt.Text = $"{who}: {Loc.Said(attackProblem ?? "")}";
                var confirmAttack = AddButton(_attackTargets.Count == 0 ? Loc.T("No attacks") : Loc.T($"Attack ({_attackTargets.Count})"), () => a.Answer(attacks), primary: true);
                confirmAttack.Disabled = !attackLegal;
                break;

            case BlockDecision b:
            {
                var blocks = BlockPairs();
                bool legal = b.Request.IsLegal(blocks, out var reason);
                _prompt.Text = _pendingBlocker is { } choosing && b.Request.CanBlockSeveral(choosing)
                        ? b.Request.CanBlockAny.Contains(choosing) ? Loc.T($"{who}: choose what it blocks (any number; click it again when done)")
                            : Loc.T($"{who}: choose what it blocks (up to two; click it again when done)")
                    : !legal ? $"{who}: {Loc.Said(reason ?? "")}"
                    : _pendingBlocker is null ? Loc.T($"{who}: choose a blocker") : Loc.T($"{who}: choose what it blocks");
                if (b.Request.TaxPerBlocker is { } blockTax)
                {
                    _actionExtra.Visible = true;
                    _actionExtra.AddChild(BoardStyle.MakeLabel(Loc.T($"Blocking costs {blockTax} per creature (you can pay for {b.Request.AffordableBlockers})"), 14, BoardStyle.Attacking));
                }
                if (b.Request.BlockerCosts.Count > 0)
                {
                    _actionExtra.Visible = true;
                    var costs = string.Join(", ", b.Request.BlockerCosts.Select(kv => $"{FindCard(kv.Key)?.View?.Name ?? Loc.T("a creature")} {{{kv.Value}}}"));
                    _actionExtra.AddChild(BoardStyle.MakeLabel(Loc.T($"Blocking with these costs mana: {costs}"), 14, BoardStyle.Attacking));
                }
                var confirmBlocks = AddButton(_blocks.Count == 0 ? Loc.T("No blocks") : Loc.T($"Confirm blocks ({_blocks.Count})"), () => b.Answer(blocks), primary: true);
                confirmBlocks.Disabled = !legal;
                break;
            }

            case SelectCardsDecision s:
                _prompt.Text = s.Reason == SelectCardsReason.MulliganBottom
                    ? Loc.N(s.Count, $"{who}: choose {s.Count} card to put on the bottom", $"{who}: choose {s.Count} cards to put on the bottom")
                    : Loc.N(s.Count, $"{who}: choose {s.Count} card to discard", $"{who}: choose {s.Count} cards to discard");
                var confirm = AddButton(Loc.T($"Confirm ({_selected.Count}/{s.Count})"), () => s.Answer(_selected.ToList()), primary: true);
                confirm.Disabled = _selected.Count != s.Count;
                break;

            case ChooseCardsDecision c:
            {
                _prompt.Text = $"{who}: {Loc.Said(c.Request.Prompt)}";
                if (ChoicePiles(c).Count > 1 && !_zoneViewer.Visible) _prompt.Text += "\n" + Loc.T("Choose where to look:");
                AddPileButtons(c);
                // A cost chosen before anything is paid: backing out cancels the spell or ability.
                if (c.Request.CanCancel) AddButton(Loc.T("Cancel"), () => c.Answer(Array.Empty<CardId>()));
                var done = AddButton(ChoiceConfirmText(_selected.Count, c.Request), () => c.Answer(_selected.ToList()), primary: true);
                done.Disabled = _selected.Count < c.Request.Min || _selected.Count > c.Request.Max;
                break;
            }
        }
    }

    /// <summary>
    /// The confirm button of a card choice, saying what confirming does now: for scry and surveil where the cards go
    /// ("Keep all on top", "1 card to the bottom, 1 on top"); otherwise "Confirm (1/2)" for an exact count, "Choose none"
    /// or "Confirm 1 (up to 2)" when fewer are fine, "Confirm 1 (at least 2)" below a minimum.
    /// </summary>
    private static string ChoiceConfirmText(int selected, CardChoiceRequest request)
    {
        int total = request.Options.Count, kept = total - selected;
        string Cards(int n) => Loc.N(n, $"{n} card", $"{n} cards");
        switch (request.Purpose)
        {
            case CardChoicePurpose.ScryToBottom:
                return selected == 0 ? (total == 1 ? Loc.T("Keep it on top") : Loc.T("Keep all on top"))
                    : kept == 0 ? (total == 1 ? Loc.T("Put it on the bottom") : Loc.T("Put all on the bottom")) : Loc.T($"{Cards(selected)} to the bottom, {kept} on top");
            case CardChoicePurpose.SurveilToGraveyard:
                return selected == 0 ? (total == 1 ? Loc.T("Keep it on top") : Loc.T("Keep all on top"))
                    : kept == 0 ? (total == 1 ? Loc.T("Put it into the graveyard") : Loc.T("Put all into the graveyard")) : Loc.T($"{Cards(selected)} to the graveyard, {kept} on top");
        }
        int min = request.Min, max = request.Max;
        if (min == max) return Loc.T($"Confirm ({selected}/{max})");
        if (selected == 0 && min == 0) return Loc.T("Choose none");
        if (selected < min) return Loc.T($"Confirm {selected} (at least {min})");
        return Loc.T($"Confirm {selected} (up to {max})");
    }

    /// <summary>One blocker in the damage assignment panel: name, lethal hint and −/+ controls.</summary>
    private Control DamageRow(GameView view, DamageAssignmentDecision dmg, CardId blocker, int remaining)
    {
        var card = view.FindCard(blocker);
        int lethal = dmg.Request.Lethal[blocker];
        int amount = _damageSplit.GetValueOrDefault(blocker);

        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End, MouseFilter = MouseFilterEnum.Pass };
        row.AddThemeConstantOverride("separation", 6);
        // Hovering a row points out which card it is (names can repeat).
        row.MouseEntered += () => FindCard(blocker)?.SetHighlight(CardHighlight.Selected);
        row.MouseExited += () => FindCard(blocker)?.SetHighlight(CardHighlight.Blocking);
        row.AddChild(BoardStyle.MakeLabel(card?.Name ?? "?", 14));
        row.AddChild(BoardStyle.MakeLabel(Loc.T($"lethal {lethal}"), 12, amount >= lethal ? new Color("6fd08c") : BoardStyle.TextDim));

        var minus = BoardStyle.MakeButton("\u2212", 16, compact: true);
        minus.CustomMinimumSize = new Vector2(34, 32);
        minus.Disabled = amount == 0;
        minus.Pressed += () => { _damageSplit[blocker] = amount - 1; Refresh(); };
        var value = BoardStyle.MakeLabel(amount.ToString(), 18, bold: true);
        value.CustomMinimumSize = new Vector2(28, 0);
        value.HorizontalAlignment = HorizontalAlignment.Center;
        var plus = BoardStyle.MakeButton("+", 16, compact: true);
        plus.CustomMinimumSize = new Vector2(34, 32);
        plus.Disabled = remaining == 0;
        plus.Pressed += () => { _damageSplit[blocker] = amount + 1; Refresh(); };

        row.AddChild(minus);
        row.AddChild(value);
        row.AddChild(plus);
        return row;
    }

    private void ResetDamage(DamageAssignmentDecision dmg)
    {
        _damageSplit.Clear();
        foreach (var (blocker, amount) in dmg.Request.Suggested.ToBlockers) _damageSplit[blocker] = amount;
        _damageToPlayer = dmg.Request.Suggested.ToPlayer;
    }

    /// <summary>Trample row: damage to the defending player, only allowed once every blocker has lethal damage.</summary>
    private Control PlayerDamageRow(GameView view, DamageAssignmentDecision dmg, int remaining, bool lethalToAll)
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        row.AddThemeConstantOverride("separation", 6);
        row.AddChild(BoardStyle.MakeLabel(view.Players[dmg.Request.Defender.Value].Name, 14));
        row.AddChild(BoardStyle.MakeLabel(Loc.T("trample"), 12, lethalToAll ? new Color("6fd08c") : BoardStyle.TextDim));
        var minus = BoardStyle.MakeButton("\u2212", 16, compact: true);
        minus.CustomMinimumSize = new Vector2(34, 32);
        minus.Disabled = _damageToPlayer == 0;
        minus.Pressed += () => { _damageToPlayer--; Refresh(); };
        var value = BoardStyle.MakeLabel(_damageToPlayer.ToString(), 18, bold: true);
        value.CustomMinimumSize = new Vector2(28, 0);
        value.HorizontalAlignment = HorizontalAlignment.Center;
        var plus = BoardStyle.MakeButton("+", 16, compact: true);
        plus.CustomMinimumSize = new Vector2(34, 32);
        plus.Disabled = remaining == 0 || !lethalToAll;
        plus.Pressed += () => { _damageToPlayer++; Refresh(); };
        row.AddChild(minus);
        row.AddChild(value);
        row.AddChild(plus);
        return row;
    }

    private static Control CostLine(string title, string cost, Color? titleColor = null)
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        row.AddThemeConstantOverride("separation", 8);
        row.AddChild(BoardStyle.MakeLabel(title, 13, titleColor ?? BoardStyle.TextDim));
        row.AddChild(BoardStyle.MakeCostRow(cost));
        return row;
    }

    /// <summary>What the staged taps still leave unpaid.</summary>
    private ManaCost RemainingCost(ManaPaymentDecision pay)
    {
        ManaSourceOption? OptionOf(ManaTap t) => pay.Request.Sources.FirstOrDefault(s => s.Source == t.Source && s.Option == t.Option);
        IEnumerable<ManaType> Mana(ManaTap t) => t.Combination ?? Enumerable.Repeat(t.Type, t.Amount ?? OptionOf(t)?.Amount ?? 1);
        // Mana that can't pay generic costs only pays the symbols.
        return ManaPayment.Apply(pay.Request.RemainingAfterPool, _staged.Where(t => OptionOf(t)?.CantPayGeneric != true).SelectMany(Mana),
            _staged.Where(t => OptionOf(t)?.CantPayGeneric == true).SelectMany(Mana)).Remaining;
    }

    /// <summary>Every combination of mana a "in any combination" source can add.</summary>
    private static List<IReadOnlyList<ManaType>> Combinations(ManaSourceOption source, ManaCost remaining)
    {
        if (!source.AnyAmount) return new Arcanum.Engine.Cards.ManaOption(source.Types, source.Amount) { Combination = true }.Combinations().ToList();
        // "Remove X counters: add X mana in any combination": as many as still help (no more than it has), without floating any when possible.
        int n = Math.Max(1, Math.Min(source.Amount, remaining.ManaValue));
        var all = new Arcanum.Engine.Cards.ManaOption(source.Types, n) { Combination = true }.Combinations().ToList();
        var exact = all.Where(m => ManaPayment.Apply(remaining, m).Excess == 0).ToList();
        return exact.Count > 0 ? exact : all;
    }

    /// <summary>A mana type this source can add that still helps pay <paramref name="remaining"/>, preferring colored pips.</summary>
    private static ManaType? UsefulType(ManaSourceOption source, ManaCost remaining)
    {
        foreach (var type in source.Types) if (remaining.Pips.Contains(type)) return type;
        return remaining.Generic > 0 ? source.Types[0] : null;
    }

    /// <summary>A full-width option button in the panel's extra area (modes, long choices).</summary>
    /// <summary>The panel's rich texts and how to write them at a size (big, small), for <see cref="ScalePanelText"/>.</summary>
    private readonly Dictionary<RichTextLabel, (Func<int, int, string> Text, int Big, int Small)> _panelRichTexts = new();

    /// <summary>A text in two sizes on one line (big words, then small ones), wrapping, that the panel scales with its other text.</summary>
    private void AddPanelRichText(Func<int, int, string> text, int big, int small, bool large)
    {
        var rich = new RichTextLabel
        {
            BbcodeEnabled = true, FitContent = true, ScrollActive = false, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(large ? 0 : 360, 0), Text = text(big, small),
        };
        rich.AddThemeColorOverride("default_color", BoardStyle.Text);
        _panelRichTexts[rich] = (text, big, small);
        _actionExtra.AddChild(rich);
    }

    private Button AddChoiceButton(string text, Action onPressed)
    {
        var button = BoardStyle.MakeModalButton(text, size: _compact ? 17 : 15);
        // Long texts (a mode, an ability) get a wider button and wrap onto more lines instead of being cut.
        button.CustomMinimumSize = new Vector2(text.Length > 40 ? 520 : 320, _compact ? 40 : 34);
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        button.Alignment = HorizontalAlignment.Left;
        button.Pressed += () =>
        {
            if (_session.CurrentDecision is null) return;
            onPressed();
            if (_session.CurrentDecision is null) _actionPanel.Visible = false;
        };
        _actionExtra.Visible = true;
        _actionExtra.AddChild(button);
        return button;
    }

    private Button AddButton(string text, Action onPressed, bool primary = false)
    {
        // Answers are plain text with a gold line between them; the default one is gold.
        if (_actionButtons.GetChildren().Any(c => !c.IsQueuedForDeletion())) _actionButtons.AddChild(BoardStyle.MakeModalSeparator());
        var button = BoardStyle.MakeModalButton(text, primary, _compact ? 20 : 18);
        button.CustomMinimumSize = new Vector2(80, 36);
        button.Pressed += () =>
        {
            if (_session.CurrentDecision is null) return;
            onPressed();
            if (_session.CurrentDecision is null) _actionPanel.Visible = false; // wait for the engine's next question
        };
        _actionButtons.AddChild(button);
        if (primary) _primaryAction = button;
        return button;
    }

    /// <summary>The prompt's default answer (where a controller's focus starts).</summary>
    private Button? _primaryAction;

    /// <summary>
    /// Where a controller's focus starts in the panel: the default answer, else the first one that can be given, else the
    /// default one all the same (never the button that puts the panel away).
    /// </summary>
    private Control? PanelAnswer() =>
        _primaryAction is { Disabled: false } ? _primaryAction
        : _actionBox.FindChildren("*", nameof(Button), true, false).OfType<Button>()
            .FirstOrDefault(b => !b.Disabled && b.IsVisibleInTree() && !b.IsQueuedForDeletion()) ?? _primaryAction;

    // ---------------------------------------------------------------- input

    public override void _Process(double delta)
    {
        _session?.Poll();
        if (_session is not null) CheckScreen(delta);
        if (_online is not null)
        {
            int left = _online.DecisionSecondsLeft;
            _decisionTimer.Visible = left >= 0;
            if (left >= 0) _decisionTimer.Text = $"⏱ {left / 60}:{left % 60:00}";
            ShowPanelTabTime(left);
        }
        // Count down the seats waiting for a disconnected player.
        if (_online is not null && Time.GetTicksMsec() >= _nextSeatTick && _seatStates.Values.Any(s => s.Deadline is not null))
        {
            _nextSeatTick = Time.GetTicksMsec() + 1000;
            UpdateSeatNotes();
        }
    }

    public override void _ExitTree() => _session?.Leave();

    public override void _Input(InputEvent @event)
    {
        // "How many?" in the action panel: Esc cancels it, Left and Right move its slider, Enter answers OK (Space too, as any
        // default answer). Read before the buttons get the keys (they would move the focus); a controller's pad still moves between them.
        if (_countAsk is { } counting && _countSlider is { } countSlider && IsInstanceValid(countSlider)
            && @event is InputEventKey { Pressed: true, Keycode: Key.Escape or Key.Left or Key.Right or Key.Enter or Key.KpEnter } countKey)
        {
            if (countKey.Keycode == Key.Escape)
            {
                if (!countKey.Echo) { ClosePicker(); Refresh(); }
            }
            else if (countKey.Keycode is Key.Enter or Key.KpEnter)
            {
                if (!countKey.Echo)
                {
                    int count = counting.Value;
                    ClosePicker();
                    counting.Chosen(count);
                    Refresh();
                }
            }
            else countSlider.Value += countKey.Keycode == Key.Left ? -1 : 1;
            GetViewport().SetInputAsHandled();
            return;
        }
        TrackPointer(@event);
        if (LogTakesArrow(@event) || @event.IsActionPressed("ui_cancel") && PutPadPreviewAway())
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_drag is not { } drag) return;
        switch (@event)
        {
            case InputEventMouseMotion motion:
                if (!drag.Dragging && motion.GlobalPosition.DistanceTo(drag.Start) > 10)
                {
                    drag.Dragging = drag.Node.IsDragging = true;
                    drag.Node.LayoutTween?.Kill();
                    drag.Node.ZIndex = 300;
                    drag.Node.RotationDegrees = 0;
                }
                if (drag.Dragging) drag.Node.GlobalPosition = motion.GlobalPosition - drag.Node.Size / 2;
                break;

            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } release:
                _drag = null;
                drag.Node.IsDragging = false;
                bool cancelled = drag.Dragging ? drag.Area.IsOverHand(release.GlobalPosition) : !drag.PlaysOnRelease;
                if (!cancelled && !drag.Decision.IsAnswered) Choose(drag.Decision, drag.Action);
                else Refresh(); // dropped back onto the hand: snap into place
                break;
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (PadFocus.IsStray(@event)) return;
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            _menu.Visible = !_menu.Visible;
            GetViewport().SetInputAsHandled();
            return;
        }

        // The controller's top face button opens the stops (and closes them).
        if (@event is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Y })
        {
            if (_stopsPanel.Visible) _stopsPanel.Close();
            else _stopsPanel.Open();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Z, CtrlPressed: true })
        {
            Undo();
            GetViewport().SetInputAsHandled();
            return;
        }

        // T (the controller's − button) shows the previewed card's rules text beside it (and keeps doing so for later
        // previews) or hides it.
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.T } or InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Back }
            && _preview.Visible && _previewView is not null)
        {
            _previewShowsText = !_previewShowsText;
            ShowPreviewFace();
            GetViewport().SetInputAsHandled();
            return;
        }

        // F (the controller's R button) flips the preview of a double-faced card to its other face and back.
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F } or InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.RightShoulder }
            && _preview.Visible && _previewView?.OtherFace is not null)
        {
            _previewOtherFace = !_previewOtherFace;
            ShowPreviewFace();
            GetViewport().SetInputAsHandled();
            return;
        }

        // Space confirms the primary action.
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Space } && _actionPanel.Visible)
        {
            var primary = _actionButtons.GetChildren().OfType<Button>().LastOrDefault();
            if (primary is { Disabled: false }) primary.EmitSignal(BaseButton.SignalName.Pressed);
            GetViewport().SetInputAsHandled();
        }
        else if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Space } && _mulligan is { Visible: true, Main: { Disabled: false } main })
        {
            main.EmitSignal(BaseButton.SignalName.Pressed);
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>Playing or casting <paramref name="source"/> and its activated and mana abilities: what a click on it could mean.</summary>
    /// <summary>Graveyard or exile shown in full (clicking a pile).</summary>
    private readonly ZoneViewer _zoneViewer = new();

    /// <summary>The choice the zone shown now was opened to make (it closes with it); null for one opened just to look.</summary>
    private Decision? _zoneOpenFor;

    private void OpenZone(PlayerId player, Arcanum.Engine.State.Zone zone)
    {
        if (_zoneViewer.Visible && _zoneViewer.Player == player && _zoneViewer.Zone == zone) { _zoneOpenFor = null; _zoneViewer.Close(); return; }
        AttachZoneViewer();
        _zoneViewer.Open(player, zone);
        var decision = _session.CurrentDecision;
        _zoneOpenFor = ChoicePiles(decision).Any(p => p.Owner == player && p.Zone == zone) ? decision : null;
        Refresh();
    }

    /// <summary>Each token of a stack shown apart, to pick which of them to target.</summary>
    private void OpenTokenPile(PlayerId controller, IReadOnlyList<CardId> tokens)
    {
        AttachZoneViewer();
        _zoneOpenFor = null; // (closes by its own rule)
        _zoneViewer.OpenPile(controller, tokens);
        Refresh();
    }

    private void AttachZoneViewer()
    {
        if (_zoneViewer.GetParent() is not null) return;
        _zoneViewer.CardClicked += OnZoneCardClicked;
        _zoneViewer.CardHoverStarted += ShowPreview;
        _zoneViewer.CardHoverEnded += HoverEnded;
        AddChild(_zoneViewer);
    }

    /// <summary>A card in the zone viewer: used like a card on the board; the viewer closes once it starts something.</summary>
    private void OnZoneCardClicked(CardNode node)
    {
        var before = _session.CurrentDecision;
        bool acts = UsableNow(before, node.Id);
        OnCardClicked(node);
        if (acts && (before is PriorityDecision || before is TargetDecision)) _zoneViewer.Close();
        HidePreview(node);
    }

    /// <summary>Whether clicking this card does something in the current decision (cast, play, activate, target, choose).</summary>
    private bool UsableNow(Decision? decision, CardId id) => decision switch
    {
        PriorityDecision p => SourceActions(p, id).Count > 0,
        TargetDecision t => t.Request.CanAddMore(_chosenTargets.Count)
            ? t.Request.LegalAt(_chosenTargets.Count).Any(o => o.Card == id && t.Request.IsAllowed(_chosenTargets.Count, o, _chosenTargets))
            : false,
        ChooseCardsDecision c => c.Request.Options.Any(o => o.Id == id),
        _ => false,
    };

    private static List<PlayerAction> SourceActions(PriorityDecision p, CardId source) =>
        p.Legal.Where(a => a is ActivateAbility aa && aa.Source == source || a is ActivateManaAbility m && m.Source == source
                           || a is CastSpell c && c.Card == source || a is PlayLand l && l.Card == source || a is TurnFaceUp t && t.Card == source || a is UnlockDoor u && u.Card == source).ToList();

    private static string Shorten(string text) => text.Length <= 28 ? text : text[..27] + "\u2026";

    private void OnPlayerClicked(PlayerId player)
    {
        if (_session.CurrentDecision is AttackDecision a && a.Defenders.Contains(player)) ChooseAttackTarget(player);
        else PickTarget(Arcanum.Engine.Abilities.Target.Of(player));
    }

    /// <summary>The player a creature attacks: the one wanted, or the first it may attack when it can't attack that one.</summary>
    private PlayerId AllowedDefender(AttackDecision decision, CardId attacker, PlayerId wanted)
    {
        var view = _session.ViewFor(decision.Player);
        return view.MayAttack(attacker, wanted) ? wanted : decision.Defenders.FirstOrDefault(d => view.MayAttack(attacker, d), wanted);
    }

    /// <summary>
    /// Chooses where attackers picked from now on go (a player, or one of their planeswalkers). Creatures already attacking
    /// keep their target: to send one elsewhere, take it out of the attack and pick it again after choosing the new target.
    /// </summary>
    private void ChooseAttackTarget(PlayerId defender, CardId? walker = null)
    {
        _attackWalker = walker;
        _attackDefender = defender;
        Refresh();
    }

    /// <summary>Whether a creature attacks the target currently chosen for new attackers (that player, or that planeswalker).</summary>
    private bool AttacksChosenTarget(CardId id) =>
        _attackTargets.TryGetValue(id, out var defender) && defender == _attackDefender
        && (_attackWalkers.TryGetValue(id, out var walker) ? walker == _attackWalker : _attackWalker is null);

    /// <summary>How a stack item is targeted: a spell by its card, an ability by its stack object.</summary>
    private static Arcanum.Engine.Abilities.Target StackTarget(StackItemView item) =>
        item.AbilityText is null ? Arcanum.Engine.Abilities.Target.Of(item.Card.Id) : Arcanum.Engine.Abilities.Target.OfStack(item.Id);

    private void OnStackItemClicked(int index)
    {
        var view = _session.ViewFor(_session.CurrentDecision?.Player ?? Bottom);
        if (index < view.Stack.Count && _session.CurrentDecision is TargetDecision) PickTarget(StackTarget(view.Stack[index]));
    }

    /// <summary>Adds a target if it is legal for the next requirement; answers once every target is chosen.</summary>
    private void PickTarget(Arcanum.Engine.Abilities.Target target)
    {
        if (_session.CurrentDecision is not TargetDecision t || !t.Request.CanAddMore(_chosenTargets.Count)) return;
        if (!t.Request.IsAllowed(_chosenTargets.Count, target, _chosenTargets)) return;
        // Targeting an opponent's warded permanent: ward will counter the spell or ability unless its cost is paid (rule 702.21).
        // The action panel says so and asks how to go on; another target picked meanwhile simply replaces it.
        _wardConfirm = null;
        if (target.Card is { } id && _session.ViewFor(t.Player).FindCard(id) is { Wards.Count: > 0 } warded && warded.Controller != t.Player
            && !_chosenTargets.Any(c => c.Card == id))
        {
            _wardConfirm = (t, target, warded.Name, string.Join(", then ", warded.Wards));
            Refresh();
            return;
        }
        AddTarget(t, target);
    }

    /// <summary>
    /// Targets that must be chosen (the choice can't be cancelled) with exactly one legal set of them: picked at once, and said
    /// with an arrow from the card to each target so the table still shows what happened.
    /// </summary>
    private void PickSoleTargets(TargetDecision t, IReadOnlyList<Arcanum.Engine.Abilities.Target> targets)
    {
        var view = _session.ViewFor(t.Player);
        string Name(Arcanum.Engine.Abilities.Target target) =>
            target.Player is { } p ? (p == Bottom ? Loc.T("you") : PlayerName(p)) : target.Card is { } c ? view.FindCard(c)?.Name ?? Loc.T("a card") : Loc.T("a spell or ability");
        var source = view.FindCard(t.Request.Source) is { IsHidden: false } card ? card : null;
        _announcer.Enqueue(new(Loc.T($"{source?.Name ?? "?"} targets {string.Join(", ", targets.Select(Name))}") + "\n" + (targets.Count == 1 ? Loc.T("(the only legal target)") : Loc.T("(the only legal targets)")),
            source, 2, banner => targets.Select(TargetControl).OfType<Control>().Select(to => new ArrowLayer.Arrow(banner, to, BoardStyle.Targeting))));
        t.Answer(targets.ToList()); // the engine goes on asynchronously (continuations don't run here)
    }

    private void AddTarget(TargetDecision t, Arcanum.Engine.Abilities.Target target)
    {
        _chosenTargets.Add(target);
        if ((!t.Request.LastIsAnyNumber && _chosenTargets.Count == t.Request.Legal.Count) || (t.Request.LastIsAnyNumber && !t.Request.CanAddMore(_chosenTargets.Count) && t.Request.IsComplete(_chosenTargets.Count))) t.Answer(_chosenTargets.ToList());
        else Refresh();
    }

    // ---------------------------------------------------------------- stacks of identical tokens

    private PlayerArea? AreaHolding(CardNode node) => _areas.FirstOrDefault(a => a.FindCard(node.Id) == node);

    /// <summary>Every card that looks like this one (a stack's tokens, attacking or not) and is among <paramref name="eligible"/>.</summary>
    private List<CardId> SameKindAmong(CardNode node, IEnumerable<CardId> eligible)
    {
        var set = eligible.ToHashSet();
        return (AreaHolding(node)?.SameKind(node.Id) ?? new[] { node.Id }).Where(set.Contains).ToList();
    }

    /// <summary>The blocks picked so far, one per blocker and attacker it blocks.</summary>
    private List<BlockDeclaration> BlockPairs() => _blocks.SelectMany(kv => kv.Value.Select(attacker => new BlockDeclaration(kv.Key, attacker))).ToList();

    /// <summary>
    /// The attacker a click on an attacking stack of identical tokens means for the blocker being placed: the first of the
    /// stack not blocked yet that it can block (a blocked one leaves the stack, see <see cref="StackMark"/>), else the first it
    /// can block. Null: it can't block any of them.
    /// </summary>
    private CardId? AttackerToBlock(CardNode node, BlockDecision b, CardId blocker)
    {
        var pile = (AreaHolding(node)?.StackMembers(node.Id) ?? new[] { node.Id })
            .Where(a => b.Attackers.Contains(a) && b.Request.CanBlock[blocker].Contains(a)).Cast<CardId?>().ToList();
        return pile.FirstOrDefault(a => !_blocks.Values.Any(blocked => blocked.Contains(a!.Value))) ?? pile.FirstOrDefault();
    }

    private IEnumerable<CardId> PendingBlockers() => _pendingBlocker is { } first ? _pendingGroup.Prepend(first) : Enumerable.Empty<CardId>();

    private bool IsPendingBlocker(CardId id) => _pendingBlocker == id || _pendingGroup.Contains(id);

    private void ClearPendingBlockers()
    {
        _pendingBlocker = null;
        _pendingGroup.Clear();
    }

    /// <summary>What sets a token apart from identical ones right now, so a stack splits when some of its tokens are picked for something.</summary>
    private string? StackMark(CardId id)
    {
        var decision = _session.CurrentDecision;
        var mark = new System.Text.StringBuilder();
        if (_selected.Contains(id)) mark.Append('s');
        if (_chosenTargets.Any(t => t.Card == id)) mark.Append('t');
        if (_attackTargets.TryGetValue(id, out var defender)) mark.Append($"a{defender.Value}/{(_attackWalkers.TryGetValue(id, out var w) ? w.Value : -1)}");
        if (_blocks.TryGetValue(id, out var blocked)) mark.Append($"b{string.Join(",", blocked.Select(x => x.Value))}");
        // An attacker picked to be blocked leaves its stack, so the others stay there to be blocked too.
        if (_blocks.Where(kv => kv.Value.Contains(id)).Select(kv => kv.Key.Value).ToList() is { Count: > 0 } blockers) mark.Append($"x{string.Join(",", blockers)}");
        if (IsPendingBlocker(id)) mark.Append('p');
        if (_damageSplit.TryGetValue(id, out var dmg)) mark.Append($"d{dmg}");
        mark.Append(decision switch
        {
            ManaPaymentDecision pay => pay.Request.Sources.Any(src => src.Source == id) ? "m" : "",
            AttackDecision a => a.PossibleAttackers.Contains(id) ? "k" : "",
            BlockDecision b => (b.PossibleBlockers.Contains(id) ? "k" : "") + (b.Attackers.Contains(id) ? "a" : ""),
            DamageAssignmentDecision damage => damage.Request.Blockers.Contains(id) ? "k" : "",
            _ => UsableNow(decision, id) ? "u" : "",
        });
        return mark.ToString();
    }

    /// <summary>
    /// Asks how many of a stack of identical creatures, in the action panel (the step being played, not a window of its own):
    /// a slider, None, All, Cancel and OK.
    /// </summary>
    private void OpenPicker(string title, int min, int max, int initial, Action<int> chosen, Decision decision)
    {
        _countAsk = new CountAsk(decision, title, min, max, Math.Clamp(initial, min, max), count =>
        {
            // Ignore the answer if the decision moved on meanwhile.
            if (ReferenceEquals(_session.CurrentDecision, decision) && !decision.IsAnswered) chosen(count);
        });
        Refresh();
    }

    private void ClosePicker() => _countAsk = null;

    private void BuildCountAsk(string who, CountAsk ask)
    {
        _prompt.Text = $"{who}: {ask.Title}";
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        var value = BoardStyle.MakeLabel(Loc.T($"{ask.Value} of {ask.Max}"), 20, BoardStyle.Playable, bold: true);
        value.HorizontalAlignment = HorizontalAlignment.Center;
        var slider = _countSlider = new HSlider { MinValue = ask.Min, MaxValue = ask.Max, Step = 1, Value = ask.Value, CustomMinimumSize = new Vector2(300, 28) };
        slider.ValueChanged += v =>
        {
            ask.Value = (int)v;
            value.Text = Loc.T($"{ask.Value} of {ask.Max}");
        };
        box.AddChild(value);
        box.AddChild(slider);
        _actionExtra.Visible = true;
        _actionExtra.AddChild(box);
        AddButton(Loc.T("None"), () => slider.Value = ask.Min);
        AddButton(Loc.T("All"), () => slider.Value = ask.Max);
        AddButton(Loc.T("Cancel"), () => { ClosePicker(); Refresh(); });
        AddButton("OK", () =>
        {
            int count = ask.Value;
            ClosePicker();
            ask.Chosen(count);
            Refresh();
        }, primary: true);
    }

    /// <summary>
    /// "Attack with how many?" for a stack of identical creatures, about the target chosen for new attackers: the ones
    /// attacking it plus the ones not attacking yet can be picked; the ones attacking another target are left alone.
    /// </summary>
    private void OpenAttackPicker(AttackDecision decision, IReadOnlyList<CardId> same, string? name)
    {
        var pile = same.Where(id => !_attackTargets.ContainsKey(id) || AttacksChosenTarget(id)).ToList();
        if (pile.Count == 0) return; // all of them attack someone else
        int attacking = pile.Count(AttacksChosenTarget);
        string target = _attackWalker is { } w ? _session.ViewFor(decision.Player).FindCard(w)?.Name ?? Loc.T("that planeswalker")
            : _session.ViewFor(decision.Player).Players[(_attackDefender ?? decision.Defenders[0]).Value].Name;
        OpenPicker(Loc.T($"Attack {target} with how many {name}?"), 0, pile.Count, attacking > 0 ? attacking : pile.Count,
            count => ApplyAttackCount(decision, pile, count), decision);
    }

    /// <summary>Exactly <paramref name="count"/> of the pile attack the chosen target (the ones already attacking it first).</summary>
    private void ApplyAttackCount(AttackDecision decision, IReadOnlyList<CardId> pile, int count)
    {
        var (add, remove) = BattlefieldLayout.Pick(pile, AttacksChosenTarget, count);
        foreach (var id in remove)
        {
            _attackTargets.Remove(id);
            _attackWalkers.Remove(id);
        }
        foreach (var id in add)
        {
            _attackTargets[id] = AllowedDefender(decision, id, _attackDefender ?? decision.Defenders[0]);
            if (_attackWalker is { } walker) _attackWalkers[id] = walker;
        }
        Refresh();
    }

    /// <summary>
    /// Blocking with part of a stack. For tokens not blocking yet: how many block, then click the attacker they block.
    /// For a stack already blocking: how many of them keep blocking.
    /// </summary>
    private void OpenBlockPicker(BlockDecision decision, string? name, IReadOnlyList<CardId> members, bool blocking)
    {
        if (blocking)
            OpenPicker(Loc.T($"Block with how many {name}?"), 0, members.Count, members.Count,
                count => ApplyBlockCount(members, count), decision);
        else
            OpenPicker(Loc.T($"Block with how many {name}?"), 0, members.Count, members.Count,
                count => ChoosePendingBlockers(members, count), decision);
    }

    private void ApplyBlockCount(IReadOnlyList<CardId> members, int count)
    {
        var (_, remove) = BattlefieldLayout.Pick(members, _blocks.ContainsKey, count);
        foreach (var id in remove) _blocks.Remove(id);
        Refresh();
    }

    private void ChoosePendingBlockers(IReadOnlyList<CardId> members, int count)
    {
        ClearPendingBlockers();
        if (count > 0)
        {
            _pendingBlocker = members[0];
            _pendingGroup.AddRange(members.Skip(1).Take(count - 1));
        }
        Refresh();
    }

    private void OnCardClicked(CardNode node)
    {
        // Focused with a controller's arrows the card already shows in the preview: the confirm button acts at once.
        bool withButtons = FocusedWithButtons(node);
        if (!withButtons && _touch && !TouchActs(node)) return;
        var id = node.Id;
        switch (_session.CurrentDecision)
        {
            case TargetDecision t:
                // A stack of identical tokens: show each of them, to pick which one to target.
                if (AreaHolding(node)?.StackMembers(id) is { Count: > 1 } pile && pile.Count(m => UsableNow(t, m)) > 1)
                {
                    OpenTokenPile(node.View?.Controller ?? t.Player, pile);
                    return;
                }
                PickTarget(Arcanum.Engine.Abilities.Target.Of(id));
                return;

            case PriorityDecision p:
            {
                // Everything a click on this card could mean: play or cast it (or its Adventure), or use one of its abilities.
                var options = SourceActions(p, id);
                if (options.Count == 1 && options[0] is PlayLand or CastSpell && node.View?.Zone == Arcanum.Engine.State.Zone.Hand && !withButtons)
                {
                    // Click plays it on release; dragging it out of the hand plays it too.
                    var area = AreaOf(node.View.Owner);
                    _drag = new DragState { Node = node, Area = area, Start = GetGlobalMousePosition(), Decision = p, Action = options[0] };
                    return;
                }
                if (options.Count == 1) { Choose(p, options[0]); return; }
                if (options.Count > 1) _abilityChoiceSource = id; // several options (a card and its Adventure, cycling, abilities) open a chooser
                break;
            }

            case ManaPaymentDecision pay:
            {
                int staged = _staged.FindIndex(t => t.Source == id);
                if (staged >= 0) _staged.RemoveAt(staged); // untap: pick something else instead
                else if (pay.Request.Sources.FirstOrDefault(s => s.Source == id && s.Combination && UsefulType(s, RemainingCost(pay)) is not null) is { } comboSource)
                    _comboSource = comboSource; // choose the combination in the action panel
                else if (pay.Request.Sources.Where(s => s.Source == id).Select(s => (Source: s, Type: UsefulType(s, RemainingCost(pay))))
                             .FirstOrDefault(x => x.Type is not null) is { Type: { } type } useful)
                    // Can never tap more than what is still needed; a source that removes counters for mana removes only as many as that.
                    _staged.Add(new ManaTap(id, type, useful.Source.Option)
                        { Amount = useful.Source.AnyAmount ? Math.Min(useful.Source.Amount, RemainingCost(pay).ManaValue) : null });
                break;
            }

            case DamageAssignmentDecision dmg when dmg.Request.Blockers.Contains(id):
                // Clicking a blocker adds one damage to it.
                if (_damageSplit.Values.Sum() + _damageToPlayer < dmg.Request.Power) _damageSplit[id] = _damageSplit.GetValueOrDefault(id) + 1;
                break;

            case AttackDecision a when a.PossibleAttackers.Contains(id):
                // Identical creatures (a stack of tokens): choose how many of them attack.
                if (SameKindAmong(node, a.PossibleAttackers) is { Count: > 1 } sameAttackers)
                {
                    OpenAttackPicker(a, sameAttackers, node.View?.Name);
                    return;
                }
                if (_attackTargets.Remove(id))
                {
                    _attackWalkers.Remove(id);
                }
                else
                {
                    _attackTargets[id] = AllowedDefender(a, id, _attackDefender ?? a.Defenders[0]);
                    if (_attackWalker is { } w) _attackWalkers[id] = w;
                }
                break;

            case AttackDecision a when node.View is { } pw && (pw.Types & Arcanum.Engine.Cards.CardType.Planeswalker) != 0 && a.Defenders.Contains(pw.Controller):
                ChooseAttackTarget(pw.Controller, pw.Id);
                return;

            case BlockDecision b:
                if (b.PossibleBlockers.Contains(id))
                {
                    var stack = AreaHolding(node)?.StackMembers(id) ?? new[] { id };
                    var same = SameKindAmong(node, b.PossibleBlockers);
                    if (IsPendingBlocker(id)) ClearPendingBlockers(); // picked again: not blocking after all (or done picking attackers)
                    else if (_blocks.ContainsKey(id) && b.Request.CanBlockSeveral(id))
                    {
                        // A creature that can block any number of creatures: pick it again to add or remove attackers it blocks.
                        ClearPendingBlockers();
                        _pendingBlocker = id;
                    }
                    else if (_blocks.ContainsKey(id) && stack.Count > 1 && stack.All(_blocks.ContainsKey))
                    {
                        OpenBlockPicker(b, node.View?.Name, stack, blocking: true);
                        return;
                    }
                    else if (_blocks.Remove(id)) ClearPendingBlockers();
                    else if (same is { Count: > 1 } && same.Where(m => !_blocks.ContainsKey(m)).ToList() is { Count: > 1 } idle)
                    {
                        OpenBlockPicker(b, node.View?.Name, idle, blocking: false);
                        return;
                    }
                    else
                    {
                        ClearPendingBlockers();
                        _pendingBlocker = id;
                    }
                }
                else if (b.Attackers.Contains(id) && _pendingBlocker is { } blocker && AttackerToBlock(node, b, blocker) is { } attacked)
                {
                    id = attacked;
                    bool keepPicking = false;
                    foreach (var picked in PendingBlockers().Where(p => b.Request.CanBlock[p].Contains(id)).ToList())
                    {
                        if (b.Request.CanBlockSeveral(picked))
                        {
                            // Toggles this attacker among the ones it blocks; it stays picked for more.
                            var list = _blocks.TryGetValue(picked, out var existing) ? existing : _blocks[picked] = new List<CardId>();
                            if (!list.Remove(id)) list.Add(id);
                            if (list.Count == 0) _blocks.Remove(picked);
                            keepPicking = true;
                        }
                        else _blocks[picked] = new List<CardId> { id };
                    }
                    if (!keepPicking) ClearPendingBlockers();
                }
                break;

            case SelectCardsDecision s when node.View?.Zone == Arcanum.Engine.State.Zone.Hand && node.View.Owner == s.Player:
                if (!_selected.Remove(id) && _selected.Count < s.Count) _selected.Add(id);
                break;

            case ChooseCardsDecision c when c.Request.Options.Any(o => o.Id == id):
                if (!_selected.Remove(id) && _selected.Count < c.Request.Max) _selected.Add(id);
                break;

            default:
                return;
        }
        Refresh();
    }

    // ---------------------------------------------------------------- preview, log, game over

    private void ShowPreview(CardNode node)
    {
        if (node.View is not { IsHidden: false } view) return;
        ShowPreview(view, node, new Vector2(16, (Size.Y - BoardStyle.PreviewSize.Y) / 2));
    }

    /// <param name="foil">The card on the table whose foil shine the preview mirrors, if any.</param>
    private void ShowPreview(Arcanum.Engine.Views.CardView view, CardNode? foil, Vector2 position)
    {
        _previewFromLog = false;
        _previewCard = view;
        _preview.MirrorFoil(foil); // a foil card shines on the preview as it does under the pointer
        _previewView = view.FaceDownCard ?? view; // a face-down permanent of yours: what it really is
        _previewOtherFace = false;
        _preview.Position = position; // first: the hint and the panel beside it follow it
        ShowPreviewFace();
        _preview.Visible = true;
        _previewZone = _session.ViewFor(Bottom).FindCard(_previewView.Id)?.Zone;
    }

    /// <summary>The card the preview was opened for (as on the table), for the panel beside it.</summary>
    private Arcanum.Engine.Views.CardView? _previewCard;

    /// <summary>The card's own rules text beside the preview ([T], kept for later previews): for art that can't be read.</summary>
    private bool _previewShowsText;

    /// <summary>
    /// Beside the preview: what effects changed about the card and its state now, then rules texts: an emblem's, the other
    /// face of a double-faced card, and with [T] the shown face's own.
    /// </summary>
    private void ShowPreviewStatus()
    {
        if (_previewCard is not { } view || _previewView is not { } shown) return;
        var game = _session.ViewFor(Bottom);
        var face = _previewOtherFace && shown.OtherFace is { } flipped ? flipped : shown;
        var other = _previewOtherFace ? shown : shown.OtherFace;
        var texts = new List<(string, string)>();
        bool emblem = view.IsToken && view.Zone == Arcanum.Engine.State.Zone.Command;
        if (emblem || _previewShowsText) texts.Add((emblem ? Loc.T($"Emblem — {face.Name}") : face.Name, face.OracleText));
        if (other is not null && !emblem) texts.Add((Loc.T($"Other face — {other.Name}"), other.OracleText));
        if (_status.ShowFor(game.FindCard(view.Id) ?? view, game, texts))
            _status.Position = _preview.Position + new Vector2(_preview.Size.X + 12, 0);
    }

    private void HidePreview(CardNode node)
    {
        _preview.MirrorFoil(null);
        _previewFromLog = false;
        _preview.Visible = false;
        _status.Visible = false;
        _previewHint.Visible = false;
        _previewPadHint.Visible = false;
        _previewView = null;
    }

    /// <summary>
    /// The previewed card with the face that's up, or its other face once flipped (a double-faced card: players who may see
    /// it may look at both sides). A hint under the preview says the card has another face and how to see it.
    /// </summary>
    private void ShowPreviewFace()
    {
        if (_previewView is not { } view) return;
        _preview.Setup(_previewOtherFace && view.OtherFace is { } other ? other : view, showCostPips: false);
        ShowPreviewStatus();
        // With a controller: its buttons, drawn as the controller's keys. Else the keys, which need a keyboard: on the
        // handheld layout only a double-faced card's other face is said (in the panel).
        bool pad = Arcanum.UI.PadFocus.UsingButtons;
        _previewPadHint.Visible = pad;
        _previewHint.Visible = !_compact && !pad;
        if (pad)
        {
            foreach (var child in _previewPadHint.GetChildren()) child.QueueFree();
            var hints = new List<(string, string)> { ("−", _previewShowsText ? Loc.T("Hide text") : Loc.T("Rules text")) };
            if (view.OtherFace is not null) hints.Add(("R", _previewOtherFace ? Loc.T("Flip back") : Loc.T("Other face")));
            var bar = Arcanum.UI.RoundStyle.HintBar(hints.ToArray());
            _previewPadHint.AddChild(bar);
            _previewPadHint.Size = new Vector2(_preview.Size.X, 28);
            // Under the preview; on the handheld layout over it (under it are the player's name and life).
            bool below = !_compact;
            _previewPadHint.Position = _preview.Position + new Vector2(0, below ? _preview.Size.Y + 6 : -34);
            bar.SetAnchorsPreset(LayoutPreset.FullRect);
            return;
        }
        if (_compact) return;
        var textKey = _previewShowsText ? Loc.T("[T] hide text") : Loc.T("[T] show text");
        _previewHint.Text = view.OtherFace is null ? textKey
            : _previewOtherFace ? Loc.T($"Other face of {view.Name} — [F] flip back · {textKey}") : Loc.T($"Double-faced — [F] see the other face · {textKey}");
        _previewHint.Size = new Vector2(_preview.Size.X, 20);
        _previewHint.Position = _preview.Position + new Vector2(0, _preview.Size.Y + 4);
    }

    private bool _refreshQueued;

    private void OnGameEvent(EventView ev)
    {
        var e = ev.Event;
        if (e is PlayerLost lost) _lost.Add(lost);
        if (!_session.IsReplaying)
        {
            PlayEffect(ev);
            // The board also follows actions taken without a local decision (the computer's turn): redraw once per frame.
            if (_session.FollowsOthers && !_refreshQueued)
            {
                _refreshQueued = true;
                Callable.From(() => { _refreshQueued = false; Refresh(); }).CallDeferred();
            }
        }
        var line = EventLogFormatter.Format(ev, PlayerName, _session.RevealAll, LogLink);
        if (line is null) return;
        if (_autoplay && e is TurnBegan or PlayerLost or GameEnded) GD.Print(line); // smoke tests follow the game in the console
        AppendLogLine(e is TurnBegan ? "\n[b]" + line + "[/b]" : line);
        if (!_logPanel.Visible) _unreadLog++;
        UpdateLogBadge();
    }

    /// <summary>
    /// Visual feedback for an event. Runs while the engine is mid-resolution, before the board redraws, so card
    /// nodes are still where the player last saw them.
    /// </summary>
    /// <summary>
    /// The opening hand, large and centered on the local half, while a mulligan is being decided; the same view shows
    /// the cards of any other card choice (scry, surveil...).
    /// </summary>
    private void UpdateMulliganView(Decision? decision)
    {
        if (ChoicePiles(decision) is { Count: > 0 } piles)
        {
            // Cards in graveyards or exile are picked in the zone viewer; a single pile opens at once (once per pick, so it
            // can be closed and opened again from its button).
            _mulligan.HideHand();
            var pick = (decision!, _chosenTargets.Count);
            if (piles.Count == 1 && !Equals(_pileOpenedFor, pick))
            {
                _pileOpenedFor = pick;
                var (owner, zone, _) = piles[0];
                if (!(_zoneViewer.Visible && _zoneViewer.Player == owner && _zoneViewer.Zone == zone))
                    Callable.From(() => { if (ReferenceEquals(_session.CurrentDecision, decision)) OpenZone(owner, zone); }).CallDeferred();
            }
            return;
        }
        if (decision is ChooseCardsDecision choice)
        {
            var who = PlayerName(choice.Player);
            // The compact board: the whole screen with the answers under the cards, unless the player asked to see the
            // board; the full board keeps them in the action panel.
            if (_compact && !LargeChoice(choice))
            {
                _mulligan.HideHand();
                return;
            }
            _mulligan.Large = _compact;
            if (_compact) _mulligan.SetAnswers(ChoiceAnswers(choice), small: true);
            bool ordering = choice.Request.Purpose is CardChoicePurpose.ScryToBottom or CardChoicePurpose.SurveilToGraveyard;
            _mulligan.ShowHand(choice.Request.Options, $"{who}: {Loc.Said(choice.Request.Prompt)}", _selected, selectable: true,
                choice, complete: _selected.Count >= choice.Request.Max, startOnCards: !ordering);
            return;
        }
        bool bottom = decision is SelectCardsDecision { Reason: SelectCardsReason.MulliganBottom };
        if (decision is not (MulliganDecision or SelectCardsDecision { Reason: SelectCardsReason.MulliganBottom }))
        {
            _mulligan.HideHand();
            return;
        }
        // The deciding player's own view: in hotseat that's their hand even when hands are hidden from each other.
        var view = _session.ViewFor(decision.Player);
        var name = view.Players[decision.Player.Value].Name;
        var title = decision switch
        {
            MulliganDecision { MulligansTaken: 0 } => Loc.T($"{name}: opening hand"),
            MulliganDecision m => Loc.N(m.MulligansTaken, $"{name}: new hand ({m.MulligansTaken} mulligan)", $"{name}: new hand ({m.MulligansTaken} mulligans)"),
            SelectCardsDecision s => Loc.N(s.Count, $"{name}: choose {s.Count} card to put on the bottom", $"{name}: choose {s.Count} cards to put on the bottom"),
            _ => name,
        };
        // The compact board: the whole screen, with the answers under the hand (the action panel is put away).
        _mulligan.Large = _compact;
        if (_compact)
            _mulligan.SetAnswers(decision switch
            {
                MulliganDecision m => new (string, Action, bool, bool)[]
                {
                    (Loc.T("Mulligan"), Answer(() => m.Answer(false)), false, true),
                    (Loc.T("Keep"), Answer(() => m.Answer(true)), true, true),
                },
                SelectCardsDecision s => new (string, Action, bool, bool)[]
                {
                    (Loc.T($"Confirm ({_selected.Count}/{s.Count})"), Answer(() => s.Answer(_selected.ToList())), true, _selected.Count == s.Count),
                },
                _ => Array.Empty<(string, Action, bool, bool)>(),
            }, small: bottom);
        _mulligan.ShowHand(view.Players[decision.Player.Value].Hand, title, _selected, selectable: bottom,
            decision, complete: decision is SelectCardsDecision select && _selected.Count >= select.Count, startOnCards: true);
    }

    /// <summary>An answer to the current decision from a button of the large mulligan view (as the action panel's buttons do).</summary>
    private Action Answer(Action answer) => () =>
    {
        if (_session.CurrentDecision is null) return;
        answer();
        if (_session.CurrentDecision is null) _mulligan.SetAnswers(Array.Empty<(string, Action, bool, bool)>());
    };

    /// <summary>The compact board answers a mulligan, and a choice among cards, in the large view, not in the action panel.</summary>
    private bool LargeMulligan(Decision? decision) =>
        _compact && decision is MulliganDecision or SelectCardsDecision { Reason: SelectCardsReason.MulliganBottom }
        || _compact && decision is ChooseCardsDecision choice && LargeChoice(choice);

    /// <summary>Whether the compact board shows this choice's cards over the whole screen now.</summary>
    private bool LargeChoice(ChooseCardsDecision choice) => ChoicePiles(choice).Count == 0 && !ReferenceEquals(_panelAwayFor, choice);

    /// <summary>The answers to a choice among cards in the large view (the action panel's, and looking at the board).</summary>
    private IReadOnlyList<(string, Action, bool, bool)> ChoiceAnswers(ChooseCardsDecision choice)
    {
        var request = choice.Request;
        var answers = new List<(string, Action, bool, bool)> { (Loc.T("See table"), () => PutPanelAway(choice), false, true) };
        if (request.CanCancel) answers.Add((Loc.T("Cancel"), Answer(() => choice.Answer(Array.Empty<CardId>())), false, true));
        answers.Add((ChoiceConfirmText(_selected.Count, request), Answer(() => choice.Answer(_selected.ToList())), true,
            _selected.Count >= request.Min && _selected.Count <= request.Max));
        return answers;
    }

    /// <summary>The pick the single pile was last opened for, so it opens by itself only once.</summary>
    private (Decision, int)? _pileOpenedFor;

    /// <summary>
    /// The graveyards and exiles holding cards the current decision can pick (owner, zone, how many), in seat order: a target
    /// that can be a card there, or a card choice made only among such cards. They're picked in the zone viewer, a pile at a time.
    /// </summary>
    private List<(PlayerId Owner, Arcanum.Engine.State.Zone Zone, int Count)> ChoicePiles(Decision? decision)
    {
        if (decision is null) return new();
        var view = _session.ViewFor(decision.Player);
        IEnumerable<CardView> cards = decision switch
        {
            TargetDecision t when t.Request.CanAddMore(_chosenTargets.Count) => t.Request.LegalAt(_chosenTargets.Count)
                .Where(o => o.Card is not null && t.Request.IsAllowed(_chosenTargets.Count, o, _chosenTargets))
                .Select(o => view.FindCard(o.Card!.Value)).OfType<CardView>(),
            ChooseCardsDecision c when c.Request.Options.All(InPile) => c.Request.Options,
            _ => Enumerable.Empty<CardView>(),
        };
        return cards.Where(InPile).GroupBy(c => (c.Owner, c.Zone)).OrderBy(g => g.Key.Owner.Value).ThenBy(g => g.Key.Zone)
            .Select(g => (g.Key.Owner, g.Key.Zone, g.Count())).ToList();

        static bool InPile(CardView c) => c.Zone is Arcanum.Engine.State.Zone.Graveyard or Arcanum.Engine.State.Zone.Exile;
    }

    /// <summary>A button for each graveyard or exile with cards to pick: it opens that pile in the zone viewer.</summary>
    private void AddPileButtons(Decision decision)
    {
        foreach (var (owner, zone, count) in ChoicePiles(decision))
        {
            bool open = _zoneViewer.Visible && _zoneViewer.Player == owner && _zoneViewer.Zone == zone;
            bool own = owner == decision.Player, graveyard = zone == Arcanum.Engine.State.Zone.Graveyard;
            var pile = own ? graveyard ? Loc.T("Your graveyard") : Loc.T("Your exile") : graveyard ? Loc.T($"{PlayerName(owner)}'s graveyard") : Loc.T($"{PlayerName(owner)}'s exile");
            var text = (open ? "\u25b8 " : "") + pile + " " + Loc.T($"({count} to choose from)");
            AddChoiceButton(text, () => { if (!open) OpenZone(owner, zone); });
        }
    }

    private string PlayerName(PlayerId player) => _session.ViewFor(Bottom).Players[player.Value].Name;

    /// <summary>Completes once queued announcements and short holds (e.g. after combat damage) are over.</summary>
    private async Task PresentationAsync()
    {
        // The same ability resolving again and again: nothing to wait for until the last one (its effects are shown added up).
        while (IsInstanceValid(this) && _repeating is null && (_announcer.Busy || Time.GetTicksMsec() < _holdUntilMs || _combatFlushQueued || _strikesQueued || _striking))
            await ToSignal(GetTree().CreateTimer(0.05), SceneTreeTimer.SignalName.Timeout);
    }

    private void Hold(double seconds) =>
        _holdUntilMs = Math.Max(_holdUntilMs, Time.GetTicksMsec() + (ulong)(seconds * BoardStyle.AnimationScale * 1000));

    /// <summary>Turns what other players (the computer, people elsewhere) do into announcements, and holds the game on key moments.</summary>
    private void Announce(EventView ev)
    {
        // A look at a hand lasts until a card is chosen from it or the spell or ability is done.
        if (_handLookedAt is { } looked && ev.Event is ChosenFromHand or SpellResolved or AbilityResolved or PriorityGiven or StepBegan)
        {
            AreaOf(looked).SetHandNote(null);
            _handLookedAt = null;
        }
        switch (ev.Event)
        {
            case TurnBegan t:
                AnnounceTurn(t);
                if (TimeCalledAt is { } called && t.TurnNumber > called)
                    _announcer.Enqueue(new(Loc.T($"Additional turn {t.TurnNumber - called} of {Arcanum.Engine.Game.AdditionalTurns}"), null, 1.5));
                break;
            case ModeAnnounced m:
                // The game mode speaks to everyone: not a player's action, so always shown and held.
                _announcer.Enqueue(new($"{Loc.Said(m.Mode)}\n{Loc.Said(m.Text)}", null, 3));
                Hold(3);
                break;
            case GameRestarted restarted:
                // Everyone's board starts over: always shown and held.
                _announcer.Enqueue(new(Loc.T($"{PlayerName(restarted.By)} restarts the game!\nA new game begins; {PlayerName(restarted.By)} goes first."), null, 3.5));
                Hold(3.5);
                break;
            case TimeCalled tc:
                _announcer.Enqueue(new(Loc.T($"Time! The round is over.\nThis turn is turn 0, then {tc.AdditionalTurns} more turns; if nobody has won by then, the game is a draw."), null, 3.5));
                Hold(3.5);
                break;
            case HandLookedAt l when _session.Announces(l.Looker):
                AnnounceHandLook(l.Looker, l.Player);
                break;
            case HandRevealed { Chooser: { } chooser } h when _session.Announces(chooser):
                AnnounceHandLook(chooser, h.Player);
                break;
            case ChosenFromHand c when _session.Announces(c.Chooser):
                foreach (var card in c.Cards)
                    _announcer.Enqueue(new(Loc.T($"{PlayerName(c.Chooser)} chooses {ev.Name(card)} from {HandOf(c.Player)}"), ViewOf(ev, card), 2.5));
                break;
            case SpellCast c when _session.Announces(c.Player):
                AnnounceStackObject(ev, c.Player, c.Card, Loc.T($"{PlayerName(c.Player)} casts {ev.Name(c.Card)}"), null);
                break;
            case AbilityActivated a when _session.Announces(a.Player):
                AnnounceStackObject(ev, a.Player, a.Source, Loc.T($"{PlayerName(a.Player)} activates {ev.Name(a.Source)}"), a.Text);
                break;
            case AbilityTriggered t when _session.Announces(t.Controller):
                AnnounceStackObject(ev, t.Controller, t.Source, Loc.T($"{PlayerName(t.Controller)} \u2014 triggered: {ev.Name(t.Source)}"), t.Text);
                break;
            case TriggerRemovedNoTargets r:
                _announcer.Enqueue(new((r.Controller == Bottom ? Loc.T($"Your {ev.Name(r.Source)} triggers, but there are no legal targets") : Loc.T($"{PlayerName(r.Controller)}'s {ev.Name(r.Source)} triggers, but there are no legal targets")) + $"\n{r.Text}",
                    ViewOf(ev, r.Source), 2.5));
                break;
            case FizzledOnResolution f:
                _announcer.Enqueue(new(Loc.T($"{ev.Name(f.Source)} does nothing: its targets are no longer legal"), ViewOf(ev, f.Source), 2));
                break;
            case AttackerDeclared a when ev.Card(a.Attacker) is { } attacker && _session.Announces(attacker.Controller):
                _pendingAttacks.Add(ev);
                QueueCombatFlush();
                break;
            case BlockerDeclared b when ev.Card(b.Blocker) is { } blocker && _session.Announces(blocker.Controller):
                _pendingBlocks.Add(ev);
                QueueCombatFlush();
                break;
            case PreparedChanged pc:
                _announcer.Enqueue(new(pc.Prepared ? Loc.T($"{ev.Name(pc.Card)} becomes prepared") : Loc.T($"{ev.Name(pc.Card)} is no longer prepared"), ViewOf(ev, pc.Card), 1.5));
                break;
            case TurnedFaceUp up:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(up.Player)} turns {ev.Name(up.Card)} face up"), ViewOf(ev, up.Card), 1.5));
                break;
            case ClassLevelChanged lv:
                _announcer.Enqueue(new(Loc.T($"{ev.Name(lv.Card)} becomes level {lv.Level}"), ViewOf(ev, lv.Card), 1.5));
                break;
            case Foraged fg:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(fg.Player)} forages"), null, 1.2));
                break;
            // Earthbending and airbending have their own lines (the land that becomes a creature, the card exiled).
            case Bent { Kind: Arcanum.Engine.State.Bending.Water } wb:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(wb.Player)} waterbends"), null, 1.2));
                break;
            case Bent { Kind: Arcanum.Engine.State.Bending.Fire } fb:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(fb.Player)} firebends: red mana until end of combat"), null, 1.2));
                break;
            case CompanionRevealed cr:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(cr.Player)} reveals their companion: {ev.Name(cr.Card)}"), ViewOf(ev, cr.Card), 2.0));
                break;
            case CompanionPutIntoHand ch:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(ch.Player)} puts their companion {ev.Name(ch.Card)} into their hand"), ViewOf(ev, ch.Card), 1.5));
                break;
            case Manifested mf:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(mf.Player)} manifests a card face down"), ViewOf(ev, mf.Card), 1.5));
                break;
            case Cloaked ck:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(ck.Player)} cloaks a card (face down, ward {{2}})"), ViewOf(ev, ck.Card), 1.5));
                break;
            case Suspected su:
                _announcer.Enqueue(new(su.No ? Loc.T($"{ev.Name(su.Card)} is no longer suspected") : Loc.T($"{PlayerName(su.By)} suspects {ev.Name(su.Card)} (menace, can't block)"), ViewOf(ev, su.Card), 1.5));
                break;
            case ManifestedDread md when md.ToGraveyard.Count > 0:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(md.Player)} manifests dread and puts {string.Join(", ", md.ToGraveyard.Select(ev.Name))} into their graveyard"), ViewOf(ev, md.ToGraveyard[0]), 1.5));
                break;
            case DoorUnlocked du:
                _announcer.Enqueue(new(du.Fully ? Loc.T($"{PlayerName(du.Player)} unlocks {du.DoorName}: the Room is fully unlocked") : Loc.T($"{PlayerName(du.Player)} unlocks {du.DoorName}"), ViewOf(ev, du.Card), 1.5));
                break;
            case DoorLocked dl:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(dl.Player)} locks {dl.DoorName}"), ViewOf(ev, dl.Card), 1.5));
                break;
            case Clashed cl:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(cl.Player)} clashes with {PlayerName(cl.Opponent)}: {(cl.PlayerCard is { } mine ? ev.Name(mine) : Loc.T("no card"))} against {(cl.OpponentCard is { } theirs ? ev.Name(theirs) : Loc.T("no card"))}.") + " " + (cl.Winner is { } w ? Loc.T($"{PlayerName(w)} wins the clash.") : Loc.T("Nobody wins the clash.")),
                    cl.PlayerCard is { } shown ? ViewOf(ev, shown) : null, 2.0));
                break;
            case Blighted bl:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(bl.Player)} blights {bl.Count}: {ev.Name(bl.Card)}"), ViewOf(ev, bl.Card), 1.5));
                break;
            case PermanentDestroyed d:
                _announcer.Enqueue(Gathered(ev.Name(d.Card), Loc.T("is destroyed"), Loc.T("are destroyed"), ViewOf(ev, d.Card)));
                break;
            case PermanentSacrificed sc:
                _announcer.Enqueue(Gathered(ev.Name(sc.Card), Loc.T("is sacrificed"), Loc.T("are sacrificed"), ViewOf(ev, sc.Card)));
                break;
            case SpellCountered sp:
                _announcer.Enqueue(new(Loc.T($"{ev.Name(sp.Card)} is countered"), ViewOf(ev, sp.Card), 1.5));
                break;
            case AbilityCountered ac:
                _announcer.Enqueue(new(Loc.T($"An ability of {ev.Name(ac.Source)} is countered"), ViewOf(ev, ac.Source), 1.5));
                break;
            case CardsRevealed { Cards.Count: > 0 } rv:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(rv.Player)} reveals {RevealedNames(ev, rv.Cards)}"), ViewOf(ev, rv.Cards[^1]), 2.0));
                break;
            case ChoiceMade cm:
                _announcer.Enqueue(new(cm.Sentence ? Loc.Said(cm.Choice) : Loc.T($"{ev.Name(cm.Card)}: {Loc.Said(cm.Choice)} chosen"), ViewOf(ev, cm.Card), 1.5));
                break;
            case CoinsFlipped cf:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(cf.Player)} flips {cf.Count} coins: {cf.Heads} heads"), ViewOf(ev, cf.Source), 2.0));
                break;
            case TurnSkipped ts:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(ts.Player)} skips a turn"), null, 2.0));
                break;
            case UntapStepSkipped us:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(us.Player)} skips their untap step"), null, 2.0));
                break;
            case PlayerControlled pc:
                _announcer.Enqueue(new(pc.Controller == Bottom ? Loc.T($"You control {PlayerName(pc.Controlled)} this turn: you see what they see and make their decisions")
                    : pc.Controlled == Bottom ? Loc.T($"{PlayerName(pc.Controller)} controls you this turn and makes your decisions")
                    : Loc.T($"{PlayerName(pc.Controller)} controls {PlayerName(pc.Controlled)} this turn"), null, 2.5));
                break;
            case ControlChanged cc:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(cc.NewController)} gains control of {ev.Name(cc.Card)}"), ViewOf(ev, cc.Card), 1.5));
                break;
            case PermanentFlipped fl when ViewOf(ev, fl.Card) is { } flipped:
                _announcer.Enqueue(new(Loc.T($"{fl.FromName} flips into {flipped.Name}"), flipped, 1.5));
                break;
            case PermanentTransformed tf when ViewOf(ev, tf.Card) is { } turned:
                _announcer.Enqueue(new(Loc.T($"{turned.OtherFace?.Name ?? ev.Name(tf.Card)} transforms into {turned.Name}"), turned, 1.5));
                break;
            case CardMoved { From: Arcanum.Engine.State.Zone.Battlefield, To: Arcanum.Engine.State.Zone.Exile } m when !_playerLeaving && !_session.ViewFor(Bottom).Players[m.Owner.Value].HasLost:
                _announcer.Enqueue(new(Loc.T($"{ev.Name(m.Card)} is exiled"), ViewOf(ev, m.Card), 1.5));
                break;
            case CardMoved { From: Arcanum.Engine.State.Zone.Battlefield, To: Arcanum.Engine.State.Zone.Hand } m:
                _announcer.Enqueue(new(Loc.T($"{ev.Name(m.Card)} returns to {PlayerName(m.Owner)}'s hand"), ViewOf(ev, m.Card), 1.5));
                break;
            case PlayerLost l:
                _announcer.Enqueue(new(Loc.T($"{PlayerName(l.Player)} loses: {Loc.Said(l.Reason)}"), null, 2.5));
                break;
        }
    }

    /// <summary>
    /// "X is destroyed" for one permanent; several in a row (a spell destroying them all) are said together: "X, Y and 3
    /// Sprites are destroyed", without a card picture.
    /// </summary>
    private static Announcer.Announcement Gathered(string name, string one, string many, Arcanum.Engine.Views.CardView? card) =>
        new($"{name} {one}", card, 1.5, Group: many, Items: new[] { name }, Merge: (shown, next) =>
        {
            var items = shown.Items!.Concat(next.Items!).ToList();
            var names = items.GroupBy(n => n).Select(g => g.Count() == 1 ? g.Key : $"{g.Count()} \u00d7 {g.Key}").ToList();
            var list = names.Count == 1 ? names[0] : string.Join(", ", names.SkipLast(1)) + Loc.T(" and ") + names[^1];
            return shown with { Items = items, Card = null, Times = items.Count, Text = $"{list} {(items.Count == 1 ? one : many)}", Seconds = 2.5 };
        });

    /// <summary>The names of revealed cards for an announcement: all of a few, or the count and the last ones of many.</summary>
    private static string RevealedNames(EventView ev, IReadOnlyList<CardId> cards) =>
        cards.Count <= 4 ? string.Join(", ", cards.Select(ev.Name)) : Loc.T($"{cards.Count} cards, the last {string.Join(", ", cards.TakeLast(3).Select(ev.Name))}");

    /// <summary>
    /// A sound when the local player has to answer an opponent: priority with an opponent's spell or ability on top of the
    /// stack (once per object), blockers to declare, or another choice asked during an opponent's turn (at most every few seconds).
    /// </summary>
    private void ChimeIfResponding(Decision decision)
    {
        if (decision.Player != Bottom) return;
        var view = _session.ViewFor(Bottom);
        bool respond;
        if (decision is PriorityDecision)
        {
            // Once per spell or ability; the same ability of the same card again and again counts once.
            var top = view.Stack.Count > 0 ? view.Stack[^1] : null;
            var key = top is null ? null : $"{top.Id}" is var id && top.AbilityText is { } text ? $"{top.Card.Id.Value}|{text}" : id;
            respond = top is not null && top.Controller != Bottom && key != _respondChimedFor;
            if (key is not null) _respondChimedFor = key;
        }
        else respond = decision is BlockDecision
                       || (view.ActivePlayer != Bottom && decision is not MulliganDecision && Time.GetTicksMsec() - _respondChimedAt > 3000);
        if (!respond) return;
        _respondChimedAt = Time.GetTicksMsec();
        _respondChime.Chime();
    }

    /// <summary>The large "whose turn" banner (queued like any announcement), with a soft chime when the turn is yours.</summary>
    private void AnnounceTurn(TurnBegan turn)
    {
        bool own = turn.ActivePlayer == Bottom;
        _announcer.Enqueue(new(own ? Loc.T("Your turn") : Loc.T($"{PlayerName(turn.ActivePlayer)}'s turn"), null, 1.1,
            Turn: new(Loc.T($"Turn {turn.TurnNumber}"), BoardStyle.PlayerColor(turn.ActivePlayer.Value)),
            OnShown: own ? _turnChime.Chime : null));
    }

    private string HandOf(PlayerId player) => player == Bottom ? Loc.T("your hand") : Loc.T($"{PlayerName(player)}'s hand");

    /// <summary>Another player looks at a hand (to choose from it, or just to see it): said, and noted beside that hand while it lasts.</summary>
    private void AnnounceHandLook(PlayerId looker, PlayerId owner)
    {
        var text = Loc.T($"{PlayerName(looker)} is looking at {HandOf(owner)}");
        _announcer.Enqueue(new(text, null, 2));
        if (_handLookedAt is { } earlier) AreaOf(earlier).SetHandNote(null);
        AreaOf(owner).SetHandNote(text);
        _handLookedAt = owner;
    }

    /// <summary>The card as it was when the event happened (falls back to the current view).</summary>
    private CardView? ViewOf(EventView ev, CardId id) =>
        ev.Card(id) is { IsHidden: false } v ? v : _session.ViewFor(Bottom).FindCard(id) is { IsHidden: false } now ? now : null;

    /// <summary>A spell or ability just put on the stack: its card, what it does, and arrows to its targets.</summary>
    private void AnnounceStackObject(EventView ev, PlayerId player, CardId source, string head, string? abilityText)
    {
        var targets = ev.Stack?.Targets ?? (IReadOnlyList<Arcanum.Engine.Abilities.Target>)Array.Empty<Arcanum.Engine.Abilities.Target>();
        string TargetName(Arcanum.Engine.Abilities.Target t) =>
            t.Player is { } p ? (p == Bottom ? Loc.T("you") : PlayerName(p)) : t.Card is { } c ? ev.Name(c) : Loc.T("an ability");
        // An ability is said by its effect (what it will do): the trigger condition or cost is what just happened.
        var rest = (abilityText is { Length: > 0 } ? $"\n{Arcanum.Engine.Views.AbilityTextParts.Of(abilityText).Effect}" : "")
                   + (targets.Count > 0 ? $"\n\u2192 {string.Join(", ", targets.Select(TargetName))}" : "");
        // The same ability of the same card with the same targets, again and again (a trigger for each creature that died):
        // said once, with how many times. Another card with the same ability is said on its own.
        var group = abilityText is null ? null : $"{player.Value}|{source.Value}|{head}|{abilityText}|{string.Join(",", targets.Select(TargetName))}";
        _announcer.Enqueue(new(head + rest, ViewOf(ev, source), targets.Count > 0 ? 3 : 1.5,
            card => targets.Select(TargetControl).OfType<Control>().Select(to => new ArrowLayer.Arrow(card, to, BoardStyle.Targeting)),
            Group: group, Merge: (shown, _) => shown with { Times = shown.Times + 1, Text = $"{head} \u00d7{shown.Times + 1}{rest}" }));
    }

    private void QueueCombatFlush()
    {
        if (_combatFlushQueued) return;
        _combatFlushQueued = true;
        Callable.From(FlushCombat).CallDeferred(); // all declarations of a step arrive in the same frame
    }

    /// <summary>One announcement per attacking (or blocking) player, with arrows, so attacks are seen before damage.</summary>
    private void FlushCombat()
    {
        _combatFlushQueued = false;
        foreach (var group in _pendingAttacks.GroupBy(ev => ev.Card(((AttackerDeclared)ev.Event).Attacker)!.Controller))
        {
            var attacks = group.Select(ev => (Ev: ev, Attack: (AttackerDeclared)ev.Event)).ToList();
            var defenders = attacks.Select(a => a.Attack.Defender).Distinct().Select(d => d == Bottom ? Loc.T("you") : PlayerName(d));
            var text = Loc.T($"{PlayerName(group.Key)} attacks {string.Join(Loc.T(" and "), defenders)} with ") +
                       string.Join(", ", attacks.Select(a => a.Ev.Name(a.Attack.Attacker)));
            _announcer.Enqueue(new(text, null, 2, _ => attacks
                .Select(a => (From: FindCard(a.Attack.Attacker), To: (Control)AreaOf(a.Attack.Defender).LifeBox))
                .Where(x => x.From is not null)
                .Select(x => new ArrowLayer.Arrow(x.From!, x.To, BoardStyle.Attacking))));
        }
        foreach (var group in _pendingBlocks.GroupBy(ev => ev.Card(((BlockerDeclared)ev.Event).Blocker)!.Controller))
        {
            var blocks = group.Select(ev => (Ev: ev, Block: (BlockerDeclared)ev.Event)).ToList();
            var text = Loc.T($"{PlayerName(group.Key)} blocks: ") +
                       string.Join(", ", blocks.Select(b => $"{b.Ev.Name(b.Block.Blocker)} \u2192 {b.Ev.Name(b.Block.Attacker)}"));
            _announcer.Enqueue(new(text, null, 1.5, _ => blocks
                .Select(b => (From: FindCard(b.Block.Blocker), To: FindCard(b.Block.Attacker)))
                .Where(x => x.From is not null && x.To is not null)
                .Select(x => new ArrowLayer.Arrow(x.From!, x.To!, BoardStyle.Blocking))));
        }
        _pendingAttacks.Clear();
        _pendingBlocks.Clear();
    }

    /// <summary>
    /// A player has just left the game (rule 800.4a): what they owned or controlled leaves the battlefield right after,
    /// written in the log only (one announcement per card would hold up the table). Over once the game goes on.
    /// </summary>
    private bool _playerLeaving;

    private void PlayEffect(EventView ev)
    {
        if (ev.Event is PlayerLost) _playerLeaving = true;
        else if (ev.Event is TurnBegan or StepBegan or PriorityGiven or SpellCast or AbilityActivated or AbilityTriggered or SpellResolved) _playerLeaving = false;
        Announce(ev);
        var damaged = _damagedPlayer; // damage to a player is followed at once by the life it loses
        _damagedPlayer = ev.Event is DamageDealt { TargetPlayer: { } hit } ? hit : null;
        if (ev.Event is AbilityResolved resolved) NoteResolved(resolved);
        switch (ev.Event)
        {
            case DamageDealt { IsCombat: true } combat:
                QueueStrike(ev, combat); // shown blow by blow
                break;
            // A permanent dealing damage outside combat (a triggered or activated ability) strikes at what it hits too.
            case DamageDealt d when ViewOf(ev, d.Source) is { Zone: Arcanum.Engine.State.Zone.Battlefield } && FindCard(d.Source) is not null:
                QueueStrike(ev, d);
                break;
            case DamageDealt { TargetCard: { } card } d when FindCard(card) is { } node:
                if (FloatChange($"card{card.Value}|{d.Source.Value}", -d.Amount, node.GetGlobalTransform() * (node.Size / 2), BoardStyle.Attacking, 60))
                    Burst(node.GetGlobalTransform() * (node.Size / 2));
                break;
            case LifeChanged { NewLife: var now, OldLife: var before } l when now > before:
                FloatChange(RunSource() is { } gainRun ? $"gain{l.Player.Value}|{gainRun.Value}" : null, now - before, AreaOf(l.Player).LifeGlobalCenter + new Vector2(0, 62), new Color("6fd08c"), 30);
                break;
            // Life lost without damage ("each opponent loses 1 life"); the loss from damage was already shown with the damage.
            case LifeChanged { NewLife: var now, OldLife: var before } l when now < before:
                if (damaged == l.Player) break;
                var losing = AreaOf(l.Player);
                if (FloatChange(RunSource() is { } lossRun ? $"loss{l.Player.Value}|{lossRun.Value}" : null, now - before, losing.LifeGlobalCenter + new Vector2(0, 62), BoardStyle.Attacking, 30))
                    losing.FlashLife(BoardStyle.Attacking);
                break;
            case DamageDealt { TargetPlayer: { } player } d:
                var area = AreaOf(player);
                // Beside the counter and rising only a little, so it stays on screen for the top player too.
                if (FloatChange($"loss{player.Value}|{d.Source.Value}", -d.Amount, area.LifeGlobalCenter + new Vector2(0, 62), BoardStyle.Attacking, 30))
                {
                    Burst(area.LifeGlobalCenter);
                    area.FlashLife(BoardStyle.Attacking);
                }
                break;
        }
    }

    /// <summary>The player the last event dealt damage to: the life change that follows is shown with the damage.</summary>
    private PlayerId? _damagedPlayer;

    /// <summary>
    /// The card whose ability is resolving again and again: the run already under way, or, as its first one resolves, the
    /// same card's ability waiting next on the stack. Null otherwise (a change then floats on its own).
    /// </summary>
    private CardId? RunSource()
    {
        if (_repeating is { } run) return run.Source;
        var stack = _session.ViewFor(Bottom).Stack;
        return stack.Count > 0 && stack[^1].AbilityText is not null ? stack[^1].Card.Id : null;
    }

    /// <summary>The number floating over each life counter or card right now, to add the next change of the same kind to it.</summary>
    private readonly Dictionary<string, (Label Label, int Total, ulong At)> _floats = new();
    private readonly Dictionary<Label, Tween> _floatTweens = new();

    /// <summary>
    /// Shows a life or damage change as a floating number; a change of the same kind to the same place soon after (the same
    /// ability resolving again and again) adds to the number already floating instead of showing another. Returns whether
    /// a new number was shown (the burst and flash go with the first one only).
    /// </summary>
    /// <param name="key">What the change is about (the place and the card causing it); null: never added to another.</param>
    private bool FloatChange(string? key, int change, Vector2 globalCenter, Color color, float rise)
    {
        if (key is not null && _floats.TryGetValue(key, out var shown) && IsInstanceValid(shown.Label) && Time.GetTicksMsec() - shown.At < 1500 * BoardStyle.AnimationScale)
        {
            int total = shown.Total + change;
            var label = shown.Label;
            label.Text = total > 0 ? $"+{total}" : $"{total}";
            // Seen again from the start: the fading begins anew.
            if (_floatTweens.Remove(label, out var old)) old.Kill();
            label.Modulate = Colors.White;
            var fade = label.CreateTween();
            fade.TweenProperty(label, "modulate:a", 0.0f, 0.5 * BoardStyle.AnimationScale).SetDelay(0.9 * BoardStyle.AnimationScale);
            fade.TweenCallback(Callable.From(() => { _floatTweens.Remove(label); label.QueueFree(); }));
            _floatTweens[label] = fade;
            _floats[key] = (label, total, Time.GetTicksMsec());
            return false;
        }
        var made = SpawnFloatingText(change > 0 ? $"+{change}" : $"{change}", globalCenter, color, rise);
        if (key is not null) _floats[key] = (made, change, Time.GetTicksMsec());
        return true;
    }

    private Label SpawnFloatingText(string text, Vector2 globalCenter, Color color, float rise = 60)
    {
        var label = BoardStyle.MakeLabel(text, 34, color);
        label.AddThemeConstantOverride("outline_size", 8);
        label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        label.ZIndex = BoardStyle.Z.Floaters;
        AddChild(label);
        label.ResetSize();
        label.GlobalPosition = globalCenter - label.Size / 2;
        var tween = label.CreateTween().SetParallel();
        float k = BoardStyle.AnimationScale;
        tween.TweenProperty(label, "position:y", label.Position.Y - rise, 1.1 * k).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
        tween.TweenProperty(label, "modulate:a", 0.0f, 0.5 * k).SetDelay(0.6 * k);
        tween.Chain().TweenCallback(Callable.From(() => { _floatTweens.Remove(label); label.QueueFree(); }));
        _floatTweens[label] = tween;
        return label;
    }

    private void ToggleLog()
    {
        _logPanel.Visible = !_logPanel.Visible;
        if (_logPanel.Visible) _unreadLog = 0;
        UpdateLogBadge();
    }

    private void UpdateLogBadge()
    {
        _logBadge.Text = _unreadLog > 99 ? "99+" : _unreadLog.ToString();
        _logBadge.GetParent<Control>().Visible = _unreadLog > 0;
    }

    private void ShowGameOver(string text)
    {
        var lines = text.Split('\n', 2);
        _gameOverText.Text = lines[0];
        _gameOverReasons.Text = lines.Length > 1 ? lines[1] : "";
        bool shown = _gameOver.Visible;
        _gameOver.Visible = true;
        _actionPanel.Visible = false;
        bool inEvent = _match?.Event is not null || (_online is not null && App.Instance.Online.EventSession is not null);
        if (_newGameButton is not null) _newGameButton.Visible = !inEvent && _online is null;
        if (_backToEventButton is not null)
        {
            _backToEventButton.Visible = inEvent;
            if (_match?.Event is { } hook) _backToEventButton.Text = hook.ReturnText;
        }
        // It covers the table: the controller's arrows reach only its buttons, its main one first.
        if (shown) return;
        Control? first = _backToEventButton is { Visible: true } ? _backToEventButton : _newGameButton is { Visible: true } ? _newGameButton : null;
        Arcanum.UI.PadFocus.Cover(_gameOver, first);
    }
}
