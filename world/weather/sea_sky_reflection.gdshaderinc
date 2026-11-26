uniform sampler2D sea_sky_previous : repeat_disable, filter_linear;
uniform sampler2D sea_sky_current : repeat_disable, filter_linear;
uniform float sea_sky_blend = 1.0;
uniform bool sea_sky_bound = false;

vec3 filtered_sea_sky(sampler2D atlas, vec2 uv, float roughness) {
	if (roughness <= 0.0) return texture(atlas, uv).rgb;
	// Average neighbouring sky directions within the water's specular lobe.
	float spread = 0.16 * roughness * roughness;
	vec2 a = vec2(0.92, 0.38) * spread;
	vec2 b = vec2(-a.y, a.x);
	return 0.25 * (texture(atlas, uv + a).rgb + texture(atlas, uv - a).rgb
			+ texture(atlas, uv + b).rgb + texture(atlas, uv - b).rgb);
}

vec3 sea_sky_radiance(vec3 ray, float roughness, float storm, float calm) {
	const float HORIZON_BLEND_HEIGHT = 0.045;
	if (!sea_sky_bound || ray.y <= 0.0) return maritime_atmosphere(ray, storm, calm);
	vec2 p = ray.xz / (abs(ray.x) + ray.y + abs(ray.z));
	vec2 uv = 0.5 + 0.5 * vec2(p.x + p.y, p.x - p.y);
	vec3 sky = filtered_sea_sky(sea_sky_current, uv, roughness);
	if (sea_sky_blend < 1.0)
		sky = mix(filtered_sea_sky(sea_sky_previous, uv, roughness), sky, sea_sky_blend);
	if (ray.y >= HORIZON_BLEND_HEIGHT) return sky;
	return mix(maritime_atmosphere(ray, storm, calm), sky, smoothstep(0.0, HORIZON_BLEND_HEIGHT, ray.y));
}
