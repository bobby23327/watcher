float ocean_horizon_handoff(vec3 eye_m, vec3 eye_to_surface, vec2 range_and_depth_m, vec2 screen_uv, mat4 inverse_projection, mat4 projection) {
	const float km_per_metre = 0.001;
	float handoff = 0.0;
	vec2 far_plane = inverse_projection[2].zw * CLIP_SPACE_FAR + inverse_projection[3].zw;
	float far_km = -far_plane.x * km_per_metre / far_plane.y;
	float sea_km;
	if (projection[3][3] == 1.0 || far_km >= MARITIME_SEA_HANDOFF_KM.y) {
		float weight = maritime_far_sea_weight(range_and_depth_m.x * km_per_metre);
		if (weight > 0.0 && (projection[3][3] == 1.0
				|| maritime_sea_hit(eye_m * km_per_metre, eye_to_surface / range_and_depth_m.x, sea_km))) {
			handoff = weight;
		}
	} else {
		float depth_fraction = range_and_depth_m.y * km_per_metre / far_km;
		float weight = smoothstep(MARITIME_SEA_CLIP_HANDOFF.x, MARITIME_SEA_CLIP_HANDOFF.y, depth_fraction);
		// An opaque object behind the waves still needs water over it instead of a sky blend.
		if (weight > 0.0 && textureLod(terrain_depth, screen_uv, 0.0).r == 0.0
				&& maritime_sea_hit(eye_m * km_per_metre, eye_to_surface / range_and_depth_m.x, sea_km)) {
			handoff = weight;
		}
	}
	return handoff;
}
