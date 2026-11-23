shader_type canvas_item;
render_mode unshaded, blend_disabled;
uniform bool value_study = false;
uniform sampler2D exposed_scene : hint_screen_texture, repeat_disable, filter_nearest;

const vec3 LUMINANCE = vec3(0.2126,0.7152,0.0722);
const float GRAIN_CODE_LEVELS = 180.0;
const float LINEAR_GRAIN_CUTOFF = 0.13286832;

float display_grain(float luminance, float grain) {
	float display_value = luminance;
	float linear_per_code = 1.0;
#if CURRENT_RENDERER != RENDERER_COMPATIBILITY
	// Forward+ renders this canvas into a linear HDR target; the grain is calibrated in display code values.
	if (luminance >= LINEAR_GRAIN_CUTOFF) return 0.0;
	display_value = luminance <= 0.0031308 ? 12.92*luminance : 1.055*pow(luminance,1.0/2.4)-0.055;
	linear_per_code = display_value <= 0.04045 ? 1.0/12.92 : 2.4*luminance/(display_value+0.055);
#endif
	float shadow = smoothstep(0.012,0.06,display_value)*(1.0-smoothstep(0.18,0.40,display_value));
	return grain*shadow*linear_per_code/GRAIN_CODE_LEVELS;
}

void fragment() {
	vec3 color = textureLod(exposed_scene,SCREEN_UV,0.0).rgb;
	float value = max(0.0,dot(color,LUMINANCE));
	vec2 pixel = floor(FRAGCOORD.xy);
	float grain = fract(52.9829189*fract(dot(pixel,vec2(0.06711056,0.00583715))))-0.5;
	COLOR = vec4((value_study ? vec3(value) : color)+vec3(display_grain(value,grain)),1.0);
}
