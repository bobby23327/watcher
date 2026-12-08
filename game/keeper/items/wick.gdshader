shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled;

// Shared instance parameters driven by HurricaneLanternItem on Model/Housing.
instance uniform bool wick_lit = true;
// 0..1.25: ignition flare, organic breathing, and lift boost combined.
instance uniform float flame_intensity = 1.0;
// xy: local wind/inertia lean (-1..1), z: turbulence agitation (0..1), w: moisture/rain (0..1).
instance uniform vec4 flame_motion = vec4(0.0);

varying float flame_height;
varying float across_wick;

void vertex() {
	flame_height = clamp((VERTEX.y - 0.070) / 0.050, 0.0, 1.0);
	across_wick = VERTEX.x / 0.011;

	float agitation = clamp(flame_motion.z, 0.0, 1.0);
	float t = TIME;
	// Multi-harmonic non-repeating convection flicker (stronger near the flame tip).
	float flutter_x = sin(t * 7.3) * 0.55 + sin(t * 15.7 + 1.4) * 0.30 + sin(t * 27.1 + 0.5) * 0.15;
	float flutter_z = cos(t * 6.1 + 0.9) * 0.55 + cos(t * 14.3 + 2.1) * 0.30 + sin(t * 23.9) * 0.15;
	float stretch = sin(t * 9.7 + flutter_x * 1.6) * 0.65 + sin(t * 21.4) * 0.35;

	float tip = flame_height * flame_height;
	float sway_amp = mix(0.0018, 0.0046, agitation);
	float stretch_amp = mix(0.0018, 0.0042, agitation);

	// Lean gently with wind/pendulum inertia while keeping the wick base anchored.
	vec2 lean = flame_motion.xy * 0.0085 * pow(flame_height, 1.45);
	float scale_y = mix(0.55, 1.08, clamp(flame_intensity, 0.0, 1.25));
	VERTEX.y = 0.070 + (VERTEX.y - 0.070) * scale_y;
	VERTEX.x += lean.x + sway_amp * tip * flutter_x;
	VERTEX.z += lean.y + sway_amp * 0.72 * tip * flutter_z;
	VERTEX.y += stretch_amp * tip * stretch;
}

void fragment() {
	if (!wick_lit || flame_intensity <= 0.005) discard;

	float ndotv = abs(dot(normalize(NORMAL), normalize(VIEW)));
	// Optical chord depth feathers the silhouette softly instead of reading like a solid cone.
	float chord = pow(clamp(ndotv, 0.0, 1.0), 0.78);

	// Kerosene flame spectral zones: subtle blue vaporization cradle -> incandescent cream core -> rich amber -> crimson tip.
	float blue_cradle = (1.0 - smoothstep(0.02, 0.25, flame_height)) * smoothstep(0.0, 0.09, flame_height);
	float core_height = smoothstep(0.08, 0.28, flame_height) * (1.0 - smoothstep(0.45, 0.78, flame_height));
	float core = core_height * (1.0 - smoothstep(0.14, 0.82, abs(across_wick))) * pow(clamp(ndotv, 0.0, 1.0), 1.45);
	float mid_body = smoothstep(0.14, 0.35, flame_height) * (1.0 - smoothstep(0.68, 1.0, flame_height));

	vec3 blue_zone = vec3(0.16, 0.38, 1.0);
	vec3 outer_fire = vec3(1.0, 0.20, 0.018);
	vec3 mid_fire = vec3(1.0, 0.52, 0.085);
	vec3 hot_core = vec3(1.0, 0.92, 0.68);

	vec3 spectrum = mix(outer_fire, mid_fire, mid_body);
	spectrum = mix(spectrum, hot_core, core);
	spectrum = mix(spectrum, blue_zone, blue_cradle * 0.68 * (1.0 - core * 0.80));

	// Keep radiance luminous enough for subtle glow while preserving flame color stratification.
	float radiance = mix(1.10, 2.55, core) * flame_intensity;
	float tip_fade = 1.0 - smoothstep(0.75, 1.0, flame_height);
	float base_fade = smoothstep(0.0, 0.06, flame_height);
	float alpha = clamp(chord * tip_fade * mix(0.65, 1.0, base_fade) * mix(0.72, 1.0, core), 0.0, 1.0);

	ALBEDO = spectrum * radiance;
	ALPHA = alpha * clamp(flame_intensity * 1.35, 0.0, 1.0);
}
