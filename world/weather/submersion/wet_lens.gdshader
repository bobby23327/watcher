shader_type canvas_item;
render_mode unshaded, blend_disabled;

uniform sampler2D scene : hint_screen_texture, repeat_disable, filter_linear;
uniform float film_age = 0.0;
uniform float water_distortion : hint_range(0.0, 1.0) = 1.0;
uniform float dry_fraction : hint_range(0.0, 1.0) = 0.0;
uniform float coverage : hint_range(0.0, 1.0) = 1.0;
uniform float pattern_seed = 0.0;
uniform bool plunging = false;
uniform bool wet_history = false;
uniform bool show_waterline = false;
uniform sampler2D wet_map : repeat_disable, filter_linear;
uniform sampler2D grain : repeat_enable, filter_linear;
uniform vec4 corner_depth_m;
uniform vec2 buoyancy_screen = vec2(0.0, -1.0);
uniform float dispersion_pixels : hint_range(0.0, 1.5, 0.05) = 0.65;
uniform float meniscus_width_heights : hint_range(0.003, 0.020, 0.001) = 0.008;
const vec3 MENISCUS_ABSORPTION = vec3(0.32, 0.21, 0.15);
const float SHEET_BLUR_HEIGHTS = 0.0125;

vec3 drop_noise(vec2 cell) {
	vec3 p = fract(vec3(cell.xyx) * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.xxy + p.yzz) * p.zyx);
}

// Signed distance to the wave crossing the near plane, in screen heights.
vec3 meniscus(vec2 uv, vec2 p, float aspect, out vec2 blur_step) {
	float depth = mix(mix(corner_depth_m.x, corner_depth_m.y, uv.x), mix(corner_depth_m.z, corner_depth_m.w, uv.x), uv.y);
	vec2 gradient = vec2(mix(corner_depth_m.y - corner_depth_m.x, corner_depth_m.w - corner_depth_m.z, uv.y) / aspect,
			mix(corner_depth_m.z - corner_depth_m.x, corner_depth_m.w - corner_depth_m.y, uv.x));
	float slope = length(gradient);
	vec2 normal = gradient / max(slope, 0.001);
	float along = dot(p, vec2(normal.y, -normal.x));
	float distance_h = depth / max(slope, 0.001) + 0.0025 * sin(37.0 * along + 0.8 * sin(79.0 * along));
	float lip = exp(-abs(distance_h) / 0.009);
	// The thickest part of the curved film sits just inside the water. Both shoulders taper to clear.
	float across_film = distance_h / meniscus_width_heights;
	float thickness = smoothstep(-0.45, 0.55, across_film) * (1.0 - smoothstep(0.55, 1.85, across_film));
	float facing = smoothstep(0.004, 0.026, slope);
	float focus = 1.0 - smoothstep(0.0, 0.025, abs(distance_h));
	blur_step = normal / vec2(aspect, 1.0) * (0.0075 * focus * facing);
	return vec3(normal * (0.005 * lip - 0.002 * thickness), thickness) * facing;
}

// Air entrained beside the eye separates into rising pockets of two sizes.
vec3 bubble_layer(vec2 p, float rows, float speed, float density, float pixel) {
	vec2 grid = (p - buoyancy_screen * film_age * speed) * rows;
	float column = floor(grid.x);
	grid.y += drop_noise(vec2(column, pattern_seed)).y;
	vec3 r = drop_noise(floor(grid) + vec2(rows, pattern_seed));
	vec2 centre = 0.30 + 0.40 * r.yz;
	centre.x += 0.036 * sin(r.z * TAU + film_age * 10.0);
	float radius = mix(0.045, 0.19, r.y * r.y);
	vec2 local = (fract(grid) - centre) / (radius * vec2(1.13, 0.94));
	float radial = length(local);
	float aa = clamp(pixel * rows / radius, 0.035, 0.5);
	float cap = 1.0 - smoothstep(1.0 - aa, 1.0 + aa, radial);
	float wet = cap * step(r.x, density) * coverage * (1.0 - smoothstep(0.35 + 0.2 * r.z, 1.0, dry_fraction));
	return vec3(-local * mix(0.30, 1.0, smoothstep(0.4, 1.0, radial)), 1.0) * wet;
}

