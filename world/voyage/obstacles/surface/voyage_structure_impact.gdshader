shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never;

#include "res://game/voyage/boat/launch_spray_sheet.gdshaderinc"

uniform vec2 impact_wind;
uniform vec2 impact_fade_m = vec2(150.0, 300.0);

const vec2 FAN_HEIGHT_M = vec2(0.37, 4.6);
const vec2 FAN_WIDTH_M = vec2(0.83, 4.1);
const float STORM_THROW_HEIGHT_M = 4.7;
const float STORM_THROW_WIDTH_M = 2.8;
const vec2 DROP_RADIUS_M = vec2(0.023, 0.089);
const vec2 DROP_VISIBILITY_M = vec2(36.0, 74.0);
const vec2 WETLINE_FEATHER_M = vec2(-0.028, 0.095);
const float MINIMUM_COVERAGE = 0.007;
const float WIND_TRANSPORT = 0.088;
const vec3 SPRAY_PIGMENT = vec3(0.73, 0.84, 0.88);

varying flat float spray_part;
varying flat float spray_opacity;
varying flat float spray_life;
varying flat float spray_shape;
varying flat float spray_drive;
varying flat mat3 axes_in_view;
varying float water_clearance;
varying vec3 positive_scatter;
varying vec3 negative_scatter;

float hash_drop(float value) {
	return fract(sin(value * 53.719 + 7.34) * 17231.419);
}

vec3 outward_wind(vec3 outward) {
	vec3 wind = vec3(impact_wind.x, 0.0, impact_wind.y);
	return wind - outward * min(dot(wind, outward), 0.0);
}

vec3 fan_point(vec3 root, mat3 axes, vec3 point, vec4 phase, vec3 wind) {
	float lip = pow(point.y, 1.3);
	float drive = smoothstep(0.36, 0.95, phase.y);
	float width = mix(FAN_WIDTH_M.x, FAN_WIDTH_M.y, phase.y) + drive * STORM_THROW_WIDTH_M;
	float height = mix(FAN_HEIGHT_M.x, FAN_HEIGHT_M.y, phase.y) + drive * STORM_THROW_HEIGHT_M;
	float crown_lag = drive * 0.11 * (point.x * (phase.z < 0.5 ? -1.0 : 1.0) + 0.5);
	float launch = smoothstep(0.0, 0.25 + crown_lag, phase.x) * (1.0 - smoothstep(0.47 + crown_lag, 1.0, phase.x));
	float drift = phase.x * phase.x;
	float wing = 1.0 - 4.0 * point.x * point.x;
	float throw = lip * (0.17 + 0.48 * drift) * height + lip * wing * width * 0.13;
	float base = mix(clamp(phase.w, -0.31, 0.56), 0.0, smoothstep(0.18, 0.61, phase.x));
	float rake = (phase.z - 0.5) * height * drive * lip * 0.29;
	return root + axes[0] * (point.x * width * mix(0.68, 1.16, lip) + rake)
		+ axes[1] * (point.y * height * launch + (1.0 - point.y) * base)
		+ axes[2] * throw + wind * (WIND_TRANSPORT * drift * lip);
}

vec3 drop_point(vec3 root, mat3 axes, float part, vec4 phase, vec3 wind,
		out vec3 velocity, out float radius, out float opacity) {
	float bead = hash_drop(part + phase.z * 11.713);
	float turn = hash_drop(part * 1.822 + phase.z * 18.013) * 2.0 - 1.0;
	float lag = mix(0.10, 0.31, hash_drop(bead + part * 0.37));
	float flight = mix(0.53, 0.83, bead);
	float travel = clamp((phase.x - lag) / flight, 0.0, 1.0);
	float rise = mix(0.31, 4.25, phase.y) * mix(0.42, 1.02, bead);
	vec3 spread = axes[0] * turn * mix(0.89, 3.4, phase.y) + axes[2] * mix(0.65, 4.1, bead) * mix(0.43, 1.0, phase.y);
	vec3 drift = wind * (WIND_TRANSPORT * travel * travel * mix(0.65, 1.35, bead));
	velocity = spread + axes[1] * (4.0 * rise * (1.0 - 2.0 * travel)) + drift;
	radius = mix(DROP_RADIUS_M.x, DROP_RADIUS_M.y, phase.y) * mix(0.49, 1.3, bead);
	opacity = smoothstep(0.0, 0.11, travel) * (1.0 - smoothstep(0.65, 1.0, travel));
	return root + 0.15 * turn * axes[0] + spread * travel + drift + axes[1] * (4.0 * rise * travel * (1.0 - travel));
}

