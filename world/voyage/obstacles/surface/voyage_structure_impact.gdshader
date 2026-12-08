shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never, ambient_light_disabled, specular_disabled;

#include "res://game/voyage/boat/launch_spray_sheet.gdshaderinc"
#include "res://world/weather/spray_ray.gdshaderinc"

uniform vec2 impact_wind = vec2(0.0);
uniform vec2 impact_fade_m = vec2(185.0, 340.0);
uniform vec3 impact_sky_fill = vec3(0.31, 0.39, 0.43);
uniform sampler2D scene_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform sampler2D flip_density : repeat_disable, filter_linear;
uniform sampler2D flip_flow : repeat_disable, filter_linear;
uniform sampler2D flip_positive : repeat_disable, filter_linear;
uniform sampler2D flip_negative : repeat_disable, filter_linear;
uniform sampler2D spray_filaments : repeat_enable, filter_linear_mipmap;
uniform sampler2DArray cliff_spume_volume : repeat_disable, filter_linear_mipmap;

const float PART_MAIN = 0.0;
const float PART_FLANK = 1.0;
const float PART_SPUME = 2.0;

const vec2 FLIP_FRAME_GRID = vec2(8.0, 6.0);
const vec2 FLIP_ATLAS_TILES = vec2(16.0, 12.0);
const float FLIP_TILE_PIXELS = 192.0;
const float FLIP_LAST_FRAME = 47.0;
const float FLIP_FLOW_RANGE = 0.5;
const float FLIP_SILHOUETTE_ADVECTION = 0.65;
const float FLIP_WATERLINE_V = 0.965;

const float SPUME_FORMS = 3.0;
const float SPUME_FRAMES = 20.0;
const float SPUME_ROOT_V = 0.95;
const float SPUME_EXTINCTION = 2.15;

const vec2 SHOAL_HEIGHT_M = vec2(1.05, 3.65);
const vec2 SHOAL_WIDTH_M = vec2(2.35, 5.65);
const vec2 CLIFF_HEIGHT_M = vec2(1.35, 6.20);
const vec2 CLIFF_WIDTH_M = vec2(1.85, 5.10);
const float STORM_THROW_HEIGHT_M = 3.45;
const float STORM_THROW_WIDTH_M = 2.15;
const vec2 SPUME_SIZE_M = vec2(3.6, 10.4);
const vec2 DROP_RADIUS_M = vec2(0.024, 0.092);
const vec2 DROP_VISIBILITY_M = vec2(38.0, 78.0);
const vec2 FILAMENT_RANGE_M = vec2(14.0, 44.0);
const vec2 FLOW_LOD_RANGE_M = vec2(75.0, 175.0);
const vec2 WETLINE_FEATHER_M = vec2(-0.08, 0.24);
const vec2 SOFT_DEPTH_M = vec2(0.28, 0.68);
const float MINIMUM_COVERAGE = 0.005;
const float WIND_TRANSPORT = 0.115;

const vec2 FILAMENT_TILES_PER_M = vec2(1.45, 0.48);
const vec4 FILAMENT_CENTER = vec4(0.34, 0.17, 0.5, 0.5);
const vec3 WET_CORE_TINT = vec3(0.86, 0.94, 0.95);
const vec3 WET_CORE_TRANSMISSION = vec3(0.06, 0.30, 0.28);

varying flat vec4 spray_meta;
varying flat vec4 spray_shape;
varying flat mat3 axes_in_view;
varying vec2 spray_clearance_dist;
varying vec4 positive_scatter;
varying vec3 negative_scatter;

float hash_val(float value) {
	return fract(sin(value * 53.719 + 7.34) * 17231.419);
}

vec3 outward_wind(vec3 outward) {
	vec3 wind = vec3(impact_wind.x, 0.0, impact_wind.y);
	return wind - outward * min(dot(wind, outward), 0.0);
}

vec3 conformal_right(vec3 shore_right, vec3 outward, vec3 to_eye, float billboarding) {
	vec3 horizontal_eye = normalize(vec3(to_eye.x, 0.0, to_eye.z) + vec3(0.0001, 0.0, 0.0));
	vec3 view_right = normalize(cross(vec3(0.0, 1.0, 0.0), horizontal_eye));
	if (dot(view_right, shore_right) < 0.0) view_right = -view_right;
	// Turn gently toward grazing side cameras so the splash reads as 3D volume instead of a flat card.
	float grazing = 1.0 - abs(dot(outward, horizontal_eye));
	return normalize(mix(shore_right, view_right, billboarding * smoothstep(0.15, 0.85, grazing)));
}

