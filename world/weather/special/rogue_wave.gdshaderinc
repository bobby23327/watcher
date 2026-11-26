// Orbit and both spatial derivatives share a phase evaluation for each of the six incoming modes.
void rogue_add_mode(vec4 mode, vec2 relative, float t, vec3 amplitude,
		inout vec3 offset, inout vec3 dx, inout vec3 dz) {
	float phase = dot(mode.xy, relative) - mode.z * t;
	float s = sin(phase), c = cos(phase);
	vec2 axis = normalize(mode.xy);
	vec2 horizontal = -amplitude.z * axis;
	offset += mode.w * vec3(horizontal.x * s, amplitude.x * c + amplitude.y * (c*c - s*s), horizontal.y * s);
	vec3 tangent = mode.w * vec3(horizontal.x * c, -s * (amplitude.x + 4.0 * amplitude.y * c), horizontal.y * c);
	dx += tangent * mode.x;
	dz += tangent * mode.y;
}

vec3 rogue_window(vec2 relative, vec4 travel, vec4 variance, float t) {
	vec2 across = vec2(-travel.y, travel.x);
	vec2 local = vec2(dot(relative, travel.xy) - travel.z * t, dot(relative, across));
	float r2 = dot(local * local, variance.xy);
	if (r2 >= 25.0) return vec3(0.0);
	float gaussian = exp(-0.5 * (r2 + t * t * variance.z)) * smoothstep(0.0, 3.0, 12.0 - abs(t));
	float rim = min(1.0, (25.0 - r2) / 9.0), spatial = rim * rim * (3.0 - 2.0 * rim);
	vec2 slope = -gaussian * (spatial + 12.0 * rim * (1.0 - rim) / 9.0)
			* (travel.xy * local.x * variance.x + across * local.y * variance.y);
	return vec3(gaussian * spatial, slope);
}

SeaWaveShape rogue_wave(sampler2D parameters, vec2 p, float clock) {
	SeaWaveShape result = sea_wave_identity();
	vec4 focus = texelFetch(parameters, ivec2(0, 1), 0);
	float t = clock - focus.z;
	if (abs(t) >= 12.0 || focus.w == 0.0) return result;
	vec4 travel = texelFetch(parameters, ivec2(1, 1), 0);
	vec4 variance = texelFetch(parameters, ivec2(2, 1), 0);
	vec2 relative = p - focus.xy;
	vec3 envelope = rogue_window(relative, travel, variance, t);
	if (envelope.x == 0.0) return result;
	vec4 shape = texelFetch(parameters, ivec2(3, 1), 0);
	float distance_m = dot(relative, travel.xy) - travel.w * t - shape.z;
	float trough = -shape.y * exp(-0.5 * distance_m * distance_m * shape.w);
	vec3 offset = vec3(0.0, trough, 0.0);
	vec2 trough_slope = -trough * distance_m * shape.w * travel.xy;
	vec3 dx = vec3(0.0, trough_slope.x, 0.0), dz = vec3(0.0, trough_slope.y, 0.0);
	for (int i = 0; i < 6; i++) {
		rogue_add_mode(texelFetch(parameters, ivec2(4 + i, 1), 0), relative, t,
				vec3(focus.w, shape.x, variance.w), offset, dx, dz);
	}
	result.gain = 1.0 - 0.96 * envelope.x;
	result.gain_gradient = -0.96 * envelope.yz;
	result.displacement = envelope.x * offset;
	result.dx = envelope.x * dx + envelope.y * offset;
	result.dz = envelope.x * dz + envelope.z * offset;
	return result;
}
