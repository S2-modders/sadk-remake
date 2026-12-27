shader_type spatial;
// Streets and their crossings: street_shader.fx, pass RenderStreet (sadk-resurrected docs/sim/world-objects-rendering.md
// §3.6, §3.8, §3.15): depth test without depth write, blended (srcAlpha, 1 - srcAlpha); the light vector into the strip's
// tangent space, N from the normal map (sampler 1), then the common pixel formula
//     rgb = (ambient + lightColor * saturate(N . -L) * shadow) * tex.rgb,   a = tex.a
// Its border is blended with the ground on display values, as the original's picture is (terrain/below.gdshaderinc: the ground's
// colour there from the terrain's own data; terrain/display.gdshaderinc).
// The original pulls streets toward the camera by shifting the near plane from 1.0 to 1.1 (depthBias 0.1, the CVar
// "Street/DepthBias"; S 006c3ab0, S 004d9e10: about 3.4 units at 40); here the vertex moves depth_bias units toward the eye,
// the remake's own 0.1: a full pull would cover what Godot draws before the transparent streets (the original draws the
// streets first, S 0067eb20, without z write, so nothing later is covered). The mesh is built in world space (StreetMesher.cs); TANGENT is the
// strip's side vector (u), the binormal runs along the street (v) [inferred: the normal map's channel convention].
// The strip is laid on the drawn surface, and every vertex moves onto the level of detail the terrain draws under it
// (terrain/lod.gdshaderinc, GroundLevels: CUSTOM0 to CUSTOM3), so a coarser level away from the eye does not cover it; the
// original's near-plane pull hides that instead.
render_mode blend_mix, depth_draw_never, cull_disabled;
#include "vfs://shaders/sadk/ground_layer.gdshaderinc"
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/axes.gdshaderinc"
#include "vfs://shaders/sadk/shadow.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/normal_map.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
#include "vfs://shaders/terrain/occlusion.gdshaderinc"
#include "vfs://shaders/overlay/markers.gdshaderinc"
#include "vfs://shaders/buildings/plot_cover.gdshaderinc"
#include "vfs://shaders/terrain/lod.gdshaderinc"
#include "vfs://shaders/terrain/display.gdshaderinc"
#if CURRENT_RENDERER != RENDERER_COMPATIBILITY
#include "vfs://shaders/terrain/below.gdshaderinc"
#endif
// street_shader.fx samples u clamped and v wrapped (ADDRESS_MODE_U0/U1 Clamp, V0/V1 Wrap): the strip's two edges must not
// blend with each other (their normals tilt opposite ways), so u is clamped by the sampler and v is wrapped by hand, with the
// unwrapped derivatives so the mip level and the anisotropy stay the ones the wrap would give. Godot has no address mode per
// axis, so the sampler clamps v too: at each whole-number v the filter's footprint is clamped instead of wrapped, a
// discontinuity of about one texel per tile at mip 0 (more at coarser mips), [inferred] invisible on the shipped tiles.
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D normal_tex : filter_linear_mipmap_anisotropic, repeat_disable;
uniform bool has_normal = true;
uniform float depth_bias = 0.1;
// STREET_COLOR_MODIFIER: the preview tints (RenderStreetUnderConstruction); white for built streets
uniform vec4 color_modifier = vec4(1.0);
#ifdef SADK_GODOT_LIGHT
// Godot's light (the light model setting): the texture's surface map and height map (sadk/material.gdshaderinc; the
// street's own normal map stays). The
// height gives the strip a relief of `relief` world units: the eye's ray is followed into it (parallax occlusion), the
// sun's ray out of it (the relief's own shadow), and the hollows are darkened
#include "vfs://shaders/sadk/material.gdshaderinc"
uniform sampler2D material_surface_tex : hint_default_white, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D height_tex : hint_default_white, filter_linear_mipmap, repeat_disable;
uniform bool has_material = false;
uniform bool has_height = false;
uniform float relief = 0.0;
const int STREET_RELIEF_STEPS = 24;
const int STREET_SHADOW_STEPS = 10;
// the share of the sun's light the relief lets through at the pixel (fragment to light)
varying float v_relief_light;
float street_height(vec2 uv, vec2 dx, vec2 dy) { return textureGrad(height_tex, vec2(uv.x, fract(uv.y)), dx, dy).r; }
#endif
varying vec3 v_world;
varying vec3 v_n;
varying vec3 v_t;
varying vec3 v_b;

