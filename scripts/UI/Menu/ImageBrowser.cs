// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO;
using Arcanum.Client;
using Arcanum.Data.Play;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>Pictures of this device: which files count, small copies of them for lists, and whole ones for the table.</summary>
public static class Pictures
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp" };
    private const int ThumbnailWidth = 480, LargestWidth = 3840;

    public static bool IsPicture(string path) => Extensions.Contains(Path.GetExtension(path));

    /// <summary>A small copy of a picture, read by a worker thread; null when it can't be read. Called from the main thread.</summary>
    public static async Task<Texture2D?> ThumbnailAsync(string path)
    {
        var image = await Task.Run(() => Read(path, ThumbnailWidth));
        return image is null ? null : ImageTexture.CreateFromImage(image);
    }

    private static readonly Dictionary<string, (DateTime Written, Texture2D? Texture)> Whole = new();

    /// <summary>A picture to lay on the table, kept while the game runs (read again when its file changes); null when it can't be read.</summary>
    public static Texture2D? Load(string path)
    {
        var written = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
        if (Whole.TryGetValue(path, out var known) && known.Written == written) return known.Texture;
        var texture = written != default && Read(path, LargestWidth) is { } image ? ImageTexture.CreateFromImage(image) : null;
        // Two sides use at most two pictures; a few more while choosing.
        if (Whole.Count >= 4) Whole.Clear();
        Whole[path] = (written, texture);
        return texture;
    }

    private static Image? Read(string path, int widest)
    {
        var image = Image.LoadFromFile(path);
        if (image is null || image.IsEmpty()) return null;
        if (image.GetWidth() > widest)
            image.Resize(widest, Math.Max(1, image.GetHeight() * widest / image.GetWidth()), Image.Interpolation.Bilinear);
        return image;
    }
}

/// <summary>
/// The window to look for a picture on this device: the usual folders at the left and, for the folder open, its folders
/// and its pictures (small copies, read as they come into view). Choosing a picture closes the window.
/// </summary>
public partial class ImageBrowser : PickerWindow
{
    /// <summary>Tiles added at a time, as the list is scrolled to its end (a folder may hold thousands of pictures).</summary>
    private const int Batch = 60;
    private const int ReadAtOnce = 3;

    private static string? _lastFolder;

    private readonly string _title;
    private readonly Action<string> _chosen;
    private readonly List<(string Path, bool Folder)> _entries = new();
    private readonly List<(PictureTile Tile, string Path)> _unread = new();
    private readonly VBoxContainer _places = new();
    private readonly Label _path = RoundStyle.Label("", 15, RoundStyle.Dim);
    private readonly Label _empty = RoundStyle.Label("", 18, RoundStyle.Dim);
    private Button _up = null!;
    private ScrollContainer _scroll = null!;
    private GridContainer _grid = null!;
    private string _folder = "";
    private int _shown, _reading;

    private ImageBrowser(string title, Action<string> chosen) => (_title, _chosen) = (title, chosen);

    /// <summary>Opens the browser over <paramref name="screen"/>; <paramref name="chosen"/> gets the picture's path.</summary>
    public static ImageBrowser Open(Control screen, string title, Action<string> chosen)
    {
        var browser = new ImageBrowser(title, chosen);
        screen.AddChild(browser);
        return browser;
    }

