shader_type canvas_item;
render_mode unshaded, blend_disabled;

uniform sampler2D moisture : repeat_enable, filter_linear_mipmap;
uniform float flow_seconds;

vec3 seed_at(vec2 tile) {
	vec3 h = fract((tile.xyx + 17.31) * vec3(0.1031, 0.1030, 0.0973));
	h += dot(h, h.yxz + 33.33);
	return fract((h.xxy + h.yzz) * h.zyx);
}

float pendant(vec2 delta, vec3 seed, vec3 shape, float t) {
	float phase = t * mix(0.047, 0.104, shape.x) + TAU * seed.z;
	float life = smoothstep(-0.88, 0.84, sin(phase));
	delta -= vec2(0.15 * cos(phase), 0.11 * sin(phase + 1.1));
	float angle = 2.6 * shape.y + 0.21 * cos(phase);
	vec2 axis = vec2(cos(angle), sin(angle));
	vec2 q = vec2(dot(delta, axis), dot(delta, vec2(-axis.y, axis.x)));
	q.x += 0.17 * q.y * q.y;
	q /= mix(vec2(0.45, 0.39), vec2(0.94, 0.81), shape.xz) * mix(0.82, 1.04, life);
	float bowl = pow(max(0.0, 1.0 - dot(q, q)), 0.62);
	return bowl * mix(0.45, 1.13, seed.y) * mix(0.36, 1.0, life);
}

float clustered_sag(vec2 uv, vec2 counts, float t) {
	vec2 grid = uv * counts;
	vec2 base = floor(grid);
	float sag = 0.0;
	for (int y = -1; y <= 1; y++) {
		for (int x = -1; x <= 1; x++) {
			vec2 tile = base + vec2(float(x), float(y));
			vec2 id = mod(tile, counts);
			vec3 seed = seed_at(id + counts);
			vec3 shape = seed_at(id + vec2(7.3, 21.9));
			vec2 delta = grid - tile - mix(vec2(0.16), vec2(0.84), seed.xy);
			float drop = pendant(delta, seed, shape, t);
			float join = max(0.0, 0.13 - abs(drop - sag));
			sag = max(sag, drop) + join * join / 0.52;
		}
	}
	return sag;
}

void fragment() {
	vec2 wind = flow_seconds * vec2(0.00072, -0.00031);
	float belt = textureLod(moisture, UV - wind, 2.0).r;
	vec2 curl = vec2(belt, textureLod(moisture, UV + wind.yx + 0.37, 2.0).r) - 0.5;
	vec2 folds_uv = UV * 4.0 - wind * 0.7;
	vec2 folds = vec2(textureLod(moisture, folds_uv, 0.0).r,
			textureLod(moisture, folds_uv + 0.43, 0.0).r) - 0.5;
	vec2 uv = UV + 0.083 * curl + 0.014 * folds;
	float deep = clustered_sag(uv, vec2(17.0, 20.0), flow_seconds);
	float buds = clustered_sag(uv + 0.018 * curl.yx + 0.21, vec2(34.0, 39.0), flow_seconds * 0.83);
	float cluster = smoothstep(0.24, 0.72, belt);
	deep *= mix(0.52, 1.15, cluster);
	buds *= mix(0.76, 0.35, cluster);
	float sag = max(deep, buds) + 0.24 * min(deep, buds);
	vec2 eddy_uv = uv * 11.0 + 0.16 * folds - wind.yx * 2.3;
	float condensate = smoothstep(0.23, 0.77, textureLod(moisture, eddy_uv, 0.0).r);
	float floor_km = 2.61 + 0.53 * (belt - 0.5) + 0.31 * folds.x - sag - 0.15 * (condensate - 0.5);
	COLOR = vec4(floor_km * 0.25, clamp(sag, 0.0, 1.0), condensate, 1.0);
}
