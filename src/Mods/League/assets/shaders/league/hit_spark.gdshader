shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_test_disabled, depth_draw_never, shadows_disabled, fog_disabled;
// League of Settlers: the flash of a hit on a unit or building (League.Client.Feel.HitSparks), a quad that faces the camera. The
// instance: its transform's place and, on the diagonal, its size in the world, COLOR the flash's colour, INSTANCE_CUSTOM.x how much
// of its time is over (0..1), .y a turn that is its own
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"

varying flat vec2 v_time;

void vertex() {
	v_time = INSTANCE_CUSTOM.xy;
	float size = MODEL_MATRIX[0].x * (0.55 + 0.75 * sqrt(v_time.x));
	vec4 at = VIEW_MATRIX * vec4(MODEL_MATRIX[3].xyz, 1.0);
	at.xy += (UV - 0.5) * vec2(1.0, -1.0) * 2.0 * size;
	POSITION = PROJECTION_MATRIX * at;
}

void fragment() {
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS)) discard;
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p), a = atan(p.y, p.x) + v_time.y;
	// a bright core that dies first, and rays of two lengths that run outwards
	float rays = pow(abs(cos(a * 3.0)), 14.0) + 0.6 * pow(abs(cos(a * 3.0 + 1.1)), 22.0);
	float ray = rays * smoothstep(1.0, 0.25, r) * smoothstep(v_time.x * 0.8 - 0.1, v_time.x * 0.8 + 0.15, r);
	float core = smoothstep(0.42, 0.0, r) * (1.0 - v_time.x);
	float left = 1.0 - v_time.x * v_time.x;
	vec3 rgb = COLOR.rgb * ray + mix(COLOR.rgb, vec3(1.0), 0.7) * core * 1.4;
	ALBEDO = sadk_lin(clamp(rgb * left, 0.0, 1.0));
	ALPHA = 1.0;
}
