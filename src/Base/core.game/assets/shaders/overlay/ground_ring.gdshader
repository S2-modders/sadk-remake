shader_type spatial;
render_mode unshaded, cull_front, depth_test_disabled, depth_draw_never, shadows_disabled, fog_disabled;
// A ring on the ground (Core.Game.Rendering.Selection.GroundRing), drawn by a box around it: every pixel is taken back to the point of
// the world it shows, and the ring is where that point has the ring's distance from the middle, so it lies on any ground (the remake's
// own; the original's markers are decals of the terrain). What stands on the ground hides it only half, so a ring under a figure is
// found in a crowd.
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
// the ring's colour, its middle, its radius and width in the world's units
uniform vec4 colour : source_color = vec4(1.0);
uniform vec3 middle;
uniform float radius = 1.0;
uniform float width = 0.1;
// how much of the ground inside is tinted; the gaps in the ring (0: none) and how far it has turned
uniform float fill = 0.0;
uniform float gaps = 0.0;
uniform float turn = 0.0;
// how far above the ground around the ring's middle a pixel counts as something standing there, and how that ground rises along x and z;
// in a ring up to this radius (a wider one lies over hills, which would count)
uniform float standing = 0.45;
uniform vec2 slope = vec2(0.0);
uniform float standing_reach = 6.0;

void fragment() {
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS)) discard;
	vec4 view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, texture(depth_tex, SCREEN_UV).x, 1.0);
	vec3 world = (INV_VIEW_MATRIX * vec4(view.xyz / view.w, 1.0)).xyz;
	vec3 ray = normalize(world - CAMERA_POSITION_WORLD);
	float seen = 1.0;
	float above = world.y - middle.y - dot(slope, world.xz - middle.xz);
	if (radius < standing_reach && above > standing) {
		// a figure stands before the ground: the ground behind it, seen through it
		world += ray * (above / max(0.05, dot(slope, ray.xz) - ray.y));
		seen = 0.4;
	}
	vec2 d = world.xz - middle.xz;
	float r = length(d);
	float soft = max(fwidth(r), 0.01);
	float ring = 1.0 - smoothstep(width * 0.5, width * 0.5 + soft * 1.5, abs(r - radius));
	if (gaps > 0.5) {
		float part = fract((atan(d.y, d.x) / TAU + turn) * gaps);
		ring *= smoothstep(0.12, 0.2, part) * smoothstep(0.88, 0.8, part);
	}
	float a = max(ring, step(r, radius) * fill * (0.35 + 0.65 * r / radius)) * seen * colour.a;
	if (a < 0.01) discard;
	ALBEDO = colour.rgb;
	ALPHA = a;
}
