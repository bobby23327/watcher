shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform bool detailed = true;
instance uniform float structure_tide = 0.0;
uniform sampler2D structure_wet_line : repeat_disable, filter_linear;
uniform vec4 structure_wet_window = vec4(0.0);
uniform vec3 structure_wet_state = vec3(0.0);
varying vec3 structure_point;
varying vec3 structure_normal;
varying float elevation;

float hash_cell(vec3 p) {
	p = fract(p * vec3(0.1031, 0.11369, 0.13787));
	p += dot(p, p.yzx + 19.19);
	return fract((p.x + p.y) * p.z);
}

float weather_noise(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = mix(hash_cell(i), hash_cell(i + vec3(1, 0, 0)), f.x);
	float b = mix(hash_cell(i + vec3(0, 1, 0)), hash_cell(i + vec3(1, 1, 0)), f.x);
	float c = mix(hash_cell(i + vec3(0, 0, 1)), hash_cell(i + vec3(1, 0, 1)), f.x);
	float d = mix(hash_cell(i + vec3(0, 1, 1)), hash_cell(i + vec3(1)), f.x);
	return mix(mix(a, b, f.y), mix(c, d, f.y), f.z);
}

float moving_water_film(vec3 p, float static_film, float grain) {
	if (structure_wet_state.y <= 0.0 || p.y > structure_wet_state.z) return static_film;
	vec2 uv = (p.xz - structure_wet_window.xy) * structure_wet_window.zw;
	if (any(lessThanEqual(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) return static_film;
	vec4 sample_line = texture(structure_wet_line, uv);
	vec3 line = sample_line.xyz / max(sample_line.w, 0.001);
	float edge = p.y + (grain - 0.5) * 0.19;
	float mean = line.x + structure_wet_state.x * line.z;
	float under = 1.0 - smoothstep(-0.08, 0.30, edge - mean);
	float retained = 0.64 * (1.0 - smoothstep(-0.06, 0.39, edge - line.y));
	float coverage = smoothstep(0.045, 0.65, sample_line.w) * structure_wet_state.y;
	return mix(static_film, max(under, retained), coverage);
}

void apply_detail(vec3 p, float value, float steel, float stencil, float coating, float wetted, float vertical,
		inout vec3 pigment, inout float brine, inout float pitting) {
	float etch = weather_noise(p * vec3(2.8, 0.29, 2.8));
	float grain = weather_noise(p * 6.1 + vec3(value * 4.3));
	float grain_fade = 1.0 - smoothstep(0.06, 0.33, length(fwidth(p)));
	float joints = abs(fract(p.y / 2.75 + value * 0.047 + 0.12) - 0.5) * 2.75;
	float joint = 1.0 - smoothstep(0.012, 0.042 + fwidth(p.y), joints);
	float trails = smoothstep(0.50, 0.76, etch + value * 0.14) * vertical * (1.0 - stencil);
	float oxide = smoothstep(0.43, 0.78, etch * 0.67 + value * 0.39 + wetted * 0.15);
	vec3 rust = mix(vec3(0.105, 0.047, 0.026), vec3(0.296, 0.119, 0.055), grain);
	pigment *= (1.0 - trails * 0.22) * (1.0 - joint * 0.24 * vertical * (1.0 - steel));
	pigment = mix(pigment, rust, oxide * steel * (1.0 - stencil) * (0.61 + coating * 0.22));
	pigment *= 1.0 + (grain - 0.5) * 0.38 * grain_fade;
	brine *= mix(0.59, 1.23, grain);
	pitting = mix(grain, etch, 0.65);
}

void vertex() {
	structure_point = VERTEX;
	structure_normal = NORMAL;
	elevation = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
}

void fragment() {
	vec3 p = structure_point;
	vec3 pigment = COLOR.rgb;
	float steel = step(0.14, UV2.x);
	float stencil = step(0.81, UV2.y);
	float value = weather_noise(p * 0.20);
	float tide = elevation - structure_tide + (value - 0.5) * 1.2;
	float wetted = moving_water_film(p, 1.0 - smoothstep(-0.26, 1.35, tide), value);
	float brine = (1.0 - smoothstep(0.12, 1.0, abs(tide - 1.02))) * smoothstep(0.35, 0.76, value);
	float pitting = value;
	pigment *= mix(0.82, 1.14, value);
	if (detailed) {
		float vertical = 1.0 - abs(structure_normal.y);
		apply_detail(p, value, steel, stencil, UV2.y, wetted, vertical, pigment, brine, pitting);
	}
	pigment = mix(pigment, pigment * 0.44 + vec3(0.012, 0.022, 0.017), wetted * 0.74);
	pigment = mix(pigment, vec3(0.42, 0.41, 0.34), brine * (1.0 - stencil) * 0.56);
	ALBEDO = pigment;
	ROUGHNESS = clamp(mix(mix(0.86, 0.69, steel), 0.39, wetted) + (pitting - 0.5) * 0.18 + brine * 0.14,
		0.3, 0.96);
	METALLIC = UV2.x * mix(0.65, 0.96, pitting) * (1.0 - brine * 0.33);
}
