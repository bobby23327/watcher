#include "res://world/weather/cloud_rendering/cloud_camera.gdshaderinc"
#include "res://world/weather/cloud_rendering/cloud_history.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"

layout(location=0) out vec4 frag_color;
layout(set=0, binding=3) uniform sampler2D cloud_color;
layout(set=0, binding=5) uniform sampler2D fog_over_black;
layout(set=0, binding=6) uniform sampler2D fog_over_white;

vec3 fogged_cloud(vec4 cloud, vec2 uv) {
	vec3 scatter = textureLod(fog_over_black, uv, 0.0).rgb;
	vec3 white = textureLod(fog_over_white, uv, 0.0).rgb;
	float transmitted_sky_energy = max(dot(white - scatter, vec3(0.2126, 0.7152, 0.0722)), 0.0);
	// The destination already contains the fog. Restore only the fraction covered by the cloud.
	return cloud.rgb * transmitted_sky_energy + scatter * cloud.a;
}

float resolve_depth(ivec2 pixel) {
#ifdef CLOUD_MSAA
	return texelFetch(scene_depth, pixel, gl_SampleID).r;
#else
	return opaque_depth(pixel);
#endif
}

float cloud_resolve_weight(vec3 geometry, float scene_km, float depth_scale, float spatial_weight) {
	float separation = scene_km - geometry.y;
	float error = separation * depth_scale;
	float bilateral = spatial_weight / (1.0 + error * error);
#ifdef CLOUD_MSAA
	// A shortened ray cannot fill newly exposed sky. A farther ray may still contain foreground cloud.
	float same_side = float(same_opaque_depth(scene_km, geometry.y));
	float foreground_cloud = float(separation <= 0.0) * float(geometry.x <= scene_km);
	bilateral *= max(same_side, foreground_cloud);
#endif
	return bilateral;
}

vec4 filter_cloud(vec2 pixel, float scene_km, out float front_km) {
	ivec2 half_size = textureSize(cloud_color, 0);
	vec2 position = (pixel - 1.5) * 0.5;
	float depth_scale = 4.0 / max(0.008, 0.08 * scene_km);
	ivec2 base = ivec2(floor(position));
	vec2 fraction = fract(position);
	vec4 sum = vec4(0.0);
	float total = 0.0;
	float best_opacity = 0.0;
	front_km = CLOUD_VISIBLE_KM;
	for (int i = 0; i < 4; i++) {
		ivec2 offset = ivec2(i & 1, i >> 1);
		ivec2 cell = clamp(base + offset, ivec2(0), half_size - 1);
		vec2 weight = mix(1.0 - fraction, fraction, vec2(offset));
		vec3 geometry = read_geometry(cell);
		float bilateral = cloud_resolve_weight(geometry, scene_km, depth_scale, weight.x * weight.y);
		vec4 color = texelFetch(cloud_color, cell, 0);
		if (color.a > 0.002 && geometry.x > scene_km) { color = vec4(0.0); }
		float opacity = color.a * bilateral;
		if (opacity > best_opacity) { front_km = geometry.x; best_opacity = opacity; }
		color.rgb += vec3(1.0, 0.89, 0.73) * read_shafts(cell);
		sum += color * bilateral;
		total += bilateral;
	}
#ifdef CLOUD_MSAA
	const float min_valid_weight = 0.00001;
	return sum / max(total, min_valid_weight);
#else
	return sum / max(total, 0.10);
#endif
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
	float front;
	frag_color = filter_cloud(gl_FragCoord.xy, scene_km, front);
	if (frag_color.a == 0.0) {
		frag_color.rgb *= view_lighting.x;
		return;
	}
	frag_color.rgb = fogged_cloud(frag_color, uv);
	if (frag_color.a > 0.002 && front < min(scene_km, view_lighting.z)) {
		vec3 origin = ray_origin(uv, world_from_clip, eye_m.xyz);
		vec3 point = origin + world_ray(uv, world_from_clip, origin) * (front / WORLD_TO_KM);
		frag_color.rgb += beacon_radiance.rgb * (2.0 * frag_color.a * beacon_irradiance(point, beacon_lens, beacon_axis, false));
	}
}
