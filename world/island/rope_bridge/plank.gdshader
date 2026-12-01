shader_type spatial;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "res://world/ecology/structure_age.gdshaderinc"
uniform vec4 dark_wood : source_color = vec4(0.24,0.185,0.12,1.0);
uniform vec4 salt_wood : source_color = vec4(0.63,0.59,0.50,1.0);
uniform bool vertical_grain = false;
uniform bool skinned_grain = false;
instance uniform float deck_half_width = 0.0;
varying vec3 grain_position;

float hash_cell(vec2 p) {
    vec3 v = fract(vec3(p.xyx) * vec3(0.13,0.11,0.09));
    v += dot(v,v.zxy+21.3);
    return fract((v.x+v.y)*v.z);
}
float grain(vec2 p) {
    vec2 i=floor(p),f=fract(p);
    f=f*f*(3.0-2.0*f);
    return mix(mix(hash_cell(i),hash_cell(i+vec2(1,0)),f.x),
               mix(hash_cell(i+vec2(0,1)),hash_cell(i+vec2(1)),f.x),f.y);
}
void vertex(){
    grain_position = skinned_grain ? CUSTOM0.xyz : VERTEX;
    rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}
void fragment(){
    float along = vertical_grain ? grain_position.y : grain_position.x;
    float across = vertical_grain ? grain_position.x+grain_position.z : grain_position.z+grain_position.y*0.4;
    vec2 wood=vec2(along,across+COLOR.r*8.0);
    float warp=grain(wood*vec2(2.3,8.5))*0.044;
    float growth=grain(vec2(along*1.15,(wood.y+warp)*73.0));
    float fibres=grain(vec2(along*3.4,(wood.y+warp)*310.0));
    float scars=smoothstep(0.74,0.90,growth)*smoothstep(0.32,0.60,grain(wood*vec2(5,21)));
    float bleaching=0.14+COLOR.g*0.49+growth*0.34;
    vec2 knot=vec2(along-(COLOR.r-0.5)*1.15,fract(across*2.4+COLOR.r)*0.416-0.21);
    float whorl=length(knot/vec2(0.122,0.035));
    float ring=exp(-whorl*0.92)*(0.45+0.55*sin(whorl*14.0));
    float sap=1.0-step(0.4,COLOR.r)*0.49*ring;
    ALBEDO=mix(dark_wood.rgb,salt_wood.rgb,bleaching)*(0.83+0.25*fibres)*(1.0-0.62*scars)*sap;
    ROUGHNESS=0.65+0.18*fibres;
    if (deck_half_width > 0.0 && rain_face.y > 0.5) {
        float edge = smoothstep(0.34, 0.90, abs(grain_position.x) / deck_half_width);
        walked_planks(1.0 - edge, 0.40 + 0.60 * scars, ALBEDO, ROUGHNESS);
    }
    rain_finish(surface_moisture(rain_face), growth, 0.51, ALBEDO, ROUGHNESS);
}
