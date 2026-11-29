shader_type spatial;

uniform vec4 paint_color : source_color = vec4(0.40, 0.15, 0.10, 1.0);
uniform float wear_seed = 0.0;
uniform float wear = 0.60;
uniform float authored_metallic = 0.35;
uniform float authored_roughness = 0.78;
uniform bool has_surface_grain = false;
uniform sampler2D surface_grain : source_color, filter_linear_mipmap;
uniform sampler2D salt_grain : source_color, filter_linear_mipmap, repeat_enable;
varying vec3 metal;

float hash_at(vec3 point) {
	point = fract(point * 0.1031);
	point += dot(point, point.yzx + 33.33);
	return fract((point.x + point.y) * point.z);
}

float corrosion(vec3 point) {
	vec3 cell = floor(point);
	vec3 f = fract(point);
	vec3 u = f * f * (3.0 - 2.0 * f);
	float low = mix(mix(hash_at(cell), hash_at(cell + vec3(1,0,0)), u.x),
		mix(hash_at(cell + vec3(0,1,0)), hash_at(cell + vec3(1,1,0)), u.x), u.y);
	cell.z += 1.0;
	float high = mix(mix(hash_at(cell), hash_at(cell + vec3(1,0,0)), u.x),
		mix(hash_at(cell + vec3(0,1,0)), hash_at(cell + vec3(1,1,0)), u.x), u.y);
	return mix(low, high, u.z);
}

void vertex() {
	metal = VERTEX;
}

void fragment() {
	vec3 p = metal + vec3(wear_seed, 0.0, 0.0);
	float flecks = corrosion(p * 38.0);
	float runs = corrosion(p * vec3(11.0, 3.8, 11.0));
	float broad = corrosion(p * vec3(3.8, 5.2, 3.8));
	float chipped = 0.41 * runs + 0.34 * broad + 0.25 * flecks;
	float primer = smoothstep(wear - 0.10, wear + 0.05, chipped);
	float exposed = smoothstep(wear + 0.025, wear + 0.115, chipped);
	float waterline = (broad - 0.5) * 0.14;
	float wet = 1.0 - smoothstep(waterline - 0.08, waterline + 0.19, metal.y);
	float salt_band = smoothstep(waterline + 0.07, waterline + 0.24, metal.y)
		* (1.0 - smoothstep(waterline + 0.38, waterline + 0.64, metal.y));
	vec3 salt = texture(salt_grain, vec2(p.x + p.z * 0.68, p.y) * 3.3).rgb;
	float crust = salt_band * smoothstep(0.42, 0.70, broad * 0.64 + salt.r * 0.36);
	vec3 tile = has_surface_grain ? texture(surface_grain, UV).rgb : vec3(1.0);
	vec3 paint = paint_color.rgb * tile * (0.80 + 0.25 * broad);
	vec3 oxide = mix(vec3(0.27, 0.080, 0.028), vec3(0.073, 0.030, 0.016), flecks);
	vec3 exposed_metal = mix(mix(paint, vec3(0.30, 0.098, 0.054), primer), oxide, exposed);
	ALBEDO = mix(exposed_metal, salt * vec3(0.64, 0.61, 0.54), crust * 0.61) * (1.0 - 0.26 * wet);
	METALLIC = mix(authored_metallic, 0.16, max(exposed, crust));
	ROUGHNESS = mix(clamp(authored_roughness + 0.11 * flecks + 0.15 * crust, 0.0, 1.0),
		0.40 + 0.16 * flecks, wet);
}
