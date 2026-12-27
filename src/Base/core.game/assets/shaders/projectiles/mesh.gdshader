shader_type spatial;
render_mode cull_back;
// mesh_shader.fx: the projectiles, and what else the original's MeshRenderer draws. Its light is doodads_shader.fx's; it writes alpha 1 before the alpha test, so nothing of it is cut: the opaque pass.
// a projectile has no foot on the ground: no baked ground occlusion (objects/ground_occlusion.gdshaderinc)
#define SADK_NO_GROUND_OCCLUSION
#include "vfs://shaders/objects/doodad.gdshaderinc"
#include "vfs://shaders/objects/pass_opaque.gdshaderinc"
