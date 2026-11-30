#define LAUNCH_WATER_LIGHTING

instance uniform vec4 launch_searchlight_origin_range = vec4(0.0);
instance uniform vec4 launch_bow_fill_origin_range = vec4(0.0);

const vec2 LAUNCH_LAMP_RAY_TOLERANCE_M = vec2(0.035, 0.075);
const float LAUNCH_WATER_SCATTER_GAIN = 0.42;
const float LAUNCH_WATER_SCATTER_SATURATION = 0.55;
const vec3 LAUNCH_SCATTER_LUMINANCE = vec3(0.2126, 0.7152, 0.0722);

float launch_lamp_ray_match(vec4 lamp, vec3 light_world) {
	vec3 to_lamp = lamp.xyz - world_surface;
	if (dot(to_lamp, to_lamp) >= lamp.w * lamp.w || dot(to_lamp, light_world) <= 0.0) return 0.0;
	// Forward+ supplies a direction, with reduced precision on some GPUs, instead of a light origin.
	vec3 ray_offset = cross(to_lamp, light_world);
	vec2 tolerance_squared = LAUNCH_LAMP_RAY_TOLERANCE_M * LAUNCH_LAMP_RAY_TOLERANCE_M;
	return 1.0 - smoothstep(tolerance_squared.x, tolerance_squared.y, dot(ray_offset, ray_offset));
}

vec3 launch_water_column_scatter(vec3 scatter, vec3 light_view, mat3 view_to_world) {
	if (max(launch_searchlight_origin_range.w, launch_bow_fill_origin_range.w) <= 0.0) return scatter;
	vec3 light_world = view_to_world * light_view;
	float launch = max(launch_lamp_ray_match(launch_searchlight_origin_range, light_world),
			launch_lamp_ray_match(launch_bow_fill_origin_range, light_world));
	vec3 neutral = vec3(dot(scatter, LAUNCH_SCATTER_LUMINANCE));
	vec3 softened = LAUNCH_WATER_SCATTER_GAIN * mix(neutral, scatter, LAUNCH_WATER_SCATTER_SATURATION);
	return mix(scatter, softened, launch);
}
