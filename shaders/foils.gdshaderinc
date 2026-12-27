// SPDX-License-Identifier: AGPL-3.0-or-later
// The special foils of a card's picture, one function each: what the foil paper and its printing add to the card as it's held now.
// They were drawn after photos and videos of real cards; docs/engine-map.md tells how each one looks. In all of them `color` is the
// picture so far, `print` the picture as printed, `uv` the place on the card, `size` its size on screen, `shine` how much it shines
// (the pointer is on it) and `at` the pointer on the card: moving it is tilting the card.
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

float luma(vec3 c) {
	return dot(c, vec3(0.299, 0.587, 0.114));
}

float top(vec3 c) {
	return max(c.r, max(c.g, c.b));
}

float saturation(vec3 c) {
	float m = top(c);
	return m <= 0.001 ? 0.0 : (m - min(c.r, min(c.g, c.b))) / m;
}

// The color's hue, 0..1.
float hue_of(vec3 c) {
	float m = top(c), d = m - min(c.r, min(c.g, c.b));
	if (d < 0.001) {
		return 0.0;
	}
	float h = m == c.r ? (c.g - c.b) / d : m == c.g ? 2.0 + (c.b - c.r) / d : 4.0 + (c.r - c.g) / d;
	return fract(h / 6.0);
}

// How gold the print is there: 0 no, 1 yes.
float golden(vec3 c) {
	float h = hue_of(c);
	return smoothstep(0.06, 0.09, h) * smoothstep(0.18, 0.15, h) * smoothstep(0.25, 0.45, saturation(c)) * smoothstep(0.2, 0.45, top(c));
}

// How the card is held: the pointer, and a slow drift so it's never still.
vec2 held(vec2 at, float time) {
	return (at - 0.5) + vec2(sin(time * 0.21), cos(time * 0.17)) * 0.1;
}

// The pointer's light on the card, 1 under it.
float near_light(vec2 uv, vec2 at, float reach) {
	return clamp(1.0 - length(uv - at) / reach, 0.0, 1.0);
}

// Ink lets the foil through where it's light; black covers it.
float through(vec3 print) {
	return smoothstep(0.12, 0.55, top(print));
}

vec3 screen(vec3 base, vec3 light) {
	return 1.0 - (1.0 - base) * (1.0 - clamp(light, 0.0, 1.0));
}

// The picture tinted by a foil's color, as light coming through the ink.
vec3 tint(vec3 color, vec3 light) {
	return clamp(color * (0.45 + 0.9 * light) + light * 0.2, 0.0, 1.0);
}

// The nearest and second nearest of points scattered one per cell: distances (x, y) and the nearest's cell (z, w).
vec4 cells(vec2 p, float jitter) {
	vec2 i = floor(p), f = p - i;
	vec4 best = vec4(9.0, 9.0, 0.0, 0.0);
	for (int y = -1; y <= 1; y++) {
		for (int x = -1; x <= 1; x++) {
			vec2 g = vec2(float(x), float(y));
			float d = length(g + 0.5 + (hash22(i + g) - 0.5) * jitter - f);
			if (d < best.x) {
				best = vec4(d, best.x, i + g);
			} else if (d < best.y) {
				best.y = d;
			}
		}
	}
	return best;
}

// Surge: the pattern of its foil paper: long, smooth diagonal streaks rising to the right in three families at slightly different
// angles that cross and run into each other, fading softly into the silver, and a rainbow running down the card.
vec3 surge_foil(vec3 color, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	// The pattern in card heights, so it keeps its proportions; streaks rise at 58° to the right.
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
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
	float t = time * 0.03;
	float hue = fract(-pos.y * 0.9 + pos.x * 0.3 + w * 0.55 + w2 * 0.45 + 0.55 + (at.x - at.y) * 0.6 + t) * 360.0;
	vec3 rainbow = hsl(hue, 0.9, 0.55);
	float light = 0.35 + 0.65 * shine * clamp(1.2 - length(uv - at) * 1.1, 0.25, 1.0);
	float m = clamp(band * 0.75, 0.0, 1.0) * light;
	// The foil's color shows through the ink: light areas take the streak's color, dark ones get a colored sheen.
	vec3 tinted = clamp(color * (0.35 + 1.0 * rainbow) + rainbow * 0.18, 0.0, 1.0);
	color = mix(color, tinted, m);
	return color;
}

// Foil-etched: it shines on its frame and not its picture: a soft, frosted silver with a fine grain and only a faint rainbow.
vec3 etched_foil(vec3 color, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	// The picture box of the old frame (inset sides, upper half) stays matte; the frame around it is etched metal.
	float frame = 1.0 - step(0.075, uv.x) * step(uv.x, 0.925) * step(0.095, uv.y) * step(uv.y, 0.555);
	// A fine frosted grain, and a sheen that follows the pointer with a faint turning hue.
	float grain = hash2(floor(uv * size * 2.0)) * 0.5 + hash2(floor(uv * size * 0.7) + 7.0) * 0.5;
	float near = clamp(1.0 - length((uv - at) / vec2(1.2, 0.9)), 0.0, 1.0);
	float light = (0.3 + 0.7 * shine) * (0.35 + 0.65 * near);
	vec3 silver = mix(vec3(0.82), hsl(fract(at.x * 0.8 + uv.y * 0.3) * 360.0, 0.35, 0.78), 0.3);
	float m = frame * light * (0.22 + 0.18 * grain);
	color = mix(color, overlay(color, silver), m * 1.6);
	color += silver * m * 0.25 * smoothstep(0.35, 0.9, dot(color, vec3(0.333)));
	color = clamp(color, 0.0, 1.0);
	return color;
}

