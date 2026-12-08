#[compute]
#version 450
layout(local_size_x=8, local_size_y=8, local_size_z=1) in;
layout(set=0,binding=0) uniform sampler2D scene;
layout(set=0,binding=1) uniform sampler2D depth_buffer;
layout(set=0,binding=2) uniform sampler2D brush_tile;
layout(rgba16f,set=0,binding=3) uniform image2D destination;
#include "res://world/lighthouse/offshore_camera.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"
layout(set=1,binding=1) uniform sampler2D offshore_star;

layout(set=0,binding=4) uniform sampler2D quadrants;
layout(set=0,binding=5) uniform sampler2D quadrant_depth;
layout(set=0,binding=8) uniform sampler2D fine_quadrants;
layout(set=0,binding=9) uniform sampler2D fine_quadrant_depth;

layout(push_constant, std430) uniform Settings {
	float strength;
	float radius;
	float elongation;
	float angle;
	float follow_or_spatial_finish;
	float fusion;
	float tolerance;
	float outline;
	float levels;
	float poster;
	float saturation;
	float warmth;
	float tile_size;
	float relief;
	float broken;
	float weave;
	float glare;
	float near_keep;
	float fade_span;
	float depth_guard;
	float form_keep;
	float haze_keep;
	float haze_reach;
	float split;
	float brush;
	uint strike_xy;
	uint strike_depth_shadow;
	uint bleach_wave;
	ivec4 band;
} p;

const vec3 LUMA = vec3(0.2126,0.7152,0.0722);
const float REFERENCE_HEIGHT = 1080.0;
const float MIN_DEPTH_TOLERANCE_METRES = 0.30;
const float RELATIVE_DEPTH_TOLERANCE = 0.075;
const float MAX_PLANE_DEPTH_RATIO = 2.0;
const float DEPTH_FADE_START = 0.5;
const float DEPTH_FADE_END = 2.0;
const float BROAD_FORM_BLEND = 0.80;
const float QUADRANT_VARIANCE_FLOOR = 0.0005;
const float UNSUPPORTED_VARIANCE = 3.402823e38;
const float SURFACE_PIGMENT_BRUSH = -2.0;
const float TAU = 6.28318530718;
const float PIGMENT_REFERENCE_TILE_PIXELS = 358.0;
const vec2 PIGMENT_TILES_PER_METRE = vec2(0.075, 0.15);
const vec2 BLADE_LIGHT = vec2(-0.72, 0.69);
const float CLOUD_STROKE_RADIUS_FACTOR = 1.65;
const vec2 PIGMENT_SHADE_RANGE = vec2(0.14, 0.43);
const vec2 QUADRANT_SKY_HAZE_ELEVATION = vec2(0.025, 0.22);
const vec2 QUADRANT_SKY_FREQUENCY = vec2(5.0, 8.0);
const float QUADRANT_SKY_PIGMENT_LOAD = 0.44;
const float SKY_QUADRANT_SOFTNESS = 0.12;
const float SKY_QUADRANT_FUSION = 0.42;
const float SKY_BAND_FIRMNESS = 0.80;
const float SKY_TONE_RECOVERY = 0.85;
const float SKY_TONE_LIMIT = 0.18;
const float SKY_TONE_FLOOR = 0.12;
const vec2 QUADRANT_SHADE_RANGE = vec2(0.065, 0.38);
const vec2 PIGMENT_EDGE_BREAK = vec2(0.95, 0.44);
const vec3 PIGMENT_TEMPERATURE = vec3(0.48, 0.035, -0.58);
const float PIGMENT_MEAN_HEIGHT = 0.42;
const vec4 UNTEXTURED_PIGMENT = vec4(0.5, 0.5, PIGMENT_MEAN_HEIGHT, 0.5);
const float GLAZE_EDGE_MAX_SHIFT = 0.32;
const vec2 GLAZE_EDGE_FALLOFF = vec2(0.14, 0.42);
const vec2 GLAZE_RELIEF_LOAD = vec2(0.08, 0.64);
const vec2 GLAZE_CHROMA_LOAD = vec2(0.24, 0.94);
const float GLAZE_HEIGHT_RELIEF = 0.44;
const float GLAZE_TONAL_WARMTH = 0.20;
const vec2 SPATIAL_AIR_DEPTH = vec2(24.0, 115.0);
const vec2 SPATIAL_SHADOW_RANGE = vec2(0.13, 0.52);
const vec2 SPATIAL_LIT_RANGE = vec2(0.25, 0.69);
const vec2 SPATIAL_TURN_RANGE = vec2(0.022, 0.15);
const vec3 SPATIAL_SHADOW_LIFT = vec3(0.076, 0.091, 0.112);
const float SPATIAL_HIGHLIGHT_SOFTENING = 0.065;
const float SPATIAL_DISTANT_BAND_DENSITY = 0.82;
const float SPATIAL_SOFT_BAND_WIDTH = 0.30;
const float SPATIAL_FLAT_LIGHT_LOAD = 0.38;
const float SPATIAL_NEAR_PAINT_LOAD = 0.46;
const float SPATIAL_SOFT_EDGE_WEIGHT = 0.84;
const float SPATIAL_BROAD_OUTLINE_WEIGHT = 0.73;
const vec2 SPATIAL_GLINT_RANGE = vec2(0.085, 0.28);
const vec2 SPATIAL_GLINT_LIT_RANGE = vec2(0.53, 1.02);
const float SPATIAL_GLINT_KEEP = 0.62;
const vec2 CLOUD_STROKE_TAPS[3] = vec2[](vec2(0.28, 0.24), vec2(0.92, 0.36), vec2(0.43, 0.89));
// Centre and symmetric pairs keep a brush stroke centred on a moving silhouette.
const vec2 TAPS[12] = vec2[](
	vec2(0.32,0.0),vec2(-0.32,0.0),vec2(0.72,0.0),vec2(-0.72,0.0),
	vec2(1.0,0.15),vec2(-1.0,-0.15),vec2(0.58,0.77),vec2(-0.58,-0.77),
	vec2(0.40,-0.86),vec2(-0.40,0.86),vec2(0.0,1.0),vec2(0.0,-1.0));

