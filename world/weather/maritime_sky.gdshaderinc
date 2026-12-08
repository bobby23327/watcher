#include "res://world/weather/horizon_light.gdshaderinc"
#include "res://world/weather/aurora_curtain.gdshaderinc"

uniform float lightning = 0.0;
uniform vec3 lightning_cloud_km = vec3(0.0);
uniform float lightning_radius_km = 1.0;
uniform bool lunar_cycle_active = false;
uniform vec3 lunar_direction = vec3(0.0, 0.57, -0.82);
uniform float lunar_brightness : hint_range(0.0, 1.0) = 1.0;

const float CIRRUS_ALTITUDE_KM = 8.0;
const float FAIR_HAZE_PER_KM = 0.033;
const float STORM_HAZE_PER_KM = 0.070;
const float SCUD_HAZE_PER_KM = 0.105;
const float MARINE_HAZE_TOP_KM = 0.15;
const float MARINE_HAZE_VISIBILITY_KM = 18.0;
const vec2 POUCH_SKIN_STEPS_KM = vec2(0.042, 0.085);
const vec2 POUCH_DETAIL_RANGE_KM = vec2(5.0, 25.0);
const vec2 POUCH_LIGHT_TRANSITION_KM = vec2(2.75, 3.15);
const float SUN_RADIUS_RAD = 0.00465;
const float MOON_RADIUS_RAD = 0.00452;
const float NEAR_CLOUD_LIGHT_KM = 0.15;
const float MID_CLOUD_LIGHT_KM = 0.46;
const float FAR_CLOUD_LIGHT_KM = 1.08;
const float MID_CLOUD_LIGHT_LOD = 1.0;
const float FAR_CLOUD_LIGHT_LOD = 2.0;
const vec2 DECK_JITTER_FADE_KM = vec2(6.0, 13.0);
const float NEAR_DECK_JITTER_GAIN = 0.32;
const float FAR_DECK_JITTER_GAIN = 0.12;
#ifdef CLOUD_COMPUTE
const float PRIMARY_FAR_DECK_JITTER_GAIN = 0.35;
#endif
const vec2 CUMULUS_SKIN_OPACITY_RANGE = vec2(0.32, 0.50);
const vec2 SCUD_SKIN_OPACITY_RANGE = vec2(0.22, 0.45);
const float DEEP_CORE_OPACITY_LIMIT = 0.80;
const float CLEAR_BANK_SKIP_THRESHOLD = 0.02;
const float COARSE_EMPTY_STRETCH_LIMIT = 0.12;
const vec2 CUMULUS_FINE_SCALE_RANGE = vec2(1.25, 2.0);
const vec2 SCUD_FINE_SCALE_RANGE = vec2(1.15, 1.65);
const vec3 MAMMATUS_NIGHT_AMBIENT_TINT = vec3(0.42, 0.56, 0.78);
const vec3 MAMMATUS_NIGHT_DIRECT_TINT = vec3(0.28, 0.38, 0.54);
const float MAMMATUS_NIGHT_HAZE_SCALE = 0.45;

#include "res://world/weather/maritime_cloud_density.gdshaderinc"
#include "res://world/weather/atmosphere/maritime_far_sea.gdshaderinc"
#include "res://world/weather/atmosphere/maritime_visibility.gdshaderinc"

float cloud_wall_daylight(vec2 world_xz_km) {
	return cloud_wall_front.w > 0.0 ? mix(1.0, 0.003, cloud_wall_cover(world_xz_km)) : 1.0;
}

#include "res://world/weather/cloud_scattering.gdshaderinc"
#include "res://world/weather/storm_flash.gdshaderinc"
#include "res://world/weather/rain_field/rain_field.gdshaderinc"

#define CLOUD_VIEW_LIGHTING
#include "res://world/weather/supercell.gdshaderinc"

#ifndef CLOUD_COMPUTE
void record_cloud_depth(float distance_km, float opacity, float cell) {}
void record_deck_depth(float distance_km, float visible_weight) {}
#endif

vec3 shade_pendants(vec3 p, vec3 source, vec3 direct, vec3 ambient, vec3 phase, float density) {
	// Sunlight can pass through the flank of a drop and be intercepted by its neighbour.
	float flank = mammatus_density(p + source * 0.18);
	float bank = mammatus_density(p + source * 0.65);
	float optical_depth = 1.1 * density + 4.6 * flank + 6.0 * bank;
	float incident = cloud_multiple_scattering(optical_depth, phase);
	vec3 field = textureLod(pouch_field, p.xz / POUCH_TILE_KM, 0.0).rgb;
	// A recessed fold sees less of the bright horizon than a hanging tip.
	vec3 horizon_ray = normalize(vec3(source.x, -0.18, source.z));
	float shelter = mammatus_density(p + horizon_ray * 0.23);
	float opening = exp(-3.8 * shelter);
	float base = pouch_height_km(field.r);
	float slope = (mammatus_floor(p.xz + horizon_ray.xz * 0.24) - base) / 0.24;
	float facing = 0.5 + 0.5 * slope * inversesqrt(1.0 + slope * slope);
	float sky_fill = 0.13 + 0.24 * field.g + 0.14 * field.b + 0.50 * facing + 0.30 * opening;
	vec3 bounce = direct * vec3(0.32, 0.25, 0.19) * facing * (0.27 + 0.73 * opening);
	return ambient * sky_fill + direct * incident + bounce;
}

