const int PARTICLE_STROKE = 0;
const int PARTICLE_HAZE = 1;
const int PARTICLE_LITTER = 2;
const int BIRTH_ATTEMPTS = 3;
const float VIEW_MARGIN = 1.20;
const float PERIPHERAL_BIRTH_SHARE = 0.14;
const float UPWIND_LEAD_SECONDS = 0.45;
const float STROKE_LENGTH_BREEZE = 4.0;
const float STROKE_LENGTH_GALE = 11.0;
const float HAZE_LENGTH_BREEZE = 7.0;
const float HAZE_LENGTH_GALE = 17.0;
const float STRAIGHT_BRUSH_MARK = 1.0;

uniform int particle_kind : hint_enum("Stroke", "Haze", "Litter") = 0;
uniform mat3 ribbon_camera_basis;
uniform vec2 ribbon_view_slope = vec2(0.9, 0.55);
uniform float ribbon_motion_scale : hint_range(0.5, 1.0) = 0.84;
uniform float ribbon_length_scale : hint_range(1.0, 3.0, 0.1) = 2.5;

float next_random(inout uint seed) {
	seed = seed * 1664525u + 1013904223u;
	return float(seed >> 8u) / 16777216.0;
}

vec3 random_birth(vec3 randoms, vec3 eye) {
	float radius = sqrt(mix(ribbon_range.x * ribbon_range.x, ribbon_range.y * ribbon_range.y, randoms.y));
	if (randoms.z < PERIPHERAL_BIRTH_SHARE) {
		float angle = TAU * randoms.x;
		float lift = randoms.z / PERIPHERAL_BIRTH_SHARE - 0.5;
		return eye + normalize(vec3(cos(angle), lift * 0.65, sin(angle))) * radius;
	}
	vec2 screen = vec2(randoms.x, (randoms.z - PERIPHERAL_BIRTH_SHARE) / (1.0 - PERIPHERAL_BIRTH_SHARE)) * 2.0 - 1.0;
	vec3 ray = ribbon_camera_basis * vec3(screen * ribbon_view_slope * VIEW_MARGIN, -1.0);
	vec3 lead = vec3(air_velocity.x, 0.0, air_velocity.y) * UPWIND_LEAD_SECONDS;
	lead *= min(1.0, radius * 0.34 / max(length(lead), 0.001));
	return eye + normalize(normalize(ray) * radius - lead) * radius;
}

bool clear_tower_birth(vec3 point) {
	return distance(point.xz, tower_base_radius.xz) > cylinder_radius(point.y);
}

bool clear_birth(vec3 point) {
	return coastal_elevation(point) > 0.1 && clear_tower_birth(point) && obstacle_gap(point) > ROUTE_CLEARANCE_M;
}

float stroke_length(float speed) {
	float strength = smoothstep(4.0, 20.0, speed);
	if (particle_kind == PARTICLE_HAZE) {
		return mix(HAZE_LENGTH_BREEZE, HAZE_LENGTH_GALE, strength);
	}
	return mix(STROKE_LENGTH_BREEZE, STROKE_LENGTH_GALE, strength);
}