struct DepthNeighbours {
	vec2 before;
	vec2 after;
};

#include "res://world/materials/oil_paint/paint_finish.gdshaderinc"

float view_distance(float reverse_z) {
	vec4 z = finish.inverse_projection_z;
	return -(reverse_z*z.x+z.y)/(reverse_z*z.z+z.w);
}

float distance_at(vec2 uv) {
	return view_distance(textureLod(depth_buffer,uv,0.0).r);
}

vec3 pigment_at(vec2 uv) {
	return sqrt(max(textureLod(scene,uv,0.0).rgb,vec3(0.0)));
}

vec2 local_gradient(vec2 uv, vec2 pixel, out float neighbour_value) {
	vec2 dx = vec2(pixel.x, 0.0);
	vec2 dy = vec2(0.0, pixel.y);
	vec3 left = pigment_at(uv - dx), right = pigment_at(uv + dx);
	vec3 top = pigment_at(uv - dy), bottom = pigment_at(uv + dy);
	neighbour_value = dot(left + right + top + bottom, LUMA) * 0.25;
	return vec2(dot(right - left, LUMA), dot(bottom - top, LUMA));
}

mat2 brush_axes(vec2 grad) {
	float angle = radians(p.angle);
	vec2 fixed_axis = vec2(cos(angle),sin(angle));
	vec2 tangent = vec2(-grad.y,grad.x)/max(length(grad),0.00001);
	if (dot(fixed_axis,tangent)<0.0) tangent = -tangent;
	float contour = p.follow_or_spatial_finish*smoothstep(0.004,0.10,length(grad));
	vec2 along = normalize(mix(fixed_axis,tangent,contour));
	return mat2(along,vec2(-along.y,along.x)/p.elongation);
}

vec3 gather_paint(vec2 uv, mat2 axes, vec2 radius, vec3 centre, float depth) {
	vec3 sum = centre;
	float weights = 1.0;
	for (int i=0;i<12;i++) {
		vec2 point = uv + (axes*TAPS[i])*radius;
		vec3 sample_color = pigment_at(point);
		vec3 delta = sample_color-centre;
		float color_error = dot(delta*delta,LUMA)/(p.tolerance*p.tolerance);
		float depth_error = abs(distance_at(point)-depth)/max(0.12,depth*0.035);
		float w = exp2(-2.0*color_error-depth_error*p.depth_guard*1.25);
		sum += sample_color*w;
		weights += w;
	}
	return mix(centre,sum/weights,p.fusion);
}

DepthNeighbours depth_neighbours(ivec2 px, ivec2 limit) {
	vec2 left_up = vec2(texelFetch(depth_buffer, max(px - ivec2(1,0), ivec2(0)), 0).r,
	                    texelFetch(depth_buffer, max(px - ivec2(0,1), ivec2(0)), 0).r);
	vec2 right_down = vec2(texelFetch(depth_buffer, min(px + ivec2(1,0), limit), 0).r,
	                       texelFetch(depth_buffer, min(px + ivec2(0,1), limit), 0).r);
	return DepthNeighbours(left_up, right_down);
}

vec2 depth_slope(DepthNeighbours neighbours, float centre) {
	vec2 backward = centre - neighbours.before, forward = neighbours.after - centre;
	// Only a slope present on both sides can explain a continuous surface at a silhouette.
	return 0.5 * (sign(backward) + sign(forward)) * min(abs(backward), abs(forward));
}

ivec2 quadrant_offset(int index, int radius) {
	return ivec2(index & 1, index >> 1) * radius;
}

ivec2 quadrant_texel(ivec2 pixel, bool fine) {
	int first_row = fine ? p.band.w : p.band.z;
	pixel.y += first_row - p.band.x;
	if (first_row != 0) {
		int rows = fine ? textureSize(fine_quadrants, 0).y : textureSize(quadrants, 0).y;
		if (pixel.y >= rows) pixel.y -= rows;
	}
	return pixel;
}

