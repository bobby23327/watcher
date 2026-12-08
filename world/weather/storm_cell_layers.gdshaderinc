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
	CloudLighting light = wall_filtered_cloud_lighting(cloud_lighting(ray), cell_world_position(cell, p), ray);
	if (!cell.compact) {
		vec3 lit = supercell_radiance(cell, p, n, ray, light, distance_km);
		emit_discharge(lit, scatter * exp(-0.007 * distance_km), 1.0);
		return lit;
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
	float haze = physical_atmosphere() ? 1.0 : exp(-distance_km * mix(0.011, 0.029, squall));
	emit_discharge(lit, scatter, haze);
	return physical_atmosphere() ? lit : mix(light.haze, lit, haze);
}

float shaft_veil(vec2 q) {
	float mask = smoothstep(0.26, 1.0, length(q));
	if (mask <= 0.0) { return 0.0; }
	float streak = textureLod(vapor, q * vec2(0.96, 0.41) + cloud_clock * vec2(0.00035, -0.00017), 0.0).r;
	return smoothstep(0.17, 0.72, streak) * mask;
}

vec3 shaft_light(ConvectiveCell cell, vec3 p, vec3 ray, float opacity) {
	vec3 world = cell_world_position(cell, p);
	CloudLighting light = wall_filtered_cloud_lighting(cloud_lighting(ray), world, ray);
	float veil = shaft_veil(slant_to_core(p - RAIN_CORE_KM, core_tilt(cell)).xz);
	float beam = incoming_light(cell, p, cell_frame(cell, light.source));
	float through = (0.22 + 0.35 * veil + 0.43 * (1.0 - opacity)) * (0.38 + 0.62 * rain_forward_lobe(ray, light.source));
	vec3 lit = light.ambient * (0.63 + 0.30 * veil) + 0.12 * light.haze + light.direct * (0.10 + through) * sqrt(beam);
	emit_discharge(lit, world_discharge_scatter(world, ray) * 0.43, 1.0);
	return lit;
}

// Every volume supplies a moment depth. Integrate the ordinary deck only in the gaps
// between surfaces, so a foreground shower can hide a distant front or another cell.
const int MAX_STORM_LAYERS = 11; // cloud + rain for five cells, and one shelf front
const int WALL_LAYER_SLOT = -1;
const int FIELD_RAIN_LAYER_SLOT = -2;
struct StormLayer {
    vec2 hit;
    vec3 scatter;
    int slot;
    bool shaft;
    float rain_end_km;
};

vec4 shade_storm_layer(StormLayer layer, vec3 eye, vec3 ray) {
    ConvectiveCell cell = storm_at(layer.slot);
    vec3 world = eye + ray * layer.hit.x;
    vec3 point = cell_eye(cell, world);
    vec3 outer_discharge = begin_discharge_layer();
    vec3 radiance;
    if (layer.shaft) {
        radiance = shaft_light(cell, point, ray, layer.hit.y);
    } else {
        float optical = layer.hit.y / max(cell.location.z * (1.0 - anomaly), 0.00001);
        radiance = paint_cell(cell, point, ray, layer.hit.x, layer.scatter / max(optical, 0.00001));
    }
    float aerial_transmission;
    vec3 shaded = weather_air_path(radiance, ray, layer.hit.x, aerial_transmission);
    scale_discharge(aerial_transmission);
    if (cloud_wall_front.w > 0.0) {
        // The wall hides daylight, not the discharge inside the storm.
        float daylight = cloud_wall_daylight(world.xz);
        vec3 flash = layer.shaft ? 0.43 * world_discharge_scatter(world, ray) :
            layer.scatter * cell.location.z * (1.0 - anomaly) / max(layer.hit.y, 0.00001);
        shaded *= daylight;
        scale_discharge(daylight);
        emit_discharge(shaded, (1.0 - daylight) * flash, 1.0);
    }
    float fog;
    vec4 color = maritime_fog_layer(layer.hit.y * vec4(shaded, 1.0), eye, ray, layer.hit.x, 1.0, fog);
    end_discharge_layer(outer_discharge, layer.hit.y * fog);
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
    vec2 rain = vec2(0.0);
    if (!rain_field_enabled && legacy_precipitation_enabled) {
        rain = core_rain(cell, origin, heading, hit.y > 0.001 ? hit.x : far_km);
    }
    if (hit.y >= 0.992) { far_km = min(far_km, hit.x); }
    return StormIntersection(rain, hit, flash);
}

vec4 composite_storm_layer(StormLayer layer, vec3 eye, vec3 ray, vec4 color, vec4 wall_rgba) {
    float category = layer.slot == WALL_LAYER_SLOT ? 2.0 : (layer.slot == 0 ? 1.0 : 0.0);
    float opacity = (1.0 - color.a) * layer.hit.y;
    record_cloud_depth(layer.hit.x, opacity, category);
    vec3 outer_discharge = begin_discharge_layer();
    vec4 lit = wall_rgba;
    if (layer.slot == FIELD_RAIN_LAYER_SLOT) {
#ifdef CLOUD_COMPUTE
        record_rain_end(layer.rain_end_km, opacity);
#endif
        lit = shade_cloud_rain(eye, ray, layer.hit);
    } else if (layer.slot >= 0) {
        lit = shade_storm_layer(layer, eye, ray);
    } else {
        composite_wall_discharge();
    }
    end_discharge_layer(outer_discharge, 1.0 - color.a);
    return color + (1.0 - color.a) * lit;
}

