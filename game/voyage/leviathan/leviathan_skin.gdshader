shader_type spatial;
render_mode depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

// 16-joint procedural articulated soft-body spine: xyz = local vertebra center, w = soft-body radial flesh scale.
uniform int spine_active = 0;
uniform vec4 spine_pos[16];
// Parallel-transported Bishop up-vectors: xyz = unit dorsal up, w = hydro-elastic pectoral/fluke flex.
uniform vec4 spine_up[16];
// Wetness, breach foam, runoff clock and the rebased world waterline.
uniform vec4 wet_state = vec4(1.0, 0.0, 0.0, 0.0);
uniform float fade_alpha = 1.0;

varying vec3 rest_point;
varying vec3 world_point;
varying float back_normal;

float skin_hash(vec2 p) {
	p = fract(p * vec2(234.34, 435.345));
	p += dot(p, p + 34.23);
	return fract(p.x * p.y);
}

float skin_noise(vec2 p) {
	vec2 cell = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(skin_hash(cell), skin_hash(cell + vec2(1.0, 0.0)), f.x),
			mix(skin_hash(cell + vec2(0.0, 1.0)), skin_hash(cell + vec2(1.0)), f.x), f.y);
}

float skin_fbm(vec2 p) {
	const mat2 rot = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));
	vec2 p1 = rot * p;
	vec2 p2 = rot * (p1 * 2.17 + vec2(4.7, -3.1));
	vec2 p3 = rot * (p2 * 2.09 + vec2(-2.3, 5.4));
	return 0.54 * skin_noise(p1) + 0.30 * skin_noise(p2) + 0.16 * skin_noise(p3);
}