vec4 quadrant_confidence(ivec2 px, int radius, float device_depth, float depth, vec2 slope) {
	if (p.depth_guard <= 0.0) return vec4(1.0);
	ivec2 limit = textureSize(depth_buffer, 0) - 1;
	float guard = p.depth_guard * p.depth_guard / max(MIN_DEPTH_TOLERANCE_METRES, depth * RELATIVE_DEPTH_TOLERANCE);
	bool fine = radius != int(p.brush);
	vec4 confidence;
	for (int i = 0; i < 4; i++) {
		ivec2 offset = quadrant_offset(i, radius);
		ivec2 sample_pixel = quadrant_texel(px + offset, fine);
		vec2 bounds = fine ? texelFetch(fine_quadrant_depth, sample_pixel, 0).rg : texelFetch(quadrant_depth, sample_pixel, 0).rg;
		ivec2 tip = clamp(px + 2 * offset - ivec2(radius), ivec2(0), limit);
		vec2 delta = slope * vec2(tip - px);
		// Device depth is affine across a projected plane. Limit extrapolation near the horizon.
		float near_z = min(1.0, device_depth + dot(max(delta, vec2(0.0)), vec2(1.0)));
		float far_z = max(0.0, device_depth + dot(min(delta, vec2(0.0)), vec2(1.0)));
		float nearest = max(view_distance(near_z), depth / MAX_PLANE_DEPTH_RATIO);
		float farthest = min(view_distance(far_z), depth * MAX_PLANE_DEPTH_RATIO);
		float excess = max(nearest - bounds.x, bounds.y - farthest);
		confidence[i] = 1.0 - smoothstep(DEPTH_FADE_START, DEPTH_FADE_END, excess * guard);
	}
	return confidence;
}

vec4 quadrant_weights(vec4 variance, vec4 confidence, float coverage, float soft_edges) {
	vec4 regularized = variance + QUADRANT_VARIANCE_FLOOR;
	vec4 supported = mix(vec4(UNSUPPORTED_VARIANCE), regularized, greaterThan(confidence, vec4(0.0)));
	float smoothest = min(min(supported.x, supported.y), min(supported.z, supported.w));
	vec4 ratio = min(vec4(smoothest) / regularized, vec4(1.0));
	// The common numerator cancels when normalizing and keeps the fourth powers bounded.
	vec4 squared = ratio * ratio;
	vec4 variance_weight = confidence * squared;
	vec4 weights = mix(variance_weight * squared, variance_weight, soft_edges);
	return coverage * (weights / dot(weights, vec4(1.0)));
}

vec4 cloud_pigment_region(vec2 uv, vec2 span, vec3 centre) {
	vec3 total = centre;
	float energy = dot(centre, centre);
	float count = 1.0;
	for (int i = 0; i < 3; ++i) {
		vec2 point = uv + span * CLOUD_STROKE_TAPS[i];
		if (textureLod(depth_buffer, point, 0.0).r > 0.0) continue;
		vec3 color = pigment_at(point);
		total += color;
		energy += dot(color, color);
		count += 1.0;
	}
	vec3 pigment = total / count;
	return vec4(pigment, max(0.0, energy / count - dot(pigment, pigment)));
}

vec3 gather_cloud_paint(vec2 uv, vec2 radius, vec3 centre) {
	vec4 a = cloud_pigment_region(uv, radius * vec2(1, 1), centre);
	vec4 b = cloud_pigment_region(uv, radius * vec2(1, -1), centre);
	vec4 c = cloud_pigment_region(uv, radius * vec2(-1, 1), centre);
	vec4 d = cloud_pigment_region(uv, -radius, centre);
	vec4 weight = quadrant_weights(vec4(a.a, b.a, c.a, d.a), vec4(1.0), 1.0, 0.0);
	return mix(centre, a.rgb*weight.x + b.rgb*weight.y + c.rgb*weight.z + d.rgb*weight.w, p.fusion);
}

vec3 kuwahara(ivec2 px, int r, vec3 centre, vec4 confidence, float coverage, float soft_edges,
		bool measure_form, inout float form_value, out float plane_contrast) {
	plane_contrast = 0.0;
	if (coverage <= 0.0) return centre;
	vec3 colors[4];
	vec4 variance;
	bool fine = r != int(p.brush);
	for (int i = 0; i < 4; i++) {
		ivec2 sample_pixel = quadrant_texel(px + quadrant_offset(i, r), fine);
		vec4 region = fine ? texelFetch(fine_quadrants, sample_pixel, 0) : texelFetch(quadrants, sample_pixel, 0);
		colors[i] = region.rgb;
		variance[i] = region.a;
	}
	vec4 weights = quadrant_weights(variance, confidence, coverage, soft_edges);
	if (measure_form) {
		vec4 values = vec4(dot(colors[0], LUMA), dot(colors[1], LUMA), dot(colors[2], LUMA), dot(colors[3], LUMA));
		float support = dot(confidence, vec4(1.0));
		float surface_value = dot(confidence, values) / support;
		vec4 supported_values = mix(vec4(surface_value), values, confidence);
		plane_contrast = max(max(supported_values.x, supported_values.y), max(supported_values.z, supported_values.w)) -
			min(min(supported_values.x, supported_values.y), min(supported_values.z, supported_values.w));
		form_value = mix(form_value, surface_value, BROAD_FORM_BLEND * coverage);
	}
	vec3 stroke = vec3(0.0);
	for (int i = 0; i < 4; i++) stroke += weights[i] * (colors[i] - centre);
	return centre + p.fusion * stroke;
}