void vertex() {
	// onto the terrain's drawn level (the mesh is in world space: the model matrix only moves it)
	VERTEX.y += sadk_ground_level_offset((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz, CUSTOM0, CUSTOM1, CUSTOM2, CUSTOM3);
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_n = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	v_t = normalize((MODEL_MATRIX * vec4(TANGENT, 0.0)).xyz);
	v_b = normalize((MODEL_MATRIX * vec4(BINORMAL, 0.0)).xyz);
	POSITION = sadk_pulled_position(MODELVIEW_MATRIX, PROJECTION_MATRIX, VERTEX, depth_bias);
}

void fragment() {
	// the derivatives before the discard: they need the whole pixel quad in uniform control flow
	vec2 uv = vec2(UV.x, fract(UV.y));
	vec2 dx = dFdx(UV), dy = dFdy(UV);
	vec3 px = dFdx(v_world), py = dFdy(v_world);
	// cut off under the building plots, which the original blends over it (buildings/plot_cover.gdshaderinc)
	float uncovered = sadk_plot_uncovered(v_world);
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && v_world.y < sadk_water_level) discard;
#ifdef SADK_GODOT_LIGHT
	v_relief_light = 1.0;
	float hollow = 1.0;
	if (has_height && relief > 0.0) {
		// the texture coordinates a step along the strip's side (jt) and along the street (jb) moves, from the pixel's
		// derivatives: the strips differ in width and stretch
		vec2 a = vec2(dot(px, v_t), dot(px, v_b)), c = vec2(dot(py, v_t), dot(py, v_b));
		float det = a.x * c.y - a.y * c.x;
		if (abs(det) > 1e-12) {
			vec2 jt = (dx * c.y - dy * a.y) / det, jb = (dy * a.x - dx * c.x) / det;
			vec3 eye = normalize(CAMERA_POSITION_WORLD - v_world);
			vec2 run = -vec2(dot(eye, v_t), dot(eye, v_b)) / max(dot(eye, v_n), 0.25);
			vec2 along = jt * run.x + jb * run.y;
			vec2 suv = UV;
			float step = relief / float(STREET_RELIEF_STEPS);
			float d = 0.0, prev_d = 0.0;
			float surf = (1.0 - street_height(suv, dx, dy)) * relief, prev_surf = surf;
			for (int i = 0; i < STREET_RELIEF_STEPS && surf > d; i++) {
				prev_d = d;
				prev_surf = surf;
				d += step;
				surf = (1.0 - street_height(suv + along * d, dx, dy)) * relief;
			}
			float fa = prev_surf - prev_d, fb = surf - d;
			float hit = d <= 0.0 ? 0.0 : mix(prev_d, d, clamp(fa / max(fa - fb, 1e-5), 0.0, 1.0));
			suv += along * hit;
			float h0 = street_height(suv, dx, dy);
			// toward the sun: what stands above the ray on its way out of the relief shades the pixel
			vec3 sun = -sadk_from_d3d(sadk_light_dir);
			float up = dot(sun, v_n);
			if (up > 0.02) {
				vec2 out_run = vec2(dot(sun, v_t), dot(sun, v_b)) / up;
				vec2 out_along = (jt * out_run.x + jb * out_run.y) * relief;
				float over = 0.0;
				for (int i = 1; i <= STREET_SHADOW_STEPS; i++) {
					float rise = (1.0 - h0) * float(i) / float(STREET_SHADOW_STEPS);
					over = max(over, street_height(suv + out_along * rise, dx, dy) - (h0 + rise));
				}
				v_relief_light = 1.0 - clamp(over * 8.0, 0.0, 1.0);
			}
			hollow = mix(0.5, 1.0, smoothstep(0.0, 0.6, h0));
			uv = vec2(suv.x, fract(suv.y));
		}
	}
#endif
	vec4 t = textureGrad(albedo_tex, uv, dx, dy) * color_modifier;
	vec3 n = v_n;
	if (has_normal) {
		vec3 nt = sadk_unpack_normal(textureGrad(normal_tex, uv, dx, dy));
		n = normalize(v_t * nt.x + v_b * nt.y + v_n * nt.z);
	}
	// the light() below reads the bumped normal through NORMAL (view space)
	NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
	// the selection markers' light lies on the street as on the ground (overlay/markers.gdshaderinc), added to what is shown
	vec3 marked = sadk_markers_shown(v_world, CAMERA_VISIBLE_LAYERS);
	float cover = t.a * uncovered;
	vec3 albedo, emission = vec3(0.0);
	bool over = false;
#if CURRENT_RENDERER != RENDERER_COMPATIBILITY
	// the border, where the ground shows through (the Compatibility renderer's picture holds display values: plain blending)
	if (cover > 0.0 && cover < 0.996) {
		vec3 ground, ground_unlit;
		over = ground_below(v_world, px, py, ground, ground_unlit);
		if (over)
			ALPHA = ground_over_unlit(ground_light(SADK_GROUND_LIGHT), t.rgb * cover, marked * cover,
				ground, ground_unlit + marked, cover, albedo, emission);
	}
#endif
	if (!over) {
		albedo = sadk_lin(t.rgb);
		if (any(greaterThan(marked, vec3(0.0)))) albedo = ground_split(ground_light(SADK_GROUND_LIGHT), t.rgb, marked, emission);
		ALPHA = cover;
	}
	// darkened as the ground under it (the baked ambient occlusion; 1 with the setting Off)
	ALBEDO = albedo * sadk_ground_occlusion_factor(v_world);
	EMISSION = emission;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
#ifdef SADK_GODOT_LIGHT
	AO = hollow;
	AO_LIGHT_AFFECT = SADK_MATERIAL_AO_LIGHT;
	if (has_material) {
		vec2 surface = textureGrad(material_surface_tex, uv, dx, dy).rg;
		ROUGHNESS = surface.r;
		SPECULAR = SADK_MATERIAL_SPECULAR;
		AO *= surface.g;
	}
#endif
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, v_world);
}

#ifndef SADK_GODOT_LIGHT
void light() {
	vec3 nw = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
	vec3 l = sadk_from_d3d(sadk_light_dir);
	vec3 direct = clamp(clamp(dot(nw, -l), 0.0, 1.0) * SADK_LIGHT_COLOR, 0.0, 1.0);
	DIFFUSE_LIGHT = sadk_lin(SADK_AMBIENT + direct * sadk_shadow_factor(ATTENUATION));
}
#else
// Godot's diffuse term, the sun's part cut by the relief's own shadow
void light() {
	DIFFUSE_LIGHT += LIGHT_COLOR * (clamp(dot(NORMAL, LIGHT), 0.0, 1.0) * ATTENUATION / PI) * v_relief_light;
}
#endif
