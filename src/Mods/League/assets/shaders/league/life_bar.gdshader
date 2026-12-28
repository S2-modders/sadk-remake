shader_type spatial;
render_mode unshaded, cull_disabled, depth_test_disabled, depth_draw_never, shadows_disabled, fog_disabled;
// League of Settlers: a life bar over a unit or building (League.Client.LifeBars), a quad the vertex shader puts at a size in
// pixels over the instance's place. The instance: its transform's diagonal is the size in pixels of a window 900 high and the pieces
// it is ruled in (1: none), COLOR the team's colour, INSTANCE_CUSTOM.x the life's share, .y a mark (a rally, a slow, a root lies on
// it), .z the frame (0 dark, 1 the own hero's gold, 2 the red of the one he attacks), .w the share before the last hits
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"

varying flat vec4 v_bar;
varying flat vec2 v_size;
varying flat float v_lines;

void vertex() {
	v_bar = INSTANCE_CUSTOM;
	v_lines = MODEL_MATRIX[2].z;
	vec4 at = PROJECTION_MATRIX * VIEW_MATRIX * vec4(MODEL_MATRIX[3].xyz, 1.0);
	v_size = vec2(MODEL_MATRIX[0].x, MODEL_MATRIX[1].y) * max(1.0, VIEWPORT_SIZE.y / 900.0);
	// a mark stands left of the bar: the quad is wider by one height there
	vec2 corner = vec2(UV.x * (v_size.x + v_size.y * 1.5) - v_size.y * 1.5 - 0.5 * v_size.x, (0.5 - UV.y) * v_size.y + 0.5 * v_size.y + (v_size.y > 8.0 ? 8.0 : 3.0));
	// upwards on the screen, whichever way the renderer's clip space points
	corner.y *= sign(PROJECTION_MATRIX[1][1]);
	at.xy += corner / VIEWPORT_SIZE * 2.0 * at.w;
	POSITION = at;
}

void fragment() {
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS)) discard;
	float mark = v_size.y * 1.5;
	// pixels from the bar's left upper corner
	vec2 p = vec2(UV.x * (v_size.x + mark) - mark, UV.y * v_size.y);
	vec3 rgb;
	float a = 0.95;
	if (p.x < 0.0) {
		// the mark: a diamond, one bar height wide
		vec2 d = abs(p - vec2(-0.75 * v_size.y, 0.5 * v_size.y)) / (0.5 * v_size.y);
		if (v_bar.y < 0.5 || d.x + d.y > 1.0) discard;
		rgb = d.x + d.y > 0.7 ? vec3(0.15, 0.1, 0.0) : vec3(1.0, 0.85, 0.25);
	} else {
		float edge = min(min(p.x, v_size.x - p.x), min(p.y, v_size.y - p.y));
		float frame = v_bar.z > 0.5 ? 1.8 : 1.2;
		float share = (p.x - frame) / (v_size.x - 2.0 * frame);
		if (edge < frame) rgb = v_bar.z > 1.5 ? vec3(1.0, 0.22, 0.12) : v_bar.z > 0.5 ? vec3(1.0, 0.88, 0.5) : vec3(0.08, 0.06, 0.05);
		else if (share <= v_bar.x) {
			rgb = (COLOR.rgb * 0.8 + 0.12) * (p.y < 0.45 * v_size.y ? 1.35 : 0.95);
			// a line at every hundred of life, the full height at every fifth
			float at = share * v_lines, to_line = (fract(at + 0.5) - 0.5) / v_lines * v_size.x;
			bool fifth = mod(floor(at + 0.5), 5.0) < 0.5;
			if (v_lines > 1.5 && at > 0.5 && abs(to_line) < 0.6 && (fifth || p.y < 0.55 * v_size.y)) rgb *= 0.25;
		}
		else if (share <= v_bar.w) rgb = vec3(1.0, 0.93, 0.8);
		else { rgb = vec3(0.07, 0.05, 0.05); a = 0.75; }
	}
	ALBEDO = sadk_lin(clamp(rgb, 0.0, 1.0));
	ALPHA = a;
}
