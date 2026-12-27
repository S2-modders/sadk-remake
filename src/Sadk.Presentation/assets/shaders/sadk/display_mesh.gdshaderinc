// A mesh of the world in the display pass (sadk/display.gdshaderinc; docs/remake/renderer.md §16.2; Rendering/DisplayMesh.cs).
// Godot's canvas divides nothing by a depth and cuts nothing at the near plane, so this file does both: every triangle comes
// as four vertices (x its number, y 0 to 3), the corners of what the near plane leaves of it, drawn as (0 1 2) (0 2 3), and its own
// corners stand in a data texture. A vertex is a mean of the three corners: display_cut gives its weights, and every value at
// a corner (the position, the texture coordinate, the light) goes through the same weights.
//   vertex():    int n = int(VERTEX.x);
//                vec4 a = display_corner(n, 0), b = .., c = ..;                position, u
//                vec3 weights = display_cut(vec3(depth of a, b, c in the view), display_near(proj), int(VERTEX.y));
//                a varying that lies on the surface is handed over divided by clip.w, beside 1 / clip.w
//   A shader that defines DISPLAY_CORNERS 2 before it draws lines, two corners each, and makes its own shape of the four.
#include "vfs://shaders/sadk/display.gdshaderinc"
#ifndef DISPLAY_CORNERS
#define DISPLAY_CORNERS 3
#endif
uniform sampler2D display_mesh : filter_nearest, repeat_disable;     // two texels a corner: (position, u), (normal, v)

vec4 display_mesh_texel(int triangle, int texel) {
	int rows = textureSize(display_mesh, 0).y;
	return texelFetch(display_mesh, ivec2(triangle / rows * 2 * DISPLAY_CORNERS + texel, triangle % rows), 0);
}
vec4 display_corner(int triangle, int corner) { return display_mesh_texel(triangle, corner * 2); }
vec4 display_corner_normal(int triangle, int corner) { return display_mesh_texel(triangle, corner * 2 + 1); }

// the instance's transform: the first eight floats of an instance are its first two rows, COLOR is its third
mat4 display_instance(mat4 model, vec4 row) {
	return mat4(vec4(model[0].xy, row.x, 0.0), vec4(model[1].xy, row.y, 0.0), vec4(model[2].xy, row.z, 0.0), vec4(model[3].xy, row.w, 1.0));
}

// whether the front of a triangle, clockwise as Godot's meshes are, is seen: its corners in the view's space
bool display_front(mat4 proj, vec3 a, vec3 b, vec3 c) {
	vec3 to = proj[3][3] == 0.0 ? a : vec3(0.0, 0.0, -1.0);          // from the eye; one direction without perspective
	return dot(cross(b - a, c - a), to) > 0.0;
}

// The weights of the corners in vertex k (0 to 3) of a triangle whose corners lie `depths` before the eye, cut at the near
// plane `near`; zero where nothing is left to draw. Where three corners are left the fourth vertex falls together with the third.
vec3 display_cut(vec3 depths, float near, int k) {
	if (all(greaterThanEqual(depths, vec3(near)))) return vec3(k == 0 ? 1.0 : 0.0, k == 1 ? 1.0 : 0.0, k > 1 ? 1.0 : 0.0);
	vec3 left[4];
	int n = 0;
	for (int i = 0; i < 3; i++) {
		int j = (i + 1) % 3;
		bool here = depths[i] >= near, there = depths[j] >= near;
		vec3 at = vec3(i == 0 ? 1.0 : 0.0, i == 1 ? 1.0 : 0.0, i == 2 ? 1.0 : 0.0);
		vec3 next = vec3(j == 0 ? 1.0 : 0.0, j == 1 ? 1.0 : 0.0, j == 2 ? 1.0 : 0.0);
		if (here) left[n++] = at;
		if (here != there) left[n++] = mix(at, next, (near - depths[i]) / (depths[j] - depths[i]));
	}
	return n < 3 ? vec3(0.0) : left[min(k, n - 1)];
}
