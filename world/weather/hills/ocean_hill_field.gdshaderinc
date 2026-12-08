#ifndef WATCHER_OCEAN_HILL_FIELD
#define WATCHER_OCEAN_HILL_FIELD
#include "res://world/weather/hills/ocean_hill_texture.gdshaderinc"
#include "res://world/weather/hills/ocean_hill_coast.gdshaderinc"

uniform bool hill_surface_active = false;
uniform vec4 hill_chart_axes = vec4(1.0, 0.0, 0.0, 1.0);
uniform vec2 hill_chart_offset = vec2(0.0);
uniform float hill_strength = 0.0;
uniform float hill_strength_rate = 0.0;
uniform float hill_coastal_fade = 160.0;
uniform vec3 hill_shore_budget = vec3(0.0, 1.0, 160.0);
uniform vec4 hill_wave_controls = vec4(1.0, 1.0, 1.0, 0.35);
uniform vec4 hill_optical_controls = vec4(0.28, 0.45, 1.0, 0.25);
uniform int hill_view_mode = 0;
uniform float hill_contour_interval = 2.0;

vec2 ocean_hill_chart_position(vec2 coast_xz) {
	return vec2(dot(hill_chart_axes.xy, coast_xz), dot(hill_chart_axes.zw, coast_xz)) + hill_chart_offset;
}

vec4 ocean_hill_sample(vec2 coast_xz, out vec3 open_water) {
	open_water = vec3(0.0);
	if (!hill_surface_active) return vec4(0.0);
	vec2 chart = ocean_hill_chart_position(coast_xz);
	vec3 edge = ocean_hill_coast_boundary(chart, hill_shore_budget.z);
	if (edge.x <= 0.0) return vec4(0.0);
	float t = clamp(edge.x / hill_coastal_fade, 0.0, 1.0);
	float parabola = t * (1.0 - t);
	vec2 coast_gradient = vec2(dot(hill_chart_axes.xz, edge.yz), dot(hill_chart_axes.yw, edge.yz));
	open_water = vec3(ocean_hill_shore_weight(t), coast_gradient * (30.0 * parabola * parabola / hill_coastal_fade));
	vec4 field = ocean_hill_raw(chart) * hill_strength;
	if (edge.x < hill_shore_budget.z)
		field = ocean_hill_compose(field, edge, hill_coastal_fade, hill_shore_budget.xy);
	return vec4(field.x, dot(hill_chart_axes.xz, field.yz), dot(hill_chart_axes.yw, field.yz), field.w);
}

vec4 ocean_hill_sample(vec2 coast_xz) {
	vec3 open_water;
	return ocean_hill_sample(coast_xz, open_water);
}

float ocean_hill_vertical_speed(vec2 coast_xz) {
	if (!hill_surface_active) return 0.0;
	vec2 chart = ocean_hill_chart_position(coast_xz);
	float distance_m = ocean_hill_coast_boundary(chart, hill_shore_budget.z).x;
	if (distance_m <= 0.0) return 0.0;
	float velocity = ocean_hill_raw_vertical_speed(chart) * hill_strength;
	bool offshore = distance_m >= hill_shore_budget.z;
	if (offshore && hill_strength_rate == 0.0) return velocity;
	float height = ocean_hill_raw(chart).x;
	if (offshore) return velocity + height * hill_strength_rate;
	vec4 response = ocean_hill_shore_response(distance_m, height * hill_strength, hill_coastal_fade, hill_shore_budget.xy);
	if (hill_strength_rate == 0.0) return velocity * response.y;
	const float strength_step = 0.001;
	float next = hill_strength < 1.0 - strength_step ? hill_strength + strength_step : hill_strength - strength_step;
	vec2 slopes = vec2(next * hill_shore_budget.y, hill_shore_budget.y);
	float height_next = ocean_hill_shore_response(distance_m, height * next, hill_coastal_fade, slopes).x;
	return velocity * response.y + hill_strength_rate * (height_next - response.x) / (next - hill_strength);
}
#endif
