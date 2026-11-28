uniform int storm_flash_count = 0;
uniform vec4 storm_flash_sources[5];
uniform float storm_flash_energy[5];

const vec3 DISCHARGE_TINT = vec3(1.36, 1.58, 1.94);

bool discharge_active() {
	return lightning > 0.0 || storm_flash_count > 0;
}

vec4 discharge_source(int slot) {
	if (slot == 0) { return vec4(lightning_cloud_km, lightning_radius_km); }
	return storm_flash_sources[slot - 1];
}

float discharge_strength(int slot, vec3 offset, float radius) {
	float energy = lightning;
	if (slot > 0) { energy = storm_flash_energy[slot - 1]; }
	vec3 scaled = offset * vec3(1.0, 1.35, 1.0) / max(radius, 0.001);
	float r2 = dot(scaled, scaled);
	float core = 1.0 / (1.0 + 3.4 * r2);
	float halo = 1.0 / (1.0 + r2);
	return energy * (0.88 * core * core + 0.12 * halo * halo) * (1.0 - smoothstep(2.25, 6.25, r2));
}

// A weak, multiply scattered lobe can leave a buried source after its direct light has died out.
float discharge_transmission(float optical_depth) {
	return 0.74 * exp(-optical_depth) + 0.26 * exp(-0.38 * optical_depth);
}

// A short path through droplets retains a forward lobe. Multiple scattering broadens it.
float discharge_phase(vec3 ray, vec3 offset, float optical) {
	float cosine = dot(ray, offset) * inversesqrt(max(dot(offset, offset), 0.000001));
	float g = mix(0.70, 0.54, smoothstep(0.35, 4.5, optical));
	return 0.22 + 0.78 * cloud_hg(clamp(cosine, -1.0, 1.0), g);
}

float deck_flash_depth(vec3 world, vec3 offset) {
	vec2 drift = cloud_drift_km();
	vec3 near_p = cloud_sample_position(world, offset, 0.20, drift);
	vec3 far_p = cloud_sample_position(world, offset, 0.69, drift);
	return length(offset) * (2.2 * cloud_density(near_p, drift) + 3.0 * cloud_density(far_p, drift));
}

vec3 world_discharge_scatter(vec3 world, vec3 ray) {
	if (!discharge_active()) { return vec3(0.0); }
	float received = 0.0;
	for (int slot = 0; slot <= storm_flash_count; slot++) {
		vec4 source = discharge_source(slot);
		vec3 offset = source.xyz - world;
		float strength = discharge_strength(slot, offset, source.w);
		if (strength > 0.0001) {
			float optical = deck_flash_depth(world, offset);
			received += strength * discharge_transmission(optical) * discharge_phase(ray, offset, optical);
		}
	}
	return DISCHARGE_TINT * received;
}
