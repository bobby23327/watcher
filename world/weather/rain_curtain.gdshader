shader_type fog;
#include "rain_bands.gdshaderinc"
#include "rain_shelter.gdshaderinc"

uniform float downpour : hint_range(0.0, 1.0) = 0.0;
uniform float shower_base_m = 0.0;
uniform vec2 shower_centre_m;
uniform vec2 shower_radii_m;

float local_rain(vec3 world) {
    if (shower_base_m == 0.0) return downpour;
    vec2 centre = shower_centre_m + rain_slope * (shower_base_m - max(world.y, 0.0));
    float radial = length(world.xz - centre);
    return downpour * (1.0 - step(shower_base_m, world.y))
        * (1.0 - smoothstep(shower_radii_m.x, shower_radii_m.y, radial));
}

void fog() {
    float range_m = length((UVW - vec3(0.5)) * SIZE);
    float distance_fade = smoothstep(22.0, 43.0, range_m) * (1.0 - smoothstep(90.0, 111.0, range_m));
    if (distance_fade > 0.0) {
        float band = rain_band_density(WORLD_POSITION);
        DENSITY = 0.035 * local_rain(WORLD_POSITION) * distance_fade * (0.02 + band * band) * exposed_rain(WORLD_POSITION);
    }
    ALBEDO = vec3(0.80, 0.87, 0.94);
}
