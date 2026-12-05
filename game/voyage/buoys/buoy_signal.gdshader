shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled, skip_vertex_transform;

// Shared atmosphere snapshot: x = extinction per metre, y = daylight (0..1), z = haze scatter (0..1), w = unused.
uniform vec4 atmosphere_signal = vec4(0.00028, 0.0, 0.15, 0.0);

// Single-instance fallback (used by harbour WarningBuoy; MultiMesh voyage buoys supply COLOR + INSTANCE_CUSTOM).
instance uniform vec4 single_signal_color = vec4(0.85, 0.12, 0.05, 0.0);
instance uniform vec4 single_optic_params = vec4(0.24, 0.72, 0.0, 0.0);

const float REFERENCE_HEIGHT = 1080.0;
const float PEAK_RADIANCE = 18.0;
const float MAX_VISIBLE_DISTANCE_M = 2550.0;
const float FADE_START_DISTANCE_M = 1950.0;
const float HALF_FLUX_DISTANCE_M = 295.0;
const float FLUX_FALLOFF_POWER = 1.32;
const vec3 WARM_CORE_TINT = vec3(1.0, 0.95, 0.82);

varying flat vec4 v_signal;
varying flat vec4 v_profile; // x = radiance, y = near_relief, z = haze, w = phase_seed
varying flat vec3 v_optics;  // x = quad_aspect, y = mist_spread_factor, z = fog_core_damping

void vertex() {
	bool batched = INSTANCE_CUSTOM.x > 0.001;
	vec4 signal = batched ? COLOR : single_signal_color;
	vec4 optic = batched ? INSTANCE_CUSTOM : single_optic_params;

	vec3 center = MODELVIEW_MATRIX[3].xyz;
	float dist = length(center);
	float intensity = signal.a;

	if (intensity <= 0.003 || dist <= 0.1 || dist >= MAX_VISIBLE_DISTANCE_M) {
		VERTEX = vec3(0.0, 0.0, 1.0);
		v_signal = vec4(0.0);
		v_profile = vec4(0.0);
		v_optics = vec3(1.0, 1.0, 1.0);
	} else {
		float extinction = atmosphere_signal.x;
		float daylight = clamp(atmosphere_signal.y, 0.0, 1.0);
		float haze = clamp(atmosphere_signal.z, 0.0, 1.0);
		float clock_s = TIME;

		float optic_radius_m = optic.x;
		float candela_scale = optic.y;
		float phase_seed = optic.z;

		// Offset slightly toward camera by lantern radius so the halo clears its own glass sleeve
		// without piercing foreground wave crests or distant silhouettes.
		vec3 toward_eye = -center / dist;
		float forward_bias = min(optic_radius_m * 0.90, dist * 0.06);
		vec3 biased_center = center + toward_eye * forward_bias;

		float clip_w = abs((PROJECTION_MATRIX * vec4(biased_center, 1.0)).w);
		vec2 proj_scale = abs(vec2(PROJECTION_MATRIX[0][0], PROJECTION_MATRIX[1][1]));
		float res_scale = max(0.55, VIEWPORT_SIZE.y / REFERENCE_HEIGHT);

		// Distant buoys contract to refined pinpoint stars instead of oversized discs.
		float far_factor = smoothstep(180.0, 1750.0, dist);
		float far_shrink = mix(1.0, 0.56, far_factor);
		float daylight_shrink = mix(1.0, 0.72, daylight);
		float mist_spread = mix(1.0, 1.24, haze);
		float base_px_y = 4.5 * mist_spread * far_shrink * daylight_shrink * res_scale;
		float aspect_x = mix(1.42, 1.26, haze);
		vec2 pixel_half = (2.0 * vec2(base_px_y * aspect_x, base_px_y) * clip_w) / (proj_scale * VIEWPORT_SIZE);

		float phys_radius_y = optic_radius_m * mix(2.15, 3.25, haze);
		vec2 phys_half = vec2(phys_radius_y * 1.26, phys_radius_y);
		vec2 half_extent = max(phys_half, pixel_half);

		VERTEX = biased_center + vec3(VERTEX.xy * half_extent, 0.0);

		// Allard-inspired distance flux attenuation + Beer-Lambert atmospheric extinction + daylight masking.
		float dist_atten = 1.0 / (1.0 + pow(dist / HALF_FLUX_DISTANCE_M, FLUX_FALLOFF_POWER));
		float range_fade = 1.0 - smoothstep(FADE_START_DISTANCE_M, MAX_VISIBLE_DISTANCE_M, dist);
		float transmission = exp(-dist * extinction);
		float daylight_gain = mix(1.0, 0.08, smoothstep(0.06, 0.85, daylight));

		// Subtle sea-surface air scintillation at mid-to-far range.
		float scint_depth = smoothstep(220.0, 1200.0, dist) * mix(0.11, 0.04, haze);
		float scint = 1.0 + scint_depth * (sin(clock_s * 5.7 + phase_seed * 17.0) * 0.6
			+ sin(clock_s * 9.3 + phase_seed * 31.0) * 0.4);

		float near_relief = smoothstep(24.0, 110.0, dist);
		// Heavy fog and squall scatter rob the direct unscattered core far faster than the diffuse veil.
		float fog_core_damping = mix(1.0, 0.36, haze * smoothstep(140.0, 950.0, dist));
		float total_radiance = PEAK_RADIANCE * candela_scale * intensity * dist_atten * range_fade
			* transmission * daylight_gain * scint;

		v_signal = signal;
		v_profile = vec4(total_radiance, near_relief, haze, phase_seed);
		v_optics = vec3(half_extent.x / max(half_extent.y, 0.0001), mist_spread, fog_core_damping);
	}
}

