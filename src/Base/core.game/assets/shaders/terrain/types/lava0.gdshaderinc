// Pattern type 4, lava (terrain_shader.fx, colours and sway as written there): the whole surface sways softly (terrain_swayed.xy),
// the picture and the normal map alike, and where the diffuse alpha is set the lava glows, its colour between orange and pale
// orange by the normal map's alpha, looked up at the resting coordinate with a sway of its own, twice as wide and faster (zw).
#define TERRAIN_SURFACE_DISPLAY   // display values (common.gdshaderinc)
#define TERRAIN_SWAY
#include "vfs://shaders/sadk/globals.gdshaderinc"
vec4 terrain_sway(vec3 v) {
	return vec4(sin((sadk_sway_time + (v.zx + v.y) * 0.4) * 1.3) * 0.02, sin((sadk_sway_time + (v.zx + v.y)) * 2.25) * 0.04);
}
#include "../common.gdshaderinc"

vec2 terrain_uv(vec2 uv, vec3 p) { return uv - terrain_swayed.xy; }

vec3 terrain_surface(TerrainLayer layer, SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
	float white = terrain_layer_normal_tex(layer, p.xz * layer.scales.xy + terrain_swayed.zw).a;
	emission = mix(vec3(1.0, 0.3, 0.0), vec3(1.0, 0.7, 0.4), white) * alpha;
	return rgb * (1.0 - alpha);
}
