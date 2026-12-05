shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never;

#include "rain_shelter.gdshaderinc"
#include "precipitation_cover.gdshaderinc"
#include "launch_rain_cover.gdshaderinc"
#include "squall_sheets.gdshaderinc"
#include "solar_cloud_projection.gdshaderinc"
#include "cloud_wall_receiver.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"

uniform vec4 fade_range = vec4(3.2, 7.0, 29.0, 47.0);
uniform float streak_width_m = 0.018;
uniform float opacity : hint_range(0.0, 1.0) = 0.60;
uniform float rain_contrast = 1.0;
uniform bool grouped = true;
uniform bool sheltered = false;
uniform bool rain_solar_lighting = false;
uniform vec3 solar_direction = vec3(0.0, 1.0, 0.0);
uniform vec4 beacon_lens = vec4(0.0);
uniform vec4 beacon_axis = vec4(0.0);
uniform vec4 beacon_radiance = vec4(0.0);

const float EXPOSURE_SECONDS = 0.014;
const float FILTER_WIDTH_PX = 2.0;
const float NEAR_DEFOCUS_M = 0.035;
const vec2 FOCUS_RANGE_M = vec2(1.2, 6.0);
const vec2 SHELTER_EDGE_M = vec2(6.0, 7.5);
const vec2 BAND_OPACITY_RANGE = vec2(0.55, 1.25);
const float SQUALL_OPACITY_GAIN = 0.5;
const float TAIL_START_UV = 0.12;
const float HEAD_SOFTNESS_UV = 0.18;
const float TAIL_WIDTH_RATIO = 0.60;
const vec2 DIRECTIONAL_SCATTER = vec2(0.20, 0.80);
const vec2 LOCAL_LIGHT_SCATTER = vec2(0.75, 1.30);
const float BEACON_STREAK_GAIN = 14.0;
const float MIN_PROJECTED_STREAK_LENGTH = 0.0001;
const float MIN_DRAWN_WIDTH_M = 0.0001;
const vec4 CULLED_STREAK_POSITION = vec4(-2.0, -2.0, 0.0, 1.0);
varying flat vec2 streak_opacity_and_solar_gain;
varying flat float streak_beacon_scatter;

float rain_visibility(vec3 world, vec3 upstream, float distance_m) {
	float visibility = smoothstep(fade_range.x, fade_range.y, distance_m)
		* (1.0 - smoothstep(fade_range.z, fade_range.w, distance_m));
	if (visibility <= 0.0) return 0.0;
	visibility *= launch_rain_exposure(world, upstream);
	if (visibility <= 0.0) return 0.0;
	visibility *= exposed_rain(world) * precipitation_exposure(world);
	// Standalone weather scenes can report an indoor observer without supplying a building envelope.
	if (sheltered && shelter_count == 0) visibility *= smoothstep(SHELTER_EDGE_M.x, SHELTER_EDGE_M.y, distance_m);
	if (visibility <= 0.0) return 0.0;
	float rain = local_rain(world);
	if (rain_field_enabled && rain <= 0.0) return 0.0;
	if (grouped) visibility *= mix(BAND_OPACITY_RANGE.x, BAND_OPACITY_RANGE.y, rain_band_density(world));
	return visibility * (1.0 + SQUALL_OPACITY_GAIN * squall_sheet(world, rain));
}

vec2 streak_screen_axis(vec3 point, vec3 travel, float clip_w, float projection_w) {
	vec2 projected = travel.xy * clip_w - point.xy * (projection_w * travel.z);
	float projected_length = length(projected);
	return projected_length > MIN_PROJECTED_STREAK_LENGTH ? projected / projected_length : vec2(0.0, 1.0);
}

float broadened_streak_width(float width_m, float clip_w, float distance_m, float projection_y, float viewport_height) {
	float pixel_m = 2.0 * abs(clip_w) / (abs(projection_y) * viewport_height);
	float defocus_m = NEAR_DEFOCUS_M * (1.0 - smoothstep(FOCUS_RANGE_M.x, FOCUS_RANGE_M.y, distance_m));
	// Broadening a glint distributes its light across pixels, especially close to the lens.
	float filter_m = FILTER_WIDTH_PX * pixel_m;
	return length(vec3(width_m, filter_m, defocus_m));
}

