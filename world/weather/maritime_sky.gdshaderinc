#include "res://world/weather/horizon_light.gdshaderinc"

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
const float SUN_RADIUS_RAD = 0.00465;
const float MOON_RADIUS_RAD = 0.00452;
const float NEAR_CLOUD_LIGHT_KM = 0.15;
const float MID_CLOUD_LIGHT_KM = 0.46;
const float FAR_CLOUD_LIGHT_KM = 1.08;
const float MID_CLOUD_LIGHT_LOD = 1.0;
const float FAR_CLOUD_LIGHT_LOD = 2.0;
const vec2 DECK_JITTER_FADE_KM = vec2(5.0, 12.0);
const float FAR_DECK_JITTER_GAIN = 0.18;

#include "res://world/weather/maritime_cloud_density.gdshaderinc"

// Diffusion in a wet cloud spreads the flash sideways and loses energy through the cloud depth.
vec3 discharge_scatter(vec3 offset_km) {
	if (lightning <= 0.0) { return vec3(0.0); }
	vec3 radius = offset_km * vec3(1.0, 1.65, 1.0) / lightning_radius_km;
	float transmission = 1.0 / (1.0 + dot(radius, radius));
	return vec3(1.36, 1.58, 1.94) * (lightning * transmission * transmission);
}

#define CLOUD_VIEW_LIGHTING
#include "res://world/weather/supercell.gdshaderinc"
#include "res://world/weather/cloud_scattering.gdshaderinc"

#ifndef CLOUD_COMPUTE
void record_cloud_depth(float distance_km, float opacity, float cell) {}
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

vec2 distant_cloud_light_density(vec3 p, vec3 source, vec2 drift) {
	vec3 middle = p + source * MID_CLOUD_LIGHT_KM;
	vec3 overhead = p + source * FAR_CLOUD_LIGHT_KM;
	if (mammatus_cover > 0.0 || mammatus_patch_count > 0) {
		return vec2(cloud_density(middle, drift), cloud_density(overhead, drift));
	}
	// Coarser footprints resolve broad occlusion without softening the nearest cloud folds.
	return vec2(ordinary_cloud_density(middle, drift, MID_CLOUD_LIGHT_LOD),
			ordinary_cloud_density(overhead, drift, FAR_CLOUD_LIGHT_LOD));
}

vec3 scatter_cloud(vec3 p, vec3 source, vec2 drift, float density, vec3 direct, vec3 ambient, vec3 phase) {
	float pendants = mammatus_front(p.xz) * (1.0 - smoothstep(2.75, 3.15, p.y + MAMMATUS_DESCENT_KM));
	if (pendants >= 0.995) { return shade_pendants(p, source, direct, ambient, phase, density); }
	vec3 shoulder = p + source * NEAR_CLOUD_LIGHT_KM;
	float nearby = erode_cloud_edge(shoulder, drift, cloud_density(shoulder, drift));
	vec2 distant = distant_cloud_light_density(p, source, drift);
	float optical_depth = 1.6 * density + 4.7 * nearby + 7.2 * distant.x + 10.2 * distant.y;
	float incident = cloud_multiple_scattering(optical_depth, phase) * cloud_powder(1.6 * density);
	float height = clamp(cloud_height(p.y), 0.0, 1.0);
	float sky_fill = 0.30 + 0.87 * height + 0.40 * exp(-2.8 * (density + distant.x));
	vec3 lit = ambient * sky_fill + direct * incident;
	if (pendants > 0.0) { lit = mix(lit, shade_pendants(p, source, direct, ambient, phase, density), pendants); }
	return lit;
}

vec3 solar_tint() {
	vec3 low_sun = mix_solar_palette(vec3(1.0, 0.57, 0.43), vec3(1.0, 0.47, 0.19), sunset_weight());
	vec3 sunlight = mix_solar_palette(vec3(1.0, 0.94, 0.84), low_sun, twilight());
	return mix(sunlight, vec3(1.0, 0.89, 0.69), squall_daylight(squall));
}

vec3 moon_direction() {
	return lunar_cycle_active ? lunar_direction : -solar_direction;
}

