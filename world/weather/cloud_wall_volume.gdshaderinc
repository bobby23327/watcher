// Coordinates follow the travelling front. Z runs along the shelf and Y is altitude in kilometres.
const float WALL_MIN_BASE_KM = 0.030;
const float WALL_FRONT_RELIEF_KM = 2.15;
const float WALL_SKIN_KM = 0.025;
const float WALL_RAIN_TOP_KM = 0.63;
const float WALL_RAIN_REACH_KM = 26.0;

vec3 wall_coordinates(vec3 world) {
	vec2 tangent = vec2(-cloud_wall_front.y, cloud_wall_front.x);
	return vec3(cloud_wall_depth(world.xz), world.y, dot(world.xz + cloud_wall_motion.xy, tangent));
}

vec2 wall_halfspace(vec2 span, float at_eye, float along_ray) {
	if (abs(along_ray) < 0.000001) { return at_eye < 0.0 ? vec2(1.0, 0.0) : span; }
	float crossing = -at_eye / along_ray;
	if (along_ray > 0.0) { span.x = max(span.x, crossing); }
	else { span.y = min(span.y, crossing); }
	return span;
}

vec2 wall_bounds(vec3 eye, vec3 ray, float limit_km, float near_depth, float base) {
	float flat_depth = cloud_wall_front.z - dot(eye.xz, cloud_wall_front.xy);
	vec2 span = wall_halfspace(vec2(0.0, limit_km), flat_depth + CLOUD_WALL_BEND_KM - near_depth,
			-dot(ray.xz, cloud_wall_front.xy));
	return wall_halfspace(span, eye.y - base, ray.y);
}

float wall_lip(vec2 section, vec2 centre, vec2 radii) {
	return (length((section - centre) / radii) - 1.0) * radii.y;
}

vec2 wall_skin_noise(vec3 q, float cycle, float lod) {
	float roll = TAU * 37.0 * cycle + 2.6 * q.x + 0.71 * q.z;
	vec3 uv = q * vec3(0.67, 1.18, 0.27) + vec3(0.08 * cos(roll), 0.09 * sin(roll), 0.0);
	uv += vec3(-9.0, -21.0, 3.0) * cycle + vec3(cloud_wall_motion.w);
	return textureLod(billows, uv, lod).rg - 0.5;
}

float wall_field(vec3 world, float lod) {
	vec3 q = wall_coordinates(world);
	float cycle = cloud_wall_motion.z / CLOUD_WALL_LOOP_SECONDS;
	float phase = TAU * (cloud_wall_motion.w - 5.0 * cycle);
	float swell = sin(0.43 * q.z + 0.28 * q.x + phase) + 0.42 * sin(1.10 * q.z - phase);
	vec3 uv = q * vec3(0.15, 0.24, 0.073) + cycle * vec3(-2.0, -3.0, 1.0);
	vec2 broad = textureLod(billows, uv + cloud_wall_motion.w, lod).rg - 0.5;
	vec2 skin = wall_skin_noise(q, cycle, lod);
	float upright = min(max(q.y, 0.12), 3.6);
	vec2 section = vec2(q.x + 0.16 * swell + 0.46 * broad.x,
			q.y - upright * (0.075 * swell + 0.13 * broad.y));
	float scud = smoothstep(0.12, 0.35, skin.x + 0.16 * swell + 0.12 * skin.y);
	float floor_km = 0.185 + 0.025 * swell - 0.142 * scud;
	float body = max(floor_km - q.y, 0.21 + min(0.17 * q.y, 1.3) - section.x);
	float low = wall_lip(section, vec2(0.17, 0.405), vec2(0.63, 0.205));
	float middle = wall_lip(section, vec2(0.48, 1.04 + 0.10 * swell), vec2(1.23, 0.46));
	float shoulder = wall_lip(section, vec2(0.91, 2.53 + 0.21 * swell), vec2(1.93, 1.08));
	body = joined_clouds(joined_clouds(joined_clouds(body, shoulder, 0.25), middle, 0.16), low, 0.075);
	float folds = (0.032 + 0.14 * min(q.y, 2.5)) * (skin.x + 0.28 * skin.y);
	return max(WALL_MIN_BASE_KM - q.y, body - folds);
}

// A ray down the length of the front may graze cloud for tens of kilometres. The growing minimum
// footprint bounds work there; the wide semispace clip still gives short, fine steps at the near lip.
vec2 wall_cloud_hit(vec3 eye, vec3 ray, vec2 span) {
	float t = span.x, moment = 0.0, opacity = 0.0;
	for (int i = 0; i < 36; i++) {
		if (t >= span.y || opacity > 0.995) { break; }
		vec3 p = eye + ray * t;
		float field = wall_field(p, 1.6 * smoothstep(3.5, 26.0, t));
		float skin = WALL_SKIN_KM + min(max(p.y, 0.0), 2.0) * 0.047;
		float density = 1.0 - smoothstep(-skin, skin, field);
		float footprint = max(0.026 + 0.005 * min(t, 12.0), 0.22 * (t - span.x));
		float step_km = min(span.y - t, max(footprint, 0.77 * (field - skin)));
		float weight = (1.0 - opacity) * (1.0 - exp(-density * 24.0 * step_km));
		moment += weight * (t + min(0.5 * step_km, skin));
		opacity += weight;
		t += step_km;
	}
	return vec2(moment / max(opacity, 0.00001), opacity);
}

