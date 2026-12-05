shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never, diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#include "res://world/weather/horizon_light.gdshaderinc"
#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/launch_waterline.gdshaderinc"
#include "res://world/weather/sea_scattering.gdshaderinc"
#define AERATED_FOAM_LIGHT
#include "res://world/weather/sea_cloud_light.gdshaderinc"

uniform sampler2D breaker_section : repeat_disable, filter_linear;
uniform sampler2D breaker_optics : repeat_disable, filter_linear;
uniform sampler2D breakup : repeat_enable, filter_linear_mipmap;
uniform sampler2D wind_sea_detail : repeat_enable, filter_linear_mipmap;
uniform sampler2D receiving_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec3 sea_sky_fill = vec3(0.31, 0.39, 0.43);
const float SECTION_SPAN = 1.10;
const float CONTACT_BLEND_M = 0.23;
const float SPILL_SPUME_RISE_M = 0.14;
const float SPILL_SPUME_JOIN_M = 0.042;
const float MAX_PARCEL_ERROR_M = 0.045;
const float PEEL_UV_PER_M = 0.032;
const float TOE_UV_PER_M = 0.084;
const float SECTION_WIDTH_M = 2.60;
const float RIDGE_TO_ROOT = 0.68;
const float SPRAY_REACH_PER_WIDTH = 0.34;
const float SPRAY_RISE_PER_WIDTH = 0.48;
const float MAX_SPRAY_SPAN_M = 1.65;
const vec2 EYE_CROSSING_M = vec2(0.30, 1.50);
const vec2 SPRAY_STRENGTH_RANGE = vec2(0.20, 0.94);
const vec2 SPRAY_ONSET = vec2(0.33, 0.54);
const vec2 SPRAY_SETTLE = vec2(0.66, 0.87);
const vec3 FOAM_SHADE_TINT = vec3(0.57, 0.67, 0.68);
varying vec2 forward;
varying vec3 coast_position;
varying vec3 lit_position;
varying float exposure;
varying float strength;
varying float spray_height;
varying float burst;
varying float crown_across;
varying vec3 foam_normal;
varying float crest_age;
varying float unbroken_foam;
varying float tongue_cover;
varying flat float roller_layer;

vec2 crest_heading(vec4 ends, float along) {
	vec2 heading = mix(ends.rg, ends.ba, along) * 2.0 - 1.0;
	return heading / max(0.01, length(heading));
}

vec3 receiving_water(vec2 target, out vec2 slope) {
	vec3 disp; vec2 gradient; mat2 jac;
	float span = swell_grid_span_at(target);
	sample_swell_orbits_at(target, span, wave_clock, disp, gradient, jac);
	vec2 parcel = target - ocean_parcel_step(jac, disp.xz);
	float attenuation = sample_swell_surface(parcel, span, disp, gradient, jac);
	vec2 residual = target - parcel - disp.xz;
	if (dot(residual, residual) > MAX_PARCEL_ERROR_M * MAX_PARCEL_ERROR_M) {
		parcel += ocean_parcel_step(jac, residual);
		attenuation = sample_swell_surface(parcel, span, disp, gradient, jac);
	}
	slope = ocean_world_gradient(jac, gradient);
	vec3 mean = tide_mean_surface(target, attenuation);
	float height = disp.y + dot(slope, target - parcel - disp.xz) + mean.x;
	slope += mean.yz;
	return vec3(target.x, height, target.y);
}

vec2 face_offsets(vec2 ridge, vec2 direction, float age) {
	// Sample in coast space. Two strips sharing an endpoint always see exactly the same advancing lip.
	vec2 p = ridge - direction * (1.4 + 1.8 * age);
	float shoulder = textureLod(breakup, p * PEEL_UV_PER_M + vec2(0.19, 0.41), 1.5).r;
	float toe = textureLod(breakup, p * TOE_UV_PER_M + vec2(0.53, 0.16), 2.0).r;
	return 2.0 * vec2(shoulder, toe) - 1.0;
}

