#include "res://world/weather/shore_impact/coast_impact.gdshaderinc"

uniform mat4 wet_coast_from_world;
uniform float coastal_wet_clock = 0.0;
uniform bool coastal_wet_enabled = false;
uniform float coastal_tide_level = 0.0;
varying vec3 wet_coast_point;

void coat_with_seawater(float wet, inout vec3 pigment, inout float roughness) {
	pigment *= mix(1.0, 0.62, wet);
	roughness = mix(roughness, min(0.10, roughness), wet);
}

float seawater_film(vec3 p) {
	if (!coastal_wet_enabled) return 0.0;
	return coast_wet_cover(p.y, coast_impact(p.xz, coastal_wet_clock));
}
