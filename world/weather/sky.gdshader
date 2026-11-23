shader_type sky;
render_mode use_half_res_pass;

#include "res://world/weather/horizon_light.gdshaderinc"

uniform float lightning = 0.0;

const float CIRRUS_ALTITUDE_KM = 8.0;
const float FAIR_HAZE_PER_KM = 0.033;
const float STORM_HAZE_PER_KM = 0.070;
const float SCUD_HAZE_PER_KM = 0.105;
const float SUN_RADIUS_RAD = 0.00465;
const float MOON_RADIUS_RAD = 0.00452;

#include "res://world/weather/maritime_cloud_density.gdshaderinc"
#include "res://world/weather/supercell.gdshaderinc"

vec3 shade_pendants(vec3 p, vec3 ray, vec3 source, vec3 direct, vec3 ambient) {
	vec3 field = textureLod(pouch_field, p.xz / POUCH_TILE_KM, 0.0).rgb;
	const vec2 dx = vec2(0.042, 0.0);
	float sx = mammatus_floor(p.xz + dx) - mammatus_floor(p.xz - dx);
	float sz = mammatus_floor(p.xz + dx.yx) - mammatus_floor(p.xz - dx.yx);
	vec2 wisps = textureLod(billows, vec3(p.x, field.r - cloud_clock * 0.003, p.z) * 0.64, 0.0).rg - 0.5;
	vec3 n = normalize(vec3(sx + 0.030 * wisps.x, -2.0 * dx.x, sz + 0.030 * wisps.y));
	// Grazing light picks out the hanging tips; thin folds scatter cooler skylight.
	vec3 grazing = normalize(vec3(source.x, -0.52, source.z));
	float facing = dot(n, grazing);
	float tip = smoothstep(0.26, 0.89, field.g + 0.15 * (field.b - 0.5));
	float crescent = smoothstep(0.42, 0.93, facing) * (0.11 + 0.89 * tip);
	float rim = pow(1.0 - clamp(dot(n, -ray), 0.0, 1.0), 3.0);
	float silver = rim * smoothstep(-0.60, 0.80, dot(n, source)) * (1.0 - 0.56 * tip);
	vec3 core = ambient * vec3(0.042, 0.066, 0.12) * (0.35 + 1.25 * field.b);
	float penumbra = smoothstep(-0.84, 0.72, facing + 0.19 * wisps.x);
	vec3 cool = ambient * vec3(1.40, 1.90, 2.30) * (silver + 0.16 * penumbra * penumbra);
	vec3 gold = mix(vec3(0.74, 0.86, 1.0), vec3(0.90, 0.57, 0.29), sky_daylight());
	return core + cool + direct * gold * crescent + lightning * vec3(0.37, 0.48, 0.71);
}

vec3 scatter_cloud(vec3 p, vec3 ray, vec3 source, vec2 drift, float density, vec3 direct, vec3 ambient) {
	float pendants = mammatus_cover > 0.0 ? mammatus_front(p.xz) * (1.0 - smoothstep(2.75, 3.15, p.y + MAMMATUS_DESCENT_KM)) : 0.0;
	if (pendants >= 0.995) { return shade_pendants(p, ray, source, direct, ambient); }
	float nearby = cloud_density(p + source * 0.23, drift);
	float overhead = cloud_density(p + source * 1.08, drift);
	float optical_depth = 2.5 * density + 10.0 * nearby + 12.0 * overhead;
	float incident = 0.79 * exp(-optical_depth) + 0.21 * exp(-0.22 * optical_depth);
	float height = clamp(cloud_height(p.y), 0.0, 1.0);
	float sky_fill = 0.46 + 0.87 * height + 0.26 * exp(-3.5 * density);
	vec3 lit = ambient * sky_fill + direct * incident;
	if (pendants > 0.0) { lit = mix(lit, shade_pendants(p, ray, source, direct, ambient), pendants); }
	return lit;
}

vec3 cloud_beam(float facing) {
	float dusk = twilight();
	vec3 sun = mix(vec3(1.46, 1.39, 1.23), vec3(1.98, 0.87, 0.42), dusk);
	float sun_visible = smoothstep(-0.12, 0.07, solar_direction.y);
	vec3 beam = sun * sun_visible + vec3(0.054, 0.073, 0.099) * (1.0 - smoothstep(-0.30, -0.12, solar_direction.y));
	return beam * (0.79 + 1.75 * pow(max(facing, 0.0), 12.0)) * (1.0 - 0.51 * squall);
}

struct CloudLighting {
	vec3 source;
	vec3 direct;
	vec3 ambient;
	vec3 haze;
};

