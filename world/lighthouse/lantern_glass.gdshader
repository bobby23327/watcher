shader_type spatial;
render_mode cull_disabled, depth_draw_never;
#include "res://world/weather/environment_time.gdshaderinc"
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
uniform vec4 glass_tint : source_color = vec4(0.42,0.65,0.66,1.0);
varying vec3 pane_position;

void vertex() {
    pane_position = VERTEX;
    rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}

void fragment() {
    float angle = atan(pane_position.x,pane_position.z);
    float bay = fract(angle/(TAU/12.0)+0.5);
    float edge = 1.0-smoothstep(0.0,0.125,min(bay,1.0-bay));
    float run = angle*156.0+pane_position.y*0.8;
    float drip = pow(max(0.0,sin(run+sin(run*0.23))),18.0);
    float travel = fract(pane_position.y*0.64+ENVIRONMENT_TIME*0.27+0.39*sin(run*0.48));
    float wet = drip * smoothstep(0.52,0.81,travel) * (1.0-smoothstep(0.82,0.98,travel));
    wet *= surface_moisture(rain_face);
    float grazing = pow(1.0-abs(dot(normalize(NORMAL),normalize(VIEW))),3.5);
    ALBEDO = glass_tint.rgb * (0.85+0.15*wet);
    vec3 grain = vec3(dFdx(wet),dFdy(wet),0.0);
    NORMAL = normalize(NORMAL - grain*0.12);
    ROUGHNESS = 0.13+edge*0.42-wet*0.06;
    METALLIC = 0.18;
    ALPHA = 0.055+0.14*edge+0.20*wet+0.17*grazing;
}
