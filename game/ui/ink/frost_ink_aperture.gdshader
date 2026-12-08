shader_type canvas_item;
render_mode unshaded, blend_mix;

global uniform float u_ui_paper_white;

uniform float u_progress : hint_range(0.0, 1.0) = 1.0;
uniform float u_time = 0.0;
uniform float u_turbulence = 1.25;
uniform float u_flow_speed = 0.575;
uniform float u_reduce_motion : hint_range(0.0, 1.0) = 0.0;
uniform vec2 u_wind_offset = vec2(0.0);
uniform vec4 u_rim_color : source_color = vec4(0.135, 0.295, 0.395, 1.0);

const mat2 OCTAVE_ROT = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));

vec3 permute(vec3 x) {
	return mod(((x * 34.0) + 1.0) * x, 289.0);
}

float snoise01(vec2 v) {
	const vec4 C = vec4(0.211324865405187, 0.366025403784439, -0.577350269189626, 0.024390243902439);
	vec2 i = floor(v + dot(v, C.yy));
	vec2 x0 = v - i + dot(i, C.xx);
	vec2 i1 = (x0.x > x0.y) ? vec2(1.0, 0.0) : vec2(0.0, 1.0);
	vec4 x12 = x0.xyxy + C.xxzz;
	x12.xy -= i1;
	i = mod(i, 289.0);
	vec3 p = permute(permute(i.y + vec3(0.0, i1.y, 1.0)) + i.x + vec3(0.0, i1.x, 1.0));
	vec3 m = max(0.5 - vec3(dot(x0, x0), dot(x12.xy, x12.xy), dot(x12.zw, x12.zw)), 0.0);
	m = m * m;
	m = m * m;
	vec3 x = 2.0 * fract(p * C.www) - 1.0;
	vec3 h = abs(x) - 0.5;
	vec3 ox = floor(x + 0.5);
	vec3 a0 = x - ox;
	m *= 1.79284291400159 - 0.85373472095314 * (a0 * a0 + h * h);
	vec3 g;
	g.x = a0.x * x0.x + h.x * x0.y;
	g.yz = a0.yz * x12.xz + h.yz * x12.yw;
	return clamp(130.0 * dot(m, g) * 0.5 + 0.5, 0.0, 1.0);
}

float fbm3(vec2 p) {
	float v = 0.0;
	float amp = 0.5;
	float norm = 0.0;
	for (int i = 0; i < 3; i++) {
		v += amp * snoise01(p);
		norm += amp;
		p = OCTAVE_ROT * p * 2.03 + vec2(11.3, 27.9);
		amp *= 0.5;
	}
	return v / norm;
}

float sd_rounded_box(vec2 p, vec2 b, float r) {
	vec2 d = abs(p) - b + vec2(r);
	return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0) - r;
}

void fragment() {
	if (u_progress <= 0.001) {
		discard;
	}
	vec2 p = UV * 2.0 - 1.0;
	vec2 half_extent = vec2(0.91, 0.90) * mix(0.20, 1.0, u_progress);
	float corner_r = min(half_extent.x, half_extent.y) * 0.16;
	float dist = sd_rounded_box(p, half_extent, corner_r);

	if (u_progress >= 0.992 && dist < -0.20) {
		COLOR = COLOR;
	} else {
		float t = mix(u_time * u_flow_speed, 1.9, u_reduce_motion);
		vec2 np = p * 2.1 + vec2(t * 0.20, -t * 0.14) + u_wind_offset * 0.6;
		vec2 q = vec2(fbm3(np), fbm3(np + vec2(4.1, 2.7)));
		float f = fbm3(np * 1.35 + q * (0.45 + 0.16 * u_turbulence));
		float bow = (1.0 - p.x * p.x * 0.65) * 0.022;
		float offset = bow + (f - 0.48) * 0.095 * u_turbulence;
		float edge = dist - offset;
		float alpha = (1.0 - smoothstep(-0.024, 0.042, edge)) * smoothstep(0.0, 0.18, u_progress);
		vec2 guard = min(UV, 1.0 - UV);
		alpha *= smoothstep(0.0, 0.025, min(guard.x, guard.y));
		float backrun = smoothstep(-0.075, -0.020, edge) * (1.0 - smoothstep(-0.020, 0.015, edge));
		COLOR.rgb *= mix(1.0, 0.78, backrun * 0.65);
		float rim = smoothstep(-0.048, 0.012, edge) * (1.0 - smoothstep(0.012, 0.046, edge));
		COLOR.rgb = mix(COLOR.rgb, u_rim_color.rgb * max(0.0, u_ui_paper_white), rim * 0.46);
		COLOR.a *= alpha;
	}
}
