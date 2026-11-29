struct FoamPatch {
	vec2 point;
	mat2 tangent;
};

FoamPatch foam_patch_at(vec2 drifting_parcel) {
	// Each shear bends a sheet without changing its area. Their composition turns the bubble
	// rims in different directions while keeping them continuous across the whole patch.
	const vec2 BEND_X_FREQUENCIES = vec2(0.46, 0.93);
	const vec2 BEND_Z_FREQUENCIES = vec2(0.39, 0.81);
	const vec2 BEND_X_METERS = vec2(1.46, 0.34);
	const vec2 BEND_Z_METERS = vec2(1.42, 0.47);
	vec2 phase_x = drifting_parcel.y * BEND_X_FREQUENCIES + vec2(1.1, -0.8);
	float x = drifting_parcel.x + dot(sin(phase_x), BEND_X_METERS);
	vec2 phase_z = x * BEND_Z_FREQUENCIES + vec2(-0.7, 2.4);
	float z = drifting_parcel.y + dot(sin(phase_z), BEND_Z_METERS);
	float dx_dz = dot(cos(phase_x), BEND_X_METERS * BEND_X_FREQUENCIES);
	float dz_dx = dot(cos(phase_z), BEND_Z_METERS * BEND_Z_FREQUENCIES);
	return FoamPatch(vec2(x, z), mat2(vec2(1.0, dz_dx), vec2(dx_dz, 1.0 + dx_dz * dz_dx)));
}
