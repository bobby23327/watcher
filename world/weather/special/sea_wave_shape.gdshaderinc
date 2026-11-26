struct SeaWaveShape {
    float gain;
    vec2 gain_gradient;
    vec3 displacement;
    vec3 dx;
    vec3 dz;
};

SeaWaveShape sea_wave_identity() {
    return SeaWaveShape(1.0, vec2(0.0), vec3(0.0), vec3(0.0), vec3(0.0));
}