vec3 cloud_beam() {
	vec3 sun = solar_tint() * mix(1.48, 1.97, twilight());
	float sun_visible = smoothstep(-0.12, 0.07, solar_direction.y);
	float lunar_light = 1.0 - smoothstep(-0.30, -0.12, solar_direction.y);
	if (lunar_cycle_active) { lunar_light *= lunar_brightness * smoothstep(0.0, 0.05, lunar_direction.y); }
	vec3 beam = sun * sun_visible + vec3(0.054, 0.073, 0.099) * lunar_light;
	return beam * mix(1.0, 0.47, squall_daylight(squall)) * (1.0 - 0.51 * squall);
}

struct CloudLighting {
	vec3 source;
	vec3 direct;
	vec3 ambient;
	vec3 haze;
	vec3 phase;
};

CloudLighting cloud_lighting(vec3 ray) {
	vec3 source = solar_direction.y > -0.12 ? solar_direction : moon_direction();
	vec3 ambient = mix(vec3(0.009, 0.016, 0.031), vec3(0.16, 0.205, 0.30), sky_daylight());
	ambient += twilight() * vec3(0.07, 0.039, 0.074);
	ambient *= 1.0 - 0.50 * squall;
	float storm_day = squall_daylight(squall);
	ambient = mix(ambient, vec3(0.034, 0.052, 0.060), storm_day);
	// Air in front of a high cloud sees less of the sunlit horizon than air below the deck.
	float clear_light = (1.0 - squall) * (1.0 - anomaly) * max(sky_daylight(), twilight());
	vec3 haze = horizon_light(ray, squall, anomaly);
	float directional_haze = clear_light + storm_day;
	if (directional_haze > 0.0) { haze = mix(haze, maritime_atmosphere(ray, squall, anomaly), directional_haze); }
	haze *= mix(vec3(1.0), vec3(0.17, 0.23, 0.32), mammatus_cover * smoothstep(0.015, 0.22, ray.y));
	return CloudLighting(source, cloud_beam(), ambient, haze, cloud_phase_octaves(clamp(dot(ray, source), -1.0, 1.0)));
}

struct CloudBand {
	vec2 distances;
	vec2 step_limits;
	float target_step_km;
	float haze_per_km;
	float range_km;
	bool pendants;
};

float marine_haze_visibility(vec3 eye_km, vec3 ray, float distance_km) {
	// Only the part of the sightline inside the shallow mist obscures the cloud bank.
	vec2 mist = shell_roots(eye_km, ray, SEA_CURVATURE_RADIUS_KM, MARINE_HAZE_TOP_KM);
	float path_km = max(0.0, min(distance_km, mist.y) - max(0.0, mist.x));
	return 1.0 - smoothstep(0.0, MARINE_HAZE_VISIBILITY_KM, path_km);
}

vec4 cloud_sample_light(vec3 p, vec3 world_km, float distance_km, float step_km, float haze_per_km, CloudLighting light) {
	vec2 drift = cloud_drift_km();
	float density = erode_cloud_edge(p, drift, cloud_density(p, drift));
	if (density <= 0.0) { return vec4(0.0); }
	vec3 lit = scatter_cloud(p, light.source, drift, density, light.direct, light.ambient, light.phase);
	lit += discharge_scatter(world_km - lightning_cloud_km);
	float opacity = 1.0 - exp(-density * EXTINCTION_PER_KM * step_km);
	record_cloud_depth(distance_km, opacity, 0.0);
	if (!physical_atmosphere()) { lit = mix(light.haze, lit, exp(-distance_km * haze_per_km)); }
	return opacity * vec4(lit, 1.0);
}

float pendant_step_km(vec3 p, float distance_km, vec3 ray, float deck_step_km) {
	float cover = mammatus_front(p.xz);
	float far_view = smoothstep(POUCH_DETAIL_RANGE_KM.x, POUCH_DETAIL_RANGE_KM.y, distance_km);
	float step_km = mix(deck_step_km, mix(POUCH_SKIN_STEPS_KM.x, POUCH_SKIN_STEPS_KM.y, far_view), cover);
	if (cover >= 1.0) {
		// Allow for turbulent skin and lateral changes in floor height along grazing rays.
		float clear_km = mammatus_floor(p.xz) - p.y - POUCH_SKIN_KM - dot(POUCH_RELIEF_KM, vec2(0.5));
		float approach = max(ray.y, 0.0) + 3.5 * length(ray.xz) + 0.15;
		step_km = max(step_km, min(0.8, clear_km / approach));
	}
	return step_km;
}

