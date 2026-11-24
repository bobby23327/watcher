uniform sampler2D solid_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform sampler3D spray_billows : repeat_enable, filter_linear;

struct SprayRay {
	vec3 origin;
	vec3 direction;
	float limit;
};

vec3 spray_unproject(vec2 screen, float depth, mat4 inv_proj) {
	vec4 point = inv_proj * vec4(screen * 2.0 - 1.0, mix(CLIP_SPACE_FAR, 1.0, depth), 1.0);
	return point.xyz / max(point.w, 0.000001);
}

// The near plane supplies a per-pixel origin for perspective, orthographic and inside-volume views.
SprayRay spray_view_ray(vec2 screen, mat4 inv_proj, mat4 inv_view) {
	vec3 near_view = spray_unproject(screen, 1.0, inv_proj);
	vec3 dir_view = normalize(spray_unproject(screen, 0.5, inv_proj) - near_view);
	float depth = textureLod(solid_depth, screen, 0.0).r;
	vec3 hit = spray_unproject(screen, depth, inv_proj);
	SprayRay ray;
	ray.origin = (inv_view * vec4(near_view, 1.0)).xyz;
	ray.direction = mat3(inv_view) * dir_view;
	ray.limit = dot(hit - near_view, dir_view);
	return ray;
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

float spray_fragment_depth(vec3 world_point, mat4 view, mat4 proj) {
	vec4 clip = proj * (view * vec4(world_point, 1.0));
	return clamp((clip.z / clip.w - CLIP_SPACE_FAR) / (1.0 - CLIP_SPACE_FAR), 0.0, 1.0);
}