vec4 projected_brush(vec3 position, vec3 normal, vec2 frequency, mat2 turn, float footprint) {
	vec3 weights = abs(normal);
	weights /= max(max(weights.x, max(weights.y, weights.z)), 1e-20);
	weights *= weights;
	weights *= weights;
	weights /= max(dot(weights, vec3(1.0)), 1e-8);
	float mip = log2(max(1.0, footprint * float(textureSize(brush_tile, 0).x) * frequency.y));
	vec4 x = textureLod(brush_tile, turn * position.yz * frequency, mip);
	vec4 y = textureLod(brush_tile, turn * position.xz * frequency, mip);
	vec4 z = textureLod(brush_tile, turn * position.yx * frequency, mip);
	return x * weights.x + y * weights.y + z * weights.z;
}

vec4 surface_brush(vec4 surface, vec2 texel, vec2 slope, mat2 turn) {
	vec3 world = surface.xyz / surface.w;
	mat4 unproject = beam.world_from_clip;
	vec4 clip_x = unproject[0] * (2.0 * texel.x) + unproject[2] * slope.x;
	vec4 clip_y = unproject[1] * (2.0 * texel.y) + unproject[2] * slope.y;
	vec3 tangent_x = clip_x.xyz - world * clip_x.w;
	vec3 tangent_y = clip_y.xyz - world * clip_y.w;
	vec2 frequency = PIGMENT_TILES_PER_METRE * (PIGMENT_REFERENCE_TILE_PIXELS / p.tile_size);
	float metres_per_pixel = max(length(tangent_x), length(tangent_y)) / abs(surface.w);
	return projected_brush(world, cross(tangent_x, tangent_y), frequency, turn, metres_per_pixel);
}

vec3 sky_direction(vec4 far_point) {
	return beam.eye.w > 0.0 ? -beam.world_from_clip[2].xyz : far_point.xyz - beam.eye.xyz * far_point.w;
}

vec4 sky_brush(vec3 direction, vec2 texel, mat2 turn, float ray_length) {
	mat4 unproject = beam.world_from_clip;
	vec3 ray_x = unproject[0].xyz - beam.eye.xyz * unproject[0].w;
	vec3 ray_y = unproject[1].xyz - beam.eye.xyz * unproject[1].w;
	float footprint = beam.eye.w > 0.0 ? 0.0 : 2.0 * max(length(ray_x) * texel.x, length(ray_y) * texel.y) / ray_length;
	vec2 frequency = QUADRANT_SKY_FREQUENCY * (PIGMENT_REFERENCE_TILE_PIXELS / p.tile_size);
	return projected_brush(direction, direction, frequency, turn, footprint);
}

vec2 surface_tone_band(float step_value, vec4 pigment) {
	// Break the edge of each lighting band using marks fixed to the surface.
	float edge = clamp(0.5 + p.broken * (0.90 * (pigment.a - 0.5) + 0.33 * (pigment.b - 0.42)), 0.08, 0.92);
	float position = fract(step_value);
	float coverage = 1.0 - smoothstep(0.06, 0.36, abs(position - edge));
	float band = floor(step_value) + smoothstep(edge - 0.07, edge + 0.07, position);
	float relief = dot(pigment.rg - 0.5, BLADE_LIGHT) * mix(0.12, 0.78, coverage) * p.relief;
	return vec2(band, relief);
}

vec3 lay_pigment(vec3 color, float edge, float log_tone) {
	float value = max(0.0001,dot(color,LUMA));
	// Logarithmic bands keep very bright lamps finite at the coarsest setting.
	float band = exp2(log_tone)-1.0;
	float staged = mix(value,band,p.poster);
	color *= staged/value;
	color = mix(vec3(staged),color,p.saturation);
	color *= exp2(vec3(0.32,0.02,-0.34)*p.warmth);
	return color*exp2(-min(edge,0.7)*p.outline*1.8);
}

float canvas_thread(vec2 tile_uv, float tile_size) {
	float thread = sin(TAU*tile_uv.x*24.0)*sin(TAU*tile_uv.y*18.0);
	return thread * (1.0-smoothstep(0.24,0.5,24.0/tile_size)) * p.weave * 0.12;
}

mat2 brush_rotation() {
	float angle = radians(p.angle);
	return mat2(vec2(cos(angle), -sin(angle)), vec2(sin(angle), cos(angle)));
}

vec3 surface_marks(vec3 color,vec2 screen_px,float scale) {
	float tile_size = p.tile_size*scale;
	vec2 tile_uv = screen_px/tile_size;
	float footprint = float(textureSize(brush_tile,0).x)/tile_size;
	vec4 ridge = textureLod(brush_tile,brush_rotation()*tile_uv,max(0.0,log2(footprint)));
	float knife = dot(ridge.rg-0.5,BLADE_LIGHT);
	float coverage = smoothstep(0.04,0.35,dot(color,LUMA));
	color *= exp2((knife*p.relief*1.85 + canvas_thread(tile_uv,tile_size))*coverage);
	return color*exp2(vec3(0.25,0.015,-0.23)*(ridge.a-0.5)*p.broken);
}

