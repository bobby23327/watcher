#ifndef SHORE_BACKWASH
#define SHORE_BACKWASH
#include "res://world/weather/shore_backwash_sampling.gdshaderinc"
uniform sampler2D shore_backwash : hint_default_transparent, repeat_disable, filter_linear;
uniform vec4 shore_backwash_grid = vec4(0.0);
uniform float shore_backwash_blend = 1.0;

float shore_backwash_height(vec2 point, float incident_y) {
	return resolved_backwash_height(shore_backwash, shore_backwash_grid, shore_backwash_blend, point, incident_y);
}
#endif
