shader_type fog;

#include "res://game/voyage/offshore/phenomena/fog_bank_density.gdshaderinc"

void fog() {
	DENSITY = FOG_BANK_EXTINCTION * fog_bank_density(UVW * 2.0 - 1.0);
	ALBEDO = vec3(0.85, 0.94, 0.98);
}