vec4 march_pendants(vec3 eye, vec3 ray, CloudBand band, CloudLighting light) {
	vec4 layer = vec4(0.0);
	float along = band.distances.x;
	float deck_step_km = max(band.target_step_km, (band.distances.y - along) / band.step_limits.y);
	while (along < band.distances.y) {
		vec3 edge = cloud_sample_position(eye, ray, along, cloud_drift_km());
		float step_km = min(band.distances.y - along, pendant_step_km(edge, along, ray, deck_step_km));
		float midpoint = along + 0.5 * step_km;
		vec3 p = cloud_sample_position(eye, ray, midpoint, cloud_drift_km());
		layer += (1.0 - layer.a) * cloud_sample_light(p, eye + ray * midpoint, midpoint, step_km, band.haze_per_km, light);
		if (layer.a > 0.992) { break; }
		along += step_km;
	}
	return layer;
}

vec4 march_cloud_band(vec3 eye_km, vec3 ray, CloudBand band, float offset, CloudLighting light) {
#ifdef CLOUD_COMPUTE
	// At grazing angles, large shifts along each step make distant cloud edges shimmer between checkerboard phases.
	float far_weight = smoothstep(DECK_JITTER_FADE_KM.x, DECK_JITTER_FADE_KM.y, band.distances.x);
	offset = 0.5 + (offset - 0.5) * mix(1.0, FAR_DECK_JITTER_GAIN, far_weight);
#endif
	float span = band.distances.y - band.distances.x;
	int steps = int(clamp(ceil(span / band.target_step_km), band.step_limits.x, band.step_limits.y));
	float stretch = max(0.0, 1.0 - band.target_step_km * float(steps) / span);
	vec2 drift = cloud_drift_km();
	vec4 layer = vec4(0.0);
	for (int i = 0; i < steps; i++) {
		vec2 interval = cloud_step_interval(i, steps, span, stretch);
		float distance_km = band.distances.x + mix(interval.x, interval.y, offset);
		vec3 p = cloud_sample_position(eye_km, ray, distance_km, drift);
		layer += (1.0 - layer.a) * cloud_sample_light(p, eye_km + ray * distance_km, distance_km, interval.y - interval.x, band.haze_per_km, light);
		if (layer.a > 0.992) { break; }
	}
	return layer;
}

vec4 integrate_clouds(vec3 eye_km, vec3 ray, CloudBand band, float offset, CloudLighting light) {
	if (band.distances.y <= band.distances.x) { return vec4(0.0); }
	bool physical = physical_atmosphere();
	float mist = physical ? 1.0 : marine_haze_visibility(eye_km, ray, band.distances.x);
	if (mist <= 0.0) { return vec4(light.haze, 1.0); }
	vec4 layer;
	if (band.pendants) {
		layer = march_pendants(eye_km, ray, band, light);
	} else {
		layer = march_cloud_band(eye_km, ray, band, offset, light);
	}
	if (physical) {
		vec4 air = aerial_perspective(ray, band.distances.x);
		layer.rgb = layer.rgb * air.a + air.rgb * layer.a;
	} else {
		layer.rgb = mix(light.haze * layer.a, layer.rgb, mist);
	}
	return layer * cloud_range_visibility(band.distances.x, band.range_km);
}

vec4 composite_cloud_bands(vec3 eye, vec3 ray, CloudLighting light, CloudBand deck, CloudBand scud, float offset) {
	vec4 color = vec4(0.0);
	if (scud.distances.y > scud.distances.x && deck.distances.x < scud.distances.x && deck.distances.y > scud.distances.y) {
		// A grazing ray can leave the deck, cross the fragments, then re-enter the deck beyond them.
		CloudBand near_deck = deck;
		near_deck.distances.y = scud.distances.x;
		color = integrate_clouds(eye, ray, near_deck, offset, light);
		deck.distances.x = scud.distances.y;
	}
	CloudBand near_band = scud;
	CloudBand far_band = deck;
	if (deck.distances.x < scud.distances.x) {
		near_band = deck;
		far_band = scud;
	}
	color += (1.0 - color.a) * integrate_clouds(eye, ray, near_band, offset, light);
	if (color.a < 0.992) { color += (1.0 - color.a) * integrate_clouds(eye, ray, far_band, 1.0 - offset, light); }
	return color;
}

