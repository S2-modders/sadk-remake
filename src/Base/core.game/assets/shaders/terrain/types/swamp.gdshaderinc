// Pattern type 2, swamp (terrain_shader.fx): the texture and its normal map sway, and where its alpha is set the environment cube
// map (graphics.xml <Enviroment><Cubemap>) replaces the lit colour, looked up along a view direction that wobbles. Without a cube
// map (has_env_cube false) the lit texture is drawn.
#define TERRAIN_SURFACE_DISPLAY   // display values (common.gdshaderinc)
#define TERRAIN_SWAY
#include "vfs://shaders/sadk/globals.gdshaderinc"
vec4 terrain_sway(vec3 v) {
	return vec4(sin((sadk_sway_time + (v.x + v.y) * 0.1) * 1.5) * 0.004, sin((sadk_sway_time * 1.5 + v.x + v.z) * 1.5) * 5.0, 0.0, 0.0);
}
#include "../common.gdshaderinc"
uniform samplerCube env_cube : filter_linear_mipmap;
uniform bool has_env_cube;

vec2 terrain_uv(vec2 uv, vec3 p) { return vec2(uv.x, uv.y - terrain_swayed.x); }

vec3 terrain_surface(TerrainLayer layer, SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
	emission = vec3(0.0);
	if (!has_env_cube) return rgb;
	vec3 dir = cam - p + terrain_swayed.y;
	emission = texture(env_cube, vec3(dir.x, dir.y, -dir.z)).rgb * alpha;
	return rgb * (1.0 - alpha);
}
