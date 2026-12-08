shader_type spatial;
#define MODEL_PAINT_OPTICAL
render_mode cull_back, depth_draw_never;
#include "res://world/weather/wind/airflow.gdshaderinc"
#include "res://world/weather/wind/ribbon_weather.gdshaderinc"

uniform sampler2D streams_map : repeat_enable, filter_linear_mipmap;
uniform sampler2D veil_map : repeat_enable, filter_linear_mipmap;
uniform sampler2D opaque_depth : hint_depth_texture, repeat_disable, filter_nearest;

uniform float wind_seconds = 0.0;
uniform float fall_metres = 2.0;
uniform float runoff_volume : hint_range(0.0, 1.0) = 0.0;
uniform float drain_fraction : hint_range(0.0, 1.0) = 0.0;
uniform vec3 runoff_sky_fill = vec3(0.28, 0.36, 0.42);
uniform vec3 keep_out_center = vec3(0.0);
uniform float keep_out_radius = 0.0;
uniform float wall_clearance_m = 0.08;

const float MIN_ALPHA = 0.003;
const float SOFT_DEPTH_M = 0.22;
const vec2 IMPACT_MIST_RANGE_M = vec2(0.02, 0.52);
const vec2 NEAR_CAMERA_RANGE_M = vec2(0.24, 0.90);
const vec2 FAR_FADE_RANGE_M = vec2(120.0, 200.0);
const vec2 DETAIL_PIXEL_RANGE_M = vec2(0.007, 0.052);
const float SLOPE_STRENGTH = 1.12;
const vec3 CLEAR_WATER_ALBEDO = vec3(0.14, 0.21, 0.28);
const vec3 MIST_VEIL_ALBEDO = vec3(0.50, 0.58, 0.65);

varying vec3 tube_tangent_view;
varying vec3 tube_flow_view;
varying vec3 tube_normal_view;
varying vec4 stream_info;
varying vec4 wind_info;
varying vec4 optical_state;
varying vec2 specular_state;

float smooth_max(float a, float b, float k) {
	float h = clamp(0.5 + 0.5 * (b - a) / max(k, 0.0001), 0.0, 1.0);
	return mix(a, b, h) + k * h * (1.0 - h);
}

vec3 stream_local_position(vec3 rest_lip, vec2 out_xz, vec2 wind_xz, float drop, float stream_fall, float seed, float width_norm) {
	float clamped = clamp(drop, 0.0, 1.0);
	float fall = stream_fall * clamped;
	float sweep = fall * (0.16 + 0.84 * clamped);
	float v_out = dot(wind_xz, out_xz);
	vec2 v_tan = wind_xz - out_xz * v_out;
	float tan_speed = length(v_tan);
	vec2 tan_dir = tan_speed > 0.001 ? v_tan / tan_speed : vec2(0.0);
	float wind_speed = length(wind_xz);

	// Thinner trickles bend slightly more in gusts than heavy primary pouring spouts.
	float inertia = mix(1.18, 0.86, width_norm);
	float out_push = (v_out >= 0.0
		? min(0.46, v_out * 0.0175)
		: max(-0.14, v_out * 0.0085)) * sweep * inertia;
	float tan_boost = 1.0 + 0.34 * smoothstep(0.0, 14.0, -v_out);
	float tan_push = min(0.36, tan_speed * 0.014 * tan_boost) * sweep * inertia;

	// Independent per-stream gust sway breaks any sense of a shared rigid sheet.
	float phase = seed * TAU;
	float sway_amp = min(0.095, wind_speed * 0.0042) * fall * smoothstep(0.0, 0.34, clamped);
	float sway_out = sin(phase + clamped * 3.1 - wind_seconds * (2.6 + 0.9 * seed)) * sway_amp;
	float sway_tan = cos(phase * 1.7 + clamped * 3.7 - wind_seconds * (2.1 + 1.1 * seed)) * sway_amp * 0.88;
	vec2 lip_tan = vec2(-out_xz.y, out_xz.x);
	vec2 disp_xz = out_xz * (out_push + sway_out) + tan_dir * tan_push + lip_tan * sway_tan;

	if (keep_out_radius <= 0.0) {
		float out_proj = dot(disp_xz, out_xz);
		float safe_out = smooth_max(out_proj, -wall_clearance_m, 0.075 * smoothstep(0.0, 0.25, clamped) + 0.002);
		disp_xz += out_xz * (safe_out - out_proj);
	}

	vec3 pos = rest_lip + vec3(disp_xz.x, -fall, disp_xz.y);
	if (keep_out_radius > 0.0) {
		vec2 rel = pos.xz - keep_out_center.xz;
		float radius = length(rel);
		if (radius > 0.001) {
			float safe_r = smooth_max(radius, keep_out_radius, 0.14 * smoothstep(0.0, 0.22, clamped) + 0.002);
			pos.xz = keep_out_center.xz + rel * (safe_r / radius);
		}
	}
	return pos;
}

