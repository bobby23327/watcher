#define MODEL_PAINT_OPTICAL
#include "res://world/weather/launch_waterline.gdshaderinc"
#include "res://game/voyage/boat/launch_spray_sheet.gdshaderinc"

uniform sampler2D spray_atlas : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D overwash_atlas : source_color, filter_linear_mipmap, repeat_disable;
uniform bool surface_foam;
uniform bool sheet_spray;
uniform float spray_clock;

const float FAN = 0.0;
const float STREAK = 1.0;
const float BEADS = 3.0;
const float OVERWASH_CURL = 4.0;
const float OVERWASH_PLUME = 5.0;
const float OVERWASH_MIST = 7.0;
const float BOW_IMPACT_CURL = 8.0;
const float BOW_TIP_TURN = 0.25; // Maximum horizontal turn at the lip, in radians.
const float BOW_OUTWARD_LEAN = 0.38;
const float BOW_AFT_SWEEP = 0.30;
const float BOW_CAMBER = 0.28; // Depth of the bowed sheet as a fraction of its width.
const float GRAVITY = 9.81;
const float PLATING_FADE_IN = 0.015;
const float PLATING_FADE_OUT = 0.085;
const float MINIMUM_COVERAGE = 0.008;
const float SHEET_ROOT_RISE = 0.44;

varying flat vec2 atlas_cell;
varying flat float flip_u;
varying flat float opacity;
varying flat float texture_phase;
varying flat float sprite_atlas;
varying flat float spray_life;
varying flat mat3 spray_frame;
varying vec3 hull_point;
varying vec3 positive_light;
varying vec3 negative_light;

vec3 film_position(vec3 quad_vertex, mat4 model, float age, float life) {
	float growth = mix(0.75, 1.18, life);
	return model[3].xyz + model[2].xyz * age
			+ growth * (model[0].xyz * quad_vertex.x + model[1].xyz * quad_vertex.y)
			+ vec3(0.0, -0.1 * life * life, 0.0);
}

vec3 bow_sheet_offset(vec3 vertex, mat4 model, mat4 view, vec3 eye_ray, float side, out mat3 frame) {
	vec3 right = normalize(model[0].xyz);
	vec3 up = vec3(0.0, 1.0, 0.0);
	vec3 outward = right * side;
	vec3 across = normalize(right + side * BOW_AFT_SWEEP * cross(right, up));
	vec3 front = cross(across, up);
	vec3 eye_world = eye_ray * mat3(view);
	// A two-sided sheet can turn towards either face without flipping as the camera passes behind it.
	float turn = -2.0 * BOW_TIP_TURN * dot(eye_world, across) * dot(eye_world, front);
	float height = vertex.y + SHEET_ROOT_RISE;
	float tip = clamp(height, 0.0, 1.0);
	float angle = turn * tip;
	vec3 width = across * cos(angle) + front * sin(angle);
	vec3 rise = up + outward * BOW_OUTWARD_LEAN * tip;
	vec3 lit_width = across * cos(turn) + front * sin(turn);
	vec3 normal = normalize(cross(lit_width, up + outward * BOW_OUTWARD_LEAN));
	frame = mat3(view) * mat3(lit_width, cross(normal, lit_width), normal);
	// The middle of the fan leads its wings, so even a grazing view still shows a strip of water.
	float bow = BOW_CAMBER * (1.0 - 4.0 * vertex.x * vertex.x) * smoothstep(0.0, 0.45, tip);
	return mat3(view) * ((width * vertex.x - front * bow) * length(model[0].xyz) + rise * height * length(model[1].xyz));
}

mat3 air_billboard(vec3 velocity_view, float tile, float seed) {
	bool mist = tile == OVERWASH_MIST;
	bool curl = tile == FAN || tile == OVERWASH_CURL;
	vec2 along = normalize(velocity_view.xy + vec2(0.001, 0.002));
	// The larger fan retains its upright silhouette as it breaks into traveling streaks and beads.
	if (curl || mist) along = normalize(mix(vec2(0.0, 1.0), along, mist ? 0.35 : 0.45));
	float lean = (seed - 0.5) * (tile == STREAK ? 0.66 : 0.84);
	along = mat2(vec2(cos(lean), sin(lean)), vec2(-sin(lean), cos(lean))) * along;
	vec2 across = vec2(along.y, -along.x);
	return mat3(vec3(across, 0.0), vec3(along, 0.0), vec3(0.0, 0.0, 1.0));
}