vec4 low_clouds(vec3 eye_km, vec3 ray, vec2 pixel, vec2 clip_km) {
	bool joined_scud;
	vec2 deck = deck_segment(eye_km, ray, joined_scud);
	vec2 scud = joined_scud ? vec2(0.0) : cloud_ray_segment(eye_km, ray, scud_heights_km(), SCUD_RANGE_KM);
	deck = vec2(max(deck.x, clip_km.x), min(deck.y, clip_km.y));
	scud = vec2(max(scud.x, clip_km.x), min(scud.y, clip_km.y));
	if (max(deck.y - deck.x, scud.y - scud.x) <= 0.0) { return vec4(0.0); }
	CloudLighting light = cloud_lighting(ray);
	float haze = mix(FAIR_HAZE_PER_KM, STORM_HAZE_PER_KM, squall);
	float noise = fract(52.9829189 * fract(dot(floor(pixel), vec2(0.06711056, 0.00583715))));
	float offset = mix(0.18, 0.82, noise);
#ifdef CLOUD_COMPUTE
	offset = mix(0.08, 0.92, cloud_jitter);
#endif
	CloudBand cumulus = CloudBand(deck, CUMULUS_STEP_LIMITS, CUMULUS_STEP_KM, haze, CLOUD_RANGE_KM, joined_scud);
	CloudBand fragments = CloudBand(scud, SCUD_STEP_LIMITS, SCUD_STEP_KM, haze + SCUD_HAZE_PER_KM, SCUD_RANGE_KM, false);
	return composite_cloud_bands(eye_km, ray, light, cumulus, fragments, offset);
}

vec3 cell_normal(vec3 p) {
	const float relief = 0.19;
	vec2 d = vec2(relief, -relief);
	vec3 grad = d.xyy * cell_distance(p + d.xyy) + d.yyx * cell_distance(p + d.yyx)
		+ d.yxy * cell_distance(p + d.yxy) + d.xxx * cell_distance(p + d.xxx);
	return grad / max(length(grad), 0.001);
}

vec3 supercell_radiance(vec3 p, vec3 n, vec3 ray, CloudLighting light, float distance_km) {
	// The view marcher returns a point inside the visible skin. Start the light rays at its surface.
	vec3 skin = p + 0.25 * n;
	vec3 sun = cell_frame(light.source);
	float optical_depth = incoming_optical_depth(skin, sun);
	float beam = exp(-optical_depth);
	float sky = incoming_light(skin, normalize(vec3(n.x + 0.16, 0.73, n.z + 0.08)));
	vec2 side = 0.85 * n.xz - 0.55 * sun.xz + vec2(-0.14, 0.11);
	float horizon = incoming_light(skin, normalize(vec3(side.x, 0.07, side.y)));
	float incidence = clamp(0.48 + 0.52 * dot(n, sun), 0.0, 1.0);
	float forward = pow(max(dot(cell_frame(ray), sun), 0.0), 5.0);
	// Secondary scattering loses contrast more slowly than the unscattered beam.
	vec3 diffuse = light.ambient * (0.19 + 0.98 * sqrt(sky) + 0.51 * sqrt(horizon));
	diffuse += light.haze * (0.025 + 0.08 * horizon) * max(-n.y, 0.0);
	vec3 lit = diffuse + light.direct * cloud_multiple_scattering(optical_depth, light.phase)
			* (0.28 + incidence * (0.50 + 0.13 * forward)) * cloud_powder(1.0 - beam);
	vec3 air = mix(light.ambient * 0.72, light.haze, 0.5 * (sqrt(beam) + sqrt(sky)));
	return physical_atmosphere() ? lit : mix(air, lit, exp(-0.007 * distance_km));
}