CloudLighting cloud_lighting(vec3 ray) {
	vec3 source = solar_direction.y > -0.12 ? solar_direction : -solar_direction;
	vec3 ambient = mix(vec3(0.009, 0.016, 0.031), vec3(0.16, 0.205, 0.30), sky_daylight());
	ambient += twilight() * vec3(0.07, 0.039, 0.074);
	ambient = ambient * (1.0 - 0.50 * squall) + vec3(0.83, 0.96, 1.20) * lightning;
	vec3 haze = horizon_light(ray, squall, anomaly);
	haze *= mix(vec3(1.0), vec3(0.17, 0.23, 0.32), mammatus_cover * smoothstep(0.015, 0.22, ray.y));
	return CloudLighting(source, cloud_beam(dot(ray, source)), ambient, haze);
}

struct CloudBand {
	vec2 distances;
	vec2 step_limits;
	float target_step_km;
	float haze_per_km;
	float range_km;
};

vec4 integrate_clouds(vec3 eye_km, vec3 ray, CloudBand band, float offset, CloudLighting light) {
	float span = band.distances.y - band.distances.x;
	if (span <= 0.0) { return vec4(0.0); }
	int steps = int(clamp(ceil(span / band.target_step_km), band.step_limits.x, band.step_limits.y));
	float stretch = max(0.0, 1.0 - band.target_step_km * float(steps) / span);
	vec2 drift = cloud_drift_km();
	vec4 layer = vec4(0.0);
	for (int i = 0; i < steps; i++) {
		vec2 interval = cloud_step_interval(i, steps, span, stretch);
		float distance_km = band.distances.x + mix(interval.x, interval.y, offset);
		float step_km = interval.y - interval.x;
		vec3 p = cloud_sample_position(eye_km, ray, distance_km, drift);
		float density = erode_cloud_edge(p, drift, cloud_density(p, drift));
		if (density <= 0.0) { continue; }
		float visibility = exp(-distance_km * band.haze_per_km);
		vec3 lit = scatter_cloud(p, ray, light.source, drift, density, light.direct, light.ambient);
		float opacity = 1.0 - exp(-density * EXTINCTION_PER_KM * step_km);
		layer += vec4(mix(light.haze, lit, visibility), 1.0) * (opacity * (1.0 - layer.a));
		if (layer.a > 0.992) { break; }
	}
	return layer * (1.0 - smoothstep(0.75 * band.range_km, band.range_km, band.distances.x));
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
	vec2 deck = cloud_ray_segment(eye_km, ray, deck_heights_km());
	vec2 scud = mammatus_cover > 0.0 ? vec2(0.0) : cloud_ray_segment(eye_km, ray, scud_heights_km());
	scud.y = min(scud.y, SCUD_RANGE_KM);
	deck = vec2(max(deck.x, clip_km.x), min(deck.y, clip_km.y));
	scud = vec2(max(scud.x, clip_km.x), min(scud.y, clip_km.y));
	if (max(deck.y - deck.x, scud.y - scud.x) <= 0.0) { return vec4(0.0); }
	CloudLighting light = cloud_lighting(ray);
	float haze = mix(FAIR_HAZE_PER_KM, STORM_HAZE_PER_KM, squall);
	float noise = fract(52.9829189 * fract(dot(floor(pixel), vec2(0.06711056, 0.00583715))));
	float offset = mix(0.18, 0.82, noise);
	CloudBand cumulus = CloudBand(deck, CUMULUS_STEP_LIMITS, CUMULUS_STEP_KM, haze, CLOUD_RANGE_KM);
	CloudBand fragments = CloudBand(scud, SCUD_STEP_LIMITS, SCUD_STEP_KM, haze + SCUD_HAZE_PER_KM, SCUD_RANGE_KM);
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
	float beam = incoming_light(skin, sun);
	float sky = incoming_light(skin, normalize(vec3(n.x + 0.16, 0.73, n.z + 0.08)));
	vec2 side = 0.85 * n.xz - 0.55 * sun.xz + vec2(-0.14, 0.11);
	float horizon = incoming_light(skin, normalize(vec3(side.x, 0.07, side.y)));
	float incidence = clamp(0.48 + 0.52 * dot(n, sun), 0.0, 1.0);
	float forward = pow(max(dot(cell_frame(ray), sun), 0.0), 5.0);
	// Secondary scattering loses contrast more slowly than the unscattered beam.
	vec3 diffuse = light.ambient * (0.19 + 0.98 * sqrt(sky) + 0.51 * sqrt(horizon));
	diffuse += light.haze * (0.025 + 0.08 * horizon) * max(-n.y, 0.0);
	vec3 lit = diffuse + light.direct * (beam * incidence * (0.55 + 0.14 * forward) + 0.22 * pow(beam, 0.32));
	vec3 air = mix(light.ambient * 0.72, light.haze, 0.5 * (sqrt(beam) + sqrt(sky)));
	return mix(air, lit, exp(-0.007 * distance_km));
}

