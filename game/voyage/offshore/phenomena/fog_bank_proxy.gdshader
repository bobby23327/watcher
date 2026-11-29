shader_type spatial;
// MODEL_PAINT_OPTICAL
render_mode unshaded, cull_front, depth_draw_never, depth_test_disabled;

#include "res://game/voyage/offshore/phenomena/fog_bank_density.gdshaderinc"

uniform sampler2D scene_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec3 inverse_half_extent;
uniform vec4 mist_pigment : source_color = vec4(0.72, 0.79, 0.81, 1.0);
uniform float native_fog_range = 0.0;

varying vec3 box_position;
varying vec3 local_camera;

void vertex() {
	box_position = VERTEX;
	local_camera = (inverse(MODEL_MATRIX) * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
}

void fragment() {
	vec3 eye = local_camera * inverse_half_extent;
	vec3 sight = (box_position - local_camera) * inverse_half_extent;
	vec3 nonzero = mix(vec3(-1.0), vec3(1.0), greaterThanEqual(sight, vec3(0.0))) * max(abs(sight), vec3(0.0001));
	vec3 entry = min((-vec3(1.0) - eye) / nonzero, (vec3(1.0) - eye) / nonzero);

	// Forward+ integrates the part of the bank inside the camera's existing froxel range.
	float back_depth = max(0.001, -VERTEX.z);
	float start = max(max(entry.x, max(entry.y, entry.z)), native_fog_range / back_depth);
	float end = 1.0;
	float depth = textureLod(scene_depth, SCREEN_UV, 0.0).r;
	if (depth > 0.000001) {
		vec4 hit = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, mix(CLIP_SPACE_FAR, 1.0, depth), 1.0);
		end = min(end, -hit.z / hit.w / back_depth);
	}
	if (end <= start) discard;

	float segment = (end - start) * 0.25;
	float optical_depth = 0.0;
	for (int sample_index = 0; sample_index < 4; sample_index++) {
		float t = start + (float(sample_index) + 0.5) * segment;
		optical_depth += fog_bank_density(eye + t * sight);
	}
	optical_depth *= FOG_BANK_EXTINCTION * segment * length(box_position - local_camera);
	ALBEDO = mist_pigment.rgb;
	ALPHA = 1.0 - exp(-optical_depth);
}