vec3 air_position(vec3 quad_vertex, mat4 model, mat4 view, bool perspective, float age, float duration, float tile, float seed, out mat3 frame) {
	vec3 transport = model[2].xyz;
	bool mist = tile == OVERWASH_MIST;
	float gravity = GRAVITY * (mist ? 0.28 : (tile == STREAK || tile == OVERWASH_PLUME ? 0.56 : 1.0));
	if (sheet_spray) gravity *= 0.45;
	float lift = gravity * duration * (tile == BEADS || mist ? 0.55 : 0.50);
	vec3 flight = model[3].xyz + transport * age + vec3(0.0, (lift - 0.5 * gravity * age) * age, 0.0);
	vec3 position_view = (view * vec4(flight, 1.0)).xyz;
	float life = age / duration;
	float growth = mix(0.64 + seed * 0.29, mist ? 1.56 : 1.14, smoothstep(0.0, 0.68, life));
	if (tile == BOW_IMPACT_CURL) {
		vec3 eye = perspective ? -position_view / max(length(position_view), 0.0001) : vec3(0.0, 0.0, 1.0);
		return position_view + growth * bow_sheet_offset(quad_vertex, model, view, eye, mix(1.0, -1.0, flip_u), frame);
	}
	frame = air_billboard(mat3(view) * vec3(transport.x, lift - gravity * age, transport.z), tile, seed);
	vec2 size = vec2(length(model[0].xyz), length(model[1].xyz));
	bool curl = tile == FAN || tile == OVERWASH_CURL;
	bool crest = tile == OVERWASH_CURL || tile == OVERWASH_PLUME;
	float heel = crest ? mix(0.44, 0.16, life) : (curl ? 0.26 * (1.0 - smoothstep(0.0, 0.62, life)) : 0.0);
	if (sheet_spray) heel = SHEET_ROOT_RISE;
	position_view.xy += growth * (frame[0].xy * quad_vertex.x * size.x + frame[1].xy * (quad_vertex.y + heel) * size.y);
	return position_view;
}

void vertex() {
	vec4 data = INSTANCE_CUSTOM;
	float age = spray_clock - data.x;
	float life = clamp(age / max(data.y, 0.001), 0.0, 1.0);
	float tile = floor(data.z);
	float seed = fract(data.z);
	flip_u = step(0.5, seed);
	texture_phase = fract(seed * 2.0);
	sprite_atlas = step(OVERWASH_CURL, tile);
	spray_life = life;
	float cell = mod(tile, OVERWASH_CURL);
	atlas_cell = vec2(mod(cell, 2.0), floor(0.5 * cell));
	opacity = data.a * smoothstep(0.0, 0.11, life) * (1.0 - smoothstep(0.42, 1.0, life));
	mat3 orientation = mat3(1.0);
	if (life >= 1.0 || age < 0.0 || data.y <= 0.0) {
		VERTEX = vec3(0.0, 0.0, 1.0);
	} else if (surface_foam) {
		VERTEX = (VIEW_MATRIX * vec4(film_position(VERTEX, MODEL_MATRIX, age, life), 1.0)).xyz;
	} else {
		VERTEX = air_position(VERTEX, MODEL_MATRIX, VIEW_MATRIX, PROJECTION_MATRIX[3].w == 0.0,
				age, data.y, tile, texture_phase, orientation);
	}
	spray_frame = orientation;
	hull_point = (launch_hull_from_world * (INV_VIEW_MATRIX * vec4(VERTEX, 1.0))).xyz;
	vec3 normal_world = surface_foam && sprite_atlas > 0.5
			? normalize(cross(MODEL_MATRIX[0].xyz, MODEL_MATRIX[1].xyz)) : vec3(0.0, 1.0, 0.0);
	NORMAL = normalize((VIEW_MATRIX * vec4(normal_world, 0.0)).xyz);
}