vec3 focus_scene(vec2 uv, vec2 pixel, float aspect, vec2 blur_step, float swept) {
	vec3 centre = textureLod(scene, uv, 0.0).rgb;
	vec2 metric = vec2(aspect, 1.0);
	float edge_radius = length(blur_step * metric);
	float trail_radius = min(0.009, 12.0 * pixel.y) * swept;
	float radius = max(edge_radius, trail_radius);
	if (radius < 0.25 * pixel.y) return centre;
	vec2 normal = edge_radius > 0.00001 ? blur_step * metric / edge_radius : vec2(0.8, 0.6);
	vec2 across = normal * radius / metric;
	vec2 along = vec2(-normal.y, normal.x) * max(0.45 * edge_radius, 0.85 * trail_radius) / metric;
	return 0.24 * centre + 0.19 * (textureLod(scene, uv - across, 0.0).rgb + textureLod(scene, uv + across, 0.0).rgb
			+ textureLod(scene, uv - along, 0.0).rgb + textureLod(scene, uv + along, 0.0).rgb);
}

vec3 refract_film(vec2 screen, vec2 pixel, float aspect, vec2 offset, vec3 beads, vec2 blur_step, float swept) {
	vec2 margin = 0.5 * pixel;
	vec2 uv = clamp(screen - offset / vec2(aspect, 1.0), margin, vec2(1.0) - margin);
	vec3 light = focus_scene(uv, pixel, aspect, blur_step, swept);
	if (beads.z > 0.0) {
		float rim = smoothstep(0.16, 0.87, length(beads.xy));
		vec2 split = beads.xy * rim * dispersion_pixels * pixel;
		light.r = textureLod(scene, clamp(uv + split, margin, vec2(1.0) - margin), 0.0).r;
		light.b = textureLod(scene, clamp(uv - split, margin, vec2(1.0) - margin), 0.0).b;
		float facing = dot(beads.xy, vec2(-0.42, -0.91));
		vec2 bounce = (vec2(0.0, -0.09) + 0.07 * beads.xy) / vec2(aspect, 1.0);
		vec3 reflected = textureLod(scene, clamp(screen + bounce, margin, vec2(1.0) - margin), 0.0).rgb;
		light = mix(light, reflected, 0.32 * rim);
		light *= 1.0 - 0.025 * beads.z - 0.18 * rim * smoothstep(0.0, 0.7, -facing);
		float glint = smoothstep(0.32, 0.78, facing) * rim;
		light += glint * (0.52 * reflected + 0.04 * sqrt(max(light, vec3(0.0))));
	}
	return light;
}

// Work in screen heights so the same drop keeps its optical shape across render resolutions.
vec3 runoff_light(vec2 uv, vec2 pixel, vec3 wet, vec2 grad, float aspect) {
	float roughness = textureLod(grain, uv * vec2(aspect, 1.0) * 5.5, 0.0).r;
	float sheet = wet.r * smoothstep(0.05 + 0.20 * roughness, 0.33 + 0.16 * roughness, wet.r);
	float trail = smoothstep(0.018 + roughness * 0.09, 0.21 + roughness * 0.12, wet.g) * wet.g;
	float thickness = sheet + trail * 0.65 + wet.b;
	vec2 normal = clamp(grad * 0.022, vec2(-1.0), vec2(1.0));
	vec2 shift = normal * mix(0.002, 0.011, wet.b) / vec2(aspect, 1.0);
	vec2 bent = uv - shift + vec2(0.0, sheet * 0.002);
	if (thickness <= 0.001) return textureLod(scene, uv, 0.0).rgb;
	float runoff_blur = trail * 0.80 * (1.0 - wet.b) + 0.16 * wet.b;
	float radius_pixels = max(sheet * SHEET_BLUR_HEIGHTS / pixel.y, runoff_blur * 4.5);
	vec2 radius = pixel * radius_pixels;
	vec2 a = radius * vec2(0.894, 0.447), b = radius * vec2(-0.447, 0.894);
	vec3 color = 0.25 * (textureLod(scene, bent + a, 0.0).rgb + textureLod(scene, bent - a, 0.0).rgb
			+ textureLod(scene, bent + b, 0.0).rgb + textureLod(scene, bent - b, 0.0).rgb);
	float rim_water = max(wet.b, 0.22 * trail);
	if (rim_water > 0.03) {
		vec2 split = normal * dispersion_pixels * pixel;
		color.rb += 0.55 * rim_water * (vec2(textureLod(scene, bent + split, 0.0).r,
				textureLod(scene, bent - split, 0.0).b) - textureLod(scene, bent, 0.0).rb);
	}
	float glint = max(0.0, dot(normal, vec2(-0.42, -0.91))) * (0.05 * trail + 0.22 * wet.b);
	return color + glint * (0.08 + 0.5 * color);
}

