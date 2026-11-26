shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/sea_sky_roughness.gdshaderinc"

uniform sampler2D sky_capture : repeat_disable, filter_linear;
const int GGX_SAMPLES = 24;
const float GOLDEN_RATIO_CONJUGATE = 0.61803398875;

vec3 ggx_half_vector(int sample_index, float roughness, vec3 n, vec3 tangent, vec3 bitangent) {
	float u = (float(sample_index) + 0.5) / float(GGX_SAMPLES);
	float phi = TAU * fract(float(sample_index) * GOLDEN_RATIO_CONJUGATE);
	float alpha = roughness * roughness;
	float cosine = sqrt((1.0 - u) / (1.0 + (alpha * alpha - 1.0) * u));
	float sine = sqrt(1.0 - cosine * cosine);
	return cosine * n + sine * (cos(phi) * tangent + sin(phi) * bitangent);
}

vec3 prefilter_sky(vec3 n, float roughness) {
	vec3 reference = abs(n.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
	vec3 tangent = normalize(cross(reference, n));
	vec3 bitangent = cross(n, tangent);
	vec3 sum = vec3(0.0);
	float weight = 0.0;
	for (int i = 0; i < GGX_SAMPLES; ++i) {
		vec3 h = ggx_half_vector(i, roughness, n, tangent, bitangent);
		vec3 l = reflect(-n, h);
		float cosine = dot(n, l);
		if (cosine > 0.0 && l.y >= 0.0) {
			sum += textureLod(sky_capture, sea_sky_coordinates(l), 0.0).rgb * cosine;
			weight += cosine;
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
	float roughness = float(level + 1) / float(SEA_SKY_ROUGHNESS_LEVELS);
	COLOR = vec4(prefilter_sky(sea_sky_direction(uv), roughness), 1.0);
}
