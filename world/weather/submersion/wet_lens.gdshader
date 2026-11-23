shader_type canvas_item;
render_mode unshaded, blend_disabled;

uniform sampler2D scene : hint_screen_texture, repeat_disable, filter_linear;
uniform float film_age = 0.0;
uniform float dry_fraction : hint_range(0.0, 1.0) = 0.0;
uniform float coverage : hint_range(0.0, 1.0) = 1.0;
uniform float pattern_seed = 0.0;
uniform bool plunging = false;
uniform float dispersion_pixels : hint_range(0.0, 1.5, 0.05) = 0.65;

vec3 drop_noise(vec2 cell) {
	vec3 p = fract(vec3(cell.xyx) * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.xxy + p.yzz) * p.zyx);
}

// A bead has a curved cap and a thin, flatter contact line left behind as it slides.
// Coordinates are measured in screen heights so a change of aspect never stretches it.
vec3 bead_layer(vec2 p, float rows, float density, float mobility, float pixel_height) {
	vec2 grid = p * rows;
	grid.y += drop_noise(vec2(floor(grid.x), pattern_seed)).x;
	vec3 dice = drop_noise(floor(grid) + vec2(pattern_seed, rows));
	float wet = 1.0 - smoothstep(0.23 + 0.35 * dice.y, 0.68 + 0.32 * dice.y, dry_fraction);
	vec2 center = vec2(0.24 + 0.52 * dice.y, 0.28 + 0.26 * dice.z);
	float travel = mobility * (0.08 + 0.20 * dice.x) * smoothstep(dice.y, 3.8 + dice.y, film_age);
	vec2 local = fract(grid) - center - vec2(0.026 * sin(travel * 14.0 + dice.x * TAU), travel);
	float radius = mix(0.07, 0.19, dice.z * dice.z) * mix(0.58, 1.0, wet);
	vec2 axis = vec2(radius, radius * (1.04 + 0.42 * mobility * dice.z));
	// Gravity elongates the lower lobe of larger drops while smaller beads stay pinned.
	vec2 ellipse = local / axis;
	ellipse.x *= 1.0 - 0.14 * mobility * clamp(ellipse.y, -1.0, 1.0);
	float rr = dot(ellipse, ellipse);
	float aa = clamp(pixel_height * rows / radius, 0.025, 0.4);
	float cap = 1.0 - smoothstep(1.0 - aa, 1.0 + aa, rr);
	float trail = (1.0 - smoothstep(0.02, 0.055, abs(local.x))) *
			smoothstep(0.0, 0.05, -local.y) * (1.0 - smoothstep(travel, travel + 0.04, -local.y));
	float amount = wet * coverage * step(dice.x, density);
	vec2 slope = cap * ellipse * (0.35 + 0.65 * min(rr, 1.0));
	slope.x += trail * local.x * 4.0;
	return vec3(slope * amount, max(cap, trail * 0.3) * amount);
}

vec2 draining_sheet(vec2 p, float vertical_uv) {
	float wave = sin(19.0 * p.x + pattern_seed) + 0.34 * sin(47.0 * p.x - pattern_seed);
	float progress = plunging ? dry_fraction : clamp(film_age / 0.68, 0.0, 1.0);
	float height = plunging ? 1.0 - vertical_uv : vertical_uv;
	float edge = mix(-0.17, 1.17, progress) + 0.048 * wave;
	float front = exp(-32.0 * abs(height - edge));
	float sheet = smoothstep(edge - 0.04, edge + 0.04, height) * (1.0 - progress);
	return coverage * vec2(0.003 * wave * sheet + 0.004 * wave * front,
			(0.003 * sin(p.y * 23.0 + wave) * sheet + 0.017 * front) * (plunging ? -1.0 : 1.0));
}

// A pinned contact line meanders around microscopic dry spots. Only the leading drop
// and pulses of water move down it, so the entire streak never slides like a decal.
float channel_offset(float y, vec3 random) {
	float a = y * (9.0 + 8.0 * random.z) + TAU * random.x;
	float b = y * 42.0 + TAU * random.y;
	return 0.023 * sin(a + 0.75 * sin(0.53 * b)) + 0.005 * sin(b) + 0.0018 * sin(2.4 * b);
}

// XY is the refracting slope, Z the wet contact area and W the strip swept clear of beads.
vec4 water_thread(float dx, float y, float start, float head, float width, float tangent, float pixel) {
	float behind = head - y;
	float neck = 0.50 + 0.50 * exp(-3.2 * max(behind, 0.0));
	width *= neck * (1.0 + 0.17 * sin(61.0 * behind) + 0.09 * sin(119.0 * behind));
	float side = dx / width;
	float aa = clamp(pixel / width, 0.03, 0.65);
	float body = (1.0 - smoothstep(1.0 - aa, 1.0 + aa, abs(side))) *
			smoothstep(start - 0.018, start + 0.025, y) * smoothstep(-width, width, behind);
	vec2 tip = vec2(dx / (1.55 * width), (y - head) / (2.7 * width));
	float cap = 1.0 - smoothstep(1.0 - aa, 1.0 + aa, dot(tip, tip));
	vec2 slope = mix(vec2(side, -side * tangent) * body, tip * cap, cap);
	float swept = (1.0 - smoothstep(1.8 * width, 4.5 * width, abs(dx))) *
			smoothstep(start - 0.02, start + 0.02, y) * smoothstep(-width, width, behind);
	return vec4(slope, max(body, cap), swept);
}