vec2 lookup_uv(float section, float age) {
	vec2 size = vec2(textureSize(breaker_section, 0));
	return (vec2(section, age) * (size - 1.0) + 0.5) / size;
}

struct BreakerShape {
	float age;
	float energy;
	float width;
	float lateral_gain;
	float lean;
	float spray;
};

float spume_lateral_gain(vec2 ridge, vec2 dir, float eddy) {
	if (plunging_water_fraction() >= 1.0) return 0.0;
	float grade = abs(coastal_bed_sample(ridge + dir).a - coastal_bed_sample(ridge - dir).a) * 0.5;
	return mix(0.66, 1.38, smoothstep(0.055, 0.28, grade)) * (1.0 + 0.20 * eddy);
}

BreakerShape breaker_shape(vec2 ridge, vec2 dir, vec4 ends, float along) {
	float age = mix(ends.b, ends.a, along);
	vec2 offsets = face_offsets(ridge, dir, age);
	float peel = mix(1.0, 0.56, plunging_water_fraction());
	age = clamp(age + (4.0 * age * (1.0 - age)) * dot(offsets, vec2(0.16, 0.055)) * peel, 0.0, 1.0);
	float tongue = mix(0.38, 1.0, smoothstep(-0.62, 0.02, offsets.x + 0.40 * offsets.y));
	float energy = mix(ends.r, ends.g, along) * tongue;
	float pitch = smoothstep(SPRAY_STRENGTH_RANGE.x, SPRAY_STRENGTH_RANGE.y, energy);
	float spray = pitch * smoothstep(SPRAY_ONSET.x, SPRAY_ONSET.y, age) * (1.0 - smoothstep(SPRAY_SETTLE.x, SPRAY_SETTLE.y, age));
	return BreakerShape(age, energy, SECTION_WIDTH_M * pow(clamp(energy, 0.0, 1.7), 0.76),
			spume_lateral_gain(ridge, dir, offsets.y), dot(offsets, vec2(0.30, 0.14)), spray);
}

float spray_launch_section(float age) {
	return mix(0.50, 0.68, smoothstep(SPRAY_ONSET.y, SPRAY_SETTLE.y, age));
}

vec2 spray_travel(vec2 direction, float height) {
	return SPRAY_REACH_PER_WIDTH * direction + 0.16 * ocean_wind * height;
}

#include "res://world/weather/plunging_crown.gdshaderinc"

struct BreakerVertex {
	vec3 water;
	vec3 normal;
	float lift;
	float cover;
	float intact;
};

BreakerVertex small_spume(vec2 ridge, vec2 dir, BreakerShape shape, float rim) {
	float u = spray_launch_section(shape.age);
	vec2 section = textureLod(breaker_section, lookup_uv(u, shape.age), 0.0).rg;
	vec2 parcel = ridge + shape.width * dir * (u * SECTION_SPAN - RIDGE_TO_ROOT);
	vec2 target = parcel + dir * shape.width * (shape.lateral_gain * section.x + shape.lean * section.y);
	float flight = rim * min(shape.width, MAX_SPRAY_SPAN_M) * shape.spray;
	target += flight * spray_travel(dir, rim);
	vec2 slope;
	vec3 water = receiving_water(target, slope);
	return BreakerVertex(water, vec3(0.0, 1.0, 0.0), min(SPILL_SPUME_RISE_M, SPRAY_RISE_PER_WIDTH * flight), shape.spray, 1.0);
}

struct CrestLaunch {
	vec2 parcel;
	vec2 tangent;
	vec3 shoulder;
};

float crest_clearance(CrownSection fold, float water_drop) {
	float arc = clamp(water_drop + fold.lift, 0.30 * fold.lift, MAX_CURL_HEIGHT_M);
	return mix(arc, LANDED_FILM_M, fold.fall);
}

