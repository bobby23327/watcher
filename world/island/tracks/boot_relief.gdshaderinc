uniform sampler2D sole_cells : hint_default_black, filter_nearest, repeat_enable;
uniform sampler2D sole_poses : hint_default_black, filter_nearest, repeat_disable;
uniform float sole_cell_m = 0.0;
uniform float sole_wash_fraction = 1.0;
uniform mat4 sole_terrain_from_world;

// Metres along and across a work boot. Mirroring the arch gives each foot an instep.
float boot_outline(vec2 p) {
	float ball = (length((p - vec2(-0.003, 0.064)) / vec2(0.055, 0.087)) - 1.0) * 0.055;
	vec2 heel = abs(p - vec2(0.001, -0.095)) - vec2(0.025, 0.027);
	float block = length(max(heel, vec2(0))) + min(max(heel.x, heel.y), 0.0) - 0.021;
	float arch = (length((p - vec2(0.013, -0.025)) / vec2(0.034, 0.073)) - 1.0) * 0.034;
	return min(ball, min(block, arch));
}

vec3 boot_relief(vec2 p, float integrity, float pressure, float friability, float grain, float pixel_m) {
	float worn = 1.0 - integrity;
	float edge = boot_outline(p) + grain * mix(0.002, 0.005, friability);
	float blur = 0.003 + 0.009 * friability + 0.016 * worn + 0.4 * pixel_m;
	float inside = 1.0 - smoothstep(-blur, blur, edge);
	float rim_distance = (edge - 0.005) / (blur + 0.002);
	float berm = exp(-rim_distance * rim_distance);
	float arch = smoothstep(-0.079, -0.038, p.y) * (1.0 - smoothstep(-0.025, 0.023, p.y));
	float bearing = (1.0 - 0.68 * arch) * inside;
	// Transverse lugs break at the longitudinal drainage groove and soften before the heel cup.
	float chevron = mix(-0.27, 0.48, smoothstep(-0.065, -0.035, p.y));
	float row = abs(fract((p.y + chevron * abs(p.x) + 0.006 * smoothstep(-0.004, 0.004, p.x)) / 0.032) - 0.5);
	float lugs = smoothstep(0.10, 0.27, row) * smoothstep(0.002, 0.008, abs(p.x + 0.002));
	lugs *= smoothstep(0.0, 0.009, -edge);
	float detail = integrity * integrity * (1.0 - 0.74 * friability) * (1.0 - smoothstep(0.003, 0.012, pixel_m));
	float depth = bearing * (0.68 + detail * (0.52 * lugs - 0.18));
	float height = pressure * integrity * (berm * (0.002 + 0.002 * friability) - depth * 0.015);
	return vec3(height, depth * integrity, max(berm, inside) * integrity);
}

vec3 ground_print(vec3 world, bool tidal, float friability, float grain, float pixel_m) {
	vec3 best = vec3(0.0);
	if (sole_cell_m <= 0.0 || pixel_m > 0.06) { return best; }
	vec3 terrain = (sole_terrain_from_world * vec4(world, 1.0)).xyz;
	vec2 cell = floor(terrain.xz / sole_cell_m);
	int head = int(round(textureLod(sole_cells, (cell + 0.5) / vec2(textureSize(sole_cells, 0)), 0.0).r * 255.0));
	ivec2 parity = ivec2(cell) & ivec2(1);
	int link = parity.x + 2 * parity.y;
	for (int remaining = textureSize(sole_poses, 0).x; head > 0 && remaining > 0; remaining--) {
		int slot = head - 1;
		head = int(texelFetch(sole_poses, ivec2(slot, 2), 0)[link]);
		vec4 pose = texelFetch(sole_poses, ivec2(slot, 0), 0);
		vec3 delta = terrain - pose.xyz;
		if (abs(delta.y) > 0.18 || dot(delta.xz, delta.xz) > 0.0441) { continue; }
		vec4 state = texelFetch(sole_poses, ivec2(slot, 1), 0);
		if ((state.w >= 0.0) != tidal) { continue; }
		float relief = tidal ? mix(state.w, state.z, sole_wash_fraction) : state.z;
		if (relief <= 0.0) { continue; }
		vec2 shoe = vec2(dot(delta.xz, vec2(-state.y, state.x)) * sign(pose.w), dot(delta.xz, state.xy));
		vec3 mark = boot_relief(shoe, relief, abs(pose.w), friability, grain, pixel_m);
		mark *= 1.0 - smoothstep(0.18, 0.21, length(delta.xz));
		if (mark.z > best.z) { best = mark; }
		if (best.z >= 1.0) { break; }
	}
	return best * (1.0 - smoothstep(0.022, 0.06, pixel_m));
}

// Recover the metric surface gradient without requiring tangent UVs on either terrain mesh.
vec3 relief_normal(vec3 view_position, vec3 n, float height) {
	vec3 dx = dFdx(view_position), dy = dFdy(view_position);
	vec3 across = cross(dy, n), along = cross(n, dx);
	float det = dot(dx, across);
	vec3 gradient = across * dFdx(height) + along * dFdy(height);
	return normalize(n - sign(det) * gradient / max(abs(det), 1e-9));
}