vec2 sheet_dimensions(float drive, float upright) {
	float storm = smoothstep(0.36, 0.94, drive);
	float width = mix(mix(SHOAL_WIDTH_M.x, SHOAL_WIDTH_M.y, drive),
		mix(CLIFF_WIDTH_M.x, CLIFF_WIDTH_M.y, drive), upright) + storm * STORM_THROW_WIDTH_M;
	float height = mix(mix(SHOAL_HEIGHT_M.x, SHOAL_HEIGHT_M.y, drive),
		mix(CLIFF_HEIGHT_M.x, CLIFF_HEIGHT_M.y, drive), upright) + storm * STORM_THROW_HEIGHT_M * mix(0.55, 1.0, upright);
	return vec2(width, height);
}

vec3 sheet_point(vec3 root, mat3 axes, vec3 to_eye, vec3 local, float life, float drive,
		float seed, float wave_delta, float upright, float duration_s, vec3 wind,
		bool flank, out vec2 size_m) {
	size_m = sheet_dimensions(drive, upright);
	float side = seed < 0.5 ? -1.0 : 1.0;
	if (flank) {
		size_m *= vec2(0.76, mix(0.64, 0.78, hash_val(seed * 23.1)));
	}
	float lip = pow(local.y, 1.25);
	float storm = smoothstep(0.36, 0.94, drive);
	float crown_lag = storm * 0.10 * (local.x * side + 0.5);
	float rise = smoothstep(0.0, 0.22 + crown_lag, life) * (1.0 - smoothstep(0.54 + crown_lag, 1.0, life));
	float drift = life * life;
	float age_s = life * duration_s;
	float wing_arch = 1.0 - 4.0 * local.x * local.x;
	float seaward_pitch = mix(0.36, 0.18, upright);
	float throw_m = lip * (seaward_pitch + 0.42 * drift) * size_m.y + lip * wing_arch * size_m.x * 0.14;
	// Follow rising storm crests during launch so surging waves never clip their own splash root.
	float base = mix(clamp(wave_delta, -0.35, 1.35), clamp(wave_delta * 0.32, -0.25, 0.45), smoothstep(0.28, 0.78, life));
	float rake = (seed - 0.5) * size_m.y * storm * lip * 0.26;
	vec3 right = conformal_right(axes[0], axes[2], to_eye, flank ? 0.34 : 0.42);
	vec3 offset = vec3(0.0);
	if (flank) {
		float flank_shift = side * size_m.x * mix(0.42, 0.62, hash_val(seed * 14.7));
		offset = axes[0] * flank_shift + axes[2] * (0.28 * size_m.x * 0.25);
		right = normalize(right + axes[2] * (side * 0.32));
	}
	return root + offset
		+ right * (local.x * size_m.x * mix(0.72, 1.18, lip) + rake)
		+ axes[1] * (local.y * size_m.y * rise + (1.0 - local.y) * base)
		+ axes[2] * throw_m
		+ wind * (WIND_TRANSPORT * age_s * life * lip);
}

vec3 spume_point(vec3 root, mat3 axes, vec3 to_eye, vec3 local, float life, float drive,
		float seed, float wave_delta, float spume, float duration_s, vec3 wind) {
	float size = mix(SPUME_SIZE_M.x, SPUME_SIZE_M.y, drive) * mix(0.76, 1.12, spume) * mix(0.90, 1.10, hash_val(seed * 19.3));
	float tip = clamp(local.y, 0.0, 1.0);
	vec3 right = conformal_right(axes[0], axes[2], to_eye, 0.54);
	float dome = 0.20 * size * (1.0 - 4.0 * local.x * local.x) * sin(tip * PI);
	float age_s = life * duration_s;
	float wind_drag = age_s - 0.80 * (1.0 - exp(-age_s / 0.80));
	vec3 air = wind * min(1.0, 22.0 / max(length(wind), 0.01));
	float lift = smoothstep(0.02, 0.42, life);
	float base = clamp(wave_delta, -0.25, 1.25) * (1.0 - 0.55 * life);
	return root
		+ right * (local.x * size * mix(0.78, 1.14, tip))
		+ axes[1] * (base + local.y * size * mix(0.46, 1.0, lift))
		+ axes[2] * (dome + tip * size * (0.12 + 0.14 * smoothstep(0.08, 0.72, life)))
		+ air * (tip * (0.14 + 0.16 * life) * wind_drag);
}