vec3 project_drop(vec3 point, vec3 velocity, vec2 quad, float radius, mat4 view, mat4 projection,
		float viewport_height, inout float opacity) {
	vec3 view_point = (view * vec4(point, 1.0)).xyz;
	vec2 direction = normalize((mat3(view) * velocity).xy + vec2(0.0003, 0.0007));
	vec2 across = vec2(direction.y, -direction.x);
	float travel_stretch = 1.3 + 0.10 * length(velocity);
	float pixel_m = 2.0 * abs((projection * vec4(view_point, 1.0)).w)
		/ (abs(projection[1][1]) * viewport_height);
	float drawn = max(radius, 0.78 * pixel_m);
	opacity *= pow(radius / drawn, 2.0);
	return view_point + vec3(drawn * (quad.x * across + travel_stretch * quad.y * direction), 0.0);
}

void vertex() {
	vec4 phase = INSTANCE_CUSTOM;
	vec3 root = MODEL_MATRIX[3].xyz;
	mat3 axes = mat3(normalize(MODEL_MATRIX[0].xyz), normalize(MODEL_MATRIX[1].xyz), normalize(MODEL_MATRIX[2].xyz));
	vec3 wind = outward_wind(axes[2]);
	float distance_m = distance(root, INV_VIEW_MATRIX[3].xyz);
	float fade = 1.0 - smoothstep(impact_fade_m.x, impact_fade_m.y, distance_m);
	spray_part = UV2.x;
	spray_life = phase.x;
	spray_shape = step(0.5, phase.z);
	spray_drive = phase.y;
	axes_in_view = mat3(VIEW_MATRIX) * axes;
	if (spray_part < 0.5) {
		vec3 point = fan_point(root, axes, VERTEX, phase, wind);
		spray_opacity = fade * mix(0.63, 0.97, phase.y) * smoothstep(0.014, 0.12, phase.x)
			* (1.0 - smoothstep(0.54, 0.99, phase.x));
		water_clearance = point.y - root.y - phase.w;
		VERTEX = (VIEW_MATRIX * vec4(point, 1.0)).xyz;
	} else {
		vec3 velocity;
		float radius;
		vec3 point = drop_point(root, axes, spray_part, phase, wind, velocity, radius, spray_opacity);
		spray_opacity *= fade * (1.0 - smoothstep(DROP_VISIBILITY_M.x, DROP_VISIBILITY_M.y, distance_m));
		water_clearance = point.y - root.y - phase.w;
		VERTEX = project_drop(point, velocity, VERTEX.xy - vec2(0.0, 0.5), radius,
			VIEW_MATRIX, PROJECTION_MATRIX, VIEWPORT_SIZE.y, spray_opacity);
	}
	NORMAL = axes_in_view[2];
}

void fragment() {
	float visible = spray_opacity * smoothstep(WETLINE_FEATHER_M.x, WETLINE_FEATHER_M.y, water_clearance);
	if (visible < MINIMUM_COVERAGE) discard;
	float coverage;
	if (spray_part < 0.5) {
		LaunchSpraySheet sheet = sample_launch_sheet(UV, spray_life, spray_shape);
		float root_falloff = smoothstep(0.63, 0.97, UV.y) * smoothstep(0.25, 0.63, spray_life);
		float density = mix(0.86, 0.67, smoothstep(0.34, 0.89, spray_drive));
		coverage = smoothstep(0.02, density, sheet.coverage) * (1.0 - root_falloff);
		positive_scatter = sheet.positive;
		negative_scatter = sheet.negative;
	} else {
		vec2 ellipse = UV * 2.0 - 1.0;
		coverage = 1.0 - smoothstep(0.12, 1.0, dot(ellipse, ellipse));
		positive_scatter = vec3(0.64);
		negative_scatter = vec3(0.51);
	}
	ALPHA = visible * coverage;
	if (ALPHA < MINIMUM_COVERAGE) discard;
	ALBEDO = SPRAY_PIGMENT;
	EMISSION = vec3(0.020, 0.028, 0.035) * (0.55 + 0.45 * coverage);
	ROUGHNESS = 0.82;
}

void light() {
	vec3 direction = transpose(axes_in_view) * LIGHT;
	vec3 response = mix(negative_scatter, positive_scatter, step(vec3(0.0), direction));
	float backlight = 0.26 * pow(max(0.0, -dot(VIEW, LIGHT)), 3.0) * (1.0 - 0.55 * ALPHA);
	DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * (dot(direction * direction, response) + backlight) / PI;
}
