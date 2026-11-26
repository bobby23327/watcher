shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never;

#include "rain_shelter.gdshaderinc"
#include "precipitation_cover.gdshaderinc"
#include "squall_sheets.gdshaderinc"
uniform vec4 fade_range = vec4(3.2, 7.0, 29.0, 47.0);
uniform vec2 streak_metres = vec2(0.019, 0.43);
uniform float opacity = 0.72;
uniform float rain_contrast = 1.0;
uniform bool grouped = true;
uniform bool sheltered = false;
varying float softness;

void vertex() {
	vec4 point = MODELVIEW_MATRIX[3];
	vec3 rain_world = MODEL_MATRIX[3].xyz;
	vec3 angled_rain = mat3(VIEW_MATRIX)*normalize(MODEL_MATRIX[1].xyz);
	vec2 projected = angled_rain.xy - point.xy * (angled_rain.z / min(point.z, -0.1));
	float projected_length = length(projected);
	vec2 along = projected_length > 0.001 ? projected / projected_length : vec2(0.0, 1.0);
	vec2 across = vec2(along.y,-along.x);
	float distance_m = length(point.xyz);
	float scale_m = length(MODEL_MATRIX[1].xyz);
	float width = streak_metres.x * scale_m;
	// Spread a subpixel glint across adjacent pixels so fine slanted streaks survive sampling.
	float pixel = 2.0 * abs(point.z) / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
	float drawn_width = max(width, 1.75 * pixel);
	softness = smoothstep(fade_range.x, fade_range.y, distance_m) * (1.0 - smoothstep(fade_range.z, fade_range.w, distance_m));
	softness *= exposed_rain(rain_world) * precipitation_exposure(rain_world) * sqrt(width / drawn_width) * rain_contrast;
	// Standalone weather scenes can report an indoor observer without supplying a building envelope.
	if (sheltered && shelter_count == 0) softness *= smoothstep(6.0, 7.5, distance_m);
	if (softness > 0.0) {
        if (grouped) softness *= mix(0.42, 1.45, rain_band_density(rain_world));
        softness *= 1.0 + 0.72 * squall_sheet(rain_world, local_rain(rain_world));
    }
	point.xy += across * VERTEX.x * drawn_width + along * VERTEX.y * max(width, streak_metres.y * scale_m * min(projected_length, 1.8));
	// Lighting must evaluate at the raindrop, including the billboard offset.
	VERTEX = point.xyz;
	POSITION = PROJECTION_MATRIX*point;
}

void fragment() {
	float core = 1.0 - smoothstep(0.12, 1.0, abs(UV.x * 2.0 - 1.0));
	float ends = smoothstep(0.0, 0.23, min(UV.y, 1.0 - UV.y));
	ALBEDO = vec3(0.66, 0.73, 0.80);
	ALPHA = clamp(softness * core * ends * opacity, 0.0, 0.90);
}

void light() {
	float forward_scatter = pow(max(0.0, dot(LIGHT, -VIEW)), 4.0);
	float scattered = LIGHT_IS_DIRECTIONAL ? 0.62 + 1.45 * forward_scatter : 1.85 + 2.2 * forward_scatter;
	DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * scattered;
}
