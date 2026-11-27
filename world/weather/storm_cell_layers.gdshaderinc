vec3 cell_normal(ConvectiveCell cell, vec3 p) {
	const float relief = 0.19;
	vec2 d = vec2(relief, -relief);
	vec3 grad = d.xyy * cell_distance(cell, p + d.xyy) + d.yyx * cell_distance(cell, p + d.yyx)
		+ d.yxy * cell_distance(cell, p + d.yxy) + d.xxx * cell_distance(cell, p + d.xxx);
	return grad / max(length(grad), 0.001);
}

vec3 supercell_radiance(ConvectiveCell cell, vec3 p, vec3 n, vec3 ray, CloudLighting light, float distance_km) {
	// The view marcher returns a point inside the visible skin. Start the light rays at its surface.
	vec3 skin = p + 0.25 * n;
	vec3 sun = cell_frame(cell, light.source);
	float optical_depth = incoming_optical_depth(cell, skin, sun);
	float beam = exp(-optical_depth);
	float sky = incoming_light(cell, skin, normalize(vec3(n.x + 0.16, 0.73, n.z + 0.08)));
	vec2 side = 0.85 * n.xz - 0.55 * sun.xz + vec2(-0.14, 0.11);
	float horizon = incoming_light(cell, skin, normalize(vec3(side.x, 0.07, side.y)));
	float incidence = clamp(0.48 + 0.52 * dot(n, sun), 0.0, 1.0);
	float forward = pow(max(dot(cell_frame(cell, ray), sun), 0.0), 5.0);
	// Secondary scattering loses contrast more slowly than the unscattered beam.
	vec3 diffuse = light.ambient * (0.19 + 0.98 * sqrt(sky) + 0.51 * sqrt(horizon));
	diffuse += light.haze * (0.025 + 0.08 * horizon) * max(-n.y, 0.0);
	vec3 lit = diffuse + light.direct * cloud_multiple_scattering(optical_depth, light.phase)
			* (0.28 + incidence * (0.50 + 0.13 * forward)) * cloud_powder(1.0 - beam);
	vec3 air = mix(light.ambient * 0.72, light.haze, 0.5 * (sqrt(beam) + sqrt(sky)));
	return physical_atmosphere() ? lit : mix(air, lit, exp(-0.007 * distance_km));
}

vec3 paint_cell(ConvectiveCell cell, vec3 p, vec3 ray, float distance_km, vec3 scatter) {
	vec3 n = cell_normal(cell, p);
	CloudLighting light = cloud_lighting(ray);
	if (!cell.compact) {
		return supercell_radiance(cell, p, n, ray, light, distance_km) + scatter * exp(-0.007 * distance_km);
	}
	vec3 sun = cell_frame(cell, light.source);
	float diffuse = smoothstep(-0.32, 0.82, dot(n, sun));
	float open_sky = smoothstep(-1.4, 1.3, cell_distance(cell, p + 2.3 * sun));
	float crown = smoothstep(1.5, 12.0, p.y);
	float sky_view = smoothstep(-0.95, 0.70, n.y);
	vec3 shade = light.ambient * mix(vec3(0.41, 0.40, 0.55), vec3(1.16, 1.14, 1.20), crown)
			* (0.54 + 0.46 * sky_view);
	float rim = pow(1.0 - abs(dot(n, cell_frame(cell, ray))), 2.5);
	vec3 lit = shade + light.direct * (0.035 + 0.85 * diffuse + 0.16 * rim) * cloud_multiple_scattering(-log(max(open_sky, 0.0001)), light.phase);
	lit = mix(light.haze * vec3(0.35, 0.42, 0.51), lit, smoothstep(0.95, 1.38, p.y));
	lit += scatter;
	float haze = exp(-distance_km * mix(0.011, 0.029, squall));
	return physical_atmosphere() ? lit : mix(light.haze, lit, haze);
}

vec3 shaft_light(ConvectiveCell cell, vec3 p, vec3 ray, float opacity) {
	CloudLighting light = cloud_lighting(ray);
	vec2 q = slant_to_core(p - RAIN_CORE_KM, core_tilt(cell)).xz;
	float streak = textureLod(vapor, q * vec2(0.96, 0.41) + cloud_clock * vec2(0.00035, -0.00017), 0.0).r;
	float veil = smoothstep(0.17, 0.72, streak) * smoothstep(0.26, 1.0, length(q));
	float beam = incoming_light(cell, p, cell_frame(cell, light.source));
	float through = (0.22 + 0.35 * veil + 0.43 * (1.0 - opacity)) * (0.38 + 0.62 * rain_forward_lobe(ray, light.source));
	return light.ambient * (0.63 + 0.30 * veil) + 0.12 * light.haze + light.direct * (0.10 + through) * sqrt(beam)
			+ world_discharge_scatter(cell_world_position(cell, p)) * 0.43;
}

vec3 weather_air_path(vec3 radiance, vec3 ray, float distance_km) {
	return physical_atmosphere() ? receive_aerial_perspective(radiance, ray, distance_km) : radiance;
}

// Every volume supplies a moment depth. Integrate the ordinary deck only in the gaps
// between surfaces, so a foreground shower can hide a distant front or another cell.
const int MAX_STORM_LAYERS = 11; // cloud + rain for five cells, and one shelf front
struct StormLayer {
    vec2 hit;
    vec3 scatter;
    int slot;
    bool shaft;
};

