#ifdef SEA_REFRACTION_LOD_ZERO
uniform sampler2D sea_opaque_color : hint_screen_texture, repeat_disable, filter_linear;
#else
uniform sampler2D sea_opaque_color : hint_screen_texture, repeat_disable, filter_linear_mipmap;
#endif

const vec2 REFRACTION_VIEW_RANGE_M = vec2(8.0, 18.0);
const vec2 REFRACTION_COLUMN_RANGE_M = vec2(3.0, 5.0);
const vec2 REFRACTION_PATH_RANGE_M = vec2(6.5, 9.0);
const vec2 REFRACTION_SHALLOW_RANGE_M = vec2(0.12, 0.38);
const vec2 REFRACTION_VISIBLE_INTERFACE = vec2(0.90, 1.0);
const vec2 REFRACTION_GRAZING_COSINE = vec2(0.10, 0.32);
const float REFRACTION_MIN_DESCENT = 0.10;
const float REFRACTION_SCREEN_EDGE_PX = 2.0;
const float REFRACTION_SHIFT_LIMIT_SCREEN_HEIGHTS = 0.045;
const vec2 REFRACTION_DISPLACEMENT_COVER_RANGE = vec2(0.70, 1.0);
const float REFRACTION_MIN_DEPTH_STEP_M = 0.07;
const float REFRACTION_MAX_DEPTH_STEP_PER_M = 0.018;
const float REFRACTION_MIN_BED_TOLERANCE_M = 0.12;
const float REFRACTION_BED_TOLERANCE_PER_M = 0.28;
const float REFRACTION_CONNECTED_COVER = 0.99;

struct SeaBedSample {
	vec3 color;
	vec2 view_and_column_m;
};

struct SeaBedRay {
	vec3 direction;
	vec3 normal;
	float column_m;
	float path_m;
};

struct SeaRefractionView {
	vec2 uv;
	vec3 surface;
	vec3 to_eye;
	vec3 up;
	mat4 projection;
	mat4 inverse_projection;
	mat4 inverse_view;
};

float sea_refraction_weight(float range_m, vec2 view_and_column_m, float cover, float incidence) {
	if (range_m >= REFRACTION_VIEW_RANGE_M.y || view_and_column_m.y >= REFRACTION_COLUMN_RANGE_M.y
			|| view_and_column_m.x >= REFRACTION_PATH_RANGE_M.y) return 0.0;
	return (1.0 - smoothstep(REFRACTION_VIEW_RANGE_M.x, REFRACTION_VIEW_RANGE_M.y, range_m))
			* (1.0 - smoothstep(REFRACTION_PATH_RANGE_M.x, REFRACTION_PATH_RANGE_M.y, view_and_column_m.x))
			* (1.0 - smoothstep(REFRACTION_COLUMN_RANGE_M.x, REFRACTION_COLUMN_RANGE_M.y, view_and_column_m.y))
			* smoothstep(REFRACTION_VISIBLE_INTERFACE.x, REFRACTION_VISIBLE_INTERFACE.y, cover)
			* smoothstep(REFRACTION_GRAZING_COSINE.x, REFRACTION_GRAZING_COSINE.y, incidence);
}

float refraction_view_z(vec2 uv, float depth, mat4 inverse_projection) {
	#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
		depth = depth * 2.0 - 1.0;
	#endif
	vec4 point = inverse_projection * vec4(uv * 2.0 - 1.0, depth, 1.0);
	return point.z / max(point.w, 0.000001);
}

#ifndef SEA_REFRACTION_LOD_ZERO
const vec2 REFRACTION_BLUR_SCATTER_DEPTH = vec2(0.035, 0.13);
const vec2 REFRACTION_BLUR_COLUMN_M = vec2(0.22, 0.72);
const float REFRACTION_BLUR_MIN_DEPTH_TOLERANCE_M = 0.08;
const float REFRACTION_BLUR_DEPTH_TOLERANCE_PER_M = 0.009;
const int REFRACTION_MIP_FOOTPRINT = 4;

