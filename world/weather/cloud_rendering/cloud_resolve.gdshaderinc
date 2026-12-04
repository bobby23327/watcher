#include "res://world/weather/cloud_rendering/cloud_camera.gdshaderinc"
#include "res://world/weather/cloud_rendering/cloud_history.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"

layout(location=0) out vec4 frag_color;
layout(set=0, binding=3) uniform sampler2D cloud_color;
layout(set=0, binding=5) uniform sampler2D fog_over_black;
layout(set=0, binding=6) uniform sampler2D fog_over_white;
layout(set=0, binding=9) uniform sampler2D cloud_discharge;
layout(set=0, binding=10) uniform sampler2D aurora_color;

float sky_fog_transmission(vec2 uv, out vec3 scatter) {
	scatter = textureLod(fog_over_black, uv, 0.0).rgb;
	vec3 white = textureLod(fog_over_white, uv, 0.0).rgb;
	return max(dot(white - scatter, vec3(0.2126, 0.7152, 0.0722)), 0.0);
}

vec3 fogged_cloud(vec4 cloud, vec2 uv, out float transmitted_sky_energy) {
	vec3 scatter;
	transmitted_sky_energy = sky_fog_transmission(uv, scatter);
	// The destination already contains the fog. Restore only the fraction covered by the cloud.
	return cloud.rgb * transmitted_sky_energy + scatter * cloud.a;
}

vec3 sample_aurora_sky(ivec2 pixel, float cloud_alpha, float transmitted_sky_energy) {
	return texelFetch(aurora_color, pixel, 0).rgb * ((1.0 - cloud_alpha) * transmitted_sky_energy);
}

float resolve_depth(ivec2 pixel) {
#ifdef CLOUD_MSAA
	return texelFetch(scene_depth, pixel, gl_SampleID).r;
#else
	return opaque_depth(pixel);
#endif
}

float cloud_resolve_weight(vec3 geometry, float scene_km, float depth_scale, float spatial_weight) {
	if (pending_history(geometry.z)) { return 0.0; }
	bool rain = rain_history(geometry.z);
	if (rain && !rain_end_visible(geometry, scene_km)) { return 0.0; }
	float separation = scene_km - geometry.y;
	float error = separation * depth_scale;
	float bilateral = spatial_weight / (1.0 + error * error);
#ifdef CLOUD_MSAA
	// A shortened ray cannot fill newly exposed sky. A farther ray may still contain foreground cloud.
	float same_side = float(same_opaque_depth(scene_km, geometry.y));
	// A combined rain sample can also contain a cloud behind the silhouette.
	float foreground_cloud = float(!rain && separation <= 0.0 && geometry.x <= scene_km);
	bilateral *= max(same_side, foreground_cloud);
#endif
	return bilateral;
}

struct CloudResolveSample {
	vec4 color;
	float weight;
	float front_km;
	float beam_opacity;
	float shafts;
};

CloudResolveSample cloud_at(ivec2 cell, float scene_km, float depth_scale, float spatial_weight) {
	vec3 geometry = read_geometry(cell);
	float weight = cloud_resolve_weight(geometry, scene_km, depth_scale, spatial_weight);
	if (weight <= 0.0) { return CloudResolveSample(vec4(0.0), 0.0, geometry.x, 0.0, 0.0); }
	vec4 color = texelFetch(cloud_color, cell, 0);
	bool rain = rain_history(geometry.z);
	if (!rain && color.a > 0.002 && geometry.x > scene_km) { color = vec4(0.0); }
	return CloudResolveSample(color * weight, weight, geometry.x,
			(rain || wall_history(geometry.z)) ? 0.0 : color.a * weight, read_shafts(cell) * weight);
}

struct CloudFilter {
	vec4 sum;
	float total;
	float best_opacity;
	float front_km;
	float beam_opacity;
	float shafts;
};

void add_cloud_tap(inout CloudFilter taps, ivec2 cell, float scene_km, float depth_scale, float spatial_weight) {
	if (spatial_weight <= 0.0) { return; }
	CloudResolveSample sample_cloud = cloud_at(cell, scene_km, depth_scale, spatial_weight);
	if (sample_cloud.beam_opacity > taps.best_opacity) {
		taps.front_km = sample_cloud.front_km;
		taps.best_opacity = sample_cloud.beam_opacity;
	}
	taps.beam_opacity += sample_cloud.beam_opacity;
	taps.sum += sample_cloud.color;
	taps.total += sample_cloud.weight;
	taps.shafts += sample_cloud.shafts;
}

// The half pixels traced this frame: every second one on the checkerboard phase, unless the view was retraced.
struct FreshLattice {
	ivec2 base;
	vec2 fraction;
	ivec2 last;
	int stride;
	ivec2 phase;
};

FreshLattice fresh_lattice(vec2 pixel, ivec2 half_size) {
	int stride = trace_mode() == TRACE_FULL ? 1 : 2;
	ivec2 phase = stride == 1 ? ivec2(0) : checkerboard_offset();
	vec2 position = ((pixel - 1.5) * 0.5 - vec2(phase)) / float(stride);
	return FreshLattice(ivec2(floor(position)), fract(position), (half_size - 1 - phase) / stride, stride, phase);
}

ivec2 lattice_cell(FreshLattice lattice, ivec2 offset) {
	return clamp(lattice.base + offset, ivec2(0), lattice.last) * lattice.stride + lattice.phase;
}

float lattice_weight(FreshLattice lattice, ivec2 offset) {
	vec2 axis = mix(1.0 - lattice.fraction, lattice.fraction, vec2(offset));
	return axis.x * axis.y;
}

