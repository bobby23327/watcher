shader_type fog;

#include "res://world/weather/shore_impact/coastal_spray_contact.gdshaderinc"

uniform sampler3D shore_mist_grid : hint_default_black, filter_linear, repeat_disable;
uniform sampler3D spray_billows : filter_linear, repeat_enable;
uniform vec3 mist_grid_corner;
uniform vec3 mist_sun_direction;
uniform vec3 mist_sky_fill;

const float DENSITY_CUTOFF_PER_M = 0.001;
const vec2 FIELD_EDGE_M = vec2(2.0, 12.0);
const vec2 WATER_CLEARANCE_M = vec2(0.04, 0.56);
const vec3 BILLOW_SCALE_PER_M = vec3(0.106, 0.149, 0.106);
const vec3 BILLOW_ROLL_PER_SECOND = vec3(0.017, -0.048, 0.012);
const vec2 LIGHT_SAMPLE_M = vec2(0.9, 2.8);
const float DIFFUSE_SKY_SCATTER = 0.58;
const float SECOND_SCATTER_WEIGHT = 0.55;
const float SKY_RECOVERY = 0.48;

float plume_structure(vec3 coast, float density_m) {
    vec3 parcel = coast * BILLOW_SCALE_PER_M + impact_clock * BILLOW_ROLL_PER_SECOND;
    vec2 billow = textureLod(spray_billows, parcel, 0.0).rg;
    float curled = smoothstep(0.24, 0.69, billow.r + 0.26 * (billow.g - 0.5));
    if (density_m < 0.21) {
        float shell = 1.0 - smoothstep(0.06, 0.21, density_m);
        float fringe = textureLod(spray_billows, parcel.yzx * 2.7 + billow.g * 0.29, 0.0).g;
        curled *= mix(1.0, smoothstep(0.21, 0.66, fringe), shell * 0.65);
    }
    return mix(0.08, 1.26, curled);
}

float canopy_light(vec3 uvw, vec3 size, float density_m) {
    if (density_m < 0.07 || dot(mist_sun_direction, mist_sun_direction) <= 0.0) return 1.0;
    vec3 axis = mist_sun_direction / size;
    float near_density = textureLod(shore_mist_grid, uvw + LIGHT_SAMPLE_M.x * axis, 0.0).r;
    float far_density = textureLod(shore_mist_grid, uvw + LIGHT_SAMPLE_M.y * axis, 0.0).r;
    float optical_depth = dot(vec2(near_density, far_density), vec2(LIGHT_SAMPLE_M.x, LIGHT_SAMPLE_M.y - LIGHT_SAMPLE_M.x));
    float broad = exp(-0.5 * optical_depth);
    float direct = broad * broad;
    return mix(SKY_RECOVERY, 1.0, direct + SECOND_SCATTER_WEIGHT * (1.0 - direct) * broad);
}

vec4 sample_mist(vec3 uvw, vec3 size) {
    float density_m = textureLod(shore_mist_grid, uvw, 0.0).r;
    if (density_m <= DENSITY_CUTOFF_PER_M) return vec4(0.0);
    vec3 edge = min(uvw, 1.0 - uvw) * size;
    float window = smoothstep(FIELD_EDGE_M.x, FIELD_EDGE_M.y, min(edge.x, edge.z));
    if (window <= 0.0) return vec4(0.0);
    vec3 coast = mist_grid_corner + uvw * size;
    float gap = spray_land_gap(coast);
    if (gap <= SHORE_SOFT_CONTACT_M.x) return vec4(0.0);
    float water = coast.y - spray_water_height(coast.xz);
    float clearance = smoothstep(WATER_CLEARANCE_M.x, WATER_CLEARANCE_M.y, water);
    if (clearance <= 0.0) return vec4(0.0);
    float contact = smoothstep(SHORE_SOFT_CONTACT_M.x, SHORE_SOFT_CONTACT_M.y, gap);
    float sigma = density_m * plume_structure(coast, density_m) * window * contact * clearance;
    float floor_shade = mix(0.66, 1.0, smoothstep(0.18, 2.1, min(water, gap)));
    vec3 tint = mix(vec3(0.59, 0.70, 0.77), vec3(0.92, 0.96, 1.0), floor_shade);
    return vec4(tint * floor_shade * canopy_light(uvw, size, density_m), sigma);
}

void fog() {
    vec4 mist = sample_mist(UVW, SIZE);
    DENSITY = mist.a;
    ALBEDO = mist.rgb;
    EMISSION = mist.rgb * mist_sky_fill * DIFFUSE_SKY_SCATTER;
}
