// The terrain's layers on the graphics processor (docs/remake/renderer.md §10.6; TerrainGpu.cs): every cell triangle's layers
// (their patterns, masks and corners), the pattern table and the patterns' pictures. Included by the terrain's own shaders
// (gpu.gdshaderinc) and by what is blended over the ground and needs its colour (below.gdshaderinc).
#ifndef SADK_TERRAIN_LAYERS
#define SADK_TERRAIN_LAYERS
#include "vfs://shaders/terrain/surface.gdshaderinc"
#include "vfs://shaders/water/tint.gdshaderinc"
#include "vfs://shaders/sadk/axes.gdshaderinc"
global uniform sampler2DArray sadk_tg_layers : filter_nearest, repeat_disable;    // tiled along the chunks (tg_layer_texel)
global uniform ivec4 sadk_tg_layer_tiles;  // its tiles' shape (TileLayout.Shape)
global uniform sampler2D sadk_tg_patterns : filter_nearest, repeat_disable;
global uniform vec4 sadk_tg_tint_shallow;  // the under-water tint (tg_tint): shallow colour, w 1 when tinted
global uniform vec4 sadk_tg_tint_deep;     // deep colour
// The patterns' pictures, one array per size and format (TerrainGpu.Pictures: a compressed picture of at least 512 × 512
// texels as the file has it, a smaller or uncompressed one as RGBA8, which is exact); a layer's table row names array and layer.
global uniform sampler2DArray sadk_tg_pictures0 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures1 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures2 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures3 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures4 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures5 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures6 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures7 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures8 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures9 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures10 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures11 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures12 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures13 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures14 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures15 : filter_linear_mipmap_anisotropic, repeat_enable;

// A picture of the arrays: (array, layer) at a texture coordinate; nothing for array -1.
vec4 tg_picture(ivec2 at, vec2 uv) {
	vec3 c = vec3(uv, float(at.y));
	switch (at.x) {
		case 0: return texture(sadk_tg_pictures0, c);
		case 1: return texture(sadk_tg_pictures1, c);
		case 2: return texture(sadk_tg_pictures2, c);
		case 3: return texture(sadk_tg_pictures3, c);
		case 4: return texture(sadk_tg_pictures4, c);
		case 5: return texture(sadk_tg_pictures5, c);
		case 6: return texture(sadk_tg_pictures6, c);
		case 7: return texture(sadk_tg_pictures7, c);
		case 8: return texture(sadk_tg_pictures8, c);
		case 9: return texture(sadk_tg_pictures9, c);
		case 10: return texture(sadk_tg_pictures10, c);
		case 11: return texture(sadk_tg_pictures11, c);
		case 12: return texture(sadk_tg_pictures12, c);
		case 13: return texture(sadk_tg_pictures13, c);
		case 14: return texture(sadk_tg_pictures14, c);
		case 15: return texture(sadk_tg_pictures15, c);
	}
	return vec4(1.0);   // no picture: white, as an unset sampler of the patch meshes' materials
}

vec4 tg_picture_grad(ivec2 at, vec2 uv, vec2 gx, vec2 gy) {
	vec3 c = vec3(uv, float(at.y));
	switch (at.x) {
		case 0: return textureGrad(sadk_tg_pictures0, c, gx, gy);
		case 1: return textureGrad(sadk_tg_pictures1, c, gx, gy);
		case 2: return textureGrad(sadk_tg_pictures2, c, gx, gy);
		case 3: return textureGrad(sadk_tg_pictures3, c, gx, gy);
		case 4: return textureGrad(sadk_tg_pictures4, c, gx, gy);
		case 5: return textureGrad(sadk_tg_pictures5, c, gx, gy);
		case 6: return textureGrad(sadk_tg_pictures6, c, gx, gy);
		case 7: return textureGrad(sadk_tg_pictures7, c, gx, gy);
		case 8: return textureGrad(sadk_tg_pictures8, c, gx, gy);
		case 9: return textureGrad(sadk_tg_pictures9, c, gx, gy);
		case 10: return textureGrad(sadk_tg_pictures10, c, gx, gy);
		case 11: return textureGrad(sadk_tg_pictures11, c, gx, gy);
		case 12: return textureGrad(sadk_tg_pictures12, c, gx, gy);
		case 13: return textureGrad(sadk_tg_pictures13, c, gx, gy);
		case 14: return textureGrad(sadk_tg_pictures14, c, gx, gy);
		case 15: return textureGrad(sadk_tg_pictures15, c, gx, gy);
	}
	return vec4(1.0);
}

