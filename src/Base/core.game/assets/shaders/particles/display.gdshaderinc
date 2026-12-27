// What a shader of particles shares in the display pass (sadk/display.gdshaderinc; docs/remake/renderer.md §16.2): one
// particle's quad, its atlas rectangle and its colour, all in the original's display values, and the light of the passes of
// particle_shader.fx. The motion is computed on the processor (Particles/ParticleBodies.cs), which sends the particles sorted,
// far to near (Particles/ParticleField.cs), eight floats each (Particles/ParticleBodies.cs, Put):
//   MODEL_MATRIX[0].x, [1].x, [2].x  the position P in Godot's world
//   MODEL_MATRIX[3].x                the curved alpha, not yet limited
//   MODEL_MATRIX[0].y, [1].y         camera-facing: the size, 0; flat: the quad's v axis (x, z), as long as the size
//   MODEL_MATRIX[2].y                the curved colour in 8 bits: red x 65536 + green x 256 + blue
//   MODEL_MATRIX[3].y                256 x the emitter's row in `emitters` + the flip-book's frame
// The quad comes as a fan of five vertices (VERTEX.x the number): a flat one the near plane cuts has up to five corners.
// They are the original's (FillVertices S 004f0530): P + x A + y B, with the viewing camera's right and up for A and B, or
// up x d and d on the ground; the colour with the distance fade, limited to 0..1 and rounded to 8 bits as the D3DCOLOR pack
// does (S 004a8380), and lit in the passes that light the vertex.
// A shader of a mod includes this file and writes fragment(), as particles/display.gdshader does for every pass of the
// base game; visuals/particles.xml names it for a pass.
#include "vfs://shaders/sadk/display.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"

// [data]\gfx\particles_texture.tga (ParticleManager::InitResources S 004e0ad0), sampler 0: wrap, linear, one level
uniform sampler2D atlas : filter_linear, repeat_enable;
// the normals of passes 1 and 2, sampler 1: the original binds no texture there (Texture::LinkToStage(-1) S 004e7520 in
// ParticleManager::RenderAll S 004dfdc0), which reads (0, 0, 0, 1), so black, unless visuals/particles.xml names one
uniform sampler2D sphere_normal : filter_linear, repeat_enable, hint_default_black;
// what the particles of an emitter share (Particles/EmitterTable.cs), two texels a row:
//   u0, v0, u1, v1 of the first frame
//   the width of a frame; 2 x the pass (0..5), + 1 for a flat quad (GroundDecal, GroundDecalAnimated); the volume's bottom and
//   height (pass 2)
uniform sampler2D emitters : filter_nearest, repeat_disable, hint_default_black;

varying vec3 v_uv;                          // u, v, 1, each / w
varying float v_depth;
varying flat int v_view;
varying flat int v_pass;
varying flat vec4 v_colour;
varying vec2 v_corner;                      // passes 1 and 2: the sphere map's coordinates
varying flat vec3 v_light;                  // toward the light in the camera's axes (right, up, toward the viewer)
varying vec4 v_volume;                      // pass 2

vec4 pfx_pack(vec4 c) { return floor(clamp(c, 0.0, 1.0) * 255.0 + 0.5) / 255.0; }

vec2 pfx_quad_corner(int i) { return vec2(i == 1 || i == 2 ? 0.5 : -0.5, i < 2 ? -0.5 : 0.5); }

// Corner k of the fan: of the whole quad, or of what the near plane leaves of one whose depth is `at` in its middle and grows by
// `slope` along its axes, as the original's clipping does. A quad wholly before the plane gives one point.
vec2 pfx_corner(int k, float at, vec2 slope, float near) {
	if (at - 0.5 * (abs(slope.x) + abs(slope.y)) > near) return pfx_quad_corner(min(k, 3));
	vec2 left[5];
	int n = 0;
	for (int i = 0; i < 4; i++) {
		vec2 a = pfx_quad_corner(i), b = pfx_quad_corner((i + 1) & 3);
		float da = at + dot(a, slope) - near, db = at + dot(b, slope) - near;
		if (da >= 0.0) left[n++] = a;
		if ((da >= 0.0) != (db >= 0.0)) left[n++] = mix(a, b, da / (da - db));
	}
	return n < 3 ? vec2(0.0) : left[min(k, n - 1)];
}

