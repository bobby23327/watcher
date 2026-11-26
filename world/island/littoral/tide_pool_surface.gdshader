shader_type spatial;
render_mode depth_draw_always, cull_back, specular_schlick_ggx;
#include "res://world/weather/tide_pools.gdshaderinc"
#include "res://world/weather/wading/ripple_normal.gdshaderinc"

uniform sampler2D pool_scene : hint_screen_texture, repeat_disable, filter_linear;
uniform sampler2D pool_scene_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec2 u_PoolWind = vec2(0.0);
uniform float u_PoolSeconds = 0.0;

const float WATER_F0 = 0.02;
const float BANK_FEATHER_M = 0.03;
const vec3 ABSORPTION_PER_M = vec3(1.25, 0.69, 0.56);
const vec3 SILT_SCATTER = vec3(0.035, 0.078, 0.072);
varying vec3 coast_surface;
varying float depth_over_bed;
varying flat float retained_cover;
varying flat vec2 owning_cell;

#include "res://world/weather/rain_surfaces/capillary_rain.gdshaderinc"
#include "res://world/weather/precipitation_cover.gdshaderinc"

void vertex() {
	vec2 barrier = tide_pool_barrier(UV);
	float level = tide_pool_state(UV).r;
	float stored_column = level - texelFetch(u_TidalTerrain, tide_pool_cell(UV, textureSize(u_TidalTerrain, 0)), 0).r;
	// Keep the retained interface under passing troughs until even low waves cover the sill.
	const float TROUGH_TO_ENVELOPE = 2.0;
	float trough = u_TideLevel - TROUGH_TO_ENVELOPE * max(0.0, u_WaveEnvelope - u_TideLevel);
	retained_cover = smoothstep(0.001, 0.005, stored_column) *
		(1.0 - smoothstep(0.0, PIT_SURFACE_FADE_M.y, trough - barrier.r));
	depth_over_bed = level - VERTEX.y;
	VERTEX.y = level;
	coast_surface = VERTEX;
	owning_cell = UV;
	POSITION = retained_cover <= 0.0 ? vec4(2.0, 2.0, 2.0, 1.0) : PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
}

vec3 pool_normal(vec2 site) {
	float speed = length(u_PoolWind);
	vec2 wind = u_PoolWind / max(speed, 0.001);
	vec2 crosswind = vec2(-wind.y, wind.x);
	vec2 second = 0.83 * wind + 0.56 * crosswind;
	vec2 phase = vec2(dot(site, wind) * 82.0, dot(site, second) * 129.0) - u_PoolSeconds * vec2(5.1, 7.3);
	vec2 resolved = 1.0 - smoothstep(vec2(0.5), vec2(3.14), fwidth(phase));
	vec2 tilt = (wind * cos(phase.x) * resolved.x + 0.54 * second * sin(phase.y) * resolved.y)
			* (0.018 * smoothstep(0.0, 16.0, speed));
	return normalize(vec3(-tilt.x, 1.0, -tilt.y));
}

vec2 screen_position(vec3 view_point, mat4 projection) {
	vec4 clip = projection * vec4(view_point, 1.0);
	return clip.xy / clip.w * 0.5 + 0.5;
}

float scene_view_z(vec2 uv, mat4 inverse_projection) {
	float depth = textureLod(pool_scene_depth, uv, 0.0).r;
	#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
		depth = depth * 2.0 - 1.0;
	#endif
	vec4 point = inverse_projection * vec4(uv * 2.0 - 1.0, depth, 1.0);
	return point.z / point.w;
}

vec3 refracted_bed(vec2 screen_uv, vec3 view_point, vec3 normal_view, vec3 to_eye, float path,
		mat4 projection, mat4 inverse_projection) {
	vec3 transmitted = refract(-to_eye, normal_view, 1.0 / 1.333);
	vec2 sample_uv = clamp(screen_position(view_point + transmitted * path, projection), vec2(0.0), vec2(1.0));
	// Near the rim a displaced sample can land on dry sand in front of the interface.
	if (scene_view_z(sample_uv, inverse_projection) > view_point.z) sample_uv = screen_uv;
	return textureLod(pool_scene, sample_uv, 0.0).rgb;
}

