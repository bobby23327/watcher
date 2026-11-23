shader_type fog;
#include "res://world/weather/fog/marine_density.gdshaderinc"

void fog() {
	DENSITY = marine_density(WORLD_POSITION, (UVW - vec3(0.5)) * SIZE);
	ALBEDO = vec3(0.91, 0.95, 1.0);
}
