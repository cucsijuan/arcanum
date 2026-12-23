// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Localization;
using Arcanum.Data.Modules;
using Godot;

namespace Arcanum.Client;

/// <summary>The languages the game comes with (locale/*.po, built into it) and the one in use. English is in the code.</summary>
public static class Languages
{
    private const string Prefix = "locale/";

    private static readonly Lazy<IReadOnlyList<Catalog>> _all = new(() =>
    {
        var catalogs = new List<Catalog>();
        var assembly = typeof(Languages).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix)).Order(StringComparer.Ordinal))
            try
            {
                using var reader = new System.IO.StreamReader(assembly.GetManifestResourceStream(name)!);
                catalogs.Add(Catalog.Parse(reader.ReadToEnd()));
            }
            catch (FormatException e)
            {
                GD.PushError($"{name}: {e.Message}");
            }
        return catalogs;
    });

    private static ContentModule? _module;

    /// <summary>The module whose texts are shown: it brings their translations (its locale/&lt;language&gt;.po).</summary>
    public static void UseModule(ContentModule? module)
    {
        _module = module;
        ApplyModule();
    }

    private static void ApplyModule()
    {
        var errors = new List<string>();
        Loc.UseContent(Loc.Language is "en" or Loc.Test ? null : _module?.LoadCatalog(Loc.Language, errors));
        foreach (var error in errors) GD.PushWarning($"Module: {error}");
    }

    /// <summary>The languages the player may choose, English first: its code and its own name.</summary>
    public static IReadOnlyList<(string Code, string Name)> Offered =>
        _all.Value.Where(c => c.Offered).Select(c => (c.Language, c.Name)).Prepend(("en", "English")).ToList();

    /// <summary>
    /// Takes the language of the settings; ARCANUM_LANGUAGE=&lt;code&gt; (testing) wins over it, also for one not offered yet, and
    /// "test" marks every text that can be translated.
    /// </summary>
    public static void Apply()
    {
        var asked = OS.GetEnvironment("ARCANUM_LANGUAGE");
        var code = asked.Length > 0 ? asked : Settings.Current.Language;
        Loc.Use(_all.Value.FirstOrDefault(c => c.Language == code && (c.Offered || asked.Length > 0)), test: code == Loc.Test);
        ApplyModule();
    }
}