vec4 catmull_rom(vec4 p0, vec4 p1, vec4 p2, vec4 p3, float t) {
	float t2 = t * t;
	float t3 = t2 * t;
	return 0.5 * (2.0 * p1
			+ (-p0 + p2) * t
			+ (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t2
			+ (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * t3);
}

vec3 catmull_rom_tangent(vec3 p0, vec3 p1, vec3 p2, vec3 p3, float t) {
	float t2 = t * t;
	return 0.5 * ((-p0 + p2)
			+ 2.0 * (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t
			+ 3.0 * (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * t2);
}

void vertex() {
	rest_point = VERTEX;
	back_normal = NORMAL.y;
	if (spine_active > 0) {
		float scaled = clamp(UV.x, 0.0, 1.0) * 15.0;
		int seg = clamp(int(floor(scaled)), 0, 14);
		float frac = scaled - float(seg);
		int i0 = max(seg - 1, 0);
		int i1 = seg;
		int i2 = seg + 1;
		int i3 = min(seg + 2, 15);

		vec4 p0 = spine_pos[i0];
		vec4 p1 = spine_pos[i1];
		vec4 p2 = spine_pos[i2];
		vec4 p3 = spine_pos[i3];

		vec4 center_flesh = catmull_rom(p0, p1, p2, p3, frac);
		vec3 tangent = catmull_rom_tangent(p0.xyz, p1.xyz, p2.xyz, p3.xyz, frac);
		float t_len = length(tangent);
		vec3 back_axis = t_len > 1e-4 ? tangent / t_len : vec3(0.0, 0.0, 1.0);
		vec3 fwd_axis = -back_axis;

		vec4 up_flex = catmull_rom(spine_up[i0], spine_up[i1], spine_up[i2], spine_up[i3], frac);
		vec3 up_raw = up_flex.xyz - fwd_axis * dot(up_flex.xyz, fwd_axis);
		float u_len = length(up_raw);
		vec3 up_axis = u_len > 1e-4 ? up_raw / u_len : vec3(0.0, 1.0, 0.0);
		vec3 right_axis = normalize(cross(fwd_axis, up_axis));
		up_axis = normalize(cross(right_axis, fwd_axis));

		// Soft-body volume-preserving radial flesh jiggle (stronger on soft belly/flank).
		float flesh = center_flesh.w;
		float belly_bias = mix(0.65, 1.25, smoothstep(0.3, -0.8, NORMAL.y));
		float width_scale = 1.0 + (flesh - 1.0) * belly_bias;
		float height_scale = 1.0 - (flesh - 1.0) * 0.55 * belly_bias;

		// Hydro-elastic pectoral flipper (+UV2.x) and crescent fluke (-UV2.x) tip bend & trailing lag.
		float fin_mask = UV2.x;
		float fin_abs = abs(fin_mask);
		float tip_curve = fin_abs * fin_abs;
		float fin_flex = up_flex.w;
		float fin_bend_y = fin_flex * tip_curve * (fin_mask > 0.0 ? 2.15 : 2.85);
		float fin_sweep_z = abs(fin_flex) * tip_curve * (fin_mask > 0.0 ? 1.05 : 0.65);

		float local_x = rest_point.x * width_scale;
		float local_y = rest_point.y * height_scale + fin_bend_y;
		float local_z = UV2.y + fin_sweep_z;

		VERTEX = center_flesh.xyz + right_axis * local_x + up_axis * local_y + back_axis * local_z;
		vec3 bent_n = normalize(vec3(NORMAL.x, NORMAL.y, NORMAL.z - fin_flex * fin_abs * 0.32));
		NORMAL = normalize(right_axis * bent_n.x + up_axis * bent_n.y + back_axis * bent_n.z);
	}
	world_point = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

float narrow_band(float coordinate, float width) {
	float antialias = max(fwidth(coordinate), 0.001);
	return 1.0 - smoothstep(width, width + antialias, abs(coordinate));
}

vec3 head_markings(float vertical) {
	float side = smoothstep(0.82, 1.72, abs(rest_point.x));
	float lip = vertical + 0.48 + 0.075 * sin((rest_point.z + 18.0) * 0.39);
	float jaw = narrow_band(lip, 0.025) * side * (1.0 - smoothstep(-10.4, -8.15, rest_point.z));
	vec2 orbit = vec2((rest_point.z + 9.78) / 0.29, (vertical + 0.25) / 0.073);
	float eye = (1.0 - smoothstep(0.50, 0.92, length(orbit))) * side;
	float crown = smoothstep(0.90, 0.99, vertical);
	vec2 vent = vec2((rest_point.z + 17.65) / 0.31, (rest_point.x - 0.84) / 0.60);
	float blowhole = (1.0 - smoothstep(0.40, 1.12, length(vent))) * crown;
	return vec3(jaw, eye, blowhole);
}

float shell_relief(vec2 grain, float weathering, float mottles) {
	vec2 p = grain * 5.5;
	vec2 cell = floor(p);
	vec2 offset = vec2(skin_hash(cell + 3.1), skin_hash(cell + 8.7)) - 0.5;
	float shell = length((fract(p) - 0.5 - offset * 0.42) * vec2(1.0, 1.34));
	float rim = smoothstep(0.045, 0.135, shell) * (1.0 - smoothstep(0.17, 0.29, shell));
	float cluster = smoothstep(0.77, 0.92, weathering * 0.56 + mottles * 0.33 + skin_hash(cell) * 0.41);
	return rim * cluster * (1.0 - smoothstep(0.12, 0.55, length(fwidth(p))));
}

vec3 relief_normal(vec3 normal, vec3 view_point, float relief) {
	vec3 dx = dFdx(view_point);
	vec3 dy = dFdy(view_point);
	vec3 across = cross(dy, normal);
	vec3 along = cross(normal, dx);
	float area = dot(dx, across);
	vec3 gradient = dFdx(relief) * across + dFdy(relief) * along;
	return normalize(normal * max(abs(area), 1e-6) - sign(area) * gradient);
}

vec3 runoff(vec2 grain, float mottles, float pores) {
	float waterline = 1.0 - smoothstep(0.08, 0.92, abs(world_point.y - wet_state.w));
	float wet = clamp(max(wet_state.x, waterline), 0.0, 1.0);
	float flow = fract(rest_point.y * 0.86 + wet_state.z * 1.64 + mottles * 0.82);
	float rivulet = smoothstep(0.54, 0.83, skin_noise(vec2(grain.x * 7.4 + grain.y * 0.41, grain.y * 0.78)));
	float drip = smoothstep(0.43, 0.82, flow) * rivulet * wet;
	float foam_base = max(smoothstep(0.35, 0.92, back_normal) * 0.42, waterline * 0.62);
	float foam = foam_base * smoothstep(0.48, 0.84, mottles * 0.52 + pores * 0.48) * wet_state.y;
	return vec3(wet, drip, foam);
}

void fragment() {
	// Screen-door coverage keeps the body in the opaque depth path during fades.
	if (fade_alpha < 1.0 && skin_hash(floor(FRAGCOORD.xy)) >= fade_alpha) discard;
	vec2 grain = vec2(rest_point.z, rest_point.y + abs(rest_point.x) * 0.47);
	float mottles = skin_fbm(grain * vec2(0.42, 0.68));
	vec2 pore_uv = grain * vec2(11.5, 20.0);
	float pores = mix(skin_fbm(pore_uv * 0.55), 0.5, smoothstep(0.42, 1.25, length(fwidth(pore_uv))));
	float fold = grain.y * 47.0 + grain.x * 5.0 + mottles * 8.0;
	float wrinkle = sin(fold) * (1.0 - smoothstep(1.20, 3.10, fwidth(fold)));
	float scar_y = fract(grain.y * 0.91 + grain.x * 0.27 + mottles * 0.31) - 0.5;
	float scar = narrow_band(scar_y, 0.012) * smoothstep(0.46, 0.73, mottles) * COLOR.a;
	float shell = shell_relief(grain, COLOR.a, mottles);
	vec3 marks = head_markings(-cos(UV.y * TAU));
	NORMAL = relief_normal(normalize(NORMAL), VERTEX, pores * 0.0035 + wrinkle * 0.0015 + shell * 0.022 - scar * 0.005);
	float fresnel = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 5.0);
	vec3 water = runoff(grain, mottles, pores);
	vec3 pigment = max(vec3(0.066, 0.078, 0.087), COLOR.rgb * (0.86 + 0.22 * mottles + 0.10 * pores));
	pigment = mix(pigment, vec3(0.24, 0.23, 0.20), clamp(scar * 0.38 + shell * 0.78, 0.0, 1.0));
	pigment = mix(pigment, vec3(0.026, 0.032, 0.036), max(max(marks.x * 0.63, marks.y), marks.z * 0.82));
	ALBEDO = mix(pigment, vec3(0.53, 0.62, 0.65), water.z);
	ROUGHNESS = mix(mix(0.34, 0.18, water.x) - water.y * 0.02, 0.65, max(shell, water.z));
	SPECULAR = mix(0.29, 0.43, water.x) + 0.06 * water.y;
	CLEARCOAT = water.x * (0.13 + 0.20 * fresnel + 0.17 * water.y) * (1.0 - max(shell, water.z));
	CLEARCOAT_ROUGHNESS = mix(0.29, 0.19, water.x);
	BACKLIGHT = vec3(0.013, 0.020, 0.024) * (0.45 + 0.55 * fresnel);
}
