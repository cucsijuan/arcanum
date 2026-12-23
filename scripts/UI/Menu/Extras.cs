// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>Sandbox, card data maintenance, the mesh radio and about/license information.</summary>
public partial class Extras : Control
{
    /// <summary>A match of the example game, whatever game is chosen in the menu.</summary>
    public static void PlayExample(bool vigil)
    {
        var game = Arcanum.Games.Example.LanternGame.Instance;
        var content = game.Load(null);
        var decks = content.ReadyDecks.Select(d => Arcanum.Data.Decks.DeckList.Parse(d.Text)).ToList();
        if (vigil) decks.Reverse();
        Arcanum.UI.Board.TableBoard.Next = (game, content, content.Setup(new Arcanum.Data.Play.MatchOrder(content.Formats[0], (ulong)Random.Shared.NextInt64(),
            new[] { new Arcanum.Games.MatchSeat(Settings.PlayerName, Arcanum.Games.SeatKind.Person), new Arcanum.Games.MatchSeat(Loc.T("Computer"), Arcanum.Games.SeatKind.Computer) }, decks)));
        App.Instance.GoTo(Arcanum.UI.Board.TableBoard.Scene);
    }

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MenuKit.AddBackdrop(this);
        MenuKit.AddHeader(this, Loc.T("Extras"));

        // The cards scroll, to the button the controller's focus moves to.
        var scroll = new ScrollContainer { AnchorRight = 1, AnchorBottom = 1, OffsetLeft = 140, OffsetTop = 110, OffsetRight = -140, OffsetBottom = -40,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        AddChild(scroll);
        var root = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        root.AddThemeConstantOverride("separation", 20);
        scroll.AddChild(root);

        var data = new VBoxContainer();
        data.AddThemeConstantOverride("separation", 10);
        data.AddChild(MenuKit.SectionTitle(Loc.T("Card data")));
        var module = App.Instance.Module;
        data.AddChild(MenuKit.Hint(module is null
            ? Loc.T("No content module installed. Arcanum ships no card content; install a content module to play with real cards.")
            : Loc.T($"Content module: {module.Manifest.Name} {module.Manifest.Version} ({module.Manifest.License}). {App.Instance.ContentStatus}.")));
        var refresh = BoardStyle.MakeButton(Loc.T("Download card data again"), 16);
        refresh.CustomMinimumSize = new Vector2(300, 44);
        refresh.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        refresh.Disabled = module is null;
        refresh.Pressed += () =>
        {
            var dir = ProjectSettings.GlobalizePath($"user://card_data/{module!.Manifest.Id}");
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            MenuKit.Toast(this, Loc.T("Card data will be downloaded again on the next start."));
        };
        var install = BoardStyle.MakeButton(Loc.T("Install module from zip…"), 16);
        install.CustomMinimumSize = new Vector2(300, 44);
        install.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        install.TooltipText = Loc.T("Choose a content module's zip file (from the module's releases) to install or update it.");
        install.Pressed += ChooseModuleZip;
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 12);
        buttons.AddChild(install);
        buttons.AddChild(refresh);
        data.AddChild(buttons);
        root.AddChild(MenuKit.Card(data));

        var sandbox = new VBoxContainer();
        sandbox.AddThemeConstantOverride("separation", 10);
        sandbox.AddChild(MenuKit.SectionTitle(Loc.T("Sandbox")));
        sandbox.AddChild(MenuKit.Hint(Loc.T("A prepared board with attachments, static abilities, targeted spells and activated abilities, for trying rules quickly.")));
        var start = BoardStyle.MakeButton(Loc.T("Open sandbox"), 16);
        start.CustomMinimumSize = new Vector2(300, 44);
        start.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        start.Disabled = App.Instance.Cards is null;
        start.Pressed += () => App.Instance.GoTo(App.PlaySetupScene);
        sandbox.AddChild(MenuKit.Hint(Loc.T("Choose decks on the Play screen and enable \"Start from the sandbox board\".")));
        sandbox.AddChild(start);
        if (App.PlaysClassic) root.AddChild(MenuKit.Card(sandbox));
        else sandbox.QueueFree();

