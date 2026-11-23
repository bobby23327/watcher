shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_back;

uniform vec4 optical_tint : source_color = vec4(1.0,0.94,0.76,1.0);
const float CORE_HALF_ANGLE = 0.050;
const float SHOULDER_HALF_ANGLE = 0.145;
const float PEAK_RADIANCE = 7.5;
const float PRISM_PITCH_M = 0.062;
varying vec3 optical_axis;
varying vec2 pupil_metres;

void vertex() {
	optical_axis = normalize((MODELVIEW_MATRIX * vec4(0.0,0.0,1.0,0.0)).xyz);
	pupil_metres = VERTEX.xy;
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
	ALBEDO = optical_tint.rgb*PEAK_RADIANCE;
	ALPHA = rim*flash*facets;
}
