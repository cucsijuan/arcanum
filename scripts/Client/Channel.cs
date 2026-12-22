// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data;
using Godot;

namespace Arcanum.Client;

/// <summary>
/// Public and development releases. The player chooses which ones the game updates to; a development build keeps its
/// career and its content module apart from the public one's, so trying it can't harm them.
/// </summary>
public static class Channel
{
    public const string Public = "public", Development = "dev";

    /// <summary>This build is a development release (its version says so: "0.73.0-dev.4").</summary>
    public static readonly bool IsDevelopmentBuild =
        ReleaseVersion.Parse((string)ProjectSettings.GetSetting("application/config/version", "")) is { IsDevelopment: true };

    /// <summary>The releases the game updates to: the player's choice, or the kind this build is.</summary>
    public static string Current => Settings.Current.UpdateChannel is Public or Development ? Settings.Current.UpdateChannel
        : IsDevelopmentBuild ? Development : Public;

    /// <summary>Where this build installs content modules.</summary>
    public static string ModulesFolder => ProjectSettings.GlobalizePath(IsDevelopmentBuild ? "user://modules-dev" : "user://modules");

    /// <summary>Where this build looks for content modules, in order: a development build uses the public one until it has its own.</summary>
    public static IEnumerable<string> ModuleFolders =>
        IsDevelopmentBuild ? new[] { ModulesFolder, ProjectSettings.GlobalizePath("user://modules") } : new[] { ModulesFolder };

    /// <summary>
    /// The folder of this build's career. A development build's starts as a copy of the player's career on this device
    /// (without one, as the cloud's; see <see cref="CareerService"/>).
    /// </summary>
    public static string CareerFolder()
    {
        const string own = "user://career", copy = "user://career-dev";
        if (!IsDevelopmentBuild) return own;
        var (from, to) = (ProjectSettings.GlobalizePath(own), ProjectSettings.GlobalizePath(copy));
        // (a folder without a career, nor the mark of one ended here, holds only what was downloaded for the store)
        if (File.Exists(Path.Combine(to, "career.sav")) || File.Exists(Path.Combine(to, "ended")) || !File.Exists(Path.Combine(from, "career.sav"))) return copy;
        var partial = to + ".partial";
        try
        {
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
            Directory.CreateDirectory(partial);
            foreach (var folder in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(partial, Path.GetRelativePath(from, folder)));
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) File.Copy(file, Path.Combine(partial, Path.GetRelativePath(from, file)));
            if (Directory.Exists(to)) Directory.Delete(to, recursive: true);
            Directory.Move(partial, to);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"The career couldn't be copied for this development build: {e.Message}");
        }
        return copy;
    }
}
