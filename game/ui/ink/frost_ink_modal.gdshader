shader_type canvas_item;
render_mode unshaded, blend_mix;

global uniform float u_ui_paper_white;

// Logical viewport pixel coordinates of the quad and target safe rect.
uniform vec2 u_quad_origin = vec2(0.0);
uniform vec2 u_quad_size = vec2(1920.0, 1080.0);
uniform vec2 u_rect_center = vec2(960.0, 540.0);
uniform vec2 u_rect_half_size = vec2(372.0, 172.0);
uniform float u_corner_radius = 6.0;

// Locked Frostpunk dynamic ink parameters.
uniform float u_progress : hint_range(0.0, 1.0) = 0.0;
uniform float u_time = 0.0;
uniform float u_turbulence = 1.70;
uniform float u_flow_speed = 0.60;
uniform float u_bleed_px = 76.0;
uniform float u_splatter = 0.85;
uniform float u_scale = 1.0;
uniform float u_max_reach = 251.74;

// Decision shockwave burst (0 -> 1 over 0.55s).
uniform float u_burst : hint_range(0.0, 1.0) = 0.0;
uniform float u_burst_intensity = 1.0;

// Environment advection, accessibility, and quality tier (0=low, 1=balanced, 2=ultra).
uniform vec2 u_wind_offset = vec2(0.0);
uniform float u_ink_opacity : hint_range(0.0, 1.5) = 1.0;
uniform float u_reduce_motion : hint_range(0.0, 1.0) = 0.0;
uniform int u_quality = 1;

// Theme palette (sRGB authored, auto-linearized by Godot HDR 2D via source_color).
uniform vec4 u_core_color : source_color = vec4(0.030, 0.068, 0.096, 1.0);
uniform vec4 u_edge_color : source_color = vec4(0.135, 0.295, 0.395, 1.0);
uniform vec4 u_burst_color : source_color = vec4(0.280, 0.660, 0.820, 1.0);

const mat2 OCTAVE_ROT = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));

float dither_hash(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

// Isotropic 2D Simplex gradient noise in [0, 1]: eliminates axis-aligned square grid tangents completely.
vec3 permute(vec3 x) {
	return mod(((x * 34.0) + 1.0) * x, 289.0);
}

float snoise01(vec2 v) {
	const vec4 C = vec4(0.211324865405187, 0.366025403784439, -0.577350269189626, 0.024390243902439);
	vec2 i = floor(v + dot(v, C.yy));
	vec2 x0 = v - i + dot(i, C.xx);
	vec2 i1 = (x0.x > x0.y) ? vec2(1.0, 0.0) : vec2(0.0, 1.0);
	vec4 x12 = x0.xyxy + C.xxzz;
	x12.xy -= i1;
	i = mod(i, 289.0);
	vec3 p = permute(permute(i.y + vec3(0.0, i1.y, 1.0)) + i.x + vec3(0.0, i1.x, 1.0));
	vec3 m = max(0.5 - vec3(dot(x0, x0), dot(x12.xy, x12.xy), dot(x12.zw, x12.zw)), 0.0);
	m = m * m;
	m = m * m;
	vec3 x = 2.0 * fract(p * C.www) - 1.0;
	vec3 h = abs(x) - 0.5;
	vec3 ox = floor(x + 0.5);
	vec3 a0 = x - ox;
	m *= 1.79284291400159 - 0.85373472095314 * (a0 * a0 + h * h);
	vec3 g;
	g.x = a0.x * x0.x + h.x * x0.y;
	g.yz = a0.yz * x12.xz + h.yz * x12.yw;
	float n = 130.0 * dot(m, g);
	return clamp(n * 0.5 + 0.5, 0.0, 1.0);
}

// 3-octave isotropic fBm for domain warp vector q and edge high-frequency burr.
float fbm3(vec2 p) {
	float v = 0.0;
	float amp = 0.5;
	float norm = 0.0;
	for (int i = 0; i < 3; i++) {
		v += amp * snoise01(p);
		norm += amp;
		p = OCTAVE_ROT * p * 2.03 + vec2(13.1, 7.7);
		amp *= 0.5;
	}
	return v / norm;
}

// 5-octave isotropic fBm for organic primary ink silhouette.
float fbm5(vec2 p) {
	float v = 0.0;
	float amp = 0.5;
	float norm = 0.0;
	for (int i = 0; i < 5; i++) {
		v += amp * snoise01(p);
		norm += amp;
		p = OCTAVE_ROT * p * 2.03 + vec2(13.1, 7.7);
		amp *= 0.5;
	}
	return v / norm;
}

float sd_box(vec2 p, vec2 b) {
	vec2 q = abs(p) - b;
	return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);
}

