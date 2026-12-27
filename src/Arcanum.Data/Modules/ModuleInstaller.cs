// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO.Compression;

namespace Arcanum.Data.Modules;

/// <summary>Installs a content module from a zip file (as published in a module's releases).</summary>
public static class ModuleInstaller
{
    /// <summary>
    /// Extracts <paramref name="zipPath"/> into <paramref name="modulesDirectory"/>/&lt;module id&gt;, replacing an earlier
    /// copy of the same module. The zip may hold the module's files at its root or inside one top folder. The card
    /// scripts (thousands of small files, slow to write one by one on some devices' memory cards) aren't extracted: the
    /// zip itself is kept as scripts.zip (see <see cref="ContentModule.ScriptsArchive"/>).
    /// </summary>
    /// <param name="acceptCode">The player was told that the module brings a program and wants it (<see cref="ModuleManifest.Code"/>). A copy installed before with one is such a yes too.</param>
    /// <exception cref="InvalidDataException">Not a module (no manifest), a module this build can't use, or one with a program nobody said yes to.</exception>
    public static ModuleManifest InstallFromZip(string zipPath, string modulesDirectory, Action<int, int>? progress = null, bool acceptCode = false)
    {
        Directory.CreateDirectory(modulesDirectory);
        var staging = Path.Combine(modulesDirectory, $".installing-{Guid.NewGuid():N}");
        try
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
                var scripts = ModulePrefix(zip) + "scripts/";
                int done = 0, total = zip.Entries.Count;
                foreach (var entry in zip.Entries)
                {
                    progress?.Invoke(done++, total);
                    var target = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                    if (!target.StartsWith(root, StringComparison.Ordinal))
                        throw new InvalidDataException($"The zip has a file outside its folder: {entry.FullName}");
                    if (entry.FullName.StartsWith(scripts, StringComparison.Ordinal)) continue;
                    if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, overwrite: true);
                }
                // The scripts stay in the zip itself, copied whole: one file written in one go.
                var archivePath = Path.Combine(staging, scripts[..^1] + ".zip");
                Directory.CreateDirectory(Path.GetDirectoryName(archivePath)!);
                // A plain copy: some devices lack the system calls File.Copy uses.
                using (var from = File.OpenRead(zipPath))
                using (var to = new FileStream(archivePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
                    from.CopyTo(to, 1 << 20);
                progress?.Invoke(total, total);
            }

            var moduleRoot = FindManifest(staging) ?? throw new InvalidDataException("This zip isn't a content module (no manifest.json found).");
            var module = ContentModule.Load(moduleRoot); // checks the manifest and API version
            var id = module.Manifest.Id;
            if (id.Length == 0 || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || id.StartsWith('.'))
                throw new InvalidDataException($"Invalid module id '{id}'.");

            var destination = Path.Combine(modulesDirectory, id);
            // Looked at in what was extracted: it is what will run.
            if (module.Manifest.Code is not null && !acceptCode && !HasCode(destination))
                throw new InvalidDataException("This module brings a program of its own: install it from its zip file.");
            if (Directory.Exists(destination))
            {
                // Out of the way at once (deleting thousands of files can take minutes on a memory card); CleanUp
                // removes it on a later start.
                Directory.Move(destination, Path.Combine(modulesDirectory, $".old-{Guid.NewGuid():N}"));
            }
            Directory.Move(moduleRoot, destination);
            // The game uses the module installed last; extracting kept the zip's own file times. Written again, the
            // manifest takes the install time (some devices can't set a file's time directly).
            var manifestFile = Path.Combine(destination, "manifest.json");
            File.WriteAllText(manifestFile, File.ReadAllText(manifestFile));
            return module.Manifest;
        }
        finally
        {
            // Quietly, so an error that stopped the install isn't hidden by one here; CleanUp tries again later.
            if (Directory.Exists(staging)) DeleteQuietly(staging);
        }
    }

    /// <summary>Whether the module installed in a folder brings a program.</summary>
    private static bool HasCode(string folder)
    {
        try { return ContentModule.ReadManifest(File.ReadAllText(Path.Combine(folder, "manifest.json"))).Code is not null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or InvalidDataException) { return false; }
    }

    /// <summary>
    /// The manifest of the module in <paramref name="zipPath"/> (at its root or inside one top folder), read without
    /// extracting it; null when the file isn't a zip or holds no module.
    /// </summary>
    public static ModuleManifest? PeekManifest(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = zip.GetEntry("manifest.json");
            if (entry is null)
            {
                var tops = zip.Entries.Select(e => e.FullName.Split('/')[0]).Distinct().ToList();
                if (tops.Count == 1) entry = zip.GetEntry($"{tops[0]}/manifest.json");
            }
            if (entry is null) return null;
            using var reader = new StreamReader(entry.Open());
            return ContentModule.ReadManifest(reader.ReadToEnd());
        }
        catch (Exception e) when (e is InvalidDataException or IOException or System.Text.Json.JsonException
                                      or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether the module in <paramref name="zipPath"/> brings its card data already made
    /// (<see cref="CardData.OracleJsonl.PreparedFileName"/>); without it the first start downloads and reads the source's.
    /// </summary>
    public static bool BringsCardData(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            return zip.GetEntry(ModulePrefix(zip) + CardData.OracleJsonl.PreparedFileName) is not null;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>"" when the zip holds the module's files at its root, else its one top folder ("name/").</summary>
    private static string ModulePrefix(ZipArchive zip)
    {
        if (zip.GetEntry("manifest.json") is not null) return "";
        var tops = zip.Entries.Select(e => e.FullName.Split('/')[0]).Distinct().ToList();
        return tops.Count == 1 && zip.GetEntry($"{tops[0]}/manifest.json") is not null ? tops[0] + "/" : "";
    }

    /// <summary>Removes what earlier installs left behind (a replaced copy, an install cut short), in the background.</summary>
    public static void CleanUp(string modulesDirectory)
    {
        if (!Directory.Exists(modulesDirectory)) return;
        foreach (var dir in Directory.GetDirectories(modulesDirectory))
            if (Path.GetFileName(dir) is var name && (name.StartsWith(".old-") || name.StartsWith(".installing-")))
                _ = Task.Run(() => DeleteQuietly(dir));
    }

    private static void DeleteQuietly(string dir)
    {
        try { Directory.Delete(dir, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The folder holding manifest.json: the root, or a single top folder.</summary>
    private static string? FindManifest(string directory)
    {
        if (File.Exists(Path.Combine(directory, "manifest.json"))) return directory;
        var folders = Directory.GetDirectories(directory);
        return folders.Length == 1 && File.Exists(Path.Combine(folders[0], "manifest.json")) ? folders[0] : null;
    }
}
