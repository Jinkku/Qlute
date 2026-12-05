// Slider body geometry for the Tap! (osu!) mode. Drawn inside the slider's CanvasGroup, which SliderBody.gdshader colours.
// The mesh is built once per slider by SliderBodyMesh.cs, in osu! units relative to the slider's start: the body as
// stacked bands, outermost first. Per vertex: CUSTOM0 = (position across the band, -1..1 at its edges; distance along
// the path; kind), CUSTOM1.x = the band's value (distance from the body's edge, 0..1) written to red.
// Snaking needs no new geometry: the body is clipped to [snake_from, snake_to] along the path and the round end caps
// (kind 1 = start, 2 = end) are moved to the clipped ends.
shader_type canvas_item;
render_mode unshaded, blend_mix;

uniform float snake_from = 0.0;
uniform float snake_to = 1e9;
uniform vec2 cap_start = vec2(0.0);
uniform vec2 cap_end = vec2(0.0);

varying vec2 across;
varying float along;
varying flat float kind;
varying flat float band_value;

void vertex() {
	across = CUSTOM0.xy;
	along = CUSTOM0.z;
	kind = CUSTOM0.w;
	band_value = CUSTOM1.x;
	if (kind > 1.5) {
		VERTEX += cap_end;
	} else if (kind > 0.5) {
		VERTEX += cap_start;
	}
}

void fragment() {
	if (kind < 0.5 && (along < snake_from - 0.001 || along > snake_to + 0.001)) {
		discard;
	}
	// Antialias the band's edge over about a pixel, blending it into the band below (or the empty canvas).
	float d = length(across);
	float coverage = clamp((1.0 - d) / max(fwidth(d), 1e-5), 0.0, 1.0);
	COLOR = vec4(band_value, 0.0, 0.0, coverage);
}
