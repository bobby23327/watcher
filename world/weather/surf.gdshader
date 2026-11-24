shader_type spatial;
render_mode skip_vertex_transform, cull_front, depth_draw_never, ambient_light_disabled, specular_disabled;

#include "res://world/weather/spray_volume.gdshaderinc"
instance uniform vec3 spray_sky_fill = vec3(0.31, 0.39, 0.43);
uniform float wave_clock;
uniform float activity = 1.0;
uniform vec2 shore_waterlines[64];
uniform vec4 impact_air[172]; // 64 shore samples, then up to 108 previous rock impacts.
uniform int tail_sites[108];
uniform float maximum_age = 2.8;
uniform vec2 observation_period = vec2(0.0, 1.0);
uniform int sheets_per_impact = 32;
uniform int rock_sheets = 1152;
uniform int primary_sheets = 1544;
uniform int beach_sheets = 14;

const int FAN = 0;
const int JET = 1;
const int MIST = 2;
const int DROPS = 3;
const int REBOUND = 4;
const float GRAVITY = 9.81;
const int VOLUME_STEPS = 7;

varying flat vec3 center;
varying flat vec3 radii;
varying flat vec3 long_axis;
varying flat vec3 across;
varying flat float grain;
varying flat float life;
varying flat float local_water;
varying flat float opacity;
varying flat int kind;

struct Flight {
	int kind;
	float seed;
	float phase;
	float t;
	float speed;
	float life;
};

float random01(float n) {
	return fract(sin(n) * 4375.83);
}

int parcel_kind(int lane, bool sand, float speed) {
	int pattern = lane % 8;
	if (pattern == 0 || pattern == 3) return FAN;
	if (pattern == 1 || pattern == 5) return JET;
	if (pattern == 4) return MIST;
	if (!sand && lane % 16 == 7 && speed > 5.2) return REBOUND;
	return DROPS;
}

Flight launch_flight(int site, int lane, bool sand, vec4 data, vec4 air) {
	Flight f;
	f.kind = parcel_kind(lane, sand, data.b);
	f.phase = random01(float(site) * 9.71 + floor(data.r * 23.0));
	f.seed = fract(data.a + random01(f.phase * 91.7 + float(lane)));
	float fraction = f.kind == REBOUND ? 0.33 : (f.kind == FAN ? 0.71 : 0.95);
	float loft = mix(0.78 - 0.17 * air.w, 1.10 + 0.25 * air.z + 0.11 * air.w, random01(f.seed * 66.9 + f.phase));
	f.speed = min(sand ? 3.55 : 12.0, data.b * fraction * loft);
	float delay = (sand ? 0.075 : 0.18) * (0.55 * f.seed + (f.kind == MIST ? 0.84 : 0.0));
	if (f.kind == REBOUND) delay = 1.65 * data.b / GRAVITY;
	f.t = wave_clock - data.r - delay;
	float duration = f.kind == MIST ? min(maximum_age - delay, 0.40 + 0.19 * f.speed) : 2.0 * f.speed / GRAVITY;
	// A shallow swash has settled before this beach station can be wetted again.
	if (sand) duration = min(duration, 0.80 - delay);
	f.life = clamp(f.t / duration, 0.0, 1.0);
	return f;
}

vec3 parcel_radii(Flight f, bool sand, vec4 air) {
	float rise = sin(PI * f.life);
	float weather = 0.55 * air.z + 0.45 * air.w;
	float size = mix(0.80 - 0.18 * weather, 1.16 + 0.38 * weather, random01(f.seed * 43.1));
	if (f.kind == MIST) {
		float diameter = (0.18 + f.speed * 0.10) * (0.58 + 1.90 * f.life);
		return diameter * size * vec3(1.11 + air.z * f.life, 0.70 + 0.13 * rise, 0.78);
	}
	if (f.kind == DROPS) {
		float spread = (0.07 + 0.033 * f.speed) * (0.62 + f.life);
		return spread * size * vec3(1.12, 1.0, 0.89);
	}
	float reach = (sand ? 0.15 : 0.24) + f.speed * (sand ? 0.105 : 0.12) * rise;
	if (f.kind == JET) return size * reach * vec3(0.26 + f.life * 0.13, sand ? 0.69 : 1.16, 0.31);
	return size * reach * vec3(sand ? 1.67 : 1.26, sand ? 0.29 : 0.81, sand ? 0.41 : 0.49);
}