vec3 paint_surface(vec3 color, float edge, vec2 uv, vec2 texel, float device_depth, vec2 slope) {
	float value = max(0.0001, dot(color, LUMA));
	float tone_step = log2(1.0 + value) * p.levels;
	vec2 pigment = vec2(floor(tone_step) + smoothstep(0.34, 0.66, fract(tone_step)), 0.0);
	if (device_depth > 0.0) {
		vec4 surface = beam.world_from_clip * vec4(uv * 2.0 - 1.0, device_depth, 1.0);
		pigment = surface_tone_band(tone_step, surface_brush(surface, texel, slope, mat2(1.0)));
		float shade = smoothstep(PIGMENT_SHADE_RANGE.x, PIGMENT_SHADE_RANGE.y, value);
		pigment = mix(vec2(tone_step, 0.0), pigment, shade);
	}
	return lay_pigment(color, edge, pigment.x / p.levels) * exp2(pigment.y);
}

float spatial_finish(float device_depth) {
	return p.brush >= 0.0 && device_depth > 0.0 ? p.follow_or_spatial_finish : 0.0;
}

float near_paint_progress(float depth) {
	return smoothstep(p.near_keep, p.near_keep + p.fade_span, depth);
}

struct SpatialGlaze {
	float levels;
	float firmness;
	float load;
};

SpatialGlaze spatial_glaze(float value, float plane_contrast, float depth, float finish) {
	if (finish == 0.0) return SpatialGlaze(p.levels, 1.0, 1.0);
	float air = smoothstep(SPATIAL_AIR_DEPTH.x, SPATIAL_AIR_DEPTH.y, depth);
	float lit = smoothstep(SPATIAL_LIT_RANGE.x, SPATIAL_LIT_RANGE.y, value);
	float turning = smoothstep(SPATIAL_TURN_RANGE.x, SPATIAL_TURN_RANGE.y, plane_contrast);
	float near_fade = mix(SPATIAL_NEAR_PAINT_LOAD, 1.0, near_paint_progress(depth));
	float load = lit * mix(SPATIAL_FLAT_LIGHT_LOAD, 1.0, turning) * near_fade;
	float firmness = lit * near_fade * (1.0 - air * (1.0 - SPATIAL_DISTANT_BAND_DENSITY));
	float levels = mix(p.levels, max(2.0, p.levels * SPATIAL_DISTANT_BAND_DENSITY), finish * air);
	return SpatialGlaze(levels, mix(1.0, firmness, finish), mix(1.0, load, finish));
}

vec3 glaze_quadrants(vec3 color, float edge, float coverage, vec4 stroke, SpatialGlaze finish) {
	float value = max(0.0001, dot(color, LUMA));
	float shade = smoothstep(QUADRANT_SHADE_RANGE.x, QUADRANT_SHADE_RANGE.y, value);
	float tone = log2(1.0 + value) * finish.levels;
	vec2 pigment = stroke.ab - vec2(0.5, PIGMENT_MEAN_HEIGHT);
	float shift = clamp(p.broken * dot(pigment, PIGMENT_EDGE_BREAK), -GLAZE_EDGE_MAX_SHIFT, GLAZE_EDGE_MAX_SHIFT);
	float width = mix(SPATIAL_SOFT_BAND_WIDTH, GLAZE_EDGE_FALLOFF.x, finish.firmness);
	float split = clamp(0.5 + shift * shade, width, 1.0 - width);
	float band = floor(tone) + smoothstep(split - width, split + width, fract(tone));
	vec3 paint = lay_pigment(color, edge, mix(tone, band, coverage * shade * finish.firmness) / finish.levels);
	if (p.relief == 0.0 && p.broken == 0.0) return paint;
	// Glazes vary by pigment. The highest ridges catch light near painting edges.
	float pressure = coverage * shade * finish.load;
	float edge_distance = abs(fract(tone - split + 0.5) - 0.5);
	float lip = 1.0 - smoothstep(GLAZE_EDGE_FALLOFF.x, GLAZE_EDGE_FALLOFF.y, edge_distance);
	float height_light = dot(stroke.rg - 0.5, BLADE_LIGHT) + pigment.y * GLAZE_HEIGHT_RELIEF;
	float relief = p.relief * pressure * mix(GLAZE_RELIEF_LOAD.x, GLAZE_RELIEF_LOAD.y, lip) * height_light;
	float pigment_warmth = pigment.x * mix(GLAZE_CHROMA_LOAD.x, GLAZE_CHROMA_LOAD.y, lip) + (shade - 0.5) * GLAZE_TONAL_WARMTH;
	float temperature = p.broken * min(p.saturation, 1.0) * pressure * pigment_warmth;
	return paint * exp2(relief + PIGMENT_TEMPERATURE * temperature);
}

vec4 quadrant_brush(vec2 uv, vec2 texel, float device_depth, vec2 slope, float coverage, inout float haze) {
	vec4 stroke = UNTEXTURED_PIGMENT;
	bool marks = coverage > 0.0 && (p.broken > 0.0 || p.relief > 0.0);
	if (device_depth > 0.0 && !marks) return stroke;
	vec4 surface = beam.world_from_clip * vec4(uv * 2.0 - 1.0, device_depth, 1.0);
	if (device_depth == 0.0) {
		vec3 ray = sky_direction(surface);
		float ray_length = length(ray);
		vec3 direction = ray / ray_length;
		haze = 1.0 - smoothstep(QUADRANT_SKY_HAZE_ELEVATION.x, QUADRANT_SKY_HAZE_ELEVATION.y, abs(direction.y));
		if (marks) stroke = mix(UNTEXTURED_PIGMENT, sky_brush(direction, texel, brush_rotation(), ray_length), QUADRANT_SKY_PIGMENT_LOAD);
	} else if (marks) stroke = surface_brush(surface, texel, slope, brush_rotation());
	return stroke;
}

