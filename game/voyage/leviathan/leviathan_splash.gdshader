shader_type spatial;
render_mode skip_vertex_transform, blend_mix, depth_draw_never, cull_disabled, unshaded;

uniform sampler2D depth_texture : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec3 splash_sky_fill = vec3(0.45, 0.56, 0.62);
uniform vec3 splash_sun_color = vec3(0.95, 0.92, 0.86);
uniform vec3 splash_sun_dir = vec3(0.30, 0.70, 0.50);
uniform float splash_clock = 0.0;
uniform float sea_level_y = 0.0;

// INSTANCE_CUSTOM holds opacity, normalized age, seed and the mode divided by three.
varying flat vec4 particle;
varying flat vec2 sheet_size;
varying vec3 spray_world;
varying float spray_view_depth;

const int ERUPTION = 0;
const int CURTAIN = 1;
const int CROWN = 2;
const int CREST = 3;
const mat2 ROTATE_PLUME = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));
const mat2 ROTATE_FOAM = mat2(vec2(0.60, -0.80), vec2(0.80, 0.60));

int spray_mode(float packed_mode) {
	return int(floor(packed_mode * 3.0 + 0.5));
}

float spray_hash(vec2 p) {
	p = fract(p * vec2(234.34, 435.345));
	p += dot(p, p + 34.23);
	return fract(p.x * p.y);
}

float spray_noise(vec2 p) {
	vec2 cell = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(spray_hash(cell), spray_hash(cell + vec2(1.0, 0.0)), f.x),
			mix(spray_hash(cell + vec2(0.0, 1.0)), spray_hash(cell + vec2(1.0)), f.x), f.y);
}

float spray_fbm(vec2 p) {
	vec2 first = ROTATE_PLUME * p;
	vec2 second = ROTATE_FOAM * (first * 2.11 + vec2(3.1, -2.4));
	vec2 third = ROTATE_PLUME * (second * 2.07 + vec2(-1.7, 4.3));
	return 0.52 * spray_noise(first) + 0.31 * spray_noise(second) + 0.17 * spray_noise(third);
}

vec3 unit_or(vec3 v, vec3 fallback) {
	float magnitude_squared = dot(v, v);
	return magnitude_squared > 1e-6 ? v * inversesqrt(magnitude_squared) : fallback;
}

void vertex() {
	particle = INSTANCE_CUSTOM;
	int mode = spray_mode(particle.w);
	vec3 origin = MODEL_MATRIX[3].xyz;
	vec3 side = MODEL_MATRIX[0].xyz;
	vec3 axis = MODEL_MATRIX[1].xyz;
	vec3 lean = MODEL_MATRIX[2].xyz;
	sheet_size = vec2(length(side), length(axis));
	float height = sheet_size.y;
	vec3 tangent = unit_or(side, vec3(1.0, 0.0, 0.0));
	vec3 preferred_up = unit_or(axis, vec3(0.0, 1.0, 0.0));
	vec3 eye = unit_or(CAMERA_POSITION_WORLD - origin, vec3(0.0, 0.0, 1.0));
	vec3 camera_right = unit_or(cross(preferred_up, eye), tangent);
	if (dot(tangent, camera_right) < 0.0) camera_right = -camera_right;
	vec3 right = normalize(mix(camera_right, tangent, mode == CREST ? 0.24 : 0.11));
	vec3 camera_up = unit_or(cross(eye, right), preferred_up);
	if (dot(camera_up, preferred_up) < 0.0) camera_up = -camera_up;
	vec3 up = normalize(mix(camera_up, preferred_up, 0.54));
	float pivot = mode == CURTAIN ? -0.42 : (mode == CROWN ? 0.0 : (mode == ERUPTION ? 0.42 : 0.33));
	float stream = mode == CURTAIN ? 0.5 - VERTEX.y : VERTEX.y + 0.5;
	spray_world = origin + right * (VERTEX.x * sheet_size.x) + up * ((VERTEX.y + pivot) * height)
			+ lean * (stream * stream * height * 0.32);
	VERTEX = (VIEW_MATRIX * vec4(spray_world, 1.0)).xyz;
	spray_view_depth = -VERTEX.z;
}

float sheet_mask(vec2 uv, int mode, float life, float billow, float lace) {
	float v = uv.y;
	float width = mix(0.78, 0.29, v) * mix(0.86, 1.13, billow);
	vec2 ellipse = vec2(uv.x / width, (v - 0.43) / 0.46);
	float porous = smoothstep(0.27, 0.74, billow * 0.72 + lace * 0.42);
	if (mode == CURTAIN) {
		ellipse = vec2(uv.x / mix(0.58, 0.35, v), (v - 0.44) / 0.56);
		porous *= smoothstep(0.30, 0.68, lace + 0.20 * billow);
	}
	if (mode >= CROWN) {
		float crest = mode == CREST ? 0.66 : 0.42;
		ellipse = vec2(uv.x / mix(crest + 0.17, crest, v), (v - 0.38) / 0.43);
		porous *= smoothstep(0.20, 0.64, lace);
	}
	float edge = length(ellipse) + (0.53 - billow) * mix(0.54, 0.83, life);
	return porous * (1.0 - smoothstep(0.35, 1.04, edge));
}