void vertex() {
	float drop = clamp(UV.y, 0.0, 1.0);
	float seed = UV2.x;
	float tier = UV2.y;
	float width_norm = COLOR.b;
	float reach_scale = clamp(COLOR.a, 0.4, 1.2);
	float stream_fall = fall_metres * reach_scale;
	float effective_vol = clamp(runoff_volume, 0.0, 1.0) * (1.0 - 0.55 * clamp(drain_fraction, 0.0, 1.0) * smoothstep(0.08, 0.55, tier));
	float active = smoothstep(tier * 0.78, min(1.0, tier * 0.78 + 0.26), effective_vol);
	if (active <= 0.002) {
		// All vertices of this tier share the same activation. The collapsed tube covers no pixels.
		VERTEX = vec3(0.0);
	} else {
		vec2 out_xz = normalize(COLOR.rg * 2.0 - 1.0 + vec2(0.00001, 0.0));
		vec3 rest_lip = VERTEX + vec3(0.0, stream_fall * drop, 0.0);
		vec3 lip_world = (MODEL_MATRIX * vec4(rest_lip, 1.0)).xyz;
		vec2 base_wind = wind_at(lip_world);
		vec3 gust_coord = lip_world * 0.20 - vec3(base_wind.x, 0.0, base_wind.y) * (wind_seconds * 0.072);
		vec3 eddy = (0.14 * curl_eddy(gust_coord) + 0.045 * curl_eddy(gust_coord * 2.13 + vec3(2.7, 1.4, 3.9))) * curl_strength;
		float base_speed = length(base_wind);
		vec2 world_wind = base_wind + eddy.xz * max(base_speed, 1.2);
		mat3 local_from_world = inverse(mat3(MODEL_MATRIX));
		vec2 local_wind = (local_from_world * vec3(world_wind.x, 0.0, world_wind.y)).xz;

		vec3 pos0 = stream_local_position(rest_lip, out_xz, local_wind, drop, stream_fall, seed, width_norm);
		vec3 pos1 = stream_local_position(rest_lip, out_xz, local_wind, min(1.0, drop + 0.03), stream_fall, seed, width_norm);
		vec3 pos_prev = stream_local_position(rest_lip, out_xz, local_wind, max(0.0, drop - 0.03), stream_fall, seed, width_norm);
		vec3 flow_local = normalize(pos1 - pos_prev);

		// Re-orthogonalize the elliptical surface normal against the curved falling axis.
		vec3 tan_local = normalize(TANGENT.xyz - flow_local * dot(TANGENT.xyz, flow_local));
		vec3 raw_normal = normalize(NORMAL - flow_local * dot(NORMAL, flow_local));

		VERTEX = pos0;
		NORMAL = raw_normal;
		mat3 view_from_local = mat3(MODELVIEW_MATRIX);
		tube_tangent_view = normalize(view_from_local * tan_local);
		tube_flow_view = normalize(view_from_local * flow_local);
		tube_normal_view = normalize(view_from_local * raw_normal);

		float wind_norm = clamp(length(local_wind) / 24.0, 0.0, 1.25);
		float v_out = dot(local_wind, out_xz);
		float leeward = clamp(0.5 + 0.5 * v_out / max(length(local_wind), 2.0), 0.0, 1.0);
		stream_info = vec4(seed, active, width_norm, reach_scale);
		wind_info = vec4(wind_norm, leeward, clamp(drop, 0.0, 1.0), 0.5 + 0.5 * eddy.y);
	}
}

float opaque_gap_metres(vec2 screen, float view_z, mat4 inv_projection) {
	float depth = textureLod(opaque_depth, screen, 0.0).r;
	if (depth <= 0.00001) return 100.0;
	float z = inv_projection[2][2] * depth + inv_projection[3][2];
	float w = inv_projection[2][3] * depth + inv_projection[3][3];
	return view_z - z / max(w, 0.000001);
}

