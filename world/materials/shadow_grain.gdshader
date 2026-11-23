shader_type canvas_item;
render_mode unshaded, blend_disabled;
uniform bool value_study = false;
uniform sampler2D exposed_scene : hint_screen_texture, repeat_disable, filter_nearest;

void fragment() {
	vec3 color = textureLod(exposed_scene,SCREEN_UV,0.0).rgb;
	float value = dot(color,vec3(0.2126,0.7152,0.0722));
	vec2 pixel = floor(FRAGCOORD.xy);
	float grain = fract(52.9829189*fract(dot(pixel,vec2(0.06711056,0.00583715))))-0.5;
	float shadow = smoothstep(0.012,0.06,value)*(1.0-smoothstep(0.18,0.40,value));
	COLOR = vec4((value_study ? vec3(value) : color)+vec3(grain*shadow/180.0),1.0);
}
