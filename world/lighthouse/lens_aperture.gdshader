shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_back;

uniform vec4 optical_tint : source_color = vec4(1.0,0.94,0.76,1.0);
uniform float daylight : hint_range(0.0, 1.0) = 0.0;
const float CORE_HALF_ANGLE = 0.050;
const float SHOULDER_HALF_ANGLE = 0.145;
const float PEAK_RADIANCE = 7.5;
const float NIGHT_SIGNAL_RADIANCE = 15.0;
const float SIGNAL_AZIMUTH_SLOPE = tan(radians(4.0));
const float SIGNAL_DEPRESSION_SLOPE = tan(radians(18.0));
const float PRISM_PITCH_M = 0.062;
varying flat vec3 optical_axis;
varying flat vec3 optical_up;
varying vec2 pupil_metres;

void vertex() {
	optical_axis = normalize((MODELVIEW_MATRIX * vec4(0.0,0.0,1.0,0.0)).xyz);
	optical_up = normalize((MODELVIEW_MATRIX * vec4(0.0,1.0,0.0,0.0)).xyz);
	pupil_metres = VERTEX.xy;
}

float approach_flash(vec3 view, float forward) {
	// The lower prism spill reaches the approach below the lantern while retaining a short flash in azimuth.
	vec2 slope = vec2(dot(view, cross(optical_up,optical_axis)), dot(view,optical_up)) / max(forward,0.0001);
	float vertical_width = slope.y < 0.0 ? SIGNAL_DEPRESSION_SLOPE : CORE_HALF_ANGLE;
	vec2 offset = slope / vec2(SIGNAL_AZIMUTH_SLOPE, vertical_width);
	return exp2(-dot(offset,offset));
}

void fragment() {
	float radius = length(pupil_metres);
	float rim = 1.0-smoothstep(0.46,0.50,radius);
	float cosine = clamp(dot(optical_axis,VIEW),0.0,1.0);
	float sin2 = 1.0-cosine*cosine;
	float flash = 0.82*exp2(-sin2/(CORE_HALF_ANGLE*CORE_HALF_ANGLE))
		+ 0.18*exp2(-sin2/(SHOULDER_HALF_ANGLE*SHOULDER_HALF_ANGLE));
	float rings = radius/PRISM_PITCH_M;
	float modulation = 1.0-smoothstep(0.18,0.52,fwidth(rings));
	float facets = 0.77 + 0.23*modulation*cos(TAU*rings);
	float night_peak = (1.0-daylight) * NIGHT_SIGNAL_RADIANCE;
	float peak = PEAK_RADIANCE + night_peak;
	float radiance = PEAK_RADIANCE*flash + night_peak*approach_flash(VIEW,cosine);
	ALBEDO = optical_tint.rgb * peak;
	ALPHA = rim * facets * (radiance/peak);
}
