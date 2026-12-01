shader_type spatial;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "res://world/weather/rain_surfaces/porch_wetness.gdshaderinc"
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/materials/impasto.gdshaderinc"

uniform vec4 pigment : source_color = vec4(0.42,0.46,0.44,1.0);
uniform vec4 deposit : source_color = vec4(0.34,0.23,0.16,1.0);
uniform float metalness : hint_range(0,1) = 0.5;
uniform float pitting : hint_range(0,1) = 0.48;
uniform float timber_grain : hint_range(0,1) = 0.0;
// Assigned only to the surveyed lightning rod and gallery post meshes.
instance uniform vec2 corona_tip = vec2(0.0); // charge, height of tip in mesh space
varying vec3 sample_position;
varying vec3 surface_direction;

float cell_hash(vec3 p) {
    p = fract(p*vec3(0.1137,0.1279,0.1099));
    p += dot(p,p.yzx+21.1);
    return fract((p.x+p.y)*p.z);
}

float noise3(vec3 pos) {
    vec3 id = floor(pos);
    vec3 t = fract(pos);
    t = t*t*(3.0-2.0*t);
    vec4 bottom = vec4(cell_hash(id),cell_hash(id+vec3(1,0,0)),cell_hash(id+vec3(0,1,0)),cell_hash(id+vec3(1,1,0)));
    vec4 top = vec4(cell_hash(id+vec3(0,0,1)),cell_hash(id+vec3(1,0,1)),cell_hash(id+vec3(0,1,1)),cell_hash(id+vec3(1)));
    vec4 v = mix(bottom,top,t.z);
    return mix(mix(v.x,v.y,t.x),mix(v.z,v.w,t.x),t.y);
}

void vertex() {
	paint_position = (MODEL_MATRIX * vec4(VERTEX,1.0)).xyz / BRUSH_TILE_METRES;
	paint_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
    sample_position = VERTEX;
    surface_direction = NORMAL;
    rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
    porch_wetness_uv = project_porch_wetness(VERTEX);
}

void fragment() {
    vec3 p = sample_position*mix(vec3(1.0),vec3(0.45,14.0,8.0),timber_grain);
    float mottling = 0.53*noise3(p*2.4)+0.31*noise3(p*9.0)+0.16*noise3(p*34.0);
    float fleck = noise3(sample_position*65.0);
    PaintSample paint = oil_paint();
    float runs = noise3(sample_position*vec3(9.0,0.65,9.0));
    float stain = smoothstep(0.37,0.64,mottling*0.48+runs*0.52)*pitting;
    float salt = smoothstep(0.64,0.81,0.7*mottling+0.3*fleck) * (0.3+0.7*max(0.0,surface_direction.y));
    vec3 weathering = mix(pigment.rgb*(0.70+0.48*mottling),deposit.rgb,stain);
    vec2 ground_water = porch_ground_water(vec2(rain_ground.x, 0.0));
    float puddle = rain_surface_pool(ground_water.y, runs, surface_direction.y);
    NORMAL = bristle_normal(NORMAL,VIEW_MATRIX,paint,mix(0.72, 0.08, puddle));
    ALBEDO = broken_color(mix(weathering,vec3(0.45,0.46,0.42),salt*0.42)*COLOR.rgb,paint.pigment) * (1.0 - puddle * 0.64);
    METALLIC = mix(metalness,0.02,stain);
    float dry_roughness = mix(mix(0.68,0.25,metalness),0.88,max(stain,salt*0.65));
    ROUGHNESS = mix(dry_roughness, 0.095, puddle);
    rain_finish(surface_moisture(rain_face, ground_water.x), runs, mix(0.40, 0.12, metalness), ALBEDO, ROUGHNESS);
    vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
    land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
    if (corona_tip.x > 0.0) {
        float top = smoothstep(corona_tip.y - 0.22, corona_tip.y, sample_position.y);
        float posts = cos(32.0 * atan(sample_position.z, sample_position.x + 0.00001));
        float tip = length(sample_position.xz) < 0.28 ? top : top * smoothstep(0.965, 0.999, posts);
        EMISSION += vec3(0.30, 0.15, 1.0) * (3.8 * tip * corona_tip.x);
    }
    land_specular = SPECULAR;
    painted_form_strength = mix(0.68, 0.36, METALLIC);
    IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point);
}
