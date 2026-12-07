shader_type spatial;
render_mode blend_add, cull_front, depth_draw_never, depth_test_disabled, specular_disabled, ambient_light_disabled, fog_disabled;

#include "res://world/lighthouse/beam_path.gdshaderinc"
#include "res://world/weather/squall_sheets.gdshaderinc"
#include "res://world/weather/precipitation_cover.gdshaderinc"
#include "res://world/weather/fog/fog_extent.gdshaderinc"
#include "res://world/weather/fog/density_scale.gdshaderinc"

uniform vec4 beam_color : source_color = vec4(1.0, 0.94, 0.76, 1.0);
uniform vec4 skirt_color : source_color = vec4(0.95, 0.60, 0.19, 1.0);
uniform vec2 marine_air = vec2(0.0);
uniform float daylight = 0.0;
uniform float volumetric_reach = 0.0;
uniform vec3 beam_shape; // Pupil radius, far radius and axial length in world metres.
uniform float offshore_handoff_end = 0.0;
uniform sampler3D water_vapor : repeat_enable, filter_linear;
uniform vec3 wind_phase;
uniform vec3 noise_scale_per_metre;
uniform float projector_attenuation;
uniform float projector_range;
uniform vec2 projector_view_fade;
// Lateral post center, half-width, distance from the lens, unblocked fraction of the circular footprint.
uniform vec4 window_post = vec4(0.0, 0.0, 0.0, 1.0);
uniform sampler2D scene_depth : hint_depth_texture, repeat_disable, filter_nearest;

const vec3 SAMPLE_POSITIONS = vec3(0.112702, 0.5, 0.887298);
const vec3 SAMPLE_WEIGHTS = vec3(0.277778, 0.444444, 0.277778);
const float END_FADE_START = 0.72;
const float AIR_EXTINCTION_SQUALL = 0.0055;
const float AIR_EXTINCTION_FAIR = 0.0022;
const float RAIN_SCATTERING_LENGTH_M = 32.0;
const vec2 LANTERN_PUPIL_TRANSITION_M = vec2(0.8, 2.4);
const vec2 GLAZING_TRANSITION_M = vec2(1.2, 4.8);
const float LANTERN_AIR_FRACTION = 0.38;
const vec2 FORWARD_LOBE_COSINES = vec2(0.96, 0.996);
const float REFERENCE_PROJECTOR_ENERGY = 10.0;
// Concentrate the projected pupil without lifting the ambient veil behind an occluder.
const float NIGHT_PROJECTED_PUPIL_GAIN = 1.8;
const vec2 SHADOW_RANGE_FRACTION = vec2(0.48, 0.92);
const float MATCH_PROJECTOR_DIRECTION = 0.9998;
const float CHORD_EXTINCTION_PER_METRE = 0.038;
const float CLEAR_NIGHT_SCATTER_GAIN = 0.95;
const float SQUALL_NIGHT_SCATTER_GAIN = 1.52;
const float DAY_SCATTER_GAIN = 0.34;
varying flat vec3 exit_view;
varying flat vec3 axis_view;
varying flat vec3 right_view;
varying vec3 projected_radiance;
varying vec3 source_direction;
varying float distance_compensation;

void vertex() {
	float mount_scale = length(MODEL_MATRIX[1].xyz);
	float top = 0.5 * beam_shape.z / mount_scale;
	if (offshore_handoff_end > 0.0) {
		float span = (top - VERTEX.y) * mount_scale;
		float clipped = min(span, offshore_handoff_end);
		float slope = (beam_shape.y - beam_shape.x) / beam_shape.z;
		VERTEX.xz *= (beam_shape.x + slope*clipped) / (beam_shape.x + slope*span);
		VERTEX.y = top - clipped / mount_scale;
	}
	exit_view = (MODELVIEW_MATRIX * vec4(0.0, top, 0.0, 1.0)).xyz;
	axis_view = normalize((MODELVIEW_MATRIX * vec4(0.0, -1.0, 0.0, 0.0)).xyz);
	right_view = normalize((MODELVIEW_MATRIX * vec4(1.0, 0.0, 0.0, 0.0)).xyz);
}

