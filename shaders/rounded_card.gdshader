// SPDX-License-Identifier: AGPL-3.0-or-later
// Masks a card image with rounded corners, and draws the shine of a foil card: a rainbow (color dodge) and a soft
// glare (overlay) centered on the pointer, the rainbow's hue turning as the pointer moves across the card. A surge foil
// has the pattern of its foil paper: long, smooth diagonal streaks rising to the right in three families at slightly
// different angles that cross and run into each other, fading softly into the silver, breaking off and merging, and a
// rainbow running down the card; the pattern stays put on the card while its colors and shine turn with the pointer (as
// tilting the card would), and drift slowly on their own. A fracture foil is a holographic glitter of small triangular chips
// pointing every way over silver: each chip is a tiny mirror with its own tilt and a color a little off the rainbow that sweeps
// across the card; turning the card (the pointer) lights other chips and shifts the colors. A ripple foil has soft wavy rings
// that spread from a few points, like ripples on a pool, each ring a halo with its own turn of the rainbow. A galaxy foil has round
// lights of three sizes and star dust in the foil: each light is a tiny grating of its own, so it lights up in one pure color and
// runs through the rainbow as the card turns (the pointer), then goes out; dark ink hides them. A foil-etched card shines on its
// frame and not its picture: a soft, frosted silver with a fine grain and only a faint rainbow, brightest where the pointer is.
shader_type canvas_item;

uniform vec2 rect_size = vec2(90.0, 126.0);
uniform float radius = 5.0;
// How much the foil shines (0: not at all; it fades in while the pointer is on the card).
uniform float foil = 0.0;
// The pointer on the card, 0..1 across and down.
uniform vec2 foil_at = vec2(0.5);
// A surge foil (1) or not (0).
uniform float surge = 0.0;
// A fracture foil (1) or not (0).
uniform float fracture = 0.0;
// A ripple foil (1) or not (0).
uniform float ripple = 0.0;
// A galaxy foil (1) or not (0).
uniform float galaxy = 0.0;
// A foil-etched card (1) or not (0).
uniform float etched = 0.0;
// Drawn in greys, darker (1), as a card the player doesn't have; or in color (0).
uniform float grey = 0.0;

vec3 hsl(float hue, float s, float l) {
	vec3 k = mod(vec3(0.0, 8.0, 4.0) + hue / 30.0, 12.0);
	float a = s * min(l, 1.0 - l);
	return l - a * clamp(min(k - 3.0, 9.0 - k), -1.0, 1.0);
}

vec3 color_dodge(vec3 base, vec3 blend) {
	return min(base / max(1.0 - blend, vec3(0.001)), vec3(1.0));
}

vec3 overlay(vec3 base, vec3 blend) {
	return mix(2.0 * base * blend, 1.0 - 2.0 * (1.0 - base) * (1.0 - blend), step(0.5, base));
}

