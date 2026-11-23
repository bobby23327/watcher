uniform sampler2D mirror_view : repeat_disable, filter_linear;
uniform mat4 mirror_projection;
uniform vec3 mirror_eye;
uniform float mirror_visibility = 0.0;

const float MIN_REFLECTED_ALTITUDE = 0.006;
const float MIRROR_BORDER = 0.035;

vec4 water_mirror(vec3 to_surface, vec3 world_normal, float plane_y, float roughness) {
	if (mirror_visibility <= 0.0) return vec4(0.0);
	vec3 reflected_ray = reflect(to_surface, world_normal);
	if (reflected_ray.y <= MIN_REFLECTED_ALTITUDE) return vec4(0.0);
	vec3 crossing = mirror_eye + reflected_ray * ((plane_y - mirror_eye.y) / reflected_ray.y);
	vec4 clip = mirror_projection * vec4(crossing, 1.0);
	vec2 uv = clip.xy / clip.w * vec2(0.5, -0.5) + 0.5;
	vec2 border = min(uv, 1.0 - uv);
	float coverage = smoothstep(0.0, MIRROR_BORDER, min(border.x, border.y)) * mirror_visibility;
	if (coverage <= 0.0) return vec4(0.0);
	vec2 texel = 1.0 / vec2(textureSize(mirror_view, 0));
	vec2 footprint = min(fwidth(uv) * 0.35 + texel * (roughness * roughness * 16.0), texel * 3.0);
	vec3 result = texture(mirror_view, uv + footprint).rgb + texture(mirror_view, uv - footprint).rgb;
	footprint.x = -footprint.x;
	result += texture(mirror_view, uv + footprint).rgb + texture(mirror_view, uv - footprint).rgb;
	return vec4(result * 0.25, coverage);
}