// A ballistic jet stretches along its initial impulse. Its atomized fraction approaches the air velocity
// under drag, spreads and settles slowly while the heavier water falls through it.
vec3 parcel_travel(Flight f, vec2 heading, vec4 air, out vec3 axis) {
	vec3 initial = vec3(heading.x, 1.0, heading.y) * f.speed;
	vec3 wind = vec3(air.x, 0.0, air.y);
	float drag = f.kind == MIST ? mix(2.35, 3.6, f.seed) : (f.kind == DROPS ? 0.42 : 0.20);
	vec3 terminal = wind + vec3(0.0, -GRAVITY / drag, 0.0);
	if (f.kind == MIST) terminal.y = -mix(0.38, 0.75, f.seed);
	float inertia = (1.0 - exp(-drag * f.t)) / drag;
	vec3 velocity = mix(terminal, initial, exp(-drag * f.t));
	vec3 p = initial * inertia + terminal * (f.t - inertia);
	axis = normalize(f.kind == DROPS ? velocity + vec3(0.0, 0.01, 0.0) : vec3(heading.x, 1.35, heading.y));
	return p;
}

struct Parcel {
	vec3 center;
	vec3 radii;
	vec3 axis;
	vec3 across;
};

Parcel place_parcel(Flight f, bool sand, vec4 data, vec4 air, vec3 toe, vec2 outward, float surface) {
	vec2 tangent = vec2(outward.y, -outward.x);
	vec2 lateral = tangent * ((2.0 * f.seed - 1.0) * mix(0.26, 0.82 + 0.22 * air.z, f.phase));
	vec2 heading = (sand ? -outward : outward) * (0.20 + 0.25 * f.seed) + lateral;
	toe.xz += tangent * (f.phase - 0.5) * (sand ? 0.31 : 0.65);
	toe.y = data.g;
	if (f.kind == REBOUND) {
		toe.xz += outward * (0.05 * data.b * data.b);
		toe.y = surface;
	}
	vec3 axis;
	vec3 travel = parcel_travel(f, heading, air, axis);
	if (sand) {
		travel.y *= f.kind == MIST ? 0.62 : 0.71;
		travel.xz -= outward * f.t * (0.45 + 0.33 * f.speed);
	}
	Parcel parcel;
	parcel.center = toe + travel;
	parcel.radii = parcel_radii(f, sand, air);
	if (f.kind == FAN || f.kind == REBOUND) parcel.center.y -= 0.70 * parcel.radii.y;
	parcel.axis = axis;
	parcel.across = normalize(vec3(tangent.x, 0.0, tangent.y) - axis * dot(axis.xz, tangent));
	if (f.kind == MIST) {
		vec2 wind = length(air.xy) > 0.01 ? normalize(air.xy) : normalize(heading);
		parcel.across = vec3(wind.x, 0.0, wind.y);
		parcel.axis = vec3(0.0, 1.0, 0.0);
	}
	return parcel;
}

struct ImpactAddress {
	int site;
	int lane;
	bool sand;
	vec4 air;
};

ImpactAddress impact_address(int instance_id) {
	bool tail = instance_id >= primary_sheets;
	int slot = tail ? instance_id - primary_sheets : instance_id;
	ImpactAddress source;
	source.sand = !tail && slot >= rock_sheets;
	source.lane = source.sand ? (slot - rock_sheets) % beach_sheets : slot % sheets_per_impact;
	int site = source.sand ? rock_sheets / sheets_per_impact + (slot - rock_sheets) / beach_sheets : slot / sheets_per_impact;
	source.air = impact_air[tail ? 64 + site : site];
	source.site = tail ? tail_sites[site] : site;
	return source;
}

void vertex() {
	POSITION = vec4(0.0, 0.0, 0.0, 1.0);
	if (INSTANCE_CUSTOM.b > 0.0 && activity > 0.0 && wave_clock - INSTANCE_CUSTOM.r < maximum_age) {
		ImpactAddress source = impact_address(INSTANCE_ID);
		Flight f = launch_flight(source.site, source.lane, source.sand, INSTANCE_CUSTOM, source.air);
		if (f.t > 0.0 && f.life < 1.0) {
			vec2 levels = shore_waterlines[source.site];
			float surface = mix(levels.x, levels.y, clamp((wave_clock - observation_period.x) / observation_period.y, 0.0, 1.0));
			Parcel parcel = place_parcel(f, source.sand, INSTANCE_CUSTOM, source.air, MODEL_MATRIX[3].xyz, normalize(MODEL_MATRIX[2].xz), surface);
			center = parcel.center;
			radii = parcel.radii;
			long_axis = parcel.axis;
			across = parcel.across;
			grain = f.seed;
			life = f.life;
			kind = f.kind;
			local_water = surface;
			opacity = activity * smoothstep(0.0, 0.07, life) * (1.0 - smoothstep(kind == MIST ? 0.32 : 0.62, 1.0, life));
			if (source.sand) opacity *= kind == MIST ? 0.21 + 0.29 * source.air.z : 0.83;
			mat3 basis = mat3(across, long_axis, cross(across, long_axis));
			vec3 world = center + basis * (2.0 * radii * VERTEX);
			VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
			POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
		}
	}
}