// Fracture: a holographic glitter of small triangular chips pointing every way over silver: each chip is a tiny mirror with its own
// tilt and a color a little off the rainbow that sweeps across the card.
vec3 fracture_foil(vec3 color, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	// Small chips, about 26 across the card, in two layers at different turns so they point every way.
	vec2 pos = uv * vec2(size.x / size.y, 1.0) * 19.0;
	vec3 a = chips(pos, 0.35, 0.0);
	vec3 b = chips(pos + vec2(3.7, 1.3), 1.4, 50.0);
	vec3 chip = a.z >= b.z ? a : b;
	vec2 id = chip.xy;
	// Each chip is a tiny mirror at its own tilt: the pointer lights the ones facing it; the colors sweep across the
	// card as a rainbow, each chip a little off it.
	vec2 tilt = (hash22(id) - 0.5) * 2.0;
	float facing = clamp(0.35 + 0.65 * dot(tilt, (at - 0.5) * 2.4) + (hash2(id + 3.0) - 0.5) * 0.8, 0.0, 1.0);
	float hue = fract(uv.x * 0.55 + uv.y * 0.35 + (hash2(id + 9.0) - 0.5) * 0.35 + (at.x - at.y) * 0.5 + time * 0.02) * 360.0;
	vec3 rainbow = hsl(hue, 0.75, 0.6);
	float light = 0.4 + 0.6 * shine;
	// The silver between the chips: a faint even sheen.
	vec3 silver = clamp(color * 0.85 + vec3(0.12), 0.0, 1.0);
	color = mix(color, silver, 0.25 * light);
	float m = chip.z * (0.15 + 0.55 * facing * facing) * light;
	vec3 tinted = clamp(color * (0.45 + 0.8 * rainbow) + rainbow * 0.2 * facing, 0.0, 1.0);
	color = mix(color, tinted, m);
	return color;
}

// Ripple: soft wavy rings that spread from a few points, like ripples on a pool, each ring a halo with its own turn of the rainbow.
vec3 ripple_foil(vec3 color, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	// Rings around three points, bent by a slow flow so they waver; each part of the card shows the nearest set.
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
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
	float hue = fract(min(d1, min(d2, d3)) * 1.6 + uv.y * 0.35 + (at.x - at.y) * 0.6 + time * 0.02) * 360.0;
	vec3 rainbow = hsl(hue, 0.8, 0.62);
	float light = (0.35 + 0.65 * shine) * clamp(1.25 - length(uv - at) * 0.9, 0.3, 1.0);
	vec3 tinted = clamp(color * (0.45 + 0.9 * rainbow) + rainbow * 0.2, 0.0, 1.0);
	color = mix(color, tinted, crest * 0.85 * light);
	return color;
}

// One size of a galaxy foil's lights: a figure in some cells of a grid of `cell` card heights. Most are round, others diamonds, four-pointed
// stars or bursts. Returns its color as the card is held now (`tilt`) and how much of it shows: blue as it starts to light, through
// green and yellow to red, then only a pale ghost. `middle` is where the caller looks at the ink that may cover it.
vec4 lights(vec2 pos, float cell, float size, float share, float round_share, vec2 tilt, float soft, float seed, out vec2 middle) {
	vec2 id = floor(pos / cell);
	middle = pos;
	if (hash2(id + seed) > share) {
		return vec4(0.0);
	}
	float r = size * mix(0.75, 1.15, hash2(id + seed + 11.0));
	middle = (id + 0.5 + (hash22(id + seed + 3.7) - 0.5) * max(0.0, 1.0 - 4.4 * r / cell)) * cell;
	vec2 p = pos - middle;
	float lean = hash2(id + seed + 41.0) * 1.2;
	p = vec2(p.x * cos(lean) - p.y * sin(lean), p.x * sin(lean) + p.y * cos(lean));
	float d = length(p), kind = hash2(id + seed + 51.0);
	float edge = d - r;
	if (kind > round_share) {
		float k = (kind - round_share) / (1.0 - round_share);
		if (k < 0.36) {
			edge = (abs(p.x) + abs(p.y) - r * 1.2) * 0.707;
		} else if (k < 0.72) {
			// A four-pointed star: thin arms from a small middle.
			vec2 a = abs(p) / (r * 1.7);
			edge = (pow(pow(a.x, 0.55) + pow(a.y, 0.55), 1.8) - 1.0) * r * 0.7;
		} else {
			edge = d - r * (0.85 + 0.3 * cos(atan(p.y, p.x) * 8.0));
		}
	}
	float figure = 1.0 - smoothstep(-soft, soft, edge);
	float halo = exp(-d * d / (r * r * 2.0)) * 0.4 * (1.0 - smoothstep(r * 1.5, r * 2.2, d));
	float turn = hash2(id + seed + 21.0) * 6.2832;
	float at = fract(hash2(id + seed + 31.0) + dot(vec2(cos(turn), sin(turn)), tilt) * 0.9 + (pos.x + pos.y) * 0.2);
	float lit = smoothstep(0.0, 0.04, at) * smoothstep(0.36, 0.3, at);
	// The color runs across a big one.
	vec3 color = hsl(mix(250.0, 8.0, clamp((at + p.y * 4.0) / 0.34, 0.0, 1.0)), 1.0, 0.6);
	color = mix(color, vec3(1.0), (1.0 - smoothstep(0.0, r * 0.9, d)) * 0.4);
	float ghost = figure * 0.14 * (1.0 - lit);
	return vec4(mix(vec3(0.82, 0.86, 0.95), color, lit), max(max(figure, halo) * lit, ghost));
}

