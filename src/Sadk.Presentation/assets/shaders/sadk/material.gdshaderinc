// A surface's material maps under Godot's light (the light model setting, SADK_GODOT_LIGHT; docs/remake/renderer.md §25 item 5):
// pictures beside a texture (RenderContext.MaterialMap; the conversion generates them, a mod may bring its own), sampled
// with the texture's own coordinates:
//     <name>.normal    R, G   the normal's x and y in the texture's own frame (x along +u, y along +v), z is worked out
//     <name>.surface   R      the roughness,   G   the occlusion (1 open)
//     <name>.height    R      a tiling texture's height (1 the top)
// The frame is taken from the pixel's derivatives, so a mesh needs no tangents.
#ifndef SADK_MATERIAL
#define SADK_MATERIAL
// how much of the occlusion the direct light loses too (Godot's AO_LIGHT_AFFECT)
const float SADK_MATERIAL_AO_LIGHT = 0.35;
// the specular strength of a surface with a material map: the original's textures carry their highlights painted in, and
// Godot's default (0.5) lays a grey sheen of sun and sky over them
const float SADK_MATERIAL_SPECULAR = 0.08;

// the map's normal in the texture's frame
vec3 sadk_material_normal(vec4 map) {
	vec2 xy = map.rg * 2.0 - 1.0;
	return vec3(xy, sqrt(max(1.0 - dot(xy, xy), 0.0)));
}

// the view-space normal `n` of the surface at the view-space point `p`, bent by the map's normal `m` along the texture
// coordinates `uv`; n itself where the coordinates do not change over the pixel
vec3 sadk_material_bend(vec3 n, vec3 p, vec2 uv, vec3 m) {
	vec3 dp1 = dFdx(p), dp2 = dFdy(p);
	vec2 du1 = dFdx(uv), du2 = dFdy(uv);
	vec3 a = cross(dp2, n), b = cross(n, dp1);
	vec3 t = a * du1.x + b * du2.x;
	vec3 s = a * du1.y + b * du2.y;
	float len = max(dot(t, t), dot(s, s));
	if (len <= 0.0) return n;
	float inv = inversesqrt(len);
	return normalize(t * inv * m.x + s * inv * m.y + n * m.z);
}
#endif
