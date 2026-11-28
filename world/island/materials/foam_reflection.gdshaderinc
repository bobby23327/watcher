#include "res://world/weather/fft_sampling.gdshaderinc"
#include "res://world/weather/wave_particles.gdshaderinc"
#include "res://world/weather/foam_transport_sampling.gdshaderinc"
#include "res://world/weather/shore_impact/rock_waterline.gdshaderinc"

uniform float offshore_rise_m;
uniform float u_TideLevel;
uniform float orbital_steepness;
uniform vec3 sea_sky_fill;
uniform vec4 sea_scatter_irradiance;
uniform mat4 foam_world_from_coast = mat4(1.0);
uniform sampler2D wind_sea_detail : repeat_enable, filter_linear_mipmap;

const float FOAM_REFLECTION_REACH_M = 9.0;
const float MIN_DESCENT = 0.065;
const vec3 FOAM_SCATTER_COLOR = vec3(0.91, 0.95, 0.98);

vec3 reflection_orbit(vec2 p, vec2 gains, float blend) {
	vec2 swell_uv = fft_tile_uv(p, FFT_DOMAIN_M.x, 0.0);
	vec2 chop_uv = fft_tile_uv(p, FFT_DOMAIN_M.y, FFT_TILE_ROWS);
	vec3 wave = cross_sea_displacement(p) + gains.x * fft_interpolated_field(swell_uv, blend) + gains.y * fft_interpolated_field(chop_uv, blend);
	return special_sea_orbit(p, coastal_wet_clock, wave);
}

float reflected_water_height(vec2 p) {
	vec2 uv = (p - swell_shelter_domain.xy) * swell_shelter_domain.zw;
	vec2 gains = fft_sea_gains;
	if (swell_shelter_domain.z > 0.0 && all(equal(uv, clamp(uv, vec2(0), vec2(1)))))
		gains.x *= swell_transmission(uv);
	float blend = clamp((coastal_wet_clock - fft_sea_times.x) / max(fft_sea_times.y - fft_sea_times.x, 0.0001), 0.0, 1.0);
	vec2 parcel = p - orbital_steepness * reflection_orbit(p, gains, blend).xz;
	float wave = reflection_orbit(parcel, gains, blend).y + particle_wave_surface(p, coastal_wet_clock).x;
	return u_TideLevel + coastal_bed_sample(p).b * offshore_rise_m + wave;
}

float water_intersection(vec3 origin, vec3 ray, float impact_height) {
	float seed = clamp((impact_height - origin.y) / ray.y, 0.0, FOAM_REFLECTION_REACH_M);
	float height = reflected_water_height(origin.xz + seed * ray.xz);
	float distance_m = (height - origin.y) / ray.y;
	if (abs(distance_m - seed) <= 0.35) return distance_m;
	// Correct against the displaced wave, including when the original impact crest has already passed.
	float second = clamp(distance_m, 0.0, FOAM_REFLECTION_REACH_M);
	float residual = origin.y + second * ray.y - reflected_water_height(origin.xz + second * ray.xz);
	float first_residual = origin.y + seed * ray.y - height;
	float interval = first_residual - residual;
	if (abs(interval) < 0.025) return abs(residual) < 0.12 ? second : -1.0;
	return seed + (second - seed) * first_residual / interval;
}

float visible_reflected_water(vec3 origin, vec3 ray, float distance_m) {
	if (distance_m <= 0.0 || distance_m >= FOAM_REFLECTION_REACH_M) return 0.0;
	float visibility = 1.0;
	// The first terrain texel contains the reflecting wall itself. Test terrain strictly in front of it.
	float spacing = sounding_spacing_m();
	for (float t = 1.5 * spacing; t < distance_m; t += spacing) {
		vec3 sample_point = origin + ray * t;
		visibility = min(visibility, smoothstep(-0.09, 0.14, sample_point.y - coastal_bed_sample(sample_point.xz).a));
		if (visibility <= 0.0) return 0.0;
	}
	vec3 water = origin + ray * distance_m;
	return visibility * smoothstep(0.0, 0.18, water.y - coastal_bed_sample(water.xz).a);
}

float local_foam_coverage(vec2 p, CoastContact hit, float cone_m, float water_y) {
	vec3 history = foam_history_at(p);
	vec2 uv = abs(foam_field_uv(p) - 0.5);
	float edge = 1.0 - smoothstep(FOAM_HISTORY_EDGE_UV.x, FOAM_HISTORY_EDGE_UV.y, max(uv.x, uv.y));
	float near_strike = edge * (hit.isolated_rock ? islet_breaker(hit, shore_wave_heading, 0.0) : coast_foam_supply(hit));
	float mass = max(near_strike, dot(history, vec3(0.58, 0.20, 1.0)));
	float wall = rock_section(p, water_y).x;
	float toe = (1.0 - smoothstep(0.15, 0.95, wall)) * smoothstep(-0.25, -0.05, wall);
	mass = max(mass, rock_lap_activity * toe * (0.5 + 0.35 * rock_breath(rock_phase(p), coastal_wet_clock)));
	const float WEB_UV_PER_M = 0.23;
	float lod = log2(max(1.0, cone_m * WEB_UV_PER_M * float(textureSize(wind_sea_detail, 0).x)));
	float lace = textureLod(wind_sea_detail, p * WEB_UV_PER_M, lod).b;
	return smoothstep(0.045, 0.78, mass) * mix(0.28, 1.0, lace);
}