vec2 refraction_mip_depth_range(ivec2 first, ivec2 size, vec2 uv, vec2 hit_depths) {
	vec2 hit = uv * vec2(size) - 0.5;
	ivec2 hit_texel = ivec2(floor(hit));
	// Leave a guard band at gather boundaries for the sampler's fixed subtexel precision.
	vec2 phase = fract(hit);
	if (any(lessThan(phase, vec2(1.0 / 64.0))) || any(greaterThan(phase, vec2(63.0 / 64.0))))
		hit_texel = ivec2(-1);
	vec2 bounds = vec2(0.0, 1.0);
	for (int y = 0; y < REFRACTION_MIP_FOOTPRINT; y += 2) {
		for (int x = 0; x < REFRACTION_MIP_FOOTPRINT; x += 2) {
			ivec2 block = first + ivec2(x, y);
			vec2 depths = hit_depths;
			if (any(notEqual(block, hit_texel))) {
				vec2 center = vec2(block + ivec2(1)) / vec2(size);
				vec4 raw = textureGather(terrain_depth, center);
				depths = vec2(max(max(raw.x, raw.y), max(raw.z, raw.w)), min(min(raw.x, raw.y), min(raw.z, raw.w)));
			}
			bounds.x = max(bounds.x, depths.x);
			bounds.y = min(bounds.y, depths.y);
		}
	}
	return bounds;
}

float refraction_mip_continuity(SeaRefractionView eye, vec2 uv, vec2 hit_depths) {
	ivec2 size = textureSize(terrain_depth, 0);
	ivec2 mip_size = textureSize(sea_opaque_color, 1);
	// Bilinear filtering touches two adjacent mip texels along each axis. Check their full base-level footprint.
	ivec2 first = ivec2(floor(uv * vec2(mip_size) - 0.5)) * 2;
	if (any(lessThan(first, ivec2(0))) || any(greaterThan(first + ivec2(REFRACTION_MIP_FOOTPRINT), size))) return 0.0;
	vec2 depths = refraction_mip_depth_range(first, size, uv, hit_depths);
	float near_z = refraction_view_z(uv, depths.x, eye.inverse_projection);
	if (near_z >= eye.surface.z) return 0.0;
	float far_z = refraction_view_z(uv, depths.y, eye.inverse_projection);
	float tolerance = REFRACTION_BLUR_MIN_DEPTH_TOLERANCE_M - near_z * REFRACTION_BLUR_DEPTH_TOLERANCE_PER_M;
	return smoothstep(0.0, tolerance, eye.surface.z - near_z)
			* (1.0 - smoothstep(0.5 * tolerance, tolerance, near_z - far_z));
}

float refraction_color_mip(SeaRefractionView eye, vec2 uv, float path_m, float column_m, vec2 hit_depths) {
	float column = smoothstep(REFRACTION_BLUR_COLUMN_M.x, REFRACTION_BLUR_COLUMN_M.y, column_m);
	float optical_depth = path_m * (SEA_WATER_SCATTERING_PER_M.g + squall * SEA_STORM_SCATTERING_PER_M.g);
	float wanted = column * smoothstep(REFRACTION_BLUR_SCATTER_DEPTH.x, REFRACTION_BLUR_SCATTER_DEPTH.y, optical_depth);
	if (wanted <= 0.0) return 0.0;
	return wanted * refraction_mip_continuity(eye, uv, hit_depths);
}
#endif

vec2 seabed_hit(SeaRefractionView eye, SeaBedRay ray, vec2 uv, out vec2 depths) {
	// Check the whole bilinear footprint. Its nearest depth can see a rail where the centre sees the seabed.
	vec4 raw = textureGather(terrain_depth, uv);
	depths = vec2(max(max(raw.x, raw.y), max(raw.z, raw.w)), min(min(raw.x, raw.y), min(raw.z, raw.w)));
	vec3 hit = contact_view_from_depth(uv, depths.x, eye.inverse_projection);
	vec3 gap = hit - eye.surface;
	float depth_tolerance_m = REFRACTION_MIN_DEPTH_STEP_M - hit.z * REFRACTION_MAX_DEPTH_STEP_PER_M;
	if (min(-gap.z, -dot(gap, ray.normal)) < REFRACTION_MIN_DEPTH_STEP_M) return vec2(0.0);
	float far_z = refraction_view_z(uv, depths.y, eye.inverse_projection);
	if (hit.z - far_z > depth_tolerance_m) return vec2(0.0);
	float column_m = -dot(gap, eye.up);
	float path_m = length(gap);
	float bed_tolerance_m = REFRACTION_MIN_BED_TOLERANCE_M + ray.column_m * REFRACTION_BED_TOLERANCE_PER_M;
	if (column_m < REFRACTION_MIN_DEPTH_STEP_M || abs(column_m - ray.column_m) > bed_tolerance_m
			|| path_m > ray.path_m + bed_tolerance_m) return vec2(0.0);
	vec3 world_hit = (eye.inverse_view * vec4(hit, 1.0)).xyz;
	vec2 hit_xz = (coast_from_world * vec4(world_hit, 1.0)).xz;
	if (tide_pool_cell_cover(tide_pool_barrier(hit_xz), water_position.y) < REFRACTION_CONNECTED_COVER)
		return vec2(0.0);
	return vec2(path_m, column_m);
}

