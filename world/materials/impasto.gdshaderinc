global uniform sampler2D impasto_tile : repeat_enable, filter_linear_mipmap_anisotropic;
const float BRUSH_TILE_METRES = 1.6;
varying vec3 paint_position;
varying vec3 paint_face;

struct PaintSample {
	vec3 slope;
	float ridge;
	float pigment;
};

PaintSample sample_oil_paint(vec3 tile_position) {
	vec3 weights = pow(abs(normalize(paint_face)),vec3(6.0));
	weights /= max(dot(weights,vec3(1.0)),0.001);
	vec4 x = texture(impasto_tile,tile_position.yz);
	vec4 y = texture(impasto_tile,tile_position.xz);
	vec4 z = texture(impasto_tile,tile_position.xy);
	vec4 coat = x*weights.x + y*weights.y + z*weights.z;
	vec3 slope = vec3(0.0,x.rg-0.5)*weights.x + vec3(y.r-0.5,0.0,y.g-0.5)*weights.y + vec3(z.rg-0.5,0.0)*weights.z;
	return PaintSample(slope,coat.b,coat.a);
}

PaintSample oil_paint() {
	return sample_oil_paint(paint_position);
}

PaintSample broad_oil_paint(float tile_metres) {
	return sample_oil_paint(paint_position * (BRUSH_TILE_METRES / tile_metres));
}

vec3 laid_pigment(vec3 albedo, PaintSample paint, float strength) {
	const vec3 COOL_PIGMENT = vec3(0.66, 0.80, 1.04);
	const vec3 WARM_PIGMENT = vec3(1.27, 1.12, 0.83);
	float load = smoothstep(0.20, 0.59, paint.ridge);
	float warmth = smoothstep(0.18, 0.80, paint.pigment);
	return albedo * mix(vec3(1.0), mix(COOL_PIGMENT, WARM_PIGMENT, warmth), strength * load);
}

vec3 bristle_normal(vec3 normal, mat4 view, PaintSample paint, float relief) {
	vec3 slope = mat3(view) * paint.slope;
	return normalize(normal - (slope - normal * dot(normal,slope))*relief);
}

vec3 broken_color(vec3 albedo, float pigment) {
	return albedo * mix(vec3(0.82,0.96,1.06),vec3(1.14,1.02,0.86),pigment);
}
