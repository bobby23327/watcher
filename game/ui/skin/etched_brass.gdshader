shader_type canvas_item;
render_mode unshaded, blend_mix;

uniform int mark : hint_enum("Dot", "Rotation", "Pull", "Swipe", "Rule", "Slider", "Toggle", "Option", "RF signal") = 0;
uniform int previous_mark = -1;
uniform float morph : hint_range(0.0, 1.0) = 1.0;
uniform vec2 size_pixels = vec2(28.0);
uniform vec2 cursor_uv = vec2(-1.0);
uniform float position : hint_range(0.0, 1.0) = 0.5;
uniform bool active = false;
uniform float voltage_sag : hint_range(0.0, 1.0) = 0.0;
uniform float focus : hint_range(0.0, 1.0) = 0.0;
uniform float integrity : hint_range(0.0, 1.0) = 1.0;
uniform float paper_white : hint_range(0.0, 4.0) = 1.0;
uniform vec4 brass : source_color = vec4(0.619608, 0.513725, 0.329412, 1.0);
uniform vec4 salt : source_color = vec4(0.850980, 0.827451, 0.780392, 1.0);
uniform vec4 ember : source_color = vec4(0.941176, 0.658824, 0.345098, 1.0);
uniform vec4 rust : source_color = vec4(0.658824, 0.235294, 0.180392, 1.0);

const float NO_INLAY = 100.0;
const float STROKE = 0.72;

float segment(vec2 p, vec2 a, vec2 b) {
	vec2 edge = b - a;
	float along = clamp(dot(p - a, edge) / max(dot(edge, edge), 0.0001), 0.0, 1.0);
	return length(p - a - along * edge);
}

float arrowhead(vec2 p, vec2 tip, vec2 back) {
	vec2 across = vec2(-back.y, back.x);
	vec2 foot = tip + back * 3.7;
	return min(segment(p, tip, foot + 2.8 * across), segment(p, tip, foot - 2.8 * across));
}

float rotation_mark(vec2 p) {
	float arc = abs(length(p) - 8.0);
	arc = max(arc, dot(p, vec2(0.94, 0.342)) - 5.8);
	float tip = arrowhead(p, vec2(7.2, -3.5), vec2(-0.44, -0.898));
	return min(arc, tip) - STROKE;
}

float pull_mark(vec2 p) {
	float shaft = segment(p, vec2(0.0, 8.0), vec2(0.0, -7.0));
	float tip = arrowhead(p, vec2(0.0, -7.0), vec2(0.0, 1.0));
	float base = segment(p, vec2(-3.2, 8.0), vec2(3.2, 8.0));
	return min(min(shaft, tip), base) - STROKE;
}

float swipe_mark(vec2 p) {
	float shaft = segment(p, vec2(-8.0, 0.0), vec2(8.0, 0.0));
	float left = arrowhead(p, vec2(-8.0, 0.0), vec2(1.0, 0.0));
	float right = arrowhead(p, vec2(8.0, 0.0), vec2(-1.0, 0.0));
	return min(shaft, min(left, right)) - STROKE;
}

vec2 signal_mark(vec2 p) {
	vec2 field = p + vec2(6.4, -1.0);
	float radius = length(field);
	float first = max(abs(radius - 6.1) - STROKE, -dot(field, vec2(0.94, -0.34)) + 2.2);
	float second = max(abs(radius - 10.7) - STROKE, -dot(field, vec2(0.94, -0.34)) + 5.1);
	float emitter = radius - 1.42;
	float outer_inlay = max(second, field.y + mix(11.0, -9.0, integrity));
	float inner_inlay = max(first, field.y + mix(7.0, -6.8, integrity));
	return vec2(min(emitter, min(first, second)), min(emitter, min(inner_inlay, outer_inlay)));
}

vec2 small_mark(vec2 p, int glyph_mark) {
	vec2 glyph = p / max(0.25, min(size_pixels.x, size_pixels.y) / 28.0);
	if (glyph_mark == 1) {
		return vec2(rotation_mark(glyph), NO_INLAY);
	}
	if (glyph_mark == 2) {
		return vec2(pull_mark(glyph), NO_INLAY);
	}
	if (glyph_mark == 3) {
		return vec2(swipe_mark(glyph), NO_INLAY);
	}
	if (glyph_mark == 8) {
		return signal_mark(glyph);
	}
	return vec2(length(glyph) - 1.82, NO_INLAY);
}

