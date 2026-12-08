shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, shadows_disabled, ambient_light_disabled, blend_add, depth_draw_never;

#include "res://world/weather/spray_volume.gdshaderinc"
#include "res://world/weather/spindrift_parcels.gdshaderinc"

instance uniform vec3 spray_sky_fill = vec3(0.31, 0.39, 0.43);
const int MIST_SAMPLES = 4;
const int RETURN_SPLASH_BEADS = 4;
const vec3 WIND_TRAIL_INITIAL_RADIUS_M = vec3(1.18, 0.28, 0.24);
const vec3 WIND_TRAIL_FINAL_RADIUS_M = vec3(3.85, 0.90, 0.68);
const float WIND_TRAIL_OPACITY = 0.88;
const vec2 MIST_REACH_M = vec2(0.65, 1.30);
const vec2 MIST_EXTINCTION = vec2(1.12, 0.38);
const vec3 MIST_ALBEDO = vec3(0.85, 0.90, 0.93);
const vec3 RETURN_SPLASH_MIN_RADIUS_M = vec3(0.22, 0.16, 0.22);
const vec3 RETURN_SPLASH_MAX_RADIUS_M = vec3(0.40, 0.27, 0.40);
const vec2 WAVELET_DRAW_DISTANCE_M = vec2(16.0, 24.0);
const float PROXY_NEAR_GAP_M = 0.0001;
varying flat vec3 parcel_center;
varying flat mat3 world_to_parcel;
varying flat float bead_filter;
varying flat float encoded_size;
varying flat float life;
varying flat float seed;
varying flat float opacity;

vec3 parcel_radii(float size, float age) {
	if (is_wavelet_splash(size)) return mix(vec3(0.19, 0.17, 0.15), vec3(0.39, 0.31, 0.27), size - WAVELET_SPLASH_SIZE_OFFSET);
	if (is_return_splash(size)) return mix(RETURN_SPLASH_MIN_RADIUS_M, RETURN_SPLASH_MAX_RADIUS_M, spray_size(size));
	if (is_wind_trail(size)) return mix(WIND_TRAIL_INITIAL_RADIUS_M, WIND_TRAIL_FINAL_RADIUS_M, age) * mix(0.65, 1.0, spray_size(size));
	if (size >= 0.0) return vec3(mix(0.050, 0.105, size));
	float reach = mix(MIST_REACH_M.x, MIST_REACH_M.y, -size);
	// The particle's first axis follows the wind. Starting compact at the crest and expanding downwind preserves depth bounds while billowing out.
	return reach * vec3(0.45 + 1.57 * age, 0.15 + 0.33 * age, 0.19 + 0.43 * age);
}

vec3 parcel_proxy(vec2 corner, vec3 center, vec3 radius, mat3 flight, mat4 projection, float near_z) {
	vec3 extent = abs(flight[0]) * radius.x + abs(flight[1]) * radius.y + abs(flight[2]) * radius.z;
	float front = min(near_z - PROXY_NEAR_GAP_M, center.z + extent.z);
	float back = min(front, center.z - extent.z);
	vec2 low = center.xy - extent.xy;
	vec2 high = center.xy + extent.xy;
	if (projection[3].w == 0.0) {
		float shrink = front / back;
		low = min(low, low * shrink);
		high = max(high, high * shrink);
	}
	return vec3(mix(low, high, corner), front);
}

