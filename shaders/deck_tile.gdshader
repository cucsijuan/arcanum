// SPDX-License-Identifier: AGPL-3.0-or-later
// A deck's tile: the art of the card that stands for it inside a rounded border of the deck's colors in diagonal
// bands; two cards (two commanders) share the art, split by a gold diagonal.
shader_type canvas_item;

uniform vec2 size = vec2(240.0, 170.0);
uniform float radius = 12.0;
uniform float ring = 4.0;
uniform vec4 colors[5];
uniform int count = 1;

uniform sampler2D art_a : filter_linear_mipmap;
uniform sampler2D art_b : filter_linear_mipmap;
uniform bool has_a = false;
uniform bool has_b = false;
uniform bool split = false;
// The part of each picture that is its art (x, y, width, height in UV) and that part's width over its height.
uniform vec4 region_a = vec4(0.08, 0.11, 0.84, 0.44);
uniform vec4 region_b = vec4(0.08, 0.11, 0.84, 0.44);
uniform float aspect_a = 1.37;
uniform float aspect_b = 1.37;
uniform vec4 gold : source_color = vec4(0.96, 0.85, 0.56, 1.0);
uniform vec4 empty : source_color = vec4(0.08, 0.05, 0.13, 1.0);

float box(vec2 p, vec2 half_size, float r) {
	vec2 q = abs(p) - half_size + vec2(r);
	return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
}

// Fills the box with the picture's art, cut to keep its proportions (as CSS's cover).
vec4 art(sampler2D tex, vec4 region, float art_aspect, vec2 q, float box_aspect) {
	if (art_aspect > box_aspect) q.x = 0.5 + (q.x - 0.5) * box_aspect / art_aspect;
	else q.y = 0.5 + (q.y - 0.5) * art_aspect / box_aspect;
	return texture(tex, region.xy + clamp(q, 0.0, 1.0) * region.zw);
}

void fragment() {
	vec2 p = UV * size;
	vec2 c = p - size * 0.5;
	float outer = box(c, size * 0.5, radius);
	float inner = box(c, size * 0.5 - vec2(ring), max(radius - ring, 1.0));
	// Bands of the deck's colors across the border, at the angle of a CSS 120deg gradient.
	vec2 dir = vec2(0.8660254, 0.5);
	float span = abs(size.x * dir.x) + abs(size.y * dir.y);
	float t = clamp(dot(c, dir) / span + 0.5, 0.0, 0.9999);
	int n = max(count, 1);
	vec4 band = colors[min(int(t * float(n)), 4)];

	vec2 inside = size - vec2(ring * 2.0);
	vec2 q = (p - vec2(ring)) / inside;
	float box_aspect = inside.x / inside.y;
	vec4 picture = empty;
	if (split) {
		// The dividing line runs from near the top right to near the bottom left.
		float s = (q.x - mix(0.62, 0.38, q.y)) * inside.x;
		vec4 left = has_a ? art(art_a, region_a, aspect_a, q + vec2(0.22, 0.0), box_aspect) : empty;
		vec4 right = has_b ? art(art_b, region_b, aspect_b, q - vec2(0.22, 0.0), box_aspect) : empty;
		picture = mix(left, right, smoothstep(-0.75, 0.75, s));
		picture = mix(picture, gold, 1.0 - smoothstep(1.0, 2.2, abs(s)));
	} else if (has_a) {
		picture = art(art_a, region_a, aspect_a, q, box_aspect);
	}
	vec4 color = mix(picture, band, smoothstep(-0.75, 0.75, inner));
	color.a *= 1.0 - smoothstep(-0.75, 0.75, outer);
	COLOR = color;
}
