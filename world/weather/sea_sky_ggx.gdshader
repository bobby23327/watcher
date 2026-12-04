shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/sea_sky_roughness.gdshaderinc"

uniform sampler2D sky_capture : repeat_disable, filter_linear;
const int GGX_SAMPLES = 24;
uniform vec4 ggx_directions[SEA_SKY_ROUGHNESS_LEVELS * GGX_SAMPLES];

vec3 prefilter_sky(vec3 n, int level) {
	vec3 reference = abs(n.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
	vec3 tangent = normalize(cross(reference, n));
	vec3 bitangent = cross(n, tangent);
	vec3 sum = vec3(0.0);
	float weight = 0.0;
	for (int i = 0; i < GGX_SAMPLES; ++i) {
		vec3 direction = ggx_directions[level * GGX_SAMPLES + i].xyz;
		// Directions are ordered by decreasing cosine to the lobe axis.
		if (direction.z <= 0.0) break;
		vec3 ray = direction.z * n + direction.x * tangent + direction.y * bitangent;
		if (ray.y >= 0.0) {
			sum += textureLod(sky_capture, sea_sky_coordinates(ray), 0.0).rgb * direction.z;
			weight += direction.z;
		}
	}
	if (weight > 0.0) return sum / weight;
	return textureLod(sky_capture, sea_sky_coordinates(n), 0.0).rgb;
}

void fragment() {
	int level = 0;
	for (int i = 1; i < SEA_SKY_ROUGHNESS_LEVELS; ++i) {
		if (FRAGCOORD.y >= sea_sky_level_offset(i)) level = i;
	}
	float side = sea_sky_level_side(level);
	if (FRAGCOORD.x >= side) discard;
	vec2 uv = (FRAGCOORD.xy - vec2(0.5, sea_sky_level_offset(level) + 0.5)) / (side - 1.0);
	COLOR = vec4(prefilter_sky(sea_sky_direction(uv), level), 1.0);
}