vec4 reflected_bank(vec3 ray, mat4 model_view, mat4 projection, mat4 inverse_projection) {
	const float REFLECTION_REACH_M = 20.0;
	const int TERRAIN_STEPS = 20;
	float step_m = REFLECTION_REACH_M / float(TERRAIN_STEPS);
	for (int i = 1; i <= TERRAIN_STEPS; i++) {
		vec3 hit = coast_surface + ray * ((float(i) + 0.5) * step_m);
		vec2 uv = (hit.xz - u_CoastBounds.xy) / u_CoastBounds.zw;
		if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) break;
		float ground = textureLod(u_TidalTerrain, uv, 0.0).r;
		if (ground < hit.y) continue;
		vec3 hit_view = (model_view * vec4(hit.x, ground, hit.z, 1.0)).xyz;
		if (hit_view.z < 0.0) {
			vec2 pixel = screen_position(hit_view, projection);
			if (all(greaterThan(pixel, vec2(0.0))) && all(lessThan(pixel, vec2(1.0)))
					&& abs(scene_view_z(pixel, inverse_projection) - hit_view.z) < 1.5 * step_m)
				return vec4(textureLod(pool_scene, pixel, 0.0).rgb, 1.0);
		}
		// A bank outside the camera still blocks the bright sky reflected behind its silhouette.
		return vec4(vec3(0.0), 0.84);
	}
	return vec4(0.0);
}

float bank_edge(vec2 corner, vec2 cell_m) {
	vec2 toward = sign(corner) * cell_m;
	vec2 weight = abs(corner);
	float across_x = float(tide_pool_barrier(owning_cell + vec2(toward.x, 0.0)).g > 0.0);
	float across_z = float(tide_pool_barrier(owning_cell + vec2(0.0, toward.y)).g > 0.0);
	float diagonal = float(tide_pool_barrier(owning_cell + toward).g > 0.0);
	// Filter only the inner side of a bank. Sharing a level with an outside cell would spill across a ridge.
	float support = mix(mix(1.0, across_x, weight.x), mix(across_z, diagonal, weight.x), weight.y);
	float pixel = min(fwidth(support), 0.15);
	return smoothstep(0.5, 0.76 + pixel, support);
}

void fragment() {
	vec2 cell_m = u_CoastBounds.zw / vec2(textureSize(u_BarrierMap, 0));
	vec2 corner = (coast_surface.xz - owning_cell) / cell_m;
	if (u_TidePoolDebugMode != TIDE_DEBUG_OFF || retained_cover <= 0.0 || depth_over_bed <= 0.0 ||
			any(lessThan(corner, vec2(-0.5))) || any(greaterThanEqual(corner, vec2(0.5)))) discard;
	float cover = bank_edge(corner, cell_m) * smoothstep(0.0, BANK_FEATHER_M, depth_over_bed) * retained_cover;
	if (cover < MIN_OCEAN_COVER) discard;
	vec3 rain_hit = vec3(0.0);
    if (rain_mm_h > 30.0) {
        vec3 world = (MODEL_MATRIX * vec4(coast_surface, 1.0)).xyz;
        rain_hit = capillary_rain(coast_surface.xz, u_PoolSeconds, precipitation_exposure(world + vec3(0.0, 0.04, 0.0)));
    }
    vec3 coast_normal = normalize(pool_normal(coast_surface.xz) + vec3(rain_hit.x, 0.0, rain_hit.y));
	coast_normal = wading_face(coast_normal, coast_surface.xz, FRONT_FACING);
	mat4 coast_view = VIEW_MATRIX * MODEL_MATRIX;
	NORMAL = normalize(mat3(coast_view) * coast_normal);
	float cosine = clamp(dot(VIEW, NORMAL), 0.0, 1.0);
	float fresnel = WATER_F0 + (1.0 - WATER_F0) * pow(1.0 - cosine, 5.0);
	float path = depth_over_bed / sqrt(1.0 - (1.0 - cosine * cosine) / (1.333 * 1.333));
	vec3 transmission = exp(-ABSORPTION_PER_M * path);
	vec3 bed = refracted_bed(SCREEN_UV, VERTEX, NORMAL, VIEW, path, PROJECTION_MATRIX, INV_PROJECTION_MATRIX);
	ALBEDO = SILT_SCATTER * (1.0 - transmission);
	EMISSION = bed * transmission * (1.0 - fresnel);
	ROUGHNESS = mix(0.02, 0.04, smoothstep(0.0, 16.0, length(u_PoolWind)));
	SPECULAR = mix(sqrt(WATER_F0 / 0.16), 1.0, clamp(rain_hit.z, 0.0, 1.0));
	vec3 mirror = reflect(-VIEW, NORMAL);
	RADIANCE = reflected_bank(transpose(mat3(coast_view)) * mirror, coast_view, PROJECTION_MATRIX, INV_PROJECTION_MATRIX);
	ALPHA = cover;
}
