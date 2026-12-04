#ifndef NORTH_SEA_SAND_INC
#define NORTH_SEA_SAND_INC

const vec3 NORTH_SEA_LUMA = vec3(0.2126, 0.7152, 0.0722);
const float NORTH_SEA_RIPPLE_TILE_M = 3.50;
const float NORTH_SEA_RIPPLE_NORMAL_GAIN = 0.80;
// Subtle 18 deg wind-shear offset breaks up long-range tiling while preserving coherent directional wind flow.
const mat2 NORTH_SEA_RIPPLE_ROT_A = mat2(vec2(0.956, 0.292), vec2(-0.292, 0.956));
const mat2 NORTH_SEA_RIPPLE_ROT_B = mat2(vec2(0.819, 0.574), vec2(-0.574, 0.819));
const mat2 NORTH_SEA_SPARKLE_ROT_A = mat2(vec2(0.875, 0.485), vec2(-0.485, 0.875));
const mat2 NORTH_SEA_SPARKLE_ROT_B = mat2(vec2(0.391, -0.920), vec2(0.920, 0.391));
const vec3 NORTH_SEA_SHELL_HASH_TINT = vec3(0.95, 0.96, 0.99);
const vec3 NORTH_SEA_CAPILLARY_TINT = vec3(0.83, 0.86, 0.89);
const vec3 NORTH_SEA_RECEDE_FOAM = vec3(0.76, 0.84, 0.87);