BreakerVertex rolling_vertex(CrestLaunch launch, vec2 dir, BreakerShape shape, PeelingSection peel, float across) {
	CrownSection fold = plunging_crown(peel, shape, across);
	vec3 surface;
	vec3 receiving = carried_water(launch.parcel + dir * fold.reach, launch.tangent, surface);
	float stretch = max(surface.z, length(receiving - launch.shoulder) / max(0.08, abs(fold.reach)));
	float intact = 1.0 - smoothstep(FOAM_TEAR_STRETCH.x, FOAM_TEAR_STRETCH.y, stretch);
	float lift = crest_clearance(fold, launch.shoulder.y - receiving.y);
	vec3 normal = vec3(dir.x * fold.normal.x - surface.x, fold.normal.y, dir.y * fold.normal.x - surface.y);
	float foam = textureLod(breaker_optics, lookup_uv(0.69 + 0.20 * across, peel.age), 0.0).b;
	return BreakerVertex(receiving, normal, lift, fold.cover * mix(0.82, 1.0, foam), intact);
}

BreakerVertex contact_vertex(CrestLaunch launch, vec2 dir, BreakerShape shape, PeelingSection peel, vec2 layer) {
	CrownSection tip = plunging_crown(peel, shape, 1.0);
	vec3 surface;
	vec2 toe = launch.parcel + dir * tip.reach;
	vec3 contact = carried_water(toe, launch.tangent, surface);
	float gap = crest_clearance(tip, launch.shoulder.y - contact.y);
	float arrival = smoothstep(TOUCHDOWN_FALL.x, TOUCHDOWN_FALL.y, tip.fall) * (1.0 - smoothstep(IMPACT_CLEARANCE_M.x, IMPACT_CLEARANCE_M.y, gap));
	float spent = smoothstep(BORE_RUNOUT_AGE.x, BORE_RUNOUT_AGE.y, peel.age);
	float energy = plunging_water_fraction() * smoothstep(PLUNGING_ENERGY.x, PLUNGING_ENERGY.y, shape.energy);
	float impulse = arrival * sqrt(peel.tongue * energy) * (1.0 - smoothstep(BORE_DRAIN_AGE.x, BORE_DRAIN_AGE.y, peel.age));
	float stretch = max(surface.z, length(contact - launch.shoulder) / max(0.10, abs(tip.reach)));
	impulse *= 1.0 - smoothstep(FOAM_TEAR_STRETCH.x, FOAM_TEAR_STRETCH.y, stretch);
	float across = layer.y;
	bool spray = layer.x < CROWN_LAYER;
	// A folded orbit can map a small second parcel offset to an entirely different face of the same wave.
	// The short splash footprint follows the tangent at the actual lip contact in displaced metres.
	vec2 offset = dir * mix(IMPACT_FOOTPRINT_M.x, IMPACT_FOOTPRINT_M.y, across);
	if (spray) offset = across * IMPACT_JET_M * sqrt(impulse) * (0.54 * dir + 0.46 * ocean_wind);
	vec3 water = contact + vec3(offset.x, clamp(dot(surface.xy, offset), -MAX_IMPACT_PLANE_RISE_M, MAX_IMPACT_PLANE_RISE_M), offset.y);
	float roll = impact_profile(across, spent);
	float lift = LANDED_FILM_M + IMPACT_JET_M * impulse * (spray ? 1.8 * across : roll * (1.0 - 0.70 * spent));
	vec3 normal = normalize(vec3(-surface.x, 1.0, -surface.y) + vec3(dir.x, 0.0, dir.y) * (2.0 * across - 1.0));
	return BreakerVertex(water, normal, lift, impulse, 1.0);
}

BreakerVertex plunging_vertex(vec2 ridge, vec2 dir, BreakerShape shape, vec2 layer, PeelingSection peel) {
	vec2 parcel = launch_parcel(ridge);
	vec2 tangent = vec2(-dir.y, dir.x);
	vec3 surface;
	vec3 shoulder = carried_water(parcel, tangent, surface);
	CrestLaunch launch = CrestLaunch(parcel, tangent, shoulder);
	if (layer.x == CROWN_LAYER) return rolling_vertex(launch, dir, shape, peel, layer.y);
	return contact_vertex(launch, dir, shape, peel, layer);
}

