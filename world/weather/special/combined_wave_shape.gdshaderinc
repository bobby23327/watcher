SeaWaveShape join_sea_shapes(SeaWaveShape a, SeaWaveShape b) {
    a.gain_gradient = a.gain_gradient * b.gain + a.gain * b.gain_gradient;
    a.gain *= b.gain;
    a.displacement += b.displacement;
    a.dx += b.dx;
    a.dz += b.dz;
    return a;
}

SeaWaveShape special_sea_shape(sampler2D parameters, int mask, float strength, vec2 source, float clock) {
    SeaWaveShape wave = sea_wave_identity();
    if ((mask & 1) != 0) wave = cleanup_set(parameters, source, clock);
    if ((mask & 2) != 0) wave = join_sea_shapes(wave, transmit_rogue(parameters, source, rogue_wave(parameters, source, clock)));
    if ((mask & 4) != 0) wave = join_sea_shapes(wave, clapotis(parameters, source, clock));
    wave.gain = mix(1.0, wave.gain, strength);
    wave.gain_gradient *= strength;
    wave.displacement *= strength;
    wave.dx *= strength;
    wave.dz *= strength;
    return wave;
}
