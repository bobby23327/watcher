shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never, ambient_light_disabled, specular_disabled;

#define COASTAL_REPLAY_OPAQUE_DEPTH
#include "res://world/weather/shore_impact/coastal_spray_surface.gdshaderinc"
