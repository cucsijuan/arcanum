// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.UI.Menu;
using Godot;

namespace Arcanum.UI.Career;

/// <summary>
/// The boosters on sale on the two upper rows of the store's rack: each pack's own photo, turned into the picture's big
/// pixels with the same wrapper as the painted packs (sealed ends, outline, light from the left). The picture has painted
/// packs of made-up games in every place, so one without a photo (not on sale, or not downloaded) shows those.
/// </summary>
public partial class StoreRack : Control
{
    /// <summary>The two rows in the store's picture (fractions), when the picture's file doesn't say ("rack").</summary>
    public static readonly Rect2 Area = new(1314f / 2752, 274f / 1536, 642f / 2752, 451f / 1536);

    /// <summary>How many packs fit.</summary>
    public const int Places = 10;

    // In the picture's pixels: the area, the packs' places across it, and the rows (top, and height in big pixels).
    private static readonly Vector2 Extent = new(642, 451);
    private static readonly int[] Columns = { 0, 130, 260, 390, 519 };
    private static readonly (int Top, int Cells)[] Rows = { (0, 74), (247, 68) };
    private const int Cell = 3, Across = 41;

    private static readonly Dictionary<(string Url, int Cells), Texture2D> Drawn = new();

    private IReadOnlyList<string> _photos = Array.Empty<string>();

    /// <summary>Puts these packs on the rack (their photos' addresses), from the upper left.</summary>
    public void Show(IReadOnlyList<string> photos)
    {
        if (photos.SequenceEqual(_photos)) return;
        _photos = photos.Take(Places).ToList();
        for (int i = 0; i < _photos.Count; i++)
        {
            var key = (_photos[i], Rows[i / Columns.Length].Cells);
            if (!Drawn.ContainsKey(key)) CardImageCache.Request(CardImageCache.PictureKey(key.Item1), photo => Prepare(key, photo));
        }
        QueueRedraw();
    }

    private async void Prepare((string Url, int Cells) key, Texture2D photo)
    {
        if (!Drawn.ContainsKey(key))
        {
            if (photo.GetImage() is not { } image) return;
            var pack = await Task.Run(() => Pixelated(image, key.Cells));
            Drawn[key] = ImageTexture.CreateFromImage(pack);
        }
        if (IsInstanceValid(this)) QueueRedraw();
    }

    public override void _Draw()
    {
        var scale = Size / Extent;
        for (int i = 0; i < _photos.Count; i++)
        {
            var (top, cells) = Rows[i / Columns.Length];
            if (Drawn.TryGetValue((_photos[i], cells), out var pack))
                DrawTextureRect(pack, new Rect2(new Vector2(Columns[i % Columns.Length], top) * scale, new Vector2(Across, cells) * Cell * scale), false);
        }
    }

    /// <summary>A pack's photo in the picture's big pixels, as large as in the picture.</summary>
    private static Image Pixelated(Image photo, int height)
    {
        photo = (Image)photo.Duplicate();
        if (photo.IsCompressed()) photo.Decompress();
        photo.ClearMipmaps();
        photo.Convert(Image.Format.Rgba8);
        var pack = photo.GetRegion(BoosterOpening.PackBounds(photo.GetData(), photo.GetWidth(), photo.GetHeight()));
        pack.Resize(Across, height, Image.Interpolation.Lanczos);
        var data = pack.GetData();

        // Stronger colors, then more contrast around the pack's average light: small pictures need both.
        float average = 0;
        for (int i = 0; i < data.Length; i += 4)
        {
            float grey = Grey(data[i], data[i + 1], data[i + 2]);
            for (int c = 0; c < 3; c++) data[i + c] = Byte(grey + (data[i + c] - grey) * 1.15f);
            average += Grey(data[i], data[i + 1], data[i + 2]);
        }
        average /= data.Length / 4;
        for (int i = 0; i < data.Length; i += 4)
            for (int c = 0; c < 3; c++) data[i + c] = Byte(average + (data[i + c] - average) * 1.12f);

        // The wrapper: crimped ends with a fold under them, light on its left, shade on its right, a dark outline.
        for (int y = 0; y < height; y++)
            for (int x = 0; x < Across; x++)
            {
                float light = 1;
                if (y < 4 || y >= height - 4) light *= x % 2 == 1 ? 1.12f : 0.78f;
                if (y == 4 || y == height - 5) light *= 0.62f;
                if (x is 2 or 3 && y > 5 && y < height - 6) light *= 1.28f;
                if (x > Across - 5) light *= 0.72f;
                bool edge = x == 0 || y == 0 || x == Across - 1 || y == height - 1;
                int i = (y * Across + x) * 4;
                data[i] = edge ? (byte)24 : Byte(data[i] * light * 0.96f + 6);
                data[i + 1] = edge ? (byte)16 : Byte(data[i + 1] * light * 0.88f + 4);
                data[i + 2] = edge ? (byte)30 : Byte(data[i + 2] * light * 0.86f + 6);
                data[i + 3] = 255;
            }
        var result = Image.CreateFromData(Across, height, false, Image.Format.Rgba8, data);
        result.Resize(Across * Cell, height * Cell, Image.Interpolation.Nearest); // the picture's own size: both are scaled alike
        return result;
    }

    private static float Grey(float r, float g, float b) => r * 0.299f + g * 0.587f + b * 0.114f;

    private static byte Byte(float value) => (byte)Math.Clamp(value, 0, 255);
}
