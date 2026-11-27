shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;

#include "res://game/voyage/boat/helm_wave_plane.gdshaderinc"

uniform sampler2D scene : hint_screen_texture, filter_linear, repeat_disable;
uniform float impact = 0.0;
uniform float illumination = 1.0;

const float MENISCUS_HALF_WIDTH = 0.011;
const float FILM_REFRACTION = 0.006;
const float DISPERSION_PIXELS = 0.65;
const vec3 FILM_EXTINCTION = vec3(0.32, 0.21, 0.15);
const vec3 FILM_GLINT = vec3(0.14, 0.21, 0.22);

void fragment() {
	vec3 wave = helm_wave_point(UV, SCREEN_PIXEL_SIZE);
	float distance_h = helm_waterline_distance(wave, 0.0);
	float width = max(MENISCUS_HALF_WIDTH, SCREEN_PIXEL_SIZE.y * 1.5);
	float across = distance_h / width;
	float gradient = length(wave.xy);
	float face = smoothstep(0.006, 0.019, gradient);
	float cover = impact * face * (1.0 - smoothstep(0.28, 1.0, abs(across)));
	if (cover <= 0.0) discard;

	vec2 normal = wave.xy / max(gradient, 0.001) / vec2(viewport_aspect, 1.0);
	float thickness = smoothstep(-0.36, 0.33, across) * (1.0 - smoothstep(0.33, 1.0, across));
	float ridge = 1.0 - smoothstep(0.0, 0.56, abs(across + 0.22));
	vec2 shift = normal * FILM_REFRACTION * (ridge - thickness * 0.55);
	vec2 split = normal * DISPERSION_PIXELS * SCREEN_PIXEL_SIZE.y * ridge;
	vec2 uv = SCREEN_UV - shift;
	vec3 bent = vec3(textureLod(scene, uv + split, 0.0).r, textureLod(scene, uv, 0.0).g,
			textureLod(scene, uv - split, 0.0).b);
	bent *= exp(-FILM_EXTINCTION * thickness);
	bent += ridge * FILM_GLINT * illumination;
	COLOR = vec4(bent * cover, cover);
}