float lifted_drops(vec2 uv, float seed, float life, float direction) {
	float droplets = 0.0;
	for (int index = 0; index < 4; index++) {
		float pick = spray_hash(vec2(seed * 39.0 + float(index) * 8.1, 6.1));
		float speed = spray_hash(vec2(seed * 73.0 + float(index) * 6.7, 9.3));
		float age = clamp(life * (0.82 + speed * 0.47) - pick * 0.17, 0.0, 1.0);
		float lift = 4.0 * age * (1.0 - age);
		vec2 position = vec2((pick - 0.5) * 1.27 + direction * age * 0.21, 0.24 + (0.49 + 0.11 * speed) * lift);
		vec2 delta = uv - position;
		vec2 velocity = normalize(vec2(direction * 0.23, (1.0 - 2.0 * age) * 1.52));
		float r = length(vec2(dot(delta, velocity) * 0.52, dot(delta, vec2(-velocity.y, velocity.x)) * 1.6));
		float size = mix(0.019, 0.042, speed) * (1.0 - age * 0.39);
		droplets = max(droplets, 1.0 - smoothstep(size * 0.34, size, r));
	}
	return droplets;
}

vec3 particle_shape(vec2 uv, int mode) {
	if (mode == CROWN && sheet_size.x < 1.1) {
		float droplet = length(vec2(uv.x * 1.64, (uv.y - 0.56) * 2.12));
		float bead = 1.0 - smoothstep(0.10, 0.92, droplet);
		return vec3(bead * 0.91, bead, 0.0);
	}
	float life = particle.y;
	float seed = particle.z;
	float direction = seed > 0.5 ? 1.0 : -1.0;
	float curl = uv.x - direction * uv.y * uv.y * mix(0.16, 0.28, life);
	float clock = splash_clock * 0.85 + seed * 13.7;
	vec2 flow = vec2(curl * 4.3 - direction * clock * 0.64, uv.y * 4.6 - life * 2.25);
	if (mode == ERUPTION) {
		float aspect = clamp(sheet_size.y / max(0.55, sheet_size.x), 1.0, 8.0);
		flow.x += sin(uv.y * (3.5 + aspect) - clock + curl * 2.3) * 0.72;
		flow.y = uv.y * (3.8 + aspect * 1.6) - clock * 0.89;
	}
	if (mode == CURTAIN) flow = vec2(curl * 6.2 + seed * 5.0, uv.y * 4.4 - splash_clock * 2.0);
	float billow = spray_fbm(flow + seed * 7.7);
	float lace = spray_fbm(flow * vec2(2.3, 2.0) + vec2(-1.8, -clock * 1.14));
	float shape = sheet_mask(vec2(curl, uv.y), mode, life, billow, lace) * (mode == ERUPTION ? 0.95 : 0.80);
	float drops = mode >= CROWN && uv.y > 0.24 ? lifted_drops(uv, seed, life, direction) : 0.0;
	return vec3(shape, drops, lace);
}

float scene_softness(float raw_depth, vec2 screen_uv, mat4 inverse_projection, float meters) {
	if (raw_depth <= 0.0) return 1.0;
	vec4 view_point = inverse_projection * vec4(screen_uv * 2.0 - 1.0, raw_depth, 1.0);
	float other_depth = -view_point.z / max(abs(view_point.w), 1e-5);
	return smoothstep(0.0, meters, other_depth - spray_view_depth);
}

vec3 maritime_scatter(vec3 ray, float height, vec3 spray, int mode) {
	float forward_scatter = pow(max(0.0, dot(ray, -splash_sun_dir)), 3.0);
	vec3 pigment = mix(vec3(0.52, 0.65, 0.70), vec3(0.93, 0.97, 0.99),
			clamp(height * 0.65 + spray.y * 0.64 + spray.z * 0.27, 0.0, 1.0));
	float shadow = mode == ERUPTION ? mix(0.68, 1.0, height + spray.z * 0.24) : 1.0;
	return pigment * shadow * (splash_sky_fill * (1.21 + 0.32 * height) + splash_sun_color * (0.24 + 0.43 * forward_scatter));
}

void fragment() {
	int mode = spray_mode(particle.w);
	float v = mode == CURTAIN ? UV.y : 1.0 - UV.y;
	float u = UV.x * 2.0 - 1.0;
	float radial = length(vec2(u, v * 2.0 - 1.0));
	if (radial >= 0.94 || particle.x <= 0.01) discard;
	float border = 1.0 - smoothstep(0.28, 0.94, radial);
	border *= border;
	vec3 away = spray_world - CAMERA_POSITION_WORLD;
	float distance_m = length(away);
	float range_fade = smoothstep(2.0, 7.0, distance_m) * (1.0 - smoothstep(470.0, 700.0, distance_m));
	float surface_fade = smoothstep(-0.75, 0.30, spray_world.y - sea_level_y);
	float alpha = particle.x * range_fade * surface_fade;
	if (alpha * border <= 0.012) discard;
	vec3 spray = particle_shape(vec2(u, v), mode);
	alpha *= max(spray.x, spray.y) * border;
	if (alpha <= 0.012) discard;
	float scene_depth = textureLod(depth_texture, SCREEN_UV, 0.0).r;
	alpha *= scene_softness(scene_depth, SCREEN_UV, INV_PROJECTION_MATRIX, mode == ERUPTION ? 2.6 : 1.55);
	if (alpha <= 0.012) discard;
	ALBEDO = maritime_scatter(away / max(distance_m, 0.001), v, spray, mode);
	ALPHA = min(alpha, mode == ERUPTION ? 0.78 : 0.71);
}
