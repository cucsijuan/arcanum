// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Engine.Core;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// Title screen: play, online, decks, settings, extras. The options are large text; a selector (an arrow with a glow under
/// the text, trailing sparks) glides to the option under the pointer or chosen with the arrow keys. Online opens a
/// submenu in its place (host or join), which Back or Escape closes.
/// </summary>
public partial class MainMenu : Control
{
    private readonly Label _status = BoardStyle.MakeLabel("", 14, BoardStyle.TextDim);
    private readonly List<Button> _items = new();
    private readonly Control _selector = new() { MouseFilter = MouseFilterEnum.Ignore };
    private Control _list = null!;
    private readonly Label _heading = BoardStyle.MakeLabel("", 22, UiArt.Gold, bold: true);
    private bool _inSubmenu;
    private Control _holder = null!;
    private const float ItemHeight = 46, ItemGap = 2;
    private int _selected = -1;
    private Tween? _move;

    private static bool _opened;
    private static bool _checkedUpdates;

    private static readonly Color ItemColor = new(0.86f, 0.88f, 0.92f);
    private static readonly Color GlowColor = new(0.62f, 0.38f, 1f, 0.55f);

    public override void _Ready()
    {
        // The selector is the focus here: the arrows move it (see _UnhandledInput), with no ring over the options.
        PadFocus.OwnArrows(this);
        // ARCANUM_OPEN=online opens the online screen at start (testing exported builds, which can't be given a scene).
        if (OS.GetEnvironment("ARCANUM_OPEN") == "online" && !_opened)
        {
            _opened = true;
            Callable.From(() => App.Instance.GoTo(App.OnlineScene)).CallDeferred();
        }
        else if (OS.GetEnvironment("ARCANUM_OPEN") == "settings" && !_opened)
        {
            _opened = true;
            Callable.From(() => App.Instance.GoTo(App.SettingsScene)).CallDeferred();
        }
        else if (OS.GetEnvironment("ARCANUM_OPEN") == "extras" && !_opened)
        {
            _opened = true;
            Callable.From(() => App.Instance.GoTo(App.ExtrasScene)).CallDeferred();
        }
        else if (OS.GetEnvironment("ARCANUM_OPEN") == "career" && !_opened)
        {
            _opened = true;
            Callable.From(() => App.Instance.GoTo(App.CareerScene)).CallDeferred();
        }
        // ARCANUM_OPEN=game: straight into a game with the module's sample decks (test runs on devices without a
        // command line; ARCANUM_VS_BOT, ARCANUM_AUTOPLAY and the other quick-start settings apply).
        else if (OS.GetEnvironment("ARCANUM_OPEN") == "game" && !_opened)
        {
            _opened = true;
            Callable.From(() => App.Instance.GoTo(App.GameBoardScene)).CallDeferred();
        }
        else if (OS.GetEnvironment("ARCANUM_OPEN") == "example" && !_opened)
        {
            _opened = true;
            Callable.From(() => Extras.PlayExample(vigil: false)).CallDeferred();
        }
        else if (OS.GetEnvironment("ARCANUM_OPEN") == "decks" && !_opened)
        {
            _opened = true;
            Callable.From(() => App.Instance.GoTo(App.DeckBuilderScene)).CallDeferred();
        }
        // ARCANUM_OPEN=booster: the first set's booster opens over the menu (checking how a pack looks and tears).
        else if (OS.GetEnvironment("ARCANUM_OPEN") == "booster" && !_opened && BoosterOpening.Available)
        {
            void Open()
            {
                if (!IsInstanceValid(this) || _opened) return;
                if (App.Instance.Cards is null || App.Instance.Module is null) // the sets come with the module, a moment after the cards
                {
                    GetTree().CreateTimer(0.5).Timeout += Open;
                    return;
                }
                _opened = true;
                var set = App.Instance.Module?.LoadSets().FirstOrDefault(s => s.PackImage is not null);
                AddChild(new BoosterOpening(set?.PackImage, set?.PackImageSeals ?? (0.07, 0.06), set?.Name ?? "Booster", automatic: false) { WaitsForSwipe = true });
            }
            Callable.From(Open).CallDeferred();
        }
        SetAnchorsPreset(LayoutPreset.FullRect);
        var backdrop = MenuKit.AddArcaneBackdrop(this);
        var fan = AddFannedCardBacks();
        // The arcane circle stands behind the fan of cards, centered on it at any window size.
        void CenterCircle()
        {
            if (Size.X > 0 && Size.Y > 0) backdrop.SetShaderParameter("circle_center", (fan.Position + FanCenter) / Size);
        }
        Resized += CenterCircle;
        fan.Resized += CenterCircle;
        Callable.From(CenterCircle).CallDeferred();

        // The title, its subtitle and the options: laid out at a fixed size, then drawn as large as fits the screen's
        // height (see FitColumn), so the whole column shows on any screen and interface scale.
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 16);
        var header = new VBoxContainer();
        var title = Tight(BoardStyle.MakeTitle("ARCANUM", 84));
        title.AddThemeConstantOverride("outline_size", 2);
        header.AddChild(title);
        header.AddChild(Tight(BoardStyle.MakeLabel(App.PlayableGames.Count > 1 ? App.Game.Name : Loc.T("A tabletop card game engine"), 20, BoardStyle.TextDim)));
        header.AddThemeConstantOverride("separation", 6);
        column.AddChild(header);
        column.AddChild(new Control { CustomMinimumSize = new Vector2(0, 8) });