// A picture at one mipmap level, without the anisotropic filter and without derivatives, so it may be read in a branch.
vec4 tg_picture_lod(ivec2 at, vec2 uv, float lod) {
	vec3 c = vec3(uv, float(at.y));
	switch (at.x) {
		case 0: return textureLod(sadk_tg_pictures0, c, lod);
		case 1: return textureLod(sadk_tg_pictures1, c, lod);
		case 2: return textureLod(sadk_tg_pictures2, c, lod);
		case 3: return textureLod(sadk_tg_pictures3, c, lod);
		case 4: return textureLod(sadk_tg_pictures4, c, lod);
		case 5: return textureLod(sadk_tg_pictures5, c, lod);
		case 6: return textureLod(sadk_tg_pictures6, c, lod);
		case 7: return textureLod(sadk_tg_pictures7, c, lod);
		case 8: return textureLod(sadk_tg_pictures8, c, lod);
		case 9: return textureLod(sadk_tg_pictures9, c, lod);
		case 10: return textureLod(sadk_tg_pictures10, c, lod);
		case 11: return textureLod(sadk_tg_pictures11, c, lod);
		case 12: return textureLod(sadk_tg_pictures12, c, lod);
		case 13: return textureLod(sadk_tg_pictures13, c, lod);
		case 14: return textureLod(sadk_tg_pictures14, c, lod);
		case 15: return textureLod(sadk_tg_pictures15, c, lod);
	}
	return vec4(1.0);
}

// A pattern's transition mask (one texel of its row): its half texel (u, v), and the array and layer it lies in.
struct TerrainMask {
	vec2 half_texel;
	ivec2 picture;
};
TerrainMask tg_mask(int pattern) {
	vec4 t = texelFetch(sadk_tg_patterns, ivec2(4, pattern), 0);
	return TerrainMask(t.xy, ivec2(round(t.zw)));
}

// A cell sample's fine vertex in grid space (TerrainMesher.Corner).
vec2 tg_fine(ivec2 cell) { return vec2(4.0 * float(cell.x) + 2.0 * float(cell.y & 1), 4.0 * float(cell.y)); }

// A layer texel (column quad · 4 + texel, row quad row), from its tile.
vec4 tg_layer_texel(ivec2 t) { return texelFetch(sadk_tg_layers, sadk_tile_texel(t, sadk_tg_layer_tiles, 0), 0); }

// A corner cell of a cell quad's triangle t, in the order the layers name it (TerrainMesher.Triangle, tables S 007fad68 and
// S 007fad80).
ivec2 tg_corner(ivec2 quad, int t, int corner) {
	bool odd = (quad.y & 1) == 1;
	if (t == 0) return quad + (corner == 0 ? ivec2(0, 0) : corner == 1 ? ivec2(1, 0) : odd ? ivec2(1, 1) : ivec2(0, 1));
	if (odd) return quad + (corner == 0 ? ivec2(1, 1) : corner == 1 ? ivec2(0, 1) : ivec2(0, 0));
	return quad + (corner == 0 ? ivec2(0, 1) : corner == 1 ? ivec2(1, 0) : ivec2(1, 1));
}

// The cell quad (column, row) and its triangle at a grid point (tg_grid_of): the cell rows lie half a cell apart, the upward
// triangles stand on the row below, and an odd row's downward one belongs to the quad on its right (tg_corner).
vec3 tg_cell_triangle(float x, float y, float columns, float rows) {
	float row = clamp(floor(y / 4.0), 0.0, rows - 1.0);
	float odd = mod(row, 2.0);
	float up = clamp(y / 4.0 - row, 0.0, 1.0);
	float along = x / 4.0 - 0.5 * odd - 0.5 * up;
	float column = floor(along);
	float t = along - column < 1.0 - up ? 0.0 : 1.0;
	return vec3(clamp(column + odd * t, 0.0, columns - 1.0), row, t);
}

