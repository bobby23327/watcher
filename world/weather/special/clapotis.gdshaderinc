// x is smoothstep and y is its derivative with respect to the sample coordinate.
vec2 clapotis_edge(float a, float b, float x) {
	float u = clamp((x - a) / (b - a), 0.0, 1.0);
	return vec2(u * u * (3.0 - 2.0 * u), 6.0 * u * (1.0 - u) / (b - a));
}

// x is the wet-face weight, yz are its normal and tangent derivatives.
vec3 clapotis_footprint(float d, float side, float half_length, vec4 band) {
	vec2 face = clapotis_edge(-min(0.8, 0.2 * half_length), 0.0, d);
	vec2 shore = clapotis_edge(band.y, band.z, d);
	vec2 end = clapotis_edge(0.52 * half_length, half_length, abs(side));
	float along = 1.0 - end.x;
	return vec3(face.x * (1.0 - shore.x) * along,
			(face.y * (1.0 - shore.x) - face.x * shore.y) * along,
			-face.x * (1.0 - shore.x) * end.y * sign(side));
}

// xy is the horizontal orbit and elevation; zw are their derivatives along the wall normal.
vec4 clapotis_mirror_pair(float d, float age, vec4 mode, vec4 wall, float inverse_decay) {
	vec2 phase = vec2(mode.x * d + mode.y * age, mode.x * d - mode.y * age);
	vec2 s = sin(phase), c = cos(phase);
	float r = wall.z * exp(-max(d, 0.0) * inverse_decay);
	float dr = d > 0.0 ? -r * inverse_decay : 0.0;
	float level = c.x + r * c.y;
	float peak = max(level, 0.0);
	float slope = -mode.x * (s.x + r * s.y) + dr * c.y;
	return mode.z * vec4(-s.x - r * s.y, level + wall.w * peak * peak,
			-mode.x * level - dr * s.y, slope * (1.0 + 2.0 * wall.w * peak));
}

void clapotis_focus(vec2 normal, vec2 tangent, float side, float half_width, float amplitude,
		vec2 focusing, vec4 pair, out vec3 orbit, out vec3 across, out vec3 along) {
	vec2 taper = clapotis_edge(0.0, half_width, abs(side));
	float focus = 1.0 - focusing.y * taper.x;
	float crest = max(pair.y, 0.0);
	float pinch = -focusing.x * (side / half_width) * (crest / amplitude);
	vec2 orbit_xz = normal * pair.x + tangent * (pinch * crest);
	orbit = vec3(orbit_xz.x, pair.y, orbit_xz.y);
	vec2 across_xz = normal * pair.z + tangent * (2.0 * pinch * pair.w);
	across = focus * vec3(across_xz.x, pair.w, across_xz.y);
	vec2 side_xz = tangent * (-focusing.x * crest * crest / (amplitude * half_width));
	along = focus * vec3(side_xz.x, 0.0, side_xz.y) - focusing.y * taper.y * sign(side) * orbit;
	orbit *= focus;
}

SeaWaveShape clapotis(sampler2D parameters, vec2 p, float clock) {
	SeaWaveShape shape = sea_wave_identity();
	vec4 frame = texelFetch(parameters, ivec2(0, 2), 0);
	vec4 mode = texelFetch(parameters, ivec2(1, 2), 0);
	vec4 wall = texelFetch(parameters, ivec2(2, 2), 0);
	vec4 band = texelFetch(parameters, ivec2(3, 2), 0);
	vec2 tangent = vec2(frame.w, -frame.z);
	vec2 local = p - frame.xy;
	float d = dot(local, frame.zw), age = clock - mode.w;
	float side = dot(local, tangent);
	vec3 mask = clapotis_footprint(d, side, wall.x, band);
	if (mask.x <= 0.0 || age <= 0.0) return shape;
	mask *= smoothstep(0.0, band.x, age);
	vec2 gradient = mask.y * frame.zw + mask.z * tangent;
	vec4 pair = clapotis_mirror_pair(d, age, mode, wall, band.w);
	vec3 orbit, across, along;
	clapotis_focus(frame.zw, tangent, side, wall.x, mode.z, texelFetch(parameters, ivec2(4, 2), 0).xy,
			pair, orbit, across, along);
	shape.gain = 1.0 - mask.x;
	shape.gain_gradient = -gradient;
	shape.displacement = mask.x * orbit;
	shape.dx = gradient.x * orbit + mask.x * (frame.z * across + tangent.x * along);
	shape.dz = gradient.y * orbit + mask.x * (frame.w * across + tangent.y * along);
	return shape;
}

float clapotis_foam_core(sampler2D parameters, vec2 p, float clock) {
	vec4 frame = texelFetch(parameters, ivec2(0, 2), 0);
	vec4 mode = texelFetch(parameters, ivec2(1, 2), 0);
	vec4 wall = texelFetch(parameters, ivec2(2, 2), 0);
	vec2 center = frame.xy + frame.zw * (0.5 * wall.y);
	float radius = min(0.40 * wall.x, 0.09 * wall.y);
	float spot = 1.0 - smoothstep(0.20 * radius, radius, length(p - center));
	float age = clock - mode.w;
	float phase = mode.y * age;
	float upstroke = smoothstep(0.18, 0.78, sin(phase)) * smoothstep(-0.25, 0.45, -cos(phase));
	return spot * upstroke * smoothstep(0.0, texelFetch(parameters, ivec2(3, 2), 0).x, age);
}