void fragment() {
	float aspect = SCREEN_PIXEL_SIZE.y / SCREEN_PIXEL_SIZE.x;
	vec2 p = SCREEN_UV * vec2(aspect, 1.0);
	float periphery = smoothstep(0.42, 1.25, length((SCREEN_UV - 0.5) / vec2(0.29, 0.34)));
	vec2 blur_step = vec2(0.0);
	vec3 line = vec3(0.0);
	if (show_waterline) {
		line = meniscus(SCREEN_UV, p, aspect, blur_step);
	}
	vec4 wet = wet_history ? textureLod(wet_map, SCREEN_UV, 0.0) : vec4(0.0);
	float depth = mix(mix(corner_depth_m.x, corner_depth_m.y, SCREEN_UV.x),
			mix(corner_depth_m.z, corner_depth_m.w, SCREEN_UV.x), SCREEN_UV.y);
	float height = dot(wet.rgb, vec3(1.0, 0.65, 1.0));
	vec2 grad = vec2(dFdx(height), dFdy(height)) / SCREEN_PIXEL_SIZE.y;
	vec2 offset = line.xy;
	vec3 beads = vec3(0.0);
	if (plunging && depth >= 0.0) {
		float density = mix(0.08, 0.73, periphery) * coverage;
		vec3 pockets = bubble_layer(p, 9.0, 0.41, density, SCREEN_PIXEL_SIZE.y);
		vec3 fizz = bubble_layer(p + vec2(1.71, 2.19), 25.0, 0.23, density * 0.82, SCREEN_PIXEL_SIZE.y);
		beads = vec3(pockets.xy + fizz.xy, max(pockets.z, fizz.z));
		float impulse = coverage * (1.0 - smoothstep(0.0, 0.46, dry_fraction));
		offset += 0.016 * pockets.xy + 0.006 * fizz.xy;
		offset += impulse * mix(0.12, 1.0, periphery) * 0.007 * sin(p.yx * vec2(29.0, 18.0) + pattern_seed + film_age * 8.0);
	}
	if (!plunging && !show_waterline && max(max(wet.r, wet.g), wet.b) < 0.001 && wet.a < 0.001) discard;
	vec3 light;
	if (wet_history && depth < 0.0) {
		light = runoff_light(SCREEN_UV - offset / vec2(aspect, 1.0), SCREEN_PIXEL_SIZE, wet.rgb, grad, aspect);
		if (show_waterline && length(blur_step) > 0.0001)
			light = mix(light, focus_scene(SCREEN_UV - offset, SCREEN_PIXEL_SIZE, aspect, blur_step, 0.0), clamp(length(blur_step) * 130.0, 0.0, 1.0));
	} else {
		light = refract_film(SCREEN_UV, SCREEN_PIXEL_SIZE, aspect, offset, beads, blur_step, wet.a);
	}
	vec3 filtered = light * (1.0 - line.z * MENISCUS_ABSORPTION);
	if (water_distortion < 1.0)
		filtered = mix(textureLod(scene, SCREEN_UV, 0.0).rgb, filtered, water_distortion);
	COLOR = vec4(filtered, 1.0);
}
