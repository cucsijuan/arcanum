// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Limited;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// Makes a pack's front out of parts of a picture (<see cref="PackFront"/>), for boosters sold in another shape than a pack
/// (a hanging card): the pack's own color, crimped ends and each part laid over it with soft edges.
/// </summary>
public static class PackFronts
{
    /// <summary>The front's sealed ends, as fractions of its height: top, then bottom.</summary>
    public static readonly (double Top, double Bottom) Seals = (0.123, 0.103);

    private const int Width = 512, Height = 914; // a pack's proportions

    public static Image Compose(Image picture, PackFront front)
    {
        picture = (Image)picture.Duplicate();
        if (picture.IsCompressed()) picture.Decompress();
        picture.ClearMipmaps();
        picture.Convert(Image.Format.Rgba8);
        var data = new byte[Width * Height * 4];
        var color = Color.FromHtml(front.Color);
        int sealTop = (int)(Height * Seals.Top), sealBottom = (int)(Height * (1 - Seals.Bottom));
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                // The ends are pressed in thin ridges.
                float shade = y < sealTop - 8 || y >= sealBottom + 8 ? 0.86f + 0.08f * Mathf.Sin(x * Mathf.Tau / 8) : 1f;
                int i = (y * Width + x) * 4;
                data[i] = (byte)(color.R8 * shade); data[i + 1] = (byte)(color.G8 * shade); data[i + 2] = (byte)(color.B8 * shade); data[i + 3] = 255;
            }
        foreach (var part in front.Parts) Lay(picture, part, data);
        return Image.CreateFromData(Width, Height, false, Image.Format.Rgba8, data);
    }

    private static void Lay(Image picture, PackPart part, byte[] data)
    {
        int pw = picture.GetWidth(), ph = picture.GetHeight();
        var from = new Rect2I((int)Math.Round(part.From.X * pw), (int)Math.Round(part.From.Y * ph), Math.Max(1, (int)Math.Round(part.From.W * pw)), Math.Max(1, (int)Math.Round(part.From.H * ph)))
            .Intersection(new Rect2I(0, 0, pw, ph));
        if (from.Size.X < 1 || from.Size.Y < 1) return;
        int left = (int)Math.Round(part.To.X * Width), top = (int)Math.Round(part.To.Y * Height);
        int w = Math.Max(1, (int)Math.Round(part.To.W * Width)), h = Math.Max(1, (int)Math.Round(part.To.H * Height));
        var piece = picture.GetRegion(from);
        piece.Resize(w, h, Image.Interpolation.Lanczos);
        var pixels = piece.GetData();
        float fade = (float)part.Fade * Width;
        bool openLeft = left > 0, openRight = left + w < Width; // a side on the pack's edge isn't faded
        for (int y = Math.Max(0, -top); y < h && top + y < Height; y++)
            for (int x = Math.Max(0, -left); x < w && left + x < Width; x++)
            {
                float alpha = 1;
                if (fade > 0)
                {
                    alpha = Mathf.SmoothStep(0f, 1f, Math.Min(1f, Math.Min(y, h - 1 - y) / fade));
                    if (openLeft) alpha *= Mathf.SmoothStep(0f, 1f, Math.Min(1f, x / fade));
                    if (openRight) alpha *= Mathf.SmoothStep(0f, 1f, Math.Min(1f, (w - 1 - x) / fade));
                }
                int s = (y * w + x) * 4, t = ((top + y) * Width + left + x) * 4;
                alpha *= pixels[s + 3] / 255f;
                for (int c = 0; c < 3; c++) data[t + c] = (byte)Mathf.Lerp(data[t + c], pixels[s + c], alpha);
            }
    }
}
