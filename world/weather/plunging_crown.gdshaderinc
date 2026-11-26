uniform sampler2D crest_ligaments : repeat_enable, filter_linear_mipmap;
uniform sampler2D whitewater_density : repeat_enable, filter_linear_mipmap;

const float CROWN_LAYER = 2.0;
const float IMPACT_LAYER = 3.0;
const vec2 SHOAL_PEEL_DEPTH_M = vec2(0.40, 3.4);
const float PEEL_ENTRY_AGE = 0.19;
const float TONGUE_SCALE_M = 1.55;
const float PEEL_TRAVEL_M = 3.1;
const float FREE_END_TAPER_M = 0.68;
const vec2 IMPACT_CLEARANCE_M = vec2(0.09, 0.19);
const vec2 IMPACT_FOOTPRINT_M = vec2(-0.24, 0.94);
const float MAX_IMPACT_PLANE_RISE_M = 0.14;
const float IMPACT_JET_M = 0.27;
const vec2 TOUCHDOWN_FALL = vec2(0.16, 0.60);
const vec2 BORE_RUNOUT_AGE = vec2(0.65, 0.96);
const vec2 BORE_DRAIN_AGE = vec2(0.75, 1.0);
const vec2 PLUNGING_ENERGY = vec2(0.12, 0.78);
const vec2 CROWN_FORM = vec2(0.04, 0.48);
const vec2 CROWN_FLIGHT = vec2(0.26, 0.80);
const vec2 CROWN_DRAIN = vec2(0.65, 1.0);
const float RELEASE_DELAY = 0.24;
const float MAX_CURL_HEIGHT_M = 0.49;
const float MAX_CURL_REACH_M = 0.90;
const float LANDED_FILM_M = 0.075;
const vec2 FOLD_ANGLES = vec2(-1.30, 2.15);
const vec3 FOAM_POCKET_COLOR = vec3(0.15, 0.28, 0.30);
const float LIGAMENT_TILES_PER_M = 0.66;
const float UNDERROLL_TILES_PER_M = 0.41;
const vec2 FOAM_TEAR_STRETCH = vec2(1.20, 2.35);

bool crown_possible(vec4 ends) {
	return plunging_water_fraction() > 0.0 && max(ends.r, ends.g) > PLUNGING_ENERGY.x;
}

float crown_gain(float age, float energy) {
	float forcing = plunging_water_fraction() * smoothstep(PLUNGING_ENERGY.x, PLUNGING_ENERGY.y, energy);
	return forcing * smoothstep(CROWN_FORM.x, CROWN_FORM.y, age) * (1.0 - smoothstep(CROWN_DRAIN.x, CROWN_DRAIN.y, age));
}

struct CrownSection {
	float reach;
	float lift;
	float fall;
	vec2 normal;
	float cover;
};

struct PeelingSection {
	float age;
	float tongue;
	float end_cover;
};

float impact_profile(float across, float spent) {
	float centre = mix(0.24, 0.62, spent);
	float radius = mix(0.145, 0.255, spent);
	float distance_to_front = (across - centre) / radius;
	return exp(-1.6 * distance_to_front * distance_to_front);
}

PeelingSection peeling_section(vec2 ridge, vec2 dir, float age, float end_distance) {
	if (plunging_water_fraction() <= 0.0) return PeelingSection(age, 1.0, 1.0);
	// Backtrack the moving ridge so a tongue keeps its identity as it crosses a survey triangle.
	vec2 footprint = ridge - dir * (PEEL_TRAVEL_M * age);
	vec4 bed = coastal_bed_sample(ridge);
	float depth = u_TideLevel + offshore_rise_m * bed.b - bed.a;
	float shoal = 1.0 - smoothstep(SHOAL_PEEL_DEPTH_M.x, SHOAL_PEEL_DEPTH_M.y, depth);
	float width = textureLod(whitewater_density, footprint / (4.0 * TONGUE_SCALE_M), 4.5).r;
	float texture_phase = textureLod(whitewater_density, footprint / (2.2 * TONGUE_SCALE_M), 4.0).r;
	float tongue = smoothstep(0.32, 0.67, mix(width, texture_phase, 0.40));
	float offset = PEEL_ENTRY_AGE * (shoal * 2.0 - 1.0) + 0.12 * (tongue * 2.0 - 1.0);
	float end_cover = smoothstep(0.0, FREE_END_TAPER_M, end_distance);
	return PeelingSection(clamp(age + 4.0 * age * (1.0 - age) * offset, 0.0, 1.0), tongue * end_cover, end_cover);
}

CrownSection plunging_crown(PeelingSection peel, BreakerShape shape, float section) {
	float across = section * mix(0.46, 1.0, peel.tongue);
	shape.age = peel.age;
	float cover = crown_gain(shape.age, shape.energy) * peel.end_cover;
	float lead = smoothstep(0.0, 1.0, across);
	float radius = min(MAX_CURL_HEIGHT_M, 0.30 * shape.width) * sqrt(cover) * mix(0.52, 1.0, peel.tongue);
	float release = shape.age - RELEASE_DELAY * (1.0 - lead);
	float flight = clamp((release - CROWN_FLIGHT.x) / (CROWN_FLIGHT.y - CROWN_FLIGHT.x), 0.0, 1.0);
	float fall = flight * flight;
	float angle = mix(FOLD_ANGLES.x, FOLD_ANGLES.y + 0.55 * flight, across);
	float throw_m = min(MAX_CURL_REACH_M, 0.53 * shape.width);
	float reach = radius * sin(angle) + throw_m * (flight * mix(0.28, 0.93, lead) + (across - 0.5) * 0.22);
	float lift = radius * max(0.0, 0.16 + 0.84 * cos(angle) + 0.40 * lead * (1.0 - flight));
	vec2 normal = mix(vec2(sin(angle), cos(angle)), vec2(0.0, 1.0), fall);
	return CrownSection(reach, lift, fall, normal, cover * mix(0.32, 1.0, peel.tongue));
}

vec2 launch_parcel(vec2 ridge) {
	vec3 disp; vec2 gradient; mat2 jac;
	sample_swell_orbits_at(ridge, swell_grid_span_at(ridge), wave_clock, disp, gradient, jac);
	// The contour has already travelled in coast space. Undo its bulk drift once for the whole section.
	return ridge - disp.xz;
}

vec3 carried_water(vec2 parcel, vec2 tangent, out vec3 surface) {
	// Forward displacement stays on the ocean sheet even where the horizontal map folds back on itself.
	vec3 disp; vec2 gradient; mat2 jac;
	float span = swell_grid_span_at(parcel);
	float attenuation = sample_swell_surface(parcel, span, disp, gradient, jac);
	vec2 target = parcel + disp.xz;
	vec3 mean = tide_mean_surface(target, attenuation);
	vec2 projected = jac * tangent;
	float rise = dot(gradient, tangent) + dot(mean.yz, projected);
	surface = vec3(clamp(ocean_world_gradient(jac, gradient) + mean.yz, vec2(-1.0), vec2(1.0)), length(vec3(projected, rise)));
	return vec3(target.x, disp.y + mean.x, target.y);
}
