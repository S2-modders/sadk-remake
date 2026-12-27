shader_type canvas_item;
// doodads_shader.fx in the additive render state (blend mode 2: MapObjLayer::RenderEntries S 0068d360 and
// RenderClippedEntries S 0068d610, SrcAlpha / One without the alpha test and without fog) in the display pass
// (sadk/display_mesh.gdshaderinc; docs/remake/renderer.md §16.2): the highland and lava fog sheets are added to the finished
// picture's display values one by one, as the original adds them to its back buffer. Texture times ambient + direct light
// (sadk/light_original_model.gdshaderinc), CalcFOW; the alpha is the texel's times the object's distance fade
// (RenderPerInstance S 006b8600); culled from behind and cut at the water like objects/doodad_add.gdshader, which draws the
// element where there is no display pass. The light is the vertices', also with the setting for light per pixel (the shipped
// sheets are flat, both are the same there). It has no shadow: only an element with shadowReceive="false" is drawn here.
render_mode unshaded, blend_premul_alpha, skip_vertex_transform;
#include "vfs://shaders/sadk/display_mesh.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/sadk/axes.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float normal_scale = 1.0;
uniform bool clip_water = false;
global uniform float sadk_objects_near_fade;

varying vec3 v_uv;                  // u, v, 1, each / w
varying vec3 v_world;               // the world position / w
varying vec3 v_light;               // / w
varying float v_depth;
varying flat int v_view;
varying flat float v_fade;

vec3 light_at(mat4 model, vec3 normal) {
	vec3 n = (model * vec4(normal, 0.0)).xyz * normal_scale;
	return sadk_ambient + clamp(clamp(dot(n, -sadk_from_d3d(sadk_light_dir)), 0.0, 1.0) * sadk_light_color, 0.0, 1.0);
}

void vertex() {
	int index = display_index(CANVAS_MATRIX);
	int triangle = int(VERTEX.x + 0.5);
	mat4 model = display_instance(MODEL_MATRIX, COLOR);
	mat4 view = display_view(index), proj = display_proj(index);
	vec4 a = display_corner(triangle, 0), b = display_corner(triangle, 1), c = display_corner(triangle, 2);
	vec4 na = display_corner_normal(triangle, 0), nb = display_corner_normal(triangle, 1), nc = display_corner_normal(triangle, 2);
	mat3 world = mat3((model * vec4(a.xyz, 1.0)).xyz, (model * vec4(b.xyz, 1.0)).xyz, (model * vec4(c.xyz, 1.0)).xyz);
	mat3 seen = mat3((view * vec4(world[0], 1.0)).xyz, (view * vec4(world[1], 1.0)).xyz, (view * vec4(world[2], 1.0)).xyz);
	vec3 weights = display_cut(-vec3(seen[0].z, seen[1].z, seen[2].z), display_near(proj), int(VERTEX.y + 0.5));
	v_view = index;
	v_fade = display_overview(index) ? 1.0 : clamp(sadk_distance_fade(model[3].xyz - display_eye(view)), 0.0, 1.0);
	if (v_fade > 0.0 && dot(weights, vec3(1.0)) > 0.0 && display_front(proj, seen[0], seen[1], seen[2]) && fow_block_shown(model[3].xyz, 0u)) {
		vec4 clip = proj * vec4(seen * weights, 1.0);
		v_depth = display_depth(clip);
		v_uv = vec3(dot(vec3(a.w, b.w, c.w), weights), dot(vec3(na.w, nb.w, nc.w), weights), 1.0) / clip.w;
		v_world = world * weights / clip.w;
		v_light = mat3(light_at(model, na.xyz), light_at(model, nb.xyz), light_at(model, nc.xyz)) * weights / clip.w;
		VERTEX = display_vertex(clip, SCREEN_MATRIX * CANVAS_MATRIX);
	} else {
		VERTEX = vec2(0.0);
	}
}

void fragment() {
	float cover = display_cover(SCREEN_UV, v_depth, v_view);
	if (cover == 0.0) discard;
	vec3 world = v_world / v_uv.z;
	if (world.y < sadk_water_level && (clip_water || v_view == 1)) discard;
	vec4 t = texture(albedo_tex, v_uv.xy / v_uv.z);
	float alpha = t.a * v_fade;
	// the fade near the eye (objects/common.gdshaderinc, object_faded), as a weight: this layer is blended anyway
	if (sadk_objects_near_fade > 0.0)
		alpha *= smoothstep(sadk_objects_near_fade * 0.33, sadk_objects_near_fade, distance(world, display_eye(display_view(v_view))));
	COLOR = display_added(min(t.rgb * v_light / v_uv.z * fow_factor(sadk_to_d3d(world)), 1.0) * alpha, cover);
}