BreakerVertex beach_vertex(vec2 ridge, vec2 dir, BreakerShape shape, vec2 layer, PeelingSection peel) {
	float plunge = plunging_water_fraction();
	bool storm_only = layer.x >= CROWN_LAYER || plunge >= 1.0;
	if (!storm_only && plunge <= 0.0) return small_spume(ridge, dir, shape, layer.y);
	BreakerVertex storm = plunging_vertex(ridge, dir, shape, layer, peel);
	if (storm_only) return storm;
	BreakerVertex spray = small_spume(ridge, dir, shape, layer.y);
	return BreakerVertex(mix(spray.water, storm.water, plunge), mix(spray.normal, storm.normal, plunge),
			mix(spray.lift, storm.lift, plunge), mix(spray.cover, storm.cover, plunge), mix(spray.intact, storm.intact, plunge));
}

void vertex() {
	bool crown = VERTEX.y >= CROWN_LAYER;
	if (crown && !crown_possible(INSTANCE_CUSTOM)) {
		POSITION = vec4(0.0, 0.0, 2.0, 1.0);
	} else {
		mat4 frame = coast_from_world * MODEL_MATRIX;
		vec2 ridge = frame[3].xz + frame[0].xz * VERTEX.x;
		float along = VERTEX.x * 0.5 + 0.5;
		forward = crest_heading(COLOR, along);
		BreakerShape shape = breaker_shape(ridge, forward, INSTANCE_CUSTOM, along);
		vec2 layer = vec2(VERTEX.y, VERTEX.z + 0.5);
		vec2 ends = frame[1].xz + vec2(along, 1.0 - along) * (2.0 * length(frame[0].xz));
		PeelingSection peel = peeling_section(ridge, forward, shape.age, min(ends.x, ends.y));
		BreakerVertex v = beach_vertex(ridge, forward, shape, layer, peel);
		burst = v.cover; exposure = v.lift; crest_age = peel.age;
		roller_layer = layer.x; tongue_cover = peel.tongue;
		crown_across = layer.y; spray_height = crown ? -1.0 : layer.y;
		unbroken_foam = v.intact;
		foam_normal = v.normal;
		float column = v.water.y - coastal_bed_sample(v.water.xz).a;
		strength = shape.energy * length(forward) * (crown ? 1.0 : smoothstep(0.0, 0.22, column));
		coast_position = v.water + vec3(0.0, exposure, 0.0);
		lit_position = (inverse(coast_from_world) * vec4(coast_position, 1.0)).xyz;
		VERTEX = (VIEW_MATRIX * vec4(lit_position, 1.0)).xyz;
		POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
	}
}

struct Froth {
	float clump;
	float eddy;
	vec3 grain;
};

Froth rolling_froth() {
	vec2 p = coast_position.xz + vec2(0.48, -0.93) * exposure;
	float clump = texture(breakup, p * 0.29).r;
	vec2 churn = p + (clump - 0.5) * 0.48 - ocean_wind * (0.043 * wave_clock);
	float eddy = texture(breakup, churn * 0.89).r;
	vec3 grain = texture(wind_sea_detail, churn * 0.48 + vec2(eddy, clump) * 0.19).rgb;
	return Froth(clump, eddy, grain);
}

vec3 froth_normal(vec3 normal, float relief_m) {
	vec3 dx = dFdx(lit_position), dy = dFdy(lit_position);
	vec3 across = cross(dy, normal), along = cross(normal, dx);
	float area = dot(dx, across);
	vec3 slope = (across * dFdx(relief_m) + along * dFdy(relief_m)) * sign(area) / max(abs(area), 0.000001);
	return normalize(normal - slope / max(1.0, 1.5 * length(slope)));
}

struct LipFinish {
	vec3 normal;
	vec3 pigment;
	vec3 emission;
	float roughness;
	float ao;
	float opacity;
	vec2 foam_light;
};