// Galaxy: small figures (round lights, diamonds, stars) and star dust in the foil. Each is a tiny grating of its own: it lights up in one
// pure color, runs through the rainbow as the card turns and goes out; dark ink hides them.
vec3 galaxy_foil(sampler2D card, vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
	float soft = max(0.0009, 0.6 / size.y);
	vec2 tilt = held(at, time);
	float light = (0.6 + 0.4 * shine) * smoothstep(0.16, 0.5, top(print));
	color = mix(color, overlay(color, vec3(0.72, 0.74, 0.8)), 0.35 * light * near_light(uv, at, 0.8));
	// Star dust all over, thicker in a few clusters; each speck catches the light on its own, white or in a color.
	float cluster = 0.0;
	for (int i = 0; i < 5; i++) {
		vec2 c = hash22(vec2(float(i), 4.0)) * vec2(size.x / size.y, 1.0);
		cluster = max(cluster, exp(-dot(pos - c, pos - c) / (0.0011 + 0.0022 * hash2(vec2(float(i), 9.0)))));
	}
	for (int i = 0; i < 3; i++) {
		float cell = i == 0 ? 0.0135 : i == 1 ? 0.0095 : 0.0065;
		vec2 q = pos + float(i) * vec2(0.0043, 0.0071);
		vec2 id = floor(q / cell) + float(i) * 71.0;
		vec2 middle = 0.5 + (hash22(id) - 0.5) * 0.6;
		float speck = 1.0 - smoothstep(0.08, 0.17 + soft / cell, length(fract(q / cell) - middle));
		float turn = hash2(id + 5.0) * 6.2832;
		float wink = pow(0.5 + 0.5 * cos(6.2832 * (hash2(id + 8.0) + dot(vec2(cos(turn), sin(turn)), tilt) * 1.6)), 3.0);
		vec3 dust = mix(vec3(1.0), hsl(hash2(id + 13.0) * 360.0, 1.0, 0.7), step(0.6, hash2(id + 17.0)) * 0.7);
		color = mix(color, dust, speck * wink * step(hash2(id + 2.0), 0.26 + 0.7 * cluster) * 0.9 * light);
	}
	// The figures, small ones first. The ink over one is the print's average around its middle, so that letters don't cut it up.
	vec2 to_uv = vec2(size.y / size.x, 1.0);
	vec2 shifts[3] = {vec2(0.017, 0.011), vec2(0.031, 0.052), vec2(0.0)};
	vec4 sizes[3] = {vec4(0.05, 0.0052, 0.4, 90.0), vec4(0.085, 0.0088, 0.45, 50.0), vec4(0.15, 0.0145, 0.6, 0.0)};
	for (int i = 0; i < 3; i++) {
		vec2 middle;
		vec4 figure = lights(pos + shifts[i], sizes[i].x, sizes[i].y, sizes[i].z, i == 2 ? 0.85 : i == 1 ? 0.35 : 0.2, tilt, soft, sizes[i].w, middle);
		if (figure.a <= 0.0) {
			continue;
		}
		float bright = 0.0;
		for (int j = 0; j < 8; j++) {
			float a = float(j) * 0.7854;
			bright += top(texture(card, clamp((middle - shifts[i] + vec2(cos(a), sin(a)) * sizes[i].y * (j % 2 == 0 ? 0.5 : 1.0)) * to_uv, 0.0, 1.0)).rgb) / 8.0;
		}
		// Letters stay readable through a light.
		float letter = smoothstep(0.25, 0.5, abs(top(print) - bright)) * 0.75;
		color = mix(color, figure.rgb, figure.a * (1.0 - letter) * smoothstep(0.14, 0.4, bright) * (0.6 + 0.4 * shine));
	}
	return color;
}

// Halo: thin bright streaks that flow and swirl over the whole card like a liquid, frame and all, in long bands of color.
vec3 halo_foil(vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
	vec2 tilt = held(at, time);
	vec2 flow = vec2(fbm(pos * 2.2 + 3.0, 2), fbm(pos * 2.2 + 11.0, 2));
	float n = fbm(pos * vec2(1.5, 2.4) + flow * 2.3, 3);
	// The strands follow the flow's level lines; each swoosh is a bundle of them.
	float strands = pow(0.5 + 0.5 * sin(n * 210.0 + fbm(pos * 9.0, 2) * 5.0), 2.0);
	float bundle = pow(0.5 + 0.5 * sin(n * 24.0 + dot(tilt, vec2(5.0, 4.0))), 2.5);
	vec3 rainbow = hsl(fract(n * 2.4 + pos.y * 0.35 + (tilt.x - tilt.y) * 0.8) * 360.0, 0.85, 0.64);
	float light = (0.35 + 0.65 * shine) * (0.45 + 0.55 * near_light(uv, at, 1.1)) * (0.22 + 0.78 * through(print));
	float m = bundle * (0.3 + 0.7 * strands) * light;
	return screen(mix(color, tint(color, rainbow), m), rainbow * m * strands * 0.35);
}