vec2 distant_cloud_light_density(vec3 p, vec3 source, vec2 drift, float bank) {
	vec3 middle = p + source * MID_CLOUD_LIGHT_KM;
	vec3 overhead = p + source * FAR_CLOUD_LIGHT_KM;
	if (mammatus_cover > 0.0 || mammatus_patch_count > 0) {
		return vec2(cloud_density(middle, drift, CLOUD_SHAPE_BASE_LOD, bank), cloud_density(overhead, drift, CLOUD_SHAPE_BASE_LOD, bank));
	}
	// Coarser footprints resolve broad occlusion without softening the nearest cloud folds.
	return vec2(ordinary_cloud_density(middle, drift, MID_CLOUD_LIGHT_LOD, bank),
			ordinary_cloud_density(overhead, drift, FAR_CLOUD_LIGHT_LOD, bank));
}

vec3 scatter_cloud_deck(vec3 p, vec3 source, vec2 drift, float density, float bank,
		vec2 footprint_lod, vec3 direct, vec3 ambient, vec3 phase) {
	vec3 shoulder = p + source * NEAR_CLOUD_LIGHT_KM;
	float shoulder_raw = cloud_density(shoulder, drift, footprint_lod.x, bank);
	// Approximate edge erosion on the near light probe to save a 3D erosion lookup per lit sample.
	float nearby = max(0.0, shoulder_raw - 0.07 * smoothstep(0.0, 0.25, shoulder_raw));
	vec2 distant = distant_cloud_light_density(p, source, drift, bank);
	float bank_depth = dot(distant, vec2(7.2, 10.2));
	float optical_depth = 1.6 * density + 4.7 * nearby + bank_depth;
	float incident = cloud_multiple_scattering(optical_depth, phase) * cloud_powder(1.6 * density);
	// Group broad lit faces by the optical depth of the bank ahead of them. The
	// nearby gradient can still curve a shoulder inside either half of the transition.
	float open_beam = 1.0 - smoothstep(0.35, 2.6, bank_depth);
	float sunward_slope = smoothstep(-0.13, 0.17, density - nearby);
	float fair = (1.0 - squall) * (1.0 - anomaly);
	float fold = mix(0.78, 0.45, fair);
	incident *= mix(0.72, 1.14, open_beam) * mix(fold, 1.20, sunward_slope);
	float height = clamp(cloud_height(p.y), 0.0, 1.0);
	// Dense low bellies see mostly sea bounce. Thin flanks and high crowns also see the upper sky.
	float opening = exp(-2.8 * (density + distant.x));
	float sky_fill = 0.30 + 0.87 * height + 0.54 * opening;
	return ambient * sky_fill + direct * incident;
}

vec3 scatter_cloud(vec3 p, vec3 source, vec2 drift, float density, float bank, float cover,
		vec2 footprint_lod, vec3 direct, vec3 ambient, vec3 phase) {
	float night_cover = cover * (1.0 - sky_daylight());
	if (night_cover > 0.0) {
		// Suppress night sky fill and moonlight bounce under dense mammatus while preserving deep ink-blue pouch relief.
		ambient *= mix(vec3(1.0), MAMMATUS_NIGHT_AMBIENT_TINT, night_cover);
		direct *= mix(vec3(1.0), MAMMATUS_NIGHT_DIRECT_TINT, night_cover);
	}
	float pendants = cover * (1.0 - smoothstep(POUCH_LIGHT_TRANSITION_KM.x, POUCH_LIGHT_TRANSITION_KM.y, p.y + MAMMATUS_DESCENT_KM));
	vec3 pendant_light = vec3(0.0);
	if (pendants > 0.0) {
		pendant_light = shade_pendants(p, source, direct, ambient, phase, density);
		if (pendants >= 0.995) { return pendant_light; }
	}
	vec3 lit = scatter_cloud_deck(p, source, drift, density, bank, footprint_lod, direct, ambient, phase);
	if (pendants > 0.0) { lit = mix(lit, pendant_light, pendants); }
	return lit;
}

vec3 solar_tint() {
	vec3 low_sun = mix_solar_palette(vec3(1.0, 0.57, 0.52), vec3(1.0, 0.43, 0.18), sunset_weight());
	vec3 sunlight = mix_solar_palette(vec3(1.0, 0.96, 0.89), low_sun, twilight());
	return mix(sunlight, vec3(0.98, 0.96, 0.90), squall_daylight(squall));
}

vec3 moon_direction() {
	return lunar_cycle_active ? lunar_direction : -solar_direction;
}

vec3 cloud_beam() {
	float high_sun = smoothstep(0.02, 0.86, solar_direction.y);
	float sun_visible = smoothstep(-0.12, 0.07, solar_direction.y);
	vec3 sun = solar_tint() * mix(1.02, 1.20, high_sun) * sun_visible;
	float lunar_light = 1.0 - smoothstep(-0.30, -0.12, solar_direction.y);
	if (lunar_cycle_active) { lunar_light *= lunar_brightness * smoothstep(0.0, 0.05, lunar_direction.y); }
	vec3 moon = vec3(0.054, 0.073, 0.099) * lunar_light;
	return (sun + moon) * (1.0 - 0.51 * squall);
}

