uniform float rain_mm_h = 0.0;

// XY is the capillary slope. Z is the brief glint at the centre of a fresh hit.
vec3 capillary_layer(vec2 site, float clock) {
    vec2 cell = floor(site);
    vec2 seed = fract(vec2(dot(cell, vec2(0.1031, 0.11369)), dot(cell, vec2(0.13787, 0.09987))));
    float phase = clock + fract(37.23 * dot(seed, seed.yx + 1.73));
    vec2 centre = 0.5 + 0.12 * sin(TAU * (seed + floor(phase) * vec2(0.39, 0.61)));
    vec2 offset = fract(site) - centre;
    float age = fract(phase);
    float radius = length(offset);
    float edge = radius - age * 0.36;
    float width = max(0.026, 0.55 * length(fwidth(site)));
    float crest = exp(-edge * edge / (width * width)) * (1.0 - age);
    float pop = (1.0 - smoothstep(0.012, 0.072, radius)) * (1.0 - smoothstep(0.0, 0.04, age));
    return vec3(offset / max(radius, 0.01) * (edge / width) * crest, pop);
}

vec3 capillary_rain(vec2 metres, float seconds, float exposure) {
    float weight = smoothstep(30.0, 65.0, rain_mm_h) * exposure
        * (1.0 - smoothstep(0.025, 0.075, length(fwidth(metres))));
    if (weight <= 0.0) return vec3(0.0);
    vec3 hits = capillary_layer(metres * 4.6, seconds * 1.9)
        + capillary_layer(metres * 6.7 + vec2(0.73, 0.26), seconds * 2.7);
    return weight * vec3(0.24 * hits.xy, hits.z);
}
