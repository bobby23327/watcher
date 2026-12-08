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

float sd_rounded_box(vec2 p, vec2 b, float r) {
	vec2 q = abs(p) - b + vec2(r);
	return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
}

// Smooth C-infinity soft floor: prevents flat ruler-straight clamp lines while protecting the text safe zone.
float soft_floor(float x, float floor_val, float knee) {
	float d = x - floor_val;
	return floor_val + 0.5 * (d + sqrt(d * d + knee * knee));
}

vec3 paper_light(vec3 color) {
	vec3 exposed = color * max(0.0, u_ui_paper_white);
	float peak = max(exposed.r, max(exposed.g, exposed.b));
	float excess = max(0.0, peak - 0.72);
	float soft_peak = min(peak, 0.72) + excess / (1.0 + 2.4 * excess);
	return exposed * (soft_peak / max(peak, 0.0001));
}

// Shared deep-sea rag-paper + mineral ink watercolor interior so Early-Out #2 and the blend zone stay C1-continuous.
vec3 core_surface(vec2 p_ref, float t, float light_grad, float grain, float laid) {
	float wash_a = snoise01(p_ref * 0.0072 + vec2(t * 0.06, -t * 0.04) + u_wind_offset * 0.35);
	float wash_b = (u_quality >= 1)
		? snoise01(p_ref * 0.0185 - vec2(t * 0.05, t * 0.07) + vec2(4.3, 1.9))
		: 0.5;
	float cloud = wash_a * 0.62 + wash_b * 0.38;
	vec3 shadow_ink = u_core_color.rgb * 1.25;
	vec3 mid_wash = mix(u_core_color.rgb * 2.40, u_edge_color.rgb * 0.62, 0.68);
	vec3 base = mix(shadow_ink, mid_wash, clamp(light_grad * 0.48 + cloud * 0.58, 0.0, 1.0));
	float texture_mod = mix(0.76, 1.28, grain * 0.64 + laid * 0.36);
	return base * texture_mod;
}

