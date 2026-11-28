shader_type spatial;

#include "res://world/lighting/skylight/terrain_skylight.gdshaderinc"

void fragment() {
	vec3 srgb = COLOR.rgb;
	ALBEDO = mix(pow((srgb + 0.055) / 1.055, vec3(2.4)), srgb / 12.92, lessThanEqual(srgb, vec3(0.04045)));
	ROUGHNESS = 0.84;
	IRRADIANCE = terrain_skylight(UV2, vec4(0.0));
}
