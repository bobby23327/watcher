shader_type spatial;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#define LAND_CLEARCOAT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/materials/impasto.gdshaderinc"

uniform vec4 limewash : source_color = vec4(0.74, 0.73, 0.66, 1.0);
uniform vec4 brick : source_color = vec4(0.42, 0.225, 0.15, 1.0);
uniform vec4 mortar : source_color = vec4(0.34, 0.32, 0.28, 1.0);
uniform vec4 damp_stone : source_color = vec4(0.31, 0.33, 0.33, 1.0);
varying vec3 wall_position;

float hash_cell(vec2 cell) {
    vec3 p = fract(vec3(cell.xyx) * vec3(0.1031, 0.11369, 0.13787));
    p += dot(p, p.yzx + 19.19);
    return fract((p.x + p.y) * p.z);
}

float grain(vec2 p) {
    vec2 ij = floor(p);
    vec2 t = fract(p);
    t = t * t * (3.0 - 2.0 * t);
    return mix(mix(hash_cell(ij),hash_cell(ij + vec2(1,0)),t.x),
               mix(hash_cell(ij+vec2(0,1)),hash_cell(ij+vec2(1)),t.x),t.y);
}

vec2 unwrap_wall(vec3 p) {
    return vec2(atan(p.x,p.z) * 3.82,p.y);
}

float painted_line(vec2 p,vec2 a,vec2 b) {
    vec2 edge = b-a;
    return length(p-a-edge*clamp(dot(p-a,edge)/dot(edge,edge),0.0,1.0));
}

float station_number(vec2 p) {
    vec2 z = abs(p-vec2(-0.31,0.0))-vec2(0.15,0.34);
    float zero = abs(length(max(z,0.0))+min(max(z.x,z.y),0.0)-0.075);
    float four = min(painted_line(p,vec2(0.43,-0.49),vec2(0.43,0.49)),
                 min(painted_line(p,vec2(0.43,0.47),vec2(0.080,-0.12)),
                     painted_line(p,vec2(0.08,-0.12),vec2(0.57,-0.12))));
    float distance_to_paint = min(zero,four);
    float cut = smoothstep(0.014,0.029,abs(p.x+0.30));
    return (1.0-smoothstep(0.05,0.064,distance_to_paint))*cut;
}

void vertex() {
	paint_position = (MODEL_MATRIX * vec4(VERTEX,1.0)).xyz / BRUSH_TILE_METRES;
	paint_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
    wall_position = VERTEX;
    rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}

void fragment() {
    vec2 uv = unwrap_wall(wall_position);
    float course = floor(uv.y/0.18);
    vec2 bond = vec2(uv.x/0.42 + 0.5*mod(course,2.0),uv.y/0.18);
    vec2 edge = min(fract(bond),1.0-fract(bond));
    float joints = smoothstep(0.018,0.075,min(edge.x*2.4,edge.y));
    vec3 clay = mix(mortar.rgb,brick.rgb * (0.73+0.56*hash_cell(floor(bond))),joints);
    float erosion = grain(uv*0.65)*0.50+grain(uv*1.85)*0.24+grain(uv*6.3)*0.16+grain(uv*21.0)*0.10;
    float peel = 1.0-smoothstep(0.34,0.365,erosion);
    float salt = grain(uv*vec2(13,2.3))*0.13+grain(uv*34.0)*0.10;
    float streak = grain(uv*vec2(2.7,0.23))*grain(uv*vec2(9.5,0.51));
    vec3 pigment = limewash.rgb * (0.75+salt+erosion*0.23 - streak*0.45);
    float unit_mark = station_number((uv-vec2(-2.65,9.72))/1.14) * smoothstep(0.36,0.46,erosion);
    pigment = mix(pigment,pigment*0.18,unit_mark*0.86);
    vec3 footing = damp_stone.rgb * (0.84+0.22*grain(uv*13.0));
    ALBEDO = mix(footing,mix(pigment,clay,peel),smoothstep(2.05,2.29,uv.y));
    ROUGHNESS = 0.78+salt*0.4;
    PaintSample paint = oil_paint();
    ALBEDO = broken_color(ALBEDO,paint.pigment);
    float curled = exp(-abs(erosion-0.355)*88.0);
    float micro = (1.0-peel)*0.0032 + curled*0.0026 + peel*joints*0.0012;
    vec3 dpdx = dFdx(VERTEX), dpdy = dFdy(VERTEX);
    vec3 r1 = cross(dpdy,NORMAL), r2 = cross(NORMAL,dpdx);
    float det = dot(dpdx,r1);
    vec3 layered = normalize(abs(det)*NORMAL-sign(det)*(dFdx(micro)*r1+dFdy(micro)*r2));
    NORMAL = bristle_normal(layered,VIEW_MATRIX,paint,0.84);
    BACKLIGHT = vec3(0.034,0.016,0.007)*paint.ridge*(1.0-peel);
    float exterior = smoothstep(3.36, 3.54, length(wall_position.xz));
    // Diffuse view factor below the gallery's approximately one-metre overhang.
    const float GALLERY_UNDERSIDE = 11.86, OVERHANG_METRES = 1.0;
    float gap = max(GALLERY_UNDERSIDE - wall_position.y, 0.0);
    float covered = 0.5 * (1.0 - gap * inversesqrt(gap * gap + OVERHANG_METRES * OVERHANG_METRES));
    AO = 1.0 - exterior * covered;
    float moisture = surface_moisture(rain_face) * exterior;
    rain_finish(moisture, clamp(streak * 1.8, 0.0, 1.0), 0.39, ALBEDO, ROUGHNESS);
    float channels = grain(vec2(uv.x * 7.3 + erosion * 0.47, uv.y * 0.48));
    float rivulets = smoothstep(0.48, 0.82, channels) * smoothstep(0.26, 0.90, moisture);
    ALBEDO *= 1.0 - 0.23 * rivulets;
    ROUGHNESS = mix(ROUGHNESS, 0.13, rivulets);
    CLEARCOAT = rivulets;
    land_sun_visibility = solar_cloud_transmission((INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, solar_direction);
    land_specular = SPECULAR;
    IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX);
    land_coat = vec2(CLEARCOAT, CLEARCOAT_ROUGHNESS);
}
