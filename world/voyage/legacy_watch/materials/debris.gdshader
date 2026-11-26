shader_type spatial;
render_mode diffuse_burley, cull_disabled;
#include "res://world/voyage/legacy_watch/ecology/datum.gdshaderinc"
#include "res://world/weather/environment_time.gdshaderinc"

#include "res://world/ecology/coastal_rock.gdshaderinc"
uniform bool rock_host = false;
varying vec3 coast_normal;
uniform bool submerged_foliage = false;
varying vec3 site;

void vertex() {
	site = VERTEX;
	coast_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	if (submerged_foliage) {
		float wave = sin(ENVIRONMENT_TIME * 0.80 + VERTEX.x * 0.27 + 0.45 * VERTEX.z);
		VERTEX.x += UV2.x * UV2.x * 0.14 * wave;
		VERTEX.z += UV2.x * UV2.x * 0.06 * cos(ENVIRONMENT_TIME * 0.57 + VERTEX.x * 0.31);
	}
}

void fragment() {
	float bands = sin(site.y * 24.0 + 3.3 * sin(dot(site.xz, vec2(1.2, 1.6))));
	float grains = sin(site.x * 13.1 + site.z * 33.0 + 1.7 * sin(site.z * 8.1));
	ALBEDO = pow(COLOR.rgb, vec3(2.2)) * (0.90 + 0.09 * bands + 0.04 * grains);
	ROUGHNESS = submerged_foliage ? 0.53 : mix(0.39, 0.73, smoothstep(-0.2, 1.4, site.y));
	if (rock_host) living_rock(site, normalize(coast_normal), smoothstep(0.25, 0.92, bands), 0.0, false,
			ALBEDO, ROUGHNESS, NORMAL, mat3(VIEW_MATRIX));
	SPECULAR = 0.33;
}
