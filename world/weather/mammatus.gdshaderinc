uniform float mammatus_cover = 0.0;
uniform int mammatus_patch_count = 0;
// World X/Z and outer radius in km, then peak coverage.
uniform vec4 mammatus_patches[4];
uniform float mammatus_feather_km[4];
uniform sampler2D pouch_field : repeat_enable, filter_linear;
const float POUCH_TILE_KM = 18.0;
const float MAMMATUS_DESCENT_KM = 0.55;
const float MAMMATUS_TOP_KM = 3.94 - MAMMATUS_DESCENT_KM;
const float POUCH_SKIN_KM = 0.095;
const vec2 POUCH_RELIEF_KM = vec2(0.42, 0.18);
const float POUCH_HEIGHT_SCALE_KM = 4.0;

float pouch_height_km(float encoded_height) {
	return encoded_height * POUCH_HEIGHT_SCALE_KM - MAMMATUS_DESCENT_KM;
}

float mammatus_floor(vec2 xz) {
	return pouch_height_km(textureLod(pouch_field, xz / POUCH_TILE_KM, 0.0).r);
}

float local_mammatus_cover(vec2 world) {
	float cover = 0.0;
	for (int i = 0; i < mammatus_patch_count; i++) {
		vec4 pouch_patch = mammatus_patches[i];
		float feather = mammatus_feather_km[i];
		float radius = distance(world, pouch_patch.xy);
		float edge = feather > 0.0 ? smoothstep(pouch_patch.z - feather, pouch_patch.z, radius) : step(pouch_patch.z, radius);
		cover = max(cover, pouch_patch.w * (1.0 - edge));
	}
	return cover;
}

bool mammatus_crosses_ray(vec3 eye, vec3 ray, vec2 span) {
	if (mammatus_cover > 0.0) { return true; }
	if (span.y <= span.x) { return false; }
	float horizontal_speed_sq = max(dot(ray.xz, ray.xz), 1e-12);
	for (int i = 0; i < mammatus_patch_count; i++) {
		vec4 pouch_patch = mammatus_patches[i];
		vec2 offset = pouch_patch.xy - eye.xz;
		float closest = clamp(dot(offset, ray.xz) / horizontal_speed_sq, span.x, span.y);
		vec2 separation = offset - ray.xz * closest;
		if (dot(separation, separation) < pouch_patch.z * pouch_patch.z && pouch_patch.w > 0.0) { return true; }
	}
	return false;
}

float mammatus_front(vec2 advected) {
	// Advance from the upwind horizon through the zenith to the opposite horizon.
	vec2 world = advected + cloud_drift;
	float local = local_mammatus_cover(world);
	if (mammatus_cover <= 0.0) { return local; }
	float arrival = dot(world, cell_axis) / (2.8 + length(world));
	arrival += 0.12 * sin(advected.x * 0.83 + sin(advected.y * 1.24));
	return max(local, smoothstep(arrival - 0.13, arrival + 0.13, mix(-1.30, 1.30, mammatus_cover)));
}

float mammatus_density(vec3 p) {
	vec3 uv = p * vec3(0.27, 0.38, 0.31);
	uv.y -= 0.028 * sin(TAU * cloud_clock / ROLL_PERIOD_SECONDS + dot(p.xz, BANK_AXIS));
	vec2 billow = textureLod(billows, uv, 0.0).rg - 0.5;
	vec3 field = textureLod(pouch_field, p.xz / POUCH_TILE_KM, 0.0).rgb;
	float depth = p.y - pouch_height_km(field.r) + dot(billow, POUCH_RELIEF_KM);
	float skin = smoothstep(-POUCH_SKIN_KM, POUCH_SKIN_KM, depth);
	return skin * (mix(0.47, 0.81, field.b) + 0.30 * billow.x + 0.16 * billow.y)
			* (1.0 - smoothstep(3.35 - MAMMATUS_DESCENT_KM, MAMMATUS_TOP_KM, p.y));
}