// The under-water tint of a height (TerrainDrawBatch::ComputeUnderwaterTint S 006bd770, whose constants these are): rgb the tint,
// a the share of the ground's own colour. White above the water; below it the preset's shallow colour turning into its deep one.
vec4 tg_tint(float y) {
	if (sadk_tg_tint_shallow.w < 0.5) return vec4(1.0);
	float d = (y + 0.05) / 7.0;
	if (d >= 0.0) return vec4(1.0);
	if (d <= -1.0) return vec4(0.0);
	float t = clamp(-sin(d * PI / 2.0), 0.0, 1.0);
	if (y > -10.0) t *= 0.97;
	if (y < -0.1) t = clamp(t, 0.07, 1.0);
	return vec4(mix(sadk_tg_tint_shallow.rgb, sadk_tg_tint_deep.rgb, t), 1.0 - t);
}

// The transition mask's coordinates at a world point around a blend corner (TerrainDrawBatch::AddPatch S 006bd940): two
// masks side by side, centred on the corner, the left for a pattern at two corners, the right for one at one corner.
vec2 tg_mask_uv(vec3 world, vec2 corner, bool one_corner, float half_texel_u, float half_texel_v) {
	float inv = 1.0 / (4.0 * sadk_tg_grid.x);
	float u = ((world.x - corner.x) * inv + 1.0) * 0.25 + (one_corner ? 0.5 : 0.0);
	float v = ((-world.z + corner.y) * inv + 1.0) * 0.5;
	return vec2(u + half_texel_u, v + half_texel_v);
}

// The width of a pixel on the ground (its base 2 logarithm), from the derivatives of its world point (taken outside a branch).
float tg_foot(vec3 dx, vec3 dy) { return 0.25 * log2(max(dot(dx.xz, dx.xz) * dot(dy.xz, dy.xz), 1e-24)); }

// One layer of the ground as what is blended over it needs it, mixed over the layers before it by its transition mask's cover: what
// the light multiplies and what it does not (display values). Its pictures lie at rest (no sway) and are read at one mipmap level;
// ground_over (display.gdshaderinc) follows the ground really drawn to first order, so that small difference is not seen. One
// texel of the pattern's row says all a plain type needs (TerrainGpu.WriteRow): x the picture's array + 16 (its layer + 2048
// what the type shows unlit) (-1: no picture, white), y and z its scale, w its mipmap level for a pixel one world unit wide. What
// it shows unlit is what types.xml says: 1 `glow`, the mean colour that replaces the lit one by the picture's alpha; 2 `tinted`,
// the under-water tint (tg_tint) and the water's own colour there; 0 neither.
void tg_ground_layer(int pattern, int kind, vec2 corner, vec3 world, float foot, vec4 tint, inout vec3 lit, inout vec3 unlit) {
	vec3 p = sadk_to_d3d(world);
	vec4 mask = vec4(0.5, 0.5, 0.5, 1.0);
	if (kind != 0) {
		TerrainMask m = tg_mask(pattern);
		// (the mask's picture spans sixteen grid steps by eight: tg_mask_uv)
		float level = -0.5 * log2(m.half_texel.x * m.half_texel.y * 512.0 * sadk_tg_grid.x * sadk_tg_grid.x) + foot;
		mask = tg_picture_lod(m.picture, tg_mask_uv(world, corner, kind == 1, m.half_texel.x, m.half_texel.y), level);
	}
	vec4 t = texelFetch(sadk_tg_patterns, ivec2(7, pattern), 0);
	int code = int(max(t.x, 0.0) + 0.5);
	int shows = code >> 15;
	vec4 b = tg_picture_lod(ivec2(t.x < 0.0 ? -1 : code & 15, (code >> 4) & 2047), p.xz * t.yz, t.w + foot);
	b.rgb = max(b.rgb + mask.r * 2.0 - 1.0, vec3(0.0));
	float share = shows == 1 ? b.a : shows == 2 ? 1.0 - tint.a : 0.0;
	vec3 glow = shows == 1 ? texelFetch(sadk_tg_patterns, ivec2(6, pattern), 0).rgb : shows == 2 ? water_tinted(tint.rgb, tint.rgb, p) : vec3(0.0);
	lit = mix(lit, b.rgb * (1.0 - share), mask.a);
	unlit = mix(unlit, glow * share, mask.a);
}
#endif
