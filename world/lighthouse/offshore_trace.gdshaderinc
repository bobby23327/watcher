layout(local_size_x=8, local_size_y=8) in;
#ifdef BEAM_MSAA
layout(set=0,binding=0) uniform sampler2DMS scene_depth;
#else
layout(set=0,binding=0) uniform sampler2D scene_depth;
#endif
layout(set=0,binding=1,rg16f) uniform writeonly image2D shaft;
layout(set=0,binding=2) uniform sampler2D gobo;
layout(set=0,binding=3) uniform sampler2D blue_noise;

const vec2 VIEW_EXTINCTION_PER_M = vec2(0.00008, 0.00085);
const float STORM_CORE_SLOPE = 0.024;
const float STORM_CORE_SCATTER = 5.25;
const vec2 SCATTER_GAIN = vec2(0.007, 0.012);

float nearest_depth(ivec2 pixel) {
#ifdef BEAM_MSAA
	float z = 0.0;
	for (int i = 0; i < textureSamples(scene_depth); ++i) z = max(z, texelFetch(scene_depth, pixel, i).r);
	return z;
#else
	return texelFetch(scene_depth, pixel, 0).r;
#endif
}

vec3 unproject(vec2 uv, float depth) {
	vec4 p = beam.world_from_clip * vec4(uv * 2.0 - 1.0, depth, 1.0);
	return p.xyz / p.w;
}

float phase_lobe(float cosine, float g) {
	float q = 1.0 + g*g - 2.0*g*cosine;
	return (1.0-g*g) / (q*sqrt(q));
}

float scatter_sample(vec3 local, vec3 direction, vec3 right, vec3 up, float storm) {
	float along = dot(local, direction);
	vec2 lateral = vec2(dot(local, right), dot(local, up));
	float perpendicular_sq = dot(lateral, lateral);
	float radius = BEAM_PUPIL_M + BEAM_HALO_SLOPE * along;
	float profile = beacon_profile(along, perpendicular_sq);
	float azimuth = atan(lateral.y, lateral.x + 0.000001) / 6.2831853 + 0.5;
	float cut = textureLod(gobo, vec2(azimuth, clamp(length(lateral)/radius, 0.01, 0.99)), 0.0).r;
	vec3 world = local + beam.lens.xyz;
	vec2 sheet = vec2(dot(world.xz, vec2(0.011, -0.016)), dot(world.xz, vec2(0.023, 0.015)));
	sheet += world.y * vec2(0.012, -0.009) + beam.motion.x * vec2(0.17, -0.11);
	float curtain = smoothstep(-0.73, 0.75, sin(sheet.x + 0.85 * sin(sheet.y)));
	float mist = 0.42 + 0.58 * exp(-max(0.0, world.y - beam.motion.w) * 0.009);
	float veil = profile * mix(1.0, mix(0.62, 2.75, curtain), storm);
	float core_radius = BEAM_PUPIL_M + STORM_CORE_SLOPE * along;
	float core = STORM_CORE_SCATTER * storm * exp(-perpendicular_sq / (core_radius * core_radius));
	return (veil + core) * cut * mist * beacon_transmission(along, storm) * smoothstep(100.0, 240.0, along);
}

float integrate_face(vec3 origin, vec3 ray, vec3 direction, float limit, float jitter) {
	vec3 local = origin - beam.lens.xyz;
	const float START_M = 100.0;
	vec3 shape = vec3(BEAM_PUPIL_M+START_M*BEAM_HALO_SLOPE, BEAM_PUPIL_M + BEAM_HALO_SLOPE * BEAM_REACH_M, BEAM_REACH_M-START_M);
	vec2 hit = beam_interval(local-direction*START_M, ray, direction, shape, limit);
	if (ray.y < -0.000001) hit.y = min(hit.y,(beam.motion.w-origin.y)/ray.y);
	else if (ray.y > 0.000001) hit.x = max(hit.x,(beam.motion.w-origin.y)/ray.y);
	else if (origin.y < beam.motion.w) return 0.0;
	if (hit.y <= hit.x) return 0.0;
	float cosine = dot(-ray, direction);
	int steps = beam.radiance.w > 2.0 || abs(cosine) > 0.965 ? 12 : 14;
	float stride = (hit.y-hit.x) / float(steps);
	vec3 right = normalize(cross(direction, vec3(0,1,0)));
	vec3 up = cross(right, direction);
	float total = 0.0;
	for (int i = 0; i < steps; ++i) {
		float t = hit.x + (float(i)+jitter)*stride;
		total += scatter_sample(local+ray*t, direction, right, up, beam.axis.w);
	}
	float phase = mix(phase_lobe(cosine, 0.35), min(phase_lobe(cosine, 0.86), 15.0), 0.42);
	float view_transmission = exp(-mix(VIEW_EXTINCTION_PER_M.x, VIEW_EXTINCTION_PER_M.y, beam.axis.w) * (hit.x+hit.y)*0.5);
	float scatter = total * stride * phase * view_transmission * mix(SCATTER_GAIN.x, SCATTER_GAIN.y, beam.axis.w);
	// Looking up the shaft can integrate kilometres of lit mist behind a single pixel.
	const vec2 FORWARD_SCATTER_LIMITS = vec2(0.045, 0.27);
	float forward = smoothstep(0.60, 0.965, cosine);
	float core = smoothstep(0.965, 0.999, cosine);
	float capacity = mix(FORWARD_SCATTER_LIMITS.x, FORWARD_SCATTER_LIMITS.y, core) * mix(1.0, 1.55, beam.axis.w);
	return scatter / (1.0 + forward * scatter / capacity);
}

void main() {
	ivec2 cell = ivec2(gl_GlobalInvocationID.xy) + ivec2(beam.region.xy);
	if (any(greaterThanEqual(cell, ivec2(beam.region.zw)))) return;
#ifdef BEAM_MSAA
	ivec2 size = textureSize(scene_depth);
#else
	ivec2 size = textureSize(scene_depth,0);
#endif
	int divisor = int(beam.radiance.w);
	ivec2 pixel = min(cell*divisor + divisor/2, size-1);
	vec2 uv = (vec2(pixel)+0.5)/vec2(size);
	vec3 origin = beam.eye.w > 0.5 ? unproject(uv,1.0) : beam.eye.xyz;
	vec3 ray = normalize(unproject(uv,0.5)-origin);
	float z = nearest_depth(pixel);
	float limit = z > 0.0 ? distance(unproject(uv,z),origin) : distance(origin,beam.lens.xyz)+BEAM_REACH_M*1.1;
	int slice = int(beam.motion.z) & 15;
	ivec2 tile = ivec2(slice & 3, slice >> 2)*32;
	float jitter = texelFetch(blue_noise,tile+(cell & 31),0).r;
	float total = 0.0;
	for (int face = 0; face < int(beam.lens.w); ++face)
		total += integrate_face(origin,ray,beacon_face(beam.axis.xyz,face,int(beam.lens.w)),limit,jitter);
	// Reverse depth scaled into half precision, independent of the camera's far plane.
	imageStore(shaft, cell, vec4(total, z*1024.0, 0.0, 0.0));
}