// Confetti: a dense glitter of tiny round flakes, each flashing in its own bright color. Dazzle: the same with finer, square ones.
vec3 confetti_foil(vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time, bool square) {
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
	vec2 tilt = held(at, time);
	float light = (0.45 + 0.55 * shine) * (0.55 + 0.45 * near_light(uv, at, 1.0)) * smoothstep(0.08, 0.4, top(print));
	for (int i = 0; i < 2; i++) {
		float cell = square ? (i == 0 ? 0.0072 : 0.006) : (i == 0 ? 0.0105 : 0.0085);
		vec2 q = pos / cell + float(i) * vec2(0.37, 0.61);
		vec2 id = floor(q) + float(i) * 91.0;
		vec2 p = fract(q) - 0.5 - (hash22(id) - 0.5) * 0.35;
		float d = square ? max(abs(p.x), abs(p.y)) * 1.1 : length(p);
		float flake = 1.0 - smoothstep(0.3, 0.42, d);
		float turn = hash2(id + 5.0) * 6.2832;
		float flash = pow(0.5 + 0.5 * cos(6.2832 * (hash2(id + 8.0) + dot(vec2(cos(turn), sin(turn)), tilt) * 1.3)), 2.5);
		vec3 flake_color = hsl(fract(hash2(id + 13.0) * 0.75 + uv.y * 0.5 + tilt.x * 0.7) * 360.0, 1.0, 0.6);
		color = mix(color, mix(tint(color, flake_color), flake_color, 0.6), flake * flash * light);
	}
	return color;
}

// The five symbols of a mana foil, as a raised height: a ring with a sun, a drop, a skull, a flame or a tree in it. p: -1..1.
float symbol(vec2 p, int kind) {
	float d = length(p);
	float ring = 1.0 - smoothstep(0.05, 0.13, abs(d - 0.88));
	float s = 9.0;
	if (kind == 0) {
		float rays = 0.36 + 0.24 * pow(abs(cos(atan(p.y, p.x) * 4.0)), 1.6);
		s = d - rays;
		s = max(s, 0.24 - abs(d - 0.02)) ;
		s = min(s, d - 0.2);
	} else if (kind == 1) {
		vec2 q = p - vec2(0.0, 0.14);
		float w = q.y < 0.0 ? max(0.0, 0.4 * (1.0 + q.y / 0.72)) : 0.0;
		s = q.y < 0.0 ? abs(q.x) - 0.4 * pow(max(0.0, 1.0 + q.y / 0.72), 0.75) : length(q) - 0.4;
	} else if (kind == 2) {
		s = min(length((p + vec2(0.0, 0.1)) / vec2(1.1, 0.95)) - 0.45, max(abs(p.x) - 0.24, abs(p.y - 0.42) - 0.16));
		s = max(s, 0.14 - length(vec2(abs(p.x) - 0.2, p.y + 0.04)));
		s = max(s, 0.06 - length(p - vec2(0.0, 0.2)));
	} else if (kind == 3) {
		// A round flame with a tongue that curls to the left.
		float w = 0.42 * sqrt(clamp((p.y + 0.62) / 0.8, 0.0, 1.0));
		s = p.y < 0.18 ? abs(p.x + 0.16 * sin((p.y - 0.18) * 4.2)) - w * smoothstep(-0.64, 0.1, p.y) : length(p - vec2(0.0, 0.18)) - 0.42;
		s = max(s, 0.15 - length((p - vec2(0.05, 0.3)) / vec2(1.0, 1.4)));
	} else {
		// A wide crown on a trunk with spread roots.
		s = min(length((p + vec2(0.0, 0.3)) / vec2(1.25, 1.0)) - 0.28, min(length(p - vec2(0.33, -0.1)) - 0.21, length(p - vec2(-0.33, -0.1)) - 0.21));
		s = min(s, max(abs(p.x) - 0.1 - 0.3 * pow(smoothstep(0.25, 0.62, p.y), 2.0), abs(p.y - 0.26) - 0.36));
	}
	return max(ring, 1.0 - smoothstep(-0.03, 0.06, s));
}

float symbols(vec2 pos) {
	// Staggered rows, each symbol a little out of place.
	vec2 g = vec2(pos.x / 0.128, pos.y / 0.1);
	float row = floor(g.y);
	g.x += mod(row, 2.0) * 0.5;
	vec2 id = floor(g);
	vec2 p = (fract(g) - 0.5) * vec2(0.128, 0.1) - (hash22(id + 3.0) - 0.5) * vec2(0.03, 0.016);
	p /= 0.03;
	return length(p) > 1.05 ? 0.0 : symbol(p, int(hash2(id + 1.0) * 4.999));
}