vec4 shade_storm_layer(StormLayer layer, vec3 eye, vec3 ray) {
    ConvectiveCell cell = storm_at(layer.slot);
    vec3 point = cell_eye(cell, eye + ray * layer.hit.x);
    vec3 radiance;
    if (layer.shaft) {
        radiance = shaft_light(cell, point, ray, layer.hit.y);
    } else {
        float optical = layer.hit.y / max(cell.location.z * (1.0 - anomaly), 0.00001);
        radiance = paint_cell(cell, point, ray, layer.hit.x, layer.scatter / max(optical, 0.00001));
    }
    vec3 world = eye + ray * layer.hit.x;
    vec3 shaded = weather_air_path(radiance, ray, layer.hit.x);
    if (cloud_wall_front.w > 0.0) {
        float daylight = cloud_wall_daylight(world.xz);
        vec3 flash = layer.shaft ? 0.43 * world_discharge_scatter(world) :
            layer.scatter * cell.location.z * (1.0 - anomaly) / max(layer.hit.y, 0.00001);
        shaded = mix(flash, shaded, daylight);
    }
    return layer.hit.y * vec4(shaded, 1.0);
}

vec4 wall_over_cloud_deck(vec3 eye, vec3 ray, vec2 pixel, float far_km, vec4 wall_rgba, float wall_km) {
    vec4 color = low_clouds(eye, ray, pixel, vec2(0.0, min(wall_km, far_km)));
    record_cloud_depth(wall_km, (1.0 - color.a) * wall_rgba.a, 2.0);
    color += (1.0 - color.a) * wall_rgba;
    if (color.a < 0.992 && far_km > wall_km) {
        color += (1.0 - color.a) * low_clouds(eye, ray, pixel, vec2(wall_km, far_km));
    }
    return color;
}

struct StormIntersection {
    vec2 rain;
    vec2 cloud;
    vec3 flash;
};

StormIntersection intersect_storm(ConvectiveCell cell, vec3 eye, vec3 ray, inout float far_km) {
    vec3 origin = cell_eye(cell, eye), heading = cell_frame(cell, ray), flash;
    vec2 hit = trace_cell_volume(cell, origin, heading, far_km, flash);
    vec2 rain = core_rain(cell, origin, heading, hit.y > 0.001 ? hit.x : far_km);
    if (hit.y >= 0.992) { far_km = min(far_km, hit.x); }
    return StormIntersection(rain, hit, flash);
}

vec4 composite_storm_layer(StormLayer layer, vec3 eye, vec3 ray, vec2 pixel, float start, vec4 color, vec4 wall_rgba) {
    color += (1.0 - color.a) * low_clouds(eye, ray, pixel, vec2(start, layer.hit.x));
    if (color.a >= 0.992) { return color; }
    float category = layer.slot < 0 ? 2.0 : (layer.slot == 0 ? 1.0 : 0.0);
    record_cloud_depth(layer.hit.x, (1.0 - color.a) * layer.hit.y, category);
    vec4 lit = wall_rgba;
    if (layer.slot >= 0) { lit = shade_storm_layer(layer, eye, ray); }
    return color + (1.0 - color.a) * lit;
}

vec4 ordered_storms(vec3 eye, vec3 ray, vec2 pixel, float far_km, vec4 wall_rgba, float wall_km) {
    StormLayer layers[MAX_STORM_LAYERS];
    int count = 0;
    if (wall_rgba.a > 0.0 && wall_km <= far_km) {
        layers[count++] = StormLayer(vec2(wall_km, wall_rgba.a), vec3(0.0), -1, false);
    }
    for (int i = 0; i <= storm_neighbor_count; i++) {
        ConvectiveCell cell = storm_at(i);
        if (cell.location.z <= 0.001) { continue; }
        StormIntersection hit = intersect_storm(cell, eye, ray, far_km);
        if (hit.rain.y > 0.001) { layers[count++] = StormLayer(hit.rain, vec3(0.0), i, true); }
        if (hit.cloud.y > 0.001) { layers[count++] = StormLayer(hit.cloud, hit.flash, i, false); }
    }
    vec4 color = vec4(0.0);
    float start = 0.0;
    for (int j = 0; j < count; j++) {
        int nearest = j;
        for (int k = j + 1; k < count; k++) {
            if (layers[k].hit.x < layers[nearest].hit.x) { nearest = k; }
        }
        StormLayer layer = layers[nearest];
        layers[nearest] = layers[j];
        color = composite_storm_layer(layer, eye, ray, pixel, start, color, wall_rgba);
        if (color.a >= 0.992) { return color; }
        start = layer.hit.x;
    }
    return color + (1.0 - color.a) * low_clouds(eye, ray, pixel, vec2(start, far_km));
}

vec4 maritime_clouds(vec3 eye, vec3 ray, vec2 pixel, float limit_km, vec4 wall_rgba, float wall_km) {
    bool lone_deck = storm_neighbor_count == 0 && storm_cell.z <= 0.001;
    if (lone_deck && wall_rgba.a <= 0.0) { return low_clouds(eye, ray, pixel, vec2(0.0, limit_km)); }
    float far_km = wall_rgba.a >= 0.992 ? min(limit_km, wall_km) : limit_km;
    if (lone_deck) { return wall_over_cloud_deck(eye, ray, pixel, far_km, wall_rgba, wall_km); }
    return ordered_storms(eye, ray, pixel, far_km, wall_rgba, wall_km);
}

vec4 maritime_clouds(vec3 eye, vec3 ray, vec2 pixel, float limit_km) {
    return maritime_clouds(eye, ray, pixel, limit_km, vec4(0.0), limit_km);
}