float outside_launch(vec3 p) {
	vec2 ends = vec2(LAUNCH_STATION_Z[0], LAUNCH_STATION_Z[LAUNCH_STATIONS - 1]);
	float end_gap = max(ends.x - p.z, p.z - ends.y);
	if (abs(p.x) > LAUNCH_MAX_HALF_BEAM + PLATING_FADE_OUT) return 1.0;
	// The outboard projects aft of the baked plating stations.
	float outboard = max(max(abs(p.x) - 0.26, max(ends.y - p.z, p.z - 4.08)),
		max(-0.47 - p.y, p.y - 0.85));
	float edge = outboard;
	if (end_gap < PLATING_FADE_OUT) {
		float keel;
		float sheer;
		float beam = launch_half_beam(vec3(p.xy, clamp(p.z, ends.x, ends.y)), keel, sheer);
		// Extend the cut above the sheer so the spray does not drift through the cockpit.
		edge = min(edge, max(abs(p.x) - beam, end_gap));
	}
	return smoothstep(PLATING_FADE_IN, PLATING_FADE_OUT, edge);
}

vec4 sample_painted_spray(vec2 coord) {
	// The authored gutters isolate a cell even at the largest mip used by the spray.
	vec2 sample_uv = (atlas_cell + mix(vec2(0.009), vec2(0.991), coord)) * 0.5;
	vec4 pigment = sprite_atlas > 0.5 ? texture(overwash_atlas, sample_uv) : texture(spray_atlas, sample_uv);
	vec2 edge_uv = min(coord, 1.0 - coord);
	float edge = smoothstep(0.019, 0.117, min(edge_uv.x, edge_uv.y));
	float luma = dot(pigment.rgb, vec3(0.2126, 0.7152, 0.0722));
	float strand = smoothstep(mix(0.13, 0.19, texture_phase), 0.61, luma);
	float body = mix(surface_foam ? 0.35 : 0.21, surface_foam ? 0.54 : 0.42, sprite_atlas);
	float coverage = pigment.a * edge * mix(body, 1.0, strand);
	return vec4(mix(pigment.rgb, vec3(0.73, 0.86, 0.85), 0.20), coverage);
}

void fragment() {
	vec2 coord = vec2(mix(UV.x, 1.0 - UV.x, flip_u), UV.y);
	vec4 pigment;
	if (sheet_spray) {
		LaunchSpraySheet sheet = sample_launch_sheet(coord, spray_life, sprite_atlas);
		positive_light = sheet.positive;
		negative_light = sheet.negative;
		vec3 color = mix(vec3(0.66, 0.81, 0.83), vec3(0.89, 0.94, 0.94), sheet.coverage);
		pigment = vec4(color, smoothstep(0.015, 0.88, sheet.coverage));
	} else {
		pigment = sample_painted_spray(coord);
	}
	ALPHA = opacity * pigment.a;
	if (ALPHA < MINIMUM_COVERAGE) discard;
	ALPHA *= outside_launch(hull_point);
	if (ALPHA < MINIMUM_COVERAGE) discard;
	ALBEDO = pigment.rgb;
	EMISSION = ALBEDO * (sheet_spray ? mix(0.018, 0.048, positive_light.y) : 0.035);
	ROUGHNESS = 0.9;
}

void light() {
	if (!sheet_spray) {
		DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * max(0.0, dot(NORMAL, LIGHT)) / PI;
	} else {
		vec3 direction = transpose(spray_frame) * LIGHT;
		direction.x *= mix(1.0, -1.0, flip_u);
		vec3 response = mix(negative_light, positive_light, step(vec3(0.0), direction));
		float scatter = dot(direction * direction, response);
		float backlight = pow(max(0.0, -dot(VIEW, LIGHT)), 4.0) * (1.0 - 0.55 * ALPHA);
		DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * (scatter + 0.32 * backlight) / PI;
	}
}