vec3 paint_cell(vec3 p, vec3 ray, float distance_km) {
	vec3 n = cell_normal(p);
	CloudLighting light = cloud_lighting(ray);
	if (!compact_cell) {
		return supercell_radiance(p, n, ray, light, distance_km);
	}
	vec3 sun = cell_frame(light.source);
	float diffuse = smoothstep(-0.32, 0.82, dot(n, sun));
	float open_sky = smoothstep(-1.4, 1.3, cell_distance(p + 2.3 * sun));
	float crown = smoothstep(1.5, 12.0, p.y);
	float sky_view = smoothstep(-0.95, 0.70, n.y);
	vec3 shade = light.ambient * mix(vec3(0.41, 0.40, 0.55), vec3(1.16, 1.14, 1.20), crown)
			* (0.54 + 0.46 * sky_view);
	float rim = pow(1.0 - abs(dot(n, cell_frame(ray))), 2.5);
	vec3 lit = shade + light.direct * (0.035 + 0.85 * diffuse + 0.16 * rim) * (0.10 + 0.90 * open_sky);
	float flash = exp(-19.0 * abs(mod(cloud_clock, 15.7) - 8.1))
			+ 0.58 * exp(-24.0 * abs(mod(cloud_clock, 15.7) - 8.43));
	lit = mix(light.haze * vec3(0.35, 0.42, 0.51), lit, smoothstep(0.95, 1.38, p.y));
	lit += vec3(0.97, 1.07, 1.38) * flash * exp(-0.33 * length(p - vec3(0.3, 2.9, 0.1)));
	float haze = exp(-distance_km * mix(0.011, 0.029, squall));
	return mix(light.haze, lit, haze);
}

vec3 shaft_light(vec3 p, vec3 ray, float opacity) {
	CloudLighting light = cloud_lighting(ray);
	vec2 q = slant_to_core(p - RAIN_CORE_KM, core_tilt()).xz;
	float streak = textureLod(vapor, q * vec2(0.96, 0.41) + cloud_clock * vec2(0.00035, -0.00017), 0.0).r;
	float veil = smoothstep(0.17, 0.72, streak) * smoothstep(0.26, 1.0, length(q));
	float beam = incoming_light(p, cell_frame(light.source));
	float through = (0.22 + 0.35 * veil + 0.43 * (1.0 - opacity)) * (0.38 + 0.62 * pow(max(0.0, dot(ray, light.source)), 3.0));
	return light.ambient * (0.63 + 0.30 * veil) + 0.12 * light.haze + light.direct * (0.10 + through) * sqrt(beam);
}

vec4 maritime_clouds(vec3 eye, vec3 ray, vec2 pixel) {
	vec3 origin = cell_eye(eye), heading = cell_frame(ray);
	vec2 hit = trace_cell(origin, heading);
	float cloud_at = hit.y > 0.001 ? hit.x : CLOUD_RANGE_KM;
	vec2 rain = core_rain(origin, heading, cloud_at);
	vec4 color = vec4(0.0);
	float start = 0.0;
	if (rain.y > 0.001) {
		color = low_clouds(eye, ray, pixel, vec2(0.0, rain.x));
		color += (1.0 - color.a) * rain.y * vec4(shaft_light(origin + heading * rain.x, ray, rain.y), 1.0);
		start = rain.x;
	}
	if (color.a < 0.992) { color += (1.0 - color.a) * low_clouds(eye, ray, pixel, vec2(start, cloud_at)); }
	if (hit.y <= 0.001 || color.a >= 0.992) { return color; }
	color += (1.0 - color.a) * hit.y * vec4(paint_cell(origin + heading * hit.x, ray, hit.x), 1.0);
	if (color.a < 0.992) {
		color += (1.0 - color.a) * low_clouds(eye, ray, pixel, vec2(hit.x, CLOUD_RANGE_KM));
	}
	return color;
}

float rain_shaft(vec3 eye_km, vec3 ray, float distance_km) {
	vec3 point = cloud_sample_position(eye_km, ray, distance_km, cloud_drift_km());
	float height = point.y;
	float source_height = SQUALL_BASE_KM + 0.47;
	vec2 falling = point.xz - rain_slope * max(source_height - height, 0.0);
	float overhead = cumulus_density(vec3(falling.x, source_height, falling.y));
	return smoothstep(0.04, 0.33, overhead) * (1.0 - smoothstep(0.42, 1.55, height));
}