float hash2(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float vnoise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = p - i;
	f = f * f * (3.0 - 2.0 * f);
	float a = hash2(i), b = hash2(i + vec2(1.0, 0.0)), c = hash2(i + vec2(0.0, 1.0)), d = hash2(i + vec2(1.0, 1.0));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float fbm(vec2 p, int octaves) {
	float sum = 0.0, amp = 0.5;
	for (int i = 0; i < octaves; i++) {
		sum += amp * vnoise(p);
		p = p * 2.03 + vec2(17.1, 5.3);
		amp *= 0.5;
	}
	return sum;
}

// One family of streaks across the foil: smooth bands of a warped wave fading softly into the silver, their width and presence
// varying along them.
float streaks(vec2 along_across, float warp, float freq, float turn, float seed) {
	float c = cos(turn), s = sin(turn);
	vec2 q = vec2(along_across.x * c - along_across.y * s, along_across.x * s + along_across.y * c);
	float f = sin(q.y * freq + warp) * 0.5 + 0.5;
	float th = 0.25 + 0.65 * fbm(q * vec2(5.0, 4.0) + vec2(4.0 + seed, 8.0), 2);
	float on = smoothstep(0.3, 0.65, fbm(q * vec2(4.5, 7.0) + vec2(9.0 + seed, 2.0), 3));
	return smoothstep(th - 0.3, th + 0.55, f) * on;
}

vec2 hash22(vec2 p) {
	return fract(sin(vec2(dot(p, vec2(127.1, 311.7)), dot(p, vec2(269.5, 183.3)))) * 43758.5453);
}

// One layer of foil chips: a lattice of triangles turned by `turn`, each shrunk by its own amount so the silver shows between
// them. Returns the chip's identity (x, y) and how much of it covers p (z, 0 in the gaps).
vec3 chips(vec2 p, float turn, float seed) {
	float c = cos(turn), s = sin(turn);
	vec2 q = vec2(p.x * c - p.y * s, p.x * s + p.y * c);
	// A skewed lattice: each cell holds two triangles.
	vec2 g = vec2(q.x - q.y * 0.57735, q.y * 1.1547);
	vec2 cell = floor(g);
	vec2 f = g - cell;
	float upper = step(1.0, f.x + f.y);
	vec2 id = cell * 2.0 + vec2(upper, seed);
	// Distance to the triangle's nearest edge (barycentric), 1/3 at its middle.
	vec3 bary = upper > 0.5 ? vec3(1.0 - f.x, 1.0 - f.y, f.x + f.y - 1.0) : vec3(f.x, f.y, 1.0 - f.x - f.y);
	float inside = min(min(bary.x, bary.y), bary.z);
	float shrink = 0.03 + hash2(id + 17.0) * 0.17;
	float on = step(0.25, hash2(id + 5.0)) * smoothstep(shrink, shrink + 0.02, inside);
	return vec3(id, on);
}

// One size of a galaxy foil's lights: a round disc in some cells of a grid of `cell` card heights. Returns the disc's color as the card
// is held now (`tilt`) and how much of it shows: blue as it starts to light, through green and yellow to red, then only a pale ghost.
// `middle` is the disc's middle, where the caller looks at the ink that may cover it.
vec4 lights(vec2 pos, float cell, float size, float share, vec2 tilt, float soft, float seed, out vec2 middle) {
	vec2 id = floor(pos / cell);
	middle = pos;
	if (hash2(id + seed) > share) {
		return vec4(0.0);
	}
	float r = size * mix(0.75, 1.15, hash2(id + seed + 11.0));
	middle = (id + 0.5 + (hash22(id + seed + 3.7) - 0.5) * max(0.0, 1.0 - 4.4 * r / cell)) * cell;
	float d = length(pos - middle);
	float disc = 1.0 - smoothstep(r - soft, r + soft, d);
	float halo = exp(-d * d / (r * r * 2.0)) * 0.4 * (1.0 - smoothstep(r * 1.5, r * 2.2, d));
	float turn = hash2(id + seed + 21.0) * 6.2832;
	float at = fract(hash2(id + seed + 31.0) + dot(vec2(cos(turn), sin(turn)), tilt) * 0.9 + (pos.x + pos.y) * 0.2);
	float lit = smoothstep(0.0, 0.04, at) * smoothstep(0.3, 0.24, at);
	vec3 color = hsl(mix(250.0, 8.0, clamp(at / 0.28, 0.0, 1.0)), 1.0, 0.6);
	color = mix(color, vec3(1.0), (1.0 - smoothstep(0.0, r * 0.9, d)) * 0.5);
	float ghost = disc * 0.1 * (1.0 - lit);
	return vec4(mix(vec3(0.82, 0.86, 0.95), color, lit), max(max(disc, halo) * lit, ghost));
}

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
		tex.rgb = mix(tex.rgb, color_dodge(tex.rgb, rainbow), reach * 0.72 * foil * (1.0 - 0.75 * surge) * (1.0 - 0.8 * etched) * (1.0 - 0.84 * galaxy));
		// Glare: white, faint, reaching the farthest corner.
		float g = length((UV - foil_at) / (max(foil_at, 1.0 - foil_at) * 1.41421));
		float glare = g < 0.4 ? mix(0.18, 0.05, g / 0.4) : mix(0.05, 0.0, clamp((g - 0.4) / 0.28, 0.0, 1.0));
		tex.rgb = mix(tex.rgb, overlay(tex.rgb, vec3(1.0)), glare * foil);
	}
	if (surge > 0.0) {
		// The pattern in card heights, so it keeps its proportions; streaks rise at 58° to the right.
		vec2 pos = UV * vec2(rect_size.x / rect_size.y, 1.0);
		const float ANGLE = 1.0123;
		vec2 aa = vec2(pos.x * cos(ANGLE) - pos.y * sin(ANGLE), pos.x * sin(ANGLE) + pos.y * cos(ANGLE));
		float w = fbm(aa * 1.3, 4);
		float w2 = fbm(aa * vec2(3.5, 4.0) + vec2(3.0, 1.0), 3);
		float warp = w * 22.0 + w2 * 8.0;
		// Three families at different angles, so streaks cross and run into each other.
		float s1 = streaks(aa, warp, 80.0, 0.0, 0.0);
		float s2 = streaks(aa, warp, 60.0, 0.28, 13.0) * 0.85;
		float s3 = streaks(aa, warp, 55.0, -0.22, 29.0) * 0.85;
		float lum = clamp(0.45 + fbm(aa * 2.5 + vec2(1.0, 4.0), 3) * 1.1, 0.0, 1.3);
		float band = max(max(s1, s2), s3) * lum;
		// The rainbow runs down the card, bent by the streaks' flow; tilting (the pointer) and time turn it.
		float t = TIME * 0.03;
		float hue = fract(-pos.y * 0.9 + pos.x * 0.3 + w * 0.55 + w2 * 0.45 + 0.55 + (foil_at.x - foil_at.y) * 0.6 + t) * 360.0;
		vec3 rainbow = hsl(hue, 0.9, 0.55);
		float light = 0.35 + 0.65 * foil * clamp(1.2 - length(UV - foil_at) * 1.1, 0.25, 1.0);
		float m = clamp(band * 0.75, 0.0, 1.0) * light * surge;
		// The foil's color shows through the ink: light areas take the streak's color, dark ones get a colored sheen.
		vec3 tinted = clamp(tex.rgb * (0.35 + 1.0 * rainbow) + rainbow * 0.18, 0.0, 1.0);
		tex.rgb = mix(tex.rgb, tinted, m);
	}
	if (etched > 0.0) {
		// The picture box of the old frame (inset sides, upper half) stays matte; the frame around it is etched metal.
		float frame = 1.0 - step(0.075, UV.x) * step(UV.x, 0.925) * step(0.095, UV.y) * step(UV.y, 0.555);
		// A fine frosted grain, and a sheen that follows the pointer with a faint turning hue.
		float grain = hash2(floor(UV * rect_size * 2.0)) * 0.5 + hash2(floor(UV * rect_size * 0.7) + 7.0) * 0.5;
		float near = clamp(1.0 - length((UV - foil_at) / vec2(1.2, 0.9)), 0.0, 1.0);
		float light = (0.3 + 0.7 * foil) * (0.35 + 0.65 * near);
		vec3 silver = mix(vec3(0.82), hsl(fract(foil_at.x * 0.8 + UV.y * 0.3) * 360.0, 0.35, 0.78), 0.3);
		float m = frame * light * (0.22 + 0.18 * grain) * etched;
		tex.rgb = mix(tex.rgb, overlay(tex.rgb, silver), m * 1.6);
		tex.rgb += silver * m * 0.25 * smoothstep(0.35, 0.9, dot(tex.rgb, vec3(0.333)));
		tex.rgb = clamp(tex.rgb, 0.0, 1.0);
	}
	if (fracture > 0.0) {
		// Small chips, about 26 across the card, in two layers at different turns so they point every way.
		vec2 pos = UV * vec2(rect_size.x / rect_size.y, 1.0) * 19.0;
		vec3 a = chips(pos, 0.35, 0.0);
		vec3 b = chips(pos + vec2(3.7, 1.3), 1.4, 50.0);
		vec3 chip = a.z >= b.z ? a : b;
		vec2 id = chip.xy;
		// Each chip is a tiny mirror at its own tilt: the pointer lights the ones facing it; the colors sweep across the
		// card as a rainbow, each chip a little off it.
		vec2 tilt = (hash22(id) - 0.5) * 2.0;
		float facing = clamp(0.35 + 0.65 * dot(tilt, (foil_at - 0.5) * 2.4) + (hash2(id + 3.0) - 0.5) * 0.8, 0.0, 1.0);
		float hue = fract(UV.x * 0.55 + UV.y * 0.35 + (hash2(id + 9.0) - 0.5) * 0.35 + (foil_at.x - foil_at.y) * 0.5 + TIME * 0.02) * 360.0;
		vec3 rainbow = hsl(hue, 0.75, 0.6);
		float light = 0.4 + 0.6 * foil;
		// The silver between the chips: a faint even sheen.
		vec3 silver = clamp(tex.rgb * 0.85 + vec3(0.12), 0.0, 1.0);
		tex.rgb = mix(tex.rgb, silver, 0.25 * light * fracture);
		float m = chip.z * (0.15 + 0.55 * facing * facing) * light * fracture;
		vec3 tinted = clamp(tex.rgb * (0.45 + 0.8 * rainbow) + rainbow * 0.2 * facing, 0.0, 1.0);
		tex.rgb = mix(tex.rgb, tinted, m);
	}
	if (ripple > 0.0) {
		// Rings around three points, bent by a slow flow so they waver; each part of the card shows the nearest set.
		vec2 pos = UV * vec2(rect_size.x / rect_size.y, 1.0);
		vec2 bend = vec2(fbm(pos * 3.0, 3), fbm(pos * 3.0 + vec2(5.2, 1.3), 3)) * 0.09;
		float d1 = length(pos + bend - vec2(0.22, 0.2));
		float d2 = length(pos + bend - vec2(0.66, 0.58));
		float d3 = length(pos + bend - vec2(0.1, 0.95));
		// Each set's crests catch the light: thin, with a soft foot, fainter farther out.
		float c1 = smoothstep(-0.1, 1.0, sin(d1 * 80.0)) / (1.0 + d1 * 1.1);
		float c2 = smoothstep(-0.1, 1.0, sin(d2 * 80.0)) / (1.0 + d2 * 1.1);
		float c3 = smoothstep(-0.1, 1.0, sin(d3 * 80.0)) / (1.0 + d3 * 1.1);
		float n1 = smoothstep(0.12, -0.12, d1 - min(d2, d3)), n2 = smoothstep(0.12, -0.12, d2 - min(d1, d3)), n3 = smoothstep(0.12, -0.12, d3 - min(d1, d2));
		float crest = max(c1 * n1, max(c2 * n2, c3 * n3));
		float hue = fract(min(d1, min(d2, d3)) * 1.6 + UV.y * 0.35 + (foil_at.x - foil_at.y) * 0.6 + TIME * 0.02) * 360.0;
		vec3 rainbow = hsl(hue, 0.8, 0.62);
		float light = (0.35 + 0.65 * foil) * clamp(1.25 - length(UV - foil_at) * 0.9, 0.3, 1.0);
		vec3 tinted = clamp(tex.rgb * (0.45 + 0.9 * rainbow) + rainbow * 0.2, 0.0, 1.0);
		tex.rgb = mix(tex.rgb, tinted, crest * 0.85 * light * ripple);
	}
	if (galaxy > 0.0) {
		vec2 pos = UV * vec2(rect_size.x / rect_size.y, 1.0);
		float soft = max(0.0012, 0.6 / rect_size.y);
		vec2 tilt = (foil_at - 0.5) + vec2(sin(TIME * 0.21), cos(TIME * 0.17)) * 0.1;
		// The foil shows through the ink where it's light; black ink covers it.
		float ink = smoothstep(0.22, 0.6, max(print.r, max(print.g, print.b)));
		float light = (0.6 + 0.4 * foil) * galaxy * ink;
		// A silver sheen under the ink, brightest near the pointer.
		tex.rgb = mix(tex.rgb, overlay(tex.rgb, vec3(0.72, 0.74, 0.8)), 0.35 * light * clamp(1.1 - length(UV - foil_at) * 1.4, 0.0, 1.0));
		// Star dust: white specks with a hint of color gathered in swirling clouds, each catching the light on its own.
		vec2 swirl = pos + vec2(fbm(pos * 3.0, 2), fbm(pos * 3.0 + 7.0, 2)) * 0.25;
		float cloud = smoothstep(0.5, 0.75, fbm(swirl * 5.5 + vec2(3.0, 9.0), 3) + 0.1);
		for (int i = 0; i < 2; i++) {
			float cell = i == 0 ? 0.0135 : 0.0085;
			vec2 q = pos + float(i) * vec2(0.0043, 0.0071);
			vec2 id = floor(q / cell) + float(i) * 71.0;
			vec2 middle = 0.5 + (hash22(id) - 0.5) * 0.6;
			float speck = 1.0 - smoothstep(0.08, 0.17 + soft / cell, length(fract(q / cell) - middle));
			float turn = hash2(id + 5.0) * 6.2832;
			float wink = pow(0.5 + 0.5 * cos(6.2832 * (hash2(id + 8.0) + dot(vec2(cos(turn), sin(turn)), tilt) * 1.6)), 4.0);
			vec3 color = mix(vec3(1.0), hsl(hash2(id + 13.0) * 360.0, 1.0, 0.7), 0.3);
			tex.rgb = mix(tex.rgb, color, speck * wink * step(hash2(id + 2.0), 0.03 + 0.75 * cloud) * 0.85 * light);
		}
		// The lights, small ones first. The ink over a light is the print's average around its middle, so that letters don't cut it up.
		vec2 to_uv = vec2(rect_size.y / rect_size.x, 1.0);
		vec2 shifts[3] = {vec2(0.017, 0.011), vec2(0.031, 0.052), vec2(0.0)};
		vec4 sizes[3] = {vec4(0.045, 0.0042, 0.35, 90.0), vec4(0.08, 0.0085, 0.4, 50.0), vec4(0.135, 0.0145, 0.6, 0.0)};
		for (int i = 0; i < 3; i++) {
			vec2 middle;
			vec4 disc = lights(pos + shifts[i], sizes[i].x, sizes[i].y, sizes[i].z, tilt, soft, sizes[i].w, middle);
			if (disc.a <= 0.0) {
				continue;
			}
			float bright = 0.0;
			for (int j = 0; j < 8; j++) {
				float a = float(j) * 0.7854;
				vec3 near = texture(TEXTURE, clamp((middle - shifts[i] + vec2(cos(a), sin(a)) * sizes[i].y * (j % 2 == 0 ? 0.5 : 1.0)) * to_uv, 0.0, 1.0)).rgb;
				bright += max(near.r, max(near.g, near.b)) / 8.0;
			}
			// Letters stay readable through a light.
			float letter = smoothstep(0.25, 0.5, abs(max(print.r, max(print.g, print.b)) - bright)) * 0.75;
			tex.rgb = mix(tex.rgb, disc.rgb, disc.a * (1.0 - letter) * smoothstep(0.18, 0.45, bright) * (0.6 + 0.4 * foil) * galaxy);
		}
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
