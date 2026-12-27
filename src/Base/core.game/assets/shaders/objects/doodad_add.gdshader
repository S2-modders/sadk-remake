shader_type spatial;
render_mode cull_back, depth_draw_never;
// the blend mode and the fog come from the pass (sadk/gamma_add.gdshaderinc); the sheets hang over the ground, so the ground's
// occlusion is not theirs
#define SADK_NO_GROUND_OCCLUSION
#define OBJECT_ADDITIVE
#include "vfs://shaders/objects/doodad_core.gdshaderinc"
#include "vfs://shaders/objects/pass_add.gdshaderinc"
