const vec2 SHORE_SOFT_CONTACT_M = vec2(0.02, 0.62);
const float ROCK_DEFLECTION_M = 1.25;
const float ROCK_SECTION_BLEND = 0.85;
const float FULL_CONTACT_HEIGHT_M = 7.0;
const float VEIL_DRAG = 0.83;
const float VEIL_MAX_DRIFT_M = 41.0;

vec3 spray_orbit(vec2 p) {
    float t = clamp((impact_clock - fft_sea_times.x) / max(0.001, fft_sea_times.y - fft_sea_times.x), 0.0, 1.0);
    vec2 uv = (p - swell_shelter_domain.xy) * swell_shelter_domain.zw;
    float exposure = 1.0;
    if (swell_shelter_domain.z > 0.0 && all(equal(uv, clamp(uv, vec2(0.0), vec2(1.0))))) exposure = swell_transmission(uv);
    vec3 long_wave = fft_interpolated_field(fft_tile_uv(p, FFT_DOMAIN_M.x, 0.0), t) * exposure * fft_sea_gains.x;
    vec3 wind_wave = fft_interpolated_field(fft_tile_uv(p, FFT_DOMAIN_M.y, FFT_TILE_ROWS), t) * fft_sea_gains.y;
    return special_sea_orbit(p, impact_clock, long_wave + wind_wave + cross_sea_displacement(p));
}

float spray_water_height(vec2 p) {
    vec3 orbit = spray_orbit(p);
    if (orbital_steepness > 0.0) orbit = spray_orbit(p - orbital_steepness * orbit.xz);
    return u_TideLevel + offshore_rise_m * coastal_bed_sample(p).b + orbit.y + particle_wave_surface(p, impact_clock).x;
}

float rock_section_weight(vec3 coast) {
    vec2 uv = (coast.xz - rock_chart.xy) * rock_chart.zw;
    if (rock_chart.z <= 0.0 || any(notEqual(uv, clamp(uv, vec2(0.0), vec2(1.0))))) return 0.0;
    vec3 size = vec3(textureSize(rock_waterlines, 0));
    float layer = (coast.y - rock_slices.x) * rock_slices.y;
    vec2 interior = min(uv, 1.0 - uv) * size.xy;
    float boundary = min(min(interior.x, interior.y), min(layer, size.z - 1.0 - layer));
    return smoothstep(0.0, ROCK_SECTION_BLEND, boundary);
}

float spray_land_gap(vec3 coast) {
    float weight = rock_section_weight(coast);
    if (weight >= 1.0) return rock_section(coast.xz, coast.y).x;
    vec2 uv = survey_uv(coast.xz, textureSize(coastal_bed, 0));
    float height_gap = ROCK_DISTANCE_BAND_M;
    if (coastal_grid.x > 0.0 && !outside_coastal_survey(uv))
        height_gap = clamp(coast.y - coastal_bed_sample(coast.xz).a, -ROCK_DISTANCE_BAND_M, ROCK_DISTANCE_BAND_M);
    if (weight <= 0.0) return height_gap;
    return mix(height_gap, rock_section(coast.xz, coast.y).x, weight);
}

vec3 keep_surge_off_rock(vec3 coast) {
    if (rock_chart.z <= 0.0) return coast;
    vec3 section = rock_section(coast.xz, coast.y);
    float shallows = smoothstep(-ROCK_DEFLECTION_M, -0.45, section.x);
    float push = max(0.0, SHORE_SOFT_CONTACT_M.y - section.x) * shallows;
    coast.xz += section.yz * (min(push, ROCK_DEFLECTION_M) * rock_section_weight(coast));
    return coast;
}

vec3 seaward_wind(vec3 wind, vec3 outward) {
    return wind - outward * min(0.0, dot(wind, outward));
}

float surge_side() {
    float favored = abs(shore_slide) > 0.22 ? sign(shore_slide) : (seed < 0.48 ? -1.0 : 1.0);
    return lane == SURGE_FLANK ? -favored : favored;
}

vec2 surge_aspect() {
    if (form == SURGE_FAN) return vec2(1.23, 0.72);
    if (form == SURGE_SLANT) return vec2(1.03, 0.76);
    if (form == SURGE_REEF) return vec2(0.91, 0.84);
    if (form == SURGE_SPILL) return vec2(1.18, 0.48);
    return vec2(1.0);
}