    public override void _Ready()
    {
        Build(_title, Loc.T("Choose an image"), ("A", Loc.T("Choose")));
        var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", Px(14));
        Body.AddChild(row);

        _places.AddThemeConstantOverride("separation", Px(3));
        _places.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var placesScroll = new ScrollContainer { CustomMinimumSize = new Vector2(Px(Compact ? 170 : 190), 0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        placesScroll.AddChild(_places);
        row.AddChild(Compact ? RoundStyle.Framed(placesScroll, 14) : placesScroll);

        var main = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        main.AddThemeConstantOverride("separation", Px(8));
        row.AddChild(main);
        var line = new HBoxContainer();
        line.AddThemeConstantOverride("separation", Px(12));
        _up = RoundStyle.Button(Loc.T("Up one folder"), RoundKind.Button, Px(15));
        _up.CustomMinimumSize = new Vector2(0, Px(36));
        _up.Pressed += () => { if (Path.GetDirectoryName(_folder) is { } parent) Show(parent); };
        line.AddChild(_up);
        _path.AddThemeFontSizeOverride("font_size", Px(15));
        _path.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _path.VerticalAlignment = VerticalAlignment.Center;
        _path.ClipText = true;
        _path.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        line.AddChild(_path);
        main.AddChild(line);
        _empty.AddThemeFontSizeOverride("font_size", Px(17));
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        main.AddChild(_empty);
        (_scroll, _grid) = TileGrid(TileSize.X);
        main.AddChild(_scroll);

        var places = Places();
        Show(new[] { _lastFolder }.Concat(places.Select(p => p.Path)).FirstOrDefault(Directory.Exists) ?? "/");
        RoundStyle.TightLines(this);
        PadFocus.Cover(this, FirstChoice());
    }

    private Vector2 TileSize => Compact ? new Vector2(180, 134) : new Vector2(230, 176);

    private static List<(string Label, string Path)> Places()
    {
        var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        var places = new List<(string Label, string Path)>
        {
            (Loc.T("Pictures"), OS.GetSystemDir(OS.SystemDir.Pictures)), (Loc.T("Downloads"), OS.GetSystemDir(OS.SystemDir.Downloads)),
            (Loc.T("Desktop"), OS.GetSystemDir(OS.SystemDir.Desktop)), (Loc.T("Home folder"), home),
        };
        // A folder the system doesn't have is given as the home one.
        places.RemoveAll(p => p.Path == home && p != places[^1]);
        // The drives of Windows; elsewhere, where all of them hang from and where removable ones are mounted.
        if (OS.GetName() == "Windows") places.AddRange(System.Environment.GetLogicalDrives().Select(drive => (drive, drive)));
        else
        {
            places.Add((Loc.T("Drives"), $"/run/media/{System.Environment.UserName}"));
            places.Add((Loc.T("Whole computer"), "/"));
        }
        return places.Where(p => p.Path.Length > 0 && Directory.Exists(p.Path)).DistinctBy(p => p.Path).ToList();
    }

    private void Show(string folder)
    {
        _entries.Clear();
        _unread.Clear();
        string problem = "";
        try
        {
            var options = new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
            _entries.AddRange(Directory.EnumerateDirectories(folder, "*", options).OrderBy(d => d, StringComparer.CurrentCultureIgnoreCase).Select(d => (d, true)));
            _entries.AddRange(Directory.EnumerateFiles(folder, "*", options).Where(Pictures.IsPicture).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).Select(f => (f, false)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = Loc.T("This folder can't be opened.");
        }
        _folder = folder;
        _lastFolder = folder;
        _path.Text = folder;
        _up.Disabled = Path.GetDirectoryName(folder) is null;
        _empty.Text = problem.Length > 0 ? problem : _entries.All(e => e.Folder) ? Loc.T("There are no images in this folder.") : "";
        _empty.Visible = _empty.Text.Length > 0;

        RoundStyle.Clear(_places);
        foreach (var (label, path) in Places())
        {
            var place = RoundStyle.Button(label, path == folder ? RoundKind.Chosen : RoundKind.Flat, Px(16));
            place.Alignment = HorizontalAlignment.Left;
            place.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            RoundStyle.ListRow(place, path == folder);
            place.Pressed += () => Show(path);
            _places.AddChild(place);
        }
        RoundStyle.Clear(_grid);
        _shown = 0;
        _scroll.ScrollVertical = 0;
        ShowMore();
        if (PadFocus.UsingButtons && FirstChoice() is { } first) Callable.From(() => { if (IsInstanceValid(first) && first.IsInsideTree()) first.GrabFocus(); }).CallDeferred();
    }

    /// <summary>What the controller goes to in a folder just opened: its first tile, else the way up.</summary>
    private Control? FirstChoice() => _grid.GetChildren().OfType<Control>().FirstOrDefault() ?? (_up.Disabled ? _places.GetChildren().OfType<Control>().FirstOrDefault() : _up);

    private void ShowMore()
    {
        foreach (var (path, folder) in _entries.Skip(_shown).Take(Batch))
        {
            var tile = new PictureTile(folder ? Path.GetFileName(path) : CustomPlaymats.NameOf(path), TileSize, Px(Compact ? 14 : 15));
            if (folder)
            {
                tile.Picture.AddChild(new FolderShape());
                tile.Pressed += () => Show(path);
            }
            else
            {
                tile.Pressed += () => Choose(path);
                _unread.Add((tile, path));
            }
            _grid.AddChild(tile);
        }
        _shown = Math.Min(_entries.Count, _shown + Batch);
    }

    public override void _Process(double delta)
    {
        var bar = _scroll.GetVScrollBar();
        if (_shown < _entries.Count && _scroll.ScrollVertical + _scroll.Size.Y > bar.MaxValue - TileSize.Y * 2) ShowMore();
        if (_unread.Count == 0 || _reading >= ReadAtOnce) return;
        var view = _scroll.GetGlobalRect();
        int next = _unread.FindIndex(u => u.Tile.Size.X > 0 && view.Intersects(u.Tile.GetGlobalRect()));
        if (next < 0) return;
        var (tile, path) = _unread[next];
        _unread.RemoveAt(next);
        ReadThumbnail(tile, path);
    }

    private async void ReadThumbnail(PictureTile tile, string path)
    {
        _reading++;
        var texture = await Pictures.ThumbnailAsync(path);
        _reading--;
        if (!IsInstanceValid(tile)) return;
        if (texture is null)
        {
            tile.Disabled = true;
            tile.TooltipText = Loc.T("This file can't be read as an image.");
            return;
        }
        var picture = new TextureRect
        {
            Texture = texture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore,
        };
        picture.SetAnchorsPreset(LayoutPreset.FullRect);
        tile.Picture.AddChild(picture);
    }

    private void Choose(string path)
    {
        // Pressed before its small copy was read: the file may not be a picture at all.
        if (Pictures.Load(path) is null)
        {
            MenuKit.Toast(this, Loc.T("This file can't be read as an image."));
            return;
        }
        Close();
        _chosen(path);
    }

    /// <summary>A folder drawn in the frame's gold line.</summary>
    private partial class FolderShape : Control
    {
        public FolderShape()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsPreset(LayoutPreset.FullRect);
            Resized += QueueRedraw;
        }

        public override void _Draw()
        {
            float h = Math.Min(Size.Y * 0.62f, Size.X * 0.5f), w = h * 1.35f;
            var at = (Size - new Vector2(w, h)) / 2;
            var shape = new[]
            {
                new Vector2(0, 0), new Vector2(w * 0.38f, 0), new Vector2(w * 0.48f, h * 0.16f), new Vector2(w, h * 0.16f), new Vector2(w, h), new Vector2(0, h),
            }.Select(p => p + at).ToArray();
            DrawColoredPolygon(shape, RoundStyle.HighlightDim);
            DrawPolyline(shape.Append(shape[0]).ToArray(), RoundStyle.Line, 1.5f, true);
            DrawLine(at + new Vector2(0, h * 0.32f), at + new Vector2(w, h * 0.32f), RoundStyle.Line with { A = 0.6f }, 1);
        }
    }
}
