shader_type spatial;
render_mode blend_mix, depth_draw_always, cull_disabled, shadows_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D whitewater_atlas : source_color, filter_linear, repeat_disable;
uniform float flow_time;
uniform float daylight = 1.0;


float hash_cell(vec2 p) {
	vec3 q = fract(p.xyx * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float flow_noise(vec2 p) {
	vec2 cell = floor(p);
	vec2 t = smoothstep(vec2(0.0), vec2(1.0), fract(p));
	return mix(mix(hash_cell(cell), hash_cell(cell + vec2(1.0, 0.0)), t.x),
			mix(hash_cell(cell + vec2(0.0, 1.0)), hash_cell(cell + 1.0), t.x), t.y);
}

vec2 crest_foam(vec2 uv, vec2 flow, float ripple) {
	float crest = uv.y + (ripple - 0.5) * 0.17;
	float plunge = flow_noise(flow * vec2(2.7, 0.8));
	float cap = (1.0 - smoothstep(0.024, 0.33 + plunge * 0.27, crest));
	vec2 tile = vec2(fract((uv.x + flow_time * 0.18) * 0.56),
			clamp(0.22 + crest * 0.76 + plunge * 0.12, 0.12, 0.88));
	vec2 alternate = vec2(fract(tile.x + 0.5), tile.y);
	const vec2 AERATION = vec2(1.0, 0.0);
	float main = texture(whitewater_atlas, (AERATION + mix(vec2(0.05), vec2(0.95), tile)) * 0.5).a;
	float seam = texture(whitewater_atlas, (AERATION + mix(vec2(0.05), vec2(0.95), alternate)) * 0.5).a;
	float curl = mix(seam, main, smoothstep(0.0, 0.21, min(tile.x, 1.0 - tile.x)));
	float lace = smoothstep(0.48, 0.8, plunge + ripple * 0.17);
	return vec2(cap * (0.37 + 0.53 * curl + 0.10 * lace), lace * (1.0 - smoothstep(0.2, 1.75, crest)));
}

void fragment() {
	vec2 flow = vec2(UV.x, UV.y - flow_time * 1.85);
	float fold = flow_noise(flow * vec2(2.7, 0.64));
	float filaments = flow_noise(vec2(flow.x * 15.5 + fold * 1.8, flow.y * 1.1));
	float lace = flow_noise(vec2(flow.x * 35.0 + filaments * 1.7, flow.y * 4.1));
	float ripple = mix(mix(fold, filaments, 0.61), lace, 0.23);
	vec2 foam = crest_foam(UV, flow, ripple);
	float streak = smoothstep(0.56, 0.83, filaments * 0.72 + lace * 0.28);
	float runoff = streak * (1.0 - smoothstep(0.14, 2.45, UV.y)) * (0.24 + foam.y * 0.46);
	float froth = clamp(foam.x + foam.y * 0.34 + runoff, 0.0, 1.0);
	float depth = smoothstep(0.0, 3.7, UV.y);
	vec3 water = mix(vec3(0.030, 0.18, 0.23), vec3(0.008, 0.039, 0.056), depth);
	water *= 0.69 + ripple * 0.61;
	water += vec3(0.014, 0.038, 0.043) * streak;
	vec3 pigment = mix(water, vec3(0.65, 0.78, 0.80) * (0.78 + ripple * 0.31), froth);
	ALBEDO = pigment * mix(0.55, 1.0, daylight);
	ROUGHNESS = mix(0.25, 0.77, froth);
	SPECULAR = mix(0.34, 0.13, froth);
	EMISSION = pigment * (0.06 + 0.22 * daylight);
	ALPHA = 1.0;
}
