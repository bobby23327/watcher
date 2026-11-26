shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_back;
#include "res://world/weather/environment_time.gdshaderinc"

#include "res://world/lighting/reflections/planar_water.gdshaderinc"

const float WATER_F0 = 0.0204;
const float SATURATED_STONE_TRANSMISSION = 0.23;
varying vec3 surface_position;
varying vec2 basin_position;
uniform float fill : hint_range(0.0, 1.0) = 1.0;
uniform vec2 basin_size = vec2(1.37, 1.62);
uniform float pressure_age = 0.38;
uniform float pressure_strength = 0.0;
uniform int strike_count = 0;
uniform vec4 strikes[64];

// XY tilt the reflection. Z picks out the capillary crest in light from the reflected scene.
vec3 rain_waves(vec2 p) {
	vec3 wave = vec3(0.0);
	float width = max(0.007, length(fwidth(p)) * 0.70);
	for (int i = 0; i < strike_count; i++) {
		vec4 hit = strikes[i];
		vec2 offset = p - hit.xy;
		float reach = hit.z * 0.34 * hit.w + width * 2.0;
		if (dot(offset, offset) > reach * reach) continue;
		float r = length(offset);
		float front = r - hit.z * 0.34 * hit.w;
		if (front > width * 2.0 || front < -0.042 - width * 2.0) continue;
		vec2 d = vec2(front, front + 0.035) / width;
		vec2 bands = 1.0 - smoothstep(vec2(0.0), vec2(1.8), abs(d));
		float tail = smoothstep(0.09, 0.22, hit.z) * 0.55;
		float fade = hit.w * (1.0 - smoothstep(0.24, 0.64, hit.z));
		float slope = dot(d * bands, vec2(1.0, tail));
		wave.xy += offset / max(r, 0.001) * slope * fade * 0.44;
		wave.z += dot(bands, vec2(1.0, tail)) * fade;
	}
	return wave;
}

#include "res://world/weather/rain_surfaces/capillary_rain.gdshaderinc"
#include "res://world/weather/precipitation_cover.gdshaderinc"

void vertex() {
	surface_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	basin_position = VERTEX.xz;
}

void fragment() {
	if (fill <= 0.0) discard;
	vec2 q = basin_position * 2.0 / basin_size;
	float bank = length(q) + 0.06 * sin(q.y * 8.0 + q.x * 5.0) + 0.035 * cos(q.x * 15.0 - q.y * 4.0);
	float rim = mix(0.08, 0.96, sqrt(fill));
	float film = smoothstep(0.0, 0.08, fill) * (1.0 - smoothstep(rim - 0.14, rim, bank));
	if (film <= 0.0) discard;
	vec2 p = surface_position.xz;
	vec2 ripples = 0.003 * vec2(sin(p.x * 15.3 + p.y * 7.2 - ENVIRONMENT_TIME * 1.6), cos(p.y * 11.7 - p.x * 4.6 - ENVIRONMENT_TIME));
	vec3 wave = vec3(0.0);
    if (strike_count > 0 || rain_mm_h > 30.0) {
        float exposed = precipitation_exposure(surface_position + vec3(0.0, 0.04, 0.0));
        wave = rain_waves(basin_position) * exposed + capillary_rain(p, ENVIRONMENT_TIME, exposed);
    }
    if (pressure_age < 0.38) {
        float envelope = pressure_strength * (1.0 - smoothstep(0.0, 0.38, pressure_age));
        vec2 fronts = basin_position * vec2(92.0, 71.0) + pressure_age * vec2(96.0, -85.0);
        wave.xy += sin(fronts) * (0.075 * envelope) * (1.0 - smoothstep(0.01, 0.06, length(fwidth(p))));
    }
	ripples += (mat3(MODEL_MATRIX) * vec3(wave.x, 0.0, wave.y)).xz;
	vec3 normal = normalize(vec3(ripples.x, 1.0, ripples.y));
	vec3 to_surface = normalize(surface_position - CAMERA_POSITION_WORLD);
	vec4 mirror = water_mirror(to_surface, normal, surface_position.y, 0.035);
	float fresnel = WATER_F0 + (1.0 - WATER_F0) * pow(1.0 - clamp(dot(normal, -to_surface), 0.0, 1.0), 5.0);
	// Saturated basalt returns less diffuse light as the pore surfaces index-match the water.
	float opacity = 1.0 - (1.0 - fresnel) * SATURATED_STONE_TRANSMISSION;
	ALBEDO = mirror.rgb * ((fresnel + 0.17 * clamp(wave.z, 0.0, 1.0)) / opacity);
	ALPHA = mirror.a * film * opacity;
}
