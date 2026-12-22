// The terrain's light: D = lightColor * saturate(N . L) * shadow + ambient, in gamma space (terrain_shader.fx).
#ifndef SADK_GODOT_LIGHT
void light() {
	float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
	DIFFUSE_LIGHT = sadk_lin(SADK_LIGHT_COLOR * ndl * sadk_shadow_factor(ATTENUATION) + SADK_AMBIENT);
}
#endif
