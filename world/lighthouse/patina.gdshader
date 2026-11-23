shader_type spatial;

uniform vec4 pigment : source_color = vec4(0.42,0.46,0.44,1.0);
uniform vec4 deposit : source_color = vec4(0.34,0.23,0.16,1.0);
uniform float metalness : hint_range(0,1) = 0.5;
uniform float pitting : hint_range(0,1) = 0.48;
uniform float timber_grain : hint_range(0,1) = 0.0;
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
    sample_position = VERTEX;
    surface_direction = NORMAL;
}

void fragment() {
    vec3 p = sample_position*mix(vec3(1.0),vec3(0.45,14.0,8.0),timber_grain);
    float mottling = 0.53*noise3(p*2.4)+0.31*noise3(p*9.0)+0.16*noise3(p*34.0);
    float fleck = noise3(sample_position*65.0);
    float stain = smoothstep(0.49,0.68,mottling)*pitting;
    float salt = smoothstep(0.64,0.81,0.7*mottling+0.3*fleck) * (0.3+0.7*max(0.0,surface_direction.y));
    vec3 weathering = mix(pigment.rgb*(0.70+0.48*mottling),deposit.rgb,stain);
    ALBEDO = mix(weathering,vec3(0.45,0.46,0.42),salt*0.42)*COLOR.rgb;
    METALLIC = metalness*(1.0-stain*0.63);
    ROUGHNESS = clamp(0.83-0.47*metalness+stain*0.32+fleck*0.08,0.15,1.0);
}