// Mana: an ordinary foil with the five symbols stamped into it all over the card: they show where the light glances off.
vec3 mana_foil(vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
	float e = max(0.0016, 0.9 / size.y);
	float h = symbols(pos);
	vec2 slope = vec2(symbols(pos + vec2(e, 0.0)) - h, symbols(pos + vec2(0.0, e)) - h);
	vec2 tilt = held(at, time);
	vec2 to_light = normalize(vec2(-0.6, -0.8) + tilt * 1.6);
	float relief = dot(slope, -to_light);
	float glare = pow(near_light(uv, at, 1.1), 1.3);
	float light = (0.25 + 0.75 * shine) * (0.3 + 0.7 * glare);
	// Near the light the stamped faces stand out dark against the silver.
	color = mix(color, color * 0.72, h * light * 0.45 * (0.3 + 0.7 * through(print)));
	color = screen(color, vec3(0.9, 0.95, 1.0) * max(relief, 0.0) * light * 0.75);
	return color * (1.0 - max(-relief, 0.0) * light * 0.55);
}

// Dragonscale: a hide of long, uneven scales; the seams between them are silver and each scale has its own shine.
vec3 dragonscale_foil(vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
	vec2 tilt = held(at, time);
	vec2 bend = vec2(fbm(pos * 3.0, 2), fbm(pos * 3.0 + 9.0, 2)) - 0.4;
	vec2 q = vec2(pos.x + pos.y * 0.22, pos.y - pos.x * 0.1) + bend * 0.1;
	// Bigger scales to the left and in the middle.
	float scale = mix(1.0, 1.35, smoothstep(0.2, 0.7, pos.x));
	q *= vec2(23.0, 16.0) * scale;
	q.x += mod(floor(q.y), 2.0) * 0.5;
	vec4 c = cells(q, 0.45);
	float seam = 1.0 - smoothstep(0.1, 0.24, c.y - c.x);
	float facing = clamp(0.5 + dot(hash22(c.zw) - 0.5, tilt * 5.0) + (hash2(c.zw + 3.0) - 0.5) * 0.7, 0.0, 1.0);
	float light = (0.35 + 0.65 * shine) * (0.35 + 0.65 * near_light(uv, at, 0.95));
	// Straight columns of rainbow, as on an ordinary foil held to a lamp.
	float column = fract(uv.x * 1.7 + uv.y * 0.12 + tilt.x * 1.4);
	vec3 rainbow = hsl(column * 360.0, 0.9, 0.62);
	vec3 silver = mix(vec3(0.8, 0.86, 0.9), rainbow, 0.35);
	color = mix(color, tint(color, rainbow), smoothstep(0.5, 0.9, sin(column * 6.2832) * 0.5 + 0.5) * light * through(print) * 0.6);
	color = screen(color, silver * facing * facing * (1.0 - seam) * light * 0.28);
	color *= 1.0 - 0.25 * smoothstep(0.42, 0.24, c.y - c.x) * (1.0 - seam) * light;
	return mix(color, silver, seam * clamp(light * 0.85, 0.0, 0.8));
}

// The print's brightness around a point, smoothed.
float soft_luma(sampler2D card, vec2 uv, vec2 step_uv) {
	float sum = luma(texture(card, uv).rgb) * 2.0;
	for (int i = 0; i < 6; i++) {
		float a = float(i) * 1.0472;
		sum += luma(texture(card, uv + vec2(cos(a), sin(a)) * step_uv).rgb);
	}
	return sum / 8.0;
}

// Textured: fine lines raised on the picture, following its shapes; tilting the card makes the light run along them.
vec3 textured_foil(sampler2D card, vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
	vec2 tilt = held(at, time);
	vec2 reach = vec2(size.y / size.x, 1.0) * 0.011;
	float h = soft_luma(card, uv, reach);
	vec2 slope = vec2(soft_luma(card, uv + vec2(reach.x, 0.0), reach) - h, soft_luma(card, uv + vec2(0.0, reach.y), reach) - h);
	// Lines along the shapes' level curves, carried on by a slow flow where the picture is even.
	float phase = h * 22.0 + fbm(pos * 3.0, 3) * 40.0;
	float line = smoothstep(0.15, 0.95, 0.5 + 0.5 * sin(phase * 6.2832));
	float fine = 1.0 - smoothstep(0.28, 0.48, fwidth(phase));
	float turn = fbm(pos * 3.0 + 5.0, 2) * 9.0 + h * 7.0;
	float facing = pow(0.5 + 0.5 * cos(turn - dot(tilt, vec2(7.0, 6.0))), 2.0);
	float light = (0.4 + 0.6 * shine) * (0.4 + 0.6 * near_light(uv, at, 1.0)) * (0.3 + 0.7 * through(print));
	vec3 rainbow = hsl(fract(uv.y * 0.7 + h * 0.6 + (tilt.x - tilt.y) * 0.7) * 360.0, 0.7, 0.68);
	float relief = clamp(dot(slope, normalize(tilt + vec2(0.05, 0.08))) * 7.0, -1.0, 1.0);
	color = screen(color, mix(vec3(1.0), rainbow, 0.55) * line * fine * (0.25 + 0.75 * facing) * light * 0.95);
	color *= 1.0 - (1.0 - line) * fine * light * 0.32;
	return screen(color * (1.0 - max(-relief, 0.0) * 0.3 * light), rainbow * max(relief, 0.0) * 0.5 * light);
}

