// The original's light model for objects with its plain light function: ambient + direct x shadow
// (light_original_model.gdshaderinc holds the model and its notes).
#include "vfs://shaders/sadk/light_original_model.gdshaderinc"

#ifndef SADK_GODOT_LIGHT
void light() {
	float sh = receive_shadow ? sadk_shadow_factor(ATTENUATION) : sadk_no_shadow();
	DIFFUSE_LIGHT = sadk_lin(SADK_AMBIENT + original_pixel_direct(SADK_LIGHT_COLOR) * sh);
}
#else
// Godot's light (the light model setting): its diffuse term, the kind's factor (a tree's vertex colour) on the direct light
// as in the original; the ambient light is Godot's
void light() {
	float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
	float sh = receive_shadow ? ATTENUATION : 1.0;
	DIFFUSE_LIGHT += LIGHT_COLOR * (ndl * sh / PI) * sadk_lin(clamp(v_factor, 0.0, 1.0));
}
#endif
