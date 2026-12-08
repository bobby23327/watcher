const float RING_WAVE_BREAKUP_UV_PER_M = 1.0 / 19.0;
const float RING_WAVE_LACE_UV_PER_M = 1.0 / 5.2;

vec4 ring_wave_whitewater(float u, float lobe, float strength, vec2 noise, float lace, vec2 intensities) {
	float torn_edge = u + (noise.x - 0.5) * 0.25 + (lace - 0.5) * 0.10;
	float lip = smoothstep(-0.23, -0.02, torn_edge) * (1.0 - smoothstep(0.14, 0.38, torn_edge));
	float spill = smoothstep(0.02, 0.18, torn_edge) * (1.0 - smoothstep(0.35, 0.86, torn_edge));
	float back = smoothstep(-1.40, -0.52, torn_edge) * (1.0 - smoothstep(-0.20, 0.04, torn_edge));
	float breaks = smoothstep(0.26, 0.74, 0.62 * noise.x + 0.38 * lace);
	float veins = smoothstep(0.39, 0.76, 0.68 * lace + 0.32 * noise.y);
	float lobe_lift = clamp(0.5 + (lobe - 0.62) * 0.9, 0.45, 1.20);
	float foam = clamp(intensities.x * ring_wave_optical.x, 0.0, 1.75);
	float lip_density = lip * breaks * lobe_lift;
	float core = 0.90 * strength * smoothstep(0.25, 1.0, lip_density * foam);
	float strands = min(0.88, strength * foam * max(lip_density, veins * (0.80 * spill + 0.48 * back)));
	float spray = clamp(intensities.y * ring_wave_optical.w, 0.0, 2.0);
	float air = min(0.88, strength * ((0.46 + 0.16 * spray) * lip + 0.42 * spill + 0.23 * back));
	float light = smoothstep(-0.45, -0.03, u) * (1.0 - smoothstep(0.08, 0.42, u));
	float glow = clamp(light * strength * lobe_lift * (1.0 - 0.5 * core) * ring_wave_optical.y, 0.0, 0.74);
	return vec4(core, strands, air, glow);
}

void add_ring_wave_whitewater(inout RogueWaveOptics waves, inout vec2 chart_slope, vec4 foam, float boil, float band, vec2 noise, vec4 lace) {
	float churn = smoothstep(0.23, 0.69, 0.52 * noise.y + 0.48 * lace.b);
	float boil_core = min(0.94, boil * (0.44 + 0.78 * churn));
	float boil_strands = min(0.90, boil * (0.33 + 0.82 * churn));
	float ripple = max(band, min(1.0, boil));
	vec3 ripple_slopes = filtered_wind_slopes(lace, 1.05);
	chart_slope += ripple_slopes.xy * ripple;
	waves.foam_core = max(waves.foam_core, max(foam.x, boil_core));
	waves.foam_strands = max(waves.foam_strands, max(foam.y, boil_strands));
	waves.entrained_air = max(waves.entrained_air, max(foam.z, min(0.9, boil * 0.8)));
	waves.crest_glow = max(waves.crest_glow, foam.w);
	waves.ripple_variance = max(waves.ripple_variance, ripple_slopes.z * ripple);
	waves.activity = max(waves.activity, max(ripple, foam.y));
}

void add_ring_wave_slot_optics(vec2 chart, float span, vec2 lods, int base, inout RogueWaveOptics waves, inout vec2 chart_slope) {
	vec4 center = ring_wave_slots[base];
	vec4 profile = ring_wave_slots[base + 1];
	vec4 motion = ring_wave_slots[base + 2];
	if (motion.x <= 0.0) return;
	vec2 delta = chart - center.xy;
	float radius_squared = dot(delta, delta);
	float radius = sqrt(radius_squared);
	float impact_q = radius_squared / (RING_WAVE_IMPACT_RADIUS * RING_WAVE_IMPACT_RADIUS);
	float boil = motion.x * profile.z * max(0.0, ring_wave_optical.z) * (1.0 - smoothstep(0.12, 1.0, impact_q));
	vec2 dir;
	float u;
	vec4 shape;
	bool on_ring = profile.x > 0.0 && ring_wave_point(delta, radius, center, motion, span, dir, u, shape);
	if (on_ring) on_ring = u > -1.65 && u < 1.02;
	if (!on_ring && boil <= 0.0) return;

	float band = on_ring ? smoothstep(-1.65, -0.89, u) * (1.0 - smoothstep(0.55, 1.02, u)) : 0.0;
	float fade = ring_wave_center_fade(radius).x;
	// Advect the crest's texture with the ring and blend back into chart space where it meets the impact boil.
	vec2 comoving = on_ring ? delta - dir * (center.z * 0.80 * band * fade) : delta;
	vec2 stretched = on_ring ? comoving - dir * (u * center.w * band * fade * 0.55) : delta;
	vec2 flow = motion.y * vec2(0.011, -0.007) + motion.z * vec2(2.71, 4.13);
	vec2 noise = textureLod(breakup, comoving * RING_WAVE_BREAKUP_UV_PER_M + flow, lods.x).rg;
	const mat2 ROTATE = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
	vec2 lace_uv = ROTATE * stretched * RING_WAVE_LACE_UV_PER_M + 0.34 * noise + flow.yx * 0.65;
	vec4 lace = textureLod(wind_sea_detail, lace_uv, lods.y);
	// A ring's radial height taper reaches zero independently of its slot strength.
	float strength = motion.x * fade * smoothstep(0.0, 0.50, profile.x);
	vec4 foam = on_ring ? band * ring_wave_whitewater(u, shape.z, strength, noise, lace.b, ring_wave_slots[base + 3].xy) : vec4(0.0);
	add_ring_wave_whitewater(waves, chart_slope, foam, boil, strength * band, noise, lace);
}

void add_ring_wave_optics(vec2 coast_xz, float pixel_m, inout RogueWaveOptics waves) {
	if (ring_wave_count <= 0) return;
	vec2 chart = ocean_hill_chart_position(coast_xz);
	if (!ring_wave_chart_in_bounds(chart)) return;
	vec2 texels_per_m = vec2(float(textureSize(breakup, 0).x) * RING_WAVE_BREAKUP_UV_PER_M,
			float(textureSize(wind_sea_detail, 0).x) * RING_WAVE_LACE_UV_PER_M);
	vec2 lods = log2(max(vec2(1.0), pixel_m * texels_per_m));
	float span = swell_grid_span_at(coast_xz);
	vec2 chart_slope = vec2(0.0);
	int count = min(ring_wave_count, RING_WAVE_MAX_SLOTS);
	for (int i = 0; i < count; i++) {
		add_ring_wave_slot_optics(chart, span, lods, i * RING_WAVE_SLOT_VECTORS, waves, chart_slope);
	}
	waves.ripple_slope += sea_surface_coast_slope(chart_slope);
}

vec3 ring_wave_crest_radiance(RogueWaveOptics crest, vec3 sky_column, float sun_vis, float squall_weight, float foam_cover) {
	// Both breakers transmit light through the same aerated water column.
	return rogue_wave_crest_radiance(crest, sky_column, sun_vis, squall_weight, foam_cover);
}