vec4 storm_curtain(vec3 eye_km, vec3 ray) {
	if (squall <= 0.0 || ray.y <= 0.0 || ray.y > 0.16) { return vec4(0.0); }
	float rain = 0.47 * rain_shaft(eye_km, ray, 10.0) + 0.29 * rain_shaft(eye_km, ray, 23.0);
	float opacity = squall * rain * smoothstep(0.0, 0.016, ray.y);
	vec3 color = horizon_light(ray, squall, anomaly) * vec3(0.54, 0.62, 0.70);
	return vec4(color * opacity, opacity);
}

float cirrus_veil(vec3 eye_km, vec3 ray) {
	if (ray.y <= 0.025) { return 0.0; }
	vec2 shell = cloud_shell_roots(eye_km, ray, CIRRUS_ALTITUDE_KM);
	if (shell.y <= 0.0) { return 0.0; }
	vec2 high = eye_km.xz + ray.xz * (shell.x > 0.0 ? shell.x : shell.y);
	high -= cirrus_drift;
	vec2 uv = vec2(dot(high, vec2(0.89, 0.45)), dot(high, vec2(-0.45, 0.89)));
	float flow = textureLod(vapor, uv * 0.012 + 0.27, 0.0).r;
	uv.y += (flow - 0.5) * 1.7 + 0.52 * sin(uv.x * 0.26);
	float fibers = textureLod(vapor, uv * vec2(0.038, 0.11), 0.0).r;
	float filaments = textureLod(vapor, uv * vec2(0.08, 0.32) + flow * 0.10, 0.0).r;
	return smoothstep(0.44, 0.74, flow) * smoothstep(0.33, 0.75, fibers * 0.75 + filaments * 0.25) * smoothstep(0.025, 0.17, ray.y);
}

float night_stars(vec3 ray) {
	vec3 cell = ray * 184.0;
	vec3 seed = fract(floor(cell) * vec3(0.1031, 0.1030, 0.0973));
	seed += dot(seed, seed.yxz + 33.33);
	vec3 star = fract((seed.xxy + seed.yzz) * seed.zyx);
	float radius = length(fract(cell) - (0.22 + 0.56 * star));
	return (1.0 - smoothstep(0.035, 0.21, radius)) * smoothstep(0.87, 0.98, star.z);
}

vec3 celestial_light(vec3 ray, vec3 sun_color) {
	float sun_angle = length(ray - solar_direction);
	float moon_angle = length(ray + solar_direction);
	float above_sea = smoothstep(-0.004, 0.012, ray.y);
	float aureole = exp(-sun_angle * 12.0) * 0.50 + exp(-sun_angle * 2.6) * 0.10;
	float sun = 1.0 - smoothstep(0.78 * SUN_RADIUS_RAD, 1.12 * SUN_RADIUS_RAD, sun_angle);
	float moon = 1.0 - smoothstep(0.78 * MOON_RADIUS_RAD, 1.12 * MOON_RADIUS_RAD, moon_angle);
	vec3 sunlight = sun_color * (8.0 * sun + sky_daylight() * aureole);
	vec3 moonlight = vec3(0.70, 0.82, 1.0) * (1.1 * moon + 0.048 * exp(-moon_angle * 11.0));
	return above_sea * (sunlight + moonlight);
}

vec3 clear_sky(vec3 eye_km, vec3 ray) {
	float day = sky_daylight();
	vec3 sun_color = mix(vec3(1.0, 0.90, 0.73), vec3(1.0, 0.49, 0.21), twilight());
	vec3 air = maritime_atmosphere(ray, squall, anomaly) + celestial_light(ray, sun_color);
	float darkness = 1.0 - smoothstep(-0.28, -0.095, solar_direction.y);
	if (darkness > 0.0) {
		air += vec3(0.53, 0.65, 0.82) * night_stars(ray) * darkness * smoothstep(0.07, 0.40, ray.y);
	}
	float veil = cirrus_veil(eye_km, ray) * (0.12 - 0.065 * squall);
	vec3 ice = mix(vec3(0.033, 0.047, 0.072), vec3(0.79, 0.84, 0.88), day);
	ice += sun_color * twilight() * max(dot(ray, solar_direction), 0.0) * 0.45;
	return mix(air, ice, veil);
}

void sky() {
	vec3 eye_km = POSITION * KM_PER_METRE;
	if (AT_HALF_RES_PASS) {
		vec4 clouds = maritime_clouds(eye_km, EYEDIR, FRAGCOORD.xy);
		vec4 curtain = storm_curtain(eye_km, EYEDIR);
		clouds = curtain + clouds * (1.0 - curtain.a);
		COLOR = clouds.rgb;
		ALPHA = clouds.a;
	} else {
		COLOR = HALF_RES_COLOR.rgb + clear_sky(eye_km, EYEDIR) * (1.0 - HALF_RES_COLOR.a);
	}
}
