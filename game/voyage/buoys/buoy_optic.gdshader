shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

#define MODEL_PAINT_OPTICAL

// Linear RGB signal color in .rgb and thermal filament pulse intensity (0..1) in .a.
instance uniform vec4 optic_signal = vec4(0.85, 0.65, 0.30, 0.0);
// x = optic half-height in local metres, y = ring count, z = phase seed, w = unused.
instance uniform vec4 optic_geometry = vec4(0.115, 6.5, 0.0, 0.0);
// x = daylight (0..1), y = haze scatter (0..1), z = unused, w = unused.
uniform vec4 optic_environment = vec4(0.0, 0.15, 0.0, 0.0);

const vec3 WARM_FILAMENT = vec3(1.0, 0.94, 0.80);
const float PEAK_EMISSION = 5.4;

varying vec3 local_pos;

void vertex() {
	local_pos = VERTEX;
}

void fragment() {
	vec3 signal_rgb = optic_signal.rgb;
	float intensity = clamp(optic_signal.a, 0.0, 1.05);
	float half_height = max(optic_geometry.x, 0.04);
	float rings = max(optic_geometry.y, 1.0);
	float seed = optic_geometry.z;
	float daylight = clamp(optic_environment.x, 0.0, 1.0);

	// 360-degree drum Fresnel prism ribs with screen-space derivative anti-aliasing.
	float y_norm = clamp(local_pos.y / half_height, -1.0, 1.0);
	float band_coord = y_norm * rings;
	float aa = 1.0 - smoothstep(0.18, 0.52, fwidth(band_coord));
	float prism_wave = 0.5 + 0.5 * cos(TAU * band_coord);
	float equatorial = exp2(-2.2 * y_norm * y_norm);
	float prism_band = mix(1.0, 0.70 + 0.40 * prism_wave, aa);

	// Subtle pressed-glass azimuthal handcraft ripples to match the painterly metal work.
	float angle = atan(local_pos.x, local_pos.z);
	float hand_flute = 0.93 + 0.07 * sin(angle * 10.0 + y_norm * 3.0 + seed * TAU);

	// Hot incandescent filament core facing the eye, thick tinted glass toward the silhouette.
	float facing = clamp(abs(dot(normalize(NORMAL), normalize(VIEW))), 0.0, 1.0);
	float chord = pow(facing, 1.65);
	float hot_core = chord * equatorial * smoothstep(0.14, 0.96, intensity);

	vec3 glass_tint = mix(signal_rgb * 0.22, signal_rgb * 0.50, prism_wave * aa);
	ALBEDO = mix(glass_tint, signal_rgb * 0.12, clamp(intensity, 0.0, 1.0));
	ROUGHNESS = mix(0.24, 0.14, prism_wave * aa);
	METALLIC = 0.04;
	SPECULAR = 0.68;

	// Thermal color shift: bright flashes warm toward an incandescent core, afterglow cools to deep stained glass.
	vec3 edge_color = signal_rgb * mix(0.84, 1.14, prism_band);
	vec3 core_color = mix(signal_rgb, WARM_FILAMENT, 0.68);
	vec3 lit_spectrum = mix(edge_color, core_color, hot_core * 0.82);

	float focus = mix(0.22, 1.0, equatorial * (0.45 + 0.55 * chord)) * prism_band * hand_flute;
	float daylight_scale = mix(1.0, 0.65, daylight);
	EMISSION = lit_spectrum * (PEAK_EMISSION * daylight_scale * intensity * focus);
}