struct CloudLighting {
	vec3 source;
	vec3 direct;
	vec3 ambient;
	vec3 haze;
	vec3 phase;
};

CloudLighting evaluate_cloud_lighting(vec3 ray) {
	vec3 source = solar_direction.y > -0.12 ? solar_direction : moon_direction();
	float storm_day = squall_daylight(squall);
	// The broad sky opposite the solar rim supplies the scattered fill between illuminated folds.
	vec3 ambient = painted_horizon(vec3(-solar_direction.x, 0.0, -solar_direction.z), squall, anomaly)
			* mix(0.43, 0.79, storm_day);
	float day_mask = smoothstep(-0.04, 0.28, solar_direction.y);
	float open_day = (1.0 - squall) * (1.0 - anomaly) * day_mask;
	ambient *= mix(vec3(1.0), vec3(0.60, 0.92, 1.25), open_day);
	ambient += aurora_ambient * (0.20 * (1.0 - day_mask));
	vec3 direct = cloud_beam() * mix(vec3(1.0), vec3(1.10, 0.84, 0.49), open_day);
	// Air in front of a high cloud sees less of the sunlit horizon than air below the deck.
	float clear_light = (1.0 - squall) * (1.0 - anomaly) * max(sky_daylight(), twilight());
	vec3 haze = horizon_light(ray, squall, anomaly);
	float directional_haze = clear_light + storm_day;
	if (directional_haze > 0.0) { haze = mix(haze, maritime_atmosphere(ray, squall, anomaly), directional_haze); }
	haze *= mix(vec3(1.0), vec3(0.17, 0.23, 0.32), mammatus_cover * smoothstep(0.015, 0.22, ray.y));
	haze *= mix(1.0, MAMMATUS_NIGHT_HAZE_SCALE, mammatus_cover * (1.0 - sky_daylight()));
	return CloudLighting(source, direct, ambient, haze, cloud_phase_octaves(clamp(dot(ray, source), -1.0, 1.0)));
}

#ifdef CLOUD_COMPUTE
// Every layer along one ray shares its lighting, so a trace evaluates it once.
CloudLighting traced_lighting;
bool traced_lighting_ready = false;

CloudLighting cloud_lighting(vec3 ray) {
	if (!traced_lighting_ready) {
		traced_lighting = evaluate_cloud_lighting(ray);
		traced_lighting_ready = true;
	}
	return traced_lighting;
}
#else
CloudLighting cloud_lighting(vec3 ray) {
	return evaluate_cloud_lighting(ray);
}
#endif

CloudLighting wall_filtered_cloud_lighting(CloudLighting light, vec3 point_km, vec3 ray) {
	light.direct *= wall_projected_beam_transmission(point_km, light.source);
	light.haze = wall_twilight_radiance(light.haze, point_km, ray);
	return light;
}

struct CloudBand {
	vec2 distances;
	vec2 step_limits;
	float target_step_km;
	float haze_per_km;
	float range_km;
	float min_bank;
	float skin_opacity_limit;
	bool pendants;
};

float marine_haze_visibility(vec3 eye_km, vec3 ray, float distance_km) {
	// Only the part of the sightline inside the shallow mist obscures the cloud bank.
	vec2 mist = shell_roots(eye_km, ray, SEA_CURVATURE_RADIUS_KM, MARINE_HAZE_TOP_KM);
	float path_km = max(0.0, min(distance_km, mist.y) - max(0.0, mist.x));
	return 1.0 - smoothstep(0.0, MARINE_HAZE_VISIBILITY_KM, path_km);
}

vec2 cloud_footprint_lod(vec2 factors, float distance_km, float step_km) {
#ifdef CLOUD_COMPUTE
	// Keep near fine steps at Mip 0 while matching stretched horizon steps to Nyquist along the ray.
	float footprint_km = max(distance_km * cloud_pixel_rad, step_km * 0.40);
#else
	float footprint_km = step_km * 0.5;
#endif
	float erosion_texels = footprint_km * factors.x * factors.y;
	float erosion_lod = log2(max(erosion_texels, 1.0));
	return vec2(max(erosion_lod - 2.0, 0.0), erosion_lod);
}

float sample_eroded_density(vec3 p, vec2 drift, float bank, vec2 footprint_lod, float cover, CloudWindShear shear, float height) {
	return erode_cloud_edge(p, drift, cloud_density(p, drift, footprint_lod.x, bank, cover, shear, height), footprint_lod.y);
}

vec4 shade_cloud_sample(vec3 p, vec3 world_km, vec3 view_ray, float distance_km, float step_km,
		float density, vec2 footprint_lod, float haze_per_km, CloudLighting light,
		float bank, float cover, float transmittance) {
	vec2 drift = cloud_drift_km();
	float entrained = cloud_wall_entrainment(world_km);
	float daylight = cloud_wall_daylight(world_km.xz);
	const float entrained_density = 0.30;
	const float entrained_beam = 0.065;
	const vec3 entrained_fill = vec3(0.48, 0.62, 0.78);
	density *= mix(1.0, entrained_density, entrained);
	float projected_beam = wall_projected_beam_transmission(world_km, light.source);
	vec3 beam = light.direct * (projected_beam * mix(1.0, entrained_beam, entrained));
	vec3 ambient = light.ambient * mix(vec3(1.0), entrained_fill, entrained);
	vec3 lit = scatter_cloud(p, light.source, drift, density, bank, cover, footprint_lod, beam, ambient, light.phase) * daylight;
	float opacity = 1.0 - exp(-density * EXTINCTION_PER_KM * step_km);
	bool painted_haze = !physical_atmosphere() && maritime_visibility_profile.w <= 0.0;
	float haze = painted_haze ? exp(-distance_km * haze_per_km) : 1.0;
	emit_discharge(lit, world_discharge_scatter(world_km, view_ray), opacity * haze);
	record_deck_depth(distance_km, transmittance * opacity);
	if (painted_haze) { lit = mix(light.haze * daylight, lit, haze); }
	return opacity * vec4(lit, 1.0);
}

