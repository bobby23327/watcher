layout(std140, set=0, binding=6) uniform PaintFinish {
	float anchor_texture;
	float highlight_source;
	float night_adaptation;
	float pigment_glaze;
	float fine_radius;
	float fine_reference_radius;
	float fine_start;
	float fine_end;
} finish;
layout(set=0, binding=7) uniform sampler2D opaque_specular;

const float FINISH_SKY_DEPTH = 0.000001;
const float FINISH_REFERENCE_TILE = 155.0;
const float FINISH_METRES_PER_TILE = 8.0;
const float FINISH_SKY_TILE_CYCLES = 9.0;
const float FINISH_DEPTH_CONTINUITY = 0.12;
const vec2 FINISH_GLINT_VALUE = vec2(0.020, 0.090);
const vec2 FINISH_DETAIL_CONTRAST = vec2(0.08, 0.55);
const vec2 FINISH_SPECULAR_SHARE = vec2(0.24, 0.74);
const float FINISH_PROTECT_OPAQUE_SPECULAR = 2.0;
const vec2 FINISH_SHADOW_ADAPTATION = vec2(0.008, 0.065);
const vec3 FINISH_MESOPIC_GAIN = vec3(0.80, 1.01, 1.065);
const float FINISH_MIN_REFLECTANCE = 0.025;
const float FINISH_GLAZE_LOAD = 0.22;
const float FINISH_TAU = 6.28318530718;

float finish_depth(ivec2 pixel, ivec2 size) {
	return texelFetch(depth_buffer, clamp(pixel, ivec2(0), size - 1), 0).r;
}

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

vec3 finish_surface_axis(ivec2 pixel, ivec2 axis, ivec2 size, float depth, vec3 center) {
	float ahead = finish_depth(pixel + axis, size);
	float behind = finish_depth(pixel - axis, size);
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

vec4 anchored_finish_ridge(ivec2 pixel, ivec2 size) {
	vec2 uv = finish_pixel_uv(pixel, size);
	float depth = finish_depth(pixel, size);
	float tile = FINISH_REFERENCE_TILE / p.tile_size;
	if (depth <= FINISH_SKY_DEPTH) {
		vec3 direction = finish_sky_ray(uv);
		vec3 next = finish_sky_ray(uv + vec2(0.0, 1.0 / float(size.y)));
		float cycles = FINISH_SKY_TILE_CYCLES * tile;
		return finish_triplanar(direction * cycles, direction, cycles * length(next - direction));
	}
	vec3 center = finish_world(uv, depth);
	vec3 horizontal = finish_surface_axis(pixel, ivec2(1, 0), size, depth, center);
	vec3 vertical = finish_surface_axis(pixel, ivec2(0, 1), size, depth, center);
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

vec3 anchored_finish_marks(vec3 paint, ivec2 pixel, ivec2 size) {
	vec4 ridge = anchored_finish_ridge(pixel, size);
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

float finish_neighbour_value(ivec2 pixel, ivec2 size, float depth, float center) {
	float nearby = finish_depth(pixel, size);
	float width = max(FINISH_SKY_DEPTH, FINISH_DEPTH_CONTINUITY * depth);
	float continuity = 1.0 - smoothstep(width, 2.0 * width, abs(nearby - depth));
	vec3 color = max(texelFetch(scene, clamp(pixel, ivec2(0), size - 1), 0).rgb, vec3(0.0));
	return mix(center, dot(color, LUMA), continuity);
}

float fine_highlight_retention(ivec2 pixel, ivec2 size, float center) {
	float depth = finish_depth(pixel, size);
	float across = 0.5 * (finish_neighbour_value(pixel + ivec2(1, 0), size, depth, center)
		+ finish_neighbour_value(pixel - ivec2(1, 0), size, depth, center));
	float along = 0.5 * (finish_neighbour_value(pixel + ivec2(0, 1), size, depth, center)
		+ finish_neighbour_value(pixel - ivec2(0, 1), size, depth, center));
	float contrast = 1.0 - min(across, along) / center;
	return smoothstep(FINISH_GLINT_VALUE.x, FINISH_GLINT_VALUE.y, center)
		* smoothstep(FINISH_DETAIL_CONTRAST.x, FINISH_DETAIL_CONTRAST.y, contrast);
}

float highlight_retention(ivec2 pixel, ivec2 size, vec3 original) {
	float center = dot(max(original, vec3(0.0)), LUMA);
	if (center <= FINISH_GLINT_VALUE.x) return 0.0;
	float fine = fine_highlight_retention(pixel, size, center);
	if (finish.highlight_source != FINISH_PROTECT_OPAQUE_SPECULAR) return fine;
	float specular = dot(max(texelFetch(opaque_specular, pixel, 0).rgb, vec3(0.0)), LUMA);
	float share = smoothstep(FINISH_SPECULAR_SHARE.x, FINISH_SPECULAR_SHARE.y, specular / center);
	return max(fine, smoothstep(FINISH_GLINT_VALUE.x, FINISH_GLINT_VALUE.y, specular) * share);
}

vec3 mesopic_finish(vec3 color) {
	if (finish.night_adaptation <= 0.0) return color;
	float signal = max(color.r, max(color.g, color.b));
	float adaptation = 1.0 - smoothstep(FINISH_SHADOW_ADAPTATION.x, FINISH_SHADOW_ADAPTATION.y, signal);
	return color * mix(vec3(1.0), FINISH_MESOPIC_GAIN, adaptation * finish.night_adaptation);
}
