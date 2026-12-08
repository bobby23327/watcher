shader_type spatial;
render_mode cull_disabled, depth_draw_always, diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#define MODEL_PAINT_OPTICAL
#define OCEAN_AUTHORED_STAGES
#include "res://world/weather/ocean_detailed_surface.gdshaderinc"

void vertex() {
	#include "res://world/weather/ocean_vertex_stage.gdshaderinc"
	if (!skip) {
		VERTEX = water_position - vec3(0.0, surface.position_and_drop.w, 0.0);
	}
	world_surface = ocean_world_vertex(MODEL_MATRIX, VERTEX);
}

void fragment() {
	#include "res://world/weather/ocean_detailed_fragment.gdshaderinc"
}
