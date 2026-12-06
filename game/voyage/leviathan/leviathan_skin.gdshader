shader_type spatial;
render_mode depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

// Arch and side bend in radians, followed by the travelling fluke phase and amplitude.
uniform vec4 spine_pose = vec4(0.0, 0.0, 0.0, 0.0);
// Wetness, breach foam, runoff clock and the rebased world waterline.
uniform vec4 wet_state = vec4(1.0, 0.0, 0.0, 0.0);
uniform float body_half_length = 19.0;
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

void vertex() {
	rest_point = VERTEX;
	back_normal = NORMAL.y;
	// Keep these coefficients in sync with the skin sockets in LeviathanMeshBuilder.
	float z_norm = 2.0 * UV.x - 1.0;
	float t = clamp((z_norm - 0.10) / 0.90, 0.0, 1.0);
	float tail = t * t * (3.0 - 2.0 * t);
	float wave = spine_pose.z - 3.2 * t;
	vec2 phase = vec2(wave + 0.75, wave);
	vec2 bend = vec2(0.42 * spine_pose.y, -0.40 * spine_pose.x);
	vec2 fluke = vec2(0.12, 0.32) * spine_pose.w;
	VERTEX.xy += body_half_length * (bend * z_norm * z_norm + fluke * tail * sin(phase));
	// Inverse transpose of the centerline shear transforms the normals into the animated surface.
	vec2 slope = 2.0 * bend * z_norm + (fluke / 0.90) *
			(6.0 * t * (1.0 - t) * sin(phase) - 3.2 * tail * cos(phase));
	NORMAL = normalize(vec3(NORMAL.xy, NORMAL.z - dot(NORMAL.xy, slope)));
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
	float foam_base = max(smoothstep(0.28, 0.89, back_normal) * 0.82, waterline * 0.57);
	float foam = foam_base * smoothstep(0.39, 0.82, mottles * 0.69 + pores * 0.42) * wet_state.y;
	return vec3(wet, drip, foam);
}

void fragment() {
	// Screen-door coverage keeps the body in the opaque depth path during fades.
	if (fade_alpha < 1.0 && skin_hash(floor(FRAGCOORD.xy)) >= fade_alpha) discard;
	vec2 grain = vec2(rest_point.z, rest_point.y + abs(rest_point.x) * 0.47);
	float mottles = skin_noise(grain * vec2(0.66, 0.94));
	vec2 pore_uv = grain * vec2(13.5, 24.0);
	float pores = mix(skin_noise(pore_uv), 0.5, smoothstep(0.42, 1.25, length(fwidth(pore_uv))));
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
