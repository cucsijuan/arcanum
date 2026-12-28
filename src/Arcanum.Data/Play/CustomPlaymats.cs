// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Data.Play;

/// <summary>
/// The player's own playmats: pictures on this device, kept as a list of paths. A seat's playmat setting names one as
/// "custom:&lt;path&gt;". A picture whose file is gone leaves the list, and a seat that used it goes back to the default.
/// </summary>
public static class CustomPlaymats
{
    public const string Prefix = "custom:", Default = "grid";

    public static bool IsCustom(string id) => id.StartsWith(Prefix, StringComparison.Ordinal);

    public static string IdOf(string path) => Prefix + path;

    /// <summary>The picture's path, or null for a built-in playmat.</summary>
    public static string? PathOf(string id) => IsCustom(id) ? id[Prefix.Length..] : null;

    /// <summary>The name shown for a picture: its file's, without the extension.</summary>
    public static string NameOf(string path)
    {
        var file = path[(path.LastIndexOfAny(new[] { '/', '\\' }) + 1)..];
        return file.LastIndexOf('.') is > 0 and var dot ? file[..dot] : file;
    }

    /// <summary>The list with a picture added at its end (once).</summary>
    public static string[] Add(IReadOnlyList<string> pictures, string path) =>
        pictures.Contains(path) ? pictures.ToArray() : pictures.Append(path).ToArray();

    /// <summary>
    /// The list and the seats' playmats without the pictures <paramref name="exists"/> doesn't find. A picture a seat uses
    /// that isn't in the list (chosen before there was one) joins it.
    /// </summary>
    public static (string[] Pictures, string[] Seats) Refresh(IReadOnlyList<string> pictures, IReadOnlyList<string> seats, Func<string, bool> exists)
    {
        var kept = pictures.Concat(seats.Select(PathOf).OfType<string>()).Distinct().Where(exists).ToArray();
        return (kept, seats.Select(id => PathOf(id) is { } path && !kept.Contains(path) ? Default : id).ToArray());
    }
}
