shader_type fog;
#include "squall_sheets.gdshaderinc"
#include "res://world/weather/fog/density_scale.gdshaderinc"
#include "rain_shelter.gdshaderinc"
#include "precipitation_cover.gdshaderinc"

const vec2 RAIN_DEPTH_BUILDUP_M = vec2(12.0, 48.0);
const float NEAR_RAIN_FRACTION = 0.24;
const float MIN_BAND_DENSITY = 0.17;
const float BASE_RAIN_DENSITY = 0.035;
const float SQUALL_RAIN_DENSITY = 0.048;
const float MIN_SQUALL_COVERAGE = 0.38;

float curtain_density(vec3 world, float range_m) {
    float rain = local_rain(world);
    if (rain <= 0.0) return 0.0;
    float band = rain_band_density(world);
    float depth = mix(NEAR_RAIN_FRACTION, 1.0, smoothstep(RAIN_DEPTH_BUILDUP_M.x, RAIN_DEPTH_BUILDUP_M.y, range_m));
    float base = BASE_RAIN_DENSITY * rain * depth * mix(MIN_BAND_DENSITY, 1.0, band * band);
    // Keep weak rain between gusts and use the finer wind bands to break up the densest sheets.
    float gust = SQUALL_RAIN_DENSITY * squall_sheet(world, rain) * mix(MIN_SQUALL_COVERAGE, 1.0, band);
    return base + gust;
}

void fog() {
    float range_m = length((UVW - vec3(0.5)) * SIZE);
    float edge = 1.0 - smoothstep(90.0, 111.0, range_m);
    if (rain_field_enabled && range_m < rf_handoff_end()) {
        float fresh_rain = rain_field_extinction(WORLD_POSITION);
        DENSITY = fresh_rain * (1.0 - rf_handoff(range_m)) * exposed_rain(WORLD_POSITION)
            * precipitation_exposure(WORLD_POSITION);
    } else if (!rain_field_enabled && edge > 0.0) {
        float density = curtain_density(WORLD_POSITION, range_m);
        if (density > 0.0) {
            DENSITY = RAIN_CURTAIN_DENSITY_SCALE * edge * density * exposed_rain(WORLD_POSITION)
                * precipitation_exposure(WORLD_POSITION);
        }
    }
    ALBEDO = vec3(0.80, 0.87, 0.94);
}