vec3 drop_point(vec3 root, mat3 axes, float part, float life, float drive, float seed, vec3 wind,
		out vec3 velocity, out float radius, out float opacity) {
	float bead = hash_val(part + seed * 11.713);
	float turn = hash_val(part * 1.822 + seed * 18.013) * 2.0 - 1.0;
	float lag = mix(0.08, 0.28, hash_val(bead + part * 0.37));
	float flight = mix(0.52, 0.82, bead);
	float travel = clamp((life - lag) / flight, 0.0, 1.0);
	float rise = mix(0.55, 4.85, drive) * mix(0.46, 1.05, bead);
	vec3 spread = axes[0] * turn * mix(0.95, 3.65, drive) + axes[2] * mix(0.70, 4.35, bead) * mix(0.45, 1.0, drive);
	vec3 drift = wind * (WIND_TRANSPORT * travel * travel * mix(0.65, 1.35, bead));
	velocity = spread + axes[1] * (4.0 * rise * (1.0 - 2.0 * travel)) + drift;
	radius = mix(DROP_RADIUS_M.x, DROP_RADIUS_M.y, drive) * mix(0.52, 1.32, bead);
	opacity = smoothstep(0.0, 0.10, travel) * (1.0 - smoothstep(0.64, 1.0, travel));
	return root + 0.18 * turn * axes[0] + spread * travel + drift + axes[1] * (4.0 * rise * travel * (1.0 - travel));
}

vec3 project_drop(vec3 point, vec3 velocity, vec2 quad, float radius, mat4 view, mat4 projection,
		float viewport_height, inout float opacity) {
	vec3 view_point = (view * vec4(point, 1.0)).xyz;
	vec2 direction = normalize((mat3(view) * velocity).xy + vec2(0.0003, 0.0007));
	vec2 across = vec2(direction.y, -direction.x);
	float travel_stretch = 1.35 + 0.11 * length(velocity);
	float pixel_m = 2.0 * abs((projection * vec4(view_point, 1.0)).w)
		/ (abs(projection[1][1]) * viewport_height);
	float drawn = max(radius, 0.78 * pixel_m);
	opacity *= pow(radius / drawn, 2.0);
	return view_point + vec3(drawn * (quad.x * across + travel_stretch * quad.y * direction), 0.0);
}

