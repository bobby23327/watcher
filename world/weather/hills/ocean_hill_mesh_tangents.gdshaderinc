struct HillMeshTangents {
	vec4 slopes;
	vec4 inverse_map;
	vec4 short_and_compression;
};

HillMeshTangents hill_mesh_tangents_projected(vec2 position, mat2 projected_response, vec2 hill_slope, vec4 projection,
		vec4 slopes, vec4 basis, vec3 short_form, float compression) {
	HillMeshTangents face = HillMeshTangents(slopes, basis, vec4(short_form, compression));
	if (!hill_surface_active || hill_optical_controls.x <= 0.0 || hill_macro_only()) return face;
	vec2 sx = dFdx(hill_slope), sy = dFdy(hill_slope);
	vec2 px = dFdx(position), py = dFdy(position);
	float area = px.x * py.y - px.y * py.x;
	if (all(equal(sx, vec2(0.0))) && all(equal(sy, vec2(0.0)))) return face;
	if (area * area <= max(1e-20, 1e-10 * dot(px, px) * dot(py, py))) return face;
	vec3 normal = normalize(vec3(-hill_slope.x, 1.0, -hill_slope.y));
	vec3 east = hill_normal_derivative(normal, (sx * py.y - sy * px.y) / area);
	vec3 south = hill_normal_derivative(normal, (sy * px.x - sx * py.x) / area);
	// For p = p0 + s*N.xz, M0 * inverse(M) = I - s*d(N.xz)/dp. Work in final horizontal metres.
	mat2 change = -1.0 * transpose(projected_response * mat2(east.xz, south.xz));
	mat2 transport = mat2(1.0) + change;
	mat2 original = mat2(basis.xy, basis.zw);
	mat2 corrected = transport * original;
	vec2 vertical = vec2(east.y, south.y);
	// The coastal packet, retained water and mean elevation are already differentiated in final world coordinates.
	vec2 delta = change * (slopes.zw - projection.xy) + projection.z * vertical;
	face.slopes = slopes + vec4(delta - change * (original * hill_slope), delta);
	face.inverse_map = vec4(corrected[0], corrected[1]);
	face.short_and_compression.xy = transport * short_form.xy + projection.w * vertical;
	float ratio = determinant(transport);
	face.short_and_compression.w = 1.0 - (1.0 - compression) / (max(abs(ratio), 0.10) * (ratio < 0.0 ? -1.0 : 1.0));
	return face;
}

HillMeshTangents hill_mesh_tangents(vec2 position, mat2 orbit_response, vec2 hill_slope, vec4 projection,
		vec4 slopes, vec4 basis, vec3 short_form, float compression) {
	return hill_mesh_tangents_projected(position, projection.z * orbit_response, hill_slope, projection,
			slopes, basis, short_form, compression);
}