float opaque_distance(vec2 uv, mat4 inverse_projection, float view_cosine) {
	float z = textureLod(scene_depth, uv, 0.0).r;
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	z = z * 2.0 - 1.0;
#endif
	vec4 p = inverse_projection * vec4(uv * 2.0 - 1.0, z, 1.0);
	return -p.z / (max(p.w, 0.000001) * view_cosine);
}

float local_post_shadow(vec3 point, float span, float radius) {
	float past_window = span - window_post.z;
	if (window_post.y <= 0.0 || past_window <= 0.0) { return 1.0; }
	float divergence = (beam_shape.y-beam_shape.x)/beam_shape.z;
	float at_window = dot(point,right_view) * (beam_shape.x+window_post.z*divergence)/radius;
	float penumbra = max(0.01, past_window*divergence);
	float gap = abs(at_window-window_post.x)-window_post.y;
	float visibility = smoothstep(-penumbra,penumbra,gap);
	// Beyond a few penumbra widths the separate light paths converge to the aperture-averaged flux.
	float resolved = 1.0-smoothstep(window_post.y,4.0*window_post.y,penumbra);
	return mix(1.0, visibility/max(window_post.w,0.001),resolved);
}

vec3 scattering(vec3 point, vec3 world, float forward) {
	float span = clamp(dot(point,axis_view), 0.0, beam_shape.z);
	float radius = mix(beam_shape.x, beam_shape.y, span/beam_shape.z);
	vec3 radial = point - span*axis_view;
	float r2 = dot(radial,radial)/(radius*radius);
	float rim = 1.0 - smoothstep(0.46, 1.0, r2);
	float core = exp(-5.5*r2);
	vec3 parcel = world * noise_scale_per_metre - wind_phase;
	float bank = textureLod(water_vapor,parcel,0.0).r;
	float wisps = textureLod(water_vapor,parcel*2.7+0.39,0.0).r;
	float air = marine_fog_scale * mix(0.38,1.12,smoothstep(0.24,0.77,bank*0.74 + wisps*0.26));
    float sheet = rain_field_enabled ? rain_field_extinction(world) * RAIN_SCATTERING_LENGTH_M
        : squall_sheet(world, local_rain(world));
    if (sheet > 0.0) {
        const float G = 0.78;
        float hg = (1.0 - G * G) / pow(1.0 + G * G - 2.0 * G * forward, 1.5);
        air += RAIN_CURTAIN_DENSITY_SCALE * sheet * precipitation_exposure(world) * (0.75 + 0.28 * min(hg, 8.0));
    }
	float extinction = marine_fog_scale * mix(AIR_EXTINCTION_FAIR,AIR_EXTINCTION_SQUALL,marine_air.x);
	float dilution = pow(beam_shape.x/radius,1.43)*exp(-span*extinction);
	float weather = mix(mix(0.73,1.25,marine_air.x),0.43,marine_air.y);
	vec3 color = mix(skirt_color.rgb,beam_color.rgb,0.42+0.52*core);
	float outside = mix(LANTERN_AIR_FRACTION,1.0,smoothstep(GLAZING_TRANSITION_M.x,GLAZING_TRANSITION_M.y,span));
	if (offshore_handoff_end > 0.0) outside *= 1.0 - smoothstep(OFFSHORE_HANDOFF_M.x, offshore_handoff_end, span);
	return color * ((0.26+0.74*core)*rim*air*dilution*weather*outside)*local_post_shadow(point,span,radius);
}

float outside_native_fog(float camera_depth, float run) {
	if (volumetric_reach <= 0.0) { return 1.0; }
	float view_limit = smoothstep(volumetric_reach*END_FADE_START,volumetric_reach,camera_depth);
	return max(view_limit,smoothstep(COASTAL_FOG_RADIUS_M.x,COASTAL_FOG_RADIUS_M.y,run));
}

