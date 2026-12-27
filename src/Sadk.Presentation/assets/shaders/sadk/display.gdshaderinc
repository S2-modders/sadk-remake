// The display pass (docs/remake/renderer.md §16.2; Rendering/DisplayPass.cs): what every canvas_item shader of a layer
// drawn on the finished picture shares. The layer is blended by the hardware on the picture's 8-bit display values, each
// draw rounded and limited to 0..1, as the original's draws on its back buffer. A shader works in display values from end to
// end: it samples its textures without source_color and computes its colour as the original's pixel shader does. With
// render_mode blend_premul_alpha (One / InvSrcAlpha) one draw can hold both of the original's blends:
//   display_added(rgb, cover)          SrcAlpha / One, or One / One: rgb is what is added
//   display_mixed(rgb, a, cover)       SrcAlpha / InvSrcAlpha
//   vertex():    int view = display_index(CANVAS_MATRIX);                         (render_mode skip_vertex_transform)
//                vec4 clip = display_clip(world, view);
//                VERTEX = display_vertex(clip, SCREEN_MATRIX * CANVAS_MATRIX);
//                v_depth = display_depth(clip);
//   fragment():  float cover = display_cover(SCREEN_UV, v_depth, v_view);
//                if (cover == 0.0) discard;
// A canvas vertex has no depth of its own to divide by: a varying is interpolated straight across the screen. That is
// right for v_depth; a coordinate on a surface that is not parallel to the screen goes through as uv / clip.w beside
// 1 / clip.w and is divided in fragment(). Nothing cuts a triangle at the near plane (display_near) either: a mesh of the world
// goes through sadk/display_mesh.gdshaderinc, which does. Such a shader may not declare the mirror's picture
// (sadk/reflection_planar.gdshaderinc): it draws into it.
#include "vfs://shaders/sadk/srgb.gdshaderinc"
global uniform mat4 sadk_display_view;            // the world to the main camera
global uniform mat4 sadk_display_proj;            // its projection, in Godot's own terms (z -1 near .. 1 far)
global uniform sampler2D sadk_display_depth : filter_nearest, repeat_disable;
global uniform mat4 sadk_display_mirror_view;     // the same of the mirror's camera
global uniform mat4 sadk_display_mirror_proj;
global uniform sampler2D sadk_display_mirror_depth : filter_nearest, repeat_disable;
global uniform vec2 sadk_display_samples;         // what a pixel of the main (x) and the mirror's (y) depth picture holds, below
global uniform sampler2D sadk_display_views : filter_nearest, repeat_disable;         // the attached views, a row each: view, projection, place
global uniform sampler2D sadk_display_views_depth : filter_nearest, repeat_disable;   // their depths, beside one another
global uniform float sadk_display_exposure;       // the tone mapper's, which these layers do not pass

// The view that is drawn: 0 the main one, 1 the mirror, 2 and up an attached one. Its canvas transform says so
// (DisplayPass.ShowInMirror, DisplayView.Canvas2D); display_vertex takes the transform out again.
int display_index(mat4 canvas) { return canvas[0][0] < 0.0 ? 1 : canvas[1][1] < 0.0 ? 1 + int(0.5 - canvas[1][1]) : 0; }

mat4 display_view(int index) {
	if (index < 2) return index == 1 ? sadk_display_mirror_view : sadk_display_view;
	int row = index - 2;
	return mat4(texelFetch(sadk_display_views, ivec2(0, row), 0), texelFetch(sadk_display_views, ivec2(1, row), 0),
		texelFetch(sadk_display_views, ivec2(2, row), 0), texelFetch(sadk_display_views, ivec2(3, row), 0));
}

mat4 display_proj(int index) {
	if (index < 2) return index == 1 ? sadk_display_mirror_proj : sadk_display_proj;
	int row = index - 2;
	return mat4(texelFetch(sadk_display_views, ivec2(4, row), 0), texelFetch(sadk_display_views, ivec2(5, row), 0),
		texelFetch(sadk_display_views, ivec2(6, row), 0), texelFetch(sadk_display_views, ivec2(7, row), 0));
}

// whether the view is a picture of the whole map from above, which has no fog (sadk/overview.gdshaderinc)
bool display_overview(int index) { return index >= 2 && texelFetch(sadk_display_views, ivec2(9, index - 2), 0).x > 0.5; }

// the camera's near plane, from its projection, perspective or not: the depth whose clip z is -w
float display_near(mat4 proj) { return (proj[3][2] + proj[3][3]) / (proj[2][2] + proj[2][3]); }

