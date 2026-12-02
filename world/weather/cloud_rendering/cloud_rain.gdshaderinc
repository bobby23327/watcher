const float MID_RAIN_LIMIT_M = 1000.0;
const float MID_RAIN_INTERVALS = 4.0;
const float FAR_RAIN_STEP_M = 850.0;
const vec2 FAR_RAIN_INTERVALS = vec2(6.0, 32.0);
const float OPAQUE_RAIN = 0.992;
const vec3 RAIN_SCATTER_TINT = vec3(0.80, 0.87, 0.94);

struct RainPath {
	float moment_m;
	float opacity;
	float end_m;
};

float mean_rain_handoff(vec2 interval_m) {
	// Within the split handoff interval, Simpson's rule integrates the cubic ramp exactly.
	return (rf_handoff(interval_m.x) + 4.0 * rf_handoff(0.5 * (interval_m.x + interval_m.y))
			+ rf_handoff(interval_m.y)) / 6.0;
}

RainPath trace_rain_band(vec3 eye_m, vec3 ray, vec2 span_m, float jitter, bool midrange) {
	RainPath rain = RainPath(0.0, 0.0, 0.0);
	if (span_m.y <= span_m.x) { return rain; }
	float ramp_end = min(span_m.y, rf_handoff_end());
	bool has_handoff = midrange && ramp_end > span_m.x;
	float start_m = has_handoff ? ramp_end : span_m.x;
	float length_m = span_m.y - start_m;
	float count = midrange ? MID_RAIN_INTERVALS - float(has_handoff) :
			clamp(ceil(length_m / FAR_RAIN_STEP_M), FAR_RAIN_INTERVALS.x, FAR_RAIN_INTERVALS.y);
	float stretch = midrange ? 0.0 : max(0.0, 1.0 - FAR_RAIN_STEP_M * count / length_m);
	for (int i = has_handoff ? -1 : 0; i < int(count); i++) {
		bool handoff = i < 0;
		vec2 interval_m = handoff ? vec2(span_m.x, ramp_end) : start_m + cloud_step_interval(i, count, length_m, stretch);
		if (interval_m.y <= interval_m.x || rain.opacity >= OPAQUE_RAIN) { break; }
		float t = mix(interval_m.x, interval_m.y, jitter);
		float segment_m = (interval_m.y - interval_m.x) * (handoff ? mean_rain_handoff(interval_m) : 1.0);
		float depth = rain_field_extinction(eye_m + ray * t) * segment_m;
		float weight = (1.0 - rain.opacity) * (1.0 - exp(-depth));
		rain.moment_m += t * weight;
		rain.opacity += weight;
		if (weight > 0.0) { rain.end_m = interval_m.y; }
	}
	return rain;
}

vec3 cloud_rain_flash(vec3 eye_km, vec3 ray, float distance_km, vec3 point_km) {
	if (!discharge_active()) { return vec3(0.0); }
	vec3 cell = 0.43 * world_discharge_scatter(point_km, ray);
	float cover = cloud_wall_cover(point_km.xz);
	if (cover <= 0.0) { return cell; }
	vec3 wall = wall_discharge_scatter(eye_km, ray, vec2(0.0), vec2(0.0), vec2(distance_km, 1.0), vec3(0.0, -1.0, 0.0));
	return mix(cell, wall, cover);
}

vec4 shade_cloud_rain(vec3 eye_km, vec3 ray, vec2 hit) {
	vec3 point_km = eye_km + ray * hit.x;
	CloudLighting light = wall_filtered_cloud_lighting(cloud_lighting(ray), point_km, ray);
	float forward = atmosphere_rain_directionality * rain_forward_lobe(ray, light.source);
	vec3 ambient = RAIN_SCATTER_TINT * (0.63 * light.ambient + 0.27 * light.haze);
	vec3 direct = light.direct * (0.04 + 0.22 * forward);
	float sky = wall_sky_transmission(point_km.xz);
	vec3 radiance = weather_air_path(sky * (ambient + sky * direct), ray, hit.x);
	float transmitted;
	vec4 layer = maritime_fog_layer(vec4(radiance, 1.0) * hit.y, eye_km, ray, hit.x, 1.0, transmitted);
	emit_discharge(layer.rgb, cloud_rain_flash(eye_km, ray, hit.x, point_km) * (hit.y * transmitted), 1.0);
	return layer;
}
