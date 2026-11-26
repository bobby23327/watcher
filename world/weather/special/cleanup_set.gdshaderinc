vec2 cleanup_step(float x, float a, float b) {
	float t = clamp((x - a) / (b - a), 0.0, 1.0);
	return vec2(t * t * (3.0 - 2.0 * t), 6.0 * t * (1.0 - t) / (b - a));
}

// Each triple holds a value followed by its two station-space derivatives.
vec3 cleanup_window(float x, vec4 edges, vec2 gradient) {
	vec2 w = cleanup_step(x, edges.x, edges.y) - cleanup_step(x, edges.z, edges.w);
	return vec3(w.x, w.y * gradient);
}

vec3 cleanup_falloff(float x, vec2 edges, vec2 gradient) {
	vec2 w = cleanup_step(abs(x), edges.x, edges.y);
	return vec3(1.0 - w.x, -sign(x) * w.y * gradient);
}

vec3 cleanup_product(vec3 a, vec3 b) {
	return vec3(a.x * b.x, a.yz * b.x + a.x * b.yz);
}

SeaWaveShape cleanup_carrier(vec2 heading, vec4 shape, float phase, float k, vec3 body, vec3 lull, vec3 setup) {
	SeaWaveShape wave = sea_wave_identity();
	float s = sin(phase), c = cos(phase);
	vec3 orbit = vec3(-heading.x * shape.y * s, c, -heading.y * shape.y * s) * shape.x;
	vec3 slope = vec3(-heading.x * shape.y * c, -s, -heading.y * shape.y * c) * (shape.x * k * body.x);
	wave.gain = 1.0 - lull.x - body.x;
	wave.gain_gradient = -lull.yz - body.yz;
	wave.displacement = orbit * body.x + vec3(0.0, setup.x, 0.0);
	wave.dx = orbit * body.y + slope * heading.x + vec3(0.0, setup.y, 0.0);
	wave.dz = orbit * body.z + slope * heading.y + vec3(0.0, setup.z, 0.0);
	return wave;
}

SeaWaveShape cleanup_set(sampler2D parameters, vec2 p, float clock) {
	vec4 location = texelFetch(parameters, ivec2(0, 0), 0);
	vec4 dispersion = texelFetch(parameters, ivec2(1, 0), 0);
	vec4 lull_edges = texelFetch(parameters, ivec2(3, 0), 0);
	vec4 set_edges = texelFetch(parameters, ivec2(4, 0), 0);
	vec2 delta = p - location.xy;
	vec2 heading = location.zw;
	float age = clock - dispersion.x;
	float along = dot(delta, heading);
	float arrival = age - along * dispersion.y;
	if (age <= 0.0 || arrival <= lull_edges.x || arrival >= set_edges.w) return sea_wave_identity();
	vec4 reach = texelFetch(parameters, ivec2(6, 0), 0);
	vec2 side = vec2(-heading.y, heading.x);
	vec3 lane = cleanup_product(cleanup_falloff(dot(delta, side), reach.xy, side), cleanup_falloff(along, reach.zw, heading));
	if (lane.x == 0.0) return sea_wave_identity();
	vec4 shape = texelFetch(parameters, ivec2(2, 0), 0);
	vec4 fade = texelFetch(parameters, ivec2(7, 0), 0);
	lane *= cleanup_step(age, 0.0, fade.w).x;
	vec2 arrival_gradient = -heading * dispersion.y;
	vec3 lull = cleanup_product(lane, cleanup_window(arrival, lull_edges, arrival_gradient)) * fade.z;
	vec3 body = cleanup_product(lane, cleanup_window(arrival, set_edges, arrival_gradient));
	vec3 setup = cleanup_product(lane, cleanup_window(arrival, texelFetch(parameters, ivec2(5, 0), 0), arrival_gradient));
	float radius = length(delta);
	setup = cleanup_product(setup, cleanup_falloff(radius, fade.xy, delta / max(radius, 0.001))) * shape.w;
	float phase = dispersion.z * along - dispersion.w * (age - shape.z);
	return cleanup_carrier(heading, shape, phase, dispersion.z, body, lull, setup);
}
