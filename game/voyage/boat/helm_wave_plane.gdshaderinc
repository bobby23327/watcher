uniform sampler2D near_plane_map : filter_linear, repeat_disable;
uniform float viewport_aspect = 1.7778;

const float HELM_MINIMUM_DEPTH_GRADIENT = 0.015;

vec3 helm_wave_point(vec2 plate_uv, vec2 screen_pixel) {
	vec2 size = vec2(textureSize(near_plane_map, 0));
	vec2 uv = (plate_uv * (size - 1.0) + 0.5) / size;
	float depth = textureLod(near_plane_map, uv, 0.0).r;
	vec2 screen_metric = screen_pixel * vec2(viewport_aspect, 1.0);
	vec2 gradient = vec2(dFdx(depth), dFdy(depth)) / screen_metric;
	return vec3(gradient, depth);
}

float helm_waterline_distance(vec3 wave_point, float exit_depth) {
	return (wave_point.z - exit_depth) / max(length(wave_point.xy), HELM_MINIMUM_DEPTH_GRADIENT);
}