void fragment() {
	float p_size = max(0.0, u_progress);
	if (p_size <= 0.001) {
		discard;
	}

	float safe_scale = max(u_scale, 0.25);
	vec2 pos = u_quad_origin + UV * u_quad_size;
	vec2 p = pos - u_rect_center;
	vec2 p_ref = p / safe_scale;
	float p_clamped = clamp(p_size, 0.0, 1.0);

	// Adaptive sculptural cushion: compact on tiny F-prompts (~13px), generously rounded on modals/panels (~26px).
	float min_half_raw = min(u_rect_half_size.x, u_rect_half_size.y);
	float pad_px = clamp(min_half_raw * 0.25, 13.0 * safe_scale, 26.0 * safe_scale);
	vec2 padded_half = u_rect_half_size + vec2(pad_px);
	vec2 current_half = max(vec2(1.0), padded_half * mix(0.06, 1.0, p_size));
	float base_radius = min(min(current_half.x, current_half.y) * 0.52, max(u_corner_radius, 56.0 * safe_scale));
	float box_dist = sd_rounded_box(p, current_half, base_radius);

	// Sculptural calligraphic arch + subtle corner tuck & diagonal asymmetry removes boxy rectangle silhouette.
	vec2 bn = clamp(p / max(current_half, vec2(1.0)), vec2(-1.0), vec2(1.0));
	float arch_x = (1.0 - bn.x * bn.x) * min(current_half.y * 0.17, 28.0 * safe_scale);
	float arch_y = (1.0 - bn.y * bn.y) * min(current_half.x * 0.10, 20.0 * safe_scale);
	float corner_tuck = smoothstep(0.45, 1.0, abs(bn.x)) * smoothstep(0.45, 1.0, abs(bn.y))
		* min(min_half_raw * 0.12, 10.0 * safe_scale);
	float diag_asym = (bn.x * bn.y) * min(min(current_half.x, current_half.y) * 0.065, 11.0 * safe_scale);
	float organic_dist = box_dist - (arch_x + arch_y + diag_asym - corner_tuck) * mix(0.25, 1.0, p_clamped);
	float dist_ref = organic_dist / safe_scale;

	float bleed_ref = (u_bleed_px / safe_scale) * mix(0.28, 1.0, p_clamped);
	float reach_ref = u_max_reach / safe_scale;
	float splat_band = (u_splatter > 0.05) ? min(bleed_ref * 0.62 + 10.0, max(20.0, reach_ref - 16.0)) : 0.0;
	float tendril_outer_ref = 0.72 * bleed_ref * u_turbulence + 0.36 * bleed_ref + 12.0 * u_turbulence + 36.0;
	float effective_outer_ref = min(reach_ref, tendril_outer_ref + splat_band);

	// Early-Out #1: cheap rounded-arch SDF discard outside tight effective reach.
	if (box_dist > u_max_reach || dist_ref > effective_outer_ref) {
		discard;
	}

	float t = mix(u_time * u_flow_speed, 2.75, u_reduce_motion);
	float dither = (dither_hash(FRAGCOORD.xy) - 0.5) / 255.0;
	float light_grad = clamp(0.56 - 0.36 * bn.y - 0.18 * bn.x, 0.0, 1.0);
	float grain = (u_quality >= 1) ? snoise01(p_ref * 0.16) : 0.5;
	float laid = (u_quality >= 1) ? snoise01(vec2(p_ref.x * 0.032, p_ref.y * 0.24)) : 0.5;

	// Early-Out #2: deep interior solid core skips full domain-warped edge & splatter evaluation.
	// Guaranteed C1-continuous across dist_ref == -48.0 because soft_floor(..., -10.5, 11.0) > -10.5
	// ensures warped_dist_ref < -37.5 (ink_alpha == 1, backrun == 0, edge_pool == 0, droplets == 0).
	if (p_clamped >= 0.05 && dist_ref < -48.0) {
		vec3 core_col = core_surface(p_ref, t, light_grad, grain, laid);
		core_col = max(vec3(0.0), core_col + vec3(dither));
		COLOR = vec4(paper_light(core_col), clamp(0.97 * u_ink_opacity, 0.0, 1.0));
	} else {
		// Double-layer domain warping with calm sculptural lobe frequency (isotropic simplex fBm).
		vec2 uv = p_ref * 0.0052;
		vec2 q = vec2(
			fbm3(uv + vec2(t * 0.22, -t * 0.16) + u_wind_offset),
			fbm3(uv + vec2(5.2 - t * 0.18, 1.3 + t * 0.20) + u_wind_offset)
		);
		float warp_strength = u_quality == 0 ? 1.55 : 1.85;
		float f = fbm5(uv * 1.30 + warp_strength * q + vec2(t * 0.11));

		float fine = 0.45;
		if (dist_ref > -48.0 && dist_ref < tendril_outer_ref) {
			fine = fbm3(p_ref * 0.020 - vec2(t * 0.32, t * 0.14) + u_wind_offset * 1.2);
		}

		// Long-wavelength calligraphic contour wave sculpts sweeping organic curves along every side.
		float macro = snoise01(p_ref * 0.0019 + q * 0.45 + vec2(t * 0.045, -t * 0.032) + u_wind_offset * 0.25);
		float macro_reach = 0.64 + 0.58 * macro;
		float sculpt_wave = (macro - 0.47) * (bleed_ref * 0.58 + 14.0);

		// Peak tearing during mid-expansion, smooth organic settling at rest.
		float mid_surge = sin(p_clamped * PI);
		float spread_tear = mid_surge * 22.0;
		float raw_offset_ref = sculpt_wave
			+ ((f - 0.44) * bleed_ref * u_turbulence * macro_reach)
			+ ((fine - 0.48) * 14.0 * u_turbulence)
			- spread_tear * (0.55 - f);

		// Smooth soft floor protects the inner text area without ever creating flat straight-line clamp artifacts.
		float organic_offset_ref = soft_floor(raw_offset_ref, -10.5, 11.0);
		float warped_dist_ref = dist_ref - organic_offset_ref;

		// Soft guard near u_max_reach (strictly edge0 < edge1 for D3D12/SPIR-V correctness!).
		float box_dist_ref = box_dist / safe_scale;
		float reach_guard = 1.0 - smoothstep(max(0.0, reach_ref - 32.0), max(1.0, reach_ref - 2.0), box_dist_ref);
		float ink_alpha = (1.0 - smoothstep(-10.0, 12.0, warped_dist_ref))
			* mix(1.0, reach_guard, smoothstep(0.0, 24.0, box_dist_ref));

		// Domain-warped organic ink splatter droplets erupting outward from the warped ink silhouette.
		float droplets = 0.0;
		if (u_splatter > 0.05 && warped_dist_ref > -8.0 && warped_dist_ref < splat_band && box_dist_ref < reach_ref - 2.0) {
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

		float alpha_fade = smoothstep(0.0, 0.04, p_clamped);
		float total_alpha = clamp(ink_alpha + droplets * 0.85, 0.0, 0.97) * alpha_fade * u_ink_opacity;
		if (total_alpha <= 0.002) {
			discard;
		}

		// Tactile sea-ink watercolor wash: cotton paper tooth, pigment granulation, capillary backrun & cold sheen.
		vec3 shadow_ink = u_core_color.rgb * 1.25;
		vec3 mid_wash = mix(u_core_color.rgb * 2.40, u_edge_color.rgb * 0.65, 0.68);
		float wash_blend = clamp(light_grad * 0.44 + (f * 0.70 + fine * 0.30) * 0.62, 0.0, 1.0);
		float texture_mod = mix(0.74, 1.30, grain * 0.64 + laid * 0.36);
		vec3 outer_col = mix(shadow_ink, mid_wash, wash_blend) * texture_mod;

		vec3 final_col = outer_col;
		if (dist_ref < -14.0) {
			vec3 core_col = core_surface(p_ref, t, light_grad, grain, laid);
			final_col = mix(core_col, outer_col, smoothstep(-48.0, -14.0, dist_ref));
		}

		// Capillary backrun tide-line: dark concentrated ink ridge just inside the feathered boundary.
		float backrun = smoothstep(-22.0, -7.0, warped_dist_ref) * (1.0 - smoothstep(-7.0, 4.0, warped_dist_ref));
		final_col *= mix(1.0, 0.48, backrun * (0.48 + 0.52 * fine));

		// Feathered wet-ink edge pooling with mineral granulation.
		float edge_pool = smoothstep(-14.0, 2.0, warped_dist_ref) * (1.0 - smoothstep(0.0, 14.0, warped_dist_ref));
		final_col = mix(final_col, u_edge_color.rgb * mix(0.76, 1.24, grain), edge_pool * 0.80);

		// Subtle broken cold lantern-mist rim highlight along upper-left organic ridges.
		float rim_sheen = smoothstep(-5.0, 1.5, warped_dist_ref) * (1.0 - smoothstep(1.5, 8.5, warped_dist_ref))
			* (0.40 + 0.60 * fine) * (0.35 + 0.65 * light_grad);
		final_col += mix(u_edge_color.rgb, vec3(0.74, 0.90, 0.96), 0.38) * (rim_sheen * 0.32);
		final_col = max(vec3(0.0), final_col + vec3(dither));

		COLOR = vec4(paper_light(final_col), total_alpha);
	}
}