float mip_from_gradients(vec2 dx, vec2 dy, float tex_size) {
	vec2 tx = dx * tex_size;
	vec2 ty = dy * tex_size;
	return max(0.0, 0.5 * log2(max(1.0, max(dot(tx, tx), dot(ty, ty)))));
}

void fragment() {
	float drop = clamp(UV.y, 0.0, 1.0);
	float seed = stream_info.x;
	float active = clamp(stream_info.y, 0.0, 1.0);
	float width_norm = clamp(stream_info.z, 0.0, 1.0);
	float reach_scale = clamp(stream_info.w, 0.4, 1.2);
	float speed_norm = 0.86 + 0.30 * fract(seed * 13.71);
	float volume = clamp(runoff_volume, 0.0, 1.0);
	float drain = clamp(drain_fraction, 0.0, 1.0);
	float distance_m = length(VERTEX);
	float far_fade = 1.0 - smoothstep(FAR_FADE_RANGE_M.x, FAR_FADE_RANGE_M.y, distance_m);

	float wind_norm = clamp(wind_info.x, 0.0, 1.25);
	float leeward = clamp(wind_info.y, 0.0, 1.0);

	// Sub-linear fall coordinate mimics gravitational acceleration down each pouring stream.
	float fall_m = drop * fall_metres * reach_scale;
	float grav_v = (sqrt(fall_m * 0.28 + 0.05) - 0.2236) * 2.15;
	float u_wrap = UV.x + seed * 1.73;
	vec2 stream_coord = vec2(u_wrap, grav_v * 0.72);
	vec2 dx_uv = dFdx(stream_coord);
	vec2 dy_uv = dFdy(stream_coord);
	float base_lod = mip_from_gradients(dx_uv, dy_uv, 512.0);
	float pixel_m = max(length(dx_uv), length(dy_uv)) * mix(0.24, 0.62, width_norm);
	float resolved = 1.0 - smoothstep(DETAIL_PIXEL_RANGE_M.x, DETAIL_PIXEL_RANGE_M.y, pixel_m);

	vec3 T = normalize(tube_tangent_view);
	vec3 B = normalize(tube_flow_view);
	vec3 N_tube = normalize(tube_normal_view);
	float face_ndotv = clamp(dot(N_tube, VIEW), 0.0, 1.0);
	// Hard silhouette guard guarantees the mesh's geometric tube boundary stays 100% invisible.
	float edge_guard = smoothstep(0.05, 0.30, face_ndotv);
	if (active <= 0.004 || far_fade <= 0.001 || edge_guard <= 0.001) discard;

	float flow_speed = mix(0.85, 1.65, volume) * speed_norm * (1.0 - 0.34 * drain);

	// Fetch #1: cascading gout surges (B), gust curl warp (A), and ragged macro spray mask (R).
	vec2 surge_uv = vec2(u_wrap * 0.62 + seed * 0.41, grav_v * 0.50 - wind_seconds * (0.70 * flow_speed));
	vec4 veil_surge = textureLod(veil_map, surge_uv, clamp(base_lod + 0.55, 0.0, 4.5));
	vec2 warp = vec2(veil_surge.a - 0.5, (veil_surge.r - 0.5) * 0.45)
		* vec2(0.16 + 0.16 * wind_norm, 0.07) * smoothstep(0.02, 0.55, drop);

	// Fetch #2: sharp braided liquid cords, detached elongated droplets & crisp micro-slopes.
	float tear_lod = 1.35 * smoothstep(0.38, 0.96, drop) * (0.35 + 0.65 * wind_norm);
	float sharp_lod = clamp(base_lod + tear_lod * 0.34, 0.0, 4.5);
	vec2 main_uv = stream_coord + warp - vec2(0.0, wind_seconds * flow_speed);
	vec4 s_main = textureLod(streams_map, main_uv, sharp_lod);

	// Fetch #3: parallax-shifted secondary liquid strands & scattered background droplets at a mid-blur mip.
	vec2 view_tan = vec2(dot(VIEW, T), dot(VIEW, B)) / max(face_ndotv, 0.36);
	vec2 parallax_shift = clamp(view_tan * (0.058 + 0.068 * drop), vec2(-0.18), vec2(0.18));
	vec2 mid_uv = vec2(u_wrap * 1.28 + 0.37, grav_v * 0.94) + warp * 1.18 + parallax_shift
		- vec2(0.0, wind_seconds * flow_speed * 1.38);
	vec4 s_mid = textureLod(streams_map, mid_uv, clamp(base_lod + 1.10 + 0.80 * drop, 0.0, 5.0));

	// Fetch #4: deeply blurred torn spray wisps (R) and wide motion-blurred core halo (G).
	float mist_lod = clamp(base_lod + 1.20 + 2.05 * smoothstep(0.18, 0.94, drop) + 0.75 * wind_norm, 0.0, 5.2);
	vec2 mist_uv = vec2(u_wrap * 0.76 + warp.x * 1.40, grav_v * 0.56 - wind_seconds * (0.86 * flow_speed));
	vec2 veil_mist = textureLod(veil_map, mist_uv, mist_lod).rg;

	// Coherent liquid core narrows inside the flaring lower mesh canvas while droplets & wisps scatter freely outward.
	float surge_wave = smoothstep(0.12, 0.80, veil_surge.b);
	float surge_floor = mix(0.56, 0.18, smoothstep(0.10, 0.62, drop));
	float gout_pulse = mix(surge_floor, 1.38, surge_wave);
	float core_min = mix(0.14, 0.34, smoothstep(0.10, 0.82, drop));
	float core_max = mix(0.56, 0.78, smoothstep(0.10, 0.82, drop));
	float core_tear = (veil_surge.r - 0.44) * 0.44 + (s_main.r - 0.30) * 0.28;
	float core_mask = smoothstep(core_min, core_max, face_ndotv + core_tear) * edge_guard;
	float flank_mask = smoothstep(0.10, 0.56, face_ndotv + (veil_mist.r - 0.42) * 0.64) * edge_guard;

	float active_pour = active * (1.0 - 0.70 * drain);
	float breakup = smoothstep(0.12, 0.82, drop) * (0.42 + 0.58 * wind_norm);
	float cord_dissolve = 1.0 - 0.62 * smoothstep(0.36, 0.90, drop);

	float raw_cord = s_main.r * 0.82 + s_mid.r * 0.44;
	float cord_lo = mix(0.34, 0.09, active_pour) + 0.14 * breakup;
	float cords = smoothstep(cord_lo, cord_lo + 0.32, raw_cord) * cord_dissolve;
	float raw_bead = max(s_main.g, s_mid.g * 0.94);
	float bead_lo = mix(0.38, 0.11, active);
	float beads = smoothstep(bead_lo, bead_lo + 0.28, raw_bead) * (0.68 + 0.62 * smoothstep(0.12, 0.68, drop));

	float liquid_core = clamp((cords * core_mask * 1.18 + beads * flank_mask * (0.76 + 0.68 * breakup)) * gout_pulse * (0.58 + 0.68 * active), 0.0, 1.0);
	float parallax_layer = (s_mid.r * 0.78 * cord_dissolve + s_mid.g * 0.58) * core_mask * active_pour * gout_pulse;

	// Anchor blurred spray wisps tightly to surging water bursts so empty pockets remain crystal clear air.
	float mist_scale = mix(0.30, 0.92, width_norm);
	float wisp_cut = smoothstep(0.10, 0.72, veil_mist.r);
	float halo_cut = smoothstep(0.08, 0.68, veil_mist.g) * (0.45 + 0.55 * cord_dissolve);
	float mist_base = (halo_cut * 0.62 + wisp_cut * (0.58 + 0.56 * wind_norm))
		* (0.28 + 0.92 * surge_wave) * mist_scale * flank_mask
		* smoothstep(0.12, 0.85, active_pour) * (0.20 + 0.80 * smoothstep(0.04, 0.46, drop));

	float lip_attach = smoothstep(0.0, 0.022, drop);
	float bottom_fade = 1.0 - smoothstep(mix(0.66, 0.78, leeward), 0.99, drop);
	float near_soft = mix(0.46, 1.0, smoothstep(NEAR_CAMERA_RANGE_M.x, NEAR_CAMERA_RANGE_M.y, distance_m));
	float envelope = lip_attach * bottom_fade * far_fade;

	float solid_weight = (liquid_core * 1.32 + parallax_layer * 0.58) * near_soft;
	float base_veil_weight = mist_base * 0.46 * near_soft;
	if ((solid_weight + base_veil_weight) * envelope < 0.0025) discard;

	// Fetch #5 (visible fragments only): soft opaque-depth contact + subtle bottom splash mist puff.
	float gap_m = opaque_gap_metres(SCREEN_UV, VERTEX.z, INV_PROJECTION_MATRIX);
	float depth_soft = smoothstep(0.0, SOFT_DEPTH_M, gap_m);
	float impact_mist = smoothstep(IMPACT_MIST_RANGE_M.x, 0.14, gap_m)
		* (1.0 - smoothstep(0.14, IMPACT_MIST_RANGE_M.y, gap_m))
		* smoothstep(0.42, 0.88, drop) * active_pour * mist_scale * flank_mask * (0.32 + 0.68 * surge_wave) * 0.54 * near_soft;

	float veil_weight = base_veil_weight + impact_mist;
	float total_density = (solid_weight + veil_weight) * envelope * depth_soft;
	float alpha = clamp(1.0 - exp(-total_density * 1.88), 0.0, 0.86);
	if (alpha < MIN_ALPHA) discard;

	vec2 micro_slope = ((s_main.ba - 0.5) * 0.86 + (s_mid.ba - 0.5) * 0.44) * (SLOPE_STRENGTH * resolved * (0.38 + 0.62 * liquid_core));
	vec3 micro_normal = normalize(N_tube - (T * micro_slope.x + B * micro_slope.y));
	float mist_share = clamp(veil_weight / max(solid_weight + veil_weight, 0.001), 0.0, 1.0);

	NORMAL = micro_normal;
	ALBEDO = mix(CLEAR_WATER_ALBEDO, MIST_VEIL_ALBEDO, mist_share);
	ROUGHNESS = clamp(mix(0.06, 0.50, mist_share), 0.06, 0.72);
	SPECULAR = 0.0;

	vec3 sky_up = mat3(VIEW_MATRIX) * vec3(0.0, 1.0, 0.0);
	float inv_ndotv = 1.0 - clamp(dot(micro_normal, VIEW), 0.0, 1.0);
	float inv2 = inv_ndotv * inv_ndotv;
	float fresnel4 = inv2 * inv2;
	float sky_orientation = 0.58 + 0.42 * clamp(dot(micro_normal, sky_up), -0.4, 1.0);
	vec3 sky_sheen = runoff_sky_fill * (mix(0.08, 0.92, fresnel4) * (0.45 + 0.88 * liquid_core) + mist_share * 0.20) * sky_orientation;
	EMISSION = clamp(sky_sheen, vec3(0.0), vec3(6.0));
	ALPHA = alpha;

	float lantern_band = 1.0 - 0.50 * smoothstep(0.48, 0.92, drop);
	float rim_weight = clamp(length(micro_slope) * 2.25, 0.0, 1.0) * (0.52 + 1.24 * liquid_core);
	optical_state = vec4(liquid_core, mist_share, rim_weight, lantern_band);
	specular_state = vec2(mix(0.22, 0.98, fresnel4), mix(54.0, 172.0, liquid_core));
}