float north_sea_hash21(vec2 cell) {
	vec3 p = fract(cell.xyx * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

// Quintic C2 smooth value noise prevents blocky floor() squares and normal creases at close range.
float north_sea_smooth_noise(vec2 p) {
	vec2 cell = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
	float lo = mix(north_sea_hash21(cell), north_sea_hash21(cell + vec2(1.0, 0.0)), u.x);
	float hi = mix(north_sea_hash21(cell + vec2(0.0, 1.0)), north_sea_hash21(cell + vec2(1.0, 1.0)), u.x);
	return mix(lo, hi, u.y);
}

// Unified cold North Sea beach palette: pale silver-buff bleached shell sand -> cool slate-taupe capillary damp
// margin -> luminous cool-wet swash sand -> cool sea-silt underwater.
vec3 north_sea_sand_palette(
		vec3 dry_col,
		vec3 damp_col,
		vec3 wet_col,
		vec3 silt_col,
		float wet_film,
		float damp,
		float submerged,
		float macro_drift,
		float shell_band) {
	vec3 dry_bleached = dry_col * (0.92 + 0.14 * macro_drift);
	vec3 shell_streaks = dry_bleached * NORTH_SEA_SHELL_HASH_TINT * 1.08;
	dry_bleached = mix(dry_bleached, shell_streaks, clamp(shell_band, 0.0, 1.0) * 0.42);
	// Crisp cool mineral darkening along the capillary margin just above the mirror-wet swash sheet.
	float capillary_lip = clamp(damp * (1.0 - wet_film * 0.82), 0.0, 1.0);
	vec3 damp_margin = damp_col * mix(vec3(1.0), NORTH_SEA_CAPILLARY_TINT, capillary_lip * 0.58);
	vec3 sand = mix(dry_bleached, damp_margin, clamp(damp, 0.0, 1.0));
	sand = mix(sand, wet_col * (0.95 + 0.10 * macro_drift), clamp(wet_film, 0.0, 1.0));
	sand = mix(sand, silt_col * (0.86 + 0.26 * macro_drift), clamp(submerged, 0.0, 1.0));
	return sand;
}

// Re-grades warm raw littoral_sand_* brushstroke blends into the cold North Sea palette while preserving
// brushstroke contrast, talus variation, and dark kelp/wrack deposits.
vec3 north_sea_regrade_pigment(vec3 graded_albedo, vec3 palette_albedo, float sand_mask) {
	float graded_luma = dot(graded_albedo, NORTH_SEA_LUMA);
	float open_sand = clamp(sand_mask, 0.0, 1.0) * smoothstep(0.055, 0.135, graded_luma);
	float stroke_detail = clamp(graded_luma / 0.175, 0.66, 1.32);
	vec3 stroke_chroma = clamp(graded_albedo / max(graded_luma, 0.04), vec3(0.80), vec3(1.20));
	vec3 cooled = palette_albedo * mix(vec3(1.0), stroke_chroma, 0.28) * mix(1.0, stroke_detail, 0.78);
	return mix(graded_albedo, cooled, open_sand * 0.68);
}

// Smooth non-periodic dual-octave micro-grain in [-0.5, 0.5] with zero square grid blocks.
float north_sea_fine_grain(vec2 xz) {
	float n1 = north_sea_smooth_noise(NORTH_SEA_SPARKLE_ROT_A * xz * 18.5);
	float n2 = north_sea_smooth_noise(NORTH_SEA_SPARKLE_ROT_B * xz * 34.7 + vec2(11.3, 5.9));
	return (n1 * 0.56 + n2 * 0.44) - 0.5;
}

// Anti-aliased organic quartz/shell micro-sparkle up close with zero regular lattice dots or floor() blocks.
float north_sea_shell_sparkle(vec2 xz, vec3 normal_view, vec3 view_dir, float pixel_m) {
	float close_fade = 1.0 - smoothstep(0.004, 0.022, pixel_m);
	if (close_fade <= 0.001) {
		return 0.0;
	}
	float n1 = north_sea_smooth_noise(NORTH_SEA_SPARKLE_ROT_A * xz * 26.0);
	float n2 = north_sea_smooth_noise(NORTH_SEA_SPARKLE_ROT_B * xz * 49.3 + vec2(7.1, 13.7));
	float grain = (n1 * 0.55 + n2 * 0.45) - 0.5;
	float glint_mask = smoothstep(0.68, 0.90, n1) * smoothstep(0.62, 0.88, n2);
	float view_catch = 0.35 + 0.65 * clamp(dot(normal_view, view_dir), 0.0, 1.0);
	return (grain * 0.075 + glint_mask * view_catch * 0.22) * close_fade;
}

// Perturbs the view-space normal with seamless wind-sculpted asymmetric sand ripples (BC5 RG-safe) and outputs
// a painterly crest/trough micro-shading factor. Automatically attenuates with fwidth to avoid distance shimmer.
vec3 north_sea_wind_ripple_normal(
		sampler2D normal_tex,
		vec2 world_xz,
		vec3 base_normal_view,
		mat3 modelview_normal_mat,
		float ripple_weight,
		out float crest) {
	vec2 meander = vec2(
			sin(world_xz.y * 0.12 + world_xz.x * 0.05) * 0.15,
			sin(world_xz.x * 0.10 - world_xz.y * 0.07 + 1.4) * 0.21);
	vec2 uv_a = NORTH_SEA_RIPPLE_ROT_A * world_xz / NORTH_SEA_RIPPLE_TILE_M + meander;
	vec2 uv_b = NORTH_SEA_RIPPLE_ROT_B * world_xz / (NORTH_SEA_RIPPLE_TILE_M * 0.81) + meander * 0.72 + vec2(0.37, 0.61);
	vec2 dx_a = dFdx(uv_a);
	vec2 dy_a = dFdy(uv_a);
	vec2 dx_b = dFdx(uv_b);
	vec2 dy_b = dFdy(uv_b);
	float footprint = max(length(dx_a), length(dy_a));
	float dist_fade = 1.0 - smoothstep(0.055, 0.26, footprint);
	float strength = clamp(ripple_weight, 0.0, 1.0) * dist_fade;
	if (strength <= 0.002) {
		crest = 0.0;
		return base_normal_view;
	}
	float patch_wave = 0.5 + 0.5 * sin(world_xz.x * 0.078 - world_xz.y * 0.058 + 1.15 * sin(world_xz.y * 0.041));
	float patch_blend = smoothstep(0.28, 0.72, patch_wave);
	// Reconstruct slopes solely from RG so BC5 normal compression (where B is omitted) decodes identically.
	vec2 n_a = textureGrad(normal_tex, uv_a, dx_a, dy_a).rg * 2.0 - 1.0;
	vec2 n_b = textureGrad(normal_tex, uv_b, dx_b, dy_b).rg * 2.0 - 1.0;
	// OpenGL normal convention (+X right, +Y up) maps to XZ slope (-dh/du, -dh/dv) = (n.x, -n.y).
	vec2 slope_a = transpose(NORTH_SEA_RIPPLE_ROT_A) * vec2(n_a.x, -n_a.y);
	vec2 slope_b = transpose(NORTH_SEA_RIPPLE_ROT_B) * vec2(n_b.x, -n_b.y);
	vec2 slope_xz = mix(slope_a, slope_b, patch_blend);
	crest = clamp(mix(-n_a.y, -n_b.y, patch_blend) * strength, -1.0, 1.0);
	vec3 tilt_view = modelview_normal_mat * vec3(slope_xz.x, 0.0, slope_xz.y);
	tilt_view -= base_normal_view * dot(tilt_view, base_normal_view);
	return normalize(base_normal_view + tilt_view * (NORTH_SEA_RIPPLE_NORMAL_GAIN * strength));
}

vec3 north_sea_wind_ripple_normal(
		sampler2D normal_tex,
		vec2 world_xz,
		vec3 base_normal_view,
		mat3 modelview_normal_mat,
		float ripple_weight) {
	float unused_crest;
	return north_sea_wind_ripple_normal(
			normal_tex, world_xz, base_normal_view, modelview_normal_mat, ripple_weight, unused_crest);
}

// Delicate broken seafoam ribbon lingering along the dynamic receding water edge.
float north_sea_recede_foam(vec2 xz, float rel_h, float jitter, float flow, float gravel, float upward) {
	float edge = rel_h + jitter * 0.45;
	float ribbon = smoothstep(-0.025, 0.020, edge) * (1.0 - smoothstep(0.045, 0.16, edge));
	if (ribbon <= 0.002) {
		return 0.0;
	}
	float streak = 0.5 + 0.5 * sin(xz.x * 1.85 - xz.y * 1.45 + flow * 4.8 + 1.2 * sin(xz.y * 0.85 + xz.x * 0.62));
	float fine = north_sea_smooth_noise(xz * 1.65 + vec2(flow * 1.8, -gravel * 1.4));
	float lace = smoothstep(0.50, 0.86, streak * 0.44 + fine * 0.36 + gravel * 0.20);
	return ribbon * lace * smoothstep(0.55, 0.90, upward);
}

// Mirror-wet ebb-tide water film: low roughness (0.09-0.16), grazing Fresnel sky-mirror glaze, and broken recede foam.
void north_sea_swash_glaze(
		inout vec3 albedo,
		inout float roughness,
		vec3 normal_view,
		vec3 view_dir,
		vec4 sky_irrad,
		float water_film,
		float recede_foam) {
	float film = clamp(water_film, 0.0, 1.0);
	float foam = clamp(recede_foam, 0.0, 1.0);
	roughness = mix(roughness, clamp(min(roughness, 0.12), 0.09, 0.16), film);
	float ndv = clamp(dot(normal_view, view_dir), 0.0, 1.0);
	float fresnel = pow(1.0 - ndv, 3.1);
	vec3 sky_tint = clamp(sky_irrad.rgb * 1.25, vec3(0.12, 0.17, 0.22), vec3(0.68, 0.78, 0.86));
	vec3 sky_mirror = mix(vec3(0.24, 0.33, 0.42), sky_tint, clamp(sky_irrad.a, 0.0, 1.0));
	// Cool luminous grazing sky reflection turns ebb-tide wet flats into glossy North Sea mirrors without washing nadir out.
	float glaze = film * (0.09 + 0.68 * fresnel) * (1.0 - foam * 0.72);
	albedo = mix(albedo, max(albedo, sky_mirror * 0.82), glaze);
	if (foam > 0.005) {
		albedo = mix(albedo, NORTH_SEA_RECEDE_FOAM, foam * 0.54);
		roughness = mix(roughness, 0.66, foam * 0.54);
	}
}

#endif