// Metal set over the card (a gold frame or a stamp): a bevel on its edges and a glint that sweeps across as the card turns.
vec3 raised_metal(sampler2D card, vec3 color, float metal, vec3 shade, vec2 uv, vec2 size, float shine, vec2 at, vec2 tilt) {
	vec2 e = 1.6 / size;
	vec2 slope = vec2(luma(texture(card, uv + vec2(e.x, 0.0)).rgb) - luma(texture(card, uv - vec2(e.x, 0.0)).rgb),
		luma(texture(card, uv + vec2(0.0, e.y)).rgb) - luma(texture(card, uv - vec2(0.0, e.y)).rgb));
	float bevel = dot(slope, normalize(tilt + vec2(-0.25, -0.35))) * 2.2;
	float sweep = pow(0.5 + 0.5 * cos((uv.x * 0.8 + uv.y * 1.3 - (tilt.x + tilt.y) * 1.8) * 6.2832), 6.0);
	float light = metal * (0.4 + 0.6 * shine);
	color = mix(color, clamp(color * 1.25 + shade * 0.12, 0.0, 1.0), light * 0.7);
	return screen(color * (1.0 - max(-bevel, 0.0) * light * 0.6), shade * (sweep * 0.65 + max(bevel, 0.0) * 0.8 + near_light(uv, at, 0.5) * 0.25) * light);
}

// Raised: an ordinary foil whose gold frame and stamps stand out of the card.
vec3 raised_foil(sampler2D card, vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	// The frame's gold, not the picture's.
	float inside = smoothstep(0.1, 0.16, uv.x) * smoothstep(0.9, 0.84, uv.x) * smoothstep(0.1, 0.15, uv.y) * smoothstep(0.56, 0.52, uv.y);
	return raised_metal(card, color, golden(print) * (1.0 - inside), vec3(1.0, 0.86, 0.5), uv, size, shine, at, held(at, time));
}

// Embossed: an ordinary foil with a round emblem in clear gloss over the picture (the print shows it faintly).
vec3 embossed_foil(sampler2D card, vec3 color, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	vec2 p = (uv - vec2(0.5, 0.45)) * vec2(size.x / size.y, 1.0);
	float d = length(p);
	vec2 tilt = held(at, time);
	const float R = 0.312;
	float inside = 1.0 - smoothstep(R, R + 0.004, d);
	vec2 to_light = normalize(vec2(-0.5, -0.7) + tilt * 1.8);
	// The rim: lit where it faces the light, on both of its edges.
	float rim = exp(-pow((d - R) / 0.004, 2.0)) - exp(-pow((d - R + 0.022) / 0.004, 2.0)) * 0.8;
	float edge = rim * dot(p / max(d, 0.001), to_light);
	vec2 e = 2.0 / size;
	vec2 slope = vec2(luma(texture(card, uv + vec2(e.x, 0.0)).rgb) - luma(texture(card, uv - vec2(e.x, 0.0)).rgb),
		luma(texture(card, uv + vec2(0.0, e.y)).rgb) - luma(texture(card, uv - vec2(0.0, e.y)).rgb));
	float relief = dot(slope, to_light) * 0.6 * inside;
	float gloss = pow(0.5 + 0.5 * cos((p.x * 1.6 + p.y * 2.4 - dot(tilt, vec2(1.6, 1.8))) * 6.2832), 10.0) * inside;
	float light = 0.35 + 0.65 * shine;
	color = screen(color, vec3(0.95, 0.98, 1.0) * (max(edge, 0.0) * 0.7 + max(relief, 0.0) * 0.6 + gloss * 0.22) * light);
	return color * (1.0 - (max(-edge, 0.0) * 0.5 + max(-relief, 0.0) * 0.4) * light);
}

// Rainbow: broad, clean bands of vivid color. Double rainbow: two sets of narrower ones that cross, brighter still.
vec3 rainbow_foil(vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time, bool twice) {
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
	vec2 tilt = held(at, time);
	float light = (0.4 + 0.6 * shine) * (0.55 + 0.45 * near_light(uv, at, 1.1)) * (0.15 + 0.85 * through(print));
	vec3 one = hsl(fract(dot(pos, vec2(0.75, 0.95)) + dot(tilt, vec2(1.0, -0.8))) * 360.0, 0.95, 0.6);
	if (!twice) {
		return mix(color, tint(color, one), light * 0.62);
	}
	float across = fract(dot(pos, vec2(-1.7, 1.25)) - dot(tilt, vec2(1.7, 0.9)));
	vec3 two = hsl(across * 360.0, 1.0, 0.6);
	color = mix(color, clamp(color * (0.3 + 1.15 * one) + one * 0.22, 0.0, 1.0), light * 0.85);
	return screen(color, two * pow(0.5 + 0.5 * cos((across - 0.5) * 6.2832), 4.0) * light * 0.7);
}

// Neon ink: an ordinary foil printed over with a flat fluorescent ink, which glows and hides the foil under it.
vec3 neon_foil(sampler2D card, vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	float ink = smoothstep(0.62, 0.8, saturation(print)) * smoothstep(0.62, 0.82, top(print));
	vec3 bloom = vec3(0.0);
	for (int i = 0; i < 12; i++) {
		float a = float(i) * 2.39996, r = 0.004 + 0.0016 * float(i);
		vec3 c = texture(card, uv + vec2(cos(a) * size.y / size.x, sin(a)) * r).rgb;
		bloom += c * smoothstep(0.62, 0.8, saturation(c)) * smoothstep(0.62, 0.82, top(c)) / 12.0;
	}
	float glow = (0.4 + 0.6 * shine) * (0.8 + 0.2 * sin(time * 1.3));
	vec3 neon = clamp(mix(vec3(luma(print)), print, 1.25) * 1.12, 0.0, 1.0);
	color = mix(color, neon, ink * 0.95);
	return screen(color, bloom * glow * 0.42 * (1.0 - ink * 0.6));
}

