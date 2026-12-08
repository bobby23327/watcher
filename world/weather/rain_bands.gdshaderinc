uniform sampler2D rain_noise : repeat_enable, filter_linear;
uniform vec2 band_drift = vec2(0.0);
uniform float band_seconds = -1.0;
uniform vec2 rain_slope = vec2(0.0);

// A drop moving downwind stays in the same sloping column as it descends.
vec2 rain_band_foot(vec3 world) {
    return world.xz + rain_slope * world.y - band_drift;
}

float rain_band_density(vec3 world) {
    vec2 foot = rain_band_foot(world);
    float broad = textureLod(rain_noise, foot * 0.0043, 0.0).r;
    float seconds = band_seconds >= 0.0 ? band_seconds : TIME;
    vec2 curl = 0.014 * sin(vec2(1.0, 1.37) * (world.y * 0.074 - seconds * 0.42));
    float folds = textureLod(rain_noise, foot * vec2(0.018, 0.012) + vec2(0.31, 0.67) + curl, 0.0).r;
    return smoothstep(0.40, 0.65, 0.68 * broad + 0.32 * folds);
}