vec3 paint_cell(vec3 p, vec3 ray, float distance_km, vec3 scatter) {
	vec3 n = cell_normal(p);
	CloudLighting light = cloud_lighting(ray);
	if (!compact_cell) {
		return supercell_radiance(p, n, ray, light, distance_km) + scatter * exp(-0.007 * distance_km);
	}
	vec3 sun = cell_frame(light.source);
	float diffuse = smoothstep(-0.32, 0.82, dot(n, sun));
	float open_sky = smoothstep(-1.4, 1.3, cell_distance(p + 2.3 * sun));
	float crown = smoothstep(1.5, 12.0, p.y);
	float sky_view = smoothstep(-0.95, 0.70, n.y);
	vec3 shade = light.ambient * mix(vec3(0.41, 0.40, 0.55), vec3(1.16, 1.14, 1.20), crown)
			* (0.54 + 0.46 * sky_view);
	float rim = pow(1.0 - abs(dot(n, cell_frame(ray))), 2.5);
	vec3 lit = shade + light.direct * (0.035 + 0.85 * diffuse + 0.16 * rim) * cloud_multiple_scattering(-log(max(open_sky, 0.0001)), light.phase);
	lit = mix(light.haze * vec3(0.35, 0.42, 0.51), lit, smoothstep(0.95, 1.38, p.y));
	lit += scatter;
	float haze = exp(-distance_km * mix(0.011, 0.029, squall));
	return physical_atmosphere() ? lit : mix(light.haze, lit, haze);
}

vec3 shaft_light(vec3 p, vec3 ray, float opacity) {
	CloudLighting light = cloud_lighting(ray);
	vec2 q = slant_to_core(p - RAIN_CORE_KM, core_tilt()).xz;
	float streak = textureLod(vapor, q * vec2(0.96, 0.41) + cloud_clock * vec2(0.00035, -0.00017), 0.0).r;
	float veil = smoothstep(0.17, 0.72, streak) * smoothstep(0.26, 1.0, length(q));
	float beam = incoming_light(p, cell_frame(light.source));
	float through = (0.22 + 0.35 * veil + 0.43 * (1.0 - opacity)) * (0.38 + 0.62 * rain_forward_lobe(ray, light.source));
	return light.ambient * (0.63 + 0.30 * veil) + 0.12 * light.haze + light.direct * (0.10 + through) * sqrt(beam)
			+ discharge_scatter(p - cell_eye(lightning_cloud_km)) * 0.43;
}

vec3 weather_air_path(vec3 radiance, vec3 ray, float distance_km) {
	return physical_atmosphere() ? receive_aerial_perspective(radiance, ray, distance_km) : radiance;
}

vec4 maritime_clouds(vec3 eye, vec3 ray, vec2 pixel, float limit_km) {
	vec3 origin = cell_eye(eye), heading = cell_frame(ray);
	vec3 flash;
	vec2 hit = trace_cell_volume(origin, heading, limit_km, flash);
	float cloud_at = hit.y > 0.001 ? hit.x : limit_km;
	vec2 rain = core_rain(origin, heading, cloud_at);
	vec4 color = vec4(0.0);
	float start = 0.0;
	if (rain.y > 0.001) {
		color = low_clouds(eye, ray, pixel, vec2(0.0, rain.x));
		record_cloud_depth(rain.x, (1.0 - color.a) * rain.y, 1.0);
		vec3 shaft = shaft_light(origin + heading * rain.x, ray, rain.y);
		color += (1.0 - color.a) * rain.y * vec4(weather_air_path(shaft, ray, rain.x), 1.0);
		start = rain.x;
	}
	if (color.a < 0.992) { color += (1.0 - color.a) * low_clouds(eye, ray, pixel, vec2(start, cloud_at)); }
	if (hit.y <= 0.001 || color.a >= 0.992) { return color; }
	record_cloud_depth(hit.x, (1.0 - color.a) * hit.y, 1.0);
	float volume_opacity = hit.y / (storm_cell.z * (1.0 - anomaly));
	vec3 cell = paint_cell(origin + heading * hit.x, ray, hit.x, flash / max(volume_opacity, 0.00001));
	color += (1.0 - color.a) * hit.y * vec4(weather_air_path(cell, ray, hit.x), 1.0);
	if (color.a < 0.992) {
		color += (1.0 - color.a) * low_clouds(eye, ray, pixel, vec2(hit.x, min(limit_km, CLOUD_RANGE_KM)));
	}
	return color;
}

