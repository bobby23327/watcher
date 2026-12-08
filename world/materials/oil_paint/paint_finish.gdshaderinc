layout(std140, set=0, binding=6) uniform PaintFinish {
	float anchor_texture;
	float highlight_source;
	float night_adaptation;
	float pigment_glaze;
	float fine_radius;
	float fine_reference_radius;
	float fine_start;
	float fine_end;
	vec4 inverse_projection_z;
} finish;
layout(set=0, binding=7) uniform sampler2D opaque_specular;

const float FINISH_SKY_DEPTH = 0.000001;
const float FINISH_REFERENCE_TILE = 155.0;
const float FINISH_METRES_PER_TILE = 8.0;
const float FINISH_SKY_TILE_CYCLES = 9.0;
const float FINISH_DEPTH_CONTINUITY = 0.08;
const float FINISH_MIN_DEPTH_SPAN_METRES = 0.03;
const float FINISH_DEPTH_SLOPE_WEIGHT = 0.25;
const float FINISH_GLINT_REACH_1080P = 2.0;
const vec2 FINISH_GLINT_VALUE = vec2(0.020, 0.090);
const vec2 FINISH_DETAIL_CONTRAST = vec2(0.08, 0.55);
const vec2 FINISH_GLINT_PAINT_LOSS = vec2(0.025, 0.13);
const vec2 FINISH_SPECULAR_SHARE = vec2(0.24, 0.74);
const float FINISH_PROTECT_OPAQUE_SPECULAR = 2.0;
const vec2 FINISH_SHADOW_ADAPTATION = vec2(0.008, 0.065);
const vec3 FINISH_MESOPIC_GAIN = vec3(0.80, 1.01, 1.065);
const float FINISH_MIN_REFLECTANCE = 0.025;
const float FINISH_GLAZE_LOAD = 0.22;
const float FINISH_TAU = 6.28318530718;

vec3 finish_world(vec2 uv, float depth) {
	vec4 point = beam.world_from_clip * vec4(2.0 * uv - 1.0, depth, 1.0);
	return point.xyz / point.w;
}

vec2 finish_pixel_uv(ivec2 pixel, ivec2 size) {
	return (vec2(pixel) + 0.5) / vec2(size);
}

vec3 finish_sky_ray(vec2 uv) {
	return normalize(finish_world(uv, 0.25) - finish_world(uv, 0.75));
}

vec3 finish_surface_axis(ivec2 pixel, ivec2 axis, ivec2 size, float depth, vec3 center, float ahead, float behind) {
	if (abs(ahead - depth) <= abs(behind - depth)) {
		return finish_world(finish_pixel_uv(pixel + axis, size), max(ahead, FINISH_SKY_DEPTH)) - center;
	}
	return center - finish_world(finish_pixel_uv(pixel - axis, size), max(behind, FINISH_SKY_DEPTH));
}

vec4 finish_triplanar(vec3 coordinate, vec3 normal, float footprint) {
	float angle = radians(p.angle);
	mat2 turn = mat2(vec2(cos(angle), -sin(angle)), vec2(sin(angle), cos(angle)));
	vec3 amount = abs(normal);
	amount = max(amount * amount, vec3(0.0001));
	amount /= dot(amount, vec3(1.0));
	float level = max(0.0, log2(max(1.0, footprint * float(textureSize(brush_tile, 0).x))));
	return amount.x * textureLod(brush_tile, turn * coordinate.zy, level)
		+ amount.y * textureLod(brush_tile, turn * coordinate.xz, level)
		+ amount.z * textureLod(brush_tile, turn * coordinate.xy, level);
}