float pendant_step_km(vec3 p, float distance_km, float approach, float deck_step_km) {
	float cover = mammatus_front(p.xz);
	float far_view = smoothstep(POUCH_DETAIL_RANGE_KM.x, POUCH_DETAIL_RANGE_KM.y, distance_km);
	float step_km = mix(deck_step_km, mix(POUCH_SKIN_STEPS_KM.x, POUCH_SKIN_STEPS_KM.y, far_view), cover);
	if (cover >= 1.0) {
		// Allow for turbulent skin and lateral changes in floor height along grazing rays.
		float clear_km = mammatus_floor(p.xz) - p.y - POUCH_SKIN_KM - dot(POUCH_RELIEF_KM, vec2(0.5));
		step_km = max(step_km, min(0.8, clear_km / approach));
	}
	return step_km;
}

float cloud_deck_sample_km(float start_km, float end_km, float offset) {
#ifdef CLOUD_COMPUTE
	if (primary_cloud_view()) {
		// Taper jitter only on far grazing intervals where stretched steps amplify horizon shimmer.
		float center_km = 0.5 * (start_km + end_km);
		float far_weight = smoothstep(DECK_JITTER_FADE_KM.x, DECK_JITTER_FADE_KM.y, center_km);
		offset += (0.5 - offset) * ((1.0 - PRIMARY_FAR_DECK_JITTER_GAIN) * far_weight);
	}
#endif
	return mix(start_km, end_km, offset);
}

struct CloudBandLayout {
	float span;
	float intervals;
	int steps;
	float stretch;
	float deck_step_km;
	vec2 drift;
	vec2 footprint_factors;
	float pendant_approach;
	float offset;
};

CloudBandLayout cloud_band_layout(CloudBand band, vec3 ray, float offset) {
#ifndef CLOUD_COMPUTE
	// Without temporal accumulation, the projected footprint at grazing incidence needs less jitter than at the zenith.
	float far_weight = smoothstep(DECK_JITTER_FADE_KM.x, DECK_JITTER_FADE_KM.y, band.distances.x);
	offset = 0.5 + (offset - 0.5) * mix(NEAR_DECK_JITTER_GAIN, FAR_DECK_JITTER_GAIN, far_weight);
#endif
	float span = band.distances.y - band.distances.x;
	// A fractional last interval lets the grazing ray grow without moving every
	// existing sample when the next interval enters view.
	float intervals = clamp(span / band.target_step_km, band.step_limits.x, band.step_limits.y);
	int steps = int(ceil(intervals));
	float stretch = max(0.0, 1.0 - band.target_step_km * intervals / span);
	float deck_step_km = max(band.target_step_km, span / band.step_limits.y);
	vec2 drift = cloud_drift_km();
	vec2 footprint_factors = vec2(float(textureSize(billows, 0).x), length(ray * EROSION_FREQUENCY_PER_KM));
	float pendant_approach = band.pendants ? max(ray.y, 0.0) + 3.5 * length(ray.xz) + 0.15 : 0.0;
	return CloudBandLayout(span, intervals, steps, stretch, deck_step_km, drift, footprint_factors, pendant_approach, offset);
}

void cloud_band_step(vec3 eye_km, vec3 ray, CloudBand band, CloudBandLayout march, float opacity,
		int index, int last_rewind, inout float along, out int stride, out float distance_km, out float step_km) {
	stride = 1;
	if (band.pendants) {
		vec3 edge = cloud_sample_position(eye_km, ray, along, march.drift);
		step_km = min(band.distances.y - along, pendant_step_km(edge, along, march.pendant_approach, march.deck_step_km));
		distance_km = along + 0.5 * step_km;
		along += step_km;
		return;
	}
	if (opacity >= DEEP_CORE_OPACITY_LIMIT) {
		stride = 3;
	} else if (opacity >= band.skin_opacity_limit) {
		stride = 2;
	} else if (opacity <= 0.002 && index > max(0, last_rewind + 1)
			&& march.stretch * float(index) <= COARSE_EMPTY_STRETCH_LIMIT * march.intervals) {
		// Stretched horizon steps must be short enough to avoid leaping over thin clouds.
		stride = 2;
	}
	float start_km = band.distances.x + cloud_step_distance(index, march.intervals, march.span, march.stretch);
	float end_km = band.distances.x + cloud_step_distance(min(index + stride, march.steps), march.intervals, march.span, march.stretch);
	step_km = end_km - start_km;
	distance_km = cloud_deck_sample_km(start_km, end_km, march.offset);
}

