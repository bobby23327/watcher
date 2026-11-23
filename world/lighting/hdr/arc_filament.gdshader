shader_type spatial;

uniform vec4 arc_tint : source_color = vec4(1.0, 0.94, 0.76, 1.0);
uniform float arc_radiance : hint_range(0.0, 32.0) = 7.0;

const float HOT_COLUMN_HALF_LENGTH_M = 0.36;
const float ELECTRODE_HEIGHT_M = 0.63;
const vec3 COLD_ELECTRODE = vec3(0.052, 0.035, 0.022);
const vec3 ARC_EDGE_SPECTRUM = vec3(1.0, 0.48, 0.17);
const vec3 ARC_CORE_SPECTRUM = vec3(1.0, 0.93, 0.78);
varying float height_above_arc_centre_m;

void vertex() {
	height_above_arc_centre_m = VERTEX.y;
}

void fragment() {
	float live = step(0.0001, arc_radiance);
	float column = 1.0 - smoothstep(HOT_COLUMN_HALF_LENGTH_M, ELECTRODE_HEIGHT_M, abs(height_above_arc_centre_m));
	// The luminous column has a shorter optical path at its silhouette and loses heat at the electrodes.
	float chord = clamp(abs(dot(normalize(NORMAL), normalize(VIEW))), 0.0, 1.0);
	float hot = column * chord * chord * chord;
	vec3 spectrum = mix(ARC_EDGE_SPECTRUM, ARC_CORE_SPECTRUM, hot);
	ALBEDO = COLD_ELECTRODE * (1.0 - live);
	ROUGHNESS = 0.76;
	SPECULAR = 0.22 * (1.0 - live);
	EMISSION = arc_tint.rgb * spectrum * arc_radiance * mix(0.009, 1.0, hot);
}