vec2 slider_mark(vec2 p) {
	float half_span = max(1.0, 0.5 * size_pixels.x - 6.0);
	vec2 start = vec2(-half_span, 0.0);
	float notch = mix(-half_span, half_span, position);
	float rail = segment(p, start, -start) - 0.56;
	float interval = half_span * 0.25;
	float tick_x = abs(mod(p.x + half_span + interval * 0.5, interval) - interval * 0.5);
	float ticks = max(max(tick_x - 0.37, abs(p.y - 2.2) - 1.0), abs(p.x) - half_span - 0.36);
	float inlay = max(rail + 0.08, p.x - notch);
	float needle = segment(p, vec2(notch, -4.4), vec2(notch, 4.4)) - 1.0;
	return vec2(min(rail, ticks), min(inlay, needle));
}

vec2 toggle_mark(vec2 p) {
	float half_span = min(11.0, max(1.0, 0.5 * size_pixels.x - 3.0));
	vec2 left = vec2(-half_span, 0.0);
	vec2 right = -left;
	float track = segment(p, left, right) - 0.58;
	float contacts = min(length(p - left), length(p - right));
	float rims = abs(contacts - 2.65) - 0.69;
	vec2 sink = active ? right : left;
	float fill = length(p - sink) - 1.48;
	return vec2(min(track, min(rims, fill)), active ? fill : NO_INLAY);
}

vec2 long_mark(vec2 p) {
	if (mark == 5) {
		return slider_mark(p);
	}
	if (mark == 6) {
		return toggle_mark(p);
	}
	vec2 start = vec2(-max(1.0, 0.5 * size_pixels.x - 1.8), 0.0);
	float rule = segment(p, start, -start) - 0.57;
	float inlay = segment(p, start, start * 0.4) - 0.74;
	if (mark == 7) {
		return vec2(rule, active ? inlay : NO_INLAY);
	}
	return vec2(rule, NO_INLAY);
}

float coverage(float distance_to_mark) {
	float feather = max(0.1, 0.5 * fwidth(distance_to_mark));
	return 1.0 - smoothstep(-feather, feather, distance_to_mark);
}

vec2 etched_coverage(vec2 point) {
	if (mark >= 4 && mark <= 7) {
		vec2 etch = long_mark(point);
		return vec2(coverage(etch.x), coverage(etch.y));
	}
	vec2 current = small_mark(point, mark);
	float current_coverage = coverage(current.x);
	if (mark <= 3 && previous_mark >= 0 && previous_mark <= 3 && morph < 1.0) {
		float previous = small_mark(point, previous_mark).x;
		float progress = smoothstep(0.0, 1.0, morph);
		float contour = coverage(mix(previous, current.x, progress));
		// The point and open ring have disjoint interiors during part of the blend.
		float visibility = mix(coverage(previous), current_coverage, progress);
		return vec2(max(contour, visibility), 0.0);
	}
	return vec2(current_coverage, coverage(current.y));
}

void fragment() {
	vec2 point = (UV - 0.5) * size_pixels;
	vec2 etch = etched_coverage(point);
	float metal_alpha = etch.x;
	float inlay_alpha = etch.y;
	float alpha = max(metal_alpha, inlay_alpha);
	float cursor_glint = exp(-28.0 * dot(UV - cursor_uv, UV - cursor_uv));
	float intensity = max(focus, max(float(active) * 0.72, cursor_glint * 0.48));
	float fingerprint = fract(52.9829189 * fract(dot(floor(FRAGCOORD.xy), vec2(0.06711056, 0.00583715))));
	vec3 metal = mix(brass.rgb * (0.78 + 0.22 * fingerprint), salt.rgb, intensity * 0.62);
	vec3 inlay = mix(ember.rgb, rust.rgb, voltage_sag * 0.50) * (1.0 - voltage_sag * 0.25);
	vec3 pigment = mix(metal, inlay, inlay_alpha / max(alpha, 0.0001));
	COLOR *= vec4(pigment * paper_white, alpha);
}
