// Pattern type 1, the ground under water (terrain_shader.fx; the wobble's constants are BaseLayerCaustics'): the
// texture and its normal map wobble below -0.15, and the lit colour fades into the under-water tint, which the terrain computes for
// every vertex as its colour: lerp(tint, lit, tint alpha). The map's and its zones' water colour (water/tint.gdshaderinc, the
// remake's own) moves that tint toward its own by its strength, as it moves the water's.
#define TERRAIN_SURFACE_DISPLAY   // display values (common.gdshaderinc)
#define TERRAIN_SWAY
#include "vfs://shaders/sadk/globals.gdshaderinc"
vec4 terrain_sway(vec3 v) {
	float s = v.y > -0.15 ? 0.0 : v.y > -0.7 ? -v.y * 1.42 * 0.008 : 0.008;
	return vec4(s * sin((sadk_sway_time + (v.zx + v.y) / 0.4) * 2.25), 0.0, 0.0);
}
#include "../common.gdshaderinc"
#include "../../water/tint.gdshaderinc"

vec2 terrain_uv(vec2 uv, vec3 p) { return uv + terrain_swayed.xy; }

vec3 terrain_surface(TerrainLayer layer, SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
	emission = water_tinted(color.rgb, color.rgb, p) * (1.0 - color.a);
	return rgb * color.a;
}
