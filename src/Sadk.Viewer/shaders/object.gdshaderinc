// Models from .KEX files: texture times the original's light (original_light.gdshaderinc).
// Variants, defined before this file is included (ShaderFiles.Object):
//   DECAL           a building's ground decal (house_decal): blended by the texture's alpha, no depth write, no
//                   alpha test
//   ALPHA_TEST      an opaque cutout below alpha 0.5 (texture with alpha): Godot's alpha scissor (depth, shadows and
//                   the opaque pass, no sorting), with alpha to coverage, which smooths the cut edge when MSAA is on
// Back faces are culled as in the original's main view (D3DCULL_CW).
#if defined(DECAL)
render_mode cull_back, blend_mix, depth_draw_never;
#elif defined(ALPHA_TEST)
render_mode cull_back, alpha_to_coverage;
#else
render_mode cull_back;
#endif

uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_tex = false;
uniform vec3 tint = vec3(1.0);

#include "res://shaders/original_light.gdshaderinc"

void vertex() {
	vec3 nw = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz * normal_scale;
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw);
}

void fragment() {
	vec4 t = has_tex ? texture(albedo_tex, UV) : vec4(tint, 1.0);
	ALBEDO = pow(max(t.rgb, vec3(0.0)), vec3(2.2));
#if defined(ALPHA_TEST)
	ALPHA = t.a;
	ALPHA_SCISSOR_THRESHOLD = 0.5;
	ALPHA_ANTIALIASING_EDGE = 0.3;
	ALPHA_TEXTURE_COORDINATE = UV * vec2(textureSize(albedo_tex, 0));
#elif defined(DECAL)
	ALPHA = t.a;
#endif
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
