#include "res://world/weather/cloud_wall_field.gdshaderinc"
#include "res://world/weather/coast_frame.gdshaderinc"
#include "res://world/weather/hills/ocean_hill_field.gdshaderinc"
#include "res://world/weather/offshore_rise_surface.gdshaderinc"
#include "res://world/weather/wave_particles.gdshaderinc"

uniform sampler2D shelf_vapor : repeat_enable, filter_linear;
uniform float shelf_sea_level = 0.0;
uniform float shelf_observer_rise = 0.0;

const float SHELF_MIST_TOP_M = 28.0;

float shelf_water_level(vec3 world) {
	if (offshore_rise_m == 0.0) return shelf_sea_level;
	vec2 coast = (coast_from_world * vec4(world, 1.0)).xz;
	float rise = voyage_open_water ? voyage_offshore_rise_height(coast) : offshore_rise_m * coastal_bed_sample(coast).b;
	return shelf_sea_level + (rise - shelf_observer_rise);
}

float shelf_wind_mist(vec3 world) {
	float height = world.y - (shelf_sea_level - shelf_observer_rise);
	if (height <= 0.0 || height >= SHELF_MIST_TOP_M + offshore_rise_m) { return 0.0; }
	float cover = cloud_wall_cover(world.xz * 0.001);
	if (cover <= 0.0) { return 0.0; }
	height = world.y - shelf_water_level(world);
	if (height <= 0.0 || height >= SHELF_MIST_TOP_M) { return 0.0; }

	vec2 axis = cloud_wall_front.xy;
	vec2 chart = world.xz + 1000.0 * cloud_wall_motion.xy;
	vec2 wind = vec2(dot(chart, axis), dot(chart, vec2(-axis.y, axis.x)));
	float cycle = cloud_wall_motion.z / CLOUD_WALL_LOOP_SECONDS;
	float seed = cloud_wall_motion.w;
	// Integer tile drifts make both layers continuous across the environment clock's wrap.
	vec2 bank_uv = wind / vec2(415.0, 138.0) - cycle * vec2(112.0, 3.0) + vec2(seed, -seed);
	float bank = textureLod(shelf_vapor, bank_uv, 0.0).r;
	vec2 lace_uv = wind / vec2(214.0, 69.0) - cycle * vec2(312.0, -7.0);
	lace_uv += vec2(bank * 0.43 - height * 0.009, bank * 0.34 + height * 0.011 + seed);
	float lace = textureLod(shelf_vapor, lace_uv, 0.0).r;

	float lanes = smoothstep(0.34, 0.67, bank);
	float tear = smoothstep(0.29, 0.69, lace);
	float ground = (1.0 - smoothstep(1.1, 5.2, height)) * lanes * (0.20 + 0.80 * tear);
	float sheet_y = 3.8 + 5.5 * bank + 3.1 * (lace - 0.5);
	float sheet = (1.0 - smoothstep(0.7, 3.9, abs(height - sheet_y))) * lanes * tear;
	float plume = smoothstep(0.53, 0.78, bank) * smoothstep(0.37, 0.72, lace);
	float lift = smoothstep(5.0, 10.0, height) * (1.0 - smoothstep(12.0 + plume * 8.0, SHELF_MIST_TOP_M, height));
	return cover * smoothstep(0.0, 0.55, height) * (0.090 * ground + 0.071 * sheet + 0.045 * plume * lift);
}