vec3 wall_normal(vec3 p, float distance_km) {
	float relief = mix(0.027, 0.14, smoothstep(0.7, 16.0, distance_km));
	vec2 d = vec2(relief, -relief);
	float lod = 1.6 * smoothstep(3.5, 26.0, distance_km);
	vec3 grad = d.xyy * wall_field(p + d.xyy, lod) + d.yyx * wall_field(p + d.yyx, lod)
			+ d.yxy * wall_field(p + d.yxy, lod) + d.xxx * wall_field(p + d.xxx, lod);
	return grad * inversesqrt(max(dot(grad, grad), 0.00000001));
}

vec3 wall_cloud_radiance(vec3 p, vec3 ray, float distance_km, CloudLighting light) {
	vec3 n = wall_normal(p, distance_km);
	float recess = wall_field(p + 0.30 * light.source, 1.0);
	float opening = smoothstep(-0.25, 0.17, recess);
	float incidence = smoothstep(-0.18, 0.91, dot(n, light.source));
	float sky = smoothstep(-0.90, 0.64, n.y);
	float face = 0.18 + 0.46 * sky + 0.30 * opening;
	vec3 reflected = light.ambient * vec3(0.77, 0.83, 0.91) * face;
	float skim = pow(1.0 - abs(dot(n, ray)), 3.0) * smoothstep(-0.36, 0.53, n.y);
	vec3 daylight = reflected + light.direct * (0.31 * incidence + 0.095 * skim) * opening;
	float edge_light = 1.0 - smoothstep(0.02, 1.50, cloud_wall_depth(p.xz));
	vec3 air = mix(daylight, light.haze * 0.65, 0.26 * (1.0 - exp(-0.032 * distance_km)));
	return air * mix(0.003, 1.0, edge_light) + world_discharge_scatter(p) * (0.38 + 0.46 * opening);
}

float wall_rain_density(vec3 p) {
	vec3 q = wall_coordinates(p);
	float cycle = cloud_wall_motion.z / CLOUD_WALL_LOOP_SECONDS;
	vec2 fetch = vec2(q.z * 0.080, q.x * 0.135) + cloud_wall_motion.w;
	float lanes = textureLod(vapor, fetch + cycle * vec2(1.0, -2.0), 1.0).r;
	float streaks = textureLod(vapor, fetch * vec2(6.8, 1.8) + vec2(0.19, -0.12) * q.y, 1.0).r;
	float fringe = smoothstep(0.15, 1.55, q.x + 1.1 * (lanes - 0.5));
	float rain = 0.075 + 2.5 * smoothstep(0.29, 0.68, lanes + 0.25 * (streaks - 0.5));
	return fringe * rain;
}

vec2 wall_rain_hit(vec3 eye, vec3 ray, vec2 span) {
	float length_km = min(WALL_RAIN_REACH_KM, span.y - span.x);
	if (length_km <= 0.0) { return vec2(0.0); }
	float moment = 0.0, opacity = 0.0;
	for (int i = 0; i < 6; i++) {
		vec2 u = vec2(float(i), float(i + 1)) / 6.0;
		vec2 endpoints = span.x + length_km * u * u;
		float mid = 0.5 * (endpoints.x + endpoints.y);
		float density = wall_rain_density(eye + ray * mid);
		float weight = (1.0 - opacity) * (1.0 - exp(-density * (endpoints.y - endpoints.x)));
		moment += mid * weight;
		opacity += weight;
		if (opacity > 0.995) { break; }
	}
	return vec2(moment / max(opacity, 0.00001), opacity);
}

vec4 cloud_wall_layer(vec3 eye, vec3 ray, float limit_km, out float depth_km) {
	vec2 span = wall_bounds(eye, ray, limit_km, -WALL_FRONT_RELIEF_KM, WALL_MIN_BASE_KM);
	vec2 body = wall_cloud_hit(eye, ray, span);
	float rain_limit = body.y > 0.0 ? min(limit_km, body.x) : limit_km;
	vec2 rain_span = wall_bounds(eye, ray, rain_limit, -0.42, 0.0);
	vec2 rain = wall_rain_hit(eye, ray, wall_halfspace(rain_span, WALL_RAIN_TOP_KM - eye.y, -ray.y));
	float body_weight = (1.0 - rain.y) * body.y;
	float opacity = body_weight + rain.y;
	depth_km = (rain.x * rain.y + body.x * body_weight) / max(opacity, 0.00001);
	if (opacity <= 0.00001) { return vec4(0.0); }
	CloudLighting light = cloud_lighting(ray);
	vec3 color = vec3(0.0);
	if (rain.y > 0.0) {
		vec3 p = eye + ray * rain.x;
		float edge = 1.0 - smoothstep(0.20, 2.60, cloud_wall_depth(p.xz));
		color = rain.y * (light.ambient * mix(0.002, 0.28, edge) + 0.28 * world_discharge_scatter(p));
	}
	if (body_weight > 0.0) {
		color += body_weight * wall_cloud_radiance(eye + ray * body.x, ray, body.x, light);
	}
	return vec4(color, opacity);
}