struct CloudDeckProbe {
	float cover;
	float bank;
	CloudWindShear shear;
	float height;
};

CloudDeckProbe cloud_deck_probe(vec3 p, bool pendants) {
	float cover = mammatus_front(p.xz);
	bool pure_pendants = pendants && p.y + MAMMATUS_DESCENT_KM < POUCH_LIGHT_TRANSITION_KM.x && cover >= 1.0;
	CloudWindShear shear = CloudWindShear(p.xz, 0.0, 0.0);
	float height = 0.0;
	// The jittered bank lookup shares the wind shear at the density probe.
	float bank = pure_pendants ? 1.0 : sample_bank(p, shear, height);
	return CloudDeckProbe(cover, bank, shear, height);
}

bool rewind_cloud_band(CloudBand band, float opacity, int stride, inout int index, inout int last_rewind) {
	if (!band.pendants && stride > 1 && opacity < band.skin_opacity_limit && index > last_rewind) {
		last_rewind = index;
		index = max(0, index - 1);
		return true;
	}
	return false;
}

void composite_deck_sample(inout vec4 layer, vec3 p, vec3 eye_km, vec3 ray, float distance_km, float step_km,
		float density, vec2 footprint_lod, float haze_per_km, CloudLighting light, CloudDeckProbe probe) {
	vec3 outer_discharge = begin_discharge_layer();
	vec4 sample_light = shade_cloud_sample(p, eye_km + ray * distance_km, ray, distance_km, step_km,
			density, footprint_lod, haze_per_km, light, probe.bank, probe.cover, 1.0 - layer.a);
	end_discharge_layer(outer_discharge, 1.0 - layer.a);
	layer += (1.0 - layer.a) * sample_light;
}

vec4 march_cloud_band(vec3 eye_km, vec3 ray, CloudBand band, float offset, CloudLighting light) {
	CloudBandLayout march = cloud_band_layout(band, ray, offset);
	float along = band.distances.x;
	vec4 layer = vec4(0.0);
	int last_rewind = -1;
	// Keep one density and one lighting call site in this loop to avoid DXC register spilling.
	for (int i = 0; band.pendants ? along < band.distances.y : i < march.steps; ) {
		float distance_km, step_km;
		int stride;
		cloud_band_step(eye_km, ray, band, march, layer.a, i, last_rewind, along, stride, distance_km, step_km);
		vec3 p = cloud_sample_position(eye_km, ray, distance_km, march.drift);
		CloudDeckProbe probe = cloud_deck_probe(p, band.pendants);
		if (!band.pendants && probe.bank <= band.min_bank) {
			i += (stride > 1 && probe.bank <= CLEAR_BANK_SKIP_THRESHOLD) ? 4 : stride;
			continue;
		}
		vec2 footprint_lod = cloud_footprint_lod(march.footprint_factors, distance_km, step_km);
		float density = sample_eroded_density(p, march.drift, probe.bank, footprint_lod, probe.cover, probe.shear, probe.height);
		if (density <= 0.0) {
			if (!band.pendants) { i += stride; }
			continue;
		}
		if (rewind_cloud_band(band, layer.a, stride, i, last_rewind)) { continue; }
		composite_deck_sample(layer, p, eye_km, ray, distance_km, step_km, density, footprint_lod, band.haze_per_km, light, probe);
		if (layer.a > 0.992) { break; }
		if (!band.pendants) { i += stride; }
	}
	return layer;
}

vec4 integrate_clouds(vec3 eye_km, vec3 ray, CloudBand band, float offset, CloudLighting light) {
	if (band.distances.y <= band.distances.x) { return vec4(0.0); }
	bool physical = physical_atmosphere();
	float mist = physical || maritime_visibility_profile.w > 0.0 ? 1.0 : marine_haze_visibility(eye_km, ray, band.distances.x);
	float daylight = cloud_wall_daylight(eye_km.xz + ray.xz * band.distances.x);
	light.haze = wall_twilight_radiance(light.haze, eye_km, ray);
	if (mist <= 0.0) { return vec4(light.haze * daylight, 1.0); }
	vec3 outer_discharge = begin_discharge_layer();
	vec4 layer = march_cloud_band(eye_km, ray, band, offset, light);
	float transmitted = mist;
	if (physical) {
		vec4 air = aerial_perspective(ray, band.distances.x);
		vec3 haze = wall_twilight_radiance(air.rgb, eye_km, ray);
		layer.rgb = layer.rgb * air.a + haze * (layer.a * daylight);
		transmitted = air.a;
	} else {
		layer.rgb = mix(light.haze * (layer.a * daylight), layer.rgb, mist);
	}
	float fog;
	layer = maritime_fog_layer(layer, eye_km, ray, band.distances.x, 1.0, fog);
	float visibility = cloud_range_visibility(band.distances.x, band.range_km);
	end_discharge_layer(outer_discharge, transmitted * fog * visibility);
	return layer * visibility;
}