float rain_beacon_scatter(vec3 world, vec3 eye) {
	float energy = beacon_irradiance(world, beacon_lens, beacon_axis, false);
	if (energy <= 0.0) return 0.0;
	float forward = max(0.0, dot(normalize(world - beacon_lens.xyz), normalize(eye - world)));
	return energy * BEACON_STREAK_GAIN * mix(0.32, 1.0, forward * forward);
}

void vertex() {
	vec3 world = MODEL_MATRIX[3].xyz;
	vec3 point = MODELVIEW_MATRIX[3].xyz;
	float distance_m = length(point);
	vec3 rain_direction = normalize(MODEL_MATRIX[1].xyz);
	float width_m = streak_width_m * INSTANCE_CUSTOM.x;
	float alpha = rain_visibility(world, -rain_direction, distance_m) * rain_contrast * opacity;
	streak_beacon_scatter = alpha > 0.0 && beacon_lens.w > 0.0 ? rain_beacon_scatter(world, CAMERA_POSITION_WORLD) : 0.0;
	if ((rain_solar_lighting || rain_field_enabled) && !(alpha > 0.0 && width_m > 0.0)) {
		streak_opacity_and_solar_gain = vec2(0.0, 1.0);
		POSITION = CULLED_STREAK_POSITION;
	} else {
		vec3 travel = mat3(VIEW_MATRIX) * rain_direction * INSTANCE_CUSTOM.w * EXPOSURE_SECONDS;
		float clip_w = PROJECTION_MATRIX[2][3] * point.z + PROJECTION_MATRIX[3][3];
		vec2 along = streak_screen_axis(point, travel, clip_w, PROJECTION_MATRIX[2][3]);
		vec2 across = vec2(along.y, -along.x);
		float drawn_width = broadened_streak_width(width_m, clip_w, distance_m, PROJECTION_MATRIX[1][1], VIEWPORT_SIZE.y);
		float solar_gain = rain_solar_lighting && solar_direction.y > 0.0
			? surface_directional_transmission(world, solar_direction) : 1.0;
		streak_opacity_and_solar_gain = vec2(alpha * width_m / max(drawn_width, MIN_DRAWN_WIDTH_M), solar_gain);
		point += travel * VERTEX.y;
		point.xy += (across * VERTEX.x + along * VERTEX.y) * drawn_width;
		VERTEX = point;
		POSITION = PROJECTION_MATRIX * vec4(point, 1.0);
	}
}

void fragment() {
	// UV.y starts at the leading end. The wider highlight dies away into a translucent tail.
	float head = 1.0 - smoothstep(TAIL_START_UV, 1.0, UV.y);
	float half_width = mix(TAIL_WIDTH_RATIO, 1.0, head);
	float across = abs(UV.x * 2.0 - 1.0) / half_width;
	float profile = (1.0 - smoothstep(0.0, 1.0, across)) * smoothstep(0.0, HEAD_SOFTNESS_UV, UV.y) * head;
	ALBEDO = vec3(0.59, 0.62, 0.64);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	EMISSION = beacon_radiance.rgb * streak_beacon_scatter;
	ALPHA = clamp(streak_opacity_and_solar_gain.x * profile, 0.0, 1.0);
}

void light() {
	float forward_scatter = pow(max(0.0, dot(LIGHT, -VIEW)), 4.0);
	vec2 scatter = LIGHT_IS_DIRECTIONAL ? DIRECTIONAL_SCATTER : LOCAL_LIGHT_SCATTER;
	float solar_gain = streak_opacity_and_solar_gain.y;
	bool local_sun = solar_gain != 1.0 && LIGHT_IS_DIRECTIONAL && surface_celestial_light(LIGHT, mat3(VIEW_MATRIX), solar_direction);
	vec3 incident = local_sun ? LIGHT_COLOR * solar_gain : LIGHT_COLOR;
	DIFFUSE_LIGHT += incident * ATTENUATION * (scatter.x + scatter.y * forward_scatter);
}