vec3 path_radiance(vec3 camera_plane, vec3 ray, vec2 limits, mat4 view_to_world) {
	float path = limits.y-limits.x;
	vec3 sum = vec3(0.0);
	float forward = max(0.0,dot(-ray,axis_view));
	for (int i = 0; i < 3; i++) {
		vec3 point = camera_plane + ray*(limits.x + SAMPLE_POSITIONS[i]*path);
		sum += SAMPLE_WEIGHTS[i]*scattering(point-exit_view,(view_to_world*vec4(point,1.0)).xyz, forward);
	}
	float phase = 0.80 + 0.65*forward*forward;
	float night_gain = mix(CLEAR_NIGHT_SCATTER_GAIN,SQUALL_NIGHT_SCATTER_GAIN,marine_air.x);
	return sum * (path/(1.0+CHORD_EXTINCTION_PER_METRE*path))*phase*mix(night_gain,DAY_SCATTER_GAIN,daylight);
}

float view_gain(vec3 to_eye, vec3 ray, float outside_fog) {
	float alignment = dot(to_eye,axis_view)/max(length(to_eye),0.001);
	// Native fog carries the forward lobe at the eye. Offshore the unresolved source supplies a narrow lobe.
	float forward = max(0.0,dot(-ray,axis_view));
	float axial = mix(0.005,0.04+0.20*pow(forward,180.0),outside_fog);
	return mix(1.0,axial,smoothstep(FORWARD_LOBE_COSINES.x,FORWARD_LOBE_COSINES.y,alignment));
}

void fragment() {
	vec3 ray = -normalize(VIEW);
	float cosine = max(-ray.z,0.0001);
	float hull_distance = -VERTEX.z/cosine;
	vec3 camera_plane = VERTEX - ray*hull_distance;
	float opaque = opaque_distance(SCREEN_UV,INV_PROJECTION_MATRIX,cosine);
	vec2 limits = beam_interval(camera_plane-exit_view,ray,axis_view,beam_shape,min(hull_distance,opaque));
	float path = limits.y - limits.x;
	if (path <= 0.0) { discard; }
	vec3 middle = camera_plane + ray*(limits.x + 0.5*path);
	float run = max(0.0,dot(middle-exit_view,axis_view));
	vec3 radiance = path_radiance(camera_plane,ray,limits,INV_VIEW_MATRIX)
		* view_gain(camera_plane-exit_view,ray,outside_native_fog(-middle.z,run));
	vec2 shadow_fade = projector_range*SHADOW_RANGE_FRACTION;
	float far_mix = volumetric_reach > 0.0 ? smoothstep(shadow_fade.x,shadow_fade.y,run) : 1.0;
	if (offshore_handoff_end > 0.0 && projector_view_fade.y > projector_view_fade.x) {
		// Carry the launch segment even when the distant viewport omits the native spotlight.
		float projector_fade = smoothstep(projector_view_fade.x, projector_view_fade.y, length(camera_plane-exit_view));
		far_mix = max(far_mix, projector_fade);
	}
	// The point projector cannot cover its own finite pupil. Resolve that part inside the glazing.
	float pupil_mix = (1.0-far_mix) * (1.0-smoothstep(LANTERN_PUPIL_TRANSITION_M.x,LANTERN_PUPIL_TRANSITION_M.y,run));
	projected_radiance = radiance * (1.0-far_mix-pupil_mix) * mix(NIGHT_PROJECTED_PUPIL_GAIN, 1.0, daylight);
	source_direction = normalize(exit_view-middle);
	distance_compensation = pow(max(length(exit_view-middle),1.0),projector_attenuation);
	LIGHT_VERTEX = middle;
	EMISSION = radiance*(far_mix*window_post.w+pupil_mix);
	ALBEDO = vec3(1.0);
	ALPHA = 1.0;
}

void light() {
	if (!LIGHT_IS_DIRECTIONAL && dot(source_direction,LIGHT) > MATCH_PROJECTOR_DIRECTION) {
		float power = max(max(LIGHT_COLOR.r,LIGHT_COLOR.g),LIGHT_COLOR.b)/(PI*REFERENCE_PROJECTOR_ENERGY);
		DIFFUSE_LIGHT += projected_radiance*power*min(1.0,ATTENUATION*distance_compensation);
	}
}
