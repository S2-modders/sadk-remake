// A tint over a model's texture (Core.Game.Rendering.ModelTint): the texture's colour, in gamma space, drawn toward
// model_tint.rgb by model_tint.a before the light. 0, the default, leaves the picture as it is; only materials made for a
// preview set it (the map editor's ghost object, docs/remake/map-editor.md §4.3), never a map's own objects.
uniform vec4 model_tint = vec4(0.0);
vec3 sadk_tint(vec3 colour) { return mix(colour, model_tint.rgb, model_tint.a); }
