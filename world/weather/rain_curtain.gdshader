shader_type fog;
#include "squall_sheets.gdshaderinc"
#include "res://world/weather/fog/density_scale.gdshaderinc"
#include "rain_shelter.gdshaderinc"
#include "precipitation_cover.gdshaderinc"

void fog() {
    float range_m = length((UVW - vec3(0.5)) * SIZE);
    float edge = 1.0 - smoothstep(90.0, 111.0, range_m);
    if (rain_field_enabled && range_m < rf_handoff_end()) {
        float fresh_rain = rain_field_extinction(WORLD_POSITION);
        DENSITY = fresh_rain * (1.0 - rf_handoff(range_m)) * exposed_rain(WORLD_POSITION)
            * precipitation_exposure(WORLD_POSITION);
    } else if (!rain_field_enabled && edge > 0.0) {
        float rain = local_rain(WORLD_POSITION);
        float band = rain_band_density(WORLD_POSITION);
        float far_density = 0.035 * rain * smoothstep(22.0, 43.0, range_m) * (0.02 + band * band);
        float sheet = squall_sheet(WORLD_POSITION, rain);
        DENSITY = RAIN_CURTAIN_DENSITY_SCALE * edge * (far_density + 0.19 * sheet * sheet) * exposed_rain(WORLD_POSITION)
            * precipitation_exposure(WORLD_POSITION);
    }
    ALBEDO = vec3(0.80, 0.87, 0.94);
}
