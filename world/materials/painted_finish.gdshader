shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "res://world/materials/impasto.gdshaderinc"
#define PAINTED_FORM_LIGHT
#define LAND_RIM
#include "res://world/weather/solar_land_light.gdshaderinc"

uniform sampler2D pigment_map : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D orm : hint_default_white, repeat_enable, filter_linear_mipmap;
uniform sampler2D base_normal : hint_normal, repeat_enable, filter_linear_mipmap;
uniform float metal_factor;
uniform float rough_factor;
uniform float base_relief = 0.0;
uniform int finish;
const int CONCRETE = 0;
const int FERROUS = 1;
const int BRASS = 2;
const int WALNUT = 3;
const int OILSKIN = 4;
const int CANVAS = 5;

void vertex() {
	vec3 scale_m = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
	paint_position = VERTEX * scale_m / BRUSH_TILE_METRES;
	paint_face = normalize(NORMAL / scale_m);
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}

void weather_metal(inout vec3 pigment, inout vec2 surface, PaintSample paint) {
	float corrosion = smoothstep(0.48,0.70,paint.ridge + 0.28*(pigment.r-pigment.b));
	if (finish == BRASS) {
		pigment = mix(pigment,vec3(0.033,0.083,0.066),corrosion*0.38);
		surface = mix(vec2(0.30,0.83),vec2(0.66,0.20),corrosion);
	} else {
		float vertical = texture(impasto_tile,paint_position.yx*vec2(0.32,2.7)).a;
		corrosion = smoothstep(0.47,0.63,corrosion*0.40+vertical*0.60);
		pigment = mix(pigment,vec3(0.19,0.044,0.022),corrosion*0.70);
		surface = mix(vec2(0.25,0.90),vec2(0.88,0.03),corrosion);
	}
}

void fragment() {
	PaintSample paint = oil_paint();
	vec3 color = texture(pigment_map,UV).rgb;
	vec2 surface = texture(orm,UV).gb * vec2(rough_factor,metal_factor);
	if (finish == FERROUS || finish == BRASS) {
		weather_metal(color,surface,paint);
	} else if (finish == CONCRETE) {
		float moss = smoothstep(0.57,0.78,paint.ridge)*(1.0-smoothstep(0.06,0.23,color.g));
		color = mix(color,vec3(0.068,0.083,0.049),moss*0.55);
		surface.x = mix(surface.x,0.57,smoothstep(0.46,0.62,paint.pigment)*0.58);
	} else if (finish == WALNUT) {
		surface.x = mix(0.28,0.48,paint.ridge);
	} else if (finish == OILSKIN) {
		surface.x = mix(0.11,0.34,paint.ridge);
		color *= vec3(0.86,0.83,0.70);
	}
	ALBEDO = broken_color(color,paint.pigment);
	ROUGHNESS = surface.x;
	METALLIC = surface.y;
	RIM = finish == CONCRETE ? 0.09 : 0.035;
	RIM_TINT = 0.30;
	paint.slope = mat3(normalize(MODEL_MATRIX[0].xyz), normalize(MODEL_MATRIX[1].xyz),
			normalize(MODEL_MATRIX[2].xyz)) * paint.slope;
	NORMAL = bristle_normal(NORMAL,VIEW_MATRIX,paint,0.70);
	NORMAL_MAP = texture(base_normal,UV).rgb;
	NORMAL_MAP_DEPTH = base_relief;
	float absorbency = finish == FERROUS || finish == BRASS || finish == OILSKIN ? 0.13 : 0.44;
	rain_finish(surface_moisture(rain_face), 1.0 - paint.ridge, absorbency, ALBEDO, ROUGHNESS);
	vec3 point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	land_sun_visibility = surface_directional_transmission(point, solar_direction);
	land_specular = SPECULAR;
	land_rim = vec2(RIM, RIM_TINT);
	painted_form_strength = mix(0.79, 0.38, METALLIC);
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, point);
}
