shader_type spatial;
render_mode cull_disabled, depth_draw_always, diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#define MODEL_PAINT_OPTICAL
#define OCEAN_DRY_SURFACE
#define OCEAN_OPEN_NEAR
#define OCEAN_CLEAR_REFLECTIONS
#include "res://world/weather/ocean_detailed_surface.gdshaderinc"
