shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

#define HLOD_DITHER
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/voyage/island_hlod/surface.gdshaderinc"
