uniform int storm_flash_count = 0;
uniform vec4 storm_flash_sources[5];
uniform float storm_flash_energy[5];

const vec3 DISCHARGE_TINT = vec3(1.36, 1.58, 1.94);

// A flash lasts fewer frames than the cloud history needs to converge, so the compute trace keeps
// discharge light out of the accumulated body and returns it separately. Every compositing level
// that scales a sublayer gives that sublayer's discharge light the same weight, so the separated
// sum equals what the sky shader adds inline.
#ifdef CLOUD_COMPUTE
vec3 discharge_light = vec3(0.0);
vec3 wall_discharge_light = vec3(0.0);

vec3 begin_discharge_layer() {
	vec3 outer = discharge_light;
	discharge_light = vec3(0.0);
	return outer;
}

void end_discharge_layer(vec3 outer, float weight) {
	discharge_light = outer + weight * discharge_light;
}

void scale_discharge(float weight) {
	discharge_light *= weight;
}

// later_weight is the factor the emitting function still applies to its radiance.
void emit_discharge(inout vec3 radiance, vec3 light, float later_weight) {
	discharge_light += later_weight * light;
}

// The wall is shaded before the layers are sorted, and composited only if it lies in front of the storms.
void emit_wall_discharge(inout vec3 radiance, vec3 light, float later_weight) {
	wall_discharge_light = later_weight * light;
}

void composite_wall_discharge() {
	discharge_light += wall_discharge_light;
}
#else
vec3 begin_discharge_layer() { return vec3(0.0); }
void end_discharge_layer(vec3 outer, float weight) {}
void scale_discharge(float weight) {}
void composite_wall_discharge() {}

void emit_discharge(inout vec3 radiance, vec3 light, float later_weight) {
	radiance += light;
}

void emit_wall_discharge(inout vec3 radiance, vec3 light, float later_weight) {
	radiance += light;
}
#endif

bool discharge_active() {
#ifdef CLOUD_COMPUTE
	// Discharge light is published on one checkerboard lattice per frame, never into accumulated history.
	if (!trace_discharge) { return false; }
#endif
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
