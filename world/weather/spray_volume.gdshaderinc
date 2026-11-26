uniform sampler2D solid_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform sampler3D spray_billows : repeat_enable, filter_linear;

struct SprayRay {
	vec3 origin;
	vec3 direction;
	vec3 view_origin;
	vec3 view_direction;
};

vec3 spray_unproject(vec2 screen, float depth, mat4 inv_proj) {
	vec4 point = inv_proj * vec4(screen * 2.0 - 1.0, mix(CLIP_SPACE_FAR, 1.0, depth), 1.0);
	return point.xyz / max(point.w, 0.000001);
}

// The near plane supplies a per-pixel origin for perspective, orthographic and inside-volume views.
SprayRay spray_view_ray(vec2 screen, mat4 inv_proj, mat4 inv_view) {
	SprayRay ray;
	ray.view_origin = spray_unproject(screen, 1.0, inv_proj);
	ray.view_direction = normalize(spray_unproject(screen, 0.5, inv_proj) - ray.view_origin);
	ray.origin = (inv_view * vec4(ray.view_origin, 1.0)).xyz;
	ray.direction = mat3(inv_view) * ray.view_direction;
	return ray;
}

float spray_solid_distance(vec2 screen, mat4 inv_proj, SprayRay ray) {
	float depth = textureLod(solid_depth, screen, 0.0).r;
	vec3 hit = spray_unproject(screen, depth, inv_proj);
	return dot(hit - ray.view_origin, ray.view_direction);
}

// Local direction retains its world-ray parameter in metres even for a long, thin jet.
vec2 spray_sphere_span(vec3 local_origin, vec3 local_dir) {
	float a = dot(local_dir, local_dir);
	float middle = -dot(local_origin, local_dir) / a;
	vec3 closest = local_origin + middle * local_dir;
	float h = 1.0 - dot(closest, closest);
	if (h <= 0.0) return vec2(0.0, -1.0);
	float half_chord = sqrt(h / a);
	return middle + vec2(-half_chord, half_chord);
}

vec2 visible_mist_span(vec3 origin, vec3 direction, vec2 screen, mat4 inv_proj, SprayRay ray) {
	vec2 span = spray_sphere_span(origin, direction);
	span.x = max(0.0, span.x);
	if (span.y > span.x) {
		span.y = min(span.y, spray_solid_distance(screen, inv_proj, ray));
	}
	return span;
}

float spray_fragment_depth(vec3 world_point, mat4 view, mat4 proj) {
	vec4 clip = proj * (view * vec4(world_point, 1.0));
	return clamp((clip.z / clip.w - CLIP_SPACE_FAR) / (1.0 - CLIP_SPACE_FAR), 0.0, 1.0);
}
