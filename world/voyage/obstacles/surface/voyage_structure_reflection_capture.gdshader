shader_type spatial;
render_mode unshaded, fog_disabled, cull_back;

uniform float sea_level;
uniform vec3 sea_sky_fill = vec3(0.31, 0.39, 0.43);
uniform vec3 sea_scatter_to_sun = vec3(0.0, 0.36, 0.93);
uniform vec4 sea_scatter_irradiance = vec4(1.1, 1.06, 0.94, 1.0);
uniform vec4 fog_tint_density;

varying float elevation;

void vertex() {
	elevation = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
}

void fragment() {
	if (elevation < sea_level) discard;
	vec3 normal = mat3(INV_VIEW_MATRIX) * NORMAL;
	float wet = 1.0 - smoothstep(0.0, 2.7, elevation - sea_level);
	vec3 pigment = mix(COLOR.rgb, COLOR.rgb * 0.44 + vec3(0.012, 0.022, 0.017), wet * 0.74);
	// Broad surface shading preserves the baked pigments and breaks up silhouettes without another weather pass.
	float sky_exposure = mix(0.42, 1.0, clamp(normal.y * 0.5 + 0.5, 0.0, 1.0));
	float direct = max(0.0, dot(normal, sea_scatter_to_sun));
	vec3 radiance = pigment * (sea_sky_fill * sky_exposure + sea_scatter_irradiance.rgb * direct);
	float transmittance = exp(-length(VERTEX) * fog_tint_density.w);
	ALBEDO = mix(fog_tint_density.rgb, radiance, transmittance);
}
