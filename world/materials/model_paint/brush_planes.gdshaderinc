// Deposit two scales of tapered, slanted marks. Gaps expose the layer underneath.
varying vec3 mp_stroke_anchor;
#ifdef MODEL_PAINT_UV
varying vec2 mp_anchor_uv;
#endif
#ifdef MODEL_PAINT_DIRECT
varying float mp_surface_specular;
varying float mp_diffuse_weight;
#endif

vec3 mp_cell_hash(vec3 mp_cell) {
	vec3 mp_h = fract(mp_cell * vec3(0.1031, 0.11369, 0.13787));
	mp_h += dot(mp_h, mp_h.yzx + 19.19);
	return fract((mp_h.xxy + mp_h.yzz) * mp_h.zyx);
}

vec4 mp_brush_plane(vec3 mp_position) {
	// Bend whole rows before seeding dabs. The seed sets length, width, rake and pigment.
	mp_position.y += 0.58 * sin(0.56 * mp_position.x + 0.69 * mp_position.z);
	mp_position.z += 0.33 * sin(0.71 * mp_position.y - 0.47 * mp_position.x);
	vec3 mp_width = max(fwidth(mp_position), vec3(0.0001));
	float mp_span = max(mp_width.x, max(mp_width.y, mp_width.z));
	float mp_resolved = 1.0 - smoothstep(0.24, 0.84, mp_span);
	mp_position.x += mp_cell_hash(vec3(13.8, floor(mp_position.yz))).x;
	vec3 mp_key = floor(mp_position);
	vec3 mp_size = mp_cell_hash(mp_key + vec3(9.18, 5.96, 17.41));
	vec3 mp_dab = mp_cell_hash(mp_key) * 2.0 - 1.0;
	vec3 mp_offset = fract(mp_position) - 0.5;
	float mp_along = mp_offset.x + mp_offset.y * mp_dab.z * 0.48;
	float mp_across = mp_offset.y + mp_offset.x * mp_dab.x * 0.40 - 0.09 * mp_dab.y;
	float mp_end = abs(mp_along) + 0.21 * abs(mp_across) - mix(0.26, 0.48, mp_size.x);
	float mp_taper = mix(1.0, 0.65, smoothstep(-0.27, 0.45, mp_along));
	float mp_edge = abs(mp_across) - mix(0.16, 0.39, mp_size.y) * mp_taper;
	float mp_depth = abs(mp_offset.z + 0.16 * mp_along * mp_dab.z) - mix(0.32, 0.46, mp_size.z);
	float mp_border = max(mp_end, max(mp_edge, mp_depth));
	float mp_mask = 1.0 - smoothstep(-0.045 - 0.55 * mp_span, 0.045 + 0.55 * mp_span, mp_border);
	return vec4(mp_dab, mp_mask * mp_resolved);
}

struct MpBrushSample {
	vec3 mark;
	vec3 dx;
	vec3 dy;
	vec2 rise;
};

MpBrushSample mp_sample(vec3 mp_anchor, vec3 mp_view_pos) {
#ifdef MODEL_PAINT_UV
	// One shared material may cover skinned UV islands and a rigid mesh with no UVs.
	vec2 mp_uv_dx = dFdx(mp_anchor_uv), mp_uv_dy = dFdy(mp_anchor_uv);
	float mp_uv_area = abs(mp_uv_dx.x * mp_uv_dy.y - mp_uv_dx.y * mp_uv_dy.x);
	if (mp_uv_area > max(1e-15, 1e-5 * length(mp_uv_dx) * length(mp_uv_dy))) {
		mp_anchor = vec3(mp_anchor_uv * 1.7, 0.51);
	}
#endif
	vec3 mp_coords = vec3(dot(mp_anchor, vec3(0.84, 0.32, -0.44)),
			dot(mp_anchor, vec3(-0.20, 0.94, 0.28)), dot(mp_anchor, vec3(0.50, -0.14, 0.85)));
	mp_coords += 0.12 * sin(mp_coords.zxy * vec3(1.7, 2.1, 1.3) + mp_coords.yzx * 0.68);
	vec4 mp_wide = mp_brush_plane(mp_coords * vec3(2.65, 6.25, 3.75));
	vec3 mp_cross = vec3(dot(mp_coords, vec3(0.90, -0.36, 0.25)),
			dot(mp_coords, vec3(0.40, 0.91, -0.10)), dot(mp_coords, vec3(-0.21, 0.19, 0.96)));
	vec4 mp_short = mp_brush_plane(mp_cross * vec3(4.35, 10.4, 6.2) + vec3(5.39, 0.83, 2.67));
	vec3 mp_stroke = mix(mp_wide.rgb * mp_wide.a, mp_short.rgb, 0.76 * mp_short.a);
	return MpBrushSample(mp_stroke, dFdx(mp_view_pos), dFdy(mp_view_pos),
			vec2(dot(dFdx(mp_coords), mp_stroke), dot(dFdy(mp_coords), mp_stroke)));
}

void mp_finish(MpBrushSample mp_sampled, inout vec3 mp_colour, inout vec3 mp_view_normal, float mp_rough, float mp_metal) {
	vec3 mp_stroke = mp_sampled.mark;
	vec3 mp_n = normalize(mp_view_normal);
	vec3 mp_u = cross(mp_sampled.dy, mp_n), mp_v = cross(mp_n, mp_sampled.dx);
	float mp_det = dot(mp_sampled.dx, mp_u);
	vec3 mp_slope = mp_u * mp_sampled.rise.x + mp_v * mp_sampled.rise.y;
	mp_slope *= sign(mp_det) / max(abs(mp_det), length(mp_slope) + 1e-9);
	float mp_body = mix(0.16, 1.0, smoothstep(0.10, 0.72, mp_rough)) * (1.0 - 0.32 * mp_metal);
	mp_view_normal = normalize(mp_n - mp_slope * (0.36 * mp_body));
	float mp_pigment = mp_stroke.x * (0.16 + 0.14 * mp_body);
	mp_colour *= (1.0 + 0.13 * mp_stroke.y * mp_body) *
			(vec3(1.0) + vec3(0.72, 0.18, -0.54) * mp_pigment);
}
