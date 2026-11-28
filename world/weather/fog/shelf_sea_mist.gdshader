shader_type fog;

#include "res://world/weather/fog/shelf_mist_density.gdshaderinc"
#include "res://world/weather/rain_shelter.gdshaderinc"
#include "res://world/weather/precipitation_cover.gdshaderinc"

uniform bool shelf_roof_depth_valid = false;

void fog() {
	float edge = max(abs(UVW.x - 0.5), abs(UVW.z - 0.5));
	float density = shelf_wind_mist(WORLD_POSITION) * (1.0 - smoothstep(0.44, 0.50, edge));
	if (density > 0.0001) {
		density *= exposed_rain(WORLD_POSITION);
		if (shelf_roof_depth_valid && density > 0.0001) { density *= precipitation_exposure(WORLD_POSITION); }
	}
	DENSITY = density;
	ALBEDO = vec3(0.78, 0.84, 0.89);
}
