// The ground's colours worked out on display values (docs/remake/renderer.md §10.6 "On display values"). The original lights,
// mixes and blends what the screen shows: a ground pixel is
//     shown = D · a + e,    D = lightColor · saturate(N . L) · shadow + ambient
// (terrain_shader.fx: `a` the lit texture, `e` what replaces it unlit: lava, ice, the swamp's sky, the under-water tint), and a
// layer over it is shown = lerp(below, layer, alpha) in the 8-bit picture. Godot adds and blends linear light, where the same
// half and half comes out lighter (0.2 and 0.6 show 0.46 instead of 0.4). So the ground's shaders keep `a` and `e` in display
// values, mix them there, and hand Godot linear values whose sum is the original's:
//   ground_split   an opaque pixel: the ALBEDO and EMISSION with ALBEDO · light + EMISSION = lin(D · a + e)
//   ground_over    a pixel blended over ground whose a and e are known (the lower layers of the same cell triangle): the
//                  ALBEDO, EMISSION and ALPHA that Godot's blend_mix turns into lin(lerp(below, layer, alpha))
// Nothing is read back from the screen. With e = 0 both are exact in any light: lin(D · a) = lin(D) · lin(a). With e they are
// exact at two lights, the sun's and its shadow's on level ground, and follow a straight line through them on a slope and in a
// shadow's soft edge, on average less than 1 of 255 off, at most about 7 (a steep slope, half unlit). (The light of every slope
// would be exact there too, and costs an Intel UHD 630 about 2 ms at the vertices.)
#ifndef SADK_GROUND_DISPLAY
#define SADK_GROUND_DISPLAY
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"

// The light on a level ground in the sun's shadow and in the sun: as the original adds it (D, display values), and as the pass's
// light() or Godot's hands it to the picture (linear).
struct GroundLight {
	vec3 shade_d;
	vec3 lit_d;
	vec3 shade;
	vec3 lit;
};

// The light of the view being drawn (SADK_GROUND_LIGHT, which only a processor function can read).
GroundLight ground_light(mat4 columns) {
	GroundLight g;
	g.shade_d = columns[0].rgb;
	g.lit_d = columns[1].rgb;
	g.shade = columns[2].rgb;
	g.lit = columns[3].rgb;
	return g;
}

// The albedo and emission whose linear light is `shade` in the shadow's light and `lit` in the sun's (neither is negative).
vec3 ground_line(GroundLight g, vec3 shade, vec3 lit, out vec3 emission) {
	vec3 albedo = max(lit - shade, vec3(0.0)) / max(g.lit - g.shade, vec3(1e-6));
	emission = lit - albedo * g.lit;
	// a line that would need negative light at no light: the lit value kept, nothing unlit
	albedo = mix(albedo, lit / max(g.lit, vec3(1e-6)), lessThan(emission, vec3(0.0)));
	emission = max(emission, vec3(0.0));
	return albedo;
}

// An opaque ground pixel shown as D · a + e.
vec3 ground_split(GroundLight g, vec3 a, vec3 e, out vec3 emission) {
	return ground_line(g, sadk_lin(g.shade_d * a + e), sadk_lin(g.lit_d * a + e), emission);
}

// The share of what lies below that a blend keeps: the change of the linear picture, lin(lerp(below, layer, alpha)), with the
// linear value below, (1 - alpha) · (shown / below)^1.2, the smallest over the channels. The picture then follows the original to
// first order where what lies there differs from the ground worked out (an object under it, another normal), and a layer whose
// alpha runs out leaves what is below untouched. Never more than 1.3 · (1 - alpha), so that something bright over ground worked
// out dark (a white plant under the water) does not come out much brighter than in the original, nor than 1 - 0.7 · alpha, so that
// a bright layer keeps enough ALPHA to carry its light. (Both values are given in display and in linear values: the power is their
// quotient.)
float ground_keep(vec3 shown, vec3 shown_lin, vec3 below, vec3 below_lin, float alpha) {
	vec3 k = (1.0 - alpha) * (shown_lin / max(shown, vec3(1e-4))) * (max(below, vec3(1e-4)) / max(below_lin, vec3(1.6e-9)));
	return clamp(min(k.r, min(k.g, k.b)), 0.0, min(1.3 * (1.0 - alpha), 1.0 - 0.7 * alpha));
}

// A layer (a, e: already multiplied by its alpha) blended over ground shown as D · below_a + below_e. Returns ALPHA.
float ground_over(vec3 a, vec3 below_a, float alpha, out vec3 albedo) {
	// without anything unlit: the light is a common factor
	vec3 shown = max(below_a * (1.0 - alpha) + a, vec3(0.0));
	vec3 shown_lin = sadk_lin(shown), below_lin = sadk_lin(below_a);
	float keep = ground_keep(shown, shown_lin, below_a, below_lin, alpha);
	float cover = 1.0 - keep;
	albedo = max(shown_lin - keep * below_lin, vec3(0.0)) / max(cover, 1e-4);
	return cover;
}

float ground_over_unlit(GroundLight g, vec3 a, vec3 e, vec3 below_a, vec3 below_e, float alpha, out vec3 albedo, out vec3 emission) {
	vec3 shown_a = below_a * (1.0 - alpha) + a, shown_e = below_e * (1.0 - alpha) + e;
	vec3 lit = max(g.lit_d * shown_a + shown_e, vec3(0.0)), shade = max(g.shade_d * shown_a + shown_e, vec3(0.0));
	vec3 below_lit = max(g.lit_d * below_a + below_e, vec3(0.0)), below_shade = max(g.shade_d * below_a + below_e, vec3(0.0));
	vec3 lit_lin = sadk_lin(lit), shade_lin = sadk_lin(shade), below_lit_lin = sadk_lin(below_lit), below_shade_lin = sadk_lin(below_shade);
	float keep = min(ground_keep(lit, lit_lin, below_lit, below_lit_lin, alpha), ground_keep(shade, shade_lin, below_shade, below_shade_lin, alpha));
	float cover = 1.0 - keep;
	albedo = ground_line(g, max(shade_lin - keep * below_shade_lin, vec3(0.0)), max(lit_lin - keep * below_lit_lin, vec3(0.0)), emission)
		/ max(cover, 1e-4);
	emission /= max(cover, 1e-4);
	return cover;
}
#endif
