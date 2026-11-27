#include "res://world/weather/spray_ray.gdshaderinc"

uniform sampler2D solid_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform sampler3D spray_billows : repeat_enable, filter_linear;

float spray_solid_distance(vec2 screen, mat4 inv_proj, SprayRay ray) {
	float depth = textureLod(solid_depth, screen, 0.0).r;
	vec3 hit = spray_unproject(screen, depth, inv_proj);
	return dot(hit - ray.view_origin, ray.view_direction);
}

vec2 visible_mist_span(vec3 origin, vec3 direction, vec2 screen, mat4 inv_proj, SprayRay ray) {
	vec2 span = spray_sphere_span(origin, direction);
	span.x = max(0.0, span.x);
	if (span.y > span.x) {
		span.y = min(span.y, spray_solid_distance(screen, inv_proj, ray));
	}
	return span;
}