vec3 paper_light(vec3 color) {
	vec3 exposed = color * max(0.0, u_ui_paper_white);
	float peak = max(exposed.r, max(exposed.g, exposed.b));
	float excess = max(0.0, peak - 0.72);
	float soft_peak = min(peak, 0.72) + excess / (1.0 + 2.4 * excess);
	return exposed * (soft_peak / max(peak, 0.0001));
}

void fragment() {
	float p_size = max(0.0, u_progress);
	float burst = u_burst;
	if (p_size <= 0.001 && burst <= 0.001) {
		discard;
	}

	float safe_scale = max(u_scale, 0.25);
	vec2 pos = u_quad_origin + UV * u_quad_size;
	vec2 p = pos - u_rect_center;
	vec2 p_ref = p / safe_scale;
	float p_clamped = clamp(p_size, 0.0, 1.0);

	// Expand base rect by +14 logical px (matching reference demo) so text corners sit well inside dense ink.
	vec2 padded_half = u_rect_half_size + vec2(14.0 * safe_scale);
	vec2 current_half = max(vec2(1.0), padded_half * mix(0.06, 1.0, p_size));
	float dist = sd_box(p, current_half);
	float dist_ref = dist / safe_scale;

	float bleed_ref = (u_bleed_px / safe_scale) * mix(0.28, 1.0, p_clamped);
	float reach_ref = u_max_reach / safe_scale;
	float splat_band = (u_splatter > 0.05) ? min(bleed_ref * 0.64 + 10.0, max(20.0, reach_ref - 16.0)) : 0.0;
	float tendril_outer_ref = 0.72 * bleed_ref * u_turbulence + 14.0 * u_turbulence + 26.0;
	float effective_outer_ref = min(reach_ref, tendril_outer_ref + splat_band);

	// Early-Out #1: cheap Box SDF discard outside tight effective reach when not bursting.
	if (burst <= 0.001 && (dist > u_max_reach || dist_ref > effective_outer_ref)) {
		discard;
	}

	float max_half_ref = max(padded_half.x, padded_half.y) / safe_scale;
	float target_burst_r = burst * (max_half_ref * 1.9);
	if (burst > 0.001 && dist > u_max_reach && length(p_ref) > target_burst_r + 52.0) {
		discard;
	}

	float t = mix(u_time * u_flow_speed, 2.75, u_reduce_motion);
	float dither = (dither_hash(FRAGCOORD.xy) - 0.5) / 255.0;

	// Early-Out #2: deep interior solid core skips full domain-warped edge & splatter evaluation.
	// Guaranteed C1-continuous across dist_ref == -48.0 because organic_offset_ref >= -12.0
	// ensures warped_dist_ref < -36.0 (ink_alpha == 1, edge_pool == 0, droplets == 0) and
	// outer smoke blends smoothly into core_col over [-48.0, -14.0].
	if (p_clamped >= 0.05 && burst <= 0.001 && dist_ref < -48.0) {
		float core_n = snoise01(p_ref * 0.0085 + vec2(t * 0.08, -t * 0.06) + u_wind_offset * 0.35);
		vec3 core_col = mix(u_core_color.rgb, u_core_color.rgb * 1.38, core_n * 0.36);
		core_col = max(vec3(0.0), core_col + vec3(dither));
		COLOR = vec4(paper_light(core_col), clamp(0.97 * u_ink_opacity, 0.0, 1.0));
	} else {
		// Double-layer domain warping with calm sculptural lobe frequency (isotropic simplex fBm).
		vec2 uv = p_ref * 0.0054;
		vec2 q = vec2(
			fbm3(uv + vec2(t * 0.22, -t * 0.16) + u_wind_offset),
			fbm3(uv + vec2(5.2 - t * 0.18, 1.3 + t * 0.20) + u_wind_offset)
		);
		float warp_strength = u_quality == 0 ? 1.55 : 1.85;
		float f = fbm5(uv * 1.32 + warp_strength * q + vec2(t * 0.11));

		float fine = 0.45;
		if ((dist_ref > -48.0 && dist_ref < tendril_outer_ref) || burst > 0.001) {
			fine = fbm3(p_ref * 0.020 - vec2(t * 0.32, t * 0.14) + u_wind_offset * 1.2);
		}

		// Low-frequency macro wave breaks any rectangular silhouette envelope along long panel sides.
		float macro = snoise01(p_ref * 0.0024 + vec2(t * 0.045, -t * 0.032) + u_wind_offset * 0.25);
		float macro_reach = 0.64 + 0.62 * macro;

		// Peak tearing during mid-expansion, smooth organic settling at rest.
		float mid_surge = sin(p_clamped * PI);
		float spread_tear = mid_surge * 24.0;
		float raw_offset_ref = ((f - 0.43) * bleed_ref * u_turbulence * macro_reach)
			+ ((fine - 0.48) * 16.0 * u_turbulence)
			- spread_tear * (0.55 - f);

		// CRITICAL safe-zone anti-erosion clamp: inner content area never gets carved by high turbulence.
		float organic_offset_ref = max(raw_offset_ref, -12.0);
		float warped_dist_ref = dist_ref - organic_offset_ref;

		// Soft guard near u_max_reach (strictly edge0 < edge1 for D3D12/SPIR-V correctness!).
		float reach_guard = 1.0 - smoothstep(max(0.0, reach_ref - 32.0), max(1.0, reach_ref - 2.0), dist_ref);
		float ink_alpha = (1.0 - smoothstep(-10.0, 14.0, warped_dist_ref))
			* mix(1.0, reach_guard, smoothstep(0.0, 24.0, dist_ref));

		// Domain-warped organic ink splatter droplets erupting outward from the warped ink silhouette
		// (using warped_dist_ref instead of raw box dist_ref eliminates any rectangular spray envelope).
		float droplets = 0.0;
		if (u_splatter > 0.05 && warped_dist_ref > -8.0 && warped_dist_ref < splat_band && dist_ref < reach_ref - 2.0) {
			float splat_noise = snoise01(p_ref * 0.048 + q * 3.2);
			float fade_lin = 1.0 - smoothstep(4.0, max(12.0, splat_band), warped_dist_ref);
			float splat_fade_out = fade_lin * fade_lin;
			float splat_fade_in = smoothstep(-8.0, 10.0, warped_dist_ref);
			float splat_mask = splat_fade_out * splat_fade_in;
			float lo_thresh = clamp(0.84 - u_splatter * 0.09, 0.55, 0.87);
			droplets = smoothstep(lo_thresh, 0.91, splat_noise)
				* splat_mask * smoothstep(0.15, 0.85, p_clamped) * reach_guard;
			if (u_quality >= 1) {
				// Secondary delicate fine ink specks for crisp organic spray mist.
				float micro_noise = snoise01(p_ref * 0.092 - q * 2.3 + vec2(t * 0.14, -t * 0.10));
				float micro_lo = clamp(0.87 - u_splatter * 0.07, 0.62, 0.90);
				float micro = smoothstep(micro_lo, 0.94, micro_noise) * splat_mask * 0.72 * reach_guard;
				droplets = max(droplets, micro * smoothstep(0.18, 0.85, p_clamped));
			}
		}

		// Outward tearing ink shockwave on decision confirmation (triggerBurst, ~0.55s).
		float burst_ring = 0.0;
		if (burst > 0.001) {
			float r_ref = length(p_ref);
			float ring = 1.0 - smoothstep(0.0, 38.0, abs(r_ref - target_burst_r));
			burst_ring = ring * (1.0 - burst) * (0.55 + 0.45 * fine) * u_burst_intensity;
		}

		float alpha_fade = smoothstep(0.0, 0.04, p_clamped);
		float body_alpha = clamp(ink_alpha + droplets * 0.85, 0.0, 0.97) * alpha_fade * u_ink_opacity;
		float total_alpha = clamp(body_alpha + burst_ring * 0.78, 0.0, 0.98);
		if (total_alpha <= 0.002) {
			discard;
		}

		// Ink Edge Pooling + living deep-sea smoke interior (all smoothstep strictly edge0 < edge1!).
		float edge_pool = smoothstep(-28.0, 4.0, warped_dist_ref) * (1.0 - smoothstep(-4.0, 16.0, warped_dist_ref));
		vec3 outer_col = mix(u_core_color.rgb, u_core_color.rgb * 1.48, f * 0.42);
		vec3 final_col = outer_col;
		if (dist_ref < -14.0) {
			float core_n = snoise01(p_ref * 0.0085 + vec2(t * 0.08, -t * 0.06) + u_wind_offset * 0.35);
			vec3 core_col = mix(u_core_color.rgb, u_core_color.rgb * 1.38, core_n * 0.36);
			final_col = mix(core_col, outer_col, smoothstep(-48.0, -14.0, dist_ref));
		}
		final_col = mix(final_col, u_edge_color.rgb, edge_pool * 0.86);
		final_col += u_burst_color.rgb * (burst_ring * 0.82);
		final_col = max(vec3(0.0), final_col + vec3(dither));

		COLOR = vec4(paper_light(final_col), total_alpha);
	}
}
