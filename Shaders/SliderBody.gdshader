// Slider body for the Tap! (osu!) mode. The body is drawn into a CanvasGroup as stacked bands (one mesh, see
// SliderBodyMesh.gdshader) whose red channel holds the distance from the edge (0) to the centre (1); this shader turns
// that into the body colours.
// Skin colours (legacy): shadow, border, then the track going from darkened at the border to lightened in the middle.
shader_type canvas_item;
render_mode unshaded;

uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_nearest;
uniform vec4 border_colour : source_color = vec4(1.0);
uniform vec4 track_colour : source_color = vec4(0.3, 0.3, 0.3, 1.0);
uniform bool legacy = true;

const float SHADOW_PORTION = 1.0 - 59.0 / 64.0;
const float BORDER_PORTION = 0.1875;
const float QLUTE_SHADOW = 0.06;
const float QLUTE_BORDER = 0.12;

vec4 lighten(vec4 c, float amount) {
	amount *= 0.5;
	return vec4(min(vec3(1.0), c.rgb * (1.0 + 0.5 * amount) + amount), c.a);
}

vec4 darken(vec4 c, float amount) {
	return vec4(c.rgb / max(1.0, 1.0 + amount), c.a);
}

void fragment() {
	vec4 c = textureLod(screen_texture, SCREEN_UV, 0.0);
	if (c.a <= 0.0001) {
		discard;
	}
	float p = clamp(c.r / c.a, 0.0, 1.0);
	vec4 col;
	if (legacy) {
		if (p <= SHADOW_PORTION) {
			col = vec4(0.0, 0.0, 0.0, 0.25);
		} else if (p <= BORDER_PORTION) {
			col = border_colour;
		} else {
			float t = (p - BORDER_PORTION) / (1.0 - BORDER_PORTION);
			col = mix(darken(track_colour, 0.1), lighten(track_colour, 0.5), t);
		}
	} else {
		// Qlute's own look: a soft shadow, a thin bright border, then a glassy track that lightens towards the middle.
		if (p <= QLUTE_SHADOW) {
			col = vec4(0.0, 0.0, 0.0, 0.32);
		} else if (p <= QLUTE_BORDER) {
			col = border_colour;
		} else {
			float t = smoothstep(0.0, 1.0, (p - QLUTE_BORDER) / (1.0 - QLUTE_BORDER));
			vec3 edge = track_colour.rgb * 0.2;
			vec3 middle = mix(track_colour.rgb * 0.55, vec3(1.0), 0.06);
			col = vec4(mix(edge, middle, t), mix(0.92, 0.82, t));
		}
	}
	COLOR *= vec4(col.rgb, col.a * c.a);
}
