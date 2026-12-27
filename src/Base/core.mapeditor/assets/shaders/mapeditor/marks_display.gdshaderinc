// The map editor's marks in the display pass (sadk/display_mesh.gdshaderinc; docs/remake/renderer.md §16.2): over the additive
// sheets of the map objects and under the particles, in their vertices' colours. As mapeditor/marks.gdshaderinc, which draws them
// where there is no display pass, every corner is pulled towards the eye. The anti-aliasing of the 3D scene does not reach here:
// a surface is softened along its open edges and a line is a soft band a pixel wide.
//   MARK_LINES   the shapes are lines, two corners each; without it triangles
// A corner's second texel is its colour; the fourth value of a triangle's first corner tells its open edges
// (DisplayMesh.Coloured).
render_mode unshaded, blend_premul_alpha, skip_vertex_transform;
#ifdef MARK_LINES
#define DISPLAY_CORNERS 2
#endif
#include "vfs://shaders/sadk/display_mesh.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
uniform float pull = 1.0;
uniform bool on_top = false;                 // through the hills

varying vec4 v_colour;                       // the colour and its alpha, / w
varying vec4 v_edge;                         // a triangle: the weights of its corners / w and 1 / w; a line: x across it in pixels, w 1 / w
varying float v_depth;
varying float v_fog;
varying flat int v_view;
varying flat int v_open;

vec3 pulled(mat4 seen, vec3 at) {
	vec3 p = (seen * vec4(at, 1.0)).xyz;
	float d = length(p);
	return p * (1.0 - min(pull, 0.5 * d) / max(d, 0.0001));
}

void vertex() {
	int index = display_index(CANVAS_MATRIX), shape = int(VERTEX.x + 0.5), k = int(VERTEX.y + 0.5);
	mat4 seen = display_view(index) * display_instance(MODEL_MATRIX, COLOR), proj = display_proj(index);
	mat4 to_screen = SCREEN_MATRIX * CANVAS_MATRIX;
	float near = display_near(proj);
	vec4 first = display_corner(shape, 0);
	vec3 a = pulled(seen, first.xyz), b = pulled(seen, display_corner(shape, 1).xyz);
	v_view = index;
	v_open = int(first.w + 0.5);
	VERTEX = vec2(0.0);
#ifdef MARK_LINES
	// what the near plane leaves of the line, and a band along it on the screen, a pixel longer and two wider than the line
	vec2 from = vec2(-a.z, -b.z);
	if (max(from.x, from.y) > near) {
		float cut = (near - from.x) / (from.y - from.x);
		vec2 part = vec2(from.x > near ? 0.0 : cut, from.y > near ? 1.0 : cut);
		vec4 c0 = proj * vec4(mix(a, b, part.x), 1.0), c1 = proj * vec4(mix(a, b, part.y), 1.0);
		vec2 size = 2.0 / abs(vec2(SCREEN_MATRIX[0][0], SCREEN_MATRIX[1][1]));        // the picture in pixels
		vec2 p0 = 0.5 * size * c0.xy / c0.w, p1 = 0.5 * size * c1.xy / c1.w;
		vec2 along = distance(p0, p1) > 0.001 ? normalize(p1 - p0) : vec2(1.0, 0.0);
		// round the band: (0 1 2) (0 2 3)
		bool end = k > 1;
		float side = k == 1 || k == 2 ? 1.0 : -1.0;
		vec4 clip = end ? c1 : c0;
		vec2 at = (end ? p1 + 0.5 * along : p0 - 0.5 * along) + side * vec2(-along.y, along.x);
		v_colour = mix(display_corner_normal(shape, 0), display_corner_normal(shape, 1), end ? part.y : part.x) / clip.w;
		v_edge = vec4(side, 0.0, 0.0, 1.0 / clip.w);
		v_depth = display_depth(clip);
		vec3 there = end ? mix(a, b, part.y) : mix(a, b, part.x);
		v_fog = display_overview(index) ? 0.0 : sadk_fog_amount(-there.z, length(there));
		VERTEX = display_vertex(vec4(at / (0.5 * size), 0.0, 1.0), to_screen);
	}
#else
	vec3 c = pulled(seen, display_corner(shape, 2).xyz);
	vec3 weights = display_cut(-vec3(a.z, b.z, c.z), near, k);
	if (dot(weights, vec3(1.0)) > 0.0) {
		vec3 there = mat3(a, b, c) * weights;
		vec4 clip = proj * vec4(there, 1.0);
		v_colour = (display_corner_normal(shape, 0) * weights.x + display_corner_normal(shape, 1) * weights.y
			+ display_corner_normal(shape, 2) * weights.z) / clip.w;
		v_edge = vec4(weights, 1.0) / clip.w;
		v_depth = display_depth(clip);
		v_fog = display_overview(index) ? 0.0 : sadk_fog_amount(-there.z, length(there));
		VERTEX = display_vertex(clip, to_screen);
	}
#endif
}

void fragment() {
	float cover = on_top ? 1.0 : display_cover(SCREEN_UV, v_depth, v_view);
#ifdef MARK_LINES
	cover *= clamp(1.0 - abs(v_edge.x), 0.0, 1.0);
#else
	// how many pixels it is to each edge
	vec3 weights = v_edge.xyz / v_edge.w;
	vec3 to = weights / max(fwidth(weights), vec3(0.000001));
	for (int i = 0; i < 3; i++)
		if ((v_open & (1 << i)) != 0) cover *= clamp(to[i], 0.0, 1.0);
#endif
	if (cover == 0.0) discard;
	vec4 c = v_colour / v_edge.w;
	COLOR = display_mixed(mix(c.rgb, sadk_sky_background, v_fog), c.a, cover);
}
