shader_type sky;

#include "res://world/weather/horizon_light.gdshaderinc"

uniform sampler2D vapor : repeat_enable, filter_linear_mipmap;
uniform float squall : hint_range(0.0,1.0) = 0.0;
uniform float anomaly : hint_range(0.0,1.0) = 0.0;
uniform float cloud_clock = 0.0;

float cloud_density(vec2 sheet,vec2 wind) {
	float mass = texture(vapor,sheet*0.28+wind).r;
	float folds = texture(vapor,sheet*0.77+vec2(mass*0.13,0.08)+wind*1.4).r;
	float thin = texture(vapor,sheet*2.21-wind*0.3).r;
	return mass*0.61+folds*0.29+thin*0.10;
}

void sky(){
	vec3 ray = normalize(EYEDIR);
	float altitude = max(0.0,ray.y);
	float rim = exp(-altitude*7.0);
	float west = sunset_direction(ray);
	vec3 zenith = mix(mix(vec3(0.017,0.042,0.092),vec3(0.026,0.050,0.085),squall),vec3(0.017,0.025,0.06),anomaly);
	vec3 clear = mix(zenith,horizon_light(ray,squall,anomaly),rim);
	vec2 sheet = ray.xz/(0.11+altitude)*0.48;
	vec2 wind = vec2(cloud_clock*0.00085,-cloud_clock*0.00036);
	float cover = cloud_density(sheet,wind);
	float shifted = cloud_density(sheet+vec2(-0.045,-0.02),wind);
	float mask = smoothstep(0.37-0.08*squall,0.59-0.07*squall,cover);
	float silver = clamp((shifted-cover)*4.6+0.12,0.0,1.0)*rim;
	vec3 base = mix(vec3(0.026,0.042,0.088),vec3(0.12,0.105,0.14),rim*(0.4+west*0.6));
	base = mix(mix(base,vec3(0.019,0.029,0.047),squall),vec3(0.06,0.078,0.115),anomaly);
	vec3 clouds = base + vec3(0.8,0.48,0.31)*silver*(1.0-squall)*(1.0-anomaly);
	float fade = smoothstep(-0.025,0.12,ray.y);
	COLOR = mix(clear,clouds,mask*fade*0.96);
}
