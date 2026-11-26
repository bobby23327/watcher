uniform vec4 jet_motion = vec4(0.0, 1.0, 0.0, 0.0);
uniform float jet_width;
varying flat float jet_alpha;
varying flat float jet_mist;

void vertex() {
	vec4 seed = INSTANCE_CUSTOM;
	float omega = jet_motion.y;
	float period = TAU / omega;
	// These phases cover the rising, above-mean face of the outer antinode.
	float launch_phase = TAU * mix(0.28, 0.42, seed.r);
	float elapsed = jet_motion.x - launch_phase / omega;
	float age = mod(elapsed, period);
	float amplitude = jet_motion.z * jet_motion.w;
	float launch = -amplitude * cos(launch_phase);
	float rise = amplitude * omega * sin(launch_phase);
	float speed = min(8.4, (1.8 + 2.7 * rise) * mix(0.68, 1.0, seed.b));
	float lifespan = (2.0 / 9.81) * speed;
	float life = clamp(age / lifespan, 0.0, 1.0);
	jet_mist = step(0.70, seed.a);
	float angle = TAU * seed.g;
	vec2 radial = vec2(cos(angle), sin(angle));
	float spread = jet_width * (0.06 + 0.39 * seed.r) + age * speed * (0.06 + 0.20 * seed.a);
	vec3 source = vec3(radial.x * spread, launch + age * (speed - 4.905 * age), radial.y * spread);
	float diameter = mix(mix(0.07, 0.16, seed.a), mix(0.19, 0.54, life), jet_mist);
	vec2 footprint = vec2(diameter, diameter * mix(2.8 - 1.8 * life, 1.3, jet_mist));
	VERTEX = (MODELVIEW_MATRIX * vec4(source, 1.0)).xyz + vec3(VERTEX.xy * footprint, 0.0);
	NORMAL = (VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz;
	jet_alpha = step(0.0, elapsed) * jet_motion.w * smoothstep(0.25, 0.75, rise)
			* smoothstep(0.0, 0.04, life) * (1.0 - smoothstep(0.58, 1.0, life));
}

void fragment() {
	float radius = length(2.0 * UV - 1.0);
	float coverage = 1.0 - smoothstep(mix(0.58, 0.15, jet_mist), 1.0, radius);
	ALPHA = jet_alpha * coverage * mix(0.82, 0.24, jet_mist);
	ALBEDO = mix(vec3(0.56, 0.70, 0.72), vec3(0.78, 0.85, 0.85), jet_mist);
	ROUGHNESS = mix(0.25, 0.83, jet_mist);
}