// An aerated fan is a curved, perforated membrane with thick ridges, trailing into ligaments.
// Its cross-section, holes and rolling edges are sampled in the same local space from every angle.
float water_density(vec3 p) {
	float r2 = dot(p, p);
	float rim = 1.0 - smoothstep(0.57, 1.0, r2);
	vec3 uv = p * vec3(0.38, 0.25, 0.39) + vec3(grain * 7.2, -0.31 * life, grain * 4.1);
	float curl = sin(3.9 * p.y + 3.2 * grain - 2.7 * life + 2.8 * p.z);
	uv.xz += vec2(0.051 * curl, 0.044 * sin(3.2 * p.x - 4.0 * life));
	vec2 cells = textureLod(spray_billows, uv, 0.0).rg - vec2(0.5);
	if (kind == MIST) {
		float whorl = abs(p.z + 0.41 * curl + 0.22 * p.x - 0.42 * cells.x);
		return rim * (1.0 - smoothstep(0.03, 0.67, whorl)) * smoothstep(-0.17, 0.24, cells.x + 0.52 * cells.y);
	}
	float bend = p.z + 0.32 * p.x * p.x + 0.21 * curl - 0.22 * p.y;
	float strand = sin(10.0 * p.x + 4.0 * cells.x + 1.9 * p.y + 8.0 * grain);
	float sheet = 1.0 - smoothstep(0.05, 0.36, abs(bend + 0.43 * cells.x));
	float tears = smoothstep(-0.24, 0.23, cells.x + 0.48 * cells.y + 0.17 * strand - 0.15 * life);
	return rim * tears * (0.075 + sheet * (0.81 + 0.72 * max(strand, 0.0)));
}

float integrate_water(vec3 p, vec3 d, vec2 span, float ray_y, float eye_y) {
	float step_m = (span.y - span.x) / float(VOLUME_STEPS);
	float mass = 0.0;
	for (int i = 0; i < VOLUME_STEPS; i++) {
		float t = span.x + (float(i) + 0.5) * step_m;
		float above = smoothstep(-0.045, 0.065, eye_y + t * ray_y - local_water);
		mass += above * water_density(p + d * t);
	}
	float extinction = kind == MIST ? 0.68 : 2.72;
	return 1.0 - exp(-extinction * mass * step_m / max(0.17, sqrt(radii.x * radii.z)));
}

float bead_opacity(vec3 p, vec3 d, vec2 span, float ray_y, float eye_y) {
	float tau = 0.0;
	for (int i = 0; i < 6; i++) {
		float s = grain * 121.0 + float(i) * 16.27;
		vec3 offset = vec3(random01(s + 1.8), random01(s + 3.5), random01(s + 7.3)) - vec3(0.5);
		vec3 size = vec3(1.0, 1.48, 1.0) * mix(0.028, 0.092, random01(s + 4.0));
		vec2 hit = spray_sphere_span((p - offset * 1.22) / size, d / size);
		float front = max(hit.x, span.x), back = min(hit.y, span.y);
		float above = smoothstep(-0.018, 0.035, eye_y + 0.5 * (front + back) * ray_y - local_water);
		tau += max(0.0, back - front) * above / (size.x * radii.x);
	}
	return 1.0 - exp(-0.79 * tau);
}

void fragment() {
	SprayRay ray = spray_view_ray(SCREEN_UV, INV_PROJECTION_MATRIX, INV_VIEW_MATRIX);
	mat3 frame = transpose(mat3(across, long_axis, cross(across, long_axis)));
	vec3 p = frame * (ray.origin - center) / radii;
	vec3 d = frame * ray.direction / radii;
	vec2 span = spray_sphere_span(p, d);
	span = vec2(max(0.0, span.x), min(ray.limit, span.y));
	if (span.y <= span.x) discard;
	float optical = kind == DROPS ? bead_opacity(p, d, span, ray.direction.y, ray.origin.y)
			: integrate_water(p, d, span, ray.direction.y, ray.origin.y);
	float alpha = opacity * optical;
	if (alpha < 0.002) discard;
	vec3 middle = ray.origin + ray.direction * (0.5 * (span.x + span.y));
	DEPTH = spray_fragment_depth(ray.origin + ray.direction * span.x, VIEW_MATRIX, PROJECTION_MATRIX);
	LIGHT_VERTEX = (VIEW_MATRIX * vec4(middle, 1.0)).xyz;
	ALBEDO = mix(vec3(0.65, 0.76, 0.80), vec3(0.87, 0.93, 0.94), optical);
	EMISSION = ALBEDO * spray_sky_fill;
	ALPHA = alpha;
}

void light() {
	float forward = max(0.0, -dot(LIGHT, VIEW));
	DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * (0.24 + 0.31 * pow(forward, 4.0));
}
