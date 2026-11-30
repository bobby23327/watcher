shader_type sky;
render_mode use_half_res_pass, use_quarter_res_pass;

#define SKY_NATIVE_FOG_PROBES
#define SKY_COMPOSITED
#include "res://world/weather/atmosphere/sky_passes.gdshaderinc"