float rain_shaft(vec3 eye_km, vec3 ray, float distance_km) {
	vec3 point = cloud_sample_position(eye_km, ray, distance_km, cloud_drift_km());
	float height = point.y;
	if (height >= 1.55) { return 0.0; }
	float source_height = SQUALL_BASE_KM + 0.47;
	vec2 falling = point.xz - rain_slope * max(source_height - height, 0.0);
	float overhead = cumulus_density(vec3(falling.x, source_height, falling.y), CLOUD_SHAPE_BASE_LOD);
	return smoothstep(0.04, 0.33, overhead) * (1.0 - smoothstep(0.42, 1.55, height));
}

vec4 storm_curtain(vec3 eye_km, vec3 ray, float limit_km) {
	if (squall <= 0.0 || ray.y <= 0.0 || ray.y > 0.16) { return vec4(0.0); }
	float near_rain = limit_km > 10.0 ? 0.47 * rain_shaft(eye_km, ray, 10.0) : 0.0;
	float far_rain = limit_km > 23.0 ? 0.29 * rain_shaft(eye_km, ray, 23.0) : 0.0;
	float rain = near_rain + far_rain;
	float opacity = squall * rain * smoothstep(0.0, 0.016, ray.y);
	if (opacity <= 0.0) { return vec4(0.0); }
	vec3 color = horizon_light(ray, squall, anomaly) * vec3(0.54, 0.62, 0.70);
	const vec3 silver = vec3(1.0, 0.9, 0.77);
	color += silver * atmosphere_rain_directionality * rain_forward_lobe(ray, solar_direction) * squall_daylight(squall);
	float front = near_rain > 0.001 ? 10.0 : 23.0;
	record_cloud_depth(front, opacity, 0.0);
	return vec4(weather_air_path(color, ray, front) * opacity, opacity);
}

float cirrus_veil(vec3 eye_km, vec3 ray) {
	if (ray.y <= 0.025) { return 0.0; }
	vec2 shell = shell_roots(eye_km, ray, CLOUD_CURVATURE_RADIUS_KM, CIRRUS_ALTITUDE_KM);
	if (shell.y <= 0.0) { return 0.0; }
	float distance_km = shell.x > 0.0 ? shell.x : shell.y;
	if (distance_km >= CLOUD_RANGE_KM) { return 0.0; }
	vec2 high = eye_km.xz + ray.xz * distance_km;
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

vec3 celestial_light(vec3 ray, vec3 sun_color, float disks) {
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
	return sunlight + above_sea * moonlight;
}

vec3 clear_sky(vec3 eye_km, vec3 ray, float disks) {
	float day = sky_daylight();
	vec3 sun_color = solar_tint();
	vec3 air = maritime_atmosphere(ray, squall, anomaly) + celestial_light(ray, sun_color, disks);
	float darkness = 1.0 - smoothstep(-0.28, -0.095, solar_direction.y);
	if (darkness * disks > 0.0) {
		air += vec3(0.53, 0.65, 0.82) * night_stars(ray) * darkness * smoothstep(0.07, 0.40, ray.y);
	}
	float veil = cirrus_veil(eye_km, ray) * (0.12 - 0.065 * squall);
	vec3 ice = mix(vec3(0.033, 0.047, 0.072), vec3(0.79, 0.84, 0.88), day);
	ice += sun_color * twilight() * max(dot(ray, solar_direction), 0.0) * 0.45;
	if (physical_atmosphere()) { return mix(air, ice, veil); }
	float mist = marine_haze_visibility(eye_km, ray, CLOUD_RANGE_KM);
	return mix(horizon_light(ray, squall, anomaly), mix(air, ice, veil), mist);
}

vec4 sky_cloud_layers(vec3 eye_km, vec3 ray, vec2 pixel, float limit_km) {
	vec4 clouds = maritime_clouds(eye_km, ray, pixel, limit_km);
	vec4 curtain = storm_curtain(eye_km, ray, limit_km);
	return curtain + clouds * (1.0 - curtain.a);
}

vec4 sky_cloud_layers(vec3 eye_km, vec3 ray, vec2 pixel) {
	return sky_cloud_layers(eye_km, ray, pixel, STORM_RAIN_RANGE_KM);
}
