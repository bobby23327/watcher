shader_type spatial;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "res://world/weather/environment_time.gdshaderinc"
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/materials/impasto.gdshaderinc"
#include "res://world/island/materials/coastal_brush.gdshaderinc"
#include "res://world/island/materials/stone_reflection.gdshaderinc"
#include "res://world/ecology/shore_fields.gdshaderinc"
varying float upward;
void vertex() {
	paint_position = (MODEL_MATRIX * vec4(VERTEX,1.0)).xyz / BRUSH_TILE_METRES;
	paint_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	upward = NORMAL.y;
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}
void fragment() {
	vec3 coast = (stone_coast_from_world * vec4(paint_position * BRUSH_TILE_METRES, 1.0)).xyz;
	vec3 brush = coastal_brush_point(coast);
	PaintSample paint = sample_oil_paint(brush / BRUSH_TILE_METRES);
	const float MASONRY_BRUSH_TILE_M = 7.4;
	PaintSample coat = sample_oil_paint(brush / MASONRY_BRUSH_TILE_M);
	float mineral = paint.ridge;
	float variation = sin(brush.x * 2.5 + sin(brush.z * 1.7)) * sin(brush.z * 1.2 + brush.y * 0.47);
	float puddle = rain_ground.y * smoothstep(0.75 - rain_ground.y * 0.35, 0.88, variation) * smoothstep(0.73, 0.98, upward);
	NORMAL = bristle_normal(NORMAL, VIEW_MATRIX, paint, mix(0.8, 0.08, puddle));
	vec3 patina = mix(vec3(0.79, 0.87, 0.93), vec3(1.16, 1.07, 0.94), coastal_patina(coast));
	ALBEDO = broken_color(COLOR.rgb,paint.pigment) * patina * (0.71 + 0.14 * mineral + 0.07 * variation) * (1.0 - puddle * 0.64);
	ALBEDO = laid_pigment(ALBEDO, coat, mix(0.76, 0.34, puddle));
	ROUGHNESS = mix(0.60 + mineral * 0.18, 0.095, puddle);
	float lane = coast_deposits(coast.xz).b;
	float moss = smoothstep(0.54, 0.78, mineral + 0.14 * variation) * (1.0 - lane) * max(rain_face.y, 0.0);
	ALBEDO = mix(ALBEDO, vec3(0.048, 0.076, 0.032), 0.64 * moss);
	ROUGHNESS = mix(ROUGHNESS, min(ROUGHNESS, 0.46), lane * max(rain_face.y, 0.0));
	// An exposed tread sees the sky hemisphere; a riser also faces the neighboring course.
	AO = mix(0.73, 1.0, clamp(rain_face.y, 0.0, 1.0));
	SPECULAR = 0.62;
	rain_finish(surface_moisture(rain_face), 0.5 + 0.5 * variation, 0.44, ALBEDO, ROUGHNESS);
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
    vec3 across = cross(vec3(0.0, -1.0, 0.0), rain_face);
    float slope = length(across);
    float runoff = smoothstep(0.4, 0.95, surface_moisture(rain_face)) * slope
        * (1.0 - smoothstep(0.03, 0.12, length(fwidth(world_point))));
    if (runoff > 0.0) {
        across /= slope;
        vec3 downhill = cross(rain_face, across);
        float pulse = sin(dot(world_point, downhill) * 8.0 - ENVIRONMENT_TIME * (2.5 + 4.0 * slope));
        float channel = sin(dot(world_point, across) * 45.0 + 1.3 * variation + pulse * 0.35);
        NORMAL = normalize(NORMAL + mat3(VIEW_MATRIX) * across * channel * runoff * 0.10);
        ROUGHNESS = mix(ROUGHNESS, 0.09, runoff * smoothstep(0.45, 1.0, channel));
    }
	RADIANCE = stone_sky_occlusion(world_point, mat3(INV_VIEW_MATRIX) * reflect(-VIEW, NORMAL), ROUGHNESS);
	land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
	land_specular = SPECULAR;
	painted_form_strength = mix(0.30, 0.70, smoothstep(0.15, 0.62, ROUGHNESS));
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point);
}
