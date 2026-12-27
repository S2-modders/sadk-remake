shader_type canvas_item;
// The build overlay's icons in the display pass (sadk/display.gdshaderinc; docs/remake/renderer.md §16.2), where the original has
// them: over the additive sheets of the map objects and under the particles (Scene::RenderPostFxAndOverlay S 00680a00), mixed by
// SrcAlpha / InvSrcAlpha on the picture's display values. The quads, their texture and their colour are those of
// overlay/buildicons.gdshader, which draws the icons where there is no display pass.
// Per instance: MODEL_MATRIX[0].x, [1].x, [2].x the cell's point, [3].x the icon's table entry, [0].y 1 (0: nothing).
render_mode unshaded, blend_premul_alpha, skip_vertex_transform;
#include "vfs://shaders/sadk/display.gdshaderinc"
uniform sampler2D atlas : filter_linear, repeat_enable;
uniform vec4 overlay_color = vec4(1.0);
uniform float icon_size = 1.5;
uniform vec3 icon_offset = vec3(0.0);
uniform float min_view_depth = 0.0;
uniform vec4 icon_rect = vec4(0.015625, 0.7890625, 0.0859375, 0.0859375);

varying float v_depth;
varying flat int v_view;

void vertex() {
	// VERTEX is the corner in units (x −0.5 .. 0.5, y 0 .. 1)
	int index = display_index(CANVAS_MATRIX);
	mat4 proj = display_proj(index);
	vec3 origin = (display_view(index) * vec4(MODEL_MATRIX[0].x, MODEL_MATRIX[1].x, MODEL_MATRIX[2].x, 1.0)).xyz;
	float scale = clamp(-origin.z / max(min_view_depth, 0.001), 0.0, 1.0);
	vec4 clip = proj * vec4(origin + scale * vec3(VERTEX.x * icon_size + icon_offset.x, VERTEX.y * icon_size + icon_offset.y, -icon_offset.z), 1.0);
	float w = MODEL_MATRIX[3].x;
	float x_offset = fract(w);
	UV = vec2(icon_rect.x + UV.x * icon_rect.z + x_offset, icon_rect.y + UV.y * icon_rect.w + (w - x_offset) * icon_rect.w);
	v_view = index;
	v_depth = display_depth(clip);
	// the quad faces the camera: all of it lies before the near plane or none of it
	VERTEX = MODEL_MATRIX[0].y > 0.0 && -origin.z > display_near(proj) ? display_vertex(clip, SCREEN_MATRIX * CANVAS_MATRIX) : vec2(0.0);
}

void fragment() {
	float cover = display_cover(SCREEN_UV, v_depth, v_view);
	if (cover == 0.0) discard;
	vec4 t = texture(atlas, UV) * overlay_color;
	COLOR = display_mixed(t.rgb, t.a, cover);
}
