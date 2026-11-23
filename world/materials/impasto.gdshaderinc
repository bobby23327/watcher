global uniform sampler2D impasto_tile : repeat_enable, filter_linear_mipmap_anisotropic;
const float BRUSH_TILE_METRES = 1.6;
varying vec3 paint_position;
varying vec3 paint_face;

struct PaintSample {
	vec3 slope;
	float ridge;
	float pigment;
};

PaintSample oil_paint() {
	vec3 weights = pow(abs(normalize(paint_face)),vec3(6.0));
	weights /= max(dot(weights,vec3(1.0)),0.001);
	vec4 x = texture(impasto_tile,paint_position.yz);
	vec4 y = texture(impasto_tile,paint_position.xz);
	vec4 z = texture(impasto_tile,paint_position.xy);
	vec4 coat = x*weights.x + y*weights.y + z*weights.z;
	vec3 slope = vec3(0.0,x.rg-0.5)*weights.x + vec3(y.r-0.5,0.0,y.g-0.5)*weights.y + vec3(z.rg-0.5,0.0)*weights.z;
	return PaintSample(slope,coat.b,coat.a);
}

vec3 bristle_normal(vec3 normal, mat4 view, PaintSample paint, float relief) {
	vec3 slope = mat3(view) * paint.slope;
	return normalize(normal - (slope - normal * dot(normal,slope))*relief);
}

vec3 broken_color(vec3 albedo, float pigment) {
	return albedo * mix(vec3(0.82,0.96,1.06),vec3(1.14,1.02,0.86),pigment);
}
