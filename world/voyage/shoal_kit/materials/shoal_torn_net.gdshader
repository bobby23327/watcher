shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

#include "res://world/weather/environment_time.gdshaderinc"
#include "res://world/island/materials/coastal_wind.gdshaderinc"
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"

uniform sampler2D albedo_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D orm_map : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform float tide_level = 0.0;
uniform float uv_scale = 1.0;
uniform float normal_strength : hint_range(0.0, 2.0) = 1.0;
uniform float idle_breeze_amplitude : hint_range(0.0, 0.25) = 0.035;
uniform float billow_scale : hint_range(0.0, 2.5) = 1.0;

varying float net_elevation;

void vertex() {
	vec3 world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 world_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	rain_face = world_normal;

	// UV2.x encodes slack/billow weight: 0.0 at pinned ropes/buried sand edge, 1.0 at hanging belly/shredded tail.
	float slack = clamp(UV2.x, 0.0, 1.0);
	if (slack > 0.001) {
		// Wreck meshes store island-local vertices, which stay fixed when the render origin shifts.
		vec3 net_pos = VERTEX;
		float t = ENVIRONMENT_TIME;
		float gust = coastal_gust(net_pos, t);
		float energy = smoothstep(0.0, 26.0, wind_speed_mps);
		float travel = max(wind_travel, idle_breeze_amplitude) * billow_scale;
		float sway = (0.36 + 0.64 * gust) * mix(0.65, 1.38, energy);
		float phase = dot(net_pos.xz, wind_heading) * 1.45 - t * mix(2.1, 5.4, energy) + net_pos.y * 0.90;
		float wave = sin(phase) * 0.65 + sin(phase * 2.13 + net_pos.x * 1.70) * 0.35;
		float flutter = sin(t * mix(5.2, 12.6, energy) + dot(net_pos, vec3(3.7, 2.9, 4.1))) * (0.14 + 0.22 * gust);
		vec3 wind_vec = vec3(wind_heading.x, 0.16 * (0.4 + gust), wind_heading.y);
		vec3 disp_world = wind_vec * (travel * sway * (0.55 + 0.45 * wave))
				+ world_normal * (travel * (0.32 * wave + 0.26 * flutter));
		float weight = slack * (0.35 + 0.65 * slack);
		VERTEX += inverse(mat3(MODEL_MATRIX)) * (disp_world * weight);
		world_pos += disp_world * weight;
	}
	net_elevation = world_pos.y;
}

void fragment() {
	vec2 uv = UV * uv_scale * 0.72;
	vec4 tex = texture(albedo_map, uv);
	// Keep net holes open at mid/far mips; torn_net_albedo uses dilated straight alpha so sample RGB directly.
	vec2 tex_grad = max(abs(dFdx(uv)), abs(dFdy(uv))) * 1024.0;
	float mip = max(log2(max(max(tex_grad.x, tex_grad.y), 1.0)), 0.0);
	ALPHA = clamp(tex.a * (1.08 + 0.18 * min(mip, 2.5)), 0.0, 1.0);
	ALPHA_SCISSOR_THRESHOLD = mix(0.38, 0.28, clamp(mip / 4.0, 0.0, 1.0));

	vec3 orm = texture(orm_map, uv).rgb;
	vec3 strand_rgb = pow(max(tex.rgb, vec3(0.001)), vec3(0.86)) * vec3(0.88, 0.86, 0.80);
	// COLOR.rgb tints weathered hemp/green/tarred net strands and embedded cork-float accents.
	vec3 vertex_tint = mix(vec3(0.64), vec3(1.10), pow(clamp(COLOR.rgb, vec3(0.0), vec3(1.0)), vec3(0.55)));
	vec3 pigment = strand_rgb * vertex_tint;

	float rel_h = net_elevation - tide_level;
	float tide_wet = 1.0 - smoothstep(-0.08, 0.48, rel_h);
	pigment *= mix(1.0, 0.62, tide_wet);
	float roughness = mix(orm.g, mix(0.28, 0.44, orm.g), tide_wet);

	ALBEDO = pigment;
	ROUGHNESS = clamp(roughness, 0.24, 0.96);
	METALLIC = 0.0;
	SPECULAR = mix(0.26, 0.48, tide_wet);
	AO = mix(0.66, 1.0, orm.r);
	AO_LIGHT_AFFECT = 0.26;
	NORMAL_MAP = texture(normal_map, uv).rgb;
	NORMAL_MAP_DEPTH = normal_strength * 0.75;

	float moisture = surface_moisture(rain_face);
	rain_finish(moisture * (1.0 - tide_wet * 0.70), 1.0 - orm.r, 0.40, ALBEDO, ROUGHNESS);

	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	land_sun_visibility = surface_directional_transmission(world, solar_direction);
	land_specular = SPECULAR;
	painted_form_strength = 0.38;
	// Open-mesh fishing nets transmit ambient skylight from both sides; bias sky fill upward to avoid black backlit drapes.
	vec3 net_sky_n = normalize(mix(NORMAL, VIEW_MATRIX[1].xyz, 0.45));
	IRRADIANCE = land_sky_fill(net_sky_n, INV_VIEW_MATRIX, world);
}
