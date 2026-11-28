shader_type spatial;
#define MODEL_PAINT_OPTICAL
render_mode cull_disabled, depth_draw_never;
#include "res://world/weather/wind/airflow.gdshaderinc"
#include "res://world/weather/wind/ribbon_weather.gdshaderinc"

uniform float wind_seconds = 0.0;
uniform float fall_metres = 2.0;
uniform float runoff_volume = 0.0;

void vertex() {
    vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    vec3 wind = airflow_for_wind(world, wind_seconds, wind_at(world));
    float speed = length(wind.xz);
    vec2 shear = wind.xz / max(speed, 0.01) * min(1.73, speed * 0.066);
    float fall = fall_metres * UV.y;
    vec2 offset = shear * (fall * UV.y);
    offset += vec2(wind.z, -wind.x) * sin(UV.x * 4.0 - wind_seconds * 4.6) * (0.003 * fall);
    VERTEX += inverse(mat3(MODEL_MATRIX)) * vec3(offset.x, 0.0, offset.y);
}
void fragment() {
    // MSAA can shade outside a thin strip. Keep its fall fraction in the authored material range.
    float drop = clamp(UV.y, 0.0, 1.0);
    float breakup = sin(UV.x * 17.0 + sin(UV.x * 5.7 - drop * 5.0 + wind_seconds * 2.3));
    float stream = smoothstep(-0.75 + drop * 0.72, 0.8, breakup);
    float beads = sin(drop * fall_metres * 25.0 - wind_seconds * 37.0 + UV.x * 13.0);
    float mist = smoothstep(0.45, 0.92, drop) * smoothstep(0.2, 0.92, beads);
    ALBEDO = vec3(0.62, 0.73, 0.79);
    ROUGHNESS = mix(0.11, 0.48, drop);
    SPECULAR = 0.78;
    ALPHA = runoff_volume * (1.0 - smoothstep(0.72, 1.0, drop)) * (0.035 + stream * 0.24 + mist * 0.13);
}
