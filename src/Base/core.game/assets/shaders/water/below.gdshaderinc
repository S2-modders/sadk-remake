// The ground seen through the water, for the water's blend (docs/remake/renderer.md §10.6 "On display values"): the original blends
// what the screen shows, Godot linear light, which leaves a bright sky's reflection over dark ground far too light. The ground is
// not read from the screen: the vertex stage works it out from the terrain's data (terrain/below.gdshaderinc) where the eye's ray
// through the vertex meets it, its pictures averaged over about the distance between two vertices (WaterMesher.Split), and
// ground_over makes the blend that follows what really lies there (a stone, a plant, the picture's detail) to first order.
#include "vfs://shaders/terrain/below.gdshaderinc"
const float WATER_VERTEX_STEP = 2.5;   // world units between two vertices of the water, about

// The ground's colour (display values, in the sun) seen from `eye` through the surface point `world`; x below 0 where no terrain is
// known. `straight_down`: an orthographic view (the overview's picture); `sun`: the light there (SADK_GROUND_LIGHT[1]).
vec3 water_ground_at(vec3 world, vec3 eye, bool straight_down, vec3 sun) {
	if (!sadk_ground_shown()) return vec3(-1.0);
	vec3 ray = straight_down ? vec3(0.0, -1.0, 0.0) : normalize(world - eye);
	vec2 run = ray.xz / max(-ray.y, 0.2);
	// the depth under the point, then under where the ray is at that depth
	float depth = max(world.y - sadk_ground_height(world.xz), 0.0);
	depth = max(world.y - sadk_ground_height(world.xz + run * depth), 0.0);
	vec3 at = vec3(world.x + run.x * depth, world.y - depth, world.z + run.y * depth);
	vec3 lit, unlit;
	ground_below(at, vec3(WATER_VERTEX_STEP, 0.0, 0.0), vec3(0.0, 0.0, WATER_VERTEX_STEP), lit, unlit);
	return sun * lit + unlit;
}
