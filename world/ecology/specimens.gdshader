shader_type spatial;
render_mode cull_disabled;
#include "res://world/weather/environment_time.gdshaderinc"

uniform vec2 live_wind = vec2(3.24, -2.35);
uniform vec2 prevailing_wind = vec2(0.809017, -0.587785);
uniform float tide_m = 0.0;
uniform float offshore_rise_m = 0.0;
uniform sampler2D live_wind_map : repeat_disable, filter_linear;
uniform bool use_wind_map = false;
uniform mat4 site_from_world = mat4(1.0);
uniform vec4 water_probe = vec4(0.0);
uniform vec2 water_flow = vec2(0.0);
instance uniform int motion_kind = 0;
instance uniform float dry_finish = 0.82;
instance uniform bool worn_shell = false;
varying float immersed;
varying float exposure;

vec2 grass_drift(vec2 site, float phase, float shelter_exposure) {
    vec2 wind = live_wind;
    if (use_wind_map) {
        vec2 uv = (clamp(site / 256.0 + 0.5, vec2(0.0), vec2(1.0)) * 8.0 + 0.5) / 9.0;
        wind = textureLod(live_wind_map, uv, 0.0).rg;
    }
    float gust = 0.56 + 0.44 * sin(phase * 0.62 - dot(site, normalize(wind + vec2(0.0001))) * 0.27);
    return prevailing_wind * shelter_exposure * 0.65 + wind * (0.014 * gust);
}

void vertex() {
    vec4 data = INSTANCE_CUSTOM;
    float flex = COLOR.a;
    vec3 local = VERTEX;
    vec2 site = (site_from_world * MODEL_MATRIX[3]).xz;
    float phase = ENVIRONMENT_TIME * 1.4 + dot(site, vec2(1.35, 1.7));
    float probe = water_probe.w > 0.0 ? 1.0 - smoothstep(water_probe.w * 0.35, water_probe.w, distance(site, water_probe.xy)) : 0.0;
    float water = mix(tide_m + data.b * offshore_rise_m, water_probe.z, probe);
    immersed = 1.0 - smoothstep(-0.08, 0.10, data.g - water);
    exposure = data.r;
    vec3 world_offset = vec3(0.0);
    if (motion_kind == 1) {
        float tip = clamp(local.z, 0.0, 1.0);
        // Local Z hangs down the attachment plane. Water lifts and curls the free tip.
        local.y *= mix(0.18, 1.0, immersed);
        local.y += immersed * tip * tip * (0.24 + 0.13 * sin(phase + tip * 2.4));
        world_offset.xz = water_flow * (immersed * flex * flex * data.a * 0.11 * probe);
        local.x += immersed * flex * sin(phase + tip * 3.0) * 0.16;
    } else if (motion_kind == 2) {
        vec2 drift = grass_drift(site, phase, exposure);
        world_offset = vec3(drift.x, -0.21 * exposure, drift.y) * (data.a * flex * flex);
    }
    VERTEX = local + inverse(mat3(MODEL_MATRIX)) * world_offset;
}
void fragment() {
    vec3 pigment = COLOR.rgb * COLOR.rgb;
    if (worn_shell) pigment *= vec3(0.50, 0.49, 0.46);
    if (motion_kind == 2) pigment = mix(pigment, vec3(0.28, 0.24, 0.10), 0.36 * exposure);
    ALBEDO = pigment * mix(1.0, 0.63, immersed);
    ROUGHNESS = mix(dry_finish, min(0.22, dry_finish), immersed);
}
