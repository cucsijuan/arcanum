// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Play;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// The window to choose a side's playmat (settings): every built-in one and the player's own pictures as they look on the
/// table. Choosing one uses it at once and closes the window. "Add custom playmat" looks for a picture on this device and
/// adds it to the list, for both sides; one of the player's own can be taken off the list (X on a controller), which
/// leaves its file alone. Consoles have no files to choose from: only the built-in ones there.
/// </summary>
public partial class PlaymatPicker : PickerWindow
{
    private readonly int _seat;
    private readonly Action _changed;
    private readonly Dictionary<string, PictureTile> _tiles = new();
    private ScrollContainer _scroll = null!;
    private GridContainer _grid = null!;

    private static SettingsData S => Settings.Current;

    /// <summary>Whether pictures of this device can be playmats.</summary>
    public static bool CanAddPictures => OS.GetName() != "Switch";

    private PlaymatPicker(int seat, Action changed) => (_seat, _changed) = (seat, changed);

    /// <summary>
    /// Opens the picker for a seat (0 the player's side, 1 the opponents') over <paramref name="screen"/>;
    /// <paramref name="changed"/> runs after each change of the settings.
    /// </summary>
    public static PlaymatPicker Open(Control screen, int seat, Action changed)
    {
        var picker = new PlaymatPicker(seat, changed);
        screen.AddChild(picker);
        return picker;
    }

    /// <summary>The name of a playmat setting.</summary>
    public static string NameOf(string id) =>
        CustomPlaymats.PathOf(id) is { } path ? CustomPlaymats.NameOf(path) : BoardStyle.Playmats.FirstOrDefault(p => p.Id == id).Label ?? BoardStyle.Playmats[0].Label;

    public override void _Ready()
    {
        Settings.RefreshPlaymats();
        var hints = new List<(string, string)> { ("A", Loc.T("Choose")) };
        if (CanAddPictures) hints.Add(("X", Loc.T("Remove a custom one")));
        Build(_seat == 0 ? Loc.T("Your playmat") : Loc.T("Opponents' playmat"), Loc.T("Playmats"), hints.ToArray());
        if (CanAddPictures) HeaderButton(Loc.T("+ Add custom playmat"), AddPicture);
        (_scroll, _grid) = TileGrid(TileSize.X);
        Body.AddChild(_scroll);
        ShowTiles();
        RoundStyle.TightLines(this);
        PadFocus.Cover(this, _tiles.GetValueOrDefault(S.Playmats[_seat]));
        ScrollTo(S.Playmats[_seat]);
    }

    private Vector2 TileSize => Compact ? new Vector2(290, 124) : new Vector2(340, 160);

    private void ShowTiles()
    {
        RoundStyle.Clear(_grid);
        _tiles.Clear();
        foreach (var id in BoardStyle.Playmats.Select(p => p.Id).Concat(S.CustomPlaymats.Select(CustomPlaymats.IdOf)))
        {
            var tile = new PictureTile(NameOf(id), TileSize, Px(Compact ? 15 : 16)) { Chosen = id == S.Playmats[_seat] };
            var swatch = new PlaymatSwatch { Seed = _seat, MouseFilter = MouseFilterEnum.Ignore };
            swatch.SetAnchorsPreset(LayoutPreset.FullRect);
            tile.Picture.AddChild(swatch);
            tile.Pressed += () => Use(id);
            if (CustomPlaymats.PathOf(id) is { } path)
            {
                ShowThumbnail(swatch, path);
                tile.AddChild(RemoveButton(id));
                tile.GuiInput += @event =>
                {
                    if (@event is not InputEventJoypadButton { Pressed: true, ButtonIndex: PadFocus.AltButton } || PadFocus.IsStray(@event)) return;
                    tile.AcceptEvent();
                    Remove(id);
                };
            }
            else swatch.SetStyle(id);
            _grid.AddChild(tile);
            _tiles[id] = tile;
        }
    }

    private static async void ShowThumbnail(PlaymatSwatch swatch, string path)
    {
        var picture = await Pictures.ThumbnailAsync(path);
        if (picture is not null && IsInstanceValid(swatch)) swatch.SetThumbnail(picture);
    }

    /// <summary>The corner button that takes one of the player's own off the list (a controller uses X instead).</summary>
    private Button RemoveButton(string id)
    {
        var remove = RoundStyle.Button("✕", RoundKind.Small, Px(14));
        remove.TooltipText = Loc.T("Take it off the list. The file stays on your device.");
        remove.FocusMode = FocusModeEnum.None;
        remove.CustomMinimumSize = new Vector2(Px(28), Px(28));
        (remove.AnchorLeft, remove.AnchorRight, remove.GrowHorizontal, remove.OffsetRight, remove.OffsetTop) = (1, 1, GrowDirection.Begin, -12, 12);
        remove.Pressed += () => Remove(id);
        return remove;
    }

    private void Set(string id)
    {
        S.Playmats[_seat] = id;
        Settings.Save();
        _changed();
    }

    private void Use(string id)
    {
        Set(id);
        Close();
    }

    private void AddPicture() => ImageBrowser.Open(this, Loc.T("Add custom playmat"), path =>
    {
        S.CustomPlaymats = CustomPlaymats.Add(S.CustomPlaymats, path);
        Set(CustomPlaymats.IdOf(path));
        ShowTiles();
        Focus(CustomPlaymats.IdOf(path));
    });

    private void Remove(string id)
    {
        S.CustomPlaymats = S.CustomPlaymats.Where(p => CustomPlaymats.IdOf(p) != id).ToArray();
        // Both sides may use it.
        S.Playmats = S.Playmats.Select(used => used == id ? CustomPlaymats.Default : used).ToArray();
        Settings.Save();
        _changed();
        ShowTiles();
        Focus(S.Playmats[_seat]);
    }

    private void Focus(string id)
    {
        if (PadFocus.UsingButtons && _tiles.TryGetValue(id, out var tile)) Callable.From(() => { if (IsInstanceValid(tile)) tile.GrabFocus(); }).CallDeferred();
        ScrollTo(id);
    }

    /// <summary>Brings a tile into view once the grid is laid out.</summary>
    private async void ScrollTo(string id)
    {
        for (int i = 0; i < 2; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (IsInstanceValid(this) && IsInsideTree() && _tiles.TryGetValue(id, out var tile) && IsInstanceValid(tile)) _scroll.EnsureControlVisible(tile);
    }
}
