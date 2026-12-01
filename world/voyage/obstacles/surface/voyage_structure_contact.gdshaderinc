#ifndef VOYAGE_STRUCTURE_CONTACT
#define VOYAGE_STRUCTURE_CONTACT

uniform sampler2D voyage_structure_sections : hint_default_white, repeat_disable, filter_linear;
uniform vec4 voyage_structure_section_domain = vec4(0.0);
uniform vec4 voyage_structure_section_pose = vec4(0.0);

// Match the offline sections so the same waterline falls on the model at every LOD.
const float STRUCTURE_SECTION_BELOW_M = 6.0;
const float STRUCTURE_SECTION_STEP_M = 1.0;
const float STRUCTURE_SECTION_LAYERS = 13.0;
const float STRUCTURE_SECTION_DISTANCE_M = 8.0;
const vec2 STRUCTURE_FOAM_RANGE_M = vec2(65.0, 155.0);
const vec2 STRUCTURE_FOAM_WIDTH_M = vec2(0.95, 2.4);

float structure_section_texel(vec2 uv, float layer, float slice_inset) {
	vec2 tiled = vec2(uv.x, (clamp(uv.y, slice_inset, 1.0 - slice_inset) + layer)
		/ STRUCTURE_SECTION_LAYERS);
	return textureLod(voyage_structure_sections, tiled, 0.0).r;
}

float voyage_structure_distance(vec2 chart, float elevation) {
	vec2 offset = chart - voyage_structure_section_pose.xy;
	vec2 east = voyage_structure_section_pose.zw;
	vec2 local = vec2(dot(offset, vec2(east.x, -east.y)), dot(offset, east.yx));
	vec2 uv = (local - voyage_structure_section_domain.xy) * voyage_structure_section_domain.zw;
	if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) return STRUCTURE_SECTION_DISTANCE_M;
	// Keep bilinear filtering inside the selected slice before interpolating along elevation.
	float inset = 0.5 * STRUCTURE_SECTION_LAYERS / float(textureSize(voyage_structure_sections, 0).y);
	float slice = clamp((elevation + STRUCTURE_SECTION_BELOW_M) / STRUCTURE_SECTION_STEP_M, 0.0, STRUCTURE_SECTION_LAYERS - 1.0);
	float lower = floor(slice);
	float a = structure_section_texel(uv, lower, inset);
	float b = structure_section_texel(uv, min(STRUCTURE_SECTION_LAYERS - 1.0, lower + 1.0), inset);
	return (2.0 * mix(a, b, fract(slice)) - 1.0) * STRUCTURE_SECTION_DISTANCE_M;
}

float voyage_structure_foam(vec3 coast, float view_range, float footprint_m, vec2 orbit) {
	if (voyage_structure_section_domain.z <= 0.0 || view_range >= STRUCTURE_FOAM_RANGE_M.y || anomaly >= 1.0) return 0.0;
	vec2 chart = voyage_obstacle_chart(coast.xz);
	float distance_m = voyage_structure_distance(chart, coast.y + voyage_obstacle_chart_offset.z);
	float width = mix(STRUCTURE_FOAM_WIDTH_M.x, STRUCTURE_FOAM_WIDTH_M.y, squall);
	float feather = clamp(footprint_m, 0.035, 0.6);
	if (distance_m >= width + feather || distance_m < -0.6) return 0.0;
	vec2 drift = voyage_obstacle_axes() * orbit;
	vec2 p = chart - voyage_structure_section_pose.xy - drift * 0.6;
	float weave = textureLod(breakup, p * vec2(0.38, 0.22) - wave_clock * vec2(0.052, -0.037), 0.0).g;
	float rip = 0.70 + 0.30 * sin(dot(p, vec2(0.97, -0.59)) - wave_clock * 1.7 + 5.0 * weave);
	float attached = smoothstep(-0.6, -0.05, distance_m) *
		(1.0 - smoothstep(0.04, width * mix(0.55, 1.0, rip) + feather, distance_m));
	float visibility = 1.0 - smoothstep(STRUCTURE_FOAM_RANGE_M.x, STRUCTURE_FOAM_RANGE_M.y, view_range);
	return attached * visibility * (1.0 - anomaly) * mix(0.44, 0.91, smoothstep(0.19, 0.67, weave));
}

#endif