float sky_tone_gain(float value, float centre_value, float neighbour_value, float surface_confidence) {
	// Neighbouring taps must support the centre so individual stochastic rays cannot emboss the glaze.
	float support = neighbour_value - value;
	float detail = clamp(centre_value - value, min(support, 0.0), max(support, 0.0));
	float relative_tone = detail / max(value, SKY_TONE_FLOOR);
	float recovery = clamp(relative_tone, -SKY_TONE_LIMIT, SKY_TONE_LIMIT);
	return 1.0 + SKY_TONE_RECOVERY * p.fusion * surface_confidence * recovery;
}

vec3 paint_quadrants(ivec2 px, vec2 uv, vec2 texel, float device_depth, float depth, vec2 slope, vec3 source,
		float edge, float neighbour_value, int radius, inout float form_value, inout float haze, inout float mask) {
	vec4 confidence = quadrant_confidence(px, radius, device_depth, depth, slope);
	float coverage = max(max(confidence.x, confidence.y), max(confidence.z, confidence.w));
	float continuous_surface = min(min(confidence.x, confidence.y), min(confidence.z, confidence.w));
	bool sky = device_depth == 0.0 && radius > 0;
	float finish = spatial_finish(device_depth);
	float source_value = dot(source, LUMA);
	float shade = 1.0 - smoothstep(SPATIAL_SHADOW_RANGE.x, SPATIAL_SHADOW_RANGE.y, source_value);
	float soft_edges = continuous_surface * (sky ? p.poster * SKY_QUADRANT_SOFTNESS : finish * shade * SPATIAL_SOFT_EDGE_WEIGHT);
	float plane_contrast;
	vec3 body = kuwahara(px, radius, source, confidence, coverage, soft_edges, p.form_keep > 0.0 || finish > 0.0, form_value, plane_contrast);
	if (sky) body = mix(source, body, SKY_QUADRANT_FUSION);
	float value = dot(body, LUMA);
	float isolated_light = smoothstep(SPATIAL_GLINT_RANGE.x, SPATIAL_GLINT_RANGE.y, source_value - value);
	float glint = isolated_light * smoothstep(SPATIAL_GLINT_LIT_RANGE.x, SPATIAL_GLINT_LIT_RANGE.y, source_value);
	mask *= 1.0 - glint * finish * p.glare * SPATIAL_GLINT_KEEP;
	float outline = mix(edge, min(edge, plane_contrast), finish * continuous_surface * SPATIAL_BROAD_OUTLINE_WEIGHT);
	vec4 stroke = quadrant_brush(uv, texel, device_depth, slope, coverage, haze);
	SpatialGlaze glaze = spatial_glaze(value, plane_contrast, depth, finish);
	if (sky) glaze.firmness = mix(glaze.firmness, SKY_BAND_FIRMNESS, p.poster * continuous_surface);
	vec3 paint = glaze_quadrants(body, outline, coverage, stroke, glaze);
	if (sky) paint *= sky_tone_gain(value, source_value, neighbour_value, continuous_surface);
	if (p.weave > 0.0) {
		float tile_size = p.tile_size / (REFERENCE_HEIGHT * texel.y);
		paint *= exp2(canvas_thread(vec2(px) / tile_size, tile_size) * coverage);
	}
	return paint;
}

vec3 paint_directional(vec3 paint, float edge, ivec2 px, float scale) {
	float tone_step = log2(1.0 + max(0.0001, dot(paint, LUMA))) * p.levels;
	paint = lay_pigment(paint, edge, floor(tone_step + 0.5) / p.levels);
	return finish.anchor_texture > 0.0 ? paint : surface_marks(paint, vec2(px), scale);
}

vec3 storm_light(vec3 color, vec2 uv, vec2 pixel, float depth) {
	vec2 flash = unpackHalf2x16(p.strike_depth_shadow);
	if (flash.y > 0.0 && depth < 160.0) {
		vec3 start = vec3((uv * 2.0 - 1.0) * depth, depth);
		vec3 to_light = vec3(unpackHalf2x16(p.strike_xy), flash.x) - start;
		vec3 stride = to_light / max(length(to_light), 0.01) * 0.28;
		for (int i = 1; i <= 7; ++i) {
			vec3 ray = start + float(i) * stride;
			if (ray.z <= 0.01) break;
			vec2 hit = 0.5 + 0.5 * ray.xy / ray.z;
			if (any(lessThan(hit, vec2(0))) || any(greaterThan(hit, vec2(1)))) break;
			float gap = ray.z - distance_at(hit);
			if (gap > 0.045 && gap < 0.55) { color *= 1.0 - 0.72 * flash.y; break; }
		}
	}
	vec2 vision = unpackHalf2x16(p.bleach_wave);
	if (vision.y > 0.0) {
		float phase = mod(vision.y - 1.0, 2.0);
		vec2 radial = (uv - 0.5) * vec2(pixel.y / pixel.x, 1.0);
		float band = 1.0 - smoothstep(0.0, 0.085, abs(length(radial) - phase * 1.2));
		vec2 shift = radial / max(length(radial), 0.001) * pixel * band * (1.5 + 0.1875 * floor(vision.y / 2.0));
		if (band > 0.0) {
			vec3 bent = textureLod(scene, uv + shift, 0.0).rgb;
			bent.b = textureLod(scene, uv + 1.15 * shift, 0.0).b;
			color = max(vec3(0.0), color + bent - textureLod(scene, uv, 0.0).rgb);
		}
	}
	float dark = vision.x * (1.0 - smoothstep(0.08, 1.2, dot(color,LUMA)));
	return color * mix(vec3(1), vec3(0.13,0.24,0.31), dark);
}

