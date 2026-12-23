// SPDX-License-Identifier: AGPL-3.0-or-later
// Masks a card image with rounded corners, and draws the shine of a foil card: a rainbow (color dodge) and a soft
// glare (overlay) centered on the pointer, the rainbow's hue turning as the pointer moves across the card. The
// special foils (surge, galaxy, halo...) are in foils.gdshaderinc.
shader_type canvas_item;

uniform vec2 rect_size = vec2(90.0, 126.0);
uniform float radius = 5.0;
// How much the foil shines (0: not at all; it fades in while the pointer is on the card).
uniform float foil = 0.0;
// The pointer on the card, 0..1 across and down.
uniform vec2 foil_at = vec2(0.5);
// The card's special finish, 0 for none: surge, etched, then the special foils in SpecialFoils' order (see CardNode.Finishes).
uniform int finish = 0;
// Drawn in greys, darker (1), as a card the player doesn't have; or in color (0).
uniform float grey = 0.0;

#include "foils.gdshaderinc"

// How much of the ordinary foil's rainbow wash each finish keeps.
const float WASH[23] = {1.00, 0.25, 0.20, 1.00, 1.00, 0.16, 0.30, 0.25, 0.25, 1.00, 0.45, 0.75, 1.00, 1.00, 0.15, 0.15, 0.75, 0.75, 0.15, 0.00, 0.05, 0.12, 0.12};

void fragment() {
	vec4 tex = texture(TEXTURE, UV);
	vec3 print = tex.rgb;
	if (foil > 0.0) {
		// Rainbow: an ellipse 140% by 110% of the card around the pointer, three hues 80° apart fading out at 82%.
		float hue = foil_at.x * 300.0;
		float t = length((UV - foil_at) / vec2(1.4, 1.1));
		vec3 rainbow = t < 0.35
			? mix(hsl(hue, 0.68, 0.62), hsl(hue + 80.0, 0.62, 0.56), t / 0.35)
			: mix(hsl(hue + 80.0, 0.62, 0.56), hsl(hue + 160.0, 0.55, 0.48), clamp((t - 0.35) / 0.27, 0.0, 1.0));
		float reach = clamp((0.82 - t) / 0.2, 0.0, 1.0);
		// On a surge foil the paper's streaks carry the color: the even wash is faint.
		tex.rgb = mix(tex.rgb, color_dodge(tex.rgb, rainbow), reach * 0.72 * foil * WASH[finish]);
		// Glare: white, faint, reaching the farthest corner.
		float g = length((UV - foil_at) / (max(foil_at, 1.0 - foil_at) * 1.41421));
		float glare = g < 0.4 ? mix(0.18, 0.05, g / 0.4) : mix(0.05, 0.0, clamp((g - 0.4) / 0.28, 0.0, 1.0));
		tex.rgb = mix(tex.rgb, overlay(tex.rgb, vec3(1.0)), glare * foil);
	}
	if (finish > 0) {
		vec3 c = tex.rgb;
		switch (finish) {
			case 1: c = surge_foil(c, UV, rect_size, foil, foil_at, TIME); break; // surge
			case 2: c = etched_foil(c, UV, rect_size, foil, foil_at, TIME); break; // etched
			case 3: c = fracture_foil(c, UV, rect_size, foil, foil_at, TIME); break; // fracture
			case 4: c = ripple_foil(c, UV, rect_size, foil, foil_at, TIME); break; // ripple
			case 5: c = galaxy_foil(TEXTURE, c, print, UV, rect_size, foil, foil_at, TIME); break; // galaxy
			case 6: c = halo_foil(c, print, UV, rect_size, foil, foil_at, TIME); break; // halo
			case 7: c = confetti_foil(c, print, UV, rect_size, foil, foil_at, TIME, false); break; // confetti
			case 8: c = confetti_foil(c, print, UV, rect_size, foil, foil_at, TIME, true); break; // dazzle
			case 9: c = mana_foil(c, print, UV, rect_size, foil, foil_at, TIME); break; // mana
			case 10: c = dragonscale_foil(c, print, UV, rect_size, foil, foil_at, TIME); break; // dragonscale
			case 11: c = textured_foil(TEXTURE, c, print, UV, rect_size, foil, foil_at, TIME); break; // textured
			case 12: c = raised_foil(TEXTURE, c, print, UV, rect_size, foil, foil_at, TIME); break; // raised
			case 13: c = embossed_foil(TEXTURE, c, UV, rect_size, foil, foil_at, TIME); break; // embossed
			case 14: c = rainbow_foil(c, print, UV, rect_size, foil, foil_at, TIME, true); break; // double rainbow
			case 15: c = rainbow_foil(c, print, UV, rect_size, foil, foil_at, TIME, false); break; // rainbow
			case 16: c = neon_foil(TEXTURE, c, print, UV, rect_size, foil, foil_at, TIME); break; // neon ink
			case 17: c = invisible_foil(TEXTURE, c, print, UV, rect_size, foil, foil_at, TIME); break; // invisible ink
			case 18: c = facet_foil(TEXTURE, c, print, UV, rect_size, foil, foil_at, TIME); break; // facet
			case 19: c = silver_foil(c, print, UV, rect_size, foil, foil_at, TIME); break; // silver scroll
			case 20: c = gold_foil(c, print, UV, rect_size, foil, foil_at, TIME); break; // gleaming gold
			case 21: c = cosmic_foil(TEXTURE, c, print, UV, rect_size, foil, foil_at, TIME); break; // cosmic
			case 22: c = singularity_foil(c, print, UV, rect_size, foil, foil_at, TIME); break; // singularity
		}
		tex.rgb = clamp(c, 0.0, 1.0);
	}
	if (grey > 0.0) {
		float l = dot(tex.rgb, vec3(0.299, 0.587, 0.114));
		tex.rgb = mix(tex.rgb, vec3(l * 0.75), grey);
	}
	vec2 p = UV * rect_size;
	vec2 q = abs(p - rect_size * 0.5) - (rect_size * 0.5 - vec2(radius));
	float d = length(max(q, 0.0)) - radius;
	tex.a *= 1.0 - smoothstep(-1.0, 0.0, d);
	COLOR = tex;
}
