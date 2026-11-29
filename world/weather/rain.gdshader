shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never;

#include "rain_shelter.gdshaderinc"
#include "precipitation_cover.gdshaderinc"
#include "launch_rain_cover.gdshaderinc"
#include "squall_sheets.gdshaderinc"

uniform vec4 fade_range = vec4(3.2, 7.0, 29.0, 47.0);
uniform float streak_width_m = 0.018;
uniform float opacity : hint_range(0.0, 1.0) = 0.60;
uniform float rain_contrast = 1.0;
uniform bool grouped = true;
uniform bool sheltered = false;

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
varying flat float streak_alpha;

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
	if (grouped) visibility *= mix(BAND_OPACITY_RANGE.x, BAND_OPACITY_RANGE.y, rain_band_density(world));
	return visibility * (1.0 + SQUALL_OPACITY_GAIN * squall_sheet(world, local_rain(world)));
}

void vertex() {
	vec3 point = MODELVIEW_MATRIX[3].xyz;
	float distance_m = length(point);
	vec3 rain_direction = normalize(MODEL_MATRIX[1].xyz);
	vec3 travel = mat3(VIEW_MATRIX) * rain_direction * INSTANCE_CUSTOM.w * EXPOSURE_SECONDS;
	float clip_w = PROJECTION_MATRIX[2][3] * point.z + PROJECTION_MATRIX[3][3];
	vec2 projected = travel.xy * clip_w - point.xy * (PROJECTION_MATRIX[2][3] * travel.z);
	float projected_length = length(projected);
	vec2 along = projected_length > 0.0001 ? projected / projected_length : vec2(0.0, 1.0);
	vec2 across = vec2(along.y, -along.x);
	float width_m = streak_width_m * INSTANCE_CUSTOM.x;
	float pixel_m = 2.0 * abs(clip_w) / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
	float defocus_m = NEAR_DEFOCUS_M * (1.0 - smoothstep(FOCUS_RANGE_M.x, FOCUS_RANGE_M.y, distance_m));
	// Broadening a glint distributes its light across pixels, especially close to the lens.
	float filter_m = FILTER_WIDTH_PX * pixel_m;
	float drawn_width = length(vec3(width_m, filter_m, defocus_m));
	streak_alpha = rain_visibility(MODEL_MATRIX[3].xyz, -rain_direction, distance_m) * rain_contrast * opacity
		* width_m / max(drawn_width, 0.0001);
	point += travel * VERTEX.y;
	point.xy += (across * VERTEX.x + along * VERTEX.y) * drawn_width;
	VERTEX = point;
	POSITION = PROJECTION_MATRIX * vec4(point, 1.0);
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
	ALPHA = clamp(streak_alpha * profile, 0.0, 1.0);
}

void light() {
	float forward_scatter = pow(max(0.0, dot(LIGHT, -VIEW)), 4.0);
	vec2 scatter = LIGHT_IS_DIRECTIONAL ? DIRECTIONAL_SCATTER : LOCAL_LIGHT_SCATTER;
	DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * (scatter.x + scatter.y * forward_scatter);
}
