// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.RegularExpressions;

namespace Arcanum.Data;

/// <summary>
/// The version of a release of the game or of a content module: "0.73.0", or "0.73.0-dev.4" for the fourth development
/// release on the way to it. A development release comes before the public one of its number.
/// </summary>
public sealed partial record ReleaseVersion(Version Public, int? Development) : IComparable<ReleaseVersion>
{
    [GeneratedRegex(@"^v?(\d+\.\d+(?:\.\d+)?)(?:-dev\.(\d+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public bool IsDevelopment => Development is not null;

    /// <summary>Reads "0.73.0", "v0.73.0" or "0.73.0-dev.4"; null for anything else.</summary>
    public static ReleaseVersion? Parse(string? text) =>
        Pattern().Match(text?.Trim() ?? "") is { Success: true } match && Version.TryParse(match.Groups[1].Value, out var version)
            && (!match.Groups[2].Success || int.TryParse(match.Groups[2].Value, out _))
            ? new ReleaseVersion(version, match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : null) : null;

    public int CompareTo(ReleaseVersion? other) =>
        other is null ? 1 : Public.CompareTo(other.Public) is not 0 and var c ? c : (Development ?? int.MaxValue).CompareTo(other.Development ?? int.MaxValue);

    public static bool operator >(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) < 0;

    public override string ToString() => IsDevelopment ? $"{Public}-dev.{Development}" : Public.ToString();
}
