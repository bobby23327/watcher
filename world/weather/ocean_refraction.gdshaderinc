#ifdef SEA_REFRACTION_LOD_ZERO
uniform sampler2D sea_opaque_color : hint_screen_texture, repeat_disable, filter_linear;
#else
uniform sampler2D sea_opaque_color : hint_screen_texture, repeat_disable, filter_linear_mipmap;
#endif

const vec4 SOUTH_BAY_REFRACTION_BOUNDS_M = vec4(-32.0, 25.0, 12.0, 56.0);
const float REFRACTION_SITE_FEATHER_M = 4.0;
const vec2 REFRACTION_VIEW_RANGE_M = vec2(8.0, 18.0);
const vec2 REFRACTION_COLUMN_RANGE_M = vec2(3.0, 5.0);
const vec2 REFRACTION_SHALLOW_RANGE_M = vec2(0.12, 0.38);
const vec2 REFRACTION_VISIBLE_INTERFACE = vec2(0.90, 1.0);
const vec2 REFRACTION_GRAZING_COSINE = vec2(0.10, 0.32);
const float REFRACTION_MAX_PATH_M = 9.0;
const float REFRACTION_MIN_DESCENT = 0.10;
const float REFRACTION_SCREEN_EDGE_PX = 2.0;
const float REFRACTION_SHIFT_LIMIT_SCREEN_HEIGHTS = 0.045;
const vec2 REFRACTION_DISPLACEMENT_COVER_RANGE = vec2(0.70, 1.0);
const float REFRACTION_MIN_DEPTH_STEP_M = 0.07;
const float REFRACTION_MAX_DEPTH_STEP_PER_M = 0.018;
const float REFRACTION_MIN_BED_TOLERANCE_M = 0.12;
const float REFRACTION_BED_TOLERANCE_PER_M = 0.28;
const float REFRACTION_STABLE_HIT = 0.99;

struct SeaBedOptics {
	vec3 radiance;
	vec3 transmission;
	float weight;
};

