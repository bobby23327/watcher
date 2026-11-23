shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_back, shadows_disabled, fog_disabled;
#include "res://world/weather/fog/fog_extent.gdshaderinc"

uniform vec4 beam_color : source_color = vec4(1.0,0.94,0.76,1.0);
uniform vec4 skirt_color : source_color = vec4(0.95,0.60,0.19,1.0);
uniform vec2 marine_air = vec2(0.0);
uniform float daylight = 0.0;
uniform float volumetric_reach = 0.0;
uniform sampler2D marine_noise : repeat_enable, filter_linear_mipmap;
uniform sampler2D scene_depth : hint_depth_texture, repeat_disable, filter_nearest;
instance uniform float inner_lens = 0.0;
varying float run;
varying vec3 axis_view;
varying vec3 radial_view;
varying vec3 world_point;

void vertex() {
	run = -VERTEX.z;
	axis_view = normalize((MODELVIEW_MATRIX * vec4(0.0,0.0,-1.0,0.0)).xyz);
	radial_view = normalize((MODELVIEW_MATRIX * vec4(normalize(VERTEX.xy),0.0,0.0)).xyz);
	world_point = (MODEL_MATRIX * vec4(VERTEX,1.0)).xyz;
}

float suspended_mist(vec3 p, float wind_time) {
	vec2 drift = vec2(-0.011,0.004) * wind_time;
	vec2 slice = vec2(p.x*0.64+p.z*0.53, p.y*1.4+p.z*0.12);
	float bank = texture(marine_noise, slice*0.023+drift).r;
	float rain = texture(marine_noise, (slice+vec2(p.y*0.85,0.0))*vec2(0.23,0.028)+drift*2.3).r;
	float ribbons = smoothstep(0.28,0.68,bank*0.72 + rain*0.28);
	return mix(0.18,1.30,ribbons) * (1.0+marine_air.x*0.21);
}

float depth_fade(vec2 uv, mat4 inverse_projection, float surface_z) {
	float depth = texture(scene_depth,uv).r;
	vec4 back = inverse_projection * vec4(uv*2.0-1.0,depth,1.0);
	return smoothstep(0.0, 1.6, surface_z-back.z/back.w);
}

float distant_beam_weight(float camera_depth, float lens_distance) {
	if (volumetric_reach <= 0.0) {
		return 1.0;
	}
	float outside_view = smoothstep(volumetric_reach * 0.72, volumetric_reach, camera_depth);
	float outside_bank = smoothstep(COASTAL_FOG_RADIUS_M.x, COASTAL_FOG_RADIUS_M.y, lens_distance);
	return max(outside_bank, outside_view);
}

void fragment() {
	float facing = max(0.12,length(cross(VIEW,normalize(axis_view))));
	float chord = clamp(abs(dot(normalize(radial_view),VIEW))/facing,0.0,1.0);
	float fringe = pow(chord,mix(2.4,3.8,inner_lens));
	float air = suspended_mist(world_point,TIME);
	float reach = mix(178.0,120.0,marine_air.x) + marine_air.y*30.0;
	float fade = exp(-run/reach)/(1.0+run*0.012);
	float strength = mix(0.74,0.095,daylight) * (1.0+marine_air.x*0.36);
	ALBEDO = mix(skirt_color.rgb,beam_color.rgb,inner_lens*0.88+0.12*chord);
	ALPHA = fringe*fade*air*strength*smoothstep(0.72,2.2,run)*depth_fade(SCREEN_UV,INV_PROJECTION_MATRIX,VERTEX.z)
		* distant_beam_weight(-VERTEX.z, run);
}
