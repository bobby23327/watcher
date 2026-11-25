uniform sampler2D fft_sea_field : hint_default_black, repeat_enable, filter_linear;
uniform vec2 fft_sea_times = vec2(0.0, 1.0);
uniform vec2 fft_sea_gains = vec2(0.0);
uniform sampler2D swell_shelter_field : hint_default_white, repeat_disable, filter_linear;
uniform vec4 swell_shelter_domain = vec4(0.0);
uniform float swell_shelter_blend = 1.0;

const float FFT_GRID_SIDE = 64.0;
const float FFT_LAYER_ROWS = FFT_GRID_SIDE + 1.0;
const float FFT_TILE_ROWS = 3.0 * FFT_LAYER_ROWS;
const float FFT_ATLAS_ROWS = 4.0 * FFT_TILE_ROWS;
const vec2 FFT_DOMAIN_M = vec2(384.0, 80.0);
const float FFT_SHORT_PEAK_M = 10.0;
uniform float fft_swell_peak_m = 76.8;
const vec2 FFT_LOD_PHASE_STEP = vec2(1.2, 2.8);

vec3 fft_interpolated_field(vec2 uv, float blend) {
	vec3 earlier = textureLod(fft_sea_field, uv, 0.0).rgb;
	vec3 later = textureLod(fft_sea_field, uv + vec2(0.0, 0.5), 0.0).rgb;
	return mix(earlier, later, blend);
}

vec2 fft_tile_uv(vec2 source, float domain_m, float tile_row) {
	vec2 grid = fract(source / domain_m) * FFT_GRID_SIDE;
	return (grid + vec2(0.5, 0.5 + tile_row)) / vec2(FFT_GRID_SIDE, FFT_ATLAS_ROWS);
}

void accumulate_fft_cascade(vec2 source, float domain_m, float tile_row, float blend, vec3 amplitude,
		inout vec3 displacement, inout vec2 gradient, inout mat2 mapping) {
	vec2 uv = fft_tile_uv(source, domain_m, tile_row);
	vec2 layer = vec2(0.0, FFT_LAYER_ROWS / FFT_ATLAS_ROWS);
	displacement += fft_interpolated_field(uv, blend) * amplitude;
	// Filtering nodal derivatives keeps compression continuous as a breaking front crosses FFT cells.
	vec3 dx = fft_interpolated_field(uv + layer, blend) * amplitude;
	vec3 dz = fft_interpolated_field(uv + 2.0 * layer, blend) * amplitude;
	gradient += vec2(dx.y, dz.y);
	mapping[0] += dx.xz;
	mapping[1] += dz.xz;
}

float swell_transmission(vec2 uv) {
	vec2 history = textureLod(swell_shelter_field, uv, 0.0).rg;
	return mix(history.x, history.y, swell_shelter_blend);
}

void shelter_offshore_swell(vec2 source, inout vec3 displacement, inout vec2 gradient, inout mat2 mapping) {
	vec2 uv = (source - swell_shelter_domain.xy) * swell_shelter_domain.zw;
	if (swell_shelter_domain.z <= 0.0 || any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) return;
	float transmission = swell_transmission(uv);
	if (transmission >= 1.0) return;
	vec2 texel = 1.0 / vec2(textureSize(swell_shelter_field, 0));
	vec2 delta = vec2(swell_transmission(uv + vec2(texel.x, 0.0)) - swell_transmission(uv - vec2(texel.x, 0.0)),
			swell_transmission(uv + vec2(0.0, texel.y)) - swell_transmission(uv - vec2(0.0, texel.y)));
	vec2 slope = delta * swell_shelter_domain.zw / (2.0 * texel);
	// Compression and normals include the change in transmitted amplitude across the edge of the lee.
	mapping[0] = mix(vec2(1.0, 0.0), mapping[0], transmission) + displacement.xz * slope.x;
	mapping[1] = mix(vec2(0.0, 1.0), mapping[1], transmission) + displacement.xz * slope.y;
	gradient = gradient * transmission + displacement.y * slope;
	displacement *= transmission;
}

void sample_fft_orbits(vec2 source, float span, float clock, float choppiness,
		out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	displacement = vec3(0.0);
	gradient = vec2(0.0);
	mapping = mat2(vec2(1.0, 0.0), vec2(0.0, 1.0));
	float duration = fft_sea_times.y - fft_sea_times.x;
	float t = duration > 0.0 ? clamp((clock - fft_sea_times.x) / duration, 0.0, 1.0) : 0.0;
	vec2 peak_wavenumber = TAU / vec2(fft_swell_peak_m, FFT_SHORT_PEAK_M);
	vec2 gains = fft_sea_gains * (1.0 - smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, span * peak_wavenumber));
	vec3 axes = vec3(choppiness, 1.0, choppiness);
	if (gains.x > 0.0) {
		accumulate_fft_cascade(source, FFT_DOMAIN_M.x, 0.0, t, axes * gains.x, displacement, gradient, mapping);
		shelter_offshore_swell(source, displacement, gradient, mapping);
	}
	if (gains.y > 0.0) {
		accumulate_fft_cascade(source, FFT_DOMAIN_M.y, FFT_TILE_ROWS, t, axes * gains.y, displacement, gradient, mapping);
	}
}
