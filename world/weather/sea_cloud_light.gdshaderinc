uniform sampler2D sea_cloud_earlier : hint_default_white, repeat_disable, filter_linear;
uniform sampler2D sea_cloud_later : hint_default_white, repeat_disable, filter_linear;
uniform float sea_cloud_domain_m = 8192.0;
uniform float sea_cloud_blend = 1.0;
uniform float sea_cloud_active = 0.0;
uniform float island_solar_gain = 1.0;
varying float sea_sun_visibility;
const float CLOUD_EDGE_START = 0.44;
const float MIN_SOLAR_PROJECTION_ALTITUDE = 0.02;
const float SOLAR_DIRECTION_MATCH = 0.99995;

float sea_cloud_transmission(vec3 surface) {
	if (sea_cloud_active <= 0.0) { return 1.0; }
	// The cache ray starts at mean sea level; a raised wave meets that same ray farther from its origin.
	vec2 receiver = surface.xz - surface.y * sea_scatter_to_sun.xz / max(MIN_SOLAR_PROJECTION_ALTITUDE, sea_scatter_to_sun.y);
	vec2 uv = receiver / sea_cloud_domain_m + 0.5;
	float earlier = textureLod(sea_cloud_earlier, uv, 0.0).r;
	float later = textureLod(sea_cloud_later, uv, 0.0).r;
	vec2 offset = abs(uv - 0.5);
	float margin = 1.0 - smoothstep(CLOUD_EDGE_START, 0.5, max(offset.x, offset.y));
	return mix(1.0, mix(earlier, later, sea_cloud_blend) / island_solar_gain, margin * sea_cloud_active);
}

float sea_schlick_edge(float cosine) {
	float complement = 1.0 - cosine;
	float square = complement * complement;
	return square * square * complement;
}

vec3 sea_specular_lobe(vec4 cosines, float roughness, vec3 f0) {
	float alpha = roughness * roughness;
	float radius = cosines.z * alpha;
	float k = alpha / max(1e-8, 1.0 - cosines.z * cosines.z + radius * radius);
	float distribution = min(65504.0, k * k / PI);
	float masking = 0.5 / max(1e-5, mix(2.0 * cosines.x * cosines.y, cosines.x + cosines.y, alpha));
	float grazing = clamp(dot(f0, vec3(16.5)), 0.0, 1.0);
	return distribution * masking * mix(f0, vec3(grazing), sea_schlick_edge(cosines.w));
}

void light() {
	if (LIGHT_IS_AREA) {
		DIFFUSE_LIGHT += ATTENUATION * LIGHT_COLOR * LIGHT_AREA_DIFFUSE_MULTIPLIER;
		SPECULAR_LIGHT += ATTENUATION * LIGHT_COLOR * LIGHT_AREA_SPECULAR_MULTIPLIER * SPECULAR_AMOUNT;
	} else {
		float incidence = max(dot(NORMAL, LIGHT), 0.0);
		float visibility = LIGHT_IS_DIRECTIONAL && dot(LIGHT, mat3(VIEW_MATRIX) * sea_scatter_to_sun) > SOLAR_DIRECTION_MATCH ? sea_sun_visibility : 1.0;
		vec3 incident = LIGHT_COLOR * (ATTENUATION * visibility * incidence);
		vec3 half_direction = (LIGHT + VIEW) / max(length(LIGHT + VIEW), 1e-5);
		vec4 cosines = vec4(incidence, max(dot(NORMAL,VIEW), 0.0001), clamp(dot(NORMAL,half_direction),0.0,1.0), clamp(dot(LIGHT,half_direction),0.0,1.0));
		float retro = 2.0 * cosines.w * cosines.w * ROUGHNESS - 0.5;
		float diffuse = (1.0 + retro * sea_schlick_edge(cosines.x)) * (1.0 + retro * sea_schlick_edge(cosines.y)) / PI;
		vec3 f0 = mix(vec3(SEA_NORMAL_INCIDENCE_REFLECTANCE), ALBEDO, METALLIC);
		DIFFUSE_LIGHT += incident * diffuse;
		SPECULAR_LIGHT += incident * sea_specular_lobe(cosines, ROUGHNESS, f0) * SPECULAR_AMOUNT;
	}
}
