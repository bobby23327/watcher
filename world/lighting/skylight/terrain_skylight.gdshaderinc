uniform sampler2D terrain_skylight_atlas : hint_default_white, repeat_disable, filter_linear;
instance uniform vec4 terrain_skylight_chart = vec4(0.0);
const float TERRAIN_OPEN_SKY = 0.96;
const float TERRAIN_DIFFUSE_FLOOR = 0.11;

vec4 terrain_skylight(vec2 uv2, vec4 sky_fill) {
	if (terrain_skylight_chart.z <= 0.0) {
		return sky_fill;
	}
	vec2 start = terrain_skylight_chart.xy;
	vec2 size = terrain_skylight_chart.zw;
	vec2 half_texel = 0.5 / vec2(textureSize(terrain_skylight_atlas, 0));
	vec2 uv = clamp(start + uv2 * size, start + half_texel, start + size - half_texel);
	float open_sky = min(texture(terrain_skylight_atlas, uv).r / TERRAIN_OPEN_SKY, 1.0);
	// A diffuse floor approximates the broad reflected light omitted by the visibility bake.
	float visibility = mix(TERRAIN_DIFFUSE_FLOOR, 1.0, open_sky);
	// IRRADIANCE blends over the engine's ambient light. Attenuate both sides of any existing blend.
	float weight = 1.0 - visibility * (1.0 - sky_fill.a);
	vec3 diffuse = sky_fill.rgb * (visibility * sky_fill.a / max(weight, 0.000001));
	return vec4(diffuse, weight);
}