vec4 composite_cloud_bands(vec3 eye, vec3 ray, CloudLighting light, CloudBand deck, CloudBand scud, float offset) {
	bool split_deck = scud.distances.y > scud.distances.x && deck.distances.x < scud.distances.x && deck.distances.y > scud.distances.y;
	CloudBand near_deck = deck;
	if (split_deck) {
		// A grazing ray can leave the deck, cross the fragments, then re-enter the deck beyond them.
		near_deck.distances.y = scud.distances.x;
		deck.distances.x = scud.distances.y;
	}
	CloudBand near_band = scud;
	CloudBand far_band = deck;
	if (deck.distances.x < scud.distances.x) {
		near_band = deck;
		far_band = scud;
	}
	// Keep the light marcher at one call site for shader compilers that inline every call.
	vec4 color = vec4(0.0);
	for (int i = split_deck ? -1 : 0; i < 2; i++) {
		CloudBand band = near_band;
		if (i < 0) { band = near_deck; }
		if (i == 1) {
			if (!(color.a < 0.992)) { break; }
			band = far_band;
		}
		vec3 outer_discharge = begin_discharge_layer();
		vec4 band_color = integrate_clouds(eye, ray, band, i == 1 ? 1.0 - offset : offset, light);
		end_discharge_layer(outer_discharge, 1.0 - color.a);
		color += (1.0 - color.a) * band_color;
	}
	return color;
}

float cloud_march_jitter(vec2 pixel) {
#ifdef CLOUD_COMPUTE
	return cloud_jitter;
#else
	// Sky cubemaps and reflection captures have no temporal history. A stable
	// pixel hash avoids imprinting an interleaved diagonal lattice onto the deck.
	vec3 seed = fract(floor(pixel.xyx) * vec3(0.1031, 0.1030, 0.0973));
	seed += dot(seed, seed.yzx + 33.33);
	return fract((seed.x + seed.y) * seed.z);
#endif
}

struct LowCloudRay {
	CloudBand deck;
	CloudBand fragments;
	float offset;
};

#ifdef CLOUD_COMPUTE
LowCloudRay traced_deck;
#endif

LowCloudRay prepare_low_clouds(vec3 eye_km, vec3 ray, vec2 pixel) {
	bool joined_scud;
	vec2 deck = deck_segment(eye_km, ray, joined_scud);
	vec2 scud = joined_scud ? vec2(0.0) : cloud_ray_segment(eye_km, ray, scud_heights_km(), SCUD_RANGE_KM);
	float haze = mix(FAIR_HAZE_PER_KM, STORM_HAZE_PER_KM, squall);
#ifdef CLOUD_COMPUTE
	// Start with the full interval before the primary view tapers distant steps.
	float offset = cloud_march_jitter(pixel);
#else
	float offset = mix(0.18, 0.82, cloud_march_jitter(pixel));
#endif
	// Ordinary bands run on a finer lattice so cloud skins integrate at fine step while
	// empty air and opaque interiors advance at stride 2-4 without breaking shift invariance.
	float fair = (1.0 - squall) * (1.0 - anomaly);
	float grazing = fair * (1.0 - smoothstep(0.05, 0.45, ray.y));
	float fine_scale = joined_scud ? 1.0 : mix(CUMULUS_FINE_SCALE_RANGE.x, CUMULUS_FINE_SCALE_RANGE.y, fair);
	float scud_scale = mix(SCUD_FINE_SCALE_RANGE.x, SCUD_FINE_SCALE_RANGE.y, fair);
	vec2 limits = (CUMULUS_STEP_LIMITS + vec2(0.0, 18.0 * grazing)) * fine_scale;
	float deck_step_km = CUMULUS_STEP_KM / fine_scale;
	float deck_min_bank = fair >= 1.0 ? 0.15 : 0.12;
	float cumulus_skin_limit = mix(CUMULUS_SKIN_OPACITY_RANGE.x, CUMULUS_SKIN_OPACITY_RANGE.y, fair);
	float scud_skin_limit = mix(SCUD_SKIN_OPACITY_RANGE.x, SCUD_SKIN_OPACITY_RANGE.y, fair);
	CloudBand cumulus = CloudBand(deck, limits, deck_step_km, haze, CLOUD_RANGE_KM,
			deck_min_bank, cumulus_skin_limit, joined_scud);
	CloudBand fragments = CloudBand(scud, SCUD_STEP_LIMITS * scud_scale, SCUD_STEP_KM / scud_scale,
			haze + SCUD_HAZE_PER_KM, SCUD_RANGE_KM, SCUD_PARENT_COVERAGE.x, scud_skin_limit, false);
	return LowCloudRay(cumulus, fragments, offset);
}

vec4 low_clouds(vec3 eye_km, vec3 ray, vec2 pixel, vec2 clip_km) {
#ifdef CLOUD_COMPUTE
	LowCloudRay bands = traced_deck;
#else
	LowCloudRay bands = prepare_low_clouds(eye_km, ray, pixel);
#endif
	CloudBand deck = bands.deck;
	CloudBand scud = bands.fragments;
	deck.distances = vec2(max(deck.distances.x, clip_km.x), min(deck.distances.y, clip_km.y));
	scud.distances = vec2(max(scud.distances.x, clip_km.x), min(scud.distances.y, clip_km.y));
	if (max(deck.distances.y - deck.distances.x, scud.distances.y - scud.distances.x) <= 0.0) { return vec4(0.0); }
#ifdef CLOUD_COMPUTE
	// Opaque depth can end every band before its first step, so defer the neighbouring ray.
	prepare_cloud_pixel_radius(ray);
#endif
	return composite_cloud_bands(eye_km, ray, cloud_lighting(ray), deck, scud, bands.offset);
}

