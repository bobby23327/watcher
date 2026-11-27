shader_type spatial;

#include "res://game/voyage/boat/boat_wet_surface.gdshaderinc"

uniform sampler2D enamel_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
varying vec3 hull;

void vertex() {
	hull = VERTEX;
}

void fragment() {
	vec2 plate = vec2(hull.z + hull.x * 0.23, hull.y);
	float mottling = texture(enamel_map, plate * vec2(0.43, 0.81)).r;
	float tooth = texture(enamel_map, plate * vec2(1.7, 4.8) + 0.31).g;
	float faded = smoothstep(0.12, 0.54, hull.y) * (0.46 + mottling * 0.7);
	vec3 enamel = mix(vec3(0.245, 0.048, 0.029), vec3(0.39, 0.108, 0.062), faded);
	float scuff_height = 0.29 + 0.043 * sin(plate.x * 3.3) + 0.013 * sin(plate.x * 12.0);
	float dragged = (1.0 - smoothstep(0.002, 0.014, abs(plate.y - scuff_height))) * smoothstep(0.24, 0.42, mottling);
	float salt = (1.0 - smoothstep(0.035, 0.17, plate.y)) * (0.6 + tooth);
	ALBEDO = mix(enamel * (0.81 + 0.65 * mottling), vec3(0.23, 0.19, 0.143), dragged * 0.8);
	ALBEDO = mix(ALBEDO, vec3(0.185, 0.165, 0.128), salt * 0.30);
	ROUGHNESS = 0.48 + faded * 0.17 + dragged * 0.13 - salt * 0.16;
	float wet = max(launch_wet_contact(hull), launch_wet_weather.x * 0.58);
	ALBEDO *= mix(1.0, 0.64, wet);
	ROUGHNESS = mix(ROUGHNESS, 0.13 + 0.06 * mottling, wet);
	vec2 drip = launch_wet_drip(hull, wet);
	NORMAL = normalize(NORMAL + 0.075 * (TANGENT * drip.x + BINORMAL * drip.y));
	METALLIC = 0.10;
}
