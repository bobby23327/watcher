struct RockWash {
	float foam;
	float bubbles;
	vec2 slope;
	float feather;
};

const vec2 ROCK_LAP_SURFACE_UP_RANGE = vec2(0.50, 0.87);

vec3 lapping_grains(vec2 p, vec2 tangent, vec2 parallax, float breath, float pixel_m) {
	vec2 slip = tangent * dot(foam_drift_heading, tangent) * (0.45 * breath);
	vec2 uv = (p - slip - foam_drift_heading * (0.11 * wave_clock)) * 0.37;
	float lod = log2(max(1.0, pixel_m * 0.37 * float(textureSize(wind_sea_detail, 0).x)));
	vec4 grain = textureLod(wind_sea_detail, uv, lod);
	float submerged = textureLod(wind_sea_detail, uv * 1.61 + 0.60 * parallax, lod + 0.68).b;
	return vec3(grain.r, grain.b, submerged);
}

RockWash rock_lapping(vec3 section, vec2 p, vec2 parallax, float wave_y, float pixel_m, float surface_up) {
	RockWash wash = RockWash(0.0, 0.0, vec2(0.0), 1.0);
	float distance_m = max(0.0, section.x);
	float activity = rock_lap_activity * smoothstep(-0.29, -0.07, section.x);
	// The horizontal waterline chart would stretch lapping foam up a steep wave face.
	activity *= smoothstep(ROCK_LAP_SURFACE_UP_RANGE.x, ROCK_LAP_SURFACE_UP_RANGE.y, surface_up);
	if (distance_m >= ROCK_RIPPLE_REACH_M || activity <= 0.0) return wash;
	vec2 outward = section.yz / max(length(section.yz), 0.08);
	vec2 tangent = vec2(-outward.y, outward.x);
	float phase = rock_phase(p);
	float breath = rock_breath(phase + 0.32 * clamp(wave_y, -1.0, 1.0), wave_clock);
	float short_sea = min(1.0, fft_sea_gains.y * ripple_gain);
	float strength = mix(0.70, 1.0, clamp(0.65 * squall + 0.35 * short_sea, 0.0, 1.0));
	float width_m = strength * mix(0.58, 1.48, breath);
	float ringing = distance_m * 9.4 - wave_clock * 3.5 + phase;
	float travel = (1.0 - smoothstep(0.10, ROCK_RIPPLE_REACH_M, distance_m)) * activity;
	wash.slope = outward * (0.085 * sin(ringing) + 0.033 * sin(1.78 * ringing + breath)) * travel;
	if (distance_m > width_m + 0.15) return wash;
	vec3 grain = lapping_grains(p, tangent, parallax, breath, pixel_m);
	float rim = 1.0 - smoothstep(0.035, 0.25 + 0.09 * breath, distance_m);
	float trail = (1.0 - smoothstep(0.12, width_m, distance_m)) * (0.46 + 0.34 * cos(ringing + 2.4 * grain.r));
	// Draining water opens gaps between bubble clusters even at the foot of the rock.
	float clusters = 0.5 + 0.5 * sin(phase * 1.7 + 3.0 * grain.r - 1.8 * breath);
	float packing = smoothstep(0.23, 0.78, 0.48 * grain.g + 0.28 * grain.r + 0.24 * clusters);
	float contact_foam = rim * mix(0.10 + 0.16 * breath, 1.0, packing);
	float density = clamp(0.84 * contact_foam + trail * mix(0.28, 1.0, packing) + 0.12 * breath, 0.0, 1.0);
	float aa = clamp(max(fwidth(grain.g), 0.065 + pixel_m), 0.065, 0.30);
	float lace = smoothstep(1.0 - density - aa, 1.0 - density + aa, grain.g);
	float cover = max(contact_foam * (0.48 + 0.32 * breath), lace * travel * (0.70 + 0.25 * breath));
	wash.foam = activity * cover * (1.0 - smoothstep(width_m, width_m + 0.15, distance_m));
	wash.bubbles = travel * (1.0 - smoothstep(0.20, width_m + 0.15, distance_m)) * (0.15 + 0.46 * grain.b);
	wash.feather = mix(1.0, 0.72 + 0.28 * smoothstep(0.0, 0.055, distance_m + 0.027 * (grain.r - 0.5)), activity);
	return wash;
}
