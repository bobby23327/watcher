shader_type spatial;
render_mode cull_disabled, shadows_disabled, depth_draw_never, particle_trails;
#include "res://world/weather/environment_time.gdshaderinc"
#include "ribbon_clearance.gdshaderinc"

uniform sampler2D grain : repeat_enable, filter_linear_mipmap;
uniform vec3 ribbon_eye;
uniform vec4 pigment : source_color = vec4(0.83, 0.87, 0.84, 0.62);

void fragment() {
	// After trail skinning, even old and interpolated sections obey the current eye and geometry.
	vec3 point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float shell = ribbon_shell_opacity(distance(point, ribbon_eye));
	if (shell <= 0.0) { discard; }
	float clear_air = smoothstep(0.15, 0.85, obstacle_gap(point));
	if (clear_air <= 0.0) { discard; }
	float lengthwise = UV.y;
	float taper = pow(max(sin(PI * lengthwise), 0.0), 0.63);
	vec2 drift = vec2(UV.x * 1.8, lengthwise * 0.44 - ENVIRONMENT_TIME * 0.21);
	float bristle = texture(grain, drift).r;
	float gaps = texture(grain, drift * vec2(2.4, 0.61) + vec2(0.23, ENVIRONMENT_TIME * 0.08)).r;
	float width = taper * (0.60 + bristle * 0.40);
	float edge = 1.0 - smoothstep(width - 0.19, width + 0.02, abs(2.0 * UV.x - 1.0));
	float ink = smoothstep(0.29, 0.67, bristle * 0.59 + gaps * 0.41);
	ALBEDO = pigment.rgb;
	ROUGHNESS = 1.0;
	EMISSION = pigment.rgb * 0.12;
	ALPHA = edge * ink * pigment.a * COLOR.a * taper * shell * clear_air;
}
