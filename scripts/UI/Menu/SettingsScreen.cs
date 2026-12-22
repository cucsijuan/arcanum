// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Engine.Core;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// Settings: gameplay, appearance, audio and video on tabs. Options sit in a column on the left; the one under the
/// pointer lights up and its description shows on the right. Changes are saved immediately.
/// </summary>
public partial class SettingsScreen : Control
{
    private static (Step Step, string Name)[] StopSteps => new[]
    {
        (Step.Upkeep, Loc.T("Upkeep")), (Step.Draw, Loc.T("Draw")), (Step.PrecombatMain, Loc.T("Main 1")), (Step.BeginCombat, Loc.T("Beginning of combat")),
        (Step.DeclareAttackers, Loc.T("Declare attackers")), (Step.DeclareBlockers, Loc.T("Declare blockers")), (Step.CombatDamage, Loc.T("Combat damage")),
        (Step.EndCombat, Loc.T("End of combat")), (Step.PostcombatMain, Loc.T("Main 2")), (Step.End, Loc.T("End step")),
    };

    private static string StopsHelp => Loc.T("Where the game stops to let you act when you could play something. A stop gives you priority after that " +
        "step's action (at Declare blockers, once blocks are known). Combat damage happens as soon as its step begins, so tricks before damage go " +
        "at Declare blockers; when your creatures are in combat the game stops there automatically if you can play something. You can also " +
        "change stops during a game on the phase bar.");

    private readonly FileDialog _fileDialog = new();
    private int _customPlaymatSeat;
    private readonly PlaymatSwatch[] _playmatPreviews = new PlaymatSwatch[2];
    private CardNode _backPreview = null!;
    private readonly Label _description = BoardStyle.MakeLabel("", 22, UiArt.Gold);
    private readonly List<Control> _pages = new();
    private SettingsKit.Tabs _tabs = null!;

    private static SettingsData S => Settings.Current;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MenuKit.AddBackdrop(this);
        MenuKit.AddHeader(this, Loc.T("Settings"));

        var names = new[] { Loc.T("Gameplay"), Loc.T("Appearance"), Loc.T("Audio"), Loc.T("Video") };
        _tabs = new SettingsKit.Tabs(names) { AnchorLeft = 0.5f, AnchorRight = 0.5f, OffsetTop = 22, GrowHorizontal = GrowDirection.Both };
        AddChild(_tabs);