vec3 weather_air_path(vec3 radiance, vec3 ray, float distance_km, out float transmitted) {
	vec4 air = physical_atmosphere() ? aerial_perspective(ray, distance_km) : vec4(0.0, 0.0, 0.0, 1.0);
	transmitted = air.a;
	return radiance * air.a + air.rgb;
}

vec3 weather_air_path(vec3 radiance, vec3 ray, float distance_km) {
	float transmitted;
	return weather_air_path(radiance, ray, distance_km, transmitted);
}

#include "res://world/weather/cloud_wall_volume.gdshaderinc"
#include "res://world/weather/cloud_rendering/cloud_rain.gdshaderinc"
#include "res://world/weather/storm_cell_layers.gdshaderinc"

float rain_shaft(vec3 eye_km, vec3 ray, float distance_km) {
	vec3 point = cloud_sample_position(eye_km, ray, distance_km, cloud_drift_km());
	float height = point.y;
	if (height >= 1.55) { return 0.0; }
	float source_height = CUMULUS_SQUALL_HEIGHTS_KM.x + 0.47;
	vec2 falling = point.xz - rain_slope * max(source_height - height, 0.0);
	float overhead = cumulus_density(vec3(falling.x, source_height, falling.y), CLOUD_SHAPE_BASE_LOD);
	return smoothstep(0.04, 0.33, overhead) * (1.0 - smoothstep(0.42, 1.55, height));
}

vec4 storm_curtain(vec3 eye_km, vec3 ray, float limit_km) {
	if (!legacy_precipitation_enabled || squall <= 0.0 || ray.y <= 0.0 || ray.y > 0.16) { return vec4(0.0); }
	float near_rain = limit_km > 10.0 ? 0.47 * rain_shaft(eye_km, ray, 10.0) : 0.0;
	float far_rain = limit_km > 23.0 ? 0.29 * rain_shaft(eye_km, ray, 23.0) : 0.0;
	float rain = near_rain + far_rain;
	float opacity = squall * rain * smoothstep(0.0, 0.016, ray.y);
	if (opacity <= 0.0) { return vec4(0.0); }
	float front = near_rain > 0.001 ? 10.0 : 23.0;
	vec3 point_km = eye_km + ray * front;
	vec3 color = horizon_light(ray, squall, anomaly) * vec3(0.54, 0.62, 0.70);
	const vec3 silver = vec3(1.0, 0.9, 0.77);
	float sun = wall_projected_beam_transmission(point_km, solar_direction);
	color += silver * (sun * atmosphere_rain_directionality * rain_forward_lobe(ray, solar_direction) * squall_daylight(squall));
	color = wall_twilight_radiance(weather_air_path(color, ray, front), eye_km, ray);
	record_cloud_depth(front, opacity, 0.0);
	vec4 layer = vec4(color * (opacity * cloud_wall_daylight(point_km.xz)), opacity);
	return maritime_fog_layer(layer, eye_km, ray, front);
}

float cirrus_veil(vec3 eye_km, vec3 ray) {
	if (ray.y <= 0.025) { return 0.0; }
	vec2 shell = shell_roots(eye_km, ray, CLOUD_CURVATURE_RADIUS_KM, CIRRUS_ALTITUDE_KM);
	if (shell.y <= 0.0) { return 0.0; }
	float distance_km = shell.x > 0.0 ? shell.x : shell.y;
	if (distance_km >= CLOUD_RANGE_KM) { return 0.0; }
	vec2 high = (eye_km.xz + cloud_chart_origin_km) + ray.xz * distance_km;
	high -= cirrus_drift;
	vec2 uv = vec2(dot(high, vec2(0.89, 0.45)), dot(high, vec2(-0.45, 0.89)));
	float flow = textureLod(vapor, uv * 0.012 + 0.27, 0.0).r;
	uv.y += (flow - 0.5) * 1.7 + 0.52 * sin(uv.x * 0.26);
	float fibers = textureLod(vapor, uv * vec2(0.038, 0.11), 0.0).r;
	float filaments = textureLod(vapor, uv * vec2(0.08, 0.32) + flow * 0.10, 0.0).r;
	return smoothstep(0.44, 0.74, flow) * smoothstep(0.33, 0.75, fibers * 0.75 + filaments * 0.25)
			* smoothstep(0.025, 0.17, ray.y) * cloud_range_visibility(distance_km, CLOUD_RANGE_KM);
}

float night_stars(vec3 ray) {
	vec3 cell = ray * 184.0;
	vec3 seed = fract(floor(cell) * vec3(0.1031, 0.1030, 0.0973));
	seed += dot(seed, seed.yxz + 33.33);
	vec3 star = fract((seed.xxy + seed.yzz) * seed.zyx);
	float radius = length(fract(cell) - (0.22 + 0.56 * star));
	return (1.0 - smoothstep(0.035, 0.21, radius)) * smoothstep(0.87, 0.98, star.z);
}

float moon_phase_mask(vec3 ray, vec3 direction) {
	if (!lunar_cycle_active) { return 1.0; }
	vec3 tangent = (ray - direction * dot(ray, direction)) / MOON_RADIUS_RAD;
	float depth = sqrt(max(0.0, 1.0 - dot(tangent, tangent)));
	vec3 normal = tangent - direction * depth;
	float lit = smoothstep(-0.012, 0.012, dot(normal, solar_direction));
	return mix(0.018, 1.0, lit);
}