struct SeaBedRay {
	vec3 surface;
	vec3 direction;
	vec3 up;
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

float south_bay_refraction_weight(vec2 coast_xz, float range_m, float column_m, float cover, float incidence) {
	vec2 distance_to_boundary = min(coast_xz - SOUTH_BAY_REFRACTION_BOUNDS_M.xy,
			SOUTH_BAY_REFRACTION_BOUNDS_M.zw - coast_xz);
	float site = smoothstep(0.0, REFRACTION_SITE_FEATHER_M, min(distance_to_boundary.x, distance_to_boundary.y));
	return site * (1.0 - smoothstep(REFRACTION_VIEW_RANGE_M.x, REFRACTION_VIEW_RANGE_M.y, range_m))
			* (1.0 - smoothstep(REFRACTION_COLUMN_RANGE_M.x, REFRACTION_COLUMN_RANGE_M.y, column_m))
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

float refraction_footprint_trust(vec2 uv, float surface_z, mat4 inverse_projection) {
	// A valid centre depth still lets bilinear colour pick up a foreground rock in a neighbouring texel.
	vec4 raw = textureGather(terrain_depth, uv);
	float nearest = max(max(raw.x, raw.y), max(raw.z, raw.w));
	float farthest = min(min(raw.x, raw.y), min(raw.z, raw.w));
	float near_z = refraction_view_z(uv, nearest, inverse_projection);
	float far_z = refraction_view_z(uv, farthest, inverse_projection);
	float tolerance_m = REFRACTION_MIN_DEPTH_STEP_M - near_z * REFRACTION_MAX_DEPTH_STEP_PER_M;
	return smoothstep(0.0, REFRACTION_MIN_DEPTH_STEP_M, surface_z - near_z)
			* (1.0 - smoothstep(tolerance_m, 2.0 * tolerance_m, near_z - far_z));
}

float refraction_hit_trust(SeaBedRay ray, vec3 gap) {
	float hit_column = -dot(gap, ray.up);
	float tolerance_m = REFRACTION_MIN_BED_TOLERANCE_M + ray.column_m * REFRACTION_BED_TOLERANCE_PER_M;
	float error_m = abs(hit_column - ray.column_m);
	return (1.0 - smoothstep(tolerance_m, 2.0 * tolerance_m, error_m))
			* smoothstep(0.0, REFRACTION_MIN_DEPTH_STEP_M, hit_column)
			* (1.0 - smoothstep(ray.path_m + tolerance_m, ray.path_m + 2.0 * tolerance_m, length(gap)));
}

#ifndef SEA_REFRACTION_LOD_ZERO
const vec2 REFRACTION_BLUR_PATH_M = vec2(0.75, 3.8);
const vec2 REFRACTION_BLUR_COLUMN_M = vec2(0.22, 0.72);
const int REFRACTION_MAX_COLOR_MIP = 2;
const float REFRACTION_BLUR_MIN_DEPTH_TOLERANCE_M = 0.08;
const float REFRACTION_BLUR_DEPTH_TOLERANCE_PER_M = 0.009;
const float REFRACTION_SECOND_MIP_CONTINUITY = 0.8;

vec2 refraction_mip_depth_range(ivec2 first, int side, ivec2 size) {
	vec2 bounds = vec2(0.0, 1.0);
	for (int y = 0; y < side; y += 2) {
		for (int x = 0; x < side; x += 2) {
			vec2 center = vec2(first + ivec2(x + 1, y + 1)) / vec2(size);
			vec4 raw = textureGather(terrain_depth, center);
			bounds.x = max(bounds.x, max(max(raw.x, raw.y), max(raw.z, raw.w)));
			bounds.y = min(bounds.y, min(min(raw.x, raw.y), min(raw.z, raw.w)));
		}
	}
	return bounds;
}

float refraction_mip_continuity(SeaRefractionView eye, vec2 uv, int mip) {
	ivec2 size = textureSize(terrain_depth, 0);
	int stride = 1 << mip;
	ivec2 mip_size = textureSize(sea_opaque_color, mip);
	// Bilinear filtering touches two adjacent mip texels along each axis. Check their full base-level footprint.
	ivec2 first = ivec2(floor(uv * vec2(mip_size) - 0.5)) * stride;
	int side = 2 * stride;
	if (any(lessThan(first, ivec2(0))) || any(greaterThan(first + ivec2(side), size))) return 0.0;
	vec2 depths = refraction_mip_depth_range(first, side, size);
	float near_z = refraction_view_z(uv, depths.x, eye.inverse_projection);
	float far_z = refraction_view_z(uv, depths.y, eye.inverse_projection);
	float tolerance = REFRACTION_BLUR_MIN_DEPTH_TOLERANCE_M - near_z * REFRACTION_BLUR_DEPTH_TOLERANCE_PER_M;
	return smoothstep(0.0, tolerance, eye.surface.z - near_z)
			* (1.0 - smoothstep(0.5 * tolerance, tolerance, near_z - far_z));
}

float refraction_color_mip(SeaRefractionView eye, vec2 uv, float path_m, float column_m) {
	float column = smoothstep(REFRACTION_BLUR_COLUMN_M.x, REFRACTION_BLUR_COLUMN_M.y, column_m);
	float wanted = float(REFRACTION_MAX_COLOR_MIP) * column * smoothstep(REFRACTION_BLUR_PATH_M.x, REFRACTION_BLUR_PATH_M.y, path_m);
	if (wanted <= 0.0) return 0.0;
	float first_mip = refraction_mip_continuity(eye, uv, 1);
	float lod = min(1.0, wanted) * first_mip;
	if (wanted <= 1.0 || first_mip <= REFRACTION_SECOND_MIP_CONTINUITY) return lod;
	float second_mip = refraction_mip_continuity(eye, uv, REFRACTION_MAX_COLOR_MIP);
	return lod + (wanted - 1.0) * second_mip * smoothstep(REFRACTION_SECOND_MIP_CONTINUITY, 1.0, first_mip);
}
#endif

vec2 seabed_hit(SeaRefractionView eye, SeaBedRay ray, vec2 uv) {
	vec3 hit = contact_scene_view(uv, eye.inverse_projection);
	vec3 gap = hit - ray.surface;
	float trust = refraction_hit_trust(ray, gap);
	if (trust <= 0.0) return vec2(0.0, ray.path_m);
	vec3 world_hit = (eye.inverse_view * vec4(hit, 1.0)).xyz;
	vec2 hit_xz = (coast_from_world * vec4(world_hit, 1.0)).xz;
	trust *= tide_pool_cell_cover(tide_pool_barrier(hit_xz), water_position.y);
	trust *= refraction_footprint_trust(uv, ray.surface.z, eye.inverse_projection);
	return vec2(trust, length(gap));
}

vec2 bounded_refraction_offset(SeaRefractionView eye, SeaBedRay ray, float coverage) {
	float shallow = smoothstep(REFRACTION_SHALLOW_RANGE_M.x, REFRACTION_SHALLOW_RANGE_M.y, ray.column_m);
	float visible = smoothstep(REFRACTION_DISPLACEMENT_COVER_RANGE.x, REFRACTION_DISPLACEMENT_COVER_RANGE.y, coverage);
	if (shallow * visible <= 0.0) return vec2(0.0);
	vec4 clip = eye.projection * vec4(ray.surface + ray.direction * ray.path_m, 1.0);
	if (clip.w <= 0.0) return vec2(0.0);
	vec2 size = vec2(textureSize(sea_opaque_color, 0));
	vec2 offset_px = (clip.xy / clip.w * 0.5 + 0.5 - eye.uv) * size;
	float shift_limit_px = REFRACTION_SHIFT_LIMIT_SCREEN_HEIGHTS * size.y;
	vec2 edge_px = min(eye.uv, 1.0 - eye.uv) * size;
	float edge_limit_px = max(0.0, min(edge_px.x, edge_px.y) - REFRACTION_SCREEN_EDGE_PX);
	// Shrinking the displacement keeps a single image as the source approaches the screen border.
	float limit = edge_limit_px * (1.0 - exp(-shift_limit_px / max(edge_limit_px, REFRACTION_SCREEN_EDGE_PX)));
	return offset_px * (shallow * visible * min(1.0, limit / max(length(offset_px), REFRACTION_SCREEN_EDGE_PX))) / size;
}

vec4 refracted_seabed(SeaRefractionView eye, SeaBedRay ray, float coverage) {
	vec2 offset = bounded_refraction_offset(eye, ray, coverage);
	vec2 uv = eye.uv;
	float path_m = ray.path_m;
	float lod = 0.0;
	if (any(notEqual(offset, vec2(0.0)))) {
		vec2 hit = seabed_hit(eye, ray, uv + offset);
		if (hit.x > 0.0 && hit.x < REFRACTION_STABLE_HIT) {
			offset *= hit.x;
			hit = seabed_hit(eye, ray, uv + offset);
		}
		if (hit.x >= REFRACTION_STABLE_HIT) {
			uv += offset;
			path_m = hit.y;
			#ifndef SEA_REFRACTION_LOD_ZERO
				lod = refraction_color_mip(eye, uv, path_m, ray.column_m);
			#endif
		}
	}
	return vec4(textureLod(sea_opaque_color, uv, lod).rgb, path_m);
}

SeaBedOptics sample_sea_bed(SeaRefractionView eye, vec3 normal_view, float original_path_m, float weight) {
	SeaBedOptics unresolved = SeaBedOptics(vec3(0.0), vec3(0.0), 0.0);
	if (weight <= 0.0 || original_path_m <= 0.0 || original_path_m >= REFRACTION_MAX_PATH_M) return unresolved;
	float column_m = original_path_m * dot(eye.to_eye, eye.up);
	if (column_m <= 0.0) return unresolved;
	vec3 transmitted = refract(-eye.to_eye, normal_view, AIR_TO_WATER_IOR);
	float descent = -dot(transmitted, eye.up);
	if (descent <= REFRACTION_MIN_DESCENT) return unresolved;
	float path_m = min(column_m / descent, REFRACTION_MAX_PATH_M);
	SeaBedRay ray = SeaBedRay(eye.surface, transmitted, eye.up, column_m, path_m);
	vec4 seabed = refracted_seabed(eye, ray, weight);
	vec3 transmission = exp(-SEA_EXTINCTION_PER_M * seabed.a);
	return SeaBedOptics(seabed.rgb * transmission, transmission, weight);
}
