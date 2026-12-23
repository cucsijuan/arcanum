// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Cards;

/// <summary>
/// The special foil treatments the client draws, by the promo kind that marks a printing with one. The names are the ones the card
/// picture's shader knows (shaders/foils.gdshaderinc).
/// </summary>
public static class SpecialFoils
{
    private static readonly Dictionary<string, string> ByPromo = new()
    {
        ["fracturefoil"] = "fracture", ["ripplefoil"] = "ripple", ["galaxyfoil"] = "galaxy", ["halofoil"] = "halo",
        ["confettifoil"] = "confetti", ["dazzlefoil"] = "dazzle", ["manafoil"] = "mana", ["dragonscalefoil"] = "dragonscale",
        ["textured"] = "textured", ["raisedfoil"] = "raised", ["embossed"] = "embossed", ["doublerainbow"] = "double rainbow",
        ["rainbowfoil"] = "rainbow", ["neonink"] = "neon ink", ["invisibleink"] = "invisible ink", ["facetfoil"] = "facet",
        ["silverscroll"] = "silver scroll", ["gleaminggold"] = "gleaming gold", ["cosmicfoil"] = "cosmic", ["singularityfoil"] = "singularity",
    };

    /// <summary>Treatments whose printed picture differs from the plain printing's of the same artwork (other inks, a stamp, notes).</summary>
    private static readonly HashSet<string> OwnInk = new()
    {
        "raised", "embossed", "neon ink", "invisible ink", "facet", "silver scroll", "gleaming gold", "cosmic", "singularity",
    };

    /// <summary>Every treatment, in the order the shader numbers them (from 1).</summary>
    public static IReadOnlyList<string> All { get; } = ByPromo.Values.ToArray();

    /// <summary>The treatment these promo kinds give a printing, or null.</summary>
    public static string? Of(IReadOnlyList<string> promoTypes)
    {
        foreach (var promo in promoTypes)
            if (ByPromo.TryGetValue(promo, out var foil)) return foil;
        return null;
    }

    /// <summary>Whether a printing with this treatment has to be shown with its own picture.</summary>
    public static bool HasOwnInk(string? foil) => foil is not null && OwnInk.Contains(foil);
}
