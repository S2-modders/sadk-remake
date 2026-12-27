shader_type canvas_item;
// Every pass of particle_shader.fx (sadk-resurrected docs/sim/particles.md §3.11) in the display pass
// (display.gdshaderinc). One shader draws them all, because its blend can both add and mix (sadk/display.gdshaderinc), so
// the particles of all effects are one draw in their order, however fire and smoke alternate.
render_mode unshaded, blend_premul_alpha, skip_vertex_transform;
#include "vfs://shaders/particles/display.gdshaderinc"

void fragment() {
	float cover = display_cover(SCREEN_UV, v_depth, v_view);
	if (cover == 0.0) discard;
	vec4 t = pfx_texel();
	vec4 c = v_colour;
	if (v_pass == 3) {
		// FlatDecalAdditive: One / One, rgb = c.rgb tex.rgb c.a; the texture's alpha has no effect
		COLOR = display_added(c.rgb * t.rgb * c.a, cover);
	} else if (v_pass == 0) {
		// FlatDecal: SrcAlpha / InvSrcAlpha, rgb = saturate((ambient + light) c.rgb) tex.rgb, a = c.a tex.a
		COLOR = display_mixed(c.rgb * t.rgb, c.a * t.a, cover);
	} else if (v_pass == 5) {
		// FlatDecalAlphaTest (no shipped effect uses it): not blended, alpha test >= 128, the colour as pass 0
		if (c.a * t.a < 128.0 / 255.0) discard;
		COLOR = display_mixed(c.rgb * t.rgb, 1.0, cover);
	} else if (v_pass == 4) {
		// FlatNormal (no shipped effect uses it): SrcAlpha / InvSrcAlpha, the atlas is a normal map:
		// rgb = (light saturate(N . -L) + ambient) c.rgb, a = c.a
		COLOR = display_mixed(pfx_light(dot(2.0 * t.rgb - 1.0, -sadk_light_dir)) * c.rgb, c.a, cover);
	} else {
		// Spherical and VolumeSphere: SrcAlpha / InvSrcAlpha, rgb = c.rgb tex.rgb (light saturate(fDot) + ambient), a = c.a tex.a
		COLOR = display_mixed(c.rgb * t.rgb * pfx_light(pfx_sphere_dot()), c.a * t.a, cover);
	}
}
