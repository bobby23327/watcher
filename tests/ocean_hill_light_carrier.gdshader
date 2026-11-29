shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/sea_scattering.gdshaderinc"
#include "res://world/weather/solar_cloud_projection.gdshaderinc"
#include "res://world/weather/cloud_wall_receiver.gdshaderinc"

const bool hill_surface_active = true;
const int hill_view_mode = 0;
const float hill_contour_interval = 2.0;
const vec4 hill_optical_controls = vec4(0.28, 0.45, 1.0, 0.25);
const float crest_height = 1.0, crest_compression = 0.2;
varying vec4 hill_face;
varying float sea_sun_visibility;
#include "res://world/weather/hills/ocean_hill_optics.gdshaderinc"

void fragment() {
	int row = int(floor(UV.y * 3.0));
	int column = int(floor(UV.x * 3.0));
	// Two opposed slopes and the deep trough seen on the fixed helm route.
	hill_face = vec4(row == 2 ? -6.675 : 6.0, row == 1 ? 0.32 : -0.32, 0.0, row == 2 ? 0.0 : 1.0);
	sea_sun_visibility = surface_directional_transmission(vec3(0.0), sea_scatter_to_sun);
	vec3 outgoing = normalize(sea_scatter_to_sun) * (column == 2 ? -1.0 : 1.0);
	vec3 gain = column == 0 ? hill_water_tint() : hill_transmission_tint(outgoing);
	COLOR = vec4(gain, 1.0);
}