void light() {
	float liquid = optical_state.x;
	float mist = optical_state.y;
	float rim_weight = optical_state.z;
	float band = optical_state.w;
	vec3 incident = max(LIGHT_COLOR * ATTENUATION, vec3(0.0));

	float back = max(0.0, dot(LIGHT, -VIEW));
	float back2 = back * back;
	float back4 = back2 * back2;
	float back6 = back4 * back2;
	float thin = 1.0 - 0.40 * ALPHA;
	float broad_trans = back2 * (0.38 + 0.64 * mist);
	float core_trans = back6 * (0.64 + 0.98 * liquid);
	float local_scatter = LIGHT_IS_DIRECTIONAL ? 0.95 : (1.85 * band);
	float wrap = max(0.0, (dot(NORMAL, LIGHT) + 0.52) / 1.52);
	float diffuse = local_scatter * (wrap * (0.24 + 0.40 * mist) + (broad_trans + core_trans) * thin) / PI;
	DIFFUSE_LIGHT += min(vec3(12.0), incident * diffuse);

	vec3 h_sum = LIGHT + VIEW;
	float ndoth = max(0.0, dot(NORMAL, h_sum) * inversesqrt(max(dot(h_sum, h_sum), 0.0001)));
	float front_glint = ndoth > 0.55
		? pow(ndoth, specular_state.y) * smoothstep(-0.15, 0.20, dot(NORMAL, LIGHT)) * specular_state.x
		: 0.0;
	float backlit_rim = back4 * rim_weight;
	float spec_gain = (LIGHT_IS_DIRECTIONAL ? 1.15 : (1.75 * band)) * (0.26 + 0.86 * liquid);
	SPECULAR_LIGHT += min(vec3(16.0), incident * spec_gain * (front_glint * 1.75 + backlit_rim * 1.05));
}