vec4 reflected_froth_radiance(float sun_visibility, float weight, vec2 world_xz) {
	float sunlight = max(0.0, solar_direction.y) * sun_visibility * island_solar_gain;
	float local_fill = wall_sky_transmission(world_xz * 0.001) / cloud_wall_light_carriers.z;
	return vec4(FOAM_SCATTER_COLOR * (sea_sky_fill * local_fill + sea_scatter_irradiance.rgb * (sunlight / PI)), weight);
}

vec4 reflected_toe(vec3 ray, vec2 outward, float water_y, float wet, float sun_visibility) {
	float normal_ray = dot(ray.xz, outward);
	if (wet <= 0.0 || ray.y >= -MIN_DESCENT || normal_ray <= 0.02) return vec4(0.0);
	float distance_m = (water_y - wet_coast_point.y) / ray.y;
	if (distance_m <= 0.0 || distance_m > 2.2) return vec4(0.0);
	vec3 surface = wet_coast_point + ray * distance_m;
	float d = rock_section(surface.xz, water_y).x;
	float band = smoothstep(-0.06, 0.06, d) * (1.0 - smoothstep(0.20, 1.0, d));
	if (band <= 0.0) return vec4(0.0);
	float web = textureLod(wind_sea_detail, surface.xz * 0.37, 0.0).b;
	float weight = wet * band * smoothstep(0.02, 0.50, normal_ray) * (0.28 + 0.50 * web);
	// Toe and receiver share the cloud shadow over this sub-two-metre reflection.
	vec2 world_xz = (foam_world_from_coast * vec4(surface, 1.0)).xz;
	return reflected_froth_radiance(sun_visibility, weight, world_xz);
}

vec4 foam_in_rock(CoastContact hit, vec3 ray, float roughness, float wetness) {
	if (wetness <= 0.001 || ray.y >= -MIN_DESCENT || roughness >= 0.36) return vec4(0.0);
	vec3 coast_normal = normalize(mat3(wet_coast_from_world) * rain_face);
	float exposure = smoothstep(0.02, 0.48, dot(coast_normal.xz, hit.outward));
	exposure *= smoothstep(0.02, 0.45, dot(ray.xz, hit.outward)) * (1.0 - smoothstep(0.12, 0.36, roughness));
	if (exposure <= 0.0) return vec4(0.0);
	float distance_m = water_intersection(wet_coast_point, ray, hit.height);
	float visible = visible_reflected_water(wet_coast_point, ray, distance_m);
	if (visible <= 0.0) return vec4(0.0);
	vec3 surface = wet_coast_point + ray * distance_m;
	hit.offset += ray.xz * distance_m;
	float coverage = local_foam_coverage(surface.xz, hit, max(0.04, distance_m * roughness * roughness), surface.y);
	float weight = wetness * exposure * visible * coverage * (1.0 - smoothstep(5.0, FOAM_REFLECTION_REACH_M, distance_m));
	if (weight <= 0.0) return vec4(0.0);
	vec3 world = (foam_world_from_coast * vec4(surface, 1.0)).xyz;
	return reflected_froth_radiance(surface_directional_transmission(world, solar_direction), weight, world.xz);
}

vec4 basalt_lap_film(float wash, float water_y) {
	float above = wet_coast_point.y - water_y;
	if (!coastal_wet_enabled || rock_chart.z <= 0.0 || rock_lap_activity <= 0.0 || above < -1.5 || above > 0.12) return vec4(0.0);
	vec3 wall = rock_section(wet_coast_point.xz, water_y);
	float contact = 1.0 - smoothstep(0.28, 0.85, abs(wall.x));
	float breath = rock_breath(rock_phase(wet_coast_point.xz), coastal_wet_clock);
	float top = mix(0.035, 0.12, 0.62 * wash + 0.38 * breath);
	float damp = contact * rock_lap_activity * smoothstep(-1.5, -1.0, above) * (1.0 - smoothstep(top - 0.14, top, above));
	return vec4(damp, damp * (0.28 + 0.38 * breath), wall.yz / max(length(wall.yz), 0.08));
}

vec4 wet_rock_reflection(vec2 toe_outward, vec3 ray, float roughness, vec2 moisture, float water_y, float sun_visibility) {
	float strike_share = smoothstep(0.0, 0.12, moisture.y);
	vec4 toe = vec4(0.0), impact = vec4(0.0);
	if (strike_share < 1.0)
		toe = reflected_toe(ray, toe_outward, water_y, moisture.x, sun_visibility);
	if (strike_share > 0.0) {
		// A retained mark reflects the sea at its current elevation.
		CoastContact hit = coast_impact(wet_coast_point.xz, coastal_wet_clock);
		hit.height = water_y;
		impact = foam_in_rock(hit, ray, roughness, moisture.y);
	}
	float alpha = mix(toe.a, impact.a, strike_share);
	return vec4(mix(toe.rgb * toe.a, impact.rgb * impact.a, strike_share) / max(alpha, 0.00001), alpha);
}

vec3 wet_foam_specular(vec4 incoming, float normal_to_eye) {
	const float SEAWATER_F0 = 0.0204;
	return incoming.rgb * incoming.a * mix(SEAWATER_F0, 1.0, schlick_weight(clamp(normal_to_eye, 0.0, 1.0)));
}
