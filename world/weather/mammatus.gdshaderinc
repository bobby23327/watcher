uniform float mammatus_cover = 0.0;
uniform sampler2D pouch_field : repeat_enable, filter_linear;
const float POUCH_TILE_KM = 18.0;
const float MAMMATUS_DESCENT_KM = 0.55;

float mammatus_floor(vec2 xz) {
	return textureLod(pouch_field, xz / POUCH_TILE_KM, 0.0).r * 4.0 - MAMMATUS_DESCENT_KM;
}

float mammatus_front(vec2 advected) {
	// Advance from the upwind horizon through the zenith to the opposite horizon.
	vec2 world = advected + cloud_drift;
	float arrival = dot(world, cell_axis) / (2.8 + length(world));
	arrival += 0.12 * sin(advected.x * 0.83 + sin(advected.y * 1.24));
	return smoothstep(arrival - 0.13, arrival + 0.13, mix(-1.30, 1.30, mammatus_cover));
}

float mammatus_density(vec3 p) {
	float base = mammatus_floor(p.xz);
	float skin = textureLod(billows, p * 0.16, 0.0).g;
	return smoothstep(-0.11, 0.19, p.y - base + 0.07 * (skin - 0.5))
			* (1.0 - smoothstep(3.35, 3.94, p.y + MAMMATUS_DESCENT_KM)) * (0.5 + 0.3 * skin);
}
