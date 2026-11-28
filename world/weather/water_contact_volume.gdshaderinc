#ifndef WATER_CONTACT_VOLUME
#define WATER_CONTACT_VOLUME
uniform sampler2D contact_upper : hint_default_black, repeat_disable, filter_nearest;
uniform sampler2D contact_lower : hint_default_black, repeat_disable, filter_nearest;
uniform sampler2D contact_body_domains : hint_default_black, repeat_disable, filter_nearest;
uniform ivec2 contact_atlas_layout = ivec2(0);
uniform vec4 contact_coast_bounds = vec4(0.0);
const float CONTACT_IMMERSION_RAMP_M = 0.15;

bool volume_contact_footprint(vec2 p) {
	return contact_atlas_layout.x > 0 && all(greaterThanEqual(p, contact_coast_bounds.xy))
			&& all(lessThanEqual(p, contact_coast_bounds.zw));
}

float contact_column(ivec2 pixel, int side, float water, float ramp) {
	vec2 top = texelFetch(contact_upper, pixel, 0).rg;
	vec2 bottom = texelFetch(contact_lower, ivec2(pixel.x, side - 1 - pixel.y), 0).rg;
	if (min(top.y, bottom.y) < 0.5) return 0.0;
	return smoothstep(0.0, ramp, top.x - water) * smoothstep(0.0, ramp, water - bottom.x);
}

float contact_in_body(ivec2 tile, vec3 coast, int side) {
	vec4 body = texelFetch(contact_body_domains, tile, 0);
	vec3 local = (coast - body.xyz) / body.w + 0.5;
	if (any(lessThanEqual(local, vec3(0))) || any(greaterThanEqual(local, vec3(1)))) return 0.0;
	int tile_side = side / contact_atlas_layout.y;
	vec2 texel = (vec2(tile) + local.xz) * float(tile_side) - 0.5;
	ivec2 lo = tile * tile_side, hi = lo + tile_side - 1;
	ivec2 p = ivec2(floor(texel));
	vec2 t = fract(texel);
	float ramp = CONTACT_IMMERSION_RAMP_M / body.w;
	// Interpolate coverage after testing each vertical ray so silhouette texels cannot invent a floor or ceiling.
	float a = contact_column(clamp(p, lo, hi), side, local.y, ramp);
	float b = contact_column(clamp(p + ivec2(1, 0), lo, hi), side, local.y, ramp);
	float c = contact_column(clamp(p + ivec2(0, 1), lo, hi), side, local.y, ramp);
	float d = contact_column(clamp(p + ivec2(1), lo, hi), side, local.y, ramp);
	return mix(mix(a, b, t.x), mix(c, d, t.x), t.y);
}

float volume_contact_foam(vec2 p, float surface_y) {
	if (!volume_contact_footprint(p)) return 0.0;
	float wet = 0.0;
	int side = textureSize(contact_upper, 0).x;
	for (int i = 0; i < contact_atlas_layout.x; i++) {
		ivec2 tile = ivec2(i % contact_atlas_layout.y, i / contact_atlas_layout.y);
		wet = max(wet, contact_in_body(tile, vec3(p.x, surface_y, p.y), side));
	}
	return wet;
}
#endif
