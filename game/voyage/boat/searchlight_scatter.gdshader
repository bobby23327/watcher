shader_type fog;

// x = density scale (daylight + real-fog yield), y = mist warm shift (0..1), z = clock drift seconds, w = unused.
uniform vec4 scatter_environment = vec4(1.0, 0.0, 0.0, 0.0);

const vec2 APERTURE_FADE_M = vec2(0.8, 4.2);
const vec2 DISTANCE_FADE = vec2(0.38, 0.94);
const vec2 RIM_RADIUS_SQUARED = vec2(0.38, 1.0);
const float CORE_FOCUS = 3.4;
const float HALO_DENSITY_PER_M = 0.0024;
const float CORE_DENSITY_PER_M = 0.0092;
const float AXIAL_DILUTION_PER_M = 0.014;
const vec3 HALO_ALBEDO = vec3(0.50, 0.58, 0.65);
const vec3 CORE_ALBEDO = vec3(0.98, 0.88, 0.70);
const vec3 DENSE_MIST_TINT = vec3(0.84, 0.79, 0.72);

void fog() {
    float density_scale = max(scatter_environment.x, 0.0);
    // The box runs from the lens to the visible scatter cone width along the spotlight range.
    float along = 1.0 - UVW.z;
    vec2 offset = 2.0 * UVW.xy - 1.0;
    float radial_squared = dot(offset, offset);
    float radius_squared = along * along;
    if (density_scale > 0.001 && radial_squared < radius_squared) {
        float along_m = along * SIZE.z;
        float radius_fraction_squared = radial_squared / radius_squared;
        float core = exp(-CORE_FOCUS * radius_fraction_squared);
        float rim = 1.0 - smoothstep(RIM_RADIUS_SQUARED.x, RIM_RADIUS_SQUARED.y, radius_fraction_squared);
        float aperture = smoothstep(APERTURE_FADE_M.x, APERTURE_FADE_M.y, along_m);
        float distance_fade = 1.0 - smoothstep(DISTANCE_FADE.x, DISTANCE_FADE.y, along);
        float dilution = 1.0 / (1.0 + AXIAL_DILUTION_PER_M * along_m);

        // Zero-texture drifting sea-air wisps break up sterile geometric cone banding in Froxels.
        float drift = scatter_environment.z;
        float wisp_a = sin(dot(WORLD_POSITION, vec3(0.47, 0.71, 0.39)) - drift * 0.62);
        float wisp_b = sin(dot(WORLD_POSITION, vec3(-0.31, 0.53, 0.67)) + drift * 0.44);
        float air_texture = 0.88 + 0.08 * wisp_a + 0.04 * wisp_b;

        DENSITY = (HALO_DENSITY_PER_M + CORE_DENSITY_PER_M * core) * rim * aperture * distance_fade
            * dilution * air_texture * density_scale;
        vec3 base_albedo = mix(HALO_ALBEDO, CORE_ALBEDO, core);
        ALBEDO = mix(base_albedo, base_albedo * DENSE_MIST_TINT, clamp(scatter_environment.y, 0.0, 1.0) * 0.45);
    }
}