vec3 prism_streak(vec2 uv) {
	if (beam.pupil.w <= 0.0) return vec3(0.0);
	vec2 grid = ceil(vec2(imageSize(destination))/8.0);
	vec2 size = vec2(textureSize(offshore_star,0));
	vec2 point = uv*grid - floor(beam.pupil.xy*grid) + size*0.5;
	if (any(lessThan(point,vec2(1))) || any(greaterThan(point,size-1.0))) return vec3(0.0);
	vec2 local = point/size;
	vec2 dispersion = (point-size*0.5)*0.018/size;
	return 0.25 * vec3(textureLod(offshore_star,local+dispersion,0).r,
		textureLod(offshore_star,local,0).r,textureLod(offshore_star,local-dispersion,0).r);
}

float pupil_recovery() {
	if (beam.pupil.w == 0.0) return 0.0;
	vec2 exposure = texelFetch(offshore_star,ivec2(0),0).rg;
	return exposure.x*(1.0-smoothstep(0.0,0.4,beam.motion.y-exposure.y));
}

vec3 adapted_beacon(vec3 color, float exposure) {
	float shadows = 1.0-smoothstep(0.04,0.65,dot(color,LUMA));
	return color*(1.0-0.28*shadows*exposure);
}

float lantern_signal(ivec2 size, vec2 uv) {
	if (beam.signal.w <= 0.0) return 0.0;
	const float REFERENCE_HEIGHT = 1080.0;
	const float CORE_RADIUS = 1.2;
	const float HALO_RADIUS = 5.8;
	const float SIGNAL_RADIUS = 32.0;
	vec2 delta = (uv - beam.signal.xy) * vec2(size) / max(1.0, float(size.y) / REFERENCE_HEIGHT);
	float radius2 = dot(delta, delta);
	if (radius2 >= SIGNAL_RADIUS * SIGNAL_RADIUS) return 0.0;
	ivec2 center = ivec2(beam.signal.xy * vec2(size));
	if (texelFetch(depth_buffer, center, 0).r > beam.signal.z) return 0.0;
	float core = exp2(-radius2 / (CORE_RADIUS * CORE_RADIUS));
	float halo = 0.09 * exp2(-radius2 / (HALO_RADIUS * HALO_RADIUS));
	vec2 streak = delta / vec2(12.0, 1.0);
	float gleam = 0.025 * exp2(-dot(streak, streak));
	float transmission = beacon_transmittance(distance(beam.eye.xyz, beam.lens.xyz), beam.axis.w);
	return (core + halo + gleam) * transmission * beam.signal.w;
}

vec3 beacon_glow(ivec2 size, vec2 uv) {
	if (beam.lens.w < 1.0) return vec3(0.0);
	return beam.radiance.rgb * (prism_streak(uv) + vec3(lantern_signal(size, uv)));
}

vec3 preserve_paint_form(vec3 paint, float form_value) {
	paint = max(paint, vec3(0.0));
	if (p.form_keep == 0.0) return paint;
	float ratio = form_value / max(dot(paint, LUMA), 0.0001);
	return paint * mix(1.0, clamp(ratio, 0.33, 3.0), p.form_keep);
}

vec3 spatial_air(vec3 paint, float depth, float finish) {
	float air = finish * smoothstep(SPATIAL_AIR_DEPTH.x, SPATIAL_AIR_DEPTH.y, depth);
	float value = dot(paint, LUMA);
	float shadow = 1.0 - smoothstep(SPATIAL_SHADOW_RANGE.x, SPATIAL_SHADOW_RANGE.y, value);
	float light = smoothstep(SPATIAL_LIT_RANGE.x, SPATIAL_LIT_RANGE.y, value);
	return paint * (1.0 - light * air * SPATIAL_HIGHLIGHT_SOFTENING) + SPATIAL_SHADOW_LIFT * shadow * air;
}

vec3 blend_pigment(vec3 original, float source_value, vec3 paint, float haze, float mask) {
	mask *= 1.0 - p.haze_keep * haze;
	mask *= 1.0 - p.glare * smoothstep(0.75, 2.2, source_value);
	return original + mask * (paint * paint - original);
}

