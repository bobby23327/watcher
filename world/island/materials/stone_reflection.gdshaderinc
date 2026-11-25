#include "res://world/weather/coastal_grid.gdshaderinc"

uniform sampler2D stone_terrain : repeat_disable, filter_linear;
uniform mat4 stone_coast_from_world;
uniform float stone_cell_m = 0.0;

vec4 stone_sky_occlusion(vec3 world_point, vec3 reflected_world, float roughness) {
	if (stone_cell_m == 0.0) { return vec4(0.0); }
	vec3 origin = (stone_coast_from_world * vec4(world_point, 1.0)).xyz;
	vec3 ray = normalize(mat3(stone_coast_from_world) * reflected_world);
	float obstruction = 0.0;
	float lobe = 0.12 + 0.5 * roughness * roughness;
	// Step at the survey resolution. The half-cell offset avoids testing the receiver's own footprint.
	for (int i = 1; i <= 18; i++) {
		float reach = (float(i) + 0.5) * stone_cell_m;
		vec3 hit = origin + ray * reach;
		vec2 uv = survey_uv(hit.xz, textureSize(stone_terrain, 0));
		if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) { break; }
		float surface = textureLod(stone_terrain, uv, 0.0).a;
		obstruction = max(obstruction, (surface - hit.y) / reach);
		if (obstruction >= lobe) { break; }
	}
	return vec4(vec3(0.0), smoothstep(0.025, lobe, obstruction));
}