void vertex() {
	int index = display_index(CANVAS_MATRIX);
	mat4 view = display_view(index), proj = display_proj(index);
	vec3 p = vec3(MODEL_MATRIX[0].x, MODEL_MATRIX[1].x, MODEL_MATRIX[2].x);
	vec2 b = vec2(MODEL_MATRIX[0].y, MODEL_MATRIX[1].y);
	int rgb = int(round(MODEL_MATRIX[2].y)), own = int(round(MODEL_MATRIX[3].y));
	int row = own >> 8, across_table = textureSize(emitters, 0).x / 2;
	ivec2 texel = ivec2(row % across_table * 2, row / across_table);
	vec4 frame = texelFetch(emitters, texel, 0), shared = texelFetch(emitters, texel + ivec2(1, 0), 0);
	frame.xz += float(own & 255) * shared.x;
	int kind = int(shared.y + 0.5);
	bool flat_quad = (kind & 1) == 1;
	v_view = index;
	v_pass = kind >> 1;
	// the quad's axes in the view
	vec3 middle = (view * vec4(p, 1.0)).xyz;
	vec3 across = flat_quad ? mat3(view) * vec3(-b.y, 0.0, b.x) : vec3(b.x, 0.0, 0.0);
	vec3 along = flat_quad ? mat3(view) * vec3(b.x, 0.0, b.y) : vec3(0.0, b.x, 0.0);
	vec2 corner = pfx_corner(int(VERTEX.x + 0.5), -middle.z, -vec2(across.z, along.z), display_near(proj));
	vec3 at = middle + corner.x * across + corner.y * along;
	vec4 clip = proj * vec4(at, 1.0);
	v_corner = vec2(0.5 + corner.x, 0.5 - corner.y);
	v_depth = display_depth(clip);
	v_uv = vec3(mix(frame.xy, frame.zw, v_corner), 1.0) / clip.w;

	vec4 c = vec4(vec3(ivec3(rgb >> 16, rgb >> 8 & 255, rgb & 255)) / 255.0, MODEL_MATRIX[3].x);
	c.a *= sadk_distance_fade(p - display_eye(view));
	c = pfx_pack(c);
	// passes 0 and 5 light the vertex: saturate((ambient + light) c.rgb), as COLOR0 leaves vs_2_0
	if (v_pass == 0 || v_pass == 5) c.rgb = clamp((sadk_ambient + sadk_light_color) * c.rgb, 0.0, 1.0);
	v_colour = c;
	v_light = vec3(0.0);
	v_volume = vec4(0.0);
	if (v_pass == 1 || v_pass == 2) v_light = mat3(view) * vec3(-sadk_light_dir.x, -sadk_light_dir.y, sadk_light_dir.z);
	if (v_pass == 2) {
		// VolumeSphere of particle_shader.fx, in the original's axes: n = position - float3(0, VolumeMin.y, 0) / VolumeEx (the
		// shader's own precedence), w = 1 - |position.y - VolumeMin.y| / (2 VolumeEx.y)
		vec3 w = transpose(mat3(view)) * (at - view[3].xyz);
		float ex = max(shared.w, 0.001);
		v_volume = vec4(w.x, w.y - shared.z / ex, -w.z, 1.0 - abs(w.y - shared.z) / (2.0 * ex));
	}
	// (nothing to draw: all corners at one point)
	VERTEX = -at.z > 0.0 && c.a > 0.0 ? display_vertex(clip, SCREEN_MATRIX * CANVAS_MATRIX) : vec2(0.0);
}

vec4 pfx_texel() { return texture(atlas, v_uv.xy / v_uv.z); }

// fDot of the sphere passes: the map's normal against the light (particles.md §3.11), in pass 2 moved toward the light on the
// emitter's volume, fDot += w (dot(normalize(n), -g_MainLight) - fDot)
float pfx_sphere_dot() {
	vec4 n = texture(sphere_normal, v_corner);
	float f = dot(2.0 * n.xyz - 1.0, v_light) * n.a;
	if (v_pass == 2) f += v_volume.w * (dot(normalize(v_volume.xyz), -sadk_light_dir) - f);
	return f;
}
vec3 pfx_light(float f) { return sadk_light_color * clamp(f, 0.0, 1.0) + sadk_ambient; }