void vertex() {
	vec4 phase = INSTANCE_CUSTOM;
	vec3 root = MODEL_MATRIX[3].xyz;
	float upright = clamp(length(MODEL_MATRIX[0].xyz) - 1.0, 0.0, 1.0);
	float duration_s = max(0.5, length(MODEL_MATRIX[1].xyz));
	float spume = clamp(length(MODEL_MATRIX[2].xyz) - 1.0, 0.0, 1.0);
	mat3 axes = mat3(normalize(MODEL_MATRIX[0].xyz), normalize(MODEL_MATRIX[1].xyz), normalize(MODEL_MATRIX[2].xyz));
	vec3 wind = outward_wind(axes[2]);
	vec3 to_eye = INV_VIEW_MATRIX[3].xyz - root;
	float distance_m = length(to_eye);
	float fade = 1.0 - smoothstep(impact_fade_m.x, impact_fade_m.y, distance_m);

	float part = UV2.x;
	float life = phase.x;
	float opacity = 0.0;
	float clearance = 0.0;
	vec2 size_m = vec2(1.0);
	axes_in_view = mat3(VIEW_MATRIX) * axes;

	if (part < 0.5) {
		vec3 point = sheet_point(root, axes, to_eye, VERTEX, life, phase.y, phase.z, phase.w,
			upright, duration_s, wind, false, size_m);
		opacity = fade * mix(0.72, 0.98, phase.y) * smoothstep(0.008, 0.11, life)
			* (1.0 - smoothstep(0.58, 0.99, life));
		clearance = point.y - (root.y + phase.w);
		VERTEX = (VIEW_MATRIX * vec4(point, 1.0)).xyz;
	} else if (part < 1.5) {
		float lag = mix(0.06, 0.13, hash_val(phase.z * 7.7));
		life = clamp((phase.x - lag) / (1.0 - lag), 0.0, 1.0);
		float active = step(0.22, phase.y) * step(0.001, life) * step(life, 0.999);
		vec3 point = active > 0.5
			? sheet_point(root, axes, to_eye, VERTEX, life, phase.y, fract(phase.z + 0.37), phase.w,
				upright, duration_s, wind, true, size_m)
			: root;
		opacity = active * fade * mix(0.58, 0.88, phase.y) * smoothstep(0.01, 0.14, life)
			* (1.0 - smoothstep(0.54, 0.98, life));
		clearance = point.y - (root.y + phase.w);
		VERTEX = (VIEW_MATRIX * vec4(point, 1.0)).xyz;
	} else if (part < 2.5) {
		life = clamp((phase.x - 0.04) / 0.96, 0.0, 1.0);
		float active = step(0.04, spume) * step(0.001, life) * step(life, 0.999);
		vec3 point = active > 0.5
			? spume_point(root, axes, to_eye, VERTEX, life, phase.y, phase.z, phase.w,
				spume, duration_s, wind)
			: root;
		opacity = active * fade * spume * smoothstep(0.02, 0.24, life)
			* (1.0 - smoothstep(0.56, 1.0, life));
		clearance = point.y - (root.y + phase.w);
		VERTEX = (VIEW_MATRIX * vec4(point, 1.0)).xyz;
	} else {
		float drop_fade = 1.0 - smoothstep(DROP_VISIBILITY_M.x, DROP_VISIBILITY_M.y, distance_m);
		if (drop_fade <= 0.001) {
			VERTEX = (VIEW_MATRIX * vec4(root, 1.0)).xyz;
		} else {
			vec3 velocity;
			float radius;
			vec3 point = drop_point(root, axes, part, phase.x, phase.y, phase.z, wind, velocity, radius, opacity);
			opacity *= fade * drop_fade;
			clearance = point.y - (root.y + phase.w);
			VERTEX = project_drop(point, velocity, VERTEX.xy - vec2(0.0, 0.5), radius,
				VIEW_MATRIX, PROJECTION_MATRIX, VIEWPORT_SIZE.y, opacity);
		}
	}
	spray_meta = vec4(part, opacity, life, phase.z);
	spray_shape = vec4(phase.y, upright, size_m.x, size_m.y);
	spray_clearance_dist = vec2(clearance, distance_m);
	NORMAL = axes_in_view[2];
}

vec2 flip_tile_uv(float frame, vec2 uv, float variant) {
	vec2 tile = vec2(mod(frame, FLIP_FRAME_GRID.x), floor(frame / FLIP_FRAME_GRID.x));
	tile += FLIP_FRAME_GRID * vec2(mod(variant, 2.0), floor(variant * 0.5));
	float inset = 0.5 / FLIP_TILE_PIXELS;
	return (tile + clamp(uv, vec2(inset), vec2(1.0 - inset))) / FLIP_ATLAS_TILES;
}

struct FlipSample {
	float density;
	vec3 positive;
	vec3 negative;
	vec2 flow;
};

FlipSample sample_flip_column(vec2 uv, float life, float variant, float mirror, float flow_lod) {
	vec2 sample_uv = vec2(mirror > 0.5 ? 1.0 - uv.x : uv.x, uv.y);
	float frame = clamp(life, 0.0, 1.0) * FLIP_LAST_FRAME;
	float first = floor(frame);
	float next = min(first + 1.0, FLIP_LAST_FRAME);
	float blend = fract(frame);
	vec2 a_flow = vec2(0.0), b_flow = vec2(0.0);
	if (flow_lod > 0.01) {
		a_flow = (texture(flip_flow, flip_tile_uv(first, sample_uv, variant)).rg - 0.5) * FLIP_FLOW_RANGE;
		b_flow = (texture(flip_flow, flip_tile_uv(next, sample_uv, variant)).rg - 0.5) * FLIP_FLOW_RANGE;
	}
	float travel = flow_lod * FLIP_SILHOUETTE_ADVECTION;
	vec2 uv_a = flip_tile_uv(first, sample_uv - blend * a_flow * travel, variant);
	vec2 uv_b = flip_tile_uv(next, sample_uv + (1.0 - blend) * b_flow * travel, variant);
	float da = texture(flip_density, uv_a).r;
	float db = texture(flip_density, uv_b).r;
	vec2 w = vec2((1.0 - blend) * da, blend * db);
	float density = w.x + w.y;
	w /= max(density, 0.0001);
	vec3 pos = texture(flip_positive, uv_a).rgb * w.x + texture(flip_positive, uv_b).rgb * w.y;
	vec3 neg = texture(flip_negative, uv_a).rgb * w.x + texture(flip_negative, uv_b).rgb * w.y;
	if (mirror > 0.5) {
		float tmp = pos.x;
		pos.x = neg.x;
		neg.x = tmp;
	}
	vec2 flux = mix(a_flow, b_flow, blend);
	return FlipSample(density, pos, neg, flux);
}

