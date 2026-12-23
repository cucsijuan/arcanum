// The old monitor of the career's room: the desktop's few big pixels kept crisp at any size, behind the glass of a tube.
shader_type canvas_item;

uniform vec2 cells = vec2(174.0, 134.0);
uniform float corner = 3.0; // the glass's cut corners, in cells

void fragment() {
	vec2 at = UV * cells;
	// Each cell keeps its color up to a border one screen pixel wide, so uneven scales don't make uneven pixels.
	vec2 width = max(fwidth(at), vec2(0.0001));
	// Between the centers of two cells: the plain (linear) filter mixes them there.
	vec2 sharp = floor(at - 0.5) + 0.5 + clamp((fract(at - 0.5) - 0.5) / width + 0.5, 0.0, 1.0);
	vec3 color = texture(TEXTURE, sharp / cells).rgb;
	// Faint lines, darker towards the edges, and the warm light of the room.
	float line = mix(1.0, 0.95, smoothstep(0.62, 0.72, fract(at.y)) * step(width.y, 0.6));
	vec2 near = min(at, cells - at);
	float edge = mix(0.8, 1.0, clamp(min(near.x, near.y) / 9.0, 0.0, 1.0));
	color = color * line * edge * vec3(0.97, 0.94, 0.92) + vec3(0.018);
	COLOR = vec4(color, step(corner, near.x + near.y));
}
