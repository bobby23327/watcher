shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_always, ambient_light_disabled, specular_disabled;

#define COASTAL_HALF_PASS
#include "coastal_spray_surface.gdshaderinc"