vec4 rivulets(vec2 uv, float aspect, float pixel) {
	const float spacing = 0.34;
	float side = uv.x < 0.5 ? -1.0 : 1.0;
	// Route the tracks around eye level. The liquid stays continuous around the clear centre.
	float opening = 0.142 + 0.026 * exp(-13.0 * (uv.y - 0.5) * (uv.y - 0.5));
	float outward = (abs(uv.x - 0.5) - opening) * aspect;
	float lane = floor(outward / spacing);
	vec3 r = drop_noise(vec2(lane + side * 39.0, pattern_seed));
	float start = mix(-0.25, 0.27, r.x * r.x);
	float time = max(0.0, film_age - 0.12 * r.z);
	float head = start + 0.20 + 0.42 * r.y + time * (0.082 + 0.075 * r.z);
	float path = spacing * (0.41 + 0.20 * r.y) + channel_offset(uv.y, r);
	float dx = outward - lane * spacing - path;
	float tangent = (channel_offset(uv.y + 0.003, r) - channel_offset(uv.y - 0.003, r)) / 0.006;
	tangent += -26.0 * (uv.y - 0.5) * (opening - 0.142) * aspect;
	float width = mix(0.0046, 0.011, r.y) * (1.0 - 0.46 * dry_fraction);
	vec4 main = water_thread(dx, uv.y, start, head, width, tangent, pixel);
	float join_y = 0.29 + 0.38 * r.x;
	float split = clamp((join_y - uv.y) / 0.22, 0.0, 1.0);
	float turn = r.z > 0.5 ? 1.0 : -1.0;
	float reach = turn * (0.045 + 0.035 * r.y);
	float branch_dx = dx - reach * smoothstep(0.0, 1.0, split);
	float branch_tangent = tangent - reach * 6.0 * split * (1.0 - split) / 0.22;
	vec4 branch = water_thread(branch_dx, uv.y, start - 0.06, min(join_y, head), width * 0.54, branch_tangent, pixel);
	branch *= smoothstep(0.0, 0.04, join_y - uv.y) * smoothstep(0.22, 0.54, r.y);
	vec4 channel = vec4(mix(main.xy, branch.xy, branch.z * (1.0 - 0.6 * main.z)), max(main.zw, branch.zw));
	channel.x *= side;
	float wet = 1.0 - smoothstep(0.23 + 0.15 * r.z, 0.89 + 0.11 * r.y, dry_fraction);
	return channel * wet * smoothstep(0.20, 0.82, coverage) * step(0.0, lane);
}

void fragment() {
	float aspect = SCREEN_PIXEL_SIZE.y / SCREEN_PIXEL_SIZE.x;
	vec2 p = SCREEN_UV * vec2(aspect, 1.0);
	float eye_distance = length((SCREEN_UV - 0.5) / vec2(0.29, 0.34));
	float periphery = smoothstep(0.42, 1.25, eye_distance);
	vec2 offset = draining_sheet(p, SCREEN_UV.y) * mix(0.10, 1.0, periphery);
	vec3 beads = vec3(0.0);
	if (!plunging) {
		vec4 streams = rivulets(SCREEN_UV, aspect, SCREEN_PIXEL_SIZE.y);
		float clusters = 0.84 + 0.16 * sin(23.0 * p.x + 2.0 * sin(9.0 * p.y + pattern_seed));
		float density = mix(0.012, 0.83, periphery) * clusters * mix(0.4, 1.0, coverage);
		vec3 drops = bead_layer(p, 12.0, density * periphery, 0.85, SCREEN_PIXEL_SIZE.y);
		vec3 mist = bead_layer(p + vec2(3.71, 1.43), 31.0, density, 0.0, SCREEN_PIXEL_SIZE.y);
		// Smaller caps bend a shorter path through the scene but still have a steep, glinting rim.
		offset += 0.018 * ((drops.xy + 0.38 * mist.xy) * (1.0 - streams.w) + streams.xy);
		beads = vec3(mix(mist.xy, drops.xy, drops.z), max(drops.z, mist.z));
		beads *= 1.0 - streams.w;
		beads.xy += streams.xy;
		beads.z = max(beads.z, streams.z);
	}
	vec2 margin = 0.5 * SCREEN_PIXEL_SIZE;
	vec2 uv = clamp(SCREEN_UV - offset / vec2(aspect, 1.0), margin, vec2(1.0) - margin);
	vec3 light = textureLod(scene, uv, 0.0).rgb;
	if (beads.z > 0.0) {
		float rim = smoothstep(0.16, 0.87, length(beads.xy));
		vec2 split = beads.xy * rim * dispersion_pixels * SCREEN_PIXEL_SIZE;
		light.r = textureLod(scene, clamp(uv + split, margin, vec2(1.0) - margin), 0.0).r;
		light.b = textureLod(scene, clamp(uv - split, margin, vec2(1.0) - margin), 0.0).b;
		float facing = dot(beads.xy, vec2(-0.42, -0.91));
		vec2 bounce = (vec2(0.0, -0.09) + 0.07 * beads.xy) / vec2(aspect, 1.0);
		vec3 reflected = textureLod(scene, clamp(SCREEN_UV + bounce, margin, vec2(1.0) - margin), 0.0).rgb;
		light = mix(light, reflected, 0.32 * rim);
		light *= 1.0 - 0.025 * beads.z - 0.18 * rim * smoothstep(0.0, 0.7, -facing);
		float glint = smoothstep(0.32, 0.78, facing) * rim;
		light += glint * (0.52 * reflected + 0.04 * sqrt(max(light, vec3(0.0))));
	}
	COLOR = vec4(light, 1.0);
}
