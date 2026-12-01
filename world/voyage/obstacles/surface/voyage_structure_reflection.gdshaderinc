uniform sampler2D voyage_structure_reflection_view : repeat_disable, filter_linear;
uniform mat4 voyage_structure_reflection_projection;
uniform vec4 voyage_structure_reflection_eye_reach;
uniform float voyage_structure_reflection_strength = 0.0;

vec3 voyage_structure_reflected_radiance(vec3 sky, vec3 world_point, vec3 reflected_ray, float roughness) {
	if (voyage_structure_reflection_strength <= 0.0 || reflected_ray.y <= 0.0) return sky;
	const float BORDER_UV = 0.025;
	const float MAX_BLUR_PIXELS = 3.0;
	vec4 eye_reach = voyage_structure_reflection_eye_reach;
	// Waves rotate the reflected ray from the surface, so a foreground crest gets a longer parallax lever.
	float reflected_path = max(0.0, eye_reach.w - distance(world_point, eye_reach.xyz));
	vec3 target = world_point + reflected_ray * reflected_path;
	vec4 clip = voyage_structure_reflection_projection * vec4(target, 1.0);
	if (clip.w <= 0.0) return sky;
	vec2 uv = clip.xy / clip.w * vec2(0.5, -0.5) + 0.5;
	vec2 edge = min(uv, 1.0 - uv);
	float weight = smoothstep(0.0, BORDER_UV, min(edge.x, edge.y)) * voyage_structure_reflection_strength;
	if (weight <= 0.0) return sky;
	vec4 captured = textureLod(voyage_structure_reflection_view, uv, 0.0);
	float blur = MAX_BLUR_PIXELS * roughness * roughness;
	if (blur >= 0.5) {
		vec2 step_uv = vec2(0.89, 0.46) * blur / vec2(textureSize(voyage_structure_reflection_view, 0));
		vec4 a = textureLod(voyage_structure_reflection_view, uv + step_uv, 0.0);
		vec4 b = textureLod(voyage_structure_reflection_view, uv - step_uv, 0.0);
		captured = mix(captured, 0.25 * (a + b) + 0.5 * captured, smoothstep(0.5, 1.0, blur));
	}
	return sky * (1.0 - captured.a * weight) + captured.rgb * weight;
}