void vertex() {
	encoded_size = INSTANCE_CUSTOM.w;
	life = clamp(INSTANCE_CUSTOM.z / max(0.01, COLOR.g), 0.0, 1.0);
	seed = COLOR.r;
	opacity = COLOR.a * smoothstep(0.0, 0.06, life) * (1.0 - smoothstep(0.38, 1.0, life));
	if (is_wind_trail(encoded_size)) opacity *= WIND_TRAIL_OPACITY;
	if (is_wavelet_splash(encoded_size)) {
		float reach = length(MODELVIEW_MATRIX[3].xyz);
		opacity *= smoothstep(0.5, 1.4, reach) * (1.0 - smoothstep(WAVELET_DRAW_DISTANCE_M.x, WAVELET_DRAW_DISTANCE_M.y, reach));
	}
	parcel_center = MODEL_MATRIX[3].xyz;
	vec3 radii = parcel_radii(encoded_size, life);
	mat3 flight = mat3(MODEL_MATRIX);
	world_to_parcel = transpose(mat3(flight[0] / radii.x, flight[1] / radii.y, flight[2] / radii.z));
	// Broaden unresolved droplets by a fraction of a pixel and compensate their projected area in the fragment.
	float clip_w = (PROJECTION_MATRIX * MODELVIEW_MATRIX[3]).w;
	float pixel_m = 2.0 * max(0.0, clip_w) / (VIEWPORT_SIZE.y * abs(PROJECTION_MATRIX[1][1]));
	bead_filter = encoded_size >= 0.0 ? min(1.0, 0.50 * pixel_m / radii.x) : 0.0;
	if (is_return_splash(encoded_size)) bead_filter = min(1.0, 0.50 * pixel_m / radii.y);
	if (is_wavelet_splash(encoded_size)) bead_filter = min(0.35, 0.29 * pixel_m / radii.y);
	if (opacity > 0.0) {
		float near_z = spray_unproject(vec2(0.5), 1.0, INV_PROJECTION_MATRIX).z;
		VERTEX = parcel_proxy(UV, MODELVIEW_MATRIX[3].xyz, radii * (1.0 + bead_filter),
				mat3(MODELVIEW_MATRIX), PROJECTION_MATRIX, near_z);
		POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
	} else {
		POSITION = vec4(2.0, 2.0, 1.0, 1.0);
	}
}

float parcel_proxy_back(vec3 origin, vec3 direction, float radius) {
	// The original box defines the clipping envelope for the analytic curled tongue.
	vec3 axis_sign = mix(vec3(-1.0), vec3(1.0), greaterThanEqual(direction, vec3(0.0)));
	vec3 reciprocal = axis_sign / max(abs(direction), vec3(0.000001));
	vec3 entry = (-axis_sign * radius - origin) * reciprocal;
	vec3 exit = (axis_sign * radius - origin) * reciprocal;
	float front = max(entry.x, max(entry.y, entry.z));
	float back = min(exit.x, min(exit.y, exit.z));
	return back > max(0.0, front) ? back : -1.0;
}

float mist_density(vec3 point) {
	vec3 variation = fract(seed * vec3(7.13, 11.71, 19.31));
	// Wind strips a thin, curling filament from the crest. Its core opens and breaks up downwind.
	vec3 uv = point * vec3(0.22, 0.38, 0.49) + variation - vec3(0.19, 0.08, 0.02) * life;
	vec2 billow = textureLod(spray_billows, uv, 0.0).rg;
	float curl = sin(4.0 * point.x + 5.1 * seed - 3.0 * life);
	float radial = length(vec2(point.y + 0.34 * curl,
			point.z + 0.30 * sin(3.3 * point.x + seed * 6.0) + 0.24 * point.y));
	float core = 1.0 - smoothstep(0.05, 0.55 + 0.24 * billow.r, radial + 0.18 * (billow.g - 0.5));
	float envelope = max(0.0, 1.0 - dot(point, point));
	float filaments = smoothstep(0.37, 0.69, billow.r + 0.50 * (billow.g - 0.50));
	return envelope * core * (0.035 + 1.35 * filaments);
}

float integrate_mist(vec3 origin, vec3 direction, vec2 span) {
	float step_m = (span.y - span.x) / float(MIST_SAMPLES);
	vec3 point = origin + direction * (span.x + 0.5 * step_m);
	float density = 0.0;
	for (int i = 0; i < MIST_SAMPLES; i++) {
		density += mist_density(point);
		point += direction * step_m;
	}
	float extinction = mix(MIST_EXTINCTION.x, MIST_EXTINCTION.y, life);
	return 1.0 - exp(-extinction * density * step_m);
}

void intersect_bead(vec3 origin, vec3 direction, vec4 sphere, inout float first, inout vec3 normal, inout float coverage) {
	float radius = sqrt(sphere.w * sphere.w + bead_filter * bead_filter);
	vec3 offset = origin - sphere.xyz;
	vec2 span = spray_sphere_span(offset / radius, direction / radius);
	float front = max(0.0, span.x);
	if (span.y <= front || (first >= 0.0 && front >= first)) return;
	first = front;
	normal = (offset + direction * front) / radius;
	float chord = (span.y - span.x) * length(direction) / (2.0 * radius);
	coverage = smoothstep(0.0, 0.55, chord) * (sphere.w * sphere.w / (radius * radius));
}

