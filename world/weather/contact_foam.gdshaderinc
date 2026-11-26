uniform sampler2D terrain_depth : hint_depth_texture, repeat_disable, filter_nearest;

const vec2 CONTACT_RANGE_M = vec2(76.0, 138.0);
const vec2 FAIR_STORM_CONTACT_WIDTH_M = vec2(0.24, 0.52);
const vec2 CONTACT_PIXEL_FILTER_M = vec2(0.012, 0.08);
const vec2 CONTACT_MIN_BANK_TILT = vec2(0.04, 0.20);
const float CONTACT_HIT_DISTANCE_WEIGHT = 0.82;
const float CONTACT_DEPTH_STEP_M = 0.08;
const float MAX_AERATED_WIDTH_RATIO = 1.86;

struct WaterContact {
	float water_path_m;
	float wet_depth_m;
	float local_hit_weight;
	float edge_m;
	float filter_m;
	float visibility;
	vec2 outward_xz;
};

vec3 contact_view_from_depth(vec2 uv, float depth, mat4 inverse_projection) {
	#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
		vec3 ndc = vec3(uv, depth) * 2.0 - 1.0;
	#else
		vec3 ndc = vec3(uv * 2.0 - 1.0, depth);
	#endif
	vec4 point = inverse_projection * vec4(ndc, 1.0);
	return point.xyz / max(point.w, 0.000001);
}

vec3 contact_scene_view(vec2 uv, mat4 inverse_projection) {
	return contact_view_from_depth(uv, textureLod(terrain_depth, uv, 0.0).r, inverse_projection);
}

vec3 contact_plane(vec3 hit, float footprint, out float continuous) {
	vec3 hit_dx = dFdx(hit);
	vec3 hit_dy = dFdy(hit);
	float hit_footprint = max(length(hit_dx), length(hit_dy));
	float depth_step = CONTACT_DEPTH_STEP_M + footprint * 4.0;
	continuous = 1.0 - smoothstep(depth_step, depth_step * 2.0, hit_footprint);
	vec3 area = cross(hit_dx, hit_dy);
	return area * inversesqrt(max(dot(area, area), 1e-16));
}

WaterContact sample_water_contact(vec2 uv, vec3 water_view, vec3 water_world, vec3 normal_world,
		mat4 inverse_projection, mat4 view) {
	vec3 hit = contact_scene_view(uv, inverse_projection);
	vec3 gap = hit - water_view;
	vec3 normal = normalize(mat3(view) * normal_world);
	float footprint = max(length(dFdx(water_world)), length(dFdy(water_world)));
	float continuous;
	vec3 solid = contact_plane(hit, footprint, continuous);
	vec3 across = solid - normal * dot(solid, normal);
	float tilt = length(across);
	float measured = length(gap);
	float plane_gap = abs(dot(gap, solid));
	float projected = plane_gap / max(tilt, CONTACT_MIN_BANK_TILT.x);
	WaterContact contact;
	contact.water_path_m = gap.z <= 0.0 ? measured : 0.0;
	// A tangent plane on the silhouette of a thin pile can intersect water metres away from the sampled wood.
	contact.edge_m = mix(measured, max(measured * CONTACT_HIT_DISTANCE_WEIGHT, projected), continuous);
	// A sloping beach needs the water column directly beneath the fragment, especially in a grazing view.
	float bed_up = abs(dot(solid, view[1].xyz));
	const vec2 LOCAL_BED_HIT_RANGE_M = vec2(1.0, 3.5);
	contact.local_hit_weight = continuous * (1.0 - smoothstep(LOCAL_BED_HIT_RANGE_M.x, LOCAL_BED_HIT_RANGE_M.y, measured));
	float beach = contact.local_hit_weight * smoothstep(0.38, 0.70, bed_up);
	contact.wet_depth_m = mix(contact.edge_m, plane_gap / max(bed_up, 0.38), beach);
	contact.filter_m = clamp(footprint, CONTACT_PIXEL_FILTER_M.x, CONTACT_PIXEL_FILTER_M.y);
	float range_fade = 1.0 - smoothstep(CONTACT_RANGE_M.x, CONTACT_RANGE_M.y, length(water_view));
	contact.visibility = range_fade * mix(1.0, smoothstep(CONTACT_MIN_BANK_TILT.x, CONTACT_MIN_BANK_TILT.y, tilt), continuous);
	vec3 outward = transpose(mat3(view)) * (across * sign(-dot(gap, solid)));
	contact.outward_xz = outward.xz / max(length(outward.xz), 0.001);
	return contact;
}

vec2 contact_foam_weights(WaterContact contact, vec2 world_xz, vec2 orbit, float clock, float storm,
		float eddy, float froth, float pores) {
	float nominal_width = mix(FAIR_STORM_CONTACT_WIDTH_M.x, FAIR_STORM_CONTACT_WIDTH_M.y, storm);
	if (contact.edge_m >= MAX_AERATED_WIDTH_RATIO * nominal_width + contact.filter_m || contact.visibility <= 0.0) {
		return vec2(0.0);
	}
	vec2 along = orbit - contact.outward_xz * dot(orbit, contact.outward_xz);
	vec2 grains = world_xz - along;
	float shear = sin(dot(grains, vec2(1.18, -0.74)) - clock * 0.81 + 4.4 * eddy);
	float width = nominal_width * (0.83 + 0.30 * eddy + 0.11 * shear);
	float aa = contact.filter_m;
	float fringe = 1.0 - smoothstep(0.0, width + aa, contact.edge_m);
	float flecks = smoothstep(0.20, 0.71, froth + 0.32 * (pores - 0.5) + 0.10 * shear);
	float surface = fringe * mix(0.25, 0.86, flecks);
	float air = (1.0 - smoothstep(0.0, 1.50 * width + aa, contact.edge_m)) * (0.30 + 0.35 * eddy);
	return vec2(surface, air) * contact.visibility;
}
