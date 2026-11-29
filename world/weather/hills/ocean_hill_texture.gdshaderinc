#include "res://world/weather/hills/ocean_hill_kernel.gdshaderinc"

uniform sampler3D ocean_hill_field : repeat_enable, filter_linear;
uniform float ocean_hill_layer = 0.25;
uniform float ocean_hill_tick_rate = 12.0;
uniform int ocean_hill_event_count = 0;
uniform vec4 ocean_hill_events[24];
uniform vec4 ocean_hill_event_warp[2];

// Integer multiples of four chart metres land on the centres of the CPU lattice.
vec4 ocean_hill_base(vec2 chart_xz, float layer) {
	const float side = 512.0, subtexels = 256.0;
	vec2 lattice = fract(chart_xz / OCEAN_HILL_DOMAIN) * side;
	// Sample at an exactly addressable filter weight, then move the stored tangent to the requested point.
	vec2 sampled = roundEven(lattice * subtexels) / subtexels;
	vec2 uv = (sampled + 0.5) / side;
	vec4 sample_value = textureLod(ocean_hill_field, vec3(uv, layer), 0.0);
	vec2 offset_m = (lattice - sampled) * (OCEAN_HILL_DOMAIN / side);
	sample_value.x += OCEAN_HILL_CREST_DATUM_M * sample_value.w + dot(sample_value.yz, offset_m);
	return sample_value;
}

vec3 ocean_hill_local_events(vec2 chart_xz, int slot) {
	vec3 total = vec3(0.0);
	vec2 offset = vec2(0.0), shear = vec2(0.0);
	bool warped = false;
	for (int i = 0; i < ocean_hill_event_count; i++) {
		int index = 3 * (4 * slot + i);
		vec4 center_radius = ocean_hill_events[index];
		vec4 shape = ocean_hill_events[index + 1];
		vec2 delta = chart_xz - center_radius.xy;
		float reach = ocean_hill_events[index + 2].x + 1.3 * ocean_hill_event_warp[slot].x;
		if (shape.z == 0.0 || dot(delta, delta) >= reach * reach) continue;
		if (!warped) {
			offset = ocean_hill_warp_offset(mod(chart_xz, vec2(OCEAN_HILL_DOMAIN)), ocean_hill_event_warp[slot].xyz, shear);
			warped = true;
		}
		total += ocean_hill_kernel(delta + offset, center_radius.zw, shape);
	}
	return ocean_hill_warp_gradient(total, shear);
}

vec4 ocean_hill_raw(vec2 chart_xz) {
	vec4 base = ocean_hill_base(chart_xz, ocean_hill_layer);
	if (ocean_hill_event_count > 0) {
		vec3 left = ocean_hill_local_events(chart_xz, 0);
		vec3 right = ocean_hill_local_events(chart_xz, 1);
		vec3 contribution = mix(left, right, 2.0 * (ocean_hill_layer - 0.25));
		base.xyz += contribution;
		if (any(notEqual(contribution, vec3(0.0)))) base.w = smoothstep(0.20, 0.90, base.x / 12.0);
	}
	return base;
}

float ocean_hill_raw_vertical_speed(vec2 chart_xz) {
	float delta = ocean_hill_base(chart_xz, 0.75).x - ocean_hill_base(chart_xz, 0.25).x;
	if (ocean_hill_event_count > 0) {
		delta += ocean_hill_local_events(chart_xz, 1).x - ocean_hill_local_events(chart_xz, 0).x;
	}
	return delta * ocean_hill_tick_rate;
}
