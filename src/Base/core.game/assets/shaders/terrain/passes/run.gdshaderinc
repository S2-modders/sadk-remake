// One run of a cell triangle's layers on the terrain drawn on the graphics processor (renderer.md §10.6; included by
// passes/solid and passes/blend where TERRAIN_GPU is defined): each layer's pictures sampled, its type part's surface
// worked out, the layers composited in drawing order by their masks (the solid layer covers, a blend layer through its
// transition mask, whose red channel brightens or darkens the seam), and the result lit once. The lit and the unlit parts are
// mixed on display values, as the original's picture blends its passes (terrain/display.gdshaderinc), the normal maps and
// specular values by the same weights; the first run is opaque. A later one is blended over the runs below it with the run's
// coverage: it works the lower layers' colour out too (their pictures and masks, at rest) and hands Godot what its blend of
// linear light turns into the original's blend of display values.
#ifdef SADK_GODOT_LIGHT
#include "vfs://shaders/sadk/material.gdshaderinc"
#endif
void fragment() {
	// the mirror view draws only what lies above the water (the original's user clip plane 0)
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && wpos.y < sadk_water_level) discard;
	// the pixel's view, for a type part that reflects (sadk/reflection.gdshaderinc)
	SadkView view = sadk_view(VERTEX, VIEW_MATRIX, INV_VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX);
	vec3 p0 = sadk_to_d3d(wpos);
	vec3 cam = sadk_to_d3d(CAMERA_POSITION_WORLD);
	if (sadk_terrain_normal_on && baked_weight > 0.0) {
		vec3 n = terrain_light_normal((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz, wpos);
		NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
		TANGENT = normalize((VIEW_MATRIX * vec4(cross(cross(n, vec3(1.0, 0.0, 0.0)), n), 0.0)).xyz);
		BINORMAL = cross(NORMAL, TANGENT);
	}
	// the blend layers' masks first: a blended run whose own layers cover nothing here is discarded before anything else is read (as the
	// patch meshes' blend passes do). A layer is not skipped where its own mask is empty: the pixels of a quad would take
	// different paths, and the texture reads after it would lose their derivatives
	vec4 mask_light = vec4(0.5), mask_cover = vec4(1.0);   // the masks' brightness (their red channel) and cover (their alpha)
	int layers = tg_pattern.y < 0 ? 1 : tg_pattern.z < 0 ? 2 : tg_pattern.w < 0 ? 3 : 4;
#ifdef TERRAIN_BLEND_PASS
	// the runs below have the first layers (gpu.gdshaderinc), at least one
	int first = tg_kind.y < TG_BELOW ? 1 : tg_kind.z < TG_BELOW ? 2 : 3;
#else
	const int first = 0;
#endif
	float any_cover = 0.0, through = 1.0;   // through: how much shows of what lies below the run
	for (int i = first; i < layers; i++) {
		if (tg_kind[i] != 0) {
			TerrainMask m = tg_mask(tg_pattern[i]);
			vec4 mask = tg_picture(m.picture, tg_mask_uv(wpos, tg_corner_of(i), tg_kind[i] == 1, m.half_texel.x, m.half_texel.y));
			mask_light[i] = mask.r;
			mask_cover[i] = mask.a;
		}
		any_cover = max(any_cover, mask_cover[i]);
		through *= 1.0 - mask_cover[i];
	}
#ifdef TERRAIN_BLEND_PASS
	float foot = tg_foot(dFdx(wpos), dFdy(wpos));
	if (any_cover <= 0.0) discard;
#if CURRENT_RENDERER != RENDERER_COMPATIBILITY
	// the lit and unlit part of the ground below, where it shows through: its layers at rest and at one mipmap level
	vec3 below_lit = vec3(0.0), below_unlit = vec3(0.0);
	if (through > 0.002)
		for (int i = 0; i < first; i++)
			tg_ground_layer(tg_pattern[i], tg_kind[i] - TG_BELOW, tg_corner_of(i), wpos, foot, COLOR, below_lit, below_unlit);
#endif
#endif
#ifdef SADK_GODOT_LIGHT
	// Godot's light: each layer's material map (roughness, occlusion; its normal where the pattern has none), mixed as the colours
	float rough = 0.0, occlusion = 0.0;
#endif
	// the run's lit and unlit part, each times its coverage (display values; linear emission of a look that hands over linear
	// values)
	vec3 lit = vec3(0.0), unlit = vec3(0.0), glow = vec3(0.0), normal_map = vec3(0.0);
	float cover = 0.0, mask_spec = 0.0;
	vec2 spec_values = vec2(0.0);
	for (int i = first; i < layers; i++) {
		int pattern = tg_pattern[i];
		float a = mask_cover[i];
		TerrainLayer layer = tg_layer(pattern);
		vec3 p = terrain_parallax(layer, p0, cam);
		vec2 uv = terrain_uv(p.xz * layer.scales.xy, p);
		vec4 d = tg_picture(layer.pictures.xy, uv);
		vec3 rgb = d.rgb;
		if (tg_kind[i] != 0) rgb += mask_light[i] * 2.0 - 1.0;
		vec4 nm = terrain_normal_at(layer, terrain_uv(p.xz * layer.scales.zw, p));
		vec3 e;
		vec3 s = terrain_surface(layer, view, max(rgb, vec3(0.0)), d.a, p, cam, uv, nm, COLOR, e);
#ifdef TERRAIN_SURFACE_DISPLAY
		unlit = unlit * (1.0 - a) + e * a;
#else
		s = sadk_gamma(s);
		glow = glow * (1.0 - a) + e * a;
#endif
		lit = lit * (1.0 - a) + s * a;
		vec3 layer_normal = layer.pictures.z >= 0 ? nm.rgb : vec3(0.5, 0.5, 1.0);
#ifdef SADK_GODOT_LIGHT
		ivec4 material = tg_material(pattern);
		// a pattern's own normal map stays (a ploughed field's ridges are only there); the material's serves one without
		if (material.x >= 0 && layer.pictures.z < 0) layer_normal = vec3(tg_picture(material.xy, uv).rg, 1.0);
		vec2 surface = material.z >= 0 ? tg_picture(material.zw, uv).rg : vec2(1.0);
		rough = rough * (1.0 - a) + surface.r * a;
		occlusion = occlusion * (1.0 - a) + surface.g * a;
#endif
		normal_map = normal_map * (1.0 - a) + layer_normal * a;
		mask_spec = mask_spec * (1.0 - a) + nm.a * a;
		spec_values = spec_values * (1.0 - a) + layer.values.xy * a;
		cover = cover * (1.0 - a) + a;
	}
	float inv = cover > 0.0 ? 1.0 / cover : 0.0;
	NORMAL_MAP = normal_map * inv;
	spec_mask = mask_spec * inv;
	terrain_spec = spec_values * inv;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
#ifdef SADK_GODOT_LIGHT
	ROUGHNESS = cover > 0.0 ? rough * inv : 1.0;
	SPECULAR = SADK_MATERIAL_SPECULAR;
	AO = cover > 0.0 ? occlusion * inv : 1.0;
	AO_LIGHT_AFFECT = SADK_MATERIAL_AO_LIGHT;
#endif
	// the selection markers' light on top of the ground and of what lies below it alike (overlay/markers.gdshaderinc)
	vec3 marked = sadk_markers_shown(wpos, CAMERA_VISIBLE_LAYERS);
	vec3 albedo, emission = vec3(0.0);
#if defined(TERRAIN_BLEND_PASS) && CURRENT_RENDERER != RENDERER_COMPATIBILITY
	unlit += marked * cover;
	below_unlit += marked;
	if (any(greaterThan(unlit + below_unlit, vec3(0.0))))
		ALPHA = ground_over_unlit(ground_light(SADK_GROUND_LIGHT),
			lit, unlit, below_lit, below_unlit, cover, albedo, emission);
	else
		ALPHA = ground_over(lit, below_lit, cover, albedo);
	EMISSION = emission + glow / max(ALPHA, 1e-4);
#else
	// (the Compatibility renderer's picture holds display values: its blend_mix is the original's)
	lit *= inv;
	unlit = unlit * inv + marked;
	if (any(greaterThan(unlit, vec3(0.0))))
		albedo = ground_split(ground_light(SADK_GROUND_LIGHT), lit, unlit, emission);
	else
		albedo = sadk_lin(lit);
	EMISSION = emission + glow * inv;
#ifdef TERRAIN_BLEND_PASS
	ALPHA = cover;
#endif
#endif
	ALBEDO = albedo;
	ALBEDO *= sadk_ground_occlusion_factor(wpos);
	ALBEDO = terrain_debug(ALBEDO, UV);
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, wpos);
}