vec3 sample_filaments_detail(vec2 uv, vec2 flow, vec2 size_m, float density, float life, float seed, float distance_m) {
	float near_w = 1.0 - smoothstep(FILAMENT_RANGE_M.x, FILAMENT_RANGE_M.y, distance_m);
	if (near_w <= 0.001 || density <= MINIMUM_COVERAGE) return vec3(1.0, 0.0, 0.0);
	float root_w = smoothstep(0.04, 0.18, FLIP_WATERLINE_V - uv.y);
	float gain = near_w * root_w;
	if (gain <= 0.001) return vec3(1.0, 0.0, 0.0);
	vec2 scale = size_m * FILAMENT_TILES_PER_M;
	vec2 phase = fract(vec2(life * 8.0) + vec2(0.0, 0.5));
	vec2 travel = flow * (scale * 2.8);
	vec2 domain = uv * scale + seed * vec2(0.81, 1.37);
	vec4 a = texture(spray_filaments, domain - phase.x * travel);
	vec4 b = texture(spray_filaments, domain + vec2(0.37, 0.61) - phase.y * travel);
	float blend = smoothstep(0.0, 1.0, 1.0 - abs(2.0 * phase.x - 1.0));
	vec2 w = vec2(blend, 1.0 - blend);
	vec4 fil = FILAMENT_CENTER + ((a - FILAMENT_CENTER) * w.x + (b - FILAMENT_CENTER) * w.y) * inversesqrt(dot(w, w));
	float fringe = 1.0 - smoothstep(0.14, 0.72, density);
	float tear = max(fringe, 0.68 * smoothstep(0.50, 0.92, life));
	float height = mix(fil.r, max(0.42 * fil.r, fil.g), 0.62 * tear);
	float thresh = mix(0.28, 0.68, (1.0 - density) * tear);
	float thread = smoothstep(thresh - 0.11, thresh + 0.11, height);
	float cov_scale = mix(1.0, mix(0.28, 1.26, thread), gain * tear);
	vec2 tilt = (fil.ba - 0.5) * (0.68 * gain * smoothstep(0.18, 0.82, density));
	return vec3(cov_scale, tilt);
}

float soft_depth_factor(vec2 screen_uv, float view_z, mat4 inv_proj, float span_m) {
	float raw = textureLod(scene_depth, screen_uv, 0.0).r;
	if (raw <= 0.00001) return 1.0;
	float scene_z = spray_unproject(screen_uv, raw, inv_proj).z;
	return smoothstep(0.0, span_m, view_z - scene_z);
}

vec3 foam_sky_fill(float aeration) {
	float skylight = dot(impact_sky_fill, vec3(0.2126, 0.7152, 0.0722));
	return mix(impact_sky_fill, vec3(skylight * 1.16), clamp(aeration, 0.0, 0.76));
}