void fragment() {
	float radiance = v_profile.x;
	if (radiance <= 0.0008) discard;

	vec2 p = UV * 2.0 - 1.0;
	vec2 circle_p = vec2(p.x * v_optics.x, p.y);
	float r2 = dot(circle_p, circle_p);
	float quad_r2 = dot(p, p);
	float edge_mask = 1.0 - smoothstep(0.68, 1.0, quad_r2);
	if (edge_mask <= 0.0) discard;

	float intensity = clamp(v_signal.a, 0.0, 1.05);
	float near_relief = v_profile.y;
	float haze = v_profile.z;
	float seed = v_profile.w;
	float mist_spread = v_optics.y;
	float fog_core_damping = v_optics.z;

	// Compact incandescent pinpoint core (recessed close up so physical Fresnel glass & iron cage remain crisp).
	float core_sigma = mix(0.22, 0.185, near_relief) / mist_spread;
	float core = exp2(-r2 / (core_sigma * core_sigma)) * mix(0.14, 1.0, near_relief) * fog_core_damping;

	// 360-degree drum Fresnel horizontal anamorphic gleam.
	vec2 streak_p = vec2(p.x / 0.56, p.y / 0.115);
	float gleam = 0.19 * exp2(-dot(streak_p, streak_p)) * mix(0.24, 1.0, near_relief) * fog_core_damping;

	// Energy-conserving mist veil: spreading radius in fog dims surface brightness rather than amplifying total flux.
	float angle = atan(p.y, p.x);
	float brush_mod = 0.90 + 0.10 * cos(angle * 3.0 + seed * TAU)
		+ 0.05 * sin(angle * 5.0 - seed * 11.3);
	float halo_sigma = mix(0.42, 0.58, haze);
	float area_conservation = 1.0 / (mist_spread * mist_spread);
	float mist_weight = mix(0.085, 0.17, haze) * area_conservation * mix(0.85, 1.0, near_relief);
	float halo = mist_weight * exp2(-r2 / (halo_sigma * halo_sigma)) * brush_mod;

	float energy = (core + gleam + halo) * edge_mask;
	if (energy <= 0.0005) discard;

	// Painterly spectral gradient: warm incandescent center -> true signal color -> glazed mist rim.
	vec3 base_rgb = v_signal.rgb;
	float core_share = clamp(core / max(core + gleam + halo, 0.0001), 0.0, 1.0);
	float heat = smoothstep(0.18, 0.96, intensity);
	vec3 core_rgb = mix(base_rgb, WARM_CORE_TINT, 0.58 * heat);
	vec3 mist_rgb = base_rgb * vec3(1.04, 0.94, 0.88);
	vec3 spectral = mix(mist_rgb, core_rgb, core_share);

	ALBEDO = spectral * (radiance * energy);
	ALPHA = 1.0;
}