vec2 bounded_refraction_offset(SeaRefractionView eye, SeaBedRay ray, float coverage, vec2 size) {
	float shallow = smoothstep(REFRACTION_SHALLOW_RANGE_M.x, REFRACTION_SHALLOW_RANGE_M.y, ray.column_m);
	float visible = smoothstep(REFRACTION_DISPLACEMENT_COVER_RANGE.x, REFRACTION_DISPLACEMENT_COVER_RANGE.y, coverage);
	if (shallow * visible <= 0.0) return vec2(0.0);
	vec4 clip = eye.projection * vec4(eye.surface + ray.direction * ray.path_m, 1.0);
	if (clip.w <= 0.0) return vec2(0.0);
	vec2 offset_uv = clip.xy / clip.w * 0.5 + 0.5 - eye.uv;
	vec2 offset_px = offset_uv * size;
	float shift_limit_px = REFRACTION_SHIFT_LIMIT_SCREEN_HEIGHTS * size.y;
	vec2 edge_px = min(eye.uv, 1.0 - eye.uv) * size;
	float edge_limit_px = max(0.0, min(edge_px.x, edge_px.y) - REFRACTION_SCREEN_EDGE_PX);
	// This smooth limit stays inside both bounds as the source approaches the screen border.
	float limit = edge_limit_px * shift_limit_px / (edge_limit_px + shift_limit_px);
	return offset_uv * (shallow * visible * min(1.0, limit / max(length(offset_px), REFRACTION_SCREEN_EDGE_PX)));
}

SeaBedSample refracted_seabed(SeaRefractionView eye, SeaBedRay ray, vec2 original_path, float coverage) {
	vec2 size = vec2(textureSize(sea_opaque_color, 0));
	vec2 offset = bounded_refraction_offset(eye, ray, coverage, size);
	if (any(notEqual(offset, vec2(0.0)))) {
		vec2 uv = eye.uv + offset;
		vec2 depths;
		vec2 hit = seabed_hit(eye, ray, uv, depths);
		if (hit.x > 0.0) {
			float lod = 0.0;
			#ifndef SEA_REFRACTION_LOD_ZERO
				lod = refraction_color_mip(eye, uv, hit.x, hit.y, depths);
			#endif
			return SeaBedSample(textureLod(sea_opaque_color, uv, lod).rgb, hit);
		}
	}
	ivec2 pixel = ivec2(eye.uv * size);
	return SeaBedSample(texelFetch(sea_opaque_color, pixel, 0).rgb, original_path);
}

SeaBedSample sample_sea_bed(SeaRefractionView eye, vec3 normal_view, vec2 scene_path, float weight, SeaBedSample surveyed) {
	if (weight <= 0.0 || scene_path.x <= 0.0 || scene_path.y <= 0.0) return surveyed;
	vec3 transmitted = refract(-eye.to_eye, normal_view, AIR_TO_WATER_IOR);
	float descent = -dot(transmitted, eye.up);
	if (descent <= REFRACTION_MIN_DESCENT) return surveyed;
	float path_m = min(scene_path.y / descent, REFRACTION_PATH_RANGE_M.y);
	SeaBedRay ray = SeaBedRay(transmitted, normal_view, scene_path.y, path_m);
	SeaBedSample seabed = refracted_seabed(eye, ray, scene_path, weight);
	return SeaBedSample(mix(surveyed.color, seabed.color, weight),
			mix(surveyed.view_and_column_m, seabed.view_and_column_m, weight));
}