void fragment() {
	float spray_part = spray_meta.x;
	float spray_opacity = spray_meta.y;
	float spray_life = spray_meta.z;
	float spray_seed = spray_meta.w;
	float spray_drive = spray_shape.x;
	float spray_upright = spray_shape.y;
	vec2 spray_size_m = spray_shape.zw;
	float water_clearance = spray_clearance_dist.x;
	float spray_distance = spray_clearance_dist.y;

	float waterline_alpha = smoothstep(WETLINE_FEATHER_M.x, WETLINE_FEATHER_M.y, water_clearance);
	float visible = spray_opacity * waterline_alpha;
	if (visible < MINIMUM_COVERAGE) discard;

	vec3 sky_up = mat3(VIEW_MATRIX) * vec3(0.0, 1.0, 0.0);
	float soft_span = spray_part > 1.5 && spray_part < 2.5 ? SOFT_DEPTH_M.y : SOFT_DEPTH_M.x;

	if (spray_part < 1.5) {
		float flow_lod = 1.0 - smoothstep(FLOW_LOD_RANGE_M.x, FLOW_LOD_RANGE_M.y, spray_distance);
		float variant = floor(fract(spray_seed * (spray_part > 0.5 ? 13.37 : 4.0)) * 4.0);
		float mirror = step(0.5, fract(spray_seed * 9.73 + spray_part * 0.5));
		float column_mix = smoothstep(0.14, 0.66, spray_upright);
		if (spray_part > 0.5) column_mix = mix(column_mix, 1.0, 0.35);

		FlipSample flip = sample_flip_column(UV, spray_life, variant, mirror, flow_lod);
		float coverage = flip.density;
		vec3 pos = flip.positive;
		vec3 neg = flip.negative;

		if (column_mix < 0.88) {
			float launch_var = step(0.5, fract(spray_seed * 3.17 + spray_part * 0.5));
			LaunchSpraySheet sheet = sample_launch_sheet(UV, spray_life, launch_var);
			float launch_cov = smoothstep(0.02, mix(0.82, 0.62, smoothstep(0.32, 0.88, spray_drive)), sheet.coverage);
			// Blend broad shoal surf fan silhouette with high-resolution FLIP froth density.
			float shoal_cov = max(launch_cov * mix(0.76, 1.15, flip.density), flip.density * 0.78);
			coverage = mix(shoal_cov, flip.density, column_mix);
			pos = mix(sheet.positive, flip.positive, mix(0.45, 1.0, column_mix));
			neg = mix(sheet.negative, flip.negative, mix(0.45, 1.0, column_mix));
		}

		vec3 fil = sample_filaments_detail(UV, flip.flow, spray_size_m, coverage, spray_life, spray_seed, spray_distance);
		coverage = clamp(coverage * fil.x, 0.0, 1.0);
		float root_release = smoothstep(0.66, 0.98, UV.y) * smoothstep(0.32, 0.76, spray_life);
		coverage *= 1.0 - 0.82 * root_release;
		float edge_fade = smoothstep(0.0, 0.045, min(min(UV.x, 1.0 - UV.x), UV.y));
		coverage *= edge_fade;

		ALPHA = visible * coverage * soft_depth_factor(SCREEN_UV, VERTEX.z, INV_PROJECTION_MATRIX, soft_span);
		if (ALPHA < MINIMUM_COVERAGE) discard;

		vec2 tilt = fil.yz;
		NORMAL = normalize(axes_in_view * vec3(tilt, sqrt(max(0.05, 1.0 - dot(tilt, tilt)))));
		float wet_core = smoothstep(0.36, 0.86, coverage) * (1.0 - smoothstep(28.0, 66.0, spray_distance));
		float collar = (1.0 - smoothstep(0.06, 0.90, water_clearance)) * smoothstep(0.16, 0.76, coverage);
		vec3 base_albedo = mix(vec3(0.82, 0.87, 0.89), vec3(0.96, 0.98, 0.99), coverage);
		base_albedo *= mix(vec3(1.0), WET_CORE_TINT, wet_core);
		ALBEDO = mix(base_albedo, vec3(0.54, 0.76, 0.77), 0.28 * collar);

		float aeration = mix(0.42, 0.68, coverage) * (1.0 - 0.42 * wet_core);
		float sky_lift = mix(0.46, 0.98, pos.y) * mix(0.86, 1.06, smoothstep(0.0, 0.55, 1.0 - UV.y));
		EMISSION = ALBEDO * foam_sky_fill(aeration) * sky_lift;
		positive_scatter = vec4(pos, wet_core);
		negative_scatter = neg;
	} else if (spray_part < 2.5) {
		vec2 suv = UV;
		bool mirror = fract(spray_seed * 9.71) < 0.5;
		if (mirror) suv.x = 1.0 - suv.x;
		float form = floor(fract(spray_seed * 3.13) * SPUME_FORMS);
		float frame = clamp(spray_life, 0.0, 1.0) * (SPUME_FRAMES - 1.0);
		float blend = fract(frame);
		float start = form * SPUME_FRAMES;
		float tip = clamp((SPUME_ROOT_V - suv.y) / SPUME_ROOT_V, 0.0, 1.0);
		vec2 flow = vec2((suv.x - 0.5) * 0.04, -0.075 * (1.0 - smoothstep(0.10, 0.54, spray_life))) * tip;
		vec4 a = texture(cliff_spume_volume, vec3(suv - blend * flow, start + floor(frame)));
		vec4 b = texture(cliff_spume_volume, vec3(suv + (1.0 - blend) * flow, start + min(floor(frame) + 1.0, SPUME_FRAMES - 1.0)));
		float thickness = mix(a.r, b.r, blend);
		if (thickness <= 0.004) discard;
		vec3 vol = mix(a.gba, b.gba, b.r * blend / max(thickness, 0.0001));
		if (mirror) vol.x = 1.0 - vol.x;

		float root_fade = 1.0 - smoothstep(0.82, 0.98, UV.y);
		float alpha = (1.0 - exp(-SPUME_EXTINCTION * thickness * visible)) * root_fade;
		ALPHA = alpha * soft_depth_factor(SCREEN_UV, VERTEX.z, INV_PROJECTION_MATRIX, soft_span);
		if (ALPHA < MINIMUM_COVERAGE) discard;

		vec2 slope = (2.0 * vol.xy - 1.0) * 0.80;
		NORMAL = normalize(axes_in_view * vec3(slope, sqrt(max(0.02, 1.0 - dot(slope, slope)))));
		float open = vol.z;
		float core = smoothstep(0.14, 0.82, thickness) * (1.0 - open);
		ALBEDO = mix(vec3(0.96, 0.98, 0.99), vec3(0.64, 0.77, 0.80), core);
		float hemi = mix(0.68, 1.10, 0.5 + 0.5 * dot(NORMAL, sky_up));
		EMISSION = ALBEDO * foam_sky_fill(0.36 + 0.28 * open) * mix(0.38, 1.06, open) * hemi;
		positive_scatter = vec4(open, thickness, 0.0, 0.0);
		negative_scatter = vec3(0.0);
	} else {
		vec2 ellipse = UV * 2.0 - 1.0;
		float coverage = 1.0 - smoothstep(0.12, 1.0, dot(ellipse, ellipse));
		ALPHA = visible * coverage;
		if (ALPHA < MINIMUM_COVERAGE) discard;
		ALBEDO = vec3(0.90, 0.95, 0.97);
		EMISSION = ALBEDO * foam_sky_fill(0.52) * 0.82;
		positive_scatter = vec4(0.68, 0.84, 0.72, 0.65);
		negative_scatter = vec3(0.52, 0.42, 0.48);
	}
}