vec3 celestial_light(vec3 eye_km, vec3 ray, vec3 sun_color, float disks) {
	float sun_angle = apparent_sun_angle(ray, SUN_RADIUS_RAD);
	vec3 to_moon = moon_direction();
	float moon_angle = length(ray - to_moon);
	float above_sea = smoothstep(-0.004, 0.012, ray.y);
	float aureole = exp(-sun_angle * 12.0) * 0.50 + exp(-sun_angle * 2.6) * 0.10;
	float sun = 1.0 - smoothstep(0.78 * SUN_RADIUS_RAD, 1.12 * SUN_RADIUS_RAD, sun_angle);
	float moon = 1.0 - smoothstep(0.78 * MOON_RADIUS_RAD, 1.12 * MOON_RADIUS_RAD, moon_angle);
	float visible_disc = atmosphere_apparent_disc ? smoothstep(-0.0005, 0.0005, ray.y) : above_sea;
	vec3 sunlight = sun_color * (8.0 * sun * disks * visible_disc + sky_daylight() * aureole * above_sea);
	float moon_halo = lunar_cycle_active ? lunar_brightness : 1.0;
	float moon_disc = moon * disks;
	if (moon_disc > 0.0) { moon_disc *= moon_phase_mask(ray, to_moon); }
	vec3 moonlight = vec3(0.70, 0.82, 1.0) * (1.1 * moon_disc
			+ 0.048 * moon_halo * exp(-moon_angle * 11.0));
	return (sunlight + above_sea * moonlight) * wall_projected_beam_transmission(eye_km, ray);
}

vec3 clear_sky(vec3 eye_km, vec3 ray, float disks) {
	float day = sky_daylight();
	vec3 sun_color = solar_tint();
	vec3 air = maritime_atmosphere(ray, squall, anomaly) + celestial_light(eye_km, ray, sun_color, disks);
	float darkness = 1.0 - smoothstep(-0.28, -0.095, solar_direction.y);
	if (darkness * disks > 0.0) {
		air += vec3(0.53, 0.65, 0.82) * night_stars(ray) * darkness * smoothstep(0.07, 0.40, ray.y);
	}
	float veil = cirrus_veil(eye_km, ray) * (0.12 - 0.065 * squall);
	vec3 ice = mix(vec3(0.033, 0.047, 0.072), vec3(0.79, 0.84, 0.88), day);
	ice += sun_color * twilight() * max(dot(ray, solar_direction), 0.0) * 0.45;
	vec3 backdrop = mix(air, ice, veil);
	if (!physical_atmosphere()) {
		float mist = marine_haze_visibility(eye_km, ray, CLOUD_RANGE_KM);
		backdrop = mix(horizon_light(ray, squall, anomaly), backdrop, mist);
	}
	return wall_twilight_radiance(wall_background_air(eye_km, ray, backdrop), eye_km, ray);
}

vec3 aurora_backdrop(vec3 eye_km, vec3 ray) {
	if (aurora_params.x <= 0.001) { return vec3(0.0); }
	vec3 radiance = eval_aurora_low(ray);
	if (radiance == vec3(0.0)) { return vec3(0.0); }
	if (!physical_atmosphere()) {
		radiance *= marine_haze_visibility(eye_km, ray, CLOUD_RANGE_KM);
	}
	if (cloud_wall_front.w > 0.0) {
		vec2 open_xz = eye_km.xz + ray.xz * WALL_SKY_OPENING_REACH_KM;
		float local_sky = max(cloud_wall_daylight(eye_km.xz), cloud_wall_daylight(open_xz));
		float optical = maritime_wall_optical_depth(eye_km, ray, vec2(0.0, STORM_RAIN_RANGE_KM),
				maritime_sea_level_km, cloud_wall_front);
		radiance *= local_sky * exp(-optical);
	}
	return radiance;
}

vec4 sky_cloud_layers(vec3 eye_km, vec3 ray, vec2 pixel, float limit_km, bool sky_visible) {
	float sea_km;
	if (sky_visible && maritime_sea_hit(eye_km, ray, sea_km) && sea_km < limit_km) {
		limit_km = sea_km;
	}
	float wall_km = limit_km;
	vec4 wall = vec4(0.0);
	if (cloud_wall_front.w > 0.0) {
		wall = cloud_wall_layer(eye_km, ray, limit_km, wall_km);
	}
#ifdef CLOUD_COMPUTE
	// Every gap in the storm ordering clips these same two bands along the same ray.
	traced_deck = prepare_low_clouds(eye_km, ray, pixel);
#endif
	vec4 clouds = maritime_clouds(eye_km, ray, pixel, limit_km, wall, wall_km);
	if (rain_field_enabled) { return clouds; }
	float rain_limit = wall.a >= 0.992 ? min(limit_km, wall_km) : limit_km;
	vec4 curtain = storm_curtain(eye_km, ray, rain_limit);
	scale_discharge(1.0 - curtain.a);
	return curtain + clouds * (1.0 - curtain.a);
}

vec4 sky_cloud_layers(vec3 eye_km, vec3 ray, vec2 pixel) {
	return sky_cloud_layers(eye_km, ray, pixel, STORM_RAIN_RANGE_KM, true);
}
