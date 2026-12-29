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
        int left = (int)Math.Round(part.To.X * Width), top = (int)Math.Round(part.To.Y * Height);
        int w = Math.Max(1, (int)Math.Round(part.To.W * Width)), h = Math.Max(1, (int)Math.Round(part.To.H * Height));
        if (part.Corners is { } corners)
        {
            Blend(Straightened(picture, corners, w, h), left, top, w, h, part.Fade, data);
            return;
        }
        int pw = picture.GetWidth(), ph = picture.GetHeight();
        var from = new Rect2I((int)Math.Round(part.From.X * pw), (int)Math.Round(part.From.Y * ph), Math.Max(1, (int)Math.Round(part.From.W * pw)), Math.Max(1, (int)Math.Round(part.From.H * ph)))
            .Intersection(new Rect2I(0, 0, pw, ph));
        if (from.Size.X < 1 || from.Size.Y < 1) return;
        var piece = picture.GetRegion(from);
        piece.Resize(w, h, Image.Interpolation.Lanczos);
        Blend(piece.GetData(), left, top, w, h, part.Fade, data);
    }

    /// <summary>
    /// The pixels of a face photographed at an angle, seen straight on: each point of the front is looked up where the
    /// perspective put it between the face's four corners (top left, top right, bottom right, bottom left).
    /// </summary>
    private static byte[] Straightened(Image picture, IReadOnlyList<(double X, double Y)> corners, int w, int h)
    {
        int pw = picture.GetWidth(), ph = picture.GetHeight();
        var source = picture.GetData();
        var (x0, y0) = (corners[0].X * pw, corners[0].Y * ph);
        var (x1, y1) = (corners[1].X * pw, corners[1].Y * ph);
        var (x2, y2) = (corners[2].X * pw, corners[2].Y * ph);
        var (x3, y3) = (corners[3].X * pw, corners[3].Y * ph);
        // The projection of the unit square onto the four corners.
        double dx1 = x1 - x2, dy1 = y1 - y2, dx2 = x3 - x2, dy2 = y3 - y2, sx = x0 - x1 + x2 - x3, sy = y0 - y1 + y2 - y3;
        double det = dx1 * dy2 - dx2 * dy1;
        double g = det == 0 ? 0 : (sx * dy2 - dx2 * sy) / det, k = det == 0 ? 0 : (dx1 * sy - sx * dy1) / det;
        double a = x1 - x0 + g * x1, b = x3 - x0 + k * x3, d = y1 - y0 + g * y1, e = y3 - y0 + k * y3;
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double u = (x + 0.5) / w, v = (y + 0.5) / h, z = g * u + k * v + 1;
                double px = Math.Clamp((a * u + b * v + x0) / z - 0.5, 0, pw - 1), py = Math.Clamp((d * u + e * v + y0) / z - 0.5, 0, ph - 1);
                int left = (int)px, top = (int)py, right = Math.Min(left + 1, pw - 1), bottom = Math.Min(top + 1, ph - 1);
                double fx = px - left, fy = py - top;
                for (int c = 0; c < 4; c++)
                    pixels[(y * w + x) * 4 + c] = (byte)Math.Round(
                        (source[(top * pw + left) * 4 + c] * (1 - fx) + source[(top * pw + right) * 4 + c] * fx) * (1 - fy)
                        + (source[(bottom * pw + left) * 4 + c] * (1 - fx) + source[(bottom * pw + right) * 4 + c] * fx) * fy);
            }
        return pixels;
    }

    private static void Blend(byte[] pixels, int left, int top, int w, int h, double faded, byte[] data)
    {
        float fade = (float)faded * Width;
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
