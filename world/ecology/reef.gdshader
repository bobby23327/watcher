shader_type spatial;

#include "res://world/lighting/skylight/terrain_skylight.gdshaderinc"
#define HABITAT_DATUM
#define LOCAL_ROCK_GROWTH
uniform vec2 swell_heading;
uniform float mean_tide_m;
uniform float reference_offshore_rise_m;
uniform float tidal_amplitude_m = 0.9;
uniform vec4 habitat_ground_bounds = vec4(-256.0, -256.0, 512.0, 512.0);
#include "res://world/ecology/coastal_rock.gdshaderinc"
#include "res://world/ecology/shore_sediment.gdshaderinc"
varying vec3 site;
varying vec3 site_normal;
varying flat mat3 habitat_to_view;
void vertex() {
    site = VERTEX;
    site_normal = NORMAL;
    habitat_to_view = mat3(MODELVIEW_MATRIX);
}
void fragment() {
    vec3 n = normalize(site_normal);
    float grain = colony_patch(site);
    vec2 uv = deposit_uv(site.xz, grain);
    vec2 dx = dFdx(uv), dy = dFdy(uv);
    float joint = 1.0 - smoothstep(0.03, 0.15, abs(fract(site.y * 1.3 + 0.45 * grain) - 0.5));
    ALBEDO = COLOR.rgb;
    ROUGHNESS = 0.85;
    IRRADIANCE = terrain_skylight(UV2, vec4(0.0));
    living_rock(site, n, joint, 0.0, false, ALBEDO, ROUGHNESS, NORMAL, habitat_to_view);
    if (n.y > 0.70 && site.y < 2.3) {
        grade_sediment_grad(site, n, coast_deposits(site.xz).g, grain, uv, dx, dy, ALBEDO, ROUGHNESS);
    }
}
