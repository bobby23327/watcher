const vec2 CURRENT_SPEED_METERS_PER_SECOND = vec2(0.96, 2.05);
const vec2 EDDY_CENTER_METERS = vec2(36.0, 14.0);
const float EDDY_WANDER_METERS = 4.0;
const float EDDY_WANDER_FREQUENCY = 0.11;
const float EDDY_SPIN_PER_SECOND = 0.18;
const float EDDY_RADIUS_SQUARED = 210.0;
uniform vec2 foam_drift_heading = vec2(0.8105, -0.5858);

vec2 lee_eddy(vec2 p, vec2 wind, float flank) {
	vec2 crosswind = vec2(-wind.y, wind.x);
	float drift = EDDY_WANDER_METERS * sin(wave_clock * EDDY_WANDER_FREQUENCY + flank);
	vec2 center = wind * (EDDY_CENTER_METERS.x + drift) + crosswind * (EDDY_CENTER_METERS.y * flank);
	vec2 offset = p - center;
	return flank * vec2(-offset.y, offset.x) * EDDY_SPIN_PER_SECOND * exp(-dot(offset, offset) / EDDY_RADIUS_SQUARED);
}

vec2 shoal_current(vec2 p) {
	vec2 wind = normalize(foam_drift_heading);
	vec2 ellipse = p / SHOAL_RADII_METERS;
	float radius_sq = max(1.0, dot(ellipse, ellipse));
	vec2 radial = ellipse * inversesqrt(radius_sq);
	vec2 incoming = wind / SHOAL_RADII_METERS;
	// The potential-flow cylinder diverts transport around both sides of the basalt shoal.
	vec2 deflected = incoming + (incoming - 2.0 * radial * dot(incoming, radial)) / radius_sq;
	vec2 wake = lee_eddy(p, wind, -1.0) + lee_eddy(p, wind, 1.0);
	float speed = mix(CURRENT_SPEED_METERS_PER_SECOND.x, CURRENT_SPEED_METERS_PER_SECOND.y, squall);
	return (deflected * SHOAL_RADII_METERS + wake) * speed;
}
