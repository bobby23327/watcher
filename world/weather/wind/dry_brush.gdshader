shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, shadows_disabled, depth_draw_never, specular_disabled, particle_trails;
#include "ribbon_clearance.gdshaderinc"

uniform sampler2D grain : repeat_enable, filter_linear_mipmap;
uniform sampler2D opaque_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec3 ribbon_eye;
uniform vec4 pigment : source_color = vec4(0.83, 0.87, 0.84, 0.64);
uniform float ribbon_width_m : hint_range(0.03, 0.3, 0.005) = 0.105;
uniform float trail_history_seconds = 4.25;
uniform float ribbon_lifetime_seconds = 6.8;

const float MIN_DRAW_WIDTH_PX = 1.5;
const float EDGE_SUPPORT_PX = 1.6;
const float SOFT_DEPTH_M = 0.42;
const float SCATTER_ASYMMETRY = 0.48;
const float BRISTLE_TILES_PER_M = 0.23;
const float TIP_TAPER_SHARE = 0.035;
const vec2 TIP_TAPER_RANGE_M = vec2(0.32, 0.85);
const vec2 WAKE_FADE_SHARE = vec2(0.46, 0.96);
const float ARC_FADE_START = 0.74;
const float PAINT_IN_SECONDS = 0.28;
const vec2 PAINT_OUT_SECONDS = vec2(1.55, 0.48);
const float END_FADE_SECONDS = 0.58;
varying flat float head_arc_m;
varying flat float head_seconds;
varying flat float head_visibility;
varying float nominal_width_px;
varying float support_width_px;
varying float head_on_visibility;
varying vec3 center_world;

vec2 across_in_pixels(vec4 center, vec4 tangent, vec2 target_size) {
	vec2 along = (tangent.xy * center.w - center.xy * tangent.w) * target_size;
	float along_squared = dot(along, along);
	if (along_squared < 0.001) { return vec2(1.0, 0.0); }
	return vec2(-along.y, along.x) * inversesqrt(along_squared);
}

void vertex() {
	// Godot blends the trail bones into MODELVIEW_MATRIX before evaluating this vertex.
	vec3 center = (MODELVIEW_MATRIX * vec4(0.0, VERTEX.y, 0.0, 1.0)).xyz;
	vec3 tangent = MODELVIEW_MATRIX[1].xyz;
	tangent /= max(length(tangent), 0.001);
	vec4 clip = PROJECTION_MATRIX * vec4(center, 1.0);
	vec4 axis = PROJECTION_MATRIX * vec4(tangent, 0.0);
	vec2 across = across_in_pixels(clip, axis, VIEWPORT_SIZE);
	vec2 pixels_per_m = abs(vec2(PROJECTION_MATRIX[0][0], PROJECTION_MATRIX[1][1]))
		* VIEWPORT_SIZE / (2.0 * max(abs(clip.w), 0.05));
	vec2 across_view = across / pixels_per_m;
	nominal_width_px = ribbon_width_m / length(across_view);
	support_width_px = max(nominal_width_px, MIN_DRAW_WIDTH_PX) + 2.0 * EDGE_SUPPORT_PX;
	center_world = (INV_VIEW_MATRIX * vec4(center, 1.0)).xyz;
	// A projected tangent can reverse near end-on views, where crossed ribbon edges would flash.
	head_on_visibility = 1.0 - smoothstep(0.87, 0.98, abs(dot(center, tangent)) / max(length(center), 0.001));
	head_arc_m = INSTANCE_CUSTOM.y;
	head_seconds = INSTANCE_CUSTOM.x;
	head_visibility = INSTANCE_CUSTOM.z;
	center.xy += (UV.x - 0.5) * support_width_px * across_view;
	VERTEX = center;
	POSITION = PROJECTION_MATRIX * vec4(center, 1.0);
	NORMAL = vec3(0.0, 0.0, 1.0);
}

float depth_coverage(vec2 screen, float view_z, mat4 inverse_projection) {
	float depth = textureLod(opaque_depth, screen, 0.0).r;
	vec4 hit = inverse_projection * vec4(screen * 2.0 - 1.0, depth, 1.0);
	float gap_m = view_z - hit.z / max(hit.w, 0.000001);
	return smoothstep(0.0, SOFT_DEPTH_M, gap_m);
}