LipFinish spray_finish(Froth froth, vec3 eye, float plunge) {
	float height = spray_height;
	float billow = 0.60 * froth.clump + 0.40 * froth.eddy;
	float density = billow + 0.18 * (froth.grain.b - 0.5) - mix(0.11, 0.84, height);
	float fringe = smoothstep(-0.04, 0.18, density) * (1.0 - smoothstep(0.77, 1.0, height));
	float spray_beads = smoothstep(0.38, 0.83, froth.grain.b + 0.35 * (froth.eddy - 0.5));
	float opacity = burst * fringe * mix(0.90, spray_beads, smoothstep(0.08, 0.78, height));
	if (plunge > 0.0) {
		float droplets = texture(crest_ligaments, coast_position.xy * LIGAMENT_TILES_PER_M + coast_position.zy * 0.31).r;
		opacity *= mix(1.0, mix(0.22, 1.0, smoothstep(0.14, 0.62, droplets)), plunge);
	}
	vec3 n = normalize(eye + vec3(0.0, 0.68, 0.0));
	vec3 pigment = mix(FOAM_SHADE_TINT, AERATED_CORE_ALBEDO, smoothstep(0.21, 0.72, billow + 0.16 * height));
	return LipFinish(n, pigment, sea_sky_fill * pigment, 0.87, 1.0, opacity, vec2(1.0, 0.65 * (1.0 - billow)));
}

vec2 crown_fibres(vec3 n) {
	vec3 p = coast_position;
	p.xz -= forward * (0.24 * crest_age);
	float broad = texture(whitewater_density, p.xz * UNDERROLL_TILES_PER_M).r;
	p = p * LIGAMENT_TILES_PER_M + 0.06 * (broad - 0.5);
	vec3 weights = max(n * n, vec3(0.001));
	weights /= dot(weights, vec3(1.0));
	float x = texture(crest_ligaments, p.zy + vec2(0.37, 0.12)).r;
	float y = texture(crest_ligaments, p.xz).r;
	float z = texture(crest_ligaments, p.xy + vec2(0.14, 0.49)).r;
	return vec2(dot(weights, vec3(x, y, z)), broad);
}

float soft_landing(vec2 screen_uv, float fragment_z, mat4 inverse_projection) {
	const float CONTACT_DEPTH_M = 0.38;
	float depth = textureLod(receiving_depth, screen_uv, 0.0).r;
	vec4 hit = inverse_projection * vec4(screen_uv * 2.0 - 1.0, mix(CLIP_SPACE_FAR, 1.0, depth), 1.0);
	return smoothstep(0.0, CONTACT_DEPTH_M, fragment_z - hit.z / max(hit.w, 0.000001));
}

LipFinish crown_finish(vec3 eye, vec3 face, vec2 fibre) {
	float core = smoothstep(0.0, 0.29, crown_across) * (1.0 - smoothstep(0.52, 0.94, crown_across));
	float air = smoothstep(0.18, 0.77, fibre.x + 0.14 * core + 0.16 * fibre.y);
	float rim = smoothstep(0.02, 0.22, crown_across) * (1.0 - smoothstep(0.64 + 0.27 * air, 1.0, crown_across));
	float ligaments = smoothstep(0.15, 0.55, fibre.x + 0.29 * (fibre.y - 0.5) + 0.12 * core);
	float lacy_edge = smoothstep(0.42, 0.79, fibre.x + 0.19 * fibre.y);
	vec3 macro = normalize(transpose(mat3(coast_from_world)) * face + vec3(0.0, 0.00001, 0.0));
	if (dot(macro, eye) < 0.0) macro = -macro;
	float facing = smoothstep(0.02, 0.46, dot(macro, eye));
	float intact = unbroken_foam * mix(0.12 + 0.35 * lacy_edge, 1.0, facing);
	float opacity = burst * rim * mix(0.33 * lacy_edge, mix(0.015 * core, 1.0, ligaments), intact);
	float belly = core * tongue_cover * smoothstep(0.13, 0.39, fibre.y);
	opacity = max(opacity, burst * belly * mix(0.32, 0.74, unbroken_foam));
	// A torn tip exposes the sea between neighbouring tongues even in a grazing view.
	float draining = smoothstep(0.34, 0.76, crown_across) * (1.0 - 0.48 * tongue_cover);
	opacity *= 1.0 - draining * (1.0 - smoothstep(0.23, 0.65, fibre.x));
	vec3 normal = froth_normal(macro, 0.026 * fibre.x);
	float shaded = smoothstep(-0.68, 0.55, macro.y);
	vec3 pigment = mix(FOAM_POCKET_COLOR, AERATED_CORE_ALBEDO, 0.22 + 0.78 * air);
	vec3 fill = sea_sky_fill * pigment * mix(0.86, 1.22, shaded);
	return LipFinish(normal, pigment, fill, 0.81, mix(0.84, 1.0, shaded), opacity, vec2(air, 0.62 * (1.0 - air)));
}

