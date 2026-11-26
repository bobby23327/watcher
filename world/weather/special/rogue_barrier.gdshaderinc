float rogue_shadow(vec2 p, vec2 heading, vec4 section) {
    float lee = dot(heading, p) - section.x;
    float side = heading.x * p.y - heading.y * p.x;
    float edge = min(side - section.y, section.z - side);
    return 0.92 * smoothstep(0.0, 2.0, lee) * (1.0 - smoothstep(0.0, 42.0, lee)) * smoothstep(-2.0, 2.0, edge);
}

SeaWaveShape transmit_rogue(sampler2D parameters, vec2 p, SeaWaveShape wave) {
    vec2 heading = texelFetch(parameters, ivec2(13, 1), 0).xy;
    if (dot(heading, heading) == 0.0) return wave;
    vec4 section = texelFetch(parameters, ivec2(12, 1), 0);
    float shadow = rogue_shadow(p, heading, section);
    if (shadow == 0.0) return wave;
    const vec2 step_m = vec2(0.05, 0.0);
    vec2 shadow_slope = vec2(rogue_shadow(p + step_m, heading, section) - rogue_shadow(p - step_m, heading, section),
        rogue_shadow(p + step_m.yx, heading, section) - rogue_shadow(p - step_m.yx, heading, section)) / (2.0 * step_m.x);
    float crest = clamp((wave.displacement.y - section.w) / 1.2, 0.0, 1.0);
    float below = 1.0 - crest * crest * (3.0 - 2.0 * crest);
    float gain = 1.0 - shadow * below;
    vec2 slope = shadow * 6.0 * crest * (1.0 - crest) * vec2(wave.dx.y, wave.dz.y) / 1.2 - below * shadow_slope;
    wave.dx = wave.dx * gain + wave.displacement * slope.x;
    wave.dz = wave.dz * gain + wave.displacement * slope.y;
    wave.gain_gradient = wave.gain_gradient * gain + (wave.gain - 1.0) * slope;
    wave.gain = mix(1.0, wave.gain, gain);
    wave.displacement *= gain;
    return wave;
}
