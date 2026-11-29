uniform sampler2D wavelet_ink_atlas : hint_default_black, repeat_disable, filter_linear_mipmap_anisotropic;
uniform float wavelet_ink_strength : hint_range(0.0, 1.0) = 0.82;

const vec2 INK_VIEW_RANGE_M = vec2(14.0, 34.0);
const vec2 INK_PIXEL_RANGE_M = vec2(0.035, 0.14);

vec2 wavelet_ink_heading() {
	vec2 old = ripple_headings.xy, current = ripple_headings.zw;
	if (ripple_blend >= 1.0) return current;
	float angle = atan(old.x * current.y - old.y * current.x, dot(old, current)) * ripple_blend;
	return wind_frame(old) * vec2(cos(angle), sin(angle));
}

uint wavelet_cell_seed(ivec2 cell) {
	uvec2 u = uvec2(cell);
	uint bits = u.x * 1597334677u ^ u.y * 3812015801u;
	bits ^= bits >> 16u;
	bits *= 2246822519u;
	return bits ^ (bits >> 13u);
}

vec2 wavelet_brush_stamp(vec2 parcel, mat2 parcel_grad, vec2 heading, float phase, vec2 phase_grad) {
	float width_m = clamp(0.94 * fft_detail_scale_m.z, 1.3, 4.0);
	vec2 chart = parcel / width_m;
	chart.x += 0.5 * mod(floor(chart.y), 2.0);
	vec2 local = fract(chart) - 0.5;
	uint seed = wavelet_cell_seed(ivec2(floor(chart)));
	vec2 tile = vec2(float(seed & 1u), float((seed >> 1u) & 1u));
	float skew = (float((seed >> 2u) & 255u) / 255.0 - 0.5) * 0.48;
	vec2 tangent = normalize(vec2(-heading.y, heading.x) + skew * heading);
	float scale = mix(1.04, 1.56, float((seed >> 10u) & 255u) / 255.0);
	if ((seed & 262144u) != 0u) scale = -scale;
	vec2 cross_stroke = vec2(tangent.y, -tangent.x);
	// Limit cross-crest travel so a sharp mesh triangle cannot fold a painted hairline back over itself.
	float phase_scale = inversesqrt(1.0 + 0.85 * phase * phase);
	const float PHASE_TO_CELL = 0.085;
	vec2 brush = vec2(0.5 + scale * dot(local, tangent),
			0.54 + 1.10 * dot(local, cross_stroke) + PHASE_TO_CELL * phase * phase_scale);
	float edge = max(abs(local.x), abs(local.y));
	float taper = (1.0 - smoothstep(0.38, 0.50, edge)) * (1.0 - smoothstep(0.40, 0.49, abs(brush.x - 0.5)));
	vec2 du = transpose(parcel_grad) * tangent * (scale / width_m);
	vec2 dv = transpose(parcel_grad) * cross_stroke * (1.10 / width_m)
			+ phase_grad * (PHASE_TO_CELL * phase_scale * phase_scale * phase_scale);
	vec2 uv = 0.5 * (tile + clamp(brush, vec2(0.03), vec2(0.97)));
	vec2 pigment = textureGrad(wavelet_ink_atlas, uv, vec2(du.x, dv.x) * 0.5, vec2(du.y, dv.y) * 0.5).rg;
	// Keep dry bristles and diluted edges graded even in the most heavily inked part of a stroke.
	return taper * vec2(pigment.r / (0.29 + 0.71 * pigment.r), pigment.g * (1.8 - 0.8 * pigment.g));
}

vec2 wavelet_ink_coverage(vec2 parcel, mat2 parcel_grad, float pixel_m, float range_m, float column_m, vec3 short_form, vec2 footprint_slope) {
	float wind = min(1.0, wind_ripple_amplitude(sea_wind_speed_mps, ripple_gain, anomaly));
	if (wavelet_ink_strength * wind <= 0.0) return vec2(0.0);
	vec2 heading = wavelet_ink_heading();
	vec2 band_heights = fft_band_gains().zw * fft_band_contributions.zw;
	vec2 band_slopes = band_heights * (TAU / fft_detail_scale_m.zw);
	float rms = max(0.055, length(band_slopes));
	// The brush crosses its centre when the short-wave face rolls over, even on a passing long swell.
	float phase = dot(short_form.xy, heading) / rms;
	float mesh_phase = dot(footprint_slope, heading) / rms;
	vec2 phase_grad = vec2(dFdx(mesh_phase), dFdy(mesh_phase));
	float height_rms = length(band_heights);
	float elevation = short_form.z / max(0.008, height_rms);
	float crest = smoothstep(-0.12, 0.65, elevation) * smoothstep(0.0, 0.25, abs(elevation) + abs(phase));
	crest *= smoothstep(0.001, 0.008, height_rms);
	float resolved = (1.0 - smoothstep(INK_PIXEL_RANGE_M.x, INK_PIXEL_RANGE_M.y, pixel_m))
			* (1.0 - smoothstep(INK_VIEW_RANGE_M.x, INK_VIEW_RANGE_M.y, range_m));
	float cover = wavelet_ink_strength * wind * crest * resolved * smoothstep(0.18, 0.75, column_m);
	if (cover <= 0.0) return vec2(0.0);
	return cover * wavelet_brush_stamp(parcel, parcel_grad, heading, phase, phase_grad);
}