// the eye in the world, from a view matrix without scale
vec3 display_eye(mat4 view) { return -(transpose(mat3(view)) * view[3].xyz); }

vec4 display_clip(vec3 world, int index) { return display_proj(index) * (display_view(index) * vec4(world, 1.0)); }

// the VERTEX that lands on a clip position; `to_screen` = SCREEN_MATRIX * CANVAS_MATRIX, a scale and a move
vec2 display_vertex(vec4 clip, mat4 to_screen) {
	return (vec2(clip.x, -clip.y) / clip.w - to_screen[3].xy) / vec2(to_screen[0][0], to_screen[1][1]);
}

// Godot's reversed depth of a clip position: 1 near, 0 far
float display_depth(vec4 clip) { return 0.5 - 0.5 * clip.z / clip.w; }

// the depths of a pixel of the main view's or the mirror's picture
vec4 display_scene(ivec2 at, int index) {
	return index == 1 ? texelFetch(sadk_display_mirror_depth, clamp(at, ivec2(0), textureSize(sadk_display_mirror_depth, 0) - 1), 0)
		: texelFetch(sadk_display_depth, clamp(at, ivec2(0), textureSize(sadk_display_depth, 0) - 1), 0);
}

// How much of a layer's pixel stands before the 3D scene, 0..1: the original's Z test, LESS. The scene is anti-aliased, and at
// its silhouettes the layer has to be as smooth: a pixel's four depths (SceneDepth.cs, DepthSamples) are compared one by one.
// Where the scene lies behind the whole pixel the answer is exactly 1, so blending inside a layer stays the original's.
float display_cover(vec2 screen_uv, float depth, int index) {
	if (index > 1) {
		vec4 at = texelFetch(sadk_display_views, ivec2(8, index - 2), 0);
		return dot(vec4(greaterThan(vec4(depth), texelFetch(sadk_display_views_depth, ivec2(at.xy + screen_uv * at.zw), 0))), vec4(0.25));
	}
	// 0: one depth; 1: one, and the picture is smaller than the screen; 2: four, 3: four and smaller
	int kind = int(index == 1 ? sadk_display_samples.y : sadk_display_samples.x);
	if (kind == 0) return depth > (index == 1 ? texture(sadk_display_mirror_depth, screen_uv).r : texture(sadk_display_depth, screen_uv).r) ? 1.0 : 0.0;
	if (kind == 2) {
		vec4 scene = index == 1 ? texture(sadk_display_mirror_depth, screen_uv) : texture(sadk_display_depth, screen_uv);
		return dot(vec4(greaterThan(vec4(depth), scene)), vec4(0.25));
	}
	// a smaller picture is enlarged, so the comparisons are blended the same way; the four depths are those of the pixel's quarters
	float finer = kind == 3 ? 2.0 : 1.0;
	vec2 at = screen_uv * vec2(index == 1 ? textureSize(sadk_display_mirror_depth, 0) : textureSize(sadk_display_depth, 0)) * finer - 0.5;
	ivec2 base = ivec2(floor(at));
	vec2 part = at - vec2(base);
	vec4 before;
	for (int i = 0; i < 4; i++) {
		ivec2 q = base + ivec2(i & 1, i >> 1);
		vec4 scene = display_scene(kind == 3 ? q >> 1 : q, index);
		before[i] = depth > scene[kind == 3 ? (q.x & 1) + 2 * (q.y & 1) : 0] ? 1.0 : 0.0;
	}
	return mix(mix(before.x, before.y, part.x), mix(before.z, before.w, part.x), part.y);
}

// a display colour under the picture's exposure (1 unless a map sets one: the colour as it is)
vec3 display_exposed(vec3 c) {
	return sadk_display_exposure == 1.0 ? c : min(sadk_srgb_encode(sadk_srgb_decode(c) * sadk_display_exposure), 1.0);
}

// COLOR under blend_premul_alpha: `rgb` added, and `rgb` mixed in by `a`; the colour is limited before the blend, as a pixel
// shader's output is. What is added is rounded to the target's steps here: the picture holds whole steps, so the sum is the same as
// the blend's own rounding, but near a tie it no longer hangs on how finely a card blends (ten layers of 20.52 steps: ten steps apart).
vec4 display_added(vec3 rgb, float cover) { return vec4(floor(display_exposed(clamp(rgb, 0.0, 1.0)) * cover * 255.0 + 0.5) / 255.0, 0.0); }
vec4 display_mixed(vec3 rgb, float a, float cover) { a = clamp(a, 0.0, 1.0) * cover; return vec4(display_exposed(clamp(rgb, 0.0, 1.0)) * a, a); }
