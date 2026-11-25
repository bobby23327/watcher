uniform vec2 shoal_radii_m = vec2(1.0);
uniform vec2 eddy_center_m = vec2(0.0);
uniform vec2 current_speeds = vec2(0.0);
uniform vec4 eddy_motion = vec4(0.0, 0.0, 0.0, 1.0);
uniform vec2 foam_drift_heading = vec2(0.8105, -0.5858);

vec2 lee_eddy(vec2 p, vec2 wind, float flank) {
	vec2 crosswind = vec2(-wind.y, wind.x);
	float drift = eddy_motion.x * sin(wave_clock * eddy_motion.y + flank);
	vec2 center = wind * (eddy_center_m.x + drift) + crosswind * (eddy_center_m.y * flank);
	vec2 offset = p - center;
	return flank * vec2(-offset.y, offset.x) * eddy_motion.z * exp(-dot(offset, offset) / eddy_motion.w);
}

vec2 shoal_current(vec2 p) {
	vec2 wind = normalize(foam_drift_heading);
	vec2 ellipse = p / shoal_radii_m;
	float radius_sq = max(1.0, dot(ellipse, ellipse));
	vec2 radial = ellipse * inversesqrt(radius_sq);
	vec2 incoming = wind / shoal_radii_m;
	// The potential-flow cylinder diverts transport around both sides of the basalt shoal.
	vec2 deflected = incoming + (incoming - 2.0 * radial * dot(incoming, radial)) / radius_sq;
	vec2 wake = lee_eddy(p, wind, -1.0) + lee_eddy(p, wind, 1.0);
	float speed = mix(current_speeds.x, current_speeds.y, squall);
	return (deflected * shoal_radii_m + wake) * speed;
}
