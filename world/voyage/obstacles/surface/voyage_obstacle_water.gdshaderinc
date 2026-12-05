#ifndef VOYAGE_OBSTACLE_WATER
#define VOYAGE_OBSTACLE_WATER

uniform sampler2D voyage_obstacle_atlas : hint_default_black, repeat_enable, filter_linear;
uniform vec4 voyage_obstacle_window = vec4(0.0);
uniform vec4 voyage_obstacle_coverage = vec4(0.0);
uniform bool voyage_obstacle_wave_active = false;
uniform vec4 voyage_obstacle_chart_axes = vec4(1.0, 0.0, 0.0, 1.0);
uniform vec3 voyage_obstacle_chart_offset = vec3(0.0);
uniform vec4 voyage_obstacle_return_primary = vec4(0.0);
uniform vec4 voyage_obstacle_return_secondary = vec4(0.0);

// These match VoyageObstacleWaterField and VoyageObstacleWaterGeometry.
const float OBSTACLE_ATLAS_WIDTH_M = 1024.0;
const float OBSTACLE_ATLAS_CELL_M = 2.0;
const float OBSTACLE_ATLAS_EDGE_M = 32.0;
const float OBSTACLE_REEF_EXPONENT_M = 4.0;

mat2 voyage_obstacle_axes() {
	return mat2(voyage_obstacle_chart_axes.xz, voyage_obstacle_chart_axes.yw);
}

vec2 voyage_obstacle_chart(vec2 coast) {
	return voyage_obstacle_chart_offset.xy + voyage_obstacle_axes() * coast;
}

vec4 voyage_obstacle_sample(vec2 chart) {
	if (any(lessThan(chart, voyage_obstacle_coverage.xy)) || any(greaterThanEqual(chart, voyage_obstacle_coverage.zw))) return vec4(0.0);
	vec2 edge = min(chart - voyage_obstacle_window.xy, voyage_obstacle_window.zw - chart);
	float weight = smoothstep(0.0, OBSTACLE_ATLAS_EDGE_M, min(edge.x, edge.y));
	if (weight <= 0.0) return vec4(0.0);
	return textureLod(voyage_obstacle_atlas, chart / OBSTACLE_ATLAS_WIDTH_M, 0.0) * weight;
}

bool voyage_obstacle_active() {
	return voyage_obstacle_coverage.z > voyage_obstacle_coverage.x;
}

vec4 voyage_obstacle_at(vec2 coast) {
	if (!voyage_obstacle_active()) return vec4(0.0);
	return voyage_obstacle_sample(voyage_obstacle_chart(coast));
}

float voyage_solid_cover(vec4 water) {
	return max(0.0, -water.b);
}

float voyage_offshore_foam_keep(vec4 water) {
	return (1.0 - voyage_solid_cover(water)) * (1.0 - water.r);
}

vec3 voyage_reflected_crest(vec4 carrier, vec2 chart, float span, float clock) {
	float amplitude = carrier.w * (1.0 - smoothstep(1.2, 2.8, span * length(carrier.xy)));
	float phase = dot(carrier.xy, chart) + carrier.z * clock;
	return amplitude * vec3(sin(phase), carrier.xy * cos(phase));
}

struct VoyageObstacleMotion {
	float transmission;
	vec2 transmission_slope;
	vec3 lift;
};

VoyageObstacleMotion voyage_obstacle_motion(vec2 coast, float span, float clock) {
	if (!voyage_obstacle_wave_active) return VoyageObstacleMotion(1.0, vec2(0.0), vec3(0.0));
	vec2 chart = voyage_obstacle_chart(coast);
	vec2 field = voyage_obstacle_sample(chart).ra;
	if (field == vec2(0.0)) return VoyageObstacleMotion(1.0, vec2(0.0), vec3(0.0));
	vec2 step_m = vec2(OBSTACLE_ATLAS_CELL_M, 0.0);
	vec2 east = (voyage_obstacle_sample(chart + step_m).ra - field) / step_m.x;
	vec2 south = (voyage_obstacle_sample(chart + step_m.yx).ra - field) / step_m.x;
	mat2 to_coast = transpose(voyage_obstacle_axes());
	vec3 lift = vec3(0.0);
	if (field.y > 0.0) {
		vec3 reflected = voyage_reflected_crest(voyage_obstacle_return_primary, chart, span, clock)
				+ voyage_reflected_crest(voyage_obstacle_return_secondary, chart, span, clock);
		lift = vec3(field.y * reflected.x, to_coast * (field.y * reflected.yz + reflected.x * vec2(east.y, south.y)));
	}
	return VoyageObstacleMotion(1.0 - field.x, to_coast * -vec2(east.x, south.x), lift);
}

float voyage_reef_elevation(float encoded) {
	return OBSTACLE_REEF_EXPONENT_M * log2(encoded) - voyage_obstacle_chart_offset.z;
}

#endif