vec2 bristle_ink(float arc_m, float cross_stroke, vec3 point) {
	float phase = dot(point, vec3(0.019, -0.037, 0.041));
	vec2 uv = vec2(cross_stroke * 0.42 + phase, arc_m * BRISTLE_TILES_PER_M);
	float bristles = texture(grain, uv).r;
	float gaps = texture(grain, uv * vec2(1.75, 0.39) + vec2(0.17, 0.62)).r;
	return vec2(bristles, smoothstep(0.28, 0.67, bristles * 0.65 + gaps * 0.35));
}

float deposited_ink(float written_at) {
	float start = smoothstep(0.0, PAINT_IN_SECONDS, written_at);
	float end = smoothstep(PAINT_OUT_SECONDS.y, PAINT_OUT_SECONDS.x, ribbon_lifetime_seconds - written_at);
	return start * end;
}

vec2 stroke_envelope(float back_m, float span_m, float written_at) {
	float tip_m = clamp(TIP_TAPER_SHARE * span_m, TIP_TAPER_RANGE_M.x, TIP_TAPER_RANGE_M.y);
	float tip = smoothstep(0.0, tip_m, back_m);
	float age = max(head_seconds - written_at, 0.0) / trail_history_seconds;
	float erosion = smoothstep(WAKE_FADE_SHARE.x, WAKE_FADE_SHARE.y, age);
	float arc_limit = 1.0 - smoothstep(span_m * ARC_FADE_START, span_m, back_m);
	float finish = smoothstep(0.0, END_FADE_SECONDS, ribbon_lifetime_seconds - head_seconds);
	return vec2(tip * mix(1.0, 0.58, erosion), deposited_ink(written_at) * (1.0 - erosion) * arc_limit * finish);
}

float brush_coverage(float cross_stroke, float taper, float bristles, float edge_softness) {
	float pixel_width = nominal_width_px * taper * mix(0.55, 1.0, bristles);
	float drawn_width = max(pixel_width, MIN_DRAW_WIDTH_PX);
	float cross_px = abs(cross_stroke - 0.5) * support_width_px;
	float feather_px = clamp(0.55 * fwidth(cross_stroke) * support_width_px, 0.45, 0.8) * edge_softness;
	float half_width = 0.5 * drawn_width;
	float coverage = 1.0 - smoothstep(half_width - feather_px, half_width + feather_px, cross_px);
	return coverage * (pixel_width / drawn_width);
}

void fragment() {
	float traveled_m = COLOR.r;
	vec2 stroke = stroke_envelope(head_arc_m - traveled_m, max(COLOR.g, 0.001), COLOR.a);
	if (stroke.x * stroke.y <= 0.0) { discard; }
	float distance_m = distance(center_world, ribbon_eye);
	float near_feather = 1.0 - smoothstep(ribbon_range.x, ribbon_range.x + 4.0, distance_m);
	vec2 ink = bristle_ink(traveled_m, UV.x, center_world);
	float coverage = brush_coverage(UV.x, stroke.x, ink.x, mix(1.0, 1.5, near_feather));
	float shell = ribbon_shell_opacity(distance_m);
	float opacity = coverage * ink.y * shell * stroke.y * head_on_visibility * head_visibility;
	if (opacity <= 0.0) { discard; }
	vec3 point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float gap = COLOR.b > 0.5 ? coastal_obstacle_gap(point) : obstacle_gap(point);
	float clear_air = smoothstep(0.15, 0.85, gap);
	float depth_visibility = depth_coverage(SCREEN_UV, VERTEX.z, INV_PROJECTION_MATRIX);
	ALBEDO = pigment.rgb;
	EMISSION = pigment.rgb * 0.075;
	ALPHA = opacity * pigment.a * clear_air * depth_visibility;
}

void light() {
	if (LIGHT_IS_DIRECTIONAL) {
		float scattering_angle = dot(LIGHT, -VIEW);
		float g = SCATTER_ASYMMETRY;
		float forward = (1.0 - g * g) * pow(1.0 + g * g - 2.0 * g * scattering_angle, -1.5);
		DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * (0.19 + 0.31 * forward);
	}
}