// Invisible ink: notes written on the paper that only show when the light glances off them.
vec3 invisible_foil(sampler2D card, vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	// The paper around the point: the average of its light neighbors (not letters nor lines).
	vec3 paper = vec3(0.0);
	float count = 0.0;
	for (int i = 0; i < 16; i++) {
		float a = float(i) * 2.39996, r = 0.006 + 0.0014 * float(i);
		vec3 c = texture(card, uv + vec2(cos(a) * size.y / size.x, sin(a)) * r).rgb;
		float w = smoothstep(0.55, 0.72, luma(c)) * smoothstep(0.4, 0.2, saturation(c));
		paper += c * w;
		count += w;
	}
	paper /= max(count, 0.001);
	float sheet = smoothstep(7.0, 11.0, count) * smoothstep(0.55, 0.7, luma(print));
	float note = sheet * smoothstep(0.025, 0.065, luma(print) - luma(paper));
	vec2 tilt = held(at, time);
	float glance = pow(near_light(uv, at, 0.75), 0.7) * clamp(shine * 2.2, 0.0, 1.0);
	vec3 rainbow = hsl(fract(uv.x * 0.9 + uv.y * 0.6 + tilt.x) * 360.0, 0.75, 0.6);
	color = mix(color, min(color, paper), note * (1.0 - glance));
	return mix(color, mix(color * 0.45, rainbow * 0.85, 0.7), note * glance);
}

// Facet: only the shards of glass in the picture are foil: faces that flash one by one, with rainbow along their edges.
float shard(vec3 c) {
	float h = hue_of(c);
	return smoothstep(0.45, 0.49, h) * smoothstep(0.66, 0.62, h) * smoothstep(0.18, 0.35, saturation(c)) * smoothstep(0.12, 0.35, top(c));
}

vec3 facet_foil(sampler2D card, vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
	vec2 tilt = held(at, time);
	float glass = shard(print) * 2.0;
	for (int i = 0; i < 10; i++) {
		float a = float(i) * 2.39996, r = 0.003 + 0.0013 * float(i);
		glass += shard(texture(card, uv + vec2(cos(a) * size.y / size.x, sin(a)) * r).rgb);
	}
	glass /= 12.0;
	float in_glass = smoothstep(0.35, 0.6, glass);
	float edge = smoothstep(0.12, 0.34, glass) * smoothstep(0.62, 0.4, glass);
	vec4 c = cells(vec2(pos.x + pos.y * 0.5, pos.y - pos.x * 0.35) * vec2(11.0, 7.0), 0.95);
	vec2 face = hash22(c.zw + 2.0) - 0.5;
	// Each face is a plane: brighter toward one side, and lit only at its own angle.
	float facing = pow(clamp(0.5 + 0.5 * cos((hash2(c.zw + 7.0) + dot(face, tilt) * 3.2 + dot(face, pos) * 2.5) * 6.2832), 0.0, 1.0), 2.5);
	float crease = 1.0 - smoothstep(0.0, 0.035, c.y - c.x);
	float light = 0.4 + 0.6 * shine;
	vec3 ice = mix(vec3(0.35, 0.55, 1.0), vec3(0.85, 0.95, 1.0), facing);
	color = mix(color, screen(color * 0.8, ice * facing * 0.95), in_glass * light);
	color = mix(color, color * 0.62, in_glass * light * (1.0 - smoothstep(0.0, 0.35, facing)));
	color = screen(color, vec3(0.8, 0.9, 1.0) * crease * in_glass * light * 0.35);
	vec3 rainbow = hsl(fract(pos.x * 2.2 + pos.y * 3.1 + (tilt.x - tilt.y) * 1.5) * 360.0, 1.0, 0.62);
	return mix(color, rainbow, edge * light * 0.6);
}

// Silver scroll: no rainbow; a fine silver grain all over the picture, like brushed sand, and a polished silver frame.
vec3 silver_foil(vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
	vec2 tilt = held(at, time);
	vec2 id = floor(pos * 420.0);
	float turn = hash2(id + 5.0) * 6.2832;
	float grain = pow(0.5 + 0.5 * cos(6.2832 * (hash2(id + 8.0) + dot(vec2(cos(turn), sin(turn)), tilt) * 1.2)), 3.0);
	float light = (0.4 + 0.6 * shine) * (0.2 + 0.8 * near_light(uv, at, 0.85)) * (0.25 + 0.75 * through(print));
	float frame = 1.0 - smoothstep(0.12, 0.3, saturation(print));
	float sweep = pow(0.5 + 0.5 * cos((pos.x * 1.1 + pos.y * 1.5 - (tilt.x + tilt.y) * 1.6) * 6.2832), 4.0);
	vec3 silver = vec3(0.93, 0.96, 1.0);
	color = mix(color, overlay(color, silver * 0.85), light * 0.4);
	return screen(color, silver * (grain * 0.5 + sweep * frame * 0.3) * light);
}

