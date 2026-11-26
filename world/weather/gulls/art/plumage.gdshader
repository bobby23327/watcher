shader_type spatial;
render_mode cull_disabled;

void fragment() {
	// MSAA can extrapolate vertex pigment beyond a thin feather triangle at the silhouette.
	ALBEDO = clamp(COLOR.rgb, vec3(0.0), vec3(1.0));
	ROUGHNESS = 0.84;
}
