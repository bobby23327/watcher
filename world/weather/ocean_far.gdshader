shader_type spatial;
render_mode cull_disabled, depth_draw_always, diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#define MODEL_PAINT_OPTICAL
#define OCEAN_DRY_SURFACE
#define OCEAN_OPEN_NEAR
#define OCEAN_FAR_SURFACE
#include "res://world/weather/ocean_common.gdshaderinc"
uniform sampler2D terrain_depth : hint_depth_texture, repeat_disable, filter_nearest;
#include "res://world/weather/ocean_horizon.gdshaderinc"
#include "res://world/weather/ocean_vertex.gdshaderinc"
#include "res://world/weather/ocean_far_surface.gdshaderinc"

void vertex() {
	#include "res://world/weather/ocean_vertex_stage.gdshaderinc"
	if (!skip) {
		VERTEX = water_position - vec3(0.0, surface.position_and_drop.w, 0.0);
	}
	world_surface = ocean_world_vertex(MODEL_MATRIX, VERTEX);
}

void fragment() {
	const float km_per_metre = 0.001;
	vec3 eye_to_surface = world_surface - CAMERA_POSITION_WORLD;
	float view_range = length(eye_to_surface);
	float view_range_km = view_range * km_per_metre;
	if (!FRONT_FACING) discard;
	const bool surface_front = true;
	const bool hill_analysis = false;
	const bool macro_surface = false;
	const float far_weight = 1.0;
	bool voyage_air = maritime_far_sea_enabled;
	float handoff = voyage_air ? ocean_horizon_handoff(CAMERA_POSITION_WORLD, eye_to_surface,
			vec2(view_range, -VERTEX.z), SCREEN_UV, INV_PROJECTION_MATRIX, PROJECTION_MATRIX) : 0.0;
	if (handoff >= 1.0) { discard; }

	HillMeshTangents face_geom = ocean_mesh_tangents();
	vec4 face_slopes = face_geom.slopes;
	vec2 surface_gradient = face_slopes.zw;
	inverse_surface_map = face_geom.inverse_map;
	face_wave = face_geom.short_and_compression;
	#include "res://world/weather/ocean_fragment_optics.gdshaderinc"
	#include "res://world/weather/ocean_fragment_depth.gdshaderinc"
	float surface_coverage;
	#include "res://world/weather/ocean_fragment_depth_outputs.gdshaderinc"
	const vec2 surface_wake = vec2(0.0);
	#include "res://world/weather/ocean_fragment_light_outputs.gdshaderinc"
	if (voyage_air) {
		// The curved background already contains distant water along the ray.
		ALPHA *= 1.0 - handoff;
		apply_ocean_view_air(CAMERA_POSITION_WORLD, sightline, view_range, view_range_km, -VERTEX.z,
				ALBEDO, SPECULAR, EMISSION);
	}
}