LipFinish impact_finish(vec3 eye, vec3 face, vec2 fibre) {
	float spent = smoothstep(BORE_RUNOUT_AGE.x, BORE_RUNOUT_AGE.y, crest_age);
	float roll = impact_profile(crown_across + 0.12 * (fibre.y - 0.5), spent);
	float bubbles = smoothstep(0.26, 0.71, 0.43 * fibre.x + 0.57 * fibre.y + 0.14 * roll);
	float core = smoothstep(0.20, 0.88, bubbles * roll);
	vec3 normal = normalize(transpose(mat3(coast_from_world)) * face);
	if (dot(normal, eye) < 0.0) normal = -normal;
	normal = froth_normal(normal, 0.030 * fibre.y);
	vec3 pigment = mix(FOAM_SHADE_TINT, AERATED_CORE_ALBEDO, core);
	float opacity = burst * roll * bubbles * smoothstep(0.04, 0.31, abs(dot(normal, eye)));
	return LipFinish(normal, pigment, sea_sky_fill * pigment, 0.93, 1.0, opacity, vec2(core, 0.32 * (1.0 - core)));
}

void fragment() {
	if (exposure <= 0.0 || inside_launch(lit_position)) discard;
	float wet = tide_pool_ocean_alpha(coast_position.xz, coast_position.y - exposure);
	if (u_TidePoolDebugMode != TIDE_DEBUG_OFF || wet < MIN_OCEAN_COVER || strength <= 0.002) discard;
	vec3 eye = normalize(CAMERA_POSITION_WORLD - lit_position);
	bool crown = spray_height < 0.0;
	float plunge = plunging_water_fraction();
	float seam = mix(SPILL_SPUME_JOIN_M, CONTACT_BLEND_M, plunge);
	float join = smoothstep(0.0, seam, exposure);
	sea_sun_visibility = sea_cloud_transmission(lit_position);
	LipFinish finish;
	if (crown) {
		float bed = coastal_bed_sample(coast_position.xz).a;
		join = smoothstep(0.0, LANDED_FILM_M, min(exposure, coast_position.y - bed)) * soft_landing(SCREEN_UV, VERTEX.z, INV_PROJECTION_MATRIX);
		bool impact = roller_layer == IMPACT_LAYER;
		vec3 face = impact ? normalize(foam_normal) : foam_normal / max(length(foam_normal), 0.00001);
		vec2 fibre = crown_fibres(face);
		if (impact) finish = impact_finish(eye, face, fibre);
		else finish = crown_finish(eye, face, fibre);
	} else {
		finish = spray_finish(rolling_froth(), eye, plunge);
	}
	NORMAL = normalize(mat3(VIEW_MATRIX) * finish.normal);
	ALBEDO = finish.pigment;
	ROUGHNESS = finish.roughness;
	SPECULAR = crown ? 0.12 : 0.34;
	AO = finish.ao;
	sea_wall_skylight = wall_sky_transmission(lit_position.xz * 0.001);
	EMISSION = finish.emission * (sea_wall_skylight / cloud_wall_light_carriers.z);
	sea_foam_light = finish.foam_light;
	float eye_clear = smoothstep(EYE_CROSSING_M.x, EYE_CROSSING_M.y, distance(CAMERA_POSITION_WORLD, lit_position));
	ALPHA = wet * join * smoothstep(0.015, 0.40, strength) * finish.opacity * eye_clear;
}