vec4 anchored_finish_ridge(ivec2 pixel, ivec2 size, float depth, DepthNeighbours neighbours) {
	vec2 uv = finish_pixel_uv(pixel, size);
	float tile = FINISH_REFERENCE_TILE / p.tile_size;
	if (depth <= FINISH_SKY_DEPTH) {
		vec3 direction = finish_sky_ray(uv);
		vec3 next = finish_sky_ray(uv + vec2(0.0, 1.0 / float(size.y)));
		float cycles = FINISH_SKY_TILE_CYCLES * tile;
		return finish_triplanar(direction * cycles, direction, cycles * length(next - direction));
	}
	vec3 center = finish_world(uv, depth);
	vec3 horizontal = finish_surface_axis(pixel, ivec2(1, 0), size, depth, center, neighbours.after.x, neighbours.before.x);
	vec3 vertical = finish_surface_axis(pixel, ivec2(0, 1), size, depth, center, neighbours.after.y, neighbours.before.y);
	float cycles = tile / FINISH_METRES_PER_TILE;
	float footprint = max(length(horizontal), length(vertical)) * cycles;
	vec3 normal = cross(horizontal, vertical);
	return finish_triplanar(center * cycles, normal / max(length(normal), 0.000001), footprint);
}

vec3 finish_pigment_glaze(vec3 color, vec3 second, float load) {
	if (load <= 0.0) return color;
	// Three effective reflectance bands keep the material model bounded in HDR.
	float scale = max(max(color.r, max(color.g, color.b)), FINISH_MIN_REFLECTANCE);
	vec3 primary = clamp(color / scale, FINISH_MIN_REFLECTANCE, 1.0);
	vec3 first_absorption = (1.0 - primary) * (1.0 - primary) / (2.0 * primary);
	vec3 second_absorption = (1.0 - second) * (1.0 - second) / (2.0 * second);
	vec3 absorption = mix(first_absorption, second_absorption, load);
	vec3 reflectance = 1.0 / (1.0 + absorption + sqrt(absorption * (absorption + 2.0)));
	return reflectance * (dot(color, LUMA) / max(dot(reflectance, LUMA), FINISH_MIN_REFLECTANCE));
}

vec3 anchored_finish_marks(vec3 paint, ivec2 pixel, ivec2 size, float depth, DepthNeighbours neighbours) {
	vec4 ridge = anchored_finish_ridge(pixel, size, depth, neighbours);
	float value = dot(paint, LUMA);
	float pressure = smoothstep(0.04, 0.35, value);
	float knife = dot(ridge.rg - 0.5, vec2(-0.72, 0.69));
	float thread = sin(FINISH_TAU * ridge.r) * sin(FINISH_TAU * ridge.g);
	vec3 color = paint * exp2((knife * p.relief * 1.85 + thread * p.weave * 0.12) * pressure);
	if (finish.pigment_glaze > 0.0) {
		vec3 pigment = mix(vec3(0.20, 0.44, 0.78), vec3(0.75, 0.42, 0.24), ridge.a);
		return finish_pigment_glaze(color, pigment, FINISH_GLAZE_LOAD * p.broken * pressure);
	}
	return color * exp2(vec3(0.25, 0.015, -0.23) * (ridge.a - 0.5) * p.broken);
}

float finish_scene_value(ivec2 pixel) {
	return dot(max(texelFetch(scene, pixel, 0).rgb, vec3(0.0)), LUMA);
}

float finish_depth_width(float device_depth, float distance) {
	vec4 z = finish.inverse_projection_z;
	// Convert a tolerance in metres using the local slope of the inverse projection.
	float depth_per_metre = abs((device_depth * z.z + z.w) / (z.x + distance * z.z));
	return depth_per_metre * max(FINISH_MIN_DEPTH_SPAN_METRES, distance * FINISH_DEPTH_CONTINUITY);
}