// After a progressive reset, pending pixels are filled from this frame's lattice, which is always traced.
void fill_pending(inout CloudFilter taps, vec2 pixel, ivec2 half_size, float scene_km, float depth_scale) {
	FreshLattice lattice = fresh_lattice(pixel, half_size);
	for (int i = 0; i < 4; i++) {
		ivec2 offset = ivec2(i & 1, i >> 1);
		add_cloud_tap(taps, lattice_cell(lattice, offset), scene_km, depth_scale, lattice_weight(lattice, offset));
	}
}

const float SKY_UPSAMPLE_SHARPNESS = 0.18;

vec4 filter_cloud(vec2 pixel, float scene_km, out float front_km, out float beam_opacity) {
	ivec2 half_size = textureSize(cloud_color, 0);
	vec2 position = (pixel - 1.5) * 0.5;
	float depth_scale = 4.0 / max(0.008, 0.08 * scene_km);
	ivec2 base = ivec2(floor(position));
	vec2 fraction = fract(position);
	// Slightly steepening the interpolation curve on open-sky pixels recovers half-res edge crispness at zero tap cost.
	vec2 sample_fraction = scene_km >= CLOUD_VISIBLE_KM
			? mix(fraction, fraction * fraction * (3.0 - 2.0 * fraction), SKY_UPSAMPLE_SHARPNESS)
			: fraction;
	CloudFilter taps = CloudFilter(vec4(0.0), 0.0, 0.0, CLOUD_VISIBLE_KM, 0.0, 0.0);
	bool pending = false;
	for (int i = 0; i < 4; i++) {
		ivec2 offset = ivec2(i & 1, i >> 1);
		ivec2 cell = clamp(base + offset, ivec2(0), half_size - 1);
		pending = pending || pending_history(read_geometry(cell).z);
		vec2 weight = mix(1.0 - sample_fraction, sample_fraction, vec2(offset));
		add_cloud_tap(taps, cell, scene_km, depth_scale, weight.x * weight.y);
	}
	if (pending) {
		taps = CloudFilter(vec4(0.0), 0.0, 0.0, CLOUD_VISIBLE_KM, 0.0, 0.0);
		fill_pending(taps, pixel, half_size, scene_km, depth_scale);
	}
#ifdef CLOUD_MSAA
	const float min_valid_weight = 0.00001;
#else
	const float min_valid_weight = 0.10;
#endif
	float denom = max(taps.total, min_valid_weight);
	front_km = taps.front_km;
	beam_opacity = taps.beam_opacity / denom;
	vec4 cloud = taps.sum / denom;
	cloud.rgb += vec3(1.0, 0.89, 0.73) * (taps.shafts / denom);
	return cloud;
}

// Rotating lights and flashes are reconstructed from the lattice traced this frame.
vec3 filter_transient_light(vec2 pixel, float scene_km) {
	if (!transient_light_published()) { return vec3(0.0); }
	FreshLattice lattice = fresh_lattice(pixel, textureSize(cloud_color, 0));
	float depth_scale = 4.0 / max(0.008, 0.08 * scene_km);
	vec3 sum = vec3(0.0);
	float total = 0.0;
	for (int i = 0; i < 4; i++) {
		ivec2 offset = ivec2(i & 1, i >> 1);
		ivec2 cell = lattice_cell(lattice, offset);
		vec3 geometry = read_geometry(cell);
		float weight = cloud_resolve_weight(geometry, scene_km, depth_scale, lattice_weight(lattice, offset));
		if (!rain_history(geometry.z) && geometry.x > scene_km) { weight = 0.0; }
		sum += weight * texelFetch(cloud_discharge, cell, 0).rgb;
		total += weight;
	}
	return total > 0.00001 ? sum / total : vec3(0.0);
}

void main() {
	ivec2 size = scene_size();
	vec2 uv = gl_FragCoord.xy / vec2(size);
	float depth = resolve_depth(ivec2(gl_FragCoord.xy));
	float scene_km = SKY_DEPTH_KM;
	if (depth > 0.0) {
		vec3 origin = ray_origin(uv, world_from_clip, eye_m.xyz);
		scene_km = scene_distance_km(uv, origin, depth);
	}
	float front, beam_opacity;
	frag_color = filter_cloud(gl_FragCoord.xy, scene_km, front, beam_opacity);
	if (frag_color.a == 0.0) {
		frag_color.rgb *= view_lighting.x;
		if (depth <= 0.0 && aurora_published()) {
			vec3 scatter;
			frag_color.rgb += sample_aurora_sky(ivec2(gl_FragCoord.xy), 0.0, sky_fog_transmission(uv, scatter));
		}
		return;
	}
	frag_color.rgb += filter_transient_light(gl_FragCoord.xy, scene_km);
	float transmitted_sky_energy;
	frag_color.rgb = fogged_cloud(frag_color, uv, transmitted_sky_energy);
	if (depth <= 0.0 && aurora_published()) {
		frag_color.rgb += sample_aurora_sky(ivec2(gl_FragCoord.xy), frag_color.a, transmitted_sky_energy);
	}
	if (beam_opacity > 0.002 && front < min(scene_km, view_lighting.z)) {
		vec3 origin = ray_origin(uv, world_from_clip, eye_m.xyz);
		vec3 point = origin + world_ray(uv, world_from_clip, origin) * (front / WORLD_TO_KM);
		frag_color.rgb += beacon_radiance.rgb * (2.0 * beam_opacity * beacon_irradiance(point, beacon_lens, beacon_axis, false));
	}
}
