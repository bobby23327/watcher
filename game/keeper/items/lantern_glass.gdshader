shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, shadows_disabled, diffuse_burley, specular_schlick_ggx;
#define MODEL_PAINT_OPTICAL

// Shared instance parameters driven by HurricaneLanternItem on Model/Housing.
instance uniform bool wick_lit = true;
instance uniform float flame_intensity = 1.0;
// xy: local flame lean, z: turbulence agitation, w: outdoor rain/moisture (0..1).
instance uniform vec4 flame_motion = vec4(0.0);

const float GLOBE_BASE_Y = 0.054;
const float GLOBE_TOP_Y = 0.157;
const float WICK_CENTER_Y = 0.094;
const vec3 CLEAR_GLASS_ABSORPTION = vec3(0.08, 0.12, 0.12);
const vec3 SOOT_TINT = vec3(0.06, 0.042, 0.028);
const vec3 WARM_RIM_SCATTER = vec3(1.0, 0.46, 0.10);
const vec3 CAUSTIC_GOLD = vec3(1.0, 0.72, 0.28);

varying vec3 local_pos;

float hash21(vec2 p) {
	p = fract(p * vec2(127.1, 311.7));
	p += dot(p, p + 34.23);
	return fract(p.x * p.y);
}

void vertex() {
	local_pos = VERTEX;
}

void fragment() {
	float h = clamp((local_pos.y - GLOBE_BASE_Y) / (GLOBE_TOP_Y - GLOBE_BASE_Y), 0.0, 1.0);
	float lit_amount = wick_lit ? clamp(flame_intensity, 0.0, 1.25) : 0.0;
	float wetness = clamp(flame_motion.w, 0.0, 1.0);

	vec3 n = normalize(NORMAL);
	vec3 v = normalize(VIEW);
	float ndotv = abs(dot(n, v));
	float fresnel = pow(1.0 - ndotv, 3.2);
	float sharp_rim = pow(1.0 - ndotv, 5.5);

	// Vintage chimney soot patina near the upper neck.
	float soot = smoothstep(0.68, 0.99, h) * 0.62;
	// Subtle procedural moisture beading on the outside of the globe during rain.
	float angle = atan(local_pos.x, local_pos.z);
	vec2 drop_cell = vec2(angle * 7.5, local_pos.y * 135.0);
	vec2 cell_id = floor(drop_cell);
	vec2 cell_uv = fract(drop_cell) - 0.5;
	float rnd = hash21(cell_id);
	float drop_dist = length(cell_uv - vec2(rnd - 0.5, fract(rnd * 17.3) - 0.5) * 0.42);
	float droplet = (1.0 - smoothstep(0.11, 0.26, drop_dist)) * step(0.46, rnd) * wetness;

	float dy = (local_pos.y - WICK_CENTER_Y) / 0.044;
	float radial_band = exp(-dy * dy * 1.10);

	// Thickened blown-glass rims at lower seat and upper neck catch warm internal caustics.
	float lower_ring = exp(-pow((h - 0.075) / 0.048, 2.0));
	float upper_ring = exp(-pow((h - 0.915) / 0.045, 2.0));
	float caustic_rings = (lower_ring * 0.90 + upper_ring * 0.62) * (0.35 + 0.65 * fresnel);

	// Keep the center crystal-clear so the sculpted flame reads sharply; concentrate warm refraction at the curved walls.
	float wall_scatter = radial_band * mix(0.035, 1.0, fresnel) * (1.0 - 0.45 * soot);
	float wet_glint = droplet * (0.30 + 0.70 * radial_band);

	// Clear blown glass has minimal diffuse scattering, preventing close point lights from blowing it out into opaque white.
	ALBEDO = mix(CLEAR_GLASS_ABSORPTION, SOOT_TINT, soot);
	METALLIC = 0.04;
	ROUGHNESS = clamp(0.09 + soot * 0.36 - wetness * 0.04 + droplet * 0.04, 0.04, 0.62);
	SPECULAR = 0.55 + 0.25 * wetness;

	vec3 glow = WARM_RIM_SCATTER * wall_scatter * 0.56
		+ CAUSTIC_GOLD * (caustic_rings * 0.46 + sharp_rim * radial_band * 0.54 + wet_glint * 0.44);
	EMISSION = glow * lit_amount;

	float base_alpha = 0.042 + 0.25 * fresnel + 0.17 * soot + 0.07 * droplet;
	float lit_alpha = (wall_scatter * 0.11 + caustic_rings * 0.08) * min(lit_amount, 1.0);
	ALPHA = clamp(base_alpha + lit_alpha, 0.04, 0.52);
}

void light() {
	// Only accept crisp grazing specular reflection on the clear glass; diffuse stays dark so internal point lights never frost it white.
	vec3 h_vec = normalize(LIGHT + VIEW);
	float nh = max(dot(NORMAL, h_vec), 0.0);
	float nl = max(dot(NORMAL, LIGHT), 0.0);
	float nv = max(dot(NORMAL, VIEW), 0.001);
	float fres = pow(1.0 - nv, 3.0);
	float spec_pow = mix(96.0, 14.0, ROUGHNESS);
	float spec = pow(nh, spec_pow) * (0.18 + 0.65 * fres) * nl;
	SPECULAR_LIGHT += LIGHT_COLOR * ATTENUATION * SPECULAR_AMOUNT * spec * 0.12;
}