        var example = new VBoxContainer();
        example.AddThemeConstantOverride("separation", 10);
        example.AddChild(MenuKit.SectionTitle(Loc.T("Example game")));
        example.AddChild(MenuKit.Hint(Loc.T("Lantern Duel is a small card game made to show how a game is written for Arcanum. Each player starts with 25 light; the one whose light goes out loses.")));
        example.AddChild(MenuKit.Hint(Loc.T("In your turn, play cards and discard others to pay for them (their fuel). Keepers stay in play and strike once each turn. When you are struck, discard cards to stop as much as their guard.")));
        var decks = new HBoxContainer();
        decks.AddThemeConstantOverride("separation", 12);
        foreach (var (text, vigil) in new[] { (Loc.T("Play the Blaze deck"), false), (Loc.T("Play the Vigil deck"), true) })
        {
            var play = BoardStyle.MakeButton(text, 16);
            play.CustomMinimumSize = new Vector2(300, 44);
            play.Pressed += () =>
            {
                PlayExample(vigil);
            };
            decks.AddChild(play);
        }
        example.AddChild(decks);
        if (App.Game is not Arcanum.Games.Example.LanternGame)
        {
            example.AddChild(MenuKit.Hint(Loc.T("Chosen as the game, it has the whole menu: its own decks and deck builder, and rooms online. Change game in the main menu goes back.")));
            var choose = BoardStyle.MakeButton(Loc.T("Choose this game"), 16);
            choose.CustomMinimumSize = new Vector2(300, 44);
            choose.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            choose.Pressed += () => _ = App.Instance.ChooseGameAsync(Arcanum.Games.Example.LanternGame.Instance);
            example.AddChild(choose);
        }
        root.AddChild(MenuKit.Card(example));

        root.AddChild(MeshRadioCard());

        var about = new VBoxContainer();
        about.AddThemeConstantOverride("separation", 10);
        about.AddChild(MenuKit.SectionTitle(Loc.T("About")));
        about.AddChild(MenuKit.Hint(
            Loc.T("Arcanum is free software under the GNU Affero General Public License v3.0 or later. You can get, study, " +
            "modify and share its source code; if you run a modified version as a network service, you must offer its " +
            "source to its users too.")));
        about.AddChild(MenuKit.Hint(
            Loc.T("Arcanum is unofficial, non-commercial fan software, not affiliated with or endorsed by any game publisher. " +
            "Card names, rules text and images belong to their respective owners and are downloaded at runtime.")));
        var source = BoardStyle.MakeButton(Loc.T("Source code"), 16);
        source.CustomMinimumSize = new Vector2(300, 44);
        source.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        source.Pressed += () => OS.ShellOpen(App.SourceUrl);
        about.AddChild(source);
        root.AddChild(MenuKit.Card(about));
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) _meshWork?.Cancel();
    }

    private void ChooseModuleZip()
    {
        var dialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            Filters = new[] { "*.zip ; Content module" },
            Title = Loc.T("Install a content module"),
            UseNativeDialog = true,
            CurrentDir = OS.GetSystemDir(OS.SystemDir.Downloads),
        };
        dialog.FileSelected += path =>
        {
            dialog.QueueFree();
            InstallModule(path);
        };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(900, 600));
    }

    private void InstallModule(string zipPath)
    {
        // One that brings a program is installed only after saying so.
        if (Arcanum.Data.Modules.ModuleInstaller.PeekManifest(zipPath) is { Code: not null } asked)
            MenuKit.Modal(this, Loc.T("Install a content module"), $"{asked.Name} {asked.Version}" + GameCode.Notice(asked), null,
                (Loc.T("Don't install"), () => { }), (Loc.T("Install"), () => InstallModule(zipPath, acceptCode: true)));
        else InstallModule(zipPath, acceptCode: false);
    }

    private void InstallModule(string zipPath, bool acceptCode)
    {
        Arcanum.Data.Modules.ModuleManifest manifest;
        try
        {
            manifest = Arcanum.Data.Modules.ModuleInstaller.InstallFromZip(zipPath, Channel.ModulesFolder, acceptCode: acceptCode);
        }
        catch (Exception e)
        {
            GD.PushWarning($"Module install failed: {e}");
            MenuKit.Modal(this, Loc.T("Install failed"), Loc.T($"The module couldn't be installed:\n{Loc.Said(e.Message)}"), null, ("OK", () => { }));
            return;
        }
        // Card data is read when the app starts: restart to use the new module.
        MenuKit.Modal(this, Loc.T("Module installed"),
            Loc.T($"{manifest.Name} {manifest.Version} is installed. Restart Arcanum to use it?") +
            (manifest.Game != Arcanum.Data.Modules.ModuleManifest.DefaultGame || Arcanum.Data.Modules.ModuleInstaller.BringsCardData(zipPath) ? ""
                : "\n\n" + Loc.T("The first start downloads its card data, which takes a few minutes.")),
            null, (Loc.T("Later"), () => { }), (Loc.T("Restart now"), () =>
            {
                OS.SetRestartOnExit(true);
                GetTree().Quit();
            }));
    }
}
