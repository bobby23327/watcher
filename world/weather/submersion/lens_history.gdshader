shader_type canvas_item;
render_mode unshaded, blend_disabled;

uniform sampler2D history : repeat_disable, filter_linear;
uniform bool valid_history;
uniform vec4 before_m;
uniform vec4 now_m;
uniform vec2 sheet_step;
uniform float delta;
uniform float dry_step;
uniform float rain_film;
uniform vec3 splash;
uniform float aspect;
uniform int tile_beads[60];
uniform vec4 segments[32];
uniform vec2 shapes[32];

const float SHEET_DRY_SECONDS = 1.45;

float depth_at(vec4 corners, vec2 uv) {
	return mix(mix(corners.x, corners.y, uv.x), mix(corners.z, corners.w, uv.x), uv.y);
}

float sheet_at(vec2 uv) {
	if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) return 0.0;
	if (depth_at(before_m, uv) >= 0.0) return 1.0;
	return valid_history ? textureLod(history, uv, 0.0).r : 0.0;
}

vec2 deposit(vec2 uv, int i) {
	vec2 metric = vec2(aspect, 1.0);
	vec2 p = (uv - segments[i].xy) * metric;
	vec2 span = (segments[i].zw - segments[i].xy) * metric;
	float fraction = clamp(dot(p, span) / max(dot(span, span), 0.00000001), 0.0, 1.0);
	float width = shapes[i].x;
	float track = 1.0 - smoothstep(0.0, width, length(p - span * fraction));
	float cap = 1.0 - smoothstep(0.0, 1.55 * width, length(p - span));
	return vec2(track * (0.93 + 0.07 * shapes[i].y), cap * shapes[i].y);
}

void fragment() {
	float before = depth_at(before_m, UV);
	float now = depth_at(now_m, UV);
	vec4 old = valid_history ? textureLod(history, UV, 0.0) : vec4(0.0);
	if (now >= 0.0) {
		float crossing = before < 0.0 ? 1.0 - delta * now / max(now - before, 0.000001) / 0.22 : 0.0;
		COLOR = vec4(1.0, 0.0, 0.0, max(crossing, max(0.0, old.a - delta / 0.22)));
	} else {
		float sheet = sheet_at(UV - sheet_step);
		// A moving contact line may release a cell between two samples.
		if (before >= 0.0) sheet = max(sheet, 1.0 - delta * now / (now - before) / SHEET_DRY_SECONDS);
		sheet = max(0.0, sheet - dry_step / SHEET_DRY_SECONDS);
		vec2 beads = vec2(max(0.0, old.g - dry_step / 3.35), 0.0);
		ivec2 tile = min(ivec2(UV * vec2(10.0, 6.0)), ivec2(9, 5));
		uint mask = uint(tile_beads[tile.y * 10 + tile.x]);
		while (mask != 0u) {
			int i = int(findLSB(mask));
			beads = max(beads, deposit(UV, i));
			mask &= mask - 1u;
		}
		sheet = max(sheet, beads.y * rain_film);
		if (splash.z > 0.0) {
			vec2 d = (UV - splash.xy) * vec2(aspect, 1.0);
			float edge = length(d) + 0.035 * sin(d.y * 32.0 + sin(d.x * 26.0));
			sheet = max(sheet, 1.0 - smoothstep(0.13 * splash.z, 0.48 * splash.z, edge));
		}
		COLOR = vec4(sheet, beads, 0.0);
	}
}