float finish_glint_axis(ivec2 before, ivec2 after, float device_depth, float width, float center,
		vec2 adjacent_depth, bool use_adjacent) {
	float shoulder = max(finish_scene_value(before), finish_scene_value(after));
	float contrast = 1.0 - shoulder / center;
	if (contrast <= FINISH_DETAIL_CONTRAST.x) return 0.0;
	float detail = smoothstep(FINISH_DETAIL_CONTRAST.x, FINISH_DETAIL_CONTRAST.y, contrast);
	vec2 sides = use_adjacent ? adjacent_depth : vec2(texelFetch(depth_buffer, before, 0).r, texelFetch(depth_buffer, after, 0).r);
	if (device_depth == 0.0) return all(equal(sides, vec2(0.0))) ? detail : 0.0;
	if (any(equal(sides, vec2(0.0)))) return 0.0;
	vec2 delta = sides - device_depth;
	// A tilted surface has opposing device-depth slopes. A contour breaks that agreement.
	float discontinuity = max(abs(delta.x + delta.y), FINISH_DEPTH_SLOPE_WEIGHT * max(abs(delta.x), abs(delta.y)));
	return detail * (1.0 - smoothstep(width, 2.0 * width, discontinuity));
}

float fine_highlight_retention(ivec2 pixel, ivec2 size, float device_depth, float distance, float center,
		DepthNeighbours neighbours, bool has_neighbours) {
	int reach = max(1, int(round(FINISH_GLINT_REACH_1080P * float(size.y) / REFERENCE_HEIGHT)));
	ivec2 along_x = ivec2(reach, 0), along_y = ivec2(0, reach), limit = size - 1;
	float width = device_depth > 0.0 ? finish_depth_width(device_depth, distance) : 0.0;
	bool use_adjacent = has_neighbours && reach == 1;
	float across = finish_glint_axis(max(pixel - along_x, ivec2(0)), min(pixel + along_x, limit), device_depth, width, center,
		vec2(neighbours.before.x, neighbours.after.x), use_adjacent);
	float along = finish_glint_axis(max(pixel - along_y, ivec2(0)), min(pixel + along_y, limit), device_depth, width, center,
		vec2(neighbours.before.y, neighbours.after.y), use_adjacent);
	return max(across, along) * smoothstep(FINISH_GLINT_VALUE.x, FINISH_GLINT_VALUE.y, center);
}

vec3 recover_highlight(ivec2 pixel, ivec2 size, float device_depth, float distance, vec3 original, vec3 painted,
		DepthNeighbours neighbours, bool has_neighbours) {
	bool finish_protection = finish.highlight_source > 0.0;
	float strength = finish_protection ? 1.0 : p.glare;
	if (strength <= 0.0) return painted;
	float center = dot(max(original, vec3(0.0)), LUMA);
	if (center <= FINISH_GLINT_VALUE.x) return painted;
	vec3 change = original - painted;
	if (!finish_protection) {
		float loss = dot(change, LUMA);
		if (loss <= FINISH_GLINT_PAINT_LOSS.x * center) return painted;
		strength *= smoothstep(FINISH_GLINT_PAINT_LOSS.x, FINISH_GLINT_PAINT_LOSS.y, loss / center);
	}
	float retention = fine_highlight_retention(pixel, size, device_depth, distance, center, neighbours, has_neighbours);
	if (finish.highlight_source == FINISH_PROTECT_OPAQUE_SPECULAR) {
		float specular = dot(max(texelFetch(opaque_specular, pixel, 0).rgb, vec3(0.0)), LUMA);
		float share = smoothstep(FINISH_SPECULAR_SHARE.x, FINISH_SPECULAR_SHARE.y, specular / center);
		retention = max(retention, smoothstep(FINISH_GLINT_VALUE.x, FINISH_GLINT_VALUE.y, specular) * share);
	}
	return painted + (strength * retention) * change;
}

vec3 mesopic_finish(vec3 color) {
	if (finish.night_adaptation <= 0.0) return color;
	float signal = max(color.r, max(color.g, color.b));
	float adaptation = 1.0 - smoothstep(FINISH_SHADOW_ADAPTATION.x, FINISH_SHADOW_ADAPTATION.y, signal);
	return color * mix(vec3(1.0), FINISH_MESOPIC_GAIN, adaptation * finish.night_adaptation);
}
