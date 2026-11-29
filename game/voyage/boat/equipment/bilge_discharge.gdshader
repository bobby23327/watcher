shader_type spatial;
render_mode cull_disabled, shadows_disabled;

const float GRAVITY = 9.81;
const float FLIGHT_SECONDS = 0.55;
const float FULL_RADIUS_METERS = 0.013;
const float FULL_LAUNCH_METERS_PER_SECOND = 1.9;

uniform float flow_scale : hint_range(0.0, 1.0) = 0.0;
uniform float flow_cycle : hint_range(0.0, 1.0) = 0.0;

varying float flight;

void vertex() {
	flight = (VERTEX.y + 1.0) * 0.5;
	float seconds = flight * FLIGHT_SECONDS;
	vec3 down = -vec3(MODEL_MATRIX[0].y, MODEL_MATRIX[1].y, MODEL_MATRIX[2].y);
	vec3 launch_direction = normalize(vec3(1.0, -0.10, 0.02));
	float initial_speed = mix(0.7, FULL_LAUNCH_METERS_PER_SECOND, sqrt(flow_scale));
	vec3 initial = launch_direction * initial_speed;
	vec3 velocity = initial + down * (GRAVITY * seconds);
	float speed = length(velocity);
	vec3 axis = speed >= 0.1 ? velocity / speed : launch_direction;
	vec3 reference = abs(axis.z) < 0.95 ? vec3(0.0, 0.0, 1.0) : vec3(0.0, 1.0, 0.0);
	vec3 right = normalize(cross(axis, reference));
	vec3 radial = right * VERTEX.x + cross(axis, right) * VERTEX.z;
	float radius = FULL_RADIUS_METERS * sqrt(flow_scale * FULL_LAUNCH_METERS_PER_SECOND / max(speed, 0.1));
	VERTEX = initial * seconds + down * (0.5 * GRAVITY * seconds * seconds) + radial * radius;
	NORMAL = normalize(radial);
}

void fragment() {
	float ripple = 0.5 + 0.5 * sin(TAU * (6.0 * flight - 4.0 * flow_cycle + 2.0 * UV.x));
	ALBEDO = mix(vec3(0.19, 0.40, 0.46), vec3(0.60, 0.76, 0.80), ripple * 0.65);
	ROUGHNESS = 0.19 + ripple * 0.09;
	SPECULAR = 0.70;
}