vec3 paint_pixel(ivec2 px, ivec2 size, vec2 uv, vec2 texel, float device_depth, float depth, float mask,
		int brush, float reference_radius, vec3 original, vec3 source, vec2 slope, DepthNeighbours neighbours) {
	float scale = float(size.y)/REFERENCE_HEIGHT;
	vec2 radius = texel * reference_radius * scale;
	bool painted_sky = brush == SURFACE_PIGMENT_BRUSH && device_depth == 0.0;
	float neighbour_value = 0.0;
	vec2 grad = vec2(0.0);
	if (brush < 0 || device_depth == 0.0 || p.outline > 0.0)
		grad = local_gradient(uv, texel * max(1.0, scale * min(3.0, reference_radius * 0.4)), neighbour_value);
	float edge = length(grad);
	float haze = painted_sky ? 0.0 : smoothstep(p.haze_reach*0.4,p.haze_reach,depth);
	vec3 paint;
	float form_value=dot(source,LUMA);
	if (brush >= 0) paint = paint_quadrants(px, uv, texel, device_depth, depth, slope, source, edge, neighbour_value, brush, form_value, haze, mask);
	else if (painted_sky) {
		paint = gather_cloud_paint(uv, radius * CLOUD_STROKE_RADIUS_FACTOR, source);
		form_value = dot(paint, LUMA);
		paint = paint_surface(paint, edge, uv, texel, device_depth, slope);
	} else {
		paint = gather_paint(uv,brush_axes(grad),radius,source,depth);
		if (brush == SURFACE_PIGMENT_BRUSH) paint = paint_surface(paint, edge, uv, texel, device_depth, slope);
		else paint = paint_directional(paint,edge,px,scale);
	}
	if (finish.anchor_texture > 0.0) paint = anchored_finish_marks(paint, px, size, device_depth, neighbours);
	paint = preserve_paint_form(paint, form_value);
	float air_finish = spatial_finish(device_depth);
	if (air_finish > 0.0) paint = spatial_air(paint, depth, air_finish);
	return blend_pigment(original, dot(source, LUMA), paint, haze, mask);
}

bool uses_depth_slope(float device_depth) {
	if (p.brush == SURFACE_PIGMENT_BRUSH) return device_depth > 0.0;
	return p.brush >= 0.0 && (p.depth_guard > 0.0 || (device_depth > 0.0 && (p.broken > 0.0 || p.relief > 0.0)));
}

vec4 paint_depth_brush(ivec2 px, ivec2 size, vec2 uv, vec2 texel, float device_depth, float depth, float mask) {
	vec4 original = texelFetch(scene, px, 0);
	vec3 source = sqrt(max(original.rgb, vec3(0.0)));
	bool needs_slope = uses_depth_slope(device_depth);
	bool has_neighbours = needs_slope || (finish.anchor_texture > 0.0 && device_depth > FINISH_SKY_DEPTH);
	DepthNeighbours neighbours = has_neighbours ? depth_neighbours(px, size - 1) : DepthNeighbours(vec2(0.0), vec2(0.0));
	vec2 slope = needs_slope ? depth_slope(neighbours, device_depth) : vec2(0.0);
	float coarse_weight = 1.0;
	vec3 paint = original.rgb;
	if (finish.fine_end > 0.0 && device_depth > 0.0 && depth < finish.fine_end) {
		paint = paint_pixel(px, size, uv, texel, device_depth, depth, mask,
			int(finish.fine_radius), finish.fine_reference_radius, original.rgb, source, slope, neighbours);
		coarse_weight = smoothstep(finish.fine_start, finish.fine_end, depth);
	}
	if (coarse_weight > 0.0) {
		vec3 coarse = paint_pixel(px, size, uv, texel, device_depth, depth, mask, int(p.brush), p.radius, original.rgb, source, slope, neighbours);
		paint = coarse_weight < 1.0 ? paint + coarse_weight * (coarse - paint) : coarse;
	}
	return vec4(recover_highlight(px, size, device_depth, depth, original.rgb, paint, neighbours, has_neighbours), original.a);
}

void main() {
	ivec2 px = ivec2(gl_GlobalInvocationID.xy) + ivec2(0, p.band.x);
	ivec2 size = imageSize(destination);
	if (px.x >= size.x || px.y >= p.band.y) return;
	vec2 texel = 1.0/vec2(size);
	vec2 uv = (vec2(px)+0.5)*texel;
	float device_depth = texelFetch(depth_buffer,px,0).r;
	float depth = view_distance(device_depth);
	float progress = near_paint_progress(depth);
	float mask = p.strength * mix(progress, sqrt(progress), spatial_finish(device_depth));
	bool storm = (p.strike_depth_shadow | p.bleach_wave) != 0u;
	vec3 glow = beacon_glow(size, uv);
	float adaptation = pupil_recovery();
	bool painting = mask > 0.00001 && uv.x >= p.split;
	if (!painting && !storm && finish.night_adaptation <= 0.0 && adaptation <= 0.0 && all(lessThanEqual(glow, vec3(0)))) return;
	vec4 base;
	if (painting) base = paint_depth_brush(px,size,uv,texel,device_depth,depth,mask);
	else base = imageLoad(destination,px);
	vec3 color = adapted_beacon(mesopic_finish(base.rgb) + glow, adaptation);
	imageStore(destination,px,vec4(storm ? storm_light(color,uv,texel,depth) : color,base.a));
}
