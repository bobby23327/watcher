#include "res://world/ecology/shore_fields.gdshaderinc"

global uniform sampler2D littoral_sand_fine : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_sand_shingle : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_sand_silt : source_color, repeat_enable, filter_linear_mipmap_anisotropic;

global uniform sampler2D littoral_sand_strand : source_color, repeat_enable, filter_linear_mipmap_anisotropic;

vec2 deposit_uv(vec2 site, float grain) {
    const mat2 TURN = mat2(vec2(0.894, 0.448), vec2(-0.448, 0.894));
    vec2 bend = sin(site.yx * vec2(0.23, 0.17) + 0.4 * sin(site.xy * 0.35));
    return TURN * (site + 0.61 * bend + 0.18 * grain) / 2.65;
}

vec3 beach_paint(vec2 uv, vec2 dx, vec2 dy, float gravel, float mud) {
    const mat2 ALONG_SHORE = mat2(vec2(0.61, -0.792), vec2(0.792, 0.61));
    vec3 fine = textureGrad(littoral_sand_fine, uv * 0.84, dx * 0.84, dy * 0.84).rgb;
    vec2 along = ALONG_SHORE * uv * 1.47 + vec2(0.37, 0.13);
    vec3 pigment = fine;
    if (gravel > 0.005) {
        vec3 chips = textureGrad(littoral_sand_shingle, along, ALONG_SHORE * dx * 1.47, ALONG_SHORE * dy * 1.47).rgb;
        pigment = mix(pigment, chips, gravel);
    }
    if (mud > 0.005) {
        vec3 silt = textureGrad(littoral_sand_silt, uv * 0.67 + vec2(0.18), dx * 0.67, dy * 0.67).rgb;
        pigment = mix(pigment, silt, mud);
    }
    return pigment;
}

float strand_loading(vec3 p, vec4 climate, float talus, float mud) {
    float high_water = mean_tide_m + climate.a * reference_offshore_rise_m + tidal_amplitude_m + 0.38 * climate.r;
    float lee = 1.0 - climate.r;
    float drift = 0.5 + 0.5 * sin(dot(p.xz, vec2(0.46, 0.31)) + 2.2 * sin(p.z * 0.39 - p.x * 0.21));
    float shelf = 1.0 - smoothstep(0.13, 0.68, abs(p.y - high_water + (drift - 0.5) * 0.46));
    float intertidal = 1.0 - smoothstep(0.48, 3.2, abs(p.y - high_water));
    float traps = clamp(0.46 + 0.32 * lee + 0.31 * talus + 0.25 * mud, 0.0, 1.0);
    float pools = (0.19 + 0.81 * smoothstep(0.15, 0.68, drift)) * max(intertidal * traps, 0.83 * mud);
    return max(pools, shelf * smoothstep(0.20, 0.65, drift));
}

void paint_strand(vec2 uv, vec2 dx, vec2 dy, float load, inout vec3 color, inout float rough) {
    if (load < 0.005) return;
    const mat2 WASH = mat2(vec2(1.0, -0.16), vec2(0.36, 1.0));
    vec3 strand = textureGrad(littoral_sand_strand, WASH * uv * 1.56, WASH * dx * 1.56, WASH * dy * 1.56).rgb;
    // Isolate the painted weed and silt from the source sand to retain the receiving beach's local hue.
    float value = dot(strand, vec3(0.2126, 0.7152, 0.0722));
    float sediment = 1.0 - smoothstep(0.10, 0.28, value);
    float bladderwrack = 1.0 - smoothstep(0.087, 0.185, value);
    float deposit = load * sediment;
    color *= 1.0 - 0.43 * deposit;
    vec3 wet_weed = strand * vec3(0.43, 0.40, 0.29);
    color = mix(color, wet_weed, load * bladderwrack);
    rough = mix(rough, 0.46, deposit);
}

void grade_sediment_grad(vec3 p, vec3 face, float pit, float grain, vec2 uv, vec2 dx, vec2 dy,
        inout vec3 color, inout float rough) {
    vec4 climate = coast_climate(p.xz);
    float shore = abs((climate.b - 0.5) * 2.0 * SIGNED_SHORE_RANGE_M);
    float talus = coast_deposits(p.xz).r * (1.0 - smoothstep(7.0, 20.0, shore));
    talus *= clamp(0.66 + 1.2 * (1.0 - face.y), 0.0, 1.0);
    float mud = pit * smoothstep(0.54, 0.93, face.y);
    vec3 paint = beach_paint(uv, dx, dy, talus, mud);
    color = mix(color, paint, 0.72 + 0.23 * max(mud, talus));
    float wrack = wrack_cover(p, climate);
    color = mix(color, vec3(0.051, 0.041, 0.022), wrack * (0.68 + 0.32 * grain));
    rough = mix(mix(rough, 0.82, talus), 0.34, max(mud, wrack));
    paint_strand(uv, dx, dy, strand_loading(p, climate, talus, mud), color, rough);
}

void grade_sediment(vec3 p, vec3 face, float pit, float grain, inout vec3 color, inout float rough) {
    vec2 uv = deposit_uv(p.xz, grain);
    grade_sediment_grad(p, face, pit, grain, uv, dFdx(uv), dFdy(uv), color, rough);
}
