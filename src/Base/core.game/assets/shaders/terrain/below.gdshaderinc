// The ground's colour at a world point, worked out from the terrain's data (docs/remake/renderer.md §10.6 "On display values"),
// for a layer that lies on the ground and is blended over it: the cell triangle there, its layers' pictures at rest mixed by
// their masks as the terrain's own passes mix them (terrain/passes/run.gdshaderinc), on display values. The layer hands its own
// colour and this one to ground_over (terrain/display.gdshaderinc) and is blended as the original blends it, without reading the
// screen back. What lies on the ground there besides (a street under another street) is not known here; ground_over follows it
// to first order.
#include "vfs://shaders/terrain/layers.gdshaderinc"
#include "vfs://shaders/terrain/display.gdshaderinc"

// The ground's lit and unlit part (display values: what the light multiplies and what it does not) at `world`, whose
// derivatives over the pixel are dx and dy (they are taken outside a branch). False where no terrain is drawn.
bool ground_below(vec3 world, vec3 dx, vec3 dy, out vec3 lit, out vec3 unlit) {
	lit = vec3(0.0);
	unlit = vec3(0.0);
	if (sadk_tg_grid.x <= 0.0) return false;
	vec2 g = tg_grid_of(world.xz);
	vec3 at_cell = tg_cell_triangle(g.x, g.y, float(sadk_tg_layer_tiles.x / 4), float(sadk_tg_layer_tiles.y));
	ivec2 quad = ivec2(at_cell.xy);
	int t = int(at_cell.z);
	vec4 patterns = tg_layer_texel(ivec2(quad.x * 4 + t * 2, quad.y));
	vec4 kinds = tg_layer_texel(ivec2(quad.x * 4 + t * 2 + 1, quad.y));
	vec4 tint = tg_tint(world.y);
	float foot = tg_foot(dx, dy);
	for (int i = 0; i < 4; i++) {
		if (patterns[i] < -0.5) continue;
		int bits = int(kinds[i] + 0.5);
		vec2 corner = tg_world_xz(tg_fine(tg_corner(quad, t, (bits >> 2) & 3)));
		tg_ground_layer(int(patterns[i] + 0.5), bits & 3, corner, world, foot, tint, lit, unlit);
	}
	return true;
}