        // The selector is drawn first, so its glow lies under the text.
        var holder = new Control { CustomMinimumSize = new Vector2(420, 0) };
        BuildSelector();
        holder.AddChild(_selector);
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 4);
        holder.AddChild(list);
        _list = list;
        // The options keep the height of the longest list (the main menu's), so the title above them doesn't move when a
        // shorter submenu opens; a submenu's heading is drawn just above its options, outside the column's layout.
        _holder = holder;
        _heading.Visible = false;
        _heading.Position = new Vector2(0, -34);
        holder.AddChild(_heading);
        column.AddChild(holder);

        ShowItems(null, MainItems());
        AddChild(column);
        _column = column;
        Resized += QueueFit;
        column.MinimumSizeChanged += QueueFit;
        QueueFit();
        CheckForUpdates();
        Callable.From(Welcome).CallDeferred();
        // Start on the first option, and keep the selector on its option whenever the list is laid out again.
        list.SortChildren += () => Select(Math.Max(0, _selected), animate: false);

        _status.AnchorTop = 1; _status.AnchorBottom = 1;
        _status.OffsetLeft = 24; _status.OffsetTop = -40;
        _status.Text = App.Instance.ContentStatus;
        AddChild(_status);
        App.Instance.ContentProgress += OnProgress;

        var version = BoardStyle.MakeLabel($"v{ProjectSettings.GetSetting("application/config/version", "0.5")} · AGPL-3.0", 13, BoardStyle.TextDim);
        version.AnchorLeft = 1; version.AnchorRight = 1; version.AnchorTop = 1; version.AnchorBottom = 1;
        version.GrowHorizontal = GrowDirection.Begin;
        version.OffsetRight = -24; version.OffsetTop = -40;
        AddChild(version);
    }

    public override void _ExitTree() => App.Instance.ContentProgress -= OnProgress;

    private Control? _column;
    private bool _fitQueued;

    private void QueueFit()
    {
        if (_fitQueued) return;
        _fitQueued = true;
        Callable.From(FitColumn).CallDeferred();
    }

    /// <summary>
    /// Places the menu's column: at its own size where the screen is tall enough, else drawn smaller until it fits
    /// between the top and the status line at the bottom; centred in the height, its left edge a share of the width.
    /// </summary>
    private void FitColumn()
    {
        _fitQueued = false;
        if (_column is null || !IsInstanceValid(_column) || Size.X <= 0 || Size.Y <= 0) return;
        var need = _column.GetCombinedMinimumSize();
        float room = Size.Y - 2 * Math.Max(48f, Size.Y * 0.06f); // the status and version lines sit in the bottom margin
        float scale = Math.Clamp(room / Math.Max(1f, need.Y), 0.4f, 1f);
        _column.Size = need;
        _column.Scale = new Vector2(scale, scale);
        _column.Position = new Vector2(Size.X * 0.073f, (Size.Y - need.Y * scale) / 2);
    }

    /// <summary>
    /// A control's font with its line trimmed to the letters: the interface's fonts have lines about twice their size
    /// (room for accents and descenders far beyond these words), which spread the menu's title and options apart. The
    /// space trimmed is in proportion to the size, so the look is the same at any size and scale.
    /// </summary>
    private static T Tight<T>(T control) where T : Control
    {
        var font = control.GetThemeFont("font");
        int size = control.GetThemeFontSize("font_size");
        var tight = new FontVariation { BaseFont = font };
        tight.SetSpacing(TextServer.SpacingType.Top, -(int)Math.Max(0, font.GetAscent(size) - size * 0.95f));
        tight.SetSpacing(TextServer.SpacingType.Bottom, -(int)Math.Max(0, font.GetDescent(size) - size * 0.3f));
        control.AddThemeFontOverride("font", tight);
        return control;
    }

    private static bool _welcomed;

    /// <summary>
    /// Once per run, at the title screen: a player without a name is asked for one (kept, and changed in the settings);
    /// then an unfinished online game this device was playing (it dropped, or the game closed) is offered to be got back
    /// into; declined, it isn't offered again.
    /// </summary>
    private async void Welcome()
    {
        if (_welcomed || !IsInsideTree()) return;
        // Not under the questions about content modules asked at start (what they install may show the menu anew).
        await App.Instance.ModuleQuestionsAnswered;
        if (_welcomed || !IsInsideTree()) return;
        _welcomed = true;
        var settings = Settings.Current;
        if (!settings.NameChosen && settings.PlayerNames[0] is { Length: > 0 } saved && saved != "Player 1")
        {
            settings.NameChosen = true; // named before this was asked
            Settings.Save();
        }
        if (!settings.NameChosen)
        {
            var name = MenuKit.TextField("", Loc.T("Your name"));
            name.CustomMinimumSize = new Vector2(360, 44);
            name.MaxLength = 32;
            void Keep()
            {
                settings.PlayerNames[0] = name.Text.Trim() is { Length: > 0 } chosen ? chosen : "Player 1";
                settings.NameChosen = true;
                Settings.Save();
                OfferRejoin();
            }
            var dialog = MenuKit.Modal(this, Loc.T("Welcome to Arcanum"), Loc.T("What should other players call you? You can change it later in Settings."), name, (Loc.T("Continue"), Keep));
            name.TextSubmitted += _ =>
            {
                dialog.QueueFree();
                Keep();
            };
            name.CallDeferred(Control.MethodName.GrabFocus);
            return;
        }
        OfferRejoin();
    }

    private void OfferRejoin()
    {
        if (!OnlineService.OffersRejoin || App.Instance.Online.IsActive) return;
        MenuKit.Modal(this, Loc.T("Game in progress"), Loc.T($"You were playing a game at {OnlineService.RejoinPlace} that hasn't finished. Get back into it?"), null,
            (Loc.T("Not now"), OnlineService.DeclineRejoin),
            (Loc.T("Get back in"), () =>
            {
                OnlineScreen.RejoinOnOpen = true;
                App.Instance.GoTo(App.OnlineScene);
            }));
    }

    // ---------------------------------------------------------------- options and submenus

    private List<(string Text, string Hint, Action Action)> MainItems()
    {
        bool classic = App.PlaysClassic;
        var items = new List<(string, string, Action)>
        {
            (Loc.C("main menu", "Play"), classic ? Loc.T("Constructed, Commander, draft or sealed, against the computer or other people") : Loc.T("Against the computer or other people"),
                () => App.Instance.GoTo(App.PlaySetupScene)),
        };
        if (classic)
            items.Add((Loc.T("Career"), Loc.T("Start with one deck, win matches and build a collection"), () =>
            {
                App.Instance.Career.NeedsCloudCheck = true; // from the menu: the cloud's career is fetched first
                App.Instance.GoTo(App.CareerScene);
            }));
        items.Add((Loc.T("Join game"), Loc.T("Join someone's room with an invite code or an address, or from the open rooms (rooms are opened from Play)"),
            () => App.Instance.GoTo(App.OnlineScene)));
        items.Add((Loc.T("Decks"), Loc.T("Build, import and export decks"), () => App.Instance.GoTo(App.DeckBuilderScene)));
        if (App.PlayableGames is { Count: > 1 } games)
            items.Add((Loc.T("Change game"), Loc.T($"You are playing {App.Game.Name}"), () => ShowItems(Loc.T("Choose a game"), games
                .Select(g => (g.Name, g.Description, (Action)(() => _ = App.Instance.ChooseGameAsync(g)))).Append((Loc.T("Back"), "", () => ShowItems(null, MainItems()))).ToList())));
        items.Add((Loc.T("Settings"), Loc.T("Gameplay, appearance, audio and video"), () => App.Instance.GoTo(App.SettingsScene)));
        items.Add((Loc.T("Extras"), Loc.T("Sandbox, card data, mesh radio and about"), () => App.Instance.GoTo(App.ExtrasScene)));
        if (!OS.HasFeature("mobile")) items.Add((Loc.T("Quit"), Loc.T("Close the game"), App.Instance.QuitGame));
        return items;
    }

    /// <summary>Shows a list of options (a submenu under <paramref name="heading"/>, or the main menu), easing in from the left.</summary>
    private void ShowItems(string? heading, IReadOnlyList<(string Text, string Hint, Action Action)> items)
    {
        _inSubmenu = heading is not null;
        _heading.Text = heading ?? "";
        _heading.Visible = heading is not null;
        foreach (var old in _items)
        {
            _list.RemoveChild(old);
            old.QueueFree();
        }
        _items.Clear();
        _selected = -1;
        int longest = Math.Max(MainItems().Count, items.Count);
        _holder.CustomMinimumSize = new Vector2(420, longest * ItemHeight + (longest - 1) * ItemGap);
        foreach (var (text, hint, action) in items)
        {
            int index = _items.Count;
            var button = new Button { Text = text, TooltipText = hint, FocusMode = FocusModeEnum.None, Alignment = HorizontalAlignment.Left, CustomMinimumSize = new Vector2(420, ItemHeight) };
            button.AddThemeFontSizeOverride("font_size", 30);
            Tight(button);
            var empty = new StyleBoxEmpty { ContentMarginLeft = 0 };
            foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus" }) button.AddThemeStyleboxOverride(state, empty);
            button.AddThemeColorOverride("font_color", ItemColor);
            button.AddThemeColorOverride("font_hover_color", Colors.White);
            button.AddThemeColorOverride("font_pressed_color", UiArt.Gold);
            button.AddThemeColorOverride("font_hover_pressed_color", UiArt.Gold);
            button.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.6f));
            button.AddThemeConstantOverride("shadow_offset_y", 2);
            button.MouseEntered += () => Select(index);
            button.Pressed += action;
            _items.Add(button);
            _list.AddChild(button);
        }
        // The real height of an option (its font may need more than ItemHeight), so the column measures what it shows.
        float itemHeight = _items.Count > 0 ? Math.Max(ItemHeight, _items[0].GetCombinedMinimumSize().Y) : ItemHeight;
        _holder.CustomMinimumSize = new Vector2(420, longest * itemHeight + (longest - 1) * ItemGap);
        if (!IsInsideTree()) return;
        foreach (var part in new CanvasItem[] { _list, _selector, _heading }) part.Modulate = Colors.Transparent;
        var ease = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        foreach (var part in new CanvasItem[] { _list, _selector, _heading }) ease.TweenProperty(part, "modulate", Colors.White, 0.22);
        _list.Position = _list.Position with { X = -24 };
        ease.TweenProperty(_list, "position:x", 0f, 0.22);
    }

    // ---------------------------------------------------------------- updates

    private static bool _channelChanged;

    /// <summary>The player chose other releases (settings): the menu looks for them when it shows next.</summary>
    public static void CheckChannel()
    {
        _checkedUpdates = false;
        _channelChanged = true;
        Settings.Current.SkippedGameVersion = null;
    }

    /// <summary>
    /// Once per run: offers a newer game release (exported desktop builds), or else a newer release of the installed content
    /// module. Skipped versions aren't offered again.
    /// </summary>
    private async void CheckForUpdates()
    {
        if (_checkedUpdates || !Settings.Current.CheckForUpdates && !_channelChanged) return;
        _checkedUpdates = true;
        GD.Print($"Update check: running {Updater.GameVersion} on {OS.GetName()}, checks the game: {Updater.ChecksGame}");
        if (Updater.ChecksGame && await Updater.NewerGameAsync() is { } game && game.Tag != Settings.Current.SkippedGameVersion)
        {
            if (IsInstanceValid(this) && IsInsideTree()) ShowUpdate(game, isGame: true);
            else _checkedUpdates = false; // the player had left the menu: offered when it shows again
            return;
        }
        await App.Instance.ContentReady;
        // Only a module installed by the game is updated (not a copy used while developing).
        if (App.Instance.Module is not { } module
            || !Path.GetFullPath(module.Directory).StartsWith(Path.GetFullPath(ProjectSettings.GlobalizePath("user://")), StringComparison.OrdinalIgnoreCase))
            return;
        if (await Updater.NewerModuleAsync(module.Manifest) is { } content && content.Tag != Settings.Current.SkippedModuleVersion)
        {
            if (IsInstanceValid(this) && IsInsideTree()) ShowUpdate(content, isGame: false);
            else _checkedUpdates = false;
        }
    }

    private ScrollContainer? _notesScroll;

    /// <summary>Scrolls a box with the up and down keys or the controller's d-pad and stick, held to keep going.</summary>
    private sealed partial class ScrollKeys : Node
    {
        private readonly Func<ScrollContainer?> _scroll;

        public ScrollKeys() : this(() => null) { }

        public ScrollKeys(Func<ScrollContainer?> scroll) => _scroll = scroll;

        public override void _Process(double delta)
        {
            if (_scroll() is not { } scroll || !IsInstanceValid(scroll)) return;
            float way = Input.GetActionStrength("ui_down") - Input.GetActionStrength("ui_up");
            if (Math.Abs(way) > 0.2f) scroll.ScrollVertical += (int)Math.Round(way * 700 * delta);
        }

        public override void _Input(InputEvent e)
        {
            if (_scroll() is { } scroll && IsInstanceValid(scroll) && (e.IsAction("ui_up") || e.IsAction("ui_down"))) GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>The update dialog: what's new, then Update (or the download page when it can't update itself), Later, or Skip.</summary>
    private void ShowUpdate(ReleaseInfo release, bool isGame)
    {
        var overlay = new Control { ZIndex = 200 };
        overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        var shade = new ColorRect { Color = new Color(0, 0, 0, 0.6f) };
        shade.SetAnchorsPreset(LayoutPreset.FullRect);
        overlay.AddChild(shade);
        var panel = new PanelContainer();
        panel.SetAnchorsPreset(LayoutPreset.Center);
        panel.GrowHorizontal = GrowDirection.Both;
        panel.GrowVertical = GrowDirection.Both;
        panel.AddThemeStyleboxOverride("panel", BoardStyle.DialogBox(PanelKind.Modal, BoardStyle.Panel, 12, BoardStyle.PanelBorder, 1, artPadding: 24));
        overlay.AddChild(panel);
        // Up and down scroll the notes (the answers, in a row, take left and right): a controller has no wheel.
        overlay.AddChild(new ScrollKeys(() => _notesScroll));

        // On a small screen (a handheld console) the text and the answers are larger; the notes take the height left.
        float k = Settings.SmallScreen || OS.GetEnvironment("ARCANUM_SMALL_SCREEN") == "1" ? 1.35f : 1f;
        int Px(float size) => (int)Math.Round(size * k);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Px(10));
        panel.AddChild(box);
        string what = isGame ? $"Arcanum {release.Tag}" : Loc.T($"Content module {release.Tag}");
        var title = BoardStyle.MakeTitle(Loc.T($"{what} is available"), Px(24));
        title.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(title);
        box.AddChild(BoardStyle.MakeLabel(isGame ? Loc.T($"You have {Updater.GameVersion}.") : Loc.T($"You have {App.Instance.Module?.Manifest.Version}."), Px(15), BoardStyle.TextDim));
        if (isGame && Channel.IsDevelopmentBuild && !release.Version.IsDevelopment)
            box.AddChild(BoardStyle.MakeLabel(Loc.T("This is the public version. It plays your own career, not this version's copy."), Px(15), UiArt.Gold));
        else if (isGame && !Channel.IsDevelopmentBuild && release.Version.IsDevelopment)
            box.AddChild(BoardStyle.MakeLabel(Loc.T("This is a development version. It plays a copy of your career."), Px(15), UiArt.Gold));
        // The career's latest actions are best checked by the career service with the version they were played with.
        var career = App.Instance.Career;
        bool needsCheck = isGame && career.HasCareer && !career.IsChecked && career.CheckStatus.Length > 0;
        if (needsCheck)
            box.AddChild(BoardStyle.MakeLabel(Loc.T("Your career will be synced before updating."), Px(15), UiArt.Gold));
        float width = Math.Min(Px(580), Size.X * 0.85f);
        var notes = new RichTextLabel { Text = PlainNotes(release.Notes), FitContent = true, ScrollActive = false, CustomMinimumSize = new Vector2(width - 20, 0) };
        notes.AddThemeFontSizeOverride("normal_font_size", Px(14));
        notes.AddThemeColorOverride("default_color", BoardStyle.Text);
        // The rest of the dialog takes about 300 (title, versions, status, answers, margins): the notes get what's left.
        float notesHeight = Math.Clamp(Size.Y * 0.92f - Px(300), 100, Px(320));
        var notesScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(width, notesHeight) };
        notesScroll.AddChild(notes);
        _notesScroll = notesScroll;
        box.AddChild(notesScroll);
        var status = BoardStyle.MakeLabel("", Px(15), UiArt.Gold);
        status.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(status);

        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        buttons.AddThemeConstantOverride("separation", 8);
        box.AddChild(buttons);
        void Close() => overlay.QueueFree();
        // The answers change after the download: the old ones (and their separators) go at once.
        void ClearAnswers()
        {
            foreach (var child in buttons.GetChildren())
            {
                buttons.RemoveChild(child);
                child.QueueFree();
            }
        }
        Button Answer(string text, bool primary, Action action)
        {
            if (buttons.GetChildCount() > 0) buttons.AddChild(BoardStyle.MakeModalSeparator());
            var button = BoardStyle.MakeModalButton(text, primary, Px(18));
            button.Pressed += action;
            buttons.AddChild(button);
            return button;
        }
        // The answers (shown first, or after the download) take the controller's buttons, the last one (the main one,
        // or Later) first.
        void FocusAnswers() => Callable.From(() =>
        {
            if (IsInstanceValid(buttons) && buttons.GetChildren().OfType<Button>().LastOrDefault() is { } last) PadFocus.OfferModal(buttons, last);
        }).CallDeferred();
        Answer(Loc.T("Skip this version"), false, () =>
        {
            if (isGame) Settings.Current.SkippedGameVersion = release.Tag;
            else Settings.Current.SkippedModuleVersion = release.Tag;
            Settings.Save();
            Close();
        });
        Answer(Loc.T("Later"), false, Close);
        bool canInstall = release.ZipUrl is not null && (!isGame || Updater.CanUpdateGame && Updater.InstallFolderWritable());
        if (!canInstall && OS.GetName() == "Switch")
            // No browser to open the page with: where to find it, to download it on a computer.
            status.Text = Loc.T($"Download it from {release.PageUrl} and copy it to the SD card.");
        else if (!canInstall)
        {
            status.Text = isGame ? Loc.T("This copy of the game can't update itself here: download it from the release page.") : "";
            Answer(Loc.T("Open download page"), true, () => { OS.ShellOpen(release.PageUrl); Close(); });
        }
        else
        {
            Answer(Loc.T("Update"), true, async () =>
            {
                foreach (var b in buttons.GetChildren().OfType<Button>()) b.Disabled = true;
                try
                {
                    if (needsCheck)
                    {
                        status.Text = Loc.T("Checking your career with the career service first…");
                        await career.SyncAsync();
                    }
                    bool downloaded = false; // progress shown late must not cover what follows
                    var zip = await Updater.DownloadAsync(release, p => Callable.From(() => { if (!downloaded && IsInstanceValid(status)) status.Text = Loc.T($"Downloading… {p:P0}"); }).CallDeferred());
                    downloaded = true;
                    if (isGame)
                    {
                        status.Text = Loc.T("Installing… the game restarts by itself.");
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                        Updater.InstallGameAndRestart(zip);
                        GetTree().Quit();
                        return;
                    }
                    var manifest = Updater.InstallModule(zip);
                    status.Text = Loc.T($"{manifest.Name} {manifest.Version} is installed.");
                    ClearAnswers();
                    Answer(Loc.T("Later"), false, Close);
                    Answer(Loc.T("Restart now"), true, () => { OS.SetRestartOnExit(true); GetTree().Quit(); });
                    FocusAnswers();
                }
                catch (Exception e)
                {
                    GD.PushWarning($"Update failed: {e}");
                    status.Text = Loc.T($"The update failed: {Loc.Said(e.Message)}");
                    ClearAnswers();
                    Answer(Loc.T("Close"), false, Close);
                    if (OS.GetName() != "Switch") Answer(Loc.T("Open download page"), true, () => { OS.ShellOpen(release.PageUrl); Close(); });
                    FocusAnswers();
                }
            });
        }
        AddChild(overlay);
        PadFocus.Cover(overlay);
        FocusAnswers();
    }

    /// <summary>Release notes without Markdown marks (headings, bold, code), up to their install steps (the update does those).</summary>
    private static string PlainNotes(string markdown) =>
        string.Join("\n", markdown.Replace("\r", "").Split('\n').TakeWhile(line => !line.StartsWith("## Install", StringComparison.OrdinalIgnoreCase)).Select(line => line.TrimStart('#', ' ') is var t && line.StartsWith('#') ? t.ToUpperInvariant() : line))
            .Replace("**", "").Replace("`", "");

    private void OnProgress(string message) => _status.Text = message;

    /// <summary>Up/down move the selector, Enter or Space opens the option.</summary>
    public override void _UnhandledInput(InputEvent @event)
    {
        // A dialog over the menu (its answer has the focus) takes the buttons; the options wait.
        if (_items.Count == 0 || !IsInsideTree() || GetViewport() is not { } viewport || viewport.GuiGetFocusOwner() is not null) return;
        if (_inSubmenu && @event.IsActionPressed("ui_cancel")) ShowItems(null, MainItems());
        else if (@event.IsActionPressed("ui_down")) Select((_selected + 1) % _items.Count);
        else if (@event.IsActionPressed("ui_up")) Select((_selected - 1 + _items.Count) % _items.Count);
        else if (@event.IsActionPressed("ui_accept") && _selected >= 0) _items[_selected].EmitSignal(BaseButton.SignalName.Pressed);
        else return;
        // The viewport taken before: an option may have left the menu (a new screen frees it).
        viewport.SetInputAsHandled();
    }

    private void Select(int index, bool animate = true)
    {
        if (index == _selected && animate) return;
        if (_selected >= 0) _items[_selected].AddThemeColorOverride("font_color", ItemColor);
        _selected = index;
        var item = _items[index];
        item.AddThemeColorOverride("font_color", Colors.White);
        var target = new Vector2(0, _list.Position.Y + item.Position.Y + item.Size.Y / 2);
        _move?.Kill();
        if (!animate)
        {
            _selector.Position = target;
            return;
        }
        _move = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        _move.TweenProperty(_selector, "position", target, 0.22);
    }

    /// <summary>The selector, centered on its origin's line: glow under the text, arrow before it, sparks around it.</summary>
    private void BuildSelector()
    {
        var glowTexture = UiArt.Texture("selector_glow");
        var glow = new TextureRect
        {
            Texture = glowTexture ?? FallbackGlow(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            SelfModulate = GlowColor,
            // The stars are drawn only inside the glow's shape.
            ClipChildren = ClipChildrenMode.AndDraw,
            MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2(-30, -34),
            Size = new Vector2(380, 68),
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
        };
        _selector.AddChild(glow);
        // A slow breath, so the selector feels alive.
        var breath = glow.CreateTween().SetLoops();
        breath.TweenProperty(glow, "self_modulate:a", 0.35f, 1.4).SetTrans(Tween.TransitionType.Sine);
        breath.TweenProperty(glow, "self_modulate:a", GlowColor.A, 1.4).SetTrans(Tween.TransitionType.Sine);

        foreach (var stars in SparkleStars())
        {
            // Emitted at the arrow, in the glow's coordinates.
            stars.Position -= glow.Position;
            glow.AddChild(stars);
        }

        if (UiArt.Texture("selector") is { } arrowTexture)
        {
            var size = arrowTexture.GetSize();
            _selector.AddChild(new TextureRect { Texture = arrowTexture, MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(-size.X - 4, -size.Y / 2), Size = size });
        }
        else
        {
            var arrow = BoardStyle.MakeLabel("◆", 22, UiArt.Gold);
            arrow.Position = new Vector2(-34, -16);
            _selector.AddChild(arrow);
        }
    }

    /// <summary>
    /// Stars drifting out of the selector to the right, like sparks leaving it: the four-pointed star of the card backs
    /// in several sizes, eight-pointed ones and small glints, in the nebula's violets with a little gold, faint enough
    /// to stay behind the text. In world space, so they trail behind when the selector moves.
    /// </summary>
    private static IEnumerable<CpuParticles2D> SparkleStars()
    {
        var colors = new Gradient();
        colors.SetColor(0, new Color(0.62f, 0.42f, 1f));
        colors.SetColor(1, new Color(1f, 0.86f, 0.62f));
        colors.AddPoint(0.75f, new Color(0.86f, 0.74f, 1f));
        CpuParticles2D Stream(Texture2D texture, int amount, float minScale, float maxScale, float minSpeed, float maxSpeed, double lifetime) => new()
        {
            Amount = amount,
            Lifetime = lifetime,
            LifetimeRandomness = 0.4,
            LocalCoords = false,
            Texture = texture,
            EmissionShape = CpuParticles2D.EmissionShapeEnum.Rectangle,
            // The glow's whole height, so the stars fill it.
            EmissionRectExtents = new Vector2(10, 28),
            Position = new Vector2(-8, 0),
            Direction = Vector2.Right,
            Spread = 4,
            Gravity = Vector2.Zero,
            InitialVelocityMin = minSpeed,
            InitialVelocityMax = maxSpeed,
            AngleMin = -15,
            AngleMax = 15,
            AngularVelocityMin = -30,
            AngularVelocityMax = 30,
            ScaleAmountMin = minScale,
            ScaleAmountMax = maxScale,
            ScaleAmountCurve = Twinkle(),
            ColorInitialRamp = colors,
            ColorRamp = Fade(),
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
        };
        yield return Stream(StarTexture(48, eightPoints: false), 14, 0.35f, 0.7f, 45, 85, 3.6);
        yield return Stream(StarTexture(48, eightPoints: true), 10, 0.25f, 0.5f, 55, 95, 3.2);
        yield return Stream(StarTexture(24, eightPoints: false), 30, 0.25f, 0.6f, 70, 120, 2.6);
    }

    /// <summary>
    /// A white star on a soft glow: four long points (the star of the card backs), or with four short points between
    /// them.
    /// </summary>
    private static Texture2D StarTexture(int size, bool eightPoints)
    {
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        float half = size / 2f;
        // An astroid (|x|^½ + |y|^½ <= r^½): four concave sides meeting in sharp points on the axes.
        static float Points(float x, float y, float reach) =>
            Mathf.Clamp((1 - (Mathf.Sqrt(Mathf.Abs(x)) + Mathf.Sqrt(Mathf.Abs(y))) / Mathf.Sqrt(reach)) * 5, 0, 1);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f - half) / half, dy = (y + 0.5f - half) / half;
                float star = Points(dx, dy, 1f);
                if (eightPoints)
                {
                    const float c = 0.7071f;
                    star = Mathf.Max(star, Points((dx - dy) * c, (dx + dy) * c, 0.55f));
                }
                float glow = Mathf.Max(0, 1 - Mathf.Sqrt(dx * dx + dy * dy) * 2.4f) * 0.55f;
                image.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp(star + glow, 0, 1)));
            }
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>Stars appear, swell a little and shrink away.</summary>
    private static Curve Twinkle()
    {
        var curve = new Curve();
        curve.AddPoint(new Vector2(0, 0.2f));
        curve.AddPoint(new Vector2(0.2f, 1));
        curve.AddPoint(new Vector2(1, 0.1f));
        return curve;
    }

    /// <summary>Fades in quickly, out slowly (the glow they are clipped to fades them too).</summary>
    private static Gradient Fade()
    {
        var gradient = new Gradient();
        gradient.SetColor(0, new Color(1, 1, 1, 0));
        gradient.SetColor(1, new Color(1, 1, 1, 0));
        gradient.AddPoint(0.15f, new Color(1, 1, 1, 0.9f));
        return gradient;
    }

    /// <summary>A glow fading to the right when the kit's glow is missing.</summary>
    private static Texture2D FallbackGlow()
    {
        var gradient = new Gradient();
        gradient.SetColor(0, Colors.White);
        gradient.SetColor(1, new Color(1, 1, 1, 0));
        return new GradientTexture2D { Gradient = gradient, Width = 256, Height = 32 };
    }

    /// <summary>The middle of the fan of cards, from its anchor point (the cards are 230×320, fanned out by ±2 steps).</summary>
    private static readonly Vector2 FanCenter = new(115, 30);

    /// <summary>Decorative fan of card backs on the right side; returns its anchor point's holder.</summary>
    private Control AddFannedCardBacks()
    {
        var holder = new Control { AnchorLeft = 0.62f, AnchorTop = 0.5f, AnchorRight = 0.62f, AnchorBottom = 0.5f, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(holder);
        for (int i = 0; i < 5; i++)
        {
            var card = new CardNode { Size = new Vector2(230, 320), MouseFilter = MouseFilterEnum.Ignore };
            holder.AddChild(card);
            card.Setup(new CardView { Id = new CardId(-100 - i), Owner = new PlayerId(0), Controller = new PlayerId(0), Zone = Zone.Library, IsHidden = true }, false);
            float t = i - 2;
            card.Position = new Vector2(t * 90, -160 + Math.Abs(t) * 18);
            card.RotationDegrees = t * 8;
            card.Modulate = new Color(1, 1, 1, 0.9f);
        }
        return holder;
    }
}