float bead_cluster(vec3 origin, vec3 direction, out float first, out vec3 normal) {
	first = -1.0;
	float spread = 0.70 + 0.38 * life;
	float coverage = 0.0;
	normal = vec3(0.0, 1.0, 0.0);
	intersect_bead(origin, direction, vec4(spread * vec3(-0.42, 0.13 - 0.38 * seed, 0.31), 0.26), first, normal, coverage);
	intersect_bead(origin, direction, vec4(spread * vec3(0.18, -0.34 + 0.43 * seed, -0.36), 0.20), first, normal, coverage);
	intersect_bead(origin, direction, vec4(spread * vec3(0.49, 0.34 - 0.25 * seed, 0.14), 0.14), first, normal, coverage);
	return coverage;
}

float return_splash(vec3 origin, vec3 direction, out float first, out vec3 normal) {
	first = -1.0;
	normal = vec3(0.0, 1.0, 0.0);
	float coverage = 0.0;
	float spread = mix(0.10, 0.80, life);
	float arc = 4.0 * life * (1.0 - life);
	for (int i = 0; i < RETURN_SPLASH_BEADS; i++) {
		float fraction = float(i) / float(RETURN_SPLASH_BEADS);
		float variation = fract(seed + fraction * 1.62);
		float angle = TAU * (seed + fraction) + 0.36 * variation;
		float radius = spread * mix(0.66, 1.0, variation);
		vec3 center = vec3(cos(angle) * radius, arc * mix(0.26, 0.67, variation), sin(angle) * radius);
		intersect_bead(origin, direction, vec4(center, mix(0.10, 0.18, variation)), first, normal, coverage);
	}
	return coverage;
}

#include "res://world/weather/spindrift_wavelet_shape.gdshaderinc"

float wet_particle_surface(vec3 origin, vec3 direction, out float first, out vec3 normal, out bool film) {
	film = false;
	if (is_wavelet_splash(encoded_size))
		return wavelet_surface(origin, direction, encoded_size - WAVELET_SPLASH_SIZE_OFFSET, first, normal, film);
	if (is_return_splash(encoded_size)) return return_splash(origin, direction, first, normal);
	return bead_cluster(origin, direction, first, normal);
}

void fragment() {
	SprayRay ray = spray_view_ray(SCREEN_UV, INV_PROJECTION_MATRIX, INV_VIEW_MATRIX);
	vec3 origin = world_to_parcel * (ray.origin - parcel_center);
	vec3 direction = world_to_parcel * ray.direction;
	float proxy_back = parcel_proxy_back(origin, direction, 1.0 + bead_filter);
	if (proxy_back <= 0.0) discard;
	vec3 proxy_view = ray.view_origin + ray.view_direction * proxy_back;
	vec4 proxy_clip = PROJECTION_MATRIX * vec4(proxy_view, 1.0);
	if (proxy_clip.z < CLIP_SPACE_FAR * proxy_clip.w) discard;
	LIGHT_VERTEX = proxy_view;
	float first;
	if (encoded_size < 0.0) {
		vec2 span = visible_mist_span(origin, direction, SCREEN_UV, INV_PROJECTION_MATRIX, ray);
		if (span.y <= span.x) discard;
		first = span.x;
		ALPHA = opacity * integrate_mist(origin, direction, span);
		NORMAL = mat3(VIEW_MATRIX) * vec3(0.0, 1.0, 0.0);
		ALBEDO = MIST_ALBEDO;
		ROUGHNESS = 0.92;
		SPECULAR = 0.08;
	} else {
		vec3 surface_normal;
		bool film;
		bool wavelet = is_wavelet_splash(encoded_size);
		float coverage = wet_particle_surface(origin, direction, first, surface_normal, film);
		if (coverage <= 0.0 || first >= spray_solid_distance(SCREEN_UV, INV_PROJECTION_MATRIX, ray)) discard;
		NORMAL = normalize(mat3(VIEW_MATRIX) * transpose(world_to_parcel) * surface_normal);
		ALBEDO = film ? vec3(0.40, 0.57, 0.60) : (wavelet ? vec3(0.66, 0.78, 0.81) : vec3(0.63, 0.73, 0.78));
		ROUGHNESS = film ? 0.44 : (wavelet ? 0.39 : 0.23);
		SPECULAR = film ? 0.22 : (wavelet ? 0.31 : 0.62);
		ALPHA = (film ? 0.61 : (wavelet ? 0.76 : 0.70)) * coverage * opacity;
	}
	DEPTH = spray_fragment_depth(ray.origin + ray.direction * first, VIEW_MATRIX, PROJECTION_MATRIX);
	EMISSION = ALBEDO * spray_sky_fill;
}
