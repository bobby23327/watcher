shader_type fog;

const vec2 APERTURE_FADE_M = vec2(0.15, 1.8);
const vec2 DISTANCE_FADE = vec2(0.54, 0.96);
const vec2 RIM_RADIUS_SQUARED = vec2(0.44, 1.0);
const float CORE_FOCUS = 3.6;
const float HALO_DENSITY_PER_M = 0.004;
const float CORE_DENSITY_PER_M = 0.014;
const vec3 HALO_ALBEDO = vec3(0.69, 0.80, 0.94);
const vec3 CORE_ALBEDO = vec3(0.99, 0.97, 0.91);

void fog() {
    // The box runs from the lens to the full diameter of the spotlight cone.
    float along = 1.0 - UVW.z;
    vec2 offset = 2.0 * UVW.xy - 1.0;
    float radial_squared = dot(offset, offset);
    float radius_squared = along * along;
    if (radial_squared < radius_squared) {
        float radius_fraction_squared = radial_squared / radius_squared;
        float core = exp(-CORE_FOCUS * radius_fraction_squared);
        float rim = 1.0 - smoothstep(RIM_RADIUS_SQUARED.x, RIM_RADIUS_SQUARED.y, radius_fraction_squared);
        float aperture = smoothstep(APERTURE_FADE_M.x, APERTURE_FADE_M.y, along * SIZE.z);
        float distance_fade = 1.0 - smoothstep(DISTANCE_FADE.x, DISTANCE_FADE.y, along);
        DENSITY = (HALO_DENSITY_PER_M + CORE_DENSITY_PER_M * core) * rim * aperture * distance_fade;
        ALBEDO = mix(HALO_ALBEDO, CORE_ALBEDO, core);
    }
}