        // Options on the left, never wider than reads well; descriptions in a column of their own to the right, or on a
        // screen too narrow for both, in a strip of their own under the options. Neither ever covers the other.
        _body.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_body);
        _body.AddChild(_split);
        var pageArea = _pageArea;
        _split.AddChild(pageArea);
        foreach (var content in new[] { GameplayPage(), AppearancePage(), AudioPage(), VideoPage() })
        {
            var page = Page(content);
            page.Visible = false;
            pageArea.AddChild(page);
            _pages.Add(page);
        }

        _description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _description.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _split.AddChild(_description);
        PlaceDescription();
        Resized += PlaceDescription;
        SettingsKit.Row.Described += Describe;

        _tabs.Changed += index =>
        {
            for (int i = 0; i < _pages.Count; i++) _pages[i].Visible = i == index;
            _description.Text = "";
            // With a controller, the page's first option takes the focus.
            PadFocus.Prefer(FirstButton(_pages[index]));
        };
        _tabs.Select(0);
        // Screenshots of the account rows: ARCANUM_SETTINGS_AT=account scrolls the page to them.
        if (OS.GetEnvironment("ARCANUM_SETTINGS_AT") == "account")
            GetTree().CreateTimer(0.5).Timeout += () => (_pages[0] as ScrollContainer)?.EnsureControlVisible(_accountRows.GetParent<Control>().GetChild<Control>(_accountRows.GetIndex() + 1));

        _fileDialog.FileMode = FileDialog.FileModeEnum.OpenFile;
        _fileDialog.Access = FileDialog.AccessEnum.Filesystem;
        _fileDialog.Filters = new[] { "*.png, *.jpg, *.jpeg, *.webp ; Images" };
        _fileDialog.Size = new Vector2I(900, 600);
        _fileDialog.FileSelected += path =>
        {
            S.Playmats[_customPlaymatSeat] = "custom:" + path;
            Settings.Save();
            _playmatPreviews[_customPlaymatSeat].SetStyle(S.Playmats[_customPlaymatSeat]);
        };
        AddChild(_fileDialog);
    }

    // They cover the whole screen, the header and tabs included: clicks go through to what's under them.
    private readonly MarginContainer _body = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly BoxContainer _split = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Control _pageArea = new() { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };

    /// <summary>The widest the options get, and the narrowest a description column beside them may be.</summary>
    private const float OptionsWidth = 900, DescriptionWidth = 360;

    /// <summary>Lays out the options and their descriptions for the screen's width.</summary>
    private void PlaceDescription()
    {
        float side = Size.X >= OptionsWidth + DescriptionWidth + 2 * 140 + 60 ? 140 : Math.Clamp((Size.X - OptionsWidth) / 2, 16, 140);
        bool beside = Size.X >= OptionsWidth + DescriptionWidth + 2 * side + 60;
        _body.AddThemeConstantOverride("margin_left", (int)side);
        _body.AddThemeConstantOverride("margin_right", (int)side);
        _body.AddThemeConstantOverride("margin_top", 110);
        _body.AddThemeConstantOverride("margin_bottom", beside ? 30 : 12);
        _split.Vertical = !beside;
        _split.AddThemeConstantOverride("separation", beside ? 60 : 8);
        // Beside: the options keep their width and the description takes the rest, from the top. Under: the options take
        // the height left by the description strip, which keeps room for three lines so the list doesn't jump.
        _pageArea.CustomMinimumSize = new Vector2(beside ? OptionsWidth : 0, 0);
        _pageArea.SizeFlagsHorizontal = beside ? SizeFlags.Fill : SizeFlags.ExpandFill;
        _description.SizeFlagsVertical = beside ? SizeFlags.ShrinkBegin : SizeFlags.ShrinkEnd;
        int font = beside ? 22 : 17;
        _description.AddThemeFontSizeOverride("font_size", font);
        _description.CustomMinimumSize = new Vector2(0, beside ? 0 : 3 * (font + 6));
        _description.VerticalAlignment = VerticalAlignment.Top;
    }

    public override void _ExitTree() => SettingsKit.Row.Described -= Describe;

    private void Describe(string text) => _description.Text = text;

    private static BaseButton? FirstButton(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is CanvasItem { Visible: false }) continue;
            if (child is BaseButton { Disabled: false } button) return button;
            if (FirstButton(child) is { } inner) return inner;
        }
        return null;
    }

    /// <summary>Q and E (or Page Up/Down, or a controller's shoulder buttons) switch tabs.</summary>
    public override void _UnhandledInput(InputEvent @event)
    {
        int step = @event switch
        {
            InputEventKey { Pressed: true, Echo: false, Keycode: Key.Q or Key.Pageup } => -1,
            InputEventKey { Pressed: true, Echo: false, Keycode: Key.E or Key.Pagedown } => 1,
            InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.LeftShoulder } => -1,
            InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.RightShoulder } => 1,
            _ => 0,
        };
        if (step == 0) return;
        _tabs.Select(_tabs.Current + step);
        GetViewport().SetInputAsHandled();
    }

    private static Control Page(Control content)
    {
        // The page scrolls to the option the controller's focus moves to.
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        scroll.SetAnchorsPreset(LayoutPreset.FullRect);
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        margin.AddThemeConstantOverride("margin_right", 18);
        margin.AddThemeConstantOverride("margin_bottom", 24);
        margin.AddChild(content);
        scroll.AddChild(margin);
        return scroll;
    }

    private static VBoxContainer Column()
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 2);
        return box;
    }

    private static SettingsKit.Row Row(string name, Control control, string description) => new(name, control, description);

    private static Control Switch(string name, bool on, Action<bool> set, string description) =>
        Row(name, SettingsKit.OnOff(on, v => { set(v); Settings.Save(); }), description);

    private Control GameplayPage()
    {
        var box = Column();
        box.AddChild(SettingsKit.Section(Loc.T("Play")));
        var playerName = _playerName = MenuKit.TextField(Settings.PlayerName, Loc.T("Your name"));
        playerName.MaxLength = 32;
        playerName.TextChanged += text =>
        {
            S.PlayerNames[0] = text.Trim() is { Length: > 0 } chosen ? chosen : "Player 1";
            S.NameChosen = true;
            Settings.Save();
        };
        box.AddChild(Row(Loc.T("Your name"), playerName, Loc.T("What other players see in online games, and the name of the first seat on this device.")));
        if (Languages.Offered is { Count: > 1 } languages)
            box.AddChild(Row(Loc.T("Language"), SettingsKit.Choice(languages.Select(l => l.Name).ToList(),
                    Math.Max(0, languages.ToList().FindIndex(l => l.Code == S.Language)), selected =>
                    {
                        S.Language = languages[selected].Code;
                        Settings.Save();
                        Languages.Apply();
                        App.Instance.GoTo(App.SettingsScene); // drawn again in it
                    }),
                Loc.T("The language of the menus and messages. Cards stay in English.")));
        box.AddChild(Switch(Loc.T("Confirm mana payment"), S.ConfirmManaPayment, v => S.ConfirmManaPayment = v,
            Loc.T("Before a spell is cast, choose which lands to tap instead of letting the game pay for you.")));
        box.AddChild(Switch(Loc.T("Computer thinks ahead"), S.BotThinksAhead, v => S.BotThinksAhead = v,
            Loc.T("Computer opponents think ahead. They play better but take longer. Applies from the next game.")));
        box.AddChild(Switch(Loc.T("Record games (testing)"), S.RecordGames, v => S.RecordGames = v,
            Loc.T("Keep a recording of every game played on this device, or hosted from it, so a problem can be replayed and seen again (Online → Replay the last recording). Players who join another device's game record nothing: the host records it. Applies from the next game.")));
        box.AddChild(Switch(Loc.T("Show both hands in hotseat"), S.RevealHandsInHotseat, v => S.RevealHandsInHotseat = v,
            Loc.T("In hotseat games (several players on this device), every hand stays face up.")));
        box.AddChild(Row(Loc.T("Animation speed"), SettingsKit.Slider(0.5, 2.5, 0.25, S.AnimationSpeed, v => $"{v:0.##}×", v => { S.AnimationSpeed = v; Settings.Save(); }),
            Loc.T("How fast cards move, turn and fly across the table. Above 1× is faster.")));
        box.AddChild(Switch(Loc.T("Full control"), S.FullControl, v => S.FullControl = v,
            Loc.T("Stop at every priority, even with nothing to do.")));
        var openings = new[] { ("tear", Loc.T("Tear them open")), ("auto", Loc.T("Open automatically")), ("skip", Loc.T("No animation")) };
        box.AddChild(Row(Loc.T("Opening boosters"), SettingsKit.Choice(openings.Select(o => o.Item2).ToList(),
                Math.Max(0, Array.FindIndex(openings, o => o.Item1 == S.BoosterOpening)), selected => { S.BoosterOpening = openings[selected].Item1; Settings.Save(); }),
            Loc.T("How your booster opens at the start of each draft round: swipe across its tear line yourself (it opens by itself if you wait), let it tear open, or skip straight to the cards.")));
        var views = new[] { ("auto", Loc.T("Automatic")), ("compact", Loc.T("One table at a time")), ("full", Loc.T("Every table")) };
        box.AddChild(Row(Loc.T("Board view"), SettingsKit.Choice(views.Select(v => v.Item2).ToList(),
                Math.Max(0, Array.FindIndex(views, v => v.Item1 == S.BoardView)), selected => { S.BoardView = views[selected].Item1; Settings.Save(); }),
            Loc.T("Every table: all players' tables at once. One table at a time: the table of the player whose turn it is fills the screen, with your own cards along the bottom, and the list of players beside it opens anyone's table. Automatic picks one table at a time on small screens (handheld consoles, phones).")));

        box.AddChild(SettingsKit.Section(Loc.T("Default stops")));
        var captions = new HBoxContainer();
        foreach (var (caption, color) in new[] { (Loc.T("Your turn"), BoardStyle.Playable), (Loc.T("Opponents' turns"), BoardStyle.Blocking) })
        {
            var label = BoardStyle.MakeLabel(caption, 15, color);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            captions.AddChild(label);
        }
        box.AddChild(Row(Loc.T("Step"), captions, StopsHelp));
        foreach (var (step, name) in StopSteps)
        {
            var pair = new HBoxContainer();
            pair.AddThemeConstantOverride("separation", 0);
            foreach (bool own in new[] { true, false })
            {
                var holder = new CenterContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                holder.AddChild(StopToggle(step, own));
                pair.AddChild(holder);
            }
            box.AddChild(Row(name, pair, StopsHelp));
        }

        box.AddChild(SettingsKit.Section(Loc.T("Updates")));
        box.AddChild(Switch(Loc.T("Check for updates at start"), S.CheckForUpdates, v => S.CheckForUpdates = v,
            Loc.T("When the game starts, look for a newer version of the game or of the card content and offer to install it.")));
        if (Updater.ChecksGame)
            box.AddChild(Row(Loc.T("Version"), SettingsKit.Choice(new List<string> { Loc.T("Public"), Loc.T("Development") }, Channel.Current == Channel.Development ? 1 : 0, selected =>
                {
                    S.UpdateChannel = selected == 1 ? Channel.Development : Channel.Public;
                    MainMenu.CheckChannel();
                    Settings.Save();
                }),
                Loc.T("Development versions come out more often and may have errors. They play a copy of your career. Go back to the main menu to get the version you choose.")));

        box.AddChild(SettingsKit.Section(Loc.T("Card pictures")));
        box.AddChild(Switch(Loc.T("Download every card picture"), S.DownloadEveryPicture, v =>
            {
                S.DownloadEveryPicture = v;
                CardImageCache.DownloadEvery(v ? App.Instance.Cards : null);
            },
            Loc.T("Downloads every card picture in the background (about 5 GB). If off, pictures download when you first see a card.")));
        var everyState = BoardStyle.MakeLabel("", 16);
        everyState.CustomMinimumSize = new Vector2(SettingsKit.ControlWidth, 0);
        box.AddChild(Row(Loc.T("Downloaded"), everyState, Loc.T("How many card pictures are on this device, while every picture is downloading.")));
        var everyTimer = new Godot.Timer { WaitTime = 0.5, Autostart = true };
        void ShowEvery() => everyState.Text = !S.DownloadEveryPicture ? Loc.T("Only the pictures seen")
            : CardImageCache.EveryProgress is not { } p ? Loc.T("Looking at the pictures on this device…")
            : (p.Failed > 0 ? Loc.T($"{p.Have:N0} of {p.Total:N0}, {p.Failed:N0} not available") : Loc.T($"{p.Have:N0} of {p.Total:N0}"))
              + (p.Stopped is { } why ? ". " + Loc.T($"Stopped: {why}") : p.Have + p.Failed >= p.Total ? ". " + Loc.T("All done.") : "");
        everyTimer.Timeout += ShowEvery;
        everyState.AddChild(everyTimer);
        ShowEvery();

        box.AddChild(SettingsKit.Section(Loc.T("Online")));
        _accountRows = new VBoxContainer();
        _accountRows.AddThemeConstantOverride("separation", box.GetThemeConstant("separation"));
        box.AddChild(_accountRows);
        FillAccount();
        box.AddChild(Switch(Loc.T("Show activity on Discord"), S.DiscordActivity, v => S.DiscordActivity = v,
            Loc.T("While the Discord app is open on this computer, your Discord profile shows what you are doing: the screen you are on, " +
            "or the kind of game, its turn and how many players are at the table. Works without signing in.")));
        var limits = new[] { (0, Loc.T("No limit")), (30, "30 seconds"), (60, "1 minute"), (120, "2 minutes"), (300, "5 minutes") };
        box.AddChild(Row(Loc.T("Time per decision"), SettingsKit.Choice(limits.Select(l => l.Item2).ToList(), Math.Max(0, Array.FindIndex(limits, l => l.Item1 == S.DecisionSeconds)),
            i => { S.DecisionSeconds = limits[i].Item1; Settings.Save(); }),
            Loc.T("How long each player has to decide in games you host. When time runs out, the computer decides for them.")));
        return box;
    }

    private CancellationTokenSource? _signIn;
    private SignInProvider? _waitingFor;
    private VBoxContainer _accountRows = null!;
    private IReadOnlyList<SignInProvider>? _linked;
    private bool _readingLinked;
    private readonly Dictionary<SignInProvider, string> _accountNotes = new();
    private LineEdit _playerName = null!;
    private const float AccountButtonWidth = 104;

    /// <summary>
    /// The account rows: one per sign-in provider (signed in or not, linked to the player or not, and its button: sign in,
    /// link, unlink, or cancel while waiting for the browser or the code), then signing out of this device.
    /// </summary>
    private void FillAccount()
    {
        if (!IsInstanceValid(_accountRows)) return;
        foreach (var child in _accountRows.GetChildren()) child.QueueFree();
        var links = App.Instance.Online.Links;
        if (!Account.SignedIn) _linked = null;
        else if (links is not null && _linked is null && !_readingLinked) ReadLinked(links);
        foreach (var provider in Account.Providers)
            _accountRows.AddChild(Row(Loc.T($"{Account.NameOf(provider)} account"), ProviderAccount(provider, links), provider switch
            {
                SignInProvider.Google =>
                    Loc.T("Sign in with Google to play on the internet, or link it to your player so either account reaches it. " +
                    "The game only learns your Google account id and name, never your email."),
                _ =>
                    Loc.T("Sign in with Discord to play on the internet: your player (and your online career) follows your account to any device. " +
                    "The game only learns your Discord user id and name."),
            }));
        if (Account.SignedIn)
        {
            var signOut = BoardStyle.MakeButton(Loc.T("Sign out"), 15, compact: true);
            signOut.CustomMinimumSize = new Vector2(AccountButtonWidth, 0);
            signOut.Disabled = _signIn is not null;
            signOut.Pressed += () =>
            {
                Account.SignOut();
                _accountNotes.Clear();
                FillAccount();
            };
            var holder = new HBoxContainer { CustomMinimumSize = new Vector2(SettingsKit.ControlWidth, 0) };
            holder.AddThemeConstantOverride("separation", 12);
            var signedIn = BoardStyle.MakeLabel(Account.Current is { } current ? Loc.T($"Signed in with {Account.NameOf(current)}") : Loc.T("Signed in"), 16);
            signedIn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            signedIn.VerticalAlignment = VerticalAlignment.Center;
            holder.AddChild(signedIn);
            holder.AddChild(signOut);
            _accountRows.AddChild(Row(Loc.T("This device"), holder,
                Loc.T("Signs out of every account on this device. Your player and the accounts linked to it stay; sign in again any time.")));
        }
    }

    private async void ReadLinked(IAccountLinks links)
    {
        _readingLinked = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); // never while the rows are being made
        try { _linked = await links.LinkedAsync(Settings.PlayerName); }
        catch (Exception e)
        {
            _linked = Account.Providers.Where(Account.Has).ToList();
            _accountNotes[Account.Current ?? SignInProvider.Discord] = Loc.T($"Couldn't read the linked accounts: {AccountFlow.Failure(e)}");
        }
        _readingLinked = false;
        FillAccount();
    }

    private Control ProviderAccount(SignInProvider provider, IAccountLinks? links)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(SettingsKit.ControlWidth, 0) };
        row.AddThemeConstantOverride("separation", 12);
        var state = BoardStyle.MakeLabel("", 16);
        state.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        state.VerticalAlignment = VerticalAlignment.Center;
        state.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var button = BoardStyle.MakeButton("", 15, compact: true);
        button.CustomMinimumSize = new Vector2(AccountButtonWidth, 0);
        Func<CancellationTokenSource, Task<string>>? action = null;
        string text;
        if (_waitingFor == provider)
        {
            text = Account.HasBrowser ? Loc.T("Waiting for the browser…") : Loc.T("Waiting for the code…");
            button.Text = Loc.T("Cancel");
        }
        else if (!Account.SignedIn)
        {
            text = Loc.T("Not signed in");
            button.Text = Loc.T("Sign in");
            action = cancel => AccountFlow.SignInAsync(this, provider, cancel, () => { if (IsInstanceValid(_playerName)) _playerName.Text = Settings.PlayerName; });
        }
        else if (links is null)
        {
            // Where the online services' library doesn't run, the game signs in but can't link.
            text = Account.Has(provider) ? Loc.T("Signed in") : Loc.T("Link it from a computer");
            button.Visible = false;
        }
        else if (_linked is not { } linked)
        {
            text = Loc.T("Checking…");
            button.Visible = false;
        }
        else if (linked.Contains(provider))
        {
            bool only = linked.Count == 1;
            text = only ? Loc.T("Linked (your only sign-in)") : Loc.T("Linked");
            button.Text = Loc.T("Unlink");
            button.Disabled = only;
            action = cancel => AccountFlow.UnlinkAsync(this, provider, linked, cancel);
        }
        else
        {
            text = Loc.T("Not linked");
            button.Text = Loc.T("Link");
            action = cancel => AccountFlow.LinkAsync(this, provider, cancel);
        }
        state.Text = _accountNotes.TryGetValue(provider, out var note) && _waitingFor != provider ? note : text;
        if (_signIn is not null && _waitingFor != provider) button.Disabled = true;
        button.Pressed += async () =>
        {
            if (_signIn is { } waiting) { waiting.Cancel(); return; }
            if (action is null) return;
            using var cancel = new CancellationTokenSource(AccountFlow.Patience);
            _signIn = cancel;
            _waitingFor = provider;
            _accountNotes.Clear();
            FillAccount();
            string said;
            try { said = await action(cancel); }
            catch (OperationCanceledException) { said = ""; }
            catch (Exception e) { said = AccountFlow.Failure(e); }
            _signIn = null;
            _waitingFor = null;
            if (said.Length > 0) _accountNotes[provider] = said;
            _linked = null; // read again: linking or unlinking changed it
            FillAccount();
            if (Account.SignedIn) App.Instance.Online.SignIn(Settings.PlayerName);
        };
        row.AddChild(state);
        row.AddChild(button);
        return row;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete)
        {
            _signIn?.Cancel();
        }
    }

    private static Button StopToggle(Step step, bool own)
    {
        var list = own ? S.OwnTurnStops : S.OpponentTurnStops;
        var box = MenuKit.Check(list.Contains(step.ToString()), own ? BoardStyle.Playable : BoardStyle.Blocking);
        box.Toggled += on =>
        {
            var set = (own ? S.OwnTurnStops : S.OpponentTurnStops).ToHashSet();
            if (on) set.Add(step.ToString()); else set.Remove(step.ToString());
            if (own) S.OwnTurnStops = set.ToArray(); else S.OpponentTurnStops = set.ToArray();
            Settings.Save();
        };
        return box;
    }

    private Control AppearancePage()
    {
        var box = Column();
        box.AddChild(SettingsKit.Section(Loc.T("Playmats")));
        for (int i = 0; i < 2; i++)
        {
            int seat = i;
            var current = S.Playmats[seat];
            int index = Array.FindIndex(BoardStyle.Playmats, p => p.Id == current);
            var options = BoardStyle.Playmats.Select(p => p.Label).Append(Loc.T("Custom image…")).ToList();
            var preview = _playmatPreviews[seat] = new PlaymatSwatch { Seed = seat, CustomMinimumSize = new Vector2(0, 90) };
            var picker = SettingsKit.Choice(options, index >= 0 ? index : current.StartsWith("custom:") ? options.Count - 1 : 0, selected =>
            {
                if (selected == BoardStyle.Playmats.Length)
                {
                    _customPlaymatSeat = seat;
                    _fileDialog.PopupCentered();
                    return;
                }
                S.Playmats[seat] = BoardStyle.Playmats[selected].Id;
                Settings.Save();
                preview.SetStyle(S.Playmats[seat]);
            });
            box.AddChild(Row(seat == 0 ? Loc.T("Your playmat") : Loc.T("Opponents' playmat"), picker, seat == 0
                ? Loc.T("The table under your cards. Online, your opponents see it too, unless it is a custom image: those are used only on this device.")
                : Loc.T("The table under the computer's cards, and under an online opponent's when they use a custom image (which stays on their device).")));
            var previewMargin = new MarginContainer();
            previewMargin.AddThemeConstantOverride("margin_left", 34);
            previewMargin.AddThemeConstantOverride("margin_bottom", 8);
            previewMargin.AddChild(preview);
            box.AddChild(previewMargin);
            preview.SetStyle(S.Playmats[seat]);
        }

        box.AddChild(SettingsKit.Section(Loc.T("Card back")));
        var backs = BoardStyle.CardBacks;
        int backIndex = Math.Max(0, backs.ToList().FindIndex(b => b.Id == S.CardBack));
        var holder = new Control { CustomMinimumSize = new Vector2(150, 206) };
        box.AddChild(Row(Loc.T("Design"), SettingsKit.Choice(backs.Select(b => b.Label).ToList(), backIndex, selected =>
        {
            S.CardBack = backs[selected].Id;
            Settings.Save();
            RebuildBackPreview(holder);
        }), Loc.T("The back of every hidden card: libraries, opponents' hands and face-down cards. Designs from the card module are downloaded the first time they are shown.")));
        box.AddChild(holder);
        RebuildBackPreview(holder);

        box.AddChild(SettingsKit.Section(Loc.T("Foil")));
        box.AddChild(Row(Loc.T("Foil shine"), SettingsKit.Slider(0, 1, 0.05, S.FoilShine, v => $"{Math.Round(v * 100)}%", v => { S.FoilShine = v; Settings.Save(); }),
            Loc.T("How strongly foil cards shine under the pointer. Lower it if the shine makes rules text hard to read; 0 turns it off.")));
        return box;
    }

    private void RebuildBackPreview(Control holder)
    {
        _backPreview?.QueueFree();
        _backPreview = new CardNode { Size = new Vector2(140, 196), Position = new Vector2(34, 6), MouseFilter = MouseFilterEnum.Ignore };
        holder.AddChild(_backPreview);
        _backPreview.Setup(new CardView { Id = new CardId(-1), Owner = new PlayerId(0), Controller = new PlayerId(0), Zone = Zone.Library, IsHidden = true }, false);
    }

    private static Control AudioPage()
    {
        var box = Column();
        box.AddChild(SettingsKit.Section(Loc.T("Volume")));
        void Volume(string label, double value, Action<double> set, string description)
        {
            box.AddChild(Row(label, SettingsKit.Slider(0, 1, 0.05, value, v => $"{Math.Round(v * 100)}", v => { set(v); Settings.Save(); }),
                description + " " + Loc.T("Sound effects and music arrive in a later version; these levels are kept for then.")));
        }
        Volume(Loc.T("Master volume"), S.MasterVolume, v => S.MasterVolume = v, Loc.T("The level of everything the game plays."));
        Volume(Loc.T("Music"), S.MusicVolume, v => S.MusicVolume = v, Loc.T("The level of the music."));
        Volume(Loc.T("Effects"), S.EffectsVolume, v => S.EffectsVolume = v, Loc.T("The level of sound effects such as the chime that starts your turn."));
        return box;
    }

    private static Control WindowSizeChoice()
    {
        var usable = DisplayServer.ScreenGetUsableRect(DisplayServer.WindowGetCurrentScreen()).Size;
        var sizes = Settings.WindowSizes.Where(t => Settings.ParseSize(t) is { } v && v.X <= usable.X && v.Y <= usable.Y).ToList();
        if (sizes.Count == 0) sizes.Add(Settings.WindowSizes[0]);
        if (S.WindowSize.Length > 0 && !sizes.Contains(S.WindowSize)) sizes.Add(S.WindowSize);
        var current = S.WindowSize.Length > 0 ? S.WindowSize : $"{DisplayServer.WindowGetSize().X}x{DisplayServer.WindowGetSize().Y}";
        int index = sizes.IndexOf(current);
        if (index < 0) { sizes.Insert(0, current); index = 0; }
        return SettingsKit.Choice(sizes.Select(t => t.Replace("x", " × ")).ToList(), index, i => { S.WindowSize = sizes[i]; Settings.Save(); });
    }

    private static Control VideoPage()
    {
        var box = Column();
        box.AddChild(SettingsKit.Section(Loc.T("Display")));
        box.AddChild(Switch(Loc.T("Fullscreen"), S.Fullscreen, v => S.Fullscreen = v, Loc.T("Fill the whole screen, or play in a window.")));
        box.AddChild(Row(Loc.T("Window size"), WindowSizeChoice(), Loc.T("The window's size when not fullscreen (only sizes that fit this screen). Fullscreen always uses the screen's own resolution; the game scales to any size.")));
        box.AddChild(Switch(Loc.T("V-Sync"), S.VSync, v => S.VSync = v, Loc.T("Match the screen's refresh rate: no tearing, a little more input delay.")));
        // Applied when the slider is released, so it doesn't jump around under the pointer while it rescales.
        box.AddChild(Row(Loc.T("Interface scale"), SettingsKit.Slider(0.75, 1.5, 0.05, S.UiScale, v => $"{v:0.##}×", v => { S.UiScale = v; Settings.Save(); }, commitOnRelease: true),
            Loc.T("The size of everything on screen: text, buttons and cards.")));
        return box;
    }
}
