#ifdef LOCAL_ROCK_GROWTH
uniform sampler2D habitat_moss : hint_default_black, repeat_disable, filter_linear;
#else
global uniform sampler2D station_moss_growth : repeat_disable, filter_linear;
#define habitat_moss station_moss_growth
#endif

global uniform sampler2D littoral_moss_cushion : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_moss_seep : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_moss_spray : source_color, repeat_enable, filter_linear_mipmap_anisotropic;

global uniform sampler2D littoral_rock_weeps : source_color, repeat_enable, filter_linear_mipmap_anisotropic;

float moss_stand(vec3 p) {
    vec3 cell = floor(p);
    vec3 u = smoothstep(vec3(0.0), vec3(1.0), fract(p));
    vec4 corners = vec4(0.0, 17.0, 59.0, 76.0) + dot(cell, vec3(1.0, 17.0, 59.0));
    vec4 a = fract(sin(corners) * 4375.51);
    vec4 b = fract(sin(corners + 1.0) * 4375.51);
    vec4 along = mix(a, b, u.x);
    return mix(mix(along.x, along.y, u.y), mix(along.z, along.w, u.y), u.z);
}

vec3 moss_weights(vec3 n, vec3 growth, float joint, RockHabitat h) {
    float ledge = smoothstep(0.20, 0.86, n.y);
    float lee_face = 0.5 + 0.5 * dot(n.xz, swell_heading);
    float cushion = growth.r * (0.36 + 0.64 * ledge) * (1.0 - h.film);
    float seep = growth.g * (0.58 + 0.30 * lee_face + 0.35 * joint) * (1.0 - h.film);
    float spray = growth.b * (1.0 - smoothstep(1.3, 5.8, h.elevation)) * (0.76 + 0.24 * lee_face);
    return vec3(cushion, seep, spray) * smoothstep(-1.15, 0.10, h.elevation);
}

float moss_cover(vec3 p, vec3 weights, float joint, float cap_moss) {
    float habitat = max(weights.x, max(weights.y, weights.z));
    float grove = moss_stand(p * vec3(0.14, 0.20, 0.14));
    float seam = moss_stand(p * vec3(0.51, 0.32, 0.51) + vec3(15.71));
    float ragged = moss_stand(p * 1.75);
    float colony = 0.60 * grove + 0.29 * seam + 0.11 * ragged;
    float cover = smoothstep(0.49, 0.66, colony * 0.73 + habitat * 0.52 + 0.055 * joint);
    return max(0.86 * cap_moss, 0.94 * cover * smoothstep(0.08, 0.27, habitat));
}

vec4 rock_seep_stain(vec3 p, vec3 axis, float runoff, float joint, RockHabitat h) {
    vec3 uv = p * vec3(0.34, -0.21, 0.34);
    uv.xz += vec2(0.17, 0.12) * sin(0.24 * p.y + p.zx * 0.35);
    vec3 stain = stone_paint(littoral_rock_weeps, uv, axis, dFdx(uv), dFdy(uv));
    float drainage = moss_stand(p * vec3(0.35, 0.11, 0.35) + vec3(4.7, 13.5, 23.3));
    float reach = 0.40 * runoff + 0.61 * drainage + 0.16 * joint;
    float wall = 1.0 - 0.76 * axis.y;
    float oxide = smoothstep(0.003, 0.043, stain.r - stain.b);
    float soot = 0.55 * (1.0 - smoothstep(0.020, 0.068, dot(stain, PIGMENT_LUMA)));
    float density = max(oxide, soot) * smoothstep(0.29, 0.68, reach);
    float exposed = (1.0 - 0.82 * h.film) * (1.0 - 0.56 * h.shells);
    vec3 minerals = stain * vec3(1.04, 0.88, 0.72) + oxide * vec3(0.015, 0.005, 0.001);
    return vec4(minerals, 0.93 * density * wall * exposed);
}

vec3 moss_pigment(vec3 p, vec3 axis, vec3 species, float cover, out float spray) {
    vec3 uv = p * vec3(0.55, -0.48, 0.55);
#ifdef BASALT_BRUSH_VARIATION
    uv = coastal_brush_point(p) * vec3(0.55, -0.48, 0.55);
#endif
    uv.xz += 0.13 * sin(p.zx * 0.52 + p.y * 0.31);
    vec3 dx = dFdx(uv), dy = dFdy(uv);
    spray = smoothstep(-0.12, 0.14, species.z - max(species.x, species.y));
    if (cover < 0.005) return vec3(0.0);
    float cushion = smoothstep(-0.12, 0.14, species.x - species.y);
    vec3 pigment = vec3(0.0);
    if (spray < 0.995 && cushion < 0.995)
        pigment += (1.0 - spray) * (1.0 - cushion) * stone_paint(littoral_moss_seep, uv, axis, dx, dy);
    if (spray < 0.995 && cushion > 0.005)
        pigment += (1.0 - spray) * cushion * stone_paint(littoral_moss_cushion, uv * 1.36, axis, dx * 1.36, dy * 1.36);
    if (spray > 0.005) pigment += spray * stone_paint(littoral_moss_spray, uv * 1.14, axis, dx * 1.14, dy * 1.14);
    return pigment;
}

float paint_moss(vec3 p, vec3 n, float joint, RockHabitat h, float relief, inout vec3 color, inout float rough) {
    vec3 growth = texture(habitat_moss, p.xz / SHELTER_DOMAIN_M + 0.5).rgb;
    vec3 axis = pow(abs(n), vec3(7.0));
    axis /= max(dot(axis, vec3(1.0)), 0.001);
    vec4 seep = rock_seep_stain(p, axis, growth.g, joint, h);
    vec3 species = moss_weights(n, growth, joint, h);
    float cover = moss_cover(p, species, joint, h.moss) * (1.0 - 0.46 * h.shells) * (1.0 - 0.78 * seep.a);
#ifdef BASALT_MOSS_STRENGTH
    cover *= BASALT_MOSS_STRENGTH;
#endif
    float spray;
    vec3 pigment = moss_pigment(p, axis, species, cover, spray);
    // A browned, thinning margin lets mineral skin show through near the edges of a colony.
    float margin = 1.0 - smoothstep(0.22, 0.82, cover);
    vec3 velvet = pigment * vec3(0.78, 1.04, 0.82) + vec3(0.008, 0.025, 0.009);
    vec3 fringe = pigment * vec3(0.98, 0.76, 0.59) + vec3(0.019, 0.014, 0.004);
    color = mix(mix(color, seep.rgb, seep.a), mix(velvet, fringe, margin), cover);
    rough = mix(mix(rough, 0.47, seep.a), mix(0.86, 0.46, spray), cover);
    return mix(mix(relief, dot(seep.rgb, PIGMENT_LUMA), seep.a), dot(pigment, PIGMENT_LUMA), cover);
}