// Gleaming gold: the gold parts are gold leaf: a coarse, hammered grain with warm light rolling over it.
vec3 gold_foil(vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
	vec2 tilt = held(at, time);
	float metal = golden(print);
	float dents = fbm(pos * 60.0, 2) + fbm(pos * 7.0, 2) * 0.8;
	float roll = pow(0.5 + 0.5 * cos((dents * 0.9 + pos.x * 0.7 + pos.y * 0.9 - (tilt.x + tilt.y) * 2.0) * 6.2832), 3.0);
	vec2 id = floor(pos * 260.0);
	float spark = step(0.9, hash2(id)) * pow(0.5 + 0.5 * cos(6.2832 * (hash2(id + 8.0) + dot(hash22(id) - 0.5, tilt) * 3.0)), 8.0);
	float light = (0.45 + 0.55 * shine) * (0.45 + 0.55 * near_light(uv, at, 1.0));
	color = mix(color, color * vec3(1.12, 1.0, 0.78), metal * 0.4);
	color = screen(color, vec3(1.0, 0.82, 0.42) * roll * metal * light * 0.6);
	return screen(color, vec3(1.0, 0.95, 0.75) * spark * metal * light);
}

// Cosmic: the gem and the glowing gas are broken crystal: small sharp splinters in bands of rainbow; the frame is gold.
vec3 cosmic_foil(sampler2D card, vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	vec2 pos = uv * vec2(size.x / size.y, 1.0);
	vec2 tilt = held(at, time);
	float inside = step(0.13, uv.y) * step(uv.y, 0.8);
	float glow = smoothstep(0.3, 0.75, top(print)) * inside;
	// The gem, in the middle of the picture.
	float gem = 1.0 - smoothstep(0.85, 1.05, length((uv - vec2(0.5, 0.45)) / vec2(0.25, 0.25)));
	vec2 bend = pos + vec2(fbm(pos * 7.0, 2), fbm(pos * 7.0 + 5.0, 2)) * 0.05;
	vec4 one = cells(vec2(bend.x * 0.8 - bend.y * 0.6, bend.x * 0.6 + bend.y * 0.8) * vec2(80.0, 30.0), 0.95);
	vec4 two = cells(vec2(bend.x * 0.75 + bend.y * 0.66, bend.y * 0.75 - bend.x * 0.66) * vec2(70.0, 34.0) + 40.0, 0.95);
	float f1 = pow(0.5 + 0.5 * cos((hash2(one.zw + 7.0) + dot(hash22(one.zw) - 0.5, tilt) * 3.0) * 6.2832), 2.0);
	float f2 = pow(0.5 + 0.5 * cos((hash2(two.zw + 7.0) + dot(hash22(two.zw) - 0.5, tilt) * 3.0) * 6.2832), 2.0);
	vec2 splinter = f1 > f2 ? one.zw : two.zw;
	float facing = max(f1, f2);
	vec3 rainbow = hsl(fract(0.82 - uv.y * 1.7 + tilt.y * 1.1 + tilt.x * 0.6 + (hash2(splinter + 4.0) - 0.5) * 0.1) * 360.0, 1.0, 0.58);
	float light = (0.4 + 0.6 * shine) * (0.6 + 0.4 * near_light(uv, at, 1.0));
	color = mix(color, screen(tint(color, rainbow), rainbow * facing * 0.7), max(gem, glow * 0.5) * (0.4 + 0.6 * facing) * light);
	// A few stars in the dark.
	vec2 id = floor(pos / 0.022);
	float star = 1.0 - smoothstep(0.03, 0.09, length(fract(pos / 0.022) - 0.5 - (hash22(id) - 0.5) * 0.6));
	color = screen(color, vec3(0.9, 0.95, 1.0) * star * step(0.88, hash2(id + 1.0)) * inside * (1.0 - gem) * pow(0.5 + 0.5 * cos((hash2(id + 6.0) + tilt.x * 2.0) * 6.2832), 3.0) * light);
	return raised_metal(card, color, golden(print) * (1.0 - inside), vec3(1.0, 0.86, 0.5), uv, size, shine, at, tilt);
}

// Singularity: rings brushed around the black hole, with spokes of cold color that wheel around it as the card turns.
vec3 singularity_foil(vec3 color, vec3 print, vec2 uv, vec2 size, float shine, vec2 at, float time) {
	vec2 p = (uv - vec2(0.5, 0.425)) * vec2(size.x / size.y, 1.0);
	vec2 tilt = held(at, time);
	float r = length(p), a = atan(p.y, p.x);
	// Rings a little out of round, as the picture's.
	float ring = r + 0.012 * sin(a * 2.0 + 1.0);
	float brushed = vnoise(vec2(ring * 210.0, a * 1.3)) * 0.6 + vnoise(vec2(ring * 70.0, a * 0.8 + 4.0)) * 0.4;
	float wheel = a * 2.0 + r * 5.0 - dot(tilt, vec2(6.0, 5.0));
	float spokes = pow(0.5 + 0.5 * cos(wheel), 2.0) + 0.6 * pow(0.5 + 0.5 * cos(wheel * 1.5 + 2.0), 6.0);
	vec3 cold = hsl(mix(172.0, 318.0, 0.5 + 0.5 * sin(wheel * 0.5 + ring * 14.0 + tilt.x * 4.0)), 0.95, 0.64);
	float light = (0.4 + 0.6 * shine) * through(print);
	float m = clamp(spokes, 0.0, 1.0) * smoothstep(0.25, 0.75, brushed) * light;
	return screen(mix(color, tint(color, cold), m * 0.8), cold * m * 0.5);
}
