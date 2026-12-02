#ifdef HLOD_DITHER
instance uniform float hlod_progress : hint_range(0.0, 1.0) = 0.0;
uniform bool is_mid = false;

float island_threshold(vec2 screen_pixel) {
	// Use the same screen-space threshold on both meshes so a covered pixel has one owner.
	vec2 pixel = floor(screen_pixel);
	return fract(52.9829189 * fract(dot(pixel, vec2(0.06711056, 0.00583715))));
}
#endif

void fragment() {
#ifdef HLOD_DITHER
	bool mid_pixel = island_threshold(FRAGCOORD.xy) < hlod_progress;
	if (mid_pixel != is_mid) {
		discard;
	}
#endif
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	ALBEDO = COLOR.rgb;
	ROUGHNESS = UV.x;
	METALLIC = UV.y;
	land_specular = SPECULAR;
	land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point);
}