vec2 surge_dimensions() {
    float width_variation = mix(0.79, 1.17, fract(seed * 5.37));
    if (lane == SURGE_APRON)
        return mix(SMALL_APRON_SIZE_M, LARGE_APRON_SIZE_M, throw_scale) * vec2(width_variation, 1.0) / SURGE_ATLAS_COVERAGE;
    vec2 size = mix(SMALL_WING_SIZE_M, LARGE_WING_SIZE_M, throw_scale) * surge_aspect();
    size *= vec2(width_variation, mix(0.85, 1.12, seed));
    if (lane == SURGE_FLANK) size *= mix(vec2(0.53, 0.39), vec2(0.94, 0.88), fract(seed * 2.9));
    return size / SURGE_ATLAS_COVERAGE;
}

float to_surface(vec3 world) {
    vec3 coast = (coast_from_world * vec4(world, 1.0)).xyz;
    return spray_water_height(coast.xz) - coast.y;
}

vec3 surge_apron(vec2 plane, float crown, mat3 frame, vec3 outward, vec3 origin) {
    float pour = smoothstep(0.27, 0.76, life);
    vec3 tangent = normalize(frame[0] + cross(WORLD_UP, outward) * shore_slide * 0.35);
    float travel = (0.48 + pour * mix(2.50, 8.6, throw_scale));
    vec3 runout = outward * (travel + crown * pour * mix(1.2, 4.2, throw_scale));
    runout += tangent * (plane.x * mix(0.72, 1.35, pour) + 2.0 * shore_slide * pour);
    float level = mix(0.0, to_surface(origin + runout), smoothstep(0.05, 0.55, life));
    return runout + WORLD_UP * (level + plane.y * mix(1.0, 0.21, pour));
}

vec3 surge_wing(vec2 uv, vec2 plane, float crown, mat3 frame, vec3 outward, vec3 wind, float age) {
    float falling = smoothstep(0.29, 0.86, life);
    vec3 tangent = cross(WORLD_UP, outward);
    float side = surge_side();
    vec3 fan_axis = normalize(frame[0] + tangent * dot(frame[0], tangent) * 0.46);
    vec3 vertical = normalize(mix(WORLD_UP, frame[1], 0.27));
    float bow = 4.0 * clamp(uv.x, 0.0, 1.0) * clamp(1.0 - uv.x, 0.0, 1.0);
    float curl = 0.45 + crown * mix(0.78, 6.3, throw_scale) * mix(0.62, 1.21, falling);
    curl += bow * crown * mix(0.32, 2.4, throw_scale);
    float spread = 0.36 + crown * mix(0.78, 4.2, throw_scale) + falling * throw_scale;
    if (form == SURGE_SLANT || form == SURGE_REEF) spread *= 1.36;
    vec3 wind_drift = seaward_wind(wind, outward) * (0.018 * age * age * crown);
    return fan_axis * plane.x + vertical * plane.y + outward * curl + tangent * (side * spread) + wind_drift;
}

vec3 surge_offset(vec2 uv, vec3 outward, mat3 frame, vec3 wind, float age, vec3 origin) {
    vec2 plane = vec2(uv.x - 0.5, ATLAS_WATERLINE_V - uv.y) * surge_dimensions();
    float crown = max(ATLAS_WATERLINE_V - uv.y, 0.0) / SURGE_ATLAS_COVERAGE;
    if (lane == SURGE_APRON) return surge_apron(plane, crown, frame, outward, origin);
    return surge_wing(uv, plane, crown, frame, outward, wind, age);
}

vec3 surge_veil(vec2 uv, vec3 outward, mat3 frame, vec3 wind, float age, vec3 origin) {
    vec3 tangent = cross(WORLD_UP, outward);
    vec3 launch = outward * mix(1.05, 3.75, throw_scale) + tangent * shore_slide * 2.1;
    vec3 drift = flight(launch, seaward_wind(wind, outward) * mix(0.18, 0.46, throw_scale), VEIL_DRAG, age);
    drift *= min(1.0, VEIL_MAX_DRIFT_M / max(length(drift), 0.01));
    float settling = smoothstep(0.08, 0.96, life);
    vec2 span = mix(vec2(3.6, 1.4), vec2(18.5, 8.8), throw_scale) * mix(0.64, 1.40, life);
    span.y *= mix(1.0, 0.54, settling);
    float loft = mix(0.24, 4.7, throw_scale) * (1.0 - settling);
    float y = to_surface(origin + drift) + loft;
    return drift + WORLD_UP * y + frame[0] * ((uv.x - 0.5) * span.x) + frame[1] * ((0.5 - uv.y) * span.y);
}