void light() {
	float spray_part = spray_meta.x;
	if (spray_part > 1.5 && spray_part < 2.5) {
		float open = positive_scatter.x;
		float density = positive_scatter.y;
		float wrap = clamp((dot(NORMAL, LIGHT) + 0.55) / 1.55, 0.0, 1.0);
		float transmittance = exp(-1.55 * density);
		float core = mix(0.24, 0.94, wrap) * mix(0.46, 1.08, open);
		float back = max(0.0, -dot(VIEW, LIGHT));
		float back2 = back * back;
		float forward = (0.20 * back2 + 0.56 * back2 * back2) * mix(0.30, 1.08, open) * mix(0.30, 1.0, transmittance);
		vec3 tint = mix(vec3(0.90, 0.96, 1.02), vec3(1.0), wrap * open);
		DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * min(tint * core + vec3(forward), vec3(1.48)) / PI;
	} else {
		vec3 direction = transpose(axes_in_view) * LIGHT;
		vec3 response = mix(negative_scatter, positive_scatter.xyz, step(vec3(0.0), direction));
		float scatter = dot(direction * direction, response);
		float back = max(0.0, -dot(VIEW, LIGHT));
		float back2 = back * back;
		float transmission = (0.24 * back2 + 0.54 * back2 * back2 * back) * (1.0 - 0.60 * ALPHA);
		vec3 shading = vec3(min(1.52, scatter + 0.62 * transmission));
		float wet = positive_scatter.w;
		if (wet > 0.01) {
			vec3 facing = dot(NORMAL, VIEW) < 0.0 ? -NORMAL : NORMAL;
			vec3 half_sum = VIEW + LIGHT;
			vec3 halfway = half_sum * inversesqrt(max(dot(half_sum, half_sum), 0.00001));
			float grazing = 1.0 - clamp(dot(facing, VIEW), 0.0, 1.0);
			float refl = mix(0.12, 0.76, pow(grazing, 5.0));
			float glint = pow(max(0.0, dot(facing, halfway)), mix(44.0, 118.0, wet))
				* refl * smoothstep(0.0, 0.14, dot(LIGHT, facing));
			shading += wet * (vec3(glint) + WET_CORE_TRANSMISSION * transmission);
		}
		DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * shading / PI;
	}
}
