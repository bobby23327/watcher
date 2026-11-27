uniform int storm_flash_count = 0;
uniform vec4 storm_flash_sources[5];
uniform float storm_flash_energy[5];

vec3 world_discharge_scatter(vec3 world_km) {
    vec3 radiance = discharge_scatter(world_km - lightning_cloud_km);
    for (int i = 0; i < storm_flash_count; i++) {
        vec4 source = storm_flash_sources[i];
        vec3 delta = (world_km - source.xyz) * vec3(1.0, 1.65, 1.0) / source.w;
        float through = 1.0 / (1.0 + dot(delta, delta));
        radiance += vec3(1.36, 1.58, 1.94) * (storm_flash_energy[i] * through * through);
    }
    return radiance;
}