int collect_storm_layers(vec3 eye, vec3 ray, inout float far_km, inout StormLayer layers[MAX_STORM_LAYERS], int count) {
    for (int i = 0; i <= storm_neighbor_count; i++) {
        ConvectiveCell cell = storm_at(i);
        if (cell.location.z <= 0.001) { continue; }
        StormIntersection hit = intersect_storm(cell, eye, ray, far_km);
        if (hit.rain.y > 0.001) { layers[count++] = StormLayer(hit.rain, vec3(0.0), i, true, 0.0); }
        if (hit.cloud.y > 0.001) { layers[count++] = StormLayer(hit.cloud, hit.flash, i, false, 0.0); }
    }
    return count;
}

int collect_rain_layers(vec3 eye_km, vec3 ray, vec2 pixel, float limit_km,
        inout StormLayer layers[MAX_STORM_LAYERS], int count) {
    float limit_m = limit_km / KM_PER_METRE;
    if (!rain_field_enabled || limit_m <= rf_handoff_start() || !rain_field_has_rain()) { return count; }
    vec3 eye_m = eye_km / KM_PER_METRE;
    vec2 span = rain_field_trace_span(eye_m, ray, rf_handoff_start(), limit_m);
    if (span.y <= span.x) { return count; }
#ifdef CLOUD_COMPUTE
    float jitter = cloud_march_jitter(pixel);
#else
    float jitter = mix(0.20, 0.80, cloud_march_jitter(pixel));
#endif
    // Both ranges march the combined field once, including where rain sources overlap.
    for (int band = 0; band < 2; band++) {
        bool midrange = band == 0;
        vec2 interval = midrange ? vec2(span.x, min(span.y, MID_RAIN_LIMIT_M)) : vec2(max(span.x, MID_RAIN_LIMIT_M), span.y);
        RainPath rain = trace_rain_band(eye_m, ray, interval, jitter, midrange);
        if (rain.opacity > 0.0) {
            vec2 hit = vec2(KM_PER_METRE * rain.moment_m / rain.opacity, rain.opacity);
            layers[count++] = StormLayer(hit, vec3(0.0), FIELD_RAIN_LAYER_SLOT, false, KM_PER_METRE * rain.end_m);
        }
        if (rain.opacity >= OPAQUE_RAIN) { break; }
    }
    return count;
}

StormLayer take_nearest_layer(inout StormLayer layers[MAX_STORM_LAYERS], int first, int count) {
    int nearest = first;
    for (int i = first + 1; i < count; i++) {
        if (layers[i].hit.x < layers[nearest].hit.x) { nearest = i; }
    }
    StormLayer layer = layers[nearest];
    layers[nearest] = layers[first];
    return layer;
}

vec4 composite_cloud_layers(vec3 eye, vec3 ray, vec2 pixel, float far_km, vec4 wall_rgba, bool has_storms,
        inout StormLayer layers[MAX_STORM_LAYERS], int count) {
    vec4 color = vec4(0.0);
    float start = 0.0;
    // The last interval has no storm surface. Sharing the deck call keeps its marcher from being inlined again.
    for (int i = 0; i <= count; i++) {
        bool tail = i == count;
        StormLayer layer = StormLayer(vec2(far_km, 0.0), vec3(0.0), WALL_LAYER_SLOT, false, 0.0);
        if (!tail) {
            layer = take_nearest_layer(layers, i, count);
        }
        float end = has_storms ? layer.hit.x : min(layer.hit.x, far_km);
        vec3 outer_discharge = begin_discharge_layer();
        vec4 deck = low_clouds(eye, ray, pixel, vec2(start, end));
        end_discharge_layer(outer_discharge, 1.0 - color.a);
        color += (1.0 - color.a) * deck;
        if (tail || (has_storms && color.a >= 0.992)) { break; }
        color = composite_storm_layer(layer, eye, ray, color, wall_rgba);
        if (color.a >= 0.992 || (!has_storms && far_km <= layer.hit.x)) { break; }
        start = layer.hit.x;
    }
    return color;
}

vec4 maritime_clouds(vec3 eye, vec3 ray, vec2 pixel, float limit_km, vec4 wall_rgba, float wall_km) {
    bool has_storms = !(storm_neighbor_count == 0 && storm_cell.z <= 0.001);
    float far_km = wall_rgba.a >= 0.992 ? min(limit_km, wall_km) : limit_km;
    StormLayer layers[MAX_STORM_LAYERS];
    int count = 0;
    if (wall_rgba.a > 0.0 && (!has_storms || wall_km <= far_km)) {
        layers[count++] = StormLayer(vec2(wall_km, wall_rgba.a), vec3(0.0), WALL_LAYER_SLOT, false, 0.0);
    }
    if (has_storms) { count = collect_storm_layers(eye, ray, far_km, layers, count); }
    count = collect_rain_layers(eye, ray, pixel, far_km, layers, count);
    return composite_cloud_layers(eye, ray, pixel, far_km, wall_rgba, has_storms, layers, count);
}
